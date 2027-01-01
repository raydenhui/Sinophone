using Sinophone.UI;

namespace Sinophone.Tests;

public sealed class QuickToggleAnchorLayoutTests
{
    private const float ButtonWidth = 28f;
    private const float ButtonHeight = 22f;
    private const float ViewportWidth = 1920f;
    private const float ViewportHeight = 1080f;

    [Fact]
    public void ConvertGameBoundsToViewportLocal_ScalesAtOneToOneAndHiDpi()
    {
        var oneToOne = QuickToggleAnchorLayout.ConvertGameBoundsToViewportLocal(
            pos1X: 100f,
            pos1Y: 200f,
            pos2X: 500f,
            pos2Y: 600f,
            gameScreenWidth: 1920f,
            gameScreenHeight: 1080f,
            viewportWidth: 1920f,
            viewportHeight: 1080f);

        Assert.Equal(new QuickToggleRect(100f, 200f, 500f, 600f), oneToOne);
        Assert.Equal(400f, oneToOne.Width);
        Assert.Equal(400f, oneToOne.Height);
        Assert.True(oneToOne.IsValid);

        var hiDpi = QuickToggleAnchorLayout.ConvertGameBoundsToViewportLocal(
            pos1X: 100f,
            pos1Y: 200f,
            pos2X: 500f,
            pos2Y: 600f,
            gameScreenWidth: 1920f,
            gameScreenHeight: 1080f,
            viewportWidth: 2880f,
            viewportHeight: 1620f);

        Assert.Equal(new QuickToggleRect(150f, 300f, 750f, 900f), hiDpi);
    }

    [Fact]
    public void CompareZOrderDescending_RanksHigherDepthThenHigherDrawOrderFirst()
    {
        Assert.True(QuickToggleAnchorLayout.CompareZOrderDescending(5, 1, 3, 99) < 0);
        Assert.True(QuickToggleAnchorLayout.CompareZOrderDescending(3, 99, 5, 1) > 0);
        Assert.True(QuickToggleAnchorLayout.CompareZOrderDescending(4, 10, 4, 2) < 0);
        Assert.True(QuickToggleAnchorLayout.CompareZOrderDescending(4, 2, 4, 10) > 0);
        Assert.Equal(0, QuickToggleAnchorLayout.CompareZOrderDescending(4, 10, 4, 10));
    }

    [Theory]
    [InlineData(0f, 1080f, 2880f, 1620f, 1f, 1.5f)]
    [InlineData(-1920f, 1080f, 2880f, 1620f, 1f, 1.5f)]
    [InlineData(1920f, 0f, 2880f, 1620f, 1.5f, 1f)]
    [InlineData(1920f, -1080f, 2880f, 1620f, 1.5f, 1f)]
    [InlineData(0f, 0f, 2880f, 1620f, 1f, 1f)]
    [InlineData(1920f, 1080f, 0f, -10f, 1f, 1f)]
    public void ConvertGameBoundsToViewportLocal_FallsBackToOnePerAxisForNonPositiveSizes(
        float gameW,
        float gameH,
        float vpW,
        float vpH,
        float expectedScaleX,
        float expectedScaleY)
    {
        var rect = QuickToggleAnchorLayout.ConvertGameBoundsToViewportLocal(
            pos1X: 100f,
            pos1Y: 200f,
            pos2X: 300f,
            pos2Y: 500f,
            gameScreenWidth: gameW,
            gameScreenHeight: gameH,
            viewportWidth: vpW,
            viewportHeight: vpH);

        Assert.Equal(100f * expectedScaleX, rect.MinX);
        Assert.Equal(200f * expectedScaleY, rect.MinY);
        Assert.Equal(300f * expectedScaleX, rect.MaxX);
        Assert.Equal(500f * expectedScaleY, rect.MaxY);
    }

