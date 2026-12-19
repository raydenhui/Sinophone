using Dalamud.Game.Gui;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel.Sheets;
using Sinophone.Display;

namespace Sinophone.Handlers;

/// <summary>
/// Translates hovered actions, traits, main commands, status tooltips, and the ActionMenu in
/// compatible native (<c>InGameText</c>) mode while restoring original English after every draw.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class ActionStatusHandler : IDisposable
{
    private const string ActionDetailAddon = "ActionDetail";
    private const string TooltipAddon = "Tooltip";
    private const string ActionMenuAddon = "ActionMenu";

    private static readonly string[] AddonNames =
    [
        ActionDetailAddon,
        TooltipAddon,
        ActionMenuAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IDataManager _dataManager;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly TooltipVerticalReflow _actionDetailReflow = new();
    private readonly List<ActionDetailNodeInfo> _detailNodeInfos = [];
    private readonly List<nint> _detailNodeAddresses = [];
    private readonly EventHandler<HoveredAction> _onHoveredActionChanged;
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private HoveredAction? _lastHovered;
    private (DetailKind Kind, uint ActionId, uint BaseActionId) _lastTranslatedHoverKey;
    private ulong _actionMenuFingerprint;
    private long _lastActionMenuFingerprintTickMs;
    private bool _disposed;

    public ActionStatusHandler(
        IGameGui gameGui,
        IDataManager dataManager,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<NativeSurfaceLookup?> getLookup,
        IPluginLog log)
    {
        _gameGui = gameGui;
        _dataManager = dataManager;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getLookup = getLookup;
        _log = new PluginLog(log, configuration, LogCategory.Plugin);
        _onHoveredActionChanged = OnHoveredActionChanged;
        _onAddonEvent = OnAddonEvent;

        _gameGui.HoveredActionChanged += _onHoveredActionChanged;
        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Action/Status refresh", () =>
        {
            if (!IsEnabled())
            {
                RestoreAll();
                return;
            }

            _lastTranslatedHoverKey = default;
            ResetActionMenuTracking();
            var actionDetailAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
            var tooltipAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(TooltipAddon, 1);
            var actionMenuAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionMenuAddon, 1);

            RestoreActionDetailLayout(actionDetailAddon);
            _swapper.ClearAddon(ActionDetailAddon, actionDetailAddon);
            _swapper.ClearAddon(TooltipAddon, tooltipAddon);
            _swapper.ClearAddon(ActionMenuAddon, actionMenuAddon);

            if (IsActionEnabled())
                _swapper.MarkDirty(ActionDetailAddon);
            if (IsStatusEnabled())
                _swapper.MarkDirty(TooltipAddon);
            if (IsActionNameEnabled())
                _swapper.MarkDirty(ActionMenuAddon);
        });
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        _lastTranslatedHoverKey = default;
        ResetActionMenuTracking();
        var actionDetailAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        RestoreActionDetailLayout(actionDetailAddon);
        _swapper.ClearAddon(ActionDetailAddon, actionDetailAddon);
        _swapper.ClearAddon(TooltipAddon, (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(TooltipAddon, 1));
        _swapper.ClearAddon(ActionMenuAddon, (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionMenuAddon, 1));
    }

    private bool IsActionNameEnabled()
        => _configuration.Enabled
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.Actions) == DisplayMode.InGameText;

    private bool IsActionDescriptionEnabled()
        => _configuration.Enabled
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.ActionDescriptions) == DisplayMode.InGameText;

    private bool IsStatusNameEnabled()
        => _configuration.Enabled
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.StatusNames) == DisplayMode.InGameText;

    private bool IsStatusDescriptionEnabled()
        => _configuration.Enabled
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.StatusDescriptions) == DisplayMode.InGameText;

    private bool IsActionEnabled()
        => IsActionNameEnabled() || IsActionDescriptionEnabled();

    private bool IsStatusEnabled()
        => IsStatusNameEnabled() || IsStatusDescriptionEnabled();

    private bool IsEnabled()
        => IsActionEnabled() || IsStatusEnabled();

    private void OnHoveredActionChanged(object? sender, HoveredAction hovered)
    {
        if (_disposed)
            return;

        _lastHovered = hovered;

        HookGuard.Run(_log, "Action detail", () =>
        {
            if (!IsActionEnabled())
            {
                var liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
                RestoreActionDetailLayout(liveAddon);
                _swapper.ClearAddon(ActionDetailAddon, liveAddon);
                return;
            }

            _swapper.MarkDirty(ActionDetailAddon);
        });
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        // Value-tuple + static lambda keeps PreDraw allocation-free.
        HookGuard.Run(
            _log,
            "Action/Status native",
            (Self: this, EventType: eventType, Args: args),
            static state => state.Self.HandleAddonEvent(state.EventType, state.Args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;
        var liveAddon = args.GetAddonPointer<AtkUnitBase>();

        if (eventType == AddonEvent.PreDraw)
        {
            if (liveAddon is null)
                liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);

            if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
            {
                if (!IsActionEnabled())
                {
                    RestoreActionDetailLayout(liveAddon);
                    _swapper.ClearAddon(ActionDetailAddon, liveAddon);
                    return;
                }

                var live = _gameGui.HoveredAction;
                var hovered = live.DetailKind != DetailKind.None ? live : _lastHovered;
                var hoverKey = hovered is not null
                    ? (hovered.DetailKind, hovered.ActionId, hovered.BaseActionId)
                    : default;

                var changedByGame = _swapper.SyncForDraw(ActionDetailAddon, liveAddon);
                if (hoverKey != _lastTranslatedHoverKey
                    || changedByGame
                    || _swapper.IsDirty(ActionDetailAddon)
                    || (hoverKey.Item1 != DetailKind.None && _swapper.ShouldRetryEmptyScan(ActionDetailAddon, 100)))
                {
                    RestoreActionDetailLayout(liveAddon);
                    _swapper.ClearAddon(ActionDetailAddon, liveAddon);
                    TranslateActionDetail(hovered, liveAddon);
                }
                else
                {
                    ReapplyActionDetailLayoutIfReset(liveAddon);
                }

                return;
            }

            var isTooltip = string.Equals(addonName, TooltipAddon, StringComparison.Ordinal);
            if (isTooltip ? !IsStatusEnabled() : !IsActionNameEnabled())
            {
                _swapper.ClearAddon(addonName, liveAddon);
                if (!isTooltip)
                    ResetActionMenuTracking();
                return;
            }

            if (!isTooltip && liveAddon is not null && liveAddon->IsVisible && !_swapper.IsDirty(addonName))
            {
                var now = Environment.TickCount64;
                if (now - _lastActionMenuFingerprintTickMs >= 150)
                {
                    _lastActionMenuFingerprintTickMs = now;
                    var fp = _swapper.ComputeVisibleTextFingerprint(liveAddon, includeListRenderers: true);
                    if (fp != _actionMenuFingerprint)
                        _swapper.MarkDirty(addonName);
                }
            }

            var otherChanged = _swapper.SyncForDraw(addonName, liveAddon);
            if (otherChanged
                || _swapper.IsDirty(addonName)
                || _swapper.ShouldRetryEmptyScan(addonName, 250))
            {
                _swapper.ClearAddon(addonName, liveAddon);
                TranslateAddon(addonName, liveAddon);
            }

            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose)
        {
            if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
            {
                RestoreActionDetailLayout(liveAddon);
                _lastTranslatedHoverKey = default;
            }
            else if (string.Equals(addonName, ActionMenuAddon, StringComparison.Ordinal))
            {
                ResetActionMenuTracking();
            }

            _swapper.ClearAddon(addonName, liveAddon);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
            {
                DropActionDetailLayout();
                _lastTranslatedHoverKey = default;
            }
            else if (string.Equals(addonName, ActionMenuAddon, StringComparison.Ordinal))
            {
                ResetActionMenuTracking();
            }

            _swapper.DropAddon(addonName);
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private void ResetActionMenuTracking()
    {
        _actionMenuFingerprint = 0;
        _lastActionMenuFingerprintTickMs = 0;
    }

    private void TranslateAddon(string addonName, AtkUnitBase* liveAddon = null)
    {
        if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
        {
            var live = _gameGui.HoveredAction;
            TranslateActionDetail(live.DetailKind != DetailKind.None ? live : _lastHovered, liveAddon);
            return;
        }

        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        if (addon is null || !addon->IsVisible)
            return;

        var isTooltip = string.Equals(addonName, TooltipAddon, StringComparison.Ordinal);
        var translateNames = isTooltip ? IsStatusNameEnabled() : IsActionNameEnabled();
        var translateDescriptions = isTooltip && IsStatusDescriptionEnabled();

        if (!translateNames && !translateDescriptions)
        {
            _swapper.MarkScanned(addonName, clearDirty: true);
            return;
        }

        var showEnglish = _configuration.SurfaceSettingsFor(
            isTooltip ? TranslationSurface.StatusNames : TranslationSurface.Actions).ShowEnglish;

        var scannedNodes = isTooltip
            ? TranslateStatusTooltipCore(_swapper, addon, lookup, translateNames, translateDescriptions, showEnglish)
            : TranslateActionMenuCore(_swapper, addon, lookup, showEnglish);

        _swapper.MarkScanned(addonName, clearDirty: scannedNodes > 0);
        if (!isTooltip)
        {
            _actionMenuFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastActionMenuFingerprintTickMs = Environment.TickCount64;
        }
    }

    internal static int TranslateStatusTooltipCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        NativeSurfaceLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish)
    {
        if (addon is null)
            return 0;

        swapper.BindAddon(TooltipAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.PruneToCollectedNodes(TooltipAddon);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

            var text = SeStringNodeText.DecodeSeStringPlainText(rawSpan);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (lookup.TryResolveStatusTooltip(text, translateNames, translateDescriptions, showEnglish, out var translated))
            {
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.GrowSingleLine;
                if (SeStringNodeText.HasSeStringMacros(rawSpan) && translated.IndexOfAny(['\r', '\n']) >= 0)
                {
                    swapper.SwapUtf8(
                        TooltipAddon,
                        node,
                        translated,
                        SeStringNodeText.EncodeSeStringWithNewLines(translated),
                        fitMode,
                        maxWrapExtraHeight: 48);
                }
                else
                {
                    swapper.SwapText(TooltipAddon, node, translated, fitMode, maxWrapExtraHeight: 48);
                }
            }
        }

        return nodes.Count;
    }

    /// <summary>
    /// Discovers <c>ActionMenu</c> text and list-renderer nodes without casting to high-offset
    /// <c>AddonActionMenu*</c> fields, and keeps persistent reused rows on
    /// <see cref="NodeFitMode.PreserveLayout"/> with <see cref="TextFitter"/> trimming.
    /// </summary>
    internal static int TranslateActionMenuCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        NativeSurfaceLookup lookup,
        bool showEnglish)
    {
        if (addon is null)
            return 0;

        swapper.BindAddon(ActionMenuAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(ActionMenuAddon);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if ((node->AtkResNode.NodeFlags & NodeFlags.Visible) == 0)
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (lookup.TryResolveActionName(text, showEnglish, out var actionText))
            {
                var maxWidth = swapper.GetColumnMaxWidth(ActionMenuAddon, node);
                var fittedText = maxWidth >= 80
                    ? TextFitter.TruncateToFit(
                        actionText,
                        maxWidth,
                        candidate => swapper.MeasureText(node, candidate).Width)
                    : actionText;
                swapper.SwapUtf8(
                    ActionMenuAddon,
                    node,
                    actionText,
                    DrawNodeSwapper.ToNullTerminatedUtf8(fittedText),
                    NodeFitMode.PreserveLayout);
            }
        }

        return nodes.Count;
    }

    private void TranslateActionDetail(HoveredAction? hovered, AtkUnitBase* liveAddon = null)
    {
        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        if (addon is null || !addon->IsVisible)
            return;

        if (hovered is null || hovered.DetailKind == DetailKind.None)
            return;

        var (englishPrimary, englishSecondary) = ReadEnglishHoveredNames(hovered);
        if (string.IsNullOrWhiteSpace(englishPrimary) && string.IsNullOrWhiteSpace(englishSecondary))
        {
            _lastTranslatedHoverKey = (hovered.DetailKind, hovered.ActionId, hovered.BaseActionId);
            _swapper.MarkScanned(ActionDetailAddon, clearDirty: true);
            return;
        }

        var playerContext = ReadPlayerParameterContext();
        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Actions).ShowEnglish;
        var translateNames = IsActionNameEnabled();
        var translateDescriptions = IsActionDescriptionEnabled();

        var outcome = TranslateActionDetailCore(
            _swapper,
            _actionDetailReflow,
            _detailNodeInfos,
            _detailNodeAddresses,
            addon,
            hovered.DetailKind,
            hovered.ActionId,
            hovered.BaseActionId,
            englishPrimary,
            englishSecondary,
            lookup,
            playerContext,
            translateNames,
            translateDescriptions,
            showEnglish,
            out var reflowOrigH,
            out var reflowFitH,
            out var reflowDelta);

        if (reflowOrigH > 0)
        {
            _log.Debug(
                "ActionDetail reflow for action {ActionId}: desc {OrigH}->{FitH}, delta={Delta}, rootH={RootH}, children={ChildCount}",
                hovered.ActionId,
                reflowOrigH,
                reflowFitH,
                reflowDelta,
                addon->RootNode is not null ? addon->RootNode->Height : 0,
                _actionDetailReflow.LastChildCount);
        }

        // If the addon hasn't updated its text nodes for this hover yet, keep Dirty true so the
        // next PreDraw retries instead of caching an empty or stale result.
        if (outcome != ActionDetailScanOutcome.StaleOrPending)
        {
            _lastTranslatedHoverKey = (hovered.DetailKind, hovered.ActionId, hovered.BaseActionId);
            _swapper.MarkScanned(ActionDetailAddon, clearDirty: true);
        }
        else
        {
            _swapper.MarkScanned(ActionDetailAddon, clearDirty: false);
        }
    }

    internal enum ActionDetailScanOutcome
    {
        StaleOrPending,
        NoTranslation,
        Matched,
    }

    internal static ActionDetailScanOutcome TranslateActionDetailCore(
        DrawNodeSwapper swapper,
        TooltipVerticalReflow reflow,
        List<ActionDetailNodeInfo> detailNodeInfos,
        List<nint> detailNodeAddresses,
        AtkUnitBase* addon,
        DetailKind detailKind,
        uint actionId,
        uint baseActionId,
        string? englishPrimary,
        string? englishSecondary,
        NativeSurfaceLookup lookup,
        PlayerParameterContext playerContext,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        out ushort reflowOrigHeight,
        out ushort reflowFitHeight,
        out int reflowDelta,
        int? screenHeight = null)
    {
        reflowOrigHeight = 0;
        reflowFitHeight = 0;
        reflowDelta = 0;

        if (addon is null)
            return ActionDetailScanOutcome.StaleOrPending;

        swapper.BindAddon(ActionDetailAddon, addon);

        AtkTextNode* titleCandidate = null;
        string? titleMatchedText = null;
        var titleById = FindTextNodeById(addon, DrawNodeWrapPolicy.ActionDetailTitleNodeId);
        var titleByIdText = string.Empty;
        var titleByIdHasText = false;
        if (titleById is not null && IsNodeVisibleInTree(&titleById->AtkResNode))
        {
            var rawTitleText = SeStringNodeText.ReadNodePlainText(titleById);
            if (!string.IsNullOrWhiteSpace(rawTitleText))
            {
                titleByIdText = rawTitleText.Trim();
                titleByIdHasText = true;
                if (MatchesAnyTitle(titleByIdText, englishPrimary, englishSecondary))
                {
                    titleCandidate = titleById;
                    titleMatchedText = titleByIdText;
                }
            }
        }

        AtkTextNode* descriptionCandidate = null;
        var descById = FindTextNodeById(addon, DrawNodeWrapPolicy.ActionDetailDescriptionNodeId);
        if (descById is not null
            && descById != titleCandidate
            && IsNodeVisibleInTree(&descById->AtkResNode)
            && !string.IsNullOrWhiteSpace(SeStringNodeText.ReadNodePlainText(descById)))
        {
            descriptionCandidate = descById;
        }

        if (titleCandidate is null || descriptionCandidate is null)
        {
            var nodes = swapper.CollectTextNodes(addon);
            detailNodeInfos.Clear();
            detailNodeAddresses.Clear();

            foreach (var address in nodes)
            {
                var node = (AtkTextNode*)address;
                var visible = IsNodeVisibleInTree(&node->AtkResNode);
                var text = SeStringNodeText.ReadNodePlainText(node);
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                var trimmed = text.Trim();
                if (titleById is null && node->AtkResNode.NodeId == DrawNodeWrapPolicy.ActionDetailTitleNodeId && visible)
                {
                    titleById = node;
                    titleByIdText = trimmed;
                    titleByIdHasText = true;
                }

                var isTitle = node == titleCandidate;
                if (titleCandidate is null && visible && MatchesAnyTitle(trimmed, englishPrimary, englishSecondary))
                {
                    titleCandidate = node;
                    titleMatchedText = trimmed;
                    isTitle = true;
                }

                if (descriptionCandidate is null)
                {
                    detailNodeAddresses.Add(address);
                    detailNodeInfos.Add(new ActionDetailNodeInfo(
                        node->AtkResNode.NodeId,
                        visible,
                        (node->TextFlags & TextFlags.MultiLine) != 0,
                        isTitle,
                        trimmed));
                }
            }

            if (descriptionCandidate is null && detailNodeInfos.Count > 0)
            {
                var selected = DrawNodeWrapPolicy.SelectActionDetailDescriptionIndex(
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(detailNodeInfos),
                    IsMetadataLabel);
                if (selected >= 0)
                    descriptionCandidate = (AtkTextNode*)detailNodeAddresses[selected];
            }

            if (titleCandidate is not null)
                swapper.AddNode(titleCandidate);
            if (descriptionCandidate is not null)
                swapper.AddNode(descriptionCandidate);
            swapper.PruneToCollectedNodes(ActionDetailAddon);
        }
        else
        {
            swapper.CollectTextNodesFrom(null);
            swapper.AddNode(titleCandidate);
            swapper.AddNode(descriptionCandidate);
            swapper.PruneToCollectedNodes(ActionDetailAddon);
        }

        if (!lookup.TryResolveHoveredAction(
                detailKind,
                actionId,
                baseActionId,
                titleMatchedText ?? englishPrimary ?? englishSecondary,
                showEnglish,
                out var resolved,
                playerContext))
        {
            return ActionDetailScanOutcome.NoTranslation;
        }

        // Guard against stale _lastHovered: when node 5 is visible and holds a different action's
        // title (neither the hovered action's English name nor its Chinese/bilingual name in mixed
        // NativePage+InGameText mode), never overwrite node 19 with the wrong action's description.
        if (titleByIdHasText && titleCandidate is null)
        {
            var chineseOnlyName = lookup.TryResolveHoveredAction(
                detailKind,
                actionId,
                baseActionId,
                englishPrimary ?? englishSecondary,
                showEnglish: false,
                out var cnOnly,
                playerContext)
                ? cnOnly.FormattedName
                : null;
            if (!MatchesAnyTitle(titleByIdText, resolved.FormattedName, chineseOnlyName))
                return ActionDetailScanOutcome.StaleOrPending;
        }

        if (translateNames && titleCandidate is not null)
        {
            if (titleCandidate == titleById
                && DrawNodeWrapPolicy.TryRepairNarrowActionDetailTitleSize(
                    titleCandidate->Width,
                    titleCandidate->Height,
                    titleCandidate->X,
                    titleCandidate->ParentNode is not null ? titleCandidate->ParentNode->Width : 0f,
                    out var repairedWidth,
                    out var repairedHeight))
            {
                titleCandidate->Width = repairedWidth;
                titleCandidate->Height = repairedHeight;
            }

            swapper.SwapText(ActionDetailAddon, titleCandidate, resolved.FormattedName, NodeFitMode.GrowSingleLine);
        }

        if (translateDescriptions && descriptionCandidate is not null && resolved.EncodedDescriptionUtf8 is { } descBytes)
        {
            var key = $"{detailKind}:{actionId}:{baseActionId}:{playerContext.ClassJobId}:{playerContext.EffectiveLevel}";
            var originalDescHeight = swapper.MeasureCurrentWrappedHeight(descriptionCandidate);
            var payloadBytes = SeStringNodeText.HasSeStringMacros(descriptionCandidate->NodeText.AsSpan())
                ? SeStringNodeText.EnsureSeStringNewLines(descBytes)
                : descBytes;
            if (swapper.SwapUtf8(
                    ActionDetailAddon,
                    descriptionCandidate,
                    key,
                    payloadBytes,
                    NodeFitMode.WrapMultiLine,
                    maxWrapExtraHeight: ActionDetailLayoutPolicy.MaxExtraDescriptionHeight,
                    compactFallbackUtf8: SeStringCompact.CollapseNewLines(payloadBytes),
                    allowShrinkHeight: true))
            {
                reflowOrigHeight = originalDescHeight;
                reflowFitHeight = descriptionCandidate->Height;
                reflowDelta = screenHeight.HasValue
                    ? reflow.Apply(addon, descriptionCandidate, originalDescHeight, descriptionCandidate->Height, screenHeight.Value)
                    : reflow.Apply(addon, descriptionCandidate, originalDescHeight, descriptionCandidate->Height);
            }
        }

        var matchedAnything = (translateNames && titleCandidate is not null)
                              || (translateDescriptions && descriptionCandidate is not null)
                              || (translateDescriptions && resolved.EncodedDescriptionUtf8 is null && titleCandidate is not null);
        return matchedAnything ? ActionDetailScanOutcome.Matched : ActionDetailScanOutcome.StaleOrPending;
    }

    private static AtkTextNode* FindTextNodeById(AtkUnitBase* addon, uint nodeId)
    {
        if (addon is null || addon->UldManager.NodeList is null)
            return null;

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var candidate = addon->UldManager.NodeList[i];
            if (candidate is not null && candidate->NodeId == nodeId && candidate->Type == NodeType.Text)
                return (AtkTextNode*)candidate;
        }

        return null;
    }

    private static bool IsNodeVisibleInTree(AtkResNode* node)
    {
        if (node is null)
            return false;

        var current = node;
        for (var depth = 0; depth < 16 && current is not null; depth++)
        {
            if ((current->NodeFlags & NodeFlags.Visible) == 0)
                return false;
            current = current->ParentNode;
        }

        return true;
    }

    private static PlayerParameterContext ReadPlayerParameterContext()
    {
        var uiState = UIState.Instance();
        if (uiState is null)
            return default;

        ref readonly var playerState = ref uiState->PlayerState;
        var actual = playerState.CurrentLevel > 0 ? playerState.CurrentLevel : 1;
        var effective = playerState.IsLevelSynced && playerState.SyncedLevel > 0
            ? playerState.SyncedLevel
            : actual;
        return new PlayerParameterContext(playerState.CurrentClassJobId, actual, effective);
    }

    private static bool MatchesAnyTitle(string trimmedNodeText, string? primary, string? secondary)
        => DrawNodeWrapPolicy.MatchesActionTitle(trimmedNodeText, primary, secondary);

    private static bool IsMetadataLabel(string trimmed)
        => trimmed.StartsWith("Cast", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Recast", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Range", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Radius", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Acquired", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Affinity", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("MP Cost", StringComparison.OrdinalIgnoreCase);

    private (string? Primary, string? Secondary) ReadEnglishHoveredNames(HoveredAction hovered)
    {
        return hovered.DetailKind switch
        {
            DetailKind.Action or DetailKind.PhantomAction => ReadSheetNames(
                _dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.GeneralAction => ReadSheetNames(
                _dataManager.GetExcelSheet<GeneralAction>(), hovered.BaseActionId, hovered.ActionId, static r => r.Name.ExtractText()),
            DetailKind.BuddyOrder or DetailKind.BuddyAction => ReadSheetNames(
                _dataManager.GetExcelSheet<BuddyAction>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.Trait => ReadSheetNames(
                _dataManager.GetExcelSheet<Trait>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.MainCommand => ReadSheetNames(
                _dataManager.GetExcelSheet<MainCommand>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.CraftingAction => ReadSheetNames(
                _dataManager.GetExcelSheet<CraftAction>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.ExtraCommand => ReadSheetNames(
                _dataManager.GetExcelSheet<ExtraCommand>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.CompanyAction => ReadSheetNames(
                _dataManager.GetExcelSheet<CompanyAction>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.PetOrder => ReadSheetNames(
                _dataManager.GetExcelSheet<PetAction>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.ActionComboRoute => ReadSheetNames(
                _dataManager.GetExcelSheet<ActionComboRoute>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.PvPSelectTrait => ReadSheetNames(
                _dataManager.GetExcelSheet<PvPSelectTrait>(), hovered.ActionId, hovered.BaseActionId, static r => r.Effect.ExtractText()),
            DetailKind.BgcArmyAction => ReadSheetNames(
                _dataManager.GetExcelSheet<BgcArmyAction>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.Perform => ReadSheetNames(
                _dataManager.GetExcelSheet<Perform>(), hovered.ActionId, hovered.BaseActionId, static r => r.Instrument.ExtractText()),
            DetailKind.MKDTrait => ReadSheetNames(
                _dataManager.GetExcelSheet<MKDTrait>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            _ => default,
        };
    }

    private static (string? Primary, string? Secondary) ReadSheetNames<T>(
        ExcelSheet<T>? sheet,
        uint primaryId,
        uint secondaryId,
        Func<T, string> selector)
        where T : struct, IExcelRow<T>
    {
        if (sheet is null)
            return default;

        string? first = null;
        if (primaryId != 0 && sheet.GetRowOrDefault(primaryId) is { } r1)
        {
            var value = selector(r1);
            if (!string.IsNullOrWhiteSpace(value))
                first = value;
        }

        string? second = null;
        if (secondaryId != 0 && secondaryId != primaryId && sheet.GetRowOrDefault(secondaryId) is { } r2)
        {
            var value = selector(r2);
            if (!string.IsNullOrWhiteSpace(value))
                second = value;
        }

        return first is not null ? (first, second) : (second, null);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _gameGui.HoveredActionChanged -= _onHoveredActionChanged;
        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }

        var actionDetailAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        RestoreActionDetailLayout(actionDetailAddon);
        _swapper.ClearAddon(ActionDetailAddon, actionDetailAddon);
        _swapper.ClearAddon(TooltipAddon, (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(TooltipAddon, 1));
        _swapper.ClearAddon(ActionMenuAddon, (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionMenuAddon, 1));
    }

    private void RestoreActionDetailLayout(AtkUnitBase* liveAddon = null)
    {
        if (!_actionDetailReflow.HasActiveReflow)
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        _actionDetailReflow.Restore(addon, node => _swapper.HasIntactSwap(ActionDetailAddon, node));
    }

    private void ReapplyActionDetailLayoutIfReset(AtkUnitBase* liveAddon = null)
    {
        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        _actionDetailReflow.ReapplyIfReset(addon, node => _swapper.HasIntactSwap(ActionDetailAddon, node));
    }

    private void DropActionDetailLayout()
        => _actionDetailReflow.Drop();
}
