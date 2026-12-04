using Sinophone.Display;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI;
using Sinophone.Diagnostics;

namespace Sinophone.Handlers;

/// <summary>
/// Watches the item under the mouse and shows the Chinese item name, either in the
/// item name window or in the game's own item tooltip.
/// </summary>
/// <remarks>
/// The game raises <see cref="IGameGui.HoveredItemChanged"/> when the hovered
/// item changes, so nothing is read per frame.
/// <para>
/// Native mode writes into the tooltip's name node, which the game lays out itself.
/// The handler also listens to the tooltip addon, because the hovered item can change
/// before the addon has its new text. A tooltip with no name node falls back to the
/// overlay, so the setting never shows nothing.
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class ItemNameHandler : IDisposable
{
    private const string ItemDetailAddon = "ItemDetail";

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
    private readonly ItemNameWindow _window;
    private readonly PluginLog _log;
    private readonly FailureRecorder? _failures;
    private readonly EventHandler<ulong> _onHoveredItemChanged;
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    /// <summary>The tooltip name node this handler changed, or 0 when it changed none.</summary>
    private nint _tooltipNode;

    /// <summary>
    /// Cached byte buffers and node metrics so PreDraw/PostDraw swaps run with zero allocations
    /// and zero per-frame debug logging.
    /// </summary>
    private TooltipSwap? _tooltipSwap;

    /// <summary>Lines the current tooltip name uses. Two when both languages do not fit on one.</summary>
    private int _tooltipLines = 1;

    private bool _disposed;

    public ItemNameHandler(
        IGameGui gameGui,
        IDataManager dataManager,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<TranslationStore?> getStore,
        ItemNameWindow window,
        NativeTextWriter nativeWriter,
        IPluginLog log,
        FailureRecorder? failures = null)
    {
        _gameGui = gameGui;
        _dataManager = dataManager;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getStore = getStore;
        _window = window;
        _ = nativeWriter;
        _failures = failures;
        _log = new PluginLog(log, configuration, LogCategory.ItemNames);
        _onHoveredItemChanged = OnHoveredItemChanged;
        _onAddonEvent = OnAddonEvent;

        _gameGui.HoveredItemChanged += _onHoveredItemChanged;
        _addonLifecycle.RegisterListener(AddonEvent.PostSetup, ItemDetailAddon, _onAddonEvent);
        _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, ItemDetailAddon, _onAddonEvent);
        _addonLifecycle.RegisterListener(AddonEvent.PreDraw, ItemDetailAddon, _onAddonEvent);
        _addonLifecycle.RegisterListener(AddonEvent.PostDraw, ItemDetailAddon, _onAddonEvent);
        _addonLifecycle.RegisterListener(AddonEvent.PostHide, ItemDetailAddon, _onAddonEvent);
        _addonLifecycle.RegisterListener(AddonEvent.PreFinalize, ItemDetailAddon, _onAddonEvent);
    }

    /// <summary>Re-reads the hovered item. Call after a settings or store change.</summary>
    public void Refresh()
    {
        if (_disposed)
            return;

        TryShow(_gameGui.HoveredItem);
    }

    private void OnHoveredItemChanged(object? sender, ulong itemId)
    {
        if (_disposed)
            return;

        TryShow(itemId);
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

        if (eventType == AddonEvent.PreDraw)
        {
            TryReapplyTooltip();
            return;
        }

        if (eventType == AddonEvent.PostDraw)
        {
            // Restore the original English text after drawing so other plugins reading the
            // tooltip between frames always see the game's own item name.
            TryRestoreAfterDraw();
            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PreFinalize)
        {
            ForgetTooltip();
            return;
        }

        TryShow(_gameGui.HoveredItem);
    }

    /// <summary>
    /// Runs one item update and never throws. This is a hook callback, so a throw would
    /// reach the game's frame. A failed read leaves the English name and hides nothing.
    /// </summary>
    private void TryShow(ulong hoveredItem)
        => HookGuard.Run(_log, "Item name", () => Show(hoveredItem));

    /// <summary>The per-frame reapply, wrapped so a throw cannot reach the game's frame.</summary>
    private void TryReapplyTooltip()
        => HookGuard.Run(_log, "Item name", ReapplyTooltip);

    /// <summary>The post-draw restore, wrapped so a throw cannot reach the game's frame.</summary>
    private void TryRestoreAfterDraw()
        => HookGuard.Run(_log, "Item name", RestoreAfterDraw);

    /// <summary>
    /// Writes the pending Chinese name back before draw. Restored English nodes on PostDraw
    /// let other plugins read the original name between frames while the user still sees Chinese.
    /// </summary>
    private void ReapplyTooltip()
    {
        if (_tooltipNode == 0
            || _tooltipSwap is not { } swap
            || !_configuration.Enabled
            || NativeUiPolicy.ModeFor(_configuration, TranslationSurface.Items) != DisplayMode.InGameText)
        {
            return;
        }

        // The tooltip can replace its name node while it is open. Writing the old address
        // would touch another addon's memory.
        if (CurrentNameNode() != _tooltipNode)
        {
            ForgetTooltip();
            return;
        }

        ApplySwap((AtkTextNode*)_tooltipNode, swap);
    }

    private void RestoreAfterDraw()
    {
        if (_tooltipNode == 0 || _tooltipSwap is not { } swap)
            return;

        if (CurrentNameNode() == _tooltipNode)
            RestoreSwap((AtkTextNode*)_tooltipNode, swap);
        else
            ForgetTooltip();
    }

    private void Show(ulong hoveredItem)
    {
        var mode = NativeUiPolicy.ModeFor(_configuration, TranslationSurface.Items);
        if (!_configuration.Enabled || mode is DisplayMode.Off or DisplayMode.NativePage)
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

        if (mode == DisplayMode.InGameText && TryWriteTooltip(content.Value))
        {
            _window.Hide();
            return;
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

    /// <summary>
    /// Writes the name into the tooltip's own name node. Returns false when the addon
    /// or the node is missing, so the caller can show the overlay instead.
    /// </summary>
    private bool TryWriteTooltip(ItemNameContent content)
    {
        var node = CurrentNameNode();
        if (node == 0)
        {
            _log.Debug("Native item name: {Addon} has no name node.", ItemDetailAddon);
            return false;
        }

        if (_tooltipNode != 0 && _tooltipNode != node)
        {
            _tooltipNode = 0;
            _tooltipSwap = null;
        }

        var nameNode = (AtkTextNode*)node;
        if (nameNode is null)
            return false;

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Items).ShowEnglish;
        var text = FormatItemName(content.ChineseName, content.EnglishName, showEnglish);
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var (textWidth, _) = AtkTextMeasure.Measure(nameNode, text);
        var available = AvailableWidth(nameNode);

        // The tooltip is not wide enough for both languages on one line, so the
        // English name goes on a second line instead of running past the window.
        _tooltipLines = available > 0 && textWidth > available ? 2 : 1;
        if (_tooltipLines == 2)
            text = FormatItemName(content.ChineseName, content.EnglishName, showEnglish, twoLines: true);

        if (_tooltipNode == node && _tooltipSwap is { } existing)
        {
            if (string.Equals(existing.ChineseText, text, StringComparison.Ordinal)
                && nameNode->NodeText.AsSpan().SequenceEqual(existing.ChineseBytes))
            {
                ApplySwap(nameNode, existing);
                return true;
            }

            if (nameNode->NodeText.AsSpan().SequenceEqual(existing.ChineseBytes))
                RestoreSwap(nameNode, existing);
        }

        var originalUtf8 = CopyNullTerminated(nameNode->NodeText.AsSpan());
        var originalFlags = nameNode->TextFlags;
        var originalWidth = nameNode->Width;
        var originalHeight = nameNode->Height;
        var chineseUtf8 = ToNullTerminatedUtf8(text);

        nameNode->SetText(chineseUtf8);
        nameNode->ResizeNodeForCurrentText();
        nameNode->TextFlags = originalFlags & ~(TextFlags.WordWrap | TextFlags.Ellipsis);

        ushort measuredWidth = 0;
        ushort measuredHeight = 0;
        nameNode->GetTextDrawSize(&measuredWidth, &measuredHeight);
        var fittedWidth = measuredWidth > originalWidth ? measuredWidth : originalWidth;
        nameNode->Width = fittedWidth;
        nameNode->Height = originalHeight;

        _tooltipNode = node;
        _tooltipSwap = new TooltipSwap(
            text,
            originalUtf8,
            chineseUtf8,
            originalFlags,
            originalWidth,
            originalHeight,
            fittedWidth);

        _log.Debug(
            "Native item name: {English} -> {Text} (node at {X},{Y} {Width}x{Height}, flags {Flags}, {Lines} line(s), {Available} px).",
            content.EnglishName, text, nameNode->X, nameNode->Y, nameNode->Width,
            nameNode->Height, nameNode->TextFlags, _tooltipLines, available);
        return true;
    }

    private static void ApplySwap(AtkTextNode* node, TooltipSwap swap)
    {
        if (node is null)
            return;

        if (!node->NodeText.AsSpan().SequenceEqual(swap.ChineseBytes))
        {
            node->SetText(swap.ChineseUtf8);
            node->ResizeNodeForCurrentText();
        }

        node->TextFlags = swap.OriginalFlags & ~(TextFlags.WordWrap | TextFlags.Ellipsis);
        node->Width = swap.FittedWidth;
        node->Height = swap.OriginalHeight;
    }

    private static void RestoreSwap(AtkTextNode* node, TooltipSwap swap)
    {
        if (node is null || !node->NodeText.AsSpan().SequenceEqual(swap.ChineseBytes))
            return;

        node->TextFlags = swap.OriginalFlags;
        node->Width = swap.OriginalWidth;
        node->Height = swap.OriginalHeight;
        node->SetText(swap.OriginalUtf8);
    }

    private static byte[] ToNullTerminatedUtf8(string text)
    {
        var count = Encoding.UTF8.GetByteCount(text);
        var bytes = new byte[count + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    private static byte[] CopyNullTerminated(ReadOnlySpan<byte> span)
    {
        var bytes = new byte[span.Length + 1];
        span.CopyTo(bytes);
        return bytes;
    }

    private sealed record TooltipSwap(
        string ChineseText,
        byte[] OriginalUtf8,
        byte[] ChineseUtf8,
        TextFlags OriginalFlags,
        ushort OriginalWidth,
        ushort OriginalHeight,
        ushort FittedWidth)
    {
        public ReadOnlySpan<byte> ChineseBytes => ChineseUtf8.AsSpan(0, ChineseUtf8.Length - 1);
    }

    /// <summary>
    /// Width the tooltip gives the name, or 0 when the addon is not up yet. The name
    /// starts after the icon, so the space is what is left of the window from there.
    /// </summary>
    private ushort AvailableWidth(AtkTextNode* node)
    {
        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ItemDetailAddon, 1);
        if (addon is null || addon->RootNode is null)
            return 0;

        var available = (int)addon->RootNode->Width - node->X - NameRightMargin;
        return available <= 0 ? (ushort)0 : (ushort)available;
    }

    /// <summary>Puts the game's own item name back into the tooltip.</summary>
    private void RestoreTooltip()
    {
        if (_tooltipNode == 0)
            return;

        // The addon may have closed, and the freed node may hold another addon's
        // text now. Only write when the tooltip still points at the node we changed.
        if (_tooltipSwap is { } swap && CurrentNameNode() == _tooltipNode)
            RestoreSwap((AtkTextNode*)_tooltipNode, swap);

        _tooltipNode = 0;
        _tooltipSwap = null;
    }

    /// <summary>Drops the saved name without writing it back, for a tooltip that closed.</summary>
    private void ForgetTooltip()
    {
        _tooltipNode = 0;
        _tooltipSwap = null;
    }

    private nint CurrentNameNode()
    {
        var addon = (AddonItemDetail*)_gameGui.GetAddonByName<AtkUnitBase>(ItemDetailAddon, 1);
        if (addon is null || addon->ItemNameText is null)
            return 0;

        return (nint)addon->ItemNameText;
    }

    /// <summary>
    /// Builds the name to show. The tooltip normally draws one line, so the English name
    /// follows the Chinese name in brackets, the same shape the nameplates use. When the
    /// two names do not fit on one line, the English name moves to the second line.
    /// </summary>
    internal static string FormatItemName(
        string chineseName,
        string englishName,
        bool showEnglish,
        bool twoLines = false)
    {
        if (!showEnglish || string.IsNullOrWhiteSpace(englishName))
            return chineseName;

        return twoLines
            ? $"{chineseName}\n({englishName})"
            : $"{chineseName} ({englishName})";
    }

    private string? GetEnglishName(string sheet, uint rowId)
    {
        if (rowId == 0)
            return null;

        if (sheet == "EventItem")
            return _dataManager.GetExcelSheet<EventItem>().GetRowOrDefault(rowId)?.Singular.ExtractText();

        return _dataManager.GetExcelSheet<Item>().GetRowOrDefault(rowId)?.Name.ExtractText();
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
        _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, ItemDetailAddon, _onAddonEvent);
        _addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, ItemDetailAddon, _onAddonEvent);
        _addonLifecycle.UnregisterListener(AddonEvent.PreDraw, ItemDetailAddon, _onAddonEvent);
        _addonLifecycle.UnregisterListener(AddonEvent.PostDraw, ItemDetailAddon, _onAddonEvent);
        _addonLifecycle.UnregisterListener(AddonEvent.PostHide, ItemDetailAddon, _onAddonEvent);
        _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, ItemDetailAddon, _onAddonEvent);

        RestoreTooltip();
        _window.Hide();
    }
}
