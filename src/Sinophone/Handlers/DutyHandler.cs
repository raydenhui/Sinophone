using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Translates Duty Finder, Raid Finder, Duty Pop confirmation, Duty Queue status, Duty Info,
/// Challenge Log, and Party Finder duty names and descriptions in compatible native
/// (<c>InGameText</c>) mode across <c>ContentsFinder</c>, <c>RaidFinder</c>, <c>JournalDetail</c>,
/// <c>ContentsFinderConfirm</c>, <c>ContentsFinderStatus</c>, <c>ContentsInfo</c>,
/// <c>ContentsNote</c>, <c>LookingForGroup</c>, and <c>LookingForGroupDetail</c>.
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
        DutyTextPolicy.RaidFinderAddon,
        DutyTextPolicy.JournalDetailAddon,
        DutyTextPolicy.ContentsFinderConfirmAddon,
        DutyTextPolicy.ContentsFinderStatusAddon,
        DutyTextPolicy.ContentsInfoAddon,
        DutyTextPolicy.ContentsNoteAddon,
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

    private ulong _lastContentsFinderAgentSignature;
    private ulong _lastRaidFinderAgentSignature;
    private ulong _lastJournalDetailSignature;
    private ulong _lastLfgAgentSignature;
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
        _log = new PluginLog(log, configuration, LogCategory.NativeText);
        _onAddonEvent = OnAddonEvent;

        AddonLifecycleRegistration.RegisterStandard(
            _addonLifecycle,
            AddonNames,
            _onAddonEvent,
            DutyTextPolicy.RequiresPostDrawRestore);
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Duty native refresh", () =>
        {
            ResetAllTracking();
            RefreshCore(_swapper, _configuration, ResolveLiveAddon);
        });
    }

    internal static void RefreshCore(
        DrawNodeSwapper swapper,
        Configuration configuration,
        Func<string, nint> getLiveAddon)
    {
        if (!DutyTextPolicy.IsAnyDutyInGameText(configuration) && !DutyTextPolicy.IsMapInGameText(configuration))
        {
            foreach (var addonName in AddonNames)
                swapper.ClearAddon(addonName, (AtkUnitBase*)getLiveAddon(addonName));
            return;
        }

        foreach (var addonName in AddonNames)
        {
            var liveAddon = (AtkUnitBase*)getLiveAddon(addonName);
            swapper.ClearAddon(addonName, liveAddon);

            if (DutyTextPolicy.IsAddonEnabled(configuration, addonName))
                swapper.MarkDirty(addonName);
        }
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        ResetAllTracking();
        _swapper.RestoreAllLive(_gameGui, AddonNames, ResolveLiveAddon);
    }

    private nint ResolveLiveAddon(string addonName)
        => string.Equals(addonName, DutyTextPolicy.JournalDetailAddon, StringComparison.Ordinal)
            ? (nint)JournalDetailHost.FindOwnedJournalDetail(_gameGui, dutyOwned: true)
            : (nint)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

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
        var isJournalDetail = string.Equals(addonName, DutyTextPolicy.JournalDetailAddon, StringComparison.Ordinal);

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
            // Never clear Duty's JournalDetail swaps when Quest Journal's JournalDetail hides.
            if (isJournalDetail && liveAddon is not null && !_swapper.IsBoundTo(addonName, liveAddon))
                return;

            _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonTracking(addonName);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            if (isJournalDetail && liveAddon is not null && !_swapper.IsBoundTo(addonName, liveAddon))
                return;

            _swapper.DropAddon(addonName);
            ResetAddonTracking(addonName);
            return;
        }

        if (isJournalDetail
            && liveAddon is not null
            && !JournalDetailHost.IsDutyOwned(JournalDetailHost.ResolveOwner(liveAddon, _gameGui)))
        {
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private void HandlePreDraw(string addonName, AtkUnitBase* liveAddon)
    {
        var isJournalDetail = string.Equals(addonName, DutyTextPolicy.JournalDetailAddon, StringComparison.Ordinal);
        if (liveAddon is null)
        {
            liveAddon = isJournalDetail
                ? JournalDetailHost.FindOwnedJournalDetail(_gameGui, dutyOwned: true)
                : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        }

        var journalDetailOwner = JournalDetailOwner.None;
        if (isJournalDetail)
        {
            journalDetailOwner = JournalDetailHost.ResolveOwner(liveAddon, _gameGui);
            if (!JournalDetailHost.IsDutyOwned(journalDetailOwner))
            {
                if (liveAddon is not null && _swapper.IsBoundTo(addonName, liveAddon))
                {
                    _swapper.ClearAddon(addonName, liveAddon);
                    ResetAddonTracking(addonName);
                }

                return;
            }
        }

        if (!DutyTextPolicy.IsAddonEnabled(_configuration, addonName))
        {
            if (_swapper.HasEntries(addonName) && (!isJournalDetail || liveAddon is null || _swapper.IsBoundTo(addonName, liveAddon)))
                _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonTracking(addonName);
            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        if (string.Equals(addonName, DutyTextPolicy.ContentsFinderAddon, StringComparison.Ordinal))
        {
            var agentSig = ComputeContentsFinderAgentSignature();
            if (agentSig != _lastContentsFinderAgentSignature)
            {
                _lastContentsFinderAgentSignature = agentSig;
                _swapper.MarkDirty(addonName);
            }
            else
            {
                _swapper.CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true);
            }
        }
        else if (string.Equals(addonName, DutyTextPolicy.RaidFinderAddon, StringComparison.Ordinal))
        {
            var agentSig = ComputeRaidFinderAgentSignature();
            if (agentSig != _lastRaidFinderAgentSignature)
            {
                _lastRaidFinderAgentSignature = agentSig;
                _swapper.MarkDirty(addonName);
            }
            else
            {
                _swapper.CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true);
            }
        }
        else if (isJournalDetail)
        {
            var sig = ComputeDutyJournalDetailSignature((AddonJournalDetail*)liveAddon, journalDetailOwner);
            if (sig != _lastJournalDetailSignature)
            {
                _lastJournalDetailSignature = sig;
                _swapper.MarkDirty(addonName);
            }
            else
            {
                _swapper.CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: false);
            }
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsFinderStatusAddon, StringComparison.Ordinal)
                 || string.Equals(addonName, DutyTextPolicy.ContentsInfoAddon, StringComparison.Ordinal)
                 || string.Equals(addonName, DutyTextPolicy.ContentsNoteAddon, StringComparison.Ordinal))
        {
            _swapper.CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true);
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupAddon, StringComparison.Ordinal))
        {
            // PostDraw restored English on the previous frame; check O(1) agent state every frame
            // and throttle the full NodeList signature walk to 150ms since ApplyForDraw detects
            // swapped-row changes immediately on frame 0.
            var agentSig = ComputeLfgAgentSignature();
            if (agentSig != _lastLfgAgentSignature)
            {
                _lastLfgAgentSignature = agentSig;
                _swapper.MarkDirty(addonName);
            }
            else if (!_swapper.IsDirty(addonName) && _swapper.ShouldCheckFingerprint(addonName))
            {
                var sig = ComputeLfgSignature(liveAddon);
                if (sig != _lastLfgSignature)
                {
                    _lastLfgSignature = sig;
                    _swapper.MarkDirty(addonName);
                }
            }
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupDetailAddon, StringComparison.Ordinal))
        {
            var sig = ComputeLfgDetailSignature((AddonLookingForGroupDetail*)liveAddon);
            if (sig != _lastLfgDetailSignature)
            {
                _lastLfgDetailSignature = sig;
                _swapper.MarkDirty(addonName);
            }
        }

        if (_swapper.NeedsRescan(addonName, liveAddon, retryEmptyMs: 250))
        {
            _swapper.ClearSwapsForRescan(addonName, liveAddon);
            TranslateAddon(addonName, liveAddon, journalDetailOwner);
        }
    }

    private void ResetAllTracking()
    {
        _lastContentsFinderAgentSignature = 0;
        _lastRaidFinderAgentSignature = 0;
        _lastJournalDetailSignature = 0;
        _lastLfgAgentSignature = 0;
        _lastLfgSignature = 0;
        _lastLfgDetailSignature = 0;
    }

    private void ResetAddonTracking(string addonName)
    {
        if (string.Equals(addonName, DutyTextPolicy.ContentsFinderAddon, StringComparison.Ordinal))
            _lastContentsFinderAgentSignature = 0;
        else if (string.Equals(addonName, DutyTextPolicy.RaidFinderAddon, StringComparison.Ordinal))
            _lastRaidFinderAgentSignature = 0;
        else if (string.Equals(addonName, DutyTextPolicy.JournalDetailAddon, StringComparison.Ordinal))
            _lastJournalDetailSignature = 0;
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupAddon, StringComparison.Ordinal))
        {
            _lastLfgAgentSignature = 0;
            _lastLfgSignature = 0;
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupDetailAddon, StringComparison.Ordinal))
            _lastLfgDetailSignature = 0;

        _swapper.ResetFingerprint(addonName);
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon, JournalDetailOwner journalDetailOwner)
    {
        if (addon is null || !addon->IsVisible)
            return;

        var surfaceLookup = _getLookup();
        if (surfaceLookup is null)
            return;

        var isLfgDetail = string.Equals(addonName, DutyTextPolicy.LookingForGroupDetailAddon, StringComparison.Ordinal);
        var dutyLookup = surfaceLookup.Duties ?? (isLfgDetail ? DutyLookup.Empty : null);
        if (dutyLookup is null)
            return;

        var translateNames = DutyTextPolicy.IsDutyNameInGameText(_configuration);
        var translateDescriptions = DutyTextPolicy.IsDutyDescriptionInGameText(_configuration);
        var translateLocationPlace = isLfgDetail && DutyTextPolicy.IsMapInGameText(_configuration);
        if (!translateNames && !translateDescriptions && !translateLocationPlace)
        {
            _swapper.MarkScanned(addonName, clearDirty: true, settledEmpty: true);
            return;
        }

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Duties).ShowEnglish;
        var sawVisibleText = false;

        if (string.Equals(addonName, DutyTextPolicy.ContentsFinderAddon, StringComparison.Ordinal))
        {
            ReadContentsFinderAgentState(
                _contentListIds,
                out var selectedDuty,
                out var selectedEnglishDescription);
            TranslateContentsFinderCore(
                _swapper,
                addon,
                selectedDuty,
                selectedEnglishDescription,
                _contentListIds,
                dutyLookup,
                translateNames,
                translateDescriptions,
                showEnglish,
                _log);
            _lastContentsFinderAgentSignature = ComputeContentsFinderAgentSignature();
            _swapper.RecordVisibleTextFingerprint(addonName, addon, includeListRenderers: true);
            sawVisibleText = _swapper.HasEntries(addonName) || _swapper.GetFingerprint(addonName) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, DutyTextPolicy.RaidFinderAddon, StringComparison.Ordinal))
        {
            ReadRaidFinderAgentState(out var selectedDuty, out _);
            TranslateRaidFinderCore(
                _swapper,
                addon,
                selectedDuty,
                dutyLookup,
                translateNames,
                showEnglish);
            _lastRaidFinderAgentSignature = ComputeRaidFinderAgentSignature();
            _swapper.RecordVisibleTextFingerprint(addonName, addon, includeListRenderers: true);
            sawVisibleText = _swapper.HasEntries(addonName) || _swapper.GetFingerprint(addonName) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, DutyTextPolicy.JournalDetailAddon, StringComparison.Ordinal))
        {
            var detailAddon = (AddonJournalDetail*)addon;
            ContentsId selectedDuty;
            string? selectedEnglishDescription;
            IReadOnlyDictionary<string, ContentsId>? listIds = null;
            if (journalDetailOwner == JournalDetailOwner.RaidFinder)
            {
                ReadRaidFinderAgentState(out selectedDuty, out selectedEnglishDescription);
            }
            else
            {
                ReadContentsFinderAgentState(_contentListIds, out selectedDuty, out selectedEnglishDescription);
                listIds = _contentListIds;
            }

            TranslateDutyJournalDetailCore(
                _swapper,
                detailAddon,
                selectedDuty,
                selectedEnglishDescription,
                listIds,
                dutyLookup,
                translateNames,
                translateDescriptions,
                showEnglish,
                _log);
            _lastJournalDetailSignature = ComputeDutyJournalDetailSignature(detailAddon, journalDetailOwner);
            _swapper.RecordVisibleTextFingerprint(addonName, addon, includeListRenderers: false);
            sawVisibleText = _swapper.HasEntries(addonName) || _swapper.GetFingerprint(addonName) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsFinderConfirmAddon, StringComparison.Ordinal))
        {
            ReadPoppedQueueEntry(out var poppedDuty, out var queuedRouletteId);
            TranslateContentsFinderConfirmCore(
                _swapper,
                addon,
                poppedDuty,
                queuedRouletteId,
                dutyLookup,
                translateNames,
                showEnglish);
            sawVisibleText = _swapper.HasEntries(addonName)
                             || _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsFinderStatusAddon, StringComparison.Ordinal))
        {
            ReadPoppedQueueEntry(out var poppedDuty, out var queuedRouletteId);
            TranslateContentsFinderStatusCore(
                _swapper,
                addon,
                poppedDuty,
                queuedRouletteId,
                dutyLookup,
                translateNames,
                showEnglish);
            _swapper.RecordVisibleTextFingerprint(addonName, addon, includeListRenderers: true);
            sawVisibleText = _swapper.HasEntries(addonName) || _swapper.GetFingerprint(addonName) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsInfoAddon, StringComparison.Ordinal))
        {
            TranslateContentsInfoCore(
                _swapper,
                addon,
                dutyLookup,
                translateNames,
                translateDescriptions,
                showEnglish,
                _log);
            _swapper.RecordVisibleTextFingerprint(addonName, addon, includeListRenderers: true);
            sawVisibleText = _swapper.HasEntries(addonName) || _swapper.GetFingerprint(addonName) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsNoteAddon, StringComparison.Ordinal))
        {
            TranslateContentsNoteCore(
                _swapper,
                addon,
                dutyLookup,
                translateNames,
                translateDescriptions,
                showEnglish,
                _log);
            _swapper.RecordVisibleTextFingerprint(addonName, addon, includeListRenderers: true);
            sawVisibleText = _swapper.HasEntries(addonName) || _swapper.GetFingerprint(addonName) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupAddon, StringComparison.Ordinal))
        {
            // Capture pre-swap English signature BEFORE swapping because PostDraw restores English.
            _lastLfgAgentSignature = ComputeLfgAgentSignature();
            _lastLfgSignature = ComputeLfgSignature(addon);
            _swapper.RecordFingerprint(addonName, _lastLfgSignature);
            TranslateLookingForGroupCore(
                _swapper,
                addon,
                _lfgLiveNodes,
                dutyLookup,
                translateNames,
                showEnglish);
            sawVisibleText = _swapper.HasEntries(addonName)
                             || _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupDetailAddon, StringComparison.Ordinal))
        {
            var detailAddon = (AddonLookingForGroupDetail*)addon;
            var lastViewedDutyId = ReadLastViewedLfgDutyId();
            _lastLfgDetailSignature = ComputeLfgDetailSignature(detailAddon);
            var mapShowEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Map).ShowEnglish;
            TranslateLookingForGroupDetailCore(
                _swapper,
                detailAddon,
                lastViewedDutyId,
                dutyLookup,
                surfaceLookup,
                translateNames,
                showEnglish,
                translateLocationPlace,
                mapShowEnglish);
            sawVisibleText = _swapper.HasEntries(addonName)
                             || _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: false) != AtkHash.OffsetBasis;
        }

        _swapper.MarkScanned(addonName, clearDirty: true, settledEmpty: sawVisibleText);
    }

    internal static bool TranslateContentsFinderCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        ContentsId selectedDuty,
        string? selectedEnglishDescription,
        IReadOnlyDictionary<string, ContentsId>? contentListIdsByEnglish,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        PluginLog? log = null)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(DutyTextPolicy.ContentsFinderAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsFinderAddon);

        var swappedAny = false;
        var loggedFitFailure = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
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
                if (SwapDescriptionText(
                        swapper,
                        DutyTextPolicy.ContentsFinderAddon,
                        node,
                        descCn,
                        NodeFitMode.WrapMultiLine))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDescriptionFitFailure(log, swapper, DutyTextPolicy.ContentsFinderAddon, node, NodeFitMode.WrapMultiLine, descCn.Length);
                }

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
                if (SwapPreservingRowLayout(swapper, DutyTextPolicy.ContentsFinderAddon, node, nameCn))
                    swappedAny = true;
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates the High-end Duty (<c>RaidFinder</c>) duty list and category headers.
    /// Descriptions for the selected duty live in the embedded <c>JournalDetail</c> child addon.
    /// </summary>
    internal static bool TranslateRaidFinderCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        ContentsId selectedDuty,
        DutyLookup lookup,
        bool translateNames,
        bool showEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        swapper.BindAddon(DutyTextPolicy.RaidFinderAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(DutyTextPolicy.RaidFinderAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryResolveContentsFinderName(
                    text,
                    selectedDuty,
                    contentListIdsByEnglish: null,
                    lookup,
                    showEnglish,
                    out var nameCn)
                && SwapPreservingRowLayout(swapper, DutyTextPolicy.RaidFinderAddon, node, nameCn))
            {
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates the <c>JournalDetail</c> child addon hosted inside Duty Finder
    /// (<c>ContentsFinder</c>) and High-end Duty (<c>RaidFinder</c>) via <c>AtkAddonControl</c>.
    /// Translates <see cref="AddonJournalDetail.DutyNameTextNode"/> (<c>Duties</c>) and the duty
    /// or roulette description inside <see cref="AddonJournalDetail.JournalCanvasNode"/>
    /// (<c>DutyDescriptions</c>), keeping <c>maxWrapExtraHeight = 0</c> so the canvas scroll and
    /// Information/Requirements/Reward sections below stay aligned.
    /// </summary>
    internal static bool TranslateDutyJournalDetailCore(
        DrawNodeSwapper swapper,
        AddonJournalDetail* addon,
        ContentsId selectedDuty,
        string? selectedEnglishDescription,
        IReadOnlyDictionary<string, ContentsId>? contentListIdsByEnglish,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        PluginLog? log = null)
    {
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(DutyTextPolicy.JournalDetailAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);

        var titleNode = addon->DutyNameTextNode;
        if (titleNode is not null && titleNode->AtkResNode.Type == NodeType.Text)
            swapper.AddNode(titleNode);
        else
            titleNode = null;

        CollectJournalCanvasTextNodes(swapper, addon->JournalCanvasNode);
        swapper.PruneToCollectedNodes(DutyTextPolicy.JournalDetailAddon);

        var swappedAny = false;
        var loggedFitFailure = false;

        if (translateNames && IsNodeVisible(titleNode))
        {
            var titleText = SeStringNodeText.ReadNodePlainText(titleNode);
            if (!string.IsNullOrWhiteSpace(titleText)
                && TryResolveContentsFinderName(
                    titleText,
                    selectedDuty,
                    contentListIdsByEnglish,
                    lookup,
                    showEnglish,
                    out var translatedTitle))
            {
                var titleFitMode = (titleNode->TextFlags & TextFlags.MultiLine) != 0
                    ? NodeFitMode.PreserveLayout
                    : NodeFitMode.GrowSingleLine;
                if (swapper.SwapUtf8(
                        DutyTextPolicy.JournalDetailAddon,
                        titleNode,
                        translatedTitle,
                        DrawNodeSwapper.ToNullTerminatedUtf8(translatedTitle),
                        titleFitMode,
                        maxWrapExtraHeight: 0))
                {
                    swappedAny = true;
                }
            }
        }

        if (!translateDescriptions)
            return swappedAny;

        HashSet<nint>? excludedButtons = null;
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AcceptMapButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->InitiateButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AbandonDeclineButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AtkComponentButton2C8, ref excludedButtons);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (node == titleNode
                || !IsNodeVisible(node)
                || (excludedButtons is not null && excludedButtons.Contains(address)))
            {
                continue;
            }

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryResolveContentsFinderDescription(
                    text,
                    selectedDuty,
                    selectedEnglishDescription,
                    node,
                    lookup,
                    out var descCn))
            {
                if (SwapDescriptionText(
                        swapper,
                        DutyTextPolicy.JournalDetailAddon,
                        node,
                        descCn,
                        NodeFitMode.WrapMultiLine))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDescriptionFitFailure(log, swapper, DutyTextPolicy.JournalDetailAddon, node, NodeFitMode.WrapMultiLine, descCn.Length);
                }
            }
        }

        return swappedAny;
    }

    internal static bool TranslateContentsFinderConfirmCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        ContentsId poppedDuty,
        byte queuedRouletteId,
        DutyLookup lookup,
        bool translateNames,
        bool showEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        swapper.BindAddon(DutyTextPolicy.ContentsFinderConfirmAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsFinderConfirmAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryResolvePoppedConfirmText(text, poppedDuty, queuedRouletteId, lookup, showEnglish, out var translated))
            {
                var fitMode = (node->TextFlags & TextFlags.MultiLine) != 0
                    ? NodeFitMode.PreserveLayout
                    : NodeFitMode.GrowSingleLine;
                if (swapper.SwapText(
                        DutyTextPolicy.ContentsFinderConfirmAddon,
                        node,
                        translated,
                        fitMode,
                        maxWrapExtraHeight: 0))
                {
                    swappedAny = true;
                }
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates queued duty and roulette titles in <c>ContentsFinderStatus</c> (Duty Queue
    /// progress window) while preserving persistent row layout.
    /// </summary>
    internal static bool TranslateContentsFinderStatusCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        ContentsId poppedDuty,
        byte queuedRouletteId,
        DutyLookup lookup,
        bool translateNames,
        bool showEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        swapper.BindAddon(DutyTextPolicy.ContentsFinderStatusAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsFinderStatusAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryResolvePoppedConfirmText(text, poppedDuty, queuedRouletteId, lookup, showEnglish, out var translated)
                && SwapPreservingRowLayout(swapper, DutyTextPolicy.ContentsFinderStatusAddon, node, translated))
            {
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
        bool showEnglish,
        PluginLog? log = null)
        => TranslateDutyListWithDescriptionsCore(
            swapper,
            DutyTextPolicy.ContentsInfoAddon,
            addon,
            lookup,
            translateNames,
            translateDescriptions,
            showEnglish,
            log);

    /// <summary>
    /// Translates Challenge Log (<c>ContentsNote</c>) challenge titles and categories (<c>Duties</c>)
    /// alongside challenge descriptions (<c>DutyDescriptions</c>), preserving row layout and keeping
    /// <c>maxWrapExtraHeight = 0</c>.
    /// </summary>
    internal static bool TranslateContentsNoteCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        PluginLog? log = null)
        => TranslateDutyListWithDescriptionsCore(
            swapper,
            DutyTextPolicy.ContentsNoteAddon,
            addon,
            lookup,
            translateNames,
            translateDescriptions,
            showEnglish,
            log);

    private static bool TranslateDutyListWithDescriptionsCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        PluginLog? log)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(addonName, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(addonName);

        var swappedAny = false;
        var loggedFitFailure = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!AtkNodeHelpers.IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (translateNames
                && DutyTextPolicy.TryTranslateWithAffixes(
                    text,
                    core => ResolveDutyOrCategoryForDisplay(core, includeContentsNote: true, lookup, showEnglish),
                    out var translatedName))
            {
                if (SwapPreservingRowLayout(swapper, addonName, node, translatedName))
                    swappedAny = true;
                continue;
            }

            if (translateDescriptions && lookup.TryResolveAnyDescriptionByEnglish(text, out var descCn))
            {
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.PreserveLayout;
                if (SwapDescriptionText(swapper, addonName, node, descCn, fitMode))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDescriptionFitFailure(log, swapper, addonName, node, fitMode, descCn.Length);
                }
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates <c>LookingForGroup</c> (Party Finder list) duty names and category labels ONLY.
    /// Discovers <c>List</c>/<c>TreeList</c> and <c>RadioButton</c>/<c>Button</c> components from
    /// <c>addon-&gt;UldManager.NodeList</c> without high-offset <c>AddonLookingForGroup*</c> casts,
    /// using exact <c>ContentFinderCondition</c>/<c>ContentRoulette</c> (and category) matches so
    /// player PF comments and player leader names are never modified.
    /// </summary>
    internal static bool TranslateLookingForGroupCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        HashSet<nint> liveNodesScratch,
        DutyLookup lookup,
        bool translateNames,
        bool showEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        swapper.BindAddon(DutyTextPolicy.LookingForGroupAddon, addon);
        liveNodesScratch.Clear();

        var swappedAny = false;

        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
            {
                var resNode = addon->UldManager.NodeList[i];
                if (resNode is null || (ushort)resNode->Type < 1000)
                    continue;

                var component = ((AtkComponentNode*)resNode)->Component;
                if (!DrawNodeSwapper.TryGetComponentType(component, out var componentType))
                    continue;

                if (componentType is ComponentType.List or ComponentType.TreeList)
                {
                    var list = componentType == ComponentType.TreeList
                        ? &((AtkComponentTreeList*)component)->AtkComponentList
                        : (AtkComponentList*)component;
                    swappedAny |= TranslateLfgListComponent(swapper, resNode, list, liveNodesScratch, lookup, showEnglish);
                }
                else if (componentType is ComponentType.RadioButton or ComponentType.Button)
                {
                    swappedAny |= TranslateLfgCategoryButton(swapper, resNode, (AtkComponentButton*)component, liveNodesScratch, lookup);
                }
            }
        }

        swapper.PruneMissingNodes(DutyTextPolicy.LookingForGroupAddon, liveNodesScratch);
        return swappedAny;
    }

    private static bool TranslateLfgCategoryButton(
        DrawNodeSwapper swapper,
        AtkResNode* buttonNode,
        AtkComponentButton* button,
        HashSet<nint> liveNodesScratch,
        DutyLookup lookup)
    {
        var nodes = swapper.CollectTextNodesFrom(buttonNode);
        if (button is not null && button->ButtonTextNode is not null)
            swapper.AddNode(button->ButtonTextNode);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            liveNodesScratch.Add(address);
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text) || text.IndexOfAny(['\r', '\n']) >= 0)
                continue;

            if (lookup.TryResolveCategoryLabelByEnglish(text, out var catCn))
            {
                if (swapper.SwapText(DutyTextPolicy.LookingForGroupAddon, node, catCn, NodeFitMode.FitColumnEllipsis))
                    swappedAny = true;
            }
        }

        return swappedAny;
    }

    private static bool TranslateLfgListComponent(
        DrawNodeSwapper swapper,
        AtkResNode* listNode,
        AtkComponentList* list,
        HashSet<nint> liveNodesScratch,
        DutyLookup lookup,
        bool showEnglish)
    {
        var nodes = swapper.CollectTextNodesFrom(listNode);
        swapper.AddComponentListRendererNodes(list);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            liveNodesScratch.Add(address);
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            // PF listing comments live in multi-line text nodes even when the player typed a
            // single line; duty titles in PF rows are single-line nodes.
            if ((node->TextFlags & TextFlags.MultiLine) != 0)
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text) || text.IndexOfAny(['\r', '\n']) >= 0)
                continue;

            // Match ONLY exact ContentFinderCondition / ContentRoulette names without affix
            // stripping so player PF comments ("• Ocean Fishing 0/8") or leader names are never
            // translated.
            var trimmed = text.Trim();
            string? translated = null;
            if (lookup.TryResolveDutyNameByEnglish(trimmed, out var dutyCn, out var dutyId, out var matchedDutyEn))
            {
                var cleanEn = lookup.TryGetEnglishDutyName(dutyId, out var expectedEn)
                    ? DutyLookup.NormalizeKey(expectedEn)
                    : matchedDutyEn;
                translated = DutyTextPolicy.FormatDutyName(dutyCn, cleanEn, showEnglish);
            }
            else if (lookup.TryResolveRouletteNameByEnglish(trimmed, out var rouletteCn, out var rouletteId, out var matchedRouletteEn))
            {
                var cleanEn = lookup.TryGetEnglishRouletteName(rouletteId, out var expectedEn)
                    ? DutyLookup.NormalizeKey(expectedEn)
                    : matchedRouletteEn;
                translated = DutyTextPolicy.FormatDutyName(rouletteCn, cleanEn, showEnglish);
            }

            if (!string.IsNullOrEmpty(translated)
                && swapper.SwapText(DutyTextPolicy.LookingForGroupAddon, node, translated, NodeFitMode.FitColumnEllipsis))
            {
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
        if (addon is null || (!translateNames && !translateLocationPlace))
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

        if (dutyNode is not null
            && dutyNode->AtkResNode.Type == NodeType.Text
            && dutyNode != forbiddenDescNode
            && dutyNode != forbiddenLeaderNode)
        {
            swapper.AddNode(dutyNode);
        }
        else
        {
            dutyNode = null;
        }

        if (locationNode is not null
            && locationNode->AtkResNode.Type == NodeType.Text
            && locationNode != forbiddenDescNode
            && locationNode != forbiddenLeaderNode)
        {
            swapper.AddNode(locationNode);
        }
        else
        {
            locationNode = null;
        }

        swapper.PruneToCollectedNodes(DutyTextPolicy.LookingForGroupDetailAddon);

        var swappedAny = false;

        if (translateNames && IsNodeVisible(dutyNode))
        {
            var text = SeStringNodeText.ReadNodePlainText(dutyNode);
            if (!string.IsNullOrWhiteSpace(text)
                && TryResolveDutyTitleForConditionId(text, lastViewedDutyId, lookup, showEnglish, out var translatedDuty))
            {
                if (swapper.SwapText(
                        DutyTextPolicy.LookingForGroupDetailAddon,
                        dutyNode,
                        translatedDuty,
                        NodeFitMode.FitColumnEllipsis))
                {
                    swappedAny = true;
                }
            }
        }

        if (IsNodeVisible(locationNode))
        {
            var locText = SeStringNodeText.ReadNodePlainText(locationNode);
            if (!string.IsNullOrWhiteSpace(locText))
            {
                string? translatedLocation = null;

                if (translateNames
                    && DutyTextPolicy.TryTranslateWithAffixes(
                        locText,
                        core => ResolveDutyOrCategoryForDisplay(core, includeContentsNote: false, lookup, showEnglish),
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

                if (!string.IsNullOrEmpty(translatedLocation)
                    && swapper.SwapText(
                        DutyTextPolicy.LookingForGroupDetailAddon,
                        locationNode,
                        translatedLocation,
                        NodeFitMode.FitColumnEllipsis))
                {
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
                && selectedDuty.Id != 0
                && lookup.MatchesEnglishRouletteDescriptionOrUnknown(selectedDuty.Id, nodeText)
                && lookup.TryResolveRouletteDescriptionById(selectedDuty.Id, out var rawRouletteCn))
            {
                chineseDesc = DutyTextPolicy.ApplyRouletteResetHour(rawRouletteCn, nodeText);
                return true;
            }

            if (selectedDuty.ContentType != ContentsType.Roulette
                && selectedDuty.Id != 0
                && lookup.MatchesEnglishDutyDescriptionOrUnknown(selectedDuty.Id, nodeText)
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
                    && TryGetContentListId(contentListIdsByEnglish, core, out var listId, out var matchedKey))
                {
                    if (listId.ContentType == ContentsType.Roulette)
                    {
                        if (lookup.TryResolveRouletteNameById(listId.Id, out var rCn))
                        {
                            var en = lookup.TryGetEnglishRouletteName(listId.Id, out var expectedRouletteEn)
                                ? DutyLookup.NormalizeKey(expectedRouletteEn)
                                : matchedKey;
                            return DutyTextPolicy.FormatDutyName(rCn, en, showEnglish);
                        }
                    }
                    else if (listId.Id != 0 && lookup.TryResolveDutyNameById(listId.Id, out var dCn))
                    {
                        var en = lookup.TryGetEnglishDutyName(listId.Id, out var expectedDutyEn)
                            ? DutyLookup.NormalizeKey(expectedDutyEn)
                            : matchedKey;
                        return DutyTextPolicy.FormatDutyName(dCn, en, showEnglish);
                    }
                }

                return ResolveDutyOrCategoryForDisplay(core, includeContentsNote: false, lookup, showEnglish);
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
            core => ResolveDutyOrCategoryForDisplay(core, includeContentsNote: false, lookup, showEnglish),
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

        var normalizedExpected = DutyLookup.NormalizeKey(expectedEnglish);
        if (normalizedExpected.Length == 0)
            return false;

        var trimmed = nodeText.Trim();
        if (MatchesExpectedEnglishTitle(trimmed, normalizedExpected))
        {
            translated = DutyTextPolicy.FormatDutyName(chinese, normalizedExpected, showEnglish);
            return true;
        }

        var (prefix, core, suffix) = DutyTextPolicy.SplitAffixes(nodeText);
        if (core.Length > 0 && MatchesExpectedEnglishTitle(core, normalizedExpected))
        {
            translated = string.Concat(prefix, DutyTextPolicy.FormatDutyName(chinese, normalizedExpected, showEnglish), suffix);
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
                var normalizedExpected = DutyLookup.NormalizeKey(expectedEn);
                if (normalizedExpected.Length > 0 && MatchesExpectedEnglishTitle(trimmed, normalizedExpected))
                {
                    translated = DutyTextPolicy.FormatDutyName(idChinese, normalizedExpected, showEnglish);
                    return true;
                }

                if (normalizedExpected.Length > 0 && core.Length > 0 && MatchesExpectedEnglishTitle(core, normalizedExpected))
                {
                    translated = string.Concat(prefix, DutyTextPolicy.FormatDutyName(idChinese, normalizedExpected, showEnglish), suffix);
                    return true;
                }
            }
            else if (core.Length > 0 && !string.Equals(core, trimmed, StringComparison.Ordinal))
            {
                translated = string.Concat(prefix, DutyTextPolicy.FormatDutyName(idChinese, DutyLookup.NormalizeKey(core), showEnglish), suffix);
                return true;
            }
            else
            {
                translated = DutyTextPolicy.FormatDutyName(idChinese, DutyLookup.NormalizeKey(trimmed), showEnglish);
                return true;
            }
        }

        return DutyTextPolicy.TryTranslateWithAffixes(
            nodeText,
            core => ResolveDutyOrCategoryForDisplay(core, includeContentsNote: false, lookup, showEnglish),
            out translated);
    }

    private static string? ResolveDutyOrCategoryForDisplay(
        string rawCore,
        bool includeContentsNote,
        DutyLookup lookup,
        bool showEnglish)
    {
        if (!lookup.TryResolveDutyOrCategoryByEnglish(
                rawCore,
                includeContentsNote,
                out var cn,
                out var bilingual,
                out var matchedEnglishKey))
        {
            return null;
        }

        return bilingual ? DutyTextPolicy.FormatDutyName(cn, matchedEnglishKey, showEnglish) : cn;
    }

    private static bool TryGetContentListId(
        IReadOnlyDictionary<string, ContentsId> contentListIdsByEnglish,
        string rawCore,
        out ContentsId contentsId,
        out string matchedKey)
    {
        matchedKey = DutyLookup.NormalizeKey(rawCore);
        if (matchedKey.Length == 0)
        {
            contentsId = default;
            return false;
        }

        if (contentListIdsByEnglish.TryGetValue(matchedKey, out contentsId))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawCore, matchedKey, out var softKey)
            && contentListIdsByEnglish.TryGetValue(softKey, out contentsId))
        {
            matchedKey = softKey;
            return true;
        }

        contentsId = default;
        return false;
    }

    private static bool MatchesExpectedEnglishTitle(string rawText, string normalizedExpected)
    {
        var normalized = DutyLookup.NormalizeKey(rawText);
        if (normalized.Length == 0)
            return false;

        if (string.Equals(normalized, normalizedExpected, StringComparison.OrdinalIgnoreCase))
            return true;

        return WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawText, normalized, out var softKey)
               && string.Equals(softKey, normalizedExpected, StringComparison.OrdinalIgnoreCase);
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

        selectedDuty = DutyTextPolicy.ResolveFallbackSelectedDuty(
            agent->SelectedDuty,
            agent->InterfaceSub.SelectedDutyId,
            agent->SelectedTab);

        var desc = SeStringNodeText.ReadUtf8PlainText(ref agent->InterfaceSub.Description);
        if (!string.IsNullOrWhiteSpace(desc))
            selectedEnglishDescription = desc;

        var rawCount = agent->ContentList.LongCount;
        var count = rawCount > 0 ? (int)Math.Min(rawCount, 4096) : 0;
        for (var i = 0; i < count; i++)
        {
            var entry = agent->ContentList[i].Value;
            if (entry is null || entry->Id.Id == 0)
                continue;

            var name = SeStringNodeText.ReadUtf8PlainText(ref entry->Name);
            var key = DutyLookup.NormalizeKey(name);
            if (key.Length > 0)
                contentListIds.TryAdd(key, entry->Id);
        }
    }

    private static void ReadRaidFinderAgentState(
        out ContentsId selectedDuty,
        out string? selectedEnglishDescription)
    {
        selectedDuty = default;
        selectedEnglishDescription = null;

        var agent = AgentRaidFinder.Instance();
        if (agent is null)
            return;

        if (agent->InterfaceSub.SelectedDutyId > 0)
        {
            selectedDuty = new ContentsId
            {
                ContentType = ContentsType.Regular,
                Id = (uint)agent->InterfaceSub.SelectedDutyId,
            };
        }

        var desc = SeStringNodeText.ReadUtf8PlainText(ref agent->InterfaceSub.Description);
        if (!string.IsNullOrWhiteSpace(desc))
            selectedEnglishDescription = desc;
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

    private static ulong ComputeContentsFinderAgentSignature()
    {
        var hash = AtkHash.OffsetBasis;
        var agent = AgentContentsFinder.Instance();
        if (agent is not null)
        {
            hash = AtkHash.MixUInt(hash, (uint)agent->SelectedDuty.ContentType);
            hash = AtkHash.MixUInt(hash, agent->SelectedDuty.Id);
            hash = AtkHash.MixUInt(hash, (uint)agent->InterfaceSub.SelectedDutyId);
            hash = AtkHash.MixUInt(hash, agent->SelectedTab);
            hash = AtkHash.MixUtf8Span(hash, agent->InterfaceSub.Description.AsSpan());
        }

        return hash;
    }

    private static ulong ComputeRaidFinderAgentSignature()
    {
        var hash = AtkHash.OffsetBasis;
        var agent = AgentRaidFinder.Instance();
        if (agent is not null)
        {
            hash = AtkHash.MixUInt(hash, agent->SelectedTab);
            hash = AtkHash.MixUInt(hash, agent->SelectedEntry);
            hash = AtkHash.MixUInt(hash, (uint)agent->InterfaceSub.SelectedDutyId);
        }

        return hash;
    }

    private static ulong ComputeLfgAgentSignature()
    {
        var hash = AtkHash.OffsetBasis;
        var agent = AgentLookingForGroup.Instance();
        if (agent is not null)
        {
            hash = AtkHash.MixUInt(hash, agent->NumberOfListingsDisplayed);
            hash = AtkHash.MixUInt(hash, agent->CategoryTab);
            hash = AtkHash.MixUInt(hash, agent->SearchAreaTab);
            hash = AtkHash.MixUInt(hash, agent->GroupTypeTab);
        }

        return hash;
    }

    private static ulong ComputeDutyJournalDetailSignature(AddonJournalDetail* addon, JournalDetailOwner owner)
    {
        ContentsId selectedDuty = default;
        byte selectedTab = 0;
        ReadOnlySpan<byte> agentDesc = default;

        if (owner == JournalDetailOwner.RaidFinder)
        {
            var agent = AgentRaidFinder.Instance();
            if (agent is not null)
            {
                if (agent->InterfaceSub.SelectedDutyId > 0)
                    selectedDuty = new ContentsId { ContentType = ContentsType.Regular, Id = (uint)agent->InterfaceSub.SelectedDutyId };
                selectedTab = (byte)agent->SelectedTab;
                agentDesc = agent->InterfaceSub.Description.AsSpan();
            }
        }
        else
        {
            var agent = AgentContentsFinder.Instance();
            if (agent is not null)
            {
                selectedDuty = DutyTextPolicy.ResolveFallbackSelectedDuty(
                    agent->SelectedDuty,
                    agent->InterfaceSub.SelectedDutyId,
                    agent->SelectedTab);
                selectedTab = agent->SelectedTab;
                agentDesc = agent->InterfaceSub.Description.AsSpan();
            }
        }

        return ComputeDutyJournalDetailSignature(addon, owner, selectedDuty, selectedTab, agentDesc);
    }

    internal static ulong ComputeDutyJournalDetailSignature(
        AddonJournalDetail* addon,
        JournalDetailOwner owner,
        ContentsId selectedDuty,
        byte selectedTab,
        ReadOnlySpan<byte> agentDescriptionBytes)
    {
        var hash = AtkHash.OffsetBasis;
        hash = AtkHash.MixUInt(hash, (uint)owner);
        hash = AtkHash.MixUInt(hash, (uint)selectedDuty.ContentType);
        hash = AtkHash.MixUInt(hash, selectedDuty.Id);
        hash = AtkHash.MixUInt(hash, selectedTab);
        hash = AtkHash.MixUtf8Span(hash, agentDescriptionBytes);

        if (addon is not null
            && addon->DutyNameTextNode is not null
            && addon->DutyNameTextNode->AtkResNode.Type == NodeType.Text)
        {
            hash = AtkHash.MixNodeText(hash, addon->DutyNameTextNode);
        }

        return hash;
    }

    internal static ulong ComputeContentsFinderAddonSignature(AtkUnitBase* addon)
    {
        var hash = AtkHash.OffsetBasis;
        if (addon is null || addon->UldManager.NodeList is null)
            return hash;

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var resNode = addon->UldManager.NodeList[i];
            if (resNode is null || (ushort)resNode->Type < 1000)
                continue;

            var component = ((AtkComponentNode*)resNode)->Component;
            if (!DrawNodeSwapper.TryGetComponentType(component, out var componentType))
                continue;

            if (componentType == ComponentType.RadioButton)
            {
                hash = AtkHash.MixUInt(hash, ((AtkComponentRadioButton*)component)->Flags);
            }
            else if (componentType == ComponentType.TreeList)
            {
                var treeList = (AtkComponentTreeList*)component;
                hash = AtkHash.MixUInt(hash, treeList->ItemCount);
                hash = AtkHash.MixComponentList(hash, &treeList->AtkComponentList, maxRows: 24, includeSelectedIndex: false);
            }
            else if (componentType == ComponentType.List)
            {
                hash = AtkHash.MixComponentList(hash, (AtkComponentList*)component, maxRows: 24, includeSelectedIndex: false);
            }
        }

        return hash;
    }

    private static ulong ComputeLfgSignature(AtkUnitBase* addon)
    {
        var hash = ComputeLfgAddonSignature(addon);

        var agent = AgentLookingForGroup.Instance();
        if (agent is not null)
        {
            hash = AtkHash.MixUInt(hash, agent->NumberOfListingsDisplayed);
            hash = AtkHash.MixUInt(hash, agent->CategoryTab);
            hash = AtkHash.MixUInt(hash, agent->SearchAreaTab);
            hash = AtkHash.MixUInt(hash, agent->GroupTypeTab);
        }

        return hash;
    }

    internal static ulong ComputeLfgAddonSignature(AtkUnitBase* addon)
    {
        var hash = AtkHash.OffsetBasis;
        if (addon is null || addon->UldManager.NodeList is null)
            return hash;

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var resNode = addon->UldManager.NodeList[i];
            if (resNode is null)
                continue;

            if (resNode->Type == NodeType.Text)
            {
                var textNode = (AtkTextNode*)resNode;
                if (IsNodeVisible(textNode))
                    hash = AtkHash.MixNodeText(hash, textNode);
                continue;
            }

            if ((ushort)resNode->Type < 1000)
                continue;

            var component = ((AtkComponentNode*)resNode)->Component;
            if (!DrawNodeSwapper.TryGetComponentType(component, out var componentType))
                continue;

            if (componentType == ComponentType.RadioButton)
            {
                hash = AtkHash.MixUInt(hash, ((AtkComponentRadioButton*)component)->Flags);
            }
            else if (componentType == ComponentType.TreeList)
            {
                var treeList = (AtkComponentTreeList*)component;
                hash = AtkHash.MixUInt(hash, treeList->ItemCount);
                hash = AtkHash.MixComponentList(hash, &treeList->AtkComponentList, maxRows: 32, includeSelectedIndex: false);
            }
            else if (componentType == ComponentType.List)
            {
                hash = AtkHash.MixComponentList(hash, (AtkComponentList*)component, maxRows: 32, includeSelectedIndex: false);
            }
        }

        return hash;
    }

    private static ulong ComputeLfgDetailSignature(AddonLookingForGroupDetail* addon)
    {
        ulong listingId = 0;
        uint dutyId = 0;
        var agent = AgentLookingForGroup.Instance();
        if (agent is not null)
        {
            listingId = agent->LastViewedListing.ListingId;
            dutyId = agent->LastViewedListing.DutyId;
        }

        return ComputeLfgDetailSignature(listingId, dutyId, addon);
    }

    internal static ulong ComputeLfgDetailSignature(ulong listingId, uint dutyId, AddonLookingForGroupDetail* addon)
    {
        var hash = AtkHash.OffsetBasis;
        hash = AtkHash.MixUInt(hash, (uint)listingId);
        hash = AtkHash.MixUInt(hash, (uint)(listingId >> 32));
        hash = AtkHash.MixUInt(hash, dutyId);

        if (addon is not null)
        {
            var dutyNode = addon->DutyNameTextNode;
            if (dutyNode is not null
                && dutyNode->AtkResNode.Type == NodeType.Text
                && dutyNode != addon->DescriptionTextNode
                && dutyNode != addon->PartyLeaderTextNode)
            {
                hash = AtkHash.MixNodeText(hash, dutyNode);
            }

            var locationNode = addon->LocationTextNode;
            if (locationNode is not null
                && locationNode->AtkResNode.Type == NodeType.Text
                && locationNode != addon->DescriptionTextNode
                && locationNode != addon->PartyLeaderTextNode)
            {
                hash = AtkHash.MixNodeText(hash, locationNode);
            }
        }

        return hash;
    }

    private static bool SwapPreservingRowLayout(
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        string text)
        => swapper.SwapFittedPreserveLayout(addonName, node, text);

    private static bool SwapDescriptionText(
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        string translated,
        NodeFitMode fitMode)
    {
        // Always encode CR/LF as SeString NewLine (02 10 01 03) because most English duty
        // descriptions are single-paragraph plain UTF-8 while Chinese translations often contain
        // multi-paragraph <br> breaks.
        if (translated.IndexOfAny(['\r', '\n']) >= 0)
        {
            var encodedBytes = SeStringNodeText.EncodeSeStringWithNewLines(translated);
            return swapper.SwapUtf8(addonName, node, translated, encodedBytes, fitMode, maxWrapExtraHeight: 0);
        }

        if (fitMode == NodeFitMode.PreserveLayout)
            return SwapPreservingRowLayout(swapper, addonName, node, translated);

        return swapper.SwapText(addonName, node, translated, fitMode, maxWrapExtraHeight: 0);
    }

    private static void CollectJournalCanvasTextNodes(
        DrawNodeSwapper swapper,
        AtkComponentJournalCanvas* canvas)
    {
        if (canvas is null)
            return;

        var uld = &canvas->AtkComponentBase.UldManager;
        if (uld->RootNode is not null)
            AddSubtreeTextNodes(swapper, uld->RootNode, 0);

        if (uld->NodeList is not null)
        {
            for (var i = 0; i < uld->NodeListCount; i++)
                AddSingleNodeAndChildren(swapper, uld->NodeList[i], 0);
        }
    }

    private static void AddSubtreeTextNodes(DrawNodeSwapper swapper, AtkResNode* node, int depth)
    {
        if (node is null || depth > 16)
            return;

        AddSingleNodeAndChildren(swapper, node, depth);
        var steps = 0;
        for (var prev = node->PrevSiblingNode; prev is not null && prev != node && steps < 1024; prev = prev->PrevSiblingNode, steps++)
            AddSingleNodeAndChildren(swapper, prev, depth);

        steps = 0;
        for (var next = node->NextSiblingNode; next is not null && next != node && steps < 1024; next = next->NextSiblingNode, steps++)
            AddSingleNodeAndChildren(swapper, next, depth);
    }

    private static void AddSingleNodeAndChildren(DrawNodeSwapper swapper, AtkResNode* node, int depth)
    {
        if (node is null || depth > 16)
            return;

        if (node->Type == NodeType.Text)
            swapper.AddNode((AtkTextNode*)node);

        if (node->ChildNode is not null)
            AddSubtreeTextNodes(swapper, node->ChildNode, depth + 1);
    }

    private static void LogDescriptionFitFailure(
        PluginLog? log,
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        NodeFitMode fitMode,
        int translatedLength)
    {
        if (!swapper.TryLatchDiagnosticKey(addonName, $"fit:{node->NodeId}:{fitMode}:{translatedLength}"))
            return;

        log?.Debug(
            "Duty description swap did not fit on {Addon} (node {NodeId}, {Width}x{Height}, fit={FitMode}, len={Length}).",
            addonName,
            node->NodeId,
            node->Width,
            node->Height,
            fitMode,
            translatedLength);
    }

    private static bool IsNodeVisible(AtkTextNode* node)
        => AtkNodeHelpers.IsNodeVisible(node);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        AddonLifecycleRegistration.UnregisterStandard(
            _addonLifecycle,
            AddonNames,
            _onAddonEvent,
            DutyTextPolicy.RequiresPostDrawRestore);

        _swapper.RestoreAllLive(_gameGui, AddonNames, ResolveLiveAddon);
    }
}
