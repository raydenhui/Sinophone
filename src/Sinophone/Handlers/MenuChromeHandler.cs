using Dalamud.Game.ClientState.Objects.SubKinds;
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
    string? HomeWorldName);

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
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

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
    private readonly List<nint> _walkNodesScratch = [];
    private readonly HashSet<nint> _walkLiveScratch = [];
    private readonly HashSet<nint> _walkVisitedScratch = [];
    private readonly ulong[] _fingerprints = new ulong[AddonNames.Length];
    private readonly long[] _lastFingerprintTickMs = new long[AddonNames.Length];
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
        _isLocalPlayerFemale = isLocalPlayerFemale ?? DefaultIsLocalPlayerFemale;
        _resolveInspectedEntity = resolveInspectedEntity ?? DefaultResolveInspectedEntity;
        _isConfigKeybindEditing = isConfigKeybindEditing ?? DefaultIsConfigKeybindEditing;
        _log = new PluginLog(log, configuration, LogCategory.Plugin);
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

        HookGuard.Run(_log, "Menu chrome native refresh", () =>
        {
            ResetAllTracking();

            if (!MenuChromeTextPolicy.IsAnyMenuChromeInGameText(_configuration))
            {
                _swapper.RestoreAll();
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

    /// <summary>
    /// Refreshes a single menu chrome addon without translating synchronously inside
    /// <c>UiBuilder.Draw</c> / <c>OnTick</c>: clears tracked swaps and marks enabled addons dirty
    /// so the next <c>PreDraw</c> translates without hitching.
    /// </summary>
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
        _swapper.RestoreAll();
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        // Value-tuple + static lambda keeps PreDraw allocation-free.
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

        if (ShouldSkipConfigKeybind(addonName, _isConfigKeybindEditing()))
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

        if (!_swapper.IsDirty(addonName))
        {
            var idx = IndexOfAddon(addonName);
            if (idx >= 0)
            {
                var now = Environment.TickCount64;
                if (now - _lastFingerprintTickMs[idx] >= 150)
                {
                    _lastFingerprintTickMs[idx] = now;
                    var fp = ComputeSafeVisibleTextFingerprint(
                        liveAddon,
                        _walkNodesScratch,
                        _walkLiveScratch,
                        _walkVisitedScratch);
                    if (fp != _fingerprints[idx])
                        _swapper.MarkDirty(addonName);
                }
            }
        }

        var changedByGame = _swapper.SyncForDraw(addonName, liveAddon);
        if (changedByGame
            || _swapper.IsDirty(addonName)
            || _swapper.ShouldRetryEmptyScan(addonName, 250))
        {
            _swapper.ClearAddon(addonName, liveAddon);
            TranslateAddon(addonName, liveAddon);
        }
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon)
    {
        var lookup = _getLookup();
        if (lookup is null || addon is null || !addon->IsVisible)
            return;

        if (ShouldSkipConfigKeybind(addonName, _isConfigKeybindEditing()))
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
                _swapper.MarkScanned(addonName, clearDirty: true);
                return;
            }

            _characterInspectSignature = ComputeCharacterInspectSignature(
                snapshot.CurrentEntityId,
                snapshot.SelectedItemSlot,
                snapshot.IsBuddyInspect);
            var inspectedEntity = _resolveInspectedEntity(snapshot.CurrentEntityId);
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
            _walkNodesScratch,
            _walkLiveScratch,
            _walkVisitedScratch,
            isFemale);

        var idx = IndexOfAddon(addonName);
        if (idx >= 0)
        {
            _fingerprints[idx] = ComputeSafeVisibleTextFingerprint(
                addon,
                _walkNodesScratch,
                _walkLiveScratch,
                _walkVisitedScratch);
            _lastFingerprintTickMs[idx] = Environment.TickCount64;
        }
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
        if (addon is null || !MenuChromeTextPolicy.IsAllowedAddon(addonName))
            return false;

        swapper.BindAddon(addonName, addon);

        var nodes = nodesScratch ?? [];
        var liveSet = liveSetScratch ?? [];
        var visitedRes = visitedResScratch ?? [];
        CollectSafeTextNodes(addon, nodes, liveSet, visitedRes);
        swapper.PruneMissingNodes(addonName, liveSet);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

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
            swapper.SwapUtf8(
                addonName,
                node,
                displayKey,
                translatedBytes,
                fitMode,
                maxWrapExtraHeight: 0);
            swappedAny = true;
        }

        swapper.MarkScanned(addonName, clearDirty: true);
        return swappedAny;
    }

    internal static ulong ComputeSafeVisibleTextFingerprint(
        AtkUnitBase* addon,
        List<nint>? nodesScratch = null,
        HashSet<nint>? liveSetScratch = null,
        HashSet<nint>? visitedResScratch = null)
    {
        if (addon is null)
            return FnvOffsetBasis;

        var nodes = nodesScratch ?? [];
        var liveSet = liveSetScratch ?? [];
        var visitedRes = visitedResScratch ?? [];
        CollectSafeTextNodes(addon, nodes, liveSet, visitedRes);
        return DrawNodeSwapper.ComputeVisibleTextFingerprint(nodes);
    }

    private static void CollectSafeTextNodes(
        AtkUnitBase* addon,
        List<nint> nodes,
        HashSet<nint> liveSet,
        HashSet<nint> visitedRes)
    {
        nodes.Clear();
        liveSet.Clear();
        visitedRes.Clear();

        if (addon->RootNode is not null)
            WalkSafeTree(addon->RootNode, 0, nodes, liveSet, visitedRes);

        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
                VisitSafeNode(addon->UldManager.NodeList[i], 0, nodes, liveSet, visitedRes);
        }
    }

    private static void WalkSafeTree(
        AtkResNode* node,
        int depth,
        List<nint> nodes,
        HashSet<nint> liveSet,
        HashSet<nint> visitedRes)
    {
        if (node is null || depth > 24)
            return;

        VisitSafeNode(node, depth, nodes, liveSet, visitedRes);

        var steps = 0;
        for (var current = node->PrevSiblingNode;
             current is not null && current != node && steps < 4096;
             current = current->PrevSiblingNode, steps++)
        {
            VisitSafeNode(current, depth, nodes, liveSet, visitedRes);
        }

        steps = 0;
        for (var current = node->NextSiblingNode;
             current is not null && current != node && steps < 4096;
             current = current->NextSiblingNode, steps++)
        {
            VisitSafeNode(current, depth, nodes, liveSet, visitedRes);
        }
    }

    private static void VisitSafeNode(
        AtkResNode* node,
        int depth,
        List<nint> nodes,
        HashSet<nint> liveSet,
        HashSet<nint> visitedRes)
    {
        if (node is null || depth > 24 || !visitedRes.Add((nint)node))
            return;

        if (node->Type == NodeType.Text)
        {
            var addr = (nint)node;
            if (liveSet.Add(addr))
                nodes.Add(addr);
        }

        if ((ushort)node->Type >= 1000)
        {
            var component = ((AtkComponentNode*)node)->Component;
            if (IsEditableInputComponent(component))
                return;

            if (component is not null)
            {
                if (component->UldManager.RootNode is not null)
                    WalkSafeTree(component->UldManager.RootNode, depth + 1, nodes, liveSet, visitedRes);

                if (component->UldManager.NodeList is not null)
                {
                    for (var i = 0; i < component->UldManager.NodeListCount; i++)
                        VisitSafeNode(component->UldManager.NodeList[i], depth + 1, nodes, liveSet, visitedRes);
                }

                CollectSafeComponentListRenderers(component, depth + 1, nodes, liveSet, visitedRes);
            }
        }

        if (node->ChildNode is not null)
            WalkSafeTree(node->ChildNode, depth + 1, nodes, liveSet, visitedRes);
    }

    private static void CollectSafeComponentListRenderers(
        AtkComponentBase* component,
        int depth,
        List<nint> nodes,
        HashSet<nint> liveSet,
        HashSet<nint> visitedRes)
    {
        if (depth > 24 || !DrawNodeSwapper.TryGetComponentType(component, out var componentType))
            return;

        AtkComponentList* list = componentType switch
        {
            ComponentType.List => (AtkComponentList*)component,
            ComponentType.TreeList => &((AtkComponentTreeList*)component)->AtkComponentList,
            ComponentType.DropDownList => ((AtkComponentDropDownList*)component)->List,
            _ => null,
        };

        if (list is null
            || list->ItemRendererList is null
            || list->ListLength <= 0
            || list->AllocatedItemRendererListLength <= 0)
        {
            return;
        }

        var count = Math.Min(Math.Min(list->ListLength, list->AllocatedItemRendererListLength), 256);
        for (var i = 0; i < count; i++)
        {
            var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
            if (renderer is null)
                continue;

            if (renderer->ButtonTextNode is not null)
                VisitSafeNode((AtkResNode*)renderer->ButtonTextNode, depth, nodes, liveSet, visitedRes);

            var uld = &renderer->AtkComponentButton.AtkComponentBase.UldManager;
            if (uld->RootNode is not null)
                WalkSafeTree(uld->RootNode, depth, nodes, liveSet, visitedRes);

            if (uld->NodeList is not null)
            {
                for (var j = 0; j < uld->NodeListCount; j++)
                    VisitSafeNode(uld->NodeList[j], depth, nodes, liveSet, visitedRes);
            }
        }
    }

    private static bool IsEditableInputComponent(AtkComponentBase* component)
    {
        if (component is null || component->UldManager.Objects is null || component->UldManager.ObjectCount == 0)
            return false;

        var type = ((AtkUldComponentInfo*)component->UldManager.Objects)->ComponentType;
        return type is ComponentType.TextInput or ComponentType.NumericInput;
    }

    private static bool DefaultIsLocalPlayerFemale()
        => Plugin.PlayerState is { IsLoaded: true, Sex: Sex.Female };

    private static InspectedEntityInfo? DefaultResolveInspectedEntity(uint entityId)
    {
        if (entityId == 0 || Plugin.ObjectTable is null)
            return null;

        var gameObject = Plugin.ObjectTable.SearchByEntityId(entityId);
        if (gameObject is null)
            return null;

        if (gameObject is IPlayerCharacter player)
        {
            return new InspectedEntityInfo(
                PlayerName: player.Name.TextValue,
                FreeCompanyTag: player.CompanyTag.TextValue,
                WorldName: player.CurrentWorld.ValueNullable?.Name.ExtractText(),
                HomeWorldName: player.HomeWorld.ValueNullable?.Name.ExtractText());
        }

        return new InspectedEntityInfo(
            PlayerName: gameObject.Name.TextValue,
            FreeCompanyTag: null,
            WorldName: null,
            HomeWorldName: null);
    }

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
        var hash = FnvOffsetBasis;
        hash ^= currentEntityId;
        hash *= FnvPrime;
        hash ^= unchecked((uint)selectedItemSlot);
        hash *= FnvPrime;
        hash ^= isBuddyInspect ? 1u : 0u;
        hash *= FnvPrime;
        return hash;
    }

    private static ulong ComputeCharacterSignature(AddonCharacter* addon, bool isFemale)
    {
        var hash = FnvOffsetBasis;
        if (addon is null)
            return hash;

        hash ^= unchecked((uint)addon->TabIndex);
        hash *= FnvPrime;
        hash ^= unchecked((uint)addon->TabCount);
        hash *= FnvPrime;
        hash ^= isFemale ? 1u : 0u;
        hash *= FnvPrime;
        return hash;
    }

    private static int IndexOfAddon(string addonName)
        => addonName switch
        {
            MenuChromeTextPolicy.CharacterAddon => 0,
            MenuChromeTextPolicy.CharacterStatusAddon => 1,
            MenuChromeTextPolicy.CharacterClassAddon => 2,
            MenuChromeTextPolicy.CharacterReputeAddon => 3,
            MenuChromeTextPolicy.CharacterInspectAddon => 4,
            MenuChromeTextPolicy.ConfigSystemAddon => 5,
            MenuChromeTextPolicy.ConfigCharacterAddon => 6,
            MenuChromeTextPolicy.ConfigKeybindAddon => 7,
            MenuChromeTextPolicy.SystemMenuAddon => 8,
            MenuChromeTextPolicy.MainCommandAddon => 9,
            MenuChromeTextPolicy.MainMenuSmallAddon => 10,
            MenuChromeTextPolicy.HudLayoutScreenAddon => 11,
            MenuChromeTextPolicy.HudLayoutWindowAddon => 12,
            MenuChromeTextPolicy.CurrencyAddon => 13,
            _ => -1,
        };

    private void ResetAddonTracking(string addonName)
    {
        if (string.Equals(addonName, MenuChromeTextPolicy.CharacterAddon, StringComparison.Ordinal))
            _characterSignature = 0;
        else if (string.Equals(addonName, MenuChromeTextPolicy.CharacterInspectAddon, StringComparison.Ordinal))
            _characterInspectSignature = 0;

        var idx = IndexOfAddon(addonName);
        if (idx >= 0)
        {
            _fingerprints[idx] = 0;
            _lastFingerprintTickMs[idx] = 0;
        }
    }

    private void ResetAllTracking()
    {
        _characterSignature = 0;
        _characterInspectSignature = 0;
        Array.Clear(_fingerprints);
        Array.Clear(_lastFingerprintTickMs);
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

        ResetAllTracking();
        _swapper.RestoreAll();
    }
}
