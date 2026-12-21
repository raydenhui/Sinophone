using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class SurfaceRegistryTests
{
    [Fact]
    public void All_ContainsEvery41TranslationSurfacesOnce()
    {
        var allEnumValues = Enum.GetValues<TranslationSurface>();

        Assert.Equal(41, allEnumValues.Length);
        Assert.Equal(41, SurfaceRegistry.All.Count);
        Assert.Equal(41, SurfaceRegistry.All.Select(d => d.Surface).Distinct().Count());

        foreach (var surface in allEnumValues)
        {
            var descriptor = SurfaceRegistry.For(surface);
            Assert.Equal(surface, descriptor.Surface);
            if (descriptor.SupportsPage)
            {
                Assert.NotNull(descriptor.PageComponent);
                Assert.Null(descriptor.SupersededByPageSurface);
            }
            else
            {
                Assert.Null(descriptor.PageComponent);
                Assert.NotNull(descriptor.SupersededByPageSurface);
                var sibling = SurfaceRegistry.For(descriptor.SupersededByPageSurface.Value);
                Assert.True(sibling.SupportsPage);
                Assert.Equal(descriptor.Group, sibling.Group);
            }
        }
    }

    [Fact]
    public void SurfaceCoverageCatalog_CoversEverySurfaceInExactDisplayOrder()
    {
        Assert.Equal(
            SurfaceRegistry.All.Select(static d => d.Surface),
            SurfaceCoverageCatalog.All.Select(static e => e.Surface));

        foreach (var descriptor in SurfaceRegistry.All)
        {
            Assert.True(SurfaceCoverageCatalog.TryGet(descriptor.Surface, out var entry));
            Assert.NotNull(entry);
            Assert.Equal(entry, SurfaceCoverageCatalog.For(descriptor.Surface));
            Assert.False(string.IsNullOrWhiteSpace(entry!.BriefDescription));
            Assert.False(string.IsNullOrWhiteSpace(entry.InGameTextSummary));
            Assert.False(string.IsNullOrWhiteSpace(entry.NativePageSummary));
            Assert.False(string.IsNullOrWhiteSpace(entry.OverlaySummary));
            Assert.False(string.IsNullOrWhiteSpace(entry.ShowEnglishOffBehavior));
            Assert.False(string.IsNullOrWhiteSpace(entry.ShowEnglishOnBehavior));

            if (descriptor.SupportsInGameText)
            {
                Assert.NotEmpty(entry.InGameTextHandlers);
                Assert.NotEmpty(entry.InGameTextAddons);
                Assert.NotEmpty(entry.InGameTextSheets);
            }
            else
            {
                Assert.Empty(entry.InGameTextHandlers);
                Assert.Empty(entry.InGameTextAddons);
                Assert.Empty(entry.InGameTextSheets);
            }
        }
    }

    [Fact]
    public void Groups_GroupFor_GroupsInCategory_AndChildrenOf_CoverAll10GroupsInOrder()
    {
        SurfaceGroup[] expectedGroupOrder =
        [
            SurfaceGroup.Quests,
            SurfaceGroup.Names,
            SurfaceGroup.Items,
            SurfaceGroup.Actions,
            SurfaceGroup.Statuses,
            SurfaceGroup.Map,
            SurfaceGroup.Menus,
            SurfaceGroup.Duties,
            SurfaceGroup.ChatLog,
            SurfaceGroup.Social,
        ];

        Assert.Equal(expectedGroupOrder, SurfaceRegistry.Groups.Select(g => g.Group));
        Assert.Equal(
            expectedGroupOrder.Length,
            Enum.GetValues<SurfaceGroup>().Count(static g => g != SurfaceGroup.None));

        Assert.Equal([SurfaceGroup.Quests], SurfaceRegistry.GroupsInCategory(SurfaceCategory.StoryDialogue).Select(g => g.Group));
        Assert.Equal(
            [SurfaceGroup.Names, SurfaceGroup.Items, SurfaceGroup.Actions, SurfaceGroup.Statuses, SurfaceGroup.Map],
            SurfaceRegistry.GroupsInCategory(SurfaceCategory.NamesWorld).Select(g => g.Group));
        Assert.Equal(
            [SurfaceGroup.Menus, SurfaceGroup.Duties, SurfaceGroup.ChatLog, SurfaceGroup.Social],
            SurfaceRegistry.GroupsInCategory(SurfaceCategory.UiSystems).Select(g => g.Group));

        var expectedChildren = new Dictionary<SurfaceGroup, (SurfaceCategory Category, TranslationSurface[] Children)>
        {
            [SurfaceGroup.Quests] = (SurfaceCategory.StoryDialogue, [TranslationSurface.Quests, TranslationSurface.QuestDetails, TranslationSurface.CodexAndNotes, TranslationSurface.OverworldActivities]),
            [SurfaceGroup.Names] = (SurfaceCategory.NamesWorld, [TranslationSurface.Nameplates, TranslationSurface.Interactables, TranslationSurface.MinionsAndPets, TranslationSurface.CollectibleNames]),
            [SurfaceGroup.Items] = (SurfaceCategory.NamesWorld, [TranslationSurface.Items, TranslationSurface.OtherItemNames, TranslationSurface.ItemDescriptions, TranslationSurface.ItemCategories, TranslationSurface.Shops, TranslationSurface.CraftingLogs]),
            [SurfaceGroup.Actions] = (SurfaceCategory.NamesWorld, [TranslationSurface.Actions, TranslationSurface.ActionDescriptions, TranslationSurface.ActionExtraSystems]),
            [SurfaceGroup.Statuses] = (SurfaceCategory.NamesWorld, [TranslationSurface.StatusNames, TranslationSurface.StatusDescriptions]),
            [SurfaceGroup.Map] = (SurfaceCategory.NamesWorld, [TranslationSurface.Map, TranslationSurface.MapExtras, TranslationSurface.Voyages]),
            [SurfaceGroup.Menus] = (SurfaceCategory.UiSystems, [TranslationSurface.Menus, TranslationSurface.OtherMenus, TranslationSurface.Guides]),
            [SurfaceGroup.Duties] = (SurfaceCategory.UiSystems, [TranslationSurface.Duties, TranslationSurface.DutyDescriptions, TranslationSurface.DutyExtraDetails, TranslationSurface.Achievements]),
            [SurfaceGroup.ChatLog] = (SurfaceCategory.UiSystems, [TranslationSurface.ChatLog, TranslationSurface.CombatAndLinkedChatLog]),
            [SurfaceGroup.Social] = (SurfaceCategory.UiSystems, [TranslationSurface.Social, TranslationSurface.Housing, TranslationSurface.Portraits, TranslationSurface.GoldSaucer]),
        };

        foreach (var (group, (category, children)) in expectedChildren)
        {
            var descriptor = SurfaceRegistry.GroupFor(group);
            Assert.Equal(group, descriptor.Group);
            Assert.Equal(category, descriptor.Category);
            Assert.Equal(children, descriptor.Children);

            var childDescriptors = SurfaceRegistry.ChildrenOf(group);
            Assert.Equal(children, childDescriptors.Select(d => d.Surface));
            Assert.All(childDescriptors, d =>
            {
                Assert.Equal(group, d.Group);
                Assert.Equal(category, d.Category);
            });
        }

        Assert.Empty(SurfaceRegistry.ChildrenOf(SurfaceGroup.None));
    }

    [Fact]
    public void DisplayItemsInCategory_PreservesDisplayOrderAcrossStandaloneLeavesAndGroups()
    {
        var storyItems = SurfaceRegistry.DisplayItemsInCategory(SurfaceCategory.StoryDialogue);
        Assert.Equal(
            [
                new CategoryDisplayItem(SurfaceGroup.None, TranslationSurface.Talk),
                new CategoryDisplayItem(SurfaceGroup.None, TranslationSurface.Subtitle),
                new CategoryDisplayItem(SurfaceGroup.None, TranslationSurface.ChatBubbles),
                new CategoryDisplayItem(SurfaceGroup.None, TranslationSurface.BattleTalk),
                new CategoryDisplayItem(SurfaceGroup.None, TranslationSurface.Selection),
                new CategoryDisplayItem(SurfaceGroup.Quests, null),
            ],
            storyItems);

        var namesItems = SurfaceRegistry.DisplayItemsInCategory(SurfaceCategory.NamesWorld);
        Assert.Equal(
            [
                new CategoryDisplayItem(SurfaceGroup.Names, null),
                new CategoryDisplayItem(SurfaceGroup.Items, null),
                new CategoryDisplayItem(SurfaceGroup.Actions, null),
                new CategoryDisplayItem(SurfaceGroup.Statuses, null),
                new CategoryDisplayItem(SurfaceGroup.Map, null),
            ],
            namesItems);

        var uiItems = SurfaceRegistry.DisplayItemsInCategory(SurfaceCategory.UiSystems);
        Assert.Equal(
            [
                new CategoryDisplayItem(SurfaceGroup.Menus, null),
                new CategoryDisplayItem(SurfaceGroup.Duties, null),
                new CategoryDisplayItem(SurfaceGroup.ChatLog, null),
                new CategoryDisplayItem(SurfaceGroup.Social, null),
                new CategoryDisplayItem(SurfaceGroup.None, TranslationSurface.Others),
            ],
            uiItems);

        // Expanding every CategoryDisplayItem reproduces InCategory(category) in exact display order.
        foreach (var category in Enum.GetValues<SurfaceCategory>())
        {
            var expanded = new List<TranslationSurface>();
            foreach (var item in SurfaceRegistry.DisplayItemsInCategory(category))
            {
                if (item.IsGroup)
                {
                    Assert.Null(item.Leaf);
                    expanded.AddRange(SurfaceRegistry.GroupFor(item.Group).Children);
                }
                else
                {
                    Assert.Equal(SurfaceGroup.None, item.Group);
                    Assert.NotNull(item.Leaf);
                    expanded.Add(item.Leaf.Value);
                }
            }

            Assert.Equal(SurfaceRegistry.InCategory(category).Select(d => d.Surface), expanded);
        }
    }

    [Fact]
    public void NameSurfaces_AreTheEightSupportsBilingualPageSurfacesExcludingTalk()
    {
        TranslationSurface[] expected =
        [
            TranslationSurface.Quests,
            TranslationSurface.Nameplates,
            TranslationSurface.Interactables,
            TranslationSurface.OtherItemNames,
            TranslationSurface.Actions,
            TranslationSurface.StatusNames,
            TranslationSurface.Map,
            TranslationSurface.Duties,
        ];

        Assert.Equal(expected, SurfaceRegistry.NameSurfaces.Select(d => d.Surface));
        Assert.Equal(
            SurfaceRegistry.All.Where(d => d.SupportsBilingualPage).Select(d => d.Surface),
            SurfaceRegistry.NameSurfaces.Select(d => d.Surface));

        // Talk supports ShowEnglish (speaker name), NOT bilingual EXD pages.
        var talk = SurfaceRegistry.For(TranslationSurface.Talk);
        Assert.True(talk.SupportsShowEnglish);
        Assert.False(talk.SupportsBilingualPage);
        Assert.DoesNotContain(SurfaceRegistry.NameSurfaces, d => d.Surface == TranslationSurface.Talk);

        Assert.All(SurfaceRegistry.NameSurfaces, d =>
        {
            Assert.True(d.SupportsBilingualPage);
            Assert.True(d.SupportsShowEnglish);
            Assert.True(d.SupportsPage);
        });
    }

    [Fact]
    public void CompatibilitySensitivity_IsolatesTier1And2SurfacesFromTier3SafeSurfaces()
    {
        TranslationSurface[] expectedSensitive =
        [
            TranslationSurface.BattleTalk,
            TranslationSurface.Selection,
            TranslationSurface.Quests,
            TranslationSurface.QuestDetails,
            TranslationSurface.Nameplates,
            TranslationSurface.Interactables,
            TranslationSurface.MinionsAndPets,
            TranslationSurface.CollectibleNames,
            TranslationSurface.Items,
            TranslationSurface.OtherItemNames,
            TranslationSurface.Shops,
            TranslationSurface.Actions,
            TranslationSurface.StatusNames,
            TranslationSurface.Map,
            TranslationSurface.Voyages,
            TranslationSurface.Menus,
            TranslationSurface.OtherMenus,
            TranslationSurface.Duties,
            TranslationSurface.ChatLog,
            TranslationSurface.CombatAndLinkedChatLog,
            TranslationSurface.Others,
        ];

        var actualSensitive = SurfaceRegistry.All
            .Where(static d => d.IsCompatibilitySensitive)
            .Select(static d => d.Surface)
            .ToArray();
        Assert.Equal(expectedSensitive, actualSensitive);

        // Every Tier-3 page-only safe surface is marked IsCompatibilitySensitive = false.
        TranslationSurface[] expectedSafePageOnly =
        [
            TranslationSurface.CodexAndNotes,
            TranslationSurface.OverworldActivities,
            TranslationSurface.ItemCategories,
            TranslationSurface.CraftingLogs,
            TranslationSurface.ActionExtraSystems,
            TranslationSurface.MapExtras,
            TranslationSurface.Guides,
            TranslationSurface.DutyExtraDetails,
            TranslationSurface.Achievements,
            TranslationSurface.Social,
            TranslationSurface.Housing,
            TranslationSurface.Portraits,
            TranslationSurface.GoldSaucer,
        ];
        Assert.Equal(
            expectedSafePageOnly,
            SurfaceRegistry.All
                .Where(static d => !d.IsCompatibilitySensitive && !d.SupportsInGameText)
                .Select(static d => d.Surface)
                .ToArray());

        // Compatible-native InGameText surfaces added across Milestones 2-9.
        Assert.True(SurfaceRegistry.For(TranslationSurface.ItemDescriptions).SupportsInGameText);
        Assert.True(SurfaceRegistry.For(TranslationSurface.Shops).SupportsInGameText);
        Assert.True(SurfaceRegistry.For(TranslationSurface.Quests).SupportsInGameText);
        Assert.True(SurfaceRegistry.For(TranslationSurface.QuestDetails).SupportsInGameText);
        Assert.True(SurfaceRegistry.For(TranslationSurface.Duties).SupportsInGameText);
        Assert.True(SurfaceRegistry.For(TranslationSurface.DutyDescriptions).SupportsInGameText);
        Assert.True(SurfaceRegistry.For(TranslationSurface.MinionsAndPets).SupportsInGameText);
        Assert.True(SurfaceRegistry.For(TranslationSurface.CollectibleNames).SupportsInGameText);
        Assert.True(SurfaceRegistry.For(TranslationSurface.Menus).SupportsInGameText);
        Assert.True(SurfaceRegistry.For(TranslationSurface.ChatLog).SupportsInGameText);
    }

    [Fact]
    public void SurfaceDescriptor_AvailableModes_ReturnsCanonicalOrderForAllCapabilityCombinations()
    {
        // Verify all 8 capability bit combinations on synthetic descriptors.
        static IReadOnlyList<DisplayMode> ModesFor(bool page, bool text, bool overlay)
            => new SurfaceDescriptor(
                TranslationSurface.Others,
                SurfaceCategory.UiSystems,
                NativeComponent.Others,
                SupportsPage: page,
                SupportsInGameText: text,
                SupportsOverlay: overlay,
                IsStoryPage: false,
                IsCompatibilitySensitive: false,
                SupportsShowEnglish: false).AvailableModes();

        Assert.Equal([DisplayMode.Off], ModesFor(false, false, false));
        Assert.Equal([DisplayMode.Off, DisplayMode.Overlay], ModesFor(false, false, true));
        Assert.Equal([DisplayMode.Off, DisplayMode.InGameText], ModesFor(false, true, false));
        Assert.Equal([DisplayMode.Off, DisplayMode.InGameText, DisplayMode.Overlay], ModesFor(false, true, true));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage], ModesFor(true, false, false));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.Overlay], ModesFor(true, false, true));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText], ModesFor(true, true, false));
        Assert.Equal([DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay], ModesFor(true, true, true));
    }
}
