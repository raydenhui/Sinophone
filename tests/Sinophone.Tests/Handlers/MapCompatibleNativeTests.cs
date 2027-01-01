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
/// Unit, synthetic-SqPack, and allocated unmanaged ATK-node tests for <see cref="MapLookup"/>,
/// <see cref="MapTextPolicy"/>, and <see cref="PlaceNameHandler"/> covering <c>TelepotTown</c>,
/// <c>Teleport</c> <c>PostDraw</c> restoration, <c>AreaMap</c>, and map-marker <c>Tooltip</c>.
/// </summary>
public sealed unsafe class MapCompatibleNativeTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();
    private int _setTextCalls;
    private int _resizeCalls;

    public void Dispose()
    {
        _atk.Dispose();
    }

    [Fact]
    public void BuildFromSyntheticSqPack_DynamicallyIndexesAllMapSheetsWithFallbackOpenCcAndFuturePatchIds()
    {
        var twoColExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100_000)], 1);
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100_000)], 1);

        var primaryPlacePage = NativeTestData.BuildExd(
        [
            (27u, NativeTestData.BuildPayload(8, [0, 4], "利姆薩·羅敏薩上層甲板", "利姆薩·羅敏薩上層甲板"), 0),
            (28u, NativeTestData.BuildPayload(8, [0, 4], "利姆薩·羅敏薩下層甲板", "利姆薩·羅敏薩下層甲板"), 0),
            (201u, NativeTestData.BuildPayload(8, [0, 4], "海霧村東北區", "海霧村東北區"), 0),
            (202u, NativeTestData.BuildPayload(8, [0, 4], "秘術師公會前", "秘術師公會前"), 0),
            (203u, NativeTestData.BuildPayload(8, [0, 4], "鹽灘釣場", "鹽灘釣場"), 0),
            (204u, NativeTestData.BuildPayload(8, [0, 4], "", ""), 0),
            (205u, NativeTestData.BuildPayload(8, [0, 4], "_rsv_205_-1_7_0_0_S", ""), 0),
            (99_501u, NativeTestData.BuildPayload(8, [0, 4], "未來版本新地圖", "未來版本新地圖"), 0),
        ]);
        var fallbackPlacePage = NativeTestData.BuildExd(
        [
            (204u, NativeTestData.BuildPayload(8, [0, 4], "后备简体区域", "后备简体区域"), 0),
            (99_502u, NativeTestData.BuildPayload(8, [0, 4], "仅简体新地图", "仅简体新地图"), 0),
        ]);

        var primaryAetherytePage = NativeTestData.BuildExd(
        [
            (8u, NativeTestData.BuildPayload(8, [0, 4], "利姆薩·羅敏薩乙太之光廣場", "利姆薩·羅敏薩乙太之光廣場"), 0),
        ]);

        // Synthetic HousingAethernet with direct string column (for future-patch resilience)
        var primaryHousingAethernetPage = NativeTestData.BuildExd(
        [
            (99_600u, NativeTestData.BuildPayload(4, [0], "未來住宅區乙太網"), 0),
        ]);

        var primaryWeatherPage = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "碧空", "萬里無雲的晴朗天空。"), 0),
            (2u, NativeTestData.BuildPayload(8, [0, 4], "Untranslated Weather", "Untranslated desc"), 0),
        ]);
        var fallbackWeatherPage = NativeTestData.BuildExd(
        [
            (2u, NativeTestData.BuildPayload(8, [0, 4], "灵风", "充满以太气息的狂风。"), 0),
        ]);

        var primaryGatheringPage = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(8, [0, 4], "礦脈", "礦脈群"), 0),
            (99_700u, NativeTestData.BuildPayload(8, [0, 4], "未來未知良材", "未來未知良材"), 0),
        ]);
        var fallbackGatheringPage = NativeTestData.BuildExd(
        [
            (11u, NativeTestData.BuildPayload(8, [0, 4], "草场", "草场群"), 0),
        ]);

        var primaryTownPage = NativeTestData.BuildExd(
        [
            (5u, NativeTestData.BuildPayload(4, [0], "海霧村"), 0),
            (99_800u, NativeTestData.BuildPayload(4, [0], "未來城鎮"), 0),
        ]);

        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/PlaceName.exh"] = twoColExh,
            ["exd/PlaceName_0_tc.exd"] = primaryPlacePage,
            ["exd/Aetheryte.exh"] = twoColExh,
            ["exd/Aetheryte_0_tc.exd"] = primaryAetherytePage,
            ["exd/HousingAethernet.exh"] = singleColExh,
            ["exd/HousingAethernet_0_tc.exd"] = primaryHousingAethernetPage,
            ["exd/Weather.exh"] = twoColExh,
            ["exd/Weather_0_tc.exd"] = primaryWeatherPage,
            ["exd/GatheringPointName.exh"] = twoColExh,
            ["exd/GatheringPointName_0_tc.exd"] = primaryGatheringPage,
            ["exd/Town.exh"] = singleColExh,
            ["exd/Town_0_tc.exd"] = primaryTownPage,
        };
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/PlaceName.exh"] = twoColExh,
            ["exd/PlaceName_0_chs.exd"] = fallbackPlacePage,
            ["exd/Weather.exh"] = twoColExh,
            ["exd/Weather_0_chs.exd"] = fallbackWeatherPage,
            ["exd/GatheringPointName.exh"] = twoColExh,
            ["exd/GatheringPointName_0_chs.exd"] = fallbackGatheringPage,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var fallbackSource = new NativeRawPageSource(p => fallbackFiles.GetValueOrDefault(p), "chs");

        var primaryRaw = NativeSurfaceLookup.ReadRawActionSheets(primarySource);
        var fallbackRaw = NativeSurfaceLookup.ReadRawActionSheets(fallbackSource);

        Assert.NotNull(primaryRaw);
        Assert.Contains("PlaceName", primaryRaw.Keys);
        Assert.Contains("Aetheryte", primaryRaw.Keys);
        Assert.Contains("HousingAethernet", primaryRaw.Keys);
        Assert.Contains("Weather", primaryRaw.Keys);
        Assert.Contains("GatheringPointName", primaryRaw.Keys);
        Assert.Contains("Town", primaryRaw.Keys);

        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRaw,
            englishPlaces:
            [
                (27u, "Limsa Lominsa Upper Decks", ""),
                (28u, "Limsa Lominsa Lower Decks", ""),
                (201u, "Mist Northeast Subdivision", ""),
                (202u, "Arcanists' Guild", ""),
                (203u, "The Salt Strand", "Salt Strand"),
                (204u, "Fallback Zone", ""),
                (205u, "Reserved Zone", ""),
                (99_501u, "Future Zone Alpha", ""),
                (99_502u, "Future Zone Beta", ""),
            ],
            englishAetherytes:
            [
                (8u, 28u, 28u, "Limsa Lominsa Aetheryte Plaza", ""),
                (9u, 28u, 202u, "", ""),
            ],
            englishHousingAethernets:
            [
                (50u, 201u, "Mist Northeast Subdivision"),
                (99_600u, 0u, "Future Housing Shard"),
            ],
            englishWeathers:
            [
                (1u, "Clear Skies", "The sky is clear."),
                (2u, "Umbral Wind", "Aether-charged winds."),
            ],
            englishFishingSpots:
            [
                (30u, 203u, "The Salt Strand"),
            ],
            englishGatheringPoints:
            [
                (10u, "Mineral Deposit", "Mineral Deposits"),
                (11u, "Lush Vegetation Patch", "Lush Vegetation Patches"),
                (99_700u, "Future Gathering Node", ""),
            ],
            englishTowns:
            [
                (5u, "Mist"),
                (99_800u, "Future Town"),
            ]);

        // PlaceName: primary, fallback converted S->T, reserved skipped, future-patch IDs indexed.
        Assert.True(mapLookup.TryResolvePlaceNameById(28u, out var lowerDecks));
        Assert.Equal("利姆薩·羅敏薩下層甲板", lowerDecks);
        Assert.True(mapLookup.TryResolvePlaceNameById(204u, out var fallbackZone));
        Assert.Equal("後備簡體區域", fallbackZone);
        Assert.False(mapLookup.TryResolvePlaceNameById(205u, out _));
        Assert.True(mapLookup.TryResolvePlaceNameById(99_501u, out var futureAlpha));
        Assert.Equal("未來版本新地圖", futureAlpha);
        Assert.True(mapLookup.TryResolvePlaceNameById(99_502u, out var futureBeta));
        Assert.Equal("僅簡體新地圖", futureBeta);

        // Aetheryte + HousingAethernet (both PlaceName-linked and direct raw row).
        Assert.True(mapLookup.TryResolveAetheryteById(8u, out var plaza));
        Assert.Equal("利姆薩·羅敏薩乙太之光廣場", plaza);
        Assert.True(mapLookup.TryResolveAetheryteById(9u, out var arcanistLink));
        Assert.Equal("秘術師公會前", arcanistLink);
        Assert.True(mapLookup.TryResolveHousingAethernetById(50u, out var mistShard));
        Assert.Equal("海霧村東北區", mistShard);
        Assert.True(mapLookup.TryResolveHousingAethernetById(99_600u, out var futureShard));
        Assert.Equal("未來住宅區乙太網", futureShard);
        Assert.True(mapLookup.TryResolvePlaceNameByEnglish("Future Housing Shard", out var futureShardByEn));
        Assert.Equal("未來住宅區乙太網", futureShardByEn);

        // AgentTelepotTown entry resolution priority: PlaceNameId -> PlaceNameId2 -> AetheryteId -> HousingAethernet.
        Assert.True(mapLookup.TryResolveTelepotTownEntry(8u, 202u, 28u, out var entryCn1, out var entryEn1));
        Assert.Equal("秘術師公會前", entryCn1);
        Assert.Equal("Arcanists' Guild", entryEn1);
        Assert.True(mapLookup.TryResolveTelepotTownEntry(8u, 0u, 201u, out var entryCn2, out var entryEn2));
        Assert.Equal("海霧村東北區", entryCn2);
        Assert.Equal("Mist Northeast Subdivision", entryEn2);
        Assert.True(mapLookup.TryResolveTelepotTownEntry(8u, 0u, 0u, out var entryCn3, out var entryEn3));
        Assert.Equal("利姆薩·羅敏薩乙太之光廣場", entryCn3);
        Assert.Equal("Limsa Lominsa Aetheryte Plaza", entryEn3);
        Assert.True(mapLookup.TryResolveTelepotTownEntry(99_600u, 0u, 0u, out var entryCn4, out _));
        Assert.Equal("未來住宅區乙太網", entryCn4);

        // Weather (primary + OpenCC fallback when primary is untranslated English).
        Assert.True(mapLookup.TryResolveWeatherById(1u, out var clearSkies));
        Assert.Equal("碧空", clearSkies);
        Assert.True(mapLookup.TryResolveWeatherByEnglish("Umbral Wind", out var umbralWind));
        Assert.Equal("靈風", umbralWind);
        Assert.True(mapLookup.TryResolveWeatherDescriptionByEnglish("Aether-charged winds.", out var umbralDesc));
        Assert.Equal("充滿以太氣息的狂風。", umbralDesc);

        // FishingSpot (linked via PlaceName, plus NameNoArticle).
        Assert.True(mapLookup.TryResolveFishingSpotById(30u, out var saltStrand));
        Assert.Equal("鹽灘釣場", saltStrand);
        Assert.True(mapLookup.TryResolvePlaceNameByEnglish("Salt Strand", out var saltNoArticle));
        Assert.Equal("鹽灘釣場", saltNoArticle);

        // GatheringPointName (singular, plural, fallback S->T, and future-patch ID).
        Assert.True(mapLookup.TryResolveGatheringPointByEnglish("Mineral Deposit", out var mineral));
        Assert.Equal("礦脈", mineral);
        Assert.True(mapLookup.TryResolveGatheringPointByEnglish("Mineral Deposits", out var minerals));
        Assert.Equal("礦脈群", minerals);
        Assert.True(mapLookup.TryResolveGatheringPointByEnglish("Lush Vegetation Patch", out var vegetation));
        Assert.Equal("草場", vegetation);
        Assert.True(mapLookup.TryResolveGatheringPointById(99_700u, out var futureNode));
        Assert.Equal("未來未知良材", futureNode);

        // Town (primary + future-patch ID).
        Assert.True(mapLookup.TryResolveTownById(5u, out var mistTown));
        Assert.Equal("海霧村", mistTown);
        Assert.True(mapLookup.TryResolvePlaceNameByEnglish("Future Town", out var futureTown));
        Assert.Equal("未來城鎮", futureTown);

        // Output conversion (Traditional -> Simplified) applies across all new map sheets.
        var simplifiedLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.TraditionalToSimplified,
            primaryRaw,
            fallbackRaw,
            englishWeathers: [(1u, "Clear Skies", "")],
            englishGatheringPoints: [(10u, "Mineral Deposit", "")],
            englishTowns: [(5u, "Mist")]);
        Assert.True(simplifiedLookup.TryResolveGatheringPointByEnglish("Mineral Deposit", out var simplifiedMineral));
        Assert.Equal("矿脉", simplifiedMineral);
        Assert.True(simplifiedLookup.TryResolvePlaceNameByEnglish("Mist", out var simplifiedMist));
        Assert.Equal("海雾村", simplifiedMist);
    }

    [Fact]
    public void RequiresPostDrawRestore_IsTrueOnlyForTelepotTownAndTeleport()
    {
        Assert.True(MapTextPolicy.RequiresPostDrawRestore(MapTextPolicy.TelepotTownAddon));
        Assert.True(MapTextPolicy.RequiresPostDrawRestore(MapTextPolicy.TeleportAddon));

        Assert.False(MapTextPolicy.RequiresPostDrawRestore(MapTextPolicy.AreaMapAddon));
        Assert.False(MapTextPolicy.RequiresPostDrawRestore(MapTextPolicy.NaviMapAddon));
        Assert.False(MapTextPolicy.RequiresPostDrawRestore(MapTextPolicy.LocationTitleAddon));
        Assert.False(MapTextPolicy.RequiresPostDrawRestore(MapTextPolicy.LocationTitleShortAddon));
        Assert.False(MapTextPolicy.RequiresPostDrawRestore(MapTextPolicy.DtrAddon));
        Assert.False(MapTextPolicy.RequiresPostDrawRestore(MapTextPolicy.TooltipAddon));
    }

    [Theory]
    [InlineData("Limsa Lominsa Lower Decks ( 9.9 , 11.4 )", "", "Limsa Lominsa Lower Decks", " ( 9.9 , 11.4 )", false)]
    [InlineData("Aetheryte Plaza (12.3, 14.5)", "", "Aetheryte Plaza", " (12.3, 14.5)", false)]
    [InlineData("Aetheryte Plaza (12.3, 14.5, 0.2)", "", "Aetheryte Plaza", " (12.3, 14.5, 0.2)", false)]
    [InlineData("Aetheryte Plaza (X: 12.3, Y: 14.5)", "", "Aetheryte Plaza", " (X: 12.3, Y: 14.5)", false)]
    [InlineData("Aetheryte Plaza X:12.3 Y:14.5", "", "Aetheryte Plaza", " X:12.3 Y:14.5", false)]
    [InlineData("Lv. 90 Mineral Deposit", "Lv. 90 ", "Mineral Deposit", "", false)]
    [InlineData("Lv90 Mineral Deposit ( 12.3 , 14.5 )", "Lv90 ", "Mineral Deposit", " ( 12.3 , 14.5 )", false)]
    [InlineData("[90] Lush Vegetation Patch", "[90] ", "Lush Vegetation Patch", "", false)]
    [InlineData("Rank S Central Thanalan", "Rank S ", "Central Thanalan", "", false)]
    [InlineData("Central Thanalan (Rank A)", "", "Central Thanalan", " (Rank A)", false)]
    [InlineData("\uE0BE Mist Northeast Subdivision", "\uE0BE ", "Mist Northeast Subdivision", "", true)]
    [InlineData("Limsa Lominsa Lower Decks \uE0B1", "", "Limsa Lominsa Lower Decks", " \uE0B1", true)]
    public void SplitAffixes_PreservesCoordinatesLevelRankBadgesAndPuaIcons(
        string input,
        string expectedPrefix,
        string expectedCore,
        string expectedSuffix,
        bool expectedHasPua)
    {
        var (prefix, core, suffix, hasPua) = MapTextPolicy.SplitAffixes(input);
        Assert.Equal(expectedPrefix, prefix);
        Assert.Equal(expectedCore, core);
        Assert.Equal(expectedSuffix, suffix);
        Assert.Equal(expectedHasPua, hasPua);
        Assert.Equal(input, prefix + core + suffix);
    }

    [Theory]
    [InlineData("X: 11.4  Y: 12.8")]
    [InlineData("X:12.3 Y:14.5 Z:0.2")]
    [InlineData("( 12.3 , 14.5 )")]
    [InlineData("(12.3, 14.5)")]
    [InlineData("12.3, 14.5")]
    public void IsCoordinateOnly_IdentifiesPureCoordinateStrings(string input)
        => Assert.True(MapTextPolicy.IsCoordinateOnly(input));

    [Fact]
    public void TryTranslateSeString_PreservesMacrosCoordinatesBilingualFormatAndAvoidsStatusCollision()
    {
        var lookup = CreateSampleSurfaceLookup();

        // Single-line map marker with inline icon macro + trailing coordinates + ShowEnglish=true.
        byte[] iconMacro = [0x02, 0x12, 0x02, 0x59, 0x03];
        var rawMarker = iconMacro.Concat(Encoding.UTF8.GetBytes("Limsa Lominsa Lower Decks ( 9.9 , 11.4 )")).ToArray();
        Assert.True(MapTextPolicy.TryTranslateSeString(
            rawMarker,
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: true,
            excludeStatusTooltips: true,
            showEnglish: true,
            fitPlainText: null,
            out _,
            out var markerOut,
            out var markerMulti));
        Assert.False(markerMulti);
        Assert.True(markerOut.AsSpan(0, iconMacro.Length).SequenceEqual(iconMacro));
        Assert.Equal(
            "利姆薩·羅敏薩下層甲板 (Limsa Lominsa Lower Decks) ( 9.9 , 11.4 )",
            new ReadOnlySeStringSpan(markerOut.AsSpan(0, markerOut.Length - 1)).ExtractText());

        // Multi-line map tooltip with weather + coordinates.
        var rawWeatherTooltip = Encoding.UTF8.GetBytes("Clear Skies\n( 12.3 , 14.5 )");
        Assert.True(MapTextPolicy.TryTranslateSeString(
            rawWeatherTooltip,
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: true,
            excludeStatusTooltips: true,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var weatherOut,
            out var weatherMulti));
        Assert.True(weatherMulti);
        var weatherSpan = weatherOut.AsSpan(0, weatherOut.Length - 1);
        Assert.True(weatherSpan.IndexOf(new byte[] { 0x02, (byte)MacroCode.NewLine, 0x01, 0x03 }) >= 0);
        Assert.Equal("碧空\n( 12.3 , 14.5 )", SeStringNodeText.DecodeSeStringPlainText(weatherSpan));

        // Weather/gathering labels do NOT translate when includeTooltipCategories is false (e.g. _DTR / Teleport).
        Assert.False(MapTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Clear Skies"),
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out _,
            out _));

        // Status tooltips are NEVER translated by PlaceNameHandler even when Tooltip exclusion is active.
        var statusTooltip = Encoding.UTF8.GetBytes("Regen\nRestores HP over time.");
        Assert.True(MapTextPolicy.IsStatusTooltipText(lookup, "Regen\nRestores HP over time."));
        Assert.False(MapTextPolicy.TryTranslateSeString(
            statusTooltip,
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: true,
            excludeStatusTooltips: true,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out _,
            out _));

        // Pure coordinates and unknown UI text never match.
        Assert.False(MapTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("X: 11.4  Y: 12.8"),
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: true,
            excludeStatusTooltips: true,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out _,
            out _));
        Assert.False(MapTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Click to open settings"),
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: true,
            excludeStatusTooltips: true,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out _,
            out _));
    }

    [Fact]
    public void TelepotTown_AllocatedAtkNodes_SwapsOnPreDrawRestoresExactEnglishOnPostDrawSkipsPerFrameResizeAndLeavesEnglishOnRefresh()
    {
        var lookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonTeleportTown>();
        var root = Alloc<AtkResNode>();
        root->Width = 360;
        addon->AtkUnitBase.RootNode = root;
        addon->AtkUnitBase.IsVisible = true;

        // Simulate TelepotTown tree list renderers (city shard + housing aethernet shard) + Node12 header.
        var headerNode = AllocTextNode("Limsa Lominsa Lower Decks", width: 220, height: 22, parent: root);
        var shard1Node = AllocTextNode("Arcanists' Guild", width: 220, height: 22, parent: root);
        var shard2Node = AllocTextNode("\uE0BE Mist Northeast Subdivision", width: 240, height: 22, parent: root);
        var costNode = AllocTextNode("0", width: 40, height: 20, parent: root);

        root->ChildNode = (AtkResNode*)headerNode;
        headerNode->AtkResNode.NextSiblingNode = (AtkResNode*)costNode;
        addon->Node12 = headerNode;

        var list = Alloc<AtkComponentTreeList>();
        var rendererItems = AllocArray<AtkComponentList.ListItem>(2);
        var renderer0 = Alloc<AtkComponentListItemRenderer>();
        var renderer1 = Alloc<AtkComponentListItemRenderer>();
        renderer0->ButtonTextNode = shard1Node;
        renderer1->ButtonTextNode = shard2Node;
        rendererItems[0].AtkComponentListItemRenderer = renderer0;
        rendererItems[1].AtkComponentListItemRenderer = renderer1;
        list->AtkComponentList.ItemRendererList = rendererItems;
        list->AtkComponentList.ListLength = 2;
        list->AtkComponentList.AllocatedItemRendererListLength = 2;

        // Also wire a secondary List (List2) and ComponentMap via UldManager.NodeList + ComponentType,
        // and put bogus pointers in AddonTeleportTown fields to prove PlaceNameHandler never casts AddonTeleportTown*.
        var list2Node = AllocTextNode("Limsa Lominsa Upper Decks", width: 220, height: 22, parent: root);
        var list2 = Alloc<AtkComponentList>();
        var list2Items = AllocArray<AtkComponentList.ListItem>(1);
        var list2Renderer = Alloc<AtkComponentListItemRenderer>();
        list2Renderer->ButtonTextNode = list2Node;
        list2Items[0].AtkComponentListItemRenderer = list2Renderer;
        list2->ItemRendererList = list2Items;
        list2->ListLength = 1;
        list2->AllocatedItemRendererListLength = 1;

        var compMap = Alloc<AtkComponentMap>();

        var treeCompNode = WrapComponentNode(&list->AtkComponentList.AtkComponentBase, ComponentType.TreeList);
        var list2CompNode = WrapComponentNode(&list2->AtkComponentBase, ComponentType.List);
        var mapCompNode = WrapComponentNode(&compMap->AtkComponentBase, ComponentType.Map);

        var nodeList = (AtkResNode**)AllocArray<nint>(3);
        nodeList[0] = &treeCompNode->AtkResNode;
        nodeList[1] = &list2CompNode->AtkResNode;
        nodeList[2] = &mapCompNode->AtkResNode;
        addon->AtkUnitBase.UldManager.NodeList = nodeList;
        addon->AtkUnitBase.UldManager.NodeListCount = 3;

        // Deliberately populate shifted AddonTeleportTown* fields with bogus text-node pointer.
        addon->List = (AtkComponentTreeList*)costNode;
        addon->List2 = (AtkComponentList*)costNode;
        addon->ComponentMap = (AtkComponentMap*)costNode;

        // Authoritative AgentTelepotTown override map (simulating AgentTelepotTown.Data->Entries).
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Arcanists' Guild"] = "秘術師公會前",
            ["Mist Northeast Subdivision"] = "海霧村東北區",
        };

        // 1. Capture pre-swap English signature (just like TranslateAddon does BEFORE TranslateAddonCore),
        // then run initial PreDraw translation.
        var englishSignature = PlaceNameHandler.ComputeTelepotTownAddonSignature(&addon->AtkUnitBase);

        var swapped = PlaceNameHandler.TranslateAddonCore(
            swapper,
            MapTextPolicy.TelepotTownAddon,
            &addon->AtkUnitBase,
            lookup,
            showEnglish: false,
            priorityOverrides: overrides);

        Assert.True(swapped);
        Assert.Equal("利姆薩·羅敏薩下層甲板", ReadNodeText(headerNode));
        Assert.Equal("秘術師公會前", ReadNodeText(shard1Node));
        Assert.Equal("\uE0BE 海霧村東北區", ReadNodeText(shard2Node));
        Assert.Equal("利姆薩·羅敏薩上層甲板", ReadNodeText(list2Node));
        Assert.Equal("0", ReadNodeText(costNode));
        Assert.NotEqual(englishSignature, PlaceNameHandler.ComputeTelepotTownAddonSignature(&addon->AtkUnitBase));

        var resizeCallsAfterInitial = _resizeCalls;

        // 2. PostDraw MUST restore exact original English bytes for Lifestream & GatherBuddyReborn,
        // and the restored signature MUST match englishSignature so next PreDraw takes ApplyForDraw!
        swapper.RestoreAfterDraw(MapTextPolicy.TelepotTownAddon, &addon->AtkUnitBase);
        Assert.Equal("Limsa Lominsa Lower Decks", ReadNodeText(headerNode));
        Assert.Equal("Arcanists' Guild", ReadNodeText(shard1Node));
        Assert.Equal("\uE0BE Mist Northeast Subdivision", ReadNodeText(shard2Node));
        Assert.Equal("Limsa Lominsa Upper Decks", ReadNodeText(list2Node));
        Assert.Equal((ushort)220, shard1Node->Width);
        Assert.Equal(englishSignature, PlaceNameHandler.ComputeTelepotTownAddonSignature(&addon->AtkUnitBase));

        // 3. Subsequent PreDraw/PostDraw frames stay signature-stable and re-apply/restore with ZERO ResizeNode calls.
        for (var frame = 0; frame < 3; frame++)
        {
            Assert.Equal(englishSignature, PlaceNameHandler.ComputeTelepotTownAddonSignature(&addon->AtkUnitBase));
            Assert.False(swapper.IsDirty(MapTextPolicy.TelepotTownAddon));
            Assert.False(swapper.ApplyForDraw(MapTextPolicy.TelepotTownAddon, &addon->AtkUnitBase));
            Assert.Equal("秘術師公會前", ReadNodeText(shard1Node));
            Assert.Equal("\uE0BE 海霧村東北區", ReadNodeText(shard2Node));
            Assert.Equal("利姆薩·羅敏薩上層甲板", ReadNodeText(list2Node));

            swapper.RestoreAfterDraw(MapTextPolicy.TelepotTownAddon, &addon->AtkUnitBase);
            Assert.Equal("Arcanists' Guild", ReadNodeText(shard1Node));
            Assert.Equal("\uE0BE Mist Northeast Subdivision", ReadNodeText(shard2Node));
            Assert.Equal("Limsa Lominsa Upper Decks", ReadNodeText(list2Node));
        }

        Assert.Equal(resizeCallsAfterInitial, _resizeCalls);

        // Scrolling List, scrolling List2, changing a List2 row, or changing ComponentMap markers all invalidate signature.
        list->AtkComponentList.ScrollOffset = 2;
        Assert.NotEqual(englishSignature, PlaceNameHandler.ComputeTelepotTownAddonSignature(&addon->AtkUnitBase));
        list->AtkComponentList.ScrollOffset = 0;
        Assert.Equal(englishSignature, PlaceNameHandler.ComputeTelepotTownAddonSignature(&addon->AtkUnitBase));

        list2->ScrollOffset = 1;
        Assert.NotEqual(englishSignature, PlaceNameHandler.ComputeTelepotTownAddonSignature(&addon->AtkUnitBase));
        list2->ScrollOffset = 0;
        Assert.Equal(englishSignature, PlaceNameHandler.ComputeTelepotTownAddonSignature(&addon->AtkUnitBase));

        compMap->NumMarkersType0 = 5;
        Assert.NotEqual(englishSignature, PlaceNameHandler.ComputeTelepotTownAddonSignature(&addon->AtkUnitBase));
        compMap->NumMarkersType0 = 0;
        Assert.Equal(englishSignature, PlaceNameHandler.ComputeTelepotTownAddonSignature(&addon->AtkUnitBase));

        // 4. Refresh() MUST clear swaps and leave TelepotTown in English (never translate between frames).
        swapper.ApplyForDraw(MapTextPolicy.TelepotTownAddon, &addon->AtkUnitBase);
        Assert.Equal("秘術師公會前", ReadNodeText(shard1Node));

        var refreshedTranslated = PlaceNameHandler.RefreshAddonCore(
            swapper,
            MapTextPolicy.TelepotTownAddon,
            &addon->AtkUnitBase);

        Assert.False(refreshedTranslated);
        Assert.True(swapper.IsDirty(MapTextPolicy.TelepotTownAddon));
        Assert.Equal("Limsa Lominsa Lower Decks", ReadNodeText(headerNode));
        Assert.Equal("Arcanists' Guild", ReadNodeText(shard1Node));
        Assert.Equal("\uE0BE Mist Northeast Subdivision", ReadNodeText(shard2Node));
        Assert.Equal("Limsa Lominsa Upper Decks", ReadNodeText(list2Node));
    }

    [Fact]
    public void Teleport_AllocatedAtkNodes_SwapsOnPreDrawRestoresOnPostDrawAndLeavesEnglishOnRefresh()
    {
        var lookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonTeleport>();
        var root = Alloc<AtkResNode>();
        root->Width = 420;
        addon->AtkUnitBase.RootNode = root;
        addon->AtkUnitBase.IsVisible = true;

        var aetheryteNode = AllocTextNode("Limsa Lominsa Lower Decks", width: 340, height: 22, parent: root);
        var narrowNode = AllocTextNode("Limsa Lominsa Upper Decks", width: 140, height: 22, parent: root);
        var gilNode = AllocTextNode("240", width: 60, height: 20, parent: root);
        root->ChildNode = (AtkResNode*)gilNode;

        var treeList = Alloc<AtkComponentTreeList>();
        var items = AllocArray<AtkComponentList.ListItem>(2);
        var renderer0 = Alloc<AtkComponentListItemRenderer>();
        var renderer1 = Alloc<AtkComponentListItemRenderer>();
        renderer0->ButtonTextNode = aetheryteNode;
        renderer1->ButtonTextNode = narrowNode;
        items[0].AtkComponentListItemRenderer = renderer0;
        items[1].AtkComponentListItemRenderer = renderer1;
        treeList->AtkComponentList.ItemRendererList = items;
        treeList->AtkComponentList.ListLength = 2;
        treeList->AtkComponentList.AllocatedItemRendererListLength = 2;

        // Register TreeList cleanly inside UldManager.NodeList with AtkUldComponentInfo, and put a
        // bogus text-node pointer in the outdated AddonTeleport.TeleportTreeList slot to prove
        // PlaceNameHandler never reads shifted AddonTeleport* offsets (Dawntrail 13-tab crash).
        var treeInfo = Alloc<AtkUldComponentInfo>();
        treeInfo->ComponentType = ComponentType.TreeList;
        treeList->AtkComponentList.AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)treeInfo;
        treeList->AtkComponentList.AtkComponentBase.UldManager.ObjectCount = 1;

        var treeNode = Alloc<AtkComponentNode>();
        treeNode->AtkResNode.Type = (NodeType)1014;
        treeNode->Component = &treeList->AtkComponentList.AtkComponentBase;

        var nodeList = (AtkResNode**)AllocArray<nint>(1);
        nodeList[0] = &treeNode->AtkResNode;
        addon->AtkUnitBase.UldManager.NodeList = nodeList;
        addon->AtkUnitBase.UldManager.NodeListCount = 1;
        addon->TeleportTreeList = (AtkComponentTreeList*)gilNode;

        var initialSignature = PlaceNameHandler.ComputeTeleportSignature(&addon->AtkUnitBase);

        Assert.True(PlaceNameHandler.TranslateAddonCore(
            swapper,
            MapTextPolicy.TeleportAddon,
            &addon->AtkUnitBase,
            lookup,
            showEnglish: true));
        Assert.Equal("利姆薩·羅敏薩下層甲板 (Limsa Lominsa Lower Decks)", ReadNodeText(aetheryteNode));
        // Narrow column drops the bilingual English suffix cleanly via TextFitter instead of overflowing.
        Assert.Equal("利姆薩·羅敏薩上層甲板", ReadNodeText(narrowNode));
        Assert.Equal("240", ReadNodeText(gilNode));
        Assert.NotEqual(initialSignature, PlaceNameHandler.ComputeTeleportSignature(&addon->AtkUnitBase));

        var resizeCallsAfterInitial = _resizeCalls;

        swapper.RestoreAfterDraw(MapTextPolicy.TeleportAddon, &addon->AtkUnitBase);
        Assert.Equal("Limsa Lominsa Lower Decks", ReadNodeText(aetheryteNode));
        Assert.Equal("Limsa Lominsa Upper Decks", ReadNodeText(narrowNode));
        Assert.Equal(initialSignature, PlaceNameHandler.ComputeTeleportSignature(&addon->AtkUnitBase));

        // Re-apply skips ResizeNodeForCurrentText completely.
        Assert.False(swapper.ApplyForDraw(MapTextPolicy.TeleportAddon, &addon->AtkUnitBase));
        Assert.Equal("利姆薩·羅敏薩下層甲板 (Limsa Lominsa Lower Decks)", ReadNodeText(aetheryteNode));
        Assert.Equal(resizeCallsAfterInitial, _resizeCalls);

        // Refresh leaves Teleport in original English and Dirty for next PreDraw.
        Assert.False(PlaceNameHandler.RefreshAddonCore(
            swapper,
            MapTextPolicy.TeleportAddon,
            &addon->AtkUnitBase));
        Assert.True(swapper.IsDirty(MapTextPolicy.TeleportAddon));
        Assert.Equal("Limsa Lominsa Lower Decks", ReadNodeText(aetheryteNode));
        Assert.Equal("Limsa Lominsa Upper Decks", ReadNodeText(narrowNode));
    }

    [Fact]
    public void AddComponentListRendererNodes_SkipsWhenAllocatedLengthIsZero()
    {
        var swapper = CreateSwapper();
        var list = Alloc<AtkComponentList>();
        var items = AllocArray<AtkComponentList.ListItem>(1);
        list->ItemRendererList = items;
        list->ListLength = 8;
        list->AllocatedItemRendererListLength = 0;

        // Corrupt slot past allocated bounds would crash if AllocatedItemRendererListLength == 0 fell back to ListLength.
        items[0].AtkComponentListItemRenderer = (AtkComponentListItemRenderer*)0x12345679;

        PlaceNameHandler.AddComponentListRendererNodes(swapper, list);

        Assert.Empty(swapper.CollectTextNodes(null));
    }

    [Fact]
    public void AreaMapAndTelepotTown_FloatingCanvasLabelsPreserveLayoutWhileDropdownsAndListsTruncate()
    {
        var lookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();

        var areaMap = Alloc<AddonAreaMap>();
        var mapRoot = Alloc<AtkResNode>();
        mapRoot->Width = 500;
        areaMap->AtkUnitBase.RootNode = mapRoot;
        areaMap->AtkUnitBase.IsVisible = true;

        var areaNode = AllocTextNode("Limsa Lominsa Lower Decks", width: 330, height: 16, parent: mapRoot, flags: TextFlags.Edge);
        var mapCanvasNode = AllocTextNode(
            "Limsa Lominsa Lower Decks",
            width: 128,
            height: 20,
            parent: mapRoot,
            flags: TextFlags.Edge | TextFlags.MultiLine);
        mapCanvasNode->FontSize = 20;

        var dropDown = Alloc<AtkComponentDropDownList>();
        var dropOwner = Alloc<AtkComponentNode>();
        dropDown->OwnerNode = dropOwner;
        var regionCheckbox = Alloc<AtkComponentCheckBox>();
        var regionHeaderNode = AllocTextNode(
            "Thanalan",
            width: 254,
            height: 22,
            parent: &dropOwner->AtkResNode,
            flags: TextFlags.Edge);
        regionCheckbox->ButtonTextNode = regionHeaderNode;
        dropDown->Checkbox = regionCheckbox;
        dropOwner->AtkResNode.ChildNode = (AtkResNode*)regionHeaderNode;

        var territoryDropDown = Alloc<AtkComponentDropDownList>();
        var territoryOwner = Alloc<AtkComponentNode>();
        territoryDropDown->OwnerNode = territoryOwner;
        var territoryCheckbox = Alloc<AtkComponentCheckBox>();
        var territoryHeaderNode = AllocTextNode(
            "Central Thanalan",
            width: 254,
            height: 22,
            parent: &territoryOwner->AtkResNode,
            flags: TextFlags.Edge);
        territoryCheckbox->ButtonTextNode = territoryHeaderNode;
        territoryDropDown->Checkbox = territoryCheckbox;
        territoryOwner->AtkResNode.ChildNode = (AtkResNode*)territoryHeaderNode;

        var dropList = Alloc<AtkComponentList>();
        var dropItems = AllocArray<AtkComponentList.ListItem>(1);
        var dropRenderer = Alloc<AtkComponentListItemRenderer>();
        var dropRowNode = AllocTextNode("Limsa Lominsa Upper Decks", width: 102, height: 24, flags: TextFlags.Emboss);
        dropRenderer->ButtonTextNode = dropRowNode;
        dropItems[0].AtkComponentListItemRenderer = dropRenderer;
        dropList->ItemRendererList = dropItems;
        dropList->ListLength = 1;
        dropList->AllocatedItemRendererListLength = 1;
        dropDown->List = dropList;

        areaMap->AreaTextNode = areaNode;
        areaMap->RegionDropDownList = dropDown;
        areaMap->TerritoryDropDownList = territoryDropDown;
        mapRoot->ChildNode = (AtkResNode*)areaNode;
        areaNode->AtkResNode.NextSiblingNode = (AtkResNode*)mapCanvasNode;
        mapCanvasNode->AtkResNode.NextSiblingNode = &dropOwner->AtkResNode;
        dropOwner->AtkResNode.NextSiblingNode = &territoryOwner->AtkResNode;

        Assert.True(PlaceNameHandler.TranslateAddonCore(
            swapper,
            MapTextPolicy.AreaMapAddon,
            &areaMap->AtkUnitBase,
            lookup,
            showEnglish: true));

        // Floating map-canvas label keeps full bilingual text, MultiLine, original width, and no Ellipsis/OverflowHidden.
        Assert.Equal("利姆薩·羅敏薩下層甲板 (Limsa Lominsa Lower Decks)", ReadNodeText(mapCanvasNode));
        Assert.Equal((ushort)128, mapCanvasNode->Width);
        Assert.Equal((byte)20, mapCanvasNode->FontSize);
        Assert.True((mapCanvasNode->TextFlags & TextFlags.MultiLine) != 0);
        Assert.Equal(TextFlags.None, mapCanvasNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));

        // Dropdown header Checkbox nodes use GrowSingleLine and never enable Ellipsis or OverflowHidden.
        Assert.Equal("薩納蘭 (Thanalan)", ReadNodeText(regionHeaderNode));
        Assert.Equal("中薩納蘭 (Central Thanalan)", ReadNodeText(territoryHeaderNode));
        Assert.Equal(TextFlags.None, regionHeaderNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));
        Assert.Equal(TextFlags.None, territoryHeaderNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));

        // Switching region in-place while AreaMap stays open detects the change and translates cleanly.
        WriteRawNodeText(regionHeaderNode, DrawNodeSwapper.ToNullTerminatedUtf8("The Black Shroud"));
        Assert.True(swapper.SyncForDraw(MapTextPolicy.AreaMapAddon, &areaMap->AtkUnitBase));
        Assert.True(PlaceNameHandler.TranslateAddonCore(
            swapper,
            MapTextPolicy.AreaMapAddon,
            &areaMap->AtkUnitBase,
            lookup,
            showEnglish: true));
        Assert.Equal("黑衣森林 (The Black Shroud)", ReadNodeText(regionHeaderNode));
        Assert.Equal(TextFlags.None, regionHeaderNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));

        // Dropdown list rows trim overflowing bilingual English suffixes within 102px while keeping PreserveLayout
        // so Ellipsis / OverflowHidden stay off on reused AreaMap nodes.
        Assert.Equal("利姆薩·羅敏薩上層甲板", ReadNodeText(dropRowNode));
        Assert.Equal(TextFlags.None, dropRowNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));

        // TelepotTown ComponentMap floating canvas label lives inside ComponentMap->UldManager.RootNode
        // (with ParentNode == null on live FFXIV) and MUST preserve layout without Ellipsis.
        var telepotTown = Alloc<AddonTeleportTown>();
        var townRoot = Alloc<AtkResNode>();
        townRoot->Width = 508;
        telepotTown->AtkUnitBase.RootNode = townRoot;
        telepotTown->AtkUnitBase.IsVisible = true;

        var townMapComp = Alloc<AtkComponentMap>();
        var townMapInternalRoot = Alloc<AtkResNode>();
        townMapInternalRoot->ParentNode = null; // Live FFXIV UldManager.RootNode does NOT parent-link to OwnerNode!
        var townCanvasNode = AllocTextNode(
            "Limsa Lominsa Lower Decks",
            width: 128,
            height: 20,
            parent: townMapInternalRoot,
            flags: TextFlags.Edge | TextFlags.MultiLine);
        townMapInternalRoot->ChildNode = (AtkResNode*)townCanvasNode;
        townMapComp->AtkComponentBase.UldManager.RootNode = townMapInternalRoot;

        var townMapOwner = WrapComponentNode(&townMapComp->AtkComponentBase, ComponentType.Map);
        townMapComp->OwnerNode = townMapOwner;
        townRoot->ChildNode = &townMapOwner->AtkResNode;
        var townNodeList = (AtkResNode**)AllocArray<nint>(1);
        townNodeList[0] = &townMapOwner->AtkResNode;
        telepotTown->AtkUnitBase.UldManager.NodeList = townNodeList;
        telepotTown->AtkUnitBase.UldManager.NodeListCount = 1;

        Assert.True(PlaceNameHandler.TranslateAddonCore(
            swapper,
            MapTextPolicy.TelepotTownAddon,
            &telepotTown->AtkUnitBase,
            lookup,
            showEnglish: true));
        Assert.Equal("利姆薩·羅敏薩下層甲板 (Limsa Lominsa Lower Decks)", ReadNodeText(townCanvasNode));
        Assert.Equal(TextFlags.None, townCanvasNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));
    }

    [Fact]
    public void NaviMapAndDtr_PersistentNodesNeverForceEllipsisFlags()
    {
        var lookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();

        foreach (var addonName in new[] { MapTextPolicy.NaviMapAddon, MapTextPolicy.DtrAddon })
        {
            var addon = Alloc<AtkUnitBase>();
            var root = Alloc<AtkResNode>();
            root->Width = 300;
            addon->RootNode = root;
            addon->IsVisible = true;

            var fixedNode = AllocTextNode("Thanalan", width: 120, height: 20, parent: root, flags: TextFlags.Edge);
            var autoNode = AllocTextNode("The Black Shroud", width: 80, height: 20, parent: root, flags: TextFlags.AutoAdjustNodeSize | TextFlags.Edge);
            root->ChildNode = (AtkResNode*)fixedNode;
            fixedNode->AtkResNode.NextSiblingNode = (AtkResNode*)autoNode;

            Assert.True(PlaceNameHandler.TranslateAddonCore(
                swapper,
                addonName,
                addon,
                lookup,
                showEnglish: false));

            Assert.Equal("薩納蘭", ReadNodeText(fixedNode));
            Assert.Equal("黑衣森林", ReadNodeText(autoNode));
            Assert.Equal(TextFlags.None, fixedNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));
            Assert.Equal(TextFlags.None, autoNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));
        }
    }

    [Fact]
    public void MapLookupAndPolicy_NormalizeNbspKeys_DecodeRawHyphenNbsp_AndEncodePerPayloadNewLineAsMacro()
    {
        byte[] cnHyphen =
        [
            .. Encoding.UTF8.GetBytes("芬"),
            0x02, (byte)MacroCode.Hyphen, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("伊爾"),
        ];
        byte[] cnNbsp =
        [
            .. Encoding.UTF8.GetBytes("舊"),
            0x02, (byte)MacroCode.NonBreakingSpace, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("薩雷安"),
        ];
        byte[] cnMultiLine = Encoding.UTF8.GetBytes("海霧村\n（居住區）");

        var raw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["PlaceName"] = new()
            {
                [501u] = [cnHyphen],
                [502u] = [cnNbsp],
                [503u] = [cnMultiLine],
            },
        };

        // Lumina ExtractText emits U+00A0 for MacroCode.NonBreakingSpace.
        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishPlaces:
            [
                (501u, "Atelier Fen-Yll", ""),
                (502u, "Old\u00A0Sharlayan", ""),
                (503u, "Mist Ward", ""),
            ]);
        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [],
            [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: raw, MapLookup: mapLookup));

        // Raw Chinese cells preserve Hyphen '-' and NonBreakingSpace ' '.
        Assert.True(mapLookup.TryResolvePlaceNameById(501u, out var cn1));
        Assert.Equal("芬-伊爾", cn1);
        Assert.True(mapLookup.TryResolvePlaceNameById(502u, out var cn2));
        Assert.Equal("舊 薩雷安", cn2);

        // Live binary MacroCode.NonBreakingSpace matches Lumina's U+00A0-indexed English key!
        byte[] liveNbspBytes =
        [
            .. Encoding.UTF8.GetBytes("Old"),
            0x02, (byte)MacroCode.NonBreakingSpace, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("Sharlayan"),
        ];
        Assert.True(MapTextPolicy.TryTranslateSeString(
            liveNbspBytes,
            surfaceLookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var nbspOut,
            out _));
        Assert.Equal("舊 薩雷安", Encoding.UTF8.GetString(nbspOut, 0, nbspOut.Length - 1));

        // Single-payload English translating to multi-line Chinese encodes '\n' as binary 02 10 01 03.
        Assert.True(MapTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Mist Ward"),
            surfaceLookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var multiOut,
            out _));
        var multiBody = multiOut.AsSpan(0, multiOut.Length - 1);
        Assert.DoesNotContain((byte)'\n', multiBody.ToArray());
        Assert.True(multiBody.IndexOf(new byte[] { 0x02, (byte)MacroCode.NewLine, 0x01, 0x03 }) >= 0);
        Assert.Equal("海霧村\n（居住區）", SeStringNodeText.DecodeSeStringPlainText(multiBody));
    }

    [Fact]
    public void TryTranslateSeString_IgnoresNonIconMacrosForDecorBudget_And_TranslatesMultiLineAndMacroPlaceNames()
    {
        var lookup = CreateSampleSurfaceLookup();

        // 1. Non-icon ColorType / EdgeColorType / Italic macros MUST NOT trigger hasDecorIcon.
        byte[] colorPrefix = [0x02, (byte)MacroCode.ColorType, 0x03, 0xF4, 0x01, 0x03];
        byte[] colorSuffix = [0x02, (byte)MacroCode.ColorType, 0x01, 0x03];
        var coloredPlace = colorPrefix
            .Concat(Encoding.UTF8.GetBytes("Limsa Lominsa Lower Decks"))
            .Concat(colorSuffix)
            .ToArray();

        bool? sawDecor = null;
        Assert.True(MapTextPolicy.TryTranslateSeString(
            coloredPlace,
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: false,
            fitPlainText: (s, hasDecor) => { sawDecor = hasDecor; return s; },
            out _,
            out _,
            out _));
        Assert.False(sawDecor);

        // Actual Icon macro / PUA glyph still sets hasDecorIcon = true.
        byte[] realIcon = [0x02, (byte)MacroCode.Icon, 0x02, 0x59, 0x03];
        var iconPlace = realIcon.Concat(Encoding.UTF8.GetBytes("Limsa Lominsa Lower Decks")).ToArray();
        sawDecor = null;
        Assert.True(MapTextPolicy.TryTranslateSeString(
            iconPlace,
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: false,
            fitPlainText: (s, hasDecor) => { sawDecor = hasDecor; return s; },
            out _,
            out _,
            out _));
        Assert.True(sawDecor);

        // 2. Multi-line PlaceName with MacroCode.NewLine translates as one entry and preserves <NewLine/>.
        byte[] newLineMacro = [0x02, (byte)MacroCode.NewLine, 0x01, 0x03];
        var guildBytes = colorPrefix
            .Concat(Encoding.UTF8.GetBytes("Carline Canopy"))
            .Concat(newLineMacro)
            .Concat(Encoding.UTF8.GetBytes("(Adventurers' Guild)"))
            .Concat(colorSuffix)
            .ToArray();

        Assert.True(MapTextPolicy.TryTranslateSeString(
            guildBytes,
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var guildOut,
            out var guildMulti));
        Assert.True(guildMulti);
        var guildSpan = new ReadOnlySeStringSpan(guildOut.AsSpan(0, guildOut.Length - 1));
        Assert.Equal("魔女咖啡館\n（冒險者行會）", guildSpan.ExtractText().Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.True(guildOut.AsSpan(0, colorPrefix.Length).SequenceEqual(colorPrefix));
        Assert.True(guildOut.AsSpan(guildOut.Length - 1 - colorSuffix.Length, colorSuffix.Length).SequenceEqual(colorSuffix));

        // 3. Literal '\n' in a single text payload matches combined multi-line PlaceName first.
        Assert.True(MapTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Carline Canopy\n(Adventurers' Guild)"),
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var literalMultiOut,
            out _));
        Assert.Equal(
            "魔女咖啡館\n（冒險者行會）",
            new ReadOnlySeStringSpan(literalMultiOut.AsSpan(0, literalMultiOut.Length - 1))
                .ExtractText()
                .Replace("\r\n", "\n", StringComparison.Ordinal));

        // 4. MacroCode.Hyphen maps to '-' during whole-SeString lookup.
        byte[] hyphenMacro = [0x02, (byte)MacroCode.Hyphen, 0x01, 0x03];
        var hyphenBytes = Encoding.UTF8.GetBytes("Atelier Fen")
            .Concat(hyphenMacro)
            .Concat(Encoding.UTF8.GetBytes("Yll"))
            .ToArray();
        Assert.True(MapTextPolicy.TryTranslateSeString(
            hyphenBytes,
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var hyphenOut,
            out _));
        Assert.Equal("芬·伊爾製革工坊", Encoding.UTF8.GetString(hyphenOut, 0, hyphenOut.Length - 1));

        // 5. Mid-phrase Italic macros ("The <italic(1)>Astalicia<italic(0)>") drop orphan closing Italic(0).
        byte[] italicOn = [0x02, (byte)MacroCode.Italic, 0x02, 0x02, 0x03];
        byte[] italicOff = [0x02, (byte)MacroCode.Italic, 0x02, 0x01, 0x03];
        var italicBytes = Encoding.UTF8.GetBytes("The ")
            .Concat(italicOn)
            .Concat(Encoding.UTF8.GetBytes("Astalicia"))
            .Concat(italicOff)
            .ToArray();
        Assert.True(MapTextPolicy.TryTranslateSeString(
            italicBytes,
            lookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var italicOut,
            out _));
        var italicOutSpan = new ReadOnlySeStringSpan(italicOut.AsSpan(0, italicOut.Length - 1));
        Assert.Equal("阿斯塔利西亞號", italicOutSpan.ExtractText());
        Assert.DoesNotContain("<italic", italicOutSpan.ToMacroString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AreaMapAndTooltip_AllocatedAtkNodes_TranslateMapWeatherGatheringAndSkipCoordsAndStatusTooltips()
    {
        var lookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();

        // 1. AreaMap translates headers + dropdown, skips CurrentPosition/CursorPosition, and refreshes live.
        var areaMap = Alloc<AddonAreaMap>();
        var mapRoot = Alloc<AtkResNode>();
        mapRoot->Width = 500;
        areaMap->AtkUnitBase.RootNode = mapRoot;
        areaMap->AtkUnitBase.IsVisible = true;

        var areaNode = AllocTextNode("Limsa Lominsa Lower Decks", width: 220, height: 22, parent: mapRoot);
        var subAreaNode = AllocTextNode("Mist", width: 180, height: 20, parent: mapRoot);
        var currentPosNode = AllocTextNode("X: 11.4  Y: 12.8", width: 100, height: 18, parent: mapRoot);
        var cursorPosNode = AllocTextNode("X: 9.9  Y: 11.4", width: 100, height: 18, parent: mapRoot);
        areaMap->AreaTextNode = areaNode;
        areaMap->SubAreaTextNode = subAreaNode;
        areaMap->CurrentPositionTextNode = currentPosNode;
        areaMap->CursorPositionTextNode = cursorPosNode;

        mapRoot->ChildNode = (AtkResNode*)areaNode;
        areaNode->AtkResNode.NextSiblingNode = (AtkResNode*)subAreaNode;
        subAreaNode->AtkResNode.NextSiblingNode = (AtkResNode*)currentPosNode;
        currentPosNode->AtkResNode.NextSiblingNode = (AtkResNode*)cursorPosNode;

        // RefreshAddonCore MUST only clear swaps and mark dirty (never translate synchronously
        // inside OnTick/UiBuilder.Draw); the next PreDraw translates cleanly.
        Assert.False(PlaceNameHandler.RefreshAddonCore(
            swapper,
            MapTextPolicy.AreaMapAddon,
            &areaMap->AtkUnitBase));
        Assert.True(swapper.IsDirty(MapTextPolicy.AreaMapAddon));
        Assert.Equal("Limsa Lominsa Lower Decks", ReadNodeText(areaNode));

        Assert.True(PlaceNameHandler.TranslateAddonCore(
            swapper,
            MapTextPolicy.AreaMapAddon,
            &areaMap->AtkUnitBase,
            lookup,
            showEnglish: false));
        Assert.Equal("利姆薩·羅敏薩下層甲板", ReadNodeText(areaNode));
        Assert.Equal("海霧村", ReadNodeText(subAreaNode));
        Assert.Equal("X: 11.4  Y: 12.8", ReadNodeText(currentPosNode));
        Assert.Equal("X: 9.9  Y: 11.4", ReadNodeText(cursorPosNode));

        // Calling RefreshAddonCore while translated clears back to English and leaves Dirty=true.
        Assert.False(PlaceNameHandler.RefreshAddonCore(
            swapper,
            MapTextPolicy.AreaMapAddon,
            &areaMap->AtkUnitBase));
        Assert.True(swapper.IsDirty(MapTextPolicy.AreaMapAddon));
        Assert.Equal("Limsa Lominsa Lower Decks", ReadNodeText(areaNode));
        Assert.Equal("Mist", ReadNodeText(subAreaNode));

        // 2. Map-marker Tooltip translates weather, gathering points, and multi-line markers.
        var tooltip = Alloc<AtkUnitBase>();
        var tipRoot = Alloc<AtkResNode>();
        tipRoot->Width = 340;
        tooltip->RootNode = tipRoot;
        tooltip->IsVisible = true;

        var tipNode = AllocTextNode("Lv. 90 Mineral Deposit ( 12.3 , 14.5 )", width: 260, height: 22, parent: tipRoot);
        tipRoot->ChildNode = (AtkResNode*)tipNode;

        Assert.True(PlaceNameHandler.TranslateAddonCore(
            swapper,
            MapTextPolicy.TooltipAddon,
            tooltip,
            lookup,
            showEnglish: false));
        Assert.Equal("Lv. 90 礦脈 ( 12.3 , 14.5 )", ReadNodeText(tipNode));

        // Refresh clears Tooltip back to English and marks Dirty without translating synchronously.
        Assert.False(PlaceNameHandler.RefreshAddonCore(
            swapper,
            MapTextPolicy.TooltipAddon,
            tooltip));
        Assert.True(swapper.IsDirty(MapTextPolicy.TooltipAddon));
        Assert.Equal("Lv. 90 Mineral Deposit ( 12.3 , 14.5 )", ReadNodeText(tipNode));

        // Multi-line map tooltip translates both lines cleanly and encodes line breaks as binary MacroCode.NewLine.
        WriteRawNodeText(tipNode, DrawNodeSwapper.ToNullTerminatedUtf8("Limsa Lominsa Aetheryte Plaza\nThe Salt Strand ( 9.9 , 11.4 )"));
        tipNode->TextFlags = TextFlags.MultiLine | TextFlags.WordWrap;
        Assert.True(PlaceNameHandler.TranslateAddonCore(
            swapper,
            MapTextPolicy.TooltipAddon,
            tooltip,
            lookup,
            showEnglish: false));
        Assert.True(tipNode->NodeText.AsSpan().IndexOf(new byte[] { 0x02, (byte)MacroCode.NewLine, 0x01, 0x03 }) >= 0);
        Assert.Equal("利姆薩·羅敏薩乙太之光廣場\n鹽灘釣場 ( 9.9 , 11.4 )", SeStringNodeText.ReadNodePlainText(tipNode));

        // Status tooltip on shared Tooltip addon stays 100% untouched (zero collision with ActionStatusHandler).
        swapper.ClearAddon(MapTextPolicy.TooltipAddon, tooltip);
        WriteRawNodeText(tipNode, DrawNodeSwapper.ToNullTerminatedUtf8("Regen\nRestores HP over time."));
        Assert.False(PlaceNameHandler.TranslateAddonCore(
            swapper,
            MapTextPolicy.TooltipAddon,
            tooltip,
            lookup,
            showEnglish: false));
        Assert.Equal("Regen\nRestores HP over time.", ReadNodeText(tipNode));
    }

    [Fact]
    public void MapLookupAndPolicy_PreserveIntraWordDashesAndRetrySoftHyphenWraps()
    {
        static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["PlaceName"] = new()
            {
                [28] = [Utf8("利姆薩·羅敏薩下層甲板")],
                [206] = [Utf8("芬·伊爾製革工坊")],
            },
            ["Weather"] = new()
            {
                [1] = [Utf8("碧空"), Utf8("萬里無雲的晴朗天空。")],
                [2] = [Utf8("靈風"), Utf8("充滿以太氣息的狂風。")],
            },
            ["GatheringPointName"] = new()
            {
                [10] = [Utf8("礦脈"), Utf8("礦脈群")],
            },
        };

        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishPlaces:
            [
                (28u, "Limsa Lominsa Lower Decks", ""),
                (206u, "Atelier Fen-Yll", ""),
            ],
            englishWeathers:
            [
                (1u, "Clear Skies", "The sky is clear, with not a cloud in sight."),
                (2u, "Umbral Wind", "Aether-charged winds blow across the land."),
            ],
            englishGatheringPoints: [(10u, "Mineral Deposit", "Mineral Deposits")]);

        // Intra-word dashes across \r/\n stay joined (no spurious space after '-').
        Assert.Equal("Atelier Fen-Yll", MapLookup.NormalizeKey("Atelier Fen-\rYll"));
        Assert.Equal("Aether-charged winds.", MapLookup.NormalizeKey("Aether-\ncharged winds."));
        Assert.True(mapLookup.TryResolvePlaceNameByEnglish("Atelier Fen-\rYll", out var fenYll));
        Assert.Equal("芬·伊爾製革工坊", fenYll);
        Assert.True(mapLookup.TryResolveWeatherDescriptionByEnglish("Aether-\rcharged winds blow across the land.", out var windDesc));
        Assert.Equal("充滿以太氣息的狂風。", windDesc);

        // Soft-hyphen wraps (-\r / -\n) retry with the hyphen removed across all MapLookup methods.
        Assert.True(mapLookup.TryResolvePlaceNameByEnglish("Limsa Lo-\rminsa Lower Decks", out var limsaSoft));
        Assert.Equal("利姆薩·羅敏薩下層甲板", limsaSoft);
        Assert.True(mapLookup.TryResolveWeatherByEnglish("Clear Sk-\ries", out var clearSoft));
        Assert.Equal("碧空", clearSoft);
        Assert.True(mapLookup.TryResolveWeatherDescriptionByEnglish("The sky is clear, with not a cl-\roud in sight.", out var descSoft));
        Assert.Equal("萬里無雲的晴朗天空。", descSoft);
        Assert.True(mapLookup.TryResolveGatheringPointByEnglish("Mineral De-\rposit", out var gatheringSoft));
        Assert.Equal("礦脈", gatheringSoft);
        Assert.True(mapLookup.TryResolveLabelByEnglish("Limsa Lo-\nminsa Lower Decks", includeTooltipCategories: false, out var labelSoft, out var supportsBilingual));
        Assert.Equal("利姆薩·羅敏薩下層甲板", labelSoft);
        Assert.True(supportsBilingual);

        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [],
            [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: primaryRaw, MapLookup: mapLookup));

        // Priority overrides also retry soft-hyphen wraps and format clean unwrapped English when ShowEnglish=true.
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Arcanists' Guild"] = "秘術師公會前",
        };
        Assert.True(MapTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Arca-\rnists' Guild"),
            surfaceLookup,
            overrides,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: true,
            fitPlainText: null,
            out _,
            out var overrideOut,
            out _));
        Assert.Equal(
            "秘術師公會前 (Arcanists' Guild)",
            SeStringNodeText.DecodeSeStringPlainText(overrideOut.AsSpan(0, overrideOut.Length - 1)));

        // Direct MapLookup soft-hyphen match with ShowEnglish=true uses the clean unwrapped English key.
        Assert.True(MapTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Limsa Lo-\rminsa Lower Decks"),
            surfaceLookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: true,
            fitPlainText: null,
            out _,
            out var mapSoftOut,
            out _));
        Assert.Equal(
            "利姆薩·羅敏薩下層甲板 (Limsa Lominsa Lower Decks)",
            SeStringNodeText.DecodeSeStringPlainText(mapSoftOut.AsSpan(0, mapSoftOut.Length - 1)));
    }

    [Fact]
    public void TryTranslateSeString_JoinsWrappedMultiLineWeatherTooltipDescriptionsBeforeSingleLineSplit()
    {
        static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Weather"] = new()
            {
                [1] = [Utf8("碧空"), Utf8("萬里無雲的晴朗天空。")],
                [2] = [Utf8("靈風"), Utf8("充滿以太氣息的狂風。")],
            },
        };
        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishWeathers:
            [
                (1u, "Clear Skies", "The sky is clear, with not a cloud in sight."),
                (2u, "Umbral Wind", "Aether-charged winds blow fiercely."),
            ]);
        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [],
            [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: primaryRaw, MapLookup: mapLookup));

        // FFXIV WordWrap converts the title/description break and mid-description wraps into \r
        // inside a single text payload.
        var wrappedWeather = Encoding.UTF8.GetBytes("Clear Skies\rThe sky is clear, with not a\rcloud in sight.");
        Assert.True(MapTextPolicy.TryTranslateSeString(
            wrappedWeather,
            surfaceLookup,
            priorityOverrides: null,
            includeTooltipCategories: true,
            excludeStatusTooltips: true,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var weatherOut,
            out var isMultiLine));
        Assert.True(isMultiLine);
        var outSpan = weatherOut.AsSpan(0, weatherOut.Length - 1);
        Assert.Equal("碧空\n萬里無雲的晴朗天空。", SeStringNodeText.DecodeSeStringPlainText(outSpan));

        // Intra-word dash across \r inside a wrapped multi-line weather description stays joined.
        var wrappedDashWeather = Encoding.UTF8.GetBytes("Umbral Wind\rAether-\rcharged winds blow fiercely.");
        Assert.True(MapTextPolicy.TryTranslateSeString(
            wrappedDashWeather,
            surfaceLookup,
            priorityOverrides: null,
            includeTooltipCategories: true,
            excludeStatusTooltips: true,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var dashOut,
            out _));
        Assert.Equal(
            "靈風\n充滿以太氣息的狂風。",
            SeStringNodeText.DecodeSeStringPlainText(dashOut.AsSpan(0, dashOut.Length - 1)));

        // Soft-hyphen wrap (-\r) inside a wrapped multi-line weather description also retries cleanly.
        var wrappedSoftWeather = Encoding.UTF8.GetBytes("Umbral Wind\rAether-charged\rwinds blow fi-\rercely.");
        Assert.True(MapTextPolicy.TryTranslateSeString(
            wrappedSoftWeather,
            surfaceLookup,
            priorityOverrides: null,
            includeTooltipCategories: true,
            excludeStatusTooltips: true,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var softOut,
            out _));
        Assert.Equal(
            "靈風\n充滿以太氣息的狂風。",
            SeStringNodeText.DecodeSeStringPlainText(softOut.AsSpan(0, softOut.Length - 1)));
    }

    [Fact]
    public void NaviMapWeatherTooltip_AllowsStrictWeatherOnlyWhenMapWindowsClosedAndRejectsUnrelatedTooltips()
    {
        // Gating policy: full tooltip when any map window open; weather-only when only _NaviMap is visible.
        Assert.True(MapTextPolicy.ShouldTranslateTooltip(anyMapAddonVisible: true, naviMapVisible: true, out var fullMode));
        Assert.False(fullMode);
        Assert.True(MapTextPolicy.ShouldTranslateTooltip(anyMapAddonVisible: false, naviMapVisible: true, out var weatherOnly));
        Assert.True(weatherOnly);
        Assert.False(MapTextPolicy.ShouldTranslateTooltip(anyMapAddonVisible: false, naviMapVisible: false, out var noneMode));
        Assert.False(noneMode);

        var lookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();

        // 1. Single-line weather icon hover on _NaviMap translates cleanly (with and without ShowEnglish).
        var singleWeather = Encoding.UTF8.GetBytes("Clear Skies");
        Assert.True(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            singleWeather, lookup, showEnglish: false, out _, out var singleOut, out var singleMulti));
        Assert.False(singleMulti);
        Assert.Equal("碧空", SeStringNodeText.DecodeSeStringPlainText(singleOut.AsSpan(0, singleOut.Length - 1)));

        Assert.True(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            singleWeather, lookup, showEnglish: true, out _, out var singleBiOut, out _));
        Assert.Equal("碧空 (Clear Skies)", SeStringNodeText.DecodeSeStringPlainText(singleBiOut.AsSpan(0, singleBiOut.Length - 1)));

        // 2. Multi-line weather name + description translates both lines (title respects ShowEnglish, desc Chinese-only).
        var multiWeather = Encoding.UTF8.GetBytes("Clear Skies\rThe sky is clear.");
        Assert.True(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            multiWeather, lookup, showEnglish: true, out _, out var multiOut, out var isMulti));
        Assert.True(isMulti);
        Assert.Equal(
            "碧空 (Clear Skies)\n萬里無雲的晴朗天空。",
            SeStringNodeText.DecodeSeStringPlainText(multiOut.AsSpan(0, multiOut.Length - 1)));

        // 3. Weather + coordinates translates weather and preserves coordinates.
        var weatherWithCoords = Encoding.UTF8.GetBytes("Clear Skies\n( 12.3 , 14.5 )");
        Assert.True(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            weatherWithCoords, lookup, showEnglish: false, out _, out var coordOut, out var coordMulti));
        Assert.True(coordMulti);
        Assert.Equal(
            "碧空\n( 12.3 , 14.5 )",
            SeStringNodeText.DecodeSeStringPlainText(coordOut.AsSpan(0, coordOut.Length - 1)));

        // 4. Strictly weather-only rejects PlaceName, GatheringPoint, status tooltips, and unrelated multi-line tooltips!
        Assert.False(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            Encoding.UTF8.GetBytes("Limsa Lominsa Lower Decks"), lookup, showEnglish: false, out _, out _, out _));
        Assert.False(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            Encoding.UTF8.GetBytes("Mineral Deposit"), lookup, showEnglish: false, out _, out _, out _));
        Assert.False(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            Encoding.UTF8.GetBytes("Regen\nRestores HP over time."), lookup, showEnglish: false, out _, out _, out _));
        Assert.False(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            Encoding.UTF8.GetBytes("Clear Skies\nUnrelated tooltip description."), lookup, showEnglish: false, out _, out _, out _));

        // 5. PlaceNameHandler.TranslateAddonCore with weatherOnlyTooltip=true translates weather node and skips PlaceName node.
        var tooltipAddon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 260;
        tooltipAddon->RootNode = root;
        tooltipAddon->IsVisible = true;
        var weatherNode = AllocTextNode("Clear Skies", width: 160, height: 20, parent: root);
        var placeNode = AllocTextNode("Limsa Lominsa Lower Decks", width: 200, height: 20, parent: root);
        root->ChildNode = (AtkResNode*)weatherNode;
        weatherNode->AtkResNode.NextSiblingNode = (AtkResNode*)placeNode;

        Assert.True(PlaceNameHandler.TranslateAddonCore(
            swapper,
            MapTextPolicy.TooltipAddon,
            tooltipAddon,
            lookup,
            showEnglish: false,
            weatherOnlyTooltip: true));
        Assert.Equal("碧空", ReadNodeText(weatherNode));
        Assert.Equal("Limsa Lominsa Lower Decks", ReadNodeText(placeNode));
    }

    [Fact]
    public void ExVersion_IndexesRowZeroAndTranslatesTeleportExpansionHeaders()
    {
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100)], 1);
        var primaryExVersionPage = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(4, [0], "重生之境"), 0),
            (1u, NativeTestData.BuildPayload(4, [0], "蒼穹之禁城"), 0),
            (5u, NativeTestData.BuildPayload(4, [0], ""), 0),
        ]);
        var fallbackExVersionPage = NativeTestData.BuildExd(
        [
            (5u, NativeTestData.BuildPayload(4, [0], "金曦之遗辉"), 0),
        ]);

        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/ExVersion.exh"] = singleColExh,
            ["exd/ExVersion_0_tc.exd"] = primaryExVersionPage,
        };
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/ExVersion.exh"] = singleColExh,
            ["exd/ExVersion_0_chs.exd"] = fallbackExVersionPage,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var fallbackSource = new NativeRawPageSource(p => fallbackFiles.GetValueOrDefault(p), "chs");
        var primaryRaw = NativeSurfaceLookup.ReadRawActionSheets(primarySource);
        var fallbackRaw = NativeSurfaceLookup.ReadRawActionSheets(fallbackSource);

        Assert.NotNull(primaryRaw);
        Assert.Contains("ExVersion", primaryRaw.Keys);

        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRaw,
            englishExVersions:
            [
                (0u, "A Realm Reborn"),
                (1u, "Heavensward"),
                (5u, "Dawntrail"),
            ]);

        Assert.Equal(3, mapLookup.ExVersionCount);
        Assert.True(mapLookup.TryResolveExVersionById(0u, out var arrCn));
        Assert.Equal("重生之境", arrCn);
        Assert.True(mapLookup.TryResolveExVersionByEnglish("Heavensward", out var hwCn));
        Assert.Equal("蒼穹之禁城", hwCn);
        Assert.True(mapLookup.TryResolveExVersionByEnglish("Dawntrail", out var dtCn));
        Assert.Equal("金曦之遺輝", dtCn);

        // Expansion headers resolve in Teleport (includeTooltipCategories: false) and preserve ShowEnglish behavior.
        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: primaryRaw, FallbackRawSheets: fallbackRaw, MapLookup: mapLookup));

        Assert.True(MapTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("A Realm Reborn"),
            surfaceLookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: false,
            fitPlainText: null,
            out _,
            out var tabBytes,
            out _));
        Assert.Equal("重生之境", SeStringNodeText.DecodeSeStringPlainText(tabBytes.AsSpan(0, tabBytes.Length - 1)));

        Assert.True(MapTextPolicy.TryTranslateSeString(
            Encoding.UTF8.GetBytes("Dawntrail"),
            surfaceLookup,
            priorityOverrides: null,
            includeTooltipCategories: false,
            excludeStatusTooltips: false,
            showEnglish: true,
            fitPlainText: null,
            out _,
            out var dtBytes,
            out _));
        // ExVersion tabs stay Chinese-only even when Map.ShowEnglish is enabled (matches NativeUiPolicy).
        Assert.Equal("金曦之遺輝", SeStringNodeText.DecodeSeStringPlainText(dtBytes.AsSpan(0, dtBytes.Length - 1)));
    }

    private static NativeSurfaceLookup CreateSampleSurfaceLookup()
    {
        static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Status"] = new()
            {
                [42] = [Utf8("再生"), Utf8("持續恢復體力")],
            },
            ["PlaceName"] = new()
            {
                [27] = [Utf8("利姆薩·羅敏薩上層甲板")],
                [28] = [Utf8("利姆薩·羅敏薩下層甲板")],
                [201] = [Utf8("海霧村東北區")],
                [202] = [Utf8("秘術師公會前")],
                [203] = [Utf8("鹽灘釣場")],
                [204] = [Utf8("中薩納蘭")],
                [205] = [Utf8("魔女咖啡館\n（冒險者行會）")],
                [206] = [Utf8("芬·伊爾製革工坊")],
                [207] = [Utf8("阿斯塔利西亞號")],
                [208] = [Utf8("薩納蘭")],
                [209] = [Utf8("黑衣森林")],
            },
            ["Aetheryte"] = new()
            {
                [8] = [Utf8("利姆薩·羅敏薩乙太之光廣場")],
            },
            ["Weather"] = new()
            {
                [1] = [Utf8("碧空"), Utf8("萬里無雲的晴朗天空。")],
            },
            ["GatheringPointName"] = new()
            {
                [10] = [Utf8("礦脈"), Utf8("礦脈群")],
            },
            ["Town"] = new()
            {
                [5] = [Utf8("海霧村")],
            },
        };

        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishPlaces:
            [
                (27u, "Limsa Lominsa Upper Decks", ""),
                (28u, "Limsa Lominsa Lower Decks", ""),
                (201u, "Mist Northeast Subdivision", ""),
                (202u, "Arcanists' Guild", ""),
                (203u, "The Salt Strand", "Salt Strand"),
                (204u, "Central Thanalan", ""),
                (205u, "Carline Canopy\n(Adventurers' Guild)", ""),
                (206u, "Atelier Fen-Yll", ""),
                (207u, "The Astalicia", ""),
                (208u, "Thanalan", ""),
                (209u, "The Black Shroud", "Black Shroud"),
            ],
            englishAetherytes: [(8u, 28u, 28u, "Limsa Lominsa Aetheryte Plaza", "")],
            englishHousingAethernets: [(50u, 201u, "Mist Northeast Subdivision")],
            englishWeathers: [(1u, "Clear Skies", "The sky is clear.")],
            englishFishingSpots: [(30u, 203u, "The Salt Strand")],
            englishGatheringPoints: [(10u, "Mineral Deposit", "Mineral Deposits")],
            englishTowns: [(5u, "Mist")]);

        return NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [(42u, "Regen")],
            [],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: primaryRaw,
                MapLookup: mapLookup));
    }

    private DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            SetNodeText,
            ResizeNode,
            MeasureNode,
            (_, text) => ((ushort)Math.Min(320, Math.Max(16, text.Length * 8)), (ushort)20)));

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
        width = (ushort)Math.Min(300, Math.Max(16, (buf.Length - 1) * 6));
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
public sealed class MapHandlerGatingTests : IDisposable
{
    private readonly bool _wasServing = NativeUiRuntime.Serving;

