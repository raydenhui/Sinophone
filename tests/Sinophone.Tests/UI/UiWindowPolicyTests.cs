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
}
