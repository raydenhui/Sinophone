using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// The Chinese line is wrapped before the game lays it out, so a closing mark never starts a
/// rendered line. The measure is one unit per character, which makes the break points the test's.
/// </summary>
public class CjkLineWrapperTests
{
    private static readonly Func<string, int> Characters = static text => text.Length;

    [Fact]
    public void Wrap_LeavesTextThatFits()
        => Assert.Equal("一二三", CjkLineWrapper.Wrap("一二三", 5, Characters));

    [Fact]
    public void Wrap_BreaksAtTheWidth()
        => Assert.Equal("一二三四五\n六七八", CjkLineWrapper.Wrap("一二三四五六七八", 5, Characters));

    [Fact]
    public void Wrap_DoesNotStartALineWithAClosingMark()
        => Assert.Equal("一二三四\n五。六", CjkLineWrapper.Wrap("一二三四五。六", 5, Characters));

    [Fact]
    public void Wrap_DoesNotEndALineWithAnOpeningMark()
    {
        const string text = "一二三四「五六";
        var wrapped = CjkLineWrapper.Wrap(text, 5, Characters);
        var lines = wrapped.Split('\n');

        Assert.Equal(text, string.Concat(lines));
        Assert.All(lines, line => Assert.True(line.Length <= 5, $"line is '{line}'"));
        Assert.All(lines, line => Assert.DoesNotContain(line[^1].ToString(), "（「『【〈《“‘"));
    }

    [Fact]
    public void Wrap_KeepsARunOfClosingMarksTogether()
        => Assert.Equal(
            "一二三四五六七八\n九」。",
            CjkLineWrapper.Wrap("一二三四五六七八九」。", 10, Characters));

    [Fact]
    public void Wrap_KeepsAnEllipsisWithTheCharacterBeforeIt()
        => Assert.Equal(
            "一二三四五六七八\n九……",
            CjkLineWrapper.Wrap("一二三四五六七八九……", 10, Characters));

    [Fact]
    public void Wrap_BalancesALastLineThatHoldsAlmostNothing()
    {
        // 21 characters at 10 per line would leave a single character on the last line.
        var wrapped = CjkLineWrapper.Wrap(new string('一', 21), 10, Characters);
        var lines = wrapped.Split('\n');

        Assert.Equal(3, lines.Length);
        Assert.True(lines[^1].Length >= 4, $"last line is '{lines[^1]}'");
        Assert.All(lines, line => Assert.True(line.Length <= 10, $"line is '{line}'"));
    }

    [Fact]
    public void Wrap_LeavesTheLastLineAlone_WhenItIsLongEnough()
        => Assert.Equal(
            new string('一', 10) + "\n" + new string('一', 10),
            CjkLineWrapper.Wrap(new string('一', 20), 10, Characters));

    [Fact]
    public void Wrap_DoesNotBalanceAcrossAParagraphBreak()
        => Assert.Equal(
            "一二三四五六七八九十\n一",
            CjkLineWrapper.Wrap("一二三四五六七八九十\n一", 10, Characters));

    [Fact]
    public void Wrap_KeepsExistingLineBreaks()
        => Assert.Equal("一二\n三四", CjkLineWrapper.Wrap("一二\n三四", 5, Characters));

    [Fact]
    public void Wrap_WrapsEachParagraph()
        => Assert.Equal("一二三\n四五六\n七八九十", CjkLineWrapper.Wrap("一二三四五六\n七八九十", 5, Characters));

    [Fact]
    public void Wrap_ReturnsText_WhenTheWidthIsNotUsable()
    {
        Assert.Equal("一二三", CjkLineWrapper.Wrap("一二三", 0, Characters));
        Assert.Equal("一二三", CjkLineWrapper.Wrap("一二三", -1, Characters));
    }

    [Fact]
    public void Wrap_HandlesEmptyText()
    {
        Assert.Equal(string.Empty, CjkLineWrapper.Wrap(string.Empty, 5, Characters));
        Assert.Equal(string.Empty, CjkLineWrapper.Wrap(null, 5, Characters));
    }

