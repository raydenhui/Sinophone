using Action = System.Action;
using Dalamud.Utility;
using Sinophone.Display;

namespace Sinophone.UI;

public sealed partial class ConfigWindow
{
    private static readonly DisplayMode[] PageStoryModes =
        [DisplayMode.Off, DisplayMode.Auto, DisplayMode.NativePage, DisplayMode.InGameText, DisplayMode.Overlay];

    private static readonly DisplayMode[] SubtitleModes =
        [DisplayMode.Off, DisplayMode.Auto, DisplayMode.InGameText, DisplayMode.Overlay];

    private static readonly DisplayMode[] PageOrTextModes =
        [DisplayMode.Off, DisplayMode.Auto, DisplayMode.NativePage, DisplayMode.InGameText];

    private static readonly DisplayMode[] PageOnlyModes =
        [DisplayMode.Off, DisplayMode.Auto, DisplayMode.NativePage];

    private void DrawComponentsTab()
    {
        if (_nativePageService.RestartPending)
        {
            ImGui.TextColored(ErrorColor, Text.NativeRestart);
            ImGui.Separator();
        }

        DrawStoryPolicy();

        if (!ImGui.BeginTabBar("SinophoneComponentTabs"))
            return;

        var text = Text;

        if (ImGui.BeginTabItem($"{text.TabTalk}###ComponentTalk"))
        {
            DrawTalkComponentTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabSubtitles}###ComponentSubtitles"))
        {
            DrawSubtitleComponentTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabChatBubbles}###ComponentChatBubbles"))
        {
            DrawChatBubbleComponentTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabBattleTalk}###ComponentBattleTalk"))
        {
            DrawBattleTalkComponentTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabSelection}###ComponentSelection"))
        {
            DrawSelectionComponentTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabNames}###ComponentNames"))
        {
            DrawNamesComponentTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabOtherSurfaces}###ComponentOther"))
        {
            DrawOtherSurfacesTab();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawStoryPolicy()
    {
        var text = Text;

        Section(text.SectionStoryPages);
        if (ImGui.BeginCombo("###storyPages", StoryPageLabel(_configuration.StoryPages)))
        {
            StoryPageChoice(text.StoryPagesAuto, StoryPagePolicy.Auto);
            StoryPageChoice(text.StoryPagesAll, StoryPagePolicy.All);
            StoryPageChoice(text.StoryPagesNone, StoryPagePolicy.None);
            ImGui.EndCombo();
        }

        ImGui.TextDisabled(text.StoryPagesHint);

        Checkbox(text.PageSensitiveSheets, _configuration.PageSensitiveSheets,
            value =>
            {
                _configuration.PageSensitiveSheets = value;
                _applySettings();
            });
        ImGui.TextDisabled(text.PageSensitiveSheetsHint);

        Checkbox(text.PageAllSheets, _configuration.PageAllSheets,
            value =>
            {
                _configuration.PageAllSheets = value;
                if (value && !_configuration.NativeUiEnabled)
                    _configuration.NativeUiEnabled = true;
                _applySettings();
            });
        ImGui.TextDisabled(text.PageAllSheetsHint);
        ImGui.Separator();
    }

    private void StoryPageChoice(string label, StoryPagePolicy policy)
    {
        if (!ImGui.Selectable(label, _configuration.StoryPages == policy))
            return;

        _configuration.StoryPages = policy;
        _applySettings();
    }

    private string StoryPageLabel(StoryPagePolicy policy)
        => policy switch
        {
            StoryPagePolicy.All => Text.StoryPagesAll,
            StoryPagePolicy.None => Text.StoryPagesNone,
            _ => Text.StoryPagesAuto,
        };

    private void DrawTalkComponentTab()
    {
        var text = Text;
        var preference = _configuration.SurfaceSettingsFor(TranslationSurface.Talk);

        DrawSurfaceMode(TranslationSurface.Talk, PageStoryModes);
        var mode = preference.Mode;

        if (mode is DisplayMode.InGameText or DisplayMode.NativePage)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, WarningColor);
            ImGui.TextWrapped(text.TalkNativeWarning);
            ImGui.PopStyleColor();

            if (ImGui.Selectable($"{text.OpenFontGuide}###talkFontGuide"))
                Util.OpenLink(FontSetupUrl);

            ImGui.TextDisabled(FontSetupUrl);
            ImGui.TextDisabled(text.GameFontInGeneral);
        }

        Section(text.SectionDisplay);
        Checkbox(text.ShowSpeakerName, _configuration.ShowSpeakerName,
            value => _configuration.ShowSpeakerName = value);
        ImGui.TextDisabled(text.ShowSpeakerNameHint);

        Checkbox(text.HideWhenNoTranslation, _configuration.HideWhenNoTranslation,
            value => _configuration.HideWhenNoTranslation = value);
        ImGui.TextDisabled(text.HideWhenNoTranslationHint);

        if (mode == DisplayMode.InGameText)
        {
            Section(text.SectionOtherReaders);
            ImGui.TextDisabled(text.OtherReadersHint);

            if (ImGui.RadioButton($"{text.ShareOriginal}###shareEnglish",
                    !_configuration.NativeTextSharesTranslation))
            {
                _configuration.NativeTextSharesTranslation = false;
                _applySettings();
            }

            ImGui.SameLine();
            if (ImGui.RadioButton($"{text.ShareTranslation}###shareChinese",
                    _configuration.NativeTextSharesTranslation))
            {
                _configuration.NativeTextSharesTranslation = true;
                _applySettings();
            }
        }

        if (mode is DisplayMode.NativePage or DisplayMode.InGameText)
            return;

        Section(text.SectionOverlayPosition);
        Checkbox(text.LockOverlay, _configuration.LockOverlay,
            value => _configuration.LockOverlay = value);
        Checkbox(text.Clickthrough, _configuration.Clickthrough,
            value => _configuration.Clickthrough = value);
        SliderFloat($"{text.OverlayWidth}###talkWidth", _configuration.OverlayWidth, 280f, 1200f, "%.0f",
            value => _configuration.OverlayWidth = value);
        SliderFloat($"{text.OverlayOffsetX}###overlayOffsetX", _configuration.OverlayOffsetX,
            -1000f, 1000f, "%.0f px", value => _configuration.OverlayOffsetX = value);
        SliderFloat($"{text.OffsetFromBottom}###offsetFromBottom", _configuration.OffsetFromBottom,
            20f, 520f, "%.0f", value => _configuration.OffsetFromBottom = value);
        Checkbox(text.AnchorOverlayBottom, _configuration.AnchorOverlayBottom,
            value => _configuration.AnchorOverlayBottom = value);

        ImGui.Spacing();
        if (ImGui.Button(text.PreviewOverlay))
            _showPreview(false);

        ImGui.SameLine();
        if (ImGui.Button(text.ResetTalkLayout))
            ResetTalkLayout();

        Section(text.SectionAppearance);
        Checkbox(text.UseDefaultAppearance, _configuration.TalkUseGlobalAppearance,
            value => _configuration.TalkUseGlobalAppearance = value);

        if (_configuration.TalkUseGlobalAppearance)
        {
            ImGui.TextDisabled(text.FollowingDefaults);
        }
        else
        {
            ColorEdit($"{text.ColorSpeakerName}###talkSpeakerColor", _configuration.TalkSpeakerNameColor,
                value => _configuration.TalkSpeakerNameColor = value);
            ColorEdit($"{text.ColorTranslatedText}###talkTranslatedColor",
                _configuration.TalkTranslatedTextColor,
                value => _configuration.TalkTranslatedTextColor = value);
            ColorEdit($"{text.ColorUntranslatedFallback}###talkOriginalColor",
                _configuration.TalkOriginalTextColor,
                value => _configuration.TalkOriginalTextColor = value);
            SliderFloat($"{text.BackgroundOpacity}###talkOpacity", _configuration.TalkOverlayOpacity,
                0f, 1f, "%.2f", value => _configuration.TalkOverlayOpacity = value);
        }
    }

