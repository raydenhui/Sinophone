using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using Sinophone.Data;
using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// Selection dialogs are built from Addon rows the game fills at runtime. The
/// values must be read from whatever language the client draws, not only English.
/// </summary>
public class SelectionDialogLanguageTests
{
    private const string DateTemplate =
        "<Time(IntegerParameter(1))/>" +
        "<Value>TopLevelParameter(222)</Value>/" +
        "<Value>TopLevelParameter(221)</Value>/" +
        "<Value>TopLevelParameter(219)</Value> " +
        "<Value>TopLevelParameter(218)</Value>:" +
        "<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>";

    private static readonly DateTime Now = new(2026, 11, 25);

    [Fact]
    public void TryTranslate_ResolvesAJapaneseOnlyLabel()
    {
        // Addon row 2: the Japanese client draws キャンセル, the CN row says 取消.
        var store = AddonStore((2, "キャンセル", "取消"));

        Assert.True(SelectionPromptText.TryTranslate(store, "キャンセル", out var chinese));
        Assert.Equal("取消", chinese);
    }

    [Fact]
    public void ResolveAddonText_FillsAJapaneseDate()
    {
        var resolved = SelectionPromptText.ResolveAddonText(
            DateTemplate, "2013年8月27日 8:00", now: Now);

        Assert.Equal("2013/8/27 8:00", resolved);
    }

    [Fact]
    public void ResolveAddonText_FillsAJapaneseClock()
    {
        var resolved = SelectionPromptText.ResolveAddonText(
            "<Time(IntegerParameter(1))/>" +
            "<Value>TopLevelParameter(218)</Value>:" +
            "<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>",
            "午後8時00分",
            now: Now);

        Assert.Equal("20:00", resolved);
    }

    [Fact]
    public void ResolveAddonText_FillsAMorningClock()
    {
        var resolved = SelectionPromptText.ResolveAddonText(
            "<Time(IntegerParameter(1))/>" +
            "<Value>TopLevelParameter(218)</Value>:" +
            "<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>",
            "午前8時30分",
            now: Now);

        Assert.Equal("8:30", resolved);
    }

    [Fact]
    public void ResolveAddonText_FillsAJapaneseLevel()
    {
        var resolved = SelectionPromptText.ResolveAddonText(
            "等级<Value>IntegerParameter(1)</Value>", "レベル90", now: Now);

        Assert.Equal("等级90", resolved);
    }

    [Fact]
    public void ResolveAddonText_FillsAJapaneseQuestName()
    {
        var resolved = SelectionPromptText.ResolveAddonText(
            "接受「<Highlight>StringParameter(1)</Highlight>」", "「新生の日々」を受注しますか？", now: Now);

        Assert.Equal("接受「新生の日々」", resolved);
    }

    [Fact]
    public void ResolveAddonText_FillsAnEnglishLevel()
    {
        var resolved = SelectionPromptText.ResolveAddonText(
            "等级<Value>IntegerParameter(1)</Value>", "Level: 90", now: Now);

        Assert.Equal("等级90", resolved);
    }

    [Fact]
    public void ResolveAddonText_FillsAnEnglishQuestName()
    {
        var resolved = SelectionPromptText.ResolveAddonText(
            "接受「<Highlight>StringParameter(1)</Highlight>」", "Accept “A New Day”?", now: Now);

        Assert.Equal("接受「A New Day」", resolved);
    }

    [Fact]
    public void EvaluateAddonTemplate_ReturnsNull_WithoutAnEvaluator()
        => Assert.Null(SelectionPromptText.EvaluateAddonTemplate(null, "<num(lnum1)>", ["5"], [1]));

    [Fact]
    public void TryResolveAddonText_ReturnsTheConvertedTemplate()
    {
        const uint rowId = 11194;
        var descriptor = new FakeAddonDescriptor(
            new Dictionary<uint, string> { [rowId] = "Exchange 5 for the item" },
            new Dictionary<uint, AddonParameterTemplate>
            {
                [rowId] = new("Exchange " + ScriptTextTemplate.Wildcard + " for the item", [1]),
            });

        var artifact = JsonSerializer.Serialize(new
        {
            FormatVersion = 2,
            Language = "CN",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, Dictionary<string, Dictionary<string, string[]>>>
            {
                ["Addon"] = new()
                {
                    [rowId.ToString()] = new() { ["Text"] = ["确定要用<Sheet(Item,IntegerParameter(1),0)/>换取吗？"] },
                },
            },
            Scripts = new Dictionary<string, object>(),
            AddonTemplates = new Dictionary<string, string> { [rowId.ToString()] = "<num(lnum1)>" },
        });

        var store = TranslationStore.Load(
            [descriptor],
            ChineseVariant.Simplified,
            false,
            _ => ArtifactTestBuilder.ToGzipStream(artifact),
            new FakePluginLog());

        Assert.NotNull(store);
        string[]? capturedValues = null;
        int[]? capturedIndices = null;
        string? capturedMacro = null;
        Assert.True(store.TryResolveAddonText(
            "Exchange 7 for the item",
            (ch, captures, indices, macro) =>
            {
                capturedValues = captures;
                capturedIndices = indices;
                capturedMacro = macro;
                return ch;
            },
            out _));
        Assert.NotNull(capturedValues);
        Assert.Equal(["7"], capturedValues);
        Assert.NotNull(capturedIndices);
        Assert.Equal([1], capturedIndices);
        Assert.Equal("<num(lnum1)>", capturedMacro);
    }

