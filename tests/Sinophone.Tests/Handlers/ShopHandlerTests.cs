using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Unit and allocated unmanaged ATK-node tests for <see cref="ShopTextPolicy"/> and
/// <see cref="ShopHandler"/> across all five shop and glamour-crystallize addons (<c>Shop</c>,
/// <c>InclusionShop</c>, <c>ShopExchangeCurrency</c>, <c>ShopExchangeItem</c>, and
/// <c>MiragePrismPrismBoxCrystallize</c>).
/// </summary>
public sealed unsafe class ShopHandlerTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();
    private int _setTextCalls;
    private int _resizeCalls;

    public void Dispose()
    {
        _atk.Dispose();
    }

    [Fact]
    public void RequiresPostDrawRestore_IsTrueForAllTwelveShopCrystallizeAndLootAddons()
    {
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.ShopAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.InclusionShopAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.ShopExchangeCurrencyAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.ShopExchangeItemAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.CollectablesShopAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.GrandCompanyExchangeAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.FreeCompanyCreditShopAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.DisposalShopAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.LotteryExchangeShopAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.FittingShopAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon));
        Assert.True(ShopTextPolicy.RequiresPostDrawRestore(ShopTextPolicy.NeedGreedAddon));

        Assert.False(ShopTextPolicy.RequiresPostDrawRestore("ItemDetail"));
        Assert.False(ShopTextPolicy.RequiresPostDrawRestore("AreaMap"));
    }

    [Theory]
    [InlineData("Hi-Potion \uE03C", "", "Hi-Potion", " \uE03C", true)]
    [InlineData("Hi-Potion\uE03C", "", "Hi-Potion", "\uE03C", true)]
    [InlineData("Rarefied Ra'Kaznar Ore \uE03D", "", "Rarefied Ra'Kaznar Ore", " \uE03D", true)]
    [InlineData("Hi-Potion x99", "", "Hi-Potion", " x99", false)]
    [InlineData("Hi-Potion × 5", "", "Hi-Potion", " × 5", false)]
    [InlineData("Hi-Potion x1,000", "", "Hi-Potion", " x1,000", false)]
    [InlineData("Hi-Potion (3)", "", "Hi-Potion", " (3)", false)]
    [InlineData("Hi-Potion \uE03C x99", "", "Hi-Potion", " \uE03C x99", true)]
    [InlineData("Hi-Potion \uE03C (3)", "", "Hi-Potion", " \uE03C (3)", true)]
    [InlineData("\uE0BE Hi-Potion \uE03C", "\uE0BE ", "Hi-Potion", " \uE03C", true)]
    [InlineData("• Hi-Potion (12)", "• ", "Hi-Potion", " (12)", false)]
    [InlineData("Grade 8 Tincture (HQ)", "", "Grade 8 Tincture (HQ)", "", false)]
    public void SplitItemAffixes_PreservesHqCollectibleStackAndCountSuffixesWithExactRoundTrip(
        string input,
        string expectedPrefix,
        string expectedCore,
        string expectedSuffix,
        bool expectedHasDecor)
    {
        var (prefix, core, suffix, hasDecor) = ShopTextPolicy.SplitItemAffixes(input);
        Assert.Equal(expectedPrefix, prefix);
        Assert.Equal(expectedCore, core);
        Assert.Equal(expectedSuffix, suffix);
        Assert.Equal(expectedHasDecor, hasDecor);
        Assert.Equal(input, prefix + core + suffix);
    }

    [Fact]
    public void TryTranslateSeString_PreservesMacrosHqGlyphsIndependentGatingAndBilingualFormatting()
    {
        var lookup = CreateSampleShopLookup();

        // 1. SeString color/icon macro + HQ \uE03C + ShowEnglish=true.
        byte[] colorMacro = [0x02, 0x13, 0x02, 0xEC, 0x03];
        var rawHq = colorMacro.Concat(Encoding.UTF8.GetBytes("Hi-Potion \uE03C")).ToArray();
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            rawHq,
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: true,
            translateShops: false,
            showItemEnglish: true,
            fitCoreWithSuffix: null,
            out _,
            out var hqOut,
            out var hqMulti));
        Assert.False(hqMulti);
        Assert.True(hqOut.AsSpan(0, colorMacro.Length).SequenceEqual(colorMacro));
        Assert.Equal(
            "高級恢復藥 (Hi-Potion) \uE03C",
            new ReadOnlySeStringSpan(hqOut.AsSpan(0, hqOut.Length - 1)).ExtractText());

        // 2. Narrow column truncation preserves trailing HQ \uE03C instead of clipping it off!
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Hi-Potion \uE03C"),
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: true,
            translateShops: false,
            showItemEnglish: true,
            fitCoreWithSuffix: (head, suffix, _) =>
            {
                var fitted = TextFitter.TruncateToFit(head, 80, s => s.Length * 12);
                return string.Concat(fitted, suffix);
            },
            out _,
            out var narrowOut,
            out _));
        Assert.Equal("高級恢復藥 \uE03C", Encoding.UTF8.GetString(narrowOut, 0, narrowOut.Length - 1));

        // 3. Independent gating: Shops only translates headers/categories (never items, never bilingual).
        Assert.False(ShopTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Hi-Potion \uE03C"),
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: false,
            translateShops: true,
            showItemEnglish: true,
            fitCoreWithSuffix: null,
            out _,
            out _,
            out _));
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Purchase Weapons"),
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: false,
            translateShops: true,
            showItemEnglish: true,
            fitCoreWithSuffix: null,
            out _,
            out var shopOnlyOut,
            out _));
        Assert.Equal("購買武器", Encoding.UTF8.GetString(shopOnlyOut, 0, shopOnlyOut.Length - 1));

        // 4. Independent gating: Items only does not translate shop titles.
        Assert.False(ShopTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Purchase Weapons"),
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: true,
            translateShops: false,
            showItemEnglish: false,
            fitCoreWithSuffix: null,
            out _,
            out _,
            out _));

        // 5. Numeric gil prices / quantities are never touched.
        Assert.False(ShopTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("1,250"),
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: true,
            translateShops: true,
            showItemEnglish: false,
            fitCoreWithSuffix: null,
            out _,
            out _,
            out _));
    }

    [Fact]
    public void Shop_AllocatedAtkNodes_SwapsPreDrawRestoresExactHqPostDrawKeepsStableSignatureAndLeavesEnglishOnRefresh()
    {
        var lookup = CreateSampleShopLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonShop>();
        var root = Alloc<AtkResNode>();
        root->Width = 420;
        addon->AtkUnitBase.RootNode = root;
        addon->AtkUnitBase.IsVisible = true;

        var shopTitleNode = AllocTextNode("Purchase Weapons", width: 220, height: 22, parent: root);
        var gilPriceNode = AllocTextNode("1,250", width: 80, height: 20, parent: root);
        root->ChildNode = (AtkResNode*)shopTitleNode;
        shopTitleNode->AtkResNode.NextSiblingNode = (AtkResNode*)gilPriceNode;

        var buyItem0 = AllocTextNode("Hi-Potion \uE03C", width: 220, height: 22, parent: root);
        var buyItem1 = AllocTextNode("Rarefied Ra'Kaznar Ore \uE03D x5", width: 240, height: 22, parent: root);
        var buybackItem0 = AllocTextNode("Aetherial Sword (3)", width: 220, height: 22, parent: root);

        var buyList = AllocComponentList([buyItem0, buyItem1]);
        var buybackList = AllocComponentList([buybackItem0]);
        var buyListNode = WrapComponentNode(&buyList->AtkComponentBase, ComponentType.List);
        var buybackListNode = WrapComponentNode(&buybackList->AtkComponentBase, ComponentType.List);
        var shopNodeList = (AtkResNode**)AllocArray<nint>(2);
        shopNodeList[0] = &buyListNode->AtkResNode;
        shopNodeList[1] = &buybackListNode->AtkResNode;
        addon->AtkUnitBase.UldManager.NodeList = shopNodeList;
        addon->AtkUnitBase.UldManager.NodeListCount = 2;

        // Deliberately poison AddonShop* raw fields to prove ShopHandler never casts (AddonShop*).
        addon->BuyList = (AtkComponentList*)gilPriceNode;
        addon->BuybackList = (AtkComponentList*)gilPriceNode;

        var itemOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Aetherial Sword"] = "以太長劍",
        };

        // 1. Capture English signature BEFORE swap (matches live TranslateAddon ordering).
        var englishSig = ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase);

        var swapped = ShopHandler.TranslateAddonCore(
            swapper,
            ShopTextPolicy.ShopAddon,
            &addon->AtkUnitBase,
            lookup,
            translateItems: true,
            translateShops: true,
            showItemEnglish: false,
            itemOverrides: itemOverrides);

        Assert.True(swapped);
        Assert.Equal("購買武器", ReadNodeText(shopTitleNode));
        Assert.Equal("高級恢復藥 \uE03C", ReadNodeText(buyItem0));
        Assert.Equal("收藏用拉札罕礦 \uE03D x5", ReadNodeText(buyItem1));
        Assert.Equal("以太長劍 (3)", ReadNodeText(buybackItem0));
        Assert.Equal("1,250", ReadNodeText(gilPriceNode));
        Assert.NotEqual(englishSig, ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase));

        var resizeCallsAfterInitial = _resizeCalls;

        // 2. PostDraw MUST restore exact English + \uE03C / \uE03D bytes and match pre-swap signature.
        swapper.RestoreAfterDraw(ShopTextPolicy.ShopAddon, &addon->AtkUnitBase);
        Assert.Equal("Purchase Weapons", ReadNodeText(shopTitleNode));
        Assert.Equal("Hi-Potion \uE03C", ReadNodeText(buyItem0));
        Assert.Equal("Rarefied Ra'Kaznar Ore \uE03D x5", ReadNodeText(buyItem1));
        Assert.Equal("Aetherial Sword (3)", ReadNodeText(buybackItem0));
        Assert.Equal((ushort)220, buyItem0->Width);
        Assert.Equal(englishSig, ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase));

        // 3. Steady frames: PreDraw -> PostDraw -> PreDraw stays signature-stable with ZERO rescan & ZERO ResizeNode calls.
        for (var frame = 0; frame < 3; frame++)
        {
            Assert.Equal(englishSig, ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase));
            Assert.False(swapper.IsDirty(ShopTextPolicy.ShopAddon));
            Assert.False(swapper.ApplyForDraw(ShopTextPolicy.ShopAddon, &addon->AtkUnitBase));
            Assert.Equal("高級恢復藥 \uE03C", ReadNodeText(buyItem0));
            Assert.Equal("購買武器", ReadNodeText(shopTitleNode));

            swapper.RestoreAfterDraw(ShopTextPolicy.ShopAddon, &addon->AtkUnitBase);
            Assert.Equal("Hi-Potion \uE03C", ReadNodeText(buyItem0));
            Assert.Equal("Purchase Weapons", ReadNodeText(shopTitleNode));
        }

        Assert.Equal(resizeCallsAfterInitial, _resizeCalls);

        // Scrolling BuyList invalidates the signature so the next PreDraw rescans.
        buyList->ScrollOffset = 3;
        Assert.NotEqual(englishSig, ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase));
        buyList->ScrollOffset = 0;
        Assert.Equal(englishSig, ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase));

        // 4. Refresh() MUST leave English intact (never translate between frames).
        swapper.ApplyForDraw(ShopTextPolicy.ShopAddon, &addon->AtkUnitBase);
        Assert.Equal("高級恢復藥 \uE03C", ReadNodeText(buyItem0));

        Assert.False(ShopHandler.RefreshAddonCore(swapper, ShopTextPolicy.ShopAddon, &addon->AtkUnitBase));
        Assert.True(swapper.IsDirty(ShopTextPolicy.ShopAddon));
        Assert.Equal("Purchase Weapons", ReadNodeText(shopTitleNode));
        Assert.Equal("Hi-Potion \uE03C", ReadNodeText(buyItem0));
        Assert.Equal("Rarefied Ra'Kaznar Ore \uE03D x5", ReadNodeText(buyItem1));
    }

    [Fact]
    public void InclusionShop_AllocatedAtkNodes_RespectsIndependentGatingPreservesHqAndRestoresOnPostDraw()
    {
        var lookup = CreateSampleShopLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonInclusionShop>();
        var root = Alloc<AtkResNode>();
        root->Width = 420;
        addon->AtkUnitBase.RootNode = root;
        addon->AtkUnitBase.IsVisible = true;

        var categoryNode = AllocTextNode("Crafters' Scrip Exchange", width: 220, height: 22, parent: root);
        var itemNode = AllocTextNode("Hi-Potion \uE03C", width: 130, height: 22, parent: root);
        var currencyNode = AllocTextNode("Allagan Tomestone of Aesthetics", width: 260, height: 20, parent: root);
        root->ChildNode = (AtkResNode*)categoryNode;
        categoryNode->AtkResNode.NextSiblingNode = (AtkResNode*)itemNode;
        itemNode->AtkResNode.NextSiblingNode = (AtkResNode*)currencyNode;

        var englishSig = ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase);

        // Both Items (ShowEnglish=true) and Shops enabled; narrow column keeps \uE03C while dropping English.
        Assert.True(ShopHandler.TranslateAddonCore(
            swapper,
            ShopTextPolicy.InclusionShopAddon,
            &addon->AtkUnitBase,
            lookup,
            translateItems: true,
            translateShops: true,
            showItemEnglish: true));
        Assert.Equal("能工巧匠票據交易", ReadNodeText(categoryNode));
        Assert.Equal("高級恢復藥 \uE03C", ReadNodeText(itemNode));
        Assert.Contains("亞拉戈美學神典石", ReadNodeText(currencyNode));

        var resizeAfterInitial = _resizeCalls;
        swapper.RestoreAfterDraw(ShopTextPolicy.InclusionShopAddon, &addon->AtkUnitBase);
        Assert.Equal("Crafters' Scrip Exchange", ReadNodeText(categoryNode));
        Assert.Equal("Hi-Potion \uE03C", ReadNodeText(itemNode));
        Assert.Equal("Allagan Tomestone of Aesthetics", ReadNodeText(currencyNode));
        Assert.Equal(englishSig, ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase));

        Assert.False(swapper.ApplyForDraw(ShopTextPolicy.InclusionShopAddon, &addon->AtkUnitBase));
        Assert.Equal("高級恢復藥 \uE03C", ReadNodeText(itemNode));
        Assert.Equal(resizeAfterInitial, _resizeCalls);

        Assert.False(ShopHandler.RefreshAddonCore(swapper, ShopTextPolicy.InclusionShopAddon, &addon->AtkUnitBase));
        Assert.Equal("Hi-Potion \uE03C", ReadNodeText(itemNode));
        Assert.Equal("Crafters' Scrip Exchange", ReadNodeText(categoryNode));
    }

    [Fact]
    public void ShopExchangeCurrencyAndShopExchangeItem_AllocatedAtkNodes_TranslateDynamicallyRestorePostDrawAndKeepStableSignature()
    {
        var lookup = CreateSampleShopLookup();
        var swapper = CreateSwapper();

        foreach (var addonName in new[] { ShopTextPolicy.ShopExchangeCurrencyAddon, ShopTextPolicy.ShopExchangeItemAddon })
        {
            var addon = Alloc<AtkUnitBase>();
            var root = Alloc<AtkResNode>();
            root->Width = 420;
            addon->RootNode = root;
            addon->IsVisible = true;

            var headerNode = AllocTextNode("Allagan Tomestone Exchange", width: 240, height: 22, parent: root);
            var rewardNode = AllocTextNode("Hi-Potion \uE03C x99", width: 240, height: 22, parent: root);
            var costNode = AllocTextNode("Allagan Tomestone of Aesthetics", width: 260, height: 20, parent: root);
            var priceNode = AllocTextNode("450", width: 60, height: 20, parent: root);

            root->ChildNode = (AtkResNode*)headerNode;
            headerNode->AtkResNode.NextSiblingNode = (AtkResNode*)rewardNode;
            rewardNode->AtkResNode.NextSiblingNode = (AtkResNode*)costNode;
            costNode->AtkResNode.NextSiblingNode = (AtkResNode*)priceNode;

            var englishSig = ShopHandler.ComputeAddonSignature(addon);

            Assert.True(ShopHandler.TranslateAddonCore(
                swapper,
                addonName,
                addon,
                lookup,
                translateItems: true,
                translateShops: true,
                showItemEnglish: false));
            Assert.Equal("亞拉戈神典石交換", ReadNodeText(headerNode));
            Assert.Equal("高級恢復藥 \uE03C x99", ReadNodeText(rewardNode));
            Assert.Equal("亞拉戈美學神典石", ReadNodeText(costNode));
            Assert.Equal("450", ReadNodeText(priceNode));

            var resizeAfterInitial = _resizeCalls;

            swapper.RestoreAfterDraw(addonName, addon);
            Assert.Equal("Allagan Tomestone Exchange", ReadNodeText(headerNode));
            Assert.Equal("Hi-Potion \uE03C x99", ReadNodeText(rewardNode));
            Assert.Equal("Allagan Tomestone of Aesthetics", ReadNodeText(costNode));
            Assert.Equal(englishSig, ShopHandler.ComputeAddonSignature(addon));

            // Subsequent frame re-applies via ApplyForDraw with zero rescan & zero ResizeNode.
            Assert.False(swapper.IsDirty(addonName));
            Assert.False(swapper.ApplyForDraw(addonName, addon));
            Assert.Equal("高級恢復藥 \uE03C x99", ReadNodeText(rewardNode));
            Assert.Equal(resizeAfterInitial, _resizeCalls);

            // Refresh leaves exact English intact.
            Assert.False(ShopHandler.RefreshAddonCore(swapper, addonName, addon));
            Assert.Equal("Hi-Potion \uE03C x99", ReadNodeText(rewardNode));
            Assert.Equal("Allagan Tomestone Exchange", ReadNodeText(headerNode));
        }
    }

    [Fact]
    public void MiragePrismPrismBoxCrystallize_AllocatedAtkNodes_TranslatesItemsOnlyPreservesHqAndRestoresPostDraw()
    {
        var lookup = CreateSampleShopLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonMiragePrismPrismBoxCrystallize>();
        var root = Alloc<AtkResNode>();
        root->Width = 420;
        addon->AtkUnitBase.RootNode = root;
        addon->AtkUnitBase.IsVisible = true;

        // Even if a shop title string appears in the addon, MiragePrismPrismBoxCrystallize must NEVER translate Shops.
        var nonShopLabel = AllocTextNode("Purchase Weapons", width: 220, height: 22, parent: root);
        root->ChildNode = (AtkResNode*)nonShopLabel;

        var row0 = AllocTextNode("Hi-Potion \uE03C", width: 260, height: 22, parent: root);
        var row1 = AllocTextNode("Aetherial Sword", width: 260, height: 22, parent: root);
        var treeList = Alloc<AtkComponentTreeList>();
        PopulateComponentList(&treeList->AtkComponentList, [row0, row1]);
        var treeNode = WrapComponentNode(&treeList->AtkComponentList.AtkComponentBase, ComponentType.TreeList);
        var crystNodeList = (AtkResNode**)AllocArray<nint>(1);
        crystNodeList[0] = &treeNode->AtkResNode;
        addon->AtkUnitBase.UldManager.NodeList = crystNodeList;
        addon->AtkUnitBase.UldManager.NodeListCount = 1;

        // Deliberately poison AddonMiragePrismPrismBoxCrystallize.ItemTreeList to prove zero raw cast reliance.
        addon->ItemTreeList = (AtkComponentTreeList*)nonShopLabel;

        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Aetherial Sword"] = "以太長劍",
        };

        var englishSig = ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase);

        Assert.True(ShopHandler.TranslateAddonCore(
            swapper,
            ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon,
            &addon->AtkUnitBase,
            lookup,
            translateItems: true,
            translateShops: true,
            showItemEnglish: true,
            itemOverrides: overrides));
        Assert.Equal("Purchase Weapons", ReadNodeText(nonShopLabel));
        Assert.Equal("高級恢復藥 (Hi-Potion) \uE03C", ReadNodeText(row0));
        Assert.Equal("以太長劍 (Aetherial Sword)", ReadNodeText(row1));

        var resizeAfterInitial = _resizeCalls;

        // PostDraw restores exact original English + \uE03C for PandorasBox (DisableKnownGlam) & PennyPincher.
        swapper.RestoreAfterDraw(ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon, &addon->AtkUnitBase);
        Assert.Equal("Hi-Potion \uE03C", ReadNodeText(row0));
        Assert.Equal("Aetherial Sword", ReadNodeText(row1));
        Assert.Equal(englishSig, ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase));

        Assert.False(swapper.ApplyForDraw(ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon, &addon->AtkUnitBase));
        Assert.Equal("高級恢復藥 (Hi-Potion) \uE03C", ReadNodeText(row0));
        Assert.Equal(resizeAfterInitial, _resizeCalls);

        swapper.RestoreAfterDraw(ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon, &addon->AtkUnitBase);
        Assert.Equal("Hi-Potion \uE03C", ReadNodeText(row0));

        // Scroll invalidates signature.
        treeList->AtkComponentList.ScrollOffset = 4;
        Assert.NotEqual(englishSig, ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase));
        treeList->AtkComponentList.ScrollOffset = 0;
        Assert.Equal(englishSig, ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase));

        // Refresh clears and leaves English intact.
        Assert.False(ShopHandler.RefreshAddonCore(swapper, ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon, &addon->AtkUnitBase));
        Assert.True(swapper.IsDirty(ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon));
        Assert.Equal("Hi-Potion \uE03C", ReadNodeText(row0));
        Assert.Equal("Aetherial Sword", ReadNodeText(row1));
    }

    [Fact]
    public void SixExpandedShopAddons_AllocatedAtkNodes_TranslateAndRestorePostDrawWithStableSignature()
    {
        var lookup = CreateSampleShopLookup();
        var swapper = CreateSwapper();

        string[] expandedShopAddons =
        [
            ShopTextPolicy.CollectablesShopAddon,
            ShopTextPolicy.GrandCompanyExchangeAddon,
            ShopTextPolicy.FreeCompanyCreditShopAddon,
            ShopTextPolicy.DisposalShopAddon,
            ShopTextPolicy.LotteryExchangeShopAddon,
            ShopTextPolicy.FittingShopAddon,
        ];

        foreach (var addonName in expandedShopAddons)
        {
            var addon = Alloc<AtkUnitBase>();
            var root = Alloc<AtkResNode>();
            root->Width = 420;
            addon->RootNode = root;
            addon->IsVisible = true;

            var headerNode = AllocTextNode("Allagan Tomestone Exchange", width: 240, height: 22, parent: root);
            var itemRow = AllocTextNode("Rarefied Ra'Kaznar Ore \uE03D x5", width: 260, height: 22, parent: root);
            var hqRow = AllocTextNode("Hi-Potion \uE03C", width: 220, height: 22, parent: root);
            var priceNode = AllocTextNode("1,500", width: 60, height: 20, parent: root);

            root->ChildNode = (AtkResNode*)headerNode;
            headerNode->AtkResNode.NextSiblingNode = (AtkResNode*)priceNode;

            var list = AllocComponentList([itemRow, hqRow]);
            var listNode = WrapComponentNode(&list->AtkComponentBase, ComponentType.List);
            var nodeList = (AtkResNode**)AllocArray<nint>(1);
            nodeList[0] = &listNode->AtkResNode;
            addon->UldManager.NodeList = nodeList;
            addon->UldManager.NodeListCount = 1;

            var englishSig = ShopHandler.ComputeAddonSignature(addon);

            Assert.True(ShopHandler.TranslateAddonCore(
                swapper,
                addonName,
                addon,
                lookup,
                translateItems: true,
                translateShops: true,
                showItemEnglish: false));
            Assert.Equal("亞拉戈神典石交換", ReadNodeText(headerNode));
            Assert.Equal("收藏用拉札罕礦 \uE03D x5", ReadNodeText(itemRow));
            Assert.Equal("高級恢復藥 \uE03C", ReadNodeText(hqRow));
            Assert.Equal("1,500", ReadNodeText(priceNode));

            var resizeAfterInitial = _resizeCalls;

            // Mandatory PostDraw restore returns exact English + HQ/Collectible/stack suffixes.
            swapper.RestoreAfterDraw(addonName, addon);
            Assert.Equal("Allagan Tomestone Exchange", ReadNodeText(headerNode));
            Assert.Equal("Rarefied Ra'Kaznar Ore \uE03D x5", ReadNodeText(itemRow));
            Assert.Equal("Hi-Potion \uE03C", ReadNodeText(hqRow));
            Assert.Equal(englishSig, ShopHandler.ComputeAddonSignature(addon));

            // Steady frame stays on ApplyForDraw with zero rescan/resize.
            Assert.False(swapper.IsDirty(addonName));
            Assert.False(swapper.ApplyForDraw(addonName, addon));
            Assert.Equal("高級恢復藥 \uE03C", ReadNodeText(hqRow));
            Assert.Equal(resizeAfterInitial, _resizeCalls);

            // Refresh clears swaps and leaves exact English intact.
            Assert.False(ShopHandler.RefreshAddonCore(swapper, addonName, addon));
            Assert.Equal("Hi-Potion \uE03C", ReadNodeText(hqRow));
            Assert.Equal("Allagan Tomestone Exchange", ReadNodeText(headerNode));
        }
    }

    [Fact]
    public void NeedGreed_AllocatedAtkNodes_TranslatesItemsOnlyPreservesHqAndStackAndRestoresPostDraw()
    {
        var lookup = CreateSampleShopLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonNeedGreed>();
        var root = Alloc<AtkResNode>();
        root->Width = 460;
        addon->AtkUnitBase.RootNode = root;
        addon->AtkUnitBase.IsVisible = true;

        // Even if a shop title string appears in NeedGreed, it must NEVER translate Shops.
        var nonShopLabel = AllocTextNode("Purchase Weapons", width: 220, height: 22, parent: root);
        var lootHq = AllocTextNode("Hi-Potion \uE03C", width: 260, height: 22, parent: root);
        var lootStack = AllocTextNode("Rarefied Ra'Kaznar Ore \uE03D x5", width: 380, height: 22, parent: root);
        var lootOverride = AllocTextNode("Aetherial Sword (3)", width: 260, height: 22, parent: root);
        root->ChildNode = (AtkResNode*)nonShopLabel;

        var list = AllocComponentList([lootHq, lootStack, lootOverride]);
        var listNode = WrapComponentNode(&list->AtkComponentBase, ComponentType.List);
        var nodeList = (AtkResNode**)AllocArray<nint>(1);
        nodeList[0] = &listNode->AtkResNode;
        addon->AtkUnitBase.UldManager.NodeList = nodeList;
        addon->AtkUnitBase.UldManager.NodeListCount = 1;

        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Aetherial Sword"] = "以太長劍",
        };

        var englishSig = ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase);

        Assert.True(ShopHandler.TranslateAddonCore(
            swapper,
            ShopTextPolicy.NeedGreedAddon,
            &addon->AtkUnitBase,
            lookup,
            translateItems: true,
            translateShops: true,
            showItemEnglish: true,
            itemOverrides: overrides));
        Assert.Equal("Purchase Weapons", ReadNodeText(nonShopLabel));
        Assert.Equal("高級恢復藥 (Hi-Potion) \uE03C", ReadNodeText(lootHq));
        Assert.Equal("收藏用拉札罕礦 (Rarefied Ra'Kaznar Ore) \uE03D x5", ReadNodeText(lootStack));
        Assert.Equal("以太長劍 (Aetherial Sword) (3)", ReadNodeText(lootOverride));

        var resizeAfterInitial = _resizeCalls;

        // Mandatory PostDraw restore keeps exact original English + HQ/stack bytes for LazyLoot/AutoLoot/PandorasBox.
        swapper.RestoreAfterDraw(ShopTextPolicy.NeedGreedAddon, &addon->AtkUnitBase);
        Assert.Equal("Hi-Potion \uE03C", ReadNodeText(lootHq));
        Assert.Equal("Rarefied Ra'Kaznar Ore \uE03D x5", ReadNodeText(lootStack));
        Assert.Equal("Aetherial Sword (3)", ReadNodeText(lootOverride));
        Assert.Equal(englishSig, ShopHandler.ComputeAddonSignature(&addon->AtkUnitBase));

        Assert.False(swapper.ApplyForDraw(ShopTextPolicy.NeedGreedAddon, &addon->AtkUnitBase));
        Assert.Equal("高級恢復藥 (Hi-Potion) \uE03C", ReadNodeText(lootHq));
        Assert.Equal(resizeAfterInitial, _resizeCalls);

        Assert.False(ShopHandler.RefreshAddonCore(swapper, ShopTextPolicy.NeedGreedAddon, &addon->AtkUnitBase));
        Assert.True(swapper.IsDirty(ShopTextPolicy.NeedGreedAddon));
        Assert.Equal("Hi-Potion \uE03C", ReadNodeText(lootHq));
        Assert.Equal("Rarefied Ra'Kaznar Ore \uE03D x5", ReadNodeText(lootStack));
        Assert.Equal("Aetherial Sword (3)", ReadNodeText(lootOverride));
    }

    [Fact]
    public void TryTranslateSeString_WholeSeStringReconstructsHyphenNbspItalicMultiLineWelcomeAndIcon2()
    {
        var lookup = CreateSampleShopLookup();
        byte[] colorPrefix = [0x02, (byte)MacroCode.ColorType, 0x03, 0xF4, 0x01, 0x03];
        byte[] colorSuffix = [0x02, (byte)MacroCode.ColorType, 0x01, 0x03];
        byte[] hyphenMacro = [0x02, (byte)MacroCode.Hyphen, 0x01, 0x03];
        byte[] nbspMacro = [0x02, (byte)MacroCode.NonBreakingSpace, 0x01, 0x03];
        byte[] newLineMacro = [0x02, (byte)MacroCode.NewLine, 0x01, 0x03];
        byte[] icon2Macro = [0x02, (byte)MacroCode.Icon2, 0x02, 0x59, 0x03];
        byte[] italicOn = [0x02, (byte)MacroCode.Italic, 0x02, 0x02, 0x03];
        byte[] italicOff = [0x02, (byte)MacroCode.Italic, 0x02, 0x01, 0x03];

        // 1. Binary Hyphen inside "Hi<Hyphen>Potion \uE03C" matches as whole item (NOT "Hi-治療藥") and preserves color envelope!
        var hyphenItem = colorPrefix
            .Concat(Encoding.UTF8.GetBytes("Hi"))
            .Concat(hyphenMacro)
            .Concat(Encoding.UTF8.GetBytes("Potion \uE03C"))
            .Concat(colorSuffix)
            .ToArray();
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            hyphenItem,
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: true,
            translateShops: false,
            showItemEnglish: false,
            fitCoreWithSuffix: null,
            out _,
            out var hyphenOut,
            out var hyphenMulti));
        Assert.False(hyphenMulti);
        Assert.True(hyphenOut.AsSpan(0, colorPrefix.Length).SequenceEqual(colorPrefix));
        Assert.True(hyphenOut.AsSpan(hyphenOut.Length - 1 - colorSuffix.Length, colorSuffix.Length).SequenceEqual(colorSuffix));
        Assert.Equal("高級恢復藥 \uE03C", SeStringNodeText.DecodeSeStringPlainText(hyphenOut.AsSpan(0, hyphenOut.Length - 1)));

        // 2. Binary NonBreakingSpace + Icon2 decor budget flag.
        var nbspIcon2Item = icon2Macro
            .Concat(Encoding.UTF8.GetBytes("Allagan"))
            .Concat(nbspMacro)
            .Concat(Encoding.UTF8.GetBytes("Tomestone of Aesthetics"))
            .ToArray();
        bool? sawDecor = null;
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            nbspIcon2Item,
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: true,
            translateShops: false,
            showItemEnglish: false,
            fitCoreWithSuffix: (head, suffix, hasDecor) => { sawDecor = hasDecor; return string.Concat(head, suffix); },
            out _,
            out var icon2Out,
            out _));
        Assert.True(sawDecor);
        Assert.Equal("亞拉戈美學神典石", SeStringNodeText.DecodeSeStringPlainText(icon2Out.AsSpan(0, icon2Out.Length - 1)));

        // 3. Multi-line InclusionShopWelcomText with MacroCode.NewLine translates as whole string and writes binary 02 10 01 03!
        var welcomeBytes = Encoding.UTF8.GetBytes("Welcome!")
            .Concat(newLineMacro)
            .Concat(Encoding.UTF8.GetBytes("Select an item to exchange."))
            .ToArray();
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            welcomeBytes,
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: false,
            translateShops: true,
            showItemEnglish: false,
            fitCoreWithSuffix: null,
            out _,
            out var welcomeOut,
            out var welcomeMulti));
        Assert.True(welcomeMulti);
        var welcomeSpan = welcomeOut.AsSpan(0, welcomeOut.Length - 1);
        Assert.DoesNotContain((byte)'\n', welcomeSpan.ToArray());
        Assert.True(welcomeSpan.IndexOf(newLineMacro) >= 0);
        Assert.Equal("歡迎光臨！\n請選擇要交換的道具。", SeStringNodeText.DecodeSeStringPlainText(welcomeSpan));

        // 4. Mid-phrase Italic drops orphan closing Italic(0).
        var italicShop = Encoding.UTF8.GetBytes("Purchase ")
            .Concat(italicOn)
            .Concat(Encoding.UTF8.GetBytes("Weapons"))
            .Concat(italicOff)
            .ToArray();
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            italicShop,
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: false,
            translateShops: true,
            showItemEnglish: false,
            fitCoreWithSuffix: null,
            out _,
            out var italicOut,
            out _));
        var italicOutSpan = new ReadOnlySeStringSpan(italicOut.AsSpan(0, italicOut.Length - 1));
        Assert.Equal("購買武器", italicOutSpan.ExtractText());
        Assert.DoesNotContain("<italic", italicOutSpan.ToMacroString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ShopHandler_WalksPrevSiblingAndComponentRootInSignature_AndKeepsHeadersAndTabsOffEllipsis()
    {
        var lookup = CreateSampleShopLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 420;
        addon->RootNode = root;
        addon->IsVisible = true;

        // Live FFXIV ULD links siblings backwards via PrevSiblingNode (NextSiblingNode == null).
        var headChild = AllocTextNode("1,250", width: 60, height: 20, parent: root);
        var prevSiblingItem = AllocTextNode("Hi-Potion \uE03C", width: 220, height: 22, parent: root);
        root->ChildNode = (AtkResNode*)headChild;
        headChild->AtkResNode.PrevSiblingNode = (AtkResNode*)prevSiblingItem;

        // Narrow DropDownList header (width 64 < 80) + dropdown list row + RadioButton tab (width 60 < 80).
        var dropdownHeaderNode = AllocTextNode("Crafters' Scrip Exchange", width: 64, height: 20, flags: TextFlags.Edge);
        var dropdownCheckbox = Alloc<AtkComponentCheckBox>();
        dropdownCheckbox->ButtonTextNode = dropdownHeaderNode;
        var dropdownRowNode = AllocTextNode("Allagan Tomestone Exchange", width: 220, height: 22);
        var dropdownList = AllocComponentList([dropdownRowNode]);
        var dropDown = Alloc<AtkComponentDropDownList>();
        dropDown->Checkbox = dropdownCheckbox;
        dropDown->List = dropdownList;

        var tabNode = AllocTextNode("Purchase Weapons", width: 60, height: 20, flags: TextFlags.Edge);
        var radio = Alloc<AtkComponentRadioButton>();
        radio->AtkComponentButton.ButtonTextNode = tabNode;

        // Component with internal UldManager.RootNode (no NodeList entries) for signature test.
        var nestedComp = Alloc<AtkComponentBase>();
        var nestedInternalNode = AllocTextNode("Allagan Tomestone of Aesthetics", width: 260, height: 20);
        nestedComp->UldManager.RootNode = (AtkResNode*)nestedInternalNode;

        var dropDownCompNode = WrapComponentNode(&dropDown->AtkComponentBase, ComponentType.DropDownList);
        var radioCompNode = WrapComponentNode(&radio->AtkComponentButton.AtkComponentBase, ComponentType.RadioButton);
        var nestedCompNode = WrapComponentNode(nestedComp, ComponentType.Base);

        var nodeList = (AtkResNode**)AllocArray<nint>(3);
        nodeList[0] = &dropDownCompNode->AtkResNode;
        nodeList[1] = &radioCompNode->AtkResNode;
        nodeList[2] = &nestedCompNode->AtkResNode;
        addon->UldManager.NodeList = nodeList;
        addon->UldManager.NodeListCount = 3;

        var sigBefore = ShopHandler.ComputeAddonSignature(addon);

        // Mutating PrevSiblingNode child, component->UldManager.RootNode child, DropDown.IsOpen, or RadioButton.Flags MUST change signature!
        WriteRawNodeText(prevSiblingItem, DrawNodeSwapper.ToNullTerminatedUtf8("Allagan Tomestone of Aesthetics"));
        Assert.NotEqual(sigBefore, ShopHandler.ComputeAddonSignature(addon));
        WriteRawNodeText(prevSiblingItem, DrawNodeSwapper.ToNullTerminatedUtf8("Hi-Potion \uE03C"));
        Assert.Equal(sigBefore, ShopHandler.ComputeAddonSignature(addon));

        WriteRawNodeText(nestedInternalNode, DrawNodeSwapper.ToNullTerminatedUtf8("Hi-Potion"));
        Assert.NotEqual(sigBefore, ShopHandler.ComputeAddonSignature(addon));
        WriteRawNodeText(nestedInternalNode, DrawNodeSwapper.ToNullTerminatedUtf8("Allagan Tomestone of Aesthetics"));
        Assert.Equal(sigBefore, ShopHandler.ComputeAddonSignature(addon));

        dropDown->IsOpen = true;
        Assert.NotEqual(sigBefore, ShopHandler.ComputeAddonSignature(addon));
        dropDown->IsOpen = false;
        Assert.Equal(sigBefore, ShopHandler.ComputeAddonSignature(addon));

        radio->Flags = 1;
        Assert.NotEqual(sigBefore, ShopHandler.ComputeAddonSignature(addon));
        radio->Flags = 0;
        Assert.Equal(sigBefore, ShopHandler.ComputeAddonSignature(addon));

        // Translate InclusionShop: dropdown header (GrowSingleLine) and radio tab (PreserveLayout) MUST NOT get Ellipsis
        // or aggressive narrow truncation (< 80px), while dropdown list row translates via ComponentType discovery!
        Assert.True(ShopHandler.TranslateAddonCore(
            swapper,
            ShopTextPolicy.InclusionShopAddon,
            addon,
            lookup,
            translateItems: true,
            translateShops: true,
            showItemEnglish: false));

        Assert.Equal("能工巧匠票據交易", ReadNodeText(dropdownHeaderNode));
        Assert.Equal(TextFlags.None, dropdownHeaderNode->TextFlags & TextFlags.Ellipsis);
        Assert.Equal("購買武器", ReadNodeText(tabNode));
        Assert.Equal(TextFlags.None, tabNode->TextFlags & TextFlags.Ellipsis);
        Assert.Equal("亞拉戈神典石交換", ReadNodeText(dropdownRowNode));
        Assert.Equal("高級恢復藥 \uE03C", ReadNodeText(prevSiblingItem));
        Assert.Equal("亞拉戈美學神典石", ReadNodeText(nestedInternalNode));

        // Cyclic sibling chains MUST terminate cleanly in ComputeAddonSignature.
        prevSiblingItem->AtkResNode.PrevSiblingNode = (AtkResNode*)headChild;
        headChild->AtkResNode.NextSiblingNode = (AtkResNode*)prevSiblingItem;
        prevSiblingItem->AtkResNode.NextSiblingNode = (AtkResNode*)headChild;
        Assert.NotEqual(0UL, ShopHandler.ComputeAddonSignature(addon));
    }

    [Fact]
    public void TryTranslateSeString_HandlesWrappedHyphensSoftHyphensOverridesAndCleanBilingualEnglish()
    {
        var lookup = CreateSampleShopLookup();
        var itemOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Neo-Ishgardian Cap"] = "新伊修加德帽",
        };
        var shopOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Disciples of War"] = "戰鬥精英",
        };

        // 1. Wrapped intra-word dash item resolves via ShopLookup and ShowEnglish=true strips \r cleanly.
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Hi-\rPotion \uE03C"),
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: true,
            translateShops: false,
            showItemEnglish: true,
            fitCoreWithSuffix: null,
            out _,
            out var dashOut,
            out _));
        var dashSpan = dashOut.AsSpan(0, dashOut.Length - 1);
        Assert.Equal("高級恢復藥 (Hi-Potion) \uE03C", SeStringNodeText.DecodeSeStringPlainText(dashSpan));
        Assert.True(dashSpan.IndexOf(new byte[] { 0x02, (byte)MacroCode.NewLine, 0x01, 0x03 }) < 0);

        // 2. Multi-line wrapped item with ShowEnglish=true normalizes \r out of bilingual suffix (no embedded NewLine).
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Allagan Tomestone of\rAesthetics"),
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: true,
            translateShops: false,
            showItemEnglish: true,
            fitCoreWithSuffix: null,
            out _,
            out var wrappedBilingualOut,
            out _));
        var wrappedBilingualSpan = wrappedBilingualOut.AsSpan(0, wrappedBilingualOut.Length - 1);
        Assert.Equal("亞拉戈美學神典石 (Allagan Tomestone of Aesthetics)", SeStringNodeText.DecodeSeStringPlainText(wrappedBilingualSpan));
        Assert.True(wrappedBilingualSpan.IndexOf(new byte[] { 0x02, (byte)MacroCode.NewLine, 0x01, 0x03 }) < 0);

        // 3. Soft-hyphen wrapped item resolves via ShopLookup (raw core passed through) and formats clean English.
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Allagan Tome-\rstone of Aesthetics"),
            lookup,
            itemOverrides: null,
            shopOverrides: null,
            translateItems: true,
            translateShops: false,
            showItemEnglish: true,
            fitCoreWithSuffix: null,
            out _,
            out var softLookupOut,
            out _));
        Assert.Equal(
            "亞拉戈美學神典石 (Allagan Tomestone of Aesthetics)",
            SeStringNodeText.DecodeSeStringPlainText(softLookupOut.AsSpan(0, softLookupOut.Length - 1)));

        // 4. Soft-hyphen wrapped item and shop overrides also resolve cleanly.
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Neo-Ish-\rgardian Cap"),
            lookup,
            itemOverrides,
            shopOverrides: null,
            translateItems: true,
            translateShops: false,
            showItemEnglish: true,
            fitCoreWithSuffix: null,
            out _,
            out var softItemOverrideOut,
            out _));
        Assert.Equal(
            "新伊修加德帽 (Neo-Ishgardian Cap)",
            SeStringNodeText.DecodeSeStringPlainText(softItemOverrideOut.AsSpan(0, softItemOverrideOut.Length - 1)));

        Assert.True(ShopTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Disci-\rples of War"),
            lookup,
            itemOverrides: null,
            shopOverrides,
            translateItems: false,
            translateShops: true,
            showItemEnglish: false,
            fitCoreWithSuffix: null,
            out _,
            out var softShopOverrideOut,
            out _));
        Assert.Equal(
            "戰鬥精英",
            SeStringNodeText.DecodeSeStringPlainText(softShopOverrideOut.AsSpan(0, softShopOverrideOut.Length - 1)));
    }

    [Fact]
    public void TryTranslateSeString_RejectsTruncatedAndHandlesColorTypeAndNonBenignMacros()
    {
        var lookup = CreateSampleShopLookup();
        byte[] truncated = [0x02, 0x13, 0x05, 0x01];
        Assert.False(ShopTextPolicy.TryTranslateSeString(
            truncated, lookup, null, null, true, true, false, null, out _, out _, out _));

        byte[] colorOn = [0x02, (byte)MacroCode.ColorType, 0x03, 0xF4, 0x01, 0x03];
        byte[] colorOff = [0x02, (byte)MacroCode.ColorType, 0x01, 0x03];
        byte[] balancedNested = [.. colorOn, .. "Purchase "u8, .. colorOn, .. "Weapons"u8, .. colorOff, .. colorOff];
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            balancedNested, lookup, null, null, false, true, false, null, out _, out var nestedOut, out _));
        Assert.True(nestedOut.AsSpan(0, colorOn.Length).SequenceEqual(colorOn));
        Assert.True(nestedOut.AsSpan(nestedOut.Length - 1 - colorOff.Length, colorOff.Length).SequenceEqual(colorOff));

        // Non-benign interior Link falls through to per-payload without corrupting the Link macro.
        byte[] link = [0x02, (byte)MacroCode.Link, 0x02, 0x01, 0x03];
        byte[] withLink = [.. "Hi-Potion"u8, .. link, .. "Hi-Potion"u8];
        Assert.True(ShopTextPolicy.TryTranslateSeString(
            withLink, lookup, null, null, true, false, false, null, out _, out var linkOut, out _));
        Assert.True(linkOut.AsSpan(0, linkOut.Length - 1).IndexOf(link) >= 0);
    }

    private static ShopLookup CreateSampleShopLookup()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Item"] = new()
            {
                [4552u] = [Encoding.UTF8.GetBytes("高級恢復藥"), [], [], Encoding.UTF8.GetBytes("高級恢復藥")],
                [4553u] = [Encoding.UTF8.GetBytes("收藏用拉札罕礦"), [], [], Encoding.UTF8.GetBytes("收藏用拉札罕礦")],
                [4554u] = [Encoding.UTF8.GetBytes("亞拉戈美學神典石"), [], [], Encoding.UTF8.GetBytes("亞拉戈美學神典石")],
            },
            ["GilShop"] = new()
            {
                [262_145u] = [Encoding.UTF8.GetBytes("購買武器")],
            },
            ["SpecialShop"] = new()
            {
                [176_9473u] = [Encoding.UTF8.GetBytes("亞拉戈神典石交換")],
            },
            ["InclusionShopCategory"] = new()
            {
                [20u] = [Encoding.UTF8.GetBytes("能工巧匠票據交易")],
            },
            ["InclusionShopWelcomText"] = new()
            {
                [30u] = [Encoding.UTF8.GetBytes("歡迎光臨！\n請選擇要交換的道具。")],
            },
        };

        return ShopLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishItems:
            [
                (4552u, "Hi-Potion", ""),
                (4553u, "Rarefied Ra'Kaznar Ore", ""),
                (4554u, "Allagan Tomestone of Aesthetics", ""),
            ],
            englishShopSheets: new Dictionary<string, IReadOnlyList<(uint Id, string Text)>>(StringComparer.Ordinal)
            {
                ["GilShop"] = [(262_145u, "Purchase Weapons")],
                ["SpecialShop"] = [(176_9473u, "Allagan Tomestone Exchange")],
                ["InclusionShopCategory"] = [(20u, "Crafters' Scrip Exchange")],
                ["InclusionShopWelcomText"] = [(30u, "Welcome!\nSelect an item to exchange.")],
            });
    }

    private AtkComponentList* AllocComponentList(AtkTextNode*[] nodes)
    {
        var list = Alloc<AtkComponentList>();
        PopulateComponentList(list, nodes);
        return list;
    }

    private void PopulateComponentList(AtkComponentList* list, AtkTextNode*[] nodes)
    {
        var items = AllocArray<AtkComponentList.ListItem>(nodes.Length);
        for (var i = 0; i < nodes.Length; i++)
        {
            var renderer = Alloc<AtkComponentListItemRenderer>();
            renderer->ButtonTextNode = nodes[i];
            items[i].AtkComponentListItemRenderer = renderer;
        }

        list->ItemRendererList = items;
        list->ListLength = nodes.Length;
        list->AllocatedItemRendererListLength = nodes.Length;
    }

    private DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            SetNodeText,
            ResizeNode,
            MeasureNode,
            (_, text) => ((ushort)Math.Min(360, Math.Max(16, text.Length * 8)), (ushort)20)));

    private void SetNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
    {
        _setTextCalls++;
        WriteRawNodeText(node, utf8NullTerminated);
    }

    private void ResizeNode(AtkTextNode* node)
    {
        _resizeCalls++;
        var buf = _atk.NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        var len = Math.Max(1, buf.Length - 1);
        var width = node->Width > 0 ? node->Width : (ushort)200;
        node->Height = (node->TextFlags & TextFlags.MultiLine) != 0
            ? (ushort)Math.Min(64, Math.Max(20, (len / 24 + 1) * 16))
            : (ushort)20;
        node->Width = width;
    }

    private void MeasureNode(AtkTextNode* node, out ushort width, out ushort height)
    {
        var buf = _atk.NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        width = (ushort)Math.Min(320, Math.Max(16, (buf.Length - 1) * 6));
        height = 20;
    }

    private AtkTextNode* AllocTextNode(
        string initialText,
        ushort width,
        ushort height,
        AtkResNode* parent = null,
        TextFlags flags = TextFlags.None)
    {
        var node = Alloc<AtkTextNode>();
        node->AtkResNode.Type = NodeType.Text;
        node->AtkResNode.NodeFlags = NodeFlags.Visible;
        node->AtkResNode.ParentNode = parent;
        node->Width = width;
        node->Height = height;
        node->FontSize = 12;
        node->LineSpacing = 14;
        node->TextFlags = flags;
        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(initialText));
        return node;
    }

    private void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
        => _atk.WriteRawNodeText(node, utf8NullTerminated);

    private static string ReadNodeText(AtkTextNode* node)
        => AtkNodeFixture.ReadNodeText(node);

    private AtkComponentNode* WrapComponentNode(AtkComponentBase* component, ComponentType componentType)
    {
        var info = Alloc<AtkUldComponentInfo>();
        info->ComponentType = componentType;
        component->UldManager.Objects = (AtkUldObjectInfo*)info;
        component->UldManager.ObjectCount = 1;

        var compNode = Alloc<AtkComponentNode>();
        compNode->AtkResNode.Type = (NodeType)1001;
        compNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        compNode->Component = component;
        return compNode;
    }

    private T* Alloc<T>() where T : unmanaged => _atk.Alloc<T>();

    private T* AllocArray<T>(int count) where T : unmanaged
    {
        var ptr = (T*)NativeMemory.AllocZeroed((nuint)(sizeof(T) * count));
        _atk.Track((nint)ptr);
        return ptr;
    }
}

