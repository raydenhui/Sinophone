using Sinophone.Display;

namespace Sinophone.Tests;

public class SettingsSnapshotTests
{
    [Fact]
    public void Diff_ReportsNothing_WhenNoSettingChanged()
        => Assert.Equal(default(SettingsChanges), Change(_ => { }));

    [Theory]
    [InlineData(nameof(Configuration.Variant))]
    [InlineData(nameof(Configuration.Conversion))]
    [InlineData(nameof(Configuration.UseFallbackVariant))]
    public void Diff_ReloadsTheStore_ForAStoreSetting(string setting)
    {
        var changes = Change(configuration =>
        {
            switch (setting)
            {
                case nameof(Configuration.Variant):
                    configuration.Variant = ChineseVariant.Simplified;
                    break;
                case nameof(Configuration.Conversion):
                    configuration.Conversion = ChineseConversion.SimplifiedToTraditional;
                    break;
                default:
                    configuration.UseFallbackVariant = true;
                    break;
            }
        });

        Assert.True(changes.StoreReload);
        Assert.True(changes.FontRebuild);
        Assert.True(changes.TargetRefresh);
        Assert.True(changes.ItemRefresh);
        Assert.True(changes.ShopRefresh);
        Assert.True(changes.QuestRefresh);
        Assert.True(changes.DutyRefresh);
        Assert.True(changes.CollectibleRefresh);
        Assert.True(changes.MenuRefresh);
        Assert.True(changes.ChatLogRefresh);
        Assert.False(changes.DownloadCheck);
    }

    [Fact]
    public void Diff_ChecksTheDownload_WhenTheBothVariantSettingChanges()
    {
        var changes = Change(configuration => configuration.DownloadBothVariants = false);

        Assert.True(changes.DownloadCheck);
        Assert.False(changes.StoreReload);
    }

    [Fact]
    public void Diff_IgnoresAFontSizeChangeBelowTheTolerance()
    {
        var changes = Change(configuration => configuration.FontSize += 0.005f);

        Assert.False(changes.FontRebuild);
    }

    [Fact]
    public void Diff_RebuildsTheFont_ForARealFontSizeChange()
    {
        var changes = Change(configuration => configuration.FontSize += 0.02f);

        Assert.True(changes.FontRebuild);
        Assert.False(changes.StoreReload);
    }

    [Fact]
    public void Diff_IgnoresTheCaseOfAFontPath()
    {
        var configuration = new Configuration { CustomFontPath = "C:/Fonts/A.ttf" };
        var before = SettingsSnapshot.Capture(configuration);

        configuration.CustomFontPath = "c:/fonts/a.ttf";

        Assert.False(SettingsSnapshot.Capture(configuration).Diff(before).FontRebuild);
    }

    [Fact]
    public void Diff_RebuildsTheFont_WhenTheFontPathChanges()
    {
        var configuration = new Configuration { CustomFontPath = "C:/Fonts/A.ttf" };
        var before = SettingsSnapshot.Capture(configuration);

        configuration.CustomFontPath = "C:/Fonts/B.ttf";

        Assert.True(SettingsSnapshot.Capture(configuration).Diff(before).FontRebuild);
    }

    [Fact]
    public void Diff_ReportsTargetRefreshForInteractablesModeAndShowEnglish()
    {
        var modeChanges = Change(configuration => configuration.InteractableSettings.Mode = DisplayMode.InGameText);
        Assert.True(modeChanges.TargetRefresh);
        Assert.False(modeChanges.TargetNameEnglishChanged);

        var englishChanges = Change(configuration => configuration.InteractableSettings.ShowEnglish = false);
        Assert.True(englishChanges.TargetRefresh);
        Assert.True(englishChanges.TargetNameEnglishChanged);
    }

    [Fact]
    public void Diff_ReportsTheEnglishTargetNameChange()
    {
        var changes = Change(configuration => configuration.NameplateSettings.ShowEnglish = false);

        Assert.True(changes.TargetNameEnglishChanged);
        Assert.True(changes.TargetRefresh);
    }

    [Fact]
    public void Diff_RefreshesTheTargetName_WhenTheSurfaceIsSwitched()
    {
        var changes = Change(configuration => configuration.NameplateSettings.Mode = DisplayMode.InGameText);

        Assert.True(changes.TargetRefresh);
        Assert.False(changes.TargetNameEnglishChanged);
        Assert.False(changes.ItemRefresh);
    }

