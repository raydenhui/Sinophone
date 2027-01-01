using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Player;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Inspected target identity resolved from the object table so <c>CharacterInspect</c> never
/// translates another player's name, FC tag, or world names.
/// </summary>
internal readonly record struct InspectedEntityInfo(
    string? PlayerName,
    string? FreeCompanyTag,
    string? WorldName,
    string? HomeWorldName,
    bool? IsFemale = null);

/// <summary>
/// Live snapshot of <see cref="AgentInspect"/> used to guard <c>CharacterInspect</c> against
/// translating chocobo companion names or player-authored FC/search comment text.
/// </summary>
internal readonly record struct CharacterInspectSnapshot(
    uint CurrentEntityId,
    int SelectedItemSlot,
    bool IsBuddyInspect,
    string? FreeCompanyName,
    string? SearchComment);

/// <summary>
/// Translates static UI labels across a curated allowlist of safe menu, character, HUD, and
/// currency windows in compatible-native (<c>InGameText</c>) mode without modifying
/// <c>Addon</c>/<c>Lobby</c>/<c>TextCommand</c> EXD pages.
/// </summary>
/// <remarks>
/// <para>
/// Never hooks chat, party-finder, social-list, free-company, or selection addons, and skips
/// editable text/numeric input subtrees (<see cref="ComponentType.TextInput"/>,
/// <see cref="ComponentType.NumericInput"/>), player/FC/world/search-comment text, active keybind
/// editing, companion inspect, numeric stat values (including <c>CharacterPanelRefined</c> stat
/// outputs), and ultra-short strings.
/// </para>
/// <para>
/// Uses persistent <c>PreDraw</c> via hardened <see cref="DrawNodeSwapper"/> (zero per-frame
/// allocations and clean restore on hide, close, disable, or dispose).
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class MenuChromeHandler : IDisposable
{
    private static readonly string[] AddonNames =
    [
        MenuChromeTextPolicy.CharacterAddon,
        MenuChromeTextPolicy.CharacterStatusAddon,
        MenuChromeTextPolicy.CharacterClassAddon,
        MenuChromeTextPolicy.CharacterReputeAddon,
        MenuChromeTextPolicy.CharacterInspectAddon,
        MenuChromeTextPolicy.ConfigSystemAddon,
        MenuChromeTextPolicy.ConfigCharacterAddon,
        MenuChromeTextPolicy.ConfigKeybindAddon,
        MenuChromeTextPolicy.SystemMenuAddon,
        MenuChromeTextPolicy.MainCommandAddon,
        MenuChromeTextPolicy.MainMenuSmallAddon,
        MenuChromeTextPolicy.HudLayoutScreenAddon,
        MenuChromeTextPolicy.HudLayoutWindowAddon,
        MenuChromeTextPolicy.CurrencyAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly Func<MenuExclusionContext> _getExclusions;
    private readonly Func<bool> _isLocalPlayerFemale;
    private readonly Func<uint, InspectedEntityInfo?> _resolveInspectedEntity;
    private readonly Func<bool> _isConfigKeybindEditing;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private ulong _characterSignature;
    private ulong _characterInspectSignature;
    private bool _disposed;

    internal MenuChromeHandler(
        IGameGui gameGui,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<NativeSurfaceLookup?> getLookup,
        Func<MenuExclusionContext> getExclusions,
        IPlayerState? playerState,
        IObjectTable? objectTable,
        IPluginLog log,
        Func<bool>? isLocalPlayerFemale = null,
        Func<uint, InspectedEntityInfo?>? resolveInspectedEntity = null,
        Func<bool>? isConfigKeybindEditing = null)
    {
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getLookup = getLookup;
        _getExclusions = getExclusions;
        _isLocalPlayerFemale = isLocalPlayerFemale
            ?? (() => playerState is { IsLoaded: true, Sex: Sex.Female });
        _resolveInspectedEntity = resolveInspectedEntity
            ?? (entityId => ResolveInspectedEntity(objectTable, entityId));
        _isConfigKeybindEditing = isConfigKeybindEditing ?? DefaultIsConfigKeybindEditing;
        _log = new PluginLog(log, configuration, LogCategory.NativeText);
        _onAddonEvent = OnAddonEvent;

        AddonLifecycleRegistration.RegisterStandard(_addonLifecycle, AddonNames, _onAddonEvent);
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Menu chrome native refresh", () =>
        {
            ResetAllTracking();

            if (!MenuChromeTextPolicy.IsAnyMenuChromeInGameText(_configuration))
            {
                _swapper.RestoreAllLive(_gameGui, AddonNames);
                return;
            }

            foreach (var addonName in AddonNames)
            {
                var liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
                RefreshAddonCore(
                    _swapper,
                    addonName,
                    liveAddon,
                    MenuChromeTextPolicy.IsAddonEnabled(_configuration, addonName));
            }
        });
    }

    internal static bool RefreshAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* liveAddon,
        bool enabled)
    {
        swapper.ClearAddon(addonName, liveAddon);
        if (enabled)
            swapper.MarkDirty(addonName);

        return false;
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        ResetAllTracking();
        _swapper.RestoreAllLive(_gameGui, AddonNames);
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        HookGuard.Run(
            _log,
            "Menu chrome native",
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

        if (!MenuChromeTextPolicy.IsAddonEnabled(_configuration, addonName))
        {
            if (_swapper.HasEntries(addonName))
                _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonTracking(addonName);
            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        if (ShouldSkipConfigKeybind(addonName, _isConfigKeybindEditing))
            return;

        if (string.Equals(addonName, MenuChromeTextPolicy.CharacterInspectAddon, StringComparison.Ordinal))
        {
            var agent = AgentInspect.Instance();
            var isBuddyInspect = agent is not null && agent->IsBuddyInspect;
            if (isBuddyInspect)
            {
                if (_swapper.HasEntries(addonName))
                    _swapper.ClearAddon(addonName, liveAddon);
                ResetAddonTracking(addonName);
                return;
            }

            var entityId = agent is not null ? agent->CurrentEntityId : 0u;
            var selectedSlot = agent is not null ? agent->SelectedItemSlot : -1;
            var inspectSig = ComputeCharacterInspectSignature(entityId, selectedSlot, isBuddyInspect: false);
            if (inspectSig != _characterInspectSignature)
            {
                _characterInspectSignature = inspectSig;
                _swapper.MarkDirty(addonName);
            }
        }
        else if (string.Equals(addonName, MenuChromeTextPolicy.CharacterAddon, StringComparison.Ordinal))
        {
            var sig = ComputeCharacterSignature((AddonCharacter*)liveAddon, _isLocalPlayerFemale());
            if (sig != _characterSignature)
            {
                _characterSignature = sig;
                _swapper.MarkDirty(addonName);
            }
        }

        _swapper.CheckPeriodicFingerprint(
            addonName,
            liveAddon,
            includeListRenderers: false,
            skipEditableInputs: true,
            includeNestedListRenderers: true);

        if (_swapper.NeedsRescan(addonName, liveAddon, retryEmptyMs: 250))
        {
            _swapper.ClearSwapsForRescan(addonName, liveAddon);
            TranslateAddon(addonName, liveAddon);
        }
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon)
    {
        var lookup = _getLookup();
        if (lookup is null || addon is null || !addon->IsVisible)
            return;

        if (ShouldSkipConfigKeybind(addonName, _isConfigKeybindEditing))
            return;

        var translateMenus = MenuChromeTextPolicy.IsMenusInGameText(_configuration);
        var translateCollectibles = MenuChromeTextPolicy.IsCollectibleNamesInGameText(_configuration);
        var exclusions = _getExclusions();
        var isFemale = _isLocalPlayerFemale();

        if (string.Equals(addonName, MenuChromeTextPolicy.CharacterInspectAddon, StringComparison.Ordinal))
        {
            var snapshot = ReadCharacterInspectSnapshot();
            if (ShouldSkipCharacterInspect(snapshot))
            {
                _swapper.MarkScanned(addonName, clearDirty: true, settledEmpty: true);
                return;
            }

            _characterInspectSignature = ComputeCharacterInspectSignature(
                snapshot.CurrentEntityId,
                snapshot.SelectedItemSlot,
                snapshot.IsBuddyInspect);
            var inspectedEntity = _resolveInspectedEntity(snapshot.CurrentEntityId);
            isFemale = ResolveCharacterInspectIsFemale(inspectedEntity, isFemale);
            exclusions = BuildCharacterInspectExclusions(exclusions, snapshot, inspectedEntity);
        }
        else if (string.Equals(addonName, MenuChromeTextPolicy.CharacterAddon, StringComparison.Ordinal))
        {
            _characterSignature = ComputeCharacterSignature((AddonCharacter*)addon, isFemale);
        }

        TranslateAddonCore(
            _swapper,
            addonName,
            addon,
            lookup,
            translateMenus,
            translateCollectibles,
            in exclusions,
            isFemale: isFemale);

        _swapper.RecordVisibleTextFingerprint(
            addonName,
            addon,
            includeListRenderers: false,
            skipEditableInputs: true,
            includeNestedListRenderers: true);
    }

    /// <summary>
    /// Core safe node collection (skipping editable input components), pruning, and translation
    /// routine shared by live hooks and allocated unmanaged ATK-node tests.
    /// </summary>
    internal static bool TranslateAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        NativeSurfaceLookup lookup,
        bool translateMenus,
        bool translateCollectibles,
        in MenuExclusionContext exclusions,
        List<nint>? nodesScratch = null,
        HashSet<nint>? liveSetScratch = null,
        HashSet<nint>? visitedResScratch = null,
        bool isFemale = false)
    {
        _ = nodesScratch;
        _ = liveSetScratch;
        _ = visitedResScratch;
        if (addon is null || !MenuChromeTextPolicy.IsAllowedAddon(addonName))
            return false;

        swapper.BindAddon(addonName, addon);
        var nodes = swapper.CollectTextNodes(addon, skipEditableInputs: true, includeNestedListRenderers: true);
        swapper.PruneToCollectedNodes(addonName);

        var swappedAny = false;
        var sawVisibleText = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!AtkNodeHelpers.IsNodeVisible(node))
                continue;

            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

            sawVisibleText = true;
            var nodeHasMultiLine = (node->TextFlags & TextFlags.MultiLine) != 0;
            var isAutoAdjustSingleLine = !nodeHasMultiLine
                                         && (node->TextFlags & TextFlags.AutoAdjustNodeSize) != 0;
            Func<string, string>? fitPlainText = null;
            if (!nodeHasMultiLine && !isAutoAdjustSingleLine)
            {
                var maxWidth = swapper.GetColumnMaxWidth(addonName, node);
                if (maxWidth >= 80)
                {
                    fitPlainText = text => TextFitter.TruncateToFit(
                        text,
                        maxWidth,
                        candidate => swapper.MeasureText(node, candidate).Width);
                }
            }

            if (!MenuChromeTextPolicy.TryTranslateSeString(
                    addonName,
                    rawSpan,
                    lookup,
                    translateMenus,
                    translateCollectibles,
                    in exclusions,
                    out var displayKey,
                    out var translatedBytes,
                    out var isMultiLine,
                    nodeIsMultiLine: nodeHasMultiLine,
                    fitPlainText: fitPlainText,
                    isFemale: isFemale))
            {
                continue;
            }

            var fitMode = MenuChromeTextPolicy.FitModeFor(isMultiLine, isAutoAdjustSingleLine);
            swappedAny |= swapper.SwapUtf8(
                addonName,
                node,
                displayKey,
                translatedBytes,
                fitMode,
                maxWrapExtraHeight: 0);
        }

        swapper.MarkScanned(addonName, clearDirty: true, settledEmpty: sawVisibleText);
        return swappedAny;
    }

    internal static ulong ComputeSafeVisibleTextFingerprint(
        AtkUnitBase* addon,
        List<nint>? nodesScratch = null,
        HashSet<nint>? liveSetScratch = null,
        HashSet<nint>? visitedResScratch = null)
    {
        _ = nodesScratch;
        _ = liveSetScratch;
        _ = visitedResScratch;
        if (addon is null)
            return AtkHash.OffsetBasis;

        var swapper = new DrawNodeSwapper();
        return swapper.ComputeVisibleTextFingerprint(
            addon,
            includeListRenderers: false,
            skipEditableInputs: true,
            includeNestedListRenderers: true);
    }

    private static InspectedEntityInfo? ResolveInspectedEntity(IObjectTable? objectTable, uint entityId)
    {
        if (entityId == 0 || objectTable is null)
            return null;

        var gameObject = objectTable.SearchByEntityId(entityId);
        if (gameObject is null)
            return null;

        bool? isFemale = null;
        if (gameObject is ICharacter character)
        {
            var customize = character.Customize;
            if (customize.Length > (int)CustomizeIndex.Gender)
                isFemale = customize[(int)CustomizeIndex.Gender] == 1;
        }

        if (gameObject is IPlayerCharacter player)
        {
            return new InspectedEntityInfo(
                PlayerName: SeStringNodeText.ReadCleanSeString(player.Name),
                FreeCompanyTag: SeStringNodeText.ReadCleanSeString(player.CompanyTag),
                WorldName: player.CurrentWorld.ValueNullable?.Name.ExtractText(),
                HomeWorldName: player.HomeWorld.ValueNullable?.Name.ExtractText(),
                IsFemale: isFemale);
        }

        return new InspectedEntityInfo(
            PlayerName: SeStringNodeText.ReadCleanSeString(gameObject.Name),
            FreeCompanyTag: null,
            WorldName: null,
            HomeWorldName: null,
            IsFemale: isFemale);
    }

    internal static bool ResolveCharacterInspectIsFemale(InspectedEntityInfo? inspectedEntity, bool localPlayerIsFemale)
        => inspectedEntity?.IsFemale ?? localPlayerIsFemale;

    private static bool DefaultIsConfigKeybindEditing()
    {
        var agent = AgentConfigkey.Instance();
        return agent is not null && agent->IsUserEditing;
    }

    private static CharacterInspectSnapshot ReadCharacterInspectSnapshot()
    {
        var agent = AgentInspect.Instance();
        if (agent is null)
            return new CharacterInspectSnapshot(0u, -1, false, null, null);

        var fcName = SeStringNodeText.ReadUtf8PlainText(ref agent->FreeCompany.GuildName);
        var searchComment = SeStringNodeText.ReadUtf8PlainText(ref agent->SearchComment);
        return new CharacterInspectSnapshot(
            agent->CurrentEntityId,
            agent->SelectedItemSlot,
            agent->IsBuddyInspect,
            fcName,
            searchComment);
    }

    internal static bool ShouldSkipCharacterInspect(in CharacterInspectSnapshot snapshot)
        => snapshot.IsBuddyInspect;

    internal static bool ShouldSkipConfigKeybind(string addonName, bool isUserEditing)
        => isUserEditing
           && string.Equals(addonName, MenuChromeTextPolicy.ConfigKeybindAddon, StringComparison.Ordinal);

    internal static bool ShouldSkipConfigKeybind(string addonName, Func<bool> isUserEditing)
        => string.Equals(addonName, MenuChromeTextPolicy.ConfigKeybindAddon, StringComparison.Ordinal)
           && isUserEditing();

    internal static MenuExclusionContext BuildCharacterInspectExclusions(
        in MenuExclusionContext baseExclusions,
        in CharacterInspectSnapshot snapshot,
        InspectedEntityInfo? entityInfo)
        => baseExclusions.WithInspectedTarget(
            playerName: entityInfo?.PlayerName,
            freeCompanyName: snapshot.FreeCompanyName,
            freeCompanyTag: entityInfo?.FreeCompanyTag,
            worldName: entityInfo?.WorldName,
            homeWorldName: entityInfo?.HomeWorldName,
            searchComment: snapshot.SearchComment);

    internal static ulong ComputeCharacterInspectSignature(uint currentEntityId, int selectedItemSlot, bool isBuddyInspect)
    {
        var hash = AtkHash.OffsetBasis;
        hash = AtkHash.MixUInt(hash, currentEntityId);
        hash = AtkHash.MixUInt(hash, unchecked((uint)selectedItemSlot));
        hash = AtkHash.MixUInt(hash, isBuddyInspect ? 1u : 0u);
        return hash;
    }

    private static ulong ComputeCharacterSignature(AddonCharacter* addon, bool isFemale)
    {
        var hash = AtkHash.OffsetBasis;
        if (addon is null)
            return hash;

        hash = AtkHash.MixUInt(hash, unchecked((uint)addon->TabIndex));
        hash = AtkHash.MixUInt(hash, unchecked((uint)addon->TabCount));
        hash = AtkHash.MixUInt(hash, isFemale ? 1u : 0u);
        return hash;
    }

    private void ResetAddonTracking(string addonName)
    {
        if (string.Equals(addonName, MenuChromeTextPolicy.CharacterAddon, StringComparison.Ordinal))
            _characterSignature = 0;
        else if (string.Equals(addonName, MenuChromeTextPolicy.CharacterInspectAddon, StringComparison.Ordinal))
            _characterInspectSignature = 0;

        _swapper.ResetFingerprint(addonName);
    }

    private void ResetAllTracking()
    {
        _characterSignature = 0;
        _characterInspectSignature = 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        AddonLifecycleRegistration.UnregisterStandard(_addonLifecycle, AddonNames, _onAddonEvent);

        ResetAllTracking();
        _swapper.RestoreAllLive(_gameGui, AddonNames);
    }
}
