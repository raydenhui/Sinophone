using Dalamud.Utility;
using Sinophone.Display;

namespace Sinophone.UI;

public sealed partial class ConfigWindow
{
    private const float LeafTextIndent = 24f;
    private const float ChildTextIndent = 38f;
    private const float ChildGuideLineOffset = 18f;

    private static readonly Vector4 CategoryHeaderBg = new(0.20f, 0.22f, 0.27f, 0.55f);
    private static readonly Vector4 ChildRowBg = new(0.14f, 0.16f, 0.20f, 0.35f);
    private static readonly Vector4 ChildGuideLineColor = new(0.45f, 0.48f, 0.55f, 0.35f);

    private static readonly SurfaceCategory[] OrderedCategories =
    [
        SurfaceCategory.StoryDialogue,
        SurfaceCategory.NamesWorld,
        SurfaceCategory.UiSystems,
    ];

    private void DrawComponentsContent()
    {
        var text = Text;

        DrawCard("componentsPresets", text.SectionPresets, DrawPresetsBar, FontAwesomeIcon.Cog);
        ImGui.Spacing();

        DrawGamePagesBar();
        ImGui.Spacing();

        DrawCard("componentsMatrix", text.TabComponents, DrawComponentsTable, FontAwesomeIcon.List);

        var talkMode = EffectiveUiMode(TranslationSurface.Talk);
        var subtitleMode = EffectiveUiMode(TranslationSurface.Subtitle);
        var selectionMode = EffectiveUiMode(TranslationSurface.Selection);
        var itemMode = EffectiveUiMode(TranslationSurface.Items);

        ImGui.Spacing();
        if (ImGui.CollapsingHeader($"{text.TabTalk} / {text.TabSubtitles}###talkSubtitleOptions"))
            DrawTalkAndSubtitleOptions(talkMode, subtitleMode);

        if (selectionMode == DisplayMode.InGameText
            && ImGui.CollapsingHeader($"{text.TabSelection}###selectionOptions"))
        {
            DrawSelectionOptions();
        }

        if (itemMode == DisplayMode.Overlay
            && !ComponentPresets.IsSupersededInUi(_configuration, TranslationSurface.Items)
            && ImGui.CollapsingHeader($"{text.TabItemName}###itemOverlayOptions"))
        {
            DrawItemNameOverlayAppearance();
        }
    }

    private void DrawPresetsBar()
    {
        var text = Text;
        ImGui.TextDisabled(text.PresetsHint);
        ImGui.Spacing();

        var active = ComponentPresets.DetectActivePreset(_configuration);

        if (!ImGui.BeginTable("###presetsGrid", 4, ImGuiTableFlags.SizingStretchSame))
            return;

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        PresetButton(text.PresetFullChinese, text.PresetFullChineseHint, ComponentPreset.FullChinese, active);
        ImGui.TableNextColumn();
        PresetButton(text.PresetPluginSafe, text.PresetPluginSafeHint, ComponentPreset.PluginSafe, active);
        ImGui.TableNextColumn();
        PresetButton(text.PresetStoryOnly, text.PresetStoryOnlyHint, ComponentPreset.StoryOnly, active);
        ImGui.TableNextColumn();
        PresetButton(text.PresetOverlayOnly, text.PresetOverlayOnlyHint, ComponentPreset.OverlayOnly, active);

        ImGui.EndTable();
    }

