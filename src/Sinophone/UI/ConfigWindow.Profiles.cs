using Sinophone.Display;

namespace Sinophone.UI;

public sealed partial class ConfigWindow
{
    private void DrawPresetsBar()
    {
        var text = Text;
        ImGui.TextDisabled(text.PresetsHint);
        ImGui.Spacing();

        var active = GetCachedActivePreset();

        if (ImGui.BeginTable("###presetsGrid", 4, ImGuiTableFlags.SizingStretchSame))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            PresetButton(text.PresetPluginSafe, text.PresetPluginSafeHint, ComponentPreset.PluginSafe, active);
            ImGui.TableNextColumn();
            PresetButton(text.PresetStoryOnly, text.PresetStoryOnlyHint, ComponentPreset.StoryOnly, active);
            ImGui.TableNextColumn();
            PresetButton(text.PresetFullChinese, text.PresetFullChineseHint, ComponentPreset.FullChinese, active);
            ImGui.TableNextColumn();
            PresetButton(text.PresetOverlayOnly, text.PresetOverlayOnlyHint, ComponentPreset.OverlayOnly, active);

            ImGui.EndTable();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        DrawCustomProfilesSection();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        DrawProfileTransferRow();
    }

    private void PresetButton(string label, string hint, ComponentPreset preset, ComponentPreset? active)
    {
        var isActive = active == preset;
        ImGui.PushID(PresetIds[(int)preset]);
        var clicked = isActive
            ? UiTheme.DrawAccentButton(label, new Vector2(-1f, 0f))
            : ImGui.Button(label, new Vector2(-1f, 0f));
        ImGui.PopID();

        if (clicked)
        {
            ComponentPresets.Apply(_configuration, preset);
            _groupUiState.OnBulkChange(_configuration, _effectiveUiMode);
            _profileStatusMessage = null;
            ApplySettingsAndInvalidate();
        }

        if (ImGui.IsItemHovered())
            UiTheme.DrawWrappedTooltip(hint, 360f);
    }

