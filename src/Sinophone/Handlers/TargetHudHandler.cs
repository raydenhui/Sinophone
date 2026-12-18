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
/// <see cref="ICharacter.NameId"/>, <c>ENpcResident</c> and <c>EObjName</c> via
/// <see cref="IGameObject.BaseId"/>) and swaps only the HUD <c>AtkTextNode</c> text on persistent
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
    private readonly List<ResolvedHudCandidate> _candidateScratch = [];
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private ulong _targetInfoSignature;
    private ulong _mainTargetSignature;
    private ulong _targetOfTargetSignature;
    private ulong _focusTargetSignature;
    private ulong _enemyListSignature;
    private ulong _targetInfoFingerprint;
    private ulong _mainTargetFingerprint;
    private ulong _targetOfTargetFingerprint;
    private ulong _focusTargetFingerprint;
    private ulong _enemyListFingerprint;
    private long _targetInfoFingerprintTickMs;
    private long _mainTargetFingerprintTickMs;
    private long _targetOfTargetFingerprintTickMs;
    private long _focusTargetFingerprintTickMs;
    private long _enemyListFingerprintTickMs;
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
                _swapper.ClearAddon(addonName, liveAddon);
                if (liveAddon is not null && liveAddon->IsVisible)
                    TranslateAddon(addonName, liveAddon);
            }
        });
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

        var signature = ComputeAddonSignature(addonName, out var hasEligibleCandidate);
        if (signature != GetAddonSignature(addonName))
        {
            SetAddonSignature(addonName, signature);
            _swapper.MarkDirty(addonName);
        }
        else if (!_swapper.IsDirty(addonName))
        {
            var now = Environment.TickCount64;
            if (now - GetLastFingerprintTickMs(addonName) >= FingerprintIntervalMs)
            {
                SetLastFingerprintTickMs(addonName, now);
                var fp = _swapper.ComputeVisibleTextFingerprint(liveAddon, includeListRenderers: false);
                if (fp != GetAddonFingerprint(addonName))
                    _swapper.MarkDirty(addonName);
            }
        }

        var changedByGame = _swapper.SyncForDraw(addonName, liveAddon);
        if (changedByGame
            || _swapper.IsDirty(addonName)
            || (hasEligibleCandidate && _swapper.ShouldRetryEmptyScan(addonName, 100)))
        {
            _swapper.ClearAddon(addonName, liveAddon);
            TranslateAddon(addonName, liveAddon);
        }
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon)
    {
        if (addon is null || !addon->IsVisible)
            return;

        var store = _getStore();
        var lookup = _getLookup?.Invoke();
        if (store is null && lookup is null)
            return;

        _candidateScratch.Clear();
        CollectCandidatesForAddon(addonName, store, lookup, _candidateScratch);

        var signature = ComputeAddonSignature(addonName, out _);
        SetAddonSignature(addonName, signature);

        TranslateHudAddonCore(
            _swapper,
            addonName,
            addon,
            CollectionsMarshal.AsSpan(_candidateScratch));

        // Always clear Dirty after a scan so steady frames and player/non-matching targets do
        // zero rescans; late-populated ToT or EnemyList rows still trigger via the 150ms visible
        // text fingerprint or ShouldRetryEmptyScan(addonName, 100).
        _swapper.MarkScanned(addonName, clearDirty: true);
        SetAddonFingerprint(addonName, _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: false));
        SetLastFingerprintTickMs(addonName, Environment.TickCount64);
    }

    internal static bool TranslateHudAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        ReadOnlySpan<ResolvedHudCandidate> candidates)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(addonName, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.PruneToCollectedNodes(addonName);

        if (candidates.IsEmpty)
            return false;

        var allowAutoGrow = !string.Equals(addonName, TargetHudTextPolicy.EnemyListAddon, StringComparison.Ordinal)
                            && !string.Equals(addonName, TargetHudTextPolicy.TargetInfoTargetOfTargetAddon, StringComparison.Ordinal);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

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
                swappedAny = true;
        }

        return swappedAny;
    }

    private void CollectCandidatesForAddon(
        string addonName,
        TranslationStore? store,
        NativeSurfaceLookup? lookup,
        List<ResolvedHudCandidate> destination)
    {
        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoAddon, StringComparison.Ordinal))
        {
            var mainTarget = _targetManager.Target;
            TryAddCandidate(mainTarget, store, lookup, destination);

            var targetOfTarget = ResolveTargetOfTarget(mainTarget);
            if (targetOfTarget is not null && (mainTarget is null || targetOfTarget.EntityId != mainTarget.EntityId))
                TryAddCandidate(targetOfTarget, store, lookup, destination);

            return;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoMainTargetAddon, StringComparison.Ordinal))
        {
            TryAddCandidate(_targetManager.Target, store, lookup, destination);
            return;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoTargetOfTargetAddon, StringComparison.Ordinal))
        {
            TryAddCandidate(ResolveTargetOfTarget(_targetManager.Target), store, lookup, destination);
            return;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.FocusTargetInfoAddon, StringComparison.Ordinal))
        {
            TryAddCandidate(_targetManager.FocusTarget, store, lookup, destination);
            return;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.EnemyListAddon, StringComparison.Ordinal))
        {
            CollectEnemyListCandidates(store, lookup, destination);
        }
    }

    private void CollectEnemyListCandidates(
        TranslationStore? store,
        NativeSurfaceLookup? lookup,
        List<ResolvedHudCandidate> destination)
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
            TryAddCandidate(gameObject, store, lookup, destination);
        }
    }

    private void TryAddCandidate(
        IGameObject? gameObject,
        TranslationStore? store,
        NativeSurfaceLookup? lookup,
        List<ResolvedHudCandidate> destination)
    {
        if (gameObject is null || !TargetHudTextPolicy.IsEntityEnabled(_configuration, gameObject.ObjectKind))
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

        for (var i = 0; i < destination.Count; i++)
        {
            if (string.Equals(destination[i].EnglishName, candidate.EnglishName, StringComparison.OrdinalIgnoreCase))
                return;
        }

        destination.Add(candidate);
        _log.Debug("Target HUD candidate: {English} -> {Chinese}.", candidate.EnglishName, candidate.ChineseName);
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

    private ulong ComputeAddonSignature(string addonName, out bool hasEligibleCandidate)
    {
        hasEligibleCandidate = false;
        var hash = FnvOffsetBasis;

        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoAddon, StringComparison.Ordinal))
        {
            var mainTarget = _targetManager.Target;
            hash = HashGameObjectIdentity(hash, mainTarget);
            if (mainTarget is not null && TargetHudTextPolicy.IsEntityEnabled(_configuration, mainTarget.ObjectKind))
                hasEligibleCandidate = true;

            var tot = ResolveTargetOfTarget(mainTarget);
            hash = HashGameObjectIdentity(hash, tot);
            if (tot is not null && TargetHudTextPolicy.IsEntityEnabled(_configuration, tot.ObjectKind))
                hasEligibleCandidate = true;

            return hash;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoMainTargetAddon, StringComparison.Ordinal))
        {
            var mainTarget = _targetManager.Target;
            hash = HashGameObjectIdentity(hash, mainTarget);
            hasEligibleCandidate = mainTarget is not null
                                   && TargetHudTextPolicy.IsEntityEnabled(_configuration, mainTarget.ObjectKind);
            return hash;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoTargetOfTargetAddon, StringComparison.Ordinal))
        {
            var tot = ResolveTargetOfTarget(_targetManager.Target);
            hash = HashGameObjectIdentity(hash, tot);
            hasEligibleCandidate = tot is not null
                                   && TargetHudTextPolicy.IsEntityEnabled(_configuration, tot.ObjectKind);
            return hash;
        }

        if (string.Equals(addonName, TargetHudTextPolicy.FocusTargetInfoAddon, StringComparison.Ordinal))
        {
            var focus = _targetManager.FocusTarget;
            hash = HashGameObjectIdentity(hash, focus);
            hasEligibleCandidate = focus is not null
                                   && TargetHudTextPolicy.IsEntityEnabled(_configuration, focus.ObjectKind);
            return hash;
        }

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
                if (gameObject is null || TargetHudTextPolicy.IsEntityEnabled(_configuration, gameObject.ObjectKind))
                    hasEligibleCandidate = true;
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
            hash = MixUInt(hash, bnpc.NameId);

        return hash;
    }

    private static ulong MixUInt(ulong hash, uint value)
    {
        hash ^= value;
        hash *= FnvPrime;
        return hash;
    }

    private ulong GetAddonSignature(string addonName)
        => addonName switch
        {
            TargetHudTextPolicy.TargetInfoAddon => _targetInfoSignature,
            TargetHudTextPolicy.TargetInfoMainTargetAddon => _mainTargetSignature,
            TargetHudTextPolicy.TargetInfoTargetOfTargetAddon => _targetOfTargetSignature,
            TargetHudTextPolicy.FocusTargetInfoAddon => _focusTargetSignature,
            TargetHudTextPolicy.EnemyListAddon => _enemyListSignature,
            _ => 0UL,
        };

    private void SetAddonSignature(string addonName, ulong value)
    {
        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoAddon, StringComparison.Ordinal))
            _targetInfoSignature = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoMainTargetAddon, StringComparison.Ordinal))
            _mainTargetSignature = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoTargetOfTargetAddon, StringComparison.Ordinal))
            _targetOfTargetSignature = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.FocusTargetInfoAddon, StringComparison.Ordinal))
            _focusTargetSignature = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.EnemyListAddon, StringComparison.Ordinal))
            _enemyListSignature = value;
    }

    private ulong GetAddonFingerprint(string addonName)
        => addonName switch
        {
            TargetHudTextPolicy.TargetInfoAddon => _targetInfoFingerprint,
            TargetHudTextPolicy.TargetInfoMainTargetAddon => _mainTargetFingerprint,
            TargetHudTextPolicy.TargetInfoTargetOfTargetAddon => _targetOfTargetFingerprint,
            TargetHudTextPolicy.FocusTargetInfoAddon => _focusTargetFingerprint,
            TargetHudTextPolicy.EnemyListAddon => _enemyListFingerprint,
            _ => 0UL,
        };

    private void SetAddonFingerprint(string addonName, ulong value)
    {
        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoAddon, StringComparison.Ordinal))
            _targetInfoFingerprint = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoMainTargetAddon, StringComparison.Ordinal))
            _mainTargetFingerprint = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoTargetOfTargetAddon, StringComparison.Ordinal))
            _targetOfTargetFingerprint = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.FocusTargetInfoAddon, StringComparison.Ordinal))
            _focusTargetFingerprint = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.EnemyListAddon, StringComparison.Ordinal))
            _enemyListFingerprint = value;
    }

    private long GetLastFingerprintTickMs(string addonName)
        => addonName switch
        {
            TargetHudTextPolicy.TargetInfoAddon => _targetInfoFingerprintTickMs,
            TargetHudTextPolicy.TargetInfoMainTargetAddon => _mainTargetFingerprintTickMs,
            TargetHudTextPolicy.TargetInfoTargetOfTargetAddon => _targetOfTargetFingerprintTickMs,
            TargetHudTextPolicy.FocusTargetInfoAddon => _focusTargetFingerprintTickMs,
            TargetHudTextPolicy.EnemyListAddon => _enemyListFingerprintTickMs,
            _ => 0L,
        };

    private void SetLastFingerprintTickMs(string addonName, long value)
    {
        if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoAddon, StringComparison.Ordinal))
            _targetInfoFingerprintTickMs = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoMainTargetAddon, StringComparison.Ordinal))
            _mainTargetFingerprintTickMs = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.TargetInfoTargetOfTargetAddon, StringComparison.Ordinal))
            _targetOfTargetFingerprintTickMs = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.FocusTargetInfoAddon, StringComparison.Ordinal))
            _focusTargetFingerprintTickMs = value;
        else if (string.Equals(addonName, TargetHudTextPolicy.EnemyListAddon, StringComparison.Ordinal))
            _enemyListFingerprintTickMs = value;
    }

    private void ResetAddonSignature(string addonName)
    {
        SetAddonSignature(addonName, 0UL);
        SetAddonFingerprint(addonName, 0UL);
        SetLastFingerprintTickMs(addonName, 0L);
    }

    private void ResetAllSignatures()
    {
        _targetInfoSignature = 0;
        _mainTargetSignature = 0;
        _targetOfTargetSignature = 0;
        _focusTargetSignature = 0;
        _enemyListSignature = 0;
        _targetInfoFingerprint = 0;
        _mainTargetFingerprint = 0;
        _targetOfTargetFingerprint = 0;
        _focusTargetFingerprint = 0;
        _enemyListFingerprint = 0;
        _targetInfoFingerprintTickMs = 0;
        _mainTargetFingerprintTickMs = 0;
        _targetOfTargetFingerprintTickMs = 0;
        _focusTargetFingerprintTickMs = 0;
        _enemyListFingerprintTickMs = 0;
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
