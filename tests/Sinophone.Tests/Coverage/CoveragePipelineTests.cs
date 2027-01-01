extern alias Coverage;

using System.Text;
using System.Text.Json;
using Coverage::Sinophone.Coverage;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// End-to-end and unit tests for the offline coverage tool: CSV loading and template building,
/// dynamic tags, runtime case builders, probe routing, runner tallies/classification, report
/// writing/gating, and CLI option parsing.
/// </summary>
public sealed class CoveragePipelineTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "sinophone-coverage-tests-" + Guid.NewGuid().ToString("N"));

    public CoveragePipelineTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // --- EnCsv & EnCsvSheetDescriptor ---

    [Fact]
    public void EnCsv_Load_ReadsSingleColumnAndOrderedNumberedSlots()
    {
        var singlePath = WriteCsv("Single.csv", """
            key,0
            #,Text
            int32,str
            1,"Hello, adventurer."
            2,"Farewell."
            """);

        var single = EnCsv.Load(singlePath, "Text");
        Assert.Equal([1], single.Columns);
        Assert.Equal(1, single.SlotCount);
        Assert.True(single.TryGetSlots(1, out var row1));
        Assert.Equal(["Hello, adventurer."], row1);
        Assert.False(single.TryGetSlots(99, out _));

        // Deliberately out-of-order numbered columns must sort by slot index.
        var multiPath = WriteCsv("Multi.csv", """
            key,0,1,2
            #,Text[2],Text[0],Text[1]
            int32,str,str,str
            10,"Third","First","Second"
            """);

        var multi = EnCsv.Load(multiPath, "Text");
        Assert.Equal([2, 3, 1], multi.Columns);
        Assert.Equal(3, multi.SlotCount);
        Assert.True(multi.TryGetSlots(10, out var row10));
        Assert.Equal(["First", "Second", "Third"], row10);
    }

    [Fact]
    public void EnCsv_Load_ThrowsWhenHeaderOrColumnIsMissing()
    {
        var noHeader = WriteCsv("NoHeader.csv", """
            id,Text
            1,"Hello"
            """);
        var missingCol = WriteCsv("NoCol.csv", """
            #,Other
            1,"Hello"
            """);

        Assert.Throws<InvalidDataException>(() => EnCsv.Load(noHeader, "Text"));
        Assert.Throws<InvalidDataException>(() => EnCsv.Load(missingCol, "Text"));
    }

    [Fact]
    public void EnCsvSheetDescriptor_TryExtract_SplitsConditionalsAndReturnsFalseForMissingRow()
    {
        var path = WriteCsv("Cond.csv", """
            #,Text
            1,"Welcome, <If(PlayerParameter(4))>mistress<Else/>master</If>!"
            2,"Plain text."
            """);
        var descriptor = new EnCsvSheetDescriptor("DefaultTalk", "Text", false, EnCsv.Load(path, "Text"));

        Assert.False(descriptor.TryExtract(999, out var missing));
        Assert.Empty(missing);

        Assert.True(descriptor.TryExtract(1, out var branched));
        Assert.Single(branched);
        Assert.Equal(["Welcome, mistress!", "Welcome, master!"], branched[0]);

        Assert.True(descriptor.TryExtract(2, out var plain));
        Assert.Single(plain);
        Assert.Equal(["Plain text."], plain[0]);
    }

    [Fact]
    public void EnCsvSheetDescriptor_TryBuildTemplate_HandlesUnknownGapAndPlainText()
    {
        var path = WriteCsv("Addon.csv", """
            #,Text
            1,"Purchase UNKNOWN for UNKNOWN gil?"
            2,"Store  in the armoire?"
            3,"Plain button"
            4,""
            """);
        var descriptor = new EnCsvSheetDescriptor("Addon", "Text", false, EnCsv.Load(path, "Text"));

        Assert.True(descriptor.TryBuildTemplate(1, out var unknownTemplate));
        Assert.Contains(ScriptTextTemplate.Wildcard, unknownTemplate.Template);
        Assert.All(unknownTemplate.ParameterIndices, idx => Assert.Equal(-1, idx));

        Assert.True(descriptor.TryBuildTemplate(2, out var gapTemplate));
        Assert.Contains(ScriptTextTemplate.Wildcard, gapTemplate.Template);

        Assert.False(descriptor.TryBuildTemplate(3, out _));
        Assert.False(descriptor.TryBuildTemplate(4, out _));
        Assert.False(descriptor.TryBuildTemplate(99, out _));
    }

    // --- Dynamic & RuntimeCases ---

    [Fact]
    public void Dynamic_Tags_DetectsAllSixDynamicKindsAndReturnsEmptyForPlainText()
    {
        Assert.Empty(Dynamic.Tags("A plain sentence."));

        var combined = "<If(PlayerParameter(4))>a<Else/>b</If> <Sheet(Item,1,0)/> IntegerParameter(1) ObjectParameter(1) Player Player  gap";
        Assert.Equal(
            ["conditional", "sheet-name", "integer", "object", "player-name", "blank-gap"],
            Dynamic.Tags(combined));

        Assert.Equal(["integer"], Dynamic.Tags("ZeroPaddedValue(1,2)"));
        Assert.Equal(["player-name"], Dynamic.Tags("Hello, Player!"));
        Assert.Empty(Dynamic.Tags("Multiplayer mode"));
    }

    [Theory]
    [InlineData("8:00 a.m.", true)]
    [InlineData("12:30 P.M.", true)]
    [InlineData("Lv. 90", true)]
    [InlineData("UNKNOWN/UNKNOWN", true)]
    [InlineData("Enter the duty?", false)]
    public void Dynamic_IsRuntimeLabel_ClassifiesClientFormattedLabels(string text, bool expected)
        => Assert.Equal(expected, Dynamic.IsRuntimeLabel(text));

    [Fact]
    public void RuntimeCases_SubstitutesPlayerNameAndBlankGap()
    {
        Assert.Equal(
            $"Hail, {RuntimeCases.PlayerName}! Speak, {RuntimeCases.PlayerGivenName}.",
            RuntimeCases.WithPlayerName("Hail, Player Player! Speak, Player."));

        Assert.Equal(
            $"Store {RuntimeCases.GapValue} in armoire?  (second untouched)",
            RuntimeCases.WithGapValue("Store  in armoire?  (second untouched)"));

        Assert.Equal("No gap here.", RuntimeCases.WithGapValue("No gap here."));
    }

    // --- Probes ---

    [Fact]
    public void Probes_GameValues_ExtractsNumbersIncludingCommaFormattedValues()
    {
        Assert.Null(Probes.GameValues("No numbers here."));
        Assert.Equal([1000, 42], Probes.GameValues("Pay 1,000 gil for 42 crystals."));
    }

    [Fact]
    public void Probes_Resolve_RoutesAllSourceKindsThroughTheirHandlers()
    {
        var enDir = Path.Combine(_root, "probes-en");
        Directory.CreateDirectory(enDir);

        var defaultTalkCsv = WriteCsv(Path.Combine(enDir, "DefaultTalk.csv"), "#,Text\n1,\"Hello talk.\"\n");
        var balloonCsv = WriteCsv(Path.Combine(enDir, "Balloon.csv"), "#,Dialogue\n2,\"Bubble hi.\"\n");
        var npcYellCsv = WriteCsv(Path.Combine(enDir, "NpcYell.csv"), "#,Text\n3,\"Stand back!\"\n");
        var contentTalkCsv = WriteCsv(Path.Combine(enDir, "ContentTalk.csv"), "#,Text\n4,\"Brace yourselves!\"\n");
        var addonCsv = WriteCsv(Path.Combine(enDir, "Addon.csv"), "#,Text\n5,\"Proceed?\"\n");
        var warpCsv = WriteCsv(Path.Combine(enDir, "Warp.csv"), "#,Name\n6,\"Limsa Lominsa\"\n");
        var npcCsv = WriteCsv(Path.Combine(enDir, "ENpcResident.csv"), "#,Singular\n7,\"Alphinaud\"\n");
        var itemCsv = WriteCsv(Path.Combine(enDir, "Item.csv"), "#,Name\n8,\"Copper Ore\"\n");

        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "7.0",
            Sheets = new(StringComparer.Ordinal)
            {
                ["DefaultTalk"] = new() { ["1"] = new() { ["Text"] = ["你好對話。"] } },
                ["Balloon"] = new() { ["2"] = new() { ["Dialogue"] = ["氣泡嗨。"] } },
                ["NpcYell"] = new() { ["3"] = new() { ["Text"] = ["退後！"] } },
                ["ContentTalk"] = new() { ["4"] = new() { ["Text"] = ["做好準備！"] } },
                ["Addon"] = new() { ["5"] = new() { ["Text"] = ["要繼續嗎？"] } },
                ["Warp"] = new() { ["6"] = new() { ["Name"] = ["利姆薩·羅敏薩"] } },
                ["ENpcResident"] = new() { ["7"] = new() { ["Singular"] = ["阿爾菲諾"] } },
                ["Item"] = new() { ["8"] = new() { ["Name"] = ["銅礦"] } },
            },
        };

        ISheetDescriptor[] descriptors =
        [
            new EnCsvSheetDescriptor("DefaultTalk", "Text", false, EnCsv.Load(defaultTalkCsv, "Text")),
            new EnCsvSheetDescriptor("Balloon", "Dialogue", false, EnCsv.Load(balloonCsv, "Dialogue")),
            new EnCsvSheetDescriptor("NpcYell", "Text", false, EnCsv.Load(npcYellCsv, "Text")),
            new EnCsvSheetDescriptor("ContentTalk", "Text", false, EnCsv.Load(contentTalkCsv, "Text")),
            new EnCsvSheetDescriptor("Addon", "Text", false, EnCsv.Load(addonCsv, "Text")),
            new EnCsvSheetDescriptor("Warp", "Name", false, EnCsv.Load(warpCsv, "Name")),
            new EnCsvSheetDescriptor("ENpcResident", "Singular", true, EnCsv.Load(npcCsv, "Singular")),
            new EnCsvSheetDescriptor("Item", "Name", true, EnCsv.Load(itemCsv, "Name")),
        ];

        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            descriptors,
            ChineseVariant.Traditional,
            new FakePluginLog(),
            playerName: () => RuntimeCases.PlayerName)!;

        var probes = new Probes(store, Probes.Configuration);

        Assert.Equal("你好對話。", probes.Resolve(new Source("Talk", "DefaultTalk", "Text", false, SourceKind.TalkRow), 1, 0, "Hello talk.", useId: true));
        Assert.Equal("氣泡嗨。", probes.Resolve(new Source("Chat bubbles", "Balloon", "Dialogue", false, SourceKind.Balloon), 2, 0, "Bubble hi.", useId: false));
        Assert.Equal("退後！", probes.Resolve(new Source("Chat bubbles", "NpcYell", "Text", false, SourceKind.Yell), 3, 0, "Stand back!", useId: true));
        Assert.Equal("退後！", probes.Resolve(new Source("Battle talk", "NpcYell", "Text", false, SourceKind.BattleTalkRow), 3, 0, "Stand back!", useId: true));
        Assert.Equal("做好準備！", probes.Resolve(new Source("Battle talk", "ContentTalk", "Text", false, SourceKind.BattleTalkText), 4, 0, "Brace yourselves!", useId: false));
        Assert.Equal("要繼續嗎？", probes.Resolve(new Source("Selection", "Addon", "Text", false, SourceKind.SelectionAddon), 5, 0, "Proceed?", useId: false));
        Assert.Equal("利姆薩·羅敏薩", probes.Resolve(new Source("Selection", "Warp", "Name", false, SourceKind.SelectionRow), 6, 0, "Limsa Lominsa", useId: true));
        Assert.Equal("阿爾菲諾", probes.Resolve(new Source("Nameplates", "ENpcResident", "Singular", true, SourceKind.Name), 7, 0, "Alphinaud", useId: false));
        Assert.Equal("銅礦", probes.Resolve(new Source("Item name", "Item", "Name", true, SourceKind.Item), 8, 0, "Copper Ore", useId: true));
        Assert.Null(probes.Resolve(new Source("Other", "Unknown", "Text", false, (SourceKind)999), 1, 0, "Unknown"));
    }

    // --- Runner ---

    [Fact]
    public void Runner_TextOnly_StripsMacrosDigitsAndCommas()
    {
        Assert.Equal(
            "獲得金幣",
            Runner.TextOnly("獲得1,000，200<Sheet(Item,1,0)/>金幣"));
    }

    [Fact]
    public void Runner_Classify_DistinguishesEveryMissCategory()
    {
        var groups = new Dictionary<string, List<ScriptCandidate>>(StringComparer.Ordinal)
        {
            ["Same Chinese"] =
            [
                new("TEXT_X_001_ALPHINAUD", "一樣"),
                new("TEXT_X_002_THANCRED", "一樣"),
            ],
            ["Cutscene shared"] =
            [
                new("TEXT_VOICEMAN_06001_00010_ALPHINAUD", "場景一"),
                new("TEXT_VOICEMAN_06002_00010_ALPHINAUD", "場景二"),
            ],
            ["No speaker"] =
            [
                new("TEXT_X_001_010", "版本甲"),
                new("TEXT_X_002_020", "版本乙"),
            ],
            ["One speaker"] =
            [
                new("TEXT_X_001_ALPHINAUD", "版本甲"),
                new("TEXT_X_002_ALPHINAUD", "版本乙"),
            ],
            ["Several speakers"] =
            [
                new("TEXT_X_001_ALPHINAUD", "版本甲"),
                new("TEXT_X_002_THANCRED", "版本乙"),
            ],
        };

        Assert.Equal("not indexed", Runner.Classify(groups, "Missing line"));
        Assert.Equal("not indexed", Runner.Classify(groups, "Same Chinese"));
        Assert.Equal("ambiguous: cutscene", Runner.Classify(groups, "Cutscene shared"));
        Assert.Equal("ambiguous: no speaker", Runner.Classify(groups, "No speaker"));
        Assert.Equal("ambiguous: one speaker", Runner.Classify(groups, "One speaker"));
        Assert.Equal("ambiguous: several speakers", Runner.Classify(groups, "Several speakers"));
    }

    [Fact]
    public void Runner_Run_TalliesSheetsGapsScriptsAndRuntimeCases()
    {
        var enDir = Path.Combine(_root, "runner-en");
        Directory.CreateDirectory(enDir);

        var defaultTalkPath = WriteCsv(Path.Combine(enDir, "DefaultTalk.csv"), """
            #,Text
            1,"Greetings, traveler."
            2,"Untranslated gap line."
            3,"Lv. 90"
            4,"12345"
            """);

        var addonPath = WriteCsv(Path.Combine(enDir, "Addon.csv"), """
            #,Text
            10,"Store  in armoire?"
            """);

        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "7.0",
            Sheets = new(StringComparer.Ordinal)
            {
                ["DefaultTalk"] = new()
                {
                    ["1"] = new() { ["Text"] = ["你好，旅人。"] },
                    ["2"] = new() { ["Text"] = [""] },
                    ["3"] = new() { ["Text"] = ["等級 90"] },
                    ["4"] = new() { ["Text"] = ["12345"] },
                },
                ["Addon"] = new()
                {
                    ["10"] = new() { ["Text"] = ["要將物品放進愛藏品櫃嗎？"] },
                },
            },
            Scripts = new(StringComparer.Ordinal)
            {
                ["TEXT_Q_001_ALPHINAUD"] = new()
                {
                    English = "(-Alphinaud-)Onward to glory!",
                    Text = "邁向榮耀！",
                },
                ["TEXT_VOICEMAN_06005_001_JULLUS"] = new()
                {
                    English = "Hold the line.",
                    Text = "守住防線。",
                },
                ["TEXT_VOICEMAN_06006_001_JULLUS"] = new()
                {
                    English = "Hold the line.",
                    Text = "堅持住防線。",
                },
                ["TEXT_Q_002_THANCRED"] = new()
                {
                    English = "Well met, Player Player.",
                    Text = "幸會，冒險者。",
                },
            },
        };

        ISheetDescriptor[] descriptors =
        [
            new EnCsvSheetDescriptor("DefaultTalk", "Text", false, EnCsv.Load(defaultTalkPath, "Text")),
            new EnCsvSheetDescriptor("Addon", "Text", false, EnCsv.Load(addonPath, "Text")),
        ];

        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            descriptors,
            ChineseVariant.Traditional,
            new FakePluginLog(),
            playerName: () => RuntimeCases.PlayerName)!;

        var runner = new Runner(artifact, new Probes(store, Probes.Configuration), enDir, "en");
        var results = runner.Run();

        // Talk sheet: row 1 resolved & exact, row 2 is a NoChinese gap, row 3 skipped as runtime label, row 4 ignored (no letters).
        var talk = results["Talk"];
        Assert.Equal(2, talk.Total);
        Assert.Equal(1, talk.Resolved);
        Assert.Equal(1, talk.ResolvedById);
        Assert.Equal(1, talk.Exact);
        Assert.Equal(1, talk.NoChinese);
        Assert.Equal(1, talk.Skipped);
        Assert.Single(talk.Gaps);
        Assert.Equal(2u, talk.Gaps[0].RowId);

        // Talk (scripts): Alphinaud line resolves; VOICEMAN shared line misses without cutscene id (classified as cutscene) and resolves with id.
        var scripts = results["Talk (scripts)"];
        Assert.Equal(4, scripts.Total);
        Assert.True(scripts.Resolved >= 1);
        Assert.True(scripts.ResolvedById >= scripts.Resolved);
        Assert.True(scripts.Reasons.ContainsKey("ambiguous: cutscene"));

        // Runtime text includes player-name script case, addon-gap case, and the 5 skipped client labels.
        var runtime = results["Runtime text"];
        Assert.True(runtime.Total >= 2);
        Assert.Equal(RuntimeCases.Labels.Length, runtime.Skipped);
        Assert.Contains(runner.Runtime, outcome => outcome.Case.Category == "player-name");
        Assert.Contains(runner.Runtime, outcome => outcome.Case.Category == "addon-gap");
    }

    // --- Report ---

    [Fact]
    public void Report_Gate_FailsOnMissingComponentAndThrowsWithoutComponentsProperty()
    {
        var missingCompPath = Path.Combine(_root, "missing-comp.json");
        File.WriteAllText(missingCompPath, """
            {"Components":{"Talk":{"Resolved":5,"ResolvedById":5}}}
            """);

        Assert.Equal(1, Report.Gate(missingCompPath, new Dictionary<string, Tally>()));

        var malformedPath = Path.Combine(_root, "malformed.json");
        File.WriteAllText(malformedPath, """{"Variant":"TC"}""");

        Assert.Throws<InvalidDataException>(() => Report.Gate(malformedPath, new Dictionary<string, Tally>()));
    }

    [Fact]
    public void Report_WriteBaseline_RoundTripsThroughGateAndWriteProducesMarkdownAndJson()
    {
        var tally = new Tally
        {
            Total = 10,
            NoChinese = 1,
            Skipped = 2,
            Resolved = 8,
            ResolvedById = 9,
            Unresolved = 1,
            Exact = 7,
            ExactTotal = 8,
            ExactById = 8,
            ExactByIdTotal = 9,
        };
        tally.Reasons["ambiguous: cutscene"] = 1;
        tally.ByTag["plain"] = 9;
        tally.ResolvedByTag["plain"] = 8;
        tally.BySource["DefaultTalk.Text"] = new SourceTally { Total = 10, Resolved = 8, NoChinese = 1, Unresolved = 1, Exact = 7, ExactTotal = 8, ExactById = 8, ExactByIdTotal = 9 };
        tally.Misses.Add(new Miss("Talk", "DefaultTalk.Text", Outcome.Unresolved, "plain", "Missed line", "ambiguous: cutscene"));
        tally.Misses.Add(new Miss("Talk", "DefaultTalk.Text", Outcome.NoEnglish, "plain", "Gap line"));
        tally.Differences.Add(("預期", "實際"));

        var results = new Dictionary<string, Tally> { ["Talk"] = tally };
        var baselinePath = Path.Combine(_root, "baseline.json");

        Report.WriteBaseline(baselinePath, "TC", results);
        Assert.Equal(0, Report.Gate(baselinePath, results));

        // Dropping text count by 1 fails the round-tripped gate.
        var regressed = new Dictionary<string, Tally>
        {
            ["Talk"] = new() { Resolved = 7, ResolvedById = 9, Exact = 7, ExactById = 8 },
        };
        Assert.Equal(1, Report.Gate(baselinePath, regressed));

        var outDir = Path.Combine(_root, "report");
        var runtimeOutcomes = new List<Runner.RuntimeOutcome>
        {
            new(new RuntimeCase("Talk", "Hello Y'shtola", "player-name", true), false),
            new(RuntimeCases.Labels[0], false),
        };

        Report.Write(outDir, "TC", "7.0", "en", results, runtimeOutcomes);

        var md = File.ReadAllText(Path.Combine(outDir, "coverage.md"));
        Assert.Contains("# Translation coverage", md);
        Assert.Contains("| Talk |", md);
        Assert.Contains("## Data gaps", md);
        Assert.Contains("## Talk: translated but different (text path)", md);
        Assert.Contains("## Talk: unresolved misses", md);
        Assert.Contains("## Runtime-built text", md);

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "coverage.json")));
        Assert.Equal("TC", doc.RootElement.GetProperty("Variant").GetString());
        Assert.Equal("en", doc.RootElement.GetProperty("Language").GetString());
        Assert.Equal(8, doc.RootElement.GetProperty("Components").GetProperty("Talk").GetProperty("Resolved").GetInt32());
    }

    // --- Program.Options ---

    [Fact]
    public void Options_Parse_ParsesAllSupportedFlagsAndNormalizesCase()
    {
        var opts = Coverage::Options.Parse(
        [
            "--audit-static",
            "--mode", "PAGE",
            "--data", "/tmp/data",
            "--fallback-data", "/tmp/fallback",
            "--en", "/tmp/en",
            "--out", "/tmp/out",
            "--variant", "CN",
            "--language", "JA",
            "--gate", "/tmp/gate.json",
            "--baseline", "/tmp/base.json",
            "--dump", "https://example.invalid/dump",
            "--list-sheets", "in-game",
            "--gaps",
            "--dry-run",
            "-h",
        ]);

        Assert.True(opts.AuditStatic);
        Assert.Equal("page", opts.Mode);
        Assert.Equal("/tmp/data", opts.DataDirectory);
        Assert.Equal("/tmp/fallback", opts.FallbackDataDirectory);
        Assert.Equal("/tmp/en", opts.EnDirectory);
        Assert.Equal("/tmp/out", opts.OutputDirectory);
        Assert.Equal("cn", opts.Variant);
        Assert.Equal("ja", opts.Language);
        Assert.Equal("/tmp/gate.json", opts.GatePath);
        Assert.Equal("/tmp/base.json", opts.BaselinePath);
        Assert.Equal("https://example.invalid/dump", opts.DumpBaseUrl);
        Assert.True(opts.ListSheets);
        Assert.Equal("in-game", opts.ListSheetsScope);
        Assert.True(opts.GapsOnly);
        Assert.True(opts.DryRun);
        Assert.True(opts.ShowHelp);
    }

    [Theory]
    [InlineData("--language", "zh")]
    [InlineData("--mode", "invalid")]
    [InlineData("--list-sheets", "bogus")]
    [InlineData("--data")]
    [InlineData("--unknown-flag")]
    public void Options_Parse_RejectsInvalidLanguageMissingValueOrUnknownFlag(params string[] args)
        => Assert.Throws<ArgumentException>(() => Coverage::Options.Parse(args));

    // --- EnCsvTable, NativePageEvaluator, InGameTextEvaluator, Two-Mode Report & GateV2 ---

    [Fact]
    public void EnCsvTable_ParsesNamedColumnsAndCandidateFallbacks()
    {
        var table = EnCsvTable.Parse("""
            key,0,1
            #,Name,Description
            int32,str,str
            1,"Potion","Restores HP."
            2,"","No name."
            """);

        Assert.Equal(2, table.RowCount);
        Assert.Equal("Potion", table.GetValue(1, "Name"));
        Assert.Equal("Restores HP.", table.GetValueOrFirst(1, "Missing", "Description"));
        Assert.Single(table.ReadColumn("Name"));
        Assert.Equal(2, table.ReadTwoColumns("Name", "Description").Count);
    }

    [Fact]
    public void NativePageEvaluator_ComputesWritableSlotsFallbackProtectionAndSchemaWarnings()
    {
        // Build synthetic EXH schemas for Status (2 slots: Name[0], Description[1]),
        // ConfigKey (2 slots: col 0 protected Label, col 1 Text), and ContentFinderCondition (1 slot -> out-of-range bilingual [1,2]).
        var statusSchema = ExhSchema.Parse(NativeTestData.BuildExh(8, [0, 4], [(1, 2)], 1));
        var configKeySchema = ExhSchema.Parse(NativeTestData.BuildExh(8, [0, 4], [(1, 1)], 1));
        var shortCfcSchema = ExhSchema.Parse(NativeTestData.BuildExh(4, [0], [(1, 1)], 1));

        var primary = new FakeRawSheetReader(
            schemas: new Dictionary<string, ExhSchema>(StringComparer.Ordinal)
            {
                ["Status"] = statusSchema,
                ["ConfigKey"] = configKeySchema,
                ["ContentFinderCondition"] = shortCfcSchema,
                ["CustomUnlistedSheet"] = statusSchema,
            },
            rows: new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
            {
                ["Status"] = new()
                {
                    [1] = [Encoding.UTF8.GetBytes("強化"), Encoding.UTF8.GetBytes("攻擊力提升。")],
                    [2] = [Encoding.UTF8.GetBytes(""), Encoding.UTF8.GetBytes("English only fallback test")],
                },
                ["ConfigKey"] = new()
                {
                    [1] = [Encoding.UTF8.GetBytes("KEY_JUMP"), Encoding.UTF8.GetBytes("跳躍")],
                },
                ["ContentFinderCondition"] = new()
                {
                    [1] = [Encoding.UTF8.GetBytes("CODE_1")],
                },
                ["CustomUnlistedSheet"] = new()
                {
                    [1] = [Encoding.UTF8.GetBytes("未分類名稱"), Encoding.UTF8.GetBytes("未分類說明")],
                },
            });

        var fallback = new FakeRawSheetReader(
            schemas: new Dictionary<string, ExhSchema>(StringComparer.Ordinal)
            {
                ["Status"] = statusSchema,
            },
            rows: new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
            {
                ["Status"] = new()
                {
                    [2] = [Encoding.UTF8.GetBytes("简体名称"), Encoding.UTF8.GetBytes("简体说明")],
                },
            });

        var result = new NativePageEvaluator(primary, fallback).Run();

        // StatusNames owns slot 0 only (bilingual): row 1 primary Han, row 2 fallback-filled Han.
        var statusNames = result.BySurface[TranslationSurface.StatusNames];
        Assert.Equal(2, statusNames.TotalCells);
        Assert.Equal(2, statusNames.TranslatedCells);
        Assert.Equal(1, statusNames.FallbackFilledCells);
        Assert.Equal(2, statusNames.BilingualCells);

        // StatusDescriptions owns slot 1 only (not bilingual): row 1 primary Han, row 2 fallback-filled Han.
        var statusDesc = result.BySurface[TranslationSurface.StatusDescriptions];
        Assert.Equal(2, statusDesc.TotalCells);
        Assert.Equal(2, statusDesc.TranslatedCells);
        Assert.Equal(1, statusDesc.FallbackFilledCells);
        Assert.Equal(0, statusDesc.BilingualCells);

        // ConfigKey col 0 is protected -> only slot 1 writable.
        var otherMenus = result.BySurface[TranslationSurface.OtherMenus];
        Assert.True(otherMenus.BySheet.TryGetValue("ConfigKey", out var configKeyTally));
        Assert.Equal(1, configKeyTally.WritableSlots);
        Assert.Equal(1, configKeyTally.ProtectedSlots);
        Assert.Equal(1, configKeyTally.TranslatedCells);

        // Short ContentFinderCondition schema triggers BilingualSlotOutOfRange warnings for slots 1 and 2.
        Assert.Contains(
            result.AllWarnings,
            static w => w.Sheet == "ContentFinderCondition" && w.Kind == "BilingualSlotOutOfRange");

        // Unlisted non-blocked sheet lands under Others.
        var others = result.BySurface[TranslationSurface.Others];
        Assert.Equal(1, others.DynamicSheets);
        Assert.Equal(2, others.TranslatedCells);
    }

    [Fact]
    public void InGameTextEvaluator_EvaluatesAllDynamicLookupsAndSkipsMacros()
    {
        var raw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Item"] = new() { [1] = [U("藥水"), U("藥水"), U("恢復體力。"), U("藥水")] },
            ["EventItemHelp"] = new() { [1] = [U("活動道具說明。")] },
            ["Action"] = new() { [1] = [U("先鋒劍")] },
            ["ActionTransient"] = new() { [1] = [U("發動物理攻擊。")] },
            ["Trait"] = new() { [1] = [U("力量提升")] },
            ["TraitTransient"] = new() { [1] = [U("力量增加。")] },
            ["Status"] = new() { [1] = [U("守護"), U("減輕傷害。")] },
            ["Quest"] = new() { [65537] = [U("冒險啟程")] },
            ["Leve"] = new() { [1] = [U("討伐任務"), U("討伐魔物。")] },
            ["JournalCategory"] = new() { [1] = [U("主線任務")] },
            ["ContentFinderCondition"] = new() { [1] = [U("CODE"), U("天然要害"), U("天然要害")] },
            ["ContentFinderConditionTransient"] = new() { [1] = [U("海盜巢穴。")] },
            ["ContentRoulette"] = new() { [1] = [U("練級隨機"), U("隨機"), U("隨機"), U("隨機副本說明。"), U("隨機")] },
            ["GilShop"] = new() { [1] = [U("購買道具")] },
            ["PlaceName"] = new() { [1] = [U("利姆薩·羅敏薩"), U("利姆薩·羅敏薩")] },
            ["Weather"] = new() { [1] = [U("晴朗"), U("萬里無雲。")] },
            ["Companion"] = new() { [1] = [U("陸行鳥寶寶"), U("陸行鳥寶寶")] },
            ["Mount"] = new() { [1] = [U("專屬陸行鳥"), U("專屬陸行鳥")] },
            ["AkatsukiNoteString"] = new() { [1] = [U("塔塔露")] },
            ["MYCWarResultNotebook"] = new() { [1] = [U("バイシャーエン"), U("拜沙延"), U("博茲雅領袖。")] },
            ["MainCommand"] = new() { [1] = [U("角色")] },
            ["ConfigKey"] = new() { [1] = [U("KEY_JUMP"), U("跳躍")] },
            ["Addon"] = new() { [1] = [U("確定")], [2] = [U("共 <IntegerParameter(1)> 個")] },
            ["LogMessage"] = new() { [1] = [U("登入成功。")], [2] = [U("獲得了 <StringParameter(1)>。")] },
        };

        var tables = new Dictionary<string, EnCsvTable>(StringComparer.Ordinal)
        {
            ["Item"] = EnCsvTable.Parse("#,Name,Description\n1,\"Potion\",\"Restores HP.\"\n"),
            ["EventItemHelp"] = EnCsvTable.Parse("#,Description\n1,\"Event help.\"\n"),
            ["Action"] = EnCsvTable.Parse("#,Name\n1,\"Fast Blade\"\n"),
            ["ActionTransient"] = EnCsvTable.Parse("#,Description\n1,\"Delivers an attack.\"\n"),
            ["Trait"] = EnCsvTable.Parse("#,Name\n1,\"Enhanced Strength\"\n"),
            ["TraitTransient"] = EnCsvTable.Parse("#,Description\n1,\"Increases strength.\"\n"),
            ["Status"] = EnCsvTable.Parse("#,Name,Description\n1,\"Rampart\",\"Reduces damage taken.\"\n"),
            ["Quest"] = EnCsvTable.Parse("#,Name,Id\n65537,\"Coming to Gridania\",\"ClsAcn001\"\n"),
            ["Leve"] = EnCsvTable.Parse("#,Name,Description\n1,\"Slay Beasts\",\"Defeat the beasts.\"\n"),
            ["JournalCategory"] = EnCsvTable.Parse("#,Name\n1,\"Main Scenario\"\n"),
            ["ContentFinderCondition"] = EnCsvTable.Parse("#,Name,NameShort\n1,\"Sastasha\",\"Sastasha\"\n"),
            ["ContentFinderConditionTransient"] = EnCsvTable.Parse("#,Description\n1,\"A pirate cove.\"\n"),
            ["ContentRoulette"] = EnCsvTable.Parse("#,Name,Category,Description,DutyType\n1,\"Leveling\",\"Roulette\",\"Random dungeon.\",\"Dungeon\"\n"),
            ["GilShop"] = EnCsvTable.Parse("#,Name\n1,\"Purchase Items\"\n"),
            ["PlaceName"] = EnCsvTable.Parse("#,Name,NameNoArticle\n1,\"Limsa Lominsa\",\"Limsa Lominsa\"\n"),
            ["Weather"] = EnCsvTable.Parse("#,Name,Description\n1,\"Clear Skies\",\"Not a cloud.\"\n"),
            ["Companion"] = EnCsvTable.Parse("#,Singular,Plural\n1,\"Baby Chocobo\",\"Baby Chocobos\"\n"),
            ["Mount"] = EnCsvTable.Parse("#,Singular,Plural\n1,\"Company Chocobo\",\"Company Chocobos\"\n"),
            ["AkatsukiNoteString"] = EnCsvTable.Parse("#,Text\n1,\"Tataru\"\n"),
            ["MYCWarResultNotebook"] = EnCsvTable.Parse("#,Name,Description\n1,\"Bajsaljen\",\"Leader of Bozja.\"\n"),
            ["MainCommand"] = EnCsvTable.Parse("#,Name\n1,\"Character\"\n"),
            ["ConfigKey"] = EnCsvTable.Parse("#,Text\n1,\"Jump\"\n"),
            ["Addon"] = EnCsvTable.Parse("#,Text\n1,\"Confirm\"\n2,\"Total <IntegerParameter(1)>\"\n"),
            ["LogMessage"] = EnCsvTable.Parse("#,Text\n1,\"Login successful.\"\n2,\"Obtained <StringParameter(1)>.\"\n"),
        };

        var questLookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(65537, "Coming to Gridania", "ClsAcn001")],
            englishLeves: [(1, "Slay Beasts", "Defeat the beasts.")],
            englishJournalCategories: [(1, "Main Scenario")],
            primaryRawSheets: raw);
        var dutyLookup = DutyLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishConditions: [(1, "Sastasha", "Sastasha")],
            englishConditionDescs: [(1, "A pirate cove.")],
            englishRoulettes: [(1, "Leveling", "Roulette", "Random dungeon.", "Dungeon")]);
        var shopLookup = ShopLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishShopSheets: new Dictionary<string, IReadOnlyList<(uint, string)>>
            {
                ["GilShop"] = [(1, "Purchase Items")],
            });
        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishPlaces: [(1, "Limsa Lominsa", "Limsa Lominsa")],
            englishWeathers: [(1, "Clear Skies", "Not a cloud.")]);
        var collectibleLookup = CollectibleLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishCompanions: [(1, "Baby Chocobo", "Baby Chocobos")],
            englishMounts: [(1, "Company Chocobo", "Company Chocobos")]);
        var codexLookup = CodexLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            fallbackRawSheets: null,
            akatsukiText: [(1, "Tataru")],
            mycNames: [(1, "Bajsaljen")],
            mycDescs: [(1, "Leader of Bozja.")]);
        var menuLookup = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishAddons: [(1, "Confirm", false), (2, "Total <IntegerParameter(1)>", true)],
            englishMainCommands: [(1, "Character")],
            englishConfigKeys: [(1, "Jump")]);
        var chatLogLookup = ChatLogLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishLogMessages: [(1, U("Login successful.")), (2, U("Obtained <StringParameter(1)>."))]);
        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishActions: [(1, "Fast Blade")],
            englishTraits: [(1, "Enhanced Strength")],
            englishCommands: [(1, "Character")],
            englishStatuses: [(1, "Rampart")],
            englishPlaces: [(1, "PlaceName", "Limsa Lominsa")],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: raw,
                QuestLookup: questLookup,
                DutyLookup: dutyLookup,
                MapLookup: mapLookup,
                ShopLookup: shopLookup,
                CollectibleLookup: collectibleLookup,
                CodexLookup: codexLookup,
                MenuLookup: menuLookup,
                ChatLogLookup: chatLogLookup,
                StatusDetails: [(1, "Rampart", "Reduces damage taken.")]));

        var bundle = new DynamicLookupBundle(
            surfaceLookup, questLookup, dutyLookup, shopLookup, mapLookup, collectibleLookup, codexLookup, menuLookup, chatLogLookup);

        var results = InGameTextEvaluator.EvaluateFromBundle(bundle, tables, raw);

        Assert.Equal(2, results[TranslationSurface.ItemDescriptions].Resolved);
        Assert.Equal(1, results[TranslationSurface.Shops].Resolved);
        Assert.Equal(2, results[TranslationSurface.Actions].Resolved);
        Assert.Equal(2, results[TranslationSurface.ActionDescriptions].Resolved);
        Assert.Equal(1, results[TranslationSurface.StatusNames].Resolved);
        Assert.Equal(1, results[TranslationSurface.StatusDescriptions].Resolved);
        Assert.Equal(2, results[TranslationSurface.Quests].Resolved);
        Assert.Equal(1, results[TranslationSurface.QuestDetails].Resolved);
        Assert.Equal(3, results[TranslationSurface.CodexAndNotes].Resolved);
        Assert.Equal(2, results[TranslationSurface.Map].Resolved);
        Assert.Equal(1, results[TranslationSurface.MinionsAndPets].Resolved);
        Assert.Equal(1, results[TranslationSurface.CollectibleNames].Resolved);
        Assert.Equal(3, results[TranslationSurface.Menus].Resolved); // MainCommand + ConfigKey slot 1 + static Addon
        Assert.Equal(1, results[TranslationSurface.Menus].Skipped);  // Macro Addon skipped
        Assert.Equal(2, results[TranslationSurface.Duties].Resolved);
        Assert.Equal(2, results[TranslationSurface.DutyDescriptions].Resolved);
        Assert.Equal(1, results[TranslationSurface.ChatLog].Resolved);
        Assert.Equal(1, results[TranslationSurface.ChatLog].Skipped); // Macro LogMessage skipped
    }

    [Fact]
    public void Report_WriteTwoMode_BaselineV2_And_GateV2_RoundTripAndCatchRegressions()
    {
        var audit = StaticAuditor.Run();
        var nativePage = new NativePageEvaluationResult(
            new Dictionary<TranslationSurface, NativePageComponentTally>
            {
                [TranslationSurface.StatusNames] = new() { StaticSheets = 1, TotalCells = 10, TranslatedCells = 9, NoChineseCells = 1 },
            },
            [new SchemaWarning("OtherMenus", "ConfigKey", "SuspiciousAsciiSlot", "slot 0 looks ASCII")]);
        var inGame = new Dictionary<TranslationSurface, Tally>
        {
            [TranslationSurface.Menus] = new() { Total = 10, Resolved = 8, ResolvedById = 8 },
        };

        var outDir = Path.Combine(_root, "two-mode-report");
        Report.WriteTwoMode(outDir, "TC", "7.0", "en", "both", audit, nativePage, inGame, null, null);

        var md = File.ReadAllText(Path.Combine(outDir, "coverage.md"));
        Assert.Contains("# Two-Mode Component Translation Coverage", md);
        Assert.Contains("## Schema and slot warnings", md);
        Assert.Contains("SuspiciousAsciiSlot", md);

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "coverage.json")));
        Assert.Equal(2, doc.RootElement.GetProperty("FormatVersion").GetInt32());
        Assert.Equal(41, doc.RootElement.GetProperty("StaticAudit").GetProperty("TotalSurfaces").GetInt32());

        var baselinePath = Path.Combine(_root, "baseline-v2.json");
        Report.WriteBaselineV2(baselinePath, "TC", audit, nativePage, inGame, null);
        Assert.Equal(0, Report.GateV2(baselinePath, audit, nativePage, inGame, null));

        // Regress NativePage count -> fails GateV2.
        var regressedPage = new NativePageEvaluationResult(
            new Dictionary<TranslationSurface, NativePageComponentTally>
            {
                [TranslationSurface.StatusNames] = new() { StaticSheets = 1, TotalCells = 10, TranslatedCells = 8, NoChineseCells = 2 },
            },
            []);
        Assert.Equal(1, Report.GateV2(baselinePath, audit, regressedPage, inGame, null));

        // Regress InGameText count -> fails GateV2.
        var regressedInGame = new Dictionary<TranslationSurface, Tally>
        {
            [TranslationSurface.Menus] = new() { Total = 10, Resolved = 7, ResolvedById = 7 },
        };
        Assert.Equal(1, Report.GateV2(baselinePath, audit, nativePage, regressedInGame, null));
    }

    [Fact]
    public void NativePageEvaluator_EmitsProtectedColumnNotStringWarningWhenProtectedColMissingFromStringColumns()
    {
        // ConfigKey col 0 is protected by NativeProtection.Default. Build a schema with 1 string col at index 1 only.
        // BuildExh creates string columns at index 0..n-1; use a 0-string-column schema for TextCommand (protects 5,6,8,9).
        var textCmdSchema = ExhSchema.Parse(NativeTestData.BuildExh(4, [0], [(1, 1)], 1));
        var primary = new FakeRawSheetReader(
            schemas: new Dictionary<string, ExhSchema>(StringComparer.Ordinal)
            {
                ["TextCommand"] = textCmdSchema,
            },
            rows: new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal));

        var result = new NativePageEvaluator(primary).Run();

        Assert.Contains(
            result.AllWarnings,
            static w => w.Component == "NativeProtection" && w.Sheet == "TextCommand" && w.Kind == "ProtectedColumnNotString");
    }

    [Fact]
    public void InGameTextEvaluator_SubtitlesCheckHanAndInteractablesAggregateAllThreeSources()
    {
        var subtitleSchema = ExhSchema.Parse(NativeTestData.BuildExh(4, [0], [(1, 1)], 1));
        var raw = new FakeRawSheetReader(
            schemas: new Dictionary<string, ExhSchema>(StringComparer.Ordinal)
            {
                ["MovieSubtitle"] = subtitleSchema,
            },
            rows: new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
            {
                ["MovieSubtitle"] = new()
                {
                    [1] = [U("歡迎來到艾歐澤亞。")],
                    [2] = [U("English only subtitle")],
                    [3] = [U("   ")],
                },
            });

        var subtitles = InGameTextEvaluator.CreateEmptyOrFromSubtitles(raw);
        Assert.Equal(2, subtitles.Total);
        Assert.Equal(1, subtitles.Resolved);
        Assert.Equal(1, subtitles.ResolvedById);
        Assert.Equal(1, subtitles.NoChinese);

        var nameplates = new Tally();
        nameplates.BySource["EObjName.Singular"] = new SourceTally { Total = 4, Resolved = 4 };
        nameplates.BySource["Treasure.Unknown0"] = new SourceTally { Total = 2, Resolved = 1, Unresolved = 1 };
        var map = new Tally();
        map.BySource["GatheringPointName.Singular"] = new SourceTally { Total = 3, Resolved = 2, NoChinese = 1 };

        var interactables = InGameTextEvaluator.EvaluateStoreInteractables(
            new Dictionary<string, Tally>(StringComparer.Ordinal) { ["Nameplates"] = nameplates },
            map);
        Assert.Equal(9, interactables.Total);
        Assert.Equal(7, interactables.Resolved);
        Assert.Equal(7, interactables.ResolvedById);
        Assert.Equal(1, interactables.Unresolved);
        Assert.Equal(1, interactables.NoChinese);
        Assert.Equal(3, interactables.BySource.Count);
    }

    [Fact]
    public void InGameTextEvaluator_TracksResolvedShowEnglishSeparatelyForExtraActionsAndStatusNames()
    {
        var raw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["GeneralAction"] = new() { [4] = [U("衝刺")] },
            ["PetAction"] = new() { [1] = [U("移動")] },
            ["Perform"] = new() { [1] = [U("INTERNAL"), U("豎琴")] },
            ["Status"] = new() { [1] = [U("守護"), U("減輕傷害。")] },
        };
        var tables = new Dictionary<string, EnCsvTable>(StringComparer.Ordinal)
        {
            ["GeneralAction"] = EnCsvTable.Parse("#,Name\n4,\"Sprint\"\n"),
            ["PetAction"] = EnCsvTable.Parse("#,Name\n1,\"Move\"\n"),
            ["Perform"] = EnCsvTable.Parse("#,Name\n1,\"Harp\"\n"),
            ["Status"] = EnCsvTable.Parse("#,Name,Description\n1,\"Rampart\",\"Reduces damage taken.\"\n"),
        };

        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishActions: [],
            englishTraits: [],
            englishCommands: [],
            englishStatuses: [(1, "Rampart")],
            englishPlaces: [],
            linkedGeneralActions: [(4, 3, "Sprint")],
            linkedPetActions: [(1, 0, "Move")],
            extras: new NativeSurfaceExtraSheets(
                Performs: [(1, "Harp", "INTERNAL")],
                PrimaryRawSheets: raw,
                StatusDetails: [(1, "Rampart", "Reduces damage taken.")]));

        var bundle = new DynamicLookupBundle(
            surfaceLookup,
            QuestLookup.Empty,
            DutyLookup.Empty,
            ShopLookup.Empty,
            MapLookup.Empty,
            CollectibleLookup.Empty,
            CodexLookup.Empty,
            MenuLookup.Empty,
            ChatLogLookup.Empty);

        var results = InGameTextEvaluator.EvaluateFromBundle(bundle, tables, raw);
        var actions = results[TranslationSurface.Actions];
        Assert.Equal(3, actions.Total);
        Assert.Equal(3, actions.Resolved);
        Assert.Equal(3, actions.ResolvedById);
        Assert.Equal(3, actions.ResolvedShowEnglish);

        var statuses = results[TranslationSurface.StatusNames];
        Assert.Equal(1, statuses.Resolved);
        Assert.Equal(1, statuses.ResolvedById);
        Assert.Equal(1, statuses.ResolvedShowEnglish);
    }

    private static byte[] U(string text) => Encoding.UTF8.GetBytes(text);

    private sealed class FakeRawSheetReader : INativeRawSheetReader
    {
        private readonly Dictionary<string, ExhSchema> _schemas;
        private readonly Dictionary<string, Dictionary<uint, byte[][]>> _rows;

        public FakeRawSheetReader(
            Dictionary<string, ExhSchema> schemas,
            Dictionary<string, Dictionary<uint, byte[][]>> rows)
        {
            _schemas = schemas;
            _rows = rows;
        }

        public IReadOnlyList<string> ListSheets() => [.. _schemas.Keys];

        public bool TryGetSchema(string sheet, out ExhSchema schema) => _schemas.TryGetValue(sheet, out schema!);

        public Dictionary<uint, byte[][]>? ReadSheetStrings(string sheet) => _rows.GetValueOrDefault(sheet);
    }

    private string WriteCsv(string nameOrPath, string content)
    {
        var path = Path.IsPathRooted(nameOrPath) ? nameOrPath : Path.Combine(_root, nameOrPath);
        File.WriteAllText(path, content);
        return path;
    }
}
