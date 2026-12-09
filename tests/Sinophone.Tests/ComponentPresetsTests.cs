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
}