    [Theory]
    [InlineData(QuickToggleCorner.BottomRight, 800f - ButtonWidth, 600f + QuickToggleAnchorLayout.DefaultEdgeGap)]
    [InlineData(QuickToggleCorner.BottomLeft, 400f, 600f + QuickToggleAnchorLayout.DefaultEdgeGap)]
    [InlineData(QuickToggleCorner.TopRight, 800f - ButtonWidth, 300f - ButtonHeight - QuickToggleAnchorLayout.DefaultEdgeGap)]
    [InlineData(QuickToggleCorner.TopLeft, 400f, 300f - ButtonHeight - QuickToggleAnchorLayout.DefaultEdgeGap)]
    public void ComputePosition_PlacesFlushOutsideWindowForAllFourCornersWhenRoomExists(
        QuickToggleCorner corner,
        float expectedX,
        float expectedY)
    {
        var window = new QuickToggleRect(400f, 300f, 800f, 600f);

        var placement = QuickToggleAnchorLayout.ComputePosition(
            in window,
            ButtonWidth,
            ButtonHeight,
            corner,
            addonScale: 1f,
            ViewportWidth,
            ViewportHeight);

        Assert.False(placement.FlippedInside);
        Assert.Equal(expectedX, placement.X);
        Assert.Equal(expectedY, placement.Y);
        Assert.Equal(
            new QuickToggleRect(expectedX, expectedY, expectedX + ButtonWidth, expectedY + ButtonHeight),
            placement.ToRect(ButtonWidth, ButtonHeight));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void ComputePosition_BottomCornersFlipInsideWithScaledChromeClearanceOnBottomOverflow(float scale)
    {
        // Window bottom sits at 1065; outside Y = 1067, bottom = 1089 > 1080 - 4 (1076) -> flip inside.
        var window = new QuickToggleRect(400f, 700f, 800f, 1065f);

        var bottomRight = QuickToggleAnchorLayout.ComputePosition(
            in window,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.BottomRight,
            addonScale: scale,
            ViewportWidth,
            ViewportHeight);

        Assert.True(bottomRight.FlippedInside);
        Assert.Equal(800f - ButtonWidth - 22f * scale, bottomRight.X);
        Assert.Equal(1065f - ButtonHeight - 6f * scale, bottomRight.Y);

        var bottomLeft = QuickToggleAnchorLayout.ComputePosition(
            in window,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.BottomLeft,
            addonScale: scale,
            ViewportWidth,
            ViewportHeight);

        Assert.True(bottomLeft.FlippedInside);
        Assert.Equal(400f + 6f * scale, bottomLeft.X);
        Assert.Equal(1065f - ButtonHeight - 6f * scale, bottomLeft.Y);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void ComputePosition_TopCornersFlipInsideWithScaledChromeClearanceOnTopOverflow(float scale)
    {
        // Window top sits at 10; outside Y = 10 - 22 - 2 = -14 < 4 -> flip inside.
        var window = new QuickToggleRect(400f, 10f, 800f, 400f);

        var topRight = QuickToggleAnchorLayout.ComputePosition(
            in window,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.TopRight,
            addonScale: scale,
            ViewportWidth,
            ViewportHeight);

        Assert.True(topRight.FlippedInside);
        Assert.Equal(800f - ButtonWidth - 38f * scale, topRight.X);
        Assert.Equal(10f + 6f * scale, topRight.Y);

        var topLeft = QuickToggleAnchorLayout.ComputePosition(
            in window,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.TopLeft,
            addonScale: scale,
            ViewportWidth,
            ViewportHeight);

        Assert.True(topLeft.FlippedInside);
        Assert.Equal(400f + 6f * scale, topLeft.X);
        Assert.Equal(10f + 28f * scale, topLeft.Y);
    }

    [Fact]
    public void ComputePosition_DoesNotFlipInsideAtExactViewportBoundary()
    {
        // Exact bottom boundary: MaxY + edgeGap + buttonHeight == viewportHeight - margin -> 1052 + 2 + 22 == 1076.
        var bottomExact = new QuickToggleRect(400f, 700f, 800f, 1052f);
        var br = QuickToggleAnchorLayout.ComputePosition(
            in bottomExact,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.BottomRight,
            addonScale: 1f,
            ViewportWidth,
            ViewportHeight);
        Assert.False(br.FlippedInside);
        Assert.Equal(1054f, br.Y);

        // Exact top boundary: MinY - buttonHeight - edgeGap == margin -> 28 - 22 - 2 == 4.
        var topExact = new QuickToggleRect(400f, 28f, 800f, 400f);
        var tl = QuickToggleAnchorLayout.ComputePosition(
            in topExact,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.TopLeft,
            addonScale: 1f,
            ViewportWidth,
            ViewportHeight);
        Assert.False(tl.FlippedInside);
        Assert.Equal(4f, tl.Y);
    }

    [Fact]
    public void ComputePosition_ClampsOffScreenWindowsInsideViewportMargins()
    {
        const float margin = QuickToggleAnchorLayout.DefaultViewportMargin;

        // Far off top-left.
        var offTopLeft = new QuickToggleRect(-500f, -400f, -100f, -50f);
        foreach (var corner in Enum.GetValues<QuickToggleCorner>())
        {
            var placement = QuickToggleAnchorLayout.ComputePosition(
                in offTopLeft,
                ButtonWidth,
                ButtonHeight,
                corner,
                addonScale: 1f,
                ViewportWidth,
                ViewportHeight);

            Assert.InRange(placement.X, margin, ViewportWidth - ButtonWidth - margin);
            Assert.InRange(placement.Y, margin, ViewportHeight - ButtonHeight - margin);
            Assert.Equal(margin, placement.X);
            Assert.Equal(margin, placement.Y);
        }

        // Far off bottom-right.
        var offBottomRight = new QuickToggleRect(2500f, 1500f, 2900f, 1900f);
        foreach (var corner in Enum.GetValues<QuickToggleCorner>())
        {
            var placement = QuickToggleAnchorLayout.ComputePosition(
                in offBottomRight,
                ButtonWidth,
                ButtonHeight,
                corner,
                addonScale: 1f,
                ViewportWidth,
                ViewportHeight);

            Assert.Equal(ViewportWidth - ButtonWidth - margin, placement.X);
            Assert.Equal(ViewportHeight - ButtonHeight - margin, placement.Y);
        }

        // Tiny viewport smaller than button + margins clamps safely to margin without throwing.
        var normalWindow = new QuickToggleRect(10f, 10f, 200f, 200f);
        var tinyViewportPlacement = QuickToggleAnchorLayout.ComputePosition(
            in normalWindow,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.BottomRight,
            addonScale: 1f,
            viewportWidth: 10f,
            viewportHeight: 10f);
        Assert.Equal(margin, tinyViewportPlacement.X);
        Assert.Equal(margin, tinyViewportPlacement.Y);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(0.05f)]
    [InlineData(0.1f)]
    [InlineData(float.NaN)]
    public void ComputePosition_DefaultsInvalidAddonScaleToOne(float invalidScale)
    {
        var bottomWindow = new QuickToggleRect(400f, 700f, 800f, 1065f);
        var expectedBr = QuickToggleAnchorLayout.ComputePosition(
            in bottomWindow,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.BottomRight,
            addonScale: 1f,
            ViewportWidth,
            ViewportHeight);
        var actualBr = QuickToggleAnchorLayout.ComputePosition(
            in bottomWindow,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.BottomRight,
            addonScale: invalidScale,
            ViewportWidth,
            ViewportHeight);
        Assert.Equal(expectedBr, actualBr);

        var topWindow = new QuickToggleRect(400f, 10f, 800f, 400f);
        var expectedTr = QuickToggleAnchorLayout.ComputePosition(
            in topWindow,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.TopRight,
            addonScale: 1f,
            ViewportWidth,
            ViewportHeight);
        var actualTr = QuickToggleAnchorLayout.ComputePosition(
            in topWindow,
            ButtonWidth,
            ButtonHeight,
            QuickToggleCorner.TopRight,
            addonScale: invalidScale,
            ViewportWidth,
            ViewportHeight);
        Assert.Equal(expectedTr, actualTr);
    }

    [Fact]
    public void IsOccluded_DetectsOverlapAndIgnoresDisjointEdgeTouchingAndInvalidRects()
    {
        var button = new QuickToggleRect(100f, 100f, 128f, 122f);

        // Empty span -> false.
        Assert.False(QuickToggleAnchorLayout.IsOccluded(in button, ReadOnlySpan<QuickToggleRect>.Empty));

        // Disjoint and edge-touching rects -> false.
        QuickToggleRect[] nonOccluding =
        [
            new(0f, 0f, 50f, 50f),          // disjoint
            new(50f, 100f, 100f, 122f),     // touches left edge
            new(128f, 100f, 200f, 122f),    // touches right edge
            new(100f, 50f, 128f, 100f),     // touches top edge
            new(100f, 122f, 128f, 200f),    // touches bottom edge
            new(128f, 122f, 200f, 200f),    // touches corner only
        ];
        Assert.False(QuickToggleAnchorLayout.IsOccluded(in button, nonOccluding));

        // Invalid occluders (zero/negative width or height) are ignored.
        QuickToggleRect[] invalidOccluders =
        [
            new(110f, 110f, 110f, 120f),    // zero width
            new(110f, 110f, 120f, 110f),    // zero height
            new(150f, 150f, 90f, 90f),      // inverted bounds
        ];
        Assert.False(QuickToggleAnchorLayout.IsOccluded(in button, invalidOccluders));

        // Partial overlap -> true.
        QuickToggleRect[] partialOverlap =
        [
            new(110f, 110f, 110f, 120f),    // invalid ignored
            new(120f, 115f, 200f, 200f),    // overlaps bottom-right corner of button
        ];
        Assert.True(QuickToggleAnchorLayout.IsOccluded(in button, partialOverlap));

        // Full containment -> true.
        QuickToggleRect[] fullCover = [new(0f, 0f, 500f, 500f)];
        Assert.True(QuickToggleAnchorLayout.IsOccluded(in button, fullCover));

        // Invalid button rect is never occluded.
        var invalidButton = new QuickToggleRect(100f, 100f, 100f, 122f);
        Assert.False(invalidButton.IsValid);
        Assert.False(QuickToggleAnchorLayout.IsOccluded(in invalidButton, fullCover));
    }

    [Fact]
    public void IsFullscreenOverlay_DetectsScreenWideOverlaysAndAllowsNormalWindows()
    {
        // Full viewport and 95% boundary -> true.
        var exactViewport = new QuickToggleRect(0f, 0f, ViewportWidth, ViewportHeight);
        Assert.True(QuickToggleAnchorLayout.IsFullscreenOverlay(in exactViewport, ViewportWidth, ViewportHeight));

        var boundaryOverlay = new QuickToggleRect(
            0f,
            0f,
            ViewportWidth * 0.95f,
            ViewportHeight * 0.95f);
        Assert.True(QuickToggleAnchorLayout.IsFullscreenOverlay(in boundaryOverlay, ViewportWidth, ViewportHeight));

        // Large normal window (80% viewport) and wide/short HUD strip -> false.
        var largeWindow = new QuickToggleRect(100f, 50f, 100f + ViewportWidth * 0.80f, 50f + ViewportHeight * 0.80f);
        Assert.False(QuickToggleAnchorLayout.IsFullscreenOverlay(in largeWindow, ViewportWidth, ViewportHeight));

        var wideBar = new QuickToggleRect(0f, 1000f, ViewportWidth, ViewportHeight);
        Assert.False(QuickToggleAnchorLayout.IsFullscreenOverlay(in wideBar, ViewportWidth, ViewportHeight));

        var tallPanel = new QuickToggleRect(0f, 0f, 400f, ViewportHeight);
        Assert.False(QuickToggleAnchorLayout.IsFullscreenOverlay(in tallPanel, ViewportWidth, ViewportHeight));

        // Invalid rects and non-positive viewport dimensions -> false.
        var invalidRect = new QuickToggleRect(100f, 100f, 100f, 500f);
        Assert.False(QuickToggleAnchorLayout.IsFullscreenOverlay(in invalidRect, ViewportWidth, ViewportHeight));
        Assert.False(QuickToggleAnchorLayout.IsFullscreenOverlay(in exactViewport, 0f, ViewportHeight));
        Assert.False(QuickToggleAnchorLayout.IsFullscreenOverlay(in exactViewport, ViewportWidth, -1f));
    }
}