    [Theory]
    [InlineData(nameof(DisplayMode.Overlay))]
    [InlineData(nameof(DisplayMode.InGameText))]
    [InlineData(nameof(SurfacePreference.ShowEnglish))]
    [InlineData("ItemDescriptionInGameText")]
    public void Diff_RefreshesTheItemName_ForAnItemSetting(string setting)
    {
        var changes = Change(configuration =>
        {
            switch (setting)
            {
                case nameof(DisplayMode.Overlay):
                    configuration.ItemNameSettings.Mode = DisplayMode.Overlay;
                    break;
                case nameof(DisplayMode.InGameText):
                    configuration.ItemNameSettings.Mode = DisplayMode.InGameText;
                    break;
                case "ItemDescriptionInGameText":
                    configuration.ItemDescriptionSettings.Mode = DisplayMode.InGameText;
                    break;
                default:
                    configuration.ItemNameSettings.ShowEnglish = false;
                    break;
            }
        });

        Assert.True(changes.ItemRefresh);
        Assert.Equal(setting != "ItemDescriptionInGameText", changes.ShopRefresh);
        Assert.False(changes.TargetRefresh);
        Assert.False(changes.ActionsRefresh);
        Assert.False(changes.MapRefresh);
        Assert.False(changes.QuestRefresh);
        Assert.False(changes.DutyRefresh);
        Assert.False(changes.ChatLogRefresh);
    }

    [Theory]
    [InlineData("ShopInGameText")]
    [InlineData("ItemsInGameText")]
    [InlineData("ItemsShowEnglish")]
    public void Diff_RefreshesShops_ForShopOrItemSetting(string setting)
    {
        var changes = Change(configuration =>
        {
            switch (setting)
            {
                case "ShopInGameText":
                    configuration.ShopSettings.Mode = DisplayMode.InGameText;
                    break;
                case "ItemsInGameText":
                    configuration.ItemNameSettings.Mode = DisplayMode.InGameText;
                    break;
                default:
                    configuration.ItemNameSettings.ShowEnglish = false;
                    break;
            }
        });

        Assert.True(changes.ShopRefresh);
        Assert.Equal(setting != "ShopInGameText", changes.ItemRefresh);
        Assert.False(changes.TargetRefresh);
        Assert.False(changes.ActionsRefresh);
        Assert.False(changes.MapRefresh);
        Assert.False(changes.QuestRefresh);
        Assert.False(changes.DutyRefresh);
        Assert.False(changes.ChatLogRefresh);
    }

    [Theory]
    [InlineData("QuestInGameText")]
    [InlineData("QuestShowEnglish")]
    [InlineData("QuestDetailsInGameText")]
    public void Diff_RefreshesQuests_ForQuestOrQuestDetailSetting(string setting)
    {
        var changes = Change(configuration =>
        {
            switch (setting)
            {
                case "QuestInGameText":
                    configuration.QuestSettings.Mode = DisplayMode.InGameText;
                    break;
                case "QuestShowEnglish":
                    configuration.QuestSettings.ShowEnglish = true;
                    break;
                default:
                    configuration.QuestDetailSettings.Mode = DisplayMode.InGameText;
                    break;
            }
        });

        Assert.True(changes.QuestRefresh);
        Assert.False(changes.ItemRefresh);
        Assert.False(changes.ActionsRefresh);
        Assert.False(changes.MapRefresh);
        Assert.False(changes.DutyRefresh);
    }

    [Theory]
    [InlineData("DutyInGameText")]
    [InlineData("DutyShowEnglish")]
    [InlineData("DutyDescriptionsInGameText")]
    public void Diff_RefreshesDuties_ForDutyOrDutyDescriptionSetting(string setting)
    {
        var changes = Change(configuration =>
        {
            switch (setting)
            {
                case "DutyInGameText":
                    configuration.DutySettings.Mode = DisplayMode.InGameText;
                    break;
                case "DutyShowEnglish":
                    configuration.DutySettings.ShowEnglish = true;
                    break;
                default:
                    configuration.DutyDescriptionSettings.Mode = DisplayMode.InGameText;
                    break;
            }
        });

        Assert.True(changes.DutyRefresh);
        Assert.False(changes.ItemRefresh);
        Assert.False(changes.ActionsRefresh);
        Assert.False(changes.MapRefresh);
        Assert.False(changes.QuestRefresh);
        Assert.False(changes.CollectibleRefresh);
        Assert.False(changes.MenuRefresh);
    }

