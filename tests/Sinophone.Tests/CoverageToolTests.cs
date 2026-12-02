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
}
