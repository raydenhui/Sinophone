using Newtonsoft.Json;
using Sinophone.Display;

namespace Sinophone.Tests;

public class ConfigurationMigrationTests
{
    private static Configuration DeserializeAndMigrate(string json)
    {
        var configuration = JsonConvert.DeserializeObject<Configuration>(json);
        Assert.NotNull(configuration);
        ConfigurationMigration.MigrateToV5(configuration!);
        return configuration!;
    }

    [Fact]
    public void NativePageSettingsBecomePageModes()
    {
        var configuration = DeserializeAndMigrate("""
            {
              "Version": 4,
              "NativeUiEnabled": true,
              "NativeTalk": true,
              "NativeSelection": true,
              "NativeBattleTalk": true,
              "NativeChatBubbles": true,
              "NativeNames": true,
              "NativeItems": true,
              "NativeActions": true,
              "NativeMap": true,
              "NativeMenus": true,
              "ShowInTalk": true,
              "ShowInSelectionDialogs": true,
              "ShowInBattleTalk": true,
              "ShowInChatBubbles": true,
              "ShowTargetName": true,
              "ShowItemName": true,
              "ShowInTalkSubtitle": true
            }
            """);

        Assert.Equal(DisplayMode.NativePage, configuration.TalkSettings.Mode);
        Assert.True(configuration.TalkSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, configuration.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.ChatBubblesSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.NameplateSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.ActionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.ActionDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.MapSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.MenuSettings.Mode);
        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
        Assert.True(configuration.PageSensitiveSheets);
        Assert.Equal(5, configuration.Version);

        // Legacy fields must never be serialized back out after migration.
        var reserialized = JsonConvert.SerializeObject(configuration);
        Assert.DoesNotContain("NativeTalk", reserialized, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowInTalk", reserialized, StringComparison.Ordinal);
        Assert.DoesNotContain("LegacyProperties", reserialized, StringComparison.Ordinal);
    }

    [Fact]
    public void OverlaySettingsBecomeOverlayModes()
    {
        var configuration = DeserializeAndMigrate("""
            {
              "Version": 4,
              "ShowInTalk": true,
              "NativeTextMode": false,
              "ShowInTalkSubtitle": true,
              "SubtitleNativeTextMode": false,
              "ShowItemName": true,
              "NativeUiEnabled": false
            }
            """);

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
        var configuration = DeserializeAndMigrate("""
            {
              "Version": 4,
              "ShowInTalk": true,
              "NativeTextMode": true,
              "ShowInTalkSubtitle": true,
              "SubtitleNativeTextMode": true,
              "ShowInSelectionDialogs": true,
              "ShowInBattleTalk": true,
              "ShowInChatBubbles": true,
              "ShowTargetName": true,
              "ItemNameNativeMode": true,
              "ShowItemName": true,
              "NativeUiEnabled": false
            }
            """);

        Assert.Equal(DisplayMode.InGameText, configuration.TalkSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.SubtitleSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.ChatBubblesSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.NameplateSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, configuration.ItemNameSettings.Mode);
    }

    [Fact]
    public void V1AndV2ConfigsInheritSelectionAndSubtitleFromNativeTextMode()
    {
        var v1 = DeserializeAndMigrate("""
            {
              "Version": 1,
              "ShowInTalk": true,
              "ShowInTalkSubtitle": true,
              "NativeTextMode": true,
              "ShowInSelectionDialogs": false,
              "SubtitleNativeTextMode": false
            }
            """);

        Assert.Equal(DisplayMode.InGameText, v1.TalkSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, v1.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, v1.SubtitleSettings.Mode);

        var v2 = DeserializeAndMigrate("""
            {
              "Version": 2,
              "ShowInTalk": true,
              "ShowInTalkSubtitle": true,
              "NativeTextMode": true,
              "ShowInSelectionDialogs": false,
              "SubtitleNativeTextMode": false
            }
            """);

        Assert.Equal(DisplayMode.InGameText, v2.TalkSettings.Mode);
        Assert.Equal(DisplayMode.Off, v2.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, v2.SubtitleSettings.Mode);
    }

    [Fact]
    public void DisabledSurfacesBecomeOff()
    {
        var configuration = DeserializeAndMigrate("""
            {
              "Version": 4,
              "ShowInTalk": false,
              "ShowInTalkSubtitle": false,
              "ShowInSelectionDialogs": false,
              "ShowInBattleTalk": false,
              "ShowInChatBubbles": false,
              "ShowTargetName": false,
              "ShowItemName": false,
              "NativeUiEnabled": false
            }
            """);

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
        var configuration = DeserializeAndMigrate("""
            {
              "Version": 4,
              "NativeUiEnabled": true,
              "NativeTalk": true,
              "NativeBattleTalk": true,
              "NativeChatBubbles": true,
              "NativeSelection": false,
              "NativeNames": false,
              "NativeItems": false,
              "NativeActions": false,
              "NativeMap": false,
              "NativeMenus": false,
              "ShowInTalk": true,
              "ShowInBattleTalk": true,
              "ShowInChatBubbles": true
            }
            """);

        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
        Assert.False(configuration.PageSensitiveSheets);
    }

    [Fact]
    public void ShortNameEnglishFlagsMoveToSurfaces()
    {
        var configuration = DeserializeAndMigrate("""
            {
              "Version": 4,
              "TargetNameShowEnglish": false,
              "ShowOriginal": false,
              "NativeBilingualActions": false,
              "NativeBilingualMap": false
            }
            """);

        Assert.False(configuration.NameplateSettings.ShowEnglish);
        Assert.False(configuration.ItemNameSettings.ShowEnglish);
        Assert.False(configuration.ActionSettings.ShowEnglish);
        Assert.False(configuration.MapSettings.ShowEnglish);
    }

    [Fact]
    public void BattleTalkAndChatBubblePagesKeepTheStoryPolicy()
    {
        var configuration = DeserializeAndMigrate("""
            {
              "Version": 4,
              "NativeUiEnabled": true,
              "NativeTalk": false,
              "NativeBattleTalk": true,
              "NativeChatBubbles": true,
              "NativeSelection": false,
              "NativeNames": false,
              "NativeItems": false,
              "NativeActions": false,
              "NativeMap": false,
              "NativeMenus": false
            }
            """);

        Assert.Equal(DisplayMode.NativePage, configuration.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, configuration.ChatBubblesSettings.Mode);
        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
    }

    [Fact]
    public void EmptyLegacyJsonMigratesToReleaseDefaults()
    {
        var configuration = DeserializeAndMigrate("""{ "Version": 4 }""");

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
        Assert.Equal(5, configuration.Version);
    }

    [Fact]
    public void MigrateToV6_RestoresTalkShowEnglish_ExceptFullChineseWithBilingualOff()
    {
        var pluginSafe = new Configuration { Version = 5 };
        ComponentPresets.Apply(pluginSafe, ComponentPreset.PluginSafe);
        pluginSafe.TalkSettings.ShowEnglish = false;

        ConfigurationMigration.MigrateToV6(pluginSafe);

        Assert.Equal(6, pluginSafe.Version);
        Assert.True(pluginSafe.TalkSettings.ShowEnglish);

        var storyOnly = new Configuration { Version = 5 };
        ComponentPresets.Apply(storyOnly, ComponentPreset.StoryOnly);
        storyOnly.TalkSettings.ShowEnglish = false;

        ConfigurationMigration.MigrateToV6(storyOnly);

        Assert.Equal(6, storyOnly.Version);
        Assert.True(storyOnly.TalkSettings.ShowEnglish);

        var fullChinese = new Configuration { Version = 5 };
        ComponentPresets.Apply(fullChinese, ComponentPreset.FullChinese);

        ConfigurationMigration.MigrateToV6(fullChinese);

        Assert.Equal(6, fullChinese.Version);
        Assert.False(fullChinese.TalkSettings.ShowEnglish);

        var fullChineseBilingual = new Configuration { Version = 5 };
        ComponentPresets.Apply(fullChineseBilingual, ComponentPreset.FullChinese);
        fullChineseBilingual.NameplateSettings.ShowEnglish = true;

        ConfigurationMigration.MigrateToV6(fullChineseBilingual);

        Assert.Equal(6, fullChineseBilingual.Version);
        Assert.True(fullChineseBilingual.TalkSettings.ShowEnglish);
    }
}
