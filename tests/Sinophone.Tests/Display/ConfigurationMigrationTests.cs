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

    [Fact]
    public void Migrate_V6ToV7_PreservesModesLosslesslyAndLeavesQuestAndDutyShowEnglishFalse()
    {
        var config = new Configuration
        {
            Version = 6,
            Enabled = true,
            NativeUiEnabled = true,
            QuestSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            DutySettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            NameplateSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = false },
            ActionSettings = new SurfacePreference { Mode = DisplayMode.InGameText, ShowEnglish = false },
            ActionDescriptionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        var changed = ConfigurationMigration.Migrate(config);

        Assert.True(changed);
        Assert.Equal(9, config.Version);
        Assert.Equal(DisplayMode.NativePage, config.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CodexAndNotesSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.OverworldActivitySettings.Mode);
        Assert.False(config.QuestSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, config.DutyDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.DutyExtraDetailSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.AchievementSettings.Mode);
        Assert.False(config.DutySettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.OtherItemNameSettings.Mode);
        Assert.True(config.OtherItemNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CraftingLogSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ActionExtraSystemSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.InteractableSettings.Mode);
        Assert.False(config.InteractableSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.MinionAndPetSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.StatusNameSettings.Mode);
        Assert.False(config.StatusNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, config.StatusDescriptionSettings.Mode);
    }

    [Theory]
    [InlineData(DisplayMode.NativePage, true, DisplayMode.NativePage)]
    [InlineData(DisplayMode.NativePage, false, DisplayMode.NativePage)]
    [InlineData(DisplayMode.Auto, true, DisplayMode.NativePage)]
    [InlineData(DisplayMode.Auto, false, DisplayMode.Off)]
    [InlineData(DisplayMode.InGameText, true, DisplayMode.Off)]
    [InlineData(DisplayMode.Overlay, true, DisplayMode.Off)]
    [InlineData(DisplayMode.Off, true, DisplayMode.Off)]
    public void MigrateToV7_MapsItemDescriptionAndCollectibleNameFromParentMode(
        DisplayMode parentMode,
        bool nativeUiEnabled,
        DisplayMode expectedChildMode)
    {
        var config = new Configuration
        {
            Version = 6,
            NativeUiEnabled = nativeUiEnabled,
            ItemNameSettings = new SurfacePreference { Mode = parentMode, ShowEnglish = true },
            NameplateSettings = new SurfacePreference { Mode = parentMode, ShowEnglish = true },
            ActionSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            ActionDescriptionSettings = new SurfacePreference { Mode = DisplayMode.Off },
        };

        ConfigurationMigration.MigrateToV7(config);

        Assert.Equal(7, config.Version);
        Assert.Equal(expectedChildMode, config.ItemDescriptionSettings.Mode);
        Assert.Equal(expectedChildMode, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.StatusNameSettings.Mode);
        Assert.True(config.StatusNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.StatusDescriptionSettings.Mode);
    }

    [Fact]
    public void Migrate_IsIdempotentOnV9AndPreservesCustomizedV9Settings()
    {
        var config = new Configuration
        {
            Version = 9,
            Enabled = true,
            NativeUiEnabled = true,
            QuestSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            QuestDetailSettings = new SurfacePreference { Mode = DisplayMode.Off },
            CodexAndNotesSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            OverworldActivitySettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            DutySettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            DutyDescriptionSettings = new SurfacePreference { Mode = DisplayMode.Off },
            DutyExtraDetailSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            AchievementSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.Off, ShowEnglish = true },
            OtherItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            ItemDescriptionSettings = new SurfacePreference { Mode = DisplayMode.Off },
            ItemCategorySettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            ShopSettings = new SurfacePreference { Mode = DisplayMode.Off },
            CraftingLogSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            NameplateSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            InteractableSettings = new SurfacePreference { Mode = DisplayMode.InGameText, ShowEnglish = false },
            MinionAndPetSettings = new SurfacePreference { Mode = DisplayMode.Off },
            CollectibleNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            ActionSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            ActionDescriptionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            ActionExtraSystemSettings = new SurfacePreference { Mode = DisplayMode.Off },
            StatusNameSettings = new SurfacePreference { Mode = DisplayMode.Off, ShowEnglish = false },
            StatusDescriptionSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            MapSettings = new SurfacePreference { Mode = DisplayMode.InGameText, ShowEnglish = true },
            MapExtraSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            VoyageSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            MenuSettings = new SurfacePreference { Mode = DisplayMode.Off },
            OtherMenuSettings = new SurfacePreference { Mode = DisplayMode.Off },
            GuideSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            ChatLogSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            CombatAndLinkedChatLogSettings = new SurfacePreference { Mode = DisplayMode.Off },
            SocialSettings = new SurfacePreference { Mode = DisplayMode.Off },
            HousingSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            PortraitSettings = new SurfacePreference { Mode = DisplayMode.Off },
            GoldSaucerSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        Assert.False(ConfigurationMigration.Migrate(config));
        Assert.Equal(9, config.Version);
        Assert.True(config.QuestSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CodexAndNotesSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.OverworldActivitySettings.Mode);
        Assert.True(config.DutySettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.DutyDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.DutyExtraDetailSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.AchievementSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.OtherItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CraftingLogSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.InteractableSettings.Mode);
        Assert.False(config.InteractableSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.MinionAndPetSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ActionExtraSystemSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.StatusNameSettings.Mode);
        Assert.False(config.StatusNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.InGameText, config.StatusDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.MapExtraSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.VoyageSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.GuideSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.ChatLogSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.CombatAndLinkedChatLogSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.HousingSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.PortraitSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.GoldSaucerSettings.Mode);
    }

    [Fact]
    public void MigrateToV8_SplitsAll11NewSurfacesLosslesslyAndPreservesNativeUiEnabled()
    {
        var config = new Configuration
        {
            Version = 7,
            Enabled = true,
            NativeUiEnabled = true,
            QuestDetailSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            NameplateSettings = new SurfacePreference { Mode = DisplayMode.InGameText, ShowEnglish = false },
            CollectibleNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            MenuSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            ItemDescriptionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            MapSettings = new SurfacePreference { Mode = DisplayMode.InGameText, ShowEnglish = true },
            DutyDescriptionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            SocialSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        Assert.True(ConfigurationMigration.Migrate(config));
        Assert.Equal(9, config.Version);
        Assert.True(config.NativeUiEnabled);

        Assert.Equal(DisplayMode.NativePage, config.CodexAndNotesSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.OverworldActivitySettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.InteractableSettings.Mode);
        Assert.False(config.InteractableSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, config.MinionAndPetSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.MenuSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.OtherMenuSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ShopSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.GuideSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CraftingLogSettings.Mode);
        // Voyages and MapExtras are page-only, so MapSettings=InGameText drops both to Off.
        Assert.Equal(DisplayMode.Off, config.MapExtraSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.VoyageSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.DutyExtraDetailSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.AchievementSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.HousingSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.PortraitSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.GoldSaucerSettings.Mode);
    }

    [Theory]
    [InlineData(DisplayMode.NativePage, true, DisplayMode.NativePage)]
    [InlineData(DisplayMode.NativePage, false, DisplayMode.NativePage)]
    [InlineData(DisplayMode.Auto, true, DisplayMode.NativePage)]
    [InlineData(DisplayMode.Auto, false, DisplayMode.Off)]
    [InlineData(DisplayMode.InGameText, true, DisplayMode.Off)]
    [InlineData(DisplayMode.Overlay, true, DisplayMode.Off)]
    [InlineData(DisplayMode.Off, true, DisplayMode.Off)]
    public void MigrateToV8_MapsPageOnlyChildrenWithPageOrOffAndKeepsInteractablesMode(
        DisplayMode parentMode,
        bool nativeUiEnabled,
        DisplayMode expectedPageOnlyChild)
    {
        var config = new Configuration
        {
            Version = 7,
            NativeUiEnabled = nativeUiEnabled,
            QuestDetailSettings = new SurfacePreference { Mode = parentMode },
            NameplateSettings = new SurfacePreference { Mode = parentMode, ShowEnglish = true },
            CollectibleNameSettings = new SurfacePreference { Mode = parentMode },
            MenuSettings = new SurfacePreference { Mode = parentMode },
            ItemDescriptionSettings = new SurfacePreference { Mode = parentMode },
            MapSettings = new SurfacePreference { Mode = parentMode },
            DutyDescriptionSettings = new SurfacePreference { Mode = parentMode },
            SocialSettings = new SurfacePreference { Mode = parentMode },
        };

        ConfigurationMigration.MigrateToV8(config);

        Assert.Equal(8, config.Version);
        Assert.Equal(nativeUiEnabled, config.NativeUiEnabled);
        Assert.Equal(expectedPageOnlyChild, config.OverworldActivitySettings.Mode);
        Assert.Equal(parentMode, config.InteractableSettings.Mode);
        Assert.True(config.InteractableSettings.ShowEnglish);
        Assert.Equal(expectedPageOnlyChild, config.MinionAndPetSettings.Mode);
        Assert.Equal(expectedPageOnlyChild, config.ShopSettings.Mode);
        Assert.Equal(expectedPageOnlyChild, config.GuideSettings.Mode);
        Assert.Equal(expectedPageOnlyChild, config.CraftingLogSettings.Mode);
        Assert.Equal(expectedPageOnlyChild, config.VoyageSettings.Mode);
        Assert.Equal(expectedPageOnlyChild, config.AchievementSettings.Mode);
        Assert.Equal(expectedPageOnlyChild, config.HousingSettings.Mode);
        Assert.Equal(expectedPageOnlyChild, config.PortraitSettings.Mode);
        Assert.Equal(expectedPageOnlyChild, config.GoldSaucerSettings.Mode);
    }

    [Fact]
    public void Migrate_V7StoryOnlyAndOverlayOnly_PreserveSettingsThroughV9()
    {
        // Legacy v7 StoryOnly had all 7 v7 StoryDialogue surfaces set to NativePage.
        var storyOnly = new Configuration { Version = 7, NativeUiEnabled = true, StoryPages = StoryPagePolicy.All };
        foreach (var descriptor in SurfaceRegistry.All)
        {
            storyOnly.SurfaceSettingsFor(descriptor.Surface).Mode =
                descriptor.Category == SurfaceCategory.StoryDialogue
                && descriptor.Surface is not (TranslationSurface.OverworldActivities or TranslationSurface.CodexAndNotes)
                    ? DisplayMode.NativePage
                    : DisplayMode.Off;
        }

        Assert.True(ConfigurationMigration.Migrate(storyOnly));
        Assert.Equal(9, storyOnly.Version);
        Assert.Equal(DisplayMode.NativePage, storyOnly.OverworldActivitySettings.Mode);
        Assert.Equal(DisplayMode.NativePage, storyOnly.CodexAndNotesSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, storyOnly.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, storyOnly.QuestSettings.Mode);

        var overlayOnly = new Configuration { Version = 7 };
        ComponentPresets.Apply(overlayOnly, ComponentPreset.OverlayOnly);

        Assert.True(ConfigurationMigration.Migrate(overlayOnly));
        Assert.Equal(9, overlayOnly.Version);
        Assert.Equal(ComponentPreset.OverlayOnly, ComponentPresets.DetectActivePreset(overlayOnly));
    }

    [Fact]
    public void Migrate_V5FullChineseJsonMissingV7Fields_DetectsFullChineseBeforeV7Runs()
    {
        // Deserialized v5 JSON has only the 16 v5 surfaces; the 6 new v7 surfaces start at Off defaults.
        const string v5FullChineseJson = """
            {
              "Version": 5,
              "Enabled": true,
              "NativeUiEnabled": true,
              "StoryPages": 1,
              "TalkSettings": { "Mode": 2, "ShowEnglish": false },
              "SubtitleSettings": { "Mode": 2, "ShowEnglish": false },
              "SelectionSettings": { "Mode": 2, "ShowEnglish": false },
              "BattleTalkSettings": { "Mode": 2, "ShowEnglish": false },
              "ChatBubblesSettings": { "Mode": 2, "ShowEnglish": false },
              "QuestSettings": { "Mode": 2, "ShowEnglish": true },
              "NameplateSettings": { "Mode": 2, "ShowEnglish": false },
              "ItemNameSettings": { "Mode": 2, "ShowEnglish": false },
              "ActionSettings": { "Mode": 2, "ShowEnglish": false },
              "ActionDescriptionSettings": { "Mode": 2, "ShowEnglish": false },
              "MapSettings": { "Mode": 2, "ShowEnglish": false },
              "MenuSettings": { "Mode": 2, "ShowEnglish": false },
              "DutySettings": { "Mode": 2, "ShowEnglish": true },
              "ChatLogSettings": { "Mode": 2, "ShowEnglish": false },
              "SocialSettings": { "Mode": 2, "ShowEnglish": false },
              "OtherSettings": { "Mode": 2, "ShowEnglish": false }
            }
            """;

        var config = JsonConvert.DeserializeObject<Configuration>(v5FullChineseJson);
        Assert.NotNull(config);

        Assert.True(ConfigurationMigration.Migrate(config!));
        Assert.Equal(9, config!.Version);

        // v6 must detect FullChinese on the 16 v5 surfaces and keep TalkSettings.ShowEnglish false.
        Assert.False(config.TalkSettings.ShowEnglish);

        // v7, v8, and v9 populate all new surfaces cleanly so the upgraded config still matches FullChinese.
        Assert.Equal(DisplayMode.NativePage, config.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CodexAndNotesSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.OverworldActivitySettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.InteractableSettings.Mode);
        Assert.False(config.InteractableSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, config.MinionAndPetSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.OtherItemNameSettings.Mode);
        Assert.False(config.OtherItemNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ShopSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CraftingLogSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ActionExtraSystemSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.StatusNameSettings.Mode);
        Assert.False(config.StatusNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, config.StatusDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.MapExtraSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.VoyageSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.MenuSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.OtherMenuSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.GuideSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.DutyDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.DutyExtraDetailSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.AchievementSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ChatLogSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CombatAndLinkedChatLogSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.HousingSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.PortraitSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.GoldSaucerSettings.Mode);
        Assert.False(config.QuestSettings.ShowEnglish);
        Assert.False(config.DutySettings.ShowEnglish);
        Assert.Equal(ComponentPreset.FullChinese, ComponentPresets.DetectActivePreset(config));
    }

    [Fact]
    public void Migrate_V5PluginSafeJsonAndV4Json_UpgradeCleanlyToV7()
    {
        const string v5PluginSafeJson = """
            {
              "Version": 5,
              "Enabled": true,
              "NativeUiEnabled": false,
              "TalkSettings": { "Mode": 3, "ShowEnglish": false },
              "SubtitleSettings": { "Mode": 3, "ShowEnglish": false },
              "SelectionSettings": { "Mode": 3, "ShowEnglish": false },
              "BattleTalkSettings": { "Mode": 3, "ShowEnglish": false },
              "ChatBubblesSettings": { "Mode": 3, "ShowEnglish": false },
              "QuestSettings": { "Mode": 0, "ShowEnglish": false },
              "NameplateSettings": { "Mode": 3, "ShowEnglish": true },
              "ItemNameSettings": { "Mode": 3, "ShowEnglish": true },
              "ActionSettings": { "Mode": 3, "ShowEnglish": true },
              "ActionDescriptionSettings": { "Mode": 3, "ShowEnglish": false },
              "MapSettings": { "Mode": 3, "ShowEnglish": true },
              "MenuSettings": { "Mode": 0, "ShowEnglish": false },
              "DutySettings": { "Mode": 0, "ShowEnglish": false },
              "ChatLogSettings": { "Mode": 0, "ShowEnglish": false },
              "SocialSettings": { "Mode": 0, "ShowEnglish": false },
              "OtherSettings": { "Mode": 0, "ShowEnglish": false }
            }
            """;

        var pluginSafe = JsonConvert.DeserializeObject<Configuration>(v5PluginSafeJson)!;
        Assert.True(ConfigurationMigration.Migrate(pluginSafe));
        Assert.Equal(9, pluginSafe.Version);
        Assert.False(pluginSafe.NativeUiEnabled);
        Assert.True(pluginSafe.TalkSettings.ShowEnglish);
        Assert.Equal(DisplayMode.InGameText, pluginSafe.InteractableSettings.Mode);
        Assert.True(pluginSafe.InteractableSettings.ShowEnglish);
        Assert.Equal(DisplayMode.InGameText, pluginSafe.StatusNameSettings.Mode);
        Assert.True(pluginSafe.StatusNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.InGameText, pluginSafe.StatusDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, pluginSafe.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.OtherItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.ShopSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.CraftingLogSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.ActionExtraSystemSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.MinionAndPetSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.CodexAndNotesSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.OverworldActivitySettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.MapExtraSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.VoyageSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.OtherMenuSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.GuideSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.DutyDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.DutyExtraDetailSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.AchievementSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.CombatAndLinkedChatLogSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.HousingSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.PortraitSettings.Mode);
        Assert.Equal(DisplayMode.Off, pluginSafe.GoldSaucerSettings.Mode);

        // v4 runs v5 -> v6 -> v7 -> v8 -> v9 in one Migrate call.
        var v4 = JsonConvert.DeserializeObject<Configuration>("""
            {
              "Version": 4,
              "NativeUiEnabled": true,
              "NativeActions": true,
              "NativeBilingualActions": false,
              "NativeItems": true,
              "NativeNames": true
            }
            """)!;
        Assert.True(ConfigurationMigration.Migrate(v4));
        Assert.Equal(9, v4.Version);
        Assert.Equal(DisplayMode.Off, v4.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, v4.OtherItemNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, v4.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, v4.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.NativePage, v4.CraftingLogSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, v4.ActionExtraSystemSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, v4.InteractableSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, v4.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, v4.MinionAndPetSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, v4.StatusNameSettings.Mode);
        Assert.False(v4.StatusNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, v4.StatusDescriptionSettings.Mode);
    }

    [Fact]
    public void MigrateToV9_MovesMonolithicNativePageToSiblingsAndPreservesInGameTextAndOverlay()
    {
        // Case 1: v8 config with Items/Menus/ChatLog on NativePage migrates them to Other* siblings.
        var nativeV8 = new Configuration
        {
            Version = 8,
            Enabled = true,
            NativeUiEnabled = true,
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = false },
            MenuSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            ChatLogSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            MapSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            DutyDescriptionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            QuestDetailSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        Assert.True(ConfigurationMigration.Migrate(nativeV8));
        Assert.Equal(9, nativeV8.Version);
        Assert.Equal(DisplayMode.Off, nativeV8.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, nativeV8.OtherItemNameSettings.Mode);
        Assert.False(nativeV8.OtherItemNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, nativeV8.MenuSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, nativeV8.OtherMenuSettings.Mode);
        Assert.Equal(DisplayMode.Off, nativeV8.ChatLogSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, nativeV8.CombatAndLinkedChatLogSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, nativeV8.CodexAndNotesSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, nativeV8.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.NativePage, nativeV8.MapExtraSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, nativeV8.DutyExtraDetailSettings.Mode);

        // Case 2: v8 config with Items=Overlay, Menus=InGameText, ChatLog=InGameText keeps them intact
        // and leaves new page-only siblings Off.
        var hybridV8 = new Configuration
        {
            Version = 8,
            Enabled = true,
            NativeUiEnabled = true,
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.Overlay, ShowEnglish = true },
            MenuSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            ChatLogSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            MapSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            ActionSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            DutyDescriptionSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            QuestDetailSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
        };

        Assert.True(ConfigurationMigration.Migrate(hybridV8));
        Assert.Equal(9, hybridV8.Version);
        Assert.Equal(DisplayMode.Overlay, hybridV8.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, hybridV8.OtherItemNameSettings.Mode);
        Assert.True(hybridV8.OtherItemNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.InGameText, hybridV8.MenuSettings.Mode);
        Assert.Equal(DisplayMode.Off, hybridV8.OtherMenuSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, hybridV8.ChatLogSettings.Mode);
        Assert.Equal(DisplayMode.Off, hybridV8.CombatAndLinkedChatLogSettings.Mode);
        Assert.Equal(DisplayMode.Off, hybridV8.CodexAndNotesSettings.Mode);
        Assert.Equal(DisplayMode.Off, hybridV8.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.Off, hybridV8.ActionExtraSystemSettings.Mode);
        Assert.Equal(DisplayMode.Off, hybridV8.MapExtraSettings.Mode);
        Assert.Equal(DisplayMode.Off, hybridV8.DutyExtraDetailSettings.Mode);
    }

    [Fact]
    public void MigrateToV5_V3ConfigReadsSelectionFromLegacyAndInheritsSubtitleFromNativeTextMode()
    {
        var v3 = DeserializeAndMigrate("""
            {
              "Version": 3,
              "ShowInTalk": true,
              "ShowInTalkSubtitle": true,
              "NativeTextMode": true,
              "ShowInSelectionDialogs": false,
              "SubtitleNativeTextMode": false
            }
            """);

        Assert.Equal(DisplayMode.InGameText, v3.TalkSettings.Mode);
        Assert.Equal(DisplayMode.Off, v3.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, v3.SubtitleSettings.Mode);
    }

    [Fact]
    public void MigrateToV5_FallsBackToDefaultsWhenLegacyBoolTokensAreNotBooleans()
    {
        var configuration = DeserializeAndMigrate("""
            {
              "Version": 4,
              "ShowInTalk": "false",
              "NativeTextMode": 1,
              "ShowInTalkSubtitle": null,
              "TargetNameShowEnglish": "no",
              "ShowOriginal": 0
            }
            """);

        // Non-boolean tokens fall back to defaults (ShowInTalk=true, NativeTextMode=false,
        // ShowInTalkSubtitle=true, TargetNameShowEnglish=true, ShowOriginal=true).
        Assert.Equal(DisplayMode.Overlay, configuration.TalkSettings.Mode);
        Assert.Equal(DisplayMode.Overlay, configuration.SubtitleSettings.Mode);
        Assert.True(configuration.NameplateSettings.ShowEnglish);
        Assert.True(configuration.ItemNameSettings.ShowEnglish);
    }

    [Fact]
    public void MigrateToV6_NormalizesNullSurfaceSettings_AndIgnoresPageAllSheetsWhenDetectingFullChinese()
    {
        var config = new Configuration
        {
            Version = 5,
            NativeUiEnabled = true,
            PageAllSheets = true,
            ShowSpeakerName = true,
            TalkSettings = null!,
        };
        config.QuestSettings.Mode = DisplayMode.InGameText;

        ConfigurationMigration.MigrateToV6(config);

        Assert.NotNull(config.TalkSettings);
        Assert.True(config.TalkSettings.ShowEnglish);
    }
}
