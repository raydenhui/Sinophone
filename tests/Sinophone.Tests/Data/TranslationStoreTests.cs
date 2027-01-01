using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Dalamud.Plugin.Services;
using Sinophone.Data;
using Sinophone.Diagnostics;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public class TranslationStoreTests
{
    private const string SheetName = "DefaultTalk";
    private const string NameSheetName = "ENpcResident";
    private const string FieldName = "Text[0]";
    private const string NameFieldName = "Singular";

    // GZip / JSON Artifact Parsing & Loading

    [Fact]
    public void Load_FallsBackToEmbedded_WhenPrimaryArtifactIsBroken()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var embedded = ArtifactJson("TC", (SheetName, FieldName, 1, "你好。"));

        var store = TranslationStore.Load(
            [descriptor],
            ChineseVariant.Traditional,
            false,
            _ => new MemoryStream(new byte[] { 1, 2, 3, 4 }),
            new FakePluginLog(),
            _ => ArtifactTestBuilder.ToGzipStream(embedded));

        Assert.NotNull(store);
        Assert.True(store.TryGetDialogue("Hello there.", out var chinese));
        Assert.Equal("你好。", chinese);
    }

    [Fact]
    public void Load_UsesPrimary_WhenItIsValid()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var downloaded = ArtifactJson("TC", (SheetName, FieldName, 1, "下載"));
        var embedded = ArtifactJson("TC", (SheetName, FieldName, 1, "內建"));

        var store = TranslationStore.Load(
            [descriptor],
            ChineseVariant.Traditional,
            false,
            _ => ArtifactTestBuilder.ToGzipStream(downloaded),
            new FakePluginLog(),
            _ => ArtifactTestBuilder.ToGzipStream(embedded));

        Assert.NotNull(store);
        Assert.True(store.TryGetDialogue("Hello there.", out var chinese));
        Assert.Equal("下載", chinese);
    }

    [Fact]
    public void Load_ReturnsNull_AndLogsError_WhenNoArtifactsExist()
    {
        var log = new FakePluginLog();
        var store = TranslationStore.Load(
            [TalkSheet()],
            ChineseVariant.Traditional,
            true,
            GzipArtifacts(null, null),
            log);

        Assert.Null(store);
        Assert.True(log.Contains(Serilog.Events.LogEventLevel.Error, "No translation artifacts"));
    }

    [Fact]
    public void Load_LogsError_AndReturnsNull_ForCorruptArtifact()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var log = new FakePluginLog();
        Func<ChineseVariant, Stream?> artifacts = _ => ArtifactTestBuilder.ToGzipStream("not valid json {{{");

        var store = TranslationStore.Load([descriptor], ChineseVariant.Traditional, true, artifacts, log);

        Assert.Null(store);
        Assert.True(log.Contains(Serilog.Events.LogEventLevel.Error, "Failed to load"));
    }

    [Fact]
    public void Load_WorksWithoutPrimary_LogsWarning_AndReportsActualVariant_WhenOnlyFallbackExists()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var log = new FakePluginLog();
        var artifacts = GzipArtifacts(
            ArtifactJson("CN", (SheetName, FieldName, 1, "简体")),
            null);

        var store = TranslationStore.Load(
            [descriptor],
            ChineseVariant.Traditional,
            true,
            artifacts,
            log);

        Assert.NotNull(store);
        Assert.Equal(ChineseVariant.Simplified, store.PrimaryVariant);
        Assert.False(store.UsedFallback);
        Assert.True(store.TryGetDialogue("Hello there.", out var chinese));
        Assert.Equal("简体", chinese);
        Assert.True(log.Contains(Serilog.Events.LogEventLevel.Warning, "Primary artifact"));
    }

    [Fact]
    public void ParseThenBuild_MatchesLoad_WhenBuiltFromTheSameArtifacts()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var artifacts = GzipArtifacts(
            ArtifactJson("CN", (SheetName, FieldName, 1, "你好。")),
            ArtifactJson("TC", (SheetName, FieldName, 1, "妳好。")));
        var configuration = new Configuration { Variant = ChineseVariant.Traditional };

        var parsed = TranslationStore.Parse(configuration, new FakePluginLog(), artifacts);

        Assert.NotNull(parsed);
        var store = TranslationStore.Build(parsed!, [descriptor], ChineseVariant.Traditional, new FakePluginLog());

        Assert.NotNull(store);
        Assert.True(store.TryGetDialogue("Hello there.", out var chinese));
        Assert.Equal("妳好。", chinese);
    }

    [Fact]
    public void Build_FromTimeSlicedExtraction_MatchesTheSyncBuild()
    {
        var descriptor = TalkSheet((1, "Hello there."), (2, "Another line."));
        var parsed = new ParsedArtifacts(
            ChineseVariant.Traditional,
            BuildArtifact("TC", (SheetName, FieldName, 1, "你好。"), (SheetName, FieldName, 2, "另一行。")),
            null);

        var extraction = new SheetExtraction(parsed, [descriptor]);
        Assert.False(extraction.IsComplete);

        while (!extraction.IsComplete)
            extraction.Extract(TimeSpan.Zero);

        Assert.Equal(2, extraction.RowCount);

        var store = TranslationStore.Build(
            parsed,
            [descriptor],
            extraction,
            ChineseVariant.Traditional,
            new FakePluginLog());

        Assert.NotNull(store);
        Assert.True(store.TryGetDialogue("Hello there.", out var first));
        Assert.Equal("你好。", first);
        Assert.True(store.TryGetDialogue("Another line.", out var second));
        Assert.Equal("另一行。", second);
    }

    [Fact]
    public void Parse_ReturnsNull_WhenNoArtifactsExist()
    {
        var configuration = new Configuration { Variant = ChineseVariant.Traditional };

        Assert.Null(TranslationStore.Parse(configuration, new FakePluginLog(), GzipArtifacts(null, null)));
    }

    [Fact]
    public void Parse_DoesNotReadTheOtherVariant_WhenFallbackIsOff()
    {
        var configuration = new Configuration
        {
            Variant = ChineseVariant.Traditional,
            UseFallbackVariant = false,
        };

        var opened = new List<ChineseVariant>();
        var artifacts = (ChineseVariant variant) =>
        {
            opened.Add(variant);
            return variant == ChineseVariant.Traditional
                ? ArtifactTestBuilder.ToGzipStream(ArtifactJson("TC", (SheetName, FieldName, 1, "妳好。")))
                : ArtifactTestBuilder.ToGzipStream("not json");
        };

        var parsed = TranslationStore.Parse(configuration, new FakePluginLog(), artifacts);

        Assert.NotNull(parsed);
        Assert.Equal([ChineseVariant.Traditional], opened);
    }

    // Indexing, Fallback, Resolvers & Logging

    [Fact]
    public void Lookup_Logs_WhenTheDialogueGroupIsOn()
    {
        var (store, log) = BuildWithLog(new Configuration());

        Assert.True(store.TryGetDialogue("Hello there.", Context(), out _));
        Assert.Contains(log.Entries, e => e.Message.Contains("Dialogue matched", StringComparison.Ordinal));
    }

    [Fact]
    public void Lookup_DoesNotLog_WhenTheDialogueGroupIsOff()
    {
        var (store, log) = BuildWithLog(new Configuration { LogDialogue = false });

        Assert.True(store.TryGetDialogue("Hello there.", Context(), out _));
        Assert.DoesNotContain(log.Entries, e => e.Message.Contains("Dialogue matched", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_UsesTheIndexResolverAtLoad_AndTheDisplayResolverAtLookup()
    {
        var descriptor = TalkSheet((1, "Hello there."), (2, "Hello again."));
        var store = BuildStore(
            [descriptor],
            BuildArtifact("TC",
                (SheetName, FieldName, 1, "你好。"),
                (SheetName, FieldName, 2, "<Highlight>ObjectParameter(1)</Highlight> 再見。")),
            displayResolver: text => "live:" + text,
            indexResolver: text => "load:" + text);

        Assert.True(store.TryGetDialogue("Hello there.", out var first));
        Assert.Equal("load:你好。", first);
        Assert.True(store.TryGetDialogue("Hello again.", out var second));
        Assert.Equal("live:<Highlight>ObjectParameter(1)</Highlight> 再見。", second);
    }

    [Fact]
    public void Load_IndexesRows_AndResolvesDialogue()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));

        Assert.True(store.TryGetDialogue("Hello there.", out var chinese));
        Assert.Equal("你好。", chinese);
    }

    [Fact]
    public void Load_ReturnsFalse_ForUnknownOrEmptyKey()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));

        Assert.False(store.TryGetDialogue("Not in the sheet.", out _));
        Assert.False(store.TryGetDialogue("   ", out _));
    }

    [Fact]
    public void Load_MatchesText_AfterNormalization()
    {
        var store = BuildStore(
            [TalkSheet((1, "First line\r\nSecond line"))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "第一行\n第二行")));

        Assert.True(store.TryGetDialogue("First line<br>Second line", out var chinese));
        Assert.Equal("第一行\n第二行", chinese);
    }

    [Fact]
    public void Load_IndexesNameSheet_IntoNamesLookup()
    {
        var store = BuildStore(
            [NameSheet((100, "Mother Miounne"))],
            BuildArtifact("TC", (NameSheetName, NameFieldName, 100, "繆恩")));

        Assert.True(store.TryGetName("Mother Miounne", out var name));
        Assert.Equal("繆恩", name);
        Assert.False(store.TryGetDialogue("Mother Miounne", out _));
        Assert.Equal(0, store.TextEntryCount);
        Assert.Equal(1, store.NameEntryCount);
    }

    [Fact]
    public void Load_PrefersPrimaryVariant_AndReportsUsedFallback_WhenBothDefineTheSameKey()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "繁體")),
            fallback: BuildArtifact("CN", (SheetName, FieldName, 1, "简体")));

        Assert.True(store.UsedFallback);
        Assert.Equal(ChineseVariant.Traditional, store.PrimaryVariant);
        Assert.True(store.TryGetDialogue("Hello there.", out var chinese));
        Assert.Equal("繁體", chinese);
    }

    [Fact]
    public void Load_FallsBackToOtherVariant_ForMissingKeys()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."), (2, "Only in CN."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "繁體一")),
            fallback: BuildArtifact("CN", (SheetName, FieldName, 1, "简体一"), (SheetName, FieldName, 2, "简体二")));

        Assert.True(store.TryGetDialogue("Only in CN.", out var chinese));
        Assert.Equal("简体二", chinese);
    }

    [Fact]
    public void Load_DoesNotFallBack_WhenDisabled()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."), (2, "Only in CN."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "繁體一")));

        Assert.False(store.TryGetDialogue("Only in CN.", out _));
        Assert.False(store.UsedFallback);
    }

    [Fact]
    public void Load_SkipsRows_ThatTheSheetDoesNotHave()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "一"), (SheetName, FieldName, 2, "二")));

        Assert.Equal(1, store.TextEntryCount);
    }

    [Fact]
    public void Load_SkipsEmptyChineseValues()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "")));

        Assert.Equal(0, store.TextEntryCount);
    }

    [Fact]
    public void Load_SkipsEmptyEnglishValues()
    {
        var store = BuildStore(
            [TalkSheet((1, ""))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "繁體")));

        Assert.Equal(0, store.TextEntryCount);
    }

    [Fact]
    public void Load_SkipsSheets_ThatTheDescriptorDoesNotCover()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", ("OtherSheet", "Text", 1, "繁體")));

        Assert.Equal(0, store.TextEntryCount);
    }

    [Fact]
    public void Load_IndexesScriptLines_WhenArtifactHasScripts()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(("Hello from a script.", "腳本你好。"))));

        Assert.True(store.TryGetDialogue("Hello from a script.", out var chinese));
        Assert.Equal("腳本你好。", chinese);
        Assert.Equal(1, store.ScriptEntryCount);
        Assert.Equal(1, store.TextEntryCount);
    }

    [Fact]
    public void Load_SkipsScriptLines_WhenEnglishOrTextIsEmpty()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(("", "只有中文。"), ("Only English.", ""))));

        Assert.False(store.TryGetDialogue("Only English.", out _));
        Assert.Equal(0, store.ScriptEntryCount);
    }

    [Fact]
    public void Load_PrefersPrimaryScript_WhenBothVariantsDefineTheSameLine()
    {
        var store = BuildStore(
            [],
            BuildArtifact("TC", Scripts(("Same script line.", "繁體"))),
            fallback: BuildArtifact("CN", Scripts(("Same script line.", "简体"))));

        Assert.True(store.TryGetDialogue("Same script line.", out var chinese));
        Assert.Equal("繁體", chinese);
        Assert.Equal(1, store.ScriptEntryCount);
    }

    [Fact]
    public void Load_AddsFallbackScripts_ForLinesMissingFromPrimary()
    {
        var store = BuildStore(
            [],
            BuildArtifact("TC", Scripts(("Only in TC.", "繁體"))),
            fallback: BuildArtifact("CN", Scripts(("Only in CN.", "简体"))));

        Assert.True(store.TryGetDialogue("Only in CN.", out var chinese));
        Assert.Equal("简体", chinese);
        Assert.Equal(2, store.ScriptEntryCount);
    }

    [Fact]
    public void Load_MatchesScriptText_AfterNormalization()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(("First line\r\nSecond line", "第一行\n第二行"))));

        Assert.True(store.TryGetDialogue("First line<br>Second line", out var chinese));
        Assert.Equal("第一行\n第二行", chinese);
    }

    [Fact]
    public void Load_IndexesEveryConditionalVariant()
    {
        var rows = new Dictionary<uint, IReadOnlyList<IReadOnlyList<string>>>
        {
            [1] = new IReadOnlyList<string>[] { new[] { "Sir, hello.", "Madam, hello." } },
        };

        var store = BuildStore(
            [new FakeSheetDescriptor(SheetName, FieldName, false, rows)],
            BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));

        Assert.True(store.TryGetDialogue("Sir, hello.", out var sir));
        Assert.True(store.TryGetDialogue("Madam, hello.", out var madam));
        Assert.Equal("你好。", sir);
        Assert.Equal("你好。", madam);
        Assert.Equal(2, store.TextEntryCount);
    }

    [Fact]
    public void Load_ResolvesConditionalDisplay_OnEachLookup()
    {
        var frame = 0;
        var store = BuildStore(
            [TalkSheet((1, "Hello."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "<If(X)>甲<Else/>乙</If>")),
            displayResolver: text => MacroNormalizer.CleanForDisplay(text, _ => frame++ == 0));

        Assert.True(store.TryGetDialogue("Hello.", out var first));
        Assert.True(store.TryGetDialogue("Hello.", out var second));
        Assert.Equal("甲", first);
        Assert.Equal("乙", second);
    }

    [Fact]
    public void Load_ResolvesPlainDisplay_OnceAtLoad()
    {
        var calls = 0;
        var store = BuildStore(
            [TalkSheet((1, "Hello."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")),
            displayResolver: text =>
            {
                calls++;
                return MacroNormalizer.CleanForDisplay(text);
            });

        Assert.Equal(1, calls);
        Assert.True(store.TryGetDialogue("Hello.", out var chinese));
        Assert.Equal("你好。", chinese);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void TryGetDialogue_ReturnsFalse_WhenTheResolvedDisplayIsEmpty()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(("Hello.", "<Highlight>ObjectParameter(1)</Highlight>"))));

        Assert.False(store.TryGetDialogue("Hello.", out _));
    }

    // Script Keys, Ambiguous Wiring, Sheet Rows & Styles/Aliases

    [Fact]
    public void Lookup_DoesNotRepeatACandidate_WhenTheFallbackVariantOwnsTheSameKey()
    {
        var tc = BuildArtifact("TC", ScriptsWithKeys(
            ("TEXT_VOICEMAN_06005_004360_ALISAIE", "Mother!?", "母親！？"),
            ("TEXT_BANANA001_03036_ALPA_000_067", "Mother!?", "媽媽！？")));
        var cn = BuildArtifact("CN", ScriptsWithKeys(
            ("TEXT_VOICEMAN_06005_004360_ALISAIE", "Mother!?", "母亲！？"),
            ("TEXT_BANANA001_03036_ALPA_000_067", "Mother!?", "妈妈！？")));

        var store = BuildStore([], tc, fallback: cn);

        Assert.False(store.TryGetDialogue("Mother!?", out _));
        Assert.True(store.TryGetDialogue("Mother!?", default, "Alisaie", out var chinese));
        Assert.Equal("母親！？", chinese);
    }

    [Fact]
    public void Lookup_NamesTheCandidateKeys_WhenAnAmbiguousLineIsNotAnswered()
    {
        var log = new FakePluginLog();
        var store = BuildStore([], BuildArtifact("TC", DuplicateScripts()), log: log);

        Assert.False(store.TryGetDialogue("You bastard!", default, "Y'shtola", out _));

        var message = Assert.Single(log.Entries, e => e.Message.Contains("none was chosen", StringComparison.Ordinal)).Message;
        Assert.Contains("TEXT_VOICEMAN_05004_004230_THANCRED", message);
        Assert.Contains("TEXT_JOBPLD650_02573_ALDIS_000_052", message);
    }

    [Fact]
    public void Lookup_PicksAmbiguousScriptBySpeakerCutsceneAndHint_EndToEnd()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_VOICEMAN_05004_004230_THANCRED", "You bastard!", "愛梅特賽爾克……你！"),
            ("TEXT_VOICEMAN_06005_000910_JULLUS", "You bastard!", "芝諾斯……你這個混蛋！！"),
            ("TEXT_REGUNI5BASEOMICRON_00760_A1_000_001", "You bastard!", "基地選項"));
        var store = BuildStore([], BuildArtifact("TC", scripts));

        Assert.Equal(1, store.AmbiguousScriptKeyCount);
        Assert.False(store.TryGetDialogue("You bastard!", out _));

        Assert.True(store.TryGetDialogue("You bastard!", default, "Jullus", out var bySpeaker));
        Assert.Equal("芝諾斯……你這個混蛋！！", bySpeaker);

        var sceneContext = new DialogueContext(CutsceneId: 5004);
        Assert.True(store.TryGetDialogue("You bastard!", in sceneContext, out var byScene));
        Assert.Equal("愛梅特賽爾克……你！", byScene);

        var hintContext = new DialogueContext(ScriptKeyHints: ["REGUNI5BASEOMICRON_00760"]);
        Assert.True(store.TryGetDialogue("You bastard!", in hintContext, out var byHint));
        Assert.Equal("基地選項", byHint);
    }

    [Fact]
    public void Lookup_AcceptsAScriptKey_WhenOnlyAPlayerWordDiffers()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_CMNDEFMOGLETTER_00002_LETTERMOOGLE_000_001",
             "Well, if it isn't our favorite delivery Hyur! No new letters for you today, kupo!",
             "現在還沒有給你這個後輩的新郵件咕波。"));
        var store = BuildStore([], BuildArtifact("TC", scripts));

        var context = new DialogueContext(
            ScriptKeys: ["TEXT_CMNDEFMOGLETTER_00002_LETTERMOOGLE_000_001"]);

        Assert.True(store.TryGetDialogue(
            "Well, if it isn't our favorite delivery Viera! No new letters for you today, kupo!",
            in context,
            out var chinese));
        Assert.Equal("現在還沒有給你這個後輩的新郵件咕波。", chinese);
    }

    [Fact]
    public void Lookup_IgnoresAScriptKey_WhenTheDumpPairedItWithAnotherLine()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_CMNDEFRETAINERBELL_00544_ENTER2_ROEGADYN_FEMALE_TYPE3",
             "Madam?",
             "哼，你難道打算再派給我一些工作嗎？"));
        var store = BuildStore([], BuildArtifact("TC", scripts));

        var context = new DialogueContext(
            ScriptKeys: ["TEXT_CMNDEFRETAINERBELL_00544_ENTER2_ROEGADYN_FEMALE_TYPE3"]);

        Assert.False(store.TryGetDialogue("Discard the pot of metallic orange dye?", in context, out _));
    }

    [Fact]
    public void Lookup_AnswersByScriptKey_WhenTheEnglishKeyIsAmbiguous()
    {
        var store = BuildStore([], BuildArtifact("TC", DuplicateScripts()));
        var context = new DialogueContext(null, ["TEXT_VOICEMAN_06005_000910_JULLUS"]);

        Assert.True(store.TryGetDialogue("You bastard!", in context, out var chinese));
        Assert.Equal("芝諾斯……你這個混蛋！！", chinese);
        Assert.False(store.TryGetDialogue("You bastard!", out _));
    }

    [Fact]
    public void Lookup_StillAnswers_WhenTwoScriptLinesShareOneEnglishKeyAndTheSameChinese()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_ONE_0001", "See you later.", "再見。"),
            ("TEXT_TWO_0002", "See you later.", "再見。"));
        var store = BuildStore([], BuildArtifact("TC", scripts));

        Assert.True(store.TryGetDialogue("See you later.", out var chinese));
        Assert.Equal("再見。", chinese);
        Assert.Equal(0, store.AmbiguousScriptKeyCount);
    }

    [Fact]
    public void Lookup_PicksTheLineForATwoPartName_WhenTheKeyJoinsIt()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_VOICEMAN_06004_006510_HERMES", "Meteion...", "梅蒂恩……我……"),
            ("TEXT_VOICEMAN_06006_A6_000_001_NONE_VOICE", "Meteion...", "梅蒂恩！"),
            ("TEXT_AKTKMF102_04440_GRAHATIA_000_049", "Meteion...", "梅蒂恩……"));
        var store = BuildStore([], BuildArtifact("TC", scripts));

        Assert.True(store.TryGetDialogue("Meteion...", default, "G'raha Tia", out var chinese));
        Assert.Equal("梅蒂恩……", chinese);
    }

    [Fact]
    public void Lookup_PrefersTheScriptLine_WhenASheetRowSharesItsEnglish()
    {
        var descriptor = new FakeSheetDescriptor("NpcYell", "Text", false,
            new Dictionary<uint, string[]> { [13169] = ["Did you find anything?"] });

        var scripts = ScriptsWithKeys(
            ("TEXT_VOICEMAN_06006_005320_ALPHINAUD", "Did you find anything?", "啊，是你們。\n有什麼發現嗎？"),
            ("TEXT_HEAVNA702_01664_ESTINIEN_000_092", "Did you find anything?", "有什麼發現嗎？"));

        var store = BuildStore(
            [descriptor],
            BuildArtifact("TC", scripts, ("NpcYell", "Text", 13169, "艾佈雷爾諾……\n有什麼收穫嗎？")));

        Assert.True(store.TryGetDialogue("Did you find anything?", out var fallback));
        Assert.Equal("艾佈雷爾諾……\n有什麼收穫嗎？", fallback);

        var context = new DialogueContext(CutsceneId: 6006);
        Assert.True(store.TryGetDialogue("Did you find anything?", in context, "Alphinaud", out var chinese));
        Assert.Equal("啊，是你們。\n有什麼發現嗎？", chinese);
    }

    [Fact]
    public void Lookup_KeepsASoundMarkerInAMixedLine()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_AKTKZA004_04183_TINYMIQOTE_000_009", "<squeal> You found him!", "嗷嗷！你找到他了！"));
        var store = BuildStore([], BuildArtifact("TC", scripts));

        Assert.True(store.TryGetDialogue("<squeal> You found him!", out var chinese));
        Assert.Equal("嗷嗷！你找到他了！", chinese);
    }

    [Fact]
    public void ScriptLookup_UsesTheLiveRowId_WithoutComparingEnglish()
    {
        var store = BuildStore([], BuildArtifact("CN", GuildhestScripts()), variant: ChineseVariant.Simplified);

        var rows = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase) { [GuildhestKey] = 28 };
        var context = new DialogueContext(ScriptKeys: [GuildhestKey], ScriptRowIds: rows);

        Assert.True(store.TryGetDialogue(GuildhestJapanese, in context, out var chinese));
        Assert.Equal(GuildhestChinese, chinese);
    }

    [Fact]
    public void ScriptLookup_RejectsAKeyWhoseLiveRowIdDiffers()
    {
        var store = BuildStore([], BuildArtifact("CN", GuildhestScripts()), variant: ChineseVariant.Simplified);

        var rows = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase) { [GuildhestKey] = 29 };
        var context = new DialogueContext(ScriptKeys: [GuildhestKey], ScriptRowIds: rows);

        Assert.False(store.TryGetDialogue(GuildhestJapanese, in context, out _));
    }

    [Fact]
    public void ScriptLookup_FallsBackToEnglish_WhenTheLiveRowIdIsMissing()
    {
        var store = BuildStore([], BuildArtifact("CN", GuildhestScripts()), variant: ChineseVariant.Simplified);

        var context = new DialogueContext(ScriptKeys: [GuildhestKey]);

        Assert.True(store.TryGetDialogue(GuildhestEnglish, in context, out var chinese));
        Assert.Equal(GuildhestChinese, chinese);
        Assert.False(store.TryGetDialogue(GuildhestJapanese, in context, out _));
    }

    [Fact]
    public void ScriptLookup_ResolvesBySheetRow_AndFallsBackToTextOnMiss()
    {
        var store = BuildStore([], BuildArtifact("CN", GuildhestScripts()), variant: ChineseVariant.Simplified);

        var hitContext = new DialogueContext(ScriptRow: new DialogueRowId(GuildhestSheet, 28, string.Empty));
        Assert.True(store.TryGetDialogue(GuildhestJapanese, in hitContext, out var chinese));
        Assert.Equal(GuildhestChinese, chinese);

        // Missing ScriptRow falls through cleanly to English text lookup.
        var missContext = new DialogueContext(ScriptRow: new DialogueRowId(GuildhestSheet, 999, string.Empty));
        Assert.True(store.TryGetDialogue(GuildhestEnglish, in missContext, out var fallback));
        Assert.Equal(GuildhestChinese, fallback);
    }

    [Fact]
    public void RowLookup_ResolvesDutyTextById()
    {
        var descriptor = new FakeSheetDescriptor(
            "InstanceContentTextData", "Text", false,
            new Dictionary<uint, string[]> { [100] = ["The enemy approaches."] });
        var store = BuildStore(
            [descriptor],
            BuildArtifact("CN", ("InstanceContentTextData", "Text", 100, "敌人正在接近。")),
            variant: ChineseVariant.Simplified);

        var context = new DialogueContext(new DialogueRowId("InstanceContentTextData", 100, "Text", 0));

        Assert.True(store.TryGetDialogue("敵が近づいている。", in context, out var chinese));
        Assert.Equal("敌人正在接近。", chinese);
    }

    [Fact]
    public void ScriptLookup_ResolvesARealCutsceneRow()
    {
        var scripts = ScriptsWithRows(
            ("TEXT_VOICEMAN_02200_000010_THANCRED", "cut_scene/022/VoiceMan_02200", 0,
                "Now then...", "接下来……"));
        var store = BuildStore([], BuildArtifact("CN", scripts), variant: ChineseVariant.Simplified);

        var context = new DialogueContext(ScriptRow: new DialogueRowId("cut_scene/022/VoiceMan_02200", 0, string.Empty));

        Assert.True(store.TryGetDialogue("さてと……。", in context, out var chinese));
        Assert.Equal("接下来……", chinese);
    }

    [Fact]
    public void TryGetAddonLabel_PrefersAddonRowOverDialogueRowWithSameText()
    {
        var npcYell = new FakeSheetDescriptor("NpcYell", "Text", false,
            new Dictionary<uint, string[]> { [730] = ["No."] });
        var addon = new FakeSheetDescriptor("Addon", "Text", false,
            new Dictionary<uint, string[]> { [4] = ["No."] });

        var store = BuildStore(
            [npcYell, addon],
            BuildArtifact("CN", ("NpcYell", "Text", 730, "希望只是我想多了吧……"), ("Addon", "Text", 4, "否")),
            variant: ChineseVariant.Simplified);

        Assert.True(store.TryGetAddonLabel("No.", out var label));
        Assert.Equal("否", label);
        Assert.True(store.TryGetDialogue("No.", out var dialogue));
        Assert.Equal("希望只是我想多了吧……", dialogue);
    }

    [Fact]
    public void Load_RemembersTextStyleFromScriptLine()
    {
        var store = BuildStore(
            [],
            BuildArtifact("TC", Scripts(
                ("(-Ancient Spirit-)I... I...",
                 "(-古代人-)<UIForeground>F20223</UIForeground>我，我是……<UIForeground>01</UIForeground>"))));

        Assert.True(store.TryGetDialogue("I... I...", out var line));
        Assert.Equal("我，我是……", line);
        Assert.True(store.TryGetStyle(line, out var style));
        Assert.Equal((ushort)0x0223, style.ForegroundKey);
    }

    [Fact]
    public void Load_LearnsSpeakerNameFromScriptAlias()
    {
        var store = BuildStore(
            [],
            BuildArtifact("TC", Scripts(
                ("(-Distant Echo-)**You... With me...",
                 "(-不知從何處傳來的聲音-)……之人……來這裡……"))));

        Assert.True(store.TryGetName("Distant Echo", out var name));
        Assert.Equal("不知從何處傳來的聲音", name);
    }

    [Fact]
    public void TryGetLineSpeakerAlias_DistinguishesSharedAliasPerLineAndExcludesPlayerFromGlobalNames()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_TEST_001", "(-All-)For Eorzea!", "(-眾人-)為了艾歐澤亞！"),
            ("TEXT_TEST_002", "(-All-)To battle!", "(-全員-)上陣殺敵！"),
            ("TEXT_TEST_003", "(-Player-)Understood.", "(-玩家-)明白了。"),
            ("TEXT_TEST_004", "(-Player Player-)Ready.", "(-冒險者-)準備好了。"));
        var store = BuildStore([], BuildArtifact("TC", scripts));

        Assert.True(store.TryGetLineSpeakerAlias("For Eorzea!", out var en1, out var zh1));
        Assert.Equal("All", en1);
        Assert.Equal("眾人", zh1);

        Assert.True(store.TryGetLineSpeakerAlias("To battle!", out var en2, out var zh2));
        Assert.Equal("All", en2);
        Assert.Equal("全員", zh2);

        Assert.False(store.TryGetLineSpeakerAlias("Unknown line.", out _, out _));

        // Player placeholders must never pollute the global speaker/NPC name index.
        Assert.False(store.TryGetName("Player", out _));
        Assert.False(store.TryGetName("Player Player", out _));
    }

    [Fact]
    public void Load_ResolvesSheetMacrosFromNameRows()
    {
        var eobj = new FakeSheetDescriptor("EObjName", "Singular", true,
            new Dictionary<uint, string[]> { [2012178] = ["food crate"] });
        var enpc = new FakeSheetDescriptor("ENpcResident", "Singular", true,
            new Dictionary<uint, string[]> { [1001] = ["Alphinaud"] });
        var bnpc = new FakeSheetDescriptor("BNpcName", "Singular", true,
            new Dictionary<uint, string[]> { [2002] = ["Ifrit"] });
        var item = new FakeSheetDescriptor("Item", "Name", true,
            new Dictionary<uint, string[]> { [3003] = ["Potion"] });

        var store = BuildStore(
            [eobj, enpc, bnpc, item],
            BuildArtifact(
                "CN",
                Scripts(
                    ("Line with known sheets.",
                     "<Sheet(EObj,2012178,0)/>、<Sheet(ENpc,1001,0)/>、<Sheet(BNpc,2002,0)/>、<Sheet(Item,3003,0)/>"),
                    ("Line with unknown sheet.",
                     "找到<Sheet(Item,99999,0)/>。")),
                ("EObjName", "Singular", 2012178, "保存食物的货箱"),
                ("ENpcResident", "Singular", 1001, "阿尔菲诺"),
                ("BNpcName", "Singular", 2002, "伊弗利特"),
                ("Item", "Name", 3003, "治疗药")),
            variant: ChineseVariant.Simplified);

        Assert.True(store.TryGetDialogue("Line with known sheets.", out var resolved));
        Assert.Equal("保存食物的货箱、阿尔菲诺、伊弗利特、治疗药", resolved);

        // Unresolved Sheet macro is stripped cleanly by MacroNormalizer rather than crashing.
        Assert.True(store.TryGetDialogue("Line with unknown sheet.", out var unresolved));
        Assert.Equal("找到。", unresolved);
    }

    [Fact]
    public void TryGetDialogueById_KeepsParameterizedAddonRowRawAndResolvesSheetMacros()
    {
        var addon = new FakeSheetDescriptor("Addon", "Text", false,
            new Dictionary<uint, string[]> { [500] = ["Exchange 0 Potion?"] });
        var item = new FakeSheetDescriptor("Item", "Name", true,
            new Dictionary<uint, string[]> { [7] = ["Potion"] });

        var store = BuildStore(
            [addon, item],
            BuildArtifact(
                "TC",
                ("Addon", "Text", 500, "確定要用IntegerParameter(1)個<Sheet(Item,7,0)/>嗎？"),
                ("Item", "Name", 7, "治療藥")));

        var context = new DialogueContext(new DialogueRowId("Addon", 500, "Text", 0));
        Assert.True(store.TryGetDialogue("Exchange 5 Potion?", in context, out var chinese));
        // Parameterized Addon row keeps IntegerParameter(1) raw for selection resolver while resolving <Sheet(...)/>.
        Assert.Equal("確定要用IntegerParameter(1)個治療藥嗎？", chinese);
    }

    [Fact]
    public void NameSheets_HasNameSheetTryGetNameInSheetAliasesAndSelectionEntityIsolation()
    {
        var place = new FakeSheetDescriptor("PlaceName", "Name", true,
            new Dictionary<uint, string[]> { [1] = ["Mist"], [2] = ["Gridania"] });
        var bnpc = new FakeSheetDescriptor("BNpcName", "Singular", true,
            new Dictionary<uint, string[]> { [10] = ["Mist"] });
        var enpc = new FakeSheetDescriptor("ENpcResident", "Singular", true,
            new Dictionary<uint, string[]> { [20] = ["Miounne"] });
        var eobj = new FakeSheetDescriptor("EObjName", "Singular", true,
            new Dictionary<uint, string[]> { [30] = ["Aetheryte"] });
        var eventItem = new FakeSheetDescriptor("EventItem", "Singular", true,
            new Dictionary<uint, string[]> { [40] = ["Sealed Letter"] });
        var quest = new FakeSheetDescriptor("Quest", "Name", true,
            new Dictionary<uint, string[]> { [50] = ["Coming to Gridania"] });

        var store = BuildStore(
            [place, bnpc, enpc, eobj, eventItem, quest],
            BuildArtifact(
                "TC",
                ("PlaceName", "Name", 1, "海霧村"),
                ("PlaceName", "Name", 2, "格里達尼亞"),
                ("BNpcName", "Singular", 10, "迷霧怪"),
                ("ENpcResident", "Singular", 20, "繆恩"),
                ("EObjName", "Singular", 30, "乙太之光"),
                ("EventItem", "Singular", 40, "密封信件"),
                ("Quest", "Name", 50, "來到格里達尼亞")));

        // HasNameSheet covers both direct sheet names and all aliases.
        Assert.True(store.HasNameSheet("PlaceName"));
        Assert.True(store.HasNameSheet("Town"));
        Assert.True(store.HasNameSheet("WeatherPlaceName"));
        Assert.True(store.HasNameSheet("Item")); // aliases to EventItem
        Assert.True(store.HasNameSheet("EObj"));
        Assert.True(store.HasNameSheet("ENpc"));
        Assert.True(store.HasNameSheet("BNpc"));
        Assert.False(store.HasNameSheet(""));
        Assert.False(store.HasNameSheet("UnknownSheet"));

        // TryGetNameInSheet resolves each alias without cross-sheet collision.
        Assert.True(store.TryGetNameInSheet("Town", "Mist", out var townMist));
        Assert.Equal("海霧村", townMist);
        Assert.True(store.TryGetNameInSheet("WeatherPlaceName", "Gridania", out var weatherPlace));
        Assert.Equal("格里達尼亞", weatherPlace);
        Assert.True(store.TryGetNameInSheet("BNpc", "Mist", out var bnpcMist));
        Assert.Equal("迷霧怪", bnpcMist);
        Assert.True(store.TryGetNameInSheet("ENpc", "Miounne", out var npc));
        Assert.Equal("繆恩", npc);
        Assert.True(store.TryGetNameInSheet("EObj", "Aetheryte", out var obj));
        Assert.Equal("乙太之光", obj);
        Assert.True(store.TryGetNameInSheet("Item", "Sealed Letter", out var keyItem));
        Assert.Equal("密封信件", keyItem);

        // Selection entity sheets stay isolated from global TryGetName, while TryGetSelectionEntityName prefers them.
        Assert.False(store.TryGetName("Coming to Gridania", out _));
        Assert.True(store.TryGetName("Mist", out var globalMist));
        Assert.Equal("迷霧怪", globalMist);

        Assert.True(store.TryGetSelectionEntityName("Mist", out var selectionMist));
        Assert.Equal("海霧村", selectionMist);
        Assert.True(store.TryGetSelectionEntityName("Coming to Gridania", out var selectionQuest));
        Assert.Equal("來到格里達尼亞", selectionQuest);
        Assert.True(store.TryGetSelectionEntityName("Miounne", out var selectionFallback));
        Assert.Equal("繆恩", selectionFallback);
    }

    [Fact]
    public void Load_StripsSpeakerPrefixFromScriptEnglish()
    {
        var store = BuildStore(
            [],
            BuildArtifact("TC", Scripts(
                ("(-Radio-)We...have gained the power...take back...rightfully ours.",
                 "(-收音機-)朕乃……加雷馬帝國……皇帝……"))));

        Assert.True(store.TryGetDialogue(
            "We...have gained the power...take back...rightfully ours.", out var chinese));
        Assert.Equal("朕乃……加雷馬帝國……皇帝……", chinese);

        Assert.True(store.TryGetDialogue(
            "(-Radio-)We...have gained the power...take back...rightfully ours.", out var prefixed));
        Assert.Equal("朕乃……加雷馬帝國……皇帝……", prefixed);
    }

    // Player Name, Branch Neutral, Templates & Row Slot Selection

    [Fact]
    public void Lookup_AnswersALineThatWritesBothPlayerNamePlaceholders()
    {
        var store = BuildStore(
            [],
            BuildArtifact("TC", ScriptsWithKeys(
                ("TEXT_TEST_000_1", "Player Player is Player of the Scions.", "Player Player是Player的拂曉血盟成員。"))),
            playerName: () => "Y'shtola Rhul");

        Assert.True(store.TryGetDialogue("Y'shtola Rhul is Y'shtola of the Scions.", out var chinese));
        Assert.Equal("Player Player是Player的拂曉血盟成員。", chinese);
    }

    [Fact]
    public void Lookup_AnswersTheRealStudiumLine_WithTheLivePlayerName()
    {
        const string sheet = "Ah, Player! I have come to this Studium in order to study pudding.";
        const string live = "Ah, Alice! I have come to this Studium in order to study pudding.";

        var descriptor = new FakeSheetDescriptor("DefaultTalk", "Text", false,
            new Dictionary<uint, string[]> { [598522] = [sheet, "0", "0"] });
        var store = BuildStore(
            [descriptor],
            BuildArtifact("TC", ("DefaultTalk", "Text", 598522, "PUDDING-CHINESE")),
            playerName: () => "Alice");

        var context = new DialogueContext(new DialogueRowId("DefaultTalk", 598522, "Text"));
        Assert.True(store.TryGetDialogue(live, in context, "Puddingway", out var byId), "row id path");
        Assert.Equal("PUDDING-CHINESE", byId);

        Assert.True(store.TryGetDialogue(live, out var byText), "text path");
        Assert.Equal("PUDDING-CHINESE", byText);
    }

    [Fact]
    public void Lookup_AnswersAnAmbiguousLine_WhenThePlayerNameIsTheOnlyDifference()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_AKTKMG115_04464_ALPHINAUD_000_010",
             "Are you ready, Player?",
             "<Highlight>ObjectParameter(1)</Highlight>……你準備好了嗎？"),
            ("TEXT_STMBDR301_03154_CID_000_050",
             "Are you ready, Player?",
             "那麼……怎麼樣，<Highlight>ObjectParameter(1)</Highlight>，\n準備好了嗎？"));

        var store = BuildStore([], BuildArtifact("TC", scripts), playerName: () => "Alice Rivers");

        var context = new DialogueContext(CutsceneId: 6006);
        Assert.True(store.TryGetDialogue("Are you ready, Alice?", in context, "Alphinaud", out var chinese));
        Assert.Equal("……你準備好了嗎？", chinese);
    }

    [Fact]
    public void Lookup_AnswersASheetRow_WhoseEnglishNamesTheOtherGender()
    {
        const string sheet = "Ah, Mistress Player. I have been made aware of your coming.";
        const string live = "Ah, Master Alice. I have been made aware of your coming.";

        var descriptor = new FakeSheetDescriptor("DefaultTalk", "Text", false,
            new Dictionary<uint, string[]> { [598565] = [sheet, "0", "0"] });
        var store = BuildStore(
            [descriptor],
            BuildArtifact("TC", ("DefaultTalk", "Text", 598565,
                "<Highlight>ObjectParameter(1)</Highlight>大人。事情我都聽說了。")),
            playerName: () => "Alice");

        Assert.True(store.TryGetDialogue(live, out var chinese));
        Assert.Contains("大人", chinese);
    }

    [Fact]
    public void TryGetDialogue_MatchesLine_WhenPlayerNameReplacesPlaceholder()
    {
        var store = BuildStore(
            [],
            BuildArtifact("TC", Scripts(("Hello, Player Player.", "你好。"))),
            playerName: () => "Alice Rivers");

        Assert.True(store.TryGetDialogue("Hello, Alice Rivers.", out var chinese));
        Assert.Equal("你好。", chinese);
    }

    [Fact]
    public void TryGetDialogue_MatchesLine_WhenPlayerLastNameReplacesPlaceholder()
    {
        var store = BuildStore(
            [],
            BuildArtifact("TC", Scripts(("Master Player! You honor us with your presence!", "大人！歡迎光臨。"))),
            playerName: () => "Nedyar Sol");

        Assert.True(store.TryGetDialogue("Master Sol! You honor us with your presence!", out var chinese));
        Assert.Equal("大人！歡迎光臨。", chinese);
    }

    [Fact]
    public void TryGetDialogue_DoesNotMatchPlayerName_WhenNoPlayerNameIsSupplied()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(("Hello, Player Player.", "你好。"))));

        Assert.False(store.TryGetDialogue("Hello, Alice Rivers.", out _));
    }

    [Fact]
    public void TryGetDialogue_ResolvesPlayerNameInDisplay_OnEachLookup()
    {
        var playerName = "Alice Rivers";
        var store = BuildStore(
            [],
            BuildArtifact("TC", Scripts(("Hello, Player Player.", "你好，<Highlight>ObjectParameter(1)</Highlight>。"))),
            displayResolver: text => MacroNormalizer.CleanForDisplay(text, playerName: playerName),
            playerName: () => playerName);

        Assert.True(store.TryGetDialogue("Hello, Alice Rivers.", out var first));
        Assert.Equal("你好，Alice Rivers。", first);

        playerName = "Bob";
        Assert.True(store.TryGetDialogue("Hello, Bob.", out var second));
        Assert.Equal("你好，Bob。", second);
    }

    [Fact]
    public void TryGetDialogue_MatchesOtherGender_WhenScriptUsesOnePronoun()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(
            ("One could reduce her body to aether without losing the grip on her spirit.",
                "而“返回”或“传送”这类魔法，"))));

        Assert.True(store.TryGetDialogue(
            "One could reduce his body to aether without losing the grip on his spirit.", out var chinese));
        Assert.Equal("而“返回”或“传送”这类魔法，", chinese);
    }

    [Fact]
    public void TryGetDialogue_PrefersExactGender_WhenBothFormsAreIndexed()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(
            ("He says the aetheryte is closed.", "他說。"),
            ("She says the aetheryte is closed.", "她說。"))));

        Assert.True(store.TryGetDialogue("She says the aetheryte is closed.", out var chinese));
        Assert.Equal("她說。", chinese);
    }

    [Fact]
    public void TryGetDialogue_DoesNotMatchGender_WhenTextIsDifferent()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(("She says the aetheryte is closed.", "传唤水晶已经关闭。"))));

        Assert.False(store.TryGetDialogue("She says the aetheryte is open.", out _));
    }

    [Fact]
    public void TryGetDialogue_MatchesOtherGenderNoun_WhenDumpUsesTheOtherWording()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(
            ("Greetin's, lass. What can I do for ye this fine evenin'?", "喲，這裡是後桅旅店接待處。"))));

        Assert.True(store.TryGetDialogue(
            "Greetin's, lad. What can I do for ye this fine evenin'?", out var chinese));
        Assert.Equal("喲，這裡是後桅旅店接待處。", chinese);
    }

    [Fact]
    public void TryGetDialogue_MatchesThePlayerNoun_WhenTheDumpNamesTheOtherGender()
    {
        const string key = "TEXT_AKTKZF101_04493_YEZAHN_000_001";
        var store = BuildStore(
            [],
            BuildArtifact("CN", ScriptsWithKeys(
                (key,
                    "Wait, you're her! The very woman who saved Mehvan's child. Player, was it?",
                    "咦，你是不是那个救了麦梵孩子的？"))),
            variant: ChineseVariant.Simplified,
            playerName: () => "Alice");

        Assert.True(store.TryGetDialogue(
            "Wait, you're him! The very man who saved Mehvan's child. Player, was it?", out _));
        Assert.True(store.TryGetDialogue(
            "Wait, you're him! The very man who saved Mehvan's child. Alice, was it?",
            out var chinese));
        Assert.Equal("咦，你是不是那个救了麦梵孩子的？", chinese);
    }

    [Fact]
    public void TryGetDialogue_UsesTheLiveTemplate_WhenTheDumpHasAnotherBranch()
    {
        const string key = "TEXT_TEST_000_1";
        var store = BuildStore([], BuildArtifact("TC", ScriptsWithKeys((key, "The baron is here.", "男爵在此。"))));

        var template = $"The {ScriptTextTemplate.Wildcard} is here.";
        var context = new DialogueContext(
            ScriptKeys: [key],
            ScriptTemplates: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [key] = template });

        Assert.True(store.TryGetDialogue("The baroness is here.", in context, out var chinese));
        Assert.Equal("男爵在此。", chinese);

        var plain = new DialogueContext(ScriptKeys: [key]);
        Assert.False(store.TryGetDialogue("The baroness is here.", in plain, out _));
        Assert.False(store.TryGetDialogue("The knight is away.", in context, out _));
    }

    [Fact]
    public void TryGetDialogue_DoesNotUseATemplateThatIsOnlyAWildcard()
    {
        const string key = "TEXT_CMNDEFRETAINERBELL_00544_LEAVE2_AURA_FEMALE_TYPE1";
        var store = BuildStore([], BuildArtifact("TC", ScriptsWithKeys((key, "My lady.", "沒事了吧？那我繼續去工作了！"))));

        var context = new DialogueContext(
            ScriptKeys: [key],
            ScriptTemplates: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [key] = ScriptTextTemplate.Wildcard.ToString(),
            });

        Assert.False(store.TryGetDialogue(
            "Teleport to Falcon's Nest for 1,017 gil?\n※This fee is waived when using an aetheryte ticket.",
            in context,
            out _));

        Assert.True(store.TryGetDialogue("My lady.", in context, out var chinese));
        Assert.Equal("沒事了吧？那我繼續去工作了！", chinese);
    }

    [Fact]
    public void TryGetDialogue_MatchesOtherTimeOfDay_WhenDumpUsesTheOtherWording()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(
            ("Greetin's, lass. What can I do for ye this fine evenin'?", "喲，這裡是後桅旅店接待處。"))));

        Assert.True(store.TryGetDialogue(
            "Greetin's, lad. What can I do for ye this fine day?", out var chinese));
        Assert.Equal("喲，這裡是後桅旅店接待處。", chinese);
    }

    [Fact]
    public void TryGetDialogue_MatchesCollapsedLine_WhenBothVariantsHoldTheScript()
    {
        var store = BuildStore(
            [],
            BuildArtifact("TC", Scripts(("Greetin's, lass. What can I do for ye this fine evenin'?", "喲，這裡是後桅旅店接待處。"))),
            fallback: BuildArtifact("CN", Scripts(("Greetin's, lass. What can I do for ye this fine evenin'?", "喲，这里是后桅旅店接待处。"))));

        Assert.True(store.TryGetDialogue(
            "Greetin's, lad. What can I do for ye this fine day?", out var chinese));
        Assert.Equal("喲，這裡是後桅旅店接待處。", chinese);
    }

    [Fact]
    public void TryGetDialogue_DoesNotUseACollapsedKey_WhenItMatchesTwoLines()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(
            ("She is the lass.", "她是少女。"),
            ("She is the lad.", "她是少年。"))));

        Assert.False(store.TryGetDialogue("He is the lass.", out _));
        Assert.True(store.TryGetDialogue("She is the lass.", out var chinese));
        Assert.Equal("她是少女。", chinese);
    }

    [Fact]
    public void TryGetDialogue_PrefersRowId_WhenEnglishTextAppearsInSeveralRows()
    {
        var store = BuildStore(
            [TalkSheet((1, "Same line."), (2, "Same line."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "第一行"), (SheetName, FieldName, 2, "第二行")));

        var context = new DialogueContext(new DialogueRowId(SheetName, 2, FieldName));
        Assert.True(store.TryGetDialogue("Same line.", in context, out var byId));
        Assert.Equal("第二行", byId);

        Assert.True(store.TryGetDialogue("Same line.", out var byText));
        Assert.Equal("第一行", byText);
    }

    [Fact]
    public void TryGetDialogue_UsesRowSlot_WhenSlotIsKnown()
    {
        var rows = new Dictionary<uint, IReadOnlyList<IReadOnlyList<string>>>
        {
            [1] = new IReadOnlyList<string>[] { new[] { "First line." }, new[] { "Second line." } },
        };
        var store = BuildStore(
            [new FakeSheetDescriptor(SheetName, FieldName, false, rows)],
            BuildArtifactWithSlots("TC", (SheetName, FieldName, 1, ["第一行", "第二行"])));

        var context = new DialogueContext(new DialogueRowId(SheetName, 1, FieldName, 1));
        Assert.True(store.TryGetDialogue("Second line.", in context, out var chinese));
        Assert.Equal("第二行", chinese);
    }

    [Fact]
    public void TryGetDialogue_SelectsRowSlotByText_WhenSlotIsUnknown()
    {
        var rows = new Dictionary<uint, IReadOnlyList<IReadOnlyList<string>>>
        {
            [1] = new IReadOnlyList<string>[] { new[] { "First line." }, new[] { "Second line." } },
        };
        var store = BuildStore(
            [new FakeSheetDescriptor(SheetName, FieldName, false, rows)],
            BuildArtifactWithSlots("TC", (SheetName, FieldName, 1, ["第一行", "第二行"])));

        var context = new DialogueContext(new DialogueRowId(SheetName, 1, FieldName));
        Assert.True(store.TryGetDialogue("Second line.", in context, out var chinese));
        Assert.Equal("第二行", chinese);
    }

    [Fact]
    public void TryGetDialogue_FailsOpen_WhenRowTextMatchesNoSlot()
    {
        var rows = new Dictionary<uint, IReadOnlyList<IReadOnlyList<string>>>
        {
            [1] = new IReadOnlyList<string>[] { new[] { "First line." }, new[] { "Second line." } },
        };
        var store = BuildStore(
            [new FakeSheetDescriptor(SheetName, FieldName, false, rows)],
            BuildArtifactWithSlots("TC", (SheetName, FieldName, 1, ["第一行", "", ""])));

        var context = new DialogueContext(new DialogueRowId(SheetName, 1, FieldName));
        Assert.False(store.TryGetDialogue("Second line.", in context, out var chinese));
        Assert.Equal(string.Empty, chinese);
    }

    [Fact]
    public void TryGetDialogue_UsesTheOnlySlot_WhenThereIsNoLineToCompare()
    {
        var rows = new Dictionary<uint, IReadOnlyList<IReadOnlyList<string>>>
        {
            [1] = new IReadOnlyList<string>[] { new[] { "First line." }, new[] { "Second line." } },
        };
        var store = BuildStore(
            [new FakeSheetDescriptor(SheetName, FieldName, false, rows)],
            BuildArtifactWithSlots("TC", (SheetName, FieldName, 1, ["第一行", "", ""])));

        var context = new DialogueContext(new DialogueRowId(SheetName, 1, FieldName));
        Assert.True(store.TryGetDialogue(null, in context, out var chinese));
        Assert.Equal("第一行", chinese);
    }

    [Fact]
    public void TryGetDialogue_FallsBackToText_WhenRowIdIsNotInTheArtifact()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));

        var context = new DialogueContext(new DialogueRowId(SheetName, 999, FieldName));
        Assert.True(store.TryGetDialogue("Hello there.", in context, out var chinese));
        Assert.Equal("你好。", chinese);
    }

    [Fact]
    public void TryGetDialogue_FallsBackToText_WhenScriptKeyIsMissing()
    {
        var store = BuildStore([], BuildArtifact("TC", Scripts(("Hello from a script.", "腳本你好。"))));

        var context = new DialogueContext(ScriptKeys: ["TEXT_NOT_IN_ARTIFACT"]);
        Assert.True(store.TryGetDialogue("Hello from a script.", in context, out var chinese));
        Assert.Equal("腳本你好。", chinese);
    }

    [Fact]
    public void TryGetDialogue_SkipsScriptEntry_WhenEnglishIsUnknownPlaceholder()
    {
        var scripts = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal)
        {
            ["TEXT_BAD"] = new() { English = "\r\nUNKNOWN ", Text = "錯誤" },
        };
        var store = BuildStore([], BuildArtifact("TC", scripts));

        Assert.Equal(0, store.ScriptEntryCount);
        var context = new DialogueContext(ScriptKeys: ["TEXT_BAD"]);
        Assert.False(store.TryGetDialogue("Hide-and-seek? What's that?", in context, out _));
    }

    [Fact]
    public void TryGetDialogue_RestoresSinglePlayerPlaceholder_WhenGameHasTheName()
    {
        var store = BuildStore(
            [TalkSheet((1, "Player...and Jullus."))],
            BuildArtifact("CN", (SheetName, FieldName, 1, "啊……Alice、尤卢斯……")),
            variant: ChineseVariant.Simplified,
            playerName: () => "Alice");

        Assert.True(store.TryGetDialogue("Alice...and Jullus.", out var chinese));
        Assert.Equal("啊……Alice、尤卢斯……", chinese);
    }

    [Fact]
    public void TryGetDialogue_RestoresPlaceholder_WhenGameUsesOnlyTheFirstName()
    {
        var store = BuildStore(
            [TalkSheet((1, "Ah, Player. I was informed of Quintus's suicide."))],
            BuildArtifact("CN", (SheetName, FieldName, 1, "您回来了！")),
            variant: ChineseVariant.Simplified,
            playerName: () => "Alice Rivers");

        Assert.True(store.TryGetDialogue("Ah, Alice. I was informed of Quintus's suicide.", out var chinese));
        Assert.Equal("您回来了！", chinese);
    }

    [Fact]
    public void TryGetDialogue_UsesScriptKey_WhenTheLineHoldsTheFullPlayerName()
    {
        var store = BuildStore(
            [],
            BuildArtifact("TC", ScriptsWithKeys(("TEXT_TEST_000_1", "Player Player, look.", "看这里。"))),
            playerName: () => "Alice Rivers");

        var context = new DialogueContext(ScriptKeys: ["TEXT_TEST_000_1"]);
        Assert.True(store.TryGetDialogue("Alice Rivers, look.", in context, out var chinese));
        Assert.Equal("看这里。", chinese);
    }

    [Fact]
    public void TryTranslate_ConvertsAddonTemplateText()
    {
        var descriptor = new FakeSheetDescriptor("Addon", "Text", false,
            new Dictionary<uint, string[]> { [6413] = ["Prepare the bed with  and ?"] });
        var itemDescriptor = new FakeSheetDescriptor("Item", "Name", true,
            new Dictionary<uint, string[]>
            {
                [7764] = ["bag of grade 3 Thanalan topsoil"],
                [15855] = ["bag of voidrake seeds"],
            });
        var store = BuildStore(
            [descriptor, itemDescriptor],
            BuildArtifact("CN",
                ("Addon", "Text", 6413,
                    "确定要将<Sheet(Item,IntegerParameter(2),0)/>种植在<Sheet(Item,IntegerParameter(1),0)/>中吗？"),
                ("Item", "Name", 7764, "萨纳兰土壤G3"),
                ("Item", "Name", 15855, "虚空蔓种子")),
            variant: ChineseVariant.Simplified);

        Assert.True(SelectionPromptText.TryTranslate(
            store,
            "Prepare the bed with a bag of grade 3 Thanalan topsoil and a bag of voidrake seeds?",
            default,
            null,
            out var chinese,
            conversion: ChineseConversion.SimplifiedToTraditional));
        Assert.Equal("確定要將虛空蔓種子種植在薩納蘭土壤G3中嗎？", chinese);
    }

    [Fact]
    public void TryGetEnglishSpeakerName_ResolvesPriorityTiersCapitalizationExclusionAndCache()
    {
        var enpc = new FakeSheetDescriptor("ENpcResident", "Singular", true,
            new Dictionary<uint, string[]>
            {
                [1] = ["Mother Miounne"],
                [2] = ["skywatcher"],
                [3] = ["Y'shtola"],
                [4] = ["MistNpc"],
                [5] = ["Guard A"],
                [6] = ["Guard B"],
            });
        var bnpc = new FakeSheetDescriptor("BNpcName", "Singular", true,
            new Dictionary<uint, string[]> { [10] = ["MistMob"] });
        var item = new FakeSheetDescriptor("Item", "Name", true,
            new Dictionary<uint, string[]> { [20] = ["Potion"] });

        var scripts = ScriptsWithKeys(
            ("TEXT_TEST_000_010", "(-Distant Echo-)Listen well.", "(-遙遠的回音-)仔細聽好。"));

        var store = BuildStore(
            [enpc, bnpc, item],
            BuildArtifact(
                "TC",
                scripts,
                ("ENpcResident", "Singular", 1, "繆恩"),
                ("ENpcResident", "Singular", 2, "天氣預報員"),
                ("ENpcResident", "Singular", 3, "雅·修特拉"),
                ("ENpcResident", "Singular", 4, "迷霧"),
                ("ENpcResident", "Singular", 5, "衛兵"),
                ("ENpcResident", "Singular", 6, "衛兵"),
                ("BNpcName", "Singular", 10, "迷霧"),
                ("Item", "Name", 20, "治療藥")));

        Assert.True(store.TryGetEnglishSpeakerName("繆恩", out var miounne));
        Assert.Equal("Mother Miounne", miounne);
        Assert.True(store.TryGetEnglishSpeakerName("天氣預報員", out var skywatcher));
        Assert.Equal("Skywatcher", skywatcher);
        Assert.True(store.TryGetEnglishSpeakerName("雅·修特拉", out var yshtola));
        Assert.Equal("Y'shtola", yshtola);
        Assert.True(store.TryGetEnglishSpeakerName("遙遠的回音", out var alias));
        Assert.Equal("Distant Echo", alias);
        Assert.True(store.TryGetEnglishSpeakerName("迷霧", out var mist));
        Assert.Equal("MistNpc", mist);
        Assert.False(store.TryGetEnglishSpeakerName("治療藥", out _));
        Assert.False(store.TryGetEnglishSpeakerName("衛兵", out _));
        Assert.False(store.TryGetEnglishSpeakerName("???", out _));

        var path = Path.Combine(Path.GetTempPath(), $"sinophone-index-{Guid.NewGuid():N}.bin");
        var log = new PluginLog(new FakePluginLog(), new Configuration(), LogCategory.Dialogue);
        try
        {
            TranslationStore.SaveCache(path, "reverse-speaker", store, log);
            Assert.True(TranslationStore.TryLoadCache(
                path, "reverse-speaker", [enpc, bnpc, item], log, key => key, null, out var loaded));
            Assert.NotNull(loaded);

            Assert.True(loaded.TryGetEnglishSpeakerName("繆恩", out var cachedMiounne));
            Assert.Equal("Mother Miounne", cachedMiounne);
            Assert.True(loaded.TryGetEnglishSpeakerName("天氣預報員", out var cachedSkywatcher));
            Assert.Equal("Skywatcher", cachedSkywatcher);
            Assert.True(loaded.TryGetEnglishSpeakerName("遙遠的回音", out var cachedAlias));
            Assert.Equal("Distant Echo", cachedAlias);
            Assert.False(loaded.TryGetEnglishSpeakerName("治療藥", out _));
            Assert.False(loaded.TryGetEnglishSpeakerName("衛兵", out _));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Binary Index Cache (Round-Trip, Corruption & Error Handling)

    [Fact]
    public void Cache_RoundTrip_RestoresAllLookupsScriptRowsAmbiguousScenesSamplesAndSparseSlots()
    {
        var talk = new FakeSheetDescriptor(
            SheetName,
            FieldName,
            false,
            new Dictionary<uint, IReadOnlyList<IReadOnlyList<string>>>
            {
                [1] = new IReadOnlyList<string>[] { new[] { "Hello there." } },
                // Multi-slot row with a sparse/empty middle slot to verify null slot serialization.
                [2] = new IReadOnlyList<string>[] { new[] { "Slot zero." }, new[] { "Slot one." }, new[] { "Slot two." } },
            });
        var names = NameSheet((1, "Mother Miounne"));
        var addon = new FakeSheetDescriptor("Addon", "Text", false,
            new Dictionary<uint, string[]>
            {
                [102421] = ["Duty calls. Commence battle for\n“UNKNOWN”?\n\nLevel: 90\nItem level: 665"],
            });

        var scripts = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal)
        {
            ["TEXT_STYLE_001"] = new()
            {
                English = "(-Ancient Spirit-)I... I...",
                Text = "(-古代人-)<UIForeground>F20223</UIForeground>我，我是……<UIForeground>01</UIForeground>",
            },
            ["TEXT_VOICEMAN_06005_003840_THANCRED"] = new()
            {
                English = "A scene line.",
                Text = "台詞。",
            },
            [GuildhestKey] = new()
            {
                Sheet = GuildhestSheet,
                RowId = 28,
                English = GuildhestEnglish,
                Text = GuildhestChinese,
            },
        };
        foreach (var (k, v) in DuplicateScripts())
            scripts[k] = v;

        var artifact = BuildArtifactWithSlots(
            "TC",
            scripts,
            (SheetName, FieldName, 1, ["你好。"]),
            (SheetName, FieldName, 2, ["零號槽", "", "二號槽"]),
            (NameSheetName, NameFieldName, 1, ["穆恩"]),
            ("Addon", "Text", 102421, ["要开始“StringParameter(1)”的战斗吗？"]));

        var store = BuildStore([talk, names, addon], artifact);

        var path = Path.Combine(Path.GetTempPath(), $"sinophone-cache-{Guid.NewGuid():N}.bin");
        var log = new PluginLog(new FakePluginLog(), new Configuration(), LogCategory.Data);

        try
        {
            TranslationStore.SaveCache(path, "key", store, log);

            Assert.True(TranslationStore.TryLoadCache(
                path, "key", [talk, names, addon], log, s => s, null, out var cached));
            Assert.NotNull(cached);

            Assert.Equal(store.TextEntryCount, cached.TextEntryCount);
            Assert.Equal(store.NameEntryCount, cached.NameEntryCount);
            Assert.Equal(store.ScriptEntryCount, cached.ScriptEntryCount);
            Assert.Equal(1, cached.AmbiguousScriptKeyCount);

            // Sheet dialogue, sparse row slots, and SheetTextEntries sample.
            Assert.True(cached.TryGetDialogue("Hello there.", out var dialogue));
            Assert.Equal("你好。", dialogue);
            Assert.Contains(("Hello there.", "你好。"), cached.SheetTextEntries);

            var slot2 = new DialogueContext(new DialogueRowId(SheetName, 2, FieldName, 2));
            Assert.True(cached.TryGetDialogue("Slot two.", in slot2, out var slot2Text));
            Assert.Equal("二號槽", slot2Text);
            var emptySlot1 = new DialogueContext(new DialogueRowId(SheetName, 2, FieldName, 1));
            Assert.False(cached.TryGetDialogue("No text match.", in emptySlot1, out _));

            // Names & styles.
            Assert.True(cached.TryGetName("Mother Miounne", out var name));
            Assert.Equal("穆恩", name);
            Assert.True(cached.TryGetDialogue("I... I...", out var styled));
            Assert.Equal("我，我是……", styled);
            Assert.True(cached.TryGetStyle(styled, out var style));
            Assert.Equal((ushort)0x0223, style.ForegroundKey);

            // Addon template.
            Assert.True(cached.TryResolveAddonText(
                "Duty calls. Commence battle for\n“Inform the Cold?”\n\nLevel: 90\nItem level: 665",
                (ch, _, _, _) => ch,
                out var addonText));
            Assert.Contains("StringParameter(1)", addonText);

            // Cutscene scene id, ambiguous script candidates, and script row ids.
            Assert.True(cached.TryGetCutsceneId("A scene line.", out var scene));
            Assert.Equal(6005u, scene);

            Assert.False(cached.TryGetDialogue("You bastard!", out _));
            Assert.True(cached.TryGetDialogue("You bastard!", default, "Jullus", out var jullus));
            Assert.Equal("芝諾斯……你這個混蛋！！", jullus);

            var goodRows = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase) { [GuildhestKey] = 28 };
            Assert.True(cached.TryGetDialogue(
                GuildhestJapanese,
                new DialogueContext(ScriptKeys: [GuildhestKey], ScriptRowIds: goodRows),
                out var guildhest));
            Assert.Equal(GuildhestChinese, guildhest);

            var wrongRows = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase) { [GuildhestKey] = 29 };
            Assert.False(cached.TryGetDialogue(
                GuildhestJapanese,
                new DialogueContext(ScriptKeys: [GuildhestKey], ScriptRowIds: wrongRows),
                out _));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cache_IsIgnored_WhenFileIsMissing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sinophone-missing-{Guid.NewGuid():N}.bin");
        var log = new PluginLog(new FakePluginLog(), new Configuration(), LogCategory.Data);

        Assert.False(TranslationStore.TryLoadCache(path, "key", [], log, s => s, null, out var cached));
        Assert.Null(cached);
    }

    [Fact]
    public void Cache_SaveCache_LogsWarningAndLeavesNoTempFile_WhenDirectoryIsInvalid()
    {
        var store = BuildStore([TalkSheet((1, "Hello there."))], BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));
        var missingDir = Path.Combine(Path.GetTempPath(), $"sinophone-no-dir-{Guid.NewGuid():N}");
        var path = Path.Combine(missingDir, "Sinophone.index.bin");
        var sink = new FakePluginLog();
        var log = new PluginLog(sink, new Configuration(), LogCategory.Data);

        TranslationStore.SaveCache(path, "key", store, log);

        Assert.True(sink.Contains(Serilog.Events.LogEventLevel.Warning, "Could not save the index cache"));
        Assert.False(Directory.Exists(missingDir));
    }

    [Fact]
    public void Cache_IsIgnored_WhenTheKeyDiffers()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var store = BuildStore([descriptor], BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));
        var path = Path.Combine(Path.GetTempPath(), $"sinophone-cache-{Guid.NewGuid():N}.bin");
        var log = new PluginLog(new FakePluginLog(), new Configuration(), LogCategory.Data);

        try
        {
            TranslationStore.SaveCache(path, "old", store, log);

            Assert.False(TranslationStore.TryLoadCache(
                path, "new", [descriptor], log, s => s, null, out var cached));
            Assert.Null(cached);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cache_IsIgnored_WhenTheFileIsNotAnIndex()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var path = Path.Combine(Path.GetTempPath(), $"sinophone-cache-{Guid.NewGuid():N}.bin");
        var log = new PluginLog(new FakePluginLog(), new Configuration(), LogCategory.Data);

        try
        {
            File.WriteAllBytes(path, [1, 2, 3, 4]);

            Assert.False(TranslationStore.TryLoadCache(
                path, "key", [descriptor], log, s => s, null, out var cached));
            Assert.Null(cached);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cache_IsIgnored_WhenTheHeaderIsIntactButTheBodyIsCutShort()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var store = BuildStore([descriptor], BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));
        var path = Path.Combine(Path.GetTempPath(), $"sinophone-cache-{Guid.NewGuid():N}.bin");
        var log = new PluginLog(new FakePluginLog(), new Configuration(), LogCategory.Data);

        try
        {
            TranslationStore.SaveCache(path, "key", store, log);

            var full = File.ReadAllBytes(path);
            var header = CacheBodyOffset(full);
            Assert.True(full.Length > header, "the saved cache has no body to cut");

            File.WriteAllBytes(path, full[..header]);

            Assert.False(TranslationStore.TryLoadCache(
                path, "key", [descriptor], log, s => s, null, out var cached));
            Assert.Null(cached);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cache_IsIgnored_WhenTheBodyBytesAreOverwritten()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var store = BuildStore([descriptor], BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));
        var path = Path.Combine(Path.GetTempPath(), $"sinophone-cache-{Guid.NewGuid():N}.bin");
        var log = new PluginLog(new FakePluginLog(), new Configuration(), LogCategory.Data);

        try
        {
            TranslationStore.SaveCache(path, "key", store, log);

            var bytes = File.ReadAllBytes(path);
            var header = CacheBodyOffset(bytes);
            BitConverter.GetBytes(int.MaxValue).CopyTo(bytes, header);
            File.WriteAllBytes(path, bytes);

            Assert.False(TranslationStore.TryLoadCache(
                path, "key", [descriptor], log, s => s, null, out var cached));
            Assert.Null(cached);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cache_IsIgnored_WhenACountIsNegative()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var store = BuildStore([descriptor], BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));
        var path = Path.Combine(Path.GetTempPath(), $"sinophone-cache-{Guid.NewGuid():N}.bin");
        var log = new PluginLog(new FakePluginLog(), new Configuration(), LogCategory.Data);

        try
        {
            TranslationStore.SaveCache(path, "key", store, log);

            var bytes = File.ReadAllBytes(path);
            BitConverter.GetBytes(-1).CopyTo(bytes, CacheBodyOffset(bytes));
            File.WriteAllBytes(path, bytes);

            Assert.False(TranslationStore.TryLoadCache(
                path, "key", [descriptor], log, s => s, null, out var cached));
            Assert.Null(cached);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cache_IsIgnored_WhenTheFormatVersionIsNewer()
    {
        var descriptor = TalkSheet((1, "Hello there."));
        var store = BuildStore([descriptor], BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));
        var path = Path.Combine(Path.GetTempPath(), $"sinophone-cache-{Guid.NewGuid():N}.bin");
        var log = new PluginLog(new FakePluginLog(), new Configuration(), LogCategory.Data);

        try
        {
            TranslationStore.SaveCache(path, "key", store, log);

            var bytes = File.ReadAllBytes(path);
            var versionOffset = "SNPHIDX1".Length;
            BitConverter.GetBytes(999).CopyTo(bytes, versionOffset);
            File.WriteAllBytes(path, bytes);

            Assert.False(TranslationStore.TryLoadCache(
                path, "key", [descriptor], log, s => s, null, out var cached));
            Assert.Null(cached);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Failure Trace Integration

    [Fact]
    public void Trace_RecordsTheLayerOrder_WhenTheLineIsMissing()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));

        using var recorder = NewRecorder(out var root);
        try
        {
            var trace = recorder.Begin("talk", nameof(TranslationStoreTests), "Not in the data.");
            Assert.NotNull(trace);

            Assert.False(store.TryGetDialogue("Not in the data.", default, null, out _, trace));
            trace!.Finish(FailureOutcome.Miss, "no-translation");

            Assert.Equal(FailureOutcome.Miss, trace.Case.Outcome);
            Assert.Contains(trace.Case.Steps, step => step is { Stage: "lookup", Result: "enter" });
            Assert.Contains(trace.Case.Steps, step => step is { Stage: "text.exact", Result: "miss" });
            Assert.Contains(trace.Case.Steps, step => step is { Stage: "text.branchNeutral", Result: "miss" });
        }
        finally
        {
            recorder.Dispose();
            DeleteFolder(root);
        }
    }

    [Fact]
    public void Trace_RecordsAnExactHit()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));

        using var recorder = NewRecorder(out var root);
        try
        {
            var trace = recorder.Begin("talk", nameof(TranslationStoreTests), "Hello there.");
            Assert.NotNull(trace);

            Assert.True(store.TryGetDialogue("Hello there.", default, null, out var chinese, trace));
            trace!.Finish(FailureOutcome.Hit);

            Assert.Equal("你好。", chinese);
            Assert.Equal(FailureOutcome.Hit, trace.Case.Outcome);
            Assert.Contains(trace.Case.Steps, step => step is { Stage: "text.exact", Result: "hit" });
        }
        finally
        {
            recorder.Dispose();
            DeleteFolder(root);
        }
    }

    [Fact]
    public void Trace_RecordsARejectedScriptKey()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_CMNDEFRETAINERBELL_00544_ENTER2_ROEGADYN_FEMALE_TYPE3",
             "Madam?",
             "哼，你難道打算再派給我一些工作嗎？"));
        var store = BuildStore([], BuildArtifact("TC", scripts));

        using var recorder = NewRecorder(out var root);
        try
        {
            var context = new DialogueContext(
                ScriptKeys: ["TEXT_CMNDEFRETAINERBELL_00544_ENTER2_ROEGADYN_FEMALE_TYPE3"]);
            var trace = recorder.Begin("talk", nameof(TranslationStoreTests), "Discard the pot of metallic orange dye?");
            Assert.NotNull(trace);

            Assert.False(store.TryGetDialogue(
                "Discard the pot of metallic orange dye?", in context, null, out _, trace));
            trace!.Finish(FailureOutcome.Miss, "no-translation");

            var rejected = Assert.Single(
                trace.Case.Steps,
                step => step.Stage == "id.scriptKey" && step.Result == "rejected");
            Assert.Contains("Madam?", rejected.Detail);
        }
        finally
        {
            recorder.Dispose();
            DeleteFolder(root);
        }
    }

    [Fact]
    public void Trace_RecordsANameMiss()
    {
        var store = BuildStore(
            [NameSheet((1, "Skywatcher"))],
            BuildArtifact("TC", (NameSheetName, NameFieldName, 1, "觀星者")));

        using var recorder = NewRecorder(out var root);
        try
        {
            var trace = recorder.Begin("name", nameof(TranslationStoreTests), "Unknown Name");
            Assert.NotNull(trace);

            Assert.False(store.TryGetName("Unknown Name", out _, trace));
            trace!.Finish(FailureOutcome.Miss, "no-translation");

            Assert.Contains(trace.Case.Steps, step => step is { Stage: "name.exact", Result: "miss" });
        }
        finally
        {
            recorder.Dispose();
            DeleteFolder(root);
        }
    }

    [Fact]
    public void TalkResolve_RecordsTheTextMiss()
    {
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")));

        using var recorder = NewRecorder(out var root);
        try
        {
            var trace = recorder.Begin("talk", nameof(TalkHandler), "Not in the data.");
            Assert.NotNull(trace);

            var content = TalkHandler.Resolve(
                store,
                new Configuration { HideWhenNoTranslation = true },
                "Not in the data.",
                "Someone",
                trace: trace);

            Assert.Null(content);
            trace!.Finish(FailureOutcome.Miss, "no-translation");
            Assert.Contains(trace.Case.Steps, step => step is { Stage: "talk.text", Result: "miss" });
        }
        finally
        {
            recorder.Dispose();
            DeleteFolder(root);
        }
    }

    [Fact]
    public void ItemResolve_RecordsTheNameMiss()
    {
        var store = BuildStore(
            [NameSheet((1, "Fire Shard"))],
            BuildArtifact("TC", (NameSheetName, NameFieldName, 1, "火之碎晶")));

        using var recorder = NewRecorder(out var root);
        try
        {
            var trace = recorder.Begin("item", nameof(ItemNameHandler), "Unknown item");
            Assert.NotNull(trace);

            Assert.Null(ItemNameHandler.Resolve(store, 1, "Unknown item", trace));
            trace!.Finish(FailureOutcome.Miss, "no-translation");
            Assert.Contains(trace.Case.Steps, step => step is { Stage: "item.name", Result: "miss" });
        }
        finally
        {
            recorder.Dispose();
            DeleteFolder(root);
        }
    }

    // Audit Regression Tests (Fixes #2, #3, #14, #15)

    [Fact]
    public void TryGetDialogue_ScriptTemplate_ResolvesConditionalsPlayerNameAndDisplayConverter()
    {
        var scripts = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal)
        {
            ["TEXT_TMPL_001"] = new()
            {
                English = "Greetings, Adventurer of the guild.",
                Template = $"Greetings, {ScriptTextTemplate.Wildcard} of the guild.",
                Text = "<If(PlayerParameter(4))>大姐<Else/>小哥</If>，欢迎<Highlight>ObjectParameter(1)</Highlight>！",
            },
        };

        var store = BuildStore(
            [],
            BuildArtifact("TC", scripts),
            displayResolver: static s =>
            {
                var cleaned = MacroNormalizer.CleanForDisplay(
                    s,
                    cond => PlayerConditionEvaluator.Evaluate(cond, isFemale: true, 0, 0),
                    playerName: "Alice");
                return cleaned.Replace("欢", "歡");
            },
            playerName: static () => "Alice");

        Assert.True(store.TryGetDialogue("Greetings, Alice of the guild.", out var chinese));
        Assert.Equal("大姐，歡迎Alice！", chinese);
    }

    [Fact]
    public void Index_IndexesNameSheetsBeforeDialogue_AndResolvesTownAndWeatherPlaceNameMacros()
    {
        // Dialogue descriptor appears BEFORE PlaceName descriptor to ensure two-pass indexing populates names first.
        var talk = TalkSheet(
            (1, "Welcome to Limsa."),
            (2, "Rain in Gridania."));
        var placeNames = new FakeSheetDescriptor(
            "PlaceName",
            "Name",
            true,
            new Dictionary<uint, string[]>
            {
                [42] = ["Limsa Lominsa"],
                [99] = ["Gridania"],
            });

        var primary = BuildArtifact(
            "TC",
            (SheetName, FieldName, 1, "歡迎來到<Sheet(Town,42,0)/>。"),
            (SheetName, FieldName, 2, "<Sheet(WeatherPlaceName,99,0)/>正在下雨。"),
            ("PlaceName", "Name", 42, "利姆薩"));
        var fallback = BuildArtifact(
            "CN",
            ("PlaceName", "Name", 99, "格里達尼亞"));

        var store = BuildStore([talk, placeNames], primary, fallback);

        Assert.True(store.TryGetDialogue("Welcome to Limsa.", out var townLine));
        Assert.Equal("歡迎來到利姆薩。", townLine);

        Assert.True(store.TryGetDialogue("Rain in Gridania.", out var weatherLine));
        Assert.Equal("格里達尼亞正在下雨。", weatherLine);
    }

    [Fact]
    public void Index_PreservesSameDisplayDuplicateSpeakerTokens_BeforeAmbiguityPromotion()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_VOICEMAN_06005_001_THANCRED", "Hold!", "住手！"),
            ("TEXT_VOICEMAN_06006_001_YSHTOLA", "Hold!", "住手！"),
            ("TEXT_VOICEMAN_06007_001_URIANGER", "Hold!", "且慢！"));

        var store = BuildStore([], BuildArtifact("TC", scripts));

        Assert.False(store.TryGetDialogue("Hold!", out _));
        Assert.True(store.TryGetDialogue("Hold!", default, "Y'shtola", out var yshtola));
        Assert.Equal("住手！", yshtola);
        Assert.True(store.TryGetDialogue("Hold!", default, "Thancred", out var thancred));
        Assert.Equal("住手！", thancred);
        Assert.True(store.TryGetDialogue("Hold!", default, "Urianger", out var urianger));
        Assert.Equal("且慢！", urianger);
    }

    [Fact]
    public void Index_RecordsSceneConflictsForEnglishVariantsBranchKeys()
    {
        var scripts = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal)
        {
            ["TEXT_VOICEMAN_06005_001"] = new()
            {
                English = "Hello, sir.",
                EnglishVariants = ["Hello, sir.", "Hello, madam."],
                Text = "你好。",
            },
            ["TEXT_VOICEMAN_07012_001"] = new()
            {
                English = "Goodbye, sir.",
                EnglishVariants = ["Goodbye, sir.", "Hello, madam."],
                Text = "再見。",
            },
        };

        var store = BuildStore([], BuildArtifact("TC", scripts));

        Assert.True(store.TryGetCutsceneId("Hello, sir.", out var scene1));
        Assert.Equal(6005u, scene1);
        Assert.True(store.TryGetCutsceneId("Goodbye, sir.", out var scene2));
        Assert.Equal(7012u, scene2);
        // The shared branch variant appears in two different scenes and must not return a single scene id.
        Assert.False(store.TryGetCutsceneId("Hello, madam.", out _));
    }

    [Fact]
    public void Index_ConvertsScriptSpeakerAliasesThroughIndexResolver()
    {
        var scripts = ScriptsWithKeys(
            ("TEXT_RADIO_001", "(-Radio-)Hello.", "(-广播-)你好。"));

        var store = BuildStore(
            [],
            BuildArtifact("CN", scripts),
            variant: ChineseVariant.Simplified,
            indexResolver: static s => s.Replace("广", "廣"));

        Assert.True(store.TryGetName("Radio", out var globalAlias));
        Assert.Equal("廣播", globalAlias);

        Assert.True(store.TryGetLineSpeakerAlias("Hello.", out var englishAlias, out var lineAlias));
        Assert.Equal("Radio", englishAlias);
        Assert.Equal("廣播", lineAlias);
    }

    // Helpers

    private const string GuildhestKey = "TEXT_CMNBHTENTERLV020ST0003_00013_BEHEST_TALK_00";
    private const string GuildhestSheet = "custom/000/CmnBhtEnterLv020St0003_00013";
    private const string GuildhestEnglish =
        "Guildhests are similar to guildleves in that clients in need of assistance petition the Adventurers' Guild.";
    private const string GuildhestJapanese =
        "「ギルドオーダー」とは、冒険者ギルドが発行する\nパーティ向けの特殊任務のことです。";
    private const string GuildhestChinese = "“行会令”指的是冒险者行会发行的\n面向小队的特殊任务。";

    private static DialogueContext Context()
        => new(new DialogueRowId(SheetName, 1, FieldName));

    private static (TranslationStore Store, FakePluginLog Log) BuildWithLog(Configuration configuration)
    {
        var log = new FakePluginLog();
        var store = BuildStore(
            [TalkSheet((1, "Hello there."))],
            BuildArtifact("TC", (SheetName, FieldName, 1, "你好。")),
            log: log,
            configuration: configuration);

        return (store, log);
    }

    private static TranslationStore BuildStore(
        IReadOnlyList<ISheetDescriptor> descriptors,
        TranslationArtifact primary,
        TranslationArtifact? fallback = null,
        ChineseVariant variant = ChineseVariant.Traditional,
        IPluginLog? log = null,
        Func<string, string>? displayResolver = null,
        Func<string?>? playerName = null,
        Configuration? configuration = null,
        Func<string, string>? indexResolver = null)
    {
        var parsed = new ParsedArtifacts(variant, primary, fallback);
        var store = TranslationStore.Build(
            parsed,
            descriptors,
            variant,
            log ?? new FakePluginLog(),
            displayResolver,
            playerName,
            configuration,
            indexResolver);

        Assert.NotNull(store);
        return store!;
    }

    private static TranslationArtifact BuildArtifact(
        string language,
        params (string Sheet, string Field, uint RowId, string Value)[] rows)
        => BuildArtifact(language, null, rows);

    private static TranslationArtifact BuildArtifact(
        string language,
        Dictionary<string, ScriptEntry>? scripts,
        params (string Sheet, string Field, uint RowId, string Value)[] rows)
        => BuildArtifactWithSlots(
            language,
            scripts,
            rows.Select(r => (r.Sheet, r.Field, r.RowId, new[] { r.Value })).ToArray());

    private static TranslationArtifact BuildArtifactWithSlots(
        string language,
        params (string Sheet, string Field, uint RowId, string[] Values)[] rows)
        => BuildArtifactWithSlots(language, null, rows);

    private static TranslationArtifact BuildArtifactWithSlots(
        string language,
        Dictionary<string, ScriptEntry>? scripts,
        params (string Sheet, string Field, uint RowId, string[] Values)[] rows)
    {
        var artifact = new TranslationArtifact
        {
            FormatVersion = 1,
            Language = language,
            GeneratedAt = "test",
            GameVersion = "test",
            Scripts = scripts ?? new Dictionary<string, ScriptEntry>(StringComparer.Ordinal),
        };

        foreach (var (sheet, field, rowId, values) in rows)
        {
            if (!artifact.Sheets.TryGetValue(sheet, out var sheetRows))
            {
                sheetRows = new Dictionary<string, Dictionary<string, string[]>>(StringComparer.Ordinal);
                artifact.Sheets[sheet] = sheetRows;
            }

            var rowKey = rowId.ToString();
            if (!sheetRows.TryGetValue(rowKey, out var fields))
            {
                fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
                sheetRows[rowKey] = fields;
            }

            fields[field] = values;
        }

        return artifact;
    }

    private static int CacheBodyOffset(byte[] file)
    {
        const int magicAndVersion = 12;

        var length = 0;
        var shift = 0;
        var i = magicAndVersion;

        for (; ; i++)
        {
            length |= (file[i] & 0x7F) << shift;

            if ((file[i] & 0x80) == 0)
                break;

            shift += 7;
        }

        var afterKey = i + 1 + length;
        return afterKey + 4 + 1 + 4;
    }

    private static FakeSheetDescriptor TalkSheet(params (uint RowId, string Text)[] rows)
        => new(SheetName, FieldName, false,
            rows.ToDictionary(r => r.RowId, r => new[] { r.Text }));

    private static FakeSheetDescriptor NameSheet(params (uint RowId, string Text)[] rows)
        => new(NameSheetName, NameFieldName, true,
            rows.ToDictionary(r => r.RowId, r => new[] { r.Text }));

    private static Func<ChineseVariant, Stream?> GzipArtifacts(string? cnJson, string? tcJson)
        => variant => variant switch
        {
            ChineseVariant.Simplified when cnJson is not null => ArtifactTestBuilder.ToGzipStream(cnJson),
            ChineseVariant.Traditional when tcJson is not null => ArtifactTestBuilder.ToGzipStream(tcJson),
            _ => null,
        };

    private static string ArtifactJson(string language, params (string Sheet, string Field, uint RowId, string Value)[] rows)
        => JsonSerializer.Serialize(BuildArtifact(language, rows));

    private static Dictionary<string, ScriptEntry> Scripts(params (string English, string Text)[] entries)
    {
        var result = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal);

        for (var i = 0; i < entries.Length; i++)
            result[$"TEXT_TEST_{i:000}_1"] = new ScriptEntry { English = entries[i].English, Text = entries[i].Text };

        return result;
    }

    private static Dictionary<string, ScriptEntry> ScriptsWithKeys(
        params (string Key, string English, string Text)[] entries)
    {
        var result = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal);

        foreach (var (key, english, text) in entries)
            result[key] = new ScriptEntry { English = english, Text = text };

        return result;
    }

    private static Dictionary<string, ScriptEntry> ScriptsWithRows(
        params (string Key, string Sheet, uint RowId, string English, string Text)[] entries)
    {
        var result = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal);

        foreach (var (key, sheet, rowId, english, text) in entries)
            result[key] = new ScriptEntry { Sheet = sheet, RowId = rowId, English = english, Text = text };

        return result;
    }

    private static Dictionary<string, ScriptEntry> GuildhestScripts()
        => ScriptsWithRows((GuildhestKey, GuildhestSheet, 28, GuildhestEnglish, GuildhestChinese));

    private static Dictionary<string, ScriptEntry> DuplicateScripts()
        => ScriptsWithKeys(
            ("TEXT_VOICEMAN_05004_004230_THANCRED", "You bastard!", "愛梅特賽爾克……你！"),
            ("TEXT_VOICEMAN_06005_000910_JULLUS", "You bastard!", "芝諾斯……你這個混蛋！！"),
            ("TEXT_JOBPLD650_02573_ALDIS_000_052", "You bastard!", "你說什麼！"));

    [Fact]
    public void IndexSheets_EnpcResidentTitleAndTreasureAndTalkSheetsResolveWithoutClobberingEnpcRowIds()
    {
        var enpcSingular = new FakeSheetDescriptor("ENpcResident", "Singular", true, new Dictionary<uint, string[]>
        {
            [1001] = ["Alphinaud"],
            [1002] = [""],
        });
        var enpcTitle = new FakeSheetDescriptor("ENpcResident", "Title", true, new Dictionary<uint, string[]>
        {
            [1001] = ["Scion of the Seventh Dawn"],
            [1002] = ["Material Supplier"],
        });
        var treasure = new FakeSheetDescriptor("Treasure", "Unknown0", true, new Dictionary<uint, string[]>
        {
            [50] = ["Treasure Coffer"],
        });
        var animaPrologue = new FakeSheetDescriptor("AnimaWeapon5SpiritTalkParam", "Prologue", false, new Dictionary<uint, string[]>
        {
            [1] = ["The spirit stirs within."],
        });
        var fateEvent = new FakeSheetDescriptor("FateEvent", "Text", false, new Dictionary<uint, string[]>
        {
            [3] = ["Defend the caravan!", "The bandits retreat!"],
        });

        var artifact = new TranslationArtifact
        {
            Language = "TC",
            Sheets = new(StringComparer.Ordinal)
            {
                ["ENpcResident"] = new()
                {
                    ["1001"] = new() { ["Singular"] = ["阿爾菲諾"], ["Title"] = ["拂曉血盟"] },
                    ["1002"] = new() { ["Title"] = ["素材商"] },
                },
                ["Treasure"] = new()
                {
                    ["50"] = new() { ["Unknown0"] = ["寶箱"] },
                },
                ["AnimaWeapon5SpiritTalkParam"] = new()
                {
                    ["1"] = new() { ["Prologue"] = ["精靈在其中蠢動。"] },
                },
                ["FateEvent"] = new()
                {
                    ["3"] = new() { ["Text"] = ["保護商隊！", "盜賊撤退了！"] },
                },
            },
        };

        var store = BuildStore(
            [enpcSingular, enpcTitle, treasure, animaPrologue, fateEvent],
            artifact);

        // ENpcResident.Singular row lookup stays intact; empty Singular row 1002 is NOT hijacked by Title.
        Assert.True(store.TryGetNameById("ENpcResident", 1001, out var npcName));
        Assert.Equal("阿爾菲諾", npcName);
        Assert.False(store.TryGetNameById("ENpcResident", 1002, out _));
        Assert.True(store.TryGetEnglishSpeakerName("阿爾菲諾", out var enSpeaker));
        Assert.Equal("Alphinaud", enSpeaker);

        // ENpcResident.Title resolves via TryGetName and under its dedicated ENpcResident.Title key.
        Assert.True(store.TryGetName("Material Supplier", out var titleCn));
        Assert.Equal("素材商", titleCn);
        Assert.True(store.TryGetNameById("ENpcResident.Title", 1002, out var titleById));
        Assert.Equal("素材商", titleById);

        // Treasure resolves by ID and by text.
        Assert.True(store.TryGetNameById("Treasure", 50, out var treasureById));
        Assert.Equal("寶箱", treasureById);
        Assert.True(store.TryGetName("Treasure Coffer", out var treasureByText));
        Assert.Equal("寶箱", treasureByText);

        // New Talk sheets resolve by dialogue text and by row ID.
        Assert.True(store.TryGetDialogue("The spirit stirs within.", out var animaCn));
        Assert.Equal("精靈在其中蠢動。", animaCn);
        Assert.True(store.TryGetDialogue("The bandits retreat!", out var fateCn));
        Assert.Equal("盜賊撤退了！", fateCn);
    }

    [Fact]
    public void TryGetDialogue_ByRowId_PreservesRuntimeParametersForErrorAndLobbySheets()
    {
        var errorSheet = new FakeSheetDescriptor("Error", "Text", false, new Dictionary<uint, string[]>
        {
            [10] = ["Unable to execute action."],
        });
        var lobbySheet = new FakeSheetDescriptor("Lobby", "Text", false, new Dictionary<uint, string[]>
        {
            [20] = ["Entering world."],
        });
        var artifact = BuildArtifact(
            "TC",
            ("Error", "Text", 10, "無法執行。錯誤碼：IntegerParameter(1)。"),
            ("Lobby", "Text", 20, "正在登入世界：StringParameter(1)。"));

        var store = BuildStore([errorSheet, lobbySheet], artifact);

        var errorContext = new DialogueContext(new DialogueRowId("Error", 10, "Text"));
        Assert.True(store.TryGetDialogue("Unable to execute action.", in errorContext, out var errorCn));
        Assert.Contains("IntegerParameter(1)", errorCn);

        var lobbyContext = new DialogueContext(new DialogueRowId("Lobby", 20, "Text"));
        Assert.True(store.TryGetDialogue("Entering world.", in lobbyContext, out var lobbyCn));
        Assert.Contains("StringParameter(1)", lobbyCn);
    }

    [Fact]
    public void Index_DefersConditionalSpeakerAlias_AndResolvesDynamicallyPerLookup()
    {
        var isFemale = false;
        var scripts = ScriptsWithKeys(
            ("TEXT_ALIAS_COND_001", "(-Title-)Hello.", "(-<If(PlayerParameter(4))>女稱呼<Else/>男稱呼</If>-)你好。"));

        var store = BuildStore(
            [],
            BuildArtifact("TC", scripts),
            displayResolver: s => MacroNormalizer.CleanForDisplay(
                s,
                cond => PlayerConditionEvaluator.Evaluate(cond, isFemale, 0, 0)),
            indexResolver: s => s.Contains("If(", StringComparison.Ordinal)
                ? throw new InvalidOperationException("Conditional alias must not resolve eagerly at index time.")
                : s);

        Assert.True(store.TryGetLineSpeakerAlias("Hello.", out var englishAlias, out var maleLineAlias));
        Assert.Equal("Title", englishAlias);
        Assert.Equal("男稱呼", maleLineAlias);
        Assert.True(store.TryGetName("Title", out var maleGlobalAlias));
        Assert.Equal("男稱呼", maleGlobalAlias);

        isFemale = true;
        Assert.True(store.TryGetLineSpeakerAlias("Hello.", out _, out var femaleLineAlias));
        Assert.Equal("女稱呼", femaleLineAlias);
        Assert.True(store.TryGetName("Title", out var femaleGlobalAlias));
        Assert.Equal("女稱呼", femaleGlobalAlias);
    }

    [Fact]
    public void TrySelectRowSlot_LogsNoPlayerNameOnlyWhenPlayerNameIsEmpty()
    {
        var rowDescriptor = new FakeSheetDescriptor(
            SheetName,
            FieldName,
            isNameSheet: false,
            new Dictionary<uint, string[]> { [7] = ["Hello there.", "Goodbye."] });
        var artifact = new TranslationArtifact
        {
            Language = "TC",
            Sheets =
            {
                [SheetName] = new()
                {
                    ["7"] = new() { [FieldName] = ["你好。", "再見。"] },
                },
            },
        };
        var context = new DialogueContext(new DialogueRowId(SheetName, 7, FieldName));

        var withNameLog = new FakePluginLog();
        var storeWithName = BuildStore([rowDescriptor], artifact, playerName: () => "Alice Rivers", log: withNameLog);
        Assert.True(storeWithName.TryGetDialogue("Hello there.", in context, out _));
        Assert.DoesNotContain(withNameLog.Entries, e => e.Message.Contains("no player name", StringComparison.Ordinal));

        var withoutNameLog = new FakePluginLog();
        var storeWithoutName = BuildStore([rowDescriptor], artifact, playerName: () => "   ", log: withoutNameLog);
        Assert.True(storeWithoutName.TryGetDialogue("Hello there.", in context, out _));
        Assert.Contains(withoutNameLog.Entries, e => e.Message.Contains("no player name", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("冒険者の皆さA今日は", "冒険者の皆さB明日は", true)]
    [InlineData("冒険者の皆AA今日は", "冒険者の皆BB明日は", false)]
    [InlineData("今日はA冒険者の皆さ", "明日はB冒険者の皆さ", true)]
    [InlineData("今日はAA冒険者の皆", "明日はBB冒険者の皆", false)]
    [InlineData("Hello friend, welcome", "Hello friend! goodbye", true)]
    [InlineData("Hello frien, welcome", "Hello frien! goodbye", false)]
    [InlineData("beginXood morning!", "startYood morning!", true)]
    [InlineData("beginXod morning!", "startYod morning!", false)]
    [InlineData("Hello!冒険者", "Hello!abcdef", false)]
    public void IsCloseEnough_UsesSixCharThresholdForCjkAndTwelveForLatin(string a, string b, bool expected)
        => Assert.Equal(expected, TranslationStore.IsCloseEnough(a, b));

    private static FailureRecorder NewRecorder(out string root)
    {
        root = Path.Combine(Path.GetTempPath(), "sinophone-trace-" + Guid.NewGuid().ToString("N"));
        return new FailureRecorder(
            root,
            new FailureBuildInfo("test", "tc", "7.4", "en", TranslationStore.IndexFormatVersion));
    }

    private static void DeleteFolder(string root)
    {
        try
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