    [Theory]
    [InlineData("MinionsAndPetsInGameText")]
    [InlineData("CollectibleNamesInGameText")]
    [InlineData("MenusInGameText")]
    public void Diff_RefreshesCollectiblesMenusAndTargets_ForM8SurfaceSettings(string setting)
    {
        var changes = Change(configuration =>
        {
            switch (setting)
            {
                case "MinionsAndPetsInGameText":
                    configuration.MinionAndPetSettings.Mode = DisplayMode.InGameText;
                    break;
                case "CollectibleNamesInGameText":
                    configuration.CollectibleNameSettings.Mode = DisplayMode.InGameText;
                    break;
                default:
                    configuration.MenuSettings.Mode = DisplayMode.InGameText;
                    break;
            }
        });

        Assert.Equal(setting == "MinionsAndPetsInGameText", changes.TargetRefresh);
        Assert.Equal(setting is "MinionsAndPetsInGameText" or "CollectibleNamesInGameText", changes.CollectibleRefresh);
        Assert.Equal(setting is "MinionsAndPetsInGameText" or "CollectibleNamesInGameText", changes.ActionsRefresh);
        Assert.Equal(setting is "CollectibleNamesInGameText" or "MenusInGameText", changes.MenuRefresh);
        Assert.False(changes.ItemRefresh);
        Assert.False(changes.ShopRefresh);
        Assert.False(changes.MapRefresh);
        Assert.False(changes.QuestRefresh);
        Assert.False(changes.DutyRefresh);
        Assert.False(changes.ChatLogRefresh);
    }

    [Fact]
    public void Diff_RefreshesChatLog_WhenChatLogModeChanges()
    {
        var changes = Change(configuration => configuration.ChatLogSettings.Mode = DisplayMode.InGameText);

        Assert.True(changes.ChatLogRefresh);
        Assert.False(changes.MenuRefresh);
        Assert.False(changes.CollectibleRefresh);
        Assert.False(changes.ItemRefresh);
        Assert.False(changes.ShopRefresh);
        Assert.False(changes.ActionsRefresh);
        Assert.False(changes.MapRefresh);
        Assert.False(changes.QuestRefresh);
        Assert.False(changes.DutyRefresh);
    }

    [Theory]
    [InlineData(nameof(Configuration.TalkSettings))]
    [InlineData(nameof(Configuration.SubtitleSettings))]
    public void Diff_ReportsANativeTextModeChange(string setting)
    {
        var changes = Change(configuration =>
        {
            if (setting == nameof(Configuration.SubtitleSettings))
                configuration.SubtitleSettings.Mode = DisplayMode.InGameText;
            else
                configuration.TalkSettings.Mode = DisplayMode.InGameText;
        });

        Assert.True(changes.NativeTextModeChanged);
    }

    [Fact]
    public void Diff_DoesNotFlagPageSettingsChanged_WhenSwitchingBetweenNonPageModes()
    {
        var configuration = new Configuration { NativeUiEnabled = true };
        configuration.TalkSettings.Mode = DisplayMode.Overlay;
        var before = SettingsSnapshot.Capture(configuration);

        configuration.TalkSettings.Mode = DisplayMode.InGameText;
        var changes = SettingsSnapshot.Capture(configuration).Diff(before);

        Assert.False(changes.PageSettingsChanged);
    }

    [Fact]
    public void Diff_FlagsPageSettingsChanged_WhenSwitchingBetweenNativePageAndOtherMode()
    {
        var configuration = new Configuration { NativeUiEnabled = true };
        configuration.TalkSettings.Mode = DisplayMode.NativePage;
        var before = SettingsSnapshot.Capture(configuration);

        configuration.TalkSettings.Mode = DisplayMode.Overlay;
        var changes = SettingsSnapshot.Capture(configuration).Diff(before);

        Assert.True(changes.PageSettingsChanged);
    }