    [Fact]
    public void ResolveAddonText_HandlesFullwidthDigitsDurationGuardDotDatesLeapDayAndInvalidMeridiem()
    {
        // Fullwidth Japanese digits must not throw FormatException.
        Assert.Equal("2026/8/27 14:30", SelectionPromptText.ResolveAddonText(
            DateTemplate, "２０２６年８月２７日 １４：３０", now: Now));
        Assert.Equal("20:30", SelectionPromptText.ResolveAddonText(
            "<Time(IntegerParameter(1))/><Value>TopLevelParameter(218)</Value>:<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>",
            "午後８時３０分",
            now: Now));

        // JP duration "1時間後" must NOT match "1時" as clock 01:00.
        Assert.Equal("14:30", SelectionPromptText.ResolveAddonText(
            "<Time(IntegerParameter(1))/><Value>TopLevelParameter(218)</Value>:<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>",
            "1時間後 (14:30)",
            now: Now));

        // Dot date is always day-first even with default English language.
        Assert.Equal("2026/8/5 14:00", SelectionPromptText.ResolveAddonText(
            DateTemplate, "05.08.2026 14 Uhr", now: Now));

        // French slash date and 14h30 clock with ClientLanguage.French.
        Assert.Equal("2026/8/5 14:30", SelectionPromptText.ResolveAddonText(
            DateTemplate, "05/08/2026 14h30", now: Now, clientLanguage: Dalamud.Game.ClientLanguage.French));

        // Yearless 2/29 probes the next leap year (2028 from 2027); explicit 2027/2/29 stays rejected.
        var nonLeapNow = new DateTime(2027, 1, 15);
        Assert.Equal("2028/2/29", SelectionPromptText.ResolveAddonText(
            "<Time(IntegerParameter(1))/><Value>TopLevelParameter(222)</Value>/<Value>TopLevelParameter(221)</Value>/<Value>TopLevelParameter(219)</Value>",
            "Ends 2/29.",
            now: nonLeapNow));
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(
            "<Time(IntegerParameter(1))/><Value>TopLevelParameter(222)</Value>/<Value>TopLevelParameter(221)</Value>/<Value>TopLevelParameter(219)</Value>",
            "Ends 2027/2/29.",
            now: nonLeapNow));

