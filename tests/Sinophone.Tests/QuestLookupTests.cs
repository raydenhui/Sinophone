using System.Buffers.Binary;
using System.Text;
using Sinophone.Data;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Unit and synthetic-SqPack tests for <see cref="QuestLookup"/> covering dynamic <c>Quest</c>
/// (<c>65536 + ushort</c> and exact-name fallback), <c>Leve</c>, <c>JournalCategory</c>/<c>Genre</c>/
/// <c>Section</c>, OpenCC + fallback variant conversion, and on-demand LRU-cached
/// <c>quest/{dir}/{id}</c> <c>_TODO_</c>/<c>_SEQ_</c> script loading.
/// </summary>
public class QuestLookupTests
{
    [Theory]
    [InlineData(0u, 0u)]
    [InlineData(1u, 65_537u)]
    [InlineData(647u, 66_183u)]
    [InlineData(65_537u, 65_537u)]
    [InlineData(79_999u, 79_999u)]
    public void NormalizeQuestRowId_HandlesCompactUshortAndCanonicalRowIds(uint raw, uint expected)
        => Assert.Equal(expected, QuestLookup.NormalizeQuestRowId(raw));

    [Theory]
    [InlineData(65_537u, "ManFst001_00001", "quest/000/ManFst001_00001")]
    [InlineData(66_183u, "ClsAlc350_00647", "quest/006/ClsAlc350_00647")]
    [InlineData(70_866u, "BanYok001_05330", "quest/053/BanYok001_05330")]
    [InlineData(79_999u, "FuturePatchQuest", "quest/144/FuturePatchQuest")]
    [InlineData(65_537u, "", null)]
    [InlineData(65_537u, "../escape", null)]
    [InlineData(65_537u, "sub/dir", null)]
    public void BuildQuestScriptSheetPath_ResolvesBucketAndRejectsUnsafePaths(
        uint rowId,
        string scriptId,
        string? expected)
        => Assert.Equal(expected, QuestLookup.BuildQuestScriptSheetPath(rowId, scriptId));

