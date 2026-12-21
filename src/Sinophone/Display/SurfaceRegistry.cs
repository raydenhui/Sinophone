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
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: true,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true,
            Group: SurfaceGroup.Quests,
            SupportsBilingualPage: true),
        new(
            TranslationSurface.QuestDetails,
            SurfaceCategory.StoryDialogue,
            NativeComponent.QuestDetails,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: true,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Quests),
        new(
            TranslationSurface.CodexAndNotes,
            SurfaceCategory.StoryDialogue,
            NativeComponent.CodexAndNotes,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: true,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Quests),
        new(
            TranslationSurface.OverworldActivities,
            SurfaceCategory.StoryDialogue,
            NativeComponent.OverworldActivities,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: true,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Quests),
        new(
            TranslationSurface.Nameplates,
            SurfaceCategory.NamesWorld,
            NativeComponent.Names,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true,
            Group: SurfaceGroup.Names,
            SupportsBilingualPage: true),
        new(
            TranslationSurface.Interactables,
            SurfaceCategory.NamesWorld,
            NativeComponent.Interactables,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true,
            Group: SurfaceGroup.Names,
            SupportsBilingualPage: true),
        new(
            TranslationSurface.MinionsAndPets,
            SurfaceCategory.NamesWorld,
            NativeComponent.MinionsAndPets,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Names),
        new(
            TranslationSurface.CollectibleNames,
            SurfaceCategory.NamesWorld,
            NativeComponent.CollectibleNames,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Names),
        new(
            TranslationSurface.Items,
            SurfaceCategory.NamesWorld,
            PageComponent: null,
            SupportsPage: false,
            SupportsInGameText: true,
            SupportsOverlay: true,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true,
            Group: SurfaceGroup.Items,
            SupportsBilingualPage: false,
            SupersededByPageSurface: TranslationSurface.OtherItemNames),
        new(
            TranslationSurface.OtherItemNames,
            SurfaceCategory.NamesWorld,
            NativeComponent.OtherItemNames,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true,
            Group: SurfaceGroup.Items,
            SupportsBilingualPage: true),
        new(
            TranslationSurface.ItemDescriptions,
            SurfaceCategory.NamesWorld,
            NativeComponent.ItemDescriptions,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Items),
        new(
            TranslationSurface.ItemCategories,
            SurfaceCategory.NamesWorld,
            NativeComponent.ItemCategories,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Items),
        new(
            TranslationSurface.Shops,
            SurfaceCategory.NamesWorld,
            NativeComponent.Shops,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Items),
        new(
            TranslationSurface.CraftingLogs,
            SurfaceCategory.NamesWorld,
            NativeComponent.CraftingLogs,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Items),
        new(
            TranslationSurface.Actions,
            SurfaceCategory.NamesWorld,
            NativeComponent.Actions,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true,
            Group: SurfaceGroup.Actions,
            SupportsBilingualPage: true),
        new(
            TranslationSurface.ActionDescriptions,
            SurfaceCategory.NamesWorld,
            NativeComponent.ActionDescriptions,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Actions),
        new(
            TranslationSurface.ActionExtraSystems,
            SurfaceCategory.NamesWorld,
            NativeComponent.ActionExtraSystems,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Actions),
        new(
            TranslationSurface.StatusNames,
            SurfaceCategory.NamesWorld,
            NativeComponent.StatusNames,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true,
            Group: SurfaceGroup.Statuses,
            SupportsBilingualPage: true),
        new(
            TranslationSurface.StatusDescriptions,
            SurfaceCategory.NamesWorld,
            NativeComponent.StatusDescriptions,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Statuses),
        new(
            TranslationSurface.Map,
            SurfaceCategory.NamesWorld,
            NativeComponent.Map,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true,
            Group: SurfaceGroup.Map,
            SupportsBilingualPage: true),
        new(
            TranslationSurface.MapExtras,
            SurfaceCategory.NamesWorld,
            NativeComponent.MapExtras,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Map),
        new(
            TranslationSurface.Voyages,
            SurfaceCategory.NamesWorld,
            NativeComponent.Voyages,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Map),
        new(
            TranslationSurface.Menus,
            SurfaceCategory.UiSystems,
            PageComponent: null,
            SupportsPage: false,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Menus,
            SupersededByPageSurface: TranslationSurface.OtherMenus),
        new(
            TranslationSurface.OtherMenus,
            SurfaceCategory.UiSystems,
            NativeComponent.OtherMenus,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Menus),
        new(
            TranslationSurface.Guides,
            SurfaceCategory.UiSystems,
            NativeComponent.Guides,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Menus),
        new(
            TranslationSurface.Duties,
            SurfaceCategory.UiSystems,
            NativeComponent.Duties,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: true,
            Group: SurfaceGroup.Duties,
            SupportsBilingualPage: true),
        new(
            TranslationSurface.DutyDescriptions,
            SurfaceCategory.UiSystems,
            NativeComponent.DutyDescriptions,
            SupportsPage: true,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Duties),
        new(
            TranslationSurface.DutyExtraDetails,
            SurfaceCategory.UiSystems,
            NativeComponent.DutyExtraDetails,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Duties),
        new(
            TranslationSurface.Achievements,
            SurfaceCategory.UiSystems,
            NativeComponent.Achievements,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Duties),
        new(
            TranslationSurface.ChatLog,
            SurfaceCategory.UiSystems,
            PageComponent: null,
            SupportsPage: false,
            SupportsInGameText: true,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.ChatLog,
            SupersededByPageSurface: TranslationSurface.CombatAndLinkedChatLog),
        new(
            TranslationSurface.CombatAndLinkedChatLog,
            SurfaceCategory.UiSystems,
            NativeComponent.CombatAndLinkedChatLog,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: true,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.ChatLog),
        new(
            TranslationSurface.Social,
            SurfaceCategory.UiSystems,
            NativeComponent.Social,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Social),
        new(
            TranslationSurface.Housing,
            SurfaceCategory.UiSystems,
            NativeComponent.Housing,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Social),
        new(
            TranslationSurface.Portraits,
            SurfaceCategory.UiSystems,
            NativeComponent.Portraits,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Social),
        new(
            TranslationSurface.GoldSaucer,
            SurfaceCategory.UiSystems,
            NativeComponent.GoldSaucer,
            SupportsPage: true,
            SupportsInGameText: false,
            SupportsOverlay: false,
            IsStoryPage: false,
            IsCompatibilitySensitive: false,
            SupportsShowEnglish: false,
            Group: SurfaceGroup.Social),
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

    private static readonly Dictionary<SurfaceCategory, SurfaceDescriptor[]> ByCategory =
        Enum.GetValues<SurfaceCategory>()
            .ToDictionary(
                category => category,
                category => Descriptors.Where(descriptor => descriptor.Category == category).ToArray());

    private static readonly SurfaceGroupDescriptor[] GroupDescriptors = BuildGroups();

    private static readonly Dictionary<SurfaceGroup, SurfaceGroupDescriptor> ByGroup =
        GroupDescriptors.ToDictionary(group => group.Group);

    private static readonly Dictionary<SurfaceGroup, SurfaceDescriptor[]> ChildrenByGroup =
        GroupDescriptors.ToDictionary(
            group => group.Group,
            group => Descriptors.Where(descriptor => descriptor.Group == group.Group).ToArray());

    private static readonly Dictionary<SurfaceCategory, SurfaceGroupDescriptor[]> GroupsByCategory =
        Enum.GetValues<SurfaceCategory>()
            .ToDictionary(
                category => category,
                category => GroupDescriptors.Where(group => group.Category == category).ToArray());

    private static readonly Dictionary<SurfaceCategory, CategoryDisplayItem[]> DisplayItemsByCategory =
        Enum.GetValues<SurfaceCategory>()
            .ToDictionary(category => category, BuildDisplayItems);

    public static IReadOnlyList<SurfaceDescriptor> All => Descriptors;

    /// <summary>All expandable component groups in display order.</summary>
    public static IReadOnlyList<SurfaceGroupDescriptor> Groups => GroupDescriptors;

    /// <summary>Returns all surfaces belonging to a given category in display order.</summary>
    public static IReadOnlyList<SurfaceDescriptor> InCategory(SurfaceCategory category)
        => ByCategory.TryGetValue(category, out var surfaces) ? surfaces : [];

    /// <summary>Returns all expandable component groups belonging to a category in display order.</summary>
    public static IReadOnlyList<SurfaceGroupDescriptor> GroupsInCategory(SurfaceCategory category)
        => GroupsByCategory.TryGetValue(category, out var groups) ? groups : [];

    /// <summary>Returns the descriptor for one component group.</summary>
    public static SurfaceGroupDescriptor GroupFor(SurfaceGroup group)
        => ByGroup[group];

    /// <summary>Returns the ordered leaf surface descriptors belonging to <paramref name="group"/>.</summary>
    public static IReadOnlyList<SurfaceDescriptor> ChildrenOf(SurfaceGroup group)
        => ChildrenByGroup.TryGetValue(group, out var children) ? children : [];

    /// <summary>
    /// Returns the top-level items to render in <paramref name="category"/>, preserving display
    /// order across standalone leaves and first-occurrence group headers.
    /// </summary>
    public static IReadOnlyList<CategoryDisplayItem> DisplayItemsInCategory(SurfaceCategory category)
        => DisplayItemsByCategory.TryGetValue(category, out var items) ? items : [];

    /// <summary>
    /// The surfaces whose native EXD pages support bilingual (<c>中文 (English)</c>) formatting.
    /// </summary>
    public static IReadOnlyList<SurfaceDescriptor> NameSurfaces { get; } =
        Descriptors.Where(descriptor => descriptor.SupportsBilingualPage).ToArray();

    public static SurfaceDescriptor For(TranslationSurface surface)
        => BySurface[surface];

    private static SurfaceGroupDescriptor[] BuildGroups()
    {
        var groups = new List<SurfaceGroupDescriptor>();
        var seen = new HashSet<SurfaceGroup>();

        foreach (var descriptor in Descriptors)
        {
            if (descriptor.Group == SurfaceGroup.None || !seen.Add(descriptor.Group))
                continue;

            var children = Descriptors
                .Where(candidate => candidate.Group == descriptor.Group)
                .Select(candidate => candidate.Surface)
                .ToArray();
            groups.Add(new SurfaceGroupDescriptor(descriptor.Group, descriptor.Category, children));
        }

        return groups.ToArray();
    }

    private static CategoryDisplayItem[] BuildDisplayItems(SurfaceCategory category)
    {
        var items = new List<CategoryDisplayItem>();
        var seenGroups = new HashSet<SurfaceGroup>();

        foreach (var descriptor in Descriptors)
        {
            if (descriptor.Category != category)
                continue;

            if (descriptor.Group == SurfaceGroup.None)
            {
                items.Add(new CategoryDisplayItem(SurfaceGroup.None, descriptor.Surface));
            }
            else if (seenGroups.Add(descriptor.Group))
            {
                items.Add(new CategoryDisplayItem(descriptor.Group, null));
            }
        }

        return items.ToArray();
    }
}