    private void DrawChatBubbleComponentTab()
    {
        var text = Text;
        DrawSurfaceMode(TranslationSurface.ChatBubbles, PageOrTextModes);

        ImGui.TextDisabled(text.BubbleHint);

        ImGui.PushStyleColor(ImGuiCol.Text, WarningColor);
        ImGui.TextWrapped(text.BubbleWarning);
        ImGui.PopStyleColor();

        if (ImGui.Selectable($"{text.OpenFontGuide}###bubbleFontGuide"))
            Util.OpenLink(FontSetupUrl);
    }

    private void DrawBattleTalkComponentTab()
    {
        var text = Text;
        DrawSurfaceMode(TranslationSurface.BattleTalk, PageOrTextModes);

        ImGui.TextDisabled(text.BattleTalkHint);

        ImGui.PushStyleColor(ImGuiCol.Text, WarningColor);
        ImGui.TextWrapped(text.BattleTalkWarning);
        ImGui.PopStyleColor();

        if (ImGui.Selectable($"{text.OpenFontGuide}###battleTalkFontGuide"))
            Util.OpenLink(FontSetupUrl);
    }

    private void DrawSubtitleComponentTab()
    {
        var text = Text;
        var preference = _configuration.SurfaceSettingsFor(TranslationSurface.Subtitle);
        DrawSurfaceMode(TranslationSurface.Subtitle, SubtitleModes);

        ImGui.TextDisabled(text.SubtitleHint);

        if (preference.Mode == DisplayMode.InGameText)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, WarningColor);
            ImGui.TextWrapped(text.TalkNativeWarning);
            ImGui.PopStyleColor();

