using System.Text;
using Sinophone.Data;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Unit and synthetic-SqPack tests for <see cref="DutyLookup"/> covering dynamic
/// <c>ContentFinderCondition</c> (slots 1/2, never slot 0 <c>ShortCode</c>),
/// <c>ContentFinderConditionTransient</c>, <c>ContentRoulette</c>, <c>ContentType</c>,
/// <c>ContentUICategory</c>, <c>ContentsNote</c>, <c>DeepDungeon</c>, OpenCC conversion,
/// and primary-to-fallback variant filling.
/// </summary>
public class DutyLookupTests
{
    [Fact]
    public void BuildFromSyntheticSqPack_ResolvesAllDutySheetsFallbackAndOpenCc()
    {
        // ContentFinderCondition has 3 string columns: 0=ShortCode, 1=Name, 2=NameShort.
        var cfcExh = NativeTestData.BuildExh(12, [0, 4, 8], [(0, 10_000)], 1);
        // ContentFinderConditionTransient has 1 string column: 0=Description.
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 10_000)], 1);
        // ContentRoulette has 5 string columns: 0=Name, 1=Category, 2=Unknown0, 3=Description, 4=DutyType.
        var rouletteExh = NativeTestData.BuildExh(20, [0, 4, 8, 12, 16], [(0, 1_000)], 1);
        // ContentsNote has 2 string columns: 0=Name, 1=Description.
        var twoColExh = NativeTestData.BuildExh(8, [0, 4], [(0, 1_000)], 1);

        var primaryCfcPage = NativeTestData.BuildExd(
        [
            (4u, NativeTestData.BuildPayload(12, [0, 4, 8], "d1d1", "天然要害沙斯塔夏溶洞", "沙斯塔夏溶洞"), 0),
            (500u, NativeTestData.BuildPayload(12, [0, 4, 8], "r9z1", "", ""), 0),
            (501u, NativeTestData.BuildPayload(12, [0, 4, 8], "r9z2", "Untranslated Extreme", ""), 0),
            (9999u, NativeTestData.BuildPayload(12, [0, 4, 8], "f9z9", "未來版本的新副本", "新副本"), 0),
        ]);
        var fallbackCfcPage = NativeTestData.BuildExd(
        [
            (500u, NativeTestData.BuildPayload(12, [0, 4, 8], "r9z1", "后备简体副本名", "简体简称"), 0),
            (501u, NativeTestData.BuildPayload(12, [0, 4, 8], "r9z2", "补全后的简体歼殛战", ""), 0),
            (502u, NativeTestData.BuildPayload(12, [0, 4, 8], "r9z3", "仅简体档案副本", ""), 0),
        ]);

        var primaryCfcDescPage = NativeTestData.BuildExd(
        [
            (4u, NativeTestData.BuildPayload(4, [0], "位於西拉諾西亞海岸的海蝕洞穴。"), 0),
            (500u, NativeTestData.BuildPayload(4, [0], ""), 0),
            (9999u, NativeTestData.BuildPayload(4, [0], "未來版本副本說明文字。"), 0),
        ]);
        var fallbackCfcDescPage = NativeTestData.BuildExd(
        [
            (500u, NativeTestData.BuildPayload(4, [0], "后备简体副本说明文本。"), 0),
        ]);

        var primaryRoulettePage = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(20, [0, 4, 8, 12, 16], "隨機任務：練級", "隨機任務", "", "從已開放的練級迷宮中隨機挑選一個進行挑戰。", "迷宮挑戰"), 0),
            (2u, NativeTestData.BuildPayload(20, [0, 4, 8, 12, 16], "", "隨機任務", "", "", ""), 0),
        ]);
        var fallbackRoulettePage = NativeTestData.BuildExd(
        [
            (2u, NativeTestData.BuildPayload(20, [0, 4, 8, 12, 16], "随机任务：讨伐歼灭战", "随机任务", "", "从已开放的讨伐歼灭战中随机挑选。", "讨伐歼灭战"), 0),
        ]);

        var primaryContentsNotePage = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(8, [0, 4], "迷宮挑戰", "攻略任意迷宮3次。"), 0),
        ]);
        var primaryContentTypePage = NativeTestData.BuildExd(
        [
            (2u, NativeTestData.BuildPayload(4, [0], "迷宮"), 0),
            (4u, NativeTestData.BuildPayload(4, [0], "討伐殲滅戰"), 0),
        ]);
        var primaryContentUiCategoryPage = NativeTestData.BuildExd(
        [
            (5u, NativeTestData.BuildPayload(4, [0], "大型任務"), 0),
        ]);
        var primaryDeepDungeonPage = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(4, [0], "死者宮殿"), 0),
        ]);

        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/ContentFinderCondition.exh"] = cfcExh,
            ["exd/ContentFinderCondition_0_tc.exd"] = primaryCfcPage,
            ["exd/ContentFinderConditionTransient.exh"] = singleColExh,
            ["exd/ContentFinderConditionTransient_0_tc.exd"] = primaryCfcDescPage,
            ["exd/ContentRoulette.exh"] = rouletteExh,
            ["exd/ContentRoulette_0_tc.exd"] = primaryRoulettePage,
            ["exd/ContentsNote.exh"] = twoColExh,
            ["exd/ContentsNote_0_tc.exd"] = primaryContentsNotePage,
            ["exd/ContentType.exh"] = singleColExh,
            ["exd/ContentType_0_tc.exd"] = primaryContentTypePage,
            ["exd/ContentUICategory.exh"] = singleColExh,
            ["exd/ContentUICategory_0_tc.exd"] = primaryContentUiCategoryPage,
            ["exd/DeepDungeon.exh"] = singleColExh,
            ["exd/DeepDungeon_0_tc.exd"] = primaryDeepDungeonPage,
        };
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/ContentFinderCondition.exh"] = cfcExh,
            ["exd/ContentFinderCondition_0_chs.exd"] = fallbackCfcPage,
            ["exd/ContentFinderConditionTransient.exh"] = singleColExh,
            ["exd/ContentFinderConditionTransient_0_chs.exd"] = fallbackCfcDescPage,
            ["exd/ContentRoulette.exh"] = rouletteExh,
            ["exd/ContentRoulette_0_chs.exd"] = fallbackRoulettePage,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var fallbackSource = new NativeRawPageSource(p => fallbackFiles.GetValueOrDefault(p), "chs");

        var lookup = DutyLookup.Build(
            primaryVariant: ChineseVariant.Traditional,
            conversion: ChineseConversion.None,
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            fallbackRawSheets: NativeSurfaceLookup.ReadRawActionSheets(fallbackSource),
            englishConditions:
            [
                (4u, "Sastasha", "Sastasha Short"),
                (500u, "Missing In TC Duty", "Missing Short"),
                (501u, "Untranslated Extreme", ""),
                (502u, "Fallback Only Duty", ""),
                (9999u, "Future Patch Dungeon", "Future Short"),
            ],
            englishConditionDescs:
            [
                (4u, "A sea cave off the coast of Western La Noscea."),
                (500u, "Fallback duty description text."),
                (9999u, "Future patch dungeon description."),
            ],
            englishRoulettes:
            [
                (1u, "Duty Roulette: Leveling", "Duty Roulette", "Join a randomly selected leveling dungeon.", "Dungeons"),
                (2u, "Duty Roulette: Trials", "Duty Roulette", "Join a randomly selected trial.", "Trials"),
            ],
            englishContentsNotes:
            [
                (10u, "Dungeon Master", "Complete 3 dungeons."),
            ],
            englishContentTypes:
            [
                (2u, "Dungeons"),
                (4u, "Trials"),
            ],
            englishContentUICategories:
            [
                (5u, "Raids"),
            ],
            englishDeepDungeons:
            [
                (1u, "The Palace of the Dead"),
            ]);

        Assert.Equal(5, lookup.DutyCount);
        Assert.Equal(3, lookup.DutyDescriptionCount);
        Assert.Equal(2, lookup.RouletteCount);
        Assert.Equal(1, lookup.ContentsNoteCount);
        Assert.Equal(1, lookup.DeepDungeonCount);
        Assert.True(lookup.CategoryLabelCount >= 3);

        // ContentFinderCondition resolves slot 1 (Name) and slot 2 (NameShort), never slot 0 (ShortCode).
        Assert.True(lookup.TryResolveDutyNameById(4u, out var sastasha));
        Assert.Equal("天然要害沙斯塔夏溶洞", sastasha);
        Assert.False(lookup.TryResolveDutyNameByEnglish("d1d1", out _, out _));

        Assert.True(lookup.TryResolveDutyNameByEnglish("  sastasha ", out var byName, out var byNameId));
        Assert.Equal("天然要害沙斯塔夏溶洞", byName);
        Assert.Equal(4u, byNameId);

        Assert.True(lookup.TryResolveDutyNameByEnglish("Sastasha Short", out var byShort, out var byShortId));
        Assert.Equal("沙斯塔夏溶洞", byShort);
        Assert.Equal(4u, byShortId);

        // Future-patch duty ID resolves dynamically.
        Assert.True(lookup.TryResolveDutyNameById(9999u, out var futureDuty));
        Assert.Equal("未來版本的新副本", futureDuty);
        Assert.True(lookup.TryResolveDutyDescriptionById(9999u, out var futureDesc));
        Assert.Equal("未來版本副本說明文字。", futureDesc);

        // Fallback archive fills empty, untranslated, and missing rows with Simplified -> Traditional OpenCC.
        Assert.True(lookup.TryResolveDutyNameById(500u, out var fbEmpty));
        Assert.Equal(ChineseConverter.Convert("后备简体副本名", ChineseConversion.SimplifiedToTraditional), fbEmpty);
        Assert.True(lookup.TryResolveDutyDescriptionById(500u, out var fbDesc));
        Assert.Equal(ChineseConverter.Convert("后备简体副本说明文本。", ChineseConversion.SimplifiedToTraditional), fbDesc);
        Assert.True(lookup.TryResolveDutyNameById(501u, out var fbUntranslated));
        Assert.Equal(ChineseConverter.Convert("补全后的简体歼殛战", ChineseConversion.SimplifiedToTraditional), fbUntranslated);
        Assert.True(lookup.TryResolveDutyNameById(502u, out var fbOnly));
        Assert.Equal(ChineseConverter.Convert("仅简体档案副本", ChineseConversion.SimplifiedToTraditional), fbOnly);

        // ContentRoulette name, description, and fallback.
        Assert.True(lookup.TryResolveRouletteNameById(1u, out var levelingName));
        Assert.Equal("隨機任務：練級", levelingName);
        Assert.True(lookup.TryResolveRouletteDescriptionById(1u, out var levelingDesc));
        Assert.Equal("從已開放的練級迷宮中隨機挑選一個進行挑戰。", levelingDesc);
        Assert.True(lookup.TryResolveRouletteNameById(2u, out var fbRoulette));
        Assert.Equal(ChineseConverter.Convert("随机任务：讨伐歼灭战", ChineseConversion.SimplifiedToTraditional), fbRoulette);
        Assert.True(lookup.TryResolveRouletteDescriptionByEnglish("Join a randomly selected trial.", out var fbRouletteDesc));
        Assert.Equal(ChineseConverter.Convert("从已开放的讨伐歼灭战中随机挑选。", ChineseConversion.SimplifiedToTraditional), fbRouletteDesc);

        // ContentType, ContentUICategory, ContentsNote, DeepDungeon.
        Assert.True(lookup.TryResolveCategoryLabelByEnglish("Dungeons", out var dungeonsCat));
        Assert.Equal("迷宮挑戰", dungeonsCat);
        Assert.True(lookup.TryResolveCategoryLabelByEnglish("Raids", out var raidsCat));
        Assert.Equal("大型任務", raidsCat);
        Assert.True(lookup.TryResolveContentsNoteNameByEnglish("Dungeon Master", out var noteName));
        Assert.Equal("迷宮挑戰", noteName);
        Assert.True(lookup.TryResolveContentsNoteDescriptionByEnglish("Complete 3 dungeons.", out var noteDesc));
        Assert.Equal("攻略任意迷宮3次。", noteDesc);
        Assert.True(lookup.TryResolveDeepDungeonNameByEnglish("The Palace of the Dead", out var potd));
        Assert.Equal("死者宮殿", potd);
    }

    [Fact]
    public void NativeSurfaceLookupBuild_AppliesOutputOpenCcConversionToDutyNamesAndDescriptions()
    {
        var cfcExh = NativeTestData.BuildExh(12, [0, 4, 8], [(0, 100)], 1);
        var descExh = NativeTestData.BuildExh(4, [0], [(0, 100)], 1);

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/ContentFinderCondition.exh"] = cfcExh,
            ["exd/ContentFinderCondition_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (4u, NativeTestData.BuildPayload(12, [0, 4, 8], "d1d1", "天然要害沙斯塔夏溶洞", "沙斯塔夏"), 0),
            ]),
            ["exd/ContentFinderConditionTransient.exh"] = descExh,
            ["exd/ContentFinderConditionTransient_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (4u, NativeTestData.BuildPayload(4, [0], "位於西拉諾西亞海岸的海蝕洞穴。"), 0),
            ]),
        };

        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");

        var surfaceLookup = NativeSurfaceLookup.Build(
            primaryVariant: ChineseVariant.Traditional,
            conversion: ChineseConversion.TraditionalToSimplified,
            englishActions: [],
            englishTraits: [],
            englishCommands: [],
            englishStatuses: [],
            englishPlaces: [],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source)));

        Assert.True(surfaceLookup.Duties.TryResolveDutyNameById(4u, out var cnName));
        Assert.Equal(ChineseConverter.Convert("天然要害沙斯塔夏溶洞", ChineseConversion.TraditionalToSimplified), cnName);

        Assert.True(surfaceLookup.Duties.TryResolveDutyDescriptionById(4u, out var cnDesc));
        Assert.Equal(ChineseConverter.Convert("位於西拉諾西亞海岸的海蝕洞穴。", ChineseConversion.TraditionalToSimplified), cnDesc);
    }

    [Fact]
    public void Build_IgnoresReservedPlaceholderRowsAndSlotZeroShortCodes()
    {
        var cfcExh = NativeTestData.BuildExh(12, [0, 4, 8], [(0, 100)], 1);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/ContentFinderCondition.exh"] = cfcExh,
            ["exd/ContentFinderCondition_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (1u, NativeTestData.BuildPayload(12, [0, 4, 8], "d1d1", "_rsv_1_-1_1_0_0_S", ""), 0),
                (2u, NativeTestData.BuildPayload(12, [0, 4, 8], "純中文編碼不應讀取", "", ""), 0),
            ]),
        };
        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");

        var lookup = DutyLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source));

        Assert.Equal(0, lookup.DutyCount);
        Assert.False(lookup.TryResolveDutyNameById(1u, out _));
        Assert.False(lookup.TryResolveDutyNameById(2u, out _));
    }

    [Fact]
    public void ExtractCleanTextAndNormalizeKey_MapSeStringHyphenAndNonBreakingSpace()
    {
        byte[] rawCn =
        [
            .. Encoding.UTF8.GetBytes("托托"),
            0x02, 0x1F, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("拉克"),
            0x02, 0x1D, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("千獄"),
        ];

        Assert.Equal("托托-拉克 千獄", DutyLookup.ExtractCleanText(rawCn));
        Assert.Equal("The Thousand Maws of Toto-Rak", DutyLookup.NormalizeKey("The\u00A0Thousand\u00A0Maws of Toto-Rak"));
        Assert.Equal("The Thousand Maws of Toto-Rak", DutyLookup.NormalizeKey("The Thousand Maws\rof Toto-\rRak"));
    }

    [Fact]
    public void TryGetEnglishDescriptions_ExposesNormalizedEnglishForStaleSelectionVerification()
    {
        var lookup = DutyLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: null,
            englishConditionDescs: [(4u, "A sea cave\u00A0off the coast.")],
            englishRoulettes: [(1u, "Duty Roulette: Leveling", "Duty Roulette", "Join a randomly\u00A0selected dungeon.", "Dungeons")]);

        Assert.True(lookup.TryGetEnglishDutyDescription(4u, out var dutyDesc));
        Assert.Equal("A sea cave off the coast.", dutyDesc);
        Assert.True(lookup.TryGetEnglishRouletteDescription(1u, out var rouletteDesc));
        Assert.Equal("Join a randomly selected dungeon.", rouletteDesc);
    }

    [Fact]
    public void Lookups_RetryWithoutSoftHyphenWraps_AcrossDutyRouletteNoteCategoryAndDeepDungeon()
    {
        var cfcExh = NativeTestData.BuildExh(12, [0, 4, 8], [(0, 100)], 1);
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100)], 1);
        var rouletteExh = NativeTestData.BuildExh(20, [0, 4, 8, 12, 16], [(0, 100)], 1);
        var twoColExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/ContentFinderCondition.exh"] = cfcExh,
            ["exd/ContentFinderCondition_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (10u, NativeTestData.BuildPayload(12, [0, 4, 8], "d1", "神兵破壞作戰", ""), 0),
            ]),
            ["exd/ContentFinderConditionTransient.exh"] = singleColExh,
            ["exd/ContentFinderConditionTransient_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (10u, NativeTestData.BuildPayload(4, [0], "擊敗古代兵器重現的威脅。"), 0),
            ]),
            ["exd/ContentRoulette.exh"] = rouletteExh,
            ["exd/ContentRoulette_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (3u, NativeTestData.BuildPayload(20, [0, 4, 8, 12, 16], "隨機任務：導師", "隨機任務", "", "加入各種不同類型的副本挑戰。", "高難度任務"), 0),
            ]),
            ["exd/ContentsNote.exh"] = twoColExh,
            ["exd/ContentsNote_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (12u, NativeTestData.BuildPayload(8, [0, 4], "魔物討伐專家", "在世界各地討伐各種魔物。"), 0),
            ]),
            ["exd/ContentType.exh"] = singleColExh,
            ["exd/ContentType_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (7u, NativeTestData.BuildPayload(4, [0], "高難度討伐"), 0),
            ]),
            ["exd/DeepDungeon.exh"] = singleColExh,
            ["exd/DeepDungeon_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (2u, NativeTestData.BuildPayload(4, [0], "天之御柱"), 0),
            ]),
        };

        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");
        var lookup = DutyLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source),
            englishConditions: [(10u, "The Weapon's Refrain (Ultimate)", "")],
            englishConditionDescs: [(10u, "Defeat the dread manifestations of ancient weaponry.")],
            englishRoulettes: [(3u, "Duty Roulette: Mentor", "Duty Roulette", "Participate in an extraordinary assortment of duties.", "High-end Duty")],
            englishContentsNotes: [(12u, "Extraordinary Vanquisher", "Vanquish extraordinary adversaries across Eorzea.")],
            englishContentTypes: [(7u, "High-end Challenges")],
            englishDeepDungeons: [(2u, "Heaven-on-High")]);

        // Wrapped descriptions with WordWrap soft-hyphen breaks (-\r / -\n / -\r\n) resolve cleanly.
        Assert.True(lookup.TryResolveDutyDescriptionByEnglish("Defeat the dread manifes-\rtations of ancient weaponry.", out var dutyDesc));
        Assert.Equal("擊敗古代兵器重現的威脅。", dutyDesc);
        Assert.True(lookup.TryResolveRouletteDescriptionByEnglish("Participate in an extraor-\ndinary assortment of duties.", out var rouletteDesc));
        Assert.Equal("加入各種不同類型的副本挑戰。", rouletteDesc);
        Assert.True(lookup.TryResolveContentsNoteDescriptionByEnglish("Vanquish extraor-\r\ndinary adversaries across Eorzea.", out var noteDesc));
        Assert.Equal("在世界各地討伐各種魔物。", noteDesc);

        // Wrapped names/categories with soft-hyphens and real intra-word dashes both resolve cleanly.
        Assert.True(lookup.TryResolveDutyNameByEnglish("The Weapon's Re-\rfrain (Ultimate)", out var dutyName, out var dutyId));
        Assert.Equal("神兵破壞作戰", dutyName);
        Assert.Equal(10u, dutyId);
        Assert.True(lookup.TryResolveRouletteNameByEnglish("Duty Rou-\rlette: Mentor", out var rouletteName, out var rouletteId));
        Assert.Equal("隨機任務：導師", rouletteName);
        Assert.Equal(3u, rouletteId);
        Assert.True(lookup.TryResolveContentsNoteNameByEnglish("Extraor-\rdinary Vanquisher", out var noteName));
        Assert.Equal("魔物討伐專家", noteName);
        Assert.True(lookup.TryResolveCategoryLabelByEnglish("High-\rend Challenges", out var catName));
        Assert.Equal("高難度討伐", catName);
        Assert.True(lookup.TryResolveDeepDungeonNameByEnglish("Heaven-\ron-High", out var ddName));
        Assert.Equal("天之御柱", ddName);
    }
}