    [Fact]
    public void Diff_DoesNotFlagPageSettingsChanged_WhenShowEnglishChangesOutsideNativePage()
    {
        var configuration = new Configuration { NativeUiEnabled = true };
        configuration.ItemNameSettings.Mode = DisplayMode.Overlay;
        configuration.ItemNameSettings.ShowEnglish = true;
        var before = SettingsSnapshot.Capture(configuration);

        configuration.ItemNameSettings.ShowEnglish = false;
        var changes = SettingsSnapshot.Capture(configuration).Diff(before);

        Assert.False(changes.PageSettingsChanged);
    }

    [Theory]
    [InlineData(nameof(Configuration.Variant))]
    [InlineData(nameof(Configuration.Conversion))]
    [InlineData(nameof(Configuration.UseFallbackVariant))]
    public void Diff_FlagsPageSettingsChanged_ForVariantConversionOrFallbackWhenNativePagesOn(string setting)
    {
        foreach (var flagAllSheets in new[] { false, true })
        {
            var configuration = new Configuration
            {
                NativeUiEnabled = !flagAllSheets,
                PageAllSheets = flagAllSheets,
                UseFallbackVariant = false,
            };
            var before = SettingsSnapshot.Capture(configuration);

            switch (setting)
            {
                case nameof(Configuration.Variant):
                    configuration.Variant = ChineseVariant.Simplified;
                    break;
                case nameof(Configuration.Conversion):
                    configuration.Conversion = ChineseConversion.TraditionalToSimplified;
                    break;
                default:
                    configuration.UseFallbackVariant = true;
                    break;
            }

            var changes = SettingsSnapshot.Capture(configuration).Diff(before);
            Assert.True(changes.PageSettingsChanged);
        }
    }

    [Theory]
    [InlineData(nameof(Configuration.Variant))]
    [InlineData(nameof(Configuration.Conversion))]
    [InlineData(nameof(Configuration.UseFallbackVariant))]
    public void Diff_DoesNotFlagPageSettingsChanged_ForVariantConversionOrFallbackWhenNativePagesOff(string setting)
    {
        var configuration = new Configuration
        {
            NativeUiEnabled = false,
            PageAllSheets = false,
            UseFallbackVariant = false,
        };
        var before = SettingsSnapshot.Capture(configuration);

        switch (setting)
        {
            case nameof(Configuration.Variant):
                configuration.Variant = ChineseVariant.Simplified;
                break;
            case nameof(Configuration.Conversion):
                configuration.Conversion = ChineseConversion.TraditionalToSimplified;
                break;
            default:
                configuration.UseFallbackVariant = true;
                break;
        }

        Assert.False(SettingsSnapshot.Capture(configuration).Diff(before).PageSettingsChanged);
    }

    [Fact]
    public void Diff_ReportsAChatBubbleChange()
    {
        var changes = Change(configuration => configuration.ChatBubblesSettings.Mode = DisplayMode.InGameText);

        Assert.True(changes.ChatBubbleSettingsChanged);
    }

    [Theory]
    [InlineData(nameof(Configuration.SelectionSettings))]
    [InlineData(nameof(Configuration.SelectionYesNo))]
    [InlineData(nameof(Configuration.SelectionString))]
    [InlineData(nameof(Configuration.SelectionIconString))]
    [InlineData(nameof(Configuration.SelectionOk))]
    [InlineData(nameof(Configuration.SelectionCutScene))]
    public void Diff_ReportsASelectionDialogChange(string setting)
    {
        var changes = Change(configuration =>
        {
            switch (setting)
            {
                case nameof(Configuration.SelectionSettings):
                    configuration.SelectionSettings.Mode = DisplayMode.InGameText;
                    break;
                case nameof(Configuration.SelectionYesNo):
                    configuration.SelectionYesNo = false;
                    break;
                case nameof(Configuration.SelectionString):
                    configuration.SelectionString = false;
                    break;
                case nameof(Configuration.SelectionIconString):
                    configuration.SelectionIconString = false;
                    break;
                case nameof(Configuration.SelectionOk):
                    configuration.SelectionOk = false;
                    break;
                default:
                    configuration.SelectionCutScene = false;
                    break;
            }
        });

        Assert.True(changes.SelectionSettingsChanged);
    }

