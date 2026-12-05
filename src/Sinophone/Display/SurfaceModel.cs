using Sinophone.NativeUi;

namespace Sinophone.Display;

/// <summary>Top-level component groups in the Components tab.</summary>
public enum SurfaceCategory
{
    StoryDialogue,
    NamesWorld,
    UiSystems,
}

/// <summary>One user-visible place where translated text can appear.</summary>
public enum TranslationSurface
{
    Talk,
    Subtitle,
    Selection,
    BattleTalk,
    ChatBubbles,
    Quests,
    Nameplates,
    Items,
    Actions,
    ActionDescriptions,
    Map,
    Menus,
    Duties,
    ChatLog,
    Social,
    Others,
}

/// <summary>How one surface gets its text.</summary>
public enum DisplayMode
{
    Off,
    Auto,
    NativePage,
    InGameText,
    Overlay,
}

/// <summary>Whether story pages are replaced globally.</summary>
public enum StoryPagePolicy
{
    Auto,
    All,
    None,
}

/// <summary>The saved preference for one surface.</summary>
public sealed class SurfacePreference
{
    public DisplayMode Mode { get; set; } = DisplayMode.Auto;

    /// <summary>Short names only: show the English name next to the Chinese name.</summary>
    public bool ShowEnglish { get; set; }
}

/// <summary>What one surface can do and how much page replacement affects other plugins.</summary>
public sealed record SurfaceDescriptor(
    TranslationSurface Surface,
    SurfaceCategory Category,
    NativeComponent? PageComponent,
    bool SupportsPage,
    bool SupportsInGameText,
    bool SupportsOverlay,
    bool IsStoryPage,
    bool IsCompatibilitySensitive,
    bool SupportsShowEnglish);

/// <summary>The resolved mode and the reason it was chosen. The reason is for logs and tests.</summary>
public sealed record DisplayDecision(DisplayMode Mode, string Reason);
