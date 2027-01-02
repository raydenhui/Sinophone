using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Sinophone.Data;
using Sinophone.Diagnostics;

namespace Sinophone.Tests;

/// <summary>
/// Case building: the fixed sample, the filters that keep markup and very long lines out, and
/// the length labels a run filters on.
/// </summary>
public class HarnessCatalogTests
{
    [Fact]
    public void BuiltIn_HasCasesForBothImplementedSurfaces()
    {
        Assert.Contains(HarnessCatalog.BuiltIn, static harnessCase => harnessCase.Surface == HarnessSurface.Talk);
        Assert.Contains(HarnessCatalog.BuiltIn, static harnessCase => harnessCase.Surface == HarnessSurface.ChatBubble);
    }

    [Fact]
    public void BuiltIn_IdsAreUnique()
    {
        var ids = HarnessCatalog.BuiltIn.Select(static harnessCase => harnessCase.Id).ToArray();

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void BuiltIn_HasEveryLengthTag()
    {
        Assert.Contains(HarnessCatalog.BuiltIn, static harnessCase => harnessCase.HasTag("short"));
        Assert.Contains(HarnessCatalog.BuiltIn, static harnessCase => harnessCase.HasTag("typical"));
        Assert.Contains(HarnessCatalog.BuiltIn, static harnessCase => harnessCase.HasTag("long"));
    }

    [Theory]
    [InlineData("Short line.", "short")]
    [InlineData("", "short")]
    [InlineData("A line that is one hundred and sixty characters or fewer and is counted as a typical dialogue line.", "typical")]
    public void LengthTag_NamesTheLength(string english, string expected)
        => Assert.Equal(expected, HarnessCatalog.LengthTag(english));

    [Fact]
    public void LengthTag_CallsAVeryLongLineLong()
        => Assert.Equal("long", HarnessCatalog.LengthTag(new string('a', 161)));

    [Fact]
    public void FromPairs_BuildsOneCasePerPair()
    {
        var cases = HarnessCatalog.FromPairs(HarnessSurface.Talk,
        [
            ("Hello", "你好"),
            ("Bye", "再見"),
        ]);

        Assert.Equal(2, cases.Count);
        Assert.Equal(new[] { "Hello", "Bye" }, cases.Select(static harnessCase => harnessCase.English).ToArray());
        Assert.Equal(new string?[] { "你好", "再見" }, cases.Select(static harnessCase => harnessCase.ExpectedChinese).ToArray());
    }

    [Fact]
    public void FromPairs_UsesTheSurfaceInTheId()
    {
        var cases = HarnessCatalog.FromPairs(HarnessSurface.ChatBubble, [("Hello", "你好")]);

        Assert.StartsWith("chatbubble-", cases[0].Id);
    }

    [Fact]
    public void FromPairs_TagsEachCaseByLength()
    {
        var cases = HarnessCatalog.FromPairs(HarnessSurface.Talk,
        [
            ("Hi", "嗨"),
            (new string('a', 200), "长"),
        ]);

        Assert.True(cases[0].HasTag("short"));
        Assert.True(cases[1].HasTag("long"));
    }

    [Fact]
    public void FromPairs_StopsAtTheLimit()
    {
        var pairs = Enumerable.Range(0, 50).Select(index => ($"Line {index}", $"行{index}"));

        var cases = HarnessCatalog.FromPairs(HarnessSurface.Talk, pairs, limit: 5);

        Assert.Equal(5, cases.Count);
    }

    [Fact]
    public void FromPairs_DropsEmptyHalves()
    {
        var cases = HarnessCatalog.FromPairs(HarnessSurface.Talk,
        [
            ("Hello", ""),
            ("", "你好"),
            ("Bye", "再見"),
        ]);

        Assert.Equal(new[] { "Bye" }, cases.Select(static harnessCase => harnessCase.English).ToArray());
    }

    [Fact]
    public void FromPairs_DropsMacroLines()
    {
        var cases = HarnessCatalog.FromPairs(HarnessSurface.Talk,
        [
            ("<Sheet(Item,1,0)> crate", "箱子"),
            ("Plain line", "普通的一行"),
        ]);

        Assert.Equal(new[] { "Plain line" }, cases.Select(static harnessCase => harnessCase.English).ToArray());
    }

    [Fact]
    public void FromPairs_DropsALineWhoseTranslationHoldsAMacro()
    {
        var cases = HarnessCatalog.FromPairs(HarnessSurface.Talk,
        [
            ("Plain line", "<StringParameter(1)>你好"),
        ]);

        Assert.Empty(cases);
    }

    [Fact]
    public void FromPairs_DropsLinesOverTheLimit()
    {
        var pairs = new[] { (new string('a', 500), "长"), ("Short", "短") };

        var cases = HarnessCatalog.FromPairs(HarnessSurface.Talk, pairs, maxEnglish: 400);

        Assert.Equal(new[] { "Short" }, cases.Select(static harnessCase => harnessCase.English).ToArray());
    }

    [Fact]
    public void FromPairs_KeepsTheFirstOfADuplicateEnglishLine()
    {
        var cases = HarnessCatalog.FromPairs(HarnessSurface.Talk,
        [
            ("Hello", "你好"),
            ("Hello", "您好"),
        ]);

        Assert.Single(cases);
        Assert.Equal("你好", cases[0].ExpectedChinese);
    }

    [Fact]
    public void FromPairs_WithNoPairs_ReturnsNothing()
        => Assert.Empty(HarnessCatalog.FromPairs(HarnessSurface.Talk, []));

    [Fact]
    public void FromPairs_WithAZeroLimit_ReturnsNothing()
    {
        var cases = HarnessCatalog.FromPairs(HarnessSurface.Talk, [("Hello", "你好")], limit: 0);

        Assert.Empty(cases);
    }

    [Fact]
    public void FromStore_WithNoStore_ReturnsNothing()
        => Assert.Empty(HarnessCatalog.FromStore(HarnessSurface.Talk, null));

    [Fact]
    public void FromStore_SamplesPopulatedStoreFiltersMacrosAndRespectsLimit()
    {
        var englishRows = new Dictionary<uint, string[]>();
        var chineseRows = new Dictionary<string, object>();
        for (uint i = 1; i <= 25; i++)
        {
            englishRows[i] = [$"Dialogue line {i:00}."];
            chineseRows[i.ToString()] = new Dictionary<string, string[]> { ["Text[0]"] = [$"對話行{i:00}。"] };
        }

        // Add a row whose Chinese contains a macro leak that FromPairs must filter out.
        englishRows[26] = ["Macro leak line."];
        chineseRows["26"] = new Dictionary<string, string[]> { ["Text[0]"] = ["<StringParameter(1)>洩漏"] };

        var descriptor = new FakeSheetDescriptor("DefaultTalk", "Text[0]", false, englishRows);
        var json = JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "TC",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, object> { ["DefaultTalk"] = chineseRows },
            Scripts = new Dictionary<string, ScriptEntry>(),
        });
        var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
            writer.Write(json);
        stream.Position = 0;