    [Fact]
    public void Diff_ReportsAPluginDisable()
    {
        var changes = Change(configuration => configuration.Enabled = false);

        Assert.True(changes.PluginDisabled);
        Assert.True(changes.PluginPowerChanged);
        Assert.True(changes.TargetRefresh);
        Assert.True(changes.ItemRefresh);
    }

    [Fact]
    public void Diff_ReportsAPluginEnable_WithoutADisable()
    {
        var configuration = new Configuration { Enabled = false };
        var before = SettingsSnapshot.Capture(configuration);

        configuration.Enabled = true;

        var changes = SettingsSnapshot.Capture(configuration).Diff(before);
        Assert.False(changes.PluginDisabled);
        Assert.True(changes.PluginPowerChanged);
    }

    [Theory]
    [InlineData("", "pack-a")]
    [InlineData("pack-a", "pack-b")]
    [InlineData("pack-a", "")]
    public void Diff_ReportsAFontPackChange(string beforePack, string afterPack)
    {
        var configuration = new Configuration { ActiveFontPack = beforePack };
        var before = SettingsSnapshot.Capture(configuration);

        configuration.ActiveFontPack = afterPack;

        Assert.True(SettingsSnapshot.Capture(configuration).Diff(before).FontPackChanged);
    }

    [Theory]
    [InlineData(nameof(DisplayMode.InGameText))]
    [InlineData(nameof(SurfacePreference.ShowEnglish))]
    public void Diff_RefreshesMap_ForAMapSetting(string setting)
    {
        var changes = Change(configuration =>
        {
            if (setting == nameof(SurfacePreference.ShowEnglish))
                configuration.MapSettings.ShowEnglish = false;
            else
                configuration.MapSettings.Mode = DisplayMode.InGameText;
        });

        Assert.True(changes.MapRefresh);
        Assert.False(changes.ItemRefresh);
        Assert.False(changes.TargetRefresh);
        Assert.False(changes.ActionsRefresh);
    }

    [Theory]
    [InlineData("ActionMode")]
    [InlineData("ActionShowEnglish")]
    [InlineData("ActionDescriptionMode")]
    public void Diff_RefreshesActions_ForAnActionSetting(string setting)
    {
        var changes = Change(configuration =>
        {
            switch (setting)
            {
                case "ActionMode":
                    configuration.ActionSettings.Mode = DisplayMode.InGameText;
                    break;
                case "ActionShowEnglish":
                    configuration.ActionSettings.ShowEnglish = false;
                    break;
                default:
                    configuration.ActionDescriptionSettings.Mode = DisplayMode.InGameText;
                    break;
            }
        });

        Assert.True(changes.ActionsRefresh);
        Assert.False(changes.MapRefresh);
        Assert.False(changes.ItemRefresh);
        Assert.False(changes.TargetRefresh);
    }

    [Fact]
    public void Capture_TreatsANullPathAsEmpty()
    {
        var configuration = new Configuration
        {
            CustomFontPath = null!,
            ActiveFontPack = null!,
        };

        var captured = SettingsSnapshot.Capture(configuration);

        Assert.Equal(string.Empty, captured.CustomFontPath);
        Assert.Equal(string.Empty, captured.ActiveFontPack);
        Assert.Equal(default(SettingsChanges), captured.Diff(captured));
    }

    [Fact]
    public void Diff_ReportsQuickToggleDisabled_OnlyWhenTurningOff()
    {
        // Turning on does not set QuickToggleDisabled.
        var enabled = Change(configuration => configuration.ShowQuickToggleButton = true);
        Assert.False(enabled.QuickToggleDisabled);
        Assert.Equal(default(SettingsChanges), enabled);

        // Turning off sets QuickToggleDisabled without unrelated refreshes.
        var config = new Configuration { ShowQuickToggleButton = true };
        var before = SettingsSnapshot.Capture(config);
        Assert.True(before.ShowQuickToggleButton);

        config.ShowQuickToggleButton = false;
        var disabled = SettingsSnapshot.Capture(config).Diff(before);
        Assert.True(disabled.QuickToggleDisabled);
        Assert.Equal(default(SettingsChanges) with { QuickToggleDisabled = true }, disabled);

        // Staying on does not set QuickToggleDisabled.
        var stillOn = new Configuration { ShowQuickToggleButton = true };
        var stillOnBefore = SettingsSnapshot.Capture(stillOn);
        Assert.False(SettingsSnapshot.Capture(stillOn).Diff(stillOnBefore).QuickToggleDisabled);
    }

