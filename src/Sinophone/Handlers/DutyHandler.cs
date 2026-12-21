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

    private const long FingerprintIntervalMs = 150;
    private const int MinRowTrimWidth = 80;

    private ulong _lastContentsFinderSignature;
    private ulong _contentsFinderFingerprint;
    private long _lastContentsFinderFingerprintTickMs;
    private ulong _lastRaidFinderSignature;
    private ulong _raidFinderFingerprint;
    private long _lastRaidFinderFingerprintTickMs;
    private ulong _lastJournalDetailSignature;
    private ulong _journalDetailFingerprint;
    private long _lastJournalDetailFingerprintTickMs;
    private ulong _contentsFinderStatusFingerprint;
    private long _lastContentsFinderStatusFingerprintTickMs;
    private ulong _contentsInfoFingerprint;
    private long _lastContentsInfoFingerprintTickMs;
    private ulong _contentsNoteFingerprint;
    private long _lastContentsNoteFingerprintTickMs;
    private ulong _lastLfgSignature;
    private ulong _lfgFingerprint;
    private long _lastLfgFingerprintTickMs;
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
            ResetAllTracking();
            RefreshCore(
                _swapper,
                _configuration,
                name => string.Equals(name, DutyTextPolicy.JournalDetailAddon, StringComparison.Ordinal)
                    ? (nint)JournalDetailHost.FindOwnedJournalDetail(_gameGui, dutyOwned: true)
                    : (nint)_gameGui.GetAddonByName<AtkUnitBase>(name, 1));
        });
    }

    internal static void RefreshCore(
        DrawNodeSwapper swapper,
        Configuration configuration,
        Func<string, nint> getLiveAddon)
    {
        if (!DutyTextPolicy.IsAnyDutyInGameText(configuration))
        {
            swapper.RestoreAll();
            return;
        }

        foreach (var addonName in AddonNames)
        {
            var liveAddon = (AtkUnitBase*)getLiveAddon(addonName);
            swapper.ClearAddon(addonName, liveAddon);

            // Never run TranslateAddon synchronously inside UiBuilder.Draw / OnTick; mark
            // enabled addons dirty so the next PreDraw translates without hitching (and
            // PostDraw-restored addons never hold Chinese between frames).
            if (DutyTextPolicy.IsAddonEnabled(configuration, addonName))
                swapper.MarkDirty(addonName);
        }
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        ResetAllTracking();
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
            var sig = ComputeContentsFinderSignature(liveAddon);
            if (sig != _lastContentsFinderSignature)
            {
                _lastContentsFinderSignature = sig;
                _swapper.MarkDirty(addonName);
            }
            else if (!_swapper.IsDirty(addonName))
            {
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true, ref _contentsFinderFingerprint, ref _lastContentsFinderFingerprintTickMs);
            }
        }
        else if (string.Equals(addonName, DutyTextPolicy.RaidFinderAddon, StringComparison.Ordinal))
        {
            var sig = ComputeRaidFinderSignature(liveAddon);
            if (sig != _lastRaidFinderSignature)
            {
                _lastRaidFinderSignature = sig;
                _swapper.MarkDirty(addonName);
            }
            else if (!_swapper.IsDirty(addonName))
            {
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true, ref _raidFinderFingerprint, ref _lastRaidFinderFingerprintTickMs);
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
            else if (!_swapper.IsDirty(addonName))
            {
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: false, ref _journalDetailFingerprint, ref _lastJournalDetailFingerprintTickMs);
            }
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsFinderStatusAddon, StringComparison.Ordinal))
        {
            if (!_swapper.IsDirty(addonName))
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true, ref _contentsFinderStatusFingerprint, ref _lastContentsFinderStatusFingerprintTickMs);
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsInfoAddon, StringComparison.Ordinal))
        {
            if (!_swapper.IsDirty(addonName))
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true, ref _contentsInfoFingerprint, ref _lastContentsInfoFingerprintTickMs);
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsNoteAddon, StringComparison.Ordinal))
        {
            if (!_swapper.IsDirty(addonName))
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true, ref _contentsNoteFingerprint, ref _lastContentsNoteFingerprintTickMs);
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupAddon, StringComparison.Ordinal))
        {
            // PostDraw restored English on the previous frame, so pre-swap signatures and
            // fingerprints are always compared against pre-swap English bytes.
            var sig = ComputeLfgSignature(liveAddon);
            if (sig != _lastLfgSignature)
            {
                _lastLfgSignature = sig;
                _swapper.MarkDirty(addonName);
            }
            else if (!_swapper.IsDirty(addonName))
            {
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true, ref _lfgFingerprint, ref _lastLfgFingerprintTickMs);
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

        var requiresPostDraw = DutyTextPolicy.RequiresPostDrawRestore(addonName);
        var changedByGame = requiresPostDraw
            ? _swapper.ApplyForDraw(addonName, liveAddon)
            : _swapper.SyncForDraw(addonName, liveAddon);

        if (changedByGame
            || _swapper.IsDirty(addonName)
            || _swapper.ShouldRetryEmptyScan(addonName, 250))
        {
            _swapper.ClearAddon(addonName, liveAddon);
            TranslateAddon(addonName, liveAddon, journalDetailOwner);
        }
    }

    private void CheckPeriodicFingerprint(
        string addonName,
        AtkUnitBase* liveAddon,
        bool includeListRenderers,
        ref ulong lastFingerprint,
        ref long lastTickMs)
    {
        var now = Environment.TickCount64;
        if (now - lastTickMs < FingerprintIntervalMs)
            return;

        lastTickMs = now;
        var fp = _swapper.ComputeVisibleTextFingerprint(liveAddon, includeListRenderers);
        if (fp != lastFingerprint)
            _swapper.MarkDirty(addonName);
    }

    private void ResetAllTracking()
    {
        _lastContentsFinderSignature = 0;
        _contentsFinderFingerprint = 0;
        _lastContentsFinderFingerprintTickMs = 0;
        _lastRaidFinderSignature = 0;
        _raidFinderFingerprint = 0;
        _lastRaidFinderFingerprintTickMs = 0;
        _lastJournalDetailSignature = 0;
        _journalDetailFingerprint = 0;
        _lastJournalDetailFingerprintTickMs = 0;
        _contentsFinderStatusFingerprint = 0;
        _lastContentsFinderStatusFingerprintTickMs = 0;
        _contentsInfoFingerprint = 0;
        _lastContentsInfoFingerprintTickMs = 0;
        _contentsNoteFingerprint = 0;
        _lastContentsNoteFingerprintTickMs = 0;
        _lastLfgSignature = 0;
        _lfgFingerprint = 0;
        _lastLfgFingerprintTickMs = 0;
        _lastLfgDetailSignature = 0;
    }

    private void ResetAddonTracking(string addonName)
    {
        if (string.Equals(addonName, DutyTextPolicy.ContentsFinderAddon, StringComparison.Ordinal))
        {
            _lastContentsFinderSignature = 0;
            _contentsFinderFingerprint = 0;
            _lastContentsFinderFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, DutyTextPolicy.RaidFinderAddon, StringComparison.Ordinal))
        {
            _lastRaidFinderSignature = 0;
            _raidFinderFingerprint = 0;
            _lastRaidFinderFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, DutyTextPolicy.JournalDetailAddon, StringComparison.Ordinal))
        {
            _lastJournalDetailSignature = 0;
            _journalDetailFingerprint = 0;
            _lastJournalDetailFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsFinderStatusAddon, StringComparison.Ordinal))
        {
            _contentsFinderStatusFingerprint = 0;
            _lastContentsFinderStatusFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsInfoAddon, StringComparison.Ordinal))
        {
            _contentsInfoFingerprint = 0;
            _lastContentsInfoFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, DutyTextPolicy.ContentsNoteAddon, StringComparison.Ordinal))
        {
            _contentsNoteFingerprint = 0;
            _lastContentsNoteFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupAddon, StringComparison.Ordinal))
        {
            _lastLfgSignature = 0;
            _lfgFingerprint = 0;
            _lastLfgFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupDetailAddon, StringComparison.Ordinal))
        {
            _lastLfgDetailSignature = 0;
        }
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon, JournalDetailOwner journalDetailOwner)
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
            _lastContentsFinderSignature = ComputeContentsFinderSignature(addon);
            _contentsFinderFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastContentsFinderFingerprintTickMs = Environment.TickCount64;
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
            _lastRaidFinderSignature = ComputeRaidFinderSignature(addon);
            _raidFinderFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastRaidFinderFingerprintTickMs = Environment.TickCount64;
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
            _journalDetailFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: false);
            _lastJournalDetailFingerprintTickMs = Environment.TickCount64;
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
            _contentsFinderStatusFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastContentsFinderStatusFingerprintTickMs = Environment.TickCount64;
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
            _contentsInfoFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastContentsInfoFingerprintTickMs = Environment.TickCount64;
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
            _contentsNoteFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastContentsNoteFingerprintTickMs = Environment.TickCount64;
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupAddon, StringComparison.Ordinal))
        {
            // Capture pre-swap English signature and fingerprint BEFORE swapping because PostDraw
            // restores English before the next PreDraw checks them.
            _lastLfgSignature = ComputeLfgSignature(addon);
            _lfgFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastLfgFingerprintTickMs = Environment.TickCount64;
            TranslateLookingForGroupCore(
                _swapper,
                addon,
                _lfgLiveNodes,
                dutyLookup,
                translateNames,
                showEnglish);
        }
        else if (string.Equals(addonName, DutyTextPolicy.LookingForGroupDetailAddon, StringComparison.Ordinal))
        {
            var detailAddon = (AddonLookingForGroupDetail*)addon;
            var lastViewedDutyId = ReadLastViewedLfgDutyId();
            _lastLfgDetailSignature = ComputeLfgDetailSignature(detailAddon);
            var translateLocationPlace = DutyTextPolicy.IsMapInGameText(_configuration);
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
        }

        // Always clear Dirty after a scan so empty/unmatched scans throttle via
        // ShouldRetryEmptyScan(addonName, 250) instead of scanning on every PreDraw frame.
        _swapper.MarkScanned(addonName, clearDirty: true);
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
                    LogDescriptionFitFailure(log, DutyTextPolicy.ContentsFinderAddon, node, NodeFitMode.WrapMultiLine, descCn.Length);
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
        CollectButtonSubtreeNodes(addon->AcceptMapButton, ref excludedButtons);
        CollectButtonSubtreeNodes(addon->InitiateButton, ref excludedButtons);
        CollectButtonSubtreeNodes(addon->AbandonDeclineButton, ref excludedButtons);
        CollectButtonSubtreeNodes(addon->AtkComponentButton2C8, ref excludedButtons);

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
                    LogDescriptionFitFailure(log, DutyTextPolicy.JournalDetailAddon, node, NodeFitMode.WrapMultiLine, descCn.Length);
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
    {
        if (addon is null)
            return false;

        swapper.BindAddon(DutyTextPolicy.ContentsInfoAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsInfoAddon);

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

            if (translateNames
                && DutyTextPolicy.TryTranslateWithAffixes(
                    text,
                    core => ResolveDutyOrCategoryForDisplay(core, includeContentsNote: true, lookup, showEnglish),
                    out var translatedName))
            {
                if (SwapPreservingRowLayout(swapper, DutyTextPolicy.ContentsInfoAddon, node, translatedName))
                    swappedAny = true;
                continue;
            }

            if (translateDescriptions && lookup.TryResolveAnyDescriptionByEnglish(text, out var descCn))
            {
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.PreserveLayout;
                if (SwapDescriptionText(
                        swapper,
                        DutyTextPolicy.ContentsInfoAddon,
                        node,
                        descCn,
                        fitMode))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDescriptionFitFailure(log, DutyTextPolicy.ContentsInfoAddon, node, fitMode, descCn.Length);
                }
            }
        }

        return swappedAny;
    }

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
    {
        if (addon is null)
            return false;

        swapper.BindAddon(DutyTextPolicy.ContentsNoteAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsNoteAddon);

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

            if (translateNames
                && DutyTextPolicy.TryTranslateWithAffixes(
                    text,
                    core => ResolveDutyOrCategoryForDisplay(core, includeContentsNote: true, lookup, showEnglish),
                    out var translatedName))
            {
                if (SwapPreservingRowLayout(swapper, DutyTextPolicy.ContentsNoteAddon, node, translatedName))
                    swappedAny = true;
                continue;
            }

            if (translateDescriptions && lookup.TryResolveAnyDescriptionByEnglish(text, out var descCn))
            {
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.PreserveLayout;
                if (SwapDescriptionText(
                        swapper,
                        DutyTextPolicy.ContentsNoteAddon,
                        node,
                        descCn,
                        fitMode))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDescriptionFitFailure(log, DutyTextPolicy.ContentsNoteAddon, node, fitMode, descCn.Length);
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
        if (list is not null
            && list->ItemRendererList is not null
            && list->ListLength > 0
            && list->AllocatedItemRendererListLength > 0)
        {
            var count = Math.Min(Math.Min(list->ListLength, list->AllocatedItemRendererListLength), 256);
            for (var i = 0; i < count; i++)
            {
                var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
                if (renderer is null)
                    continue;

                if (renderer->ButtonTextNode is not null)
                    swapper.AddNode(renderer->ButtonTextNode);

                var uld = &renderer->AtkComponentButton.AtkComponentBase.UldManager;
                if (uld->NodeList is not null)
                {
                    for (var j = 0; j < uld->NodeListCount; j++)
                    {
                        var child = uld->NodeList[j];
                        if (child is not null && child->Type == NodeType.Text)
                            swapper.AddNode((AtkTextNode*)child);
                    }
                }
            }
        }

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

        if (IsNodeVisible(dutyNode))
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

                if (DutyTextPolicy.TryTranslateWithAffixes(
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

    private static ulong ComputeContentsFinderSignature(AtkUnitBase* addon)
    {
        var hash = ComputeContentsFinderAddonSignature(addon);

        var agent = AgentContentsFinder.Instance();
        if (agent is not null)
        {
            hash = MixUInt(hash, (uint)agent->SelectedDuty.ContentType);
            hash = MixUInt(hash, agent->SelectedDuty.Id);
            hash = MixUInt(hash, (uint)agent->InterfaceSub.SelectedDutyId);
            hash = MixUInt(hash, agent->SelectedTab);
            hash = HashUtf8Span(hash, agent->InterfaceSub.Description.AsSpan());
        }

        return hash;
    }

    private static ulong ComputeRaidFinderSignature(AtkUnitBase* addon)
    {
        var hash = ComputeContentsFinderAddonSignature(addon);

        var agent = AgentRaidFinder.Instance();
        if (agent is not null)
        {
            hash = MixUInt(hash, agent->SelectedTab);
            hash = MixUInt(hash, agent->SelectedEntry);
            hash = MixUInt(hash, (uint)agent->InterfaceSub.SelectedDutyId);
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
        var hash = 14695981039346656037UL;
        hash = MixUInt(hash, (uint)owner);
        hash = MixUInt(hash, (uint)selectedDuty.ContentType);
        hash = MixUInt(hash, selectedDuty.Id);
        hash = MixUInt(hash, selectedTab);
        hash = HashUtf8Span(hash, agentDescriptionBytes);

        if (addon is not null
            && addon->DutyNameTextNode is not null
            && addon->DutyNameTextNode->AtkResNode.Type == NodeType.Text)
        {
            hash = HashNodeText(hash, addon->DutyNameTextNode);
        }

        return hash;
    }

    internal static ulong ComputeContentsFinderAddonSignature(AtkUnitBase* addon)
    {
        var hash = 14695981039346656037UL;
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
                hash = MixUInt(hash, ((AtkComponentRadioButton*)component)->Flags);
            }
            else if (componentType == ComponentType.TreeList)
            {
                var treeList = (AtkComponentTreeList*)component;
                hash = MixUInt(hash, treeList->ItemCount);
                hash = HashComponentListState(hash, &treeList->AtkComponentList, maxRows: 24);
            }
            else if (componentType == ComponentType.List)
            {
                hash = HashComponentListState(hash, (AtkComponentList*)component, maxRows: 24);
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
            hash = MixUInt(hash, agent->NumberOfListingsDisplayed);
            hash = MixUInt(hash, agent->CategoryTab);
            hash = MixUInt(hash, agent->SearchAreaTab);
            hash = MixUInt(hash, agent->GroupTypeTab);
        }

        return hash;
    }

    internal static ulong ComputeLfgAddonSignature(AtkUnitBase* addon)
    {
        var hash = 14695981039346656037UL;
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
                    hash = HashNodeText(hash, textNode);
                continue;
            }

            if ((ushort)resNode->Type < 1000)
                continue;

            var component = ((AtkComponentNode*)resNode)->Component;
            if (!DrawNodeSwapper.TryGetComponentType(component, out var componentType))
                continue;

            if (componentType == ComponentType.RadioButton)
            {
                hash = MixUInt(hash, ((AtkComponentRadioButton*)component)->Flags);
            }
            else if (componentType == ComponentType.TreeList)
            {
                var treeList = (AtkComponentTreeList*)component;
                hash = MixUInt(hash, treeList->ItemCount);
                hash = HashComponentListState(hash, &treeList->AtkComponentList, maxRows: 32);
            }
            else if (componentType == ComponentType.List)
            {
                hash = HashComponentListState(hash, (AtkComponentList*)component, maxRows: 32);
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
        var hash = 14695981039346656037UL;
        hash = MixUInt(hash, (uint)listingId);
        hash = MixUInt(hash, (uint)(listingId >> 32));
        hash = MixUInt(hash, dutyId);

        if (addon is not null)
        {
            var dutyNode = addon->DutyNameTextNode;
            if (dutyNode is not null
                && dutyNode->AtkResNode.Type == NodeType.Text
                && dutyNode != addon->DescriptionTextNode
                && dutyNode != addon->PartyLeaderTextNode)
            {
                hash = HashNodeText(hash, dutyNode);
            }

            var locationNode = addon->LocationTextNode;
            if (locationNode is not null
                && locationNode->AtkResNode.Type == NodeType.Text
                && locationNode != addon->DescriptionTextNode
                && locationNode != addon->PartyLeaderTextNode)
            {
                hash = HashNodeText(hash, locationNode);
            }
        }

        return hash;
    }

    private static ulong HashComponentListState(ulong hash, AtkComponentList* list, int maxRows)
    {
        if (list is null)
            return hash;

        hash = MixUInt(hash, (uint)list->FirstVisibleItemIndex);
        hash = MixUInt(hash, (uint)list->ScrollOffset);
        hash = MixUInt(hash, (uint)list->ListLength);

        if (list->ItemRendererList is null
            || list->ListLength <= 0
            || list->AllocatedItemRendererListLength <= 0)
        {
            return hash;
        }

        var count = Math.Min(Math.Min(list->ListLength, list->AllocatedItemRendererListLength), maxRows);
        for (var i = 0; i < count; i++)
        {
            var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
            if (renderer is null)
                continue;

            hash = HashNodeText(hash, renderer->ButtonTextNode);
            var uld = &renderer->AtkComponentButton.AtkComponentBase.UldManager;
            if (uld->NodeList is not null)
            {
                var nodeLimit = Math.Min((int)uld->NodeListCount, 12);
                for (var j = 0; j < nodeLimit; j++)
                {
                    var child = uld->NodeList[j];
                    if (child is not null && child->Type == NodeType.Text)
                        hash = HashNodeText(hash, (AtkTextNode*)child);
                }
            }
        }

        return hash;
    }

    private static ulong HashNodeText(ulong hash, AtkTextNode* node)
    {
        hash ^= 0xFF;
        hash *= 1099511628211UL;
        if (node is null)
            return hash;

        return HashUtf8Span(hash, node->NodeText.AsSpan());
    }

    private static ulong HashUtf8Span(ulong hash, ReadOnlySpan<byte> span)
    {
        hash ^= 0xFE;
        hash *= 1099511628211UL;
        for (var i = 0; i < span.Length; i++)
        {
            hash ^= span[i];
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private static ulong MixUInt(ulong hash, uint value)
    {
        hash ^= value;
        return hash * 1099511628211UL;
    }

    private static bool SwapPreservingRowLayout(
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        string text)
    {
        var maxWidth = swapper.GetColumnMaxWidth(addonName, node);
        var fittedText = maxWidth >= MinRowTrimWidth
            ? TextFitter.TruncateToFit(
                text,
                maxWidth,
                candidate => swapper.MeasureText(node, candidate).Width)
            : text;
        return swapper.SwapUtf8(
            addonName,
            node,
            text,
            DrawNodeSwapper.ToNullTerminatedUtf8(fittedText),
            NodeFitMode.PreserveLayout,
            maxWrapExtraHeight: 0);
    }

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

    private static void CollectButtonSubtreeNodes(AtkComponentButton* button, ref HashSet<nint>? excluded)
    {
        if (button is null)
            return;

        excluded ??= [];
        if (button->ButtonTextNode is not null)
            excluded.Add((nint)button->ButtonTextNode);

        var uld = &button->AtkComponentBase.UldManager;
        if (uld->RootNode is not null)
            CollectExcludedSubtree(uld->RootNode, excluded, 0);

        if (uld->NodeList is not null)
        {
            for (var i = 0; i < uld->NodeListCount; i++)
                CollectExcludedNodeAndChildren(uld->NodeList[i], excluded, 0);
        }
    }

    private static void CollectExcludedSubtree(AtkResNode* node, HashSet<nint> excluded, int depth)
    {
        if (node is null || depth > 12)
            return;

        CollectExcludedNodeAndChildren(node, excluded, depth);
        for (var prev = node->PrevSiblingNode; prev is not null; prev = prev->PrevSiblingNode)
        {
            if (!CollectExcludedNodeAndChildren(prev, excluded, depth))
                break;
        }

        for (var next = node->NextSiblingNode; next is not null; next = next->NextSiblingNode)
        {
            if (!CollectExcludedNodeAndChildren(next, excluded, depth))
                break;
        }
    }

    private static bool CollectExcludedNodeAndChildren(AtkResNode* node, HashSet<nint> excluded, int depth)
    {
        if (node is null || depth > 12 || !excluded.Add((nint)node))
            return false;

        if (node->ChildNode is not null)
            CollectExcludedSubtree(node->ChildNode, excluded, depth + 1);

        return true;
    }

    private static void LogDescriptionFitFailure(
        PluginLog? log,
        string addonName,
        AtkTextNode* node,
        NodeFitMode fitMode,
        int translatedLength)
    {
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
