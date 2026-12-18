using System.Text;
using Sinophone.Data;

namespace Sinophone.Tests;

public class ScriptIndexTests
{
    private static readonly PluginLog Log =
        new(new FakePluginLog(), new Configuration(), LogCategory.Dialogue);

    [Fact]
    public void AddKey_StoresTheTextKeyRowAndSheetText()
    {
        var index = new ScriptIndex();
        index.AddKey("TEXT_TEST_00001_1", "你好。", "Hello.", "cut_scene/022/VoiceMan_02200", 42);

        Assert.True(index.TryGetText("TEXT_TEST_00001_1", out var text));
        Assert.Equal("你好。", text);
        Assert.True(index.TryGetPairedEnglish("TEXT_TEST_00001_1", out var english));
        Assert.Equal("Hello.", english);
        Assert.True(index.TryGetRowId("TEXT_TEST_00001_1", out var rowId));
        Assert.Equal(42u, rowId);
        Assert.True(index.TryGetRowText("cut_scene/022/VoiceMan_02200", 42, out var rowText));
        Assert.Equal("你好。", rowText);
    }

    [Fact]
    public void AddKey_WithoutASheet_KeepsOnlyTheKey()
    {
        var index = new ScriptIndex();
        index.AddKey("TEXT_TEST_00001_1", "你好。", "Hello.", string.Empty, 0);

        Assert.True(index.TryGetText("TEXT_TEST_00001_1", out _));
        Assert.False(index.TryGetRowId("TEXT_TEST_00001_1", out _));
        Assert.False(index.TryGetRowText(string.Empty, 0, out _));
    }

    [Fact]
    public void AddKey_KeepsTheFirstText_WhenTheOtherVariantRepeatsTheKey()
    {
        var index = new ScriptIndex();
        index.AddKey("TEXT_TEST_00001_1", "你好。", "Hello.", string.Empty, 0);
        index.AddKey("TEXT_TEST_00001_1", "哈囉。", "Hello.", string.Empty, 0);

        Assert.True(index.TryGetText("TEXT_TEST_00001_1", out var text));
        Assert.Equal("你好。", text);
    }

    [Fact]
    public void TryGetTemplate_MatchesABlankGapTemplate()
    {
        var index = new ScriptIndex();
        index.AddTemplate(ScriptTextTemplate.BuildBlankGapTemplate("Give me  the sword."), "給我劍。");

        Assert.True(index.TryGetTemplate("Give me the sword.", out var chinese));
        Assert.Equal("給我劍。", chinese);
        Assert.False(index.TryGetTemplate("Sell me the sword.", out _));
    }

    [Fact]
    public void TryGetTemplate_RejectsWeakUnanchoredConnectiveTemplateLikeAnd()
    {
        var index = new ScriptIndex();
        index.AddTemplate($"{ScriptTextTemplate.Wildcard} and {ScriptTextTemplate.Wildcard}.", "強化和");

        Assert.False(index.TryGetTemplate(
            "You have returned to your base of operations in the rift. Speak with Cid, and discuss the aftermath of your phantom encounter.",
            out _));
    }

    [Fact]
    public void AmbiguousLookup_PicksTheCandidateTheSpeakerNames()
    {
        var index = AmbiguousPair();

        Assert.True(index.TryLookupAmbiguous(
            "You bastard!", "Jullus", default, false, Log, null, out var chinese));
        Assert.Equal("你這個混蛋！", chinese);
    }

    [Fact]
    public void AmbiguousLookup_StaysEnglish_WhenNoHintPicksALine()
    {
        var index = new ScriptIndex();
        index.AddCandidate("You bastard!", "TEXT_TEST_00001_JULLUS", "你這個混蛋！");
        index.AddCandidate("You bastard!", "TEXT_TEST_00002_THANCRED", "你這個混帳！");

        Assert.False(index.TryLookupAmbiguous(
            "You bastard!", null, default, false, Log, null, out _));
    }

