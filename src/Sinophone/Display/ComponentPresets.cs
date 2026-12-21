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
    private static readonly HashSet<TranslationSurface> StoryOnlyPageSurfaces =
    [
        TranslationSurface.Talk,
        TranslationSurface.Subtitle,
        TranslationSurface.ChatBubbles,
        TranslationSurface.BattleTalk,
        TranslationSurface.CodexAndNotes,
        TranslationSurface.OverworldActivities,
    ];

    private static readonly HashSet<TranslationSurface> StoryOnlyInGameTextSurfaces =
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

    /// <summary>
    /// Default <see cref="SurfacePreference.ShowEnglish"/> value for a surface on non-FullChinese
    /// presets, matching fresh configuration defaults for bilingual short names.
    /// </summary>
    public static bool DefaultShowEnglishFor(TranslationSurface surface)
        => surface is TranslationSurface.Talk
            or TranslationSurface.Nameplates
            or TranslationSurface.Interactables
            or TranslationSurface.Items
            or TranslationSurface.Actions
            or TranslationSurface.StatusNames
            or TranslationSurface.Map;

    public static void Apply(Configuration configuration, ComponentPreset preset)
    {
        configuration.Enabled = true;
        configuration.PageAllSheets = false;
        configuration.PageSensitiveSheets = false;

        switch (preset)
        {
            case ComponentPreset.FullChinese:
                configuration.NativeUiEnabled = true;
                configuration.StoryPages = StoryPagePolicy.All;
                foreach (var descriptor in SurfaceRegistry.All)
                {
                    var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
                    preference.Mode = ExpectedModeFor(ComponentPreset.FullChinese, descriptor);
                    if (descriptor.SupportsShowEnglish)
                        preference.ShowEnglish = false;
                }

                break;

            case ComponentPreset.PluginSafe:
                configuration.NativeUiEnabled = true;
                configuration.StoryPages = StoryPagePolicy.None;
                foreach (var descriptor in SurfaceRegistry.All)
                {
                    var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
                    preference.Mode = ExpectedModeFor(ComponentPreset.PluginSafe, descriptor);
                    if (descriptor.SupportsShowEnglish)
                        preference.ShowEnglish = DefaultShowEnglishFor(descriptor.Surface);
                }

                break;

            case ComponentPreset.StoryOnly:
                configuration.NativeUiEnabled = true;
                configuration.StoryPages = StoryPagePolicy.All;
                foreach (var descriptor in SurfaceRegistry.All)
                {
                    var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
                    preference.Mode = ExpectedModeFor(ComponentPreset.StoryOnly, descriptor);
                    if (descriptor.SupportsShowEnglish)
                        preference.ShowEnglish = DefaultShowEnglishFor(descriptor.Surface);
                }

                break;

            case ComponentPreset.OverlayOnly:
                configuration.NativeUiEnabled = false;
                configuration.StoryPages = StoryPagePolicy.None;
                foreach (var descriptor in SurfaceRegistry.All)
                {
                    var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
                    preference.Mode = ExpectedModeFor(ComponentPreset.OverlayOnly, descriptor);
                    if (descriptor.SupportsShowEnglish)
                        preference.ShowEnglish = DefaultShowEnglishFor(descriptor.Surface);
                }

                break;
        }
    }

    /// <summary>
    /// True when <paramref name="surface"/> is a window-scoped compatible-native / overlay
    /// sub-component currently covered by its sibling <see cref="DisplayMode.NativePage"/> surface
    /// (or by <see cref="Configuration.PageAllSheets"/>).
    /// </summary>
    public static bool IsSupersededInUi(
        Configuration configuration,
        TranslationSurface surface,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        var descriptor = SurfaceRegistry.For(surface);
        if (descriptor.SupersededByPageSurface is not { } pageSurface)
            return false;

        if (configuration.PageAllSheets)
            return true;

        var siblingMode = effectiveMode is not null
            ? effectiveMode(pageSurface)
            : EffectiveUiMode(configuration, pageSurface);
        return siblingMode == DisplayMode.NativePage;
    }

    public static DisplayMode EffectiveUiMode(Configuration configuration, TranslationSurface surface)
    {
        var descriptor = SurfaceRegistry.For(surface);
        if (configuration.PageAllSheets && descriptor.SupportsPage)
            return DisplayMode.NativePage;

        var mode = configuration.SurfaceSettingsFor(surface).Mode;
        if (mode != DisplayMode.Auto)
            return mode;

        if (descriptor.SupportsPage && configuration.NativeUiEnabled)
            return DisplayMode.NativePage;
        if (descriptor.SupportsInGameText)
            return DisplayMode.InGameText;
        if (descriptor.SupportsOverlay)
            return DisplayMode.Overlay;
        return DisplayMode.Off;
    }

    public static IReadOnlyList<DisplayMode> AvailableModesForCategory(SurfaceCategory category)
        => AvailableModesFor(SurfaceRegistry.InCategory(category));

    public static IReadOnlyList<DisplayMode> AvailableModesForGroup(SurfaceGroup group)
        => AvailableModesFor(SurfaceRegistry.ChildrenOf(group));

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

    public static void SetGroupMode(Configuration configuration, SurfaceGroup group, DisplayMode mode)
    {
        var children = SurfaceRegistry.ChildrenOf(group);
        if (children.Count == 0)
            return;

        if (mode == DisplayMode.NativePage && !configuration.NativeUiEnabled)
            configuration.NativeUiEnabled = true;

        foreach (var descriptor in children)
        {
            var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
            preference.Mode = SupportsMode(descriptor, mode) ? mode : DisplayMode.Off;
        }
    }

    private static IReadOnlyList<DisplayMode> AvailableModesFor(IReadOnlyList<SurfaceDescriptor> descriptors)
    {
        var page = false;
        var text = false;
        var overlay = false;
        foreach (var descriptor in descriptors)
        {
            if (descriptor.SupportsPage)
                page = true;
            if (descriptor.SupportsInGameText)
                text = true;
            if (descriptor.SupportsOverlay)
                overlay = true;
        }

        return DisplayModeOptions.Canonical(page, text, overlay);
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
            var mode = IsSupersededInUi(configuration, descriptor.Surface, resolveMode)
                ? DisplayMode.NativePage
                : resolveMode(descriptor.Surface);
            if (shared is null)
                shared = mode;
            else if (shared != mode)
                return null;
        }

        return shared;
    }

    /// <summary>
    /// Returns the shared <see cref="DisplayMode"/> across all children of <paramref name="group"/>,
    /// or <see langword="null"/> when the children are in mixed modes (or the group has no children).
    /// </summary>
    public static DisplayMode? GetGroupMode(
        Configuration configuration,
        SurfaceGroup group,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        DisplayMode? shared = null;
        foreach (var descriptor in SurfaceRegistry.ChildrenOf(group))
        {
            var mode = IsSupersededInUi(configuration, descriptor.Surface, effectiveMode)
                ? DisplayMode.NativePage
                : effectiveMode is not null
                    ? effectiveMode(descriptor.Surface)
                    : EffectiveUiMode(configuration, descriptor.Surface);
            if (shared is null)
                shared = mode;
            else if (shared != mode)
                return null;
        }

        return shared;
    }

    /// <summary>True when at least one child of <paramref name="group"/> supports Show English.</summary>
    public static bool GroupSupportsShowEnglish(SurfaceGroup group)
    {
        foreach (var descriptor in SurfaceRegistry.ChildrenOf(group))
        {
            if (descriptor.SupportsShowEnglish)
                return true;
        }

        return false;
    }

    /// <summary>True when at least one child of <paramref name="group"/> can currently use Show English.</summary>
    public static bool GroupCanShowEnglish(
        Configuration configuration,
        SurfaceGroup group,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        foreach (var descriptor in SurfaceRegistry.ChildrenOf(group))
        {
            if (CanShowEnglishWithMode(configuration, descriptor, effectiveMode))
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when at least one child of <paramref name="group"/> can use Show English and every
    /// applicable child currently has Show English enabled.
    /// </summary>
    public static bool GetGroupShowEnglish(
        Configuration configuration,
        SurfaceGroup group,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        var anyApplicable = false;
        foreach (var descriptor in SurfaceRegistry.ChildrenOf(group))
        {
            if (!CanShowEnglishWithMode(configuration, descriptor, effectiveMode))
                continue;

            anyApplicable = true;
            if (!configuration.SurfaceSettingsFor(descriptor.Surface).ShowEnglish)
                return false;
        }

        return anyApplicable;
    }

    /// <summary>Sets Show English on every applicable child of <paramref name="group"/>.</summary>
    public static void SetGroupShowEnglish(
        Configuration configuration,
        SurfaceGroup group,
        bool showEnglish,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        foreach (var descriptor in SurfaceRegistry.ChildrenOf(group))
        {
            if (CanShowEnglishWithMode(configuration, descriptor, effectiveMode))
                configuration.SurfaceSettingsFor(descriptor.Surface).ShowEnglish = showEnglish;
        }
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

        if (IsSupersededInUi(configuration, surface))
            return false;

        if (surface == TranslationSurface.Talk && !configuration.ShowSpeakerName)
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

    private static bool CanShowEnglishWithMode(
        Configuration configuration,
        SurfaceDescriptor descriptor,
        Func<TranslationSurface, DisplayMode>? effectiveMode)
    {
        if (effectiveMode is null)
            return CanShowEnglish(configuration, descriptor.Surface);

        if (!descriptor.SupportsShowEnglish || !configuration.Enabled || configuration.PageAllSheets)
            return false;

        if (IsSupersededInUi(configuration, descriptor.Surface, effectiveMode))
            return false;

        if (descriptor.Surface == TranslationSurface.Talk && !configuration.ShowSpeakerName)
            return false;

        var mode = effectiveMode(descriptor.Surface);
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

    /// <summary>
    /// Returns the preset whose effective surface configuration matches <paramref name="configuration"/>,
    /// or <see langword="null"/> when the user has customized modes or disabled translation.
    /// </summary>
    public static ComponentPreset? DetectActivePreset(Configuration configuration)
    {
        if (!configuration.Enabled || configuration.PageAllSheets)
            return null;

        foreach (var preset in Enum.GetValues<ComponentPreset>())
        {
            if (MatchesPreset(configuration, preset))
                return preset;
        }

        return null;
    }

    private static bool MatchesPreset(Configuration configuration, ComponentPreset preset)
    {
        var requiresNativeUi = preset != ComponentPreset.OverlayOnly;
        if (configuration.NativeUiEnabled != requiresNativeUi)
            return false;

        foreach (var descriptor in SurfaceRegistry.All)
        {
            var expected = ExpectedModeFor(preset, descriptor);
            var actual = IsSupersededInUi(configuration, descriptor.Surface)
                ? DisplayMode.Off
                : EffectiveUiMode(configuration, descriptor.Surface);
            if (actual != expected)
                return false;
        }

        return true;
    }

    private static DisplayMode ExpectedModeFor(ComponentPreset preset, SurfaceDescriptor descriptor)
        => preset switch
        {
            ComponentPreset.FullChinese => descriptor.SupportsPage ? DisplayMode.NativePage : DisplayMode.Off,
            ComponentPreset.PluginSafe => descriptor.SupportsInGameText
                ? DisplayMode.InGameText
                : !descriptor.IsCompatibilitySensitive && descriptor.SupportsPage
                    ? DisplayMode.NativePage
                    : DisplayMode.Off,
            ComponentPreset.StoryOnly => StoryOnlyPageSurfaces.Contains(descriptor.Surface)
                ? DisplayMode.NativePage
                : StoryOnlyInGameTextSurfaces.Contains(descriptor.Surface)
                    ? DisplayMode.InGameText
                    : DisplayMode.Off,
            ComponentPreset.OverlayOnly => descriptor.SupportsOverlay ? DisplayMode.Overlay : DisplayMode.Off,
            _ => DisplayMode.Off,
        };
}
