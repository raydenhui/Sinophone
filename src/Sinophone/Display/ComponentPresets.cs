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
            or TranslationSurface.OtherItemNames
            or TranslationSurface.Actions
            or TranslationSurface.StatusNames
            or TranslationSurface.Map;

    private static readonly ComponentPreset[] AllPresets =
    [
        ComponentPreset.FullChinese,
        ComponentPreset.PluginSafe,
        ComponentPreset.StoryOnly,
        ComponentPreset.OverlayOnly,
    ];

    public static void Apply(Configuration configuration, ComponentPreset preset)
    {
        configuration.Enabled = true;
        configuration.PageAllSheets = false;
        configuration.PageSensitiveSheets = false;

        configuration.NativeUiEnabled = preset != ComponentPreset.OverlayOnly;
        configuration.StoryPages = preset is ComponentPreset.FullChinese or ComponentPreset.StoryOnly
            ? StoryPagePolicy.All
            : StoryPagePolicy.None;

        var disableShowEnglish = preset == ComponentPreset.FullChinese;
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var preference = configuration.SurfaceSettingsFor(descriptor.Surface);
            preference.Mode = ExpectedModeFor(preset, descriptor);
            if (descriptor.SupportsShowEnglish)
                preference.ShowEnglish = !disableShowEnglish && DefaultShowEnglishFor(descriptor.Surface);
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
        => SetModeFor(configuration, SurfaceRegistry.InCategory(category), mode);

    public static void SetGroupMode(Configuration configuration, SurfaceGroup group, DisplayMode mode)
        => SetModeFor(configuration, SurfaceRegistry.ChildrenOf(group), mode);

    public static void SetModeFor(
        Configuration configuration,
        IReadOnlyList<SurfaceDescriptor> descriptors,
        DisplayMode mode)
    {
        if (descriptors.Count == 0)
            return;

        if (mode == DisplayMode.NativePage && !configuration.NativeUiEnabled)
            configuration.NativeUiEnabled = true;

        foreach (var descriptor in descriptors)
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
        => GetSharedMode(configuration, SurfaceRegistry.InCategory(category), resolveMode);

    /// <summary>
    /// Returns the shared <see cref="DisplayMode"/> across all children of <paramref name="group"/>,
    /// or <see langword="null"/> when the children are in mixed modes (or the group has no children).
    /// </summary>
    public static DisplayMode? GetGroupMode(
        Configuration configuration,
        SurfaceGroup group,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
        => GetSharedMode(configuration, SurfaceRegistry.ChildrenOf(group), effectiveMode);

    public static DisplayMode? GetSharedMode(
        Configuration configuration,
        IReadOnlyList<SurfaceDescriptor> descriptors,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        DisplayMode? shared = null;
        foreach (var descriptor in descriptors)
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
        => AnyCanShowEnglish(configuration, SurfaceRegistry.ChildrenOf(group), effectiveMode);

    public static bool AnyCanShowEnglish(
        Configuration configuration,
        IReadOnlyList<SurfaceDescriptor> descriptors,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        foreach (var descriptor in descriptors)
        {
            if (CanShowEnglishCore(configuration, descriptor, effectiveMode))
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
        => GetShowEnglish(configuration, SurfaceRegistry.ChildrenOf(group), effectiveMode);

    public static bool GetShowEnglish(
        Configuration configuration,
        IReadOnlyList<SurfaceDescriptor> descriptors,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        var anyApplicable = false;
        foreach (var descriptor in descriptors)
        {
            if (!CanShowEnglishCore(configuration, descriptor, effectiveMode))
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
        => SetShowEnglish(configuration, SurfaceRegistry.ChildrenOf(group), showEnglish, effectiveMode);

    public static void SetShowEnglish(
        Configuration configuration,
        IReadOnlyList<SurfaceDescriptor> descriptors,
        bool showEnglish,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        foreach (var descriptor in descriptors)
        {
            if (CanShowEnglishCore(configuration, descriptor, effectiveMode))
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
        => CanShowEnglishCore(configuration, SurfaceRegistry.For(surface), effectiveMode: null);

    private static bool CanShowEnglishCore(
        Configuration configuration,
        SurfaceDescriptor descriptor,
        Func<TranslationSurface, DisplayMode>? effectiveMode)
    {
        if (!descriptor.SupportsShowEnglish || !configuration.Enabled || configuration.PageAllSheets)
            return false;

        if (IsSupersededInUi(configuration, descriptor.Surface, effectiveMode))
            return false;

        if (descriptor.Surface == TranslationSurface.Talk && !configuration.ShowSpeakerName)
            return false;

        var mode = effectiveMode is not null
            ? effectiveMode(descriptor.Surface)
            : configuration.SurfaceSettingsFor(descriptor.Surface).Mode;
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

    /// <summary>True when at least one child of <paramref name="group"/> supports the quick-toggle button.</summary>
    public static bool GroupSupportsQuickToggle(SurfaceGroup group)
    {
        foreach (var child in SurfaceRegistry.ChildrenOf(group))
        {
            if (QuickTogglePolicy.SupportsQuickToggle(child.Surface))
                return true;
        }

        return false;
    }

    /// <summary>True when at least one child of <paramref name="group"/> can currently edit quick-toggle.</summary>
    public static bool GroupCanShowQuickToggle(
        Configuration configuration,
        SurfaceGroup group,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
        => AnyCanShowQuickToggle(configuration, SurfaceRegistry.ChildrenOf(group), effectiveMode);

    public static bool AnyCanShowQuickToggle(
        Configuration configuration,
        IReadOnlyList<SurfaceDescriptor> descriptors,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        foreach (var descriptor in descriptors)
        {
            if (CanShowQuickToggleCore(configuration, descriptor, effectiveMode))
                return true;
        }

        return false;
    }

    public static bool GetGroupShowQuickToggle(
        Configuration configuration,
        SurfaceGroup group,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
        => GetShowQuickToggle(configuration, SurfaceRegistry.ChildrenOf(group), effectiveMode);

    public static bool GetShowQuickToggle(
        Configuration configuration,
        IReadOnlyList<SurfaceDescriptor> descriptors,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        var anyApplicable = false;
        foreach (var descriptor in descriptors)
        {
            if (!CanShowQuickToggleCore(configuration, descriptor, effectiveMode))
                continue;

            anyApplicable = true;
            if (!configuration.SurfaceSettingsFor(descriptor.Surface).ShowQuickToggle)
                return false;
        }

        return anyApplicable;
    }

    public static void SetGroupShowQuickToggle(
        Configuration configuration,
        SurfaceGroup group,
        bool showQuickToggle,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
        => SetShowQuickToggle(configuration, SurfaceRegistry.ChildrenOf(group), showQuickToggle, effectiveMode);

    public static void SetShowQuickToggle(
        Configuration configuration,
        IReadOnlyList<SurfaceDescriptor> descriptors,
        bool showQuickToggle,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        foreach (var descriptor in descriptors)
        {
            if (CanShowQuickToggleCore(configuration, descriptor, effectiveMode))
                configuration.SurfaceSettingsFor(descriptor.Surface).ShowQuickToggle = showQuickToggle;
        }
    }

    /// <summary>
    /// True when the per-component quick-toggle checkbox is editable for <paramref name="surface"/>.
    /// Enabled when the surface supports quick-toggle, the master switch is on, and the surface is
    /// configured or currently active in Compatible native (<see cref="DisplayMode.InGameText"/>) mode.
    /// </summary>
    public static bool CanShowQuickToggle(Configuration configuration, TranslationSurface surface)
        => CanShowQuickToggleCore(configuration, SurfaceRegistry.For(surface), effectiveMode: null);

    private static bool CanShowQuickToggleCore(
        Configuration configuration,
        SurfaceDescriptor descriptor,
        Func<TranslationSurface, DisplayMode>? effectiveMode)
    {
        if (!QuickTogglePolicy.SupportsQuickToggle(descriptor.Surface)
            || !configuration.Enabled
            || !configuration.ShowQuickToggleButton
            || configuration.PageAllSheets)
        {
            return false;
        }

        if (IsSupersededInUi(configuration, descriptor.Surface, effectiveMode))
            return false;

        var mode = effectiveMode is not null
            ? effectiveMode(descriptor.Surface)
            : EffectiveUiMode(configuration, descriptor.Surface);
        if (mode == DisplayMode.InGameText)
            return true;

        return NativeUi.NativeUiPolicy.ModeForIgnoringQuickToggle(configuration, descriptor.Surface) == DisplayMode.InGameText;
    }

    /// <summary>
    /// Returns the preset whose effective surface configuration matches <paramref name="configuration"/>,
    /// or <see langword="null"/> when the user has customized modes or disabled translation.
    /// </summary>
    public static ComponentPreset? DetectActivePreset(Configuration configuration)
    {
        if (!configuration.Enabled || configuration.PageAllSheets)
            return null;

        foreach (var preset in AllPresets)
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