    [Fact]
    public void AmbiguousLookup_PicksTheChocoboServiceFromTheSpeakerTitle()
    {
        var index = ChocoboServicePair();

        Assert.True(index.TryLookupAmbiguous(
            ChocoboServiceLine, "Chocobokeep", default, false, Log, null, out var chinese));
        Assert.Equal("首先，選擇前往的陸行鳥欄必須可以連通「出發地」。", chinese);
    }

    [Fact]
    public void AmbiguousLookup_PicksTheFalconServiceFromTheSpeakerTitle()
    {
        var index = ChocoboServicePair();

        Assert.True(index.TryLookupAmbiguous(
            ChocoboServiceLine, "Falcon Porter", default, false, Log, null, out var chinese));
        Assert.Equal("首先，選擇前往的運輸站必須可以連通「出發地」。", chinese);
    }

    [Fact]
    public void AmbiguousLookup_StaysEnglish_WhenTheStandTitleNamesNoService()
    {
        var index = ChocoboServicePair();

        Assert.False(index.TryLookupAmbiguous(
            ChocoboServiceLine, "Someone Else", default, false, Log, null, out _));
    }

    private const string ChocoboServiceLine =
        "This is to ensure that, on the off chance that one of our birds becomes disoriented " +
        "and loses his way, you will be able to guide him back on course.";

    private static ScriptIndex ChocoboServicePair()
    {
        var index = new ScriptIndex();
        index.AddCandidate(
            ChocoboServiceLine,
            "TEXT_CHOCOBOTAXISTAND_00000_HELP5",
            "首先，選擇前往的陸行鳥欄必須可以連通「出發地」。");
        index.AddCandidate(
            ChocoboServiceLine,
            "TEXT_CHOCOBOTAXISTAND_00100_HELP5",
            "首先，選擇前往的運輸站必須可以連通「出發地」。");
        return index;
    }

    [Fact]
    public void AmbiguousLookup_PicksTheCutsceneThatIsPlaying()
    {
        var index = new ScriptIndex();
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06005_000910_JULLUS", "你這個混蛋！");
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06006_000910_JULLUS", "你這個混帳！");

        Assert.True(index.TryLookupAmbiguous(
            "You bastard!",
            null,
            new DialogueContext(CutsceneId: 6006),
            false,
            Log,
            null,
            out var chinese));
        Assert.Equal("你這個混帳！", chinese);
    }

    [Fact]
    public void AmbiguousLookup_AnswersWhenEveryLineIsFromThePlayingCutscene()
    {
        var index = new ScriptIndex();
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06005_000910_JULLUS", "你這個混蛋！");
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06005_000911_JULLUS", "你這個混帳！");

        Assert.True(index.TryLookupAmbiguous(
            "You bastard!", null, default, false, Log, null, out var chinese));
        Assert.Equal("你這個混蛋！", chinese);
    }

    [Fact]
    public void AmbiguousLookup_AnswersWhenTheLinesDifferOnlyInPunctuation()
    {
        var index = new ScriptIndex();
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06005_000910_JULLUS", "你這個混蛋！");
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06006_000910_THANCRED", "你這個混蛋。");

        Assert.True(index.TryLookupAmbiguous(
            "You bastard!", null, default, false, Log, null, out var chinese));
        Assert.Equal("你這個混蛋！", chinese);
    }

    [Fact]
    public void AmbiguousLookup_AnswersAsoundOnlyLine()
    {
        var index = new ScriptIndex();
        index.AddCandidate("<squeal> <squeal>", "TEXT_TEST_00001_A", "尖叫！");
        index.AddCandidate("<squeal> <squeal>", "TEXT_TEST_00002_B", "尖叫。");

        Assert.True(index.TryLookupAmbiguous(
            "<squeal> <squeal>", null, default, false, Log, null, out var chinese));
        Assert.Equal("尖叫！", chinese);
    }

