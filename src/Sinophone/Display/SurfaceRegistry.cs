using Sinophone.NativeUi;

namespace Sinophone.Display;

/// <summary>The capability table for every surface. Adding a surface starts here.</summary>
public static class SurfaceRegistry
{
    private static readonly SurfaceDescriptor[] Descriptors =
    [
        new(
            TranslationSurface.Talk,
            SurfaceCategory.StoryDialogue,
            NativeComponent.Talk,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: true,
            IsStoryPage: true,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: true),
        new(
            TranslationSurface.Subtitle,
            SurfaceCategory.StoryDialogue,
            NativeComponent.Subtitles,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: true,
            IsStoryPage: true,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.ChatBubbles,
            SurfaceCategory.StoryDialogue,
            NativeComponent.ChatBubbles,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: true,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.BattleTalk,
            SurfaceCategory.StoryDialogue,
            NativeComponent.BattleTalk,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: true,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.Selection,
            SurfaceCategory.StoryDialogue,
            NativeComponent.Selection,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.Quests,
            SurfaceCategory.StoryDialogue,
            NativeComponent.Quests,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: true,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.Nameplates,
            SurfaceCategory.NamesWorld,
            NativeComponent.Names,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true),
        new(
            TranslationSurface.Items,
            SurfaceCategory.NamesWorld,
            NativeComponent.Items,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: true,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true),
        new(
            TranslationSurface.Actions,
            SurfaceCategory.NamesWorld,
            NativeComponent.Actions,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true),
        new(
            TranslationSurface.ActionDescriptions,
            SurfaceCategory.NamesWorld,
            NativeComponent.ActionDescriptions,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.Map,
            SurfaceCategory.NamesWorld,
            NativeComponent.Map,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true),
        new(
            TranslationSurface.Menus,
            SurfaceCategory.UiSystems,
            NativeComponent.Menus,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.Duties,
            SurfaceCategory.UiSystems,
            NativeComponent.Duties,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.ChatLog,
            SurfaceCategory.UiSystems,
            NativeComponent.ChatLog,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.Social,
            SurfaceCategory.UiSystems,
            NativeComponent.Social,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false),
        new(
            TranslationSurface.Others,
            SurfaceCategory.UiSystems,
            NativeComponent.Others,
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

    /// <summary>Returns all surfaces belonging to a given category in display order.</summary>
    public static IReadOnlyList<SurfaceDescriptor> InCategory(SurfaceCategory category)
        => Descriptors.Where(descriptor => descriptor.Category == category).ToArray();

    /// <summary>
    /// The surfaces that show a short name. The settings window lists them in one Names tab,
    /// and each one keeps its own mode and Show English switch.
    /// </summary>
    public static IReadOnlyList<SurfaceDescriptor> NameSurfaces { get; } =
        Descriptors.Where(descriptor => descriptor.Category == SurfaceCategory.NamesWorld && descriptor.SupportsShowEnglish).ToArray();

    public static SurfaceDescriptor For(TranslationSurface surface)
        => BySurface[surface];
}