            if (ImGui.Selectable($"{text.OpenFontGuide}###subtitleFontGuide"))
                Util.OpenLink(FontSetupUrl);

            ImGui.TextDisabled(FontSetupUrl);
            ImGui.TextDisabled(text.GameFontInGeneral);
            return;
        }

        if (preference.Mode == DisplayMode.Off)
            return;

        Section(text.SectionOverlayPosition);
        SliderFloat($"{text.OverlayWidth}###subtitleWidth", _configuration.SubtitleOverlayWidth, 280f, 1200f, "%.0f",
            value => _configuration.SubtitleOverlayWidth = value);
        SliderFloat($"{text.OverlayOffsetX}###subtitleOffsetX", _configuration.SubtitleOverlayOffsetX,
            -1000f, 1000f, "%.0f px", value => _configuration.SubtitleOverlayOffsetX = value);
        SliderFloat($"{text.OffsetFromBottom}###subtitleOffsetFromBottom", _configuration.SubtitleOffsetFromBottom,
            20f, 520f, "%.0f", value => _configuration.SubtitleOffsetFromBottom = value);

        ImGui.Spacing();
        if (ImGui.Button($"{text.PreviewOverlay}###subtitlePreviewOverlay"))
            _showPreview(true);

        ImGui.SameLine();
        if (ImGui.Button(text.ResetSubtitleLayout))
            ResetSubtitleLayout();
    }

    private void DrawSelectionComponentTab()
    {
        var text = Text;
        var preference = _configuration.SurfaceSettingsFor(TranslationSurface.Selection);
        DrawSurfaceMode(TranslationSurface.Selection, PageOrTextModes);

        ImGui.PushStyleColor(ImGuiCol.Text, WarningColor);
        ImGui.TextWrapped(text.SelectionWarning);
        ImGui.PopStyleColor();

        if (ImGui.Selectable($"{text.OpenFontGuide}###selectionFontGuide"))
            Util.OpenLink(FontSetupUrl);

        ImGui.TextDisabled(FontSetupUrl);
        ImGui.Spacing();
        ImGui.TextDisabled(text.SelectionHint);

        if (preference.Mode == DisplayMode.Off)
            return;

        Section(text.SectionOtherReaders);
        ImGui.TextDisabled(text.OtherReadersHint);

        if (ImGui.RadioButton($"{text.ShareOriginal}###selectionShareEnglish",
                !_configuration.SelectionSharesTranslation))
        {
            _configuration.SelectionSharesTranslation = false;
            _applySettings();
        }

        ImGui.SameLine();
        if (ImGui.RadioButton($"{text.ShareTranslation}###selectionShareChinese",
                _configuration.SelectionSharesTranslation))
        {
            _configuration.SelectionSharesTranslation = true;
            _applySettings();
        }

        if (ImGui.CollapsingHeader($"{text.SelectionAdvanced}###selectionAdvanced"))
        {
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
    }

    private void DrawNamesComponentTab()
    {
        var text = Text;

        ImGui.TextDisabled(text.NamesHint);

        if (ImGui.BeginTable("###nameSurfaces", 3,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn(text.SectionMode, ImGuiTableColumnFlags.WidthFixed, 190f);
            ImGui.TableSetupColumn(text.ShowEnglishColumn, ImGuiTableColumnFlags.WidthFixed, 110f);
            ImGui.TableHeadersRow();

            foreach (var descriptor in SurfaceRegistry.NameSurfaces)
            {
                var preference = _configuration.SurfaceSettingsFor(descriptor.Surface);

                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(NameSurfaceLabel(descriptor.Surface));

                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(-1f);
                DrawSurfaceMode(descriptor.Surface, NameSurfaceModes(descriptor.Surface));

                ImGui.TableNextColumn();
                Checkbox($"###{descriptor.Surface}ShowEnglish", preference.ShowEnglish,
                    value => preference.ShowEnglish = value);
            }

            ImGui.EndTable();
        }

        ImGui.TextDisabled(text.BilingualHint);

        var nameplateMode = _configuration.SurfaceSettingsFor(TranslationSurface.Nameplates).Mode;
        if (nameplateMode == DisplayMode.InGameText)
            ImGui.TextDisabled(text.NameplateHint);

        var itemMode = _configuration.SurfaceSettingsFor(TranslationSurface.Items).Mode;
        if (itemMode == DisplayMode.InGameText)
            ImGui.TextDisabled(text.ItemNativeFallback);

        var usesNative = SurfaceRegistry.NameSurfaces.Any(descriptor =>
            _configuration.SurfaceSettingsFor(descriptor.Surface).Mode
                is DisplayMode.NativePage or DisplayMode.InGameText);

        if (usesNative)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, WarningColor);
            ImGui.TextWrapped(text.NamesNativeWarning);
            ImGui.PopStyleColor();

            if (ImGui.Selectable($"{text.OpenFontGuide}###namesFontGuide"))
                Util.OpenLink(FontSetupUrl);

            ImGui.TextDisabled(FontSetupUrl);
        }

        if (itemMode == DisplayMode.Overlay)
            DrawItemNameOverlayAppearance();
    }

    private static IReadOnlyList<DisplayMode> NameSurfaceModes(TranslationSurface surface)
        => surface switch
        {
            TranslationSurface.Items => PageStoryModes,
            TranslationSurface.Nameplates => PageOrTextModes,
            _ => PageOnlyModes,
        };

    private string NameSurfaceLabel(TranslationSurface surface)
        => surface switch
        {
            TranslationSurface.Nameplates => Text.TabNameplates,
            TranslationSurface.Items => Text.TabItemName,
            TranslationSurface.Actions => Text.NativeActions,
            TranslationSurface.Map => Text.NativeMap,
            _ => surface.ToString(),
        };

    private void DrawItemNameOverlayAppearance()
    {
        var text = Text;

        Section(text.SectionAppearance);
        ImGui.TextDisabled(text.ItemOverlayHint);
        Checkbox(text.UseDefaultAppearance, _configuration.ItemNameUseGlobalAppearance,
            value => _configuration.ItemNameUseGlobalAppearance = value);

        if (_configuration.ItemNameUseGlobalAppearance)
        {
            ImGui.TextDisabled(text.FollowingDefaults);
            return;
        }

        ColorEdit($"{text.ColorTranslatedName}###itemNameColor", _configuration.ItemNameColor,
            value => _configuration.ItemNameColor = value);
        ColorEdit($"{text.ColorEnglishName}###itemNameOriginalColor", _configuration.ItemNameOriginalColor,
            value => _configuration.ItemNameOriginalColor = value);
        SliderFloat($"{text.BackgroundOpacity}###itemNameOpacity", _configuration.ItemNameOpacity,
            0f, 1f, "%.2f", value => _configuration.ItemNameOpacity = value);
    }

    private void DrawOtherSurfacesTab()
    {
        var text = Text;

        ImGui.TextDisabled(text.OtherSurfacesHint);

        Section(text.NativeMenus);
        DrawSurfaceMode(TranslationSurface.Menus, PageOnlyModes);
    }

    private void DrawSurfaceMode(TranslationSurface surface, IReadOnlyList<DisplayMode> modes)
    {
        var preference = _configuration.SurfaceSettingsFor(surface);
        if (!modes.Contains(preference.Mode))
            preference.Mode = DisplayMode.Auto;

        if (!ImGui.BeginCombo($"###{surface}Mode", ModeLabel(preference.Mode)))
            return;

        foreach (var mode in modes)
        {
            if (!ImGui.Selectable(ModeLabel(mode), preference.Mode == mode))
                continue;

            preference.Mode = mode;
            _applySettings();
        }

        ImGui.EndCombo();
    }

    private string ModeLabel(DisplayMode mode)
        => mode switch
        {
            DisplayMode.Off => Text.ModeOff,
            DisplayMode.Auto => Text.ModeAuto,
            DisplayMode.NativePage => Text.ModeNativePage,
            DisplayMode.InGameText => Text.ModeNative,
            _ => Text.ModeOverlay,
        };
}