[Collection("NativeUiRuntime")]
public sealed class ShopHandlerGatingTests : IDisposable
{
    private readonly bool _wasServing = NativeUiRuntime.Serving;

    public void Dispose()
    {
        NativeUiRuntime.Serving = _wasServing;
        NativeUiRuntime.SetServed(null);
    }

    [Fact]
    public void GatingAndAddonEnablement_RespectIndependentModesAndNativePageClaims()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        config.ItemNameSettings.Mode = DisplayMode.Off;
        config.ShopSettings.Mode = DisplayMode.Off;

        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);

        Assert.False(ShopTextPolicy.IsAnyShopSurfaceInGameText(config));
        Assert.False(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.ShopAddon));
        Assert.False(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon));

        // Shops only -> enables all 10 vendor/exchange shop addons, leaves MiragePrismPrismBoxCrystallize and NeedGreed off.
        config.ShopSettings.Mode = DisplayMode.InGameText;
        Assert.False(ShopTextPolicy.IsItemNameInGameText(config));
        Assert.True(ShopTextPolicy.IsShopInGameText(config));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.ShopAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.InclusionShopAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.ShopExchangeCurrencyAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.ShopExchangeItemAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.CollectablesShopAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.GrandCompanyExchangeAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.FreeCompanyCreditShopAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.DisposalShopAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.LotteryExchangeShopAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.FittingShopAddon));
        Assert.False(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon));
        Assert.False(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.NeedGreedAddon));

        // Items only -> enables all 12 addons including MiragePrismPrismBoxCrystallize and NeedGreed.
        config.ShopSettings.Mode = DisplayMode.Off;
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        Assert.True(ShopTextPolicy.IsItemNameInGameText(config));
        Assert.False(ShopTextPolicy.IsShopInGameText(config));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.ShopAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.CollectablesShopAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.NeedGreedAddon));

        // When OtherItemNames is served in NativePage (SupersededByPageSurface), Items yields cleanly
        // (disabling NeedGreed & Crystallize) while Shops stays active across all 10 shop addons!
        config.ShopSettings.Mode = DisplayMode.InGameText;
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.OtherItemNameSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.OtherItemNames]);
        Assert.False(ShopTextPolicy.IsItemNameInGameText(config));
        Assert.Equal(DisplayMode.Off, NativeUiPolicy.ModeFor(config, TranslationSurface.Items));
        Assert.True(ShopTextPolicy.IsShopInGameText(config));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.ShopAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.CollectablesShopAddon));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.FittingShopAddon));
        Assert.False(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon));
        Assert.False(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.NeedGreedAddon));

        // Reset OtherItemNames and verify when NativePage actively serves Shops, Shops yields while Items stays active.
        config.OtherItemNameSettings.Mode = DisplayMode.Off;
        config.ShopSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Shops]);
        Assert.False(ShopTextPolicy.IsShopInGameText(config));
        Assert.True(ShopTextPolicy.IsItemNameInGameText(config));
        Assert.True(ShopTextPolicy.IsAddonEnabled(config, ShopTextPolicy.NeedGreedAddon));

        // PageAllSheets serving claims both OtherItemNames (superseding Items) and Shops even if modes are InGameText.
        config.ShopSettings.Mode = DisplayMode.InGameText;
        config.PageAllSheets = true;
        NativeUiRuntime.SetServed([NativeComponent.OtherItemNames, NativeComponent.Shops]);
        Assert.False(ShopTextPolicy.IsItemNameInGameText(config));
        Assert.False(ShopTextPolicy.IsShopInGameText(config));
        Assert.False(ShopTextPolicy.IsAnyShopSurfaceInGameText(config));

        // Global Enabled = false disables everything.
        config.PageAllSheets = false;
        NativeUiRuntime.Serving = false;
        config.Enabled = false;
        Assert.False(ShopTextPolicy.IsAnyShopSurfaceInGameText(config));
    }

    [Fact]
    public void NeedsSurfaceLookup_ReturnsTrueForItemsOnlyOrShopsOnlyInGameText()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };
        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;

        Assert.False(Plugin.NeedsSurfaceLookup(config));

        // Shops-only InGameText triggers NativeSurfaceLookup build.
        config.ShopSettings.Mode = DisplayMode.InGameText;
        Assert.True(Plugin.NeedsSurfaceLookup(config));

        // Items-only InGameText triggers NativeSurfaceLookup build (needed for ShopHandler & MiragePrismPrismBoxCrystallize).
        config.ShopSettings.Mode = DisplayMode.Off;
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        Assert.True(Plugin.NeedsSurfaceLookup(config));

        // Overlay-only Items does not require NativeSurfaceLookup.
        config.ItemNameSettings.Mode = DisplayMode.Overlay;
        Assert.False(Plugin.NeedsSurfaceLookup(config));

        // NativePage-only Shops + OtherItemNames superseding Items falls back to InGameText until
        // native pages are serving, and no longer needs NativeSurfaceLookup once those components are served.
        config.NativeUiEnabled = true;
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.OtherItemNameSettings.Mode = DisplayMode.NativePage;
        config.ShopSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.True(Plugin.NeedsSurfaceLookup(config));

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.OtherItemNames, NativeComponent.Shops]);
        Assert.False(Plugin.NeedsSurfaceLookup(config));

        // Global Enabled = false never builds NativeSurfaceLookup.
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        config.ShopSettings.Mode = DisplayMode.InGameText;
        config.Enabled = false;
        Assert.False(Plugin.NeedsSurfaceLookup(config));
    }
}
