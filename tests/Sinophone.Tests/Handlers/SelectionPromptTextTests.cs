using System.IO.Compression;
using System.Text;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.Text.Evaluator;
using Dalamud.Plugin.Services;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public class SelectionPromptTextTests
{
    [Fact]
    public void TryTranslate_UsesDialogueLookup_WhenTextMatches()
    {
        var store = LoadStore("""
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test",
             "Sheets":{"Addon":{"3":{"Text":["是"]},"4":{"Text":["否"]}}}}
            """);

        Assert.True(SelectionPromptText.TryTranslate(store, "Yes.", out var chinese));
        Assert.Equal("是", chinese);
    }

    [Fact]
    public void TryTranslate_TriesShortLabelWithPeriod_WhenButtonOmitsIt()
    {
        var store = LoadStore("""
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test",
             "Sheets":{"Addon":{"3":{"Text":["是"]},"4":{"Text":["否"]}}}}
            """);

        Assert.True(SelectionPromptText.TryTranslate(store, "Yes", out var chinese));
        Assert.Equal("是", chinese);
    }

    [Fact]
    public void TryTranslate_TrimsTrailingPunctuation_WhenStoredTextHasNone()
    {
        var store = LoadStore("""
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test",
             "Sheets":{"Addon":{"1":{"Text":["確定"]}}}}
            """);

        Assert.True(SelectionPromptText.TryTranslate(store, "OK.", out var chinese));
        Assert.Equal("確定", chinese);
    }

    [Fact]
    public void DialogCutscene_NamesTheScene_FromAnUnambiguousOption()
    {
        // One option is unique to cutscene 6006. The other is shared, so the scene from the
        // first option has to pick the right line for the second.
        var json = """
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test",
             "Sheets":{},"Scripts":{
               "TEXT_VOICEMAN_06006_A6_000_001_NONE_VOICE":{"English":"Meteion...","Text":"梅蒂恩！"},
               "TEXT_VOICEMAN_06006_A6_000_002_NONE_VOICE":{"English":"It's her...the bringer of despair.","Text":"她就是絕望的載體"},
               "TEXT_VOICEMAN_06004_006510_HERMES":{"English":"Meteion...","Text":"梅蒂恩……我……"},
               "TEXT_VOICEMAN_06004_006520_HERMES":{"English":"Unique to 6004.","Text":"場景6004專屬。"},
               "TEXT_AKTKMF102_04440_GRAHATIA_000_049":{"English":"Meteion...","Text":"梅蒂恩……"}}}
            """;

        var store = TranslationStore.Load(
            [], ChineseVariant.Traditional, false, _ => ArtifactTestBuilder.ToGzipStream(json), new FakePluginLog());
        Assert.NotNull(store);

        var scene = SelectionPromptText.DialogCutscene(
            store, ["Meteion...", "It's her...the bringer of despair."]);

        Assert.Equal(6006u, scene);
        Assert.True(SelectionPromptText.TryTranslate(
            store, "Meteion...", new DialogueContext(CutsceneId: scene), out var chinese));
        Assert.Equal("梅蒂恩！", chinese);

        // Conflicting scenes across two options must fail open to 0.
        Assert.Equal(0u, SelectionPromptText.DialogCutscene(
            store, ["It's her...the bringer of despair.", "Unique to 6004."]));

        // Options naming no unambiguous scene return 0.
        Assert.Equal(0u, SelectionPromptText.DialogCutscene(
            store, ["Meteion...", "Unknown option"]));
    }

    [Fact]
    public void TryTranslate_AppliesConversionAndHandlesParameterizedIdAndLengthGuard()
    {
        var artifact = new TranslationArtifact
        {
            Language = "CN",
            GameVersion = "7.4",
            Sheets = new()
            {
                ["Addon"] = new()
                {
                    ["100"] = new() { ["Text"] = ["确定要支付<Format(IntegerParameter(1),FF022C)/>金币吗？"] },
                    ["101"] = new() { ["Text"] = ["镶有<Value>IntegerParameter(1)</Value>颗魔晶石"] },
                    ["102"] = new() { ["Text"] = ["简短提示"] },
                    ["103"] = new() { ["Text"] = ["超过十六个字符的长提示"] },
                },
            },
            AddonTemplates = new()
            {
                ["101"] = "镶有<num(lnum1)>颗魔晶石",
            },
        };

        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Simplified, artifact, null),
            [
                new FakeSheetDescriptor("Addon", "Text", false, new Dictionary<uint, string[]>
                {
                    [100] = ["Pay 0 gil?"],
                    [101] = ["One materia affixed"],
                    [102] = ["Short prompt."],
                    [103] = ["Seventeen chars!."],
                }),
            ],
            ChineseVariant.Simplified,
            new FakePluginLog());
        Assert.NotNull(store);

        // 1. Parameterized Addon row resolved via context.Row applies OpenCC conversion.
        var byRowCtx = new DialogueContext(new DialogueRowId("Addon", 100, "Text", 0));
        Assert.True(SelectionPromptText.TryTranslate(
            store!,
            "Pay 2,500 gil?",
            byRowCtx,
            evaluator: null,
            out var byRowTc,
            conversion: ChineseConversion.SimplifiedToTraditional));
        Assert.Equal("確定要支付2,500金幣嗎？", byRowTc);

        // 2. Parameterized text path (ResolveAddonText) and trimmed retry both apply OpenCC conversion.
        Assert.True(SelectionPromptText.TryTranslate(
            store!,
            "One materia affixed",
            default,
            evaluator: null,
            out var resolvedTc,
            conversion: ChineseConversion.SimplifiedToTraditional));
        Assert.Equal("鑲有1顆魔晶石", resolvedTc);

        Assert.True(SelectionPromptText.TryTranslate(
            store!,
            "One materia affixed.",
            default,
            evaluator: null,
            out var trimmedTc,
            conversion: ChineseConversion.SimplifiedToTraditional));
        Assert.Equal("鑲有1顆魔晶石", trimmedTc);

        // 3. EvaluateAddonTemplate path applies OpenCC conversion to evaluated output.
        var evaluator = new ConstantSeStringEvaluator("确定使用金币");
        var paramDescriptor = new ParameterizedAddonDescriptor(
            101, "Exchange 5 gil", "Exchange " + ScriptTextTemplate.Wildcard + " gil", [1]);
        var evalStore = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Simplified, artifact, null),
            [paramDescriptor],
            ChineseVariant.Simplified,
            new FakePluginLog());
        Assert.NotNull(evalStore);
        Assert.True(SelectionPromptText.TryTranslate(
            evalStore!,
            "Exchange 7 gil",
            default,
            evaluator,
            out var evaluatedTc,
            conversion: ChineseConversion.SimplifiedToTraditional));
        Assert.Equal("確定使用金幣", evaluatedTc);

        // 4. Period-append retry triggers for <= 16 chars ("Short prompt") but NOT for > 16 chars ("Seventeen chars!").
        Assert.True(SelectionPromptText.TryTranslate(store!, "Short prompt", out var shortHit));
        Assert.Equal("简短提示", shortHit);
        Assert.Equal(17, "Seventeen chars!.".Length);
        Assert.False(SelectionPromptText.TryTranslate(store!, "Seventeen chars!!", out _));
        Assert.Equal(16, "Seventeen chars!".Length);
        Assert.True(SelectionPromptText.TryTranslate(store!, "Seventeen chars!", out var boundaryHit));
        Assert.Equal("超过十六个字符的长提示", boundaryHit);
        // 17-char text without trailing period must NOT try appending '.'.
        var longStore = LoadStore("""
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test",
             "Sheets":{"Addon":{"6":{"Text":["十七字提示"]}}}}
            """);
        Assert.False(SelectionPromptText.TryTranslate(longStore, "Seventeen letters", out _));
    }

    [Fact]
    public void TryTranslate_TrimRetryKeepsTheCutscene()
    {
        // Two scenes share "Meteion". The live option carries a trailing period, so only the trim
        // retry can answer it, and that retry must still see the scene.
        var json = """
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test",
             "Sheets":{},"Scripts":{
               "TEXT_VOICEMAN_06006_A6_000_001_NONE_VOICE":{"English":"Meteion","Text":"梅蒂恩！"},
               "TEXT_VOICEMAN_06004_006510_HERMES":{"English":"Meteion","Text":"梅蒂恩……我……"}}}
            """;

        var store = TranslationStore.Load(
            [], ChineseVariant.Traditional, false, _ => ArtifactTestBuilder.ToGzipStream(json), new FakePluginLog());
        Assert.NotNull(store);

        Assert.True(SelectionPromptText.TryTranslate(
            store, "Meteion...", new DialogueContext(CutsceneId: 6006), out var chinese));
        Assert.Equal("梅蒂恩！", chinese);

        Assert.False(SelectionPromptText.TryTranslate(store, "Meteion...", out _));
    }

    [Fact]
    public void ResolveAddonText_FillsItemNameAndAmountForTheMultipleItemPrompt()
    {
        // Addon row 11194. The English client draws the amount and the item name
        // with separate macros, so the template captures both.
        var descriptors = new ISheetDescriptor[]
        {
            new FakeSheetDescriptor("Item", "Name", true, new Dictionary<uint, string[]>
            {
                [1] = ["MGC"],
            }),
        };

        var json = """
            {"FormatVersion":1,"Language":"CN","GeneratedAt":"test","GameVersion":"test",
             "Sheets":{"Item":{"1":{"Name":["金碟点"]}}}}
            """;

        var store = TranslationStore.Load(
            descriptors,
            ChineseVariant.Simplified,
            false,
            _ => ArtifactTestBuilder.ToGzipStream(json),
            new FakePluginLog());
        Assert.NotNull(store);

        var resolved = SelectionPromptText.ResolveAddonText(
            "确定要用<Sheet(Item,IntegerParameter(1),0)/>×<Format(IntegerParameter(2),FF022C)/>，\r\n换取以下道具吗？",
            "Exchange 1,820 MGC for the following item?",
            ["1,820", "MGC"], store, [2, -1]);

        Assert.Equal("确定要用金碟点×1,820，\n换取以下道具吗？", resolved);
    }

    [Fact]
    public void TryTranslate_LeavesUnknownTextAlone()
    {
        var store = LoadStore("""
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test",
             "Sheets":{"Addon":{"3":{"Text":["是"]}}}}
            """);

        Assert.False(SelectionPromptText.TryTranslate(store, "A line that is not in the sheet.", out var chinese));
        Assert.Empty(chinese);
    }

    [Fact]
    public void ResolveAddonText_FillsThePriceOfAPaymentPrompt()
    {
        // A script line found by its text has no captures, so the price comes from the English.
        const string chinese = "確定要支付<Format(IntegerParameter(1),FF022C)/>Gil嗎？";

        var resolved = SelectionPromptText.ResolveAddonText(chinese, "Pay 2,000 gil?");

        Assert.Equal("確定要支付2,000Gil嗎？", resolved);
    }

    [Fact]
    public void ResolveAddonText_LeavesThePromptEnglish_WhenThePriceIsMissing()
    {
        const string chinese = "確定要支付<Format(IntegerParameter(1),FF022C)/>Gil嗎？";

        Assert.Empty(SelectionPromptText.ResolveAddonText(chinese, "Pay gil?"));
    }

    [Fact]
    public void ResolveAddonText_FillsQuestNameAndLevels()
    {
        const string chinese =
            "要开始“<Highlight>StringParameter(1)</Highlight>”的战斗吗？\n\n" +
            "※此任务是等级同步任务，\n\u3000超过上限时会自动调整为：\n" +
            "\u3000\uE0BC等级：<Sheet(QuestBattle,IntegerParameter(2),3)/>" +
            "<If(GreaterThan(IntegerParameter(3),0))>\n" +
            "\u3000\uE0BD品级：<Value>IntegerParameter(3)</Value><Else/></If>";
        const string live =
            "Duty calls. Commence battle for\n“Inform the Cold?”\n\n" +
            "**※Level sync is in effect.** If you are above the maximum allowed level, " +
            "it will be synced as follows:\n\n\uE0BC Level: 90\n\uE0BD Item level: 665**";

        var resolved = SelectionPromptText.ResolveAddonText(chinese, live);

        Assert.Contains("Inform the Cold?", resolved);
        Assert.Contains("等级：90", resolved);
        Assert.Contains("品级：665", resolved);
        Assert.DoesNotContain("StringParameter", resolved);
        Assert.DoesNotContain("IntegerParameter", resolved);
    }

    [Fact]
    public void ResolveAddonText_ReturnsEmpty_WhenParameterIsStillMissing()
    {
        const string chinese = "「」×IntegerParameter(2)需要提交軍票。";

        Assert.Empty(SelectionPromptText.ResolveAddonText(chinese, "Exchange 430 MGC for the following item?"));
    }

    [Fact]
    public void ResolveAddonText_FillsItemNamesAcrossLineBreaks()
    {
        var itemDescriptor = new FakeSheetDescriptor("Item", "Name", true,
            new Dictionary<uint, string[]>
            {
                [7764] = ["bag of grade 3 Thanalan topsoil"],
                [15855] = ["bag of voidrake seeds"],
            });
        var store = TranslationStore.Load(
            [itemDescriptor],
            ChineseVariant.Simplified,
            false,
            _ => ArtifactTestBuilder.ToGzipStream("""
                {"FormatVersion":1,"Language":"CN","GeneratedAt":"test","GameVersion":"test",
                 "Sheets":{"Item":{"7764":{"Name":["萨纳兰土壤G3"]},"15855":{"Name":["虚空蔓种子"]}}}}
                """),
            new FakePluginLog());

        const string chinese =
            "确定要将<Sheet(Item,IntegerParameter(2),0)/>种植在<Sheet(Item,IntegerParameter(1),0)/>中吗？";
        const string live =
            "Prepare the bed with a bag of grade 3 Thanalan \ntopsoil and a bag of voidrake seeds?";

        var resolved = SelectionPromptText.ResolveAddonText(
            chinese,
            live,
            captures: ["a bag of grade 3 Thanalan \ntopsoil", "a bag of voidrake seeds"],
            store: store);

        Assert.Equal("确定要将虚空蔓种子种植在萨纳兰土壤G3中吗？", resolved);
    }

    [Fact]
    public void ResolveAddonText_FillsFormattedValueFromCapture()
    {
        // Addon row 2379. The game draws the gil amount inside the Format macro,
        // so the value has to replace the whole tag, not just its expression.
        const string chinese = "金币管理　[现保管金币：<Format(IntegerParameter(1),FF022C)/>]";
        const string live = "Entrust or withdraw gil. (Gil entrusted: 1,234)";

        var resolved = SelectionPromptText.ResolveAddonText(
            chinese, live, ["1,234"], parameterIndices: [1]);

        Assert.Equal("金币管理　[现保管金币：1,234]", resolved);
    }

    [Fact]
    public void ResolveAddonText_FillsFormattedValueFromNumbers_WhenNoCapture()
    {
        var resolved = SelectionPromptText.ResolveAddonText(
            "所持Gil：<Format(IntegerParameter(1),FF022C)/>", "Current Gil: 42");

        Assert.Equal("所持Gil：42", resolved);
    }

    [Fact]
    public void ResolveAddonText_ReturnsEmpty_WhenFormattedValueIsMissing()
    {
        Assert.Empty(SelectionPromptText.ResolveAddonText(
            "<Format(IntegerParameter(2),FF022C)/>", "No values here."));
    }

    [Fact]
    public void ResolveAddonText_FillsDateAndClockFromLiveLine()
    {
        // Addon row 2384. The SetTime macro fills the date and clock values but
        // draws nothing, so the values have to come from the English line.
        var resolved = SelectionPromptText.ResolveAddonText(
            VenturePrompt, "View venture report. (Complete on 8/27 8:00)",
            now: new DateTime(2026, 8, 20));

        Assert.Equal("查看雇员探险情况　[～2026/8/27 8:00]", resolved);
    }

    [Fact]
    public void ResolveAddonText_ReadsDayFirstDate()
    {
        var resolved = SelectionPromptText.ResolveAddonText(
            VenturePrompt, "View venture report. (Complete on 27/8 8:00)",
            now: new DateTime(2026, 8, 20));

        Assert.Equal("查看雇员探险情况　[～2026/8/27 8:00]", resolved);
    }

    [Fact]
    public void ResolveAddonText_UsesNextYear_WhenTheDateHasPassed()
    {
        var resolved = SelectionPromptText.ResolveAddonText(
            VenturePrompt, "View venture report. (Complete on 8/27 8:00)",
            now: new DateTime(2026, 11, 7));

        Assert.Equal("查看雇员探险情况　[～2027/8/27 8:00]", resolved);
    }

    [Fact]
    public void ResolveAddonText_ReadsAfternoonClock()
    {
        const string chinese =
            "<Time(IntegerParameter(1))/><Value>TopLevelParameter(218)</Value>:" +
            "<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>";

        Assert.Equal("20:00", SelectionPromptText.ResolveAddonText(chinese, "8:00 p.m."));
    }

    [Fact]
    public void ResolveAddonText_ReturnsEmpty_WhenTheDateIsMissing()
    {
        Assert.Empty(SelectionPromptText.ResolveAddonText(VenturePrompt, "View venture report."));
    }

    [Fact]
    public void ResolveAddonText_FillsSheetNameFromTheEnglishLine()
    {
        // Addon row 2390. The row names the retainer's class through the ClassJob
        // sheet, and the English line shows the name the game drew.
        var store = LoadStore("""
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test",
             "Sheets":{"Addon":{"5":{"Text":["刻木匠"]}}}}
            """);

        var resolved = SelectionPromptText.ResolveAddonText(
            "设置雇员职业　[<Value>IntegerParameter(2)</Value>级<Sheet(ClassJob,IntegerParameter(1),0)/>]",
            "Reset retainer class. (Carpenter: Lv. 50)",
            ["Carpenter", "50"], store, [-1, 2]);

        Assert.Equal("设置雇员职业　[50级刻木匠]", resolved);
    }

    [Fact]
    public void ResolveAddonText_ReturnsEmpty_WhenTheSheetNameIsUnknown()
    {
        var store = LoadStore("""
            {"FormatVersion":1,"Language":"TC","GeneratedAt":"test","GameVersion":"test",
             "Sheets":{"Addon":{"3":{"Text":["是"]}}}}
            """);

        Assert.Empty(SelectionPromptText.ResolveAddonText(
            "设置雇员职业　[<Value>IntegerParameter(2)</Value>级<Sheet(ClassJob,IntegerParameter(1),0)/>]",
            "Reset retainer class. (Carpenter: Lv. 50)",
            ["Carpenter", "50"], store, [-1, 2]));
    }

    [Fact]
    public void FitPromptLines_JoinsTheLines_WhenTheJoinedLineFitsTheEnglishBox()
    {
        // Addon row 11194. The English prompt is one line, so the dialog is laid out
        // for one line and the Chinese break would push the second line over the icon.
        var fitted = SelectionPromptText.FitPromptLines(
            "Exchange 1,820 MGC for the following item?",
            "確定要用金碟點×1,820，\n換取以下道具嗎？",
            344,
            18,
            _ => ((ushort)330, (ushort)18));

        Assert.Equal("確定要用金碟點×1,820，換取以下道具嗎？", fitted);
    }

    [Fact]
    public void FitPromptLines_JoinsTheLines_WhenTheTextUsesACarriageReturn()
    {
        var fitted = SelectionPromptText.FitPromptLines(
            "Exchange 1,820 MGC for the following item?",
            "確定要用金碟點×1,820，\r\n換取以下道具嗎？",
            344,
            18,
            _ => ((ushort)330, (ushort)18));

        Assert.Equal("確定要用金碟點×1,820，換取以下道具嗎？", fitted);
    }

    [Fact]
    public void FitPromptLines_KeepsTheLines_WhenTheJoinedLineIsWiderThanTheBox()
    {
        var chinese = "確定要用金碟點×1,820，\n換取以下道具嗎？";

        var fitted = SelectionPromptText.FitPromptLines(
            "Exchange 1,820 MGC for the following item?",
            chinese,
            344,
            18,
            _ => ((ushort)400, (ushort)18));

        Assert.Equal(chinese, fitted);
    }

    [Fact]
    public void FitPromptLines_KeepsTheLines_WhenTheJoinedLineWouldWrap()
    {
        var chinese = "確定要用金碟點×1,820，\n換取以下道具嗎？";

        var fitted = SelectionPromptText.FitPromptLines(
            "Exchange 1,820 MGC for the following item?",
            chinese,
            344,
            18,
            _ => ((ushort)340, (ushort)36));

        Assert.Equal(chinese, fitted);
    }

    [Fact]
    public void FitPromptLines_KeepsTheLines_WhenTheEnglishHasAsManyLines()
    {
        var chinese = "第一行\n第二行";

        var fitted = SelectionPromptText.FitPromptLines(
            "First line\nSecond line",
            chinese,
            344,
            36,
            _ => ((ushort)200, (ushort)36));

        Assert.Equal(chinese, fitted);
    }

    [Fact]
    public void FitPromptLines_CountsCarriageReturnAndCrLfLineBreaksInWrappedSource()
    {
        var chinese = "第一行\n第二行";

        // FFXIV WordWrap stores \r (not \n) between wrapped English lines; CountLines must see 2 lines
        // and preserve the 2-line Chinese layout instead of collapsing it to 1 line.
        var fromCr = SelectionPromptText.FitPromptLines(
            "First line\rSecond line",
            chinese,
            344,
            36,
            _ => ((ushort)200, (ushort)18));
        Assert.Equal(chinese, fromCr);

        var fromCrLf = SelectionPromptText.FitPromptLines(
            "First line\r\nSecond line",
            chinese,
            344,
            36,
            _ => ((ushort)200, (ushort)18));
        Assert.Equal(chinese, fromCrLf);

        // Single-line English source with \r-only Chinese joins cleanly on ['\r', '\n'].
        var joinedCrChinese = SelectionPromptText.FitPromptLines(
            "Single English line",
            "第一行\r第二行",
            344,
            18,
            _ => ((ushort)200, (ushort)18));
        Assert.Equal("第一行第二行", joinedCrChinese);
    }

    private const string VenturePrompt =
        "查看雇员探险情况　[～<Time(IntegerParameter(1))/>" +
        "<Value>TopLevelParameter(222)</Value>/<Value>TopLevelParameter(221)</Value>/" +
        "<Value>TopLevelParameter(219)</Value> <Value>TopLevelParameter(218)</Value>:" +
        "<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>]";

    private static TranslationStore LoadStore(string json)
    {
        var descriptor = new FakeSheetDescriptor("Addon", "Text", false,
            new Dictionary<uint, string[]>
            {
                [1] = ["OK"],
                [3] = ["Yes."],
                [4] = ["No."],
                [5] = ["Carpenter"],
                [6] = ["Seventeen letters."],
            });

        var store = TranslationStore.Load(
            [descriptor],
            ChineseVariant.Traditional,
            false,
            _ => ArtifactTestBuilder.ToGzipStream(json),
            new FakePluginLog());

        Assert.NotNull(store);
        return store;
    }

    [Fact]
    public void ResolveAddonText_DoesNotReadItemLevelAsCharacterLevel()
    {
        const string chinese =
            "等级：<Value>IntegerParameter(2)</Value> 品级：<Value>IntegerParameter(3)</Value>";

        // Only the item level is on screen. The character level must stay unresolved, so
        // the prompt stays English instead of filling both numbers with 500.
        Assert.Empty(SelectionPromptText.ResolveAddonText(chinese, "Item level: 500"));
    }

    [Fact]
    public void ResolveAddonText_DoesNotIncludeATrailingCommaInANumber()
    {
        const string chinese = "支付<Format(IntegerParameter(1),FF022C)/>Gil";

        var resolved = SelectionPromptText.ResolveAddonText(chinese, "Pay 2,000, and more?");

        Assert.Contains("2,000", resolved);
        Assert.DoesNotContain("2,000,", resolved);
    }

    private sealed class ParameterizedAddonDescriptor(uint rowId, string live, string template, int[] indices)
        : ISheetDescriptor, IParameterizedTemplateDescriptor
    {
        public string Name => "Addon";
        public string FieldName => "Text";
        public bool IsNameSheet => false;

        public bool TryExtract(uint id, out IReadOnlyList<IReadOnlyList<string>> texts)
        {
            if (id == rowId)
            {
                texts = [new[] { live }];
                return true;
            }

            texts = [];
            return false;
        }

        public bool TryBuildTemplate(uint id, out AddonParameterTemplate result)
        {
            if (id == rowId)
            {
                result = new AddonParameterTemplate(template, indices);
                return true;
            }

            result = default!;
            return false;
        }
    }

    [Fact]
    public void ParameterizedAddonRow_VerifiesTemplateExtractsCapturesAndRejectsWeakTemplates()
    {
        var artifact = new TranslationArtifact
        {
            Language = "CN",
            GameVersion = "7.4",
            Sheets = new()
            {
                ["Addon"] = new()
                {
                    ["200"] = new() { ["Text"] = ["使用<Sheet(Item,IntegerParameter(1),0)/>并支付<Format(IntegerParameter(2),FF022C)/>金币吗？"] },
                    ["201"] = new() { ["Text"] = ["无意义"] },
                },
                ["Item"] = new()
                {
                    ["5"] = new() { ["Name"] = ["以太之药"] },
                },
            },
        };

        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Simplified, artifact, null),
            [
                new ParameterizedAddonDescriptor(
                    200,
                    "Use 0 and pay 0 gil?",
                    "Use " + ScriptTextTemplate.Wildcard + " and pay " + ScriptTextTemplate.Wildcard + " gil?",
                    [1, 2]),
                new FakeSheetDescriptor("Item", "Name", true, new Dictionary<uint, string[]>
                {
                    [5] = ["Ether"],
                }),
            ],
            ChineseVariant.Simplified,
            new FakePluginLog());
        Assert.NotNull(store);

        var row200 = new DialogueRowId("Addon", 200, "Text");
        Assert.Equal(RowTextMatch.Matched, store!.VerifyRowText(row200, "Use Ether and pay 2,500 gil?"));
        Assert.Equal(RowTextMatch.Mismatch, store.VerifyRowText(row200, "Completely different prompt."));

        Assert.True(store.TryMatchRowTemplate(row200, "Use Ether and pay 2,500 gil?", out var captures, out var indices));
        Assert.Equal(["Ether", "2,500"], captures);
        Assert.Equal([1, 2], indices);

        Assert.True(SelectionPromptText.TryTranslate(
            store,
            "Use Ether and pay 2,500 gil?",
            new DialogueContext(row200),
            evaluator: null,
            out var translatedTc,
            conversion: ChineseConversion.SimplifiedToTraditional));
        Assert.Equal("使用以太之藥並支付2,500金幣嗎？", translatedTc);

        // Pure-wildcard template fails CanIdentify so it cannot match arbitrary text.
        var weakStore = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Simplified, artifact, null),
            [
                new ParameterizedAddonDescriptor(201, "x", ScriptTextTemplate.Wildcard.ToString(), [1]),
            ],
            ChineseVariant.Simplified,
            new FakePluginLog());
        Assert.NotNull(weakStore);
        Assert.Equal(RowTextMatch.Mismatch, weakStore!.VerifyRowText(new DialogueRowId("Addon", 201, "Text"), "Anything at all"));
    }

    [Fact]
    public void IntegerParameters_FillMissingNumericSlotsWithoutOverridingTextValues()
    {
        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "7.4",
            Sheets = new()
            {
                ["Addon"] = new()
                {
                    ["300"] = new() { ["Text"] = ["消費<Format(IntegerParameter(1),FF022C)/>點？"] },
                },
            },
        };
        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            [
                new FakeSheetDescriptor("Addon", "Text", false, new Dictionary<uint, string[]>
                {
                    [300] = ["Spend points?"],
                }),
            ],
            ChineseVariant.Traditional,
            new FakePluginLog());
        Assert.NotNull(store);

        // Fallback fills IntegerParameter(1) when live text contains no number.
        Assert.True(SelectionPromptText.TryTranslate(
            store!,
            "Spend points?",
            new DialogueContext(new DialogueRowId("Addon", 300, "Text", 0)),
            evaluator: null,
            out var fromFallback,
            integerParameters: [42]));
        Assert.Equal("消費42點？", fromFallback);

        // Text-extracted number wins over integerParameters fallback.
        var fromText = SelectionPromptText.ResolveAddonText(
            "消費<Format(IntegerParameter(1),FF022C)/>點？",
            "Spend 99 points?",
            integerParameters: [42]);
        Assert.Equal("消費99點？", fromText);

        // AddonTemplateEvaluator falls back to integerParameters only for uncaptured numeric locals.
        var recording = new RecordingSeStringEvaluator();
        Assert.NotNull(AddonTemplateEvaluator.Evaluate(
            recording,
            "消費<num(lnum1)>點？",
            values: null,
            indices: null,
            integerParameters: [77]));
        Assert.Equal([77u], recording.LastUInts);

        Assert.NotNull(AddonTemplateEvaluator.Evaluate(
            recording,
            "消費<num(lnum1)>點？",
            values: ["15"],
            indices: [1],
            integerParameters: [77]));
        Assert.Equal([15u], recording.LastUInts);
    }

    private sealed class RecordingSeStringEvaluator : ISeStringEvaluator
    {
        public uint[] LastUInts { get; private set; } = [];

        public ReadOnlySeString Evaluate(
            ReadOnlySeString seString,
            Span<SeStringParameter> localParameters = default,
            ClientLanguage? language = null)
        {
            LastUInts = new uint[localParameters.Length];
            for (var i = 0; i < localParameters.Length; i++)
                LastUInts[i] = localParameters[i].UIntValue;

            return new ReadOnlySeString(Encoding.UTF8.GetBytes("OK"));
        }

        public ReadOnlySeString Evaluate(ReadOnlySeStringSpan seString, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public ReadOnlySeString EvaluateMacroString(string macroString, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public ReadOnlySeString EvaluateMacroString(ReadOnlySpan<byte> macroString, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public ReadOnlySeString EvaluateFromAddon(uint rowId, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public ReadOnlySeString EvaluateFromLobby(uint rowId, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public ReadOnlySeString EvaluateFromLogMessage(uint rowId, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public string EvaluateActStr(ActionKind actionKind, uint actionId, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public string EvaluateObjStr(ObjectKind objectKind, uint objectId, ClientLanguage? language = null)
            => throw new NotImplementedException();
    }

    private sealed class ConstantSeStringEvaluator(string result) : ISeStringEvaluator
    {
        public ReadOnlySeString Evaluate(
            ReadOnlySeString seString,
            Span<SeStringParameter> localParameters = default,
            ClientLanguage? language = null)
            => new(Encoding.UTF8.GetBytes(result));

        public ReadOnlySeString Evaluate(ReadOnlySeStringSpan seString, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public ReadOnlySeString EvaluateMacroString(string macroString, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public ReadOnlySeString EvaluateMacroString(ReadOnlySpan<byte> macroString, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public ReadOnlySeString EvaluateFromAddon(uint rowId, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public ReadOnlySeString EvaluateFromLobby(uint rowId, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public ReadOnlySeString EvaluateFromLogMessage(uint rowId, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public string EvaluateActStr(ActionKind actionKind, uint actionId, ClientLanguage? language = null)
            => throw new NotImplementedException();
        public string EvaluateObjStr(ObjectKind objectKind, uint objectId, ClientLanguage? language = null)
            => throw new NotImplementedException();
    }
}
