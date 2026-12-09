using Sinophone.Display;

namespace Sinophone.UI;

public sealed partial class ConfigWindow
{
    private static readonly DisplayMode[] PageStoryModes =
        [DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay];

    private static readonly DisplayMode[] PageOrTextModes =
        [DisplayMode.Off, DisplayMode.NativePage, DisplayMode.InGameText];

    private static readonly DisplayMode[] PageOnlyModes =
        [DisplayMode.Off, DisplayMode.NativePage];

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

        if (!ImGui.BeginTable("###componentsTable", 3,
                ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            return;
        }

        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn(text.SectionMode, ImGuiTableColumnFlags.WidthFixed, modeColumnWidth);
        ImGui.TableSetupColumn(text.ShowEnglishColumn, ImGuiTableColumnFlags.WidthFixed, showEnglishColumnWidth);
        ImGui.TableHeadersRow();

        var categoryHeaderColor = ImGui.GetColorU32(new Vector4(0.20f, 0.22f, 0.27f, 0.55f));

        foreach (var category in OrderedCategories)
        {
            var descriptors = SurfaceRegistry.InCategory(category);
            var hasBulkShowEnglish = descriptors.Count(static d => d.SupportsShowEnglish) > 1;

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
                var applicable = descriptors
                    .Where(d => ComponentPresets.CanShowEnglish(_configuration, d.Surface))
                    .ToArray();
                var anyApplicable = applicable.Length > 0;
                var allShowEnglish = anyApplicable
                                     && applicable.All(d => _configuration.SurfaceSettingsFor(d.Surface).ShowEnglish);
                ImGui.BeginDisabled(!anyApplicable);
                Checkbox($"###{category}AllShowEnglish", allShowEnglish, value =>
                {
                    foreach (var descriptor in applicable)
                        _configuration.SurfaceSettingsFor(descriptor.Surface).ShowEnglish = value;
                });
                ImGui.EndDisabled();
            }

            foreach (var descriptor in descriptors)
            {
                var surface = descriptor.Surface;
                var preference = _configuration.SurfaceSettingsFor(surface);
                var overriddenByAllSheets = _configuration.PageAllSheets && descriptor.SupportsPage;

                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.Indent(14f);
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(SurfaceLabel(surface));
                ImGui.Unindent(14f);

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(-1f);
                ImGui.BeginDisabled(overriddenByAllSheets);
                DrawSurfaceMode(surface, ModesFor(surface), overriddenByAllSheets ? DisplayMode.NativePage : null);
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
                        ImGui.SetTooltip(text.ShowSpeakerNameHint);
                    }
                }
            }
        }

        ImGui.EndTable();
    }

    private void DrawCategoryMode(SurfaceCategory category)
    {
        var current = ComponentPresets.GetCategoryMode(_configuration, category, EffectiveUiMode);
        var label = current is { } mode ? ModeLabel(mode) : Text.ModeMixed;

        if (!ImGui.BeginCombo($"###{category}BulkMode", label))
            return;

        foreach (var option in ComponentPresets.AvailableModesForCategory(category))
        {
            if (!ImGui.Selectable(ModeLabel(option), current == option))
                continue;

            ComponentPresets.SetCategoryMode(_configuration, category, option);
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
    {
        var descriptor = SurfaceRegistry.For(surface);
        if (_configuration.PageAllSheets && descriptor.SupportsPage)
            return DisplayMode.NativePage;

        var mode = _configuration.SurfaceSettingsFor(surface).Mode;
        if (mode != DisplayMode.Auto)
            return mode;

        if (descriptor.SupportsPage && _configuration.NativeUiEnabled)
            return DisplayMode.NativePage;
        if (descriptor.SupportsInGameText)
            return DisplayMode.InGameText;
        if (descriptor.SupportsOverlay)
            return DisplayMode.Overlay;
        return DisplayMode.Off;
    }

    private static IReadOnlyList<DisplayMode> ModesFor(TranslationSurface surface)
        => surface switch
        {
            TranslationSurface.Talk => PageStoryModes,
            TranslationSurface.Subtitle => PageStoryModes,
            TranslationSurface.ChatBubbles => PageOrTextModes,
            TranslationSurface.BattleTalk => PageOrTextModes,
            TranslationSurface.Selection => PageOrTextModes,
            TranslationSurface.Nameplates => PageOrTextModes,
            TranslationSurface.Items => PageStoryModes,
            TranslationSurface.Actions => PageOrTextModes,
            TranslationSurface.ActionDescriptions => PageOrTextModes,
            TranslationSurface.Map => PageOrTextModes,
            _ => PageOnlyModes,
        };

    private string CategoryLabel(SurfaceCategory category)
        => category switch
        {
            SurfaceCategory.StoryDialogue => Text.CategoryStoryDialogue,
            SurfaceCategory.NamesWorld => Text.CategoryNamesWorld,
            SurfaceCategory.UiSystems => Text.CategoryUiSystems,
            _ => category.ToString(),
        };

    private string SurfaceLabel(TranslationSurface surface)
        => surface switch
        {
            TranslationSurface.Talk => Text.TabTalk,
            TranslationSurface.Subtitle => Text.TabSubtitles,
            TranslationSurface.ChatBubbles => Text.TabChatBubbles,
            TranslationSurface.BattleTalk => Text.TabBattleTalk,
            TranslationSurface.Selection => Text.TabSelection,
            TranslationSurface.Quests => Text.SurfaceQuests,
            TranslationSurface.Nameplates => Text.TabNameplates,
            TranslationSurface.Items => Text.TabItemName,
            TranslationSurface.Actions => Text.NativeActions,
            TranslationSurface.ActionDescriptions => Text.NativeActionDescriptions,
            TranslationSurface.Map => Text.NativeMap,
            TranslationSurface.Menus => Text.NativeMenus,
            TranslationSurface.Duties => Text.SurfaceDuties,
            TranslationSurface.ChatLog => Text.SurfaceChatLog,
            TranslationSurface.Social => Text.SurfaceSocial,
            TranslationSurface.Others => Text.SurfaceOthers,
            _ => surface.ToString(),
        };

    private void DrawSurfaceMode(
        TranslationSurface surface,
        IReadOnlyList<DisplayMode> modes,
        DisplayMode? forcedDisplay = null)
    {
        var preference = _configuration.SurfaceSettingsFor(surface);
        var displayed = forcedDisplay ?? EffectiveUiMode(surface);

        if (!ImGui.BeginCombo($"###{surface}Mode", ModeLabel(displayed)))
            return;

        foreach (var mode in modes)
        {
            if (!ImGui.Selectable(ModeLabel(mode), displayed == mode))
                continue;

            preference.Mode = mode;
            if (mode == DisplayMode.NativePage && !_configuration.NativeUiEnabled)
                _configuration.NativeUiEnabled = true;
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
