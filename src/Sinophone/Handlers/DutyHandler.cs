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
public sealed unsafe partial class DutyHandler : IDisposable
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
            JournalDetailHost.ClearCache();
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

        HookGuard.Run(_log, "Duty native restore", () =>
        {
            JournalDetailHost.ClearCache();
            ResetAllTracking();
            _swapper.RestoreAllLive(_gameGui, AddonNames, ResolveLiveAddon);
        });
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
            if (isJournalDetail)
            {
                if (liveAddon is null)
                    JournalDetailHost.ClearCache();
                else
                    JournalDetailHost.InvalidateCache(liveAddon);
            }

            // Never clear Duty's JournalDetail swaps when Quest Journal's JournalDetail hides.
            if (isJournalDetail && liveAddon is not null && !_swapper.IsBoundTo(addonName, liveAddon))
                return;

            _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonTracking(addonName);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            if (isJournalDetail)
            {
                if (liveAddon is null)
                    JournalDetailHost.ClearCache();
                else
                    JournalDetailHost.InvalidateCache(liveAddon);
            }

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

        JournalDetailHost.ClearCache();
        _swapper.RestoreAllLive(_gameGui, AddonNames, ResolveLiveAddon);
    }
}
