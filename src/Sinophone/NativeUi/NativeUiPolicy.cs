using Sinophone.Display;

namespace Sinophone.NativeUi;

/// <summary>What the native page service owns, and how a component maps to settings.</summary>
public static partial class NativeUiPolicy
{
    /// <summary>
    /// Bump when script-root ownership or row-level filtering changes so cached route manifests
    /// regenerate cleanly.
    /// </summary>
    public const int ScriptPolicyVersion = 9;

    private static readonly Dictionary<NativeComponent, TranslationSurface> SurfaceByComponent =
        BuildSurfaceByComponent();

    /// <summary>
    /// The components whose sheets show a short name. They share one bilingual rule: a name
    /// sheet gets the English text only when its own surface has Show English on.
    /// </summary>
    public static IReadOnlyList<NativeComponent> NameComponents { get; } =
        SurfaceRegistry.NameSurfaces
            .Select(descriptor => descriptor.PageComponent!.Value)
            .ToArray();

    private static readonly HashSet<NativeComponent> NameComponentSet = new(NameComponents);

    private static Dictionary<NativeComponent, TranslationSurface> BuildSurfaceByComponent()
    {
        var map = new Dictionary<NativeComponent, TranslationSurface>(SurfaceRegistry.All.Count);
        foreach (var descriptor in SurfaceRegistry.All)
        {
            if (descriptor.PageComponent is { } component)
                map[component] = descriptor.Surface;
        }

        return map;
    }

    /// <summary>True when the configuration asks the page service to prepare this component.</summary>
    public static bool IsComponentEnabled(Configuration configuration, NativeComponent component)
        => PageRequested(configuration, component);

    /// <summary>The surface that owns a page component.</summary>
    public static TranslationSurface? SurfaceFor(NativeComponent component)
        => SurfaceByComponent.TryGetValue(component, out var surface) ? surface : null;

    /// <summary>Snapshot of a surface's active runtime mode versus its saved configuration.</summary>
    public readonly record struct SurfaceRuntimeStatus(
        DisplayMode ActiveMode,
        DisplayMode ConfiguredMode,
        bool PendingRestart,
        bool IsSupersededActive,
        bool IsSupersededConfigured,
        bool IsQuickTogglePaused);

    /// <summary>
    /// The target mode saved in <paramref name="configuration"/> for <paramref name="surface"/>
    /// (what will take effect after restart for <see cref="DisplayMode.NativePage"/> changes).
    /// </summary>
    public static DisplayMode ConfiguredModeFor(Configuration configuration, TranslationSurface surface)
    {
        if (!configuration.Enabled)
            return DisplayMode.Off;

        var descriptor = SurfaceRegistry.For(surface);
        var pagesAllowed = configuration.NativeUiEnabled || configuration.PageAllSheets;
        var supersededConfigured = descriptor.SupersededByPageSurface is { } pageSurface
                                   && ConfiguredModeFor(configuration, pageSurface) == DisplayMode.NativePage;

        return DisplayModeResolver.Resolve(
            configuration,
            surface,
            pageServed: descriptor.SupportsPage && pagesAllowed,
            fontAvailable: true,
            automationPluginInstalled: false,
            supersededByPage: supersededConfigured).Mode;
    }

    /// <summary>
    /// Resolve the active mode for a surface, ignoring any temporary quick-toggle pause.
    /// When <see cref="NativeUiRuntime.SessionLocked"/> is true, transitions between
    /// <see cref="DisplayMode.NativePage"/> and non-page modes stay locked to the running game
    /// session until restart.
    /// </summary>
    public static DisplayMode ModeForIgnoringQuickToggle(Configuration configuration, TranslationSurface surface)
    {
        var descriptor = SurfaceRegistry.For(surface);
        var pageServed = descriptor.PageComponent is { } component
                         && NativeUiRuntime.Serving
                         && NativeUiRuntime.IsServed(component);

        if (NativeUiRuntime.SessionLocked)
        {
            // Startup NativePage sheets remain in FFXIV memory until restart, so keep the surface
            // locked to NativePage for the rest of this session.
            if (pageServed)
                return DisplayMode.NativePage;

            if (descriptor.SupersededByPageSurface is { } lockedPageSurface
                && ModeForIgnoringQuickToggle(configuration, lockedPageSurface) == DisplayMode.NativePage)
            {
                return DisplayMode.Off;
            }

            var configured = ConfiguredModeFor(configuration, surface);
            if (configured == DisplayMode.NativePage)
                return NativeUiRuntime.GetLastNonPageMode(surface);

            return configured;
        }

        if (!configuration.Enabled)
            return DisplayMode.Off;

        var supersededByPage = descriptor.SupersededByPageSurface is { } pageSurface
                               && ModeForIgnoringQuickToggle(configuration, pageSurface) == DisplayMode.NativePage;

        // Font availability is gated by the first-run check and the native-mode warning in
        // settings. The resolver keeps the parameter so a future live probe can use it.
        return DisplayModeResolver.Resolve(
            configuration,
            surface,
            pageServed,
            fontAvailable: true,
            automationPluginInstalled: false,
            supersededByPage: supersededByPage).Mode;
    }

