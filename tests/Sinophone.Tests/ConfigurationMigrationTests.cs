using Sinophone.Display;

namespace Sinophone.Tests;

public class ConfigurationMigrationTests
{
    [Fact]
    public void NativePageSettingsBecomePageModes()
    {
        var configuration = new Configuration
        {
            NativeUiEnabled = true,
            NativeTalk = true,
            NativeSelection = true,
            NativeBattleTalk = true,
            NativeChatBubbles = true,
            NativeNames = true,
            NativeItems = true,
            NativeActions = true,
            NativeMap = true,
            NativeMenus = true,
            ShowInTalk = true,
            ShowInSelectionDialogs = true,
            ShowInBattleTalk = true,
            ShowInChatBubbles = true,
            ShowTargetName = true,
            ShowItemName = true,
            ShowInTalkSubtitle = true,
        };

        ConfigurationMigration.MigrateToV5(configuration);

        Assert.Equal(DisplayMode.NativePage, configuration.TalkSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.ChatBubblesSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.NameplateSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.ActionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.MapSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.MenuSettings.Mode);
        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
        Assert.True(configuration.PageSensitiveSheets);
        Assert.Equal(5, configuration.Version);
    }

    [Fact]
    public void OverlaySettingsBecomeOverlayModes()
    {
        var configuration = new Configuration
        {
            ShowInTalk = true,
            NativeTextMode = false,
            ShowInTalkSubtitle = true,
            SubtitleNativeTextMode = false,
            ShowItemName = true,
            NativeUiEnabled = false,
        };

        ConfigurationMigration.MigrateToV5(configuration);

        Assert.Equal(DisplayMode.Overlay, configuration.TalkSettings.Mode);
        Assert.Equal(DisplayMode.Overlay, configuration.SubtitleSettings.Mode);
        Assert.Equal(DisplayMode.Overlay, configuration.ItemNameSettings.Mode);
        // No native page was migrated, so the first-release story policy stays as it was.
        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
        Assert.False(configuration.PageSensitiveSheets);
    }

    [Fact]
    public void NativeTextSettingsBecomeInGameText()
    {
        var configuration = new Configuration
        {
            ShowInTalk = true,
            NativeTextMode = true,
            ShowInTalkSubtitle = true,
            SubtitleNativeTextMode = true,
            ShowInSelectionDialogs = true,
            ShowInBattleTalk = true,
            ShowInChatBubbles = true,
            ShowTargetName = true,
            ItemNameNativeMode = true,
            ShowItemName = true,
            NativeUiEnabled = false,
        };

        ConfigurationMigration.MigrateToV5(configuration);

        Assert.Equal(DisplayMode.InGameText, configuration.TalkSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.SubtitleSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.ChatBubblesSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.NameplateSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.ItemNameSettings.Mode);
    }

    [Fact]
    public void DisabledSurfacesBecomeOff()
    {
        var configuration = new Configuration
        {
            ShowInTalk = false,
            ShowInTalkSubtitle = false,
            ShowInSelectionDialogs = false,
            ShowInBattleTalk = false,
            ShowInChatBubbles = false,
            ShowTargetName = false,
            ShowItemName = false,
            NativeUiEnabled = false,
        };

        ConfigurationMigration.MigrateToV5(configuration);

        Assert.Equal(DisplayMode.Off, configuration.TalkSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.SubtitleSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.ChatBubblesSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.NameplateSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.ItemNameSettings.Mode);
    }

    [Fact]
    public void StoryOnlyPagesDoNotEnableSensitiveSheets()
    {
        var configuration = new Configuration
        {
            NativeUiEnabled = true,
            NativeTalk = true,
            NativeBattleTalk = true,
            NativeChatBubbles = true,
            NativeSelection = false,
            NativeNames = false,
            NativeItems = false,
            NativeActions = false,
            NativeMap = false,
            NativeMenus = false,
            ShowInTalk = true,
            ShowInBattleTalk = true,
            ShowInChatBubbles = true,
        };

        ConfigurationMigration.MigrateToV5(configuration);

        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
        Assert.False(configuration.PageSensitiveSheets);
    }

    [Fact]
    public void ShortNameEnglishFlagsMoveToSurfaces()
    {
        var configuration = new Configuration
        {
            TargetNameShowEnglish = false,
            ShowOriginal = false,
            NativeBilingualActions = false,
            NativeBilingualMap = false,
        };

        ConfigurationMigration.MigrateToV5(configuration);

        Assert.False(configuration.NameplateSettings.ShowEnglish);
        Assert.False(configuration.ItemNameSettings.ShowEnglish);
        Assert.False(configuration.ActionSettings.ShowEnglish);
        Assert.False(configuration.MapSettings.ShowEnglish);
    }

    [Fact]
    public void BattleTalkAndChatBubblePagesKeepTheStoryPolicy()
    {
        var configuration = new Configuration
        {
            NativeUiEnabled = true,
            NativeTalk = false,
            NativeBattleTalk = true,
            NativeChatBubbles = true,
            NativeSelection = false,
            NativeNames = false,
            NativeItems = false,
            NativeActions = false,
            NativeMap = false,
            NativeMenus = false,
        };

        ConfigurationMigration.MigrateToV5(configuration);

        Assert.Equal(DisplayMode.NativePage, configuration.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.ChatBubblesSettings.Mode);
        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
    }

    [Fact]
    public void SyncLegacySurfaceSettings_UsesTheReleaseDefaults()
    {
        var configuration = new Configuration();

        ConfigurationMigration.SyncLegacySurfaceSettings(configuration);

        Assert.Equal(DisplayMode.Overlay, configuration.TalkSettings.Mode);
        Assert.Equal(DisplayMode.Overlay, configuration.SubtitleSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.ChatBubblesSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.NameplateSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.ActionSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.MapSettings.Mode);
        Assert.Equal(DisplayMode.Off, configuration.MenuSettings.Mode);
        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
    }
}
