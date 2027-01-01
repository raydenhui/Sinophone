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

        ResetAllTracking();
        _swapper.RestoreAllLive(_gameGui, SwapperKeys, ResolveLiveAddon);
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
                    _swapper.ClearAddon(QuestTextPolicy.JournalDetailAddon, null);
                    ResetAddonTracking(QuestTextPolicy.JournalDetailAddon);
                    _swapper.ClearAddon(JournalDetailHost.GuildLeveJournalDetailSwapperKey, null);
                    ResetAddonTracking(JournalDetailHost.GuildLeveJournalDetailSwapperKey);
                }
                else if (TryFindBoundJournalDetailKey(liveAddon, out var boundKey))
                {
                    _swapper.ClearAddon(boundKey, liveAddon);
                    ResetAddonTracking(boundKey);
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
                    _swapper.DropAddon(QuestTextPolicy.JournalDetailAddon);
                    ResetAddonTracking(QuestTextPolicy.JournalDetailAddon);
                    _swapper.DropAddon(JournalDetailHost.GuildLeveJournalDetailSwapperKey);
                    ResetAddonTracking(JournalDetailHost.GuildLeveJournalDetailSwapperKey);
                }
                else if (TryFindBoundJournalDetailKey(liveAddon, out var boundKey))
                {
                    _swapper.DropAddon(boundKey);
                    ResetAddonTracking(boundKey);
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
                        LogDetailFitFailure(log, swapper, QuestTextPolicy.ToDoListAddon, node, fitMode, translatedDetail.Length);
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
        bool showEnglish,
        MapLookup? mapLookup = null,
        MenuLookup? menuLookup = null,
        TranslationStore? store = null)
        => TranslateQuestTitleListCore(
            swapper,
            QuestTextPolicy.JournalAddon,
            addon,
            lookup,
            translateTitles,
            showEnglish,
            mapLookup,
            menuLookup,
            store);

    private static bool TranslateQuestTitleListCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        QuestLookup lookup,
        bool translateTitles,
        bool showEnglish,
        MapLookup? mapLookup = null,
        MenuLookup? menuLookup = null,
        TranslationStore? store = null)
    {
        if (addon is null || !translateTitles)
            return false;

        swapper.BindAddon(addonName, addon);
        var nodes = swapper.CollectTextNodes(addon, skipEditableInputs: true);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(addonName);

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
                        if (mapLookup is not null && mapLookup.TryResolvePlaceNameByEnglish(core, out var placeCn))
                            return placeCn;
                        if (QuestTextPolicy.TryResolveJournalChromeLabel(core, menuLookup, store, out var chromeCn))
                            return chromeCn;
                        return null;
                    },
                    out var translated)
                && SwapPreservingRowLayout(swapper, addonName, node, translated))
            {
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
        uint secondarySelectedQuestId = 0,
        MenuLookup? menuLookup = null,
        string swapperKey = QuestTextPolicy.JournalDetailAddon)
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
            secondarySelectedQuestId,
            menuLookup,
            swapperKey);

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
        uint secondarySelectedQuestId = 0,
        MenuLookup? menuLookup = null,
        string swapperKey = QuestTextPolicy.JournalDetailAddon)
    {
        hasPendingScripts = false;
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(swapperKey, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        var titleNode = addon->DutyNameTextNode;
        if (titleNode is not null && titleNode->AtkResNode.Type == NodeType.Text)
            swapper.AddNode(titleNode);
        else
            titleNode = null;
        swapper.PruneToCollectedNodes(swapperKey);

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
                        swapperKey,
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
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AcceptMapButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->InitiateButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AbandonDeclineButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AtkComponentButton2C8, ref excludedButtons);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (node == titleNode || !IsNodeVisible(node))
                continue;

            if (excludedButtons is not null && excludedButtons.Contains(address))
            {
                var btnText = ReadNodePlainText(node);
                if (QuestTextPolicy.TryResolveJournalChromeLabel(btnText, menuLookup, store, out var btnCn)
                    && SwapPreservingRowLayout(swapper, swapperKey, node, btnCn))
                {
                    swappedAny = true;
                }

                // Never let button labels fall through to TryTranslateDetailBlock.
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
                        swapperKey,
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
                    LogDetailFitFailure(log, swapper, swapperKey, node, fitMode, translatedDetail.Length);
                }
            }
            else if (!nodePending
                     && QuestTextPolicy.TryResolveJournalChromeLabel(text, menuLookup, store, out var headingCn)
                     && SwapPreservingRowLayout(swapper, swapperKey, node, headingCn))
            {
                swappedAny = true;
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
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AcceptButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->DeclineButton, ref excludedButtons);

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
                        LogDetailFitFailure(log, swapper, QuestTextPolicy.JournalAcceptAddon, canvasNode, NodeFitMode.WrapMultiLine, translatedCanvas.Length);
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
                    LogDetailFitFailure(log, swapper, QuestTextPolicy.JournalAcceptAddon, node, fitMode, translatedDetail.Length);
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
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->CompleteButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->DeclineButton, ref excludedButtons);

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
                    LogDetailFitFailure(log, swapper, QuestTextPolicy.JournalResultAddon, node, fitMode, translatedDetail.Length);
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
        => TranslateQuestTitleListCore(swapper, QuestTextPolicy.RecommendListAddon, addon, lookup, translateTitles, showEnglish);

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
        var hash = AtkHash.OffsetBasis;
        var agent = AgentScenarioTree.Instance();
        if (agent is null || agent->Data is null)
            return hash;

        var data = agent->Data;
        hash = AtkHash.MixUInt(hash, data->DisplayMode);
        hash = AtkHash.MixUInt(hash, data->ScenarioTreeTipsId);
        hash = AtkHash.MixUInt(hash, data->MSQPathIndex);

        foreach (var id in data->MainScenarioQuestIds)
            hash = AtkHash.MixUInt(hash, id);

        foreach (var id in data->JobQuestIds)
            hash = AtkHash.MixUInt(hash, id);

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

    private ref struct TitleTranslateState
    {
        public IReadOnlyDictionary<string, uint>? TrackedQuestIdByName;
        public ReadOnlySpan<uint> TrackedLeveIds;
        public QuestLookup Lookup;
        public bool ShowEnglish;
    }

    private ref struct DetailTranslateState
    {
        public ReadOnlySpan<uint> CandidateQuestRowIds;
        public ReadOnlySpan<uint> CandidateLeveIds;
        public QuestLookup Lookup;
        public TranslationStore? Store;
        public string? PlayerName;
        public bool AnyPending;
    }

    private static bool TryTranslateTitleText(
        string text,
        IReadOnlyDictionary<string, uint>? trackedQuestIdByName,
        ReadOnlySpan<uint> trackedLeveIds,
        QuestLookup lookup,
        bool showEnglish,
        out string translated)
    {
        var state = new TitleTranslateState
        {
            TrackedQuestIdByName = trackedQuestIdByName,
            TrackedLeveIds = trackedLeveIds,
            Lookup = lookup,
            ShowEnglish = showEnglish,
        };
        return QuestTextPolicy.TryTranslateWithAffixes(
            text,
            ref state,
            static (ref s, core) => ResolveTitleCore(ref s, core),
            out translated);
    }

    private static string? ResolveTitleCore(ref TitleTranslateState state, string core)
    {
        var lookup = state.Lookup;
        if (state.TrackedQuestIdByName is not null
            && TryGetTrackedQuestId(state.TrackedQuestIdByName, core, out var trackedId, out var trackedKey)
            && lookup.TryResolveQuestNameById(trackedId, out var trackedCn))
        {
            var cleanEn = lookup.TryGetEnglishQuestName(trackedId, out var trackedEn)
                ? QuestLookup.NormalizeKey(trackedEn)
                : trackedKey;
            return QuestTextPolicy.FormatQuestTitle(trackedCn, cleanEn, state.ShowEnglish);
        }

        if (lookup.TryResolveQuestNameByEnglish(core, out var qCn, out var qId, out var matchedQuestEn))
        {
            var cleanEn = lookup.TryGetEnglishQuestName(qId, out var en)
                ? QuestLookup.NormalizeKey(en)
                : matchedQuestEn;
            return QuestTextPolicy.FormatQuestTitle(qCn, cleanEn, state.ShowEnglish);
        }

        if (!state.TrackedLeveIds.IsEmpty)
        {
            var normCore = QuestLookup.NormalizeKey(core);
            for (var i = 0; i < state.TrackedLeveIds.Length; i++)
            {
                var leveId = state.TrackedLeveIds[i];
                if (lookup.TryGetEnglishLeveName(leveId, out var leveEn)
                    && MatchesNormalizedSingle(core, normCore, QuestLookup.NormalizeKey(leveEn))
                    && lookup.TryResolveLeveNameById(leveId, out var leveCn))
                {
                    return QuestTextPolicy.FormatQuestTitle(leveCn, QuestLookup.NormalizeKey(leveEn), state.ShowEnglish);
                }
            }
        }

        if (lookup.TryResolveLeveNameByEnglish(core, out var lCn, out var matchedLeveEn))
            return QuestTextPolicy.FormatQuestTitle(lCn, matchedLeveEn, state.ShowEnglish);

        return null;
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
        var state = new DetailTranslateState
        {
            CandidateQuestRowIds = candidateQuestRowIds,
            CandidateLeveIds = candidateLeveIds,
            Lookup = lookup,
            Store = store,
            PlayerName = playerName,
            AnyPending = false,
        };

        var ok = QuestTextPolicy.TryTranslateMultiLine(
            text,
            ref state,
            static (ref s, line) => ResolveDetailLine(ref s, line),
            out translated,
            shouldAbort: static (ref s) => s.AnyPending);

        hasPendingScripts = state.AnyPending;
        return ok;
    }

    private static string? ResolveDetailLine(ref DetailTranslateState state, string line)
    {
        var lookup = state.Lookup;
        if (lookup.TryResolveQuestDetailLineForAny(state.CandidateQuestRowIds, line, state.Store, out var cn, out var linePending, state.PlayerName))
            return cn;

        if (linePending)
        {
            state.AnyPending = true;
            return null;
        }

        if (!state.CandidateLeveIds.IsEmpty)
        {
            var normLine = QuestLookup.NormalizeKey(line);
            for (var i = 0; i < state.CandidateLeveIds.Length; i++)
            {
                var leveId = state.CandidateLeveIds[i];
                if (lookup.TryGetEnglishLeveDescription(leveId, out var leveEnDesc)
                    && MatchesNormalizedSingle(line, normLine, QuestLookup.NormalizeKey(leveEnDesc))
                    && lookup.TryResolveLeveDescriptionById(leveId, out var leveCnDesc))
                {
                    return leveCnDesc;
                }
            }

            if (lookup.TryResolveLeveDescriptionByEnglish(line, out var fallbackLeveDesc))
                return fallbackLeveDesc;
        }

        return null;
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
        var hash = AtkHash.OffsetBasis;
        if (addon is not null)
            hash = AtkHash.MixUInt(hash, addon->RightAligned ? 1u : 0u);

        var ui = UIState.Instance();
        if (ui is null)
            return hash;

        var tracked = ui->QuestTodoList.Todo.TrackedQuests;
        hash = AtkHash.MixUInt(hash, (uint)tracked.Count);

        foreach (ref var entry in tracked.AsSpan())
        {
            hash = AtkHash.MixUInt(hash, entry.QuestId);
            hash = AtkHash.MixUInt(hash, entry.Sequence);
            hash = AtkHash.MixUInt(hash, (uint)entry.ObjectivesCount);
            hash = AtkHash.MixUInt(hash, (uint)entry.LeveDataId);
        }

        return hash;
    }

    private static ulong ComputeJournalDetailSignature(AddonJournalDetail* addon)
    {
        var (primary, secondary, isCompleted) = ReadSelectedJournalQuestIds();
        var hash = ComputeJournalDetailSignature(primary, addon);
        hash = AtkHash.MixUInt(hash, secondary);
        hash = AtkHash.MixUInt(hash, isCompleted ? 1u : 0u);
        return hash;
    }

    internal static ulong ComputeJournalDetailSignature(uint selectedQuestId, AddonJournalDetail* addon)
    {
        var hash = AtkHash.MixUInt(AtkHash.OffsetBasis, selectedQuestId);

        if (addon is not null
            && addon->DutyNameTextNode is not null
            && addon->DutyNameTextNode->AtkResNode.Type == NodeType.Text)
        {
            hash = AtkHash.MixBytes(hash, addon->DutyNameTextNode->NodeText.AsSpan());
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
        => AtkNodeHelpers.IsNodeVisible(node);

    internal static string ReadNodePlainText(AtkTextNode* node)
        => SeStringNodeText.ReadNodePlainText(node);

    private static bool SwapPreservingRowLayout(
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        string text)
        => swapper.SwapFittedPreserveLayout(addonName, node, text);

    private static bool SwapQuestNode(
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        string translated,
        NodeFitMode fitMode,
        bool isDetail)
    {
        if (isDetail && translated.IndexOfAny(['\r', '\n']) >= 0)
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
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        NodeFitMode fitMode,
        int translatedLength)
    {
        if (!swapper.TryLatchDiagnosticKey(addonName, $"fit:{node->NodeId}:{fitMode}:{translatedLength}"))
            return;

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

        _swapper.RestoreAllLive(_gameGui, SwapperKeys, ResolveLiveAddon);
    }
}
