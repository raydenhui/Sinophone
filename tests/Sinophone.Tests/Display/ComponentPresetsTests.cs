using Sinophone.Display;

namespace Sinophone.Tests;

public class ComponentPresetsTests
{
    [Fact]
    public void Apply_FullChinese_SetsEverySurfaceToNativePage_AndDisablesShowEnglish()
    {
        var config = new Configuration();
        config.NameplateSettings.ShowEnglish = true;
        config.ItemNameSettings.ShowEnglish = true;

        ComponentPresets.Apply(config, ComponentPreset.FullChinese);

        Assert.True(config.Enabled);
        Assert.True(config.NativeUiEnabled);
        Assert.False(config.PageAllSheets);
        Assert.False(config.PageSensitiveSheets);
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var preference = config.SurfaceSettingsFor(descriptor.Surface);
            var expectedMode = descriptor.SupportsPage ? DisplayMode.NativePage : DisplayMode.Off;
            Assert.Equal(expectedMode, preference.Mode);
            if (descriptor.SupportsShowEnglish)
                Assert.False(preference.ShowEnglish);
        }
    }

    [Fact]
    public void Apply_PluginSafe_UsesHybridInGameTextAndSafeNativePages_AndLeavesSensitivePageOnlyOff()
    {
        var config = new Configuration { NativeUiEnabled = false, PageAllSheets = true, PageSensitiveSheets = true };

        ComponentPresets.Apply(config, ComponentPreset.PluginSafe);

        Assert.True(config.NativeUiEnabled);
        Assert.Equal(StoryPagePolicy.None, config.StoryPages);
        Assert.False(config.PageSensitiveSheets);
        Assert.False(config.PageAllSheets);

        var inGameCount = 0;
        var nativePageCount = 0;
        var offCount = 0;
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var expected = descriptor.SupportsInGameText
                ? DisplayMode.InGameText
                : !descriptor.IsCompatibilitySensitive && descriptor.SupportsPage
                    ? DisplayMode.NativePage
                    : DisplayMode.Off;
            var actual = config.SurfaceSettingsFor(descriptor.Surface).Mode;
            Assert.Equal(expected, actual);

            if (actual == DisplayMode.InGameText)
                inGameCount++;
            else if (actual == DisplayMode.NativePage)
                nativePageCount++;
            else
                offCount++;
        }

        Assert.Equal(24, inGameCount);
        Assert.Equal(12, nativePageCount);
        Assert.Equal(5, offCount);
        Assert.Equal(DisplayMode.InGameText, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.ShopSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.QuestSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.DutySettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.DutyDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.MinionAndPetSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.MenuSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.ChatLogSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.OtherItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.VoyageSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.OtherMenuSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.CombatAndLinkedChatLogSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.SurfaceSettingsFor(TranslationSurface.Others).Mode);
        Assert.Equal(DisplayMode.InGameText, config.CodexAndNotesSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ActionExtraSystemSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.MapExtraSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.DutyExtraDetailSettings.Mode);
        foreach (var descriptor in SurfaceRegistry.All.Where(static d => d.SupportsShowEnglish))
        {
            Assert.Equal(
                ComponentPresets.DefaultShowEnglishFor(descriptor.Surface),
                config.SurfaceSettingsFor(descriptor.Surface).ShowEnglish);
        }
    }

    [Fact]
    public void Apply_StoryOnly_UsesStoryPagesAndPluginSafeCoreInGameText()
    {
        var config = new Configuration { PageSensitiveSheets = true };
        ComponentPresets.Apply(config, ComponentPreset.FullChinese);

        ComponentPresets.Apply(config, ComponentPreset.StoryOnly);

        Assert.True(config.NativeUiEnabled);
        Assert.Equal(StoryPagePolicy.All, config.StoryPages);
        Assert.False(config.PageSensitiveSheets);
        Assert.False(config.PageAllSheets);

        HashSet<TranslationSurface> expectedPage =
        [
            TranslationSurface.Talk,
            TranslationSurface.Subtitle,
            TranslationSurface.ChatBubbles,
            TranslationSurface.BattleTalk,
            TranslationSurface.CodexAndNotes,
            TranslationSurface.OverworldActivities,
        ];
        HashSet<TranslationSurface> expectedInGame =
        [
            TranslationSurface.Selection,
            TranslationSurface.Quests,
            TranslationSurface.QuestDetails,
            TranslationSurface.Nameplates,
            TranslationSurface.Interactables,
            TranslationSurface.Items,
            TranslationSurface.ItemDescriptions,
            TranslationSurface.Actions,
            TranslationSurface.ActionDescriptions,
            TranslationSurface.StatusNames,
            TranslationSurface.StatusDescriptions,
            TranslationSurface.Map,
            TranslationSurface.Duties,
            TranslationSurface.DutyDescriptions,
        ];

        var pageCount = 0;
        var inGameCount = 0;
        var offCount = 0;
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var expected = expectedPage.Contains(descriptor.Surface)
                ? DisplayMode.NativePage
                : expectedInGame.Contains(descriptor.Surface)
                    ? DisplayMode.InGameText
                    : DisplayMode.Off;
            var actual = config.SurfaceSettingsFor(descriptor.Surface).Mode;
            Assert.Equal(expected, actual);

            if (actual == DisplayMode.NativePage)
                pageCount++;
            else if (actual == DisplayMode.InGameText)
                inGameCount++;
            else
                offCount++;

            if (descriptor.SupportsShowEnglish)
            {
                Assert.Equal(
                    ComponentPresets.DefaultShowEnglishFor(descriptor.Surface),
                    config.SurfaceSettingsFor(descriptor.Surface).ShowEnglish);
            }
        }

        Assert.Equal(6, pageCount);
        Assert.Equal(14, inGameCount);
        Assert.Equal(21, offCount);
        Assert.Equal(ComponentPreset.StoryOnly, ComponentPresets.DetectActivePreset(config));
    }

    [Fact]
    public void Apply_OverlayOnly_UsesOverlayWhereSupported_AndDisablesNativePages()
    {
        var config = new Configuration { NativeUiEnabled = true, PageAllSheets = true, PageSensitiveSheets = true };
        ComponentPresets.Apply(config, ComponentPreset.FullChinese);

        ComponentPresets.Apply(config, ComponentPreset.OverlayOnly);

        Assert.False(config.NativeUiEnabled);
        Assert.Equal(StoryPagePolicy.None, config.StoryPages);
        Assert.False(config.PageSensitiveSheets);
        Assert.False(config.PageAllSheets);
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var expected = descriptor.SupportsOverlay ? DisplayMode.Overlay : DisplayMode.Off;
            Assert.Equal(expected, config.SurfaceSettingsFor(descriptor.Surface).Mode);
            if (descriptor.SupportsShowEnglish)
            {
                Assert.Equal(
                    ComponentPresets.DefaultShowEnglishFor(descriptor.Surface),
                    config.SurfaceSettingsFor(descriptor.Surface).ShowEnglish);
            }
        }

        Assert.Equal(ComponentPreset.OverlayOnly, ComponentPresets.DetectActivePreset(config));
    }

    [Fact]
    public void SetCategoryMode_AppliesToSupportedSurfacesAndLeavesUnsupportedOff()
    {
        var config = new Configuration { NativeUiEnabled = false };

        ComponentPresets.SetCategoryMode(config, SurfaceCategory.UiSystems, DisplayMode.NativePage);
        Assert.True(config.NativeUiEnabled);
        Assert.Equal(DisplayMode.NativePage,
            ComponentPresets.GetCategoryMode(config, SurfaceCategory.UiSystems, s => config.SurfaceSettingsFor(s).Mode));

        ComponentPresets.SetCategoryMode(config, SurfaceCategory.StoryDialogue, DisplayMode.InGameText);
        Assert.Equal(DisplayMode.InGameText, config.TalkSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.QuestSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.OverworldActivitySettings.Mode);
        Assert.Null(ComponentPresets.GetCategoryMode(config, SurfaceCategory.StoryDialogue, s => config.SurfaceSettingsFor(s).Mode));
    }

    [Fact]
    public void AvailableModesForCategory_ListsSupportedModesWithoutDuplicates()
    {
        var storyModes = ComponentPresets.AvailableModesForCategory(SurfaceCategory.StoryDialogue);
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay], storyModes);

        var uiModes = ComponentPresets.AvailableModesForCategory(SurfaceCategory.UiSystems);
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], uiModes);
    }

    [Fact]
    public void CanShowEnglish_ReturnsFalse_WhenOffInapplicableOrOverridden()
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            PageAllSheets = false,
        };
        config.NameplateSettings.Mode = DisplayMode.Off;
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.ActionSettings.Mode = DisplayMode.NativePage;
        config.MapSettings.Mode = DisplayMode.Auto;

        // Surfaces without bilingual English toggle always return false.
        Assert.False(ComponentPresets.CanShowEnglish(config, TranslationSurface.ActionDescriptions));
        Assert.False(ComponentPresets.CanShowEnglish(config, TranslationSurface.Menus));

        // Talk supports Show English when Talk and ShowSpeakerName are enabled.
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Talk));
        config.ShowSpeakerName = false;
        Assert.False(ComponentPresets.CanShowEnglish(config, TranslationSurface.Talk));
        config.ShowSpeakerName = true;
        config.TalkSettings.Mode = DisplayMode.Off;
        Assert.False(ComponentPresets.CanShowEnglish(config, TranslationSurface.Talk));
        config.TalkSettings.Mode = DisplayMode.InGameText;
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Talk));

        // Explicit Off disables the toggle.
        Assert.False(ComponentPresets.CanShowEnglish(config, TranslationSurface.Nameplates));

        // Active modes allow the toggle when translation and pages are enabled.
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Items));
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Actions));
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Map));

        // With Use native pages off, surfaces with InGameText/Overlay fallback keep Show English enabled.
        config.NativeUiEnabled = false;
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Actions));
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Map));
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Items));

        config.ActionSettings.Mode = DisplayMode.Off;
        config.MapSettings.Mode = DisplayMode.Off;
        Assert.False(ComponentPresets.CanShowEnglish(config, TranslationSurface.Actions));
        Assert.False(ComponentPresets.CanShowEnglish(config, TranslationSurface.Map));

        config.ActionSettings.Mode = DisplayMode.InGameText;
        config.MapSettings.Mode = DisplayMode.InGameText;
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Actions));
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Map));

        config.ItemNameSettings.Mode = DisplayMode.Overlay;
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.Items));

        // PageAllSheets and global Enabled=false disable every Show English toggle.
        config.NativeUiEnabled = true;
        config.PageAllSheets = true;
        Assert.False(ComponentPresets.CanShowEnglish(config, TranslationSurface.Items));

        config.PageAllSheets = false;
        config.Enabled = false;
        Assert.False(ComponentPresets.CanShowEnglish(config, TranslationSurface.Items));
    }

    [Theory]
    [InlineData(ComponentPreset.FullChinese)]
    [InlineData(ComponentPreset.PluginSafe)]
    [InlineData(ComponentPreset.StoryOnly)]
    [InlineData(ComponentPreset.OverlayOnly)]
    public void DetectActivePreset_ReturnsAppliedPreset(ComponentPreset preset)
    {
        var config = new Configuration();
        ComponentPresets.Apply(config, preset);

        Assert.Equal(preset, ComponentPresets.DetectActivePreset(config));
    }

    [Fact]
    public void DetectActivePreset_ReturnsNull_WhenCustomizedOrDisabled()
    {
        var config = new Configuration();

        foreach (var descriptor in SurfaceRegistry.All)
        {
            if (!descriptor.SupportsPage)
                continue;

            ComponentPresets.Apply(config, ComponentPreset.FullChinese);
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;
            Assert.Null(ComponentPresets.DetectActivePreset(config));
        }

        // Superseded surfaces (Items/Menus/ChatLog) stay covered when FullChinese is active.
        ComponentPresets.Apply(config, ComponentPreset.FullChinese);
        config.MenuSettings.Mode = DisplayMode.InGameText;
        Assert.True(ComponentPresets.IsSupersededInUi(config, TranslationSurface.Menus));
        Assert.Equal(ComponentPreset.FullChinese, ComponentPresets.DetectActivePreset(config));

        ComponentPresets.Apply(config, ComponentPreset.PluginSafe);
        config.Enabled = false;
        Assert.Null(ComponentPresets.DetectActivePreset(config));

        config.Enabled = true;
        config.PageAllSheets = true;
        Assert.Null(ComponentPresets.DetectActivePreset(config));
    }

    [Fact]
    public void AvailableModesForGroup_ReturnsCanonicalUnionForEveryGroup()
    {
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Quests));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Names));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Items));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Actions));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Statuses));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Map));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Menus));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Duties));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.ChatLog));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Social));
        Assert.Equal([DisplayMode.Off], ComponentPresets.AvailableModesForGroup(SurfaceGroup.None));
    }

    [Fact]
    public void GetGroupMode_ReturnsUniformModeOrNullWhenMixed()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;

        // Uniform Off
        Assert.Equal(DisplayMode.Off, ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));
        Assert.Null(ComponentPresets.GetGroupMode(config, SurfaceGroup.None));

        // Uniform NativePage
        config.QuestSettings.Mode = DisplayMode.NativePage;
        config.QuestDetailSettings.Mode = DisplayMode.NativePage;
        config.CodexAndNotesSettings.Mode = DisplayMode.NativePage;
        config.OverworldActivitySettings.Mode = DisplayMode.NativePage;
        Assert.Equal(DisplayMode.NativePage, ComponentPresets.GetGroupMode(config, SurfaceGroup.Quests));

        // Mixed
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.ItemDescriptionSettings.Mode = DisplayMode.Off;
        Assert.Null(ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));

        // Auto resolution through EffectiveUiMode
        config.ActionSettings.Mode = DisplayMode.Auto;
        config.ActionDescriptionSettings.Mode = DisplayMode.Auto;
        config.ActionExtraSystemSettings.Mode = DisplayMode.Auto;
        Assert.Equal(DisplayMode.NativePage, ComponentPresets.GetGroupMode(config, SurfaceGroup.Actions));

        config.NativeUiEnabled = false;
        Assert.Null(ComponentPresets.GetGroupMode(config, SurfaceGroup.Actions));

        // PageAllSheets overrides every group to NativePage
        config.PageAllSheets = true;
        Assert.Equal(DisplayMode.NativePage, ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));
        config.PageAllSheets = false;

        // Custom effectiveMode delegate is honored
        Assert.Equal(
            DisplayMode.InGameText,
            ComponentPresets.GetGroupMode(config, SurfaceGroup.Items, _ => DisplayMode.InGameText));
    }

    [Fact]
    public void SetGroupMode_HandlesAsymmetricFallbacksUniformModesAndNativeUiMasterSwitch()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };

        // SurfaceGroup.None is a safe no-op and does not flip NativeUiEnabled.
        ComponentPresets.SetGroupMode(config, SurfaceGroup.None, DisplayMode.NativePage);
        Assert.False(config.NativeUiEnabled);

        // NativePage enables NativeUiEnabled, sets page-supporting children to NativePage, leaves superseded Items Off,
        // and still reports uniform NativePage for the group because Items is covered by OtherItemNames.
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Items, DisplayMode.NativePage);
        Assert.True(config.NativeUiEnabled);
        Assert.Equal(DisplayMode.Off, config.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.OtherItemNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ShopSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CraftingLogSettings.Mode);
        Assert.True(ComponentPresets.IsSupersededInUi(config, TranslationSurface.Items));
        Assert.Equal(DisplayMode.NativePage, ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));

        // Asymmetric fallback: Items -> InGameText keeps Items, ItemDescriptions & Shops in InGameText and drops page-only children to Off (Mixed).
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Items, DisplayMode.InGameText);
        Assert.Equal(DisplayMode.InGameText, config.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.OtherItemNameSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemCategorySettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.ShopSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.CraftingLogSettings.Mode);
        Assert.Null(ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));

        // Asymmetric fallback: Items -> Overlay keeps Items in Overlay and drops page-only children to Off (Mixed).
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Items, DisplayMode.Overlay);
        Assert.Equal(DisplayMode.Overlay, config.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ShopSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.CraftingLogSettings.Mode);
        Assert.Null(ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));

        // Symmetric group: Names -> InGameText sets all four children (Nameplates, Interactables, MinionsAndPets, CollectibleNames).
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Names, DisplayMode.InGameText);
        Assert.Equal(DisplayMode.InGameText, config.NameplateSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.InteractableSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.MinionAndPetSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, ComponentPresets.GetGroupMode(config, SurfaceGroup.Names));

        // Asymmetric fallback: Menus -> InGameText sets Menus to InGameText and drops page-only Guides to Off (Mixed).
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Menus, DisplayMode.InGameText);
        Assert.Equal(DisplayMode.InGameText, config.MenuSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.GuideSettings.Mode);
        Assert.Null(ComponentPresets.GetGroupMode(config, SurfaceGroup.Menus));

        // Symmetric group: Statuses -> InGameText sets both StatusNames and StatusDescriptions.
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Statuses, DisplayMode.InGameText);
        Assert.Equal(DisplayMode.InGameText, config.StatusNameSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.StatusDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, ComponentPresets.GetGroupMode(config, SurfaceGroup.Statuses));

        // Off clears every child uniformly.
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Items, DisplayMode.Off);
        Assert.Equal(DisplayMode.Off, config.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));
    }

    [Fact]
    public void GroupShowEnglishHelpers_RespectCapabilitiesActiveModesAndOnlyToggleApplicableChildren()
    {
        // Seven groups have ShowEnglish-capable name children; Menus, Social, and None do not.
        SurfaceGroup[] expectedShowEnglishGroups =
        [
            SurfaceGroup.Quests,
            SurfaceGroup.Names,
            SurfaceGroup.Items,
            SurfaceGroup.Actions,
            SurfaceGroup.Statuses,
            SurfaceGroup.Map,
            SurfaceGroup.Duties,
        ];
        foreach (var group in SurfaceRegistry.Groups)
        {
            Assert.Equal(
                expectedShowEnglishGroups.Contains(group.Group),
                ComponentPresets.GroupSupportsShowEnglish(group.Group));
        }
        Assert.False(ComponentPresets.GroupSupportsShowEnglish(SurfaceGroup.None));

        var config = new Configuration { Enabled = true, NativeUiEnabled = true, PageAllSheets = false };
        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;

        // When name child is Off, even if description child is NativePage, GroupCanShowEnglish is false.
        config.ItemNameSettings.Mode = DisplayMode.Off;
        config.ItemNameSettings.ShowEnglish = true;
        config.ItemDescriptionSettings.Mode = DisplayMode.NativePage;
        config.ItemDescriptionSettings.ShowEnglish = false;

        Assert.False(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Items));
        Assert.False(ComponentPresets.GetGroupShowEnglish(config, SurfaceGroup.Items));

        // SetGroupShowEnglish must not touch disabled/non-applicable children.
        ComponentPresets.SetGroupShowEnglish(config, SurfaceGroup.Items, false);
        Assert.True(config.ItemNameSettings.ShowEnglish);
        Assert.False(config.ItemDescriptionSettings.ShowEnglish);

        // Enable Items in InGameText: GroupCanShowEnglish becomes true, Get/Set read and update ItemNameSettings only.
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        Assert.True(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Items));
        Assert.True(ComponentPresets.GetGroupShowEnglish(config, SurfaceGroup.Items));

        ComponentPresets.SetGroupShowEnglish(config, SurfaceGroup.Items, false);
        Assert.False(config.ItemNameSettings.ShowEnglish);
        Assert.False(config.ItemDescriptionSettings.ShowEnglish);
        Assert.False(ComponentPresets.GetGroupShowEnglish(config, SurfaceGroup.Items));

        ComponentPresets.SetGroupShowEnglish(config, SurfaceGroup.Items, true);
        Assert.True(config.ItemNameSettings.ShowEnglish);
        Assert.False(config.ItemDescriptionSettings.ShowEnglish);
        Assert.True(ComponentPresets.GetGroupShowEnglish(config, SurfaceGroup.Items));

        // Enable OtherItemNames in NativePage: Items is superseded (CanShowEnglish=false),
        // and GroupShowEnglish routes cleanly to OtherItemNames instead.
        config.OtherItemNameSettings.Mode = DisplayMode.NativePage;
        config.OtherItemNameSettings.ShowEnglish = false;
        Assert.False(ComponentPresets.CanShowEnglish(config, TranslationSurface.Items));
        Assert.True(ComponentPresets.CanShowEnglish(config, TranslationSurface.OtherItemNames));
        Assert.True(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Items));
        Assert.False(ComponentPresets.GetGroupShowEnglish(config, SurfaceGroup.Items));
        ComponentPresets.SetGroupShowEnglish(config, SurfaceGroup.Items, true);
        Assert.True(config.OtherItemNameSettings.ShowEnglish);
        config.OtherItemNameSettings.Mode = DisplayMode.Off;

        // Quests and Duties stay usable when NativeUiEnabled is false because both support
        // InGameText fallback.
        config.QuestSettings.Mode = DisplayMode.NativePage;
        config.QuestSettings.ShowEnglish = true;
        config.DutySettings.Mode = DisplayMode.NativePage;
        config.DutySettings.ShowEnglish = true;
        Assert.True(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Quests));
        Assert.True(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Duties));

        config.NativeUiEnabled = false;
        Assert.True(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Quests));
        Assert.True(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Duties));
        Assert.True(ComponentPresets.GetGroupShowEnglish(config, SurfaceGroup.Quests));
        Assert.True(ComponentPresets.GetGroupShowEnglish(config, SurfaceGroup.Duties));

        // Statuses stays usable with NativeUiEnabled=false because StatusNames supports InGameText fallback.
        config.StatusNameSettings.Mode = DisplayMode.InGameText;
        config.StatusNameSettings.ShowEnglish = true;
        Assert.True(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Statuses));
        Assert.True(ComponentPresets.GetGroupShowEnglish(config, SurfaceGroup.Statuses));

        // Custom effectiveMode delegate works with GroupCanShowEnglish / GetGroupShowEnglish / SetGroupShowEnglish.
        config.NativeUiEnabled = true;
        Assert.False(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Statuses, _ => DisplayMode.Off));
        Assert.True(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Statuses, _ => DisplayMode.NativePage));

        // PageAllSheets and Enabled=false disable GroupCanShowEnglish for all groups.
        config.PageAllSheets = true;
        Assert.False(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Items));
        config.PageAllSheets = false;
        config.Enabled = false;
        Assert.False(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Items));
    }

    [Fact]
    public void DefaultShowEnglishFor_IncludesOtherItemNames()
        => Assert.True(ComponentPresets.DefaultShowEnglishFor(TranslationSurface.OtherItemNames));
}
