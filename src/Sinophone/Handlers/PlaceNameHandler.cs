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
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private ulong _areaHeaderSignature;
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
            var sig = ComputeAreaHeaderSignature((AddonAreaMap*)liveAddon);
            if (sig != _areaHeaderSignature)
            {
                _areaHeaderSignature = sig;
                _swapper.MarkDirty(addonName);
            }
        }
        else if (string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal))
        {
            var sig = ComputeTelepotTownSignature((AddonTeleportTown*)liveAddon);
            if (sig != _telepotTownSignature)
            {
                _telepotTownSignature = sig;
                _swapper.MarkDirty(addonName);
            }
        }
        else if (string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal))
        {
            var sig = ComputeTeleportSignature((AddonTeleport*)liveAddon);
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
            _areaHeaderSignature = 0;
        else if (string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal))
            _telepotTownSignature = 0;
        else if (string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal))
            _teleportSignature = 0;
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon)
    {
        var lookup = _getLookup();
        if (lookup is null || addon is null || !addon->IsVisible)
            return;

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Map).ShowEnglish;
        var isTelepotTown = string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal);
        var overrides = isTelepotTown
            ? BuildTelepotTownOverrides(lookup)
            : null;

        // TelepotTown restores Node12/Node15 to English on PostDraw, so capture its signature
        // BEFORE TranslateAddonCore swaps them to Chinese; otherwise the next PreDraw would see
        // English != Chinese and rescan every frame.
        if (isTelepotTown)
            _telepotTownSignature = ComputeTelepotTownSignature((AddonTeleportTown*)addon);

        TranslateAddonCore(_swapper, addonName, addon, lookup, showEnglish, overrides);

        if (string.Equals(addonName, MapTextPolicy.AreaMapAddon, StringComparison.Ordinal))
            _areaHeaderSignature = ComputeAreaHeaderSignature((AddonAreaMap*)addon);
        else if (string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal))
            _teleportSignature = ComputeTeleportSignature((AddonTeleport*)addon);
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
        IReadOnlyDictionary<string, string>? priorityOverrides = null)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(addonName, addon);

        var isAreaMap = string.Equals(addonName, MapTextPolicy.AreaMapAddon, StringComparison.Ordinal);
        var isTelepotTown = string.Equals(addonName, MapTextPolicy.TelepotTownAddon, StringComparison.Ordinal);
        var isTeleport = string.Equals(addonName, MapTextPolicy.TeleportAddon, StringComparison.Ordinal);
        var isTooltip = string.Equals(addonName, MapTextPolicy.TooltipAddon, StringComparison.Ordinal);
        var isLocationBanner = string.Equals(addonName, MapTextPolicy.LocationTitleAddon, StringComparison.Ordinal)
                               || string.Equals(addonName, MapTextPolicy.LocationTitleShortAddon, StringComparison.Ordinal);

        var nodes = swapper.CollectTextNodes(addon);
        nint areaHeaderNode = 0;
        nint subAreaHeaderNode = 0;
        nint titleHeaderNode = 0;
        nint currentPosNode = 0;
        nint cursorPosNode = 0;

        if (isAreaMap)
        {
            var areaMap = (AddonAreaMap*)addon;
            areaHeaderNode = (nint)areaMap->AreaTextNode;
            subAreaHeaderNode = (nint)areaMap->SubAreaTextNode;
            titleHeaderNode = (nint)areaMap->TitleTextNode;
            currentPosNode = (nint)areaMap->CurrentPositionTextNode;
            cursorPosNode = (nint)areaMap->CursorPositionTextNode;
            swapper.AddNode(areaMap->AreaTextNode);
            swapper.AddNode(areaMap->SubAreaTextNode);
            swapper.AddNode(areaMap->TitleTextNode);
        }
        else if (isTelepotTown)
        {
            var telepotTown = (AddonTeleportTown*)addon;
            swapper.AddNode(telepotTown->Node12);
            swapper.AddNode(telepotTown->Node15);
            if (telepotTown->List is not null)
                AddComponentListRendererNodes(swapper, &telepotTown->List->AtkComponentList);
            if (telepotTown->List2 is not null)
                AddComponentListRendererNodes(swapper, telepotTown->List2);
        }
        else if (isTeleport)
        {
            var teleport = (AddonTeleport*)addon;
            if (teleport->TeleportTreeList is not null)
                AddComponentListRendererNodes(swapper, &teleport->TeleportTreeList->AtkComponentList);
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

            var singleLineFitMode = isLocationBanner
                || isTooltip
                || (isAreaMap && (address == areaHeaderNode || address == subAreaHeaderNode || address == titleHeaderNode))
                ? NodeFitMode.GrowSingleLine
                : NodeFitMode.FitColumnEllipsis;

            Func<string, bool, string>? fitPlainText = null;
            if (singleLineFitMode == NodeFitMode.FitColumnEllipsis)
            {
                var maxWidth = swapper.GetColumnMaxWidth(node);
                if (maxWidth > 0)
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

    private static void AddComponentListRendererNodes(DrawNodeSwapper swapper, AtkComponentList* list)
    {
        if (list is null || list->ItemRendererList is null || list->ListLength <= 0)
            return;

        var allocated = list->AllocatedItemRendererListLength > 0
            ? list->AllocatedItemRendererListLength
            : list->ListLength;
        var count = Math.Min(Math.Min(list->ListLength, allocated), 256);

        for (var i = 0; i < count; i++)
        {
            var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
            if (renderer is null)
                continue;

            if (renderer->ButtonTextNode is not null)
                swapper.AddNode(renderer->ButtonTextNode);

            var uld = &renderer->AtkComponentButton.AtkComponentBase.UldManager;
            if (uld->NodeList is not null)
            {
                for (var j = 0; j < uld->NodeListCount; j++)
                {
                    var child = uld->NodeList[j];
                    if (child is not null && child->Type == NodeType.Text)
                        swapper.AddNode((AtkTextNode*)child);
                }
            }
        }
    }

    private static ulong ComputeAreaHeaderSignature(AddonAreaMap* areaMap)
    {
        var hash = 14695981039346656037UL;
        if (areaMap is null)
            return hash;

        hash = HashNodeText(hash, areaMap->AreaTextNode);
        hash = HashNodeText(hash, areaMap->SubAreaTextNode);
        hash = HashNodeText(hash, areaMap->TitleTextNode);

        var agentMap = AgentMap.Instance();
        if (agentMap is not null)
        {
            hash = MixUInt(hash, agentMap->SelectedMapId);
            hash = MixUInt(hash, agentMap->SelectedTerritoryId);
        }

        return hash;
    }

    internal static ulong ComputeTelepotTownAddonSignature(AddonTeleportTown* telepotTown)
    {
        var hash = 14695981039346656037UL;
        if (telepotTown is not null)
        {
            hash = HashNodeText(hash, telepotTown->Node12);
            hash = HashNodeText(hash, telepotTown->Node15);
            if (telepotTown->List is not null)
            {
                hash = MixUInt(hash, (uint)telepotTown->List->FirstVisibleItemIndex);
                hash = MixUInt(hash, (uint)telepotTown->List->ScrollOffset);
                hash = MixUInt(hash, telepotTown->List->ItemCount);
            }
        }

        return hash;
    }

    private static ulong ComputeTelepotTownSignature(AddonTeleportTown* telepotTown)
    {
        var hash = ComputeTelepotTownAddonSignature(telepotTown);

        var agent = AgentTelepotTown.Instance();
        if (agent is not null && agent->Data is not null)
        {
            hash = MixUInt(hash, agent->Data->AetheryteCount);
            hash = MixUInt(hash, agent->Data->CurrentAetheryte);
            hash = MixUInt(hash, agent->Data->SelectedAetheryte);
        }

        return hash;
    }

    private static ulong ComputeTeleportSignature(AddonTeleport* teleport)
    {
        var hash = 14695981039346656037UL;
        if (teleport is null)
            return hash;

        hash = MixUInt(hash, teleport->SelectedTab);
        hash = MixUInt(hash, teleport->ListTotalCount);
        if (teleport->TeleportTreeList is not null)
        {
            hash = MixUInt(hash, (uint)teleport->TeleportTreeList->FirstVisibleItemIndex);
            hash = MixUInt(hash, (uint)teleport->TeleportTreeList->ScrollOffset);
            hash = MixUInt(hash, teleport->TeleportTreeList->ItemCount);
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
