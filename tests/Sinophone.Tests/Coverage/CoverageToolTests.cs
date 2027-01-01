extern alias Coverage;

using Coverage::Sinophone.Coverage;

namespace Sinophone.Tests;

public class CoverageToolTests
{
    [Fact]
    public void Sources_CountAddonOnlyUnderSelection()
    {
        Assert.DoesNotContain(Sources.All, source => source.Sheet == "Addon" && source.Component == "Talk");
        Assert.Single(Sources.All, source => source.Sheet == "Addon" && source.Component == "Selection");
    }

    [Fact]
    public void Sources_MeasureWarpAsSelection()
    {
        Assert.Contains(Sources.All, source => source.Sheet == "Warp" && source.Component == "Selection");
    }

    [Fact]
    public void Sources_MeasureGimmickBillAsTalk()
    {
        Assert.Contains(Sources.All, source => source.Sheet == "GimmickBill" && source.Component == "Talk");
    }

    [Fact]
    public void Sources_DoNotMeasureEventItemAsAnItemSurface()
    {
        Assert.DoesNotContain(
            Sources.All,
            source => source.Sheet == "EventItem" && source.Component.Length > 0);
    }

    [Fact]
    public void Sources_GiveEveryUnmeasuredSheetAReason()
    {
        Assert.All(
            Sources.All.Where(source => source.Component.Length == 0),
            source => Assert.False(string.IsNullOrWhiteSpace(source.Reason), source.ToString()));
    }

    [Theory]
    [InlineData("TEXT_CHOCOBOTAXISTAND_00000_HELP5")]
    [InlineData("TEXT_X_TYPE5")]
    [InlineData("TEXT_X_000_010")]
    [InlineData("TEXT_X_SYSTEM")]
    public void SpeakerOf_RejectsANonNameToken(string key)
    {
        Assert.Null(Runner.SpeakerOf(key));
    }

    [Theory]
    [InlineData("TEXT_VOICEMAN_06006_005320_ALPHINAUD", "Alphinaud")]
    [InlineData("TEXT_X_005320_JULLUS", "Jullus")]
    public void SpeakerOf_KeepsARealNameToken(string key, string expected)
    {
        Assert.Equal(expected, Runner.SpeakerOf(key));
    }

    [Fact]
    public void DifferenceClass_FlagsARuntimeValue()
    {
        Assert.Equal(
            "runtime value or macro",
            Report.DifferenceClass("確定要使用<Sheet(Item,1,0)/>嗎？", "確定要使用銅礦嗎？"));
    }

    [Fact]
    public void DifferenceClass_FlagsADifferentLine()
    {
        Assert.Equal("different line", Report.DifferenceClass("交易", "申請交易"));
    }

