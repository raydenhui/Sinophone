using System.Text;
using Sinophone.Data;

namespace Sinophone.Tests;

public class NameIndexTests
{
    [Fact]
    public void Match_IgnoresCase()
    {
        var index = new NameIndex();
        index.AddText("skywatcher", "眺望者");

        Assert.Equal(NameMatch.Exact, index.Match("Skywatcher", out var name, out _));
        Assert.Equal("眺望者", name);
    }

    [Theory]
    [InlineData("Pattin?")]
    [InlineData("Pattin!")]
    [InlineData("Pattin.")]
    [InlineData("Pattin？")]
    [InlineData("Pattin！")]
    [InlineData("Pattin。")]
    [InlineData("Pattin…")]
    [InlineData("Pattin?!…")]
    public void Match_TrimsTrailingPunctuation(string input)
    {
        var index = new NameIndex();
        index.AddText("Pattin", "帕汀");

        Assert.Equal(NameMatch.Trimmed, index.Match(input, out var name, out var matchedKey));
        Assert.Equal("帕汀", name);
        Assert.Equal("Pattin", matchedKey);
    }

    [Fact]
    public void Match_DoesNotTrimWhenTheTrimmedKeyIsEmpty()
    {
        var index = new NameIndex();
        index.AddText("Pattin", "帕汀");

        Assert.Equal(NameMatch.None, index.Match("?!", out _, out _));
    }

    [Fact]
    public void Match_ReportsTheKeyItUsed()
    {
        var index = new NameIndex();
        index.AddText("Pattin", "帕汀");

        Assert.Equal(NameMatch.Exact, index.Match("Pattin", out _, out var matchedKey));
        Assert.Equal("Pattin", matchedKey);
    }

    [Fact]
    public void AddIfMissing_KeepsTheExistingName()
    {
        var index = new NameIndex();
        index.AddText("All", "所有人");
        index.AddIfMissing("All", "大家");

        Assert.Equal(NameMatch.Exact, index.Match("All", out var name, out _));
        Assert.Equal("所有人", name);
    }

    [Fact]
    public void AddText_PrefersChineseOverJapanese_RegardlessOfOrder()
    {
        var kanaFirst = new NameIndex();
        kanaFirst.AddText("Stella", "ステラ");
        kanaFirst.AddText("STELLA", "斯特拉");

        Assert.Equal(NameMatch.Exact, kanaFirst.Match("Stella", out var name, out _));
        Assert.Equal("斯特拉", name);

        var chineseFirst = new NameIndex();
        chineseFirst.AddText("Stella", "斯特拉");
        chineseFirst.AddText("STELLA", "ステラ");

        Assert.Equal(NameMatch.Exact, chineseFirst.Match("Stella", out name, out _));
        Assert.Equal("斯特拉", name);
    }

    [Fact]
    public void Count_CountsNamesOnlyOnce()
    {
        var index = new NameIndex();
        index.AddText("Stella", "斯特拉");
        index.AddText("Stella", "ステラ");
        index.AddRow("BNpcName", 1, "斯特拉");

        Assert.Equal(1, index.Count);
    }

    [Fact]
    public void TryGetRow_AnswersTheSheetRow()
    {
        var index = new NameIndex();
        index.AddRow("BNpcName", 10416, "斯特拉");

        Assert.True(index.TryGetRow("BNpcName", 10416, out var name));
        Assert.Equal("斯特拉", name);
        Assert.False(index.TryGetRow("BNpcName", 10417, out _));
    }

    [Fact]
    public void CacheRoundTrip_RestoresBothLookups()
    {
        var index = new NameIndex();
        index.AddSheetText("ENpcResident", "Skywatcher", "眺望者");
        index.AddText("Skywatcher", "眺望者");
        index.AddIfMissing("All", "所有人");
        index.AddRow("BNpcName", 10416, "斯特拉");

        var copy = RoundTrip(index);

        Assert.Equal(index.Count, copy.Count);
        Assert.Equal(NameMatch.Exact, copy.Match("Skywatcher", out var name, out _));
        Assert.Equal("眺望者", name);
        Assert.True(copy.TryGetRow("BNpcName", 10416, out var rowName));
        Assert.Equal("斯特拉", rowName);
        Assert.False(copy.HasEnglishSpeakerLookup);
        Assert.True(copy.TryGetEnglishSpeakerName("眺望者", out var englishSpeaker));
        Assert.Equal("Skywatcher", englishSpeaker);
        Assert.True(copy.TryGetEnglishSpeakerName("所有人", out var aliasSpeaker));
        Assert.Equal("All", aliasSpeaker);
        Assert.True(copy.HasEnglishSpeakerLookup);
    }

    [Fact]
    public void PrepareEnglishSpeakerLookup_EagerlyBuildsAndLazyFallbackHandlesSubsequentEdits()
    {
        var index = new NameIndex();
        index.AddSheetText("ENpcResident", "skywatcher", "眺望者");
        index.AddSheetText("Item", "potion", "治療藥");
        index.AddText("potion", "治療藥");
        index.AddSheetText("Treasure", "coffer", "寶箱");
        index.AddText("coffer", "寶箱");
        index.AddSheetText("ENpcResident.Title", "merchant", "商人");
        index.AddText("merchant", "商人");
        index.AddIfMissing("Distant Echo", "遠方的回音");
        index.AddIfMissing("Dynamic Alias", "<If(PlayerParameter(4))>女稱呼<Else/>男稱呼</If>");

        Assert.False(index.HasEnglishSpeakerLookup);

        index.PrepareEnglishSpeakerLookup();
        Assert.True(index.HasEnglishSpeakerLookup);

        Assert.True(index.TryGetEnglishSpeakerName("眺望者", out var npc));
        Assert.Equal("Skywatcher", npc);
        Assert.True(index.TryGetEnglishSpeakerName("遠方的回音", out var alias));
        Assert.Equal("Distant Echo", alias);
        Assert.False(index.TryGetEnglishSpeakerName("治療藥", out _));
        Assert.False(index.TryGetEnglishSpeakerName("寶箱", out _));
        Assert.False(index.TryGetEnglishSpeakerName("商人", out _));
        Assert.False(index.TryGetEnglishSpeakerName("<If(PlayerParameter(4))>女稱呼<Else/>男稱呼</If>", out _));

        // Direct edits invalidate the reverse lookup and rebuild lazily on next lookup.
        index.AddSheetText("ENpcResident", "Alphinaud", "阿爾菲諾");
        Assert.False(index.HasEnglishSpeakerLookup);
        Assert.True(index.TryGetEnglishSpeakerName("阿爾菲諾", out var lazy));
        Assert.Equal("Alphinaud", lazy);
        Assert.True(index.HasEnglishSpeakerLookup);
    }

    private static NameIndex RoundTrip(NameIndex index)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            index.WriteTo(writer);

        stream.Position = 0;

        var copy = new NameIndex();
        using (var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
            copy.ReadFrom(reader);

        return copy;
    }
}