    [Theory]
    [InlineData(false, "解鎖")]
    [InlineData(true, "普通")]
    public void AmbiguousLookup_PicksTheChocoboGreetingForTheStandState(bool unlocked, string expected)
    {
        var index = new ScriptIndex();
        index.AddCandidate(
            "Welcome to the chocobo stand.",
            "TEXT_CHOCOBOTAXISTAND_00000_CHOCOBOTAXI_UNLOCK_01",
            "解鎖");
        index.AddCandidate(
            "Welcome to the chocobo stand.",
            "TEXT_CHOCOBOTAXISTAND_00001_CHOCOBOTAXI_01",
            "普通");

        Assert.True(index.TryLookupAmbiguous(
            "Welcome to the chocobo stand.",
            null,
            new DialogueContext(ChocoboTaxiStandUnlocked: unlocked),
            false,
            Log,
            null,
            out var chinese));
        Assert.Equal(expected, chinese);
    }

    [Fact]
    public void HasChocoboTaxiStandVariant_IsTrueOnlyForAStandGreeting()
    {
        var index = new ScriptIndex();
        index.AddCandidate(
            "Welcome to the chocobo stand.",
            "TEXT_CHOCOBOTAXISTAND_00000_CHOCOBOTAXI_UNLOCK_01",
            "解鎖");
        index.AddCandidate(
            "Welcome to the chocobo stand.",
            "TEXT_CHOCOBOTAXISTAND_00001_CHOCOBOTAXI_01",
            "普通");
        index.AddCandidate("We must hurry.", "TEXT_A_00001_ALDIS_000_010", "走。");
        index.AddCandidate("We must hurry.", "TEXT_B_00001_ALDIS_000_010", "快走。");

        Assert.True(index.HasChocoboTaxiStandVariant("Welcome to the chocobo stand."));
        Assert.False(index.HasChocoboTaxiStandVariant("We must hurry."));
        Assert.False(index.HasChocoboTaxiStandVariant("Not in the data."));
    }

    [Fact]
    public void AmbiguousLookup_PicksTheEventScriptFamilyTheDialogNames()
    {
        var index = new ScriptIndex();
        index.AddCandidate("We must hurry.", "TEXT_AKTKMG113_04462_ALDIS_000_010", "我們得走了。");
        index.AddCandidate("We must hurry.", "TEXT_OTHER_00001_ALDIS_000_010", "動作快。");

        Assert.True(index.TryLookupAmbiguous(
            "We must hurry.",
            null,
            new DialogueContext(ScriptKeyHints: ["AKTKMG113_04462"]),
            false,
            Log,
            null,
            out var chinese));
        Assert.Equal("我們得走了。", chinese);
    }

    [Fact]
    public void AddCandidate_IgnoresTheSameDumpKeyTwice()
    {
        var index = new ScriptIndex();
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06005_000910_JULLUS", "你這個混蛋！");
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06005_000910_JULLUS", "別的翻譯");
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06006_000910_THANCRED", "你這個混帳！");

        Assert.True(index.TryLookupAmbiguous(
            "You bastard!", "Jullus", default, false, Log, null, out var chinese));
        Assert.Equal("你這個混蛋！", chinese);
    }

    [Fact]
    public void PromoteToAmbiguous_KeepsTheFirstLineBesideTheNewOne()
    {
        var index = new ScriptIndex();
        var first = ScriptIndex.CreateCandidate("甲", "TEXT_VOICEMAN_06005_000910_JULLUS");
        index.PromoteToAmbiguous("You bastard!", first, "TEXT_VOICEMAN_06006_000910_THANCRED", "乙");

        Assert.True(index.HasAmbiguous("You bastard!"));
        Assert.Equal(1, index.AmbiguousKeyCount);
        Assert.True(index.TryLookupAmbiguous(
            "You bastard!", "Thancred", default, false, Log, null, out var chinese));
        Assert.Equal("乙", chinese);
    }

