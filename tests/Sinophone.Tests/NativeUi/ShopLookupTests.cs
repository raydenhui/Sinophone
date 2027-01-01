using System.Text;
using Lumina.Text.Payloads;
using Sinophone.Data;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Unit and synthetic-SqPack tests for <see cref="ShopLookup"/> verifying dynamic extraction of
/// all 17 shop/category/welcome sheets plus <c>Item</c> and <c>EventItem</c>, OpenCC conversion,
/// primary-to-fallback filling, and arbitrary future-patch row IDs.
/// </summary>
public sealed class ShopLookupTests
{
    [Fact]
    public void BuildFromSyntheticSqPack_DynamicallyIndexesAllShopSheetsItemsEventItemsFallbackOpenCcAndFutureIds()
    {
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 2_200_000)], 1);
        var twoColExh = NativeTestData.BuildExh(8, [0, 4], [(0, 2_200_000)], 1);
        var threeColExh = NativeTestData.BuildExh(12, [0, 4, 8], [(0, 2_200_000)], 1);
        var fourColExh = NativeTestData.BuildExh(16, [0, 4, 8, 12], [(0, 2_200_000)], 1);

        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        // Item (slot 0=Singular, 1=Plural, 2=Description, 3=Name)
        primaryFiles["exd/Item.exh"] = fourColExh;
        primaryFiles["exd/Item_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (4552u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "高級恢復藥", "", "恢復大量體力。", "高級恢復藥"), 0),
            (4553u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "", "", "", ""), 0),
            (4554u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "_rsv_4554_-1_7_0_0_S", "", "", "_rsv_4554_-1_7_0_0_S"), 0),
            (4555u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "Untranslated Ore", "", "", "Untranslated Ore"), 0),
            (99_901u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "未來版本新裝備", "", "", "未來版本新裝備"), 0),
        ]);
        fallbackFiles["exd/Item.exh"] = fourColExh;
        fallbackFiles["exd/Item_0_chs.exd"] = NativeTestData.BuildExd(
        [
            (4553u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "后备强力药水", "", "", "后备强力药水"), 0),
            (4555u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "稀有以太矿石", "", "", "稀有以太矿石"), 0),
            (99_902u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "仅简体新道具", "", "", "仅简体新道具"), 0),
        ]);

        // EventItem (slot 0=Singular, 2=Name)
        primaryFiles["exd/EventItem.exh"] = threeColExh;
        primaryFiles["exd/EventItem_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (2_001_234u, NativeTestData.BuildPayload(12, [0, 4, 8], "活動任務代幣", "", "活動任務代幣"), 0),
        ]);

        // Every single one of the 17 shop sheets
        var shopSamples = new (string Sheet, uint RowId, string English, string PrimaryCn, string? FallbackChs)[]
        {
            ("GilShop", 262_145u, "Purchase Weapons", "購買武器", null),
            ("SpecialShop", 176_9473u, "Allagan Tomestone Exchange", "亞拉戈神典石交換", null),
            ("SpecialShopItemCategory", 12u, "Disciples of War Gear", "戰鬥精英裝備", null),
            ("TopicSelect", 1u, "Exchange Tomestones", "交換神典石", null),
            ("InclusionShop", 10u, "Scrip Exchange", "票據交易窗口", null),
            ("InclusionShopCategory", 20u, "Crafters' Scrip Exchange", "能工巧匠票據交易", null),
            ("InclusionShopWelcomText", 30u, "Welcome to the exchange!", "歡迎光臨交易窗口！", null),
            ("CollectablesShop", 40u, "Collectable Appraiser", "收藏品交易員", null),
            ("CollectablesShopItemGroup", 50u, "Lv. 91-100 Collectables", "91～100級收藏品", null),
            ("DisposalShop", 60u, "Splendors Disposal", "羅薇娜商會回收", null),
            ("DisposalShopFilterType", 70u, "Housing Items", "房屋用品", null),
            ("FccShop", 80u, "Company Credit Exchange", "部隊戰績交易", null),
            ("GCShopItemCategory", 90u, "Grand Company Materiel", "軍票物資", null),
            ("LotteryExchangeShop", 100u, "Kupo of Fortune Exchange", "莫古力抽獎交換", null),
            ("FittingShopCategory", 110u, "Outfits", "套裝試穿", null),
            ("FittingShopItemSet", 120u, "Adventurer's Attire Set", "冒險者套裝", null),
            ("TomestoneConvert", 130u, "Outdated Tomestones", "舊神典石兌換", null),
        };

        var englishShopSheets = new Dictionary<string, IReadOnlyList<(uint Id, string Text)>>(StringComparer.Ordinal);
        foreach (var (sheet, rowId, en, primaryCn, _) in shopSamples)
        {
            if (sheet == "LotteryExchangeShop")
            {
                // Slot 0 = Name, Slot 1 = Script (internal identifier, must NOT be indexed!)
                primaryFiles[$"exd/{sheet}.exh"] = twoColExh;
                primaryFiles[$"exd/{sheet}_0_tc.exd"] = NativeTestData.BuildExd(
                [
                    (rowId, NativeTestData.BuildPayload(8, [0, 4], primaryCn, "INTERNAL_LOTTERY_SCRIPT"), 0),
                ]);
            }
            else
            {
                primaryFiles[$"exd/{sheet}.exh"] = singleColExh;
                primaryFiles[$"exd/{sheet}_0_tc.exd"] = NativeTestData.BuildExd(
                [
                    (rowId, NativeTestData.BuildPayload(4, [0], primaryCn), 0),
                ]);
            }

            englishShopSheets[sheet] = [(rowId, en)];
        }

        // Add fallback-only + future-patch rows on GilShop and InclusionShopCategory
        fallbackFiles["exd/GilShop.exh"] = singleColExh;
        fallbackFiles["exd/GilShop_0_chs.exd"] = NativeTestData.BuildExd(
        [
            (999_500u, NativeTestData.BuildPayload(4, [0], "未来版本防具店"), 0),
        ]);
        englishShopSheets["GilShop"] =
        [
            (262_145u, "Purchase Weapons"),
            (999_500u, "Future Armor Shop"),
        ];

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var fallbackSource = new NativeRawPageSource(p => fallbackFiles.GetValueOrDefault(p), "chs");

        var primaryRaw = NativeSurfaceLookup.ReadRawActionSheets(primarySource);
        var fallbackRaw = NativeSurfaceLookup.ReadRawActionSheets(fallbackSource);

        Assert.NotNull(primaryRaw);
        Assert.NotNull(fallbackRaw);
        foreach (var sheetName in ShopLookup.ShopSheetNames)
            Assert.Contains(sheetName, primaryRaw.Keys);
        Assert.Contains("Item", primaryRaw.Keys);
        Assert.Contains("EventItem", primaryRaw.Keys);

        var lookup = ShopLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRaw,
            englishItems:
            [
                (4552u, "Hi-Potion", "hi-potion"),
                (4553u, "Fallback Potion", ""),
                (4554u, "Reserved Item", ""),
                (4555u, "Aetherial Ore", ""),
                (99_901u, "Future Relic Sword", ""),
                (99_902u, "Future Fallback Tonic", ""),
            ],
            englishEventItems:
            [
                (2_001_234u, "Event Token"),
            ],
            englishShopSheets: englishShopSheets);

        Assert.Equal(ShopLookup.ShopSheetNames.Count, lookup.IndexedShopSheetCount);

        // 1. Item ID lookups: normal, HQ offset, Collectible offset, EventItem, fallback S->T, reserved skipped, future IDs.
        Assert.True(lookup.TryResolveItemById(4552u, out var normalPotion, out var normalEn));
        Assert.Equal("高級恢復藥", normalPotion);
        Assert.Equal("Hi-Potion", normalEn);

        Assert.True(lookup.TryResolveItemById(1_004_552u, out var hqPotion, out _));
        Assert.Equal("高級恢復藥", hqPotion);

        Assert.True(lookup.TryResolveItemById(504_552u, out var collPotion, out _));
        Assert.Equal("高級恢復藥", collPotion);

        Assert.True(lookup.TryResolveItemById(2_001_234u, out var eventToken, out var eventEn));
        Assert.Equal("活動任務代幣", eventToken);
        Assert.Equal("Event Token", eventEn);

        Assert.True(lookup.TryResolveItemById(4553u, out var fbPotion, out _));
        Assert.Equal("後備強力藥水", fbPotion);

        Assert.False(lookup.TryResolveItemById(4554u, out _, out _));

        // Untranslated English in primary TC falls back to CHS and converts S->T.
        Assert.True(lookup.TryResolveItemById(4555u, out var oreCn, out _));
        Assert.Equal("稀有以太礦石", oreCn);

        // Future-patch high row IDs (primary + fallback-only).
        Assert.True(lookup.TryResolveItemById(99_901u, out var futureSword, out _));
        Assert.Equal("未來版本新裝備", futureSword);
        Assert.True(lookup.TryResolveItemById(99_902u, out var futureTonic, out _));
        Assert.Equal("僅簡體新道具", futureTonic);

        // English item lookup (case-insensitive & whitespace-normalized).
        Assert.True(lookup.TryResolveItemByEnglish("  hi-potion  ", out var byEnPotion));
        Assert.Equal("高級恢復藥", byEnPotion);
        Assert.True(lookup.TryResolveItemByEnglish("Event Token", out var byEnEvent));
        Assert.Equal("活動任務代幣", byEnEvent);

        // 2. All 17 shop sheets indexed by ID and English text!
        foreach (var (sheet, rowId, en, expectedCn, _) in shopSamples)
        {
            Assert.True(lookup.TryResolveShopTextById(sheet, rowId, out var cnById), $"Missing ID for {sheet}");
            Assert.Equal(expectedCn, cnById);

            Assert.True(lookup.TryResolveShopTextByEnglish(en, out var cnByEn), $"Missing English for {sheet}");
            Assert.Equal(expectedCn, cnByEn);
        }

        // Fallback future-patch GilShop row converted S->T.
        Assert.True(lookup.TryResolveShopTextById("GilShop", 999_500u, out var futureShopById));
        Assert.Equal("未來版本防具店", futureShopById);
        Assert.True(lookup.TryResolveShopTextByEnglish("Future Armor Shop", out var futureShopByEn));
        Assert.Equal("未來版本防具店", futureShopByEn);

        // Output conversion (Traditional -> Simplified) works dynamically across items & shops.
        var simplified = ShopLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.TraditionalToSimplified,
            primaryRaw,
            fallbackRaw,
            englishItems: [(4552u, "Hi-Potion", "")],
            englishShopSheets: englishShopSheets);
        Assert.True(simplified.TryResolveItemById(4552u, out var simpPotion, out _));
        Assert.Equal("高级恢复药", simpPotion);
        Assert.True(simplified.TryResolveShopTextByEnglish("Purchase Weapons", out var simpShop));
        Assert.Equal("购买武器", simpShop);

        // NativeSurfaceLookup.Build wires .Shops automatically when raw sheets are supplied.
        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [],
            [],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: primaryRaw,
                FallbackRawSheets: fallbackRaw,
                ShopLookup: lookup));
        Assert.Same(lookup, surfaceLookup.Shops);
    }

    [Theory]
    [InlineData(0UL, "Item", 0U)]
    [InlineData(4552UL, "Item", 4552U)]
    [InlineData(504_552UL, "Item", 4552U)]
    [InlineData(1_004_552UL, "Item", 4552U)]
    [InlineData(2_001_234UL, "EventItem", 2_001_234U)]
    public void NormalizeItemId_HandlesNormalCollectibleHqAndEventItemOffsets(
        ulong rawItemId,
        string expectedSheet,
        uint expectedBaseId)
    {
        var (sheet, baseId) = ShopLookup.NormalizeItemId(rawItemId);
        Assert.Equal(expectedSheet, sheet);
        Assert.Equal(expectedBaseId, baseId);
    }

    [Fact]
    public void Build_NormalizesNonBreakingSpaceKeysAndDecodesHyphenAndNbspInRawCells()
    {
        byte[] rawCnHyphen =
        [
            .. Encoding.UTF8.GetBytes("超級"),
            0x02, (byte)MacroCode.Hyphen, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("恢復藥"),
        ];
        byte[] rawCnNbsp =
        [
            .. Encoding.UTF8.GetBytes("舊"),
            0x02, (byte)MacroCode.NonBreakingSpace, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("神典石商店"),
        ];

        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Item"] = new()
            {
                [100u] = [rawCnHyphen, [], [], rawCnHyphen],
            },
            ["GilShop"] = new()
            {
                [200u] = [rawCnNbsp],
            },
        };

        // Lumina's ReadOnlySeString.ExtractText() emits U+00A0 for MacroCode.NonBreakingSpace.
        var lookup = ShopLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishItems: [(100u, "Grade\u00A08 Hi-Potion", "")],
            englishShopSheets: new Dictionary<string, IReadOnlyList<(uint Id, string Text)>>(StringComparer.Ordinal)
            {
                ["GilShop"] = [(200u, "Old\u00A0Tomestone Shop")],
            });

        Assert.True(lookup.TryResolveItemById(100u, out var cnItem, out _));
        Assert.Equal("超級-恢復藥", cnItem);
        Assert.True(lookup.TryResolveItemByEnglish("Grade 8 Hi-Potion", out var cnItemByEn));
        Assert.Equal("超級-恢復藥", cnItemByEn);

        Assert.True(lookup.TryResolveShopTextById("GilShop", 200u, out var cnShop));
        Assert.Equal("舊 神典石商店", cnShop);
        Assert.True(lookup.TryResolveShopTextByEnglish("Old Tomestone Shop", out var cnShopByEn));
        Assert.Equal("舊 神典石商店", cnShopByEn);
    }

    [Fact]
    public void NormalizeKeyAndLookups_PreserveIntraWordDashesAndRetrySoftHyphenWraps()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Item"] = new()
            {
                [4552u] = [Encoding.UTF8.GetBytes("高級恢復藥"), [], [], Encoding.UTF8.GetBytes("高級恢復藥")],
                [4554u] = [Encoding.UTF8.GetBytes("亞拉戈美學神典石"), [], [], Encoding.UTF8.GetBytes("亞拉戈美學神典石")],
            },
            ["InclusionShopWelcomText"] = new()
            {
                [30u] = [Encoding.UTF8.GetBytes("請兌換您辛辛苦苦賺來的票據。")],
            },
        };

        var lookup = ShopLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishItems:
            [
                (4552u, "Hi-Potion", ""),
                (4554u, "Allagan Tomestone of Aesthetics", ""),
            ],
            englishShopSheets: new Dictionary<string, IReadOnlyList<(uint Id, string Text)>>(StringComparer.Ordinal)
            {
                ["InclusionShopWelcomText"] = [(30u, "Exchange your hard-earned scrips here.")],
            });

        Assert.Equal("Hi-Potion", ShopLookup.NormalizeKey("Hi-\rPotion"));
        Assert.Equal("Exchange your hard-earned scrips here.", ShopLookup.NormalizeKey("Exchange your hard-\rearned\rscrips here."));

        Assert.True(lookup.TryResolveItemByEnglish("Hi-\rPotion", out var hiPotion));
        Assert.Equal("高級恢復藥", hiPotion);
        Assert.True(lookup.TryResolveItemByEnglish("Allagan Tome-\rstone of Aesthetics", out var tomestone));
        Assert.Equal("亞拉戈美學神典石", tomestone);

        Assert.True(lookup.TryResolveShopTextByEnglish("Exchange your hard-\rearned\rscrips here.", out var welcomeDash));
        Assert.Equal("請兌換您辛辛苦苦賺來的票據。", welcomeDash);
        Assert.True(lookup.TryResolveShopTextByEnglish("Ex-\rchange your hard-earned scrips here.", out var welcomeSoft));
        Assert.Equal("請兌換您辛辛苦苦賺來的票據。", welcomeSoft);
    }

    [Fact]
    public void NormalizeItemId_RejectsValuesAboveUInt32Max()
    {
        const ulong truncatedId = (1ul << 32) | 4552ul;
        var (sheet, baseId) = ShopLookup.NormalizeItemId(truncatedId);
        Assert.Equal("Item", sheet);
        Assert.Equal(0u, baseId);

        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Item"] = new()
            {
                [4552u] = [Encoding.UTF8.GetBytes("高級恢復藥"), [], [], Encoding.UTF8.GetBytes("高級恢復藥")],
            },
            ["EventItem"] = new()
            {
                [4552u] = [Encoding.UTF8.GetBytes("錯誤活動道具")],
            },
        };
        var lookup = ShopLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishItems: [(4552u, "Hi-Potion", "")]);

        Assert.False(lookup.TryResolveItemById(truncatedId, out _, out _));
    }
}
