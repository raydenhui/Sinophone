namespace Sinophone.Display;

/// <summary>Presets that configure every translation component in one click.</summary>
public enum ComponentPreset
{
    FullChinese,
    PluginSafe,
    StoryOnly,
    OverlayOnly,
}

/// <summary>Applies component presets and class-level bulk mode changes.</summary>
public static class ComponentPresets
{
    public static void Apply(Configuration configuration, ComponentPreset preset)
    {
        configuration.Enabled = true;
        configuration.PageAllSheets = false;

        switch (preset)
        {
            case ComponentPreset.FullChinese:
                configuration.NativeUiEnabled = true;
                configuration.StoryPages = StoryPagePolicy.All;
                foreach (var descriptor in SurfaceRegistry.All)
                {
                    var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
                    preference.Mode = descriptor.SupportsPage ? DisplayMode.NativePage : DisplayMode.Off;
                    if (descriptor.Category == SurfaceCategory.NamesWorld)
                        preference.ShowEnglish = false;
                }

                break;

            case ComponentPreset.PluginSafe:
                configuration.NativeUiEnabled = false;
                configuration.StoryPages = StoryPagePolicy.None;
                foreach (var descriptor in SurfaceRegistry.All)
                {
                    var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
                    preference.Mode = descriptor.SupportsInGameText
                        ? DisplayMode.InGameText
                        : DisplayMode.Off;
                }

                break;

            case ComponentPreset.StoryOnly:
                configuration.NativeUiEnabled = true;
                configuration.StoryPages = StoryPagePolicy.All;
                foreach (var descriptor in SurfaceRegistry.All)
                {
                    var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
                    preference.Mode = descriptor.Category == SurfaceCategory.StoryDialogue
                        ? DisplayMode.NativePage
                        : DisplayMode.Off;
                }

                break;

            case ComponentPreset.OverlayOnly:
                configuration.NativeUiEnabled = false;
                configuration.StoryPages = StoryPagePolicy.None;
                foreach (var descriptor in SurfaceRegistry.All)
                {
                    var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
                    preference.Mode = descriptor.SupportsOverlay
                        ? DisplayMode.Overlay
                        : DisplayMode.Off;
                }

                break;
        }
    }

    public static IReadOnlyList<DisplayMode> AvailableModesForCategory(SurfaceCategory category)
    {
        var modes = new List<DisplayMode> { DisplayMode.Off, DisplayMode.NativePage };
        var descriptors = SurfaceRegistry.InCategory(category);
        if (descriptors.Any(d => d.SupportsInGameText))
            modes.Add(DisplayMode.InGameText);
        if (descriptors.Any(d => d.SupportsOverlay))
            modes.Add(DisplayMode.Overlay);
        return modes;
    }

    public static void SetCategoryMode(Configuration configuration, SurfaceCategory category, DisplayMode mode)
    {
        if (mode == DisplayMode.NativePage && !configuration.NativeUiEnabled)
            configuration.NativeUiEnabled = true;

        foreach (var descriptor in SurfaceRegistry.InCategory(category))
        {
            var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
            preference.Mode = SupportsMode(descriptor, mode) ? mode : DisplayMode.Off;
        }
    }

    private static bool SupportsMode(SurfaceDescriptor descriptor, DisplayMode mode)
        => mode switch
        {
            DisplayMode.NativePage => descriptor.SupportsPage,
            DisplayMode.InGameText => descriptor.SupportsInGameText,
            DisplayMode.Overlay => descriptor.SupportsOverlay,
            DisplayMode.Off => true,
            _ => false,
        };

    public static DisplayMode? GetCategoryMode(
        Configuration configuration,
        SurfaceCategory category,
        Func<TranslationSurface, DisplayMode> resolveMode)
    {
        DisplayMode? shared = null;
        foreach (var descriptor in SurfaceRegistry.InCategory(category))
        {
            var mode = resolveMode(descriptor.Surface);
            if (shared is null)
                shared = mode;
            else if (shared != mode)
                return null;
        }

        return shared;
    }

    /// <summary>
    /// True when the <c>Show English</c> toggle has an active effect for <paramref name="surface"/>.
    /// Disabled when the surface does not support bilingual names, translation is off, the surface
    /// resolves to Off (including page-only surfaces when game pages are off), or every-sheet raw
    /// override is active.
    /// </summary>
    public static bool CanShowEnglish(Configuration configuration, TranslationSurface surface)
    {
        var descriptor = SurfaceRegistry.For(surface);
        if (!descriptor.SupportsShowEnglish || !configuration.Enabled || configuration.PageAllSheets)
            return false;

        var mode = configuration.SurfaceSettingsFor(surface).Mode;
        if (mode == DisplayMode.Off)
            return false;

        if (mode == DisplayMode.NativePage && !configuration.NativeUiEnabled)
            return descriptor.SupportsInGameText || descriptor.SupportsOverlay;

        if (mode == DisplayMode.Auto)
            return (descriptor.SupportsPage && configuration.NativeUiEnabled)
                   || descriptor.SupportsInGameText
                   || descriptor.SupportsOverlay;

        return true;
    }
}
