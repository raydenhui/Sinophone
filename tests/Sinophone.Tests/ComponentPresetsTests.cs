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
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var preference = config.SurfaceSettingsFor(descriptor.Surface);
            Assert.Equal(DisplayMode.NativePage, preference.Mode);
            if (descriptor.SupportsShowEnglish)
                Assert.False(preference.ShowEnglish);
        }
    }

    [Fact]
    public void Apply_PluginSafe_UsesCompatibleNativeWhereSupported_AndOffOtherwise()
    {
        var config = new Configuration { NativeUiEnabled = true, PageAllSheets = true };

        ComponentPresets.Apply(config, ComponentPreset.PluginSafe);

        Assert.False(config.NativeUiEnabled);
        Assert.False(config.PageAllSheets);
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var expected = descriptor.SupportsInGameText ? DisplayMode.InGameText : DisplayMode.Off;
            Assert.Equal(expected, config.SurfaceSettingsFor(descriptor.Surface).Mode);
        }
    }

    [Fact]
    public void Apply_StoryOnly_EnablesNativePageOnlyForStoryDialogue()
    {
        var config = new Configuration();

        ComponentPresets.Apply(config, ComponentPreset.StoryOnly);

        Assert.True(config.NativeUiEnabled);
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var expected = descriptor.Category == SurfaceCategory.StoryDialogue
                ? DisplayMode.NativePage
                : DisplayMode.Off;
            Assert.Equal(expected, config.SurfaceSettingsFor(descriptor.Surface).Mode);
        }
    }

    [Fact]
    public void Apply_OverlayOnly_UsesOverlayWhereSupported_AndDisablesNativePages()
    {
        var config = new Configuration { NativeUiEnabled = true, PageAllSheets = true };

        ComponentPresets.Apply(config, ComponentPreset.OverlayOnly);

        Assert.False(config.NativeUiEnabled);
        Assert.False(config.PageAllSheets);
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var expected = descriptor.SupportsOverlay ? DisplayMode.Overlay : DisplayMode.Off;
            Assert.Equal(expected, config.SurfaceSettingsFor(descriptor.Surface).Mode);
        }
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
        Assert.Equal(DisplayMode.Off, config.QuestSettings.Mode);
        Assert.Null(ComponentPresets.GetCategoryMode(config, SurfaceCategory.StoryDialogue, s => config.SurfaceSettingsFor(s).Mode));
    }

    [Fact]
    public void AvailableModesForCategory_ListsSupportedModesWithoutDuplicates()
    {
        var storyModes = ComponentPresets.AvailableModesForCategory(SurfaceCategory.StoryDialogue);
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay], storyModes);

        var uiModes = ComponentPresets.AvailableModesForCategory(SurfaceCategory.UiSystems);
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage], uiModes);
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
        ComponentPresets.Apply(config, ComponentPreset.FullChinese);

        config.MenuSettings.Mode = DisplayMode.Off;
        Assert.Null(ComponentPresets.DetectActivePreset(config));

        ComponentPresets.Apply(config, ComponentPreset.PluginSafe);
        config.Enabled = false;
        Assert.Null(ComponentPresets.DetectActivePreset(config));

        config.Enabled = true;
        config.PageAllSheets = true;
        Assert.Null(ComponentPresets.DetectActivePreset(config));
    }

    [Fact]
    public void Apply_AndDetectActivePreset_CoverAll22SurfacesIncludingSixNewComponents()
    {
        var config = new Configuration();

        // FullChinese: all 22 surfaces in NativePage and all 8 ShowEnglish flags off.
        ComponentPresets.Apply(config, ComponentPreset.FullChinese);
        Assert.Equal(DisplayMode.NativePage, config.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.StatusNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.StatusDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.DutyDescriptionSettings.Mode);
        Assert.False(config.QuestSettings.ShowEnglish);
        Assert.False(config.StatusNameSettings.ShowEnglish);
        Assert.False(config.DutySettings.ShowEnglish);
        Assert.Equal(ComponentPreset.FullChinese, ComponentPresets.DetectActivePreset(config));

        // Mutating any of the 6 new surfaces breaks preset detection.
        foreach (var surface in new[]
        {
            TranslationSurface.QuestDetails,
            TranslationSurface.CollectibleNames,
            TranslationSurface.ItemDescriptions,
            TranslationSurface.StatusNames,
            TranslationSurface.StatusDescriptions,
            TranslationSurface.DutyDescriptions,
        })
        {
            ComponentPresets.Apply(config, ComponentPreset.FullChinese);
            config.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
            Assert.Null(ComponentPresets.DetectActivePreset(config));
        }

        // PluginSafe: StatusNames and StatusDescriptions use InGameText; page-only new surfaces stay Off.
        ComponentPresets.Apply(config, ComponentPreset.PluginSafe);
        Assert.Equal(DisplayMode.Off, config.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.StatusNameSettings.Mode);
        Assert.Equal(DisplayMode.InGameText, config.StatusDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.DutyDescriptionSettings.Mode);
        Assert.Equal(ComponentPreset.PluginSafe, ComponentPresets.DetectActivePreset(config));

        config.StatusDescriptionSettings.Mode = DisplayMode.Off;
        Assert.Null(ComponentPresets.DetectActivePreset(config));

        // StoryOnly: QuestDetails is NativePage; NamesWorld/UiSystems new surfaces stay Off.
        ComponentPresets.Apply(config, ComponentPreset.StoryOnly);
        Assert.Equal(DisplayMode.NativePage, config.QuestSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.StatusNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.StatusDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.DutyDescriptionSettings.Mode);
        Assert.Equal(ComponentPreset.StoryOnly, ComponentPresets.DetectActivePreset(config));

        config.QuestDetailSettings.Mode = DisplayMode.Off;
        Assert.Null(ComponentPresets.DetectActivePreset(config));

        // OverlayOnly: Talk, Subtitle, Items are Overlay; all 6 new surfaces stay Off.
        ComponentPresets.Apply(config, ComponentPreset.OverlayOnly);
        Assert.Equal(DisplayMode.Overlay, config.TalkSettings.Mode);
        Assert.Equal(DisplayMode.Overlay, config.SubtitleSettings.Mode);
        Assert.Equal(DisplayMode.Overlay, config.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.StatusNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.StatusDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.DutyDescriptionSettings.Mode);
        Assert.Equal(ComponentPreset.OverlayOnly, ComponentPresets.DetectActivePreset(config));
    }

    [Fact]
    public void AvailableModesForGroup_ReturnsCanonicalUnionForEveryGroup()
    {
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Quests));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Names));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Items));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Actions));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Statuses));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage], ComponentPresets.AvailableModesForGroup(SurfaceGroup.Duties));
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
        Assert.Equal(DisplayMode.NativePage, ComponentPresets.GetGroupMode(config, SurfaceGroup.Quests));

        // Mixed
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.ItemDescriptionSettings.Mode = DisplayMode.Off;
        Assert.Null(ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));

        // Auto resolution through EffectiveUiMode
        config.ActionSettings.Mode = DisplayMode.Auto;
        config.ActionDescriptionSettings.Mode = DisplayMode.Auto;
        Assert.Equal(DisplayMode.NativePage, ComponentPresets.GetGroupMode(config, SurfaceGroup.Actions));

        config.NativeUiEnabled = false;
        Assert.Equal(DisplayMode.InGameText, ComponentPresets.GetGroupMode(config, SurfaceGroup.Actions));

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

        // NativePage enables NativeUiEnabled and sets both children.
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Items, DisplayMode.NativePage);
        Assert.True(config.NativeUiEnabled);
        Assert.Equal(DisplayMode.NativePage, config.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));

        // Asymmetric fallback: Items -> InGameText keeps Items in InGameText and drops page-only ItemDescriptions to Off (Mixed).
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Items, DisplayMode.InGameText);
        Assert.Equal(DisplayMode.InGameText, config.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemDescriptionSettings.Mode);
        Assert.Null(ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));

        // Asymmetric fallback: Items -> Overlay keeps Items in Overlay and drops ItemDescriptions to Off (Mixed).
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Items, DisplayMode.Overlay);
        Assert.Equal(DisplayMode.Overlay, config.ItemNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemDescriptionSettings.Mode);
        Assert.Null(ComponentPresets.GetGroupMode(config, SurfaceGroup.Items));

        // Asymmetric fallback: Names -> InGameText sets Nameplates=InGameText, CollectibleNames=Off.
        ComponentPresets.SetGroupMode(config, SurfaceGroup.Names, DisplayMode.InGameText);
        Assert.Equal(DisplayMode.InGameText, config.NameplateSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.CollectibleNameSettings.Mode);
        Assert.Null(ComponentPresets.GetGroupMode(config, SurfaceGroup.Names));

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
        // Every registered group has a ShowEnglish-capable name child; None does not.
        foreach (var group in SurfaceRegistry.Groups)
            Assert.True(ComponentPresets.GroupSupportsShowEnglish(group.Group));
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

        // Enable Items: GroupCanShowEnglish becomes true, Get/Set read and update ItemNameSettings only.
        config.ItemNameSettings.Mode = DisplayMode.NativePage;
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

        // Page-only groups (Quests, Duties) disable GroupCanShowEnglish when NativeUiEnabled is false.
        config.QuestSettings.Mode = DisplayMode.NativePage;
        config.QuestSettings.ShowEnglish = true;
        config.DutySettings.Mode = DisplayMode.NativePage;
        config.DutySettings.ShowEnglish = true;
        Assert.True(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Quests));
        Assert.True(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Duties));

        config.NativeUiEnabled = false;
        Assert.False(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Quests));
        Assert.False(ComponentPresets.GroupCanShowEnglish(config, SurfaceGroup.Duties));
        Assert.False(ComponentPresets.GetGroupShowEnglish(config, SurfaceGroup.Quests));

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
}
