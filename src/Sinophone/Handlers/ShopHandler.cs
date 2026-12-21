using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Translates item names, shop titles, tabs, and category headers across all ten vendor/exchange
/// shop addons, <c>MiragePrismPrismBoxCrystallize</c>, and <c>NeedGreed</c> in compatible-native
/// (<c>InGameText</c>) mode.
/// </summary>
/// <remarks>
/// <para>
/// <c>Items</c> (with optional bilingual <c>ShowEnglish</c>) and <c>Shops</c> are gated
/// independently and yield whenever <see cref="NativeUiPolicy.Claims"/> reports Native Page
/// ownership (including <c>OtherItemNames</c> superseding <c>Items</c>).
/// </para>
/// <para>
/// All twelve addons enforce mandatory <c>PostDraw</c> English restoration so plugins such as
/// ItemVendorLocation, PandorasBox (<c>DisableKnownGlam</c>), AutoRetainer, PennyPincher,
/// LazyLoot, and AutoLoot always read original English bytes (including exact HQ <c>\uE03C</c>)
/// between frames.
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class ShopHandler : IDisposable
{
    private const int MinListFitColumnWidth = 80;

    private static readonly string[] AddonNames =
    [
        ShopTextPolicy.ShopAddon,
        ShopTextPolicy.InclusionShopAddon,
        ShopTextPolicy.ShopExchangeCurrencyAddon,
        ShopTextPolicy.ShopExchangeItemAddon,
        ShopTextPolicy.CollectablesShopAddon,
        ShopTextPolicy.GrandCompanyExchangeAddon,
        ShopTextPolicy.FreeCompanyCreditShopAddon,
        ShopTextPolicy.DisposalShopAddon,
        ShopTextPolicy.LotteryExchangeShopAddon,
        ShopTextPolicy.FittingShopAddon,
        ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon,
        ShopTextPolicy.NeedGreedAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<TranslationStore?> _getStore;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly Dictionary<string, string> _itemOverrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _shopOverrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<nint> _listNodesScratch = [];
    private readonly HashSet<nint> _headerNodesScratch = [];
    private readonly HashSet<nint> _tabNodesScratch = [];
    private readonly HashSet<nint> _signatureVisited = [];
    private readonly ulong[] _signatures = new ulong[AddonNames.Length];
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private bool _disposed;

    public ShopHandler(
        IGameGui gameGui,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<TranslationStore?> getStore,
        Func<NativeSurfaceLookup?> getLookup,
        IPluginLog log)
    {
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getStore = getStore;
        _getLookup = getLookup;
        _log = new PluginLog(log, configuration, LogCategory.Plugin);
        _onAddonEvent = OnAddonEvent;

        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            if (ShopTextPolicy.RequiresPostDrawRestore(addonName))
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

        HookGuard.Run(_log, "Shop native refresh", () =>
        {
            ResetAllSignatures();

            if (!ShopTextPolicy.IsAnyShopSurfaceInGameText(_configuration))
            {
                _swapper.RestoreAll();
                return;
            }

            // All five shop/crystallize addons use mandatory PostDraw restore, so Refresh() ONLY
            // clears tracked swaps and NEVER leaves Chinese in the addon between frames.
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

        ResetAllSignatures();
        _swapper.RestoreAll();
    }

    /// <summary>
    /// Refreshes a single shop/crystallize addon. Always clears tracked swaps and leaves original
    /// English intact (marked dirty for the next <c>PreDraw</c>) because all five addons enforce
    /// <c>PostDraw</c> restoration.
    /// </summary>
    internal static bool RefreshAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* liveAddon)
    {
        swapper.ClearAddon(addonName, liveAddon);
        return false;
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        // Value-tuple + static lambda keeps PreDraw/PostDraw allocation-free.
        HookGuard.Run(
            _log,
            "Shop native",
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
            ResetSignature(addonName);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            _swapper.DropAddon(addonName);
            ResetSignature(addonName);
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private void HandlePreDraw(string addonName, AtkUnitBase* liveAddon)
    {
        if (liveAddon is null)
            liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);

        if (!ShopTextPolicy.IsAddonEnabled(_configuration, addonName))
        {
            if (_swapper.HasEntries(addonName))
                _swapper.ClearAddon(addonName, liveAddon);
            ResetSignature(addonName);
            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        // Nodes hold their restored English bytes here (PostDraw ran on the prior frame), so
        // comparing against the pre-swap English signature detects scrolls/tab switches cleanly.
        var sig = ComputeLiveSignature(addonName, liveAddon, _signatureVisited);
        if (sig != GetSignature(addonName))
        {
            SetSignature(addonName, sig);
            _swapper.MarkDirty(addonName);
        }

        var changedByGame = _swapper.ApplyForDraw(addonName, liveAddon);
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

        var shopLookup = lookup.Shops;
        var store = _getStore();
        var translateItems = ShopTextPolicy.IsItemNameInGameText(_configuration);
        var translateShops = !ShopTextPolicy.IsItemOnlyAddon(addonName)
                             && ShopTextPolicy.IsShopInGameText(_configuration);
        if (!translateItems && !translateShops)
        {
            _swapper.MarkScanned(addonName, clearDirty: true);
            return;
        }

        var showItemEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Items).ShowEnglish;

        // Capture the English signature BEFORE TranslateAddonCore swaps nodes to Chinese so the
        // next PreDraw (after PostDraw restores English) stays on the zero-rescan ApplyForDraw path.
        SetSignature(addonName, ComputeLiveSignature(addonName, addon, _signatureVisited));

        _itemOverrides.Clear();
        _shopOverrides.Clear();
        PopulateAgentOverrides(addonName, addon, shopLookup, store, translateItems, translateShops);

        TranslateAddonCore(
            _swapper,
            addonName,
            addon,
            shopLookup,
            translateItems,
            translateShops,
            showItemEnglish,
            _itemOverrides.Count > 0 ? _itemOverrides : null,
            _shopOverrides.Count > 0 ? _shopOverrides : null,
            _listNodesScratch,
            _headerNodesScratch,
            _tabNodesScratch);
    }

    /// <summary>
    /// Core node collection, pruning, and translation routine shared by live hooks and allocated
    /// unmanaged ATK-node tests across all five shop and glamour-crystallize addons.
    /// </summary>
    internal static bool TranslateAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        ShopLookup shopLookup,
        bool translateItems,
        bool translateShops,
        bool showItemEnglish,
        IReadOnlyDictionary<string, string>? itemOverrides = null,
        IReadOnlyDictionary<string, string>? shopOverrides = null,
        HashSet<nint>? listNodesScratch = null,
        HashSet<nint>? headerNodesScratch = null,
        HashSet<nint>? tabNodesScratch = null)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(addonName, addon);

        var listNodes = listNodesScratch ?? [];
        var headerNodes = headerNodesScratch ?? [];
        var tabNodes = tabNodesScratch ?? [];
        listNodes.Clear();
        headerNodes.Clear();
        tabNodes.Clear();

        var nodes = swapper.CollectTextNodes(addon);

        // Discover List, TreeList, and DropDownList item renderers via UldManager.NodeList +
        // ComponentType across all five shop/crystallize addons (zero fragile Addon* casts).
        swapper.CollectComponentListRendererNodes(addon, nodes, listNodes);
        CollectShopHeaderAndTabNodes(swapper, addon, headerNodes, tabNodes);

        swapper.PruneToCollectedNodes(addonName);

        var allowShops = translateShops && !ShopTextPolicy.IsItemOnlyAddon(addonName);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

            var isListRow = listNodes.Contains(address);
            var isHeader = headerNodes.Contains(address);
            var isTab = tabNodes.Contains(address);

            var maxWidth = swapper.GetColumnMaxWidth(addonName, node);
            Func<string, string, bool, string>? fitCoreWithSuffix = null;
            if (!isHeader && !isTab && maxWidth >= MinListFitColumnWidth)
            {
                fitCoreWithSuffix = (head, suffix, hasDecorIcon) =>
                {
                    var totalBudget = hasDecorIcon ? Math.Max(32, maxWidth - 22) : maxWidth;
                    if (suffix.Length == 0)
                    {
                        return TextFitter.TruncateToFit(
                            head,
                            totalBudget,
                            candidate => swapper.MeasureText(node, candidate).Width);
                    }

                    // Always reserve room for trailing HQ \uE03C / Collectible \uE03D / stack
                    // suffixes so ellipsis truncation never clips the HQ badge.
                    var suffixWidth = swapper.MeasureText(node, suffix).Width;
                    var headBudget = Math.Max(24, totalBudget - suffixWidth);
                    var fittedHead = TextFitter.TruncateToFit(
                        head,
                        headBudget,
                        candidate => swapper.MeasureText(node, candidate).Width);
                    return string.Concat(fittedHead, suffix);
                };
            }

            if (!ShopTextPolicy.TryTranslateSeString(
                    rawSpan,
                    shopLookup,
                    itemOverrides,
                    shopOverrides,
                    translateItems,
                    allowShops,
                    showItemEnglish,
                    fitCoreWithSuffix,
                    out var displayKey,
                    out var translatedBytes,
                    out var isMultiLine))
            {
                continue;
            }

            NodeFitMode fitMode;
            if (isMultiLine)
            {
                fitMode = NodeFitMode.WrapMultiLine;
            }
            else if (isHeader)
            {
                fitMode = NodeFitMode.GrowSingleLine;
            }
            else if (isTab)
            {
                fitMode = NodeFitMode.PreserveLayout;
            }
            else if (isListRow)
            {
                fitMode = NodeFitMode.FitColumnEllipsis;
            }
            else
            {
                fitMode = (node->TextFlags & TextFlags.AutoAdjustNodeSize) != 0
                    ? NodeFitMode.GrowSingleLine
                    : NodeFitMode.PreserveLayout;
            }

            if (swapper.SwapUtf8(addonName, node, displayKey, translatedBytes, fitMode))
                swappedAny = true;
        }

        swapper.MarkScanned(addonName, clearDirty: true);
        return swappedAny;
    }

    private void PopulateAgentOverrides(
        string addonName,
        AtkUnitBase* addon,
        ShopLookup shopLookup,
        TranslationStore? store,
        bool translateItems,
        bool translateShops)
    {
        if (string.Equals(addonName, ShopTextPolicy.ShopAddon, StringComparison.Ordinal))
        {
            var agent = AgentShop.Instance();
            if (agent is null || !agent->IsAgentActive())
                return;

            if (agent->AddonId != 0 && addon is not null && agent->AddonId != addon->Id)
                return;

            if (translateItems)
            {
                if (agent->ItemReceive is not null && agent->ItemReceiveCount > 0)
                    CollectAgentShopItems(agent->ItemReceiveSpan, shopLookup, store);
                if (agent->ItemCost is not null && agent->ItemCostCount > 0)
                    CollectAgentShopItems(agent->ItemCostSpan, shopLookup, store);
            }

            if (translateShops && agent->ShopName.HasValue)
            {
                var shopName = SeStringNodeText.DecodeSeStringPlainText(
                    MemoryMarshal.CreateReadOnlySpanFromNullTerminated(agent->ShopName.Value));
                if (!string.IsNullOrWhiteSpace(shopName)
                    && shopLookup.TryResolveShopTextByEnglish(shopName, out var cnShop))
                {
                    _shopOverrides.TryAdd(ShopLookup.NormalizeKey(shopName), cnShop);
                }
            }
        }
        else if (string.Equals(addonName, ShopTextPolicy.InclusionShopAddon, StringComparison.Ordinal))
        {
            var agent = AgentInclusionShop.Instance();
            if (agent is null || !agent->IsAgentActive() || agent->Data is null || !agent->Data->IsShopReady)
                return;

            if (agent->AddonId != 0 && addon is not null && agent->AddonId != addon->Id)
                return;

            var data = agent->Data;
            var categories = data->Categories;
            var catCount = Math.Min((int)data->CategoryCount, categories.Length);
            for (var c = 0; c < catCount; c++)
            {
                ref var category = ref categories[c];
                if (translateShops && category.InclusionShopRowId != 0)
                {
                    var enCat = SeStringNodeText.ReadUtf8PlainText(ref category.Name);
                    if (!string.IsNullOrWhiteSpace(enCat)
                        && shopLookup.TryResolveShopTextById("InclusionShopCategory", category.InclusionShopRowId, out var cnCat))
                    {
                        _shopOverrides.TryAdd(ShopLookup.NormalizeKey(enCat), cnCat);
                    }
                }

                if (!translateItems || category.SubCategories is null)
                    continue;

                var subCount = Math.Min((int)category.SubCategoryCount, 32);
                for (var s = 0; s < subCount; s++)
                {
                    var sub = &category.SubCategories[s];
                    var items = sub->Items;
                    var itemCount = Math.Min((int)sub->ItemCount, items.Length);
                    for (var i = 0; i < itemCount; i++)
                    {
                        ref readonly var entry = ref items[i];
                        AddItemIds(entry.GiveItemId, shopLookup, store);
                        AddItemIds(entry.CostItemId, shopLookup, store);
                    }
                }
            }
        }
        else if (string.Equals(addonName, ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon, StringComparison.Ordinal))
        {
            if (!translateItems)
                return;

            var agent = AgentMiragePrismPrismBox.Instance();
            if (agent is null
                || !agent->IsAgentActive()
                || !agent->IsDataLoaded
                || agent->Data is null
                || agent->Data->IsPopulatingList)
            {
                return;
            }

            if (agent->CrystalizeAddonId != 0 && addon is not null && agent->CrystalizeAddonId != addon->Id)
                return;

            var data = agent->Data;
            var items = data->CrystallizeItems;
            var count = Math.Min((int)data->CrystallizeItemCount, items.Length);
            for (var i = 0; i < count; i++)
                AddItemIdOverride(items[i].ItemId, agentEnglishName: null, shopLookup, store);
        }
        else if (string.Equals(addonName, ShopTextPolicy.NeedGreedAddon, StringComparison.Ordinal))
        {
            if (!translateItems || addon is null)
                return;

            var needGreed = (AddonNeedGreed*)addon;
            var items = needGreed->Items;
            var count = Math.Clamp(needGreed->NumItems, 0, items.Length);
            for (var i = 0; i < count; i++)
            {
                ref readonly var entry = ref items[i];
                if (entry.ItemId == 0)
                    continue;

                string? enName = null;
                if (entry.ItemName.HasValue)
                {
                    enName = SeStringNodeText.DecodeSeStringPlainText(
                        MemoryMarshal.CreateReadOnlySpanFromNullTerminated(entry.ItemName.Value));
                }

                AddItemIdOverride(entry.ItemId, enName, shopLookup, store);
            }
        }
    }

    private void CollectAgentShopItems(
        Span<AgentShop.ShopItem> items,
        ShopLookup shopLookup,
        TranslationStore? store)
    {
        var count = Math.Min(items.Length, 512);
        for (var i = 0; i < count; i++)
        {
            ref var item = ref items[i];
            if (item.ItemId == 0)
                continue;

            var enName = SeStringNodeText.ReadUtf8PlainText(ref item.ItemName);
            AddItemIdOverride(item.ItemId, enName, shopLookup, store);
        }
    }

    private void AddItemIds(
        Span<uint> ids,
        ShopLookup shopLookup,
        TranslationStore? store)
    {
        for (var i = 0; i < ids.Length; i++)
        {
            if (ids[i] != 0)
                AddItemIdOverride(ids[i], agentEnglishName: null, shopLookup, store);
        }
    }

    private void AddItemIdOverride(
        uint rawItemId,
        string? agentEnglishName,
        ShopLookup shopLookup,
        TranslationStore? store)
    {
        if (rawItemId == 0)
            return;

        string? cnName = null;
        string? enName = null;

        if (shopLookup.TryResolveItemById(rawItemId, out var lookupCn, out var lookupEn))
        {
            cnName = lookupCn;
            enName = lookupEn;
        }
        else if (store is not null)
        {
            var (sheet, baseId) = ShopLookup.NormalizeItemId(rawItemId);
            if (baseId != 0 && store.TryGetNameById(sheet, baseId, out var storeCn))
            {
                cnName = storeCn;
                if (shopLookup.TryGetEnglishItemName(rawItemId, out var foundEn))
                    enName = foundEn;
            }
        }

        if (string.IsNullOrWhiteSpace(cnName))
            return;

        if (!string.IsNullOrWhiteSpace(enName))
            _itemOverrides.TryAdd(ShopLookup.NormalizeKey(enName), cnName);

        if (!string.IsNullOrWhiteSpace(agentEnglishName))
        {
            var (_, core, _, _) = ShopTextPolicy.SplitItemAffixes(agentEnglishName);
            var key = ShopLookup.NormalizeKey(core.Length > 0 ? core : agentEnglishName);
            if (key.Length > 0)
                _itemOverrides.TryAdd(key, cnName);
        }
    }

    internal static ulong ComputeShopAddonSignature(AtkUnitBase* addon, HashSet<nint>? visitedScratch = null)
        => ComputeAddonSignature(addon, visitedScratch);

    internal static ulong ComputeInclusionShopAddonSignature(AtkUnitBase* addon, HashSet<nint>? visitedScratch = null)
        => ComputeAddonSignature(addon, visitedScratch);

    internal static ulong ComputeGenericAddonSignature(AtkUnitBase* addon, HashSet<nint>? visitedScratch = null)
        => ComputeAddonSignature(addon, visitedScratch);

    internal static ulong ComputeCrystallizeAddonSignature(AtkUnitBase* addon, HashSet<nint>? visitedScratch = null)
        => ComputeAddonSignature(addon, visitedScratch);

    internal static ulong ComputeAddonSignature(AtkUnitBase* addon, HashSet<nint>? visitedScratch = null)
    {
        var hash = 14695981039346656037UL;
        if (addon is null)
            return hash;

        hash = MixUInt(hash, addon->AtkValuesCount);

        // Hash discovered List, TreeList, DropDownList, and RadioButton components via ComponentType
        // (zero Addon* struct casts; covers all five shop/crystallize addons).
        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
            {
                var resNode = addon->UldManager.NodeList[i];
                if (resNode is null || (ushort)resNode->Type < 1000)
                    continue;

                var component = ((AtkComponentNode*)resNode)->Component;
                if (!DrawNodeSwapper.TryGetComponentType(component, out var componentType))
                    continue;

                if (componentType == ComponentType.List)
                {
                    hash = HashComponentList(hash, (AtkComponentList*)component);
                }
                else if (componentType == ComponentType.TreeList)
                {
                    var treeList = (AtkComponentTreeList*)component;
                    hash = MixUInt(hash, treeList->ItemCount);
                    hash = HashComponentList(hash, &treeList->AtkComponentList);
                }
                else if (componentType == ComponentType.DropDownList)
                {
                    var dropDown = (AtkComponentDropDownList*)component;
                    hash = MixUInt(hash, dropDown->IsOpen ? 1u : 0u);
                    if (dropDown->Checkbox is not null)
                        hash = HashNodeText(hash, dropDown->Checkbox->ButtonTextNode);
                    hash = HashComponentList(hash, dropDown->List);
                }
                else if (componentType == ComponentType.RadioButton)
                {
                    hash = MixUInt(hash, ((AtkComponentRadioButton*)component)->Flags);
                }
            }
        }

        var visited = visitedScratch ?? [];
        visited.Clear();
        hash = HashAddonTextTree(hash, addon, visited);
        return hash;
    }

    private static ulong ComputeLiveSignature(string addonName, AtkUnitBase* addon, HashSet<nint> visitedScratch)
    {
        var hash = ComputeAddonSignature(addon, visitedScratch);

        if (string.Equals(addonName, ShopTextPolicy.ShopAddon, StringComparison.Ordinal))
        {
            var agent = AgentShop.Instance();
            if (agent is not null && agent->IsAgentActive())
            {
                hash = MixUInt(hash, (uint)agent->ItemReceiveCount);
                hash = MixUInt(hash, (uint)agent->ItemCostCount);
                hash = MixUInt(hash, (uint)agent->SelectedItemIndex);
            }

            return hash;
        }

        if (string.Equals(addonName, ShopTextPolicy.InclusionShopAddon, StringComparison.Ordinal))
        {
            var agent = AgentInclusionShop.Instance();
            if (agent is not null && agent->IsAgentActive() && agent->Data is not null)
            {
                var data = agent->Data;
                hash = MixUInt(hash, data->InclusionShopId);
                hash = MixUInt(hash, data->SelectedCategoryIndex);
                hash = MixUInt(hash, data->SelectedSubCategoryIndex);
                hash = MixUInt(hash, data->SelectedSubCategoryTab);
                hash = MixUInt(hash, data->VisibleSubCategoryCount);
                hash = MixUInt(hash, data->CategoryCount);
                hash = MixUInt(hash, data->Flags);
            }

            return hash;
        }

        if (string.Equals(addonName, ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon, StringComparison.Ordinal))
        {
            var agent = AgentMiragePrismPrismBox.Instance();
            if (agent is not null && agent->IsAgentActive() && agent->IsDataLoaded && agent->Data is not null)
            {
                var data = agent->Data;
                hash = MixUInt(hash, (uint)data->CrystallizeCategory);
                hash = MixUInt(hash, data->CrystallizeItemCount);
                hash = MixUInt(hash, data->CrystallizeTreeRowCount);
                hash = MixUInt(hash, data->CrystallizeFilterFlags);
            }

            return hash;
        }

        if (string.Equals(addonName, ShopTextPolicy.NeedGreedAddon, StringComparison.Ordinal))
        {
            if (addon is not null)
            {
                var needGreed = (AddonNeedGreed*)addon;
                hash = MixUInt(hash, (uint)needGreed->NumItems);
                hash = MixUInt(hash, (uint)needGreed->SelectedItemIndex);
            }

            var agent = AgentLoot.Instance();
            if (agent is not null && agent->IsAgentActive())
            {
                hash = MixUInt(hash, (uint)agent->NumItems);
                hash = MixUInt(hash, (uint)agent->SelectedSlotIndex);
                hash = MixUInt(hash, agent->HoveredItemId);
            }

            return hash;
        }

        return hash;
    }

    private static int IndexOfAddon(string addonName)
        => addonName switch
        {
            ShopTextPolicy.ShopAddon => 0,
            ShopTextPolicy.InclusionShopAddon => 1,
            ShopTextPolicy.ShopExchangeCurrencyAddon => 2,
            ShopTextPolicy.ShopExchangeItemAddon => 3,
            ShopTextPolicy.CollectablesShopAddon => 4,
            ShopTextPolicy.GrandCompanyExchangeAddon => 5,
            ShopTextPolicy.FreeCompanyCreditShopAddon => 6,
            ShopTextPolicy.DisposalShopAddon => 7,
            ShopTextPolicy.LotteryExchangeShopAddon => 8,
            ShopTextPolicy.FittingShopAddon => 9,
            ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon => 10,
            ShopTextPolicy.NeedGreedAddon => 11,
            _ => -1,
        };

    private ulong GetSignature(string addonName)
    {
        var idx = IndexOfAddon(addonName);
        return idx >= 0 ? _signatures[idx] : 0;
    }

    private void SetSignature(string addonName, ulong value)
    {
        var idx = IndexOfAddon(addonName);
        if (idx >= 0)
            _signatures[idx] = value;
    }

    private void ResetSignature(string addonName)
        => SetSignature(addonName, 0);

    private void ResetAllSignatures()
        => Array.Clear(_signatures);

    private static void CollectShopHeaderAndTabNodes(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        HashSet<nint> headerNodes,
        HashSet<nint> tabNodes)
    {
        if (addon is null || addon->UldManager.NodeList is null)
            return;

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var resNode = addon->UldManager.NodeList[i];
            if (resNode is null || (ushort)resNode->Type < 1000)
                continue;

            var component = ((AtkComponentNode*)resNode)->Component;
            if (!DrawNodeSwapper.TryGetComponentType(component, out var componentType))
                continue;

            if (componentType == ComponentType.DropDownList)
            {
                var dropDown = (AtkComponentDropDownList*)component;
                if (dropDown->Checkbox is not null && dropDown->Checkbox->ButtonTextNode is not null)
                {
                    swapper.AddNode(dropDown->Checkbox->ButtonTextNode);
                    headerNodes.Add((nint)dropDown->Checkbox->ButtonTextNode);
                }
            }
            else if (componentType == ComponentType.RadioButton)
            {
                var radio = (AtkComponentRadioButton*)component;
                if (radio->AtkComponentButton.ButtonTextNode is not null)
                {
                    swapper.AddNode(radio->AtkComponentButton.ButtonTextNode);
                    tabNodes.Add((nint)radio->AtkComponentButton.ButtonTextNode);
                }

                var uld = &component->UldManager;
                if (uld->NodeList is not null)
                {
                    for (var j = 0; j < uld->NodeListCount; j++)
                    {
                        var child = uld->NodeList[j];
                        if (child is not null && child->Type == NodeType.Text)
                        {
                            swapper.AddNode((AtkTextNode*)child);
                            tabNodes.Add((nint)child);
                        }
                    }
                }
            }
            else if (componentType == ComponentType.Window)
            {
                var uld = &component->UldManager;
                if (uld->NodeList is not null)
                {
                    for (var j = 0; j < uld->NodeListCount; j++)
                    {
                        var child = uld->NodeList[j];
                        if (child is not null && child->Type == NodeType.Text)
                        {
                            swapper.AddNode((AtkTextNode*)child);
                            headerNodes.Add((nint)child);
                        }
                    }
                }
            }
        }
    }

    private static ulong HashComponentList(ulong hash, AtkComponentList* list)
    {
        hash = MixUInt(hash, 0xA5);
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

        var count = Math.Min(Math.Min(list->ListLength, list->AllocatedItemRendererListLength), 64);

        for (var i = 0; i < count; i++)
        {
            var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
            if (renderer is null)
                continue;

            hash = HashNodeText(hash, renderer->ButtonTextNode);

            var uld = &renderer->AtkComponentButton.AtkComponentBase.UldManager;
            if (uld->NodeList is not null)
            {
                var limit = Math.Min((int)uld->NodeListCount, 32);
                for (var j = 0; j < limit; j++)
                {
                    var child = uld->NodeList[j];
                    if (child is not null && child->Type == NodeType.Text)
                        hash = HashNodeText(hash, (AtkTextNode*)child);
                }
            }
        }

        return hash;
    }

    private static ulong HashAddonTextTree(ulong hash, AtkUnitBase* addon, HashSet<nint> visited)
    {
        if (addon is null)
            return hash;

        var budget = 256;
        if (addon->RootNode is not null)
            hash = HashResNodeSubtree(hash, addon->RootNode, 0, ref budget, visited);

        if (addon->UldManager.NodeList is not null && budget > 0)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount && budget > 0; i++)
                hash = HashSingleNode(hash, addon->UldManager.NodeList[i], 0, ref budget, visited);
        }

        return hash;
    }

    private static ulong HashResNodeSubtree(ulong hash, AtkResNode* node, int depth, ref int budget, HashSet<nint> visited)
    {
        if (node is null || depth > 12 || budget <= 0)
            return hash;

        hash = HashSingleNode(hash, node, depth, ref budget, visited);

        var steps = 0;
        for (var current = node->NextSiblingNode;
             current is not null && current != node && budget > 0 && steps < 4096;
             current = current->NextSiblingNode, steps++)
        {
            hash = HashSingleNode(hash, current, depth, ref budget, visited);
        }

        steps = 0;
        for (var current = node->PrevSiblingNode;
             current is not null && current != node && budget > 0 && steps < 4096;
             current = current->PrevSiblingNode, steps++)
        {
            hash = HashSingleNode(hash, current, depth, ref budget, visited);
        }

        return hash;
    }

    private static ulong HashSingleNode(ulong hash, AtkResNode* node, int depth, ref int budget, HashSet<nint> visited)
    {
        if (node is null || depth > 12 || budget <= 0 || !visited.Add((nint)node))
            return hash;

        if (node->Type == NodeType.Text)
        {
            budget--;
            hash = HashNodeText(hash, (AtkTextNode*)node);
        }
        else if ((ushort)node->Type >= 1000)
        {
            var component = ((AtkComponentNode*)node)->Component;
            if (component is not null)
            {
                if (component->UldManager.RootNode is not null && budget > 0)
                    hash = HashResNodeSubtree(hash, component->UldManager.RootNode, depth + 1, ref budget, visited);

                if (component->UldManager.NodeList is not null && budget > 0)
                {
                    for (var i = 0; i < component->UldManager.NodeListCount && budget > 0; i++)
                        hash = HashSingleNode(hash, component->UldManager.NodeList[i], depth + 1, ref budget, visited);
                }
            }
        }

        if (node->ChildNode is not null && budget > 0)
            hash = HashResNodeSubtree(hash, node->ChildNode, depth + 1, ref budget, visited);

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
            if (ShopTextPolicy.RequiresPostDrawRestore(addonName))
                _addonLifecycle.UnregisterListener(AddonEvent.PostDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }

        _swapper.RestoreAll();
    }
}
