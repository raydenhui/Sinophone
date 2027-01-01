using System.Buffers.Binary;
using System.Text;
using Lumina.Text.Payloads;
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
    public async Task OnDemandQuestScriptLookup_LoadsTodoAndSeqRowsLazilyWithFallbackOpenCcPlayerNameAndLruEviction()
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
        var fallbackReads = 0;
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
                Interlocked.Increment(ref primaryReads);
                return primarySource.ReadSheetStrings(sheet);
            },
            readFallbackSheet: sheet =>
            {
                Interlocked.Increment(ref fallbackReads);
                return fallbackSource.ReadSheetStrings(sheet);
            },
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en",
            maxCachedScripts: 2);

        // Zero startup reads before first quest detail lookup.
        Assert.Equal(0, primaryReads);
        Assert.Equal(0, fallbackReads);
        Assert.Equal(0, lookup.CachedScriptCount);
        Assert.Equal(0, lookup.ScriptLoadVersion);

        // First lookup queues quest/000/ManFst001_00001 asynchronously (supporting compact ushort ID 1).
        Assert.False(lookup.TryResolveQuestDetailLine(1u, "Speak with Baderon at the Drowning Wench.", null, out _));
        await lookup.WaitForPendingScriptsAsync();

        Assert.Equal(1, primaryReads);
        Assert.Equal(1, fallbackReads); // quest 1 had an empty primary _SEQ_00 row
        Assert.Equal(1, lookup.CachedScriptCount);
        Assert.Equal(1, lookup.ScriptLoadVersion);

        Assert.True(lookup.TryResolveQuestDetailLine(1u, "Speak with Baderon at the Drowning Wench.", null, out var todo));
        Assert.Equal("與沉溺海豚亭的巴德龍對話。", todo);

        // Second lookup on same quest hits cache (zero extra disk reads) and resolves fallback-converted _SEQ_ + _QIB_TODO_.
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Baderon wishes to introduce you to Limsa Lominsa.", null, out var seq));
        Assert.Equal(ChineseConverter.Convert("巴德龙想为你介绍利姆萨·罗敏萨。", ChineseConversion.SimplifiedToTraditional), seq);
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Defeat the invading Sahagin.", null, out var qibTodo));
        Assert.Equal("擊退來襲的魚人族。", qibTodo);
        Assert.Equal(1, primaryReads);

        // Non-quest dialogue row is NOT returned by QuestDetails script lookup.
        Assert.False(lookup.TryResolveQuestDetailLine(65_537u, "Welcome to the Drowning Wench, adventurer!", null, out _));

        // Loading quest 2 and quest 3 respects maxCachedScripts = 2 (evicting oldest LRU entry)
        // and skips fallback reads when primary translates every row.
        Assert.False(lookup.TryResolveQuestDetailLine(65_538u, "Deliver the letter.", null, out _));
        await lookup.WaitForPendingScriptsAsync();
        Assert.True(lookup.TryResolveQuestDetailLine(65_538u, "Deliver the letter.", null, out var q2Todo));
        Assert.Equal("遞交信件。", q2Todo);
        Assert.Equal(2, lookup.CachedScriptCount);
        Assert.Equal(1, fallbackReads);

        Assert.False(lookup.TryResolveQuestDetailLine(65_539u, "Return to the guild.", null, out _));
        await lookup.WaitForPendingScriptsAsync();
        Assert.True(lookup.TryResolveQuestDetailLine(65_539u, "Return to the guild.", null, out var q3Todo));
        Assert.Equal("返回公會。", q3Todo);
        Assert.Equal(2, lookup.CachedScriptCount);
        Assert.Equal(3, primaryReads);
        Assert.Equal(1, fallbackReads);

        // Re-requesting evicted quest 1 triggers a fresh async read.
        Assert.False(lookup.TryResolveQuestDetailLine(65_537u, "Speak with Baderon at the Drowning Wench.", null, out _));
        await lookup.WaitForPendingScriptsAsync();
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Speak with Baderon at the Drowning Wench.", null, out _));
        Assert.Equal(4, primaryReads);
        Assert.Equal(2, fallbackReads);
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

    [Theory]
    [InlineData("Hello\rworld", "Hello world")]
    [InlineData("Hello\r\nworld", "Hello world")]
    [InlineData("First paragraph.\r\rSecond paragraph.", "First paragraph. Second paragraph.")]
    [InlineData("First paragraph.\n\nSecond paragraph.", "First paragraph. Second paragraph.")]
    [InlineData("prepare to re-\renter the island", "prepare to re-enter the island")]
    [InlineData("prepare to re-\nenter the island", "prepare to re-enter the island")]
    [InlineData("behind the mask─\rthe truth waits", "behind the mask─the truth waits")]
    [InlineData("step one -\rstep two", "step one - step two")]
    public void NormalizeKey_CollapsesWordWrapBreaksAndPreservesIntraWordDashes(string input, string expected)
        => Assert.Equal(expected, QuestLookup.NormalizeKey(input));

    [Fact]
    public async Task TryResolveQuestDetailLine_MatchesWrappedMultiParagraphHyphenAndSoftHyphenDescriptions()
    {
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        byte[] newLineSe = [0x02, 0x10, 0x01, 0x03];

        static byte[] JoinWithTwoNewLines(string part1, byte[] nl, string part2)
        {
            var b1 = Encoding.UTF8.GetBytes(part1);
            var b2 = Encoding.UTF8.GetBytes(part2);
            var buf = new byte[b1.Length + nl.Length * 2 + b2.Length];
            Buffer.BlockCopy(b1, 0, buf, 0, b1.Length);
            Buffer.BlockCopy(nl, 0, buf, b1.Length, nl.Length);
            Buffer.BlockCopy(nl, 0, buf, b1.Length + nl.Length, nl.Length);
            Buffer.BlockCopy(b2, 0, buf, b1.Length + nl.Length * 2, b2.Length);
            return buf;
        }

        static byte[] BuildRawScriptRow(string key, byte[] textBytes)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            var payload = new byte[8 + keyBytes.Length + 1 + textBytes.Length + 1];
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), 0u);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4, 4), (uint)(keyBytes.Length + 1));
            Buffer.BlockCopy(keyBytes, 0, payload, 8, keyBytes.Length);
            Buffer.BlockCopy(textBytes, 0, payload, 8 + keyBytes.Length + 1, textBytes.Length);
            return payload;
        }

        var neverreapEn = JoinWithTwoNewLines(
            "You are ready to re-enter Neverreap behind the mask─the sacred island of the Vanu awaits your extraordinary courage.",
            newLineSe,
            "※Neverreap can be accessed via the Duty Finder.");
        var neverreapTc = JoinWithTwoNewLines(
            "可以進入不獲島了。突破空中神域不獲島。",
            newLineSe,
            "※可以透過任務搜尋器參加。");

        var noSlowingDownEn = JoinWithTwoNewLines(
            "Alpha urges you to steel yourself before entering Sigmascape V1.0 and confronting the phantom train.",
            newLineSe,
            "※Sigmascape V1.0 can be accessed via the Duty Finder.");
        var noSlowingDownTc = JoinWithTwoNewLines(
            "和阿爾法進行了交談。做好充分的準備，前往西格瑪幻境，擊敗西格瑪1！",
            newLineSe,
            "※可以透過任務搜尋器參加。");

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/021/HeaVny002_02112.exh"] = scriptExh,
            ["exd/quest/021/HeaVny002_02112_0_en.exd"] = NativeTestData.BuildExd(
            [
                (2u, BuildRawScriptRow("TEXT_HEAVNY002_02112_SEQ_02", neverreapEn), 0),
            ]),
            ["exd/quest/030/StmBdr202_03032.exh"] = scriptExh,
            ["exd/quest/030/StmBdr202_03032_0_en.exd"] = NativeTestData.BuildExd(
            [
                (2u, BuildRawScriptRow("TEXT_STMBDR202_03032_SEQ_02", noSlowingDownEn), 0),
            ]),
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/021/HeaVny002_02112.exh"] = scriptExh,
            ["exd/quest/021/HeaVny002_02112_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (2u, BuildRawScriptRow("TEXT_HEAVNY002_02112_SEQ_02", neverreapTc), 0),
            ]),
            ["exd/quest/030/StmBdr202_03032.exh"] = scriptExh,
            ["exd/quest/030/StmBdr202_03032_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (2u, BuildRawScriptRow("TEXT_STMBDR202_03032_SEQ_02", noSlowingDownTc), 0),
            ]),
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (67_648u, "Reap What You Sow", "HeaVny002_02112"),
                (68_568u, "No Slowing Down", "StmBdr202_03032"),
            ],
            readPrimarySheet: primarySource.ReadSheetStrings,
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");

        // Trigger and await background loads for both quests.
        Assert.False(lookup.TryResolveQuestDetailLineForAny([67_648u, 68_568u], "seed", null, out _));
        await lookup.WaitForPendingScriptsAsync();

        // 1. Mid-sentence \r + \r\r paragraph breaks + intra-word "re-\renter" and "mask─\rthe" match directly.
        var wrappedNeverreap =
            "You are ready to re-\renter Neverreap behind the mask─\rthe sacred island\rof the Vanu awaits your extraordinary courage.\r\r※Neverreap can be accessed\rvia the Duty Finder.";
        Assert.True(lookup.TryResolveQuestDetailLine(67_648u, wrappedNeverreap, null, out var resolvedNeverreap));
        Assert.Equal("可以進入不獲島了。突破空中神域不獲島。\n\n※可以透過任務搜尋器參加。", resolvedNeverreap);

        // 2. Soft-hyphen wrap ("extraor-\rdinary") matches via soft-hyphen fallback when primary lookup misses.
        var softHyphenWrapped =
            "You are ready to re-enter Neverreap behind the mask─the sacred island\rof the Vanu awaits your extraor-\rdinary courage.\r\r※Neverreap can be accessed via the Duty Finder.";
        Assert.True(lookup.TryResolveQuestDetailLine(67_648u, softHyphenWrapped, null, out var resolvedSoftHyphen));
        Assert.Equal("可以進入不獲島了。突破空中神域不獲島。\n\n※可以透過任務搜尋器參加。", resolvedSoftHyphen);

        // 3. Multi-paragraph wrapped No Slowing Down matches cleanly.
        var wrappedNoSlowingDown =
            "Alpha urges you to steel yourself\rbefore entering Sigmascape V1.0 and\rconfronting the phantom train.\r\r※Sigmascape V1.0 can be\raccessed via the Duty Finder.";
        Assert.True(lookup.TryResolveQuestDetailLineForAny([68_568u], wrappedNoSlowingDown, null, out var resolvedSigma));
        Assert.Equal("和阿爾法進行了交談。做好充分的準備，前往西格瑪幻境，擊敗西格瑪1！\n\n※可以透過任務搜尋器參加。", resolvedSigma);
    }

    [Fact]
    public async Task TryResolveQuestDetailLineForAny_IsNonBlockingSkipsDialogueFallbackWhilePendingAndDeduplicates()
    {
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_en.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_TODO_00", "Speak with Baderon at the Drowning Wench."), 0),
            ]),
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_TODO_00", "來自任務腳本的正確翻譯。"), 0),
            ]),
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var readerEntered = new ManualResetEventSlim(false);
        using var releaseReader = new ManualResetEventSlim(false);
        var primaryReadCount = 0;

        // Dialogue store has a DIFFERENT colliding line for the same English text; while the
        // quest script is loading in the background, QuestLookup MUST NOT fall back to it.
        var artifact = new TranslationArtifact
        {
            Language = "tc",
            Scripts = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal)
            {
                ["TEXT_FALLBACK_01"] = new() { English = "Speak with Baderon at the Drowning Wench.", Text = "不應提前使用的對話後備。" },
            },
        };
        var fallbackStore = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            [],
            ChineseVariant.Traditional,
            new FakePluginLog());
        Assert.NotNull(fallbackStore);

        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(65_537u, "Close to Home", "ManFst001_00001")],
            readPrimarySheet: sheet =>
            {
                Interlocked.Increment(ref primaryReadCount);
                readerEntered.Set();
                releaseReader.Wait(TimeSpan.FromSeconds(5));
                return primarySource.ReadSheetStrings(sheet);
            },
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");

        try
        {
            // First call MUST return false immediately without blocking, even while reader is blocked.
            Assert.False(lookup.TryResolveQuestDetailLineForAny(
                [65_537u],
                "Speak with Baderon at the Drowning Wench.",
                fallbackStore,
                out var firstResult));
            Assert.Equal(string.Empty, firstResult);

            // Prove background worker actually entered the blocked reader.
            Assert.True(readerEntered.Wait(TimeSpan.FromSeconds(5)));
            Assert.Equal(0, lookup.ScriptLoadVersion);
            Assert.Equal(1, lookup.InFlightScriptCount);

            // Concurrent second call deduplicates (no second Task/read) and still skips dialogue fallback.
            Assert.False(lookup.TryResolveQuestDetailLineForAny(
                [65_537u],
                "Speak with Baderon at the Drowning Wench.",
                fallbackStore,
                out _));
            Assert.Equal(1, Volatile.Read(ref primaryReadCount));
        }
        finally
        {
            releaseReader.Set();
        }

        await lookup.WaitForPendingScriptsAsync();

        Assert.Equal(1, lookup.ScriptLoadVersion);
        Assert.Equal(0, lookup.InFlightScriptCount);
        Assert.Equal(1, lookup.CachedScriptCount);
        Assert.Equal(1, Volatile.Read(ref primaryReadCount));

        // Next call resolves immediately from cache using the quest's own script translation.
        Assert.True(lookup.TryResolveQuestDetailLineForAny(
            [65_537u],
            "Speak with Baderon at the Drowning Wench.",
            fallbackStore,
            out var resolved));
        Assert.Equal("來自任務腳本的正確翻譯。", resolved);
    }

    [Fact]
    public async Task BackgroundScriptLoad_SkipsFallbackReadWhenPrimaryTranslatesAllRows_AndSurvivesExceptions()
    {
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Complete_00001.exh"] = scriptExh,
            ["exd/quest/000/Complete_00001_0_en.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_COMPLETE_00001_TODO_00", "Deliver the parcel."), 0),
                (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_COMPLETE_00001_SEQ_00", "The parcel has been delivered safely."), 0),
            ]),
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Complete_00001.exh"] = scriptExh,
            ["exd/quest/000/Complete_00001_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_COMPLETE_00001_TODO_00", "送達包裹。"), 0),
                (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_COMPLETE_00001_SEQ_00", "已平安送達包裹。"), 0),
            ]),
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var fallbackCalls = 0;

        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_537u, "Complete Primary Quest", "Complete_00001"),
                (65_538u, "Throwing Client Quest", "Throws_00002"),
            ],
            readPrimarySheet: primarySource.ReadSheetStrings,
            readFallbackSheet: _ =>
            {
                Interlocked.Increment(ref fallbackCalls);
                return null;
            },
            readClientFile: p =>
            {
                if (p.Contains("Throws_00002", StringComparison.Ordinal))
                    throw new ObjectDisposedException("Simulated disposed raw source");
                return clientFiles.GetValueOrDefault(p);
            },
            clientLanguageSuffix: "en");

        // Primary translates every row -> fallback sheet reader must NOT be invoked.
        Assert.False(lookup.TryResolveQuestDetailLine(65_537u, "Deliver the parcel.", null, out _));
        await lookup.WaitForPendingScriptsAsync();
        Assert.Equal(0, Volatile.Read(ref fallbackCalls));
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Deliver the parcel.", null, out var cn));
        Assert.Equal("送達包裹。", cn);

        // Background exception does NOT permanently cache empty, cleans up _inFlightScripts,
        // enters cooldown, and increments ScriptLoadVersion.
        var versionBefore = lookup.ScriptLoadVersion;
        Assert.False(lookup.TryResolveQuestDetailLine(65_538u, "Any line.", null, out _));
        await lookup.WaitForPendingScriptsAsync();
        Assert.Equal(0, lookup.InFlightScriptCount);
        Assert.Equal(1, lookup.CachedScriptCount); // only 65_537u cached, NOT the faulted 65_538u
        Assert.Equal(versionBefore + 1, lookup.ScriptLoadVersion);
        Assert.False(lookup.TryResolveQuestDetailLine(65_538u, "Any line.", null, out _));
    }

    [Fact]
    public void GetQuestIdsByEnglishName_ReturnsAllDuplicateIdsAndHandlesUniqueOrMissingTitles()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 3_000)], 1);
        var questPage = NativeTestData.BuildExd(
        [
            (65_621u, NativeTestData.BuildPayload(8, [0, 4], "冒險者入門", "ManFst002_00085"), 0),
            (65_644u, NativeTestData.BuildPayload(8, [0, 4], "冒險者入門", "ManSea002_00108"), 0),
            (66_104u, NativeTestData.BuildPayload(8, [0, 4], "冒險者入門", "ManWil002_00568"), 0),
            (67_784u, NativeTestData.BuildPayload(8, [0, 4], "驚濤駭浪破艦島", "HeaVny102_02248"), 0),
        ]);
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = questPage,
        };
        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");

        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_621u, "Close to Home", "ManFst002_00085"),
                (65_644u, "Close to Home", "ManSea002_00108"),
                (66_104u, "Close to Home", "ManWil002_00568"),
                (67_784u, "Storming the Hull", "HeaVny102_02248"),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource));

        Span<uint> buffer = stackalloc uint[8];
        var dupCount = lookup.GetQuestIdsByEnglishName("Close to Home", buffer);
        Assert.Equal(3, dupCount);
        Assert.Equal([65_621u, 65_644u, 66_104u], buffer[..dupCount].ToArray());

        // Wrapped and whitespace-padded titles normalize cleanly.
        var wrappedCount = lookup.GetQuestIdsByEnglishName("  close to\rhome ", buffer);
        Assert.Equal(3, wrappedCount);
        Assert.Equal([65_621u, 65_644u, 66_104u], buffer[..wrappedCount].ToArray());

        // Bounded destination span never overflows.
        Span<uint> tiny = stackalloc uint[2];
        Assert.Equal(2, lookup.GetQuestIdsByEnglishName("Close to Home", tiny));
        Assert.Equal([65_621u, 65_644u], tiny.ToArray());

        // Unique title returns a single ID; unknown title returns 0.
        var uniqueCount = lookup.GetQuestIdsByEnglishName("Storming the Hull", buffer);
        Assert.Equal(1, uniqueCount);
        Assert.Equal(67_784u, buffer[0]);
        Assert.Equal(0, lookup.GetQuestIdsByEnglishName("No Such Quest", buffer));
    }

    [Fact]
    public void LookupsAndDialogueFallback_RetryWithoutSoftHyphenWraps_AcrossLevesTitlesAndFallbackStore()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 1_000)], 1);
        var leveExh = NativeTestData.BuildExh(8, [0, 4], [(0, 1_000)], 1);
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 1_000)], 1);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = NativeTestData.BuildExd(
            [
                (65_537u, NativeTestData.BuildPayload(8, [0, 4], "非凡的冒險", "Extra_00001"), 0),
            ]),
            ["exd/Leve.exh"] = leveExh,
            ["exd/Leve_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (101u, NativeTestData.BuildPayload(8, [0, 4], "討伐魔物委託", "前往黑衣森林消滅異常威脅。"), 0),
            ]),
            ["exd/JournalGenre.exh"] = singleColExh,
            ["exd/JournalGenre_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (2u, NativeTestData.BuildPayload(4, [0], "非凡編年史"), 0),
            ]),
        };

        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(65_537u, "Extraordinary Endeavor", "Extra_00001")],
            englishLeves: [(101u, "Extraordinary Expedition", "Venture into the Black Shroud and defeat extraordinary threats.")],
            englishJournalGenres: [(2u, "Extraordinary Chronicles")],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source));

        Assert.True(lookup.TryResolveLeveDescriptionByEnglish(
            "Venture into the Black Shroud and defeat extraor-\rdinary threats.",
            out var leveDesc));
        Assert.Equal("前往黑衣森林消滅異常威脅。", leveDesc);

        Assert.True(lookup.TryResolveLeveNameByEnglish("Extraor-\ndinary Expedition", out var leveName));
        Assert.Equal("討伐魔物委託", leveName);

        Assert.True(lookup.TryResolveQuestNameByEnglish("Extraor-\rdinary Endeavor", out var questName, out var questId));
        Assert.Equal("非凡的冒險", questName);
        Assert.Equal(65_537u, questId);

        Assert.True(lookup.TryGetQuestIdByEnglishName("Extraor-\rdinary Endeavor", out var idOnly));
        Assert.Equal(65_537u, idOnly);

        Span<uint> ids = stackalloc uint[4];
        Assert.Equal(1, lookup.GetQuestIdsByEnglishName("Extraor-\rdinary Endeavor", ids));
        Assert.Equal(65_537u, ids[0]);

        Assert.True(lookup.TryResolveJournalLabel("Extraor-\rdinary Chronicles", out var genreCn));
        Assert.Equal("非凡編年史", genreCn);

        // Dialogue fallback store matches both intra-word dash ("re-\renter") and soft-hyphen ("extraor-\rdinary").
        var artifact = new TranslationArtifact
        {
            Language = "tc",
            Scripts = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal)
            {
                ["TEXT_WRAP_01"] = new()
                {
                    English = "Prepare to re-enter the extraordinary sanctum.",
                    Text = "準備重新進入非凡聖殿。",
                },
            },
        };
        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            [],
            ChineseVariant.Traditional,
            new FakePluginLog());
        Assert.NotNull(store);

        Assert.True(lookup.TryResolveQuestDetailLineForAny(
            [],
            "Prepare to re-\renter the extraordinary sanctum.",
            store,
            out var intraDashCn));
        Assert.Equal("準備重新進入非凡聖殿。", intraDashCn);

        Assert.True(lookup.TryResolveQuestDetailLineForAny(
            [],
            "Prepare to re-enter the extraor-\rdinary sanctum.",
            store,
            out var softHyphenCn));
        Assert.Equal("準備重新進入非凡聖殿。", softHyphenCn);
    }

    [Fact]
    public async Task TransientFailureAndMidDispose_DoNotPermanentlyCacheEmpty_AndRecoverAfterCooldown()
    {
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Transient_00001.exh"] = scriptExh,
            ["exd/quest/000/Transient_00001_0_en.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_TRANS_00001_TODO_00", "Speak with the guildmaster."), 0),
            ]),
            ["exd/quest/000/Disposed_00002.exh"] = scriptExh,
            ["exd/quest/000/Disposed_00002_0_en.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_DISP_00002_TODO_00", "Check the ledger."), 0),
            ]),
            ["exd/quest/000/GenuineMissing_00003.exh"] = scriptExh,
            ["exd/quest/000/GenuineMissing_00003_0_en.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MISS_00003_TODO_00", "Unlocalized row."), 0),
            ]),
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Transient_00001.exh"] = scriptExh,
            ["exd/quest/000/Transient_00001_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_TRANS_00001_TODO_00", "與公會會長對話。"), 0),
            ]),
            ["exd/quest/000/Disposed_00002.exh"] = scriptExh,
            ["exd/quest/000/Disposed_00002_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_DISP_00002_TODO_00", "查看帳簿。"), 0),
            ]),
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var shouldThrowTransient = true;
        var simulatedDisposed = true;

        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_537u, "Transient Quest", "Transient_00001"),
                (65_538u, "Disposed Source Quest", "Disposed_00002"),
                (65_539u, "Genuine Missing Quest", "GenuineMissing_00003"),
            ],
            readPrimarySheet: sheet =>
            {
                if (sheet.Contains("Transient_00001", StringComparison.Ordinal) && shouldThrowTransient)
                    throw new IOException("Transient SqPack read error");
                if (sheet.Contains("Disposed_00002", StringComparison.Ordinal) && simulatedDisposed)
                    return null;
                return primarySource.ReadSheetStrings(sheet);
            },
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en",
            isPrimaryDisposed: () => simulatedDisposed);

        // Allow immediate retry in unit test once the transient fault clears.
        lookup.FailedScriptRetryCooldownMs = 0;

        // 1. Transient exception must NOT cache Empty.
        Assert.False(lookup.TryResolveQuestDetailLine(65_537u, "Speak with the guildmaster.", null, out _));
        await lookup.WaitForPendingScriptsAsync();
        Assert.Equal(0, lookup.CachedScriptCount);

        // Once transient fault clears, next lookup retries and succeeds!
        shouldThrowTransient = false;
        simulatedDisposed = false;
        Assert.False(lookup.TryResolveQuestDetailLine(65_537u, "Speak with the guildmaster.", null, out _));
        await lookup.WaitForPendingScriptsAsync();
        Assert.Equal(1, lookup.CachedScriptCount);
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Speak with the guildmaster.", null, out var recovered1));
        Assert.Equal("與公會會長對話。", recovered1);

        // 2. Mid-dispose null read from NativeRawPageSource must NOT cache Empty.
        simulatedDisposed = true;
        Assert.False(lookup.TryResolveQuestDetailLine(65_538u, "Check the ledger.", null, out _));
        await lookup.WaitForPendingScriptsAsync();
        Assert.Equal(1, lookup.CachedScriptCount);

        simulatedDisposed = false;
        Assert.False(lookup.TryResolveQuestDetailLine(65_538u, "Check the ledger.", null, out _));
        await lookup.WaitForPendingScriptsAsync();
        Assert.Equal(2, lookup.CachedScriptCount);
        Assert.True(lookup.TryResolveQuestDetailLine(65_538u, "Check the ledger.", null, out var recovered2));
        Assert.Equal("查看帳簿。", recovered2);

        // 3. Genuinely missing sheet with healthy source IS cached as Empty (no endless disk re-reads).
        Assert.False(lookup.TryResolveQuestDetailLine(65_539u, "Unlocalized row.", null, out _));
        await lookup.WaitForPendingScriptsAsync();
        Assert.Equal(3, lookup.CachedScriptCount);
    }

    [Fact]
    public void GetQuestIdsByTitle_ResolvesEnglishChineseAndMixedModeBilingualTitles()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 3_000)], 1);
        var questPage = NativeTestData.BuildExd(
        [
            (65_621u, NativeTestData.BuildPayload(8, [0, 4], "森之都的冒險者", "ManFst002_00085"), 0),
            (65_644u, NativeTestData.BuildPayload(8, [0, 4], "海之都的冒險者", "ManSea002_00108"), 0),
            (66_104u, NativeTestData.BuildPayload(8, [0, 4], "沙之都的冒險者", "ManWil002_00568"), 0),
            (66_200u, NativeTestData.BuildPayload(8, [0, 4], "重複中文標題", "DupCn1_00664"), 0),
            (66_201u, NativeTestData.BuildPayload(8, [0, 4], "重複中文標題", "DupCn2_00665"), 0),
            (67_000u, NativeTestData.BuildPayload(8, [0, 4], "巢狀括號任務", "Paren_01464"), 0),
        ]);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = questPage,
        };
        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");

        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_621u, "Close to Home", "ManFst002_00085"),
                (65_644u, "Close to Home", "ManSea002_00108"),
                (66_104u, "Close to Home", "ManWil002_00568"),
                (66_200u, "First Duplicate", "DupCn1_00664"),
                (66_201u, "Second Duplicate", "DupCn2_00665"),
                (67_000u, "Quest (Part 1)", "Paren_01464"),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source));

        Span<uint> buffer = stackalloc uint[8];

        // Pure Chinese title (Quests = NativePage, ShowEnglish = false), including duplicate Chinese titles.
        Assert.Equal(1, lookup.GetQuestIdsByTitle("海之都的冒險者", buffer));
        Assert.Equal(65_644u, buffer[0]);
        Assert.Equal(2, lookup.GetQuestIdsByTitle("重複中文標題", buffer));
        Assert.Equal([66_200u, 66_201u], buffer[..2].ToArray());

        // Bilingual "中文 (English)" (Quests = NativePage, ShowEnglish = true) narrows duplicate English
        // titles to the exact row whose Chinese AND English titles both match!
        Assert.Equal(1, lookup.GetQuestIdsByTitle("海之都的冒險者 (Close to Home)", buffer));
        Assert.Equal(65_644u, buffer[0]);

        // Bilingual title with balanced nested parentheses inside the English title.
        Assert.Equal(1, lookup.GetQuestIdsByTitle("巢狀括號任務 (Quest (Part 1))", buffer));
        Assert.Equal(67_000u, buffer[0]);

        // Wrapped bilingual title with soft-hyphen in the English part.
        Assert.Equal(1, lookup.GetQuestIdsByTitle("海之都的冒險者\r(Clo-\rse to Home)", buffer));
        Assert.Equal(65_644u, buffer[0]);
    }

    [Fact]
    public async Task CrossPatchScriptLookup_NeverPairsMismatchedColumnZeroKeyByRowId_AndFallsBack()
    {
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);

        // Client row 0 is _SEQ_05 (new patch row); primary row 0 carries a DIFFERENT non-empty key
        // (NPC dialogue), while fallback has the matching _SEQ_05 key at row 3!
        // Client row 1 is _TODO_01; primary row 1 is keyless (cols[0] == "") so row-ID fallback stays allowed.
        var clientScript = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_CROSS_00001_SEQ_05", "Report your findings to Alphinaud."), 0),
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_CROSS_00001_TODO_01", "Deliver the keyless parcel."), 0),
        ]);
        var primaryScript = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_CROSS_00001_00000_NPC", "錯誤的無關NPC台詞！"), 0),
            (1u, NativeTestData.BuildPayload(8, [0, 4], "", "送達無鍵值的包裹。"), 0),
        ]);
        var fallbackScript = NativeTestData.BuildExd(
        [
            (3u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_CROSS_00001_SEQ_05", "向阿尔菲诺汇报调查结果。"), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Cross_00001.exh"] = scriptExh,
            ["exd/quest/000/Cross_00001_0_en.exd"] = clientScript,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Cross_00001.exh"] = scriptExh,
            ["exd/quest/000/Cross_00001_0_tc.exd"] = primaryScript,
        };
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Cross_00001.exh"] = scriptExh,
            ["exd/quest/000/Cross_00001_0_chs.exd"] = fallbackScript,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var fallbackSource = new NativeRawPageSource(p => fallbackFiles.GetValueOrDefault(p), "chs");

        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(65_537u, "Cross Patch Quest", "Cross_00001")],
            readPrimarySheet: primarySource.ReadSheetStrings,
            readFallbackSheet: fallbackSource.ReadSheetStrings,
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");

        Assert.False(lookup.TryResolveQuestDetailLine(65_537u, "Report your findings to Alphinaud.", null, out _));
        await lookup.WaitForPendingScriptsAsync();

        // Must resolve from fallback via matching TEXT_* key — NEVER the mismatched NPC row at row 0!
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Report your findings to Alphinaud.", null, out var seqCn));
        Assert.Equal(ChineseConverter.Convert("向阿尔菲诺汇报调查结果。", ChineseConversion.SimplifiedToTraditional), seqCn);

        // Keyless row 1 still resolves cleanly by row ID.
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Deliver the keyless parcel.", null, out var todoCn));
        Assert.Equal("送達無鍵值的包裹。", todoCn);
    }

    [Fact]
    public async Task LoadQuestScript_ExpandsConditionalIfIfPcGenderAndSwitchBranches()
    {
        static void AppendStringExpr(List<byte> target, string text)
        {
            var utf8 = Encoding.UTF8.GetBytes(text);
            target.Add(0xFF);
            target.Add((byte)(utf8.Length + 1));
            target.AddRange(utf8);
        }

        static byte[] BuildRawRow(string key, byte[] textBytes)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            var payload = new byte[8 + keyBytes.Length + 1 + textBytes.Length + 1];
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), 0u);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4, 4), (uint)(keyBytes.Length + 1));
            Buffer.BlockCopy(keyBytes, 0, payload, 8, keyBytes.Length);
            Buffer.BlockCopy(textBytes, 0, payload, 8 + keyBytes.Length + 1, textBytes.Length);
            return payload;
        }

        static byte[] BuildIfPcGender(string prefix, string female, string male, string suffix)
        {
            var body = new List<byte>();
            AppendStringExpr(body, female);
            AppendStringExpr(body, male);
            var bytes = new List<byte>(Encoding.UTF8.GetBytes(prefix));
            bytes.Add(0x02);
            bytes.Add((byte)MacroCode.IfPcGender);
            bytes.Add((byte)(body.Count + 1));
            bytes.AddRange(body);
            bytes.Add(0x03);
            bytes.AddRange(Encoding.UTF8.GetBytes(suffix));
            return bytes.ToArray();
        }

        static byte[] BuildSwitch(string prefix, string[] cases, string suffix)
        {
            var body = new List<byte> { 0x01 };
            foreach (var c in cases)
                AppendStringExpr(body, c);
            var bytes = new List<byte>(Encoding.UTF8.GetBytes(prefix));
            bytes.Add(0x02);
            bytes.Add((byte)MacroCode.Switch);
            bytes.Add((byte)(body.Count + 1));
            bytes.AddRange(body);
            bytes.Add(0x03);
            bytes.AddRange(Encoding.UTF8.GetBytes(suffix));
            return bytes.ToArray();
        }

        static byte[] BuildIfWithPlayerName(string female, string male, string suffix)
        {
            var body = new List<byte> { 0x01 };
            AppendStringExpr(body, female);
            AppendStringExpr(body, male);
            var bytes = new List<byte> { 0x02, (byte)MacroCode.If, (byte)(body.Count + 1) };
            bytes.AddRange(body);
            bytes.Add(0x03);
            bytes.AddRange(Encoding.UTF8.GetBytes(" "));
            bytes.AddRange([0x02, (byte)MacroCode.PcName, 0x01, 0x03]);
            bytes.AddRange(Encoding.UTF8.GetBytes(suffix));
            return bytes.ToArray();
        }

        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var clientScript = NativeTestData.BuildExd(
        [
            (0u, BuildRawRow("TEXT_COND_00001_SEQ_00", BuildIfPcGender("Baderon regards ", "her", "him", " with pride.")), 0),
            (1u, BuildRawRow("TEXT_COND_00001_SEQ_01", BuildSwitch("Report to ", ["Limsa Lominsa", "Gridania", "Ul'dah"], ".")), 0),
            (2u, BuildRawRow("TEXT_COND_00001_TODO_00", BuildIfWithPlayerName("Lady", "Lord", " must return.")), 0),
        ]);
        var primaryScript = NativeTestData.BuildExd(
        [
            (0u, BuildRawRow("TEXT_COND_00001_SEQ_00", BuildIfPcGender("巴德龍自豪地看著", "她", "他", "。")), 0),
            (1u, BuildRawRow("TEXT_COND_00001_SEQ_01", BuildSwitch("向", ["利姆薩·羅敏薩", "格里達尼亞", "烏爾達哈"], "報告。")), 0),
            (2u, BuildRawRow("TEXT_COND_00001_TODO_00", BuildIfWithPlayerName("女士", "先生", "必須返回。")), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Cond_00001.exh"] = scriptExh,
            ["exd/quest/000/Cond_00001_0_en.exd"] = clientScript,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Cond_00001.exh"] = scriptExh,
            ["exd/quest/000/Cond_00001_0_tc.exd"] = primaryScript,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(65_537u, "Conditional Quest", "Cond_00001")],
            readPrimarySheet: primarySource.ReadSheetStrings,
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");

        Assert.False(lookup.TryResolveQuestDetailLine(65_537u, "seed", null, out _));
        await lookup.WaitForPendingScriptsAsync();

        // Both female (branch 1) and male (branch 2) IfPcGender branches resolve with matching CN branch!
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Baderon regards her with pride.", null, out var femaleCn));
        Assert.Equal("巴德龍自豪地看著她。", femaleCn);
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Baderon regards him with pride.", null, out var maleCn));
        Assert.Equal("巴德龍自豪地看著他。", maleCn);

        // All Switch cases (Case 1, Case 2, Case 3) resolve!
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Report to Limsa Lominsa.", null, out var city1));
        Assert.Equal("向利姆薩·羅敏薩報告。", city1);
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Report to Gridania.", null, out var city2));
        Assert.Equal("向格里達尼亞報告。", city2);
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Report to Ul'dah.", null, out var city3));
        Assert.Equal("向烏爾達哈報告。", city3);

        // Player-name conditional row matches BOTH true and false branches with live player name!
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Lady Cid Garlond must return.", null, out var pcFemale, playerName: "Cid Garlond"));
        Assert.Equal("女士 Cid Garlond必須返回。", pcFemale);
        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Lord Cid Garlond must return.", null, out var pcMale, playerName: "Cid Garlond"));
        Assert.Equal("先生 Cid Garlond必須返回。", pcMale);
    }

    [Fact]
    public async Task BatchScriptQueue_CapsWorkerConcurrencyCoalescesVersionAndGatesLeveFallbackWhilePending()
    {
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var leveExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Leve.exh"] = leveExh,
            ["exd/Leve_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (10u, NativeTestData.BuildPayload(8, [0, 4], "委託名", "不應提前使用的理符後備。"), 0),
            ]),
        };

        var quests = new List<(uint Id, string Name, string ScriptId)>();
        var candidateIds = new uint[8];
        for (var i = 0; i < 8; i++)
        {
            var id = 65_600u + (uint)i;
            var scriptId = $"Dup_{i:D5}";
            var sheetPath = $"quest/000/{scriptId}";
            quests.Add((id, "Close to Home", scriptId));
            candidateIds[i] = id;

            clientFiles[$"exd/{sheetPath}.exh"] = scriptExh;
            clientFiles[$"exd/{sheetPath}_0_en.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], $"TEXT_DUP_{i:D5}_SEQ_00", i == 7 ? "Shared colliding line." : $"Unique line {i}."), 0),
            ]);
            primaryFiles[$"exd/{sheetPath}.exh"] = scriptExh;
            primaryFiles[$"exd/{sheetPath}_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], $"TEXT_DUP_{i:D5}_SEQ_00", i == 7 ? "來自第8個任務腳本的正確翻譯。" : $"第{i}個任務內容。"), 0),
            ]);
        }

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var gate = new ManualResetEventSlim(false);
        var enteredCount = 0;
        var workersEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activeLoads = 0;
        var maxObservedConcurrency = 0;

        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: quests,
            englishLeves: [(10u, "Colliding Leve", "Shared colliding line.")],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            readPrimarySheet: sheet =>
            {
                var current = Interlocked.Increment(ref activeLoads);
                int prevMax;
                while (current > (prevMax = Volatile.Read(ref maxObservedConcurrency)))
                {
                    if (Interlocked.CompareExchange(ref maxObservedConcurrency, current, prevMax) == prevMax)
                        break;
                }

                if (Interlocked.Increment(ref enteredCount) == QuestLookup.MaxConcurrentScriptLoads)
                    workersEntered.TrySetResult();

                gate.Wait(TimeSpan.FromSeconds(10));
                try
                {
                    return primarySource.ReadSheetStrings(sheet);
                }
                finally
                {
                    Interlocked.Decrement(ref activeLoads);
                }
            },
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");

        try
        {
            // Queue all 8 duplicate-title quests at once; while pending, anyPending is true AND
            // leve fallback MUST be suppressed!
            Assert.False(lookup.TryResolveQuestDetailLineForAny(
                candidateIds,
                "Shared colliding line.",
                null,
                out _,
                out var anyPending));
            Assert.True(anyPending);
            await workersEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(QuestLookup.MaxConcurrentScriptLoads, Volatile.Read(ref maxObservedConcurrency));
        }
        finally
        {
            gate.Set();
        }

        await lookup.WaitForPendingScriptsAsync();

        // Concurrency stayed capped at MaxConcurrentScriptLoads, all 8 scripts cached, and
        // ScriptLoadVersion coalesced into ONE bump for the entire 8-script batch!
        Assert.True(Volatile.Read(ref maxObservedConcurrency) <= QuestLookup.MaxConcurrentScriptLoads);
        Assert.Equal(8, lookup.CachedScriptCount);
        Assert.Equal(1, lookup.ScriptLoadVersion);

        Assert.True(lookup.TryResolveQuestDetailLineForAny(
            candidateIds,
            "Shared colliding line.",
            null,
            out var resolved,
            out var pendingAfter));
        Assert.False(pendingAfter);
        Assert.Equal("來自第8個任務腳本的正確翻譯。", resolved);
    }

    [Fact]
    public void DutyObjectives_IndexesAllFourSheetsWithPreloadedAndLazyRawFallbackAndSoftHyphenSupport()
    {
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 200)], 1);
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/InstanceContentTextData.exh"] = singleColExh,
            ["exd/InstanceContentTextData_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (1u, NativeTestData.BuildPayload(4, [0], "擊敗頭目"), 0),
                (2u, NativeTestData.BuildPayload(4, [0], ""), 0),
            ]),
            ["exd/MassivePcContentTextData.exh"] = singleColExh,
            ["exd/MassivePcContentTextData_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (10u, NativeTestData.BuildPayload(4, [0], "鎮壓北側據點"), 0),
            ]),
            ["exd/PublicContentTextData.exh"] = singleColExh,
            ["exd/PublicContentTextData_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (20u, NativeTestData.BuildPayload(4, [0], "調查遺跡核心"), 0),
            ]),
            ["exd/WKSMissionText.exh"] = singleColExh,
            ["exd/WKSMissionText_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (30u, NativeTestData.BuildPayload(4, [0], "收集特殊礦石"), 0),
            ]),
        };
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/InstanceContentTextData.exh"] = singleColExh,
            ["exd/InstanceContentTextData_0_chs.exd"] = NativeTestData.BuildExd(
            [
                (2u, NativeTestData.BuildPayload(4, [0], "破坏以太水晶"), 0),
            ]),
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var fallbackSource = new NativeRawPageSource(p => fallbackFiles.GetValueOrDefault(p), "chs");

        // Preload ONLY InstanceContentTextData in primaryRawSheets; leave the other 3 sheets to
        // test lazy fallback through readPrimarySheet / readFallbackSheet.
        var preloadedPrimary = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["InstanceContentTextData"] = primarySource.ReadSheetStrings("InstanceContentTextData")!,
        };

        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: preloadedPrimary,
            fallbackRawSheets: null,
            readPrimarySheet: primarySource.ReadSheetStrings,
            readFallbackSheet: fallbackSource.ReadSheetStrings,
            englishInstanceContentTextData:
            [
                (1u, "Defeat boss"),
                (2u, "Destroy the aether crystal"),
            ],
            englishMassivePcContentTextData:
            [
                (10u, "Secure the northern outpost"),
            ],
            englishPublicContentTextData:
            [
                (20u, "Examine the extraordinarily unstable core"),
            ],
            englishWksMissionText:
            [
                (30u, "Collect stellar samples"),
            ]);

        Assert.Equal(5, lookup.DutyObjectiveCount);

        // Short 2-word objective resolves cleanly even though IsEligibleForDialogueFallback would reject it.
        Assert.False(QuestLookup.IsEligibleForDialogueFallback("Defeat boss"));
        Assert.True(lookup.TryResolveDutyObjectiveByEnglish("Defeat boss", out var inst1));
        Assert.Equal("擊敗頭目", inst1);
        Assert.True(lookup.TryResolveQuestDetailLineForAny([], "Defeat boss", null, out var viaDetail));
        Assert.Equal("擊敗頭目", viaDetail);

        // Empty primary row falls back to Simplified archive with S2T OpenCC conversion.
        Assert.True(lookup.TryResolveQuestDetailLine(0u, "Destroy the aether crystal", null, out var fbObj));
        Assert.Equal(ChineseConverter.Convert("破坏以太水晶", ChineseConversion.SimplifiedToTraditional), fbObj);

        // MassivePcContentTextData, PublicContentTextData (with soft-hyphen wrap), and WKSMissionText.
        Assert.True(lookup.TryResolveQuestDetailLineForAny([], "Secure the northern outpost", null, out var massive));
        Assert.Equal("鎮壓北側據點", massive);

        Assert.True(lookup.TryResolveQuestDetailLineForAny(
            [],
            "Examine the extraor-\rdinarily unstable core",
            null,
            out var publicObj));
        Assert.Equal("調查遺跡核心", publicObj);

        Assert.True(lookup.TryResolveQuestDetailLineForAny([], "Collect stellar samples", null, out var wks));
        Assert.Equal("收集特殊礦石", wks);
    }

    [Fact]
    public async Task QuestScriptCache_ResolvesSplitPlayerNamePartsInQuestDetails()
    {
        static byte[] BuildRawRowPayload(string key, byte[] textBytes)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            var payload = new byte[8 + keyBytes.Length + 1 + textBytes.Length + 1];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0), 0);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4), (uint)(keyBytes.Length + 1));
            keyBytes.CopyTo(payload, 8);
            textBytes.CopyTo(payload, 8 + keyBytes.Length + 1);
            return payload;
        }

        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 10)], 1);
        var clientScript = NativeTestData.BuildExd(
        [
            (0u, BuildRawRowPayload("TEXT_TESTQ_00001_TODO_00", NativeTestData.MacroBytes("Speak with <split(<string(gstr1)>, ,1)> of <split(<string(gstr1)>, ,2)>.")), 0),
        ]);
        var primaryScript = NativeTestData.BuildExd(
        [
            (0u, BuildRawRowPayload("TEXT_TESTQ_00001_TODO_00", NativeTestData.MacroBytes("與<split(<string(gstr1)>, ,2)>家的<split(<string(gstr1)>, ,1)>對話。")), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/TestQ_00001.exh"] = scriptExh,
            ["exd/quest/000/TestQ_00001_0_en.exd"] = clientScript,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/TestQ_00001.exh"] = scriptExh,
            ["exd/quest/000/TestQ_00001_0_tc.exd"] = primaryScript,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            primaryVariant: ChineseVariant.Traditional,
            conversion: ChineseConversion.None,
            englishQuests: [(65_537u, "Split Name Quest", "TestQ_00001")],
            readPrimarySheet: sheet => primarySource.ReadSheetStrings(sheet),
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");

        Assert.False(lookup.TryResolveQuestDetailLine(65_537u, "Speak with Nedyar of Sol.", null, out _, playerName: "Nedyar Sol"));
        await lookup.WaitForPendingScriptsAsync();

        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Speak with Nedyar of Sol.", null, out var chinese, playerName: "Nedyar Sol"));
        Assert.Equal("與Sol家的Nedyar對話。", chinese);
    }

    [Fact]
    public async Task TryResolveQuestDetailLine_PreservesTraditionalFallbackWithoutLossyRoundTrip_WhenPrimaryIsSimplifiedWithS2T()
    {
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 10)], 1);
        var clientScript = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_FALLBACK_00001_TODO_00", "Meet before the dais."), 0),
        ]);
        var cnPrimary = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_FALLBACK_00001_TODO_00", ""), 0),
        ]);
        var tcFallback = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_FALLBACK_00001_TODO_00", "在台前宣布。"), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Fallback_00001.exh"] = scriptExh,
            ["exd/quest/000/Fallback_00001_0_en.exd"] = clientScript,
        };
        var cnFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Fallback_00001.exh"] = scriptExh,
            ["exd/quest/000/Fallback_00001_0_chs.exd"] = cnPrimary,
        };
        var tcFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Fallback_00001.exh"] = scriptExh,
            ["exd/quest/000/Fallback_00001_0_tc.exd"] = tcFallback,
        };

        using var cnSource = new NativeRawPageSource(p => cnFiles.GetValueOrDefault(p), "chs");
        using var tcSource = new NativeRawPageSource(p => tcFiles.GetValueOrDefault(p), "tc");

        var lookup = QuestLookup.Build(
            primaryVariant: ChineseVariant.Simplified,
            conversion: ChineseConversion.SimplifiedToTraditional,
            englishQuests: [(65_537u, "Fallback Quest", "Fallback_00001")],
            readPrimarySheet: sheet => cnSource.ReadSheetStrings(sheet),
            readFallbackSheet: sheet => tcSource.ReadSheetStrings(sheet),
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");

        Assert.False(lookup.TryResolveQuestDetailLine(65_537u, "Meet before the dais.", null, out _));
        await lookup.WaitForPendingScriptsAsync();

        Assert.True(lookup.TryResolveQuestDetailLine(65_537u, "Meet before the dais.", null, out var chinese));
        Assert.Equal("在台前宣布。", chinese);
    }

    [Fact]
    public async Task Dispose_CancelsAndShortCircuitsQuestScriptCache_AndLeavesEmptySafe()
    {
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 10)], 1);
        var clientScript = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_DISP_00001_TODO_00", "Check the gate."), 0),
        ]);
        var primaryScript = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_DISP_00001_TODO_00", "檢查大門。"), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Disp_00001.exh"] = scriptExh,
            ["exd/quest/000/Disp_00001_0_en.exd"] = clientScript,
            ["exd/quest/000/Disp_00002.exh"] = scriptExh,
            ["exd/quest/000/Disp_00002_0_en.exd"] = clientScript,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Disp_00001.exh"] = scriptExh,
            ["exd/quest/000/Disp_00001_0_tc.exd"] = primaryScript,
            ["exd/quest/000/Disp_00002.exh"] = scriptExh,
            ["exd/quest/000/Disp_00002_0_tc.exd"] = primaryScript,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var gate = new ManualResetEventSlim(false);
        var activeClientReads = 0;
        var maxClientReadConcurrency = 0;

        var questLookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_537u, "Dispose Quest 1", "Disp_00001"),
                (65_538u, "Dispose Quest 2", "Disp_00002"),
            ],
            readPrimarySheet: sheet =>
            {
                entered.TrySetResult();
                gate.Wait(TimeSpan.FromSeconds(30));
                return primarySource.ReadSheetStrings(sheet);
            },
            readClientFile: p =>
            {
                var cur = Interlocked.Increment(ref activeClientReads);
                int prev;
                while (cur > (prev = Volatile.Read(ref maxClientReadConcurrency)))
                {
                    if (Interlocked.CompareExchange(ref maxClientReadConcurrency, cur, prev) == prev)
                        break;
                }

                try
                {
                    Thread.Yield();
                    return clientFiles.GetValueOrDefault(p);
                }
                finally
                {
                    Interlocked.Decrement(ref activeClientReads);
                }
            },
            clientLanguageSuffix: "en");

        var surfaceLookup = new NativeSurfaceLookup(
            new Dictionary<uint, string>(),
            new Dictionary<uint, string>(),
            new Dictionary<uint, string>(),
            new Dictionary<uint, string>(),
            new Dictionary<uint, string>(),
            new Dictionary<string, string>(),
            new Dictionary<string, StatusLookupEntry>(),
            new Dictionary<string, string>(),
            generalActionById: null,
            generalActionDescById: null,
            petActionById: null,
            petActionDescById: null,
            extraNamesByKind: null,
            descSourcesByKind: null,
            quests: questLookup);

        try
        {
            // Queue both scripts so two workers run concurrently, verify _readClientFile stayed serialized.
            Assert.False(questLookup.TryResolveQuestDetailLine(65_537u, "Check the gate.", null, out _));
            Assert.False(questLookup.TryResolveQuestDetailLine(65_538u, "Check the gate.", null, out _));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));

            surfaceLookup.Dispose();
            surfaceLookup.Dispose(); // idempotent
        }
        finally
        {
            gate.Set();
        }

        await questLookup.WaitForPendingScriptsAsync();
        Assert.Equal(0, questLookup.CachedScriptCount);
        Assert.Equal(0, questLookup.InFlightScriptCount);
        Assert.Equal(1, Volatile.Read(ref maxClientReadConcurrency));

        // Subsequent requests after Dispose must not enqueue or load.
        Assert.False(questLookup.TryResolveQuestDetailLine(65_537u, "Check the gate.", null, out _));
        Assert.Equal(0, questLookup.InFlightScriptCount);

        // Disposing the static Empty singleton is safe and idempotent.
        QuestLookup.Empty.Dispose();
        QuestLookup.Empty.Dispose();
    }

    [Theory]
    [InlineData("前往森之都與會長對話。", true)]
    [InlineData("準備好了！", false)]
    [InlineData("沒有標點符號但長度超過十二個字元的敘述", true)]
    [InlineData("簡短標題", false)]
    [InlineData("「前往森之都與會長對話。」", true)]
    [InlineData("\"Speak with him.\"", true)]
    [InlineData("Complete", false)]
    public void IsEligibleForDialogueFallback_HandlesCjkKanaAndTrailingDelimiters(string text, bool expected)
    {
        Assert.Equal(expected, QuestLookup.IsEligibleForDialogueFallback(text));
    }

    [Fact]
    public void QuestScriptTable_CachesExpandedPlayerSnapshotAndRefreshesWhenPlayerChanges()
    {
        var table = new QuestScriptTable(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            [("Speak with ObjectParameter(1).", "與ObjectParameter(1)對話。")]);

        Assert.True(table.TryResolve("Speak with Alpha.", "Alpha", out var cnAlpha1));
        Assert.Equal("與Alpha對話。", cnAlpha1);
        Assert.True(table.TryResolve("Speak with Alpha.", "Alpha", out var cnAlpha2));
        Assert.Same(cnAlpha1, cnAlpha2);

        Assert.False(table.TryResolve("Speak with Alpha.", "Beta", out _));
        Assert.True(table.TryResolve("Speak with Beta.", "Beta", out var cnBeta));
        Assert.Equal("與Beta對話。", cnBeta);
    }
}
