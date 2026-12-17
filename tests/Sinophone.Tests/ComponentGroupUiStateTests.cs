using Sinophone.Display;

namespace Sinophone.Tests;

public class ComponentGroupUiStateTests
{
    private static Configuration AllOffConfig()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;
        return config;
    }

    [Fact]
    public void SyncInitial_AndLazyIsExpanded_ExpandMixedGroupsAndCollapseUniformGroups()
    {
        var config = AllOffConfig();
        // Uniform Off: Quests, Duties
        // Uniform NativePage: Actions
        config.ActionSettings.Mode = DisplayMode.NativePage;
        config.ActionDescriptionSettings.Mode = DisplayMode.NativePage;
        // Uniform InGameText: Statuses
        config.StatusNameSettings.Mode = DisplayMode.InGameText;
        config.StatusDescriptionSettings.Mode = DisplayMode.InGameText;
        // Mixed: Names (InGameText + Off), Items (Overlay + Off)
        config.NameplateSettings.Mode = DisplayMode.InGameText;
        config.ItemNameSettings.Mode = DisplayMode.Overlay;

        var synced = new ComponentGroupUiState();
        synced.SyncInitial(config);

        Assert.False(synced.IsExpanded(SurfaceGroup.None, config));
        Assert.False(synced.IsExpanded(SurfaceGroup.Quests, config));
        Assert.False(synced.IsExpanded(SurfaceGroup.Duties, config));
        Assert.False(synced.IsExpanded(SurfaceGroup.Actions, config));
        Assert.False(synced.IsExpanded(SurfaceGroup.Statuses, config));
        Assert.True(synced.IsExpanded(SurfaceGroup.Names, config));
        Assert.True(synced.IsExpanded(SurfaceGroup.Items, config));

        // Lazy initialization matches SyncInitial without calling SyncInitial first.
        var lazy = new ComponentGroupUiState();
        Assert.False(lazy.IsExpanded(SurfaceGroup.Quests, config));
        Assert.False(lazy.IsExpanded(SurfaceGroup.Actions, config));
        Assert.False(lazy.IsExpanded(SurfaceGroup.Statuses, config));
        Assert.True(lazy.IsExpanded(SurfaceGroup.Names, config));
        Assert.True(lazy.IsExpanded(SurfaceGroup.Items, config));
    }

    [Fact]
    public void SyncInitial_RespectsCustomEffectiveModeDelegate()
    {
        var config = AllOffConfig();
        var state = new ComponentGroupUiState();

        DisplayMode CustomResolver(TranslationSurface surface)
            => surface == TranslationSurface.Quests ? DisplayMode.NativePage : DisplayMode.Off;

        state.SyncInitial(config, CustomResolver);

        Assert.True(state.IsExpanded(SurfaceGroup.Quests, config, CustomResolver));
        Assert.False(state.IsExpanded(SurfaceGroup.Duties, config, CustomResolver));
    }

    [Fact]
    public void OnGroupModeChanged_HandlesOffToEnabled_AnyToOff_MixedAndUniformEnabled()
    {
        var config = AllOffConfig();
        var state = new ComponentGroupUiState();
        state.SyncInitial(config);

        // Off -> enabled auto-expands.
        state.OnGroupModeChanged(SurfaceGroup.Actions, wasAllOff: true, DisplayMode.NativePage, isNowMixed: false);
        Assert.True(state.IsExpanded(SurfaceGroup.Actions, config));

        // Any -> Off auto-collapses.
        state.OnGroupModeChanged(SurfaceGroup.Actions, wasAllOff: false, DisplayMode.Off, isNowMixed: false);
        Assert.False(state.IsExpanded(SurfaceGroup.Actions, config));

        // Uniform enabled (collapsed) -> Mixed (e.g. Items NativePage -> InGameText leaves ItemDescriptions Off) expands.
        Assert.False(state.IsExpanded(SurfaceGroup.Items, config));
        state.OnGroupModeChanged(SurfaceGroup.Items, wasAllOff: false, DisplayMode.InGameText, isNowMixed: true);
        Assert.True(state.IsExpanded(SurfaceGroup.Items, config));

        // Setting Off collapses even when previously expanded.
        state.OnGroupModeChanged(SurfaceGroup.Items, wasAllOff: false, DisplayMode.Off, isNowMixed: false);
        Assert.False(state.IsExpanded(SurfaceGroup.Items, config));

        // Uniform enabled -> uniform enabled preserves existing collapsed state.
        state.OnGroupModeChanged(SurfaceGroup.Statuses, wasAllOff: false, DisplayMode.InGameText, isNowMixed: false);
        Assert.False(state.IsExpanded(SurfaceGroup.Statuses, config));

        // Uniform enabled -> uniform enabled preserves existing expanded state.
        state.Toggle(SurfaceGroup.Statuses);
        Assert.True(state.IsExpanded(SurfaceGroup.Statuses, config));
        state.OnGroupModeChanged(SurfaceGroup.Statuses, wasAllOff: false, DisplayMode.NativePage, isNowMixed: false);
        Assert.True(state.IsExpanded(SurfaceGroup.Statuses, config));

        // SurfaceGroup.None is a safe no-op.
        state.OnGroupModeChanged(SurfaceGroup.None, wasAllOff: true, DisplayMode.NativePage, isNowMixed: true);
        Assert.False(state.IsExpanded(SurfaceGroup.None, config));
    }

    [Fact]
    public void Toggle_ManuallyExpandsAndCollapsesEvenWhenAllChildrenAreOff()
    {
        var config = AllOffConfig();
        var state = new ComponentGroupUiState();
        state.SyncInitial(config);

        Assert.False(state.IsExpanded(SurfaceGroup.Quests, config));

        state.Toggle(SurfaceGroup.Quests);
        Assert.True(state.IsExpanded(SurfaceGroup.Quests, config));

        state.Toggle(SurfaceGroup.Quests);
        Assert.False(state.IsExpanded(SurfaceGroup.Quests, config));

        // Toggle before SyncInitial still expands from default collapsed state.
        var fresh = new ComponentGroupUiState();
        fresh.Toggle(SurfaceGroup.Duties);
        Assert.True(fresh.IsExpanded(SurfaceGroup.Duties, config));

        // Toggling None never marks it expanded.
        fresh.Toggle(SurfaceGroup.None);
        Assert.False(fresh.IsExpanded(SurfaceGroup.None, config));
    }

    [Fact]
    public void OnChildModeChanged_NeverAutoCollapsesEvenWhenLastChildTurnsOff()
    {
        var config = AllOffConfig();
        config.ActionSettings.Mode = DisplayMode.NativePage;
        config.ActionDescriptionSettings.Mode = DisplayMode.Off;

        var state = new ComponentGroupUiState();
        state.SyncInitial(config);
        Assert.True(state.IsExpanded(SurfaceGroup.Actions, config));

        // User turns off the last enabled child while expanded: parent must NOT collapse under cursor.
        config.ActionSettings.Mode = DisplayMode.Off;
        state.OnChildModeChanged(SurfaceGroup.Actions);
        Assert.True(state.IsExpanded(SurfaceGroup.Actions, config));

        // Also does not unexpectedly expand a collapsed group.
        Assert.False(state.IsExpanded(SurfaceGroup.Quests, config));
        state.OnChildModeChanged(SurfaceGroup.Quests);
        Assert.False(state.IsExpanded(SurfaceGroup.Quests, config));
    }

    [Fact]
    public void OnBulkChange_CollapsesAllOff_ExpandsMixed_AndPreservesUniformEnabled()
    {
        var config = AllOffConfig();
        var state = new ComponentGroupUiState();
        state.SyncInitial(config);

        // Manually expand Quests and Actions, keep Statuses collapsed.
        state.Toggle(SurfaceGroup.Quests);
        state.Toggle(SurfaceGroup.Actions);
        Assert.True(state.IsExpanded(SurfaceGroup.Quests, config));
        Assert.True(state.IsExpanded(SurfaceGroup.Actions, config));
        Assert.False(state.IsExpanded(SurfaceGroup.Statuses, config));

        // Apply Hybrid PluginSafe:
        // - Quests (Quests=Off, QuestDetails/OverworldActivities=NativePage): Mixed -> must expand.
        // - Names (Nameplates/Interactables=InGameText, MinionsAndPets=Off, CollectibleNames=NativePage): Mixed -> must expand.
        // - Items (Items=InGameText, ItemDescriptions/CraftingLogs=NativePage, Shops=Off): Mixed -> must expand.
        // - Map (Map=InGameText, Voyages=NativePage), Menus (Menus=Off, Guides=NativePage), Duties (Duties=Off, DutyDescriptions/Achievements=NativePage): Mixed -> must expand.
        // - Actions, Statuses: uniform InGameText -> must preserve prior state (Actions stays expanded, Statuses stays collapsed).
        // - Social: uniform NativePage -> stays collapsed (was previously collapsed).
        ComponentPresets.Apply(config, ComponentPreset.PluginSafe);
        state.OnBulkChange(config);

        Assert.True(state.IsExpanded(SurfaceGroup.Quests, config));
        Assert.True(state.IsExpanded(SurfaceGroup.Duties, config));
        Assert.True(state.IsExpanded(SurfaceGroup.Names, config));
        Assert.True(state.IsExpanded(SurfaceGroup.Items, config));
        Assert.True(state.IsExpanded(SurfaceGroup.Map, config));
        Assert.True(state.IsExpanded(SurfaceGroup.Menus, config));
        Assert.True(state.IsExpanded(SurfaceGroup.Actions, config));
        Assert.False(state.IsExpanded(SurfaceGroup.Statuses, config));
        Assert.False(state.IsExpanded(SurfaceGroup.Social, config));

        // Apply OverlayOnly: every group except Items (Items=Overlay, others=Off) becomes all-Off and collapses.
        ComponentPresets.Apply(config, ComponentPreset.OverlayOnly);
        state.OnBulkChange(config);
        Assert.False(state.IsExpanded(SurfaceGroup.Quests, config));
        Assert.False(state.IsExpanded(SurfaceGroup.Duties, config));
        Assert.False(state.IsExpanded(SurfaceGroup.Actions, config));
        Assert.True(state.IsExpanded(SurfaceGroup.Items, config));

        // Unseen uniform-enabled group defaults to collapsed on OnBulkChange.
        var unseen = new ComponentGroupUiState();
        ComponentPresets.Apply(config, ComponentPreset.FullChinese);
        unseen.OnBulkChange(config);
        foreach (var group in SurfaceRegistry.Groups)
            Assert.False(unseen.IsExpanded(group.Group, config));
    }
}
