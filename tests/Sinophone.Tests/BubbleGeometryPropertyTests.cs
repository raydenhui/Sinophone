using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// Bubble sizing is pure geometry. The examples pin the reported shapes; these hold the
/// bounds over every size the game can hand the fit: the text always fits, the padding
/// never exceeds the asset's corners, growth is centred, and the bottom edge stays put.
/// </summary>
public class BubbleGeometryPropertyTests
{
    [Fact]
    public void Padding_IsNonNegative_AndAtMostTheCorners()
    {
        foreach (var (background, english, _, caps) in Generate())
        {
            var padding = BubbleGeometry.Padding(background.Width, english, caps);

            Assert.True(padding >= 0);

            if (caps > 0)
                Assert.True(padding <= caps);
        }
    }

    [Fact]
    public void FitSize_HoldsTheText_ForEverySize()
    {
        foreach (var (background, english, chinese, caps) in Generate())
        {
            var size = BubbleGeometry.FitSize(background.Width, english, chinese, caps);

            Assert.True(size >= chinese);
            Assert.True(size >= 0);
        }
    }

    [Fact]
    public void FitSize_NeverShrinksWhenTheTextGrows()
    {
        var random = new Random(20261130);

        foreach (var (background, english, chinese, caps) in Generate())
        {
            var longer = chinese + random.Next(0, 500);

            Assert.True(
                BubbleGeometry.FitSize(background.Width, english, longer, caps)
                >= BubbleGeometry.FitSize(background.Width, english, chinese, caps));
        }
    }

    [Fact]
    public void FitRect_KeepsTheBottomEdge_ForEverySize()
    {
        foreach (var (background, english, chinese, caps) in Generate())
        {
            var rect = BubbleGeometry.FitRect(
                background,
                english,
                english,
                chinese,
                chinese,
                caps,
                caps);

            var bottomBefore = background.Y + background.Height;
            var bottomAfter = rect.Y + rect.Height;

            Assert.True(Math.Abs(bottomBefore - bottomAfter) < 0.001f);
            Assert.True(rect.Width >= 0);
            Assert.True(rect.Height >= 0);
        }
    }

    [Fact]
    public void FitRect_UsesTheFitSize_ForBothAxes()
    {
        foreach (var (background, english, chinese, caps) in Generate())
        {
            var rect = BubbleGeometry.FitRect(
                background,
                english,
                english,
                chinese,
                chinese,
                caps,
                caps);

            Assert.Equal(
                BubbleGeometry.FitSize(background.Width, english, chinese, caps),
                rect.Width);
            Assert.Equal(
                BubbleGeometry.FitSize(background.Height, english, chinese, caps),
                rect.Height);
        }
    }

    [Fact]
    public void FitRect_GrowsFromTheCentre_AndShrinksFromTheLeft()
    {
        foreach (var (background, english, chinese, caps) in Generate())
        {
            var rect = BubbleGeometry.FitRect(
                background,
                english,
                english,
                chinese,
                chinese,
                caps,
                caps);

            var expectedX = rect.Width > background.Width
                ? background.X - ((rect.Width - background.Width) / 2f)
                : background.X;

            Assert.True(Math.Abs(expectedX - rect.X) < 0.001f);
        }
    }

    private static IEnumerable<(BubbleRect Background, int English, int Chinese, int Caps)> Generate()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 5_000; run++)
        {
            var background = new BubbleRect(
                random.Next(0, 1_000),
                random.Next(0, 1_000),
                random.Next(-500, 501),
                random.Next(-500, 501));

            yield return (background, random.Next(0, 1_000), random.Next(0, 1_000), random.Next(0, 1_000));
        }
    }
}
