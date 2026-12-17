extern alias Coverage;

using System.Text.Json;
using Coverage::Sinophone.Coverage;
using Sinophone.Data;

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
            "--data", "/tmp/data",
            "--en", "/tmp/en",
            "--out", "/tmp/out",
            "--variant", "CN",
            "--language", "JA",
            "--gate", "/tmp/gate.json",
            "--baseline", "/tmp/base.json",
            "--dump", "https://example.invalid/dump",
            "--list-sheets",
            "--gaps",
            "--dry-run",
            "-h",
        ]);

        Assert.Equal("/tmp/data", opts.DataDirectory);
        Assert.Equal("/tmp/en", opts.EnDirectory);
        Assert.Equal("/tmp/out", opts.OutputDirectory);
        Assert.Equal("cn", opts.Variant);
        Assert.Equal("ja", opts.Language);
        Assert.Equal("/tmp/gate.json", opts.GatePath);
        Assert.Equal("/tmp/base.json", opts.BaselinePath);
        Assert.Equal("https://example.invalid/dump", opts.DumpBaseUrl);
        Assert.True(opts.ListSheets);
        Assert.True(opts.GapsOnly);
        Assert.True(opts.DryRun);
        Assert.True(opts.ShowHelp);
    }

    [Theory]
    [InlineData("--language", "zh")]
    [InlineData("--data")]
    [InlineData("--unknown-flag")]
    public void Options_Parse_RejectsInvalidLanguageMissingValueOrUnknownFlag(params string[] args)
        => Assert.Throws<ArgumentException>(() => Coverage::Options.Parse(args));

    private string WriteCsv(string nameOrPath, string content)
    {
        var path = Path.IsPathRooted(nameOrPath) ? nameOrPath : Path.Combine(_root, nameOrPath);
        File.WriteAllText(path, content);
        return path;
    }
}