    private void DrawCustomProfilesSection()
    {
        var text = Text;
        ImGui.TextColored(SectionColor, text.CustomProfilesHeader);
        ImGui.Spacing();

        var activeSlot = GetCachedActiveCustomSlot();
        var openRenamePopup = false;

        if (ImGui.BeginTable("###customProfilesGrid", ComponentProfiles.SlotCount, ImGuiTableFlags.SizingStretchSame))
        {
            var iconButtonWidth = ImGui.GetFrameHeight();
            var itemSpacingX = ImGui.GetStyle().ItemSpacing.X;
            var minSaveWidth = 44f * ImGuiHelpers.GlobalScale;

            ImGui.TableNextRow();
            for (var slot = 0; slot < ComponentProfiles.SlotCount; slot++)
            {
                ImGui.TableNextColumn();
                ImGui.PushID(CustomSlotIds[slot]);

                var saved = ComponentProfiles.FindSlot(_configuration, slot);
                var label = CustomSlotDisplayName(text, slot, saved);
                var isActive = saved is not null && activeSlot == slot;

                // Top button: load saved profile (disabled while empty).
                if (saved is null)
                {
                    ImGui.BeginDisabled();
                    ImGui.PushID("load");
                    ImGui.Button(label, new Vector2(-1f, 0f));
                    ImGui.PopID();
                    ImGui.EndDisabled();

                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        UiTheme.DrawWrappedTooltip(text.CustomProfileEmptyHint, 320f);
                }
                else
                {
                    ImGui.PushID("load");
                    var loadClicked = isActive
                        ? UiTheme.DrawAccentButton(label, new Vector2(-1f, 0f))
                        : ImGui.Button(label, new Vector2(-1f, 0f));
                    ImGui.PopID();

                    if (loadClicked && ComponentProfiles.TryLoadSlot(_configuration, slot))
                    {
                        _groupUiState.OnBulkChange(_configuration, _effectiveUiMode);
                        _profileStatusMessage = string.Format(text.CustomProfileLoadedStatus, label);
                        _profileStatusIsError = false;
                        ApplySettingsAndInvalidate();
                    }

                    if (ImGui.IsItemHovered())
                    {
                        var summary = ComponentProfiles.SummarizeModes(saved);
                        UiTheme.DrawWrappedTooltip(
                            string.Format(
                                text.CustomProfileLoadHint,
                                summary.NativePage,
                                summary.InGameText,
                                summary.Overlay,
                                summary.Off),
                            360f);
                    }
                }

                // Bottom row: Save + Rename + Clear.
                var saveWidth = Math.Max(minSaveWidth, ImGui.GetContentRegionAvail().X - iconButtonWidth * 2f - itemSpacingX * 2f);
                ImGui.PushID("save");
                var saveClicked = ImGui.Button(text.CustomProfileSave, new Vector2(saveWidth, 0f));
                ImGui.PopID();
                if (saveClicked)
                {
                    var updated = ComponentProfiles.SaveSlot(_configuration, slot);
                    var updatedLabel = CustomSlotDisplayName(text, slot, updated);
                    _profileStatusMessage = string.Format(text.CustomProfileSavedStatus, updatedLabel);
                    _profileStatusIsError = false;
                    ApplySettingsAndInvalidate();
                }

                if (ImGui.IsItemHovered())
                    UiTheme.DrawWrappedTooltip(saved is null ? text.CustomProfileSaveHint : text.CustomProfileOverwriteHint, 300f);

                ImGui.SameLine();
                ImGui.BeginDisabled(saved is null);
                bool renameClicked;
                using (_fontManager.IconFixedHandle.Push())
                {
                    ImGui.PushID("rename");
                    renameClicked = ImGui.Button(PenIcon, new Vector2(iconButtonWidth, 0f));
                    ImGui.PopID();
                }

                if (renameClicked && saved is not null)
                {
                    _renamingProfileSlot = slot;
                    _renameProfileBuffer = saved.Name;
                    openRenamePopup = true;
                }

                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    UiTheme.DrawWrappedTooltip(text.CustomProfileRename, 240f);

                ImGui.SameLine();
                bool clearClicked;
                using (_fontManager.IconFixedHandle.Push())
                {
                    ImGui.PushID("clear");
                    clearClicked = ImGui.Button(TrashIcon, new Vector2(iconButtonWidth, 0f));
                    ImGui.PopID();
                }

                if (clearClicked && ComponentProfiles.ClearSlot(_configuration, slot))
                {
                    _profileStatusMessage = string.Format(text.CustomProfileClearedStatus, label);
                    _profileStatusIsError = false;
                    ApplySettingsAndInvalidate();
                }

                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    UiTheme.DrawWrappedTooltip(text.CustomProfileClear, 240f);

                ImGui.EndDisabled();
                ImGui.PopID();
            }

            ImGui.EndTable();
        }

        if (openRenamePopup)
            ImGui.OpenPopup(RenameProfilePopupId);

        DrawRenameProfilePopup();
    }