        var store = TranslationStore.Load([descriptor], ChineseVariant.Traditional, false, _ => stream, new FakePluginLog())!;

        Assert.Empty(HarnessCatalog.FromStore(HarnessSurface.Talk, store, limit: 0));
        Assert.Empty(HarnessCatalog.FromStore(HarnessSurface.Talk, store, limit: -5));

        var sampled = HarnessCatalog.FromStore(HarnessSurface.Talk, store, limit: 5);
        Assert.Equal(5, sampled.Count);
        Assert.All(sampled, c =>
        {
            Assert.Equal(HarnessSurface.Talk, c.Surface);
            Assert.NotNull(c.ExpectedChinese);
            Assert.DoesNotContain("Macro leak", c.English);
        });
    }

    [Fact]
    public void SingleLine_TakesTheFirstCase()
    {
        var cases = HarnessCatalog.FromPairs(HarnessSurface.Talk, [("Hello", "你好"), ("Bye", "再見")]);

        var single = HarnessCatalog.SingleLine(cases);

        Assert.Single(single);
        Assert.Equal("Hello", single[0].English);
    }

    [Fact]
    public void SingleLine_LeavesAnEmptyOrOneCaseListAlone()
    {
        Assert.Empty(HarnessCatalog.SingleLine([]));

        var one = HarnessCatalog.FromPairs(HarnessSurface.Talk, [("Hello", "你好")]);
        Assert.Same(one, HarnessCatalog.SingleLine(one));
    }

    [Fact]
    public void BuiltIn_IncludesBattleTalkSelectionAndCompatibleNative()
    {
        Assert.Contains(HarnessCatalog.BuiltIn, static harnessCase => harnessCase.Surface == HarnessSurface.BattleTalk);
        Assert.Contains(HarnessCatalog.BuiltIn, static harnessCase => harnessCase.Surface == HarnessSurface.Selection);
        Assert.Contains(HarnessCatalog.BuiltIn, static harnessCase => harnessCase.Surface == HarnessSurface.CompatibleNative);
    }

    [Fact]
    public void QueuedBattleTalk_ReturnsTwoQueuedCases()
    {
        var queued = HarnessCatalog.QueuedBattleTalk();

        Assert.Equal(2, queued.Count);
        Assert.All(queued, static c =>
        {
            Assert.Equal(HarnessSurface.BattleTalk, c.Surface);
            Assert.True(c.HasTag("queued"));
        });
    }

    [Fact]
    public void ArmedSelection_ChecksPostDrawRestore()
    {
        var cases = HarnessCatalog.ArmedSelection();

        var single = Assert.Single(cases);
        Assert.Equal(HarnessSurface.Selection, single.Surface);
        Assert.Equal(HarnessCheck.All, single.Checks);
        Assert.True(single.Checks.HasFlag(HarnessCheck.PostDrawRestored));
    }

    [Fact]
    public void ArmedCompatibleNative_TogglesPostDrawRestoreFlagAndSetsAddonName()
    {
        var withRestore = Assert.Single(HarnessCatalog.ArmedCompatibleNative("Shop", checkPostDrawRestore: true));
        Assert.Equal("Shop", withRestore.Name);
        Assert.True(withRestore.Checks.HasFlag(HarnessCheck.PostDrawRestored));

        var withoutRestore = Assert.Single(HarnessCatalog.ArmedCompatibleNative("Journal", checkPostDrawRestore: false));
        Assert.Equal("Journal", withoutRestore.Name);
        Assert.False(withoutRestore.Checks.HasFlag(HarnessCheck.PostDrawRestored));
    }
}
