using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class FirstRunProfileTests
{
    [Fact]
    public void NativeStoryPagesStoryAndKeepsSensitiveSheetsOnText()
    {
        var configuration = new Configuration();

        FirstRunProfiles.Apply(configuration, FirstRunProfile.NativeStory);

        Assert.True(configuration.FirstRunCompleted);
        Assert.True(configuration.NativeUiEnabled);
        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
        Assert.Equal(DisplayMode.NativePage, configuration.TalkSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.ChatBubblesSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.NameplateSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.ActionSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.MapSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.MenuSettings.Mode);
        Assert.False(configuration.PageSensitiveSheets);
        Assert.True(NativeUiPolicy.PageRequested(configuration, NativeComponent.Talk));
        Assert.True(NativeUiPolicy.PageRequested(configuration, NativeComponent.BattleTalk));
        Assert.True(NativeUiPolicy.PageRequested(configuration, NativeComponent.ChatBubbles));
        Assert.False(NativeUiPolicy.PageRequested(configuration, NativeComponent.Selection));
    }

    [Fact]
    public void NativeTextUsesTheGameWindowsWithoutPages()
    {
        var configuration = new Configuration();

        FirstRunProfiles.Apply(configuration, FirstRunProfile.NativeText);

        Assert.True(configuration.FirstRunCompleted);
        Assert.False(configuration.NativeUiEnabled);
        Assert.Equal(StoryPagePolicy.None, configuration.StoryPages);
        Assert.Equal(DisplayMode.InGameText, configuration.TalkSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.SubtitleSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.ItemNameSettings.Mode);
        Assert.False(NativeUiPolicy.PageRequested(configuration, NativeComponent.Talk));
        Assert.Equal(DisplayMode.InGameText, NativeUiPolicy.ModeFor(configuration, TranslationSurface.Talk));
    }

    [Fact]
    public void OverlayKeepsTheGameDataOriginal()
    {
        var configuration = new Configuration();

        FirstRunProfiles.Apply(configuration, FirstRunProfile.Overlay);

        Assert.True(configuration.FirstRunCompleted);
        Assert.False(configuration.NativeUiEnabled);
        Assert.Equal(StoryPagePolicy.None, configuration.StoryPages);
        Assert.Equal(DisplayMode.Overlay, configuration.TalkSettings.Mode);
        Assert.Equal(DisplayMode.Overlay, configuration.SubtitleSettings.Mode);
        Assert.Equal(DisplayMode.Overlay, configuration.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.ChatBubblesSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.NameplateSettings.Mode);
        Assert.Equal(DisplayMode.Overlay, NativeUiPolicy.ModeFor(configuration, TranslationSurface.Talk));
        Assert.Equal(DisplayMode.Off, NativeUiPolicy.ModeFor(configuration, TranslationSurface.Selection));
    }
}

public class FirstRunRecommendationTests
{
    [Theory]
    [InlineData(0, FirstRunProfile.NativeStory)]
    [InlineData(1, FirstRunProfile.Overlay)]
    [InlineData(5, FirstRunProfile.Overlay)]
    [InlineData(-1, FirstRunProfile.Overlay)]
    public void RecommendUsesTheFontResult(int missing, FirstRunProfile expected)
        => Assert.Equal(expected, FirstRunProfiles.Recommend(missing));
}