    [Fact]
    public void Wrap_EmitsSingleCharacters_WhenOneCharacterIsWiderThanTheWidth()
        => Assert.Equal("一\n二\n三", CjkLineWrapper.Wrap("一二三", 1, Characters));

    [Fact]
    public void Wrap_KeepsTheFullStopWithTheLastCharacter_ForTheReportedLine()
    {
        // The sentence that put its full stop on the next rendered line with the CJK font.
        const string line = "每次像這樣眺望大海的時候，想要探險的心就會躍躍欲試。";

        var wrapped = CjkLineWrapper.Wrap(line, 26, Characters);

        foreach (var part in wrapped.Split('\n'))
            Assert.DoesNotContain(part[0].ToString(), "。，、；：？！");
    }

    [Theory]
    [InlineData("一二三四「五六七八九十", 5)]
    [InlineData("一二三「五。七八九", 5)]
    [InlineData("一二三四「「六七八九十", 5)]
    public void Wrap_DoesNotOverflowMaxWidthWhenMovingOpeningMarkOffLineEnd(string text, int maxWidth)
    {
        var wrapped = CjkLineWrapper.Wrap(text, maxWidth, Characters);
        var lines = wrapped.Split('\n');

        Assert.Equal(text, string.Concat(lines));
        Assert.All(lines, line => Assert.True(line.Length <= maxWidth, $"line '{line}' exceeded width {maxWidth}"));
        Assert.All(lines[..^1], line => Assert.DoesNotContain(line[^1].ToString(), "（「『【〈《“‘"));
        Assert.All(lines[1..], line => Assert.DoesNotContain(line[0].ToString(), "。，、；：？！）」』】〉》”’…—"));
    }

    [Fact]
    public void Wrap_PreservesSurrogatePairsAcrossWidthsAndKinsoku()
    {
        const string text = "\U00020000\U00020001\U00020002。\U00020003\U00020004";
        foreach (var width in new[] { 1, 2, 3, 4, 5, 6 })
        {
            var wrapped = CjkLineWrapper.Wrap(text, width, static s => s.Length);
            Assert.Equal(text, wrapped.Replace("\n", string.Empty));
            foreach (var line in wrapped.Split('\n'))
            {
                Assert.False(char.IsLowSurrogate(line[0]), $"split surrogate start in '{line}'");
                Assert.False(char.IsHighSurrogate(line[^1]), $"split surrogate end in '{line}'");
            }
        }
    }

    [Fact]
    public void Wrap_BalancesLastLinesWithLogarithmicMeasurements()
    {
        var calls = 0;
        var text = new string('一', 60);
        var wrapped = CjkLineWrapper.Wrap(text, 55, s =>
        {
            calls++;
            return s.Length;
        });

        var lines = wrapped.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal(30, lines[0].Length);
        Assert.Equal(30, lines[1].Length);
        Assert.True(calls <= 16, $"expected <= 16 measure calls, got {calls}");
    }

    [Theory]
    [InlineData("一二三四五—六七")]
    [InlineData("一二三四五～六七")]
    [InlineData("一二三四五・六七")]
    [InlineData("一二三四五)六七")]
    [InlineData("一二三四五]六七")]
    [InlineData("一二三四五}六七")]
    [InlineData("一二三四五,六七")]
    [InlineData("一二三四五.六七")]
    [InlineData("一二三四五!六七")]
    [InlineData("一二三四五?六七")]
    public void Wrap_KeepsExtendedNoLineStartMarksOffLineStarts(string text)
    {
        var wrapped = CjkLineWrapper.Wrap(text, 5, Characters);
        var lines = wrapped.Split('\n');

        Assert.Equal(text, string.Concat(lines));
        Assert.All(lines[1..], line => Assert.DoesNotContain(line[0], "—～・.,!?;:)]}"));
    }
}