    [Fact]
    public void Gate_PassesWhenEveryCountMatches()
    {
        var path = WriteBaseline("""
            {"Components":{"Talk":{"Resolved":9,"ResolvedById":9,"Exact":8,"ExactById":8}}}
            """);

        try
        {
            var results = new Dictionary<string, Tally>
            {
                ["Talk"] = new() { Resolved = 9, ResolvedById = 9, Exact = 8, ExactById = 8 },
            };

            Assert.Equal(0, Report.Gate(path, results));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Gate_FailsWhenExactDrops()
    {
        var path = WriteBaseline("""
            {"Components":{"Talk":{"Resolved":9,"ResolvedById":9,"Exact":8,"ExactById":8}}}
            """);

        try
        {
            var results = new Dictionary<string, Tally>
            {
                ["Talk"] = new() { Resolved = 9, ResolvedById = 9, Exact = 7, ExactById = 8 },
            };

            Assert.Equal(1, Report.Gate(path, results));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Gate_FailsWhenExactByIdDrops()
    {
        var path = WriteBaseline("""
            {"Components":{"Talk":{"Resolved":9,"ResolvedById":9,"Exact":8,"ExactById":8}}}
            """);

        try
        {
            var results = new Dictionary<string, Tally>
            {
                ["Talk"] = new() { Resolved = 9, ResolvedById = 9, Exact = 8, ExactById = 7 },
            };

            Assert.Equal(1, Report.Gate(path, results));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Gate_IgnoresAnOldBaselineWithoutExact()
    {
        var path = WriteBaseline("""
            {"Components":{"Talk":{"Resolved":9,"ResolvedById":9}}}
            """);

        try
        {
            var results = new Dictionary<string, Tally>
            {
                ["Talk"] = new() { Resolved = 9, ResolvedById = 9, Exact = 0, ExactById = 0 },
            };

            Assert.Equal(0, Report.Gate(path, results));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WriteGaps_WritesTheRowAndSlot()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sinophone-gaps-" + Guid.NewGuid().ToString("N"));
        var tally = new Tally();
        tally.Gaps.Add(new DialogueGap(
            "Talk",
            "DefaultTalk",
            "Text",
            589949,
            1,
            "It used to be situated in the western part of the city."));

        var results = new Dictionary<string, Tally> { ["Talk"] = tally };

        try
        {
            Report.WriteGaps(directory, "TC", "v1", "en", results);

            var markdown = File.ReadAllText(Path.Combine(directory, "gaps.md"));
            Assert.Contains("589949", markdown);
            Assert.Contains("It used to be", markdown);

            var json = File.ReadAllText(Path.Combine(directory, "gaps.json"));
            Assert.Contains("\"RowId\": 589949", json);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static string WriteBaseline(string json)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void FillUnknownPlaceholders_ReplacesTheDumpPlaceholder()
    {
        Assert.Equal("Duty 42", Dynamic.FillUnknownPlaceholders("Duty UNKNOWN"));
        Assert.True(Dynamic.IsRuntimeLabel("Lv. UNKNOWN"));
        Assert.False(Dynamic.IsRuntimeLabel("Duty 42"));
    }

    [Fact]
    public void Sources_SheetsForScope_CoversStoreInGamePageAndAll()
    {
        var store = Sources.SheetsForScope("store").ToHashSet(StringComparer.Ordinal);
        var inGame = Sources.SheetsForScope("in-game").ToHashSet(StringComparer.Ordinal);
        var page = Sources.SheetsForScope("page").ToHashSet(StringComparer.Ordinal);
        var all = Sources.SheetsForScope("all").ToHashSet(StringComparer.Ordinal);

        Assert.Equal(59, store.Count);
        Assert.Contains("Error", store);
        Assert.Contains("Lobby", store);
        Assert.True(inGame.IsSupersetOf(store));
        Assert.Contains("ConfigKey", inGame);
        Assert.Contains("LogFilter", inGame);
        Assert.Contains("LogKind", inGame);
        Assert.Contains("LogMessage", inGame);
        Assert.Contains("WKSMissionText", inGame);
        Assert.Contains("ExVersion", inGame);
        Assert.Contains("ContentFinderConditionTransient", inGame);
        Assert.True(page.Count >= 400);
        Assert.True(all.IsSupersetOf(inGame));
        Assert.True(all.IsSupersetOf(page));
        Assert.Throws<ArgumentException>(() => Sources.SheetsForScope("bogus").ToList());
    }

    [Fact]
    public void NativePageEvaluator_CheckSlotCjkInversion_CatchesConfigKeyAsciiSlotZeroBug()
    {
        // Simulate ConfigKey.exh where slot 0 is internal ASCII Label and slot 1 is Chinese Text (PR #390 bug class).
        var rows = new List<string[]>();
        for (var i = 0; i < 30; i++)
            rows.Add([$"SYS_CONFIG_KEY_{i:D3}", $"系統設定項目{i}"]);

        // Claiming slot 0 must trigger SuspiciousAsciiSlot warning pointing at slot 1.
        var badWarnings = NativePageEvaluator.CheckSlotCjkInversion("OtherMenus", "ConfigKey", [0], rows);
        var warning = Assert.Single(badWarnings);
        Assert.Equal("SuspiciousAsciiSlot", warning.Kind);
        Assert.Equal("ConfigKey", warning.Sheet);
        Assert.Contains("slot 0", warning.Detail);
        Assert.Contains("slot 1", warning.Detail);

        // Claiming slot 1 (the localized display column) must emit zero warnings.
        var goodWarnings = NativePageEvaluator.CheckSlotCjkInversion("OtherMenus", "ConfigKey", [1], rows);
        Assert.Empty(goodWarnings);
    }

    [Fact]
    public void StaticAuditor_WriteReport_ProducesValidMarkdownAndJson()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sinophone-static-audit-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = StaticAuditor.Run();
            Assert.Empty(report.Errors);

            using var sw = new StringWriter();
            StaticAuditor.PrintSummary(report, sw);
            Assert.Contains("Static coverage audit: 41 surfaces", sw.ToString());
            Assert.Contains("Errors: 0", sw.ToString());

            StaticAuditor.WriteReport(directory, report);
            var md = File.ReadAllText(Path.Combine(directory, "static-audit.md"));
            var json = File.ReadAllText(Path.Combine(directory, "static-audit.json"));

            Assert.Contains("# Static Component Coverage Audit", md);
            Assert.Contains("| `Menus` |", md);
            Assert.Contains("| `OtherMenus` |", md);
            Assert.Contains("\"FormatVersion\": 2", json);
            Assert.Contains("\"TotalSurfaces\": 41", json);
            Assert.Contains("\"ErrorCount\": 0", json);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void NativePageEvaluator_DecodePlainTextAndContainsHan_HandlePackedUIntAndAstralCJK()
    {
        // SeString macro with 220-byte payload (> 0xCE, so encoded as 0xF0 0xDC), followed by UTF-8 "abc".
        var raw = new List<byte> { 0x02, 0x08 };
        Assert.True(Sinophone.Native.NativeSeString.TryWritePackedUInt(raw, 220));
        for (var i = 0; i < 220; i++)
            raw.Add((byte)'X');
        raw.Add(0x03);
        raw.AddRange("abc"u8);
        Assert.Equal("abc", NativePageEvaluator.DecodePlainText(raw.ToArray()));

        // CJK Unified Ideographs Extension B (U+20000) surrogate pair.
        Assert.True(NativePageEvaluator.ContainsHan("\U00020000"));
        Assert.False(NativePageEvaluator.ContainsHan("English 123"));
    }

    [Fact]
    public void Options_Parse_ValidatesVariantAndReadsGameSqPack()
    {
        Assert.Throws<ArgumentException>(() => Coverage::Options.Parse(["--variant", "jp"]));
        var opts = Coverage::Options.Parse(["--variant", "cn", "--game-sqpack", "/tmp/sqpack"]);
        Assert.Equal("cn", opts.Variant);
        Assert.Equal("/tmp/sqpack", opts.GameSqPackDirectory);
    }

    [Fact]
    public void Report_GateV2_CatchesStaticAuditSchemaWarningsAndOptionalInGameRegressions()
    {
        var audit = StaticAuditor.Run();
        var nativePage = new NativePageEvaluationResult([], []);
        var inGame = new Dictionary<Sinophone.Display.TranslationSurface, Tally>
        {
            [Sinophone.Display.TranslationSurface.Actions] = new()
            {
                Total = 10,
                Resolved = 8,
                ResolvedById = 8,
                ResolvedShowEnglish = 7,
                Exact = 6,
                ExactById = 6,
            },
        };

        var baselinePath = WriteBaseline($$"""
            {
              "FormatVersion": 2,
              "StaticAudit": {
                "TotalSurfaces": {{audit.Surfaces.Count}},
                "TotalPageComponents": {{audit.TotalPageComponents}},
                "TotalInGameTextSurfaces": {{audit.TotalInGameTextSurfaces}},
                "TotalOverlaySurfaces": {{audit.TotalOverlaySurfaces}},
                "TotalSupersededSurfaces": {{audit.TotalSupersededSurfaces}},
                "TotalStaticSheetRules": {{audit.TotalStaticSheetRules + 1}}
              },
              "SchemaWarningCount": 0,
              "InGameText": {
                "Actions": { "Resolved": 8, "ResolvedById": 8, "ResolvedShowEnglish": 7, "Exact": 6, "ExactById": 6 }
              }
            }
            """);

        try
        {
            // StaticAudit.TotalStaticSheetRules drop fails GateV2.
            Assert.Equal(1, Report.GateV2(baselinePath, audit, nativePage, inGame, null));

            // Matching StaticAudit with increased SchemaWarningCount fails GateV2.
            File.WriteAllText(baselinePath, $$"""
                {
                  "FormatVersion": 2,
                  "StaticAudit": {
                    "TotalSurfaces": {{audit.Surfaces.Count}},
                    "TotalStaticSheetRules": {{audit.TotalStaticSheetRules}}
                  },
                  "SchemaWarningCount": 0,
                  "InGameText": {
                    "Actions": { "Resolved": 8, "ResolvedById": 8, "ResolvedShowEnglish": 7, "Exact": 6, "ExactById": 6 }
                  }
                }
                """);
            var warnPage = new NativePageEvaluationResult([], [new SchemaWarning("S", "Sh", "K", "D")]);
            Assert.Equal(1, Report.GateV2(baselinePath, audit, warnPage, inGame, null));

            // Regress ResolvedShowEnglish / Exact / ExactById individually.
            var dropShowEn = new Dictionary<Sinophone.Display.TranslationSurface, Tally>
            {
                [Sinophone.Display.TranslationSurface.Actions] = new() { Resolved = 8, ResolvedById = 8, ResolvedShowEnglish = 6, Exact = 6, ExactById = 6 },
            };
            Assert.Equal(1, Report.GateV2(baselinePath, audit, nativePage, dropShowEn, null));

            var dropExact = new Dictionary<Sinophone.Display.TranslationSurface, Tally>
            {
                [Sinophone.Display.TranslationSurface.Actions] = new() { Resolved = 8, ResolvedById = 8, ResolvedShowEnglish = 7, Exact = 5, ExactById = 6 },
            };
            Assert.Equal(1, Report.GateV2(baselinePath, audit, nativePage, dropExact, null));

            var dropExactById = new Dictionary<Sinophone.Display.TranslationSurface, Tally>
            {
                [Sinophone.Display.TranslationSurface.Actions] = new() { Resolved = 8, ResolvedById = 8, ResolvedShowEnglish = 7, Exact = 6, ExactById = 5 },
            };
            Assert.Equal(1, Report.GateV2(baselinePath, audit, nativePage, dropExactById, null));

            Assert.Equal(0, Report.GateV2(baselinePath, audit, nativePage, inGame, null));
        }
        finally
        {
            File.Delete(baselinePath);
        }
    }
}
