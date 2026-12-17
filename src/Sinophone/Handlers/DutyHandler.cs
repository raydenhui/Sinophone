using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Translates Duty Finder, Duty Pop confirmation, Duty Info, and Party Finder duty names and
/// descriptions in compatible native (<c>InGameText</c>) mode across <c>ContentsFinder</c>,
/// <c>ContentsFinderConfirm</c>, <c>ContentsInfo</c>, <c>LookingForGroup</c>, and
/// <c>LookingForGroupDetail</c>.
/// </summary>
/// <remarks>
/// <c>Duties</c> (duty/roulette/category names with optional bilingual <c>ShowEnglish</c>) and
/// <c>DutyDescriptions</c> are gated independently and yield whenever
/// <see cref="NativeUiPolicy.Claims"/> reports Native Page ownership. <c>LookingForGroup</c> and
/// <c>LookingForGroupDetail</c> enforce mandatory <c>PostDraw</c> English restoration so plugins
/// such as SimpleTweaks (<c>EchoPartyFinder</c>) always read English between frames, and player PF
/// comments and leader names are never modified.
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class DutyHandler : IDisposable
{
    private static readonly string[] AddonNames =
    [
        DutyTextPolicy.ContentsFinderAddon,
        DutyTextPolicy.ContentsFinderConfirmAddon,
        DutyTextPolicy.ContentsInfoAddon,
        DutyTextPolicy.LookingForGroupAddon,
        DutyTextPolicy.LookingForGroupDetailAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly Dictionary<string, ContentsId> _contentListIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<nint> _lfgLiveNodes = [];
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private ulong _lastContentsFinderSignature;
    private ulong _lastLfgSignature;
    private ulong _lastLfgDetailSignature;
    private bool _disposed;

    public DutyHandler(
        IGameGui gameGui,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<NativeSurfaceLookup?> getLookup,
        IPluginLog log)
    {
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getLookup = getLookup;
        _log = new PluginLog(log, configuration, LogCategory.Plugin);
        _onAddonEvent = OnAddonEvent;

        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            if (DutyTextPolicy.RequiresPostDrawRestore(addonName))
                _addonLifecycle.RegisterListener(AddonEvent.PostDraw, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Duty native refresh", () =>
        {
            _lastContentsFinderSignature = 0;
            _lastLfgSignature = 0;
            _lastLfgDetailSignature = 0;

            if (!DutyTextPolicy.IsAnyDutyInGameText(_configuration))
            {
                _swapper.RestoreAll();
                return;
            }

            foreach (var addonName in AddonNames)
            {
                var liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
                _swapper.ClearAddon(addonName, liveAddon);

                // PostDraw-restored addons (LookingForGroup, LookingForGroupDetail) must never hold
                // Chinese between frames; leave them Dirty so the next PreDraw translates and
                // PostDraw restores.
                if (DutyTextPolicy.RequiresPostDrawRestore(addonName)
                    || !DutyTextPolicy.IsAddonEnabled(_configuration, addonName))
                {
                    continue;
                }

                if (liveAddon is not null && liveAddon->IsVisible)
                    TranslateAddon(addonName, liveAddon);
            }
        });
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        _lastContentsFinderSignature = 0;
        _lastLfgSignature = 0;
        _lastLfgDetailSignature = 0;
        _swapper.RestoreAll();
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        // Value-tuple + static lambda keeps PreDraw/PostDraw allocation-free.
        HookGuard.Run(
            _log,
            "Duty native",
            (Self: this, EventType: eventType, Args: args),
            static state => state.Self.HandleAddonEvent(state.EventType, state.Args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;
        var liveAddon = args.GetAddonPointer<AtkUnitBase>();

        if (eventType == AddonEvent.PostDraw)
        {
            _swapper.RestoreAfterDraw(addonName, liveAddon);
            return;
        }

        if (eventType == AddonEvent.PreDraw)
        {
            HandlePreDraw(addonName, liveAddon);
            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose)
        {
            _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonTracking(addonName);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            _swapper.DropAddon(addonName);
            ResetAddonTracking(addonName);
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private void HandlePreDraw(string addonName, AtkUnitBase* liveAddon)
    {
        if (liveAddon is null)
            liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);

        if (!DutyTextPolicy.IsAddonEnabled(_configuration, addonName))
        {
            if (_swapper.HasEntries(addonName))
                _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonTracking(addonName);
            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        if (string.Equals(addonName, DutyTextPolicy.ContentsFinderAddon, StringComparison.Ordinal))
        {
            var sig = ComputeContentsFinderSignature((AddonContentsFinder*)liveAddon);
            if (sig != _lastContentsFinderSignature)
            {
                _lastContentsFinderSignature = sig;
                _swapper.MarkDirty(addonName);
            }
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupAddon, StringComparison.Ordinal))
        {
            var sig = ComputeLfgSignature((AddonLookingForGroup*)liveAddon);
            if (sig != _lastLfgSignature)
            {
                _lastLfgSignature = sig;
                _swapper.MarkDirty(addonName);
            }
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupDetailAddon, StringComparison.Ordinal))
        {
            var sig = ComputeLfgDetailSignature();
            if (sig != _lastLfgDetailSignature)
            {
                _lastLfgDetailSignature = sig;
                _swapper.MarkDirty(addonName);
            }
        }

        var requiresPostDraw = DutyTextPolicy.RequiresPostDrawRestore(addonName);
        var changedByGame = requiresPostDraw
            ? _swapper.ApplyForDraw(addonName, liveAddon)
            : _swapper.SyncForDraw(addonName, liveAddon);

        if (changedByGame
            || _swapper.IsDirty(addonName)
            || _swapper.ShouldRetryEmptyScan(addonName, 250))
        {
            _swapper.ClearAddon(addonName, liveAddon);
            TranslateAddon(addonName, liveAddon);
        }
    }

    private void ResetAddonTracking(string addonName)
    {
        if (string.Equals(addonName, DutyTextPolicy.ContentsFinderAddon, StringComparison.Ordinal))
            _lastContentsFinderSignature = 0;
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupAddon, StringComparison.Ordinal))
            _lastLfgSignature = 0;
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupDetailAddon, StringComparison.Ordinal))
            _lastLfgDetailSignature = 0;
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon)
    {
        if (addon is null || !addon->IsVisible)
            return;

        var surfaceLookup = _getLookup();
        var dutyLookup = surfaceLookup?.Duties;
        if (dutyLookup is null)
            return;

        var translateNames = DutyTextPolicy.IsDutyNameInGameText(_configuration);
        var translateDescriptions = DutyTextPolicy.IsDutyDescriptionInGameText(_configuration);
        if (!translateNames && !translateDescriptions)
        {
            _swapper.MarkScanned(addonName, clearDirty: true);
            return;
        }

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Duties).ShowEnglish;

        if (string.Equals(addonName, DutyTextPolicy.ContentsFinderAddon, StringComparison.Ordinal))
        {
            var cfAddon = (AddonContentsFinder*)addon;
            ReadContentsFinderAgentState(
                _contentListIds,
                out var selectedDuty,
                out var selectedEnglishDescription);
            _lastContentsFinderSignature = ComputeContentsFinderSignature(cfAddon);
            TranslateContentsFinderCore(
                _swapper,
                cfAddon,
                selectedDuty,
                selectedEnglishDescription,
                _contentListIds,
                dutyLookup,
                translateNames,
                translateDescriptions,
                showEnglish);
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsFinderConfirmAddon, StringComparison.Ordinal))
        {
            ReadPoppedQueueEntry(out var poppedDuty, out var queuedRouletteId);
            TranslateContentsFinderConfirmCore(
                _swapper,
                (AddonContentsFinderConfirm*)addon,
                poppedDuty,
                queuedRouletteId,
                dutyLookup,
                translateNames,
                showEnglish);
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsInfoAddon, StringComparison.Ordinal))
        {
            TranslateContentsInfoCore(
                _swapper,
                addon,
                dutyLookup,
                translateNames,
                translateDescriptions,
                showEnglish);
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupAddon, StringComparison.Ordinal))
        {
            var lfgAddon = (AddonLookingForGroup*)addon;
            _lastLfgSignature = ComputeLfgSignature(lfgAddon);
            TranslateLookingForGroupCore(
                _swapper,
                lfgAddon,
                _lfgLiveNodes,
                dutyLookup,
                translateNames,
                showEnglish);
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupDetailAddon, StringComparison.Ordinal))
        {
            var lastViewedDutyId = ReadLastViewedLfgDutyId();
            _lastLfgDetailSignature = ComputeLfgDetailSignature();
            var translateLocationPlace = DutyTextPolicy.IsMapInGameText(_configuration);
            var mapShowEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Map).ShowEnglish;
            TranslateLookingForGroupDetailCore(
                _swapper,
                (AddonLookingForGroupDetail*)addon,
                lastViewedDutyId,
                dutyLookup,
                surfaceLookup,
                translateNames,
                showEnglish,
                translateLocationPlace,
                mapShowEnglish);
        }

        // Always clear Dirty after a scan so empty/unmatched scans throttle via
        // ShouldRetryEmptyScan(addonName, 250) instead of scanning on every PreDraw frame.
        _swapper.MarkScanned(addonName, clearDirty: true);
    }

    internal static bool TranslateContentsFinderCore(
        DrawNodeSwapper swapper,
        AddonContentsFinder* addon,
        ContentsId selectedDuty,
        string? selectedEnglishDescription,
        IReadOnlyDictionary<string, ContentsId>? contentListIdsByEnglish,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish)
    {
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(DutyTextPolicy.ContentsFinderAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        foreach (var selectedNodePtr in addon->SelectedDutyTextNode)
        {
            if (selectedNodePtr.Value is not null)
                swapper.AddNode(selectedNodePtr.Value);
        }
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsFinderAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = node->NodeText.ToString();
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (translateDescriptions
                && TryResolveContentsFinderDescription(
                    text,
                    selectedDuty,
                    selectedEnglishDescription,
                    node,
                    lookup,
                    out var descCn))
            {
                swapper.SwapText(
                    DutyTextPolicy.ContentsFinderAddon,
                    node,
                    descCn,
                    NodeFitMode.WrapMultiLine,
                    maxWrapExtraHeight: 0);
                swappedAny = true;
                continue;
            }

            if (translateNames
                && TryResolveContentsFinderName(
                    text,
                    selectedDuty,
                    contentListIdsByEnglish,
                    lookup,
                    showEnglish,
                    out var nameCn))
            {
                swapper.SwapText(
                    DutyTextPolicy.ContentsFinderAddon,
                    node,
                    nameCn,
                    NodeFitMode.FitColumnEllipsis);
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    internal static bool TranslateContentsFinderConfirmCore(
        DrawNodeSwapper swapper,
        AddonContentsFinderConfirm* addon,
        ContentsId poppedDuty,
        byte queuedRouletteId,
        DutyLookup lookup,
        bool translateNames,
        bool showEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(DutyTextPolicy.ContentsFinderConfirmAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        AddIfNotNull(swapper, addon->AtkTextNode228);
        AddIfNotNull(swapper, addon->AtkTextNode230);
        AddIfNotNull(swapper, addon->AtkTextNode238);
        AddIfNotNull(swapper, addon->AtkTextNode240);
        AddIfNotNull(swapper, addon->AtkTextNode248);
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsFinderConfirmAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = node->NodeText.ToString();
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryResolvePoppedConfirmText(text, poppedDuty, queuedRouletteId, lookup, showEnglish, out var translated))
            {
                swapper.SwapText(
                    DutyTextPolicy.ContentsFinderConfirmAddon,
                    node,
                    translated,
                    NodeFitMode.FitColumnEllipsis);
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    internal static bool TranslateContentsInfoCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(DutyTextPolicy.ContentsInfoAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsInfoAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = node->NodeText.ToString();
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (translateNames
                && DutyTextPolicy.TryTranslateWithAffixes(
                    text,
                    core => lookup.TryResolveDutyOrCategoryByEnglish(core, includeContentsNote: true, out var cn, out var bilingual)
                        ? (bilingual ? DutyTextPolicy.FormatDutyName(cn, core, showEnglish) : cn)
                        : null,
                    out var translatedName))
            {
                swapper.SwapText(
                    DutyTextPolicy.ContentsInfoAddon,
                    node,
                    translatedName,
                    NodeFitMode.FitColumnEllipsis);
                swappedAny = true;
                continue;
            }

            if (translateDescriptions && lookup.TryResolveAnyDescriptionByEnglish(text, out var descCn))
            {
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
                swapper.SwapText(
                    DutyTextPolicy.ContentsInfoAddon,
                    node,
                    descCn,
                    isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.FitColumnEllipsis,
                    maxWrapExtraHeight: 0);
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates <c>LookingForGroup</c> (Party Finder list) duty names and category labels ONLY.
    /// Scoped strictly to <c>StandardViewList</c>, <c>CompactViewList</c>, and <c>CategoryButtons</c>
    /// using exact <c>ContentFinderCondition</c>/<c>ContentRoulette</c> (and category) matches so
    /// player PF comments and player leader names are never modified.
    /// </summary>
    internal static bool TranslateLookingForGroupCore(
        DrawNodeSwapper swapper,
        AddonLookingForGroup* addon,
        HashSet<nint> liveNodesScratch,
        DutyLookup lookup,
        bool translateNames,
        bool showEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        var unitBase = &addon->AddonLookingForGroupBase.AtkUnitBase;
        swapper.BindAddon(DutyTextPolicy.LookingForGroupAddon, unitBase);
        liveNodesScratch.Clear();

        var swappedAny = false;

        if (addon->StandardViewList is not null && addon->StandardViewList->AtkResNode is not null)
            swappedAny |= TranslateLfgListSubtree(swapper, addon->StandardViewList->AtkResNode, liveNodesScratch, lookup, showEnglish);

        if (addon->CompactViewList is not null && addon->CompactViewList->AtkResNode is not null)
            swappedAny |= TranslateLfgListSubtree(swapper, addon->CompactViewList->AtkResNode, liveNodesScratch, lookup, showEnglish);

        foreach (var catBtnPtr in addon->CategoryButtons)
        {
            var catBtn = catBtnPtr.Value;
            if (catBtn is null || catBtn->AtkResNode is null)
                continue;

            var catNodes = swapper.CollectTextNodesFrom(catBtn->AtkResNode);
            foreach (var address in catNodes)
            {
                liveNodesScratch.Add(address);
                var node = (AtkTextNode*)address;
                if (!IsNodeVisible(node))
                    continue;

                var text = node->NodeText.ToString();
                if (string.IsNullOrWhiteSpace(text) || text.IndexOfAny(['\r', '\n']) >= 0)
                    continue;

                if (lookup.TryResolveCategoryLabelByEnglish(text, out var catCn))
                {
                    swapper.SwapText(DutyTextPolicy.LookingForGroupAddon, node, catCn, NodeFitMode.FitColumnEllipsis);
                    swappedAny = true;
                }
            }
        }

        swapper.PruneMissingNodes(DutyTextPolicy.LookingForGroupAddon, liveNodesScratch);
        return swappedAny;
    }

    private static bool TranslateLfgListSubtree(
        DrawNodeSwapper swapper,
        AtkResNode* listRoot,
        HashSet<nint> liveNodesScratch,
        DutyLookup lookup,
        bool showEnglish)
    {
        var nodes = swapper.CollectTextNodesFrom(listRoot);
        var swappedAny = false;

        foreach (var address in nodes)
        {
            liveNodesScratch.Add(address);
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = node->NodeText.ToString();
            // PF listing comments can be multi-line; duty titles in PF rows are single-line.
            if (string.IsNullOrWhiteSpace(text) || text.IndexOfAny(['\r', '\n']) >= 0)
                continue;

            // Match ONLY exact ContentFinderCondition / ContentRoulette names (never arbitrary labels
            // or player comments/leader names).
            if (DutyTextPolicy.TryTranslateWithAffixes(
                    text,
                    core =>
                    {
                        if (lookup.TryResolveDutyNameByEnglish(core, out var dutyCn, out _))
                            return DutyTextPolicy.FormatDutyName(dutyCn, core, showEnglish);
                        if (lookup.TryResolveRouletteNameByEnglish(core, out var rouletteCn, out _))
                            return DutyTextPolicy.FormatDutyName(rouletteCn, core, showEnglish);
                        return null;
                    },
                    out var translated))
            {
                swapper.SwapText(DutyTextPolicy.LookingForGroupAddon, node, translated, NodeFitMode.FitColumnEllipsis);
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates <c>LookingForGroupDetail</c> targeting ONLY typed <c>DutyNameTextNode</c> and
    /// <c>LocationTextNode</c>. Explicitly never touches <c>DescriptionTextNode</c> (player PF
    /// comment) or <c>PartyLeaderTextNode</c> (player name).
    /// </summary>
    internal static bool TranslateLookingForGroupDetailCore(
        DrawNodeSwapper swapper,
        AddonLookingForGroupDetail* addon,
        uint lastViewedDutyId,
        DutyLookup lookup,
        NativeSurfaceLookup? surfaceLookup,
        bool translateNames,
        bool showEnglish,
        bool translateLocationPlace,
        bool mapShowEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(DutyTextPolicy.LookingForGroupDetailAddon, unitBase);

        // Reset collected set and register ONLY the two safe typed nodes so player comments and
        // leader names can never enter the swap table.
        swapper.CollectTextNodesFrom(null);

        var dutyNode = addon->DutyNameTextNode;
        var locationNode = addon->LocationTextNode;
        var forbiddenDescNode = addon->DescriptionTextNode;
        var forbiddenLeaderNode = addon->PartyLeaderTextNode;

        if (dutyNode is not null && dutyNode != forbiddenDescNode && dutyNode != forbiddenLeaderNode)
            swapper.AddNode(dutyNode);
        else
            dutyNode = null;

        if (locationNode is not null && locationNode != forbiddenDescNode && locationNode != forbiddenLeaderNode)
            swapper.AddNode(locationNode);
        else
            locationNode = null;

        swapper.PruneToCollectedNodes(DutyTextPolicy.LookingForGroupDetailAddon);

        var swappedAny = false;

        if (IsNodeVisible(dutyNode))
        {
            var text = dutyNode->NodeText.ToString();
            if (!string.IsNullOrWhiteSpace(text)
                && TryResolveDutyTitleForConditionId(text, lastViewedDutyId, lookup, showEnglish, out var translatedDuty))
            {
                swapper.SwapText(
                    DutyTextPolicy.LookingForGroupDetailAddon,
                    dutyNode,
                    translatedDuty,
                    NodeFitMode.FitColumnEllipsis);
                swappedAny = true;
            }
        }

        if (IsNodeVisible(locationNode))
        {
            var locText = locationNode->NodeText.ToString();
            if (!string.IsNullOrWhiteSpace(locText))
            {
                string? translatedLocation = null;

                if (DutyTextPolicy.TryTranslateWithAffixes(
                        locText,
                        core => lookup.TryResolveDutyOrCategoryByEnglish(core, includeContentsNote: false, out var cn, out var bilingual)
                            ? (bilingual ? DutyTextPolicy.FormatDutyName(cn, core, showEnglish) : cn)
                            : null,
                        out var dutyLoc))
                {
                    translatedLocation = dutyLoc;
                }
                else if (translateLocationPlace
                         && surfaceLookup is not null
                         && surfaceLookup.TryResolvePlaceName(locText, mapShowEnglish, out var placeCn))
                {
                    translatedLocation = placeCn;
                }

                if (!string.IsNullOrEmpty(translatedLocation))
                {
                    swapper.SwapText(
                        DutyTextPolicy.LookingForGroupDetailAddon,
                        locationNode,
                        translatedLocation,
                        NodeFitMode.FitColumnEllipsis);
                    swappedAny = true;
                }
            }
        }

        return swappedAny;
    }

    private static bool TryResolveContentsFinderDescription(
        string nodeText,
        ContentsId selectedDuty,
        string? selectedEnglishDescription,
        AtkTextNode* node,
        DutyLookup lookup,
        out string chineseDesc)
    {
        if (DutyTextPolicy.MatchesSelectedDescription(nodeText, selectedEnglishDescription))
        {
            if (selectedDuty.ContentType == ContentsType.Roulette
                && lookup.TryResolveRouletteDescriptionById(selectedDuty.Id, out chineseDesc))
            {
                return true;
            }

            if (selectedDuty.Id != 0
                && lookup.TryResolveDutyDescriptionById(selectedDuty.Id, out chineseDesc))
            {
                return true;
            }

            if (lookup.TryResolveAnyDescriptionByEnglish(nodeText, out chineseDesc))
                return true;
        }

        var isMultiLine = nodeText.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
        if (isMultiLine && lookup.TryResolveAnyDescriptionByEnglish(nodeText, out chineseDesc))
            return true;

        chineseDesc = string.Empty;
        return false;
    }

    private static bool TryResolveContentsFinderName(
        string nodeText,
        ContentsId selectedDuty,
        IReadOnlyDictionary<string, ContentsId>? contentListIdsByEnglish,
        DutyLookup lookup,
        bool showEnglish,
        out string translated)
    {
        if (TryResolveByContentsIdIfMatches(nodeText, selectedDuty, lookup, showEnglish, out translated))
            return true;

        return DutyTextPolicy.TryTranslateWithAffixes(
            nodeText,
            core =>
            {
                if (contentListIdsByEnglish is not null
                    && contentListIdsByEnglish.TryGetValue(DutyLookup.NormalizeKey(core), out var listId))
                {
                    if (listId.ContentType == ContentsType.Roulette
                        && lookup.TryResolveRouletteNameById(listId.Id, out var rCn))
                    {
                        return DutyTextPolicy.FormatDutyName(rCn, core, showEnglish);
                    }

                    if (listId.Id != 0 && lookup.TryResolveDutyNameById(listId.Id, out var dCn))
                        return DutyTextPolicy.FormatDutyName(dCn, core, showEnglish);
                }

                if (lookup.TryResolveDutyOrCategoryByEnglish(core, includeContentsNote: false, out var cn, out var bilingual))
                    return bilingual ? DutyTextPolicy.FormatDutyName(cn, core, showEnglish) : cn;

                return null;
            },
            out translated);
    }

    private static bool TryResolvePoppedConfirmText(
        string nodeText,
        ContentsId poppedDuty,
        byte queuedRouletteId,
        DutyLookup lookup,
        bool showEnglish,
        out string translated)
    {
        if (TryResolveByContentsIdIfMatches(nodeText, poppedDuty, lookup, showEnglish, out translated))
            return true;

        if (queuedRouletteId != 0)
        {
            var rouletteContentsId = new ContentsId { ContentType = ContentsType.Roulette, Id = queuedRouletteId };
            if (TryResolveByContentsIdIfMatches(nodeText, rouletteContentsId, lookup, showEnglish, out translated))
                return true;
        }

        return DutyTextPolicy.TryTranslateWithAffixes(
            nodeText,
            core => lookup.TryResolveDutyOrCategoryByEnglish(core, includeContentsNote: false, out var cn, out var bilingual)
                ? (bilingual ? DutyTextPolicy.FormatDutyName(cn, core, showEnglish) : cn)
                : null,
            out translated);
    }

    private static bool TryResolveByContentsIdIfMatches(
        string nodeText,
        ContentsId contentsId,
        DutyLookup lookup,
        bool showEnglish,
        out string translated)
    {
        translated = string.Empty;
        if (contentsId.Id == 0)
            return false;

        string chinese;
        string expectedEnglish;
        if (contentsId.ContentType == ContentsType.Roulette)
        {
            if (!lookup.TryResolveRouletteNameById(contentsId.Id, out chinese))
                return false;
            lookup.TryGetEnglishRouletteName(contentsId.Id, out expectedEnglish);
        }
        else
        {
            if (!lookup.TryResolveDutyNameById(contentsId.Id, out chinese))
                return false;
            lookup.TryGetEnglishDutyName(contentsId.Id, out expectedEnglish);
        }

        if (string.IsNullOrWhiteSpace(expectedEnglish))
            return false;

        var trimmed = nodeText.Trim();
        if (string.Equals(trimmed, expectedEnglish, StringComparison.OrdinalIgnoreCase))
        {
            translated = DutyTextPolicy.FormatDutyName(chinese, trimmed, showEnglish);
            return true;
        }

        var (prefix, core, suffix) = DutyTextPolicy.SplitAffixes(nodeText);
        if (core.Length > 0 && string.Equals(core, expectedEnglish, StringComparison.OrdinalIgnoreCase))
        {
            translated = string.Concat(prefix, DutyTextPolicy.FormatDutyName(chinese, core, showEnglish), suffix);
            return true;
        }

        return false;
    }

    private static bool TryResolveDutyTitleForConditionId(
        string nodeText,
        uint conditionId,
        DutyLookup lookup,
        bool showEnglish,
        out string translated)
    {
        if (conditionId != 0 && lookup.TryResolveDutyNameById(conditionId, out var idChinese))
        {
            var trimmed = nodeText.Trim();
            var (prefix, core, suffix) = DutyTextPolicy.SplitAffixes(nodeText);
            if (lookup.TryGetEnglishDutyName(conditionId, out var expectedEn))
            {
                if (string.Equals(trimmed, expectedEn, StringComparison.OrdinalIgnoreCase))
                {
                    translated = DutyTextPolicy.FormatDutyName(idChinese, trimmed, showEnglish);
                    return true;
                }

                if (core.Length > 0 && string.Equals(core, expectedEn, StringComparison.OrdinalIgnoreCase))
                {
                    translated = string.Concat(prefix, DutyTextPolicy.FormatDutyName(idChinese, core, showEnglish), suffix);
                    return true;
                }
            }
            else if (core.Length > 0 && !string.Equals(core, trimmed, StringComparison.Ordinal))
            {
                translated = string.Concat(prefix, DutyTextPolicy.FormatDutyName(idChinese, core, showEnglish), suffix);
                return true;
            }
            else
            {
                translated = DutyTextPolicy.FormatDutyName(idChinese, trimmed, showEnglish);
                return true;
            }
        }

        return DutyTextPolicy.TryTranslateWithAffixes(
            nodeText,
            core => lookup.TryResolveDutyOrCategoryByEnglish(core, includeContentsNote: false, out var cn, out var bilingual)
                ? (bilingual ? DutyTextPolicy.FormatDutyName(cn, core, showEnglish) : cn)
                : null,
            out translated);
    }

    private static void ReadContentsFinderAgentState(
        Dictionary<string, ContentsId> contentListIds,
        out ContentsId selectedDuty,
        out string? selectedEnglishDescription)
    {
        contentListIds.Clear();
        selectedDuty = default;
        selectedEnglishDescription = null;

        var agent = AgentContentsFinder.Instance();
        if (agent is null)
            return;

        selectedDuty = agent->SelectedDuty;
        if (selectedDuty.Id == 0 && agent->InterfaceSub.SelectedDutyId > 0)
        {
            selectedDuty = new ContentsId
            {
                ContentType = ContentsType.Regular,
                Id = (uint)agent->InterfaceSub.SelectedDutyId,
            };
        }

        var desc = agent->InterfaceSub.Description.ToString();
        if (!string.IsNullOrWhiteSpace(desc))
            selectedEnglishDescription = desc;

        var count = (int)agent->ContentList.LongCount;
        for (var i = 0; i < count; i++)
        {
            var entry = agent->ContentList[i].Value;
            if (entry is null || entry->Id.Id == 0)
                continue;

            var name = entry->Name.ToString();
            var key = DutyLookup.NormalizeKey(name);
            if (key.Length > 0)
                contentListIds.TryAdd(key, entry->Id);
        }
    }

    private static void ReadPoppedQueueEntry(out ContentsId poppedDuty, out byte queuedRouletteId)
    {
        poppedDuty = default;
        queuedRouletteId = 0;

        var cf = ContentsFinder.Instance();
        if (cf is null)
            return;

        poppedDuty = cf->QueueInfo.PoppedQueueEntry;
        queuedRouletteId = cf->QueueInfo.QueuedContentRouletteId;
    }

    private static uint ReadLastViewedLfgDutyId()
    {
        var agent = AgentLookingForGroup.Instance();
        return agent is null ? 0u : agent->LastViewedListing.DutyId;
    }

    private static ulong ComputeContentsFinderSignature(AddonContentsFinder* addon)
    {
        var hash = 14695981039346656037UL;
        if (addon is not null)
        {
            hash = MixUInt(hash, addon->SelectedRadioButton);
            hash = MixUInt(hash, addon->SelectedRow);
            hash = MixUInt(hash, addon->NumEntries);
            if (addon->DutyList is not null)
            {
                hash = MixUInt(hash, (uint)addon->DutyList->FirstVisibleItemIndex);
                hash = MixUInt(hash, (uint)addon->DutyList->ScrollOffset);
            }
        }

        var agent = AgentContentsFinder.Instance();
        if (agent is not null)
        {
            hash = MixUInt(hash, (uint)agent->SelectedDuty.ContentType);
            hash = MixUInt(hash, agent->SelectedDuty.Id);
            hash = MixUInt(hash, (uint)agent->InterfaceSub.SelectedDutyId);
            hash = MixUInt(hash, agent->SelectedTab);
            hash = MixUInt(hash, (uint)agent->InterfaceSub.Description.Length);
        }

        return hash;
    }

    private static ulong ComputeLfgSignature(AddonLookingForGroup* addon)
    {
        var hash = 14695981039346656037UL;
        if (addon is not null)
        {
            if (addon->StandardViewList is not null)
            {
                hash = MixUInt(hash, (uint)addon->StandardViewList->FirstVisibleItemIndex);
                hash = MixUInt(hash, (uint)addon->StandardViewList->ScrollOffset);
                hash = MixUInt(hash, (uint)addon->StandardViewList->ListLength);
            }

            if (addon->CompactViewList is not null)
            {
                hash = MixUInt(hash, (uint)addon->CompactViewList->FirstVisibleItemIndex);
                hash = MixUInt(hash, (uint)addon->CompactViewList->ScrollOffset);
                hash = MixUInt(hash, (uint)addon->CompactViewList->ListLength);
            }
        }

        var agent = AgentLookingForGroup.Instance();
        if (agent is not null)
        {
            hash = MixUInt(hash, agent->NumberOfListingsDisplayed);
            hash = MixUInt(hash, agent->CategoryTab);
            hash = MixUInt(hash, agent->SearchAreaTab);
            hash = MixUInt(hash, agent->GroupTypeTab);
        }

        return hash;
    }

    private static ulong ComputeLfgDetailSignature()
    {
        var hash = 14695981039346656037UL;
        var agent = AgentLookingForGroup.Instance();
        if (agent is not null)
        {
            var listingId = agent->LastViewedListing.ListingId;
            hash = MixUInt(hash, (uint)listingId);
            hash = MixUInt(hash, (uint)(listingId >> 32));
            hash = MixUInt(hash, agent->LastViewedListing.DutyId);
        }

        return hash;
    }

    private static ulong MixUInt(ulong hash, uint value)
    {
        hash ^= value;
        return hash * 1099511628211UL;
    }

    private static void AddIfNotNull(DrawNodeSwapper swapper, AtkTextNode* node)
    {
        if (node is not null)
            swapper.AddNode(node);
    }

    private static bool IsNodeVisible(AtkTextNode* node)
        => node is not null && (node->AtkResNode.NodeFlags & NodeFlags.Visible) != 0;

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            if (DutyTextPolicy.RequiresPostDrawRestore(addonName))
                _addonLifecycle.UnregisterListener(AddonEvent.PostDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }

        _swapper.RestoreAll();
    }
}
