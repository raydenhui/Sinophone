using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Translates zone, area, sub-area, aetheryte, housing aethernet, weather, fishing-spot,
/// gathering-point, and town names across <c>AreaMap</c>, <c>_NaviMap</c>, <c>_LocationTitle*</c>,
/// <c>_DTR</c>, <c>Teleport</c>, <c>TelepotTown</c>, and map-marker <c>Tooltip</c> in compatible
/// native (<c>InGameText</c>) mode.
/// </summary>
/// <remarks>
/// <c>TelepotTown</c> and <c>Teleport</c> enforce mandatory <c>PostDraw</c> English restoration so
/// plugins such as Lifestream and GatherBuddyReborn always read English <c>NodeText</c> between
/// frames. Map-marker <c>Tooltip</c> translation runs only while a map or teleport addon is visible
/// and yields to <see cref="ActionStatusHandler"/> whenever the tooltip represents a status effect.
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class PlaceNameHandler : IDisposable
{
    private static readonly string[] AddonNames =
    [
        MapTextPolicy.AreaMapAddon,
        MapTextPolicy.NaviMapAddon,
        MapTextPolicy.LocationTitleAddon,
        MapTextPolicy.LocationTitleShortAddon,
        MapTextPolicy.DtrAddon,
        MapTextPolicy.TeleportAddon,
        MapTextPolicy.TelepotTownAddon,
        MapTextPolicy.TooltipAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly Dictionary<string, string> _telepotTownOverrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<nint> _areaDropdownNodes = [];
    private readonly HashSet<nint> _telepotTownListNodes = [];
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private ulong _areaHeaderSignature;
    private ulong _telepotTownAgentSignature;
    private ulong _teleportSignature;
    private ulong _telepotTownSignature;
    private bool _tooltipWeatherOnly;
    private bool _disposed;

    public PlaceNameHandler(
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
            MapTextPolicy.RequiresPostDrawRestore);
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Place names native refresh", () =>
        {
            _areaHeaderSignature = 0;
            _telepotTownAgentSignature = 0;
            _teleportSignature = 0;
            _telepotTownSignature = 0;
            _tooltipWeatherOnly = false;

            if (!MapTextPolicy.IsMapInGameText(_configuration))
            {
                _swapper.RestoreAllLive(_gameGui, AddonNames);
                return;
            }

            foreach (var addonName in AddonNames)
            {
                var liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
                RefreshAddonCore(_swapper, addonName, liveAddon);
            }
        });
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "PlaceName native restore", () =>
        {
            _areaHeaderSignature = 0;
            _telepotTownAgentSignature = 0;
            _teleportSignature = 0;
            _telepotTownSignature = 0;
            _tooltipWeatherOnly = false;
            _swapper.RestoreAllLive(_gameGui, AddonNames);
        });
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        HookGuard.Run(
            _log,
            "Place names native",
            (Self: this, EventType: eventType, Args: args),
            static state => state.Self.HandleAddonEvent(state.EventType, state.Args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;
        var liveAddon = args.GetAddonPointer<AtkUnitBase>();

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

        if (!MapTextPolicy.IsMapInGameText(_configuration))
        {
            if (_swapper.HasEntries(addonName))
                _swapper.ClearAddon(addonName, liveAddon);
            ResetAddonTracking(addonName);
            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        var isTooltip = string.Equals(addonName, MapTextPolicy.TooltipAddon, StringComparison.Ordinal);
        var weatherOnlyTooltip = false;
        if (isTooltip)
        {
            if (!MapTextPolicy.ShouldTranslateTooltip(
                    IsAnyMapAddonVisible(),
                    IsAddonVisible(MapTextPolicy.NaviMapAddon),
                    out weatherOnlyTooltip))
            {
                if (_swapper.HasEntries(addonName))
                    _swapper.ClearAddon(addonName, liveAddon);
                _tooltipWeatherOnly = false;
                return;
            }

            if (weatherOnlyTooltip != _tooltipWeatherOnly)
            {
                _tooltipWeatherOnly = weatherOnlyTooltip;
                _swapper.MarkDirty(addonName);
            }
        }

        if (string.Equals(addonName, MapTextPolicy.AreaMapAddon, StringComparison.Ordinal))
        {
            var areaMap = (AddonAreaMap*)liveAddon;
            var sig = ComputeAreaHeaderSignature(areaMap);
            if (sig != _areaHeaderSignature)
            {
                _areaHeaderSignature = sig;
                _swapper.MarkDirty(addonName);
            }
            else if (!_swapper.IsDirty(addonName) && _swapper.ShouldCheckFingerprint(addonName))
            {
                var areaNodes = _swapper.CollectTextNodes(liveAddon);
                AddAreaMapExtraNodes(_swapper, areaMap, _areaDropdownNodes);
                var fp = ComputeAreaNodesFingerprint(areaNodes, areaMap);
                _swapper.UpdateFingerprintAndMarkDirtyIfChanged(addonName, fp);
            }
        }
        else if (string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal))
        {
            var agentSig = ComputeTelepotTownAgentSignature();
            if (agentSig != _telepotTownAgentSignature)
            {
                _telepotTownAgentSignature = agentSig;
                _swapper.MarkDirty(addonName);
            }
            else if (!_swapper.IsDirty(addonName) && _swapper.ShouldCheckFingerprint(addonName))
            {
                var sig = ComputeTelepotTownSignature(liveAddon);
                if (sig != _telepotTownSignature)
                {
                    _telepotTownSignature = sig;
                    _swapper.MarkDirty(addonName);
                }
            }
        }
        else if (string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal))
        {
            if (!_swapper.IsDirty(addonName) && _swapper.ShouldCheckFingerprint(addonName))
            {
                var sig = ComputeTeleportSignature(liveAddon);
                if (sig != _teleportSignature)
                {
                    _teleportSignature = sig;
                    _swapper.MarkDirty(addonName);
                }
            }
        }

        var isNaviMap = string.Equals(addonName, MapTextPolicy.NaviMapAddon, StringComparison.Ordinal);
        var isDtr = string.Equals(addonName, MapTextPolicy.DtrAddon, StringComparison.Ordinal);
        if ((isTooltip || isNaviMap || isDtr) && !_swapper.HasEntries(addonName))
            _swapper.CheckPeriodicFingerprint(addonName, liveAddon, includeListRenderers: false);

        if (_swapper.NeedsRescan(addonName, liveAddon, retryEmptyMs: 250))
        {
            _swapper.ClearSwapsForRescan(addonName, liveAddon);
            TranslateAddon(addonName, liveAddon, weatherOnlyTooltip);
        }
    }

    private void ResetAddonTracking(string addonName)
    {
        if (string.Equals(addonName, MapTextPolicy.AreaMapAddon, StringComparison.Ordinal))
            _areaHeaderSignature = 0;
        else if (string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal))
        {
            _telepotTownAgentSignature = 0;
            _telepotTownSignature = 0;
        }
        else if (string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal))
            _teleportSignature = 0;
        else if (string.Equals(addonName, MapTextPolicy.TooltipAddon, StringComparison.Ordinal))
            _tooltipWeatherOnly = false;

        _swapper.ResetFingerprint(addonName);
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon, bool weatherOnlyTooltip = false)
    {
        var lookup = _getLookup();
        if (lookup is null || addon is null || !addon->IsVisible)
            return;

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Map).ShowEnglish;
        var isAreaMap = string.Equals(addonName, MapTextPolicy.AreaMapAddon, StringComparison.Ordinal);
        var isTelepotTown = string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal);
        var isTeleport = string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal);
        var isTooltip = string.Equals(addonName, MapTextPolicy.TooltipAddon, StringComparison.Ordinal);
        var isNaviMap = string.Equals(addonName, MapTextPolicy.NaviMapAddon, StringComparison.Ordinal);
        var isDtr = string.Equals(addonName, MapTextPolicy.DtrAddon, StringComparison.Ordinal);
        var overrides = isTelepotTown
            ? BuildTelepotTownOverrides(lookup)
            : null;

        // TelepotTown and Teleport restore text to English on PostDraw, so capture signatures
        // BEFORE TranslateAddonCore swaps them to Chinese; otherwise the next PreDraw would see
        // English != Chinese and rescan every frame.
        if (isTelepotTown)
        {
            _telepotTownAgentSignature = ComputeTelepotTownAgentSignature();
            _telepotTownSignature = ComputeTelepotTownSignature(addon);
            _swapper.RecordFingerprint(addonName, _telepotTownSignature);
        }
        else if (isTeleport)
        {
            _teleportSignature = ComputeTeleportSignature(addon);
            _swapper.RecordFingerprint(addonName, _teleportSignature);
        }

        TranslateAddonCore(
            _swapper,
            addonName,
            addon,
            lookup,
            showEnglish,
            overrides,
            _areaDropdownNodes,
            _telepotTownListNodes,
            weatherOnlyTooltip);

        if (isAreaMap)
        {
            var areaMap = (AddonAreaMap*)addon;
            _areaHeaderSignature = ComputeAreaHeaderSignature(areaMap);
            var areaNodes = _swapper.CollectTextNodes(addon);
            AddAreaMapExtraNodes(_swapper, areaMap, _areaDropdownNodes);
            _swapper.RecordFingerprint(addonName, ComputeAreaNodesFingerprint(areaNodes, areaMap));
        }
        else if ((isTooltip || isNaviMap || isDtr) && !_swapper.HasEntries(addonName))
        {
            _swapper.RecordVisibleTextFingerprint(addonName, addon, includeListRenderers: false);
        }
    }

    /// <summary>
    /// Refreshes a single map addon. Clears any tracked swap and marks the addon dirty so the next
    /// <c>PreDraw</c> translates cleanly without hitching <c>OnTick</c>/<c>UiBuilder.Draw</c> or
    /// leaving Chinese in <c>PostDraw</c>-restored teleport addons between frames.
    /// </summary>
    internal static bool RefreshAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* liveAddon)
    {
        swapper.ClearAddon(addonName, liveAddon);
        swapper.MarkDirty(addonName);
        return false;
    }

    /// <summary>
    /// Core node collection, pruning, and translation routine shared by live hooks and allocated
    /// unmanaged ATK-node tests.
    /// </summary>
    internal static bool TranslateAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        NativeSurfaceLookup lookup,
        bool showEnglish,
        IReadOnlyDictionary<string, string>? priorityOverrides = null,
        HashSet<nint>? dropdownNodesScratch = null,
        HashSet<nint>? telepotTownListNodesScratch = null,
        bool weatherOnlyTooltip = false)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(addonName, addon);

        var isAreaMap = string.Equals(addonName, MapTextPolicy.AreaMapAddon, StringComparison.Ordinal);
        var isNaviMap = string.Equals(addonName, MapTextPolicy.NaviMapAddon, StringComparison.Ordinal);
        var isDtr = string.Equals(addonName, MapTextPolicy.DtrAddon, StringComparison.Ordinal);
        var isTelepotTown = string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal);
        var isTeleport = string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal);
        var isTooltip = string.Equals(addonName, MapTextPolicy.TooltipAddon, StringComparison.Ordinal);
        var isLocationBanner = string.Equals(addonName, MapTextPolicy.LocationTitleAddon, StringComparison.Ordinal)
                               || string.Equals(addonName, MapTextPolicy.LocationTitleShortAddon, StringComparison.Ordinal);

        var nodes = swapper.CollectTextNodes(addon);
        if (isAreaMap)
            dropdownNodesScratch ??= [];
        dropdownNodesScratch?.Clear();
        if (isTelepotTown)
            telepotTownListNodesScratch ??= [];
        telepotTownListNodesScratch?.Clear();
        nint areaHeaderNode = 0;
        nint subAreaHeaderNode = 0;
        nint titleHeaderNode = 0;
        nint regionHeaderNode = 0;
        nint territoryHeaderNode = 0;
        nint currentPosNode = 0;
        nint cursorPosNode = 0;

        Span<nint> mapRootsBuffer = stackalloc nint[16];
        var mapRootCount = 0;
        if (isAreaMap)
        {
            var areaMap = (AddonAreaMap*)addon;
            areaHeaderNode = (nint)areaMap->AreaTextNode;
            subAreaHeaderNode = (nint)areaMap->SubAreaTextNode;
            titleHeaderNode = (nint)areaMap->TitleTextNode;
            if (areaMap->RegionDropDownList is not null && areaMap->RegionDropDownList->Checkbox is not null)
                regionHeaderNode = (nint)areaMap->RegionDropDownList->Checkbox->ButtonTextNode;
            if (areaMap->TerritoryDropDownList is not null && areaMap->TerritoryDropDownList->Checkbox is not null)
                territoryHeaderNode = (nint)areaMap->TerritoryDropDownList->Checkbox->ButtonTextNode;
            currentPosNode = (nint)areaMap->CurrentPositionTextNode;
            cursorPosNode = (nint)areaMap->CursorPositionTextNode;
            AddAreaMapExtraNodes(swapper, areaMap, dropdownNodesScratch);
        }
        else if (isTelepotTown)
        {
            // Discover TreeList and List item renderers via UldManager.NodeList + ComponentType
            // instead of casting (AddonTeleportTown*) so shifted addon fields never crash.
            swapper.CollectComponentListRendererNodes(addon, nodes, telepotTownListNodesScratch);
            mapRootCount = CollectTelepotTownMapCanvasRoots(addon, mapRootsBuffer);
        }
        else if (isTeleport)
        {
            // Never cast to AddonTeleport*: Dawntrail added a 13th tab (Tural), which shifts
            // AddonTeleport.TeleportTreeList onto GilCountText. Discover TreeList/List nodes
            // directly from UldManager.NodeList via ComponentType instead.
            swapper.CollectComponentListRendererNodes(addon, nodes);
        }

        swapper.PruneToCollectedNodes(addonName);

        var includeTooltipCategories = MapTextPolicy.SupportsTooltipCategories(addonName);
        var swappedAny = false;
        var sawVisibleText = false;
        foreach (var address in nodes)
        {
            if (isAreaMap && (address == currentPosNode || address == cursorPosNode))
                continue;

            var node = (AtkTextNode*)address;
            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

            sawVisibleText = true;

            NodeFitMode singleLineFitMode;
            var usePreserveLayoutFitter = false;
            if (isLocationBanner || isTooltip)
            {
                singleLineFitMode = NodeFitMode.GrowSingleLine;
            }
            else if (isAreaMap)
            {
                if (address == areaHeaderNode
                    || address == subAreaHeaderNode
                    || address == titleHeaderNode
                    || address == regionHeaderNode
                    || address == territoryHeaderNode)
                {
                    singleLineFitMode = NodeFitMode.GrowSingleLine;
                }
                else
                {
                    // Never force Ellipsis or OverflowHidden onto reused persistent AreaMap nodes;
                    // FFXIV's AtkTextNode::SetText truncates NodeText in-place on later region switches
                    // when Ellipsis is set.
                    singleLineFitMode = NodeFitMode.PreserveLayout;
                    usePreserveLayoutFitter = IsAreaMapDropdownListNode(node, (AddonAreaMap*)addon, dropdownNodesScratch);
                }
            }
            else if (isNaviMap || isDtr)
            {
                // Persistent HUD bars (_NaviMap, _DTR) reuse the same AtkTextNode across zone and
                // sub-area transitions; never force TextFlags.Ellipsis onto them or FFXIV truncates
                // incoming English names in-place before PreDraw runs.
                if ((node->TextFlags & TextFlags.AutoAdjustNodeSize) != 0)
                {
                    singleLineFitMode = NodeFitMode.GrowSingleLine;
                }
                else
                {
                    singleLineFitMode = NodeFitMode.PreserveLayout;
                    usePreserveLayoutFitter = true;
                }
            }
            else if (isTelepotTown)
            {
                var isListRow = telepotTownListNodesScratch is not null
                                && telepotTownListNodesScratch.Contains(address)
                                && !IsDescendantOfAny((AtkResNode*)node, mapRootsBuffer[..mapRootCount]);
                singleLineFitMode = isListRow
                    ? NodeFitMode.FitColumnEllipsis
                    : NodeFitMode.PreserveLayout;
            }
            else
            {
                singleLineFitMode = NodeFitMode.FitColumnEllipsis;
            }

            var fitPlainText = singleLineFitMode == NodeFitMode.FitColumnEllipsis || usePreserveLayoutFitter
                ? swapper.BindSingleLineDecorFitter(addonName, node, minWidth: usePreserveLayoutFitter ? 80 : 1)
                : null;

            var translated = isTooltip && weatherOnlyTooltip
                ? MapTextPolicy.TryTranslateWeatherTooltipSeString(
                    rawSpan,
                    lookup,
                    showEnglish,
                    out var displayKey,
                    out var translatedBytes,
                    out var isMultiLine)
                : MapTextPolicy.TryTranslateSeString(
                    rawSpan,
                    lookup,
                    priorityOverrides,
                    includeTooltipCategories,
                    excludeStatusTooltips: isTooltip,
                    showEnglish,
                    fitPlainText,
                    out displayKey,
                    out translatedBytes,
                    out isMultiLine);
            if (!translated)
            {
                continue;
            }

            var fitMode = isTooltip && isMultiLine
                ? NodeFitMode.WrapMultiLine
                : singleLineFitMode;

            if (swapper.SwapUtf8(
                    addonName,
                    node,
                    displayKey,
                    translatedBytes,
                    fitMode,
                    maxWrapExtraHeight: isTooltip ? (ushort)48 : (ushort)32))
            {
                swappedAny = true;
            }
        }

        swapper.MarkScanned(addonName, clearDirty: true, settledEmpty: sawVisibleText);
        return swappedAny;
    }

    private IReadOnlyDictionary<string, string>? BuildTelepotTownOverrides(NativeSurfaceLookup? lookup)
    {
        _telepotTownOverrides.Clear();
        if (lookup is null)
            return null;

        var agent = AgentTelepotTown.Instance();
        if (agent is null || agent->Data is null)
            return null;

        var data = agent->Data;
        var entries = data->Entries;
        var count = Math.Min((int)data->AetheryteCount, entries.Length);
        for (var i = 0; i < count; i++)
        {
            ref readonly var entry = ref entries[i];
            if (!lookup.Maps.TryResolveTelepotTownEntry(
                    entry.AetheryteId,
                    entry.PlaceNameId,
                    entry.PlaceNameId2,
                    out var chineseName,
                    out var englishName))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(englishName))
                _telepotTownOverrides.TryAdd(MapLookup.NormalizeKey(englishName), chineseName);

            // Also key secondary PlaceNameId when distinct from primary so city/ward shard labels
            // always resolve through the authoritative AgentTelepotTown entry.
            if (entry.PlaceNameId2 != 0
                && entry.PlaceNameId2 != entry.PlaceNameId
                && lookup.Maps.TryGetEnglishPlaceName(entry.PlaceNameId2, out var en2)
                && lookup.Maps.TryResolvePlaceNameById(entry.PlaceNameId2, out var cn2))
            {
                _telepotTownOverrides.TryAdd(MapLookup.NormalizeKey(en2), cn2);
            }
        }

        return _telepotTownOverrides.Count > 0 ? _telepotTownOverrides : null;
    }

    private bool IsAnyMapAddonVisible()
        => IsAddonVisible(MapTextPolicy.AreaMapAddon)
           || IsAddonVisible(MapTextPolicy.TelepotTownAddon)
           || IsAddonVisible(MapTextPolicy.TeleportAddon);

    private bool IsAddonVisible(string addonName)
    {
        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        return addon is not null && addon->IsVisible;
    }

    internal static void AddComponentListRendererNodes(
        DrawNodeSwapper swapper,
        AtkComponentList* list,
        HashSet<nint>? trackedNodes = null)
        => swapper.AddComponentListRendererNodes(list, trackedNodes);

    private static void AddAreaMapExtraNodes(
        DrawNodeSwapper swapper,
        AddonAreaMap* areaMap,
        HashSet<nint>? dropdownNodes)
    {
        if (areaMap is null)
            return;

        swapper.AddNode(areaMap->AreaTextNode);
        swapper.AddNode(areaMap->SubAreaTextNode);
        swapper.AddNode(areaMap->TitleTextNode);

        if (areaMap->RegionDropDownList is not null)
        {
            if (areaMap->RegionDropDownList->Checkbox is not null)
                swapper.AddNode(areaMap->RegionDropDownList->Checkbox->ButtonTextNode);
            if (areaMap->RegionDropDownList->List is not null)
                AddComponentListRendererNodes(swapper, areaMap->RegionDropDownList->List, dropdownNodes);
        }

        if (areaMap->TerritoryDropDownList is not null)
        {
            if (areaMap->TerritoryDropDownList->Checkbox is not null)
                swapper.AddNode(areaMap->TerritoryDropDownList->Checkbox->ButtonTextNode);
            if (areaMap->TerritoryDropDownList->List is not null)
                AddComponentListRendererNodes(swapper, areaMap->TerritoryDropDownList->List, dropdownNodes);
        }
    }

    private static bool IsAreaMapDropdownListNode(
        AtkTextNode* node,
        AddonAreaMap* areaMap,
        IReadOnlySet<nint>? dropdownNodes)
    {
        if (dropdownNodes is not null && dropdownNodes.Contains((nint)node))
            return true;

        if (areaMap is null)
            return false;

        var resNode = (AtkResNode*)node;
        if (areaMap->RegionDropDownList is not null
            && areaMap->RegionDropDownList->List is not null
            && IsDescendantOf(resNode, (AtkResNode*)areaMap->RegionDropDownList->List->OwnerNode))
        {
            return true;
        }

        if (areaMap->TerritoryDropDownList is not null
            && areaMap->TerritoryDropDownList->List is not null
            && IsDescendantOf(resNode, (AtkResNode*)areaMap->TerritoryDropDownList->List->OwnerNode))
        {
            return true;
        }

        return false;
    }

    private static bool IsDescendantOf(AtkResNode* node, AtkResNode* ancestor)
    {
        if (node is null || ancestor is null)
            return false;

        var current = (AtkResNode*)node;
        for (var i = 0; i < 16 && current is not null; i++)
        {
            if (current == ancestor)
                return true;

            current = current->ParentNode;
        }

        return false;
    }

    private static int CollectTelepotTownMapCanvasRoots(AtkUnitBase* addon, Span<nint> destination)
    {
        if (addon is null || addon->UldManager.NodeList is null || destination.IsEmpty)
            return 0;

        var count = 0;
        for (var i = 0; i < addon->UldManager.NodeListCount && count < destination.Length; i++)
        {
            var entry = addon->UldManager.NodeList[i];
            if (entry is null || (ushort)entry->Type < 1000)
                continue;

            var component = ((AtkComponentNode*)entry)->Component;
            if (!DrawNodeSwapper.TryGetComponentType(component, out var componentType)
                || componentType != ComponentType.Map)
            {
                continue;
            }

            // Internal component nodes parent-link to Component->UldManager.RootNode (whose own
            // ParentNode is null on live FFXIV), not to OwnerNode; record both roots once.
            if (component->OwnerNode is not null && count < destination.Length)
                destination[count++] = (nint)component->OwnerNode;
            if (component->UldManager.RootNode is not null && count < destination.Length)
                destination[count++] = (nint)component->UldManager.RootNode;
        }

        return count;
    }

    private static bool IsDescendantOfAny(AtkResNode* node, ReadOnlySpan<nint> roots)
    {
        for (var i = 0; i < roots.Length; i++)
        {
            if (IsDescendantOf(node, (AtkResNode*)roots[i]))
                return true;
        }

        return false;
    }

    private static ulong ComputeAreaHeaderSignature(AddonAreaMap* areaMap)
    {
        var hash = AtkHash.OffsetBasis;
        if (areaMap is null)
            return hash;

        hash = AtkHash.MixNodeText(hash, areaMap->AreaTextNode);
        hash = AtkHash.MixNodeText(hash, areaMap->SubAreaTextNode);
        hash = AtkHash.MixNodeText(hash, areaMap->TitleTextNode);
        if (areaMap->RegionDropDownList is not null && areaMap->RegionDropDownList->Checkbox is not null)
            hash = AtkHash.MixNodeText(hash, areaMap->RegionDropDownList->Checkbox->ButtonTextNode);
        if (areaMap->TerritoryDropDownList is not null && areaMap->TerritoryDropDownList->Checkbox is not null)
            hash = AtkHash.MixNodeText(hash, areaMap->TerritoryDropDownList->Checkbox->ButtonTextNode);

        var agentMap = AgentMap.Instance();
        if (agentMap is not null)
        {
            hash = AtkHash.MixUInt(hash, agentMap->SelectedMapId);
            hash = AtkHash.MixUInt(hash, agentMap->SelectedTerritoryId);
            hash = AtkHash.MixUInt(hash, agentMap->SelectedMapMarkerRange);
            hash = AtkHash.MixUInt(hash, agentMap->SelectedMapSub);
        }

        if (areaMap->ComponentMap is not null)
        {
            hash = AtkHash.MixUInt(hash, areaMap->ComponentMap->NumMarkersType0);
            hash = AtkHash.MixUInt(hash, areaMap->ComponentMap->NumMarkersType1);
            hash = AtkHash.MixUInt(hash, areaMap->ComponentMap->NumMarkersType2);
            hash = AtkHash.MixUInt(hash, areaMap->ComponentMap->NumMarkersType3);
            hash = AtkHash.MixUInt(hash, areaMap->ComponentMap->NumMarkersType4);
        }

        if (areaMap->RegionDropDownList is not null)
            hash = AtkHash.MixUInt(hash, areaMap->RegionDropDownList->IsOpen ? 1u : 0u);
        if (areaMap->TerritoryDropDownList is not null)
            hash = AtkHash.MixUInt(hash, areaMap->TerritoryDropDownList->IsOpen ? 1u : 0u);
        if (areaMap->LayerSelectionContainerNode is not null)
            hash = AtkHash.MixUInt(hash, (uint)(areaMap->LayerSelectionContainerNode->NodeFlags & NodeFlags.Visible));

        return hash;
    }

    internal static ulong ComputeAreaNodesFingerprint(List<nint> nodes, AddonAreaMap* areaMap)
    {
        var hash = AtkHash.OffsetBasis;
        var currentPos = areaMap is not null ? (nint)areaMap->CurrentPositionTextNode : 0;
        var cursorPos = areaMap is not null ? (nint)areaMap->CursorPositionTextNode : 0;

        for (var i = 0; i < nodes.Count; i++)
        {
            var address = nodes[i];
            if (address == currentPos || address == cursorPos)
                continue;

            var node = (AtkTextNode*)address;
            if (node is null || node->NodeText.IsEmpty)
                continue;

            hash = AtkHash.MixUInt(hash, (uint)address);
            hash = AtkHash.MixUInt(hash, (uint)(address >> 32));
            hash = AtkHash.MixNodeText(hash, node);
        }

        return hash;
    }

    internal static ulong ComputeTelepotTownAddonSignature(AtkUnitBase* addon)
    {
        var hash = AtkHash.OffsetBasis;
        if (addon is null)
            return hash;

        if (addon->RootNode is not null && addon->RootNode->ChildNode is not null)
        {
            var child = addon->RootNode->ChildNode;
            var limit = 0;
            for (var cur = child; cur is not null && limit < 32; cur = cur->NextSiblingNode, limit++)
            {
                if (cur->Type == NodeType.Text)
                    hash = AtkHash.MixNodeText(hash, (AtkTextNode*)cur);
            }

            limit = 0;
            for (var cur = child->PrevSiblingNode; cur is not null && limit < 32; cur = cur->PrevSiblingNode, limit++)
            {
                if (cur->Type == NodeType.Text)
                    hash = AtkHash.MixNodeText(hash, (AtkTextNode*)cur);
            }
        }

        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
            {
                var resNode = addon->UldManager.NodeList[i];
                if (resNode is null)
                    continue;

                if (resNode->Type == NodeType.Text)
                {
                    hash = AtkHash.MixNodeText(hash, (AtkTextNode*)resNode);
                    continue;
                }

                if ((ushort)resNode->Type < 1000)
                    continue;

                var component = ((AtkComponentNode*)resNode)->Component;
                if (!DrawNodeSwapper.TryGetComponentType(component, out var componentType))
                    continue;

                if (componentType == ComponentType.TreeList)
                {
                    var treeList = (AtkComponentTreeList*)component;
                    hash = AtkHash.MixUInt(hash, treeList->ItemCount);
                    hash = AtkHash.MixComponentList(hash, &treeList->AtkComponentList, maxRows: 32);
                }
                else if (componentType == ComponentType.List)
                {
                    hash = AtkHash.MixComponentList(hash, (AtkComponentList*)component, maxRows: 32);
                }
                else if (componentType == ComponentType.Map)
                {
                    var compMap = (AtkComponentMap*)component;
                    hash = AtkHash.MixUInt(hash, compMap->NumMarkersType0);
                    hash = AtkHash.MixUInt(hash, compMap->NumMarkersType1);
                    hash = AtkHash.MixUInt(hash, compMap->NumMarkersType2);
                    hash = AtkHash.MixUInt(hash, compMap->NumMarkersType3);
                    hash = AtkHash.MixUInt(hash, compMap->NumMarkersType4);
                }
            }
        }

        return hash;
    }

    private static ulong ComputeTelepotTownAgentSignature()
    {
        var hash = AtkHash.OffsetBasis;
        var agent = AgentTelepotTown.Instance();
        if (agent is not null && agent->Data is not null)
        {
            hash = AtkHash.MixUInt(hash, agent->Data->AetheryteCount);
            hash = AtkHash.MixUInt(hash, agent->Data->CurrentAetheryte);
            hash = AtkHash.MixUInt(hash, agent->Data->SelectedAetheryte);
        }

        return hash;
    }

    private static ulong ComputeTelepotTownSignature(AtkUnitBase* addon)
    {
        var hash = ComputeTelepotTownAddonSignature(addon);

        var agent = AgentTelepotTown.Instance();
        if (agent is not null && agent->Data is not null)
        {
            hash = AtkHash.MixUInt(hash, agent->Data->AetheryteCount);
            hash = AtkHash.MixUInt(hash, agent->Data->CurrentAetheryte);
            hash = AtkHash.MixUInt(hash, agent->Data->SelectedAetheryte);
        }

        return hash;
    }

    internal static ulong ComputeTeleportSignature(AtkUnitBase* addon)
    {
        var hash = AtkHash.OffsetBasis;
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
                hash = AtkHash.MixUInt(hash, ((AtkComponentRadioButton*)component)->Flags);
            }
            else if (componentType == ComponentType.TreeList)
            {
                var treeList = (AtkComponentTreeList*)component;
                hash = AtkHash.MixUInt(hash, treeList->ItemCount);
                hash = AtkHash.MixComponentList(hash, &treeList->AtkComponentList, maxRows: 32);
            }
            else if (componentType == ComponentType.List)
            {
                hash = AtkHash.MixComponentList(hash, (AtkComponentList*)component, maxRows: 32);
            }
        }

        return hash;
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
            MapTextPolicy.RequiresPostDrawRestore);

        _swapper.RestoreAllLive(_gameGui, AddonNames);
    }
}