        // Invalid 12-hour clock with meridiem must be rejected.
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(
            "<Time(IntegerParameter(1))/><Value>TopLevelParameter(218)</Value>:<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>",
            "Starts at 15 p.m.",
            now: Now));
    }

    [Fact]
    public void ResolveAddonText_PrefersExplicitWeekdayWhenYearMissing_AndSupportsDeFrJaPrompts()
    {
        const string weekdayTemplate = "<Time(IntegerParameter(1))/><Value>TopLevelParameter(220)</Value>";
        // In 2026, 8/27 is Thursday (5), so explicit Friday (6) must win when !hasYear.
        Assert.Equal("6", SelectionPromptText.ResolveAddonText(
            weekdayTemplate, "8/27 (Friday)", now: new DateTime(2026, 1, 1)));
        Assert.Equal("2", SelectionPromptText.ResolveAddonText(
            weekdayTemplate, "Montag 14 Uhr", now: Now, clientLanguage: Dalamud.Game.ClientLanguage.German));
        Assert.Equal("2", SelectionPromptText.ResolveAddonText(
            weekdayTemplate, "lundi 14h30", now: Now, clientLanguage: Dalamud.Game.ClientLanguage.French));
        Assert.Equal("2", SelectionPromptText.ResolveAddonText(
            weekdayTemplate, "月曜日 14:00", now: Now, clientLanguage: Dalamud.Game.ClientLanguage.Japanese));
        Assert.Equal("5", SelectionPromptText.ResolveAddonText(
            weekdayTemplate, "8月27日(木)", now: Now, clientLanguage: Dalamud.Game.ClientLanguage.Japanese));

        // DE/FR quotes and levels.
        Assert.Equal("接受「Ein neuer Tag」", SelectionPromptText.ResolveAddonText(
            "接受「<Highlight>StringParameter(1)</Highlight>」", "„Ein neuer Tag“ annehmen?",
            clientLanguage: Dalamud.Game.ClientLanguage.German));
        Assert.Equal("接受「Un nouveau jour」", SelectionPromptText.ResolveAddonText(
            "接受「<Highlight>StringParameter(1)</Highlight>」", "Accepter « Un nouveau jour » ?",
            clientLanguage: Dalamud.Game.ClientLanguage.French));
        Assert.Equal("等级90 品级500", SelectionPromptText.ResolveAddonText(
            "等级<Value>IntegerParameter(2)</Value> 品级<Value>IntegerParameter(3)</Value>",
            "Stufe 90 / Gegenstandsstufe 500",
            clientLanguage: Dalamud.Game.ClientLanguage.German));
        Assert.Equal("等级90 品级500", SelectionPromptText.ResolveAddonText(
            "等级<Value>IntegerParameter(2)</Value> 品级<Value>IntegerParameter(3)</Value>",
            "Niveau 90 / Niveau d'objet : 500",
            clientLanguage: Dalamud.Game.ClientLanguage.French));

        // Locale-gated thousands separators in AddonTemplateEvaluator and SelectionPromptText.
        var evaluator = new StubSeStringEvaluator(static (_, locals) => locals[0].UIntValue.ToString());
        Assert.Equal("2000", SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<num(lnum1)>", ["2.000"], [1], clientLanguage: Dalamud.Game.ClientLanguage.German));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<num(lnum1)>", ["2.000"], [1], clientLanguage: Dalamud.Game.ClientLanguage.English));
        Assert.Equal("2000", SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<num(lnum1)>", ["2\u00A0000"], [1], clientLanguage: Dalamud.Game.ClientLanguage.French));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<num(lnum1)>", ["2\u00A0000"], [1], clientLanguage: Dalamud.Game.ClientLanguage.English));

        const string amountTemplate = "<If(GreaterThan(IntegerParameter(1),1000))>大额<Else/>小额</If>(<Value>IntegerParameter(1)</Value>)";
        Assert.Equal("大额(2.000)", SelectionPromptText.ResolveAddonText(
            amountTemplate, "Costs 2.000 Gil", clientLanguage: Dalamud.Game.ClientLanguage.German));
        Assert.Equal("大额(2 000)", SelectionPromptText.ResolveAddonText(
            amountTemplate, "Coûte 2\u00A0000 gils", clientLanguage: Dalamud.Game.ClientLanguage.French));
        Assert.Equal("小额(2)", SelectionPromptText.ResolveAddonText(
            amountTemplate, "Costs 2.000 Gil", clientLanguage: Dalamud.Game.ClientLanguage.English));
    }

    [Fact]
    public void AddonTemplateEvaluator_RecordsFailureTraceOnParseAndEvalErrors()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "sinophone-wp21-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var recorder = new Sinophone.Diagnostics.FailureRecorder(
                tempDir,
                new Sinophone.Diagnostics.FailureBuildInfo("1.0", "art", "7.0", "English", 10),
                Sinophone.Diagnostics.FailureLevel.All);

            var traceParse = recorder.Begin("Selection", "Test", "raw-parse")!;
            var okEval = new StubSeStringEvaluator(static (_, _) => "ok");
            Assert.Null(AddonTemplateEvaluator.Evaluate(okEval, "<unclosed(", ["1"], [1], traceParse));
            Assert.Contains(traceParse.Case.Steps, s => s.Stage == "addonTemplate.parse");

            var traceEval = recorder.Begin("Selection", "Test", "raw-eval")!;
            var throwingEval = new StubSeStringEvaluator(static (_, _) => throw new InvalidOperationException("boom"));
            Assert.Null(AddonTemplateEvaluator.Evaluate(throwingEval, "<num(lnum1)>", ["1"], [1], traceEval));
            Assert.Contains(traceEval.Case.Steps, s => s.Stage == "addonTemplate.eval" && s.Result == nameof(InvalidOperationException));

            // Null trace stays safe.
            Assert.Null(AddonTemplateEvaluator.Evaluate(throwingEval, "<num(lnum1)>", ["1"], [1], trace: null));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class StubSeStringEvaluator(
        Func<Lumina.Text.ReadOnly.ReadOnlySeString, Span<Dalamud.Game.Text.Evaluator.SeStringParameter>, string> eval)
        : Dalamud.Plugin.Services.ISeStringEvaluator
    {
        public Lumina.Text.ReadOnly.ReadOnlySeString Evaluate(
            Lumina.Text.ReadOnly.ReadOnlySeString seString,
            Span<Dalamud.Game.Text.Evaluator.SeStringParameter> localParameters = default,
            Dalamud.Game.ClientLanguage? language = null)
            => new(Encoding.UTF8.GetBytes(eval(seString, localParameters)));

        public Lumina.Text.ReadOnly.ReadOnlySeString Evaluate(
            Lumina.Text.ReadOnly.ReadOnlySeStringSpan seString,
            Span<Dalamud.Game.Text.Evaluator.SeStringParameter> localParameters = default,
            Dalamud.Game.ClientLanguage? language = null)
            => throw new NotImplementedException();

        public Lumina.Text.ReadOnly.ReadOnlySeString EvaluateMacroString(
            string macroString,
            Span<Dalamud.Game.Text.Evaluator.SeStringParameter> localParameters = default,
            Dalamud.Game.ClientLanguage? language = null)
            => throw new NotImplementedException();

        public Lumina.Text.ReadOnly.ReadOnlySeString EvaluateMacroString(
            ReadOnlySpan<byte> macroString,
            Span<Dalamud.Game.Text.Evaluator.SeStringParameter> localParameters = default,
            Dalamud.Game.ClientLanguage? language = null)
            => throw new NotImplementedException();

        public Lumina.Text.ReadOnly.ReadOnlySeString EvaluateFromAddon(
            uint rowId,
            Span<Dalamud.Game.Text.Evaluator.SeStringParameter> localParameters = default,
            Dalamud.Game.ClientLanguage? language = null)
            => throw new NotImplementedException();

        public Lumina.Text.ReadOnly.ReadOnlySeString EvaluateFromLobby(
            uint rowId,
            Span<Dalamud.Game.Text.Evaluator.SeStringParameter> localParameters = default,
            Dalamud.Game.ClientLanguage? language = null)
            => throw new NotImplementedException();

        public Lumina.Text.ReadOnly.ReadOnlySeString EvaluateFromLogMessage(
            uint rowId,
            Span<Dalamud.Game.Text.Evaluator.SeStringParameter> localParameters = default,
            Dalamud.Game.ClientLanguage? language = null)
            => throw new NotImplementedException();

        public string EvaluateActStr(
            ActionKind actionKind,
            uint actionId,
            Dalamud.Game.ClientLanguage? language = null)
            => throw new NotImplementedException();

        public string EvaluateObjStr(
            Dalamud.Game.ClientState.Objects.Enums.ObjectKind objectKind,
            uint objectId,
            Dalamud.Game.ClientLanguage? language = null)
            => throw new NotImplementedException();
    }

    private sealed class FakeAddonDescriptor(
        Dictionary<uint, string> rows,
        Dictionary<uint, AddonParameterTemplate> templates)
        : ISheetDescriptor, IParameterizedTemplateDescriptor
    {
        public string Name => "Addon";

        public string FieldName => "Text";

        public bool IsNameSheet => false;

        public bool TryExtract(uint rowId, out IReadOnlyList<IReadOnlyList<string>> texts)
        {
            if (rows.TryGetValue(rowId, out var text))
            {
                texts = [new[] { text }];
                return true;
            }

            texts = Array.Empty<IReadOnlyList<string>>();
            return false;
        }

        public bool TryBuildTemplate(uint rowId, out AddonParameterTemplate template)
            => templates.TryGetValue(rowId, out template!);
    }

    private static TranslationStore AddonStore(params (uint RowId, string Live, string Chinese)[] rows)
    {
        var descriptor = new FakeSheetDescriptor(
            "Addon",
            "Text",
            false,
            rows.ToDictionary(row => row.RowId, row => new[] { row.Live }));

        var artifact = JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "CN",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, Dictionary<string, Dictionary<string, string[]>>>
            {
                ["Addon"] = rows.ToDictionary(
                    row => row.RowId.ToString(),
                    row => new Dictionary<string, string[]> { ["Text"] = [row.Chinese] }),
            },
            Scripts = new Dictionary<string, object>(),
        });

        var store = TranslationStore.Load(
            [descriptor],
            ChineseVariant.Simplified,
            false,
            _ => ArtifactTestBuilder.ToGzipStream(artifact),
            new FakePluginLog());

        Assert.NotNull(store);
        return store!;
    }
}
