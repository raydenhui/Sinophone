using Sinophone.Display;

namespace Sinophone.UI;

/// <summary>
/// Canonical localized label mappings for component categories, groups, surfaces, and display modes.
/// Shared across the settings window, quick-toggle tooltips, and test suites.
/// </summary>
internal static class SurfaceLabels
{
    public static string CategoryLabel(InterfaceStrings text, SurfaceCategory category)
        => category switch
        {
            SurfaceCategory.StoryDialogue => text.CategoryStoryDialogue,
            SurfaceCategory.NamesWorld => text.CategoryNamesWorld,
            SurfaceCategory.UiSystems => text.CategoryUiSystems,
            _ => category.ToString(),
        };

    public static string GroupLabel(InterfaceStrings text, SurfaceGroup group)
        => group switch
        {
            SurfaceGroup.Quests => text.GroupQuests,
            SurfaceGroup.Names => text.GroupNames,
            SurfaceGroup.Items => text.GroupItems,
            SurfaceGroup.Actions => text.GroupActions,
            SurfaceGroup.Statuses => text.GroupStatuses,
            SurfaceGroup.Map => text.GroupMap,
            SurfaceGroup.Menus => text.GroupMenus,
            SurfaceGroup.Duties => text.GroupDuties,
            SurfaceGroup.ChatLog => text.GroupChatLog,
            SurfaceGroup.Social => text.GroupSocial,
            _ => group.ToString(),
        };

    public static string SurfaceLabel(InterfaceStrings text, TranslationSurface surface)
        => surface switch
        {
            TranslationSurface.Talk => text.TabTalk,
            TranslationSurface.Subtitle => text.TabSubtitles,
            TranslationSurface.ChatBubbles => text.TabChatBubbles,
            TranslationSurface.BattleTalk => text.TabBattleTalk,
            TranslationSurface.Selection => text.TabSelection,
            TranslationSurface.Quests => text.SurfaceQuestNames,
            TranslationSurface.QuestDetails => text.SurfaceQuestDetails,
            TranslationSurface.CodexAndNotes => text.SurfaceCodexAndNotes,
            TranslationSurface.OverworldActivities => text.SurfaceOverworldActivities,
            TranslationSurface.Nameplates => text.SurfaceNameplates,
            TranslationSurface.Interactables => text.SurfaceInteractables,
            TranslationSurface.MinionsAndPets => text.SurfaceMinionsAndPets,
            TranslationSurface.CollectibleNames => text.SurfaceCollectibleNames,
            TranslationSurface.Items => text.SurfaceItemNames,
            TranslationSurface.OtherItemNames => text.SurfaceOtherItemNames,
            TranslationSurface.ItemDescriptions => text.SurfaceItemDescriptions,
            TranslationSurface.ItemCategories => text.SurfaceItemCategories,
            TranslationSurface.Shops => text.SurfaceShops,
            TranslationSurface.CraftingLogs => text.SurfaceCraftingLogs,
            TranslationSurface.Actions => text.SurfaceActionNames,
            TranslationSurface.ActionDescriptions => text.SurfaceActionDescriptions,
            TranslationSurface.ActionExtraSystems => text.SurfaceActionExtraSystems,
            TranslationSurface.StatusNames => text.SurfaceStatusNames,
            TranslationSurface.StatusDescriptions => text.SurfaceStatusDescriptions,
            TranslationSurface.Map => text.NativeMap,
            TranslationSurface.MapExtras => text.SurfaceMapExtras,
            TranslationSurface.Voyages => text.SurfaceVoyages,
            TranslationSurface.Menus => text.NativeMenus,
            TranslationSurface.OtherMenus => text.SurfaceOtherMenus,
            TranslationSurface.Guides => text.SurfaceGuides,
            TranslationSurface.Duties => text.SurfaceDutyNames,
            TranslationSurface.DutyDescriptions => text.SurfaceDutyDescriptions,
            TranslationSurface.DutyExtraDetails => text.SurfaceDutyExtraDetails,
            TranslationSurface.Achievements => text.SurfaceAchievements,
            TranslationSurface.ChatLog => text.SurfaceChatLog,
            TranslationSurface.CombatAndLinkedChatLog => text.SurfaceCombatAndLinkedChatLog,
            TranslationSurface.Social => text.SurfaceSocial,
            TranslationSurface.Housing => text.SurfaceHousing,
            TranslationSurface.Portraits => text.SurfacePortraits,
            TranslationSurface.GoldSaucer => text.SurfaceGoldSaucer,
            TranslationSurface.Others => text.SurfaceOthers,
            _ => surface.ToString(),
        };

    public static string ModeLabel(InterfaceStrings text, DisplayMode mode)
        => mode switch
        {
            DisplayMode.Off => text.ModeOff,
            DisplayMode.NativePage => text.ModeNativePage,
            DisplayMode.InGameText => text.ModeNative,
            _ => text.ModeOverlay,
        };
}