    public void Dispose()
    {
        NativeUiRuntime.Serving = _wasServing;
        NativeUiRuntime.SetServed(null);
    }

    [Fact]
    public void IsMapInGameText_YieldsWhenNativePageClaimsOrPluginDisabled()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        config.MapSettings.Mode = DisplayMode.InGameText;

        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.True(MapTextPolicy.IsMapInGameText(config));

        // When NativePage actively serves Map, compatible native yields.
        config.MapSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Map]);
        Assert.False(MapTextPolicy.IsMapInGameText(config));

        // PageAllSheets serving claims Map even if MapSettings.Mode is InGameText.
        config.MapSettings.Mode = DisplayMode.InGameText;
        config.PageAllSheets = true;
        Assert.False(MapTextPolicy.IsMapInGameText(config));

        // Master switch off disables Map compatible native.
        config.PageAllSheets = false;
        NativeUiRuntime.Serving = false;
        config.Enabled = false;
        Assert.False(MapTextPolicy.IsMapInGameText(config));
    }

    [Fact]
    public void MapLookup_FishingSpotWithZeroPlaceId_DoesNotUseAlertColumnAsPlaceName()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["PlaceName"] = new()
            {
                [203u] = [System.Text.Encoding.UTF8.GetBytes("鹽灘")],
            },
            ["FishingSpot"] = new()
            {
                [30u] = [System.Text.Encoding.UTF8.GetBytes("感受到魚群騷動！")],
                [31u] = [System.Text.Encoding.UTF8.GetBytes("感受到大魚騷動！")],
            },
        };

        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishPlaces: [(203u, "The Salt Strand", "Salt Strand")],
            englishFishingSpots:
            [
                (30u, 203u, "The Salt Strand"),
                (31u, 0u, "Unknown Spot"),
            ]);

        Assert.True(mapLookup.TryResolveFishingSpotById(30u, out var linkedName));
        Assert.Equal("鹽灘", linkedName);
        Assert.False(mapLookup.TryResolveFishingSpotById(31u, out _));
        Assert.False(mapLookup.PlaceNameByEnglish.ContainsKey("Unknown Spot"));
    }

    [Fact]
    public void TryTranslateSeString_AndWeatherTooltip_RejectTruncatedAndGuardInteriorMacros()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["PlaceName"] = new() { [1u] = [Encoding.UTF8.GetBytes("利姆薩·羅敏薩")] },
            ["Weather"] = new() { [1u] = [Encoding.UTF8.GetBytes("晴朗")] },
        };
        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishPlaces: [(1u, "Limsa Lominsa", "Limsa Lominsa")],
            englishWeathers: [(1u, "Fair Skies", "")]);
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: primaryRaw, MapLookup: mapLookup));

        byte[] truncated = [0x02, 0x13, 0x05, 0x01];
        Assert.False(MapTextPolicy.TryTranslateSeString(
            truncated, lookup, null, false, false, false, null, out _, out _, out _));
        Assert.False(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            truncated, lookup, false, out _, out _, out _));

        byte[] colorOn = [0x02, (byte)MacroCode.ColorType, 0x03, 0xF4, 0x01, 0x03];
        byte[] colorOff = [0x02, (byte)MacroCode.ColorType, 0x01, 0x03];
        byte[] oddColor = [.. "Limsa "u8, .. colorOn, .. "Lominsa"u8];
        Assert.False(MapTextPolicy.TryTranslateSeString(
            oddColor, lookup, null, false, false, false, null, out _, out _, out _));

        byte[] link = [0x02, (byte)MacroCode.Link, 0x02, 0x01, 0x03];
        byte[] weatherWithLink = [.. "Fair "u8, .. link, .. "Skies"u8];
        Assert.False(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            weatherWithLink, lookup, false, out _, out _, out _));

        byte[] balancedWeather = [.. colorOn, .. "Fair "u8, .. colorOn, .. "Skies"u8, .. colorOff, .. colorOff];
        Assert.True(MapTextPolicy.TryTranslateWeatherTooltipSeString(
            balancedWeather, lookup, false, out _, out var weatherOut, out _));
        Assert.True(weatherOut.AsSpan(0, colorOn.Length).SequenceEqual(colorOn));
        Assert.True(weatherOut.AsSpan(weatherOut.Length - 1 - colorOff.Length, colorOff.Length).SequenceEqual(colorOff));
    }
}
