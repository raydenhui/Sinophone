using System.Text;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.Tests;

public class RawExdTranslationLoaderTests
{
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] MacroBytes(string macro) => NativeTestData.MacroBytes(macro);

    [Fact]
    public void BuildArtifact_MapsWarpSlot1AndItemSlot3AndAddonTemplates()
    {
        var sheetsData = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Warp"] = new()
            {
                [10] = [Utf8("前往花蜜棧橋"), Utf8("要乘船前往花蜜棧橋嗎？")],
            },
            ["Item"] = new()
            {
                [1] = [Utf8("金幣"), Utf8("幣"), Utf8("艾歐澤亞通用貨幣。"), Utf8("Gil")],
                [2] = [Utf8("高級治療藥"), Utf8(""), Utf8("立即恢復一定體力。"), Utf8("高級治療藥")],
            },
            ["Addon"] = new()
            {
                [17] = [MacroBytes("<kilo(lnum1,\\,)>\uE049")],
            },
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["Warp", "Item", "Addon"],
            sheet => sheetsData.GetValueOrDefault(sheet),
            _ => null,
            "en",
            "TC",
            "2026.11.05");

        Assert.Equal("TC", artifact.Language);
        Assert.Equal("2026.11.05", artifact.GameVersion);
        Assert.Equal("前往花蜜棧橋", artifact.Sheets["Warp"]["10"]["Name"][0]);
        Assert.Equal("要乘船前往花蜜棧橋嗎？", artifact.Sheets["Warp"]["10"]["Question"][0]);
        Assert.Equal("高級治療藥", artifact.Sheets["Item"]["2"]["Name"][0]);
        Assert.Equal("<Format(IntegerParameter(1),FF022C)/>\uE049", artifact.Sheets["Addon"]["17"]["Text"][0]);
        Assert.True(artifact.AddonTemplates.TryGetValue("17", out var macro));
        Assert.Contains("kilo(", macro, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArtifact_PairsScriptRowsByKeyAndFiltersQuestJournalEntries()
    {
        var exh = NativeTestData.BuildExh(8, [0, 4], [(1, 8)], 1);
        var exd = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_SEQ_10", "Journal objective"), 0),
            (2u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_TODO_20", "Todo line"), 0),
            (3u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_QIB_30", "Hold the line!"), 0),
            (4u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_SYSTEM_40", "Examine the console."), 0),
            (5u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_NPC_50", "Welcome back!"), 0),
            (6u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_QIB_TODO_60", "Defeat the invaders"), 0),
            (7u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_DUMMYTODO_70", "Dummy todo"), 0),
            (8u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_SAYTODO_80", "Say todo"), 0),
        ]);

        // Reorder localized rows slightly and include all eight keys.
        var questRows = new Dictionary<uint, byte[][]>
        {
            [1] = [Utf8("TEXT_Q_001_SEQ_10"), Utf8("任務步驟")],
            [2] = [Utf8("TEXT_Q_001_TODO_20"), Utf8("任務目標")],
            [3] = [Utf8("TEXT_Q_001_QIB_30"), Utf8("守住防線！")],
            [4] = [Utf8("TEXT_Q_001_SYSTEM_40"), Utf8("調查了操作台。")],
            [10] = [Utf8("TEXT_Q_001_NPC_50"), MacroBytes("歡迎回來，<pcname(gstr1)>！")],
            [11] = [Utf8("TEXT_Q_001_QIB_TODO_60"), Utf8("打倒侵略者")],
            [12] = [Utf8("TEXT_Q_001_DUMMYTODO_70"), Utf8("占位目標")],
            [13] = [Utf8("TEXT_Q_001_SAYTODO_80"), Utf8("對話目標")],
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["quest/000/Example_00001"],
            sheet => sheet == "quest/000/Example_00001" ? questRows : null,
            path => path switch
            {
                "exd/quest/000/Example_00001.exh" => exh,
                "exd/quest/000/Example_00001_1_en.exd" => exd,
                _ => null,
            },
            "en",
            "TC",
            "2026.11.05");

        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_001_SEQ_10"));
        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_001_TODO_20"));
        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_001_QIB_TODO_60"));
        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_001_DUMMYTODO_70"));
        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_001_SAYTODO_80"));

        Assert.True(artifact.Scripts.TryGetValue("TEXT_Q_001_QIB_30", out var qib));
        Assert.Equal("Hold the line!", qib.English);
        Assert.Equal("守住防線！", qib.Text);

        Assert.True(artifact.Scripts.TryGetValue("TEXT_Q_001_SYSTEM_40", out var sys));
        Assert.Equal("Examine the console.", sys.English);
        Assert.Equal("調查了操作台。", sys.Text);

        Assert.True(artifact.Scripts.TryGetValue("TEXT_Q_001_NPC_50", out var npc));
        Assert.Equal(5u, npc.RowId);
        Assert.Equal("Welcome back!", npc.English);
        Assert.Equal("歡迎回來，<Highlight>ObjectParameter(1)</Highlight>！", npc.Text);
    }

    [Fact]
    public void BuildArtifact_SkippedQuestKeyStillBlocksRowIdHijackAndRespectsDataLogCategory()
    {
        var exh = NativeTestData.BuildExh(8, [0, 4], [(1, 8)], 1);
        var exd = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_002_SEQ_10", "Skipped objective"), 0),
        ]);
        var questRows = new Dictionary<uint, byte[][]>
        {
            // Localized sheet has a skipped _SEQ_ key and a shifted NPC key at rowId 1.
            [1] = [Utf8("TEXT_Q_002_NPC_99"), Utf8("不該錯配的台詞")],
            [2] = [Utf8("TEXT_Q_002_SEQ_10"), Utf8("任務步驟")],
            [3] = [Utf8("TEXT_Q_002_TODO_20"), Utf8("任務目標")],
        };

        var disabledSink = new FakePluginLog();
        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["quest/000/Example_00002"],
            sheet => sheet == "quest/000/Example_00002" ? questRows : null,
            path => path switch
            {
                "exd/quest/000/Example_00002.exh" => exh,
                "exd/quest/000/Example_00002_1_en.exd" => exd,
                _ => null,
            },
            "en",
            "TC",
            "2026.11.05",
            new PluginLog(disabledSink, new Configuration { LogData = false }, LogCategory.Data));

        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_002_NPC_99"));
        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_002_SEQ_10"));
        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_002_TODO_20"));
        Assert.Empty(disabledSink.Entries);

        var enabledSink = new FakePluginLog();
        RawExdTranslationLoader.BuildArtifact(
            ["quest/000/Example_00002"],
            sheet => sheet == "quest/000/Example_00002" ? questRows : null,
            path => path switch
            {
                "exd/quest/000/Example_00002.exh" => exh,
                "exd/quest/000/Example_00002_1_en.exd" => exd,
                _ => null,
            },
            "en",
            "TC",
            "2026.11.05",
            new PluginLog(enabledSink, new Configuration { LogData = true }, LogCategory.Data));

        Assert.Contains(enabledSink.Entries, e => e.Message.Contains("raw EXDs", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildArtifact_StoresLiveClientRowIdAndDoesNotMisPairShiftedRowIdFallback()
    {
        var exh = NativeTestData.BuildExh(8, [0, 4], [(5, 2)], 1);
        var exd = NativeTestData.BuildExd(
        [
            (5u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_KEPT", "Live kept line"), 0),
            (6u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_NEW", "Brand new line"), 0),
        ]);

        // Trailing CN/TC has a deleted key at row 5 and TEXT_Q_KEPT shifted to row 6.
        var localizedRows = new Dictionary<uint, byte[][]>
        {
            [5] = [Utf8("TEXT_Q_DELETED"), Utf8("已刪除的舊台詞")],
            [6] = [Utf8("TEXT_Q_KEPT"), Utf8("保留的台詞")],
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["quest/000/Shifted_00001"],
            sheet => sheet == "quest/000/Shifted_00001" ? localizedRows : null,
            path => path switch
            {
                "exd/quest/000/Shifted_00001.exh" => exh,
                "exd/quest/000/Shifted_00001_5_en.exd" => exd,
                _ => null,
            },
            "en",
            "TC",
            "2026.11.05");

        // TEXT_Q_KEPT pairs by key and stores the live client row id (5), not the localized row id (6).
        Assert.True(artifact.Scripts.TryGetValue("TEXT_Q_KEPT", out var kept));
        Assert.Equal(5u, kept.RowId);
        Assert.Equal("Live kept line", kept.English);
        Assert.Equal("保留的台詞", kept.Text);

        // TEXT_Q_DELETED must NOT fall back to live row 5 because live row 5's key belongs to TEXT_Q_KEPT.
        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_DELETED"));
    }

    [Fact]
    public void BuildArtifact_ExtractsMultiBranchEnglishAndTemplateFromScriptSeStrings()
    {
        var exh = NativeTestData.BuildExh(8, [0, 4], [(1, 1)], 1);
        var maleFemaleBytes = MacroBytes("Hello, <if(gnum4,madam,sir)>!");
        var keyBytes = Utf8("TEXT_CUTSCENE_01");

        // Build custom row payload manually because BuildPayload expects UTF-8 string.
        var fixedPayload = new byte[8 + keyBytes.Length + 1 + maleFemaleBytes.Length + 1];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(fixedPayload.AsSpan(0), 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(fixedPayload.AsSpan(4), (uint)(keyBytes.Length + 1));
        keyBytes.CopyTo(fixedPayload, 8);
        maleFemaleBytes.CopyTo(fixedPayload, 8 + keyBytes.Length + 1);

        var exd = NativeTestData.BuildExd([(1u, fixedPayload, 0)]);
        var rows = new Dictionary<uint, byte[][]>
        {
            [1] = [keyBytes, Utf8("你好！")],
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["cut_scene/060/VoiceMan_06000"],
            _ => rows,
            path => path switch
            {
                "exd/cut_scene/060/VoiceMan_06000.exh" => exh,
                "exd/cut_scene/060/VoiceMan_06000_1_en.exd" => exd,
                _ => null,
            },
            "en",
            "TC",
            "2026.11.05");

        var entry = Assert.Contains("TEXT_CUTSCENE_01", artifact.Scripts);
        Assert.NotNull(entry.EnglishVariants);
        Assert.Contains("Hello, madam!", entry.EnglishVariants);
        Assert.Contains("Hello, sir!", entry.EnglishVariants);
        Assert.NotNull(entry.Template);
        Assert.Contains("Hello,", entry.Template);
    }

    [Fact]
    public void BuildArtifact_LoadsCustomSplitPlayerNameScriptAndResolvesInStore()
    {
        const string key = "TEXT_CMNCNTWEEKLYBINGO_00372_KHLOEALIAPOF_000_130";
        const string enMacro =
            "Oh, <split(<string(gstr1)>, ,1)>! You're always helping Khloe so much. " +
            "Khloe just loves you to death! Oh, not really to death, of course! " +
            "Khloe would never kill one of her bestest storytelling friends!";
        const string liveLine =
            "Oh, Nedyar! You're always helping Khloe so much. " +
            "Khloe just loves you to death! Oh, not really to death, of course! " +
            "Khloe would never kill one of her bestest storytelling friends!";

        var exh = NativeTestData.BuildExh(8, [0, 4], [(0, 22)], 1);
        var keyBytes = Utf8(key);
        var enBytes = MacroBytes(enMacro);
        var payload = new byte[8 + keyBytes.Length + 1 + enBytes.Length + 1];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0), 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4), (uint)(keyBytes.Length + 1));
        keyBytes.CopyTo(payload, 8);
        enBytes.CopyTo(payload, 8 + keyBytes.Length + 1);

        var exd = NativeTestData.BuildExd([(21u, payload, 0)]);
        var rows = new Dictionary<uint, byte[][]>
        {
            [21] = [keyBytes, MacroBytes("謝謝你，<string(gstr1)>！")],
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["custom/003/CmnCntWeeklyBingo_00372"],
            _ => rows,
            path => path switch
            {
                "exd/custom/003/CmnCntWeeklyBingo_00372.exh" => exh,
                "exd/custom/003/CmnCntWeeklyBingo_00372_0_en.exd" => exd,
                _ => null,
            },
            "en",
            "TC",
            "2026.11.25");

        var entry = Assert.Contains(key, artifact.Scripts);
        Assert.Equal(
            "Oh, Player! You're always helping Khloe so much. " +
            "Khloe just loves you to death! Oh, not really to death, of course! " +
            "Khloe would never kill one of her bestest storytelling friends!",
            entry.English);
        Assert.Equal(
            $"Oh, {ScriptTextTemplate.Wildcard}! You're always helping Khloe so much. " +
            "Khloe just loves you to death! Oh, not really to death, of course! " +
            "Khloe would never kill one of her bestest storytelling friends!",
            entry.Template);

        var parsed = new ParsedArtifacts(ChineseVariant.Traditional, artifact, null);
        var storeWithPlayer = TranslationStore.Build(
            parsed,
            [],
            ChineseVariant.Traditional,
            new FakePluginLog(),
            displayResolver: text => MacroNormalizer.CleanForDisplay(text, playerName: "Nedyar Sol"),
            playerName: () => "Nedyar Sol");
        Assert.NotNull(storeWithPlayer);
        Assert.True(storeWithPlayer!.TryGetDialogue(liveLine, out var translatedWithName));
        Assert.Equal("謝謝你，Nedyar Sol！", translatedWithName);

        // Even without a live player name, the stored script template still matches.
        var storeNoPlayer = TranslationStore.Build(
            parsed,
            [],
            ChineseVariant.Traditional,
            new FakePluginLog(),
            displayResolver: text => MacroNormalizer.CleanForDisplay(text));
        Assert.NotNull(storeNoPlayer);
        Assert.True(storeNoPlayer!.TryGetDialogue(liveLine, out var translatedByTemplate));
        Assert.Equal("謝謝你，！", translatedByTemplate);
    }

    [Fact]
    public void BuildArtifact_ResolvesMixedFullAndSplitPlayerNameLinesAndPreservesSplitPartsInChinese()
    {
        static byte[] BuildKeyTextPayload(string rowKey, byte[] textBytes)
        {
            var keyBytes = Utf8(rowKey);
            var payload = new byte[8 + keyBytes.Length + 1 + textBytes.Length + 1];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0), 0);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4), (uint)(keyBytes.Length + 1));
            keyBytes.CopyTo(payload, 8);
            textBytes.CopyTo(payload, 8 + keyBytes.Length + 1);
            return payload;
        }

        const string mixedKey = "TEXT_TEST_001_MIXED";
        const string splitCnKey = "TEXT_TEST_001_SPLIT_CN";
        const string solutionKey = "TEXT_TEST_001_SOLUTION";

        var exh = NativeTestData.BuildExh(8, [0, 4], [(0, 10)], 1);
        var exd = NativeTestData.BuildExd(
        [
            (1u, BuildKeyTextPayload(mixedKey, MacroBytes("<string(gstr1)>, please ask <split(<string(gstr1)>, ,1)> and <split(<string(gstr1)>, ,2)>.")), 0),
            (2u, BuildKeyTextPayload(splitCnKey, MacroBytes("Well met, <split(<string(gstr1)>, ,1)> of House <split(<string(gstr1)>, ,2)>!")), 0),
            (3u, BuildKeyTextPayload(solutionKey, MacroBytes("<string(gstr1)> found a Solution.")), 0),
        ]);

        var rows = new Dictionary<uint, byte[][]>
        {
            [1] = [Utf8(mixedKey), MacroBytes("<string(gstr1)>，請轉告<split(<string(gstr1)>, ,1)>與<split(<string(gstr1)>, ,2)>。")],
            [2] = [Utf8(splitCnKey), MacroBytes("你好，<split(<string(gstr1)>, ,2)>家的<split(<string(gstr1)>, ,1)>！")],
            [3] = [Utf8(solutionKey), MacroBytes("<string(gstr1)>找到了解法。")],
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["custom/003/TestPlayerName_00001"],
            _ => rows,
            path => path switch
            {
                "exd/custom/003/TestPlayerName_00001.exh" => exh,
                "exd/custom/003/TestPlayerName_00001_0_en.exd" => exd,
                _ => null,
            },
            "en",
            "TC",
            "2026.12.22");

        var parsed = new ParsedArtifacts(ChineseVariant.Traditional, artifact, null);

        // Standard two-word name: mixed full + first + last line, split Chinese output, and substring-safe Solution line.
        var store = TranslationStore.Build(
            parsed,
            [],
            ChineseVariant.Traditional,
            new FakePluginLog(),
            displayResolver: text => MacroNormalizer.CleanForDisplay(text, playerName: "Nedyar Sol"),
            playerName: () => "Nedyar Sol")!;

        Assert.True(store.TryGetDialogue("Nedyar Sol, please ask Nedyar and Sol.", out var mixedCn));
        Assert.Equal("Nedyar Sol，請轉告Nedyar與Sol。", mixedCn);

        Assert.True(store.TryGetDialogue("Well met, Nedyar of House Sol!", out var splitCn));
        Assert.Equal("你好，Sol家的Nedyar！", splitCn);

        Assert.True(store.TryGetDialogue("Nedyar Sol found a Solution.", out var solutionCn));
        Assert.Equal("Nedyar Sol找到了解法。", solutionCn);

        // Name part that is a substring of "Player" ("Play") must not corrupt already-replaced placeholders.
        var playStore = TranslationStore.Build(
            parsed,
            [],
            ChineseVariant.Traditional,
            new FakePluginLog(),
            displayResolver: text => MacroNormalizer.CleanForDisplay(text, playerName: "Ray Play"),
            playerName: () => "Ray Play")!;

        Assert.True(playStore.TryGetDialogue("Ray Play, please ask Ray and Play.", out var playMixedCn));
        Assert.Equal("Ray Play，請轉告Ray與Play。", playMixedCn);
    }

    [Fact]
    public void BuildArtifact_MapsSelectionAndEntityNameSheetSlots()
    {
        static byte[][] WithSlots(int length, params (int Index, string Text)[] entries)
        {
            var row = new byte[length][];
            Array.Fill(row, []);
            foreach (var (index, text) in entries)
                row[index] = Utf8(text);
            return row;
        }

        var sheetsData = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["WarpLogic"] = new() { [2] = WithSlots(14, (11, "租借陸行鳥"), (12, "是"), (13, "否")) },
            ["CustomTalk"] = new() { [720896] = WithSlots(33, (31, "進行談話"), (32, "商店")) },
            ["TopicSelect"] = new() { [3276802] = [Utf8("古董交易")] },
            ["SpecialShop"] = new() { [1769473] = [Utf8("季節活動")] },
            ["GilShop"] = new() { [262151] = [Utf8("購買道具")] },
            ["InclusionShopCategory"] = new() { [1] = [Utf8("防護職業裝備")] },
            ["CollectablesShop"] = new() { [3866625] = [Utf8("交換改良材料")] },
            ["FccShop"] = new() { [2752513] = [Utf8("公會戰績交易")] },
            ["DisposalShop"] = new() { [3473409] = [Utf8("特殊商品交易員")] },
            ["PointMenu"] = new() { [2] = [Utf8("尋找推銷目標！")] },
            ["PointMenuString"] = new() { [3] = [Utf8("休息中的霍比格族")] },
            ["HalloweenNpcSelect"] = new() { [1] = [Utf8("女性角尊")] },
            ["ChocoboTaxiStand"] = new() { [1179650] = [Utf8("格里達尼亞")] },
            ["PlaceName"] = new() { [22] = [Utf8("利姆薩・羅敏薩")] },
            ["ClassJob"] = new() { [1] = [Utf8("劍術士")] },
            ["ContentFinderCondition"] = new() { [4] = [Utf8("s1d1_re"), Utf8("天然要害沙斯塔夏溶洞")] },
            ["Quest"] = new() { [65537] = [Utf8("招募冒險者")] },
            ["GrandCompany"] = new() { [1] = [Utf8("黑渦團")] },
            ["FCAuthority"] = new() { [2] = [Utf8("階級設定")] },
            ["GcArmyExpedition"] = new() { [1] = [Utf8("巡邏城內")] },
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            sheetsData.Keys.ToArray(),
            sheet => sheetsData.GetValueOrDefault(sheet),
            _ => null,
            "en",
            "TC",
            "2026.11.05");

        Assert.Equal("租借陸行鳥", artifact.Sheets["WarpLogic"]["2"]["Question"][0]);
        Assert.Equal("是", artifact.Sheets["WarpLogic"]["2"]["ResponseYes"][0]);
        Assert.Equal("否", artifact.Sheets["WarpLogic"]["2"]["ResponseNo"][0]);
        Assert.Equal("進行談話", artifact.Sheets["CustomTalk"]["720896"]["MainOption"][0]);
        Assert.Equal("商店", artifact.Sheets["CustomTalk"]["720896"]["SubOption"][0]);
        Assert.Equal("古董交易", artifact.Sheets["TopicSelect"]["3276802"]["Name"][0]);
        Assert.Equal("季節活動", artifact.Sheets["SpecialShop"]["1769473"]["Name"][0]);
        Assert.Equal("購買道具", artifact.Sheets["GilShop"]["262151"]["Name"][0]);
        Assert.Equal("防護職業裝備", artifact.Sheets["InclusionShopCategory"]["1"]["Name"][0]);
        Assert.Equal("交換改良材料", artifact.Sheets["CollectablesShop"]["3866625"]["Name"][0]);
        Assert.Equal("公會戰績交易", artifact.Sheets["FccShop"]["2752513"]["Name"][0]);
        Assert.Equal("特殊商品交易員", artifact.Sheets["DisposalShop"]["3473409"]["ShopName"][0]);
        Assert.Equal("尋找推銷目標！", artifact.Sheets["PointMenu"]["2"]["Unknown0"][0]);
        Assert.Equal("休息中的霍比格族", artifact.Sheets["PointMenuString"]["3"]["Unknown0"][0]);
        Assert.Equal("女性角尊", artifact.Sheets["HalloweenNpcSelect"]["1"]["Description"][0]);
        Assert.Equal("格里達尼亞", artifact.Sheets["ChocoboTaxiStand"]["1179650"]["PlaceName"][0]);
        Assert.Equal("利姆薩・羅敏薩", artifact.Sheets["PlaceName"]["22"]["Name"][0]);
        Assert.Equal("劍術士", artifact.Sheets["ClassJob"]["1"]["Name"][0]);
        Assert.Equal("天然要害沙斯塔夏溶洞", artifact.Sheets["ContentFinderCondition"]["4"]["Name"][0]);
        Assert.Equal("招募冒險者", artifact.Sheets["Quest"]["65537"]["Name"][0]);
        Assert.Equal("黑渦團", artifact.Sheets["GrandCompany"]["1"]["Name"][0]);
        Assert.Equal("階級設定", artifact.Sheets["FCAuthority"]["2"]["Name"][0]);
        Assert.Equal("巡邏城內", artifact.Sheets["GcArmyExpedition"]["1"]["Name"][0]);
    }

    [Fact]
    public void BuildArtifact_MapsAnimaTalkFateEventEnpcTitleAndTreasureSlots()
    {
        var sheetsData = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["AnimaWeapon5SpiritTalkParam"] = new()
            {
                [1] = [Utf8("開場白台詞"), Utf8("結尾台詞")],
            },
            ["AnimaWeaponFUITalkParam"] = new()
            {
                [2] = [Utf8("魂武介面開場"), Utf8("魂武介面結尾")],
            },
            ["FateEvent"] = new()
            {
                [3] =
                [
                    Utf8("事件第一句"),
                    Utf8("事件第二句"),
                    [],
                    [],
                    [],
                    [],
                    [],
                    Utf8("事件第八句"),
                ],
            },
            ["ENpcResident"] = new()
            {
                [1001] = [Utf8("阿爾菲諾"), Utf8("阿爾菲諾"), Utf8("拂曉血盟")],
            },
            ["Treasure"] = new()
            {
                [50] = [Utf8("寶箱"), Utf8("寶箱")],
            },
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            sheetsData.Keys.ToArray(),
            sheet => sheetsData.GetValueOrDefault(sheet),
            _ => null,
            "en",
            "TC",
            "2026.11.05");

        Assert.Equal("開場白台詞", artifact.Sheets["AnimaWeapon5SpiritTalkParam"]["1"]["Prologue"][0]);
        Assert.Equal("結尾台詞", artifact.Sheets["AnimaWeapon5SpiritTalkParam"]["1"]["Epilogue"][0]);
        Assert.Equal("魂武介面開場", artifact.Sheets["AnimaWeaponFUITalkParam"]["2"]["Prologue"][0]);
        Assert.Equal("魂武介面結尾", artifact.Sheets["AnimaWeaponFUITalkParam"]["2"]["Epilogue"][0]);
        Assert.Equal(8, artifact.Sheets["FateEvent"]["3"]["Text"].Length);
        Assert.Equal("事件第一句", artifact.Sheets["FateEvent"]["3"]["Text"][0]);
        Assert.Equal("事件第二句", artifact.Sheets["FateEvent"]["3"]["Text"][1]);
        Assert.Equal("事件第八句", artifact.Sheets["FateEvent"]["3"]["Text"][7]);
        Assert.Equal("阿爾菲諾", artifact.Sheets["ENpcResident"]["1001"]["Singular"][0]);
        Assert.Equal("拂曉血盟", artifact.Sheets["ENpcResident"]["1001"]["Title"][0]);
        Assert.Equal("寶箱", artifact.Sheets["Treasure"]["50"]["Unknown0"][0]);
    }

    [Fact]
    public void SheetSpecs_MatchesSheetCatalogOneToOne()
    {
        var dataManager = new StubDataManager();
        var catalogPairs = SheetCatalog.Create(dataManager)
            .Select(d => (d.Name, d.FieldName))
            .ToHashSet();

        var rawSpecPairs = RawExdTranslationLoader.SheetSpecs
            .SelectMany(spec => spec.Fields.Select(field => (spec.SheetName, field.FieldName)))
            .ToHashSet();

        Assert.Equal(catalogPairs, rawSpecPairs);
    }

    [Fact]
    public void BuildArtifact_SkipsCorruptExhCorruptExdAndSingleColumnScriptSheetsSafely()
    {
        var singleColExh = NativeTestData.BuildExh(8, [0], [(1, 1)], 1);
        var validExh = NativeTestData.BuildExh(8, [0, 4], [(1, 1)], 1);

        var rows = new Dictionary<uint, byte[][]>
        {
            [1] = [Utf8("TEXT_TEST_01"), Utf8("中文")],
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            [
                "quest/000/CorruptExh_00001",
                "quest/000/SingleCol_00002",
                "quest/000/CorruptExd_00003",
            ],
            _ => rows,
            path => path switch
            {
                "exd/quest/000/CorruptExh_00001.exh" => [1, 2, 3, 4],
                "exd/quest/000/SingleCol_00002.exh" => singleColExh,
                "exd/quest/000/CorruptExd_00003.exh" => validExh,
                "exd/quest/000/CorruptExd_00003_1_en.exd" => [9, 8, 7, 6],
                _ => null,
            },
            "en",
            "TC",
            "2026.11.05");

        Assert.Empty(artifact.Scripts);
    }

    [Fact]
    public void BuildArtifact_HandlesLanguageAgnosticRowIdFallbackNonQuestSeqSubRowsAndOutOfBoundsSlots()
    {
        // Language-agnostic EXH (language code 0 -> page path has no "_en" suffix).
        var agnosticExh = NativeTestData.BuildExh(8, [0, 4], [(1, 3)], 0);
        var exd = NativeTestData.BuildExd(
        [
            // Row 1: client key differs from localized key -> falls back to ByRowId.
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_CLIENT_DIFF_01", "Matched by row id."), 0),
            // Row 2: non-quest script with _SEQ_ marker -> must NOT be skipped.
            (2u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_CUSTOM_001_SEQ_00", "Custom sequence line."), 0),
            // Row 3: SubRowCount patched to 2 -> skipped.
            (3u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_CUSTOM_001_SUBROW", "Multi subrow."), 0),
        ]);

        // Patch row 3's SubRowCount in EXD body from 1 to 2.
        var parsedExd = ExdFile.Parse(exd);
        var tableSize = parsedExd.Rows.Count * 8;
        var row3DataOffset = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(exd.AsSpan(32 + 2 * 8 + 4));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(exd.AsSpan((int)row3DataOffset + 4), 2);

        var localizedSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["custom/000/Example_00001"] = new()
            {
                [1] = [Utf8("TEXT_LOCALIZED_KEY_01"), Utf8("以行號配對")],
                [2] = [Utf8("TEXT_CUSTOM_001_SEQ_00"), Utf8("非任務腳本保留")],
                [3] = [Utf8("TEXT_CUSTOM_001_SUBROW"), Utf8("應跳過")],
            },
            // Warp expects slots [0] (Name) and [1] (Question); supply only 1 slot so slot 1 is out-of-bounds.
            ["Warp"] = new()
            {
                [5] = [Utf8("只有名稱")],
            },
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["custom/000/Example_00001"],
            sheet => localizedSheets.GetValueOrDefault(sheet),
            path => path switch
            {
                "exd/custom/000/Example_00001.exh" => agnosticExh,
                "exd/custom/000/Example_00001_1.exd" => exd,
                _ => null,
            },
            "en",
            "TC",
            "2026.11.05");

        Assert.True(artifact.Scripts.TryGetValue("TEXT_LOCALIZED_KEY_01", out var byRow));
        Assert.Equal("Matched by row id.", byRow.English);
        Assert.Equal("以行號配對", byRow.Text);

        Assert.True(artifact.Scripts.TryGetValue("TEXT_CUSTOM_001_SEQ_00", out var nonQuestSeq));
        Assert.Equal("Custom sequence line.", nonQuestSeq.English);
        Assert.Equal("非任務腳本保留", nonQuestSeq.Text);

        Assert.False(artifact.Scripts.ContainsKey("TEXT_CUSTOM_001_SUBROW"));

        Assert.Equal("只有名稱", artifact.Sheets["Warp"]["5"]["Name"][0]);
        Assert.False(artifact.Sheets["Warp"]["5"].ContainsKey("Question"));
    }

    [Fact]
    public void BuildArtifact_MapsErrorAndLobbyAndScopesAddonTemplateKeysWithoutCollision()
    {
        var sheetsData = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Addon"] = new()
            {
                [25] = [MacroBytes("Addon<kilo(lnum1,\\,)>")],
            },
            ["Error"] = new()
            {
                [25] = [MacroBytes("Error<kilo(lnum1,\\,)>")],
                [13206] = [MacroBytes("當前伺服器忙碌中，需要排隊進行登錄，請耐心等待。<br>（當前排隊人數：<kilo(lnum1,\\,)>人）")],
            },
            ["Lobby"] = new()
            {
                [25] = [MacroBytes("要以<string(lstr1)>登入嗎？")],
                [1800] = [Utf8("確定要取消登入嗎？")],
            },
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["Addon", "Error", "Lobby"],
            sheet => sheetsData.GetValueOrDefault(sheet),
            _ => null,
            "en",
            "TC",
            "2026.11.25");

        Assert.Equal("當前伺服器忙碌中，需要排隊進行登錄，請耐心等待。\n（當前排隊人數：<Format(IntegerParameter(1),FF022C)/>人）",
            artifact.Sheets["Error"]["13206"]["Unknown0"][0]);
        Assert.Equal("要以<Highlight>StringParameter(1)</Highlight>登入嗎？",
            artifact.Sheets["Lobby"]["25"]["Text"][0]);
        Assert.Equal("確定要取消登入嗎？",
            artifact.Sheets["Lobby"]["1800"]["Text"][0]);

        Assert.True(artifact.AddonTemplates.TryGetValue("25", out var addonMacro));
        Assert.StartsWith("Addon", addonMacro, StringComparison.Ordinal);
        Assert.True(artifact.AddonTemplates.TryGetValue("Error:25", out var error25Macro));
        Assert.StartsWith("Error", error25Macro, StringComparison.Ordinal);
        Assert.True(artifact.AddonTemplates.TryGetValue("Error:13206", out var queueMacro));
        Assert.Contains("kilo(", queueMacro, StringComparison.Ordinal);
        Assert.True(artifact.AddonTemplates.TryGetValue("Lobby:25", out var lobbyMacro));
        Assert.Contains("string(", lobbyMacro, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadFromDirectories_And_LoadFromRawSources_ReturnNullWhenSourcesUnavailable()
    {
        var dataManager = new StubDataManager();
        var missingDir = Path.Combine(Path.GetTempPath(), $"sinophone-missing-{Guid.NewGuid():N}");

        Assert.Null(RawExdTranslationLoader.LoadFromDirectories(
            missingDir,
            missingDir,
            ChineseVariant.Traditional,
            useFallbackVariant: true,
            dataManager,
            "1.0",
            "1.0"));

        Assert.Null(RawExdTranslationLoader.LoadFromRawSources(
            primary: null,
            fallback: null,
            ChineseVariant.Traditional,
            useFallbackVariant: true,
            dataManager,
            "1.0",
            "1.0"));
    }

    private sealed class StubDataManager : Dalamud.Plugin.Services.IDataManager
    {
        public Dalamud.Game.ClientLanguage Language => Dalamud.Game.ClientLanguage.English;
        public Lumina.GameData GameData => null!;
        public Lumina.Excel.ExcelModule Excel => null!;
        public bool HasModifiedGameDataFiles => false;

        public Lumina.Excel.ExcelSheet<T> GetExcelSheet<T>(Dalamud.Game.ClientLanguage? language = null, string? name = null)
            where T : struct, Lumina.Excel.IExcelRow<T> => null!;

        public Lumina.Excel.SubrowExcelSheet<T> GetSubrowExcelSheet<T>(Dalamud.Game.ClientLanguage? language = null, string? name = null)
            where T : struct, Lumina.Excel.IExcelSubrow<T> => null!;

        public Lumina.Data.FileResource? GetFile(string path) => null;
        public T? GetFile<T>(string path) where T : Lumina.Data.FileResource => null;
        public Task<T> GetFileAsync<T>(string path, CancellationToken cancellationToken = default) where T : Lumina.Data.FileResource => Task.FromResult<T>(null!);
        public bool FileExists(string path) => false;
    }
}
