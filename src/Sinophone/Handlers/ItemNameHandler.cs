using Sinophone.Display;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Diagnostics;

namespace Sinophone.Handlers;

/// <summary>Snapshot of one visible text node in <c>MiragePrismPrismItemDetail</c> for dynamic matching.</summary>
internal readonly record struct MirageItemDetailNodeInfo(
    bool IsVisible,
    bool IsMultiLine,
    string TrimmedText);

/// <summary>
/// Watches the hovered item and translates the Chinese item name (in the item name overlay or
/// natively in <c>ItemDetail</c> / <c>MiragePrismPrismItemDetail</c>) and item description (natively
/// in <c>ItemDetail</c> / <c>MiragePrismPrismItemDetail</c> with vertical tooltip reflow).
/// </summary>
/// <remarks>
/// <c>Items</c> (name) and <c>ItemDescriptions</c> (description) are gated independently so either
/// surface can run in <c>InGameText</c>, <c>NativePage</c>, <c>Overlay</c>, or <c>Off</c> without
/// interfering with the other. On <c>ItemDetail</c>, description writes target only the typed
/// <c>AddonItemDetail.DescriptionText</c> / <c>DescriptionGroup</c> nodes and never touch
/// <c>ShopSellingPriceText</c> or nodes appended by other plugins.
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class ItemNameHandler : IDisposable
{
    private const string ItemDetailAddon = "ItemDetail";
    private const string ItemDetailNameSwapKey = "ItemDetail#Name";
    private const string MiragePrismItemDetailAddon = "MiragePrismPrismItemDetail";

    private static readonly string[] AddonNames =
    [
        ItemDetailAddon,
        MiragePrismItemDetailAddon,
    ];

    /// <summary>Space the tooltip keeps on the right of the name.</summary>
    private const int NameRightMargin = 8;

    /// <summary>
    /// The game adds this to the id of a high-quality item.
    /// </summary>
    private const ulong HighQualityOffset = 1_000_000;

    /// <summary>
    /// The game adds this to the id of a collectible item.
    /// </summary>
    private const ulong CollectibleOffset = 500_000;

    /// <summary>
    /// Ids from here up are event items, which live in the EventItem sheet.
    /// </summary>
    private const ulong EventItemStart = 2_000_000;

    private readonly IGameGui _gameGui;
    private readonly IDataManager _dataManager;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<TranslationStore?> _getStore;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly ItemNameWindow _window;
    private readonly PluginLog _log;
    private readonly FailureRecorder? _failures;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly TooltipVerticalReflow _itemDetailReflow = new();
    private readonly TooltipVerticalReflow _mirageDetailReflow = new();
    private readonly SwapIntactPredicate _isItemDetailSwapIntact;
    private readonly SwapIntactPredicate _isMirageDetailSwapIntact;
    private readonly List<MirageItemDetailNodeInfo> _mirageNodeInfos = [];
    private readonly List<nint> _mirageNodeAddresses = [];
    private readonly EventHandler<ulong> _onHoveredItemChanged;
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private bool _tooltipDirty;
    private (string Sheet, uint RowId) _lastItemDetailDescKey;
    private uint _lastMirageItemId;

    private bool _disposed;

    public ItemNameHandler(
        IGameGui gameGui,
        IDataManager dataManager,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<TranslationStore?> getStore,
        Func<NativeSurfaceLookup?> getLookup,
        ItemNameWindow window,
        IPluginLog log,
        FailureRecorder? failures = null)
    {
        _gameGui = gameGui;
        _dataManager = dataManager;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getStore = getStore;
        _getLookup = getLookup;
        _window = window;
        _failures = failures;
        _log = new PluginLog(log, configuration, LogCategory.ItemNames);
        _isItemDetailSwapIntact = node => _swapper.HasIntactSwap(ItemDetailAddon, node);
        _isMirageDetailSwapIntact = node => _swapper.HasIntactSwap(MiragePrismItemDetailAddon, node);
        _onHoveredItemChanged = OnHoveredItemChanged;
        _onAddonEvent = OnAddonEvent;

        _gameGui.HoveredItemChanged += _onHoveredItemChanged;
        AddonLifecycleRegistration.RegisterStandard(_addonLifecycle, AddonNames, _onAddonEvent);
    }

    /// <summary>Re-reads the hovered item and mirage tooltip. Call after a settings or store change.</summary>
    public void Refresh()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Item tooltip refresh", () =>
        {
            var itemDetailAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ItemDetailAddon, 1);
            var mirageAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(MiragePrismItemDetailAddon, 1);

            RestoreTooltip(itemDetailAddon);
            var nameMode = ResolveItemNameMode(_configuration);
            if (nameMode == DisplayMode.InGameText)
            {
                _window.Hide();
                _tooltipDirty = true;
            }
            else if (nameMode == DisplayMode.Overlay)
            {
                _tooltipDirty = false;
                Show(_gameGui.HoveredItem);
            }
            else
            {
                _tooltipDirty = false;
                _window.Hide();
            }

            RestoreItemDetailDescriptionLayout(itemDetailAddon);
            _swapper.ClearAddon(ItemDetailAddon, itemDetailAddon);
            _lastItemDetailDescKey = default;
            if (IsItemDescriptionInGameText(_configuration))
                _swapper.MarkDirty(ItemDetailAddon);

            RestoreMirageDetailLayout(mirageAddon);
            _swapper.ClearAddon(MiragePrismItemDetailAddon, mirageAddon);
            _lastMirageItemId = 0;
            if (IsMirageDetailEnabled())
                _swapper.MarkDirty(MiragePrismItemDetailAddon);
        });
    }

    internal static DisplayMode ResolveItemNameMode(Configuration configuration)
    {
        if (!configuration.Enabled)
            return DisplayMode.Off;

        return NativeUiPolicy.ModeFor(configuration, TranslationSurface.Items);
    }

    internal static bool IsItemDescriptionInGameText(Configuration configuration)
        => configuration.Enabled
           && NativeUiPolicy.IsInGameText(configuration, TranslationSurface.ItemDescriptions);

    private bool IsMirageDetailEnabled()
        => ResolveItemNameMode(_configuration) == DisplayMode.InGameText
           || IsItemDescriptionInGameText(_configuration);

    private void OnHoveredItemChanged(object? sender, ulong itemId)
    {
        if (_disposed)
            return;

        HookGuard.Run(
            _log,
            "Item hover",
            (Self: this, ItemId: itemId),
            static state =>
            {
                state.Self.TryShow(state.ItemId);
                if (IsItemDescriptionInGameText(state.Self._configuration))
                    state.Self._swapper.MarkDirty(ItemDetailAddon);
            });
    }

    /// <summary>
    /// The tooltip addon is rebuilt for each hovered item. The hover can change before
    /// the addon has its new text, so write again once the addon settles. A hide or a
    /// finalize means the tooltip is going away; drop the saved text rather than write
    /// it into a node the game no longer owns.
    /// </summary>
    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        HookGuard.Run(
            _log,
            "Item tooltip",
            (Self: this, EventType: eventType, Args: args),
            static state => state.Self.HandleAddonEvent(state.EventType, state.Args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;
        var liveAddon = args.GetAddonPointer<AtkUnitBase>();
        if (eventType == AddonEvent.PreDraw && liveAddon is null)
            liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);

        if (string.Equals(addonName, MiragePrismItemDetailAddon, StringComparison.Ordinal))
        {
            HandleMirageAddonEvent(eventType, liveAddon);
            return;
        }

        if (eventType == AddonEvent.PreDraw)
        {
            HandleItemDetailPreDraw(liveAddon);
            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose)
        {
            RestoreTooltip(liveAddon);
            _tooltipDirty = false;
            RestoreItemDetailDescriptionLayout(liveAddon);
            _swapper.ClearAddon(ItemDetailAddon, liveAddon);
            _lastItemDetailDescKey = default;
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            ForgetTooltip();
            _itemDetailReflow.Drop();
            _swapper.DropAddon(ItemDetailAddon);
            _lastItemDetailDescKey = default;
            return;
        }

        _swapper.MarkDirty(ItemDetailAddon);
        Show(_gameGui.HoveredItem);
    }

    private void HandleItemDetailPreDraw(AtkUnitBase* liveAddon)
    {
        if (ResolveItemNameMode(_configuration) == DisplayMode.InGameText)
        {
            if (_tooltipDirty)
            {
                _tooltipDirty = false;
                Show(_gameGui.HoveredItem);
            }
            else
            {
                ReapplyTooltip(liveAddon);
            }
        }
        else
        {
            _tooltipDirty = false;
            if (_swapper.HasEntries(ItemDetailNameSwapKey))
                RestoreTooltip(liveAddon);
        }

        if (!IsItemDescriptionInGameText(_configuration))
        {
            if (_itemDetailReflow.HasActiveReflow || _swapper.HasEntries(ItemDetailAddon))
            {
                RestoreItemDetailDescriptionLayout(liveAddon);
                _swapper.ClearAddon(ItemDetailAddon, liveAddon);
                _lastItemDetailDescKey = default;
            }

            return;
        }

        var hovered = _gameGui.HoveredItem;
        var parsed = ParseHoveredItem(hovered);
        var hoverKey = parsed ?? default;

        var hoverChanged = hoverKey != _lastItemDetailDescKey;
        var retryMs = hoverKey.RowId != 0 ? 100L : -1L;
        if (_swapper.NeedsRescan(ItemDetailAddon, liveAddon, forceDirty: hoverChanged, out var changedByGame, retryEmptyMs: retryMs))
        {
            if (!hoverChanged && changedByGame && _swapper.RestoreSwapsWithExternalAffixes(ItemDetailAddon, liveAddon))
                _itemDetailReflow.Restore(liveAddon, static _ => true);
            else
                RestoreItemDetailDescriptionLayout(liveAddon);

            _swapper.ClearSwapsForRescan(ItemDetailAddon, liveAddon);
            TranslateItemDetailDescription(hovered, liveAddon);
        }
        else
        {
            ReapplyItemDetailDescriptionLayoutIfReset(liveAddon);
        }
    }

    private void HandleMirageAddonEvent(AddonEvent eventType, AtkUnitBase* liveAddon)
    {
        if (eventType == AddonEvent.PreDraw)
        {
            if (!IsMirageDetailEnabled())
            {
                if (_mirageDetailReflow.HasActiveReflow || _swapper.HasEntries(MiragePrismItemDetailAddon))
                {
                    RestoreMirageDetailLayout(liveAddon);
                    _swapper.ClearAddon(MiragePrismItemDetailAddon, liveAddon);
                    _lastMirageItemId = 0;
                }

                return;
            }

            var itemId = ReadMirageHoveredItemId();
            var itemChanged = itemId != _lastMirageItemId;
            var retryMs = itemId != 0 ? 100L : -1L;
            if (_swapper.NeedsRescan(MiragePrismItemDetailAddon, liveAddon, forceDirty: itemChanged, out var changedByGame, retryEmptyMs: retryMs))
            {
                if (!itemChanged && changedByGame && _swapper.RestoreSwapsWithExternalAffixes(MiragePrismItemDetailAddon, liveAddon))
                    _mirageDetailReflow.Restore(liveAddon, static _ => true);
                else
                    RestoreMirageDetailLayout(liveAddon);

                _swapper.ClearSwapsForRescan(MiragePrismItemDetailAddon, liveAddon);
                TranslateMirageItemDetail(liveAddon, itemId);
            }
            else
            {
                ReapplyMirageDetailLayoutIfReset(liveAddon);
            }

            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose)
        {
            RestoreMirageDetailLayout(liveAddon);
            _swapper.ClearAddon(MiragePrismItemDetailAddon, liveAddon);
            _lastMirageItemId = 0;
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            _mirageDetailReflow.Drop();
            _swapper.DropAddon(MiragePrismItemDetailAddon);
            _lastMirageItemId = 0;
            return;
        }

        _swapper.MarkDirty(MiragePrismItemDetailAddon);
    }

    /// <summary>
    /// Runs one item update and never throws. This is a hook callback, so a throw would
    /// reach the game's frame. A failed read leaves the English name and hides nothing.
    /// </summary>
    private void TryShow(ulong hoveredItem)
        => HookGuard.Run(_log, "Item name", () => Show(hoveredItem));

    /// <summary>
    /// Persistent PreDraw check: validates the tracked name node against <paramref name="liveAddon"/>
    /// via <see cref="DrawNodeSwapper"/> BEFORE dereferencing so a recreated addon can never
    /// trigger a use-after-free.
    /// </summary>
    private void ReapplyTooltip(AtkUnitBase* liveAddon)
    {
        if (ResolveItemNameMode(_configuration) != DisplayMode.InGameText
            || !_swapper.HasEntries(ItemDetailNameSwapKey))
        {
            return;
        }

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ItemDetailAddon, 1);
        if (addon is null)
        {
            ForgetTooltip();
            return;
        }

        if (_swapper.SyncForDraw(ItemDetailNameSwapKey, addon))
            _tooltipDirty = true;
    }

    private void Show(ulong hoveredItem)
    {
        _tooltipDirty = false;
        var mode = ResolveItemNameMode(_configuration);
        if (mode is DisplayMode.Off or DisplayMode.NativePage)
        {
            HideAll();
            return;
        }

        var parsed = ParseHoveredItem(hoveredItem);
        var sheet = parsed?.Sheet ?? "Item";
        var rowId = parsed?.RowId ?? 0;
        var englishName = parsed is { } p ? GetEnglishName(p.Sheet, p.RowId) : null;
        var trace = _failures?.Begin(
            "item",
            nameof(ItemNameHandler),
            string.IsNullOrEmpty(englishName) ? $"{sheet} {rowId}" : englishName);
        trace?.Input("sheet", sheet);
        trace?.Input("itemId", rowId.ToString());

        var content = Resolve(_getStore(), sheet, rowId, englishName, trace);

        if (content is null)
        {
            trace?.Finish(FailureOutcome.Miss, "no-translation");

            if (rowId != 0 && !string.IsNullOrEmpty(englishName))
                _log.Debug("No Chinese name for item {Sheet} {ItemId} ({Name}).", sheet, rowId, englishName);

            HideAll();
            return;
        }

        trace?.Finish(FailureOutcome.Hit);

        if (mode == DisplayMode.InGameText)
        {
            var writeResult = TryWriteTooltip(content.Value);
            if (writeResult == TooltipWriteResult.Written)
            {
                _window.Hide();
                return;
            }

            if (writeResult == TooltipWriteResult.AddonMissing)
            {
                _tooltipDirty = true;
                _window.Hide();
                return;
            }
        }

        // Overlay mode, or native mode with no tooltip node to write. The overlay is
        // the fallback, so the item keeps a Chinese name either way.
        RestoreTooltip();
        _window.SetName(content.Value.ChineseName, content.Value.EnglishName);
    }

    private void HideAll()
    {
        RestoreTooltip();
        _window.Hide();
    }

    internal enum TooltipWriteResult
    {
        Written,
        AddonMissing,
        Failed,
    }

    /// <summary>
    /// Writes the name into the tooltip's own name node via <see cref="DrawNodeSwapper"/>.
    /// Returns <see cref="TooltipWriteResult.AddonMissing"/> when <c>ItemDetail</c> is not open yet
    /// so <c>InGameText</c> mode defers cleanly without flashing the overlay for a frame.
    /// </summary>
    private TooltipWriteResult TryWriteTooltip(ItemNameContent content)
    {
        var addon = (AddonItemDetail*)_gameGui.GetAddonByName<AtkUnitBase>(ItemDetailAddon, 1);
        if (addon is null)
        {
            _log.Debug("Native item name: {Addon} is not open yet; deferring.", ItemDetailAddon);
            return TooltipWriteResult.AddonMissing;
        }

        if (addon->ItemNameText is null)
        {
            _log.Debug("Native item name: {Addon} has no name node.", ItemDetailAddon);
            return TooltipWriteResult.Failed;
        }

        var unitBase = (AtkUnitBase*)addon;
        var nameNode = addon->ItemNameText;
        var liveNameText = SeStringNodeText.ReadNodePlainText(nameNode);
        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Items).ShowEnglish;
        var text = FormatTooltipItemName(liveNameText, content.ChineseName, content.EnglishName, showEnglish);
        if (string.IsNullOrWhiteSpace(text))
            return TooltipWriteResult.Failed;

        var (textWidth, _) = AtkTextMeasure.Measure(nameNode, text);
        var available = AvailableWidth(unitBase, nameNode);

        // The tooltip is not wide enough for both languages on one line, so the
        // English name goes on a second line instead of running past the window.
        var tooltipLines = available > 0 && textWidth > available ? 2 : 1;
        if (tooltipLines == 2)
            text = FormatTooltipItemName(liveNameText, content.ChineseName, content.EnglishName, showEnglish, twoLines: true);

        _swapper.BindAddon(ItemDetailNameSwapKey, unitBase);
        if (!_swapper.SwapText(ItemDetailNameSwapKey, nameNode, text, NodeFitMode.GrowSingleLine))
            return TooltipWriteResult.Failed;

        if (_swapper.TryLatchDiagnosticKey(ItemDetailNameSwapKey, $"name:{content.EnglishName}:{tooltipLines}:{available}"))
        {
            _log.Debug(
                "Native item name: {English} -> {Text} (node at {X},{Y} {Width}x{Height}, flags {Flags}, {Lines} line(s), {Available} px).",
                content.EnglishName, text, nameNode->X, nameNode->Y, nameNode->Width,
                nameNode->Height, nameNode->TextFlags, tooltipLines, available);
        }
        return TooltipWriteResult.Written;
    }

    /// <summary>
    /// Formats an <c>ItemDetail</c> tooltip title while preserving trailing HQ (<c>\uE03C</c>)
    /// and Collectible (<c>\uE03D</c>) glyphs from the live node text.
    /// </summary>
    internal static string FormatTooltipItemName(
        string? liveNodeText,
        string chineseName,
        string englishName,
        bool showEnglish,
        bool twoLines = false)
    {
        _ = StripItemQualityGlyphSuffix(liveNodeText ?? string.Empty, out var qualitySuffix);
        var formatted = FormatItemName(chineseName, englishName, showEnglish, twoLines);
        return qualitySuffix.Length > 0 ? formatted + qualitySuffix : formatted;
    }

    internal static bool TryRescanItemDetailDescriptionCore(
        DrawNodeSwapper swapper,
        TooltipVerticalReflow reflow,
        AddonItemDetail* addon,
        bool hoverChanged,
        string sheet,
        uint rowId,
        string? englishDesc,
        byte[] descBytes,
        int? screenHeight = null)
    {
        var unitBase = (AtkUnitBase*)addon;
        if (unitBase is null || !unitBase->IsVisible)
            return false;

        var retryMs = rowId != 0 ? 100L : -1L;
        if (!swapper.NeedsRescan(ItemDetailAddon, unitBase, forceDirty: hoverChanged, out var changedByGame, retryEmptyMs: retryMs))
        {
            reflow.ReapplyIfReset(unitBase, node => swapper.HasIntactSwap(ItemDetailAddon, node));
            return false;
        }

        if (!hoverChanged && changedByGame && swapper.RestoreSwapsWithExternalAffixes(ItemDetailAddon, unitBase))
            reflow.Restore(unitBase, static _ => true);
        else
            reflow.Restore(unitBase, node => swapper.HasIntactSwap(ItemDetailAddon, node));

        swapper.ClearSwapsForRescan(ItemDetailAddon, unitBase);

        var descNode = addon->DescriptionText;
        var descGroup = addon->DescriptionGroup;
        if (descNode is null || !AtkNodeHelpers.IsNodeVisible(descNode) || descNode->NodeText.AsSpan().IsEmpty)
        {
            swapper.MarkScanned(ItemDetailAddon, clearDirty: true, settledEmpty: true);
            return false;
        }

        var originalDescHeight = swapper.MeasureCurrentWrappedHeight(descNode);
        var spliceResult = ItemDescriptionSplicer.Splice(
            descNode->NodeText.AsSpan(),
            englishDesc,
            descBytes,
            out var payloadBytes,
            out var compactFallbackBytes);
        if (spliceResult == ItemDescriptionSpliceResult.AlreadyTranslated)
        {
            swapper.MarkScanned(ItemDetailAddon, clearDirty: true, settledEmpty: true);
            return false;
        }

        var key = $"{sheet}:{rowId}";
        var swapped = swapper.SwapUtf8(
            ItemDetailAddon,
            descNode,
            key,
            payloadBytes,
            NodeFitMode.WrapMultiLine,
            maxWrapExtraHeight: ActionDetailLayoutPolicy.MaxExtraDescriptionHeight,
            compactFallbackUtf8: compactFallbackBytes,
            allowShrinkHeight: true);
        if (swapped)
        {
            if (screenHeight.HasValue)
                reflow.Apply(unitBase, descNode, originalDescHeight, descNode->Height, screenHeight.Value, descGroup);
            else
                reflow.Apply(unitBase, descNode, originalDescHeight, descNode->Height, descGroup);
        }

        swapper.MarkScanned(ItemDetailAddon, clearDirty: true, settledEmpty: true);
        return swapped;
    }

    /// <summary>
    /// Width the tooltip gives the name, or 0 when the addon is not up yet. The name
    /// starts after the icon, so the space is what is left of the window from there.
    /// </summary>
    private static ushort AvailableWidth(AtkUnitBase* addon, AtkTextNode* node)
    {
        if (addon is null || addon->RootNode is null)
            return 0;

        var available = (int)addon->RootNode->Width - node->X - NameRightMargin;
        return available <= 0 ? (ushort)0 : (ushort)available;
    }

    /// <summary>Puts the game's own item name back into the tooltip.</summary>
    private void RestoreTooltip(AtkUnitBase* liveAddon = null)
    {
        if (!_swapper.HasEntries(ItemDetailNameSwapKey))
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ItemDetailAddon, 1);
        _swapper.ClearAddon(ItemDetailNameSwapKey, addon);
    }

    /// <summary>Drops the saved name without writing it back, for a tooltip that closed.</summary>
    private void ForgetTooltip()
    {
        _tooltipDirty = false;
        _swapper.DropAddon(ItemDetailNameSwapKey);
    }

    /// <summary>
    /// Builds the name to show. The tooltip normally draws one line, so the English name
    /// follows the Chinese name in brackets. When the two names do not fit on one line,
    /// the English name moves to the second line.
    /// </summary>
    internal static string FormatItemName(
        string chineseName,
        string englishName,
        bool showEnglish,
        bool twoLines = false)
    {
        if (!twoLines)
            return NativeSurfaceLookup.FormatBilingual(chineseName, englishName?.Trim(), showEnglish);

        if (!showEnglish || string.IsNullOrWhiteSpace(englishName))
            return chineseName;

        var trimmedEnglish = englishName.Trim();
        if (string.Equals(chineseName, trimmedEnglish, StringComparison.Ordinal))
            return chineseName;

        return $"{chineseName}\n({trimmedEnglish})";
    }

    private void TranslateItemDetailDescription(ulong hoveredItem, AtkUnitBase* liveAddon = null)
    {
        if (!IsItemDescriptionInGameText(_configuration))
            return;

        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ItemDetailAddon, 1);
        if (addon is null || !addon->IsVisible)
            return;

        _swapper.BindAddon(ItemDetailAddon, addon);

        var parsed = ParseHoveredItem(hoveredItem);
        if (parsed is null)
        {
            _lastItemDetailDescKey = default;
            _swapper.MarkScanned(ItemDetailAddon, clearDirty: true, settledEmpty: true);
            return;
        }

        var itemDetail = (AddonItemDetail*)addon;
        var descNode = itemDetail->DescriptionText;
        var descGroup = itemDetail->DescriptionGroup;
        if (descNode is null || !AtkNodeHelpers.IsNodeVisible(descNode) || descNode->NodeText.AsSpan().IsEmpty)
        {
            var hasEnglishDesc = !string.IsNullOrWhiteSpace(GetEnglishDescription(parsed.Value.Sheet, parsed.Value.RowId));
            if (!hasEnglishDesc)
                _lastItemDetailDescKey = parsed.Value;

            _swapper.MarkScanned(ItemDetailAddon, clearDirty: !hasEnglishDesc, settledEmpty: !hasEnglishDesc);
            return;
        }

        var playerContext = AtkNodeHelpers.ReadPlayerParameterContext();
        if (!lookup.TryResolveItemDescription(parsed.Value.Sheet, parsed.Value.RowId, out var descBytes, playerContext))
        {
            _lastItemDetailDescKey = parsed.Value;
            _swapper.MarkScanned(ItemDetailAddon, clearDirty: true, settledEmpty: true);
            return;
        }

        var originalDescHeight = _swapper.MeasureCurrentWrappedHeight(descNode);
        var englishDesc = GetEnglishDescription(parsed.Value.Sheet, parsed.Value.RowId);
        var spliceResult = ItemDescriptionSplicer.Splice(
            descNode->NodeText.AsSpan(),
            englishDesc,
            descBytes,
            out var payloadBytes,
            out var compactFallbackBytes);
        if (spliceResult == ItemDescriptionSpliceResult.AlreadyTranslated)
        {
            _lastItemDetailDescKey = parsed.Value;
            _swapper.MarkScanned(ItemDetailAddon, clearDirty: true, settledEmpty: true);
            return;
        }

        var key = $"{parsed.Value.Sheet}:{parsed.Value.RowId}";
        if (_swapper.SwapUtf8(
                ItemDetailAddon,
                descNode,
                key,
                payloadBytes,
                NodeFitMode.WrapMultiLine,
                maxWrapExtraHeight: ActionDetailLayoutPolicy.MaxExtraDescriptionHeight,
                compactFallbackUtf8: compactFallbackBytes,
                allowShrinkHeight: true))
        {
            var reflowDelta = _itemDetailReflow.Apply(addon, descNode, originalDescHeight, descNode->Height, descGroup);
            if (_swapper.TryLatchDiagnosticKey(
                    ItemDetailAddon,
                    $"desc:{parsed.Value.Sheet}:{parsed.Value.RowId}:{spliceResult}:{originalDescHeight}:{descNode->Height}:{reflowDelta}"))
            {
                _log.Debug(
                    "Native item description: {Sheet} {RowId} ({Splice}, height {Before}->{After}, delta {Delta}).",
                    parsed.Value.Sheet,
                    parsed.Value.RowId,
                    spliceResult,
                    originalDescHeight,
                    descNode->Height,
                    reflowDelta);
            }
        }

        _lastItemDetailDescKey = parsed.Value;
        _swapper.MarkScanned(ItemDetailAddon, clearDirty: true, settledEmpty: true);
    }

    private void TranslateMirageItemDetail(AtkUnitBase* liveAddon = null, uint? knownItemId = null)
    {
        var translateName = ResolveItemNameMode(_configuration) == DisplayMode.InGameText;
        var translateDesc = IsItemDescriptionInGameText(_configuration);
        if (!translateName && !translateDesc)
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(MiragePrismItemDetailAddon, 1);
        if (addon is null || !addon->IsVisible)
            return;

        _swapper.BindAddon(MiragePrismItemDetailAddon, addon);

        var rawItemId = knownItemId ?? ReadMirageHoveredItemId();
        var parsed = ParseHoveredItem(rawItemId);
        if (parsed is null)
        {
            _lastMirageItemId = rawItemId;
            _swapper.MarkScanned(MiragePrismItemDetailAddon, clearDirty: true, settledEmpty: true);
            return;
        }

        var englishName = GetEnglishName(parsed.Value.Sheet, parsed.Value.RowId);
        var englishDesc = GetEnglishDescription(parsed.Value.Sheet, parsed.Value.RowId);
        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Items).ShowEnglish;
        var store = _getStore();
        var lookup = _getLookup();

        var outcome = TranslateMirageItemDetailCore(
            _swapper,
            _mirageDetailReflow,
            _mirageNodeInfos,
            _mirageNodeAddresses,
            addon,
            parsed.Value.Sheet,
            parsed.Value.RowId,
            englishName,
            englishDesc,
            store,
            lookup,
            translateName,
            translateDesc,
            showEnglish,
            AtkNodeHelpers.ReadPlayerParameterContext());

        var descUnavailable = !translateDesc || string.IsNullOrWhiteSpace(englishDesc) || lookup is null;
        var titleUnavailable = !translateName || string.IsNullOrWhiteSpace(englishName) || store is null;
        if (outcome != MirageDetailScanOutcome.StaleOrPending || (descUnavailable && titleUnavailable))
        {
            _lastMirageItemId = rawItemId;
            _swapper.MarkScanned(MiragePrismItemDetailAddon, clearDirty: true, settledEmpty: true);
        }
        else
        {
            _swapper.MarkScanned(MiragePrismItemDetailAddon, clearDirty: false);
        }
    }

    internal enum MirageDetailScanOutcome
    {
        StaleOrPending,
        NoTranslation,
        Matched,
    }

    internal static MirageDetailScanOutcome TranslateMirageItemDetailCore(
        DrawNodeSwapper swapper,
        TooltipVerticalReflow reflow,
        List<MirageItemDetailNodeInfo> nodeInfos,
        List<nint> nodeAddresses,
        AtkUnitBase* addon,
        string sheet,
        uint rowId,
        string? englishName,
        string? englishDesc,
        TranslationStore? store,
        NativeSurfaceLookup? lookup,
        bool translateName,
        bool translateDesc,
        bool showEnglish,
        PlayerParameterContext playerContext = default,
        int? screenHeight = null)
    {
        if (addon is null)
            return MirageDetailScanOutcome.StaleOrPending;

        swapper.BindAddon(MiragePrismItemDetailAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.PruneToCollectedNodes(MiragePrismItemDetailAddon);
        nodeInfos.Clear();
        nodeAddresses.Clear();

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            nodeAddresses.Add(address);
            nodeInfos.Add(new MirageItemDetailNodeInfo(
                AtkNodeHelpers.IsNodeVisibleInTree(&node->AtkResNode),
                (node->TextFlags & TextFlags.MultiLine) != 0,
                text.Trim()));
        }

        SelectMirageItemDetailNodes(
            CollectionsMarshal.AsSpan(nodeInfos),
            englishName,
            englishDesc,
            out var titleIndex,
            out var descIndex);

        var matchedAny = false;

        if (translateName && titleIndex >= 0)
        {
            var content = Resolve(store, sheet, rowId, englishName);
            if (content is not null)
            {
                var titleNode = (AtkTextNode*)nodeAddresses[titleIndex];
                var formatted = FormatMirageItemTitle(
                    nodeInfos[titleIndex].TrimmedText,
                    content.Value.ChineseName,
                    content.Value.EnglishName,
                    showEnglish);
                swapper.SwapText(MiragePrismItemDetailAddon, titleNode, formatted, NodeFitMode.GrowSingleLine);
                matchedAny = true;
            }
        }

        if (translateDesc && descIndex >= 0 && lookup is not null
            && lookup.TryResolveItemDescription(sheet, rowId, out var descBytes, playerContext))
        {
            var descNode = (AtkTextNode*)nodeAddresses[descIndex];
            var originalDescHeight = swapper.MeasureCurrentWrappedHeight(descNode);
            var spliceResult = ItemDescriptionSplicer.Splice(
                descNode->NodeText.AsSpan(),
                englishDesc,
                descBytes,
                out var payloadBytes,
                out var compactFallbackBytes);
            if (spliceResult == ItemDescriptionSpliceResult.AlreadyTranslated)
            {
                matchedAny = true;
            }
            else
            {
                var key = $"Mirage:{sheet}:{rowId}";
                if (swapper.SwapUtf8(
                        MiragePrismItemDetailAddon,
                        descNode,
                        key,
                        payloadBytes,
                        NodeFitMode.WrapMultiLine,
                        maxWrapExtraHeight: ActionDetailLayoutPolicy.MaxExtraDescriptionHeight,
                        compactFallbackUtf8: compactFallbackBytes,
                        allowShrinkHeight: true))
                {
                    if (screenHeight.HasValue)
                        reflow.Apply(addon, descNode, originalDescHeight, descNode->Height, screenHeight.Value);
                    else
                        reflow.Apply(addon, descNode, originalDescHeight, descNode->Height);
                    matchedAny = true;
                }
            }
        }

        if (matchedAny)
            return MirageDetailScanOutcome.Matched;

        var foundTargetNode = (translateName && titleIndex >= 0) || (translateDesc && descIndex >= 0);
        return foundTargetNode
            ? MirageDetailScanOutcome.NoTranslation
            : MirageDetailScanOutcome.StaleOrPending;
    }

    /// <summary>
    /// Dynamically selects the item title and description text nodes inside
    /// <c>MiragePrismPrismItemDetail</c> by matching the authoritative English <c>Item.Name</c>
    /// and <c>Item.Description</c> strings instead of relying on hardcoded ULD node ids or casting
    /// to <c>AddonItemDetail*</c>.
    /// </summary>
    internal static void SelectMirageItemDetailNodes(
        ReadOnlySpan<MirageItemDetailNodeInfo> nodes,
        string? englishName,
        string? englishDescription,
        out int titleIndex,
        out int descriptionIndex)
    {
        titleIndex = -1;
        descriptionIndex = -1;

        var hasName = !string.IsNullOrWhiteSpace(englishName);
        var hasDesc = !string.IsNullOrWhiteSpace(englishDescription);
        var normalizedDesc = hasDesc ? WrappedTextNormalizer.NormalizeKey(englishDescription!) : string.Empty;

        for (var i = 0; i < nodes.Length; i++)
        {
            ref readonly var node = ref nodes[i];
            if (!node.IsVisible || string.IsNullOrWhiteSpace(node.TrimmedText))
                continue;

            if (titleIndex < 0 && hasName)
            {
                var coreTitle = StripItemQualityGlyphSuffix(node.TrimmedText, out _);
                if (DrawNodeWrapPolicy.MatchesActionTitle(coreTitle, englishName, null))
                {
                    titleIndex = i;
                    continue;
                }
            }

            if (descriptionIndex < 0 && hasDesc && normalizedDesc.Length > 0)
            {
                var normalizedNodeText = WrappedTextNormalizer.NormalizeKey(node.TrimmedText);
                if (MatchesDescriptionOrPrefix(normalizedNodeText, normalizedDesc)
                    || (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(node.TrimmedText, normalizedNodeText, out var softHyphenNormalized)
                        && MatchesDescriptionOrPrefix(softHyphenNormalized, normalizedDesc)))
                {
                    descriptionIndex = i;
                }
            }
        }
    }

    internal static string FormatMirageItemTitle(
        string originalNodeText,
        string chineseName,
        string englishName,
        bool showEnglish)
    {
        _ = StripItemQualityGlyphSuffix(originalNodeText, out var qualitySuffix);
        var formatted = FormatItemName(chineseName, englishName, showEnglish);
        return qualitySuffix.Length > 0 ? formatted + qualitySuffix : formatted;
    }

    internal static string StripItemQualityGlyphSuffix(string text, out string qualitySuffix)
    {
        qualitySuffix = string.Empty;
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var end = text.Length;
        while (end > 0 && (text[end - 1] == '\uE03C' || text[end - 1] == '\uE03D' || char.IsWhiteSpace(text[end - 1])))
        {
            if (text[end - 1] is '\uE03C' or '\uE03D')
            {
                var glyphStart = end - 1;
                while (glyphStart > 0 && char.IsWhiteSpace(text[glyphStart - 1]))
                    glyphStart--;
                qualitySuffix = text[glyphStart..];
                return text[..glyphStart].TrimEnd();
            }

            end--;
        }

        return text.Trim();
    }

    private static bool MatchesDescriptionOrPrefix(string normalizedNodeText, string normalizedDesc)
        => string.Equals(normalizedNodeText, normalizedDesc, StringComparison.Ordinal)
           || (normalizedNodeText.Length > normalizedDesc.Length
               && normalizedNodeText.StartsWith(normalizedDesc, StringComparison.Ordinal)
               && normalizedNodeText[normalizedDesc.Length] == ' ');

    private static uint ReadMirageHoveredItemId()
    {
        var agent = AgentMiragePrismPrismItemDetail.Instance();
        return agent is not null ? agent->ItemId : 0u;
    }

    private void RestoreItemDetailDescriptionLayout(AtkUnitBase* liveAddon = null)
    {
        if (!_itemDetailReflow.HasActiveReflow)
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ItemDetailAddon, 1);
        _itemDetailReflow.Restore(addon, _isItemDetailSwapIntact);
    }

    private void ReapplyItemDetailDescriptionLayoutIfReset(AtkUnitBase* liveAddon = null)
    {
        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ItemDetailAddon, 1);
        _itemDetailReflow.ReapplyIfReset(addon, _isItemDetailSwapIntact);
    }

    private void RestoreMirageDetailLayout(AtkUnitBase* liveAddon = null)
    {
        if (!_mirageDetailReflow.HasActiveReflow)
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(MiragePrismItemDetailAddon, 1);
        _mirageDetailReflow.Restore(addon, _isMirageDetailSwapIntact);
    }

    private void ReapplyMirageDetailLayoutIfReset(AtkUnitBase* liveAddon = null)
    {
        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(MiragePrismItemDetailAddon, 1);
        _mirageDetailReflow.ReapplyIfReset(addon, _isMirageDetailSwapIntact);
    }

    private string? GetEnglishName(string sheet, uint rowId)
    {
        if (rowId == 0)
            return null;

        if (sheet == "EventItem")
            return _dataManager.GetExcelSheet<EventItem>().GetRowOrDefault(rowId)?.Singular.ExtractText();

        return _dataManager.GetExcelSheet<Item>().GetRowOrDefault(rowId)?.Name.ExtractText();
    }

    private string? GetEnglishDescription(string sheet, uint rowId)
    {
        if (rowId == 0)
            return null;

        if (sheet == "EventItem")
            return _dataManager.GetExcelSheet<EventItemHelp>().GetRowOrDefault(rowId)?.Description.ExtractText();

        return _dataManager.GetExcelSheet<Item>().GetRowOrDefault(rowId)?.Description.ExtractText();
    }

    /// <summary>
    /// Parses the raw hovered id into its Lumina sheet and base row id. Event items keep their
    /// un-offset ids starting at <see cref="EventItemStart"/>; normal items strip HQ and
    /// collectible offsets.
    /// </summary>
    internal static (string Sheet, uint RowId)? ParseHoveredItem(ulong hoveredItem)
    {
        if (hoveredItem == 0)
            return null;

        if (hoveredItem >= EventItemStart)
            return ("EventItem", (uint)hoveredItem);

        var baseId = GetBaseItemId(hoveredItem);
        return baseId == 0 ? null : ("Item", baseId);
    }

    /// <summary>
    /// Converts the raw hovered item id to an <c>Item</c> row id. The game adds an
    /// offset to tell high-quality and collectible items apart. Event items are
    /// not offset and live in another sheet, so they return 0.
    /// </summary>
    internal static uint GetBaseItemId(ulong hoveredItem)
    {
        if (hoveredItem is 0 or >= EventItemStart)
            return 0;

        if (hoveredItem >= HighQualityOffset)
            return (uint)(hoveredItem - HighQualityOffset);

        if (hoveredItem >= CollectibleOffset)
            return (uint)(hoveredItem - CollectibleOffset);

        return (uint)hoveredItem;
    }

    /// <summary>
    /// Decides what to show for one item. Pure apart from the store lookup, so
    /// tests can call it without a game sheet. Returns null when nothing should
    /// be shown.
    /// </summary>
    /// <remarks>
    /// The row id is the primary key. The live name is only a fallback for a store
    /// built from an artifact that does not carry this row, and it supplies the
    /// English name for the bracket.
    /// </remarks>
    internal static ItemNameContent? Resolve(
        TranslationStore? store,
        uint itemId,
        string? englishName,
        FailureTrace? trace = null)
        => Resolve(store, "Item", itemId, englishName, trace);

    internal static ItemNameContent? Resolve(
        TranslationStore? store,
        string sheet,
        uint rowId,
        string? englishName,
        FailureTrace? trace = null)
    {
        if (store is null || rowId == 0)
        {
            trace?.Step("item", "no-store-or-id");
            return null;
        }

        var shownEnglish = string.IsNullOrWhiteSpace(englishName) ? string.Empty : englishName;

        if (store.TryGetNameById(sheet, rowId, out var chineseName, trace))
        {
            trace?.Step("item.id", "hit");
            return new ItemNameContent(chineseName, shownEnglish);
        }

        trace?.Step("item.id", "miss");

        if (shownEnglish.Length == 0)
        {
            trace?.Step("item", "no-name");
            return null;
        }

        if (!store.TryGetName(shownEnglish, out chineseName, trace))
        {
            trace?.Step("item.name", "miss");
            return null;
        }

        trace?.Step("item.name", "hit");
        return new ItemNameContent(chineseName, shownEnglish);
    }

    internal readonly record struct ItemNameContent(string ChineseName, string EnglishName);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        _gameGui.HoveredItemChanged -= _onHoveredItemChanged;
        AddonLifecycleRegistration.UnregisterStandard(_addonLifecycle, AddonNames, _onAddonEvent);

        _tooltipDirty = false;
        var itemDetailAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ItemDetailAddon, 1);
        var mirageAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(MiragePrismItemDetailAddon, 1);
        RestoreTooltip(itemDetailAddon);
        RestoreItemDetailDescriptionLayout(itemDetailAddon);
        RestoreMirageDetailLayout(mirageAddon);
        _swapper.ClearAddon(ItemDetailAddon, itemDetailAddon);
        _swapper.ClearAddon(MiragePrismItemDetailAddon, mirageAddon);
        _window.Hide();
    }
}
