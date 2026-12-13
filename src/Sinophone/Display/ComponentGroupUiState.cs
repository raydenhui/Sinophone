namespace Sinophone.Display;

/// <summary>
/// Ephemeral expand/collapse state for component groups in the settings window.
/// Not saved in <see cref="Configuration"/>; seeded from the current configuration on first read.
/// </summary>
public sealed class ComponentGroupUiState
{
    private readonly Dictionary<SurfaceGroup, bool> _expanded = [];

    /// <summary>
    /// Seeds every group from <paramref name="configuration"/>: groups in a mixed mode start
    /// expanded, while uniform groups (all off or all in the same mode) start collapsed.
    /// </summary>
    public void SyncInitial(
        Configuration configuration,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        foreach (var descriptor in SurfaceRegistry.Groups)
        {
            var group = descriptor.Group;
            _expanded[group] = ComponentPresets.GetGroupMode(configuration, group, effectiveMode) is null;
        }
    }

    /// <summary>
    /// Returns whether <paramref name="group"/> is currently expanded, lazily seeding its initial
    /// state on first access.
    /// </summary>
    public bool IsExpanded(
        SurfaceGroup group,
        Configuration configuration,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        if (group == SurfaceGroup.None)
            return false;

        if (!_expanded.TryGetValue(group, out var expanded))
        {
            expanded = ComponentPresets.GetGroupMode(configuration, group, effectiveMode) is null;
            _expanded[group] = expanded;
        }

        return expanded;
    }

    /// <summary>Toggles a group's expansion state regardless of whether its children are enabled.</summary>
    public void Toggle(SurfaceGroup group)
    {
        if (group == SurfaceGroup.None)
            return;

        _expanded[group] = !_expanded.GetValueOrDefault(group);
    }

    /// <summary>
    /// Updates expansion after the user picks a mode on the parent group combo:
    /// disabling collapses the group; enabling from all-off or ending in a mixed state expands it.
    /// </summary>
    public void OnGroupModeChanged(
        SurfaceGroup group,
        bool wasAllOff,
        DisplayMode newMode,
        bool isNowMixed)
    {
        if (group == SurfaceGroup.None)
            return;

        if (newMode == DisplayMode.Off)
            _expanded[group] = false;
        else if (wasAllOff || isNowMixed)
            _expanded[group] = true;
    }

    /// <summary>
    /// Called when the user edits an individual child inside a group. Keeps the current expansion
    /// state so child rows never collapse under the cursor.
    /// </summary>
    public void OnChildModeChanged(SurfaceGroup group)
    {
        // Manual child edits never auto-collapse the parent group.
    }

    /// <summary>
    /// Reconciles expansion after a preset or category-level bulk change: all-off groups collapse,
    /// mixed groups expand, and uniformly enabled groups keep their current state.
    /// </summary>
    public void OnBulkChange(
        Configuration configuration,
        Func<TranslationSurface, DisplayMode>? effectiveMode = null)
    {
        foreach (var descriptor in SurfaceRegistry.Groups)
        {
            var group = descriptor.Group;
            var mode = ComponentPresets.GetGroupMode(configuration, group, effectiveMode);
            if (mode == DisplayMode.Off)
                _expanded[group] = false;
            else if (mode is null)
                _expanded[group] = true;
            else if (!_expanded.ContainsKey(group))
                _expanded[group] = false;
        }
    }
}