    private void DrawRenameProfilePopup()
    {
        if (!ImGui.BeginPopup(RenameProfilePopupId))
            return;

        var text = Text;
        ImGui.TextUnformatted(text.CustomProfileRename);
        ImGui.SetNextItemWidth(240f * ImGuiHelpers.GlobalScale);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        var submitted = ImGui.InputTextWithHint(
            "###renameProfileInput",
            text.CustomProfileRenamePlaceholder,
            ref _renameProfileBuffer,
            ComponentProfiles.MaxProfileNameLength * 4,
            ImGuiInputTextFlags.EnterReturnsTrue);

        ImGui.PushID("renameApply");
        var applyClicked = UiTheme.DrawAccentButton(text.CustomProfileRenameApply);
        ImGui.PopID();
        if (submitted || applyClicked)
        {
            if (_renamingProfileSlot >= 0 && ComponentProfiles.RenameSlot(_configuration, _renamingProfileSlot, _renameProfileBuffer))
                ApplySettingsAndInvalidate();

            _renamingProfileSlot = -1;
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        ImGui.PushID("renameCancel");
        var cancelClicked = ImGui.Button(text.CustomProfileRenameCancel);
        ImGui.PopID();
        if (cancelClicked)
        {
            _renamingProfileSlot = -1;
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private void DrawProfileTransferRow()
    {
        var text = Text;

        ImGui.PushID("exportProfiles");
        var exportClicked = ImGui.Button(text.ProfileExportButton);
        ImGui.PopID();
        if (exportClicked)
        {
            _fileDialog.SaveFileDialog(
                text.ProfileExportDialogTitle,
                ".json",
                "sinophone-settings",
                ".json",
                (ok, path) =>
                {
                    if (_disposed || !ok || string.IsNullOrWhiteSpace(path))
                        return;

                    var result = ComponentProfiles.ExportToFile(path, _configuration);
                    SetProfileTransferFeedback(result, isImport: false);
                });
        }

        if (ImGui.IsItemHovered())
            UiTheme.DrawWrappedTooltip(text.ProfileExportHint, 360f);

        ImGui.SameLine();
        ImGui.PushID("importProfiles");
        var importClicked = ImGui.Button(text.ProfileImportButton);
        ImGui.PopID();
        if (importClicked)
        {
            _fileDialog.OpenFileDialog(
                text.ProfileImportDialogTitle,
                ".json",
                (ok, path) =>
                {
                    if (_disposed || !ok || string.IsNullOrWhiteSpace(path))
                        return;

                    var result = ComponentProfiles.ImportFromFile(path, _configuration);
                    if (result.Success)
                    {
                        _groupUiState.OnBulkChange(_configuration, _effectiveUiMode);
                        ApplySettingsAndInvalidate();
                    }

                    SetProfileTransferFeedback(result, isImport: true);
                });
        }

        if (ImGui.IsItemHovered())
            UiTheme.DrawWrappedTooltip(text.ProfileImportHint, 360f);

        if (!string.IsNullOrEmpty(_profileStatusMessage))
        {
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Text, _profileStatusIsError ? ErrorColor : ActiveGreenColor);
            ImGui.TextWrapped(_profileStatusMessage);
            ImGui.PopStyleColor();
        }
    }

    private void SetProfileTransferFeedback(ProfileTransferResult result, bool isImport)
    {
        var text = Text;
        if (result.Success)
        {
            _profileStatusIsError = false;
            _profileStatusMessage = isImport
                ? string.Format(text.ProfileImportSuccess, result.Detail ?? string.Empty, result.ImportedCustomSlotCount)
                : string.Format(text.ProfileExportSuccess, result.Detail ?? string.Empty);
            return;
        }

        _profileStatusIsError = true;
        var reason = result.Error switch
        {
            ProfileTransferError.FileNotFound => text.ProfileErrorFileNotFound,
            ProfileTransferError.FileTooLarge => text.ProfileErrorFileTooLarge,
            ProfileTransferError.UnsupportedVersion => string.Format(text.ProfileErrorUnsupportedVersion, result.Detail ?? "?"),
            ProfileTransferError.EmptyFile or ProfileTransferError.InvalidJson or ProfileTransferError.InvalidFormat
                => text.ProfileErrorInvalidFile,
            _ => result.Detail ?? text.ProfileErrorInvalidFile,
        };
        _profileStatusMessage = string.Format(text.ProfileTransferFailed, reason);
    }

    private static string CustomSlotDisplayName(InterfaceStrings text, int slot, CustomComponentProfile? saved)
        => !string.IsNullOrWhiteSpace(saved?.Name)
            ? saved.Name
            : string.Format(text.CustomProfileSlotDefault, slot + 1);

    private void DrawQuickToggleToolbar()
    {
        var text = Text;
        var scale = ImGuiHelpers.GlobalScale;
        Checkbox(text.QuickToggleEnable, _configuration.ShowQuickToggleButton,
            v => _configuration.ShowQuickToggleButton = v);
        HelpMarker(text.QuickToggleEnableHint);

        ImGui.SameLine(0f, 16f * scale);
        ImGui.BeginDisabled(!_configuration.ShowQuickToggleButton);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(text.QuickTogglePositionLabel);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(150f * scale);
        if (ImGui.BeginCombo("##quickToggleCorner", QuickToggleCornerLabel(_configuration.QuickTogglePosition)))
        {
            foreach (var corner in QuickToggleCornerOptions)
            {
                var selected = _configuration.QuickTogglePosition == corner;
                if (ImGui.Selectable(QuickToggleCornerLabel(corner), selected) && !selected)
                {
                    _configuration.QuickTogglePosition = corner;
                    ApplySettingsAndInvalidate();
                }
            }

            ImGui.EndCombo();
        }

        ImGui.EndDisabled();

        if (QuickToggleRuntime.State.AnyPaused)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(
                WarningColor,
                GetCachedQuickTogglePausedText(text.QuickTogglePausedCount, QuickToggleRuntime.State.PausedCount));
            ImGui.SameLine();
            ImGui.PushID("quickToggleResumeAll");
            if (ImGui.SmallButton(text.QuickToggleResumeAll))
                _resumeAllQuickToggles();
            ImGui.PopID();
        }
    }
}