    [Fact]
    public void NoteScene_KeepsASceneEveryKeyAgreesOn()
    {
        var scenes = new Dictionary<string, uint>(StringComparer.Ordinal);
        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        ScriptIndex.NoteScene(scenes, conflicts, "Line", "TEXT_VOICEMAN_06005_000910_JULLUS");
        ScriptIndex.NoteScene(scenes, conflicts, "Line", "TEXT_VOICEMAN_06005_000911_THANCRED");

        var index = new ScriptIndex();
        index.MergeScenes(scenes, conflicts);

        Assert.True(index.TryGetCutsceneId("Line", out var scene));
        Assert.Equal(6005u, scene);
    }

    [Fact]
    public void NoteScene_DropsALineTwoCutscenesHold()
    {
        var scenes = new Dictionary<string, uint>(StringComparer.Ordinal);
        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        ScriptIndex.NoteScene(scenes, conflicts, "Line", "TEXT_VOICEMAN_06005_000910_JULLUS");
        ScriptIndex.NoteScene(scenes, conflicts, "Line", "TEXT_VOICEMAN_06006_000910_JULLUS");

        Assert.Contains("Line", conflicts);

        var index = new ScriptIndex();
        index.MergeScenes(scenes, conflicts);
        Assert.False(index.TryGetCutsceneId("Line", out _));
    }

    [Fact]
    public void MergeScenes_DropsALineAKeyOutsideACutsceneAlsoHolds()
    {
        var scenes = new Dictionary<string, uint>(StringComparer.Ordinal)
        {
            ["Line"] = 0,
        };

        var index = new ScriptIndex();
        index.MergeScenes(scenes, new HashSet<string>(StringComparer.Ordinal));

        Assert.False(index.TryGetCutsceneId("Line", out _));
    }

    [Fact]
    public void MergeScenes_DropsASceneTheOtherArtifactDisagreesWith()
    {
        var index = new ScriptIndex();
        index.MergeScenes(
            new Dictionary<string, uint>(StringComparer.Ordinal) { ["Line"] = 6005 },
            new HashSet<string>(StringComparer.Ordinal));

        index.MergeScenes(
            new Dictionary<string, uint>(StringComparer.Ordinal) { ["Line"] = 6006 },
            new HashSet<string>(StringComparer.Ordinal));

        Assert.False(index.TryGetCutsceneId("Line", out _));
    }

    [Theory]
    [InlineData("TEXT_VOICEMAN_06005_003840_THANCRED", 6005u)]
    [InlineData("text_voiceman_06005_003840_thancred", 6005u)]
    [InlineData("TEXT_VOICEMAN_6005_X", 6005u)]
    [InlineData("TEXT_JOBPLD650_02573_ALDIS_000_052", 0u)]
    [InlineData("TEXT_VOICEMAN_", 0u)]
    [InlineData("TEXT_VOICEMAN_NOT_A_NUMBER_X", 0u)]
    [InlineData("TEXT_VOICEMAN_06005", 0u)]
    [InlineData(null, 0u)]
    public void CutsceneIdOf_ReadsTheNumberFromAVoiceManKey(string? key, uint expected)
        => Assert.Equal(expected, ScriptIndex.CutsceneIdOf(key));

