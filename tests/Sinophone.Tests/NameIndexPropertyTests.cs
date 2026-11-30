using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// Names are matched without case, trailing speaker punctuation is trimmed, and a kana
/// row never beats a localized row. The examples pin one spelling each; these hold the
/// rules over generated spellings and kana pairs.
/// </summary>
public class NameIndexPropertyTests
{
    private const string WatcherName = "Skywatcher";
    private const string WatcherChinese = "眺望者";
    private const string Punctuation = "?!.？！。…";

    [Fact]
    public void Match_IgnoresCase_ForEveryGeneratedSpelling()
    {
        var index = new NameIndex();
        index.AddText(WatcherName, WatcherChinese);
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var key = RandomCase(WatcherName, random);

            Assert.Equal(NameMatch.Exact, index.Match(key, out var name, out _));
            Assert.Equal(WatcherChinese, name);
        }
    }

    [Fact]
    public void Match_TrimsEveryTrailingPunctuation()
    {
        var index = new NameIndex();
        index.AddText("Pattin", "帕汀");
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var suffix = RandomFrom(Punctuation, random, 1, 5);

            Assert.Equal(NameMatch.Trimmed, index.Match("Pattin" + suffix, out var name, out var matched));
            Assert.Equal("帕汀", name);
            Assert.Equal("Pattin", matched);
        }
    }

    [Fact]
    public void Match_ReturnsNone_ForAnUnknownName()
    {
        var index = new NameIndex();
        index.AddText(WatcherName, WatcherChinese);
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var key = "Unknown" + RandomFrom("abcdefghijklmnopqrstuvwxyz", random, 1, 12);

            Assert.Equal(NameMatch.None, index.Match(key, out _, out _));
        }
    }

    [Fact]
    public void Match_DoesNotTrimToAnEmptyKey()
    {
        var index = new NameIndex();
        index.AddText("Pattin", "帕汀");

        Assert.Equal(NameMatch.None, index.Match("?!", out _, out _));
        Assert.Equal(NameMatch.None, index.Match("...", out _, out _));
    }

    [Fact]
    public void AddText_KeepsTheChineseName_ForEveryOrder()
    {
        const string kana = "ステラ";
        const string chinese = "斯特拉";

        var kanaFirst = new NameIndex();
        kanaFirst.AddText("Stella", kana);
        kanaFirst.AddText("STELLA", chinese);
        Assert.Equal(NameMatch.Exact, kanaFirst.Match("Stella", out var name, out _));
        Assert.Equal(chinese, name);

        var chineseFirst = new NameIndex();
        chineseFirst.AddText("Stella", chinese);
        chineseFirst.AddText("STELLA", kana);
        Assert.Equal(NameMatch.Exact, chineseFirst.Match("Stella", out name, out _));
        Assert.Equal(chinese, name);
    }

    [Fact]
    public void Count_CountsOneNamePerKey()
    {
        var index = new NameIndex();
        index.AddText("Stella", "ステラ");
        index.AddText("stella", "斯特拉");
        index.AddRow("BNpcName", 1, "斯特拉");

        Assert.Equal(1, index.Count);
    }

    [Fact]
    public void TryAddPreferred_KeepsTheChinese_ForEveryGeneratedKanaPair()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var kana = RandomKana(random);
            var chinese = "中文" + run;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);

            Assert.Equal(KanaTextAdd.Added, KanaText.TryAddPreferred(map, "key", kana));
            Assert.Equal(KanaTextAdd.Replaced, KanaText.TryAddPreferred(map, "key", chinese));
            Assert.Equal(chinese, map["key"]);

            map.Clear();
            Assert.Equal(KanaTextAdd.Added, KanaText.TryAddPreferred(map, "key", chinese));
            Assert.Equal(KanaTextAdd.Unchanged, KanaText.TryAddPreferred(map, "key", kana));
            Assert.Equal(chinese, map["key"]);
        }
    }

    [Fact]
    public void HasKana_IsTrueOnlyForKana()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            Assert.True(KanaText.HasKana(RandomKana(random)));
            Assert.False(KanaText.HasKana("中文" + run));
        }
    }

    private static string RandomCase(string text, Random random)
    {
        var chars = text.ToCharArray();

        for (var i = 0; i < chars.Length; i++)
            chars[i] = random.Next(2) == 0 ? char.ToUpperInvariant(chars[i]) : char.ToLowerInvariant(chars[i]);

        return new string(chars);
    }

    private static string RandomKana(Random random)
    {
        var builder = new System.Text.StringBuilder();

        for (var i = 0; i < 3; i++)
        {
            var code = random.Next(2) == 0
                ? random.Next(0x3041, 0x3096)
                : random.Next(0x30A1, 0x30FA);

            builder.Append((char)code);
        }

        return builder.ToString();
    }

    private static string RandomFrom(string alphabet, Random random, int min, int max)
    {
        var length = random.Next(min, max);
        var builder = new System.Text.StringBuilder(length);

        for (var i = 0; i < length; i++)
            builder.Append(alphabet[random.Next(alphabet.Length)]);

        return builder.ToString();
    }
}
