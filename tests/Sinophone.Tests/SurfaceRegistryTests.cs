using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class SurfaceRegistryTests
{
    [Fact]
    public void All_ContainsEvery22TranslationSurfacesOnce()
    {
        var allEnumValues = Enum.GetValues<TranslationSurface>();

        Assert.Equal(22, allEnumValues.Length);
        Assert.Equal(22, SurfaceRegistry.All.Count);
        Assert.Equal(22, SurfaceRegistry.All.Select(d => d.Surface).Distinct().Count());

        foreach (var surface in allEnumValues)
        {
            var descriptor = SurfaceRegistry.For(surface);
            Assert.Equal(surface, descriptor.Surface);
            Assert.NotNull(descriptor.PageComponent);
        }
    }

    [Fact]
    public void Groups_GroupFor_GroupsInCategory_AndChildrenOf_CoverAll6GroupsInOrder()
    {
        SurfaceGroup[] expectedGroupOrder =
        [
            SurfaceGroup.Quests,
            SurfaceGroup.Names,
            SurfaceGroup.Items,
            SurfaceGroup.Actions,
            SurfaceGroup.Statuses,
            SurfaceGroup.Duties,
        ];

        Assert.Equal(expectedGroupOrder, SurfaceRegistry.Groups.Select(g => g.Group));
        Assert.Equal(
            expectedGroupOrder.Length,
            Enum.GetValues<SurfaceGroup>().Count(static g => g != SurfaceGroup.None));

        Assert.Equal([SurfaceGroup.Quests], SurfaceRegistry.GroupsInCategory(SurfaceCategory.StoryDialogue).Select(g => g.Group));
        Assert.Equal(
            [SurfaceGroup.Names, SurfaceGroup.Items, SurfaceGroup.Actions, SurfaceGroup.Statuses],
            SurfaceRegistry.GroupsInCategory(SurfaceCategory.NamesWorld).Select(g => g.Group));
        Assert.Equal([SurfaceGroup.Duties], SurfaceRegistry.GroupsInCategory(SurfaceCategory.UiSystems).Select(g => g.Group));

        var expectedChildren = new Dictionary<SurfaceGroup, (SurfaceCategory Category, TranslationSurface[] Children)>
        {
            [SurfaceGroup.Quests] = (SurfaceCategory.StoryDialogue, [TranslationSurface.Quests, TranslationSurface.QuestDetails]),
            [SurfaceGroup.Names] = (SurfaceCategory.NamesWorld, [TranslationSurface.Nameplates, TranslationSurface.CollectibleNames]),
            [SurfaceGroup.Items] = (SurfaceCategory.NamesWorld, [TranslationSurface.Items, TranslationSurface.ItemDescriptions]),
            [SurfaceGroup.Actions] = (SurfaceCategory.NamesWorld, [TranslationSurface.Actions, TranslationSurface.ActionDescriptions]),
            [SurfaceGroup.Statuses] = (SurfaceCategory.NamesWorld, [TranslationSurface.StatusNames, TranslationSurface.StatusDescriptions]),
            [SurfaceGroup.Duties] = (SurfaceCategory.UiSystems, [TranslationSurface.Duties, TranslationSurface.DutyDescriptions]),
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
                new CategoryDisplayItem(SurfaceGroup.None, TranslationSurface.Map),
            ],
            namesItems);

        var uiItems = SurfaceRegistry.DisplayItemsInCategory(SurfaceCategory.UiSystems);
        Assert.Equal(
            [
                new CategoryDisplayItem(SurfaceGroup.None, TranslationSurface.Menus),
                new CategoryDisplayItem(SurfaceGroup.Duties, null),
                new CategoryDisplayItem(SurfaceGroup.None, TranslationSurface.ChatLog),
                new CategoryDisplayItem(SurfaceGroup.None, TranslationSurface.Social),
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
    public void NameSurfaces_AreTheSevenSupportsBilingualPageSurfacesExcludingTalk()
    {
        TranslationSurface[] expected =
        [
            TranslationSurface.Quests,
            TranslationSurface.Nameplates,
            TranslationSurface.Items,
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
    public void SurfaceDescriptor_AvailableModes_ReturnsCanonicalOrderForAllSurfacesAndCombinations()
    {
        Assert.Equal(
            [DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay],
            SurfaceRegistry.For(TranslationSurface.Talk).AvailableModes());
        Assert.Equal(
            [DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay],
            SurfaceRegistry.For(TranslationSurface.Subtitle).AvailableModes());
        Assert.Equal(
            [DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay],
            SurfaceRegistry.For(TranslationSurface.Items).AvailableModes());

        foreach (var surface in new[]
        {
            TranslationSurface.ChatBubbles,
            TranslationSurface.BattleTalk,
            TranslationSurface.Selection,
            TranslationSurface.Nameplates,
            TranslationSurface.Actions,
            TranslationSurface.ActionDescriptions,
            TranslationSurface.StatusNames,
            TranslationSurface.StatusDescriptions,
            TranslationSurface.Map,
        })
        {
            Assert.Equal(
                [DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText],
                SurfaceRegistry.For(surface).AvailableModes());
        }

        foreach (var surface in new[]
        {
            TranslationSurface.Quests,
            TranslationSurface.QuestDetails,
            TranslationSurface.CollectibleNames,
            TranslationSurface.ItemDescriptions,
            TranslationSurface.Menus,
            TranslationSurface.Duties,
            TranslationSurface.DutyDescriptions,
            TranslationSurface.ChatLog,
            TranslationSurface.Social,
            TranslationSurface.Others,
        })
        {
            Assert.Equal(
                [DisplayMode.Off, DisplayMode.NativePage],
                SurfaceRegistry.For(surface).AvailableModes());
        }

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
