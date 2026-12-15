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
    private readonly List<ActionDetailNodeInfo> _detailNodeInfos = [];
    private readonly List<nint> _detailNodeAddresses = [];
    private readonly List<ActionDetailChildLayout> _layoutChildren = [];
    private readonly List<nint> _layoutChildAddresses = [];
    private readonly List<ActionDetailChildAdjustment> _layoutAdjustments = [];
    private readonly List<AppliedNodeLayout> _appliedLayoutScratch = [];
    private readonly EventHandler<HoveredAction> _onHoveredActionChanged;
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private HoveredAction? _lastHovered;
    private (DetailKind Kind, uint ActionId, uint BaseActionId) _lastTranslatedHoverKey;
    private ActionDetailLayoutState? _actionDetailLayout;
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

        if (!IsEnabled())
        {
            RestoreAll();
            return;
        }

        _lastTranslatedHoverKey = default;
        RestoreActionDetailLayout();
        _swapper.ClearAddon(ActionDetailAddon);
        _swapper.ClearAddon(TooltipAddon);
        _swapper.ClearAddon(ActionMenuAddon);
        if (IsActionEnabled())
            TranslateAddon(ActionDetailAddon);
        if (IsStatusEnabled())
            TranslateAddon(TooltipAddon);
        if (IsActionNameEnabled())
            TranslateAddon(ActionMenuAddon);
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        _lastTranslatedHoverKey = default;
        RestoreActionDetailLayout();
        _swapper.RestoreAll();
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
                RestoreActionDetailLayout();
                _swapper.ClearAddon(ActionDetailAddon);
                return;
            }

            _swapper.MarkDirty(ActionDetailAddon);
        });
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Action/Status native", () => HandleAddonEvent(eventType, args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;

        if (eventType == AddonEvent.PreDraw)
        {
            if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
            {
                if (!IsActionEnabled())
                {
                    RestoreActionDetailLayout();
                    _swapper.ClearAddon(ActionDetailAddon);
                    return;
                }

                var live = _gameGui.HoveredAction;
                var hovered = live.DetailKind != DetailKind.None ? live : _lastHovered;
                var hoverKey = hovered is not null
                    ? (hovered.DetailKind, hovered.ActionId, hovered.BaseActionId)
                    : default;

                var changedByGame = _swapper.SyncForDraw(ActionDetailAddon);
                if (hoverKey != _lastTranslatedHoverKey
                    || changedByGame
                    || _swapper.IsDirty(ActionDetailAddon)
                    || (hoverKey.Item1 != DetailKind.None && _swapper.ShouldRetryEmptyScan(ActionDetailAddon, 100)))
                {
                    RestoreActionDetailLayout();
                    _swapper.ClearAddon(ActionDetailAddon);
                    TranslateActionDetail(hovered);
                }
                else
                {
                    ReapplyActionDetailLayoutIfReset();
                }

                return;
            }

            var isTooltip = string.Equals(addonName, TooltipAddon, StringComparison.Ordinal);
            if (isTooltip ? !IsStatusEnabled() : !IsActionNameEnabled())
            {
                _swapper.ClearAddon(addonName);
                return;
            }

            var otherChanged = _swapper.SyncForDraw(addonName);
            if (otherChanged
                || _swapper.IsDirty(addonName)
                || _swapper.ShouldRetryEmptyScan(addonName, 250))
            {
                _swapper.ClearAddon(addonName);
                TranslateAddon(addonName);
            }

            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose)
        {
            if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
            {
                RestoreActionDetailLayout();
                _lastTranslatedHoverKey = default;
            }

            _swapper.ClearAddon(addonName);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
            {
                DropActionDetailLayout();
                _lastTranslatedHoverKey = default;
            }

            _swapper.DropAddon(addonName);
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private void TranslateAddon(string addonName)
    {
        if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
        {
            var live = _gameGui.HoveredAction;
            TranslateActionDetail(live.DetailKind != DetailKind.None ? live : _lastHovered);
            return;
        }

        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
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

        List<nint> nodes;
        if (string.Equals(addonName, ActionMenuAddon, StringComparison.Ordinal))
        {
            var actionMenu = (AddonActionMenu*)addon;
            var scopeRoot = actionMenu->ContentsContainer is not null
                ? actionMenu->ContentsContainer
                : actionMenu->ActionContentsContainer;
            if (scopeRoot is null)
            {
                _swapper.MarkScanned(addonName, clearDirty: false);
                return;
            }

            nodes = _swapper.CollectTextNodesFrom(scopeRoot);
        }
        else
        {
            nodes = _swapper.CollectTextNodes(addon);
        }

        var showEnglish = _configuration.SurfaceSettingsFor(
            isTooltip ? TranslationSurface.StatusNames : TranslationSurface.Actions).ShowEnglish;

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            var text = node->NodeText.ToString();
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (isTooltip)
            {
                if (lookup.TryResolveStatusTooltip(text, translateNames, translateDescriptions, showEnglish, out var translated))
                {
                    var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0;
                    _swapper.SwapText(
                        addonName,
                        node,
                        translated,
                        isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.GrowSingleLine,
                        maxWrapExtraHeight: 48);
                }
            }
            else if (lookup.TryResolveActionName(text, showEnglish, out var actionText))
            {
                _swapper.SwapText(addonName, node, actionText, NodeFitMode.FitColumnEllipsis);
            }
        }

        _swapper.MarkScanned(addonName, clearDirty: nodes.Count > 0);
    }

    private void TranslateActionDetail(HoveredAction? hovered)
    {
        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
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

        AtkTextNode* titleCandidate = null;
        string? titleMatchedText = null;
        var titleById = addon->GetTextNodeById(DrawNodeWrapPolicy.ActionDetailTitleNodeId);
        if (titleById is not null && titleById->AtkResNode.IsVisible())
        {
            var titleText = titleById->NodeText.ToString();
            if (!string.IsNullOrWhiteSpace(titleText))
            {
                var trimmed = titleText.Trim();
                if (MatchesAnyTitle(trimmed, englishPrimary, englishSecondary))
                {
                    titleCandidate = titleById;
                    titleMatchedText = trimmed;
                }
            }
        }

        AtkTextNode* descriptionCandidate = null;
        var descById = addon->GetTextNodeById(DrawNodeWrapPolicy.ActionDetailDescriptionNodeId);
        if (descById is not null
            && descById != titleCandidate
            && descById->AtkResNode.IsVisible()
            && !string.IsNullOrWhiteSpace(descById->NodeText.ToString()))
        {
            descriptionCandidate = descById;
        }

        if (titleCandidate is null || descriptionCandidate is null)
        {
            var nodes = _swapper.CollectTextNodes(addon);
            _detailNodeInfos.Clear();
            _detailNodeAddresses.Clear();

            foreach (var address in nodes)
            {
                var node = (AtkTextNode*)address;
                var text = node->NodeText.ToString();
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                var trimmed = text.Trim();
                var isTitle = node == titleCandidate;
                if (titleCandidate is null && MatchesAnyTitle(trimmed, englishPrimary, englishSecondary))
                {
                    titleCandidate = node;
                    titleMatchedText = trimmed;
                    isTitle = true;
                }

                if (descriptionCandidate is null)
                {
                    _detailNodeAddresses.Add(address);
                    _detailNodeInfos.Add(new ActionDetailNodeInfo(
                        node->AtkResNode.NodeId,
                        node->AtkResNode.IsVisible(),
                        (node->TextFlags & TextFlags.MultiLine) != 0,
                        isTitle,
                        trimmed));
                }
            }

            if (descriptionCandidate is null && _detailNodeInfos.Count > 0)
            {
                var selected = DrawNodeWrapPolicy.SelectActionDetailDescriptionIndex(
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_detailNodeInfos),
                    IsMetadataLabel);
                if (selected >= 0)
                    descriptionCandidate = (AtkTextNode*)_detailNodeAddresses[selected];
            }
        }

        var playerContext = ReadPlayerParameterContext();
        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Actions).ShowEnglish;
        if (!lookup.TryResolveHoveredAction(
                hovered.DetailKind,
                hovered.ActionId,
                hovered.BaseActionId,
                titleMatchedText ?? englishPrimary ?? englishSecondary,
                showEnglish,
                out var resolved,
                playerContext))
        {
            _lastTranslatedHoverKey = (hovered.DetailKind, hovered.ActionId, hovered.BaseActionId);
            _swapper.MarkScanned(ActionDetailAddon, clearDirty: true);
            return;
        }

        var translateNames = IsActionNameEnabled();
        var translateDescriptions = IsActionDescriptionEnabled();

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

            _swapper.SwapText(ActionDetailAddon, titleCandidate, resolved.FormattedName, NodeFitMode.GrowSingleLine);
        }

        if (translateDescriptions && descriptionCandidate is not null && resolved.EncodedDescriptionUtf8 is { } descBytes)
        {
            var key = $"{hovered.DetailKind}:{hovered.ActionId}:{hovered.BaseActionId}:{playerContext.ClassJobId}:{playerContext.EffectiveLevel}";
            var originalDescHeight = descriptionCandidate->Height;
            if (_swapper.SwapUtf8(
                    ActionDetailAddon,
                    descriptionCandidate,
                    key,
                    descBytes,
                    NodeFitMode.WrapMultiLine,
                    maxWrapExtraHeight: ActionDetailLayoutPolicy.MaxExtraDescriptionHeight,
                    compactFallbackUtf8: SeStringCompact.CollapseNewLines(descBytes),
                    allowShrinkHeight: true))
            {
                ApplyActionDetailVerticalReflow(addon, descriptionCandidate, originalDescHeight, descriptionCandidate->Height);
            }
        }

        // If the addon hasn't updated its text nodes for this hover yet, keep Dirty true so the
        // next PreDraw retries instead of caching an empty result on a stale frame.
        var matchedAnything = (translateNames && titleCandidate is not null)
                              || (translateDescriptions && descriptionCandidate is not null)
                              || (translateDescriptions && resolved.EncodedDescriptionUtf8 is null && titleCandidate is not null);
        if (matchedAnything)
        {
            _lastTranslatedHoverKey = (hovered.DetailKind, hovered.ActionId, hovered.BaseActionId);
            _swapper.MarkScanned(ActionDetailAddon, clearDirty: true);
        }
        else
        {
            _swapper.MarkScanned(ActionDetailAddon, clearDirty: false);
        }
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

        RestoreActionDetailLayout();
        _swapper.RestoreAll();
    }

    private void ApplyActionDetailVerticalReflow(
        AtkUnitBase* addon,
        AtkTextNode* descNode,
        ushort originalDescHeight,
        ushort fittedDescHeight)
    {
        if (addon is null || addon->RootNode is null || descNode is null)
            return;

        var rootNode = addon->RootNode;
        var descContainer = descNode->ParentNode;
        if (descContainer is null || descContainer == rootNode)
            return;

        _layoutChildren.Clear();
        _layoutChildAddresses.Clear();
        _layoutAdjustments.Clear();

        for (var child = rootNode->ChildNode; child is not null; child = child->NextSiblingNode)
        {
            _layoutChildAddresses.Add((nint)child);
            _layoutChildren.Add(new ActionDetailChildLayout(
                child->NodeId,
                child->Y,
                child->Height,
                child == descContainer));
        }

        if (_layoutChildren.Count == 0)
            return;

        var originalRootHeight = rootNode->Height;
        var originalAddonY = addon->Y;
        var screenHeight = AtkStage.Instance() is not null ? AtkStage.Instance()->ScreenSize.Height : 0;

        var deltaY = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainer->Y,
            descContainer->Height,
            descNode->Y,
            originalDescHeight,
            fittedDescHeight,
            originalRootHeight,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_layoutChildren),
            originalAddonY,
            addon->Scale,
            screenHeight,
            _layoutAdjustments,
            out var newRootHeight,
            out var newAddonY);
        if (deltaY == 0)
            return;

        rootNode->Height = newRootHeight;
        if (newAddonY != originalAddonY)
            addon->Y = newAddonY;

        _appliedLayoutScratch.Clear();
        foreach (var adjustment in _layoutAdjustments)
        {
            var child = (AtkResNode*)_layoutChildAddresses[adjustment.Index];
            if (adjustment.AdjustedY != adjustment.OriginalY)
                child->Y = adjustment.AdjustedY;

            if (adjustment.AdjustedHeight != adjustment.OriginalHeight)
                child->Height = adjustment.AdjustedHeight;

            _appliedLayoutScratch.Add(new AppliedNodeLayout(
                (nint)child,
                adjustment.OriginalY,
                adjustment.AdjustedY,
                adjustment.OriginalHeight,
                adjustment.AdjustedHeight));

            if ((ushort)child->Type >= 1000
                && adjustment.AdjustedHeight != adjustment.OriginalHeight
                && MathF.Abs(adjustment.OriginalY) <= 1f
                && Math.Abs((int)adjustment.OriginalHeight - originalRootHeight) <= 4)
            {
                var component = ((AtkComponentNode*)child)->Component;
                if (component is not null && component->UldManager.NodeList is not null)
                {
                    for (var i = 0; i < component->UldManager.NodeListCount; i++)
                    {
                        var inner = component->UldManager.NodeList[i];
                        if (inner is null || inner == child)
                            continue;

                        if (MathF.Abs(inner->Y) <= 1f
                            && Math.Abs((int)inner->Height - adjustment.OriginalHeight) <= 4)
                        {
                            var innerOldHeight = inner->Height;
                            var innerNewHeight = (ushort)Math.Clamp(
                                innerOldHeight + deltaY,
                                ActionDetailLayoutPolicy.MinTooltipHeight,
                                ushort.MaxValue);
                            if (innerNewHeight != innerOldHeight)
                            {
                                inner->Height = innerNewHeight;
                                _appliedLayoutScratch.Add(new AppliedNodeLayout(
                                    (nint)inner,
                                    inner->Y,
                                    inner->Y,
                                    innerOldHeight,
                                    innerNewHeight));
                            }
                        }
                    }
                }
            }
        }

        _actionDetailLayout = new ActionDetailLayoutState(
            (nint)addon,
            (nint)descNode,
            (nint)rootNode,
            originalRootHeight,
            newRootHeight,
            originalAddonY,
            newAddonY,
            _appliedLayoutScratch.ToArray());
    }

    private void RestoreActionDetailLayout()
    {
        if (_actionDetailLayout is not { } state)
            return;

        _actionDetailLayout = null;
        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        if (addon is null || (nint)addon != state.AddonAddress)
            return;

        if (!_swapper.HasIntactSwap(ActionDetailAddon, (AtkTextNode*)state.DescNodeAddress))
            return;

        SyncActionDetailLayoutState(addon, state, applyAdjusted: false);
    }

    private void ReapplyActionDetailLayoutIfReset()
    {
        if (_actionDetailLayout is not { } state)
            return;

        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        if (addon is null || (nint)addon != state.AddonAddress)
        {
            _actionDetailLayout = null;
            return;
        }

        if (!_swapper.HasIntactSwap(ActionDetailAddon, (AtkTextNode*)state.DescNodeAddress))
            return;

        SyncActionDetailLayoutState(addon, state, applyAdjusted: true);
    }

    private static void SyncActionDetailLayoutState(
        AtkUnitBase* addon,
        ActionDetailLayoutState state,
        bool applyAdjusted)
    {
        var expectedRootHeight = applyAdjusted ? state.OriginalRootHeight : state.AdjustedRootHeight;
        var targetRootHeight = applyAdjusted ? state.AdjustedRootHeight : state.OriginalRootHeight;
        var rootNode = addon->RootNode;
        if (rootNode is not null
            && (nint)rootNode == state.RootNodeAddress
            && rootNode->Height == expectedRootHeight)
        {
            rootNode->Height = targetRootHeight;
        }

        if (state.AdjustedAddonY != state.OriginalAddonY)
        {
            var expectedAddonY = applyAdjusted ? state.OriginalAddonY : state.AdjustedAddonY;
            var targetAddonY = applyAdjusted ? state.AdjustedAddonY : state.OriginalAddonY;
            if (addon->Y == expectedAddonY)
                addon->Y = targetAddonY;
        }

        foreach (var entry in state.Nodes)
        {
            var node = (AtkResNode*)entry.Address;
            if (node is null)
                continue;

            if (entry.AdjustedY != entry.OriginalY)
            {
                var expectedY = applyAdjusted ? entry.OriginalY : entry.AdjustedY;
                var targetY = applyAdjusted ? entry.AdjustedY : entry.OriginalY;
                if (node->Y == expectedY)
                    node->Y = targetY;
            }

            if (entry.AdjustedHeight != entry.OriginalHeight)
            {
                var expectedH = applyAdjusted ? entry.OriginalHeight : entry.AdjustedHeight;
                var targetH = applyAdjusted ? entry.AdjustedHeight : entry.OriginalHeight;
                if (node->Height == expectedH)
                    node->Height = targetH;
            }
        }
    }

    private void DropActionDetailLayout()
        => _actionDetailLayout = null;

    private readonly record struct AppliedNodeLayout(
        nint Address,
        float OriginalY,
        float AdjustedY,
        ushort OriginalHeight,
        ushort AdjustedHeight);

    private sealed record ActionDetailLayoutState(
        nint AddonAddress,
        nint DescNodeAddress,
        nint RootNodeAddress,
        ushort OriginalRootHeight,
        ushort AdjustedRootHeight,
        short OriginalAddonY,
        short AdjustedAddonY,
        AppliedNodeLayout[] Nodes);
}
