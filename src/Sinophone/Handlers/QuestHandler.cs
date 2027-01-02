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
public sealed unsafe partial class QuestHandler : IDisposable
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

    private static readonly string[] SwapperKeys =
    [
        .. AddonNames,
        JournalDetailHost.GuildLeveJournalDetailSwapperKey,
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

    private ulong _lastToDoSignature;
    private AddonScriptVersionState _toDoScriptVersion;
    private ulong _lastJournalDetailSignature;
    private AddonScriptVersionState _journalDetailScriptVersion;
    private ulong _lastGuildLeveDetailSignature;
    private AddonScriptVersionState _guildLeveDetailScriptVersion;
    private AddonScriptVersionState _journalAcceptScriptVersion;
    private AddonScriptVersionState _journalResultScriptVersion;
    private ulong _lastScenarioTreeSignature;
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
        _log = new PluginLog(log, configuration, LogCategory.NativeText);
        _onAddonEvent = OnAddonEvent;

        AddonLifecycleRegistration.RegisterStandard(
            _addonLifecycle,
            AddonNames,
            _onAddonEvent,
            QuestTextPolicy.RequiresPostDrawRestore);
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Quest native refresh", () =>
        {
            JournalDetailHost.ClearCache();
            ResetAllTracking();

            if (!QuestTextPolicy.IsAnyQuestInGameText(_configuration))
            {
                _swapper.RestoreAllLive(_gameGui, SwapperKeys, ResolveLiveAddon);
                return;
            }

            foreach (var swapperKey in SwapperKeys)
            {
                var liveAddon = (AtkUnitBase*)ResolveLiveAddon(swapperKey);
                _swapper.ClearAddon(swapperKey, liveAddon);

                var policyAddon = string.Equals(swapperKey, JournalDetailHost.GuildLeveJournalDetailSwapperKey, StringComparison.Ordinal)
                    ? QuestTextPolicy.JournalDetailAddon
                    : swapperKey;
                if (QuestTextPolicy.IsAddonEnabled(_configuration, policyAddon))
                    _swapper.MarkDirty(swapperKey);
            }
        });
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Quest native restore", () =>
        {
            JournalDetailHost.ClearCache();
            ResetAllTracking();
            _swapper.RestoreAllLive(_gameGui, SwapperKeys, ResolveLiveAddon);
        });
    }

    private nint ResolveLiveAddon(string swapperKey)
        => string.Equals(swapperKey, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal)
           || string.Equals(swapperKey, JournalDetailHost.GuildLeveJournalDetailSwapperKey, StringComparison.Ordinal)
            ? (nint)JournalDetailHost.FindQuestJournalDetail(_gameGui, swapperKey)
            : (nint)_gameGui.GetAddonByName<AtkUnitBase>(swapperKey, 1);

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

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
            if (isJournalDetail)
            {
                if (liveAddon is null)
                {
                    JournalDetailHost.ClearCache();
                    _swapper.ClearAddon(QuestTextPolicy.JournalDetailAddon, null);
                    ResetAddonTracking(QuestTextPolicy.JournalDetailAddon);
                    _swapper.ClearAddon(JournalDetailHost.GuildLeveJournalDetailSwapperKey, null);
                    ResetAddonTracking(JournalDetailHost.GuildLeveJournalDetailSwapperKey);
                }
                else
                {
                    JournalDetailHost.InvalidateCache(liveAddon);
                    if (TryFindBoundJournalDetailKey(liveAddon, out var boundKey))
                    {
                        _swapper.ClearAddon(boundKey, liveAddon);
                        ResetAddonTracking(boundKey);
                    }
                }

                return;
            }

            _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonTracking(addonName);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            if (isJournalDetail)
            {
                if (liveAddon is null)
                {
                    JournalDetailHost.ClearCache();
                    _swapper.DropAddon(QuestTextPolicy.JournalDetailAddon);
                    ResetAddonTracking(QuestTextPolicy.JournalDetailAddon);
                    _swapper.DropAddon(JournalDetailHost.GuildLeveJournalDetailSwapperKey);
                    ResetAddonTracking(JournalDetailHost.GuildLeveJournalDetailSwapperKey);
                }
                else
                {
                    JournalDetailHost.InvalidateCache(liveAddon);
                    if (TryFindBoundJournalDetailKey(liveAddon, out var boundKey))
                    {
                        _swapper.DropAddon(boundKey);
                        ResetAddonTracking(boundKey);
                    }
                }

                return;
            }

            _swapper.DropAddon(addonName);
            ResetAddonTracking(addonName);
            return;
        }

        if (isJournalDetail)
        {
            if (liveAddon is null)
            {
                _swapper.MarkDirty(QuestTextPolicy.JournalDetailAddon);
                _swapper.MarkDirty(JournalDetailHost.GuildLeveJournalDetailSwapperKey);
                return;
            }

            var owner = JournalDetailHost.ResolveOwner(liveAddon, _gameGui);
            if (JournalDetailHost.IsDutyOwned(owner))
                return;

            _swapper.MarkDirty(JournalDetailHost.QuestSwapperKeyFor(owner));
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private bool TryFindBoundJournalDetailKey(AtkUnitBase* liveAddon, out string boundKey)
    {
        if (_swapper.IsBoundTo(QuestTextPolicy.JournalDetailAddon, liveAddon))
        {
            boundKey = QuestTextPolicy.JournalDetailAddon;
            return true;
        }

        if (_swapper.IsBoundTo(JournalDetailHost.GuildLeveJournalDetailSwapperKey, liveAddon))
        {
            boundKey = JournalDetailHost.GuildLeveJournalDetailSwapperKey;
            return true;
        }

        boundKey = string.Empty;
        return false;
    }

    private void HandlePreDraw(string addonName, AtkUnitBase* liveAddon)
    {
        var isJournalDetail = string.Equals(addonName, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal);
        var swapperKey = addonName;
        if (isJournalDetail)
        {
            if (liveAddon is null)
            {
                liveAddon = JournalDetailHost.FindQuestJournalDetail(_gameGui, QuestTextPolicy.JournalDetailAddon);
                if (liveAddon is null)
                    liveAddon = JournalDetailHost.FindQuestJournalDetail(_gameGui, JournalDetailHost.GuildLeveJournalDetailSwapperKey);
            }

            var owner = liveAddon is not null
                ? JournalDetailHost.ResolveOwner(liveAddon, _gameGui)
                : JournalDetailOwner.Journal;

            // Duty Finder and Raid Finder also embed JournalDetail via AtkAddonControl. Yield
            // immediately so DutyHandler owns those instances without QuestHandler clobbering them.
            if (liveAddon is not null && JournalDetailHost.IsDutyOwned(owner))
            {
                if (TryFindBoundJournalDetailKey(liveAddon, out var boundKey))
                {
                    _swapper.ClearAddon(boundKey, liveAddon);
                    ResetAddonTracking(boundKey);
                }

                return;
            }

            swapperKey = JournalDetailHost.QuestSwapperKeyFor(owner);
        }
        else if (liveAddon is null)
        {
            liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        }

        if (!QuestTextPolicy.IsAddonEnabled(_configuration, addonName))
        {
            if (isJournalDetail)
            {
                if (_swapper.HasEntries(swapperKey) && (liveAddon is null || _swapper.IsBoundTo(swapperKey, liveAddon)))
                    _swapper.ClearAddon(swapperKey, liveAddon);
                ResetAddonTracking(swapperKey);
            }
            else
            {
                if (_swapper.HasEntries(addonName))
                    _swapper.ClearAddon(addonName, liveAddon);
                ResetAddonTracking(addonName);
            }

            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        if (CheckScriptLoadVersionChanged(swapperKey, _getLookup()?.Quests))
            _swapper.MarkDirty(swapperKey);

        if (string.Equals(addonName, QuestTextPolicy.ToDoListAddon, StringComparison.Ordinal))
        {
            var sig = ComputeToDoSignature((AddonToDoList*)liveAddon);
            if (sig != _lastToDoSignature)
            {
                _lastToDoSignature = sig;
                _swapper.MarkDirty(swapperKey);
            }
            else
            {
                _swapper.CheckPeriodicFingerprint(swapperKey, liveAddon, includeListRenderers: false);
            }
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalAddon, StringComparison.Ordinal)
                 || string.Equals(addonName, QuestTextPolicy.RecommendListAddon, StringComparison.Ordinal))
        {
            _swapper.CheckPeriodicFingerprint(swapperKey, liveAddon, includeListRenderers: true);
        }
        else if (isJournalDetail)
        {
            var sig = ComputeJournalDetailSignature((AddonJournalDetail*)liveAddon);
            ref var lastSig = ref (string.Equals(swapperKey, JournalDetailHost.GuildLeveJournalDetailSwapperKey, StringComparison.Ordinal)
                ? ref _lastGuildLeveDetailSignature
                : ref _lastJournalDetailSignature);
            if (sig != lastSig)
            {
                lastSig = sig;
                _swapper.MarkDirty(swapperKey);
            }
            else
            {
                _swapper.CheckPeriodicFingerprint(swapperKey, liveAddon, includeListRenderers: false);
            }
        }
        else if (string.Equals(addonName, QuestTextPolicy.ScenarioTreeAddon, StringComparison.Ordinal))
        {
            var sig = ComputeScenarioTreeSignature();
            if (sig != _lastScenarioTreeSignature)
            {
                _lastScenarioTreeSignature = sig;
                _swapper.MarkDirty(swapperKey);
            }
            else
            {
                _swapper.CheckPeriodicFingerprint(swapperKey, liveAddon, includeListRenderers: false);
            }
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalAcceptAddon, StringComparison.Ordinal)
                 || string.Equals(addonName, QuestTextPolicy.JournalResultAddon, StringComparison.Ordinal))
        {
            _swapper.CheckPeriodicFingerprint(swapperKey, liveAddon, includeListRenderers: false, intervalMs: 150);
        }

        if (_swapper.NeedsRescan(swapperKey, liveAddon, retryEmptyMs: 250))
        {
            _swapper.ClearSwapsForRescan(swapperKey, liveAddon);
            TranslateAddon(addonName, swapperKey, liveAddon);
        }
    }

    private bool CheckScriptLoadVersionChanged(string swapperKey, QuestLookup? currentLookup)
    {
        if (string.Equals(swapperKey, QuestTextPolicy.ToDoListAddon, StringComparison.Ordinal))
            return _toDoScriptVersion.SyncAndDetectChange(currentLookup);
        if (string.Equals(swapperKey, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal))
            return _journalDetailScriptVersion.SyncAndDetectChange(currentLookup);
        if (string.Equals(swapperKey, JournalDetailHost.GuildLeveJournalDetailSwapperKey, StringComparison.Ordinal))
            return _guildLeveDetailScriptVersion.SyncAndDetectChange(currentLookup);
        if (string.Equals(swapperKey, QuestTextPolicy.JournalAcceptAddon, StringComparison.Ordinal))
            return _journalAcceptScriptVersion.SyncAndDetectChange(currentLookup);
        if (string.Equals(swapperKey, QuestTextPolicy.JournalResultAddon, StringComparison.Ordinal))
            return _journalResultScriptVersion.SyncAndDetectChange(currentLookup);

        return false;
    }

    private void ResetAllTracking()
    {
        _lastToDoSignature = 0;
        _toDoScriptVersion.Reset();
        _lastJournalDetailSignature = 0;
        _journalDetailScriptVersion.Reset();
        _lastGuildLeveDetailSignature = 0;
        _guildLeveDetailScriptVersion.Reset();
        _journalAcceptScriptVersion.Reset();
        _journalResultScriptVersion.Reset();
        _lastScenarioTreeSignature = 0;
    }

    private void ResetAddonTracking(string swapperKey)
    {
        if (string.Equals(swapperKey, QuestTextPolicy.ToDoListAddon, StringComparison.Ordinal))
        {
            _lastToDoSignature = 0;
            _toDoScriptVersion.Reset();
        }
        else if (string.Equals(swapperKey, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal))
        {
            _lastJournalDetailSignature = 0;
            _journalDetailScriptVersion.Reset();
        }
        else if (string.Equals(swapperKey, JournalDetailHost.GuildLeveJournalDetailSwapperKey, StringComparison.Ordinal))
        {
            _lastGuildLeveDetailSignature = 0;
            _guildLeveDetailScriptVersion.Reset();
        }
        else if (string.Equals(swapperKey, QuestTextPolicy.JournalAcceptAddon, StringComparison.Ordinal))
            _journalAcceptScriptVersion.Reset();
        else if (string.Equals(swapperKey, QuestTextPolicy.JournalResultAddon, StringComparison.Ordinal))
            _journalResultScriptVersion.Reset();
        else if (string.Equals(swapperKey, QuestTextPolicy.ScenarioTreeAddon, StringComparison.Ordinal))
            _lastScenarioTreeSignature = 0;

        _swapper.ResetFingerprint(swapperKey);
    }

    private void TranslateAddon(string addonName, string swapperKey, AtkUnitBase* addon)
    {
        if (addon is null || !addon->IsVisible)
            return;

        var surfaceLookup = _getLookup();
        var questLookup = surfaceLookup?.Quests;
        var mapLookup = surfaceLookup?.Maps;
        var menuLookup = surfaceLookup?.Menus;
        var store = _getStore();
        if (questLookup is null && store is null)
            return;

        questLookup ??= QuestLookup.Empty;

        var translateTitles = QuestTextPolicy.IsQuestTitleInGameText(_configuration);
        var translateDetails = QuestTextPolicy.IsQuestDetailsInGameText(_configuration);
        if (!translateTitles && !translateDetails)
        {
            _swapper.MarkScanned(swapperKey, clearDirty: true, settledEmpty: true);
            return;
        }

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Quests).ShowEnglish;
        var playerName = _getPlayerName();
        var versionBeforeScan = questLookup.ScriptLoadVersion;
        var sawVisibleText = false;

        if (string.Equals(addonName, QuestTextPolicy.ToDoListAddon, StringComparison.Ordinal))
        {
            ReadTrackedQuests(_trackedQuestIds, _trackedLeveIds, _trackedQuestIdByName);
            var todoAddon = (AddonToDoList*)addon;
            _lastToDoSignature = ComputeToDoSignature(todoAddon);
            TranslateToDoListCore(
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
            _swapper.RecordVisibleTextFingerprint(swapperKey, addon, includeListRenderers: false);
            sawVisibleText = _swapper.HasEntries(swapperKey) || _swapper.GetFingerprint(swapperKey) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalAddon, StringComparison.Ordinal))
        {
            TranslateJournalCore(_swapper, addon, questLookup, translateTitles, showEnglish, mapLookup, menuLookup, store);
            _swapper.RecordVisibleTextFingerprint(swapperKey, addon, includeListRenderers: true);
            sawVisibleText = _swapper.HasEntries(swapperKey) || _swapper.GetFingerprint(swapperKey) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalDetailAddon, StringComparison.Ordinal))
        {
            var detailAddon = (AddonJournalDetail*)addon;
            var (selectedQuestId, secondaryQuestId, _) = ReadSelectedJournalQuestIds();
            TranslateJournalDetailCore(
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
                secondaryQuestId,
                menuLookup,
                swapperKey);
            if (string.Equals(swapperKey, JournalDetailHost.GuildLeveJournalDetailSwapperKey, StringComparison.Ordinal))
            {
                _guildLeveDetailScriptVersion.RecordScan(questLookup, versionBeforeScan, hasPendingScripts);
                _lastGuildLeveDetailSignature = ComputeJournalDetailSignature(detailAddon);
            }
            else
            {
                _journalDetailScriptVersion.RecordScan(questLookup, versionBeforeScan, hasPendingScripts);
                _lastJournalDetailSignature = ComputeJournalDetailSignature(detailAddon);
            }

            _swapper.RecordVisibleTextFingerprint(swapperKey, addon, includeListRenderers: false);
            sawVisibleText = _swapper.HasEntries(swapperKey) || _swapper.GetFingerprint(swapperKey) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalAcceptAddon, StringComparison.Ordinal))
        {
            // Capture pre-swap English fingerprint BEFORE swapping because PostDraw restores English.
            _swapper.RecordVisibleTextFingerprint(swapperKey, addon, includeListRenderers: false);
            var activeQuestId = ReadActiveQuestRowIdFromEventFramework();
            TranslateJournalAcceptCore(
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
            sawVisibleText = _swapper.HasEntries(swapperKey) || _swapper.GetFingerprint(swapperKey) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, QuestTextPolicy.JournalResultAddon, StringComparison.Ordinal))
        {
            // Capture pre-swap English fingerprint BEFORE swapping because PostDraw restores English.
            _swapper.RecordVisibleTextFingerprint(swapperKey, addon, includeListRenderers: false);
            var activeQuestId = ReadActiveQuestRowIdFromEventFramework();
            TranslateJournalResultCore(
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
            sawVisibleText = _swapper.HasEntries(swapperKey) || _swapper.GetFingerprint(swapperKey) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, QuestTextPolicy.ScenarioTreeAddon, StringComparison.Ordinal))
        {
            Span<uint> scenarioQuestIds = stackalloc uint[6];
            var count = ReadScenarioTreeQuestIds(scenarioQuestIds);
            TranslateScenarioTreeCore(
                _swapper,
                addon,
                scenarioQuestIds[..count],
                questLookup,
                translateTitles,
                showEnglish);
            _lastScenarioTreeSignature = ComputeScenarioTreeSignature();
            _swapper.RecordVisibleTextFingerprint(swapperKey, addon, includeListRenderers: false);
            sawVisibleText = _swapper.HasEntries(swapperKey) || _swapper.GetFingerprint(swapperKey) != AtkHash.OffsetBasis;
        }
        else if (string.Equals(addonName, QuestTextPolicy.RecommendListAddon, StringComparison.Ordinal))
        {
            TranslateRecommendListCore(_swapper, addon, questLookup, translateTitles, showEnglish);
            _swapper.RecordVisibleTextFingerprint(swapperKey, addon, includeListRenderers: true);
            sawVisibleText = _swapper.HasEntries(swapperKey) || _swapper.GetFingerprint(swapperKey) != AtkHash.OffsetBasis;
        }

        _swapper.MarkScanned(swapperKey, clearDirty: true, settledEmpty: sawVisibleText);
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
        AddonLifecycleRegistration.UnregisterStandard(
            _addonLifecycle,
            AddonNames,
            _onAddonEvent,
            QuestTextPolicy.RequiresPostDrawRestore);

        JournalDetailHost.ClearCache();
        _swapper.RestoreAllLive(_gameGui, SwapperKeys, ResolveLiveAddon);
    }
}
