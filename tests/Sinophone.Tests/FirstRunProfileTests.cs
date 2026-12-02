using Sinophone.Display;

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
    }
}
