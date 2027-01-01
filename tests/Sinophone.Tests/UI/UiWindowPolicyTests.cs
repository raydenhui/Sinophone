using Sinophone.UI;

namespace Sinophone.Tests;

public class UiWindowPolicyTests
{
    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, false)]
    public void OverlayWindow_ShouldBeClickthrough_YieldsWhenTalkOverlayUnlocked(
        bool clickthrough,
        bool isSubtitle,
        bool lockOverlay,
        bool expected)
        => Assert.Equal(expected, OverlayWindow.ShouldBeClickthrough(clickthrough, isSubtitle, lockOverlay));

    [Theory]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", @"C:\Windows\Fonts\msjh.ttc", false)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", @"c:\windows\fonts\MSJH.TTC", false)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", @"C:\Windows\Fonts\msyh.ttc", true)]
    [InlineData(false, @"C:\Windows\Fonts\msjh.ttc", @"C:\Windows\Fonts\msjh.ttc", true)]
    [InlineData(false, null, @"C:\Windows\Fonts\msjh.ttc", true)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", null, true)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", "", true)]
    [InlineData(false, null, null, false)]
    [InlineData(false, "", "", false)]
    public void FontManager_ShouldReplaceUiFont_SkipsRebuildWhenResolvedPathMatches(
        bool hasHandle,
        string? activePath,
        string? resolvedPath,
        bool expected)
        => Assert.Equal(expected, FontManager.ShouldReplaceUiFont(hasHandle, activePath, resolvedPath));

    [Fact]
    public void FirstRunWindow_ComputeFooterLayout_AvoidsStep1SameLineAndOverlap()
    {
        var step1 = FirstRunWindow.ComputeFooterLayout(
            contentMinX: 8f,
            contentMaxX: 508f,
            backButtonRightX: 8f,
            hasBackButton: false,
            showBlockedHint: false);
        Assert.False(step1.ActionOnSameLine);
        Assert.False(step1.ShowBlockedHintRow);
        Assert.Equal(508f - 148f, step1.ActionX);

        var step2Wide = FirstRunWindow.ComputeFooterLayout(
            contentMinX: 8f,
            contentMaxX: 508f,
            backButtonRightX: 108f,
            hasBackButton: true,
            showBlockedHint: true);
        Assert.True(step2Wide.ActionOnSameLine);
        Assert.True(step2Wide.ShowBlockedHintRow);
        Assert.Equal(508f - 148f, step2Wide.ActionX);

        var step2Narrow = FirstRunWindow.ComputeFooterLayout(
            contentMinX: 8f,
            contentMaxX: 240f,
            backButtonRightX: 108f,
            hasBackButton: true,
            showBlockedHint: true);
        Assert.False(step2Narrow.ActionOnSameLine);
        Assert.True(step2Narrow.ShowBlockedHintRow);
        Assert.Equal(240f - 148f, step2Narrow.ActionX);
    }

    [Fact]
    public void OverlayWindow_ClampPositionToViewport_ClampsAllEdgesAndOversizedWindows()
    {
        var vpPos = new System.Numerics.Vector2(100f, 50f);
        var vpSize = new System.Numerics.Vector2(1920f, 1080f);
        var size = new System.Numerics.Vector2(400f, 120f);

        Assert.Equal(
            new System.Numerics.Vector2(500f, 300f),
            OverlayWindow.ClampPositionToViewport(new(500f, 300f), size, vpPos, vpSize));

        // Clamp off all four edges.
        Assert.Equal(
            new System.Numerics.Vector2(100f, 50f),
            OverlayWindow.ClampPositionToViewport(new(-50f, -20f), size, vpPos, vpSize));
        Assert.Equal(
            new System.Numerics.Vector2(1620f, 1010f),
            OverlayWindow.ClampPositionToViewport(new(2500f, 2000f), size, vpPos, vpSize));

        // Oversized window anchors at viewport origin instead of inverting min/max.
        var oversized = new System.Numerics.Vector2(2500f, 1400f);
        Assert.Equal(
            vpPos,
            OverlayWindow.ClampPositionToViewport(new(300f, 300f), oversized, vpPos, vpSize));
    }

    [Fact]
    public void OverlayWindow_ComputeBottomAnchoredY_AdjustsAndClampsToViewportTop()
    {
        // Growing from 1 line (40px) to 4 lines (130px) shifts top Y up by 90px.
        Assert.Equal(710f, OverlayWindow.ComputeBottomAnchoredY(800f, 40f, 130f, 0f, 1080f));
        // Shrinking shifts top Y down so bottom remains fixed.
        Assert.Equal(890f, OverlayWindow.ComputeBottomAnchoredY(800f, 130f, 40f, 0f, 1080f));
        // Growing past the top edge clamps cleanly to viewportTopY.
        Assert.Equal(50f, OverlayWindow.ComputeBottomAnchoredY(100f, 40f, 200f, 50f, 1080f));
        // Bottom overflow clamps cleanly inside viewport.
        Assert.Equal(980f, OverlayWindow.ComputeBottomAnchoredY(1050f, 40f, 100f, 0f, 1080f));
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.5f)]
    [InlineData(2.0f)]
    public void ItemNameWindow_ComputePosition_ScalesOffsetAndClampsAllEdges(float scale)
    {
        var vpPos = new System.Numerics.Vector2(0f, 0f);
        var vpSize = new System.Numerics.Vector2(1920f, 1080f);
        var winSize = new System.Numerics.Vector2(200f * scale, 40f * scale);

        var center = ItemNameWindow.ComputePosition(new(500f, 500f), winSize, vpPos, vpSize, scale);
        Assert.Equal(500f + 18f * scale, center.X);
        Assert.Equal(500f - winSize.Y - 18f * scale, center.Y);

        var topLeft = ItemNameWindow.ComputePosition(new(-100f, 10f), winSize, vpPos, vpSize, scale);
        Assert.Equal(0f, topLeft.X);
        Assert.Equal(0f, topLeft.Y);

        var bottomRight = ItemNameWindow.ComputePosition(new(1910f, 1200f), winSize, vpPos, vpSize, scale);
        Assert.Equal(1920f - winSize.X, bottomRight.X);
        Assert.Equal(1080f - winSize.Y, bottomRight.Y);
    }

    [Fact]
    public void FirstRunWindow_ComputeFooterLayout_ScalesButtonWidthAndGap()
    {
        var wide = FirstRunWindow.ComputeFooterLayout(
            contentMinX: 16f,
            contentMaxX: 800f,
            backButtonRightX: 220f,
            hasBackButton: true,
            showBlockedHint: false,
            scale: 2.0f);
        Assert.Equal(800f - 148f * 2.0f, wide.ActionX);
        Assert.True(wide.ActionOnSameLine);

        // With scale 2.0, gap = 24f; 800 - 296 = 504 <= 485 + 24 (509), so drops to next row.
        var narrow = FirstRunWindow.ComputeFooterLayout(
            contentMinX: 16f,
            contentMaxX: 800f,
            backButtonRightX: 485f,
            hasBackButton: true,
            showBlockedHint: true,
            scale: 2.0f);
        Assert.Equal(800f - 148f * 2.0f, narrow.ActionX);
        Assert.False(narrow.ActionOnSameLine);
        Assert.True(narrow.ShowBlockedHintRow);
    }

    [Fact]
    public void HarnessTabState_ManagesTargetsAndStartMessages()
    {
        var state = new HarnessTabState { TargetIndex = 5 };
        Assert.Equal(default, state.SelectedTarget);

        state.SetTargets(
        [
            new Sinophone.Diagnostics.HarnessBubbleTarget("Alphinaud", 1, "NPC"),
            new Sinophone.Diagnostics.HarnessBubbleTarget("Alisaie", 2, "NPC"),
        ]);
        Assert.Equal(1, state.TargetIndex);
        Assert.Equal(["Alphinaud (NPC)", "Alisaie (NPC)"], state.TargetLabels);
        Assert.Equal("Alisaie", state.SelectedTarget.Name);

        Assert.True(HarnessTabState.CanStart(alreadyRunning: false, caseCount: 3));
        Assert.False(HarnessTabState.CanStart(alreadyRunning: true, caseCount: 3));
        Assert.False(HarnessTabState.CanStart(alreadyRunning: false, caseCount: 0));
        Assert.Contains("3 case(s)", HarnessTabState.StartResult(started: true, alreadyRunning: false, caseCount: 3));
        Assert.Contains("already in flight", HarnessTabState.StartResult(started: false, alreadyRunning: true, caseCount: 3));
        Assert.Contains("No cases", HarnessTabState.StartResult(started: false, alreadyRunning: false, caseCount: 0));
        Assert.Contains("Could not start", HarnessTabState.StartResult(started: false, alreadyRunning: false, caseCount: 2));
    }
}
