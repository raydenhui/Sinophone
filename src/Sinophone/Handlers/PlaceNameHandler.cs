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
    private ulong _areaNodesFingerprint;
    private long _lastAreaFingerprintTickMs;
    private ulong _teleportSignature;
    private ulong _telepotTownSignature;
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
        _log = new PluginLog(log, configuration, LogCategory.Plugin);
        _onAddonEvent = OnAddonEvent;

        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            if (MapTextPolicy.RequiresPostDrawRestore(addonName))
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

        HookGuard.Run(_log, "Place names native refresh", () =>
        {
            _areaHeaderSignature = 0;
            _areaNodesFingerprint = 0;
            _lastAreaFingerprintTickMs = 0;
            _teleportSignature = 0;
            _telepotTownSignature = 0;

            if (!MapTextPolicy.IsMapInGameText(_configuration))
            {
                _swapper.RestoreAll();
                return;
            }

            var lookup = _getLookup();
            var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Map).ShowEnglish;
            var anyMapVisible = IsAnyMapAddonVisible();

            foreach (var addonName in AddonNames)
            {
                var liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
                RefreshAddonCore(
                    _swapper,
                    addonName,
                    liveAddon,
                    lookup,
                    showEnglish,
                    anyMapVisible,
                    liveAddon is not null && string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal)
                        ? BuildTelepotTownOverrides(lookup)
                        : null);
            }
        });
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        _areaHeaderSignature = 0;
        _areaNodesFingerprint = 0;
        _lastAreaFingerprintTickMs = 0;
        _teleportSignature = 0;
        _telepotTownSignature = 0;
        _swapper.RestoreAll();
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        // Value-tuple + static lambda keeps PreDraw/PostDraw allocation-free.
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

        if (string.Equals(addonName, MapTextPolicy.TooltipAddon, StringComparison.Ordinal)
            && !IsAnyMapAddonVisible())
        {
            if (_swapper.HasEntries(addonName))
                _swapper.ClearAddon(addonName, liveAddon);
            return;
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
            else if (!_swapper.IsDirty(addonName))
            {
                var now = Environment.TickCount64;
                if (now - _lastAreaFingerprintTickMs >= 150)
                {
                    _lastAreaFingerprintTickMs = now;
                    var areaNodes = _swapper.CollectTextNodes(liveAddon);
                    AddAreaMapExtraNodes(_swapper, areaMap, _areaDropdownNodes);
                    var fp = ComputeAreaNodesFingerprint(areaNodes, areaMap);
                    if (fp != _areaNodesFingerprint)
                        _swapper.MarkDirty(addonName);
                }
            }
        }
        else if (string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal))
        {
            var sig = ComputeTelepotTownSignature(liveAddon);
            if (sig != _telepotTownSignature)
            {
                _telepotTownSignature = sig;
                _swapper.MarkDirty(addonName);
            }
        }
        else if (string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal))
        {
            var sig = ComputeTeleportSignature(liveAddon);
            if (sig != _teleportSignature)
            {
                _teleportSignature = sig;
                _swapper.MarkDirty(addonName);
            }
        }

        var requiresPostDraw = MapTextPolicy.RequiresPostDrawRestore(addonName);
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

    private void ResetAddonTracking(string addonName)
    {
        if (string.Equals(addonName, MapTextPolicy.AreaMapAddon, StringComparison.Ordinal))
        {
            _areaHeaderSignature = 0;
            _areaNodesFingerprint = 0;
            _lastAreaFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal))
        {
            _telepotTownSignature = 0;
        }
        else if (string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal))
        {
            _teleportSignature = 0;
        }
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon)
    {
        var lookup = _getLookup();
        if (lookup is null || addon is null || !addon->IsVisible)
            return;

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Map).ShowEnglish;
        var isAreaMap = string.Equals(addonName, MapTextPolicy.AreaMapAddon, StringComparison.Ordinal);
        var isTelepotTown = string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal);
        var isTeleport = string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal);
        var overrides = isTelepotTown
            ? BuildTelepotTownOverrides(lookup)
            : null;

        // TelepotTown and Teleport restore text to English on PostDraw, so capture signatures
        // BEFORE TranslateAddonCore swaps them to Chinese; otherwise the next PreDraw would see
        // English != Chinese and rescan every frame.
        if (isTelepotTown)
            _telepotTownSignature = ComputeTelepotTownSignature(addon);
        else if (isTeleport)
            _teleportSignature = ComputeTeleportSignature(addon);

        TranslateAddonCore(
            _swapper,
            addonName,
            addon,
            lookup,
            showEnglish,
            overrides,
            _areaDropdownNodes,
            _telepotTownListNodes);

        if (isAreaMap)
        {
            var areaMap = (AddonAreaMap*)addon;
            _areaHeaderSignature = ComputeAreaHeaderSignature(areaMap);
            var areaNodes = _swapper.CollectTextNodes(addon);
            AddAreaMapExtraNodes(_swapper, areaMap, _areaDropdownNodes);
            _areaNodesFingerprint = ComputeAreaNodesFingerprint(areaNodes, areaMap);
            _lastAreaFingerprintTickMs = Environment.TickCount64;
        }
    }

    /// <summary>
    /// Refreshes a single map addon. Clears any tracked swap and leaves <c>PostDraw</c>-restored
    /// addons (<c>TelepotTown</c>, <c>Teleport</c>) untouched in English so Chinese never sits in
    /// those addons between frames; persistent addons re-translate immediately while visible.
    /// </summary>
    internal static bool RefreshAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* liveAddon,
        NativeSurfaceLookup? lookup,
        bool showEnglish,
        bool anyMapAddonVisible,
        IReadOnlyDictionary<string, string>? telepotTownOverrides = null)
    {
        swapper.ClearAddon(addonName, liveAddon);

        // PostDraw-restored addons (TelepotTown, Teleport) must never hold Chinese between frames;
        // leave them Dirty so the next PreDraw translates and PostDraw restores.
        if (MapTextPolicy.RequiresPostDrawRestore(addonName))
            return false;

        if (lookup is null || liveAddon is null || !liveAddon->IsVisible)
            return false;

        if (string.Equals(addonName, MapTextPolicy.TooltipAddon, StringComparison.Ordinal)
            && !anyMapAddonVisible)
        {
            return false;
        }

        return TranslateAddonCore(swapper, addonName, liveAddon, lookup, showEnglish, telepotTownOverrides);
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
        HashSet<nint>? telepotTownListNodesScratch = null)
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
        foreach (var address in nodes)
        {
            if (isAreaMap && (address == currentPosNode || address == cursorPosNode))
                continue;

            var node = (AtkTextNode*)address;
            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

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
                                && !IsTelepotTownMapCanvasNode(node, addon);
                singleLineFitMode = isListRow
                    ? NodeFitMode.FitColumnEllipsis
                    : NodeFitMode.PreserveLayout;
            }
            else
            {
                singleLineFitMode = NodeFitMode.FitColumnEllipsis;
            }

            Func<string, bool, string>? fitPlainText = null;
            if (singleLineFitMode == NodeFitMode.FitColumnEllipsis || usePreserveLayoutFitter)
            {
                var maxWidth = swapper.GetColumnMaxWidth(addonName, node);
                var minWidth = usePreserveLayoutFitter ? 80 : 1;
                if (maxWidth >= minWidth)
                {
                    fitPlainText = (text, hasDecorIcon) =>
                    {
                        var budget = hasDecorIcon ? Math.Max(32, maxWidth - 22) : maxWidth;
                        return TextFitter.TruncateToFit(
                            text,
                            budget,
                            candidate => swapper.MeasureText(node, candidate).Width);
                    };
                }
            }

            if (!MapTextPolicy.TryTranslateSeString(
                    rawSpan,
                    lookup,
                    priorityOverrides,
                    includeTooltipCategories,
                    excludeStatusTooltips: isTooltip,
                    showEnglish,
                    fitPlainText,
                    out var displayKey,
                    out var translatedBytes,
                    out var isMultiLine))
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

        swapper.MarkScanned(addonName, clearDirty: true);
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
    {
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
            {
                swapper.AddNode(renderer->ButtonTextNode);
                trackedNodes?.Add((nint)renderer->ButtonTextNode);
            }

            var uld = &renderer->AtkComponentButton.AtkComponentBase.UldManager;
            if (uld->NodeList is not null)
            {
                for (var j = 0; j < uld->NodeListCount; j++)
                {
                    var child = uld->NodeList[j];
                    if (child is not null && child->Type == NodeType.Text)
                    {
                        swapper.AddNode((AtkTextNode*)child);
                        trackedNodes?.Add((nint)child);
                    }
                }
            }
        }
    }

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

    private static bool IsTelepotTownMapCanvasNode(AtkTextNode* node, AtkUnitBase* addon)
    {
        if (node is null || addon is null || addon->UldManager.NodeList is null)
            return false;

        var resNode = (AtkResNode*)node;
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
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
            // ParentNode is null on live FFXIV), not to OwnerNode; check both roots.
            if (IsDescendantOf(resNode, (AtkResNode*)component->OwnerNode)
                || IsDescendantOf(resNode, component->UldManager.RootNode))
            {
                return true;
            }
        }

        return false;
    }

    private static ulong ComputeAreaHeaderSignature(AddonAreaMap* areaMap)
    {
        var hash = 14695981039346656037UL;
        if (areaMap is null)
            return hash;

        hash = HashNodeText(hash, areaMap->AreaTextNode);
        hash = HashNodeText(hash, areaMap->SubAreaTextNode);
        hash = HashNodeText(hash, areaMap->TitleTextNode);
        if (areaMap->RegionDropDownList is not null && areaMap->RegionDropDownList->Checkbox is not null)
            hash = HashNodeText(hash, areaMap->RegionDropDownList->Checkbox->ButtonTextNode);
        if (areaMap->TerritoryDropDownList is not null && areaMap->TerritoryDropDownList->Checkbox is not null)
            hash = HashNodeText(hash, areaMap->TerritoryDropDownList->Checkbox->ButtonTextNode);

        var agentMap = AgentMap.Instance();
        if (agentMap is not null)
        {
            hash = MixUInt(hash, agentMap->SelectedMapId);
            hash = MixUInt(hash, agentMap->SelectedTerritoryId);
            hash = MixUInt(hash, agentMap->SelectedMapMarkerRange);
            hash = MixUInt(hash, agentMap->SelectedMapSub);
        }

        if (areaMap->ComponentMap is not null)
        {
            hash = MixUInt(hash, areaMap->ComponentMap->NumMarkersType0);
            hash = MixUInt(hash, areaMap->ComponentMap->NumMarkersType1);
            hash = MixUInt(hash, areaMap->ComponentMap->NumMarkersType2);
            hash = MixUInt(hash, areaMap->ComponentMap->NumMarkersType3);
            hash = MixUInt(hash, areaMap->ComponentMap->NumMarkersType4);
        }

        if (areaMap->RegionDropDownList is not null)
            hash = MixUInt(hash, areaMap->RegionDropDownList->IsOpen ? 1u : 0u);
        if (areaMap->TerritoryDropDownList is not null)
            hash = MixUInt(hash, areaMap->TerritoryDropDownList->IsOpen ? 1u : 0u);
        if (areaMap->LayerSelectionContainerNode is not null)
            hash = MixUInt(hash, (uint)(areaMap->LayerSelectionContainerNode->NodeFlags & NodeFlags.Visible));

        return hash;
    }

    internal static ulong ComputeAreaNodesFingerprint(List<nint> nodes, AddonAreaMap* areaMap)
    {
        var hash = 14695981039346656037UL;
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

            hash = MixUInt(hash, (uint)address);
            hash = MixUInt(hash, (uint)(address >> 32));
            hash = HashNodeText(hash, node);
        }

        return hash;
    }

    internal static ulong ComputeTelepotTownAddonSignature(AtkUnitBase* addon)
    {
        var hash = 14695981039346656037UL;
        if (addon is null)
            return hash;

        // Hash top-level header/label text nodes under RootNode (walking both sibling directions).
        if (addon->RootNode is not null && addon->RootNode->ChildNode is not null)
        {
            var child = addon->RootNode->ChildNode;
            var limit = 0;
            for (var cur = child; cur is not null && limit < 32; cur = cur->NextSiblingNode, limit++)
            {
                if (cur->Type == NodeType.Text)
                    hash = HashNodeText(hash, (AtkTextNode*)cur);
            }

            limit = 0;
            for (var cur = child->PrevSiblingNode; cur is not null && limit < 32; cur = cur->PrevSiblingNode, limit++)
            {
                if (cur->Type == NodeType.Text)
                    hash = HashNodeText(hash, (AtkTextNode*)cur);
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
                    hash = HashNodeText(hash, (AtkTextNode*)resNode);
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
                    hash = MixUInt(hash, treeList->ItemCount);
                    hash = HashComponentListSignature(hash, &treeList->AtkComponentList);
                }
                else if (componentType == ComponentType.List)
                {
                    hash = HashComponentListSignature(hash, (AtkComponentList*)component);
                }
                else if (componentType == ComponentType.Map)
                {
                    var compMap = (AtkComponentMap*)component;
                    hash = MixUInt(hash, compMap->NumMarkersType0);
                    hash = MixUInt(hash, compMap->NumMarkersType1);
                    hash = MixUInt(hash, compMap->NumMarkersType2);
                    hash = MixUInt(hash, compMap->NumMarkersType3);
                    hash = MixUInt(hash, compMap->NumMarkersType4);
                }
            }
        }

        return hash;
    }

    private static ulong ComputeTelepotTownSignature(AtkUnitBase* addon)
    {
        var hash = ComputeTelepotTownAddonSignature(addon);

        var agent = AgentTelepotTown.Instance();
        if (agent is not null && agent->Data is not null)
        {
            hash = MixUInt(hash, agent->Data->AetheryteCount);
            hash = MixUInt(hash, agent->Data->CurrentAetheryte);
            hash = MixUInt(hash, agent->Data->SelectedAetheryte);
        }

        return hash;
    }

    internal static ulong ComputeTeleportSignature(AtkUnitBase* addon)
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
                hash = HashComponentListSignature(hash, &treeList->AtkComponentList);
            }
            else if (componentType == ComponentType.List)
            {
                hash = HashComponentListSignature(hash, (AtkComponentList*)component);
            }
        }

        return hash;
    }

    private static ulong HashComponentListSignature(ulong hash, AtkComponentList* list)
    {
        if (list is null)
            return hash;

        hash = MixUInt(hash, (uint)list->ListLength);
        hash = MixUInt(hash, (uint)list->FirstVisibleItemIndex);
        hash = MixUInt(hash, (uint)list->ScrollOffset);
        hash = MixUInt(hash, (uint)list->SelectedItemIndex);

        if (list->ItemRendererList is null
            || list->ListLength <= 0
            || list->AllocatedItemRendererListLength <= 0)
        {
            return hash;
        }

        var count = Math.Min(Math.Min(list->ListLength, list->AllocatedItemRendererListLength), 16);
        for (var j = 0; j < count; j++)
        {
            var renderer = list->ItemRendererList[j].AtkComponentListItemRenderer;
            if (renderer is null)
                continue;

            hash = HashNodeText(hash, renderer->ButtonTextNode);
            var uld = &renderer->AtkComponentButton.AtkComponentBase.UldManager;
            if (uld->NodeList is not null)
            {
                var nodeLimit = Math.Min((int)uld->NodeListCount, 12);
                for (var k = 0; k < nodeLimit; k++)
                {
                    var child = uld->NodeList[k];
                    if (child is not null && child->Type == NodeType.Text)
                        hash = HashNodeText(hash, (AtkTextNode*)child);
                }
            }
        }

        return hash;
    }

    private static ulong MixUInt(ulong hash, uint value)
    {
        hash ^= value;
        return hash * 1099511628211UL;
    }

    private static ulong HashNodeText(ulong hash, AtkTextNode* node)
    {
        hash ^= 0xFF;
        hash *= 1099511628211UL;
        if (node is null)
            return hash;

        var span = node->NodeText.AsSpan();
        for (var i = 0; i < span.Length; i++)
        {
            hash ^= span[i];
            hash *= 1099511628211UL;
        }

        return hash;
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
            if (MapTextPolicy.RequiresPostDrawRestore(addonName))
                _addonLifecycle.UnregisterListener(AddonEvent.PostDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }

        _swapper.RestoreAll();
    }
}
