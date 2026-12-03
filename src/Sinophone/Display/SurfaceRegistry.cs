using Sinophone.NativeUi;

namespace Sinophone.Display;

/// <summary>The capability table for every surface. Adding a surface starts here.</summary>
public static class SurfaceRegistry
{
    private static readonly SurfaceDescriptor[] Descriptors =
    [
        new(
            TranslationSurface.Talk,
            NativeComponent.Talk,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: true,
            IsStoryPage: true,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.Subtitle,
            PageComponent: null,
            SupportsPage: false,
            SupportsInGameText: true,
            SupportsOverlay: true,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.Selection,
            NativeComponent.Selection,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.BattleTalk,
            NativeComponent.BattleTalk,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: true,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.ChatBubbles,
            NativeComponent.ChatBubbles,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: true,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.Nameplates,
            NativeComponent.Names,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true),
        new(
            TranslationSurface.Items,
            NativeComponent.Items,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: true,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true),
        new(
            TranslationSurface.Actions,
            NativeComponent.Actions,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true),
        new(
            TranslationSurface.Map,
            NativeComponent.Map,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true),
        new(
            TranslationSurface.Menus,
            NativeComponent.Menus,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false),
    ];

    private static readonly Dictionary<TranslationSurface, SurfaceDescriptor> BySurface =
        Descriptors.ToDictionary(descriptor => descriptor.Surface);

    public static IReadOnlyList<SurfaceDescriptor> All => Descriptors;

    /// <summary>
    /// The surfaces that show a short name. The settings window lists them in one Names tab,
    /// and each one keeps its own mode and Show English switch.
    /// </summary>
    public static IReadOnlyList<SurfaceDescriptor> NameSurfaces { get; } =
        Descriptors.Where(descriptor => descriptor.SupportsShowEnglish).ToArray();

    public static SurfaceDescriptor For(TranslationSurface surface)
        => BySurface[surface];
}
