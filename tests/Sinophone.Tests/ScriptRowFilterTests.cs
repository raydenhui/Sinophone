using System.Buffers.Binary;
using System.Text;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class ScriptRowFilterTests : IDisposable
{
    private static readonly int[] TwoStringOffsets = [0, 4];

    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "sinophone-rowfilter-tests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    // -------------------------------------------------------------------------
    // 1. ScriptRowClassifier unit tests
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("TEXT_CLSARC000_00021_SEQ_00", ScriptRowFilter.Quest)]
    [InlineData("TEXT_CLSARC000_00021_TODO_00", ScriptRowFilter.Quest)]
    [InlineData("TEXT_CLSARC003_00068_QIB_TODO_001", ScriptRowFilter.Quest)]
    [InlineData("TEXT_CLSROG200_00146_QIB_TODO001", ScriptRowFilter.Quest)]
    [InlineData("TEXT_GAIUSA407_00749_DUMMYTODO_000_010", ScriptRowFilter.Quest)]
    [InlineData("TEXT_CHRHDB505_00502_SAYTODO_000_000", ScriptRowFilter.Quest)]
    [InlineData("text_q_001_seq_10", ScriptRowFilter.Quest)]
    [InlineData("SEQ_00", ScriptRowFilter.Quest)]
    [InlineData("TEXT_CLSARC000_00021_Q1_000_1", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CLSARC000_00021_A1_000_1", ScriptRowFilter.Selection)]
    [InlineData("TEXT_MANFST000_00083_A2_000_1", ScriptRowFilter.Selection)]
    [InlineData("TEXT_VOICEMAN_03001_Q1_000_000", ScriptRowFilter.Selection)]
    [InlineData("TEXT_VOICEMAN_05000_A16_000_001_NONE_VOICE", ScriptRowFilter.Selection)]
    [InlineData("TEXT_KINGZC401_05089_Q100_000_100", ScriptRowFilter.Selection)]
    [InlineData("TEXT_JOBSCH700_02927_CHOICE_Q1_001", ScriptRowFilter.Selection)]
    [InlineData("TEXT_FESESX002_05243_CHOICE1A1_000_000", ScriptRowFilter.Selection)]
    [InlineData("TEXT_STMBDZ915_02871_CHOICE2Q1_000_014", ScriptRowFilter.Selection)]
    [InlineData("TEXT_FESESX002_05243_CHOICE3_000_000", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CLSARC003_00068_INSTANCE_BATTLE_YESNO_TITLE", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CLSARC003_00068_INSTANCE_BATTLE_YESNO_YES", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CLSARC003_00068_INSTANCE_BATTLE_YESNO_NO", ScriptRowFilter.Selection)]
    [InlineData("TEXT_GAIUSC607_01007_SYSTEM_EVENTAREA_WARP_YESNO_TITLE", ScriptRowFilter.Selection)]
    [InlineData("TEXT_STMBDC105_03026_EVENTAREA_WARP_000_000", ScriptRowFilter.Selection)]
    [InlineData("TEXT_LUCKMF103_03646_Q0_000_006", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CLSWVR011_00534_SYSTEM_A0", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CHRHDB101_01204_Q2A4_000_4", ScriptRowFilter.Selection)]
    [InlineData("TEXT_OPENINGGRIDANIA_FST_SYSTEM_Q_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_OPENINGGRIDANIA_FST_SYSTEM_A_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CLSTHM100_00348_Q_000_1", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CLSTHM100_00348_A_000_1", ScriptRowFilter.Selection)]
    [InlineData("TEXT_LUCKZG013_03498_YESNO_000_000", ScriptRowFilter.Selection)]
    [InlineData("TEXT_SUBGSC801_05466_YESNOCHECK_000_029", ScriptRowFilter.Selection)]
    [InlineData("TEXT_SUBFST120_00700_CHOCOBO_PROMPT_TITLE", ScriptRowFilter.Selection)]
    [InlineData("TEXT_SUBFST120_00700_CONFIRM_000_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_SUBFST120_00700_SELECT_000_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_SUBFST120_00700_SELECTION_000_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_GAIUSE402_00053_BALLOON_000_140", ScriptRowFilter.ChatBubbles)]
    [InlineData("TEXT_Q_001_QIB_001_BALLOON_01", ScriptRowFilter.ChatBubbles)]
    [InlineData("TEXT_LUCKZC007_03390_BALLOON03390_000_030", ScriptRowFilter.ChatBubbles)]
    [InlineData("TEXT_CLSARC003_00068_IXAL01_BATTLETALK_01", ScriptRowFilter.BattleTalk)]
    [InlineData("TEXT_CLSLNC004_00056_BATTLE_TALK_0", ScriptRowFilter.BattleTalk)]
    [InlineData("TEXT_CLSCNJ002_00091_QIB_001_WULFIUE_BATTLETALK_01", ScriptRowFilter.BattleTalk)]
    [InlineData("TEXT_MANFST007_00447_QIB_PAPARIMO_ENTER", ScriptRowFilter.BattleTalk)]
    [InlineData("TEXT_JOBSCH650_02925_QIB_001_SYSTEM_02", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_CLSARC000_00021_ATHELYNA_000_1", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_CLSARC000_00021_SYSTEM_000_50", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_CLSARC004_00070_POP_MESSAGE", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_VOICEMAN_02200_000010_THANCRED", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_VOICEMAN_02200_A00010_MINFILIA", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_VOICEMAN_02500_Q00010_TELEDJIADELEDJI", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_MANFST503_00524_A00910_SERPENTAGENT", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_MANFST407_00521_IMPERIALSOLDIER_A_000_050", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_AKTKZC011_04220_MENUKI_000_000", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_SUBFST999_01437_MEMENUGU_000_090", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_FESEST102_00557_NONOTTA_000_030", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_SEQUENCE_00", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_TODOROKI_000_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_Q00_000_1", ScriptRowFilter.Selection)]
    [InlineData("TEXT_Q_001_A00_000_1", ScriptRowFilter.Selection)]
    [InlineData("TEXT_FESHLW801_04655_Q00_000", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CUSTOM_001_A01_000", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CUSTOM_001_A99_000", ScriptRowFilter.Selection)]
    [InlineData("TEXT_Q_001_Q000_000_1", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_A000_000_1", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_EXPLAIN_TRAIN_A1", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_EXPLAIN_TRAIN_A6", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_EXPLAIN_MENU", ScriptRowFilter.Selection)]
    [InlineData("TEXT_Q_001_NOT_SELECT_001", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_TALK_YESNO_NO", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_TALK_YESNO_YES", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_TALK_YESNOCHECK_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_TALK_Q_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_YES_TALK_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_NO_TALK_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_TALK_YES_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_TALK_NO_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_TALK_DEAD_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_NPC_DEAD_01", ScriptRowFilter.BattleTalk)]
    [InlineData("TEXT_CUSTOM_001_STARTMENU_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CUSTOM_001_ABOUTMENU_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CUSTOM_001_RULEMENU_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CUSTOM_001_CHALLENGEMENU_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CUSTOM_001_MAINMENU_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CUSTOM_001_MENU_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_Q_001_000_YES", ScriptRowFilter.Selection)]
    [InlineData("TEXT_Q_001_000_NO", ScriptRowFilter.Selection)]
    [InlineData("TEXT_Q_001_EXCHANGE_YES_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_Q_001_RETURN_NO_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_Q_001_DISMOUNT_YES_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_Q_001_EXITCONTENT_NO_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_EXITRANGE_001_YES_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_Q_001_YES_000_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_NO_000_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_CUSTOM_001_CHECKBOX_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_CUSTOM_001_CONFIRMINATION_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_SHOP_001_START_SHOP", ScriptRowFilter.Selection)]
    [InlineData("TEXT_SHOP_001_START_SHOP1", ScriptRowFilter.Selection)]
    [InlineData("TEXT_SHOP_001_SHOP_TALK", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_AETHERYTE_001_WARP_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_AETHERYTE_001_REGISTER_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_AETHERYTE_001_MOVE_INSTANCE_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_AETHERYTE_001_AETHERNET_01", ScriptRowFilter.Selection)]
    [InlineData("TEXT_AETHERYTE_001_C1W0", ScriptRowFilter.Selection)]
    [InlineData("TEXT_AETHERYTE_001_C1W12", ScriptRowFilter.Selection)]
    [InlineData("TEXT_AETHERYTE_001_STOP_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_AETHERYTE_001_FIRST_OPEN", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_AETHERYTE_001_FULL_OPEN", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_WARP_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_REGISTER_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_CUSTOM_001_UI_HEADER", ScriptRowFilter.Ui)]
    [InlineData("TEXT_Q_001_DAMMYTODO_01", ScriptRowFilter.Quest)]
    [InlineData("TEXT_Q_001_DUNMMYTODO_01", ScriptRowFilter.Quest)]
    [InlineData("TEXT_Q_001_QIB_BOOK_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_QIB_BOOK2_01", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_QIB_BOOK_BATTLETALK_01", ScriptRowFilter.BattleTalk)]
    [InlineData("TEXT_Q_001_QIB_GAUGE_01", ScriptRowFilter.Ui)]
    [InlineData("TEXT_Q_001_QIB_GAUGE02_01", ScriptRowFilter.Ui)]
    [InlineData("TEXT_Q_001_QIB_SCREENTEXT_01", ScriptRowFilter.Ui)]
    [InlineData("TEXT_Q_001_QIB_BALLISTA_01", ScriptRowFilter.Ui)]
    [InlineData("TEXT_Q_001_QIB_BALLISTA2_01", ScriptRowFilter.Ui)]
    [InlineData("TEXT_Q_001_A1B_000_1", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q_001_CHOICEABC_000_1", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_TODO_001_NPC_00", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_SEQ_001_NPC_00", ScriptRowFilter.Dialogue)]
    [InlineData("TEXT_Q1_001_NPC_00", ScriptRowFilter.Dialogue)]
    [InlineData("", ScriptRowFilter.Dialogue)]
    public void Classify_AssignsExpectedRowCategory(string key, ScriptRowFilter expected)
    {
        Assert.Equal(0x3F, (int)ScriptRowFilter.All);
        Assert.Equal(1 << 5, (int)ScriptRowFilter.Ui);
        Assert.Equal(expected, ScriptRowClassifier.Classify(key));
        Assert.Equal(expected, ScriptRowClassifier.ClassifyUtf8(Encoding.UTF8.GetBytes(key)));
        Assert.True(ScriptRowClassifier.Matches(key, expected));
        Assert.True(ScriptRowClassifier.MatchesUtf8(Encoding.UTF8.GetBytes(key), expected));
        Assert.True(ScriptRowClassifier.Matches(key, ScriptRowFilter.All));
        Assert.False(ScriptRowClassifier.Matches(key, ScriptRowFilter.None));
        Assert.False(ScriptRowClassifier.Matches(key, ScriptRowFilter.All & ~expected));
    }

    [Fact]
    public void ClassifyUtf8_HandlesKeysLongerThanStackBuffer()
    {
        var longPrefix = new string('X', 300);
        var questKey = $"TEXT_{longPrefix}_001_SEQ_00";
        var dialogueKey = $"TEXT_{longPrefix}_001_NPC_00";

        Assert.Equal(ScriptRowFilter.Quest, ScriptRowClassifier.ClassifyUtf8(Encoding.UTF8.GetBytes(questKey)));
        Assert.Equal(ScriptRowFilter.Dialogue, ScriptRowClassifier.ClassifyUtf8(Encoding.UTF8.GetBytes(dialogueKey)));
    }

    [Fact]
    public void BucketFor_ReusesChineseBucketForAllAndProducesValidUniqueFilterBuckets()
    {
        Assert.Equal(NativePagePool.BucketChinese, ScriptRowClassifier.BucketFor(ScriptRowFilter.All));

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var mask = 1; mask < (int)ScriptRowFilter.All; mask++)
        {
            var bucket = ScriptRowClassifier.BucketFor((ScriptRowFilter)mask);
            Assert.NotEqual(NativePagePool.BucketChinese, bucket);
            Assert.NotEqual(NativePagePool.BucketBilingual, bucket);
            Assert.True(NativePagePool.IsValidBucketName(bucket), $"Bucket '{bucket}' should be valid.");
            Assert.True(seen.Add(bucket), $"Duplicate bucket '{bucket}' for mask {mask}.");
        }
    }

    // -------------------------------------------------------------------------
    // 2. ExdPageBuilder.HasMatchingScriptRow & FilterScriptRows
    // -------------------------------------------------------------------------

    private static (ExhSchema Schema, byte[] LivePage, byte[] RawPage) BuildMixedQuestSheet()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, TwoStringOffsets, [(0, 12)], 1));
        var live = NativeTestData.BuildExd(
        [
            (0u, BuildRowWithFixedTag("TEXT_Q_001_SEQ_00", "Journal step 0", 0x11111111u), 0),
            (1u, BuildRowWithFixedTag("TEXT_Q_001_TODO_00", "Speak with Athelyna.", 0x22222222u), 0),
            (2u, BuildRowWithFixedTag("TEXT_Q_001_QIB_TODO_01", "Defeat the invaders!", 0x33333333u), 0),
            (3u, BuildRowWithFixedTag("TEXT_Q_001_ATHELYNA_000_1", "Welcome to the guild.", 0x44444444u), 0),
            (4u, BuildRowWithFixedTag("TEXT_Q_001_SYSTEM_000_50", "You have unlocked the quest.", 0x55555555u), 0),
            (5u, BuildRowWithFixedTag("TEXT_Q_001_A00910_AGENT", "All units accounted for!", 0x66666666u), 0),
            (6u, BuildRowWithFixedTag("TEXT_Q_001_Q1_000_1", "Will you join the guild?", 0x77777777u), 0),
            (7u, BuildRowWithFixedTag("TEXT_Q_001_A1_000_1", "Yes", 0x88888888u), 0),
            (8u, BuildRowWithFixedTag("TEXT_Q_001_CHOICE1A1_000_2", "Maybe later", 0x99999999u), 0),
            (9u, BuildRowWithFixedTag("TEXT_Q_001_INSTANCE_BATTLE_YESNO_TITLE", "Commence the battle?", 0xAAAAAAAAu), 0),
            (10u, BuildRowWithFixedTag("TEXT_Q_001_IXAL_BATTLETALK_01", "Intruders!", 0xBBBBBBBBu), 0),
            (11u, BuildRowWithFixedTag("TEXT_Q_001_BALLOON_000_10", "Over here!", 0xCCCCCCCCu), 0),
        ]);

        var raw = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_SEQ_00", "任務日誌0"), 0),
            (1u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_TODO_00", "和艾塞麗娜對話"), 0),
            (2u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_QIB_TODO_01", "打倒侵略者！"), 0),
            (3u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_ATHELYNA_000_1", "歡迎來到行會。"), 0),
            (4u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_SYSTEM_000_50", "開啟了職業任務。"), 0),
            (5u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_A00910_AGENT", "全員撤退完畢！"), 0),
            (6u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_Q1_000_1", "要加入行會嗎？"), 0),
            (7u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_A1_000_1", "是"), 0),
            (8u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_CHOICE1A1_000_2", "稍後再說"), 0),
            (9u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_INSTANCE_BATTLE_YESNO_TITLE", "要開始戰鬥嗎？"), 0),
            (10u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_IXAL_BATTLETALK_01", "什麼人？！"), 0),
            (11u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_BALLOON_000_10", "在這裡！"), 0),
        ]);

        return (schema, live, raw);
    }

    [Fact]
    public void FilterScriptRows_TalkOnly_TranslatesDialogueAndKeepsJournalChoicesBattleAndBalloonsEnglish()
    {
        var (schema, live, raw) = BuildMixedQuestSheet();

        var result = ExdPageBuilder.FilterScriptRows(
            raw,
            live,
            schema,
            ScriptRowFilter.Dialogue,
            new ExhPage(0, 12));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(3, result.PatchedCells);

        // Quest rows stay English
        Assert.Equal("Journal step 0", NativeTestData.ReadString(result.Data, 0, 12, 4));
        Assert.Equal("Speak with Athelyna.", NativeTestData.ReadString(result.Data, 1, 12, 4));
        Assert.Equal("Defeat the invaders!", NativeTestData.ReadString(result.Data, 2, 12, 4));
        // Dialogue rows become Chinese (including _SYSTEM_ and zero-padded A00910)
        Assert.Equal("歡迎來到行會。", NativeTestData.ReadString(result.Data, 3, 12, 4));
        Assert.Equal("開啟了職業任務。", NativeTestData.ReadString(result.Data, 4, 12, 4));
        Assert.Equal("全員撤退完畢！", NativeTestData.ReadString(result.Data, 5, 12, 4));
        // Selection rows stay English
        Assert.Equal("Will you join the guild?", NativeTestData.ReadString(result.Data, 6, 12, 4));
        Assert.Equal("Yes", NativeTestData.ReadString(result.Data, 7, 12, 4));
        Assert.Equal("Maybe later", NativeTestData.ReadString(result.Data, 8, 12, 4));
        Assert.Equal("Commence the battle?", NativeTestData.ReadString(result.Data, 9, 12, 4));
        // BattleTalk & ChatBubbles stay English
        Assert.Equal("Intruders!", NativeTestData.ReadString(result.Data, 10, 12, 4));
        Assert.Equal("Over here!", NativeTestData.ReadString(result.Data, 11, 12, 4));

        // Non-string fixed bytes and column-0 keys remain untouched on every row.
        var parsed = ExdFile.Parse(result.Data);
        Assert.Equal(0x44444444u, BinaryPrimitives.ReadUInt32BigEndian(parsed.Rows[3].Payload.AsSpan(8)));
        Assert.Equal("TEXT_Q_001_ATHELYNA_000_1", NativeTestData.ReadString(result.Data, 3, 12, 0));
        Assert.Equal(0x11111111u, BinaryPrimitives.ReadUInt32BigEndian(parsed.Rows[0].Payload.AsSpan(8)));
    }

    [Fact]
    public void FilterScriptRows_QuestsOnly_TranslatesOnlySeqAndTodoRows()
    {
        var (schema, live, raw) = BuildMixedQuestSheet();

        var result = ExdPageBuilder.FilterScriptRows(
            raw,
            live,
            schema,
            ScriptRowFilter.Quest,
            new ExhPage(0, 12));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(3, result.PatchedCells);

        Assert.Equal("任務日誌0", NativeTestData.ReadString(result.Data, 0, 12, 4));
        Assert.Equal("和艾塞麗娜對話", NativeTestData.ReadString(result.Data, 1, 12, 4));
        Assert.Equal("打倒侵略者！", NativeTestData.ReadString(result.Data, 2, 12, 4));
        Assert.Equal("Welcome to the guild.", NativeTestData.ReadString(result.Data, 3, 12, 4));
        Assert.Equal("Will you join the guild?", NativeTestData.ReadString(result.Data, 6, 12, 4));
        Assert.Equal("Intruders!", NativeTestData.ReadString(result.Data, 10, 12, 4));
        Assert.Equal("Over here!", NativeTestData.ReadString(result.Data, 11, 12, 4));
    }

    [Fact]
    public void FilterScriptRows_StoryWithoutSelection_KeepsEverySelectionRowEnglish()
    {
        var (schema, live, raw) = BuildMixedQuestSheet();
        var filter = ScriptRowFilter.Dialogue
                     | ScriptRowFilter.Quest
                     | ScriptRowFilter.BattleTalk
                     | ScriptRowFilter.ChatBubbles;

        var result = ExdPageBuilder.FilterScriptRows(raw, live, schema, filter, new ExhPage(0, 12));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(8, result.PatchedCells);

        // Journal, Dialogue, BattleTalk, Balloon -> Chinese
        Assert.Equal("任務日誌0", NativeTestData.ReadString(result.Data, 0, 12, 4));
        Assert.Equal("歡迎來到行會。", NativeTestData.ReadString(result.Data, 3, 12, 4));
        Assert.Equal("什麼人？！", NativeTestData.ReadString(result.Data, 10, 12, 4));
        Assert.Equal("在這裡！", NativeTestData.ReadString(result.Data, 11, 12, 4));
        // Selection -> English
        Assert.Equal("Will you join the guild?", NativeTestData.ReadString(result.Data, 6, 12, 4));
        Assert.Equal("Yes", NativeTestData.ReadString(result.Data, 7, 12, 4));
        Assert.Equal("Maybe later", NativeTestData.ReadString(result.Data, 8, 12, 4));
        Assert.Equal("Commence the battle?", NativeTestData.ReadString(result.Data, 9, 12, 4));
    }

    [Fact]
    public void FilterScriptRows_ReturnsUnchangedWhenZeroRowsMatchFilter()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, TwoStringOffsets, [(0, 2)], 1));
        var live = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_SEQ_00", "Journal"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_00", "Hello"), 0),
        ]);
        var raw = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_SEQ_00", "日誌"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_00", "你好"), 0),
        ]);

        Assert.False(ExdPageBuilder.HasMatchingScriptRow(live, schema, ScriptRowFilter.Selection));
        Assert.False(ExdPageBuilder.HasMatchingScriptRow(live, schema, ScriptRowFilter.BattleTalk));
        Assert.False(ExdPageBuilder.HasMatchingScriptRow(live, schema, ScriptRowFilter.ChatBubbles));
        Assert.True(ExdPageBuilder.HasMatchingScriptRow(live, schema, ScriptRowFilter.Dialogue));
        Assert.True(ExdPageBuilder.HasMatchingScriptRow(live, schema, ScriptRowFilter.Quest));

        var result = ExdPageBuilder.FilterScriptRows(raw, live, schema, ScriptRowFilter.Selection, new ExhPage(0, 2));

        Assert.Null(result.Error);
        Assert.False(result.Changed);
        Assert.Equal(live, result.Data);
    }

    [Fact]
    public void FilterScriptRows_MatchesByScriptKeyWhenRowIdsDifferBetweenLiveAndRaw()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, TwoStringOffsets, [(0, 3)], 1));
        var live = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_SEQ_00", "Journal"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_00", "Hello"), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NEW_GLOBAL_00", "Brand new line"), 0),
        ]);
        // Raw page has row 0 and 1 swapped, and lacks TEXT_Q_001_NEW_GLOBAL_00 (has an unrelated key at id 2).
        var raw = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_00", "你好"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_SEQ_00", "日誌"), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_CN_ONLY_00", "國服專屬"), 0),
        ]);

        var result = ExdPageBuilder.FilterScriptRows(raw, live, schema, ScriptRowFilter.Dialogue, new ExhPage(0, 3));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(1, result.PatchedCells);
        Assert.Equal(1, result.AddedRows);
        // Row 0 (SEQ) stayed English; Row 1 (NPC) matched raw row 0 by script key; Row 2 (global-only) stayed English!
        Assert.Equal("Journal", NativeTestData.ReadString(result.Data, 0, 8, 4));
        Assert.Equal("你好", NativeTestData.ReadString(result.Data, 1, 8, 4));
        Assert.Equal("Brand new line", NativeTestData.ReadString(result.Data, 2, 8, 4));
        // Live column-0 keys are always preserved.
        Assert.Equal("TEXT_Q_001_NPC_00", NativeTestData.ReadString(result.Data, 1, 8, 0));
        Assert.Equal("TEXT_Q_001_NEW_GLOBAL_00", NativeTestData.ReadString(result.Data, 2, 8, 0));
    }

    [Fact]
    public void FilterScriptRows_PreservesSeStringMacrosAndFallsBackWhenRawCellIsEmpty()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, TwoStringOffsets, [(0, 3)], 1));
        var enMacro = NativeTestData.MacroBytes("Hello, <if(gnum4,madam,sir)>!");
        var zhMacro = NativeTestData.MacroBytes("歡迎回來，<pcname(gstr1)>！");

        var live = NativeTestData.BuildExd(
        [
            (0u, BuildBinaryTwoColumnPayload("TEXT_Q_001_NPC_01", enMacro), 0),
            (1u, BuildBinaryTwoColumnPayload("TEXT_Q_001_Q1_01", enMacro), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_02", "Fallback English"), 0),
        ]);
        var raw = NativeTestData.BuildExd(
        [
            (0u, BuildBinaryTwoColumnPayload("TEXT_Q_001_NPC_01", zhMacro), 0),
            (1u, BuildBinaryTwoColumnPayload("TEXT_Q_001_Q1_01", zhMacro), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_02", ""), 0),
        ]);

        var result = ExdPageBuilder.FilterScriptRows(raw, live, schema, ScriptRowFilter.Dialogue, new ExhPage(0, 3));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(zhMacro, ReadRawCellBytes(result.Data, 0, 8, 4));
        Assert.Equal(enMacro, ReadRawCellBytes(result.Data, 1, 8, 4));
        Assert.Equal("Fallback English", NativeTestData.ReadString(result.Data, 2, 8, 4));
    }

    [Fact]
    public void FilterScriptRows_HandlesAllNoneSingleColumnAndCorruptInputsSafely()
    {
        var (schema, live, raw) = BuildMixedQuestSheet();

        // None -> live unchanged
        var none = ExdPageBuilder.FilterScriptRows(raw, live, schema, ScriptRowFilter.None);
        Assert.Null(none.Error);
        Assert.False(none.Changed);
        Assert.Equal(live, none.Data);

        // All -> translates every row (delegates to FillEmptyCells)
        var all = ExdPageBuilder.FilterScriptRows(raw, live, schema, ScriptRowFilter.All, new ExhPage(0, 12));
        Assert.Null(all.Error);
        Assert.Equal("任務日誌0", NativeTestData.ReadString(all.Data, 0, 12, 4));
        Assert.Equal("要加入行會嗎？", NativeTestData.ReadString(all.Data, 6, 12, 4));

        // Corrupt raw page -> fails open with live English
        var corruptRaw = ExdPageBuilder.FilterScriptRows([1, 2, 3], live, schema, ScriptRowFilter.Dialogue);
        Assert.NotNull(corruptRaw.Error);
        Assert.False(corruptRaw.Changed);
        Assert.Equal(live, corruptRaw.Data);

        // Corrupt live page -> fails open
        var corruptLive = ExdPageBuilder.FilterScriptRows(raw, [9, 8, 7], schema, ScriptRowFilter.Dialogue);
        Assert.NotNull(corruptLive.Error);
        Assert.False(corruptLive.Changed);
        Assert.False(ExdPageBuilder.HasMatchingScriptRow([9, 8, 7], schema, ScriptRowFilter.Dialogue));

        // Schema with <2 string columns -> rejected safely
        var oneColSchema = ExhSchema.Parse(NativeTestData.BuildExh(8, [0], [(0, 1)], 1));
        var oneColLive = NativeTestData.BuildExd([(0u, NativeTestData.BuildPayload(8, [0], "only"), 0)]);
        Assert.False(ExdPageBuilder.HasMatchingScriptRow(oneColLive, oneColSchema, ScriptRowFilter.Dialogue));
        var oneColResult = ExdPageBuilder.FilterScriptRows(oneColLive, oneColLive, oneColSchema, ScriptRowFilter.Dialogue);
        Assert.NotNull(oneColResult.Error);
        Assert.False(oneColResult.Changed);

        // ExpectedPage window mismatch -> rejected safely
        var badWindow = ExdPageBuilder.FilterScriptRows(raw, live, schema, ScriptRowFilter.Dialogue, new ExhPage(100, 12));
        Assert.NotNull(badWindow.Error);
        Assert.False(badWindow.Changed);
        Assert.Equal(live, badWindow.Data);
    }

    // -------------------------------------------------------------------------
    // 3. Exhaustive 32-subset property test across all ScriptRowFilter bitmasks
    // -------------------------------------------------------------------------

    [Fact]
    public void FilterScriptRows_EveryBitmaskSubsetProducesExactExpectedLanguagePerRow()
    {
        var (schema, live, raw) = BuildMixedQuestSheet();
        (uint RowId, ScriptRowFilter Kind, string English, string Chinese)[] expectedRows =
        [
            (0u, ScriptRowFilter.Quest, "Journal step 0", "任務日誌0"),
            (1u, ScriptRowFilter.Quest, "Speak with Athelyna.", "和艾塞麗娜對話"),
            (2u, ScriptRowFilter.Quest, "Defeat the invaders!", "打倒侵略者！"),
            (3u, ScriptRowFilter.Dialogue, "Welcome to the guild.", "歡迎來到行會。"),
            (4u, ScriptRowFilter.Dialogue, "You have unlocked the quest.", "開啟了職業任務。"),
            (5u, ScriptRowFilter.Dialogue, "All units accounted for!", "全員撤退完畢！"),
            (6u, ScriptRowFilter.Selection, "Will you join the guild?", "要加入行會嗎？"),
            (7u, ScriptRowFilter.Selection, "Yes", "是"),
            (8u, ScriptRowFilter.Selection, "Maybe later", "稍後再說"),
            (9u, ScriptRowFilter.Selection, "Commence the battle?", "要開始戰鬥嗎？"),
            (10u, ScriptRowFilter.BattleTalk, "Intruders!", "什麼人？！"),
            (11u, ScriptRowFilter.ChatBubbles, "Over here!", "在這裡！"),
        ];

        for (var mask = 0; mask <= (int)ScriptRowFilter.All; mask++)
        {
            var filter = (ScriptRowFilter)mask;
            var result = ExdPageBuilder.FilterScriptRows(raw, live, schema, filter, new ExhPage(0, 12));

            Assert.Null(result.Error);
            var parsed = ExdFile.Parse(result.Data);
            Assert.Equal(expectedRows.Length, parsed.Rows.Count);

            foreach (var (rowId, kind, english, chinese) in expectedRows)
            {
                var expectedText = (filter & kind) != 0 ? chinese : english;
                Assert.Equal(expectedText, NativeTestData.ReadString(result.Data, rowId, 12, 4));
            }
        }
    }

    // -------------------------------------------------------------------------
    // 4. Cross-patch PatchFromRawStrings with ScriptRowFilter
    // -------------------------------------------------------------------------

    [Fact]
    public void PatchFromRawStrings_RespectsScriptRowFilterWithFallbackAndConversion()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, TwoStringOffsets, [(0, 4)], 1));
        var live = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_SEQ_00", "Journal"), 0),
            (1u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_NPC_00", "Hello"), 0),
            (2u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_NPC_01", "Untranslated in primary"), 0),
            (3u, NativeTestData.BuildPayload(12, TwoStringOffsets, "TEXT_Q_001_Q1_00", "Proceed?"), 0),
        ]);

        var primary = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]>
        {
            [0] = ["TEXT_Q_001_SEQ_00", "日誌"],
            [1] = ["TEXT_Q_001_NPC_00", "简体你好"],
            [2] = ["TEXT_Q_001_NPC_01", "Untranslated English"],
            [3] = ["TEXT_Q_001_Q1_00", "要繼續嗎？"],
        });
        var fallback = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]>
        {
            [2] = ["TEXT_Q_001_NPC_01", "简体补全"],
        });

        var result = ExdPageBuilder.PatchFromRawStrings(
            live,
            schema,
            primary,
            fallback,
            convertFallback: static s => s.Replace("简", "簡").Replace("体", "體").Replace("补", "補"),
            convertOutput: static s => s.Replace("简", "簡").Replace("体", "體"),
            allowedStringSlots: new HashSet<int>([1]),
            scriptRowFilter: ScriptRowFilter.Dialogue);

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(2, result.PatchedCells);
        Assert.Equal("Journal", NativeTestData.ReadString(result.Data, 0, 12, 4));
        Assert.Equal("簡體你好", NativeTestData.ReadString(result.Data, 1, 12, 4));
        Assert.Equal("簡體補全", NativeTestData.ReadString(result.Data, 2, 12, 4));
        Assert.Equal("Proceed?", NativeTestData.ReadString(result.Data, 3, 12, 4));
    }

    [Fact]
    public void PatchFromRawStrings_MatchesShiftedScriptRowsByColumnZeroKeyAndFailsClosedOnSingleColumn()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, TwoStringOffsets, [(0, 4)], 1));
        var live = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_SEQ_00", "Journal"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_CAITSITH_047", "Ahem. Radlia?"), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_RADLIA_048", "Of course!"), 0),
            (3u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_Q1_00", "Join us?"), 0),
        ]);

        // Primary (like TC trailing Global) lacks row 1, so row 2 shifted into id 1 and row 3 into id 2.
        var primary = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]>
        {
            [0] = ["TEXT_Q_001_SEQ_00", "繁體日誌"],
            [1] = ["TEXT_Q_001_RADLIA_048", "當然不行！"],
            [2] = ["TEXT_Q_001_Q1_00", "要加入嗎？"],
        });
        // Fallback (like CN) has the missing row 1.
        var fallback = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]>
        {
            [0] = ["TEXT_Q_001_SEQ_00", "简体日志"],
            [1] = ["TEXT_Q_001_CAITSITH_047", "咳咳，拉德莉亚？"],
            [2] = ["TEXT_Q_001_RADLIA_048", "当然不行！"],
            [3] = ["TEXT_Q_001_Q1_00", "要加入吗？"],
        });

        var filtered = ExdPageBuilder.PatchFromRawStrings(
            live,
            schema,
            primary,
            fallback,
            convertFallback: static s => s.Replace("拉德莉亚", "拉德莉亞"),
            allowedStringSlots: new HashSet<int>([1]),
            scriptRowFilter: ScriptRowFilter.Dialogue,
            matchByScriptKey: true);

        Assert.Null(filtered.Error);
        Assert.True(filtered.Changed);
        Assert.Equal("Journal", NativeTestData.ReadString(filtered.Data, 0, 8, 4));
        Assert.Equal("咳咳，拉德莉亞？", NativeTestData.ReadString(filtered.Data, 1, 8, 4));
        Assert.Equal("當然不行！", NativeTestData.ReadString(filtered.Data, 2, 8, 4));
        Assert.Equal("Join us?", NativeTestData.ReadString(filtered.Data, 3, 8, 4));
        Assert.Equal("TEXT_Q_001_RADLIA_048", NativeTestData.ReadString(filtered.Data, 2, 8, 0));

        // Even with ScriptRowFilter.All, matchByScriptKey aligns shifted rows without misattribution.
        var allAligned = ExdPageBuilder.PatchFromRawStrings(
            live,
            schema,
            primary,
            fallback,
            convertFallback: static s => s.Replace("拉德莉亚", "拉德莉亞"),
            matchByScriptKey: true);

        Assert.Null(allAligned.Error);
        Assert.True(allAligned.Changed);
        Assert.Equal("繁體日誌", NativeTestData.ReadString(allAligned.Data, 0, 8, 4));
        Assert.Equal("咳咳，拉德莉亞？", NativeTestData.ReadString(allAligned.Data, 1, 8, 4));
        Assert.Equal("當然不行！", NativeTestData.ReadString(allAligned.Data, 2, 8, 4));
        Assert.Equal("要加入嗎？", NativeTestData.ReadString(allAligned.Data, 3, 8, 4));
        Assert.Equal("TEXT_Q_001_CAITSITH_047", NativeTestData.ReadString(allAligned.Data, 1, 8, 0));

        // Partial filter on <2 string columns must fail closed instead of leaking unfiltered rows.
        var oneColSchema = ExhSchema.Parse(NativeTestData.BuildExh(8, [0], [(0, 1)], 1));
        var oneColLive = NativeTestData.BuildExd([(0u, NativeTestData.BuildPayload(8, [0], "Hello"), 0)]);
        var oneColRaw = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]> { [0] = ["你好"] });
        var failClosed = ExdPageBuilder.PatchFromRawStrings(
            oneColLive,
            oneColSchema,
            oneColRaw,
            null,
            scriptRowFilter: ScriptRowFilter.Dialogue);

        Assert.NotNull(failClosed.Error);
        Assert.False(failClosed.Changed);
        Assert.Equal(oneColLive, failClosed.Data);
    }

    [Fact]
    public void BuildRawPage_EmptyPrimaryStubRowsPreserveFallbackScriptKeysForRowFiltering()
    {
        // Mirrors real TC Dawntrail stub sheets (BanYok*, ChrHdb93*, KinGdd*) where primary has
        // empty col0 and col1 while fallback (CN) holds the real TEXT_* keys and Chinese lines.
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, TwoStringOffsets, [(0, 3)], 1));
        var page = new ExhPage(0, 3);
        var live = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_BANYOK001_05330_SEQ_00", "Journal"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_BANYOK001_05330_NPC_00", "Hello"), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_BANYOK001_05330_Q1_00", "Proceed?"), 0),
        ]);
        var tcStubPrimary = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "", ""), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "", ""), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "", ""), 0),
        ]);
        var cnFallback = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_BANYOK001_05330_SEQ_00", "简体日志"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_BANYOK001_05330_NPC_00", "简体你好"), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_BANYOK001_05330_Q1_00", "要继续吗？"), 0),
        ]);

        var skipped = new List<string>();
        var outcome = NativePageService.BuildRawPage(
            "exd/quest/053/BanYok001_05330_0_en.exd",
            schema,
            page,
            tcStubPrimary,
            cnFallback,
            live,
            convertFallback: static s => s.Replace("简", "簡").Replace("体", "體"),
            convertOutput: null,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.Dialogue,
            skipped);

        Assert.False(outcome.Failed);
        Assert.True(outcome.Changed);
        Assert.Empty(skipped);
        Assert.Equal("Journal", NativeTestData.ReadString(outcome.Data, 0, 8, 4));
        Assert.Equal("簡體你好", NativeTestData.ReadString(outcome.Data, 1, 8, 4));
        Assert.Equal("Proceed?", NativeTestData.ReadString(outcome.Data, 2, 8, 4));
    }

    [Fact]
    public void FilterScriptRows_EmptyLiveStubRowsDoNotMatchOrLeakDisallowedRawCategories()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, TwoStringOffsets, [(0, 2)], 1));
        var liveEmptyStub = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "", ""), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "", ""), 0),
        ]);
        var raw = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_FESCHN001_01544_SEQ_00", "中文日誌"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_FESCHN001_01544_Q1_00", "要繼續嗎？"), 0),
        ]);

        Assert.False(ExdPageBuilder.HasMatchingScriptRow(liveEmptyStub, schema, ScriptRowFilter.Dialogue));

        var result = ExdPageBuilder.FilterScriptRows(
            raw,
            liveEmptyStub,
            schema,
            ScriptRowFilter.Dialogue,
            new ExhPage(0, 2));

        Assert.Null(result.Error);
        Assert.False(result.Changed);
        Assert.Equal(liveEmptyStub, result.Data);
    }

    // -------------------------------------------------------------------------
    // 5. NativePageService.BuildRawPage pipeline tests
    // -------------------------------------------------------------------------

    [Fact]
    public void BuildRawPage_AppliesFallbackConversionAndRowFilterAndFailsClosedWithoutLivePage()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, TwoStringOffsets, [(0, 3)], 1));
        var page = new ExhPage(0, 3);
        var live = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_SEQ_00", "Journal"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_00", "Hello"), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_01", "New line"), 0),
        ]);
        var primary = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_SEQ_00", "日誌"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_00", "简体你好"), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_01", "Untranslated"), 0),
        ]);
        var fallback = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_SEQ_00", "日志"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_00", "你好"), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_001_NPC_01", "简体补全"), 0),
        ]);

        var skipped = new List<string>();
        var outcome = NativePageService.BuildRawPage(
            "exd/quest/000/Example_00001_0_en.exd",
            schema,
            page,
            primary,
            fallback,
            live,
            convertFallback: static s => s.Replace("简", "簡").Replace("体", "體").Replace("补", "補"),
            convertOutput: static s => s.Replace("简", "簡").Replace("体", "體"),
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.Dialogue,
            skipped);

        Assert.False(outcome.Failed);
        Assert.True(outcome.Changed);
        Assert.Empty(skipped);
        Assert.Equal("Journal", NativeTestData.ReadString(outcome.Data, 0, 8, 4));
        Assert.Equal("簡體你好", NativeTestData.ReadString(outcome.Data, 1, 8, 4));
        Assert.Equal("簡體補全", NativeTestData.ReadString(outcome.Data, 2, 8, 4));

        // Without live gameBytes, a partial filter must fail closed rather than leak unfiltered Chinese.
        var missingLiveSkipped = new List<string>();
        var missingLive = NativePageService.BuildRawPage(
            "exd/quest/000/Example_00001_0_en.exd",
            schema,
            page,
            primary,
            fallback,
            gameBytes: null,
            convertFallback: static s => s,
            convertOutput: null,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.Dialogue,
            missingLiveSkipped);

        Assert.True(missingLive.Failed);
        Assert.Single(missingLiveSkipped);
        Assert.Contains("live page missing", missingLiveSkipped[0]);
    }

    // -------------------------------------------------------------------------
    // 6. NativePagePool dynamic buckets & ExdCacheFlushPolicy route diff
    // -------------------------------------------------------------------------

    [Fact]
    public void NativePagePool_SupportsIndependentFilterBucketsAndRejectsInvalidBucketNames()
    {
        var pool = new NativePagePool(Path.Combine(_tempRoot, "p_env"));
        var talkBucket = ScriptRowClassifier.BucketFor(ScriptRowFilter.Dialogue);
        var questBucket = ScriptRowClassifier.BucketFor(ScriptRowFilter.Quest);
        var noSelBucket = ScriptRowClassifier.BucketFor(
            ScriptRowFilter.Dialogue | ScriptRowFilter.Quest | ScriptRowFilter.BattleTalk | ScriptRowFilter.ChatBubbles);

        const string gamePath = "exd/quest/000/Example_00001_0_en.exd";
        Assert.True(pool.ChineseCache.Write(gamePath, [1]));
        Assert.True(pool.CacheFor(talkBucket).Write(gamePath, [2]));
        Assert.True(pool.CacheFor(questBucket).Write(gamePath, [3]));
        Assert.True(pool.CacheFor(noSelBucket).Write(gamePath, [4]));

        var manifest = new ActivePageManifest
        {
            Key = "talk-only",
            FormatVersion = 18,
            Sheets = 1,
            Pages = 1,
            Components = ["Talk"],
            Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [gamePath] = NativePagePool.RelativePoolPath(talkBucket, gamePath),
            },
        };
        Assert.True(pool.SaveManifest("talk-only", manifest));
        Assert.True(pool.TryLoadManifest("talk-only", 18, out _, out var talkRoutes));
        Assert.Equal([2], File.ReadAllBytes(talkRoutes[gamePath]));

        // Switching the same game path to another filter bucket produces a changed sheet for live RingBuffer flush.
        var questRoutes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [gamePath] = Path.Combine(pool.Root, questBucket, gamePath.Replace('/', Path.DirectorySeparatorChar)),
        };
        var changedSheets = ExdCacheFlushPolicy.ComputeChangedSheets(talkRoutes, questRoutes);
        Assert.Equal(["quest/000/Example_00001"], changedSheets);

        // Empty-filter cached entry round-trips cleanly in pool.json.
        var index = new PoolIndex { FormatVersion = 18 };
        index.Sheets[NativePagePool.EntryKey(ScriptRowClassifier.BucketFor(ScriptRowFilter.Selection), "quest/000/NoChoices_00001")] =
            new PoolSheetEntry { Pages = [], Changed = false };
        Assert.True(pool.SaveIndex(index));
        var reloaded = pool.LoadIndex(18);
        var emptyEntry = Assert.Contains("f_4:quest/000/NoChoices_00001", reloaded.Sheets);
        Assert.Empty(emptyEntry.Pages);
        Assert.False(emptyEntry.Changed);

        // Invalid bucket names are rejected to prevent path traversal.
        Assert.Throws<ArgumentException>(() => pool.CacheFor("../escape"));
        Assert.Throws<ArgumentException>(() => pool.CacheFor("a/b"));
        Assert.Throws<ArgumentException>(() => pool.CacheFor("UPPER"));
        Assert.Throws<ArgumentException>(() => pool.CacheFor("bad name"));
        Assert.Throws<ArgumentException>(() => pool.CacheFor(new string('a', 33)));
    }

    // -------------------------------------------------------------------------
    // 7. NativeUiPolicy.ScriptRowFilterFor invariants & presets
    // -------------------------------------------------------------------------

    [Fact]
    public void ScriptRowFilterFor_MatchesOwnerInvariantAcrossEveryRootAndSingleComponent()
    {
        foreach (var component in Enum.GetValues<NativeComponent>())
        {
            var config = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var surface in Enum.GetValues<TranslationSurface>())
                config.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;

            var surfaceForComp = NativeUiPolicy.SurfaceFor(component);
            if (surfaceForComp is not null)
                config.SurfaceSettingsFor(surfaceForComp.Value).Mode = DisplayMode.NativePage;

            foreach (var root in NativeSheetCatalog.ScriptRoots)
            {
                var sheet = $"{root}/001/Example_00001";
                var filter = NativeUiPolicy.ScriptRowFilterFor(config, sheet);
                var owns = NativeUiPolicy.ScriptOwnersFor(sheet).Contains(component);

                if (owns)
                    Assert.NotEqual(ScriptRowFilter.None, filter);
                else
                    Assert.Equal(ScriptRowFilter.None, filter);
            }
        }
    }

    [Fact]
    public void ScriptRowFilterFor_FullChineseAndPageAllSheetsReuseFullBucket()
    {
        var fullChinese = new Configuration { Enabled = true };
        ComponentPresets.Apply(fullChinese, ComponentPreset.FullChinese);

        foreach (var root in NativeSheetCatalog.ScriptRoots)
        {
            var sheet = $"{root}/001/Example_00001";
            var filter = NativeUiPolicy.ScriptRowFilterFor(fullChinese, sheet);
            Assert.Equal(ScriptRowFilter.All, filter);
            Assert.Equal(NativePagePool.BucketChinese, ScriptRowClassifier.BucketFor(filter));
        }

        var pageAll = new Configuration { Enabled = true, NativeUiEnabled = false, PageAllSheets = true };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            pageAll.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;

        Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(pageAll, "quest/000/Example_00001"));
        Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(pageAll, "cut_scene/060/VoiceMan_06000"));
    }

    [Fact]
    public void ScriptRowFilterFor_SeparatesTalkQuestDetailsSelectionBattleTalkChatBubblesAndSubtitles()
    {
        static Configuration Only(params TranslationSurface[] surfaces)
        {
            var cfg = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var surface in Enum.GetValues<TranslationSurface>())
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
            foreach (var surface in surfaces)
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
            return cfg;
        }

        Assert.Equal(ScriptRowFilter.Dialogue, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk), "quest/000/Q_00001"));
        Assert.Equal(ScriptRowFilter.Quest | ScriptRowFilter.Ui, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.QuestDetails), "quest/000/Q_00001"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Quests), "quest/000/Q_00001"));
        Assert.Equal(ScriptRowFilter.Selection, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Selection), "quest/000/Q_00001"));
        Assert.Equal(ScriptRowFilter.BattleTalk, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.BattleTalk), "quest/000/Q_00001"));
        Assert.Equal(ScriptRowFilter.ChatBubbles, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.ChatBubbles), "quest/000/Q_00001"));
        Assert.Equal(
            ScriptRowFilter.Dialogue | ScriptRowFilter.Quest | ScriptRowFilter.Ui,
            NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk, TranslationSurface.QuestDetails), "quest/000/Q_00001"));

        // cut_scene: Dialogue owned by Talk or Subtitles; Selection owned by Selection; both -> All.
        Assert.Equal(ScriptRowFilter.Dialogue, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Subtitle), "cut_scene/060/VoiceMan_06000"));
        Assert.Equal(ScriptRowFilter.Dialogue, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk), "cut_scene/060/VoiceMan_06000"));
        Assert.Equal(ScriptRowFilter.Selection, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Selection), "cut_scene/060/VoiceMan_06000"));
        Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Subtitle, TranslationSurface.Selection), "cut_scene/060/VoiceMan_06000"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Quests), "cut_scene/060/VoiceMan_06000"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.QuestDetails), "cut_scene/060/VoiceMan_06000"));
    }

    // -------------------------------------------------------------------------
    // 8. End-to-end Policy -> BuildRawPage -> Pool -> Manifest -> Resolver test
    // -------------------------------------------------------------------------

    [Fact]
    public void EndToEnd_MultiConfigRouteSwapServesIsolatedFilteredPagesAndTriggersFlush()
    {
        var (questSchema, liveQuest, rawQuest) = BuildMixedQuestSheet();

        var cutExh = NativeTestData.BuildExh(8, TwoStringOffsets, [(0, 3)], 1);
        var cutSchema = ExhSchema.Parse(cutExh);
        var liveCut = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_VOICEMAN_03001_000010_THANCRED", "Listen closely."), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_VOICEMAN_03001_Q1_000_000", "What will you say?"), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_VOICEMAN_03001_A1_000_001", "I agree."), 0),
        ]);
        var rawCut = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_VOICEMAN_03001_000010_THANCRED", "仔細聽好。"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_VOICEMAN_03001_Q1_000_000", "要說什麼？"), 0),
            (2u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_VOICEMAN_03001_A1_000_001", "我同意。"), 0),
        ]);

        // A quest sheet with zero Selection rows (only Dialogue + Quest).
        var noChoiceSchema = ExhSchema.Parse(NativeTestData.BuildExh(8, TwoStringOffsets, [(0, 2)], 1));
        var liveNoChoice = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_002_SEQ_00", "Simple journal"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_002_NPC_00", "Simple talk"), 0),
        ]);
        var rawNoChoice = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_002_SEQ_00", "簡單日誌"), 0),
            (1u, NativeTestData.BuildPayload(8, TwoStringOffsets, "TEXT_Q_002_NPC_00", "簡單對話"), 0),
        ]);

        const string questSheet = "quest/000/ClsArc000_00021";
        const string noChoiceSheet = "quest/000/NoChoice_00002";
        const string cutSheet = "cut_scene/030/VoiceMan_03001";
        var sheetData = new Dictionary<string, (ExhSchema Schema, byte[] Live, byte[] Raw)>(StringComparer.Ordinal)
        {
            [questSheet] = (questSchema, liveQuest, rawQuest),
            [noChoiceSheet] = (noChoiceSchema, liveNoChoice, rawNoChoice),
            [cutSheet] = (cutSchema, liveCut, rawCut),
        };

        var pool = new NativePagePool(Path.Combine(_tempRoot, "pool"));
        var resolver = new GameFileRedirectResolver();

        Dictionary<string, string> PrepareAndActivate(string configKey, Configuration cfg)
        {
            var rules = NativeUiPolicy.ScriptRules(cfg, sheetData.Keys);
            var manifestRoutes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var skipped = new List<string>();

            foreach (var rule in rules)
            {
                var (schema, live, raw) = sheetData[rule.Sheet];
                var pagePath = $"exd/{rule.Sheet}_0_en.exd";
                var bucket = ScriptRowClassifier.BucketFor(rule.RowFilter);

                if (rule.RowFilter != ScriptRowFilter.All
                    && !ExdPageBuilder.HasMatchingScriptRow(live, schema, rule.RowFilter))
                {
                    continue;
                }

                var outcome = NativePageService.BuildRawPage(
                    pagePath,
                    schema,
                    schema.Pages[0],
                    raw,
                    null,
                    live,
                    static s => s,
                    null,
                    null,
                    rule.RowFilter,
                    skipped);

                Assert.False(outcome.Failed);
                Assert.Empty(skipped);
                if (rule.RowFilter != ScriptRowFilter.All && !outcome.Changed)
                    continue;

                Assert.True(pool.CacheFor(bucket).Write(pagePath, outcome.Data));
                manifestRoutes[pagePath] = NativePagePool.RelativePoolPath(bucket, pagePath);
            }

            var manifest = new ActivePageManifest
            {
                Key = configKey,
                FormatVersion = 18,
                Sheets = manifestRoutes.Count,
                Pages = manifestRoutes.Count,
                Routes = manifestRoutes,
            };
            Assert.True(pool.SaveManifest(configKey, manifest));
            Assert.True(pool.TryLoadManifest(configKey, 18, out _, out var resolvedRoutes));
            resolver.Update(resolvedRoutes);
            return resolvedRoutes;
        }

        // Config A: Talk only (Quests & Selection OFF)
        var talkOnly = new Configuration { Enabled = true, NativeUiEnabled = true };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            talkOnly.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
        talkOnly.TalkSettings.Mode = DisplayMode.NativePage;

        var routesA = PrepareAndActivate("talk-only", talkOnly);
        Assert.Equal(3, routesA.Count);

        var questPathA = resolver.Resolve($"exd/{questSheet}_0_en.exd");
        Assert.NotNull(questPathA);
        var questBytesA = File.ReadAllBytes(questPathA);
        Assert.Equal("歡迎來到行會。", NativeTestData.ReadString(questBytesA, 3, 12, 4));
        Assert.Equal("Journal step 0", NativeTestData.ReadString(questBytesA, 0, 12, 4));
        Assert.Equal("Will you join the guild?", NativeTestData.ReadString(questBytesA, 6, 12, 4));

        var cutPathA = resolver.Resolve($"exd/{cutSheet}_0_en.exd");
        Assert.NotNull(cutPathA);
        var cutBytesA = File.ReadAllBytes(cutPathA);
        Assert.Equal("仔細聽好。", NativeTestData.ReadString(cutBytesA, 0, 8, 4));
        Assert.Equal("What will you say?", NativeTestData.ReadString(cutBytesA, 1, 8, 4));
        Assert.Equal("I agree.", NativeTestData.ReadString(cutBytesA, 2, 8, 4));

        // Config B: Selection only (Talk & Quests OFF) -> noChoiceSheet is NOT written or routed!
        var selOnly = new Configuration { Enabled = true, NativeUiEnabled = true };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            selOnly.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
        selOnly.SelectionSettings.Mode = DisplayMode.NativePage;

        var routesB = PrepareAndActivate("sel-only", selOnly);
        Assert.Equal(2, routesB.Count);
        Assert.Null(resolver.Resolve($"exd/{noChoiceSheet}_0_en.exd"));

        var questPathB = resolver.Resolve($"exd/{questSheet}_0_en.exd");
        Assert.NotNull(questPathB);
        var questBytesB = File.ReadAllBytes(questPathB);
        Assert.Equal("Welcome to the guild.", NativeTestData.ReadString(questBytesB, 3, 12, 4));
        Assert.Equal("Journal step 0", NativeTestData.ReadString(questBytesB, 0, 12, 4));
        Assert.Equal("要加入行會嗎？", NativeTestData.ReadString(questBytesB, 6, 12, 4));

        var cutPathB = resolver.Resolve($"exd/{cutSheet}_0_en.exd");
        Assert.NotNull(cutPathB);
        var cutBytesB = File.ReadAllBytes(cutPathB);
        Assert.Equal("Listen closely.", NativeTestData.ReadString(cutBytesB, 0, 8, 4));
        Assert.Equal("要說什麼？", NativeTestData.ReadString(cutBytesB, 1, 8, 4));
        Assert.Equal("我同意。", NativeTestData.ReadString(cutBytesB, 2, 8, 4));

        // Swapping from Talk-only to Selection-only marks all 3 sheets as changed for live RingBuffer flush.
        var changed = ExdCacheFlushPolicy.ComputeChangedSheets(routesA, routesB);
        Assert.Equal([cutSheet, questSheet, noChoiceSheet], changed);

        // Both filter buckets coexist in the pool without overwriting each other.
        Assert.NotEqual(questPathA, questPathB);
        Assert.Equal("歡迎來到行會。", NativeTestData.ReadString(File.ReadAllBytes(questPathA), 3, 12, 4));
        Assert.Equal("Welcome to the guild.", NativeTestData.ReadString(File.ReadAllBytes(questPathB), 3, 12, 4));
    }

    // -------------------------------------------------------------------------
    // 9. ChoiceColumns row filtering (GoldSaucerTalk) & mixed Talk scripts
    // -------------------------------------------------------------------------

    [Fact]
    public void FilterChoiceRows_SeparatesDialogueAndSelectionRowsAndPreservesMacrosAndFixedBytes()
    {
        var enMacro = NativeTestData.MacroBytes("Early again, <if(gnum4,madam,sir)>?");
        var zhMacro = NativeTestData.MacroBytes("來早了嗎，<if(gnum4,小姐,先生)>？");
        var choiceEnMacro = NativeTestData.MacroBytes("Try <if(gnum4,hers,his)> luck.");
        var choiceZhMacro = NativeTestData.MacroBytes("試試<if(gnum4,她,他)>的運氣。");

        var (schema, live, raw) = BuildChoiceSheet(enMacro, zhMacro, choiceEnMacro, choiceZhMacro);
        var page = new ExhPage(100, 5);

        Assert.True(ExdPageBuilder.HasMatchingChoiceRow(live, schema, ScriptRowFilter.Dialogue));
        Assert.True(ExdPageBuilder.HasMatchingChoiceRow(live, schema, ScriptRowFilter.Selection));
        Assert.True(ExdPageBuilder.HasMatchingChoiceRow(live, schema, ScriptRowFilter.All));
        Assert.False(ExdPageBuilder.HasMatchingChoiceRow(live, schema, ScriptRowFilter.None));

        // Dialogue-only EXD has no Selection match; Selection-only EXD has no Dialogue match.
        var dialogueOnlyExd = NativeTestData.BuildExd(
        [
            (100u, BuildChoicePayload(0x100u), 0),
            (101u, BuildChoiceStringPayload(0x101u, "Pure dialogue line."), 0),
        ]);
        Assert.True(ExdPageBuilder.HasMatchingChoiceRow(dialogueOnlyExd, schema, ScriptRowFilter.Dialogue));
        Assert.False(ExdPageBuilder.HasMatchingChoiceRow(dialogueOnlyExd, schema, ScriptRowFilter.Selection));

        var selectionOnlyExd = NativeTestData.BuildExd(
        [
            (100u, BuildChoicePayload(0x100u), 0),
            (103u, BuildChoiceStringPayload(0x103u, "Buy?", "Yes", "No"), 0),
        ]);
        Assert.False(ExdPageBuilder.HasMatchingChoiceRow(selectionOnlyExd, schema, ScriptRowFilter.Dialogue));
        Assert.True(ExdPageBuilder.HasMatchingChoiceRow(selectionOnlyExd, schema, ScriptRowFilter.Selection));

        // 1. Dialogue filter: translates only pure Dialogue rows (101, 102); keeps Selection rows (103, 104) English.
        var dialogueResult = ExdPageBuilder.FilterChoiceRows(raw, live, schema, ScriptRowFilter.Dialogue, page);
        Assert.Null(dialogueResult.Error);
        Assert.True(dialogueResult.Changed);
        Assert.Equal("", NativeTestData.ReadString(dialogueResult.Data, 100, ChoiceFixedSize, 0));
        Assert.Equal("你太早來了吧。", NativeTestData.ReadString(dialogueResult.Data, 101, ChoiceFixedSize, 0));
        Assert.Equal("", NativeTestData.ReadString(dialogueResult.Data, 101, ChoiceFixedSize, 4));
        Assert.Equal(zhMacro, ReadRawCellBytes(dialogueResult.Data, 102, ChoiceFixedSize, 0));
        Assert.Equal("Buy a Jumbo Cactpot ticket?", NativeTestData.ReadString(dialogueResult.Data, 103, ChoiceFixedSize, 0));
        Assert.Equal("Buy", NativeTestData.ReadString(dialogueResult.Data, 103, ChoiceFixedSize, 4));
        Assert.Equal("Cancel", NativeTestData.ReadString(dialogueResult.Data, 103, ChoiceFixedSize, 8));
        Assert.Equal("Pick a line.", NativeTestData.ReadString(dialogueResult.Data, 104, ChoiceFixedSize, 0));
        Assert.Equal(choiceEnMacro, ReadRawCellBytes(dialogueResult.Data, 104, ChoiceFixedSize, 4));
        Assert.Equal("Exit", NativeTestData.ReadString(dialogueResult.Data, 104, ChoiceFixedSize, 40));

        // Fixed non-string bytes remain untouched on every row.
        var parsedDialogue = ExdFile.Parse(dialogueResult.Data);
        for (var i = 0; i < 5; i++)
            Assert.Equal((uint)(0x100 + i), BinaryPrimitives.ReadUInt32BigEndian(parsedDialogue.Rows[i].Payload.AsSpan(44, 4)));

        // 2. Selection filter: translates Selection prompts and choice columns (103, 104); keeps Dialogue rows (101, 102) English.
        var selectionResult = ExdPageBuilder.FilterChoiceRows(raw, live, schema, ScriptRowFilter.Selection, page);
        Assert.Null(selectionResult.Error);
        Assert.True(selectionResult.Changed);
        Assert.Equal("You are early for the drawing.", NativeTestData.ReadString(selectionResult.Data, 101, ChoiceFixedSize, 0));
        Assert.Equal(enMacro, ReadRawCellBytes(selectionResult.Data, 102, ChoiceFixedSize, 0));
        Assert.Equal("要購買仙人仙彩嗎？", NativeTestData.ReadString(selectionResult.Data, 103, ChoiceFixedSize, 0));
        Assert.Equal("購買", NativeTestData.ReadString(selectionResult.Data, 103, ChoiceFixedSize, 4));
        Assert.Equal("取消", NativeTestData.ReadString(selectionResult.Data, 103, ChoiceFixedSize, 8));
        Assert.Equal("選擇一條。", NativeTestData.ReadString(selectionResult.Data, 104, ChoiceFixedSize, 0));
        Assert.Equal(choiceZhMacro, ReadRawCellBytes(selectionResult.Data, 104, ChoiceFixedSize, 4));
        Assert.Equal("離開", NativeTestData.ReadString(selectionResult.Data, 104, ChoiceFixedSize, 40));

        // 3. All filter delegates to FillEmptyCells (returns raw directly when no cell is empty); None keeps live bytes.
        var allResult = ExdPageBuilder.FilterChoiceRows(raw, live, schema, ScriptRowFilter.All, page);
        Assert.Null(allResult.Error);
        Assert.False(allResult.Changed);
        Assert.Equal("你太早來了吧。", NativeTestData.ReadString(allResult.Data, 101, ChoiceFixedSize, 0));
        Assert.Equal("要購買仙人仙彩嗎？", NativeTestData.ReadString(allResult.Data, 103, ChoiceFixedSize, 0));
        Assert.Equal("購買", NativeTestData.ReadString(allResult.Data, 103, ChoiceFixedSize, 4));

        var noneResult = ExdPageBuilder.FilterChoiceRows(raw, live, schema, ScriptRowFilter.None, page);
        Assert.Null(noneResult.Error);
        Assert.False(noneResult.Changed);
        Assert.Equal(live, noneResult.Data);
    }

    [Fact]
    public void FilterChoiceRows_FailsClosedOnSingleColumnCorruptBytesAndPageMismatch()
    {
        var oneColSchema = ExhSchema.Parse(NativeTestData.BuildExh(4, [0], [(0, 1)], 1));
        var oneColLive = NativeTestData.BuildExd([(0u, NativeTestData.BuildPayload(4, [0], "Hello"), 0)]);
        var oneColRaw = NativeTestData.BuildExd([(0u, NativeTestData.BuildPayload(4, [0], "你好"), 0)]);

        Assert.False(ExdPageBuilder.HasMatchingChoiceRow(oneColLive, oneColSchema, ScriptRowFilter.Dialogue));
        var oneColResult = ExdPageBuilder.FilterChoiceRows(
            oneColRaw, oneColLive, oneColSchema, ScriptRowFilter.Dialogue, new ExhPage(0, 1));
        Assert.NotNull(oneColResult.Error);
        Assert.Contains("at least two string columns", oneColResult.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(oneColLive, oneColResult.Data);

        var (schema, live, raw) = BuildChoiceSheet();
        byte[] corrupt = [1, 2, 3, 4];
        Assert.False(ExdPageBuilder.HasMatchingChoiceRow(corrupt, schema, ScriptRowFilter.Dialogue));
        var corruptResult = ExdPageBuilder.FilterChoiceRows(raw, corrupt, schema, ScriptRowFilter.Dialogue);
        Assert.NotNull(corruptResult.Error);
        Assert.Equal(corrupt, corruptResult.Data);

        var mismatchResult = ExdPageBuilder.FilterChoiceRows(
            raw, live, schema, ScriptRowFilter.Dialogue, new ExhPage(999, 5));
        Assert.NotNull(mismatchResult.Error);
        Assert.Equal(live, mismatchResult.Data);
    }

    [Fact]
    public void PatchFromRawStrings_ChoiceColumns_PatchesSlot0ByRowIdWithFallbackAndConversion()
    {
        var (schema, live, _) = BuildChoiceSheet();

        var primaryStrings = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]>
        {
            // Row 101 has no primary translation (matches live or empty); fallback fills it.
            [102] = ["简体提示"],
            [103] = ["要购买吗？", "购买", "取消"],
        });
        var fallbackStrings = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]>
        {
            [101] = ["你来早了。"],
            [104] = ["选一个", "简体选项", "", "", "", "", "", "", "", "", "退出"],
        });

        static string Convert(string s)
            => s.Replace("简", "簡").Replace("体", "體").Replace("来", "來")
                .Replace("购", "購").Replace("买", "買").Replace("吗", "嗎")
                .Replace("选", "選").Replace("个", "個").Replace("项", "項");

        var dialoguePatched = ExdPageBuilder.PatchFromRawStrings(
            live,
            schema,
            primaryStrings,
            fallbackStrings,
            convertFallback: Convert,
            convertOutput: Convert,
            scriptRowFilter: ScriptRowFilter.Dialogue,
            rowFilterMode: RowFilterMode.ChoiceColumns);

        Assert.Null(dialoguePatched.Error);
        Assert.True(dialoguePatched.Changed);
        Assert.Equal("你來早了。", NativeTestData.ReadString(dialoguePatched.Data, 101, ChoiceFixedSize, 0));
        Assert.Equal("簡體提示", NativeTestData.ReadString(dialoguePatched.Data, 102, ChoiceFixedSize, 0));
        // Selection rows stayed English
        Assert.Equal("Buy a Jumbo Cactpot ticket?", NativeTestData.ReadString(dialoguePatched.Data, 103, ChoiceFixedSize, 0));
        Assert.Equal("Buy", NativeTestData.ReadString(dialoguePatched.Data, 103, ChoiceFixedSize, 4));
        Assert.Equal("Pick a line.", NativeTestData.ReadString(dialoguePatched.Data, 104, ChoiceFixedSize, 0));
        Assert.Equal("Exit", NativeTestData.ReadString(dialoguePatched.Data, 104, ChoiceFixedSize, 40));

        var selectionPatched = ExdPageBuilder.PatchFromRawStrings(
            live,
            schema,
            primaryStrings,
            fallbackStrings,
            convertFallback: Convert,
            convertOutput: Convert,
            scriptRowFilter: ScriptRowFilter.Selection,
            rowFilterMode: RowFilterMode.ChoiceColumns);

        Assert.Null(selectionPatched.Error);
        Assert.True(selectionPatched.Changed);
        // Dialogue rows stayed English
        Assert.Equal("You are early for the drawing.", NativeTestData.ReadString(selectionPatched.Data, 101, ChoiceFixedSize, 0));
        // Selection rows patched slot 0 AND choice slots
        Assert.Equal("要購買嗎？", NativeTestData.ReadString(selectionPatched.Data, 103, ChoiceFixedSize, 0));
        Assert.Equal("購買", NativeTestData.ReadString(selectionPatched.Data, 103, ChoiceFixedSize, 4));
        Assert.Equal("取消", NativeTestData.ReadString(selectionPatched.Data, 103, ChoiceFixedSize, 8));
        Assert.Equal("選一個", NativeTestData.ReadString(selectionPatched.Data, 104, ChoiceFixedSize, 0));
        Assert.Equal("簡體選項", NativeTestData.ReadString(selectionPatched.Data, 104, ChoiceFixedSize, 4));
        Assert.Equal("退出", NativeTestData.ReadString(selectionPatched.Data, 104, ChoiceFixedSize, 40));

        // Fail closed on <2 string columns
        var oneColSchema = ExhSchema.Parse(NativeTestData.BuildExh(4, [0], [(0, 1)], 1));
        var oneColLive = NativeTestData.BuildExd([(0u, NativeTestData.BuildPayload(4, [0], "Hello"), 0)]);
        var oneColRaw = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]> { [0] = ["你好"] });
        var failClosed = ExdPageBuilder.PatchFromRawStrings(
            oneColLive,
            oneColSchema,
            oneColRaw,
            null,
            scriptRowFilter: ScriptRowFilter.Dialogue,
            rowFilterMode: RowFilterMode.ChoiceColumns);
        Assert.NotNull(failClosed.Error);
        Assert.Contains("Choice row filtering requires", failClosed.Error, StringComparison.Ordinal);
        Assert.Equal(oneColLive, failClosed.Data);
    }

    [Fact]
    public void BuildRawPage_ChoiceColumns_RespectsDialogueAndSelectionAndFailsWithoutLivePage()
    {
        var (schema, live, _) = BuildChoiceSheet();
        var page = new ExhPage(100, 5);

        var primary = NativeTestData.BuildExd(
        [
            (100u, BuildChoicePayload(0x100u), 0),
            (101u, BuildChoiceStringPayload(0x101u, "Untranslated"), 0),
            (102u, BuildChoiceStringPayload(0x102u, "简体对话"), 0),
            (103u, BuildChoiceStringPayload(0x103u, "要购买吗？", "购买", "取消"), 0),
            (104u, BuildChoicePayload(0x104u), 0),
        ]);
        var fallback = NativeTestData.BuildExd(
        [
            (100u, BuildChoicePayload(0x100u), 0),
            (101u, BuildChoiceStringPayload(0x101u, "你来早了。"), 0),
            (102u, BuildChoiceStringPayload(0x102u, "对话"), 0),
            (103u, BuildChoiceStringPayload(0x103u, "要买吗？", "买", "取消"), 0),
            (104u, BuildChoiceStringPayload(0x104u, "选一条", "选项一", "", "", "", "", "", "", "", "", "退出"), 0),
        ]);

        static string Convert(string s)
            => s.Replace("简", "簡").Replace("体", "體").Replace("对", "對").Replace("话", "話")
                .Replace("来", "來").Replace("购", "購").Replace("买", "買").Replace("吗", "嗎")
                .Replace("选", "選").Replace("条", "條").Replace("项", "項");

        var skipped = new List<string>();
        var dialogueOutcome = NativePageService.BuildRawPage(
            "exd/GoldSaucerTalk_100_en.exd",
            schema,
            page,
            primary,
            fallback,
            live,
            Convert,
            Convert,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.Dialogue,
            skipped,
            rowFilterMode: RowFilterMode.ChoiceColumns);

        Assert.False(dialogueOutcome.Failed);
        Assert.True(dialogueOutcome.Changed);
        Assert.Empty(skipped);
        Assert.Equal("你來早了。", NativeTestData.ReadString(dialogueOutcome.Data, 101, ChoiceFixedSize, 0));
        Assert.Equal("簡體對話", NativeTestData.ReadString(dialogueOutcome.Data, 102, ChoiceFixedSize, 0));
        Assert.Equal("Buy a Jumbo Cactpot ticket?", NativeTestData.ReadString(dialogueOutcome.Data, 103, ChoiceFixedSize, 0));
        Assert.Equal("Buy", NativeTestData.ReadString(dialogueOutcome.Data, 103, ChoiceFixedSize, 4));

        var selectionOutcome = NativePageService.BuildRawPage(
            "exd/GoldSaucerTalk_100_en.exd",
            schema,
            page,
            primary,
            fallback,
            live,
            Convert,
            Convert,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.Selection,
            skipped,
            rowFilterMode: RowFilterMode.ChoiceColumns);

        Assert.False(selectionOutcome.Failed);
        Assert.True(selectionOutcome.Changed);
        Assert.Equal("You are early for the drawing.", NativeTestData.ReadString(selectionOutcome.Data, 101, ChoiceFixedSize, 0));
        Assert.Equal("要購買嗎？", NativeTestData.ReadString(selectionOutcome.Data, 103, ChoiceFixedSize, 0));
        Assert.Equal("購買", NativeTestData.ReadString(selectionOutcome.Data, 103, ChoiceFixedSize, 4));
        Assert.Equal("選一條", NativeTestData.ReadString(selectionOutcome.Data, 104, ChoiceFixedSize, 0));

        // When no Dialogue rows change, Changed is false without writing live Selection diffs.
        var unchangedOutcome = NativePageService.BuildRawPage(
            "exd/GoldSaucerTalk_100_en.exd",
            schema,
            page,
            live,
            fallbackRawBytes: null,
            live,
            static s => s,
            convertOutput: null,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.Dialogue,
            skipped,
            rowFilterMode: RowFilterMode.ChoiceColumns);
        Assert.False(unchangedOutcome.Failed);
        Assert.False(unchangedOutcome.Changed);

        // Missing live gameBytes fails closed for ChoiceColumns.
        var missingSkipped = new List<string>();
        var missingOutcome = NativePageService.BuildRawPage(
            "exd/GoldSaucerTalk_100_en.exd",
            schema,
            page,
            primary,
            fallback,
            gameBytes: null,
            static s => s,
            convertOutput: null,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.Dialogue,
            missingSkipped,
            rowFilterMode: RowFilterMode.ChoiceColumns);
        Assert.True(missingOutcome.Failed);
        Assert.Single(missingSkipped);
        Assert.Contains("live page missing", missingSkipped[0]);
    }

    [Fact]
    public void GoldSaucerTalkAndMixedScripts_EffectiveRulesAndRowFiltersBehaveSafely()
    {
        static Configuration Only(params TranslationSurface[] surfaces)
        {
            var cfg = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var surface in Enum.GetValues<TranslationSurface>())
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
            foreach (var surface in surfaces)
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
            return cfg;
        }

        static NativeSheetRule GoldSaucerRule(Configuration cfg)
            => Assert.Single(
                NativeUiPolicy.EnabledRules(cfg),
                rule => string.Equals(rule.Sheet, "GoldSaucerTalk", StringComparison.Ordinal));

        var talkRule = GoldSaucerRule(Only(TranslationSurface.Talk));
        Assert.Equal(ScriptRowFilter.Dialogue, talkRule.RowFilter);
        Assert.Equal(RowFilterMode.ChoiceColumns, talkRule.FilterMode);

        var selectionRule = GoldSaucerRule(Only(TranslationSurface.Selection));
        Assert.Equal(ScriptRowFilter.Selection, selectionRule.RowFilter);
        Assert.Equal(RowFilterMode.ChoiceColumns, selectionRule.FilterMode);

        var bothRule = GoldSaucerRule(Only(TranslationSurface.Talk, TranslationSurface.Selection));
        Assert.Equal(ScriptRowFilter.All, bothRule.RowFilter);
        Assert.Equal(RowFilterMode.None, bothRule.FilterMode);

        var fullChinese = new Configuration { Enabled = true };
        ComponentPresets.Apply(fullChinese, ComponentPreset.FullChinese);
        var fullRule = GoldSaucerRule(fullChinese);
        Assert.Equal(ScriptRowFilter.All, fullRule.RowFilter);
        Assert.Equal(RowFilterMode.None, fullRule.FilterMode);

        var pageAll = new Configuration { Enabled = true, NativeUiEnabled = false, PageAllSheets = true };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            pageAll.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
        var pageAllRule = GoldSaucerRule(pageAll);
        Assert.Equal(ScriptRowFilter.All, pageAllRule.RowFilter);
        Assert.Equal(RowFilterMode.None, pageAllRule.FilterMode);

        // warp/
        Assert.Equal(ScriptRowFilter.Dialogue, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk), "warp/000/Warp_00001"));
        Assert.Equal(ScriptRowFilter.Selection, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Selection), "warp/000/Warp_00001"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Map), "warp/000/Warp_00001"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Menus), "warp/000/Warp_00001"));
        Assert.Equal(ScriptRowFilter.Dialogue, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk, TranslationSurface.Map), "warp/000/Warp_00001"));
        Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk, TranslationSurface.Selection), "warp/000/Warp_00001"));

        // raid/
        Assert.Equal(ScriptRowFilter.Dialogue, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk), "raid/000/Raid_00001"));
        Assert.Equal(ScriptRowFilter.Selection, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Selection), "raid/000/Raid_00001"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Duties), "raid/000/Raid_00001"));
        Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk, TranslationSurface.Selection), "raid/000/Raid_00001"));

        // transport/ChocoboTaxiStand and transport/Aetheryte share Talk + Selection row filtering.
        Assert.Equal(ScriptRowFilter.Dialogue, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk), "transport/ChocoboTaxiStand"));
        Assert.Equal(ScriptRowFilter.Selection, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Selection), "transport/ChocoboTaxiStand"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Map), "transport/ChocoboTaxiStand"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Menus), "transport/ChocoboTaxiStand"));
        Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk, TranslationSurface.Selection), "transport/ChocoboTaxiStand"));

        Assert.Equal(ScriptRowFilter.Dialogue, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk), "transport/Aetheryte"));
        Assert.Equal(ScriptRowFilter.Selection, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Selection), "transport/Aetheryte"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Map), "transport/Aetheryte"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Menus), "transport/Aetheryte"));
        Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk, TranslationSurface.Selection), "transport/Aetheryte"));

        // custom/ (Talk + Selection + Menus) and shop/ (Selection + Menus)
        Assert.Equal(ScriptRowFilter.Dialogue, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk), "custom/000/Cmn_00001"));
        Assert.Equal(ScriptRowFilter.Selection, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Selection), "custom/000/Cmn_00001"));
        Assert.Equal(ScriptRowFilter.Ui, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Menus), "custom/000/Cmn_00001"));
        Assert.Equal(
            ScriptRowFilter.Dialogue | ScriptRowFilter.Ui,
            NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk, TranslationSurface.Menus), "custom/000/Cmn_00001"));
        Assert.Equal(
            ScriptRowFilter.All,
            NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk, TranslationSurface.Selection, TranslationSurface.Menus), "custom/000/Cmn_00001"));

        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk), "shop/000/Shop_00001"));
        Assert.Equal(ScriptRowFilter.Selection, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Selection), "shop/000/Shop_00001"));
        Assert.Equal(ScriptRowFilter.Ui, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Menus), "shop/000/Shop_00001"));
        Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Selection, TranslationSurface.Menus), "shop/000/Shop_00001"));

        // content/, leve/, guild_order/ (Talk + Selection) and dungeon/ (Talk + Subtitles -> All)
        foreach (var root in new[] { "content", "leve", "guild_order" })
        {
            var sheet = $"{root}/000/Example_00001";
            Assert.Equal(ScriptRowFilter.Dialogue, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk), sheet));
            Assert.Equal(ScriptRowFilter.Selection, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Selection), sheet));
            Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Duties), sheet));
            Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk, TranslationSurface.Selection), sheet));
        }

        Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Talk), "dungeon/000/Dgn_00001"));
        Assert.Equal(ScriptRowFilter.All, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Subtitle), "dungeon/000/Dgn_00001"));
        Assert.Equal(ScriptRowFilter.None, NativeUiPolicy.ScriptRowFilterFor(Only(TranslationSurface.Duties), "dungeon/000/Dgn_00001"));
    }

    [Fact]
    public void EndToEnd_GoldSaucerTalkRouteSwap_ServesDialogueSelectionAndAllInIsolatedBuckets()
    {
        var (schema, live, raw) = BuildChoiceSheet();
        var pool = new NativePagePool(Path.Combine(_tempRoot, "goldsaucer-pool"));
        var resolver = new GameFileRedirectResolver();
        const string gamePath = "exd/GoldSaucerTalk_100_en.exd";

        static Configuration ConfigWith(params TranslationSurface[] surfaces)
        {
            var cfg = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var surface in Enum.GetValues<TranslationSurface>())
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
            foreach (var surface in surfaces)
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
            return cfg;
        }

        Dictionary<string, string> PrepareGoldSaucer(string key, Configuration cfg)
        {
            var rule = Assert.Single(
                NativeUiPolicy.EnabledRules(cfg),
                r => string.Equals(r.Sheet, "GoldSaucerTalk", StringComparison.Ordinal));
            var bucket = ScriptRowClassifier.BucketFor(rule.RowFilter);
            var skipped = new List<string>();

            Assert.True(rule.RowFilter == ScriptRowFilter.All || ExdPageBuilder.HasMatchingChoiceRow(live, schema, rule.RowFilter));

            var outcome = NativePageService.BuildRawPage(
                gamePath,
                schema,
                schema.Pages[0],
                raw,
                null,
                live,
                static s => s,
                null,
                null,
                rule.RowFilter,
                skipped,
                rule.FilterMode);

            Assert.False(outcome.Failed);
            Assert.True(outcome.Changed);
            Assert.Empty(skipped);
            Assert.True(pool.CacheFor(bucket).Write(gamePath, outcome.Data));

            var manifest = new ActivePageManifest
            {
                Key = key,
                FormatVersion = 18,
                Sheets = 1,
                Pages = 1,
                Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [gamePath] = NativePagePool.RelativePoolPath(bucket, gamePath),
                },
            };
            Assert.True(pool.SaveManifest(key, manifest));
            Assert.True(pool.TryLoadManifest(key, 18, out _, out var resolvedRoutes));
            resolver.Update(resolvedRoutes);
            return resolvedRoutes;
        }

        var talkRoutes = PrepareGoldSaucer("talk-only", ConfigWith(TranslationSurface.Talk));
        var talkPath = resolver.Resolve(gamePath);
        Assert.NotNull(talkPath);
        Assert.Contains($"{Path.DirectorySeparatorChar}f_1{Path.DirectorySeparatorChar}", talkPath, StringComparison.Ordinal);
        var talkBytes = File.ReadAllBytes(talkPath);
        Assert.Equal("你太早來了吧。", NativeTestData.ReadString(talkBytes, 101, ChoiceFixedSize, 0));
        Assert.Equal("Buy a Jumbo Cactpot ticket?", NativeTestData.ReadString(talkBytes, 103, ChoiceFixedSize, 0));
        Assert.Equal("Buy", NativeTestData.ReadString(talkBytes, 103, ChoiceFixedSize, 4));

        var selRoutes = PrepareGoldSaucer("sel-only", ConfigWith(TranslationSurface.Selection));
        var selPath = resolver.Resolve(gamePath);
        Assert.NotNull(selPath);
        Assert.Contains($"{Path.DirectorySeparatorChar}f_4{Path.DirectorySeparatorChar}", selPath, StringComparison.Ordinal);
        var selBytes = File.ReadAllBytes(selPath);
        Assert.Equal("You are early for the drawing.", NativeTestData.ReadString(selBytes, 101, ChoiceFixedSize, 0));
        Assert.Equal("要購買仙人仙彩嗎？", NativeTestData.ReadString(selBytes, 103, ChoiceFixedSize, 0));
        Assert.Equal("購買", NativeTestData.ReadString(selBytes, 103, ChoiceFixedSize, 4));

        var bothRoutes = PrepareGoldSaucer("both", ConfigWith(TranslationSurface.Talk, TranslationSurface.Selection));
        var bothPath = resolver.Resolve(gamePath);
        Assert.NotNull(bothPath);
        Assert.Contains($"{Path.DirectorySeparatorChar}z{Path.DirectorySeparatorChar}", bothPath, StringComparison.Ordinal);
        var bothBytes = File.ReadAllBytes(bothPath);
        Assert.Equal("你太早來了吧。", NativeTestData.ReadString(bothBytes, 101, ChoiceFixedSize, 0));
        Assert.Equal("要購買仙人仙彩嗎？", NativeTestData.ReadString(bothBytes, 103, ChoiceFixedSize, 0));
        Assert.Equal("購買", NativeTestData.ReadString(bothBytes, 103, ChoiceFixedSize, 4));

        Assert.Equal(["GoldSaucerTalk"], ExdCacheFlushPolicy.ComputeChangedSheets(talkRoutes, selRoutes));
        Assert.Equal(["GoldSaucerTalk"], ExdCacheFlushPolicy.ComputeChangedSheets(selRoutes, bothRoutes));
        Assert.NotEqual(talkPath, selPath);
        Assert.NotEqual(selPath, bothPath);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static readonly int[] ChoiceSheetOffsets = [0, 4, 8, 12, 16, 20, 24, 28, 32, 36, 40];
    private const int ChoiceFixedSize = 48;

    private static (ExhSchema Schema, byte[] Live, byte[] Raw) BuildChoiceSheet(
        byte[]? liveDialogueMacro = null,
        byte[]? rawDialogueMacro = null,
        byte[]? liveChoiceMacro = null,
        byte[]? rawChoiceMacro = null)
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(ChoiceFixedSize, ChoiceSheetOffsets, [(100, 5)], 1));

        var live = NativeTestData.BuildExd(
        [
            (100u, BuildChoicePayload(0x100u), 0),
            (101u, BuildChoiceStringPayload(0x101u, "You are early for the drawing."), 0),
            (102u, liveDialogueMacro is null
                ? BuildChoiceStringPayload(0x102u, "Please wait a moment.")
                : BuildChoicePayload(0x102u, liveDialogueMacro), 0),
            (103u, BuildChoiceStringPayload(0x103u, "Buy a Jumbo Cactpot ticket?", "Buy", "Cancel"), 0),
            (104u, BuildChoicePayload(
                0x104u,
                Encoding.UTF8.GetBytes("Pick a line."),
                liveChoiceMacro ?? Encoding.UTF8.GetBytes("Choice 1"),
                [], [], [], [], [], [], [], [],
                Encoding.UTF8.GetBytes("Exit")), 0),
        ]);

        var raw = NativeTestData.BuildExd(
        [
            (100u, BuildChoicePayload(0x100u), 0),
            (101u, BuildChoiceStringPayload(0x101u, "你太早來了吧。"), 0),
            (102u, rawDialogueMacro is null
                ? BuildChoiceStringPayload(0x102u, "請稍候。")
                : BuildChoicePayload(0x102u, rawDialogueMacro), 0),
            (103u, BuildChoiceStringPayload(0x103u, "要購買仙人仙彩嗎？", "購買", "取消"), 0),
            (104u, BuildChoicePayload(
                0x104u,
                Encoding.UTF8.GetBytes("選擇一條。"),
                rawChoiceMacro ?? Encoding.UTF8.GetBytes("選項一"),
                [], [], [], [], [], [], [], [],
                Encoding.UTF8.GetBytes("離開")), 0),
        ]);

        return (schema, live, raw);
    }

    private static byte[] BuildChoiceStringPayload(uint tag, string message, params string[] choices)
    {
        var cells = new byte[1 + choices.Length][];
        cells[0] = Encoding.UTF8.GetBytes(message);
        for (var i = 0; i < choices.Length; i++)
            cells[i + 1] = Encoding.UTF8.GetBytes(choices[i]);

        return BuildChoicePayload(tag, cells);
    }

    private static byte[] BuildChoicePayload(uint tag, params byte[][] cells)
    {
        var pool = new List<byte>();
        var fixedPart = new byte[ChoiceFixedSize];
        for (var i = 0; i < ChoiceSheetOffsets.Length; i++)
        {
            var cell = i < cells.Length ? cells[i] : [];
            BinaryPrimitives.WriteUInt32BigEndian(fixedPart.AsSpan(ChoiceSheetOffsets[i], 4), (uint)pool.Count);
            pool.AddRange(cell);
            pool.Add(0);
        }

        BinaryPrimitives.WriteUInt32BigEndian(fixedPart.AsSpan(44, 4), tag);
        var payload = new byte[ChoiceFixedSize + pool.Count];
        fixedPart.CopyTo(payload, 0);
        pool.CopyTo(payload, ChoiceFixedSize);
        return payload;
    }

    private static byte[] BuildRowWithFixedTag(string key, string text, uint tag)
    {
        var payload = NativeTestData.BuildPayload(12, TwoStringOffsets, key, text);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(8), tag);
        return payload;
    }

    private static byte[] BuildBinaryTwoColumnPayload(string key, byte[] textBytes)
    {
        var keyBytes = Encoding.UTF8.GetBytes(key);
        var payload = new byte[8 + keyBytes.Length + 1 + textBytes.Length + 1];
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0), 0);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4), (uint)(keyBytes.Length + 1));
        keyBytes.CopyTo(payload, 8);
        textBytes.CopyTo(payload, 8 + keyBytes.Length + 1);
        return payload;
    }

    private static byte[] ReadRawCellBytes(byte[] exdBytes, uint rowKey, int fixedSize, int offset)
    {
        var row = ExdFile.Parse(exdBytes).Rows.Single(r => r.Key == rowKey);
        var ptr = BinaryPrimitives.ReadUInt32BigEndian(row.Payload.AsSpan(offset, 4));
        var pool = row.Payload.AsSpan(fixedSize);
        var slice = pool[(int)ptr..];
        var end = slice.IndexOf((byte)0);
        return end < 0 ? slice.ToArray() : slice[..end].ToArray();
    }
}