    private void PresetButton(string label, string hint, ComponentPreset preset, ComponentPreset? active)
    {
        var isActive = active == preset;
        if (isActive)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, AccentButtonBg);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, AccentButtonHoverBg);
        }

        if (ImGui.Button($"{label}###preset_{preset}", new Vector2(-1f, 0f)))
        {
            ComponentPresets.Apply(_configuration, preset);
            _groupUiState.OnBulkChange(_configuration, _effectiveUiMode);
            _applySettings();
        }

        if (isActive)
            ImGui.PopStyleColor(2);

        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(360f);
            ImGui.TextUnformatted(hint);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }

    private void DrawComponentsTable()
    {
        var text = Text;
        const float modeColumnWidth = 250f;
        const float showEnglishColumnWidth = 90f;

        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(text.ComponentCoverageGuideHint);
        ImGui.SameLine();
        if (ImGui.SmallButton($"{text.OpenComponentCoverageGuide}###componentsCoverageLink"))
            Util.OpenLink(ComponentCoverageUrl);
        ImGui.Spacing();

        if (!ImGui.BeginTable("###componentsTable", 3,
                ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            return;
        }

        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn(text.SectionMode, ImGuiTableColumnFlags.WidthFixed, modeColumnWidth);
        ImGui.TableSetupColumn(text.ShowEnglishColumn, ImGuiTableColumnFlags.WidthFixed, showEnglishColumnWidth);
        ImGui.TableHeadersRow();

        var categoryHeaderColor = ImGui.GetColorU32(CategoryHeaderBg);
        var childRowBgColor = ImGui.GetColorU32(ChildRowBg);
        var childGuideColor = ImGui.GetColorU32(ChildGuideLineColor);
        var cellPaddingY = ImGui.GetStyle().CellPadding.Y;
        var frameHeight = ImGui.GetFrameHeight();

        foreach (var category in OrderedCategories)
        {
            var descriptors = SurfaceRegistry.InCategory(category);
            var hasBulkShowEnglish = CountShowEnglishSupported(descriptors) > 1;

            ImGui.TableNextRow();
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, categoryHeaderColor);

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(SectionColor, CategoryLabel(category));

            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(-1f);
            DrawCategoryMode(category);

            ImGui.TableNextColumn();
            if (hasBulkShowEnglish)
            {
                var anyApplicable = false;
                var allShowEnglish = true;
                foreach (var descriptor in descriptors)
                {
                    if (!ComponentPresets.CanShowEnglish(_configuration, descriptor.Surface))
                        continue;

                    anyApplicable = true;
                    if (!_configuration.SurfaceSettingsFor(descriptor.Surface).ShowEnglish)
                        allShowEnglish = false;
                }

                ImGui.BeginDisabled(!anyApplicable);
                Checkbox($"###{category}AllShowEnglish", anyApplicable && allShowEnglish, value =>
                {
                    foreach (var descriptor in descriptors)
                    {
                        if (ComponentPresets.CanShowEnglish(_configuration, descriptor.Surface))
                            _configuration.SurfaceSettingsFor(descriptor.Surface).ShowEnglish = value;
                    }
                });
                ImGui.EndDisabled();
            }

            foreach (var item in SurfaceRegistry.DisplayItemsInCategory(category))
            {
                if (item.IsGroup)
                {
                    DrawComponentGroupRows(item.Group, childRowBgColor, childGuideColor, cellPaddingY, frameHeight);
                }
                else if (item.Leaf is { } leaf)
                {
                    DrawSurfaceRow(
                        SurfaceRegistry.For(leaf),
                        isChild: false,
                        SurfaceGroup.None,
                        childRowBgColor,
                        childGuideColor,
                        cellPaddingY,
                        frameHeight);
                }
            }
        }

        ImGui.EndTable();
    }

    private void DrawComponentGroupRows(
        SurfaceGroup group,
        uint childRowBgColor,
        uint childGuideColor,
        float cellPaddingY,
        float frameHeight)
    {
        var children = SurfaceRegistry.ChildrenOf(group);
        var expanded = _groupUiState.IsExpanded(group, _configuration, _effectiveUiMode);
        var currentMode = ComponentPresets.GetGroupMode(_configuration, group, _effectiveUiMode);
        var allOverriddenByAllSheets = _configuration.PageAllSheets && AllChildrenSupportPage(children);

        ImGui.TableNextRow();

        // Col 0: clickable FontAwesome chevron + group label aligned with standalone leaves.
        ImGui.TableNextColumn();
        var startPos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.Selectable(
            $"###groupToggle_{group}",
            false,
            ImGuiSelectableFlags.None,
            new Vector2(0f, frameHeight));
        var rectMin = ImGui.GetItemRectMin();
        var rectMax = ImGui.GetItemRectMax();
        var nextCursor = ImGui.GetCursorScreenPos();

        var chevron = expanded ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight;
        using (_fontManager.IconFixedHandle.Push())
        {
            var iconY = rectMin.Y + (rectMax.Y - rectMin.Y - ImGui.GetTextLineHeight()) * 0.5f;
            ImGui.SetCursorScreenPos(new Vector2(startPos.X + 4f, iconY));
            ImGui.TextColored(MutedTextColor, chevron.ToIconString());
        }

        var labelY = rectMin.Y + (rectMax.Y - rectMin.Y - ImGui.GetTextLineHeight()) * 0.5f;
        ImGui.SetCursorScreenPos(new Vector2(startPos.X + LeafTextIndent, labelY));
        ImGui.TextUnformatted(GroupLabel(group));
        ImGui.SetCursorScreenPos(nextCursor);

        if (clicked)
            _groupUiState.Toggle(group);

        // Col 1: group mode combo, showing a child breakdown tooltip when collapsed and mixed.
        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1f);
        var displayedMode = allOverriddenByAllSheets ? DisplayMode.NativePage : currentMode;
        var modeLabel = displayedMode is { } resolvedMode ? ModeLabel(resolvedMode) : Text.ModeMixed;

        ImGui.BeginDisabled(allOverriddenByAllSheets);
        var comboOpen = ImGui.BeginCombo($"###group_{group}Mode", modeLabel);
        if (comboOpen)
        {
            foreach (var option in ComponentPresets.AvailableModesForGroup(group))
            {
                if (!ImGui.Selectable(ModeLabel(option), displayedMode == option))
                    continue;

                var wasAllOff = AreAllChildrenOff(children);
                ComponentPresets.SetGroupMode(_configuration, group, option);
                var isNowMixed = ComponentPresets.GetGroupMode(_configuration, group, _effectiveUiMode) is null;
                _groupUiState.OnGroupModeChanged(group, wasAllOff, option, isNowMixed);
                _applySettings();
            }

            ImGui.EndCombo();
        }

        ImGui.EndDisabled();

        if (!comboOpen
            && !expanded
            && !allOverriddenByAllSheets
            && currentMode is null
            && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.BeginTooltip();
            foreach (var child in children)
            {
                var childLabel = ComponentPresets.IsSupersededInUi(_configuration, child.Surface)
                    ? Text.ModeCoveredByFullNative
                    : ModeLabel(EffectiveUiMode(child.Surface));
                ImGui.TextUnformatted($"{SurfaceLabel(child.Surface)}: {childLabel}");
            }

            ImGui.EndTooltip();
        }

        // Col 2: group-level Show English checkbox when at least one child supports it.
        ImGui.TableNextColumn();
        if (ComponentPresets.GroupSupportsShowEnglish(group))
        {
            var canShowEnglish = ComponentPresets.GroupCanShowEnglish(_configuration, group, _effectiveUiMode);
            var showEnglish = ComponentPresets.GetGroupShowEnglish(_configuration, group, _effectiveUiMode);
            ImGui.BeginDisabled(!canShowEnglish);
            Checkbox($"###group_{group}ShowEnglish", showEnglish, value =>
                ComponentPresets.SetGroupShowEnglish(_configuration, group, value, _effectiveUiMode));
            ImGui.EndDisabled();
        }

        if (_groupUiState.IsExpanded(group, _configuration, _effectiveUiMode))
        {
            foreach (var child in children)
            {
                DrawSurfaceRow(
                    child,
                    isChild: true,
                    group,
                    childRowBgColor,
                    childGuideColor,
                    cellPaddingY,
                    frameHeight);
            }
        }
    }

    private void DrawSurfaceRow(
        SurfaceDescriptor descriptor,
        bool isChild,
        SurfaceGroup group,
        uint childRowBgColor,
        uint childGuideColor,
        float cellPaddingY,
        float frameHeight)
    {
        var surface = descriptor.Surface;
        var preference = _configuration.SurfaceSettingsFor(surface);
        var overriddenByAllSheets = _configuration.PageAllSheets && descriptor.SupportsPage;
        var supersededByPage = ComponentPresets.IsSupersededInUi(_configuration, surface);
        var modeDisabled = overriddenByAllSheets || supersededByPage;

        ImGui.TableNextRow();
        if (isChild)
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg1, childRowBgColor);

        ImGui.TableNextColumn();
        if (isChild)
        {
            var cellStart = ImGui.GetCursorScreenPos();
            var guideX = cellStart.X + ChildGuideLineOffset;
            var lineTop = cellStart.Y - cellPaddingY;
            var lineBottom = cellStart.Y + frameHeight + cellPaddingY;
            ImGui.GetWindowDrawList().AddLine(
                new Vector2(guideX, lineTop),
                new Vector2(guideX, lineBottom),
                childGuideColor,
                1f);
        }

        var indent = isChild ? ChildTextIndent : LeafTextIndent;
        ImGui.Indent(indent);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(SurfaceLabel(surface));
        ImGui.Unindent(indent);

        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1f);
        ImGui.BeginDisabled(modeDisabled);
        DrawSurfaceMode(
            descriptor,
            group,
            overriddenByAllSheets ? DisplayMode.NativePage : null,
            supersededByPage ? Text.ModeCoveredByFullNative : null);
        ImGui.EndDisabled();

        ImGui.TableNextColumn();
        if (descriptor.SupportsShowEnglish)
        {
            var canShowEnglish = ComponentPresets.CanShowEnglish(_configuration, surface);
            ImGui.BeginDisabled(!canShowEnglish);
            Checkbox($"###{surface}ShowEnglish", preference.ShowEnglish,
                value => preference.ShowEnglish = value);
            ImGui.EndDisabled();
            if (surface == TranslationSurface.Talk
                && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.SetTooltip(Text.ShowSpeakerNameHint);
            }
        }
    }

    private void DrawCategoryMode(SurfaceCategory category)
    {
        var current = ComponentPresets.GetCategoryMode(_configuration, category, _effectiveUiMode);
        var label = current is { } mode ? ModeLabel(mode) : Text.ModeMixed;

        if (!ImGui.BeginCombo($"###{category}BulkMode", label))
            return;

        foreach (var option in ComponentPresets.AvailableModesForCategory(category))
        {
            if (!ImGui.Selectable(ModeLabel(option), current == option))
                continue;

            ComponentPresets.SetCategoryMode(_configuration, category, option);
            _groupUiState.OnBulkChange(_configuration, _effectiveUiMode);
            _applySettings();
        }

        ImGui.EndCombo();
    }

    private void DrawTalkAndSubtitleOptions(DisplayMode talkMode, DisplayMode subtitleMode)
    {
        var text = Text;

        Checkbox(text.ShowSpeakerName, _configuration.ShowSpeakerName,
            value => _configuration.ShowSpeakerName = value);
        ImGui.BeginDisabled(!ComponentPresets.CanShowEnglish(_configuration, TranslationSurface.Talk));
        Checkbox(text.ShowSpeakerNameEnglish, _configuration.TalkSettings.ShowEnglish,
            value => _configuration.TalkSettings.ShowEnglish = value);
        ImGui.EndDisabled();
        ImGui.TextDisabled(text.ShowSpeakerNameHint);
        Checkbox(text.HideWhenNoTranslation, _configuration.HideWhenNoTranslation,
            value => _configuration.HideWhenNoTranslation = value);

        if (talkMode == DisplayMode.Overlay)
        {
            Section(text.SectionOverlayPosition);
            Checkbox(text.LockOverlay, _configuration.LockOverlay,
                value => _configuration.LockOverlay = value);
            Checkbox(text.Clickthrough, _configuration.Clickthrough,
                value => _configuration.Clickthrough = value);
            Checkbox(text.AnchorOverlayBottom, _configuration.AnchorOverlayBottom,
                value => _configuration.AnchorOverlayBottom = value);
            SliderFloat($"{text.OverlayWidth}###talkWidth", _configuration.OverlayWidth, 280f, 1200f, "%.0f",
                value => _configuration.OverlayWidth = value);
            SliderFloat($"{text.OverlayOffsetX}###overlayOffsetX", _configuration.OverlayOffsetX, -500f, 500f, "%.0f",
                value => _configuration.OverlayOffsetX = value);
            SliderFloat($"{text.OffsetFromBottom}###offsetFromBottom", _configuration.OffsetFromBottom, 50f, 600f, "%.0f",
                value => _configuration.OffsetFromBottom = value);
            if (ImGui.Button(text.ResetTalkLayout))
                ResetTalkLayout();
        }

        if (subtitleMode == DisplayMode.Overlay)
        {
            Section(text.TabSubtitles);
            SliderFloat($"{text.OverlayWidth}###subtitleWidth", _configuration.SubtitleOverlayWidth,
                280f, 1200f, "%.0f", value => _configuration.SubtitleOverlayWidth = value);
            SliderFloat($"{text.OverlayOffsetX}###subtitleOffsetX", _configuration.SubtitleOverlayOffsetX,
                -500f, 500f, "%.0f", value => _configuration.SubtitleOverlayOffsetX = value);
            SliderFloat($"{text.OffsetFromBottom}###subtitleOffsetFromBottom", _configuration.SubtitleOffsetFromBottom,
                20f, 400f, "%.0f", value => _configuration.SubtitleOffsetFromBottom = value);
            if (ImGui.Button(text.ResetSubtitleLayout))
                ResetSubtitleLayout();
        }
    }

    private void DrawSelectionOptions()
    {
        var text = Text;

        Checkbox(text.SelectionYesNo, _configuration.SelectionYesNo,
            value => _configuration.SelectionYesNo = value);
        Checkbox(text.SelectionString, _configuration.SelectionString,
            value => _configuration.SelectionString = value);
        Checkbox(text.SelectionIcon, _configuration.SelectionIconString,
            value => _configuration.SelectionIconString = value);
        Checkbox(text.SelectionOk, _configuration.SelectionOk,
            value => _configuration.SelectionOk = value);
        Checkbox(text.SelectionCutScene, _configuration.SelectionCutScene,
            value => _configuration.SelectionCutScene = value);
    }

    private void DrawItemNameOverlayAppearance()
    {
        var text = Text;

        Checkbox(text.UseDefaultAppearance, _configuration.ItemNameUseGlobalAppearance,
            value => _configuration.ItemNameUseGlobalAppearance = value);
        if (_configuration.ItemNameUseGlobalAppearance)
            return;

        ColorEdit($"{text.ColorTranslatedName}###itemNameColor", _configuration.ItemNameColor,
            value => _configuration.ItemNameColor = value);
        ColorEdit($"{text.ColorEnglishName}###itemNameOriginalColor", _configuration.ItemNameOriginalColor,
            value => _configuration.ItemNameOriginalColor = value);
        SliderFloat($"{text.BackgroundOpacity}###itemNameOpacity", _configuration.ItemNameOpacity,
            0f, 1f, "%.2f", value => _configuration.ItemNameOpacity = value);
    }

    private DisplayMode EffectiveUiMode(TranslationSurface surface)
        => ComponentPresets.EffectiveUiMode(_configuration, surface);

    private static int CountShowEnglishSupported(IReadOnlyList<SurfaceDescriptor> descriptors)
    {
        var count = 0;
        foreach (var descriptor in descriptors)
        {
            if (descriptor.SupportsShowEnglish)
                count++;
        }

        return count;
    }

    private static bool AllChildrenSupportPage(IReadOnlyList<SurfaceDescriptor> children)
    {
        if (children.Count == 0)
            return false;

        foreach (var child in children)
        {
            if (!child.SupportsPage && child.SupersededByPageSurface is null)
                return false;
        }

        return true;
    }

    private bool AreAllChildrenOff(IReadOnlyList<SurfaceDescriptor> children)
    {
        if (children.Count == 0)
            return false;

        foreach (var child in children)
        {
            if (EffectiveUiMode(child.Surface) != DisplayMode.Off)
                return false;
        }

        return true;
    }

    private string CategoryLabel(SurfaceCategory category)
        => category switch
        {
            SurfaceCategory.StoryDialogue => Text.CategoryStoryDialogue,
            SurfaceCategory.NamesWorld => Text.CategoryNamesWorld,
            SurfaceCategory.UiSystems => Text.CategoryUiSystems,
            _ => category.ToString(),
        };

    private string GroupLabel(SurfaceGroup group)
        => group switch
        {
            SurfaceGroup.Quests => Text.GroupQuests,
            SurfaceGroup.Names => Text.GroupNames,
            SurfaceGroup.Items => Text.GroupItems,
            SurfaceGroup.Actions => Text.GroupActions,
            SurfaceGroup.Statuses => Text.GroupStatuses,
            SurfaceGroup.Map => Text.GroupMap,
            SurfaceGroup.Menus => Text.GroupMenus,
            SurfaceGroup.Duties => Text.GroupDuties,
            SurfaceGroup.ChatLog => Text.GroupChatLog,
            SurfaceGroup.Social => Text.GroupSocial,
            _ => group.ToString(),
        };

    private string SurfaceLabel(TranslationSurface surface)
        => surface switch
        {
            TranslationSurface.Talk => Text.TabTalk,
            TranslationSurface.Subtitle => Text.TabSubtitles,
            TranslationSurface.ChatBubbles => Text.TabChatBubbles,
            TranslationSurface.BattleTalk => Text.TabBattleTalk,
            TranslationSurface.Selection => Text.TabSelection,
            TranslationSurface.Quests => Text.SurfaceQuestNames,
            TranslationSurface.QuestDetails => Text.SurfaceQuestDetails,
            TranslationSurface.CodexAndNotes => Text.SurfaceCodexAndNotes,
            TranslationSurface.OverworldActivities => Text.SurfaceOverworldActivities,
            TranslationSurface.Nameplates => Text.SurfaceNameplates,
            TranslationSurface.Interactables => Text.SurfaceInteractables,
            TranslationSurface.MinionsAndPets => Text.SurfaceMinionsAndPets,
            TranslationSurface.CollectibleNames => Text.SurfaceCollectibleNames,
            TranslationSurface.Items => Text.SurfaceItemNames,
            TranslationSurface.OtherItemNames => Text.SurfaceOtherItemNames,
            TranslationSurface.ItemDescriptions => Text.SurfaceItemDescriptions,
            TranslationSurface.ItemCategories => Text.SurfaceItemCategories,
            TranslationSurface.Shops => Text.SurfaceShops,
            TranslationSurface.CraftingLogs => Text.SurfaceCraftingLogs,
            TranslationSurface.Actions => Text.SurfaceActionNames,
            TranslationSurface.ActionDescriptions => Text.SurfaceActionDescriptions,
            TranslationSurface.ActionExtraSystems => Text.SurfaceActionExtraSystems,
            TranslationSurface.StatusNames => Text.SurfaceStatusNames,
            TranslationSurface.StatusDescriptions => Text.SurfaceStatusDescriptions,
            TranslationSurface.Map => Text.NativeMap,
            TranslationSurface.MapExtras => Text.SurfaceMapExtras,
            TranslationSurface.Voyages => Text.SurfaceVoyages,
            TranslationSurface.Menus => Text.NativeMenus,
            TranslationSurface.OtherMenus => Text.SurfaceOtherMenus,
            TranslationSurface.Guides => Text.SurfaceGuides,
            TranslationSurface.Duties => Text.SurfaceDutyNames,
            TranslationSurface.DutyDescriptions => Text.SurfaceDutyDescriptions,
            TranslationSurface.DutyExtraDetails => Text.SurfaceDutyExtraDetails,
            TranslationSurface.Achievements => Text.SurfaceAchievements,
            TranslationSurface.ChatLog => Text.SurfaceChatLog,
            TranslationSurface.CombatAndLinkedChatLog => Text.SurfaceCombatAndLinkedChatLog,
            TranslationSurface.Social => Text.SurfaceSocial,
            TranslationSurface.Housing => Text.SurfaceHousing,
            TranslationSurface.Portraits => Text.SurfacePortraits,
            TranslationSurface.GoldSaucer => Text.SurfaceGoldSaucer,
            TranslationSurface.Others => Text.SurfaceOthers,
            _ => surface.ToString(),
        };

    private void DrawSurfaceMode(
        SurfaceDescriptor descriptor,
        SurfaceGroup group,
        DisplayMode? forcedDisplay = null,
        string? forcedLabel = null)
    {
        var surface = descriptor.Surface;
        var preference = _configuration.SurfaceSettingsFor(surface);
        var displayed = forcedDisplay ?? EffectiveUiMode(surface);
        var previewLabel = forcedLabel ?? ModeLabel(displayed);

        if (!ImGui.BeginCombo($"###{surface}Mode", previewLabel))
            return;

        foreach (var mode in descriptor.AvailableModes())
        {
            if (!ImGui.Selectable(ModeLabel(mode), displayed == mode))
                continue;

            preference.Mode = mode;
            if (mode == DisplayMode.NativePage && !_configuration.NativeUiEnabled)
                _configuration.NativeUiEnabled = true;
            if (group != SurfaceGroup.None)
                _groupUiState.OnChildModeChanged(group);
            _applySettings();
        }

        ImGui.EndCombo();
    }

    private string ModeLabel(DisplayMode mode)
        => mode switch
        {
            DisplayMode.Off => Text.ModeOff,
            DisplayMode.NativePage => Text.ModeNativePage,
            DisplayMode.InGameText => Text.ModeNative,
            _ => Text.ModeOverlay,
        };
}