    [Theory]
    [InlineData("TEXT_REGUNI5BASEOMICRON_00760_A1_000_001", "REGUNI5BASEOMICRON_00760")]
    [InlineData("REGUNI5BASEOMICRON_00760", "REGUNI5BASEOMICRON_00760")]
    [InlineData("cut_scene/022/VoiceMan_02200", "VoiceMan_02200")]
    [InlineData("TEXT_X.2", "X")]
    [InlineData("TEXT_AKTKMG113_04462_ALDIS_000_010", "AKTKMG113_04462")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void ScriptFamilyOf_DropsTheLineSuffix(string? key, string expected)
        => Assert.Equal(expected, ScriptIndex.ScriptFamilyOf(key));

    [Fact]
    public void CacheRoundTrip_RestoresEveryCollection()
    {
        var index = new ScriptIndex();
        index.AddKey("TEXT_VOICEMAN_06005_000910_JULLUS", "你這個混蛋！", "You bastard!",
            "cut_scene/060/VoiceMan_06005", 910);
        index.AddTemplate(ScriptTextTemplate.BuildBlankGapTemplate("Give me  the sword."), "給我劍。");
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06005_000910_JULLUS", "你這個混蛋！");
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06006_000910_JULLUS", "你這個混帳！");
        index.MergeScenes(
            new Dictionary<string, uint>(StringComparer.Ordinal) { ["You bastard!"] = 6005 },
            new HashSet<string>(StringComparer.Ordinal));

        var copy = RoundTrip(index);

        Assert.Equal(1, copy.AmbiguousKeyCount);
        Assert.True(copy.TryGetAmbiguous("You bastard!", out var candidates));
        Assert.Equal(2, candidates.Count);
        Assert.True(copy.TryGetText("TEXT_VOICEMAN_06005_000910_JULLUS", out var text));
        Assert.Equal("你這個混蛋！", text);
        Assert.True(copy.TryGetRowId("TEXT_VOICEMAN_06005_000910_JULLUS", out var rowId));
        Assert.Equal(910u, rowId);
        Assert.True(copy.TryGetRowText("cut_scene/060/VoiceMan_06005", 910, out var rowText));
        Assert.Equal("你這個混蛋！", rowText);
        Assert.True(copy.TryGetCutsceneId("You bastard!", out var scene));
        Assert.Equal(6005u, scene);
        Assert.True(copy.TryGetTemplate("Give me the sword.", out var template));
        Assert.Equal("給我劍。", template);

        Assert.True(copy.TryLookupAmbiguous(
            "You bastard!",
            "Jullus",
            new DialogueContext(CutsceneId: 6005),
            false,
            Log,
            null,
            out var chinese));
        Assert.Equal("你這個混蛋！", chinese);
    }

    private static ScriptIndex AmbiguousPair()
    {
        var index = new ScriptIndex();
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06005_000910_JULLUS", "你這個混蛋！");
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06005_000911_THANCRED", "你這個混帳！");
        return index;
    }

    private static ScriptIndex RoundTrip(ScriptIndex index)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            index.WriteTo(writer);

        stream.Position = 0;

        var copy = new ScriptIndex();
        using (var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
            copy.ReadFrom(reader);

        return copy;
    }

    [Fact]
    public void AmbiguousLookup_PrefersTheLiveCutscene_OverAWeakerScriptHint()
    {
        var index = new ScriptIndex();
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06005_000910_JULLUS", "scene 6005");
        index.AddCandidate("You bastard!", "TEXT_VOICEMAN_06006_000910_JULLUS", "scene 6006");

        var context = new DialogueContext(
            CutsceneId: 6006,
            ScriptKeyHints: ["TEXT_VOICEMAN_06005_000910_JULLUS"]);

        Assert.True(index.TryLookupAmbiguous(
            "You bastard!", null, in context, false, Log, null, out var chinese));
        Assert.Equal("scene 6006", chinese);
    }

    [Fact]
    public void AmbiguousLookup_DoesNotTreatDifferentConditionalBranchesAsOneText()
    {
        var index = new ScriptIndex();
        index.AddCandidate(
            "You bastard!",
            "TEXT_VOICEMAN_06005_000910_JULLUS",
            "<If(PlayerParameter(4))>甲<Else/>乙</If>");
        index.AddCandidate(
            "You bastard!",
            "TEXT_VOICEMAN_06006_000910_THANCRED",
            "<If(PlayerParameter(4))>甲<Else/>丙</If>");

        Assert.False(index.TryLookupAmbiguous(
            "You bastard!", null, default, false, Log, null, out _));
    }

    [Fact]
    public void AmbiguousLookup_DoesNotPickBranch_WhenCutsceneKeysHaveNoRealSpeakerToken()
    {
        // SYSTEM, VOICE, NONE, short (<4 char), and digit-bearing tokens are not speaker names.
        // Two NONE_VOICE or SYSTEM lines in one cutscene must NOT collapse to the first branch.
        var noneVoice = new ScriptIndex();
        noneVoice.AddCandidate("Wait.", "TEXT_VOICEMAN_06005_000010_NONE_VOICE", "等一下。");
        noneVoice.AddCandidate("Wait.", "TEXT_VOICEMAN_06005_000020_NONE_VOICE", "等等！");
        Assert.False(noneVoice.TryLookupAmbiguous(
            "Wait.", null, new DialogueContext(CutsceneId: 6005), false, Log, null, out _));

        var systemLines = new ScriptIndex();
        systemLines.AddCandidate("Wait.", "TEXT_VOICEMAN_06005_000010_SYSTEM", "系統一");
        systemLines.AddCandidate("Wait.", "TEXT_VOICEMAN_06005_000020_SYSTEM", "系統二");
        Assert.False(systemLines.TryLookupAmbiguous(
            "Wait.", null, new DialogueContext(CutsceneId: 6005), false, Log, null, out _));

        var shortOrDigitTokens = new ScriptIndex();
        shortOrDigitTokens.AddCandidate("Wait.", "TEXT_VOICEMAN_06005_000010_CID", "甲");
        shortOrDigitTokens.AddCandidate("Wait.", "TEXT_VOICEMAN_06005_000020_NPC1", "乙");
        Assert.False(shortOrDigitTokens.TryLookupAmbiguous(
            "Wait.", null, new DialogueContext(CutsceneId: 6005), false, Log, null, out _));

        // Two distinct real speakers in the same cutscene also stay unanswered without speakerName.
        var twoSpeakers = new ScriptIndex();
        twoSpeakers.AddCandidate("Wait.", "TEXT_VOICEMAN_06005_000010_JULLUS", "甲");
        twoSpeakers.AddCandidate("Wait.", "TEXT_VOICEMAN_06005_000020_THANCRED", "乙");
        Assert.False(twoSpeakers.TryLookupAmbiguous(
            "Wait.", null, new DialogueContext(CutsceneId: 6005), false, Log, null, out _));
    }

    [Fact]
    public void AddCandidate_MergesKeysAndSpeakerTokens_WhenTwoKeysShareSameChineseDisplay()
    {
        var index = new ScriptIndex();
        index.AddCandidate("Forward!", "TEXT_VOICEMAN_06005_000010_JULLUS", "前進！");
        index.AddCandidate("Forward!", "TEXT_VOICEMAN_06006_000020_ESTINIEN", "前進！");
        index.AddCandidate("Forward!", "TEXT_VOICEMAN_06007_000030_THANCRED", "衝啊！");

        Assert.True(index.TryGetAmbiguous("Forward!", out var candidates));
        Assert.Equal(2, candidates.Count);
        Assert.Equal(2, candidates[0].Keys.Length);
        Assert.Contains("JULLUS", candidates[0].SpeakerTokens);
        Assert.Contains("ESTINIEN", candidates[0].SpeakerTokens);

        // Speaker from the merged second key still resolves the merged candidate.
        Assert.True(index.TryLookupAmbiguous(
            "Forward!", "Estinien", default, false, Log, null, out var chinese));
        Assert.Equal("前進！", chinese);
    }

    [Fact]
    public void AmbiguousLookup_DoesNotTreatObjectParameterLinesAsSameText()
    {
        var index = new ScriptIndex();
        index.AddCandidate(
            "Hello.",
            "TEXT_TEST_00001_JULLUS",
            "你好，ObjectParameter(1)。");
        index.AddCandidate(
            "Hello.",
            "TEXT_TEST_00002_THANCRED",
            "你好，ObjectParameter(55)！");

        Assert.False(index.TryLookupAmbiguous(
            "Hello.", null, default, false, Log, null, out _));
    }

    [Fact]
    public void AmbiguousLookup_MatchesScriptHintByFamilyPrefix()
    {
        var index = new ScriptIndex();
        index.AddCandidate("Proceed?", "TEXT_AKTKMG113_04462_ALDIS_000_010", "前進嗎？");
        index.AddCandidate("Proceed?", "TEXT_OTHER_00001_ALDIS_000_010", "繼續嗎？");

        // Hint family "AKTKMG113" matches candidate family "AKTKMG113_04462" via prefix match.
        Assert.True(index.TryLookupAmbiguous(
            "Proceed?",
            null,
            new DialogueContext(ScriptKeyHints: ["AKTKMG113"]),
            false,
            Log,
            null,
            out var chinese));
        Assert.Equal("前進嗎？", chinese);
    }

    [Fact]
    public void CacheRoundTrip_PreservesSceneConflicts()
    {
        var index = new ScriptIndex();
        index.MergeScenes(
            new Dictionary<string, uint>(StringComparer.Ordinal) { ["Shared."] = 6005 },
            new HashSet<string>(StringComparer.Ordinal));
        index.MergeScenes(
            new Dictionary<string, uint>(StringComparer.Ordinal) { ["Shared."] = 6006 },
            new HashSet<string>(StringComparer.Ordinal));

        var copy = RoundTrip(index);

        // Merging a single scene after loading from cache must still respect the saved conflict.
        copy.MergeScenes(
            new Dictionary<string, uint>(StringComparer.Ordinal) { ["Shared."] = 6007 },
            new HashSet<string>(StringComparer.Ordinal));

        Assert.False(copy.TryGetCutsceneId("Shared.", out _));
    }

    [Fact]
    public void AddTemplate_DeduplicatesByTemplateString_PrimaryWins()
    {
        var index = new ScriptIndex();
        var template = $"Welcome back, {ScriptTextTemplate.Wildcard}, to Gridania.";

        index.AddTemplate(template, "歡迎回到格里達尼亞。");
        index.AddTemplate(template, "欢迎回到格里达尼亚。");

        Assert.Equal(1, index.TemplateCount);
        Assert.True(index.TryGetTemplate("Welcome back, Warrior of Light, to Gridania.", out var chinese));
        Assert.Equal("歡迎回到格里達尼亞。", chinese);
    }

    [Fact]
    public void AddTemplate_IgnoresEmptyAndNonIdentifyingTemplates()
    {
        var index = new ScriptIndex();
        index.AddTemplate(string.Empty, "空");
        index.AddTemplate($"{ScriptTextTemplate.Wildcard} and {ScriptTextTemplate.Wildcard}.", "弱連接詞");
        index.AddTemplate(ScriptTextTemplate.Wildcard.ToString(), "單一萬用字元");

        Assert.Equal(0, index.TemplateCount);
        Assert.False(index.TryGetTemplate(string.Empty, out _));
    }

    [Fact]
    public void TryGetTemplate_MatchesPrefixBucketedAndWildcardLeadingTemplates()
    {
        var index = new ScriptIndex();
        index.AddTemplate($"Speak with {ScriptTextTemplate.Wildcard} in Limsa Lominsa.", "與利姆薩·羅敏薩的某人交談。");
        index.AddTemplate($"{ScriptTextTemplate.Wildcard} has joined the Scions of the Seventh Dawn.", "加入了拂曉血盟。");
        index.AddTemplate("May you ever walk in the light of the Crystal.", "願你永遠行走在水晶的光輝之下。");

        Assert.Equal(3, index.TemplateCount);

        Assert.True(index.TryGetTemplate("Speak with Merlwyb in Limsa Lominsa.", out var prefixed));
        Assert.Equal("與利姆薩·羅敏薩的某人交談。", prefixed);

        Assert.True(index.TryGetTemplate("Alphinaud has joined the Scions of the Seventh Dawn.", out var wildcardLeading));
        Assert.Equal("加入了拂曉血盟。", wildcardLeading);

        Assert.True(index.TryGetTemplate("May you ever walk in the light of the Crystal.", out var literal));
        Assert.Equal("願你永遠行走在水晶的光輝之下。", literal);

        Assert.False(index.TryGetTemplate("Unrelated quest objective line.", out _));
        Assert.False(index.TryGetTemplate(string.Empty, out _));
    }

    [Fact]
    public void CacheRoundTrip_RebuildsCompiledBucketsAndDeduplicatesLegacyDuplicates()
    {
        var index = new ScriptIndex();
        index.AddTemplate($"Deliver {ScriptTextTemplate.Wildcard} to the guildmaster.", "交給行會會長。");
        index.AddTemplate($"{ScriptTextTemplate.Wildcard} awaits you at the Rising Stones.", "在石之家等你。");

        var copy = RoundTrip(index);

        Assert.Equal(2, copy.TemplateCount);
        Assert.True(copy.TryGetTemplate("Deliver the parcel to the guildmaster.", out var prefixed));
        Assert.Equal("交給行會會長。", prefixed);
        Assert.True(copy.TryGetTemplate("Tataru awaits you at the Rising Stones.", out var wildcard));
        Assert.Equal("在石之家等你。", wildcard);
        Assert.False(copy.TryGetTemplate("Something completely different.", out _));

        // Simulate a legacy cache stream that contains duplicate primary + fallback template rows
        // and a weak template. ReadFrom must remain wire-compatible and deduplicate on load.
        using var legacyStream = new MemoryStream();
        using (var writer = new BinaryWriter(legacyStream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0); // _byKey
            writer.Write(0); // _englishByKey
            writer.Write(0); // _rowByKey
            writer.Write(0); // _sheetByKey
            writer.Write(0); // _textByRow
            writer.Write(0); // _sceneByEnglish
            writer.Write(0); // _sceneConflicts

            writer.Write(3); // _templates (2 duplicates + 1 weak)
            writer.Write($"Deliver {ScriptTextTemplate.Wildcard} to the guildmaster.");
            writer.Write("繁體主翻譯");
            writer.Write($"Deliver {ScriptTextTemplate.Wildcard} to the guildmaster.");
            writer.Write("简体后备翻译");
            writer.Write($"{ScriptTextTemplate.Wildcard} and {ScriptTextTemplate.Wildcard}.");
            writer.Write("弱模板");

            writer.Write(0); // _ambiguous
        }

        legacyStream.Position = 0;
        var fromLegacy = new ScriptIndex();
        using (var reader = new BinaryReader(legacyStream, Encoding.UTF8, leaveOpen: true))
            fromLegacy.ReadFrom(reader);

        Assert.Equal(1, fromLegacy.TemplateCount);
        Assert.True(fromLegacy.TryGetTemplate("Deliver the blade to the guildmaster.", out var legacyHit));
        Assert.Equal("繁體主翻譯", legacyHit);
    }

    [Fact]
    public void TryGetTemplate_HandlesSingleCharKeysAndMultiWildcardMatchAndMiss()
    {
        var w = ScriptTextTemplate.Wildcard;
        var index = new ScriptIndex();
        index.AddTemplate("?", "？");
        index.AddTemplate($"{w} brought {w} to the Waking Sands.", "帶到了沙之家。");
        index.AddTemplate($"Speak with {w} about {w} before leaving.", "離開前先談談。");

        // Single-char literal template hit and single-char miss across prefix + wildcard buckets.
        Assert.True(index.TryGetTemplate("?", out var question));
        Assert.Equal("？", question);
        Assert.False(index.TryGetTemplate("!", out _));
        Assert.False(index.TryGetTemplate("S", out _));

        // Multi-wildcard wildcard-leading and prefix-bucketed hits.
        Assert.True(index.TryGetTemplate("Alphinaud brought the crystal to the Waking Sands.", out var multiWildcard));
        Assert.Equal("帶到了沙之家。", multiWildcard);
        Assert.True(index.TryGetTemplate("Speak with Minfilia about the primals before leaving.", out var multiPrefixed));
        Assert.Equal("離開前先談談。", multiPrefixed);

        // Multi-wildcard misses sharing both prefix and suffix (exercises non-allocating middle-part check).
        Assert.False(index.TryGetTemplate("Alphinaud walked over to the Waking Sands.", out _));
        Assert.False(index.TryGetTemplate("Speak with Minfilia regarding the primals before leaving.", out _));
    }
}