    private static SettingsChanges Change(Action<Configuration> mutate)
    {
        var configuration = new Configuration();
        var before = SettingsSnapshot.Capture(configuration);

        mutate(configuration);

        return SettingsSnapshot.Capture(configuration).Diff(before);
    }
}

public class SettingsSnapshotPageTests
{
    [Fact]
    public void Diff_ReportsAStoryPolicyChange()
    {
        var configuration = new Configuration { StoryPages = StoryPagePolicy.All };
        var before = SettingsSnapshot.Capture(configuration);

        configuration.StoryPages = StoryPagePolicy.None;

        Assert.True(SettingsSnapshot.Capture(configuration).Diff(before).PageSettingsChanged);
    }

    [Theory]
    [InlineData(nameof(Configuration.NativeUiEnabled))]
    [InlineData(nameof(Configuration.PageSensitiveSheets))]
    [InlineData(nameof(Configuration.PageAllSheets))]
    public void Diff_FlagsPageSettingsChanged_WhenGlobalPageToggleChanges(string setting)
    {
        var configuration = new Configuration();
        var before = SettingsSnapshot.Capture(configuration);

        switch (setting)
        {
            case nameof(Configuration.NativeUiEnabled):
                configuration.NativeUiEnabled = true;
                break;
            case nameof(Configuration.PageSensitiveSheets):
                configuration.PageSensitiveSheets = true;
                break;
            default:
                configuration.PageAllSheets = true;
                break;
        }

        Assert.True(SettingsSnapshot.Capture(configuration).Diff(before).PageSettingsChanged);
    }

    [Fact]
    public void Capture_StoresAll41SurfacesAndDetectsPageTransitionsOnNewSurfaces()
    {
        var configuration = new Configuration { NativeUiEnabled = true };
        var captured = SettingsSnapshot.Capture(configuration);

        Assert.Equal(41, captured.Surfaces.Length);
        Assert.Equal(SurfaceRegistry.All.Count, captured.Surfaces.Length);

        foreach (var surface in new[]
        {
            TranslationSurface.QuestDetails,
            TranslationSurface.CodexAndNotes,
            TranslationSurface.OverworldActivities,
            TranslationSurface.Interactables,
            TranslationSurface.MinionsAndPets,
            TranslationSurface.CollectibleNames,
            TranslationSurface.OtherItemNames,
            TranslationSurface.ItemDescriptions,
            TranslationSurface.ItemCategories,
            TranslationSurface.Shops,
            TranslationSurface.CraftingLogs,
            TranslationSurface.ActionExtraSystems,
            TranslationSurface.StatusNames,
            TranslationSurface.StatusDescriptions,
            TranslationSurface.MapExtras,
            TranslationSurface.Voyages,
            TranslationSurface.OtherMenus,
            TranslationSurface.Guides,
            TranslationSurface.DutyDescriptions,
            TranslationSurface.DutyExtraDetails,
            TranslationSurface.Achievements,
            TranslationSurface.CombatAndLinkedChatLog,
            TranslationSurface.Housing,
            TranslationSurface.Portraits,
            TranslationSurface.GoldSaucer,
        })
        {
            var cfg = new Configuration { NativeUiEnabled = true };
            var before = SettingsSnapshot.Capture(cfg);
            Assert.Equal(DisplayMode.Off, before.ModeOf(surface));

            cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
            var after = SettingsSnapshot.Capture(cfg);
            Assert.Equal(DisplayMode.NativePage, after.ModeOf(surface));
            Assert.True(after.Diff(before).PageSettingsChanged);
        }
    }