    [Fact]
    public void BuildFromSyntheticSqPack_ResolvesQuestsLevesJournalLabelsFallbackAndOpenCc()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 20_000)], 1);
        var leveExh = NativeTestData.BuildExh(8, [0, 4], [(0, 10_000)], 1);
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 1_000)], 1);

        var primaryQuestPage = NativeTestData.BuildExd(
        [
            (65_537u, NativeTestData.BuildPayload(8, [0, 4], "初出茅廬", "ManFst001_00001"), 0),
            (66_000u, NativeTestData.BuildPayload(8, [0, 4], "", "EmptyPrimary_00464"), 0),
            (66_001u, NativeTestData.BuildPayload(8, [0, 4], "Untranslated English Quest", "Untranslated_00465"), 0),
            (79_888u, NativeTestData.BuildPayload(8, [0, 4], "未來版本的新任務", "FuturePatch_14352"), 0),
        ]);
        var fallbackQuestPage = NativeTestData.BuildExd(
        [
            (66_000u, NativeTestData.BuildPayload(8, [0, 4], "后备简体任务名", "EmptyPrimary_00464"), 0),
            (66_001u, NativeTestData.BuildPayload(8, [0, 4], "补全后的简体任务", "Untranslated_00465"), 0),
            (66_002u, NativeTestData.BuildPayload(8, [0, 4], "仅存在于简体档案的任务", "FallbackOnly_00466"), 0),
        ]);

        var primaryLevePage = NativeTestData.BuildExd(
        [
            (101u, NativeTestData.BuildPayload(8, [0, 4], "討伐魔物委託", "前往黑衣森林討伐指定魔物。"), 0),
        ]);
        var primaryCategoryPage = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(4, [0], "主線任務"), 0),
        ]);
        var primaryGenrePage = NativeTestData.BuildExd(
        [
            (2u, NativeTestData.BuildPayload(4, [0], "第七靈災篇"), 0),
        ]);
        var primarySectionPage = NativeTestData.BuildExd(
        [
            (3u, NativeTestData.BuildPayload(4, [0], "主要任務"), 0),
        ]);

        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = primaryQuestPage,
            ["exd/Leve.exh"] = leveExh,
            ["exd/Leve_0_tc.exd"] = primaryLevePage,
            ["exd/JournalCategory.exh"] = singleColExh,
            ["exd/JournalCategory_0_tc.exd"] = primaryCategoryPage,
            ["exd/JournalGenre.exh"] = singleColExh,
            ["exd/JournalGenre_0_tc.exd"] = primaryGenrePage,
            ["exd/JournalSection.exh"] = singleColExh,
            ["exd/JournalSection_0_tc.exd"] = primarySectionPage,
        };
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_chs.exd"] = fallbackQuestPage,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var fallbackSource = new NativeRawPageSource(p => fallbackFiles.GetValueOrDefault(p), "chs");

        var lookup = QuestLookup.Build(
            primaryVariant: ChineseVariant.Traditional,
            conversion: ChineseConversion.None,
            englishQuests:
            [
                (65_537u, "Close to Home", "ManFst001_00001"),
                (66_000u, "Missing In TC", "EmptyPrimary_00464"),
                (66_001u, "Untranslated In TC", "Untranslated_00465"),
                (66_002u, "Fallback Only Quest", "FallbackOnly_00466"),
                (79_888u, "Future Patch Quest", "FuturePatch_14352"),
            ],
            englishLeves:
            [
                (101u, "Slay the Spriggans", "Venture into the Black Shroud and slay the spriggans."),
            ],
            englishJournalCategories: [(1u, "Main Scenario Quests")],
            englishJournalGenres: [(2u, "Seventh Umbral Era")],
            englishJournalSections: [(3u, "Main Scenario")],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            fallbackRawSheets: NativeSurfaceLookup.ReadRawActionSheets(fallbackSource));

        Assert.Equal(5, lookup.QuestCount);
        Assert.Equal(1, lookup.LeveCount);
        Assert.Equal(3, lookup.JournalLabelCount);

        // Compact ushort ID (1 -> 65537) and canonical row ID both resolve.
        Assert.True(lookup.TryResolveQuestNameById(1u, out var compactCn));
        Assert.True(lookup.TryResolveQuestNameById(65_537u, out var fullCn));
        Assert.Equal("初出茅廬", compactCn);
        Assert.Equal(compactCn, fullCn);

        // Future-patch quest ID resolves dynamically.
        Assert.True(lookup.TryResolveQuestNameById(79_888u, out var futureCn));
        Assert.Equal("未來版本的新任務", futureCn);

        // Exact English name fallback (for JournalAccept / JournalResult without QuestId on agent).
        Assert.True(lookup.TryResolveQuestNameByEnglish("  close to home ", out var byNameCn, out var byNameId));
        Assert.Equal("初出茅廬", byNameCn);
        Assert.Equal(65_537u, byNameId);

        // Fallback archive fills empty, untranslated, and missing rows with Simplified -> Traditional OpenCC.
        Assert.True(lookup.TryResolveQuestNameById(66_000u, out var fbEmpty));
        Assert.Equal(ChineseConverter.Convert("后备简体任务名", ChineseConversion.SimplifiedToTraditional), fbEmpty);

        Assert.True(lookup.TryResolveQuestNameById(66_001u, out var fbUntranslated));
        Assert.Equal(ChineseConverter.Convert("补全后的简体任务", ChineseConversion.SimplifiedToTraditional), fbUntranslated);

        Assert.True(lookup.TryResolveQuestNameById(66_002u, out var fbMissing));
        Assert.Equal(ChineseConverter.Convert("仅存在于简体档案的任务", ChineseConversion.SimplifiedToTraditional), fbMissing);

        // Leve name + description.
        Assert.True(lookup.TryResolveLeveNameById(101u, out var leveName));
        Assert.Equal("討伐魔物委託", leveName);
        Assert.True(lookup.TryResolveLeveNameByEnglish("Slay the Spriggans", out var leveByEn));
        Assert.Equal("討伐魔物委託", leveByEn);
        Assert.True(lookup.TryResolveLeveDescriptionById(101u, out var leveDesc));
        Assert.Equal("前往黑衣森林討伐指定魔物。", leveDesc);

        // Journal categories/genres/sections.
        Assert.True(lookup.TryResolveJournalLabel("Main Scenario Quests", out var cat));
        Assert.Equal("主線任務", cat);
        Assert.True(lookup.TryResolveJournalLabel("Seventh Umbral Era", out var genre));
        Assert.Equal("第七靈災篇", genre);
        Assert.True(lookup.TryResolveJournalLabel("Main Scenario", out var section));
        Assert.Equal("主要任務", section);
    }

    [Fact]
    public void OnDemandQuestScriptLookup_LoadsTodoAndSeqRowsLazilyWithFallbackOpenCcPlayerNameAndLruEviction()
    {
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);

        // Quest 65537 (quest/000/ManFst001_00001):
        // - _TODO_00: present in primary TC
        // - _SEQ_00: missing in primary TC -> filled from fallback CN + converted to TC
        // - _QIB_TODO_01: present in primary TC
        // - _000_010_BADERON: dialogue row (must NOT be indexed as QuestDetails)
        var clientScript1 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_TODO_00", "Speak with Baderon at the Drowning Wench."), 0),
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", "Baderon wishes to introduce you to Limsa Lominsa."), 0),
            (2u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_QIB_TODO_01", "Defeat the invading Sahagin."), 0),
            (3u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_000_010_BADERON", "Welcome to the Drowning Wench, adventurer!"), 0),
        ]);
        var primaryScript1 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_TODO_00", "與沉溺海豚亭的巴德龍對話。"), 0),
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", ""), 0), // empty -> fallback
            (2u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_QIB_TODO_01", "擊退來襲的魚人族。"), 0),
            (3u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_000_010_BADERON", "歡迎來到沉溺海豚亭，冒險者！"), 0),
        ]);
        var fallbackScript1 = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", "巴德龙想为你介绍利姆萨·罗敏萨。"), 0),
        ]);

        // Two additional scripts to verify bounded LRU eviction (maxCachedScripts = 2).
        var clientScript2 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q2_00002_TODO_00", "Deliver the letter."), 0),
        ]);
        var primaryScript2 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q2_00002_TODO_00", "遞交信件。"), 0),
        ]);
        var clientScript3 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q3_00003_TODO_00", "Return to the guild."), 0),
        ]);
        var primaryScript3 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q3_00003_TODO_00", "返回公會。"), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_en.exd"] = clientScript1,
            ["exd/quest/000/Q2_00002.exh"] = scriptExh,
            ["exd/quest/000/Q2_00002_0_en.exd"] = clientScript2,
            ["exd/quest/000/Q3_00003.exh"] = scriptExh,
            ["exd/quest/000/Q3_00003_0_en.exd"] = clientScript3,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_tc.exd"] = primaryScript1,
            ["exd/quest/000/Q2_00002.exh"] = scriptExh,
            ["exd/quest/000/Q2_00002_0_tc.exd"] = primaryScript2,
            ["exd/quest/000/Q3_00003.exh"] = scriptExh,
            ["exd/quest/000/Q3_00003_0_tc.exd"] = primaryScript3,
        };
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_chs.exd"] = fallbackScript1,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var fallbackSource = new NativeRawPageSource(p => fallbackFiles.GetValueOrDefault(p), "chs");

        var primaryReads = 0;
        var lookup = QuestLookup.Build(
            primaryVariant: ChineseVariant.Traditional,
            conversion: ChineseConversion.None,
            englishQuests:
            [
                (65_537u, "Close to Home", "ManFst001_00001"),
                (65_538u, "Second Quest", "Q2_00002"),
                (65_539u, "Third Quest", "Q3_00003"),
            ],
            readPrimarySheet: sheet =>
            {
                primaryReads++;
                return primarySource.ReadSheetStrings(sheet);
            },
            readFallbackSheet: fallbackSource.ReadSheetStrings,
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en",
            maxCachedScripts: 2);

        // Zero startup reads before first quest detail lookup.
        Assert.Equal(0, primaryReads);
        Assert.Equal(0, lookup.CachedScriptCount);

        // First lookup lazily loads quest/000/ManFst001_00001 (supporting compact ushort ID 1).
        Assert.True(lookup.TryResolveQuestDetailLine(1u, "Speak with Baderon at the Drowning Wench.", null, out var todo));
        Assert.Equal("與沉溺海豚亭的巴德龍對話。", todo);
        Assert.Equal(1, primaryReads);
        Assert.Equal(1, lookup.CachedScriptCount);

        // Second lookup on same quest hits cache (zero extra disk reads) and resolves fallback-converted _SEQ_ + _QIB_TODO_.
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Baderon wishes to introduce you to Limsa Lominsa.", null, out var seq));
        Assert.Equal(ChineseConverter.Convert("巴德龙想为你介绍利姆萨·罗敏萨。", ChineseConversion.SimplifiedToTraditional), seq);
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Defeat the invading Sahagin.", null, out var qibTodo));
        Assert.Equal("擊退來襲的魚人族。", qibTodo);
        Assert.Equal(1, primaryReads);

        // Non-quest dialogue row is NOT returned by QuestDetails script lookup.
        Assert.False(lookup.TryResolveQuestDetailLine(65_537u, "Welcome to the Drowning Wench, adventurer!", null, out _));

        // Loading quest 2 and quest 3 respects maxCachedScripts = 2 (evicting oldest LRU entry).
        Assert.True(lookup.TryResolveQuestDetailLine(65_538u, "Deliver the letter.", null, out var q2Todo));
        Assert.Equal("遞交信件。", q2Todo);
        Assert.Equal(2, lookup.CachedScriptCount);

        Assert.True(lookup.TryResolveQuestDetailLine(65_539u, "Return to the guild.", null, out var q3Todo));
        Assert.Equal("返回公會。", q3Todo);
        Assert.Equal(2, lookup.CachedScriptCount);
        Assert.Equal(3, primaryReads);

        // Re-requesting evicted quest 1 triggers a fresh read.
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Speak with Baderon at the Drowning Wench.", null, out _));
        Assert.Equal(4, primaryReads);
    }

    [Fact]
    public void Build_AppliesOutputOpenCcConversionToQuestNamesAndScripts()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 100)], 1);
        var page = NativeTestData.BuildExd(
        [
            (65_537u, NativeTestData.BuildPayload(8, [0, 4], "歡迎來到艾奧傑亞", "ManFst001_00001"), 0),
        ]);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = page,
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

        Assert.True(surfaceLookup.Quests.TryResolveQuestNameById(65_537u, out var simplified));
        Assert.Equal(ChineseConverter.Convert("歡迎來到艾奧傑亞", ChineseConversion.TraditionalToSimplified), simplified);
    }

    [Fact]
    public void ExtractCleanTextAndNormalizeKey_MapSeStringHyphenAndNonBreakingSpace()
    {
        // "托托<Hyphen>拉克<NBSP>千獄"
        byte[] rawCn =
        [
            .. Encoding.UTF8.GetBytes("托托"),
            0x02, 0x1F, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("拉克"),
            0x02, 0x1D, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("千獄"),
        ];

        Assert.Equal("托托-拉克 千獄", QuestLookup.ExtractCleanText(rawCn));
        Assert.Equal("Close to Home", QuestLookup.NormalizeKey("Close\u00A0to\u00A0Home"));
    }

    [Theory]
    [InlineData("Complete", false)]
    [InlineData("Decline", false)]
    [InlineData("Accept", false)]
    [InlineData("Rewards", false)]
    [InlineData("Optional Rewards", false)]
    [InlineData("Allagan Bronze Piece", false)]
    [InlineData("Lv. 90", false)]
    [InlineData("Slay spriggans.", true)]
    [InlineData("Speak with Baderon.", true)]
    [InlineData("Deliver the sealed letter to Baderon at the Drowning Wench", true)]
    public void IsEligibleForDialogueFallback_GatesShortChromeLabelsAndAcceptsQuestSentences(string key, bool expected)
        => Assert.Equal(expected, QuestLookup.IsEligibleForDialogueFallback(key));

    [Fact]
    public void TryResolveQuestDetailLineForAny_SkipsDialogueStoreFallbackForShortChromeLabels()
    {
        var artifact = new TranslationArtifact
        {
            Language = "tc",
            Scripts = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal)
            {
                ["TEXT_TEST_00001_000_010"] = new() { English = "Complete", Text = "完成了！" },
                ["TEXT_TEST_00001_000_020"] = new() { English = "Allagan Bronze Piece", Text = "亞拉戈青銅幣" },
                ["TEXT_TEST_00001_000_030"] = new() { English = "Speak with Baderon at the Drowning Wench.", Text = "與沉溺海豚亭的巴德龍對話。" },
            },
        };
        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            [],
            ChineseVariant.Traditional,
            new FakePluginLog());
        Assert.NotNull(store);

        Assert.False(QuestLookup.Empty.TryResolveQuestDetailLineForAny([], "Complete", store, out _));
        Assert.False(QuestLookup.Empty.TryResolveQuestDetailLineForAny([], "Allagan Bronze Piece", store, out _));
        Assert.True(QuestLookup.Empty.TryResolveQuestDetailLineForAny([], "Speak with Baderon at the Drowning Wench.", store, out var sentence));
        Assert.Equal("與沉溺海豚亭的巴德龍對話。", sentence);
    }
}
