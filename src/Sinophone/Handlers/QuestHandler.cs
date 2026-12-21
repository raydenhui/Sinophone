using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Translates quest titles, journal lists, quest details/objectives, accept/complete dialogs,
/// MSQ guide HUD, and Recommendations in compatible native (<c>InGameText</c>) mode across
/// <c>_ToDoList</c>, <c>Journal</c>, <c>JournalDetail</c>, <c>JournalAccept</c>,
/// <c>JournalResult</c>, <c>ScenarioTree</c>, and <c>RecommendList</c>.
/// </summary>
/// <remarks>
/// <c>Quests</c> (titles + journal category/genre headers) and <c>QuestDetails</c> (objectives +
/// journal summaries) are gated independently and yield whenever <see cref="NativeUiPolicy.Claims"/>
/// reports Native Page ownership. <c>JournalResult</c> and <c>JournalAccept</c> restore exact
/// original English bytes on <c>PostDraw</c> so automation plugins such as TextAdvance and
/// Questionable always read English between frames.
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class QuestHandler : IDisposable
{
    private static readonly string[] AddonNames =
    [
        QuestTextPolicy.ToDoListAddon,
        QuestTextPolicy.JournalAddon,
        QuestTextPolicy.JournalDetailAddon,
        QuestTextPolicy.JournalAcceptAddon,
        QuestTextPolicy.JournalResultAddon,
        QuestTextPolicy.ScenarioTreeAddon,
        QuestTextPolicy.RecommendListAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<TranslationStore?> _getStore;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly Func<string?> _getPlayerName;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly List<uint> _trackedQuestIds = [];
    private readonly List<uint> _trackedLeveIds = [];
    private readonly Dictionary<string, uint> _trackedQuestIdByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private const long FingerprintIntervalMs = 150;
    private const int MinRowTrimWidth = 80;

    private ulong _lastToDoSignature;
    private ulong _toDoFingerprint;
    private long _lastToDoFingerprintTickMs;
    private AddonScriptVersionState _toDoScriptVersion;
    private ulong _journalFingerprint;
    private long _lastJournalFingerprintTickMs;
    private ulong _lastJournalDetailSignature;
    private ulong _journalDetailFingerprint;
    private long _lastJournalDetailFingerprintTickMs;
    private AddonScriptVersionState _journalDetailScriptVersion;
    private AddonScriptVersionState _journalAcceptScriptVersion;
    private AddonScriptVersionState _journalResultScriptVersion;
    private ulong _lastScenarioTreeSignature;
    private ulong _scenarioTreeFingerprint;
    private long _lastScenarioTreeFingerprintTickMs;
    private ulong _recommendListFingerprint;
    private long _lastRecommendListFingerprintTickMs;
    private bool _disposed;

    public QuestHandler(
        IGameGui gameGui,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<TranslationStore?> getStore,
        Func<NativeSurfaceLookup?> getLookup,
        Func<string?> getPlayerName,
        IPluginLog log)
    {
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getStore = getStore;
        _getLookup = getLookup;
        _getPlayerName = getPlayerName;
        _log = new PluginLog(log, configuration, LogCategory.Plugin);
        _onAddonEvent = OnAddonEvent;

        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            if (QuestTextPolicy.RequiresPostDrawRestore(addonName))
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

        HookGuard.Run(_log, "Quest native refresh", () =>
        {
            ResetAllTracking();

            if (!QuestTextPolicy.IsAnyQuestInGameText(_configuration))
            {
                _swapper.RestoreAll();
                return;
            }

            foreach (var addonName in AddonNames)
            {
                var liveAddon = string.Equals(addonName, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal)
                    ? JournalDetailHost.FindOwnedJournalDetail(_gameGui, dutyOwned: false)
                    : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
                _swapper.ClearAddon(addonName, liveAddon);

                // Never run TranslateAddon synchronously inside UiBuilder.Draw / OnTick; mark
                // enabled addons dirty so the next PreDraw translates without hitching.
                if (QuestTextPolicy.IsAddonEnabled(_configuration, addonName))
                    _swapper.MarkDirty(addonName);
            }
        });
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
            "Quest native",
            (Self: this, EventType: eventType, Args: args),
            static state => state.Self.HandleAddonEvent(state.EventType, state.Args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;
        var liveAddon = args.GetAddonPointer<AtkUnitBase>();
        var isJournalDetail = string.Equals(addonName, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal);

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
            // Never clear Quest's JournalDetail swaps when a Duty-hosted JournalDetail hides.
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
            && JournalDetailHost.IsDutyOwned(JournalDetailHost.ResolveOwner(liveAddon, _gameGui)))
        {
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private void HandlePreDraw(string addonName, AtkUnitBase* liveAddon)
    {
        var isJournalDetail = string.Equals(addonName, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal);
        if (liveAddon is null)
        {
            liveAddon = isJournalDetail
                ? JournalDetailHost.FindOwnedJournalDetail(_gameGui, dutyOwned: false)
                : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        }

        // Duty Finder and Raid Finder also embed JournalDetail via AtkAddonControl. Yield
        // immediately so DutyHandler owns those instances without QuestHandler clobbering them.
        if (isJournalDetail
            && liveAddon is not null
            && JournalDetailHost.IsDutyOwned(JournalDetailHost.ResolveOwner(liveAddon, _gameGui)))
        {
            if (_swapper.IsBoundTo(addonName, liveAddon))
            {
                _swapper.ClearAddon(addonName, liveAddon);
                ResetAddonTracking(addonName);
            }

            return;
        }

        if (!QuestTextPolicy.IsAddonEnabled(_configuration, addonName))
        {
            if (_swapper.HasEntries(addonName) && (!isJournalDetail || liveAddon is null || _swapper.IsBoundTo(addonName, liveAddon)))
                _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonTracking(addonName);
            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        if (CheckScriptLoadVersionChanged(addonName, _getLookup()?.Quests))
            _swapper.MarkDirty(addonName);

        if (string.Equals(addonName, QuestTextPolicy.ToDoListAddon, StringComparison.Ordinal))
        {
            var sig = ComputeToDoSignature((AddonToDoList*)liveAddon);
            if (sig != _lastToDoSignature)
            {
                _lastToDoSignature = sig;
                _swapper.MarkDirty(addonName);
            }
            else if (!_swapper.IsDirty(addonName))
            {
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: false, ref _toDoFingerprint, ref _lastToDoFingerprintTickMs);
            }
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalAddon, StringComparison.Ordinal))
        {
            if (!_swapper.IsDirty(addonName))
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true, ref _journalFingerprint, ref _lastJournalFingerprintTickMs);
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal))
        {
            var sig = ComputeJournalDetailSignature((AddonJournalDetail*)liveAddon);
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
        else if (string.Equals(addonName, QuestTextPolicy.ScenarioTreeAddon, StringComparison.Ordinal))
        {
            var sig = ComputeScenarioTreeSignature();
            if (sig != _lastScenarioTreeSignature)
            {
                _lastScenarioTreeSignature = sig;
                _swapper.MarkDirty(addonName);
            }
            else if (!_swapper.IsDirty(addonName))
            {
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: false, ref _scenarioTreeFingerprint, ref _lastScenarioTreeFingerprintTickMs);
            }
        }
        else if (string.Equals(addonName, QuestTextPolicy.RecommendListAddon, StringComparison.Ordinal))
        {
            if (!_swapper.IsDirty(addonName))
                CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: true, ref _recommendListFingerprint, ref _lastRecommendListFingerprintTickMs);
        }

        var requiresPostDraw = QuestTextPolicy.RequiresPostDrawRestore(addonName);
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

    private bool CheckScriptLoadVersionChanged(string addonName, QuestLookup? currentLookup)
    {
        if (string.Equals(addonName, QuestTextPolicy.ToDoListAddon, StringComparison.Ordinal))
            return _toDoScriptVersion.SyncAndDetectChange(currentLookup);
        if (string.Equals(addonName, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal))
            return _journalDetailScriptVersion.SyncAndDetectChange(currentLookup);
        if (string.Equals(addonName, QuestTextPolicy.JournalAcceptAddon, StringComparison.Ordinal))
            return _journalAcceptScriptVersion.SyncAndDetectChange(currentLookup);
        if (string.Equals(addonName, QuestTextPolicy.JournalResultAddon, StringComparison.Ordinal))
            return _journalResultScriptVersion.SyncAndDetectChange(currentLookup);

        return false;
    }

    private void ResetAllTracking()
    {
        _lastToDoSignature = 0;
        _toDoFingerprint = 0;
        _lastToDoFingerprintTickMs = 0;
        _toDoScriptVersion.Reset();
        _journalFingerprint = 0;
        _lastJournalFingerprintTickMs = 0;
        _lastJournalDetailSignature = 0;
        _journalDetailFingerprint = 0;
        _lastJournalDetailFingerprintTickMs = 0;
        _journalDetailScriptVersion.Reset();
        _journalAcceptScriptVersion.Reset();
        _journalResultScriptVersion.Reset();
        _lastScenarioTreeSignature = 0;
        _scenarioTreeFingerprint = 0;
        _lastScenarioTreeFingerprintTickMs = 0;
        _recommendListFingerprint = 0;
        _lastRecommendListFingerprintTickMs = 0;
    }

    private void ResetAddonTracking(string addonName)
    {
        if (string.Equals(addonName, QuestTextPolicy.ToDoListAddon, StringComparison.Ordinal))
        {
            _lastToDoSignature = 0;
            _toDoFingerprint = 0;
            _lastToDoFingerprintTickMs = 0;
            _toDoScriptVersion.Reset();
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalAddon, StringComparison.Ordinal))
        {
            _journalFingerprint = 0;
            _lastJournalFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal))
        {
            _lastJournalDetailSignature = 0;
            _journalDetailFingerprint = 0;
            _lastJournalDetailFingerprintTickMs = 0;
            _journalDetailScriptVersion.Reset();
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalAcceptAddon, StringComparison.Ordinal))
        {
            _journalAcceptScriptVersion.Reset();
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalResultAddon, StringComparison.Ordinal))
        {
            _journalResultScriptVersion.Reset();
        }
        else if (string.Equals(addonName, QuestTextPolicy.ScenarioTreeAddon, StringComparison.Ordinal))
        {
            _lastScenarioTreeSignature = 0;
            _scenarioTreeFingerprint = 0;
            _lastScenarioTreeFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, QuestTextPolicy.RecommendListAddon, StringComparison.Ordinal))
        {
            _recommendListFingerprint = 0;
            _lastRecommendListFingerprintTickMs = 0;
        }
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon)
    {
        if (addon is null || !addon->IsVisible)
            return;

        var surfaceLookup = _getLookup();
        var questLookup = surfaceLookup?.Quests;
        var store = _getStore();
        if (questLookup is null && store is null)
            return;

        questLookup ??= QuestLookup.Empty;

        var translateTitles = QuestTextPolicy.IsQuestTitleInGameText(_configuration);
        var translateDetails = QuestTextPolicy.IsQuestDetailsInGameText(_configuration);
        if (!translateTitles && !translateDetails)
        {
            _swapper.MarkScanned(addonName, clearDirty: true);
            return;
        }

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Quests).ShowEnglish;
        var playerName = _getPlayerName();
        var versionBeforeScan = questLookup.ScriptLoadVersion;

        bool swappedAny;
        if (string.Equals(addonName, QuestTextPolicy.ToDoListAddon, StringComparison.Ordinal))
        {
            ReadTrackedQuests(_trackedQuestIds, _trackedLeveIds, _trackedQuestIdByName);
            var todoAddon = (AddonToDoList*)addon;
            _lastToDoSignature = ComputeToDoSignature(todoAddon);
            swappedAny = TranslateToDoListCore(
                _swapper,
                todoAddon,
                CollectionsMarshal.AsSpan(_trackedQuestIds),
                CollectionsMarshal.AsSpan(_trackedLeveIds),
                _trackedQuestIdByName,
                questLookup,
                store,
                translateTitles,
                translateDetails,
                showEnglish,
                playerName,
                out var hasPendingScripts,
                _log);
            _toDoScriptVersion.RecordScan(questLookup, versionBeforeScan, hasPendingScripts);
            _toDoFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: false);
            _lastToDoFingerprintTickMs = Environment.TickCount64;
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalAddon, StringComparison.Ordinal))
        {
            swappedAny = TranslateJournalCore(
                _swapper,
                addon,
                questLookup,
                translateTitles,
                showEnglish);
            _journalFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastJournalFingerprintTickMs = Environment.TickCount64;
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal))
        {
            var detailAddon = (AddonJournalDetail*)addon;
            var (selectedQuestId, secondaryQuestId, _) = ReadSelectedJournalQuestIds();
            swappedAny = TranslateJournalDetailCore(
                _swapper,
                detailAddon,
                selectedQuestId,
                questLookup,
                store,
                translateTitles,
                translateDetails,
                showEnglish,
                playerName,
                out var hasPendingScripts,
                _log,
                secondaryQuestId);
            _journalDetailScriptVersion.RecordScan(questLookup, versionBeforeScan, hasPendingScripts);
            _lastJournalDetailSignature = ComputeJournalDetailSignature(detailAddon);
            _journalDetailFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: false);
            _lastJournalDetailFingerprintTickMs = Environment.TickCount64;
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalAcceptAddon, StringComparison.Ordinal))
        {
            var activeQuestId = ReadActiveQuestRowIdFromEventFramework();
            swappedAny = TranslateJournalAcceptCore(
                _swapper,
                (AddonJournalAccept*)addon,
                activeQuestId,
                questLookup,
                store,
                translateTitles,
                translateDetails,
                showEnglish,
                playerName,
                out var hasPendingScripts,
                _log);
            _journalAcceptScriptVersion.RecordScan(questLookup, versionBeforeScan, hasPendingScripts);
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalResultAddon, StringComparison.Ordinal))
        {
            var activeQuestId = ReadActiveQuestRowIdFromEventFramework();
            swappedAny = TranslateJournalResultCore(
                _swapper,
                (AddonJournalResult*)addon,
                activeQuestId,
                questLookup,
                store,
                translateTitles,
                translateDetails,
                showEnglish,
                playerName,
                out var hasPendingScripts,
                _log);
            _journalResultScriptVersion.RecordScan(questLookup, versionBeforeScan, hasPendingScripts);
        }
        else if (string.Equals(addonName, QuestTextPolicy.ScenarioTreeAddon, StringComparison.Ordinal))
        {
            Span<uint> scenarioQuestIds = stackalloc uint[6];
            var count = ReadScenarioTreeQuestIds(scenarioQuestIds);
            swappedAny = TranslateScenarioTreeCore(
                _swapper,
                addon,
                scenarioQuestIds[..count],
                questLookup,
                translateTitles,
                showEnglish);
            _lastScenarioTreeSignature = ComputeScenarioTreeSignature();
            _scenarioTreeFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: false);
            _lastScenarioTreeFingerprintTickMs = Environment.TickCount64;
        }
        else if (string.Equals(addonName, QuestTextPolicy.RecommendListAddon, StringComparison.Ordinal))
        {
            swappedAny = TranslateRecommendListCore(
                _swapper,
                addon,
                questLookup,
                translateTitles,
                showEnglish);
            _recommendListFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastRecommendListFingerprintTickMs = Environment.TickCount64;
        }
        else
        {
            swappedAny = false;
        }

        // Always clear Dirty after a scan so empty/unmatched addons are throttled by
        // ShouldRetryEmptyScan(addonName, 250) instead of rescanning on every PreDraw frame.
        _ = swappedAny;
        _swapper.MarkScanned(addonName, clearDirty: true);
    }

    internal static bool TranslateToDoListCore(
        DrawNodeSwapper swapper,
        AddonToDoList* addon,
        ReadOnlySpan<uint> trackedQuestIds,
        ReadOnlySpan<uint> trackedLeveIds,
        IReadOnlyDictionary<string, uint>? trackedQuestIdByName,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        PluginLog? log = null)
        => TranslateToDoListCore(
            swapper,
            addon,
            trackedQuestIds,
            trackedLeveIds,
            trackedQuestIdByName,
            lookup,
            store,
            translateTitles,
            translateDetails,
            showEnglish,
            playerName,
            out _,
            log);

    internal static bool TranslateToDoListCore(
        DrawNodeSwapper swapper,
        AddonToDoList* addon,
        ReadOnlySpan<uint> trackedQuestIds,
        ReadOnlySpan<uint> trackedLeveIds,
        IReadOnlyDictionary<string, uint>? trackedQuestIdByName,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        out bool hasPendingScripts,
        PluginLog? log = null)
    {
        hasPendingScripts = false;
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(QuestTextPolicy.ToDoListAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        swapper.PruneToCollectedNodes(QuestTextPolicy.ToDoListAddon);

        var rightAligned = addon->RightAligned;
        var swappedAny = false;
        var loggedFitFailure = false;

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0;

            if (translateTitles
                && TryTranslateTitleText(
                    text,
                    trackedQuestIdByName,
                    trackedLeveIds,
                    lookup,
                    showEnglish,
                    out var translatedTitle))
            {
                var fitMode = QuestTextPolicy.ChooseToDoListFitMode(isTitle: true, isMultiLine, rightAligned);
                if (SwapQuestNode(swapper, QuestTextPolicy.ToDoListAddon, node, translatedTitle, fitMode, isDetail: false))
                    swappedAny = true;
                continue;
            }

            if (translateDetails)
            {
                var translatedDetailMatched = TryTranslateDetailBlock(
                    text,
                    trackedQuestIds,
                    trackedLeveIds,
                    lookup,
                    store,
                    playerName,
                    out var translatedDetail,
                    out var nodePending);
                hasPendingScripts |= nodePending;

                if (translatedDetailMatched)
                {
                    var fitMode = QuestTextPolicy.ChooseToDoListFitMode(isTitle: false, isMultiLine, rightAligned);
                    if (SwapQuestNode(swapper, QuestTextPolicy.ToDoListAddon, node, translatedDetail, fitMode, isDetail: true))
                    {
                        swappedAny = true;
                    }
                    else if (!loggedFitFailure)
                    {
                        loggedFitFailure = true;
                        LogDetailFitFailure(log, QuestTextPolicy.ToDoListAddon, node, fitMode, translatedDetail.Length);
                    }
                }
            }
        }

        return swappedAny;
    }

    internal static bool TranslateJournalCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        QuestLookup lookup,
        bool translateTitles,
        bool showEnglish)
    {
        if (addon is null || !translateTitles)
            return false;

        swapper.BindAddon(QuestTextPolicy.JournalAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(QuestTextPolicy.JournalAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (QuestTextPolicy.TryTranslateWithAffixes(
                    text,
                    core =>
                    {
                        if (lookup.TryResolveQuestNameByEnglish(core, out var qCn, out var qId, out var matchedQuestEn))
                        {
                            var cleanEn = lookup.TryGetEnglishQuestName(qId, out var en)
                                ? QuestLookup.NormalizeKey(en)
                                : matchedQuestEn;
                            return QuestTextPolicy.FormatQuestTitle(qCn, cleanEn, showEnglish);
                        }

                        if (lookup.TryResolveLeveNameByEnglish(core, out var lCn, out var matchedLeveEn))
                            return QuestTextPolicy.FormatQuestTitle(lCn, matchedLeveEn, showEnglish);
                        if (lookup.TryResolveJournalLabel(core, out var labelCn))
                            return labelCn;
                        return null;
                    },
                    out var translated))
            {
                if (SwapPreservingRowLayout(swapper, QuestTextPolicy.JournalAddon, node, translated))
                    swappedAny = true;
            }
        }

        return swappedAny;
    }

    internal static bool TranslateJournalDetailCore(
        DrawNodeSwapper swapper,
        AddonJournalDetail* addon,
        uint selectedQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        PluginLog? log = null,
        uint secondarySelectedQuestId = 0)
        => TranslateJournalDetailCore(
            swapper,
            addon,
            selectedQuestId,
            lookup,
            store,
            translateTitles,
            translateDetails,
            showEnglish,
            playerName,
            out _,
            log,
            secondarySelectedQuestId);

    internal static bool TranslateJournalDetailCore(
        DrawNodeSwapper swapper,
        AddonJournalDetail* addon,
        uint selectedQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        out bool hasPendingScripts,
        PluginLog? log = null,
        uint secondarySelectedQuestId = 0)
    {
        hasPendingScripts = false;
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(QuestTextPolicy.JournalDetailAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        var titleNode = addon->DutyNameTextNode;
        if (titleNode is not null && titleNode->AtkResNode.Type == NodeType.Text)
            swapper.AddNode(titleNode);
        else
            titleNode = null;
        swapper.PruneToCollectedNodes(QuestTextPolicy.JournalDetailAddon);

        var titleText = ReadNodePlainText(titleNode);
        var titleTrimmed = titleText.Trim();
        Span<uint> questIdsBuffer = stackalloc uint[16];
        var resolvedQuestId = ResolveQuestCandidates(
            selectedQuestId,
            secondarySelectedQuestId,
            titleText,
            lookup,
            questIdsBuffer,
            out var questIdCount);
        var questIds = questIdsBuffer[..questIdCount];

        var swappedAny = false;
        var loggedFitFailure = false;

        if (translateTitles && IsNodeVisible(titleNode))
        {
            if (titleTrimmed.Length > 0
                && TryTranslateTitleForQuestId(titleText, resolvedQuestId, lookup, showEnglish, out var translatedTitle))
            {
                var titleFitMode = (titleNode->TextFlags & TextFlags.MultiLine) != 0
                    ? NodeFitMode.PreserveLayout
                    : NodeFitMode.GrowSingleLine;
                if (swapper.SwapUtf8(
                        QuestTextPolicy.JournalDetailAddon,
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

        if (!translateDetails)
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

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var matched = TryTranslateDetailBlock(
                text,
                questIds,
                [],
                lookup,
                store,
                playerName,
                out var translatedDetail,
                out var nodePending);
            hasPendingScripts |= nodePending;

            if (matched)
            {
                // Keep maxWrapExtraHeight = 0 so AtkComponentJournalCanvas scroll/paragraph
                // container geometry is never altered; keep single-line persistent nodes off Ellipsis.
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.PreserveLayout;
                if (SwapQuestNode(
                        swapper,
                        QuestTextPolicy.JournalDetailAddon,
                        node,
                        translatedDetail,
                        fitMode,
                        isDetail: true))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDetailFitFailure(log, QuestTextPolicy.JournalDetailAddon, node, fitMode, translatedDetail.Length);
                }
            }
        }

        return swappedAny;
    }

    internal static bool TranslateJournalAcceptCore(
        DrawNodeSwapper swapper,
        AddonJournalAccept* addon,
        uint activeQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        PluginLog? log = null)
        => TranslateJournalAcceptCore(
            swapper,
            addon,
            activeQuestId,
            lookup,
            store,
            translateTitles,
            translateDetails,
            showEnglish,
            playerName,
            out _,
            log);

    internal static bool TranslateJournalAcceptCore(
        DrawNodeSwapper swapper,
        AddonJournalAccept* addon,
        uint activeQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        out bool hasPendingScripts,
        PluginLog? log = null)
    {
        hasPendingScripts = false;
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(QuestTextPolicy.JournalAcceptAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        if (addon->QuestTitleText is not null)
            swapper.AddNode(addon->QuestTitleText);
        if (addon->JournalCanvasText is not null)
            swapper.AddNode(addon->JournalCanvasText);
        swapper.PruneToCollectedNodes(QuestTextPolicy.JournalAcceptAddon);

        var titleNode = addon->QuestTitleText;
        var canvasNode = addon->JournalCanvasText;

        var titleText = ReadNodePlainText(titleNode);
        Span<uint> questIdsBuffer = stackalloc uint[16];
        var resolvedQuestId = ResolveQuestCandidates(
            activeQuestId,
            secondaryQuestId: 0,
            titleText,
            lookup,
            questIdsBuffer,
            out var questIdCount);
        var questIds = questIdsBuffer[..questIdCount];

        var swappedAny = false;
        var loggedFitFailure = false;

        if (translateTitles && IsNodeVisible(titleNode))
        {
            if (!string.IsNullOrWhiteSpace(titleText)
                && TryTranslateTitleForQuestId(titleText, resolvedQuestId, lookup, showEnglish, out var translatedTitle))
            {
                if (swapper.SwapText(QuestTextPolicy.JournalAcceptAddon, titleNode, translatedTitle, NodeFitMode.FitColumnEllipsis))
                    swappedAny = true;
            }
        }

        if (!translateDetails)
            return swappedAny;

        HashSet<nint>? excludedButtons = null;
        CollectButtonSubtreeNodes(addon->AcceptButton, ref excludedButtons);
        CollectButtonSubtreeNodes(addon->DeclineButton, ref excludedButtons);

        if (IsNodeVisible(canvasNode))
        {
            var canvasText = ReadNodePlainText(canvasNode);
            if (!string.IsNullOrWhiteSpace(canvasText))
            {
                var canvasMatched = TryTranslateDetailBlock(
                    canvasText,
                    questIds,
                    [],
                    lookup,
                    store,
                    playerName,
                    out var translatedCanvas,
                    out var canvasPending);
                hasPendingScripts |= canvasPending;

                if (canvasMatched)
                {
                    if (SwapQuestNode(swapper, QuestTextPolicy.JournalAcceptAddon, canvasNode, translatedCanvas, NodeFitMode.WrapMultiLine, isDetail: true))
                    {
                        swappedAny = true;
                    }
                    else if (!loggedFitFailure)
                    {
                        loggedFitFailure = true;
                        LogDetailFitFailure(log, QuestTextPolicy.JournalAcceptAddon, canvasNode, NodeFitMode.WrapMultiLine, translatedCanvas.Length);
                    }
                }
            }
        }

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (node == titleNode
                || node == canvasNode
                || !IsNodeVisible(node)
                || (excludedButtons is not null && excludedButtons.Contains(address)))
            {
                continue;
            }

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var matched = TryTranslateDetailBlock(
                text,
                questIds,
                [],
                lookup,
                store,
                playerName,
                out var translatedDetail,
                out var nodePending);
            hasPendingScripts |= nodePending;

            if (matched)
            {
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.FitColumnEllipsis;
                if (SwapQuestNode(
                        swapper,
                        QuestTextPolicy.JournalAcceptAddon,
                        node,
                        translatedDetail,
                        fitMode,
                        isDetail: true))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDetailFitFailure(log, QuestTextPolicy.JournalAcceptAddon, node, fitMode, translatedDetail.Length);
                }
            }
        }

        return swappedAny;
    }

    internal static bool TranslateJournalResultCore(
        DrawNodeSwapper swapper,
        AddonJournalResult* addon,
        uint activeQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        PluginLog? log = null)
        => TranslateJournalResultCore(
            swapper,
            addon,
            activeQuestId,
            lookup,
            store,
            translateTitles,
            translateDetails,
            showEnglish,
            playerName,
            out _,
            log);

    internal static bool TranslateJournalResultCore(
        DrawNodeSwapper swapper,
        AddonJournalResult* addon,
        uint activeQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        out bool hasPendingScripts,
        PluginLog? log = null)
    {
        hasPendingScripts = false;
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(QuestTextPolicy.JournalResultAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        if (addon->AtkTextNode250 is not null)
            swapper.AddNode(addon->AtkTextNode250);
        if (addon->AtkTextNode258 is not null)
            swapper.AddNode(addon->AtkTextNode258);
        swapper.PruneToCollectedNodes(QuestTextPolicy.JournalResultAddon);

        var primaryNode = addon->AtkTextNode250;
        var secondaryNode = addon->AtkTextNode258;

        Span<uint> questIdsBuffer = stackalloc uint[16];
        var resolvedQuestId = ResolveResultQuestCandidates(
            primaryNode,
            secondaryNode,
            activeQuestId,
            lookup,
            questIdsBuffer,
            out var questIdCount);
        var questIds = questIdsBuffer[..questIdCount];

        var swappedAny = false;
        var loggedFitFailure = false;
        AtkTextNode* translatedTitleNode = null;

        if (translateTitles)
        {
            if (TrySwapResultTitleNode(swapper, primaryNode, resolvedQuestId, lookup, showEnglish))
            {
                translatedTitleNode = primaryNode;
                swappedAny = true;
            }
            else if (TrySwapResultTitleNode(swapper, secondaryNode, resolvedQuestId, lookup, showEnglish))
            {
                translatedTitleNode = secondaryNode;
                swappedAny = true;
            }
        }

        if (!translateDetails)
            return swappedAny;

        HashSet<nint>? excludedButtons = null;
        CollectButtonSubtreeNodes(addon->CompleteButton, ref excludedButtons);
        CollectButtonSubtreeNodes(addon->DeclineButton, ref excludedButtons);

        // Only translate matched quest-detail summary text; never touch reward item names or
        // Complete/Decline buttons (and PostDraw restores every swapped node back to English).
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (node == translatedTitleNode
                || !IsNodeVisible(node)
                || (excludedButtons is not null && excludedButtons.Contains(address)))
            {
                continue;
            }

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var matched = TryTranslateDetailBlock(
                text,
                questIds,
                [],
                lookup,
                store,
                playerName,
                out var translatedDetail,
                out var nodePending);
            hasPendingScripts |= nodePending;

            if (matched)
            {
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.FitColumnEllipsis;
                if (SwapQuestNode(
                        swapper,
                        QuestTextPolicy.JournalResultAddon,
                        node,
                        translatedDetail,
                        fitMode,
                        isDetail: true))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDetailFitFailure(log, QuestTextPolicy.JournalResultAddon, node, fitMode, translatedDetail.Length);
                }
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates the Main Scenario Guide (<c>ScenarioTree</c>) HUD using authoritative
    /// <c>AgentScenarioTree</c> MSQ/job quest IDs first, then English title fallback, while
    /// preserving persistent HUD layout (never forcing <c>TextFlags.Ellipsis</c>).
    /// </summary>
    internal static bool TranslateScenarioTreeCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        ReadOnlySpan<uint> scenarioQuestIds,
        QuestLookup lookup,
        bool translateTitles,
        bool showEnglish)
    {
        if (addon is null || !translateTitles)
            return false;

        swapper.BindAddon(QuestTextPolicy.ScenarioTreeAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.PruneToCollectedNodes(QuestTextPolicy.ScenarioTreeAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryTranslateTitleForCandidateIds(text, scenarioQuestIds, lookup, showEnglish, out var translated)
                && SwapPreservingRowLayout(swapper, QuestTextPolicy.ScenarioTreeAddon, node, translated))
            {
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates Recommendations (<c>RecommendList</c>) quest/leve titles and journal section
    /// labels while preserving persistent list row layout.
    /// </summary>
    internal static bool TranslateRecommendListCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        QuestLookup lookup,
        bool translateTitles,
        bool showEnglish)
    {
        if (addon is null || !translateTitles)
            return false;

        swapper.BindAddon(QuestTextPolicy.RecommendListAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(QuestTextPolicy.RecommendListAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (QuestTextPolicy.TryTranslateWithAffixes(
                    text,
                    core =>
                    {
                        if (lookup.TryResolveQuestNameByEnglish(core, out var qCn, out var qId, out var matchedQuestEn))
                        {
                            var cleanEn = lookup.TryGetEnglishQuestName(qId, out var en)
                                ? QuestLookup.NormalizeKey(en)
                                : matchedQuestEn;
                            return QuestTextPolicy.FormatQuestTitle(qCn, cleanEn, showEnglish);
                        }

                        if (lookup.TryResolveLeveNameByEnglish(core, out var lCn, out var matchedLeveEn))
                            return QuestTextPolicy.FormatQuestTitle(lCn, matchedLeveEn, showEnglish);

                        if (lookup.TryResolveJournalLabel(core, out var labelCn))
                            return labelCn;

                        return null;
                    },
                    out var translated)
                && SwapPreservingRowLayout(swapper, QuestTextPolicy.RecommendListAddon, node, translated))
            {
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    private static bool TryTranslateTitleForCandidateIds(
        string nodeText,
        ReadOnlySpan<uint> candidateQuestIds,
        QuestLookup lookup,
        bool showEnglish,
        out string translated)
    {
        var trimmed = nodeText.Trim();
        var (prefix, core, suffix) = QuestTextPolicy.SplitAffixes(nodeText);
        var normalizedTrimmed = QuestLookup.NormalizeKey(trimmed);
        var normalizedCore = QuestLookup.NormalizeKey(core);

        for (var i = 0; i < candidateQuestIds.Length; i++)
        {
            var questRowId = QuestLookup.NormalizeQuestRowId(candidateQuestIds[i]);
            if (questRowId == 0
                || !lookup.TryResolveQuestNameById(questRowId, out var idChinese)
                || !lookup.TryGetEnglishQuestName(questRowId, out var expectedEn))
            {
                continue;
            }

            var normalizedExpected = QuestLookup.NormalizeKey(expectedEn);
            if (normalizedExpected.Length == 0)
                continue;

            if (MatchesNormalizedSingle(trimmed, normalizedTrimmed, normalizedExpected))
            {
                translated = QuestTextPolicy.FormatQuestTitle(idChinese, normalizedExpected, showEnglish);
                return true;
            }

            if (normalizedCore.Length > 0 && MatchesNormalizedSingle(core, normalizedCore, normalizedExpected))
            {
                translated = string.Concat(prefix, QuestTextPolicy.FormatQuestTitle(idChinese, normalizedExpected, showEnglish), suffix);
                return true;
            }
        }

        return QuestTextPolicy.TryTranslateWithAffixes(
            nodeText,
            c =>
            {
                if (lookup.TryResolveQuestNameByEnglish(c, out var qCn, out var qId, out var matchedQuestEn))
                {
                    var cleanEn = lookup.TryGetEnglishQuestName(qId, out var en)
                        ? QuestLookup.NormalizeKey(en)
                        : matchedQuestEn;
                    return QuestTextPolicy.FormatQuestTitle(qCn, cleanEn, showEnglish);
                }

                if (lookup.TryResolveLeveNameByEnglish(c, out var lCn, out var matchedLeveEn))
                    return QuestTextPolicy.FormatQuestTitle(lCn, matchedLeveEn, showEnglish);

                if (lookup.TryResolveJournalLabel(c, out var labelCn))
                    return labelCn;

                return null;
            },
            out translated);
    }

    private static int ReadScenarioTreeQuestIds(Span<uint> destination)
    {
        var count = 0;
        var agent = AgentScenarioTree.Instance();
        if (agent is null || agent->Data is null)
            return 0;

        var data = agent->Data;
        foreach (var rawId in data->MainScenarioQuestIds)
            AppendUniqueQuestId(destination, ref count, QuestLookup.NormalizeQuestRowId(rawId));

        foreach (var rawId in data->JobQuestIds)
            AppendUniqueQuestId(destination, ref count, QuestLookup.NormalizeQuestRowId(rawId));

        return count;
    }

    private static ulong ComputeScenarioTreeSignature()
    {
        var hash = 14695981039346656037UL;
        var agent = AgentScenarioTree.Instance();
        if (agent is null || agent->Data is null)
            return hash;

        var data = agent->Data;
        hash ^= data->DisplayMode;
        hash *= 1099511628211UL;
        hash ^= data->ScenarioTreeTipsId;
        hash *= 1099511628211UL;
        hash ^= data->MSQPathIndex;
        hash *= 1099511628211UL;

        foreach (var id in data->MainScenarioQuestIds)
        {
            hash ^= id;
            hash *= 1099511628211UL;
        }

        foreach (var id in data->JobQuestIds)
        {
            hash ^= id;
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private static uint ResolveQuestCandidates(
        uint primaryQuestId,
        uint secondaryQuestId,
        string titleText,
        QuestLookup lookup,
        Span<uint> destination,
        out int candidateCount)
    {
        candidateCount = 0;
        var primary = QuestLookup.NormalizeQuestRowId(primaryQuestId);
        var secondary = QuestLookup.NormalizeQuestRowId(secondaryQuestId);

        var normalizedTitle = QuestLookup.NormalizeKey(titleText);
        var titleCore = string.Empty;
        var normalizedTitleCore = string.Empty;
        if (normalizedTitle.Length > 0)
        {
            (_, titleCore, _) = QuestTextPolicy.SplitAffixes(titleText);
            normalizedTitleCore = QuestLookup.NormalizeKey(titleCore);
        }

        if (IsAuthoritativeCandidate(primary, titleText, titleCore, normalizedTitle, normalizedTitleCore, lookup))
        {
            AppendUniqueQuestId(destination, ref candidateCount, primary);
            return primary;
        }

        if (secondary != 0
            && secondary != primary
            && IsAuthoritativeCandidate(secondary, titleText, titleCore, normalizedTitle, normalizedTitleCore, lookup))
        {
            AppendUniqueQuestId(destination, ref candidateCount, secondary);
            return secondary;
        }

        if (normalizedTitle.Length > 0)
        {
            var matchedByTitle = lookup.GetQuestIdsByTitle(titleText, destination);
            if (matchedByTitle == 0 && titleCore.Length > 0)
                matchedByTitle = lookup.GetQuestIdsByTitle(titleCore, destination);
            candidateCount = matchedByTitle;
        }

        AppendUniqueQuestId(destination, ref candidateCount, primary);
        AppendUniqueQuestId(destination, ref candidateCount, secondary);
        return candidateCount > 0 ? destination[0] : 0;
    }

    private static uint ResolveResultQuestCandidates(
        AtkTextNode* primaryNode,
        AtkTextNode* secondaryNode,
        uint activeQuestId,
        QuestLookup lookup,
        Span<uint> destination,
        out int candidateCount)
    {
        candidateCount = 0;
        var normalizedActive = QuestLookup.NormalizeQuestRowId(activeQuestId);
        var primaryText = IsNodeVisible(primaryNode) ? ReadNodePlainText(primaryNode) : string.Empty;
        var secondaryText = IsNodeVisible(secondaryNode) ? ReadNodePlainText(secondaryNode) : string.Empty;

        // If authoritative EventFramework activeQuestId matches either displayed title node, keep it
        // intact so duplicate-English-name quests always load the active quest's own script.
        if (normalizedActive != 0 && MatchesCandidateQuestTitle(normalizedActive, primaryText, secondaryText, lookup))
        {
            AppendUniqueQuestId(destination, ref candidateCount, normalizedActive);
            return normalizedActive;
        }

        var count = GetQuestIdsFromTitle(primaryText, lookup, destination);
        if (count == 0)
            count = GetQuestIdsFromTitle(secondaryText, lookup, destination);
        candidateCount = count;

        AppendUniqueQuestId(destination, ref candidateCount, normalizedActive);
        return candidateCount > 0 ? destination[0] : 0;
    }

    private static bool IsAuthoritativeCandidate(
        uint normalizedQuestId,
        string rawTitle,
        string rawCore,
        string normalizedTitle,
        string normalizedTitleCore,
        QuestLookup lookup)
    {
        if (normalizedQuestId == 0)
            return false;

        if (normalizedTitle.Length == 0)
            return true;

        var hasEnglish = lookup.TryGetEnglishQuestName(normalizedQuestId, out var expectedEn);
        if (hasEnglish && MatchesNormalizedTitle(rawTitle, rawCore, normalizedTitle, normalizedTitleCore, expectedEn))
            return true;

        var hasChinese = lookup.TryResolveQuestNameById(normalizedQuestId, out var expectedCn);
        if (hasChinese && MatchesNormalizedTitle(rawTitle, rawCore, normalizedTitle, normalizedTitleCore, expectedCn))
            return true;

        if (hasEnglish && hasChinese)
        {
            var expectedBilingual = QuestTextPolicy.FormatQuestTitle(expectedCn, expectedEn, showEnglish: true);
            if (MatchesNormalizedTitle(rawTitle, rawCore, normalizedTitle, normalizedTitleCore, expectedBilingual))
                return true;
        }

        return !hasEnglish && !hasChinese;
    }

    private static bool MatchesCandidateQuestTitle(
        uint normalizedQuestId,
        string primaryText,
        string secondaryText,
        QuestLookup lookup)
    {
        var hasEnglish = lookup.TryGetEnglishQuestName(normalizedQuestId, out var expectedEn);
        if (hasEnglish && (MatchesTitle(primaryText, expectedEn) || MatchesTitle(secondaryText, expectedEn)))
            return true;

        var hasChinese = lookup.TryResolveQuestNameById(normalizedQuestId, out var expectedCn);
        if (hasChinese && (MatchesTitle(primaryText, expectedCn) || MatchesTitle(secondaryText, expectedCn)))
            return true;

        if (hasEnglish && hasChinese)
        {
            var expectedBilingual = QuestTextPolicy.FormatQuestTitle(expectedCn, expectedEn, showEnglish: true);
            if (MatchesTitle(primaryText, expectedBilingual) || MatchesTitle(secondaryText, expectedBilingual))
                return true;
        }

        return false;
    }

    private static bool MatchesTitle(string nodeText, string expectedTitle)
    {
        var normalizedNode = QuestLookup.NormalizeKey(nodeText);
        if (normalizedNode.Length == 0)
            return false;

        var (_, core, _) = QuestTextPolicy.SplitAffixes(nodeText);
        return MatchesNormalizedTitle(nodeText, core, normalizedNode, QuestLookup.NormalizeKey(core), expectedTitle);
    }

    private static bool MatchesNormalizedTitle(
        string rawTitle,
        string rawCore,
        string normalizedTitle,
        string normalizedCore,
        string expectedTitle)
    {
        var normalizedExpected = QuestLookup.NormalizeKey(expectedTitle);
        if (normalizedExpected.Length == 0)
            return false;

        if (string.Equals(normalizedTitle, normalizedExpected, StringComparison.OrdinalIgnoreCase)
            || (normalizedCore.Length > 0
                && string.Equals(normalizedCore, normalizedExpected, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawTitle, normalizedTitle, out var softTitle)
            && string.Equals(softTitle, normalizedExpected, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalizedCore.Length > 0
               && WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawCore, normalizedCore, out var softCore)
               && string.Equals(softCore, normalizedExpected, StringComparison.OrdinalIgnoreCase);
    }

    private static int GetQuestIdsFromTitle(string nodeText, QuestLookup lookup, Span<uint> destination)
    {
        if (string.IsNullOrWhiteSpace(nodeText))
            return 0;

        var count = lookup.GetQuestIdsByTitle(nodeText, destination);
        if (count > 0)
            return count;

        var (_, core, _) = QuestTextPolicy.SplitAffixes(nodeText);
        return core.Length > 0 ? lookup.GetQuestIdsByTitle(core, destination) : 0;
    }

    private static void AppendUniqueQuestId(Span<uint> destination, ref int count, uint questRowId)
    {
        if (questRowId == 0 || count >= destination.Length)
            return;

        for (var i = 0; i < count; i++)
        {
            if (destination[i] == questRowId)
                return;
        }

        destination[count++] = questRowId;
    }

    private static bool TrySwapResultTitleNode(
        DrawNodeSwapper swapper,
        AtkTextNode* node,
        uint resolvedQuestId,
        QuestLookup lookup,
        bool showEnglish)
    {
        if (!IsNodeVisible(node))
            return false;

        var text = ReadNodePlainText(node);
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (!TryTranslateTitleForQuestId(text, resolvedQuestId, lookup, showEnglish, out var translated))
            return false;

        return swapper.SwapText(QuestTextPolicy.JournalResultAddon, node, translated, NodeFitMode.FitColumnEllipsis);
    }

    private static bool TryTranslateTitleForQuestId(
        string nodeText,
        uint questRowId,
        QuestLookup lookup,
        bool showEnglish,
        out string translated)
    {
        if (questRowId != 0 && lookup.TryResolveQuestNameById(questRowId, out var idChinese))
        {
            var (prefix, core, suffix) = QuestTextPolicy.SplitAffixes(nodeText);
            var trimmed = nodeText.Trim();
            var normalizedTrimmed = QuestLookup.NormalizeKey(trimmed);
            var normalizedCore = QuestLookup.NormalizeKey(core);
            if (lookup.TryGetEnglishQuestName(questRowId, out var expectedEn))
            {
                var normalizedExpected = QuestLookup.NormalizeKey(expectedEn);
                if (MatchesNormalizedSingle(trimmed, normalizedTrimmed, normalizedExpected))
                {
                    translated = QuestTextPolicy.FormatQuestTitle(idChinese, normalizedExpected, showEnglish);
                    return true;
                }

                if (normalizedCore.Length > 0 && MatchesNormalizedSingle(core, normalizedCore, normalizedExpected))
                {
                    translated = string.Concat(prefix, QuestTextPolicy.FormatQuestTitle(idChinese, normalizedExpected, showEnglish), suffix);
                    return true;
                }
            }
            else if (core.Length > 0 && !string.Equals(core, trimmed, StringComparison.Ordinal))
            {
                translated = string.Concat(prefix, QuestTextPolicy.FormatQuestTitle(idChinese, QuestLookup.NormalizeKey(core), showEnglish), suffix);
                return true;
            }
            else
            {
                translated = QuestTextPolicy.FormatQuestTitle(idChinese, QuestLookup.NormalizeKey(trimmed), showEnglish);
                return true;
            }
        }

        return QuestTextPolicy.TryTranslateWithAffixes(
            nodeText,
            core =>
            {
                if (lookup.TryResolveQuestNameByEnglish(core, out var qCn, out var qId, out var matchedQuestEn))
                {
                    var cleanEn = lookup.TryGetEnglishQuestName(qId, out var en)
                        ? QuestLookup.NormalizeKey(en)
                        : matchedQuestEn;
                    return QuestTextPolicy.FormatQuestTitle(qCn, cleanEn, showEnglish);
                }

                if (lookup.TryResolveLeveNameByEnglish(core, out var lCn, out var matchedLeveEn))
                    return QuestTextPolicy.FormatQuestTitle(lCn, matchedLeveEn, showEnglish);
                return null;
            },
            out translated);
    }

    private static bool TryTranslateTitleText(
        string text,
        IReadOnlyDictionary<string, uint>? trackedQuestIdByName,
        ReadOnlySpan<uint> trackedLeveIds,
        QuestLookup lookup,
        bool showEnglish,
        out string translated)
    {
        var trackedLeves = trackedLeveIds.Length > 0 ? trackedLeveIds.ToArray() : [];
        return QuestTextPolicy.TryTranslateWithAffixes(
            text,
            core =>
            {
                if (trackedQuestIdByName is not null
                    && TryGetTrackedQuestId(trackedQuestIdByName, core, out var trackedId, out var trackedKey)
                    && lookup.TryResolveQuestNameById(trackedId, out var trackedCn))
                {
                    var cleanEn = lookup.TryGetEnglishQuestName(trackedId, out var trackedEn)
                        ? QuestLookup.NormalizeKey(trackedEn)
                        : trackedKey;
                    return QuestTextPolicy.FormatQuestTitle(trackedCn, cleanEn, showEnglish);
                }

                if (lookup.TryResolveQuestNameByEnglish(core, out var qCn, out var qId, out var matchedQuestEn))
                {
                    var cleanEn = lookup.TryGetEnglishQuestName(qId, out var en)
                        ? QuestLookup.NormalizeKey(en)
                        : matchedQuestEn;
                    return QuestTextPolicy.FormatQuestTitle(qCn, cleanEn, showEnglish);
                }

                if (lookup.TryResolveLeveNameByEnglish(core, out var lCn, out var matchedLeveEn))
                    return QuestTextPolicy.FormatQuestTitle(lCn, matchedLeveEn, showEnglish);

                for (var i = 0; i < trackedLeves.Length; i++)
                {
                    if (lookup.TryResolveLeveNameById(trackedLeves[i], out var leveCn)
                        && string.Equals(core, leveCn, StringComparison.Ordinal))
                    {
                        return leveCn;
                    }
                }

                return null;
            },
            out translated);
    }

    private static bool MatchesNormalizedSingle(string rawText, string normalizedText, string normalizedExpected)
        => string.Equals(normalizedText, normalizedExpected, StringComparison.OrdinalIgnoreCase)
           || (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawText, normalizedText, out var soft)
               && string.Equals(soft, normalizedExpected, StringComparison.OrdinalIgnoreCase));

    private static bool TryGetTrackedQuestId(
        IReadOnlyDictionary<string, uint> trackedQuestIdByName,
        string rawCore,
        out uint questId,
        out string matchedKey)
    {
        matchedKey = QuestLookup.NormalizeKey(rawCore);
        if (matchedKey.Length == 0)
        {
            questId = 0;
            return false;
        }

        if (trackedQuestIdByName.TryGetValue(matchedKey, out questId))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawCore, matchedKey, out var softKey)
            && trackedQuestIdByName.TryGetValue(softKey, out questId))
        {
            matchedKey = softKey;
            return true;
        }

        questId = 0;
        return false;
    }

    private static bool TryTranslateDetailBlock(
        string text,
        ReadOnlySpan<uint> candidateQuestRowIds,
        ReadOnlySpan<uint> candidateLeveIds,
        QuestLookup lookup,
        TranslationStore? store,
        string? playerName,
        out string translated,
        out bool hasPendingScripts)
    {
        var questIds = candidateQuestRowIds.Length > 0 ? candidateQuestRowIds.ToArray() : [];
        var leveIds = candidateLeveIds.Length > 0 ? candidateLeveIds.ToArray() : [];
        var anyPending = false;

        var ok = QuestTextPolicy.TryTranslateMultiLine(
            text,
            line =>
            {
                if (lookup.TryResolveQuestDetailLineForAny(questIds, line, store, out var cn, out var linePending, playerName))
                    return cn;

                if (linePending)
                {
                    anyPending = true;
                    return null;
                }

                for (var i = 0; i < leveIds.Length; i++)
                {
                    if (lookup.TryResolveLeveDescriptionById(leveIds[i], out var leveDesc)
                        && lookup.TryResolveLeveDescriptionByEnglish(line, out _))
                    {
                        return leveDesc;
                    }
                }

                return null;
            },
            out translated,
            shouldAbort: () => anyPending);

        hasPendingScripts = anyPending;
        return ok;
    }

    private static void ReadTrackedQuests(
        List<uint> questIds,
        List<uint> leveIds,
        Dictionary<string, uint> questIdByName)
    {
        questIds.Clear();
        leveIds.Clear();
        questIdByName.Clear();

        var ui = UIState.Instance();
        if (ui is null)
            return;

        var tracked = ui->QuestTodoList.Todo.TrackedQuests;
        if (tracked.Count == 0)
            return;

        foreach (ref var entry in tracked.AsSpan())
        {
            var normalizedId = QuestLookup.NormalizeQuestRowId(entry.QuestId);
            if (normalizedId != 0)
            {
                if (!questIds.Contains(normalizedId))
                    questIds.Add(normalizedId);

                var name = SeStringNodeText.ReadUtf8PlainText(ref entry.Name);
                if (!string.IsNullOrWhiteSpace(name))
                    questIdByName.TryAdd(QuestLookup.NormalizeKey(name), normalizedId);
            }

            if (entry.LeveDataId > 0)
            {
                var leveId = (uint)entry.LeveDataId;
                if (!leveIds.Contains(leveId))
                    leveIds.Add(leveId);
            }
        }
    }

    private static ulong ComputeToDoSignature(AddonToDoList* addon)
    {
        var hash = 14695981039346656037UL;
        if (addon is not null)
        {
            hash ^= addon->RightAligned ? 1UL : 0UL;
            hash *= 1099511628211UL;
        }

        var ui = UIState.Instance();
        if (ui is null)
            return hash;

        var tracked = ui->QuestTodoList.Todo.TrackedQuests;
        hash ^= (ulong)tracked.Count;
        hash *= 1099511628211UL;

        foreach (ref var entry in tracked.AsSpan())
        {
            hash ^= entry.QuestId;
            hash *= 1099511628211UL;
            hash ^= entry.Sequence;
            hash *= 1099511628211UL;
            hash ^= (ulong)(uint)entry.ObjectivesCount;
            hash *= 1099511628211UL;
            hash ^= (ulong)(uint)entry.LeveDataId;
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private static ulong ComputeJournalDetailSignature(AddonJournalDetail* addon)
    {
        var (primary, secondary, isCompleted) = ReadSelectedJournalQuestIds();
        var hash = ComputeJournalDetailSignature(primary, addon);
        hash ^= secondary;
        hash *= 1099511628211UL;
        hash ^= isCompleted ? 1UL : 0UL;
        hash *= 1099511628211UL;
        return hash;
    }

    internal static ulong ComputeJournalDetailSignature(uint selectedQuestId, AddonJournalDetail* addon)
    {
        var hash = 14695981039346656037UL;
        hash ^= selectedQuestId;
        hash *= 1099511628211UL;

        if (addon is not null
            && addon->DutyNameTextNode is not null
            && addon->DutyNameTextNode->AtkResNode.Type == NodeType.Text)
        {
            var span = addon->DutyNameTextNode->NodeText.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                hash ^= span[i];
                hash *= 1099511628211UL;
            }
        }

        return hash;
    }

    private static (uint Primary, uint Secondary, bool IsCompleted) ReadSelectedJournalQuestIds()
    {
        var agent = AgentQuestJournal.Instance();
        if (agent is null)
            return (0, 0, false);

        var active = QuestLookup.NormalizeQuestRowId(agent->SelectedQuestId);
        var completed = QuestLookup.NormalizeQuestRowId(agent->SelectedCompletedQuestId);
        return agent->IsDisplayingCompletedQuests
            ? (completed, active, true)
            : (active, completed, false);
    }

    private static uint ReadActiveQuestRowIdFromEventFramework()
    {
        var framework = EventFramework.Instance();
        if (framework is null)
            return 0;

        var first = ExtractQuestRowId(framework->EventState1.EventId);
        if (first != 0)
            return first;

        return ExtractQuestRowId(framework->EventState2.EventId);
    }

    private static bool IsNodeVisible(AtkTextNode* node)
        => node is not null && (node->AtkResNode.NodeFlags & NodeFlags.Visible) != 0;

    internal static string ReadNodePlainText(AtkTextNode* node)
        => SeStringNodeText.ReadNodePlainText(node);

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

    private static bool SwapQuestNode(
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        string translated,
        NodeFitMode fitMode,
        bool isDetail)
    {
        var hasSeString = SeStringNodeText.HasSeStringMacros(node->NodeText.AsSpan());
        if (isDetail && hasSeString && translated.IndexOfAny(['\r', '\n']) >= 0)
        {
            var encodedBytes = SeStringNodeText.EncodeSeStringWithNewLines(translated);
            return swapper.SwapUtf8(addonName, node, translated, encodedBytes, fitMode, maxWrapExtraHeight: 0);
        }

        if (fitMode == NodeFitMode.PreserveLayout)
            return SwapPreservingRowLayout(swapper, addonName, node, translated);

        if (fitMode == NodeFitMode.FitColumnEllipsis)
            return swapper.SwapText(addonName, node, translated, fitMode, maxWrapExtraHeight: 0);

        return swapper.SwapUtf8(
            addonName,
            node,
            translated,
            DrawNodeSwapper.ToNullTerminatedUtf8(translated),
            fitMode,
            maxWrapExtraHeight: 0);
    }

    private static void LogDetailFitFailure(
        PluginLog? log,
        string addonName,
        AtkTextNode* node,
        NodeFitMode fitMode,
        int translatedLength)
    {
        log?.Debug(
            "Quest detail swap did not fit on {Addon} (node {NodeId}, {Width}x{Height}, fit={FitMode}, len={Length}).",
            addonName,
            node->NodeId,
            node->Width,
            node->Height,
            fitMode,
            translatedLength);
    }

    internal struct AddonScriptVersionState
    {
        public QuestLookup? Lookup;
        public long ScriptLoadVersion;
        public bool HasPendingScripts;
        private bool _hasRecordedScan;

        public bool SyncAndDetectChange(QuestLookup? currentLookup)
        {
            var currentVersion = currentLookup?.ScriptLoadVersion ?? 0;
            if (!ReferenceEquals(Lookup, currentLookup))
            {
                Lookup = currentLookup;
                ScriptLoadVersion = currentVersion;
                HasPendingScripts = false;
                _hasRecordedScan = false;
                return true;
            }

            if (ScriptLoadVersion == currentVersion)
                return false;

            ScriptLoadVersion = currentVersion;
            if (_hasRecordedScan && !HasPendingScripts)
                return false;

            HasPendingScripts = false;
            return true;
        }

        public void RecordScan(QuestLookup? currentLookup, long versionBeforeScan, bool hasPendingScripts)
        {
            Lookup = currentLookup;
            ScriptLoadVersion = hasPendingScripts
                ? versionBeforeScan
                : currentLookup?.ScriptLoadVersion ?? 0;
            HasPendingScripts = hasPendingScripts;
            _hasRecordedScan = true;
        }

        public void Reset()
        {
            Lookup = null;
            ScriptLoadVersion = 0;
            HasPendingScripts = false;
            _hasRecordedScan = false;
        }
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
            CollectSubtreeTextNodes(uld->RootNode, excluded, 0);

        if (uld->NodeList is not null)
        {
            for (var i = 0; i < uld->NodeListCount; i++)
                CollectSingleNodeAndChildren(uld->NodeList[i], excluded, 0);
        }
    }

    private static void CollectSubtreeTextNodes(AtkResNode* node, HashSet<nint> excluded, int depth)
    {
        if (node is null || depth > 12)
            return;

        CollectSingleNodeAndChildren(node, excluded, depth);
        for (var prev = node->PrevSiblingNode; prev is not null; prev = prev->PrevSiblingNode)
        {
            if (!CollectSingleNodeAndChildren(prev, excluded, depth))
                break;
        }

        for (var next = node->NextSiblingNode; next is not null; next = next->NextSiblingNode)
        {
            if (!CollectSingleNodeAndChildren(next, excluded, depth))
                break;
        }
    }

    private static bool CollectSingleNodeAndChildren(AtkResNode* node, HashSet<nint> excluded, int depth)
    {
        if (node is null || depth > 12 || !excluded.Add((nint)node))
            return false;

        if (node->ChildNode is not null)
            CollectSubtreeTextNodes(node->ChildNode, excluded, depth + 1);

        return true;
    }

    private static uint ExtractQuestRowId(EventId eventId)
    {
        if (eventId.ContentId != EventHandlerContent.Quest || eventId.EntryId == 0)
            return 0;

        return QuestLookup.NormalizeQuestRowId(eventId.EntryId);
    }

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
            if (QuestTextPolicy.RequiresPostDrawRestore(addonName))
                _addonLifecycle.UnregisterListener(AddonEvent.PostDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }

        _swapper.RestoreAll();
    }
}