    /// <summary>
    /// Returns the currently applied runtime mode, the configured/next-restart mode, and whether
    /// a game restart is needed for <paramref name="surface"/>.
    /// </summary>
    public static SurfaceRuntimeStatus GetSurfaceStatus(Configuration configuration, TranslationSurface surface)
    {
        var descriptor = SurfaceRegistry.For(surface);
        var active = ModeForIgnoringQuickToggle(configuration, surface);
        var configured = ConfiguredModeFor(configuration, surface);

        var supersededActive = descriptor.SupersededByPageSurface is { } pageSurface
                               && ModeForIgnoringQuickToggle(configuration, pageSurface) == DisplayMode.NativePage;
        var supersededConfigured = descriptor.SupersededByPageSurface is { } cfgPageSurface
                                   && ConfiguredModeFor(configuration, cfgPageSurface) == DisplayMode.NativePage;

        var pendingRestart = active != configured || supersededActive != supersededConfigured;
        var isQuickTogglePaused = configuration.Enabled
                                  && active == DisplayMode.InGameText
                                  && configuration.ShowQuickToggleButton
                                  && QuickToggleRuntime.IsPaused(surface);

        return new SurfaceRuntimeStatus(
            ActiveMode: active,
            ConfiguredMode: configured,
            PendingRestart: pendingRestart,
            IsSupersededActive: supersededActive,
            IsSupersededConfigured: supersededConfigured,
            IsQuickTogglePaused: isQuickTogglePaused);
    }

    /// <summary>True when at least one surface has a pending restart transition.</summary>
    public static bool AnySurfacePendingRestart(Configuration configuration)
    {
        foreach (var descriptor in SurfaceRegistry.All)
        {
            if (GetSurfaceStatus(configuration, descriptor.Surface).PendingRestart)
                return true;
        }

        return false;
    }

    /// <summary>Resolve the active mode for a surface. Page availability comes from the hook.</summary>
    public static DisplayMode ModeFor(Configuration configuration, TranslationSurface surface)
    {
        var mode = ModeForIgnoringQuickToggle(configuration, surface);
        if (mode == DisplayMode.InGameText
            && configuration.ShowQuickToggleButton
            && QuickToggleRuntime.IsPaused(surface))
        {
            return DisplayMode.Off;
        }

        return mode;
    }

    public static bool IsSurfaceEnabled(Configuration configuration, TranslationSurface surface)
        => ModeFor(configuration, surface) != DisplayMode.Off;

    public static bool IsInGameText(Configuration configuration, TranslationSurface surface)
        => ModeFor(configuration, surface) == DisplayMode.InGameText;

    public static bool IsOverlay(Configuration configuration, TranslationSurface surface)
        => ModeFor(configuration, surface) == DisplayMode.Overlay;

    /// <summary>True when the configuration asks for a page for this component.</summary>
    public static bool PageRequested(Configuration configuration, NativeComponent component)
    {
        if (!configuration.Enabled || (!configuration.NativeUiEnabled && !configuration.PageAllSheets))
            return false;

        if (configuration.PageAllSheets)
            return true;

        var surface = SurfaceFor(component);
        if (surface is null)
            return false;

        return DisplayModeResolver.Resolve(
            configuration,
            surface.Value,
            pageServed: true,
            fontAvailable: true,
            automationPluginInstalled: false).Mode == DisplayMode.NativePage;
    }

    /// <summary>
    /// True when the page hook owns this component right now. Handlers check this so a pack
    /// that is missing or still preparing leaves the existing path working.
    /// </summary>
    public static bool Claims(Configuration configuration, NativeComponent component)
    {
        var surface = SurfaceFor(component);
        return surface is not null && ModeFor(configuration, surface.Value) == DisplayMode.NativePage;
    }

    /// <summary>True when any enabled component needs the raw EXD source.</summary>
    public static bool UsesRawComponents(Configuration configuration)
        => configuration.Enabled && EnabledRules(configuration).Count > 0;

    public static bool IsBilingual(Configuration configuration, NativeComponent component)
    {
        if (!NameComponentSet.Contains(component) || !IsComponentEnabled(configuration, component))
            return false;

        var surface = SurfaceFor(component);
        return surface is not null && configuration.SurfaceSettingsFor(surface.Value).ShowEnglish;
    }
}
