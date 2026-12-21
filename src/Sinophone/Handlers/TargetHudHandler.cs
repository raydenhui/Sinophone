using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays;
using Sinophone.Diagnostics;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Translates target, target-of-target, focus-target, and enemy-list HUD names in compatible
/// native (<c>InGameText</c>) mode across <c>_TargetInfo</c>, <c>_TargetInfoMainTarget</c>,
/// <c>_TargetInfoTargetOfTarget</c>, <c>_FocusTargetInfo</c>, and <c>_EnemyList</c>.
/// </summary>
/// <remarks>
/// 100% plugin-safe: never mutates <see cref="IGameObject.Name"/> or EXD sheet pages. Resolves
/// NPC and interactable names by live <see cref="IGameObject"/> identity (<c>BNpcName</c> via
/// <see cref="ICharacter.NameId"/>, <c>ENpcResident</c>, <c>Treasure</c>, <c>EObjName</c>, and
/// <c>Companion</c> via <see cref="IGameObject.BaseId"/>, plus <c>GatheringPointName</c> via
/// <see cref="MapLookup"/>) and swaps only the HUD <c>AtkTextNode</c> text on persistent
/// <c>PreDraw</c> using <see cref="NodeFitMode.PreserveLayout"/> / <see cref="NodeFitMode.GrowSingleLine"/>
/// with <see cref="TextFitter"/> trimming so reused HUD nodes never carry forced
/// <c>TextFlags.Ellipsis</c> across target switches.
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class TargetHudHandler : IDisposable
{
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;
    private const int MinFitColumnWidth = 80;
    private const long FingerprintIntervalMs = 150;

    private static readonly string[] AddonNames =
    [
        TargetHudTextPolicy.TargetInfoAddon,
        TargetHudTextPolicy.TargetInfoMainTargetAddon,
        TargetHudTextPolicy.TargetInfoTargetOfTargetAddon,
        TargetHudTextPolicy.FocusTargetInfoAddon,
        TargetHudTextPolicy.EnemyListAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly ITargetManager _targetManager;
    private readonly IObjectTable _objectTable;
    private readonly Configuration _configuration;
    private readonly Func<TranslationStore?> _getStore;
    private readonly Func<NativeSurfaceLookup?>? _getLookup;
    private readonly PluginLog _log;
    private readonly FailureRecorder? _failures;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly AddonTrackingState _targetInfoState = new();
    private readonly AddonTrackingState _mainTargetState = new();
    private readonly AddonTrackingState _targetOfTargetState = new();
    private readonly AddonTrackingState _focusTargetState = new();
    private readonly AddonTrackingState _enemyListState = new();
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private bool _disposed;

    public TargetHudHandler(
        IGameGui gameGui,
        IAddonLifecycle addonLifecycle,
        ITargetManager targetManager,
        IObjectTable objectTable,
        Configuration configuration,
        Func<TranslationStore?> getStore,
        IPluginLog log,
        FailureRecorder? failures = null,
        Func<NativeSurfaceLookup?>? getLookup = null)
    {
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _targetManager = targetManager;
        _objectTable = objectTable;
        _configuration = configuration;
        _getStore = getStore;
        _getLookup = getLookup;
        _failures = failures;
        _log = new PluginLog(log, configuration, LogCategory.NamePlates);
        _onAddonEvent = OnAddonEvent;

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

        HookGuard.Run(_log, "Target HUD refresh", () =>
        {
            ResetAllSignatures();

            if (!TargetHudTextPolicy.IsAnyHudTargetInGameText(_configuration))
            {
                _swapper.RestoreAll();
                return;
            }

            foreach (var addonName in AddonNames)
            {
                var liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
                RefreshAddonCore(_swapper, addonName, liveAddon);
            }
        });
    }

    internal static bool RefreshAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* liveAddon)
    {
        swapper.ClearAddon(addonName, liveAddon);
        swapper.MarkDirty(addonName);
        return false;
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        ResetAllSignatures();
        _swapper.RestoreAll();
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        // Value-tuple + static lambda keeps PreDraw allocation-free.
        HookGuard.Run(
            _log,
            "Target HUD native",
            (Self: this, EventType: eventType, Args: args),
            static state => state.Self.HandleAddonEvent(state.EventType, state.Args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;
        var liveAddon = args.GetAddonPointer<AtkUnitBase>();

        if (eventType == AddonEvent.PreDraw)
        {
            HandlePreDraw(addonName, liveAddon);
            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose)
        {
            _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonSignature(addonName);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            _swapper.DropAddon(addonName);
            ResetAddonSignature(addonName);
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private void HandlePreDraw(string addonName, AtkUnitBase* liveAddon)
    {
        if (liveAddon is null)
            liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);

        if (!TargetHudTextPolicy.IsAnyHudTargetInGameText(_configuration))
        {
            if (_swapper.HasEntries(addonName))
                _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonSignature(addonName);
            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        var state = GetAddonState(addonName);
        var signature = ComputeAddonSignature(addonName);
        if (state is not null && signature != state.Signature)
        {
            state.Signature = signature;
            state.ResetScanResults();
            _swapper.MarkDirty(addonName);
        }

        var changedByGame = _swapper.SyncForDraw(addonName, liveAddon);
        if (!changedByGame && !_swapper.IsDirty(addonName) && state is not null)
        {
            var now = Environment.TickCount64;
            if (state.HasPendingUnresolvedEntity
                && now - state.LastLateNodeCheckTickMs >= FingerprintIntervalMs)
            {
                state.LastLateNodeCheckTickMs = now;
                _swapper.MarkDirty(addonName);
            }
            else if (state.HasUnmatchedCandidates
                     && now - state.LastLateNodeCheckTickMs >= FingerprintIntervalMs)
            {
                state.LastLateNodeCheckTickMs = now;
                if (HasUnmatchedCandidateNode(_swapper, addonName, liveAddon, CollectionsMarshal.AsSpan(state.Candidates)))
                    _swapper.MarkDirty(addonName);
            }
        }

        if (changedByGame || _swapper.IsDirty(addonName))
        {
            _swapper.ClearAddon(addonName, liveAddon);
            TranslateAddon(addonName, liveAddon);
        }
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon)
    {
        if (addon is null || !addon->IsVisible)
            return;

        var state = GetAddonState(addonName);
        if (state is null)
            return;

        var store = _getStore();
        var lookup = _getLookup?.Invoke();
        if (store is null && lookup is null)
        {
            _swapper.MarkScanned(addonName, clearDirty: true);
            return;
        }

        state.Candidates.Clear();
        state.ExpectedNodeMatches = 0;
        state.HasPendingUnresolvedEntity = false;
        CollectCandidatesForAddon(addonName, store, lookup, state);

        state.Signature = ComputeAddonSignature(addonName);

        TranslateHudAddonCore(
            _swapper,
            addonName,
            addon,
            CollectionsMarshal.AsSpan(state.Candidates),
            out var matchedSwapCount);

        // Always clear Dirty after a scan so steady frames, player targets, untranslated NPCs,
        // and ticking HP%/castbar/buff timers do zero rescans; late-populated ToT or EnemyList
        // rows only poll when unresolved entities or unmatched resolved candidates remain.
        state.LastMatchedSwapCount = matchedSwapCount;
        state.LastLateNodeCheckTickMs = Environment.TickCount64;
        _swapper.MarkScanned(addonName, clearDirty: true);
    }

    internal static bool HasUnmatchedCandidateNode(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        ReadOnlySpan<ResolvedHudCandidate> candidates)
    {
        if (addon is null || candidates.IsEmpty)
            return false;

        var nodes = swapper.CollectTextNodes(addon);
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = (AtkTextNode*)nodes[i];
            if (!IsNodeVisible(node) || swapper.HasIntactSwap(addonName, node))
                continue;

            var rawSpan = node->NodeText.AsSpan();
            if (!rawSpan.IsEmpty && TargetHudTextPolicy.MatchesAnyCandidate(rawSpan, candidates))
                return true;
        }

        return false;
    }

    internal static bool TranslateHudAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        ReadOnlySpan<ResolvedHudCandidate> candidates)
        => TranslateHudAddonCore(swapper, addonName, addon, candidates, out _);

    internal static bool TranslateHudAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        ReadOnlySpan<ResolvedHudCandidate> candidates,
        out int swappedCount)
    {
        swappedCount = 0;
        if (addon is null)
            return false;

        swapper.BindAddon(addonName, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.PruneToCollectedNodes(addonName);

        if (candidates.IsEmpty)
            return false;

        var allowAutoGrow = !string.Equals(addonName, TargetHudTextPolicy.EnemyListAddon, StringComparison.Ordinal)
                            && !string.Equals(addonName, TargetHudTextPolicy.TargetInfoTargetOfTargetAddon, StringComparison.Ordinal);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            if (swapper.HasIntactSwap(addonName, node))
            {
                swappedCount++;
                continue;
            }

            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

            var maxWidth = swapper.GetColumnMaxWidth(addonName, node);
            Func<string, string, bool, string>? fitHeadWithSuffix = null;
            if (maxWidth >= MinFitColumnWidth)
            {
                fitHeadWithSuffix = (head, suffix, hasDecorIcon) =>
                {
                    var totalBudget = hasDecorIcon ? Math.Max(32, maxWidth - 22) : maxWidth;
                    if (suffix.Length == 0)
                    {
                        return TextFitter.TruncateToFit(
                            head,
                            totalBudget,
                            candidate => swapper.MeasureText(node, candidate).Width);
                    }

                    // Always reserve width for trailing duplicate-enemy letters (" A".." Z") so
                    // truncation never clips the enemy marker badge.
                    var suffixWidth = swapper.MeasureText(node, suffix).Width;
                    var headBudget = Math.Max(24, totalBudget - suffixWidth);
                    var fittedHead = TextFitter.TruncateToFit(
                        head,
                        headBudget,
                        candidate => swapper.MeasureText(node, candidate).Width);
                    return string.Concat(fittedHead, suffix);
                };
            }

            if (!TargetHudTextPolicy.TryTranslateSeString(
                    rawSpan,
                    candidates,
                    fitHeadWithSuffix,
                    out var displayKey,
                    out var translatedBytes))
            {
                continue;
            }

            // Never force TextFlags.Ellipsis onto persistent reused HUD nodes: FFXIV's
            // AtkTextNode::SetText truncates new target/player English names in-place when
            // Ellipsis is left set across target switches.
            var fitMode = allowAutoGrow && (node->TextFlags & TextFlags.AutoAdjustNodeSize) != 0
                ? NodeFitMode.GrowSingleLine
                : NodeFitMode.PreserveLayout;

            if (swapper.SwapUtf8(addonName, node, displayKey, translatedBytes, fitMode))
                swappedCount++;
        }

        return swappedCount > 0;
    }

    private void CollectCandidatesForAddon(
        string addonName,
        TranslationStore? store,
        NativeSurfaceLookup? lookup,
        AddonTrackingState state)
    {
        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoAddon, StringComparison.Ordinal))
        {
            var mainTarget = _targetManager.Target;
            TryAddCandidate(mainTarget, store, lookup, state);

            var targetOfTarget = ResolveTargetOfTarget(mainTarget);
            if (targetOfTarget is not null && (mainTarget is null || targetOfTarget.EntityId != mainTarget.EntityId))
                TryAddCandidate(targetOfTarget, store, lookup, state);

            return;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoMainTargetAddon, StringComparison.Ordinal))
        {
            TryAddCandidate(_targetManager.Target, store, lookup, state);
            return;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoTargetOfTargetAddon, StringComparison.Ordinal))
        {
            TryAddCandidate(ResolveTargetOfTarget(_targetManager.Target), store, lookup, state);
            return;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.FocusTargetInfoAddon, StringComparison.Ordinal))
        {
            TryAddCandidate(_targetManager.FocusTarget, store, lookup, state);
            return;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.EnemyListAddon, StringComparison.Ordinal))
        {
            CollectEnemyListCandidates(store, lookup, state);
        }
    }

    private void CollectEnemyListCandidates(
        TranslationStore? store,
        NativeSurfaceLookup? lookup,
        AddonTrackingState state)
    {
        var numberArray = EnemyListNumberArray.Instance();
        if (numberArray is null)
            return;

        var enemies = numberArray->Enemies;
        var count = Math.Clamp(
            numberArray->EnemyCount,
            0,
            Math.Min(enemies.Length, AddonEnemyList.MaxEnemyCount));

        for (var i = 0; i < count; i++)
        {
            var entityId = unchecked((uint)enemies[i].EntityId);
            if (entityId is 0 or TargetHudTextPolicy.InvalidEntityId)
                continue;

            var gameObject = _objectTable.SearchByEntityId(entityId);
            if (gameObject is null)
            {
                state.HasPendingUnresolvedEntity = true;
                continue;
            }

            TryAddCandidate(gameObject, store, lookup, state);
        }
    }

    private void TryAddCandidate(
        IGameObject? gameObject,
        TranslationStore? store,
        NativeSurfaceLookup? lookup,
        AddonTrackingState state)
    {
        if (gameObject is null || !TargetHudTextPolicy.IsEntityEnabled(_configuration, gameObject))
            return;

        var englishName = NamePlateNameWriter.ReadCleanSeString(gameObject.Name);
        if (string.IsNullOrWhiteSpace(englishName))
            return;

        var trace = _failures?.Begin("target-hud", nameof(TargetHudHandler), englishName);
        var (sheet, rowId) = NamePlateNameWriter.IdentifyNameSource(gameObject);
        if (sheet is not null && rowId != 0)
        {
            trace?.Input("sheet", sheet);
            trace?.Input("row", rowId.ToString());
        }

        if (!TargetHudTextPolicy.TryResolveEntity(gameObject, _configuration, store, out var candidate, trace, lookup))
        {
            trace?.Finish(FailureOutcome.Miss, "no-translation");
            return;
        }

        trace?.Finish(FailureOutcome.Hit);

        var formatted = TargetHudTextPolicy.FormatHudName(candidate.ChineseName, candidate.EnglishName, candidate.ShowEnglish);
        if (!string.Equals(formatted, candidate.EnglishName, StringComparison.Ordinal))
            state.ExpectedNodeMatches++;

        var destination = state.Candidates;
        for (var i = 0; i < destination.Count; i++)
        {
            if (string.Equals(destination[i].EnglishName, candidate.EnglishName, StringComparison.OrdinalIgnoreCase))
                return;
        }

        destination.Add(candidate);
    }

    private IGameObject? ResolveTargetOfTarget(IGameObject? mainTarget)
    {
        if (mainTarget?.TargetObject is { } direct)
            return direct;

        var hud2 = Hud2NumberArray.Instance();
        if (hud2 is null || !hud2->TargetHasTarget)
            return null;

        var totEntityId = unchecked((uint)hud2->TargetOfTargetEntityId);
        if (totEntityId is 0 or TargetHudTextPolicy.InvalidEntityId)
            return null;

        return _objectTable.SearchByEntityId(totEntityId);
    }

    private ulong ComputeAddonSignature(string addonName)
    {
        var hash = FnvOffsetBasis;

        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoAddon, StringComparison.Ordinal))
        {
            var mainTarget = _targetManager.Target;
            hash = HashGameObjectIdentity(hash, mainTarget);
            hash = HashGameObjectIdentity(hash, ResolveTargetOfTarget(mainTarget));
            return hash;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoMainTargetAddon, StringComparison.Ordinal))
            return HashGameObjectIdentity(hash, _targetManager.Target);

        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoTargetOfTargetAddon, StringComparison.Ordinal))
            return HashGameObjectIdentity(hash, ResolveTargetOfTarget(_targetManager.Target));

        if (string.Equals(addonName, TargetHudTextPolicy.FocusTargetInfoAddon, StringComparison.Ordinal))
            return HashGameObjectIdentity(hash, _targetManager.FocusTarget);

        if (string.Equals(addonName, TargetHudTextPolicy.EnemyListAddon, StringComparison.Ordinal))
        {
            var numberArray = EnemyListNumberArray.Instance();
            if (numberArray is null)
                return hash;

            var enemies = numberArray->Enemies;
            var count = Math.Clamp(
                numberArray->EnemyCount,
                0,
                Math.Min(enemies.Length, AddonEnemyList.MaxEnemyCount));
            hash = MixUInt(hash, (uint)count);

            for (var i = 0; i < count; i++)
            {
                var entityId = unchecked((uint)enemies[i].EntityId);
                hash = MixUInt(hash, entityId);
                if (entityId is 0 or TargetHudTextPolicy.InvalidEntityId)
                    continue;

                var gameObject = _objectTable.SearchByEntityId(entityId);
                hash = HashGameObjectIdentity(hash, gameObject);
            }

            return hash;
        }

        return hash;
    }

    private static ulong HashGameObjectIdentity(ulong hash, IGameObject? gameObject)
    {
        hash = MixUInt(hash, 0xA5A5u);
        if (gameObject is null)
            return hash;

        hash = MixUInt(hash, (uint)gameObject.ObjectKind);
        hash = MixUInt(hash, gameObject.EntityId);
        hash = MixUInt(hash, gameObject.BaseId);
        if (gameObject is IBattleNpc bnpc)
        {
            hash = MixUInt(hash, bnpc.NameId);
            hash = MixUInt(hash, (uint)bnpc.BattleNpcKind);
        }

        return hash;
    }

    private static ulong MixUInt(ulong hash, uint value)
    {
        hash ^= value;
        hash *= FnvPrime;
        return hash;
    }

    private AddonTrackingState? GetAddonState(string addonName)
        => addonName switch
        {
            TargetHudTextPolicy.TargetInfoAddon => _targetInfoState,
            TargetHudTextPolicy.TargetInfoMainTargetAddon => _mainTargetState,
            TargetHudTextPolicy.TargetInfoTargetOfTargetAddon => _targetOfTargetState,
            TargetHudTextPolicy.FocusTargetInfoAddon => _focusTargetState,
            TargetHudTextPolicy.EnemyListAddon => _enemyListState,
            _ => null,
        };

    private void ResetAddonSignature(string addonName)
        => GetAddonState(addonName)?.ResetAll();

    private void ResetAllSignatures()
    {
        _targetInfoState.ResetAll();
        _mainTargetState.ResetAll();
        _targetOfTargetState.ResetAll();
        _focusTargetState.ResetAll();
        _enemyListState.ResetAll();
    }

    private sealed class AddonTrackingState
    {
        public ulong Signature { get; set; }
        public List<ResolvedHudCandidate> Candidates { get; } = [];
        public int ExpectedNodeMatches { get; set; }
        public int LastMatchedSwapCount { get; set; }
        public bool HasPendingUnresolvedEntity { get; set; }
        public long LastLateNodeCheckTickMs { get; set; }

        public bool HasUnmatchedCandidates
            => Candidates.Count > 0 && LastMatchedSwapCount < ExpectedNodeMatches;

        public void ResetScanResults()
        {
            Candidates.Clear();
            ExpectedNodeMatches = 0;
            LastMatchedSwapCount = 0;
            HasPendingUnresolvedEntity = false;
            LastLateNodeCheckTickMs = 0;
        }

        public void ResetAll()
        {
            Signature = 0;
            ResetScanResults();
        }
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
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }

        ResetAllSignatures();
        _swapper.RestoreAll();
    }
}
