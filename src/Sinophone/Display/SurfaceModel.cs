using Sinophone.NativeUi;

namespace Sinophone.Display;

/// <summary>Top-level component groups in the Components tab.</summary>
public enum SurfaceCategory
{
    StoryDialogue,
    NamesWorld,
    UiSystems,
}

/// <summary>An expandable component group inside a <see cref="SurfaceCategory"/>.</summary>
public enum SurfaceGroup
{
    None,
    Quests,
    Names,
    Items,
    Actions,
    Statuses,
    Map,
    Menus,
    Duties,
    ChatLog,
    Social,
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
    QuestDetails,
    CollectibleNames,
    ItemDescriptions,
    StatusNames,
    StatusDescriptions,
    DutyDescriptions,
    OverworldActivities,
    Interactables,
    MinionsAndPets,
    Shops,
    CraftingLogs,
    Voyages,
    Guides,
    Achievements,
    Housing,
    Portraits,
    GoldSaucer,
    CodexAndNotes,
    OtherItemNames,
    ItemCategories,
    ActionExtraSystems,
    MapExtras,
    OtherMenus,
    DutyExtraDetails,
    CombatAndLinkedChatLog,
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

    /// <summary>
    /// Compatible native windows only: show the quick-toggle button on this surface's supported
    /// game windows when the master quick-toggle switch is on.
    /// </summary>
    public bool ShowQuickToggle { get; set; } = true;
}

/// <summary>Describes one expandable component group and its ordered leaf surfaces.</summary>
public sealed record SurfaceGroupDescriptor(
    SurfaceGroup Group,
    SurfaceCategory Category,
    TranslationSurface[] Children);

/// <summary>One top-level entry in a category: either a group header or a standalone leaf surface.</summary>
public readonly record struct CategoryDisplayItem(SurfaceGroup Group, TranslationSurface? Leaf)
{
    public bool IsGroup => Group != SurfaceGroup.None;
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
    bool SupportsShowEnglish,
    SurfaceGroup Group = SurfaceGroup.None,
    bool SupportsBilingualPage = false,
    TranslationSurface? SupersededByPageSurface = null)
{
    /// <summary>The display modes the settings window offers for this surface, in canonical order.</summary>
    public IReadOnlyList<DisplayMode> AvailableModes()
        => DisplayModeOptions.Canonical(SupportsPage, SupportsInGameText, SupportsOverlay);
}

internal static class DisplayModeOptions
{
    private static readonly DisplayMode[] ModesOff = [DisplayMode.Off];
    private static readonly DisplayMode[] ModesP = [DisplayMode.Off, DisplayMode.NativePage];
    private static readonly DisplayMode[] ModesT = [DisplayMode.Off, DisplayMode.InGameText];
    private static readonly DisplayMode[] ModesO = [DisplayMode.Off, DisplayMode.Overlay];
    private static readonly DisplayMode[] ModesPT = [DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText];
    private static readonly DisplayMode[] ModesPO = [DisplayMode.Off, DisplayMode.NativePage, DisplayMode.Overlay];
    private static readonly DisplayMode[] ModesTO = [DisplayMode.Off, DisplayMode.InGameText, DisplayMode.Overlay];
    private static readonly DisplayMode[] ModesPTO = [DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay];

    public static IReadOnlyList<DisplayMode> Canonical(bool supportsPage, bool supportsInGameText, bool supportsOverlay)
        => (supportsPage, supportsInGameText, supportsOverlay) switch
        {
            (true, true, true) => ModesPTO,
            (true, true, false) => ModesPT,
            (true, false, true) => ModesPO,
            (true, false, false) => ModesP,
            (false, true, true) => ModesTO,
            (false, true, false) => ModesT,
            (false, false, true) => ModesO,
            (false, false, false) => ModesOff,
        };
}

/// <summary>The resolved mode and the reason it was chosen. The reason is for logs and tests.</summary>
public sealed record DisplayDecision(DisplayMode Mode, string Reason);