    [Fact]
    public void Diff_TalkShowEnglish_NeverTriggersPageSettingsChanged()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
        };
        var before = SettingsSnapshot.Capture(configuration);

        configuration.TalkSettings.ShowEnglish = false;
        var changes = SettingsSnapshot.Capture(configuration).Diff(before);

        Assert.False(changes.PageSettingsChanged);
    }

    [Theory]
    [InlineData(TranslationSurface.Quests)]
    [InlineData(TranslationSurface.Nameplates)]
    [InlineData(TranslationSurface.Interactables)]
    [InlineData(TranslationSurface.OtherItemNames)]
    [InlineData(TranslationSurface.Actions)]
    [InlineData(TranslationSurface.StatusNames)]
    [InlineData(TranslationSurface.Map)]
    [InlineData(TranslationSurface.Duties)]
    public void Diff_SupportsBilingualPageSurfaces_TriggerPageSettingsChangedOnlyInPageMode(TranslationSurface surface)
    {
        // In NativePage mode: toggling ShowEnglish flags PageSettingsChanged.
        var pageConfig = new Configuration { Enabled = true, NativeUiEnabled = true };
        pageConfig.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
        pageConfig.SurfaceSettingsFor(surface).ShowEnglish = false;
        var beforePage = SettingsSnapshot.Capture(pageConfig);

        pageConfig.SurfaceSettingsFor(surface).ShowEnglish = true;
        Assert.True(SettingsSnapshot.Capture(pageConfig).Diff(beforePage).PageSettingsChanged);

        // In Auto mode with NativeUiEnabled=true: also resolves to page mode, so ShowEnglish flags PageSettingsChanged.
        var autoPageConfig = new Configuration { Enabled = true, NativeUiEnabled = true };
        autoPageConfig.SurfaceSettingsFor(surface).Mode = DisplayMode.Auto;
        autoPageConfig.SurfaceSettingsFor(surface).ShowEnglish = false;
        var beforeAutoPage = SettingsSnapshot.Capture(autoPageConfig);

        autoPageConfig.SurfaceSettingsFor(surface).ShowEnglish = true;
        Assert.True(SettingsSnapshot.Capture(autoPageConfig).Diff(beforeAutoPage).PageSettingsChanged);

        // Outside page mode (Off): toggling ShowEnglish does NOT flag PageSettingsChanged.
        var offConfig = new Configuration { Enabled = true, NativeUiEnabled = true };
        offConfig.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
        offConfig.SurfaceSettingsFor(surface).ShowEnglish = false;
        var beforeOff = SettingsSnapshot.Capture(offConfig);

        offConfig.SurfaceSettingsFor(surface).ShowEnglish = true;
        Assert.False(SettingsSnapshot.Capture(offConfig).Diff(beforeOff).PageSettingsChanged);
    }

    [Fact]
    public void Diff_StatusNamesAndStatusDescriptions_TriggerActionsRefresh()
    {
        var baseConfig = new Configuration { Enabled = true, NativeUiEnabled = false };
        var beforeStatusNameMode = SettingsSnapshot.Capture(baseConfig);
        baseConfig.StatusNameSettings.Mode = DisplayMode.InGameText;
        var statusNameModeChanges = SettingsSnapshot.Capture(baseConfig).Diff(beforeStatusNameMode);
        Assert.True(statusNameModeChanges.ActionsRefresh);
        Assert.False(statusNameModeChanges.TargetRefresh);
        Assert.False(statusNameModeChanges.ItemRefresh);
        Assert.False(statusNameModeChanges.MapRefresh);

        var beforeStatusDescMode = SettingsSnapshot.Capture(baseConfig);
        baseConfig.StatusDescriptionSettings.Mode = DisplayMode.InGameText;
        var statusDescModeChanges = SettingsSnapshot.Capture(baseConfig).Diff(beforeStatusDescMode);
        Assert.True(statusDescModeChanges.ActionsRefresh);

        var beforeStatusShowEnglish = SettingsSnapshot.Capture(baseConfig);
        baseConfig.StatusNameSettings.ShowEnglish = !baseConfig.StatusNameSettings.ShowEnglish;
        var statusShowEnglishChanges = SettingsSnapshot.Capture(baseConfig).Diff(beforeStatusShowEnglish);
        Assert.True(statusShowEnglishChanges.ActionsRefresh);
        Assert.False(statusShowEnglishChanges.PageSettingsChanged);
    }

    [Fact]
    public void Diff_CodexAndNotesModeChange_TriggersCodexRefresh()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };
        var before = SettingsSnapshot.Capture(config);

        config.CodexAndNotesSettings.Mode = DisplayMode.InGameText;
        var changes = SettingsSnapshot.Capture(config).Diff(before);

        Assert.True(changes.CodexRefresh);
        Assert.False(changes.QuestRefresh);
        Assert.False(changes.MenuRefresh);
    }
}
