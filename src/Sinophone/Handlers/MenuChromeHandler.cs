using FFXIVClientStructs.FFXIV.Client.UI;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Translates static UI labels across a curated allowlist of safe menu and character windows
/// (<c>Character</c>, <c>CharacterStatus</c>, <c>CharacterClass</c>, <c>CharacterRepute</c>,
/// <c>ConfigSystem</c>, and <c>ConfigCharacter</c>) in compatible-native (<c>InGameText</c>) mode
/// without modifying <c>Addon</c>/<c>Lobby</c>/<c>TextCommand</c> EXD pages.
/// </summary>
/// <remarks>
/// <para>
/// Never hooks chat, party-finder, social-list, free-company, or selection addons, and skips
/// editable text/numeric input subtrees (<see cref="ComponentType.TextInput"/>,
/// <see cref="ComponentType.NumericInput"/>), player/FC/world names, numeric stat values (including
/// <c>CharacterPanelRefined</c> stat outputs), and ultra-short strings.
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
        MenuChromeTextPolicy.ConfigSystemAddon,
        MenuChromeTextPolicy.ConfigCharacterAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly Func<MenuExclusionContext> _getExclusions;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private ulong _characterSignature;
    private bool _disposed;

    internal MenuChromeHandler(
        IGameGui gameGui,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<NativeSurfaceLookup?> getLookup,
        Func<MenuExclusionContext> getExclusions,
        IPluginLog log)
    {
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getLookup = getLookup;
        _getExclusions = getExclusions;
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
            _characterSignature = 0;

            if (!MenuChromeTextPolicy.IsAnyMenuChromeInGameText(_configuration))
            {
                _swapper.RestoreAll();
                return;
            }

            foreach (var addonName in AddonNames)
            {
                var liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
                _swapper.ClearAddon(addonName, liveAddon);
                if (liveAddon is not null
                    && liveAddon->IsVisible
                    && MenuChromeTextPolicy.IsAddonEnabled(_configuration, addonName))
                {
                    TranslateAddon(addonName, liveAddon);
                }
            }
        });
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        _characterSignature = 0;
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
            if (string.Equals(addonName, MenuChromeTextPolicy.CharacterAddon, StringComparison.Ordinal))
                _characterSignature = 0;
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            _swapper.DropAddon(addonName);
            if (string.Equals(addonName, MenuChromeTextPolicy.CharacterAddon, StringComparison.Ordinal))
                _characterSignature = 0;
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
            if (string.Equals(addonName, MenuChromeTextPolicy.CharacterAddon, StringComparison.Ordinal))
                _characterSignature = 0;
            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        if (string.Equals(addonName, MenuChromeTextPolicy.CharacterAddon, StringComparison.Ordinal))
        {
            var sig = ComputeCharacterSignature((AddonCharacter*)liveAddon);
            if (sig != _characterSignature)
            {
                _characterSignature = sig;
                _swapper.MarkDirty(addonName);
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

        var translateMenus = MenuChromeTextPolicy.IsMenusInGameText(_configuration);
        var translateCollectibles = MenuChromeTextPolicy.IsCollectibleNamesInGameText(_configuration);
        var exclusions = _getExclusions();

        if (string.Equals(addonName, MenuChromeTextPolicy.CharacterAddon, StringComparison.Ordinal))
            _characterSignature = ComputeCharacterSignature((AddonCharacter*)addon);

        TranslateAddonCore(
            _swapper,
            addonName,
            addon,
            lookup,
            translateMenus,
            translateCollectibles,
            in exclusions);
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
        in MenuExclusionContext exclusions)
    {
        if (addon is null || !MenuChromeTextPolicy.IsAllowedAddon(addonName))
            return false;

        swapper.BindAddon(addonName, addon);

        var safeNodes = CollectSafeTextNodes(addon);
        swapper.PruneMissingNodes(addonName, safeNodes.LiveSet);

        var swappedAny = false;
        foreach (var address in safeNodes.Nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

            if (!MenuChromeTextPolicy.TryTranslateSeString(
                    addonName,
                    rawSpan,
                    lookup,
                    translateMenus,
                    translateCollectibles,
                    in exclusions,
                    out var displayKey,
                    out var translatedBytes,
                    out var isMultiLine))
            {
                continue;
            }

            var fitMode = MenuChromeTextPolicy.FitModeFor(isMultiLine);
            swapper.SwapUtf8(
                addonName,
                node,
                displayKey,
                translatedBytes,
                fitMode,
                maxWrapExtraHeight: 48);
            swappedAny = true;
        }

        swapper.MarkScanned(addonName, clearDirty: true);
        return swappedAny;
    }

    private static (List<nint> Nodes, HashSet<nint> LiveSet) CollectSafeTextNodes(AtkUnitBase* addon)
    {
        var nodes = new List<nint>();
        var liveSet = new HashSet<nint>();
        var visitedRes = new HashSet<nint>();

        if (addon->RootNode is not null)
            WalkSafeTree(addon->RootNode, 0, nodes, liveSet, visitedRes);

        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
                VisitSafeNode(addon->UldManager.NodeList[i], 0, nodes, liveSet, visitedRes);
        }

        return (nodes, liveSet);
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

        for (var current = node; current is not null; current = current->NextSiblingNode)
            VisitSafeNode(current, depth, nodes, liveSet, visitedRes);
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

            if (component is not null && component->UldManager.NodeList is not null)
            {
                for (var i = 0; i < component->UldManager.NodeListCount; i++)
                    VisitSafeNode(component->UldManager.NodeList[i], depth + 1, nodes, liveSet, visitedRes);
            }
        }

        if (node->ChildNode is not null)
            WalkSafeTree(node->ChildNode, depth + 1, nodes, liveSet, visitedRes);
    }

    private static bool IsEditableInputComponent(AtkComponentBase* component)
    {
        if (component is null || component->UldManager.Objects is null || component->UldManager.ObjectCount == 0)
            return false;

        var type = ((AtkUldComponentInfo*)component->UldManager.Objects)->ComponentType;
        return type is ComponentType.TextInput or ComponentType.NumericInput;
    }

    private static ulong ComputeCharacterSignature(AddonCharacter* addon)
    {
        var hash = FnvOffsetBasis;
        if (addon is null)
            return hash;

        hash ^= unchecked((uint)addon->TabIndex);
        hash *= FnvPrime;
        hash ^= unchecked((uint)addon->TabCount);
        hash *= FnvPrime;
        return hash;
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

        _characterSignature = 0;
        _swapper.RestoreAll();
    }
}
