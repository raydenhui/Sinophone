using Dalamud.Utility;
using Sinophone.Display;

namespace Sinophone.UI;

public sealed partial class ConfigWindow
{
    private const float LeafTextIndent = 24f;
    private const float ChildTextIndent = 38f;
    private const float ChildGuideLineOffset = 18f;
    private const float StatusDotRadius = 3.5f;
    private const float StatusDotSpacing = 12f;

    private static readonly Vector4 CategoryHeaderBg = new(0.20f, 0.22f, 0.27f, 0.55f);
    private static readonly Vector4 ChildRowBg = new(0.14f, 0.16f, 0.20f, 0.35f);
    private static readonly Vector4 ChildGuideLineColor = new(0.45f, 0.48f, 0.55f, 0.35f);
    private static readonly Vector4 OverlayDotColor = new(0.68f, 0.56f, 0.92f, 1f);

    private static readonly SurfaceCategory[] OrderedCategories =
    [
        SurfaceCategory.StoryDialogue,
        SurfaceCategory.NamesWorld,
        SurfaceCategory.UiSystems,
    ];

    private static readonly string[] CategoryBulkModeIds = BuildEnumIds<SurfaceCategory>("###", "BulkMode");
    private static readonly string[] CategoryShowEnglishIds = BuildEnumIds<SurfaceCategory>("###", "AllShowEnglish");
    private static readonly string[] CategoryQuickToggleIds = BuildEnumIds<SurfaceCategory>("###", "AllQuickToggle");
    private static readonly string[] GroupToggleIds = BuildEnumIds<SurfaceGroup>("###groupToggle_", string.Empty);
    private static readonly string[] GroupModeIds = BuildEnumIds<SurfaceGroup>("###group_", "Mode");
    private static readonly string[] GroupShowEnglishIds = BuildEnumIds<SurfaceGroup>("###group_", "ShowEnglish");
    private static readonly string[] GroupQuickToggleIds = BuildEnumIds<SurfaceGroup>("###group_", "QuickToggle");
    private static readonly string[] SurfaceModeIds = BuildEnumIds<TranslationSurface>("###", "Mode");
    private static readonly string[] SurfaceShowEnglishIds = BuildEnumIds<TranslationSurface>("###", "ShowEnglish");
    private static readonly string[] SurfaceQuickToggleIds = BuildEnumIds<TranslationSurface>("###", "QuickToggle");
    private static readonly string[] PresetIds = BuildEnumIds<ComponentPreset>("preset_", string.Empty);
    private static readonly string[] CustomSlotIds = BuildCustomSlotIds();
    private static readonly string PenIcon = FontAwesomeIcon.Pen.ToIconString();
    private static readonly string TrashIcon = FontAwesomeIcon.Trash.ToIconString();
    private const string RenameProfilePopupId = "###renameCustomProfilePopup";
    private string? _cachedRestartBadgeSource;
    private string _cachedRestartBadgeText = string.Empty;
    private InterfaceStrings? _cachedTalkSubtitleHeaderSource;
    private string _cachedTalkSubtitleHeader = string.Empty;

    private static string[] BuildCustomSlotIds()
    {
        var ids = new string[ComponentProfiles.SlotCount];
        for (var i = 0; i < ids.Length; i++)
            ids[i] = string.Concat("customSlot_", i.ToString());
        return ids;
    }

    private static string[] BuildEnumIds<TEnum>(string prefix, string suffix)
        where TEnum : struct, Enum
    {
        var names = Enum.GetNames<TEnum>();
        var result = new string[names.Length];
        for (var i = 0; i < names.Length; i++)
            result[i] = string.Concat(prefix, names[i], suffix);
        return result;
    }

    private void EnsurePresetCache()
    {
        if (_activePresetCacheValid
            && _cachedPresetEnabled == _configuration.Enabled
            && _cachedPresetPageAllSheets == _configuration.PageAllSheets)
        {
            return;
        }

        _cachedActivePreset = ComponentPresets.DetectActivePreset(_configuration);
        _cachedActiveCustomSlot = ComponentProfiles.DetectActiveSlot(_configuration);
        _cachedPresetEnabled = _configuration.Enabled;
        _cachedPresetPageAllSheets = _configuration.PageAllSheets;
        _activePresetCacheValid = true;
    }

    private ComponentPreset? GetCachedActivePreset()
    {
        EnsurePresetCache();
        return _cachedActivePreset;
    }

    private int? GetCachedActiveCustomSlot()
    {
        EnsurePresetCache();
        return _cachedActiveCustomSlot;
    }

    private string GetCachedTalkSubtitleHeader(InterfaceStrings text)
    {
        if (!ReferenceEquals(text, _cachedTalkSubtitleHeaderSource))
        {
            _cachedTalkSubtitleHeaderSource = text;
            _cachedTalkSubtitleHeader = string.Concat(text.TabTalk, " / ", text.TabSubtitles);
        }

        return _cachedTalkSubtitleHeader;
    }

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
        ImGui.PushID("talkSubtitleOptions");
        var talkOpen = ImGui.CollapsingHeader(GetCachedTalkSubtitleHeader(text));
        ImGui.PopID();
        if (talkOpen)
            DrawTalkAndSubtitleOptions(talkMode, subtitleMode);

        if (selectionMode == DisplayMode.InGameText)
        {
            ImGui.PushID("selectionOptions");
            var selectionOpen = ImGui.CollapsingHeader(text.TabSelection);
            ImGui.PopID();
            if (selectionOpen)
                DrawSelectionOptions();
        }

        if (itemMode == DisplayMode.Overlay
            && !ComponentPresets.IsSupersededInUi(_configuration, TranslationSurface.Items))
        {
            ImGui.PushID("itemOverlayOptions");
            var itemOpen = ImGui.CollapsingHeader(text.TabItemName);
            ImGui.PopID();
            if (itemOpen)
                DrawItemNameOverlayAppearance();
        }
    }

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

    private void DrawComponentsTable()
    {
        var text = Text;
        var scale = ImGuiHelpers.GlobalScale;
        var showQuickToggleColumn = _configuration.ShowQuickToggleButton;
        var columnCount = showQuickToggleColumn ? 4 : 3;
        var modeColumnWidth = (showQuickToggleColumn ? 230f : 250f) * scale;
        var showEnglishColumnWidth = (showQuickToggleColumn ? 80f : 90f) * scale;
        var quickToggleColumnWidth = 80f * scale;

        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(text.ComponentCoverageGuideHint);
        ImGui.SameLine();
        ImGui.PushID("componentsCoverageLink");
        if (ImGui.SmallButton(text.OpenComponentCoverageGuide))
            Util.OpenLink(ComponentCoverageUrl);
        ImGui.PopID();
        ImGui.Spacing();

        DrawQuickToggleToolbar();
        ImGui.Spacing();

        if (!ImGui.BeginTable("###componentsTable", columnCount,
                ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            return;
        }

        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn(text.SectionMode, ImGuiTableColumnFlags.WidthFixed, modeColumnWidth);
        ImGui.TableSetupColumn(text.ShowEnglishColumn, ImGuiTableColumnFlags.WidthFixed, showEnglishColumnWidth);
        if (showQuickToggleColumn)
            ImGui.TableSetupColumn(text.QuickToggleColumn, ImGuiTableColumnFlags.WidthFixed, quickToggleColumnWidth);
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
            var hasBulkQuickToggle = showQuickToggleColumn && CountQuickToggleSupported(descriptors) > 1;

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
                var anyApplicable = ComponentPresets.AnyCanShowEnglish(_configuration, descriptors);
                var allShowEnglish = anyApplicable && ComponentPresets.GetShowEnglish(_configuration, descriptors);

                ImGui.BeginDisabled(!anyApplicable);
                var showEnglish = allShowEnglish;
                if (ImGui.Checkbox(CategoryShowEnglishIds[(int)category], ref showEnglish))
                {
                    ComponentPresets.SetShowEnglish(_configuration, descriptors, showEnglish);
                    ApplySettingsAndInvalidate();
                }

                ImGui.EndDisabled();
            }

            if (showQuickToggleColumn)
            {
                ImGui.TableNextColumn();
                if (hasBulkQuickToggle)
                {
                    var anyApplicable = ComponentPresets.AnyCanShowQuickToggle(_configuration, descriptors);
                    var allQuickToggle = anyApplicable && ComponentPresets.GetShowQuickToggle(_configuration, descriptors);

                    ImGui.BeginDisabled(!anyApplicable);
                    var showQuickToggle = allQuickToggle;
                    if (ImGui.Checkbox(CategoryQuickToggleIds[(int)category], ref showQuickToggle))
                    {
                        ComponentPresets.SetShowQuickToggle(_configuration, descriptors, showQuickToggle);
                        ApplySettingsAndInvalidate();
                    }

                    ImGui.EndDisabled();
                }
            }

            foreach (var item in SurfaceRegistry.DisplayItemsInCategory(category))
            {
                if (item.IsGroup)
                {
                    DrawComponentGroupRows(
                        item.Group,
                        showQuickToggleColumn,
                        childRowBgColor,
                        childGuideColor,
                        cellPaddingY,
                        frameHeight);
                }
                else if (item.Leaf is { } leaf)
                {
                    DrawSurfaceRow(
                        SurfaceRegistry.For(leaf),
                        isChild: false,
                        showQuickToggleColumn,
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
        bool showQuickToggleColumn,
        uint childRowBgColor,
        uint childGuideColor,
        float cellPaddingY,
        float frameHeight)
    {
        var children = SurfaceRegistry.ChildrenOf(group);
        var expanded = _groupUiState.IsExpanded(group, _configuration, _effectiveUiMode);
        var currentMode = ComponentPresets.GetGroupMode(_configuration, group, _effectiveUiMode);
        var allOverriddenByAllSheets = _configuration.PageAllSheets && AllChildrenSupportPage(children);
        var anyPendingRestart = HasAnyPendingRestart(children);

        ImGui.TableNextRow();

        ImGui.TableNextColumn();
        var startPos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.Selectable(
            GroupToggleIds[(int)group],
            false,
            ImGuiSelectableFlags.None,
            new Vector2(0f, frameHeight));
        var rowHovered = ImGui.IsItemHovered();
        var rectMin = ImGui.GetItemRectMin();
        var rectMax = ImGui.GetItemRectMax();
        var nextCursor = ImGui.GetCursorScreenPos();

        var scale = ImGuiHelpers.GlobalScale;
        var chevron = expanded ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight;
        using (_fontManager.IconFixedHandle.Push())
        {
            var iconY = rectMin.Y + (rectMax.Y - rectMin.Y - ImGui.GetTextLineHeight()) * 0.5f;
            ImGui.SetCursorScreenPos(new Vector2(startPos.X + 4f * scale, iconY));
            ImGui.TextColored(MutedTextColor, chevron.ToIconString());
        }

        var groupLabel = GroupLabel(group);
        var labelY = rectMin.Y + (rectMax.Y - rectMin.Y - ImGui.GetTextLineHeight()) * 0.5f;
        var scaledLeafIndent = LeafTextIndent * scale;
        ImGui.SetCursorScreenPos(new Vector2(startPos.X + scaledLeafIndent, labelY));
        ImGui.TextUnformatted(groupLabel);
        if (anyPendingRestart)
        {
            var labelWidth = ImGui.CalcTextSize(groupLabel).X;
            ImGui.SetCursorScreenPos(new Vector2(startPos.X + scaledLeafIndent + labelWidth + 6f * scale, labelY));
            ImGui.TextColored(WarningColor, GetCachedRestartBadgeText(Text.PendingRestartBadge));
        }

        ImGui.SetCursorScreenPos(nextCursor);

        if (anyPendingRestart && rowHovered)
            UiTheme.DrawWrappedTooltip(Text.GroupPendingRestartTooltip, 320f);

        if (clicked)
        {
            _groupUiState.Toggle(group);
            expanded = !expanded;
        }

        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1f);
        var displayedMode = allOverriddenByAllSheets ? DisplayMode.NativePage : currentMode;
        var modeLabel = displayedMode is { } resolvedMode ? ModeLabel(resolvedMode) : Text.ModeMixed;

        ImGui.BeginDisabled(allOverriddenByAllSheets);
        var comboOpen = ImGui.BeginCombo(GroupModeIds[(int)group], modeLabel);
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
                expanded = _groupUiState.IsExpanded(group, _configuration, _effectiveUiMode);
                ApplySettingsAndInvalidate();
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

        ImGui.TableNextColumn();
        if (ComponentPresets.GroupSupportsShowEnglish(group))
        {
            var canShowEnglish = ComponentPresets.GroupCanShowEnglish(_configuration, group, _effectiveUiMode);
            var showEnglish = canShowEnglish && ComponentPresets.GetGroupShowEnglish(_configuration, group, _effectiveUiMode);
            ImGui.BeginDisabled(!canShowEnglish);
            if (ImGui.Checkbox(GroupShowEnglishIds[(int)group], ref showEnglish))
            {
                ComponentPresets.SetGroupShowEnglish(_configuration, group, showEnglish, _effectiveUiMode);
                ApplySettingsAndInvalidate();
            }

            ImGui.EndDisabled();
        }

        if (showQuickToggleColumn)
        {
            ImGui.TableNextColumn();
            if (ComponentPresets.GroupSupportsQuickToggle(group))
            {
                var canQuickToggle = ComponentPresets.GroupCanShowQuickToggle(_configuration, group, _effectiveUiMode);
                var showQuickToggle = canQuickToggle && ComponentPresets.GetGroupShowQuickToggle(_configuration, group, _effectiveUiMode);
                ImGui.BeginDisabled(!canQuickToggle);
                if (ImGui.Checkbox(GroupQuickToggleIds[(int)group], ref showQuickToggle))
                {
                    ComponentPresets.SetGroupShowQuickToggle(_configuration, group, showQuickToggle, _effectiveUiMode);
                    ApplySettingsAndInvalidate();
                }

                ImGui.EndDisabled();
            }
        }

        if (expanded)
        {
            foreach (var child in children)
            {
                DrawSurfaceRow(
                    child,
                    isChild: true,
                    showQuickToggleColumn,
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
        bool showQuickToggleColumn,
        uint childRowBgColor,
        uint childGuideColor,
        float cellPaddingY,
        float frameHeight)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var surface = descriptor.Surface;
        var preference = _configuration.SurfaceSettingsFor(surface);
        var overriddenByAllSheets = _configuration.PageAllSheets && descriptor.SupportsPage;
        var supersededByPage = ComponentPresets.IsSupersededInUi(_configuration, surface);
        var modeDisabled = overriddenByAllSheets || supersededByPage;
        var status = NativeUiPolicy.GetSurfaceStatus(_configuration, surface);

        ImGui.TableNextRow();
        if (isChild)
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg1, childRowBgColor);

        ImGui.TableNextColumn();
        if (isChild)
        {
            var cellStart = ImGui.GetCursorScreenPos();
            var guideX = cellStart.X + ChildGuideLineOffset * scale;
            var lineTop = cellStart.Y - cellPaddingY;
            var lineBottom = cellStart.Y + frameHeight + cellPaddingY;
            ImGui.GetWindowDrawList().AddLine(
                new Vector2(guideX, lineTop),
                new Vector2(guideX, lineBottom),
                childGuideColor,
                MathF.Max(1f, scale));
        }

        var indent = (isChild ? ChildTextIndent : LeafTextIndent) * scale;
        ImGui.Indent(indent);
        ImGui.AlignTextToFramePadding();
        var dotPos = ImGui.GetCursorScreenPos();
        var lineHeight = ImGui.GetTextLineHeight();
        var dotRadius = StatusDotRadius * scale;
        var dotCenter = new Vector2(dotPos.X + dotRadius, dotPos.Y + lineHeight * 0.5f);
        ImGui.GetWindowDrawList().AddCircleFilled(
            dotCenter,
            dotRadius,
            ImGui.GetColorU32(ActiveStatusColor(status)));
        ImGui.Dummy(new Vector2(StatusDotSpacing * scale, lineHeight));
        var dotHovered = ImGui.IsItemHovered();
        ImGui.SameLine(0f, 0f);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(SurfaceLabel(surface));
        var labelHovered = ImGui.IsItemHovered();
        var badgeHovered = false;
        if (status.PendingRestart)
        {
            ImGui.SameLine(0f, 6f * scale);
            ImGui.TextColored(WarningColor, GetCachedRestartBadgeText(Text.PendingRestartBadge));
            badgeHovered = ImGui.IsItemHovered();
        }

        if (dotHovered || labelHovered || badgeHovered)
            DrawSurfaceStatusTooltip(status);

        ImGui.Unindent(indent);

        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1f);
        ImGui.BeginDisabled(modeDisabled);
        DrawSurfaceMode(
            descriptor,
            overriddenByAllSheets ? DisplayMode.NativePage : null,
            supersededByPage ? Text.ModeCoveredByFullNative : null);
        ImGui.EndDisabled();

        ImGui.TableNextColumn();
        if (descriptor.SupportsShowEnglish)
        {
            var canShowEnglish = ComponentPresets.CanShowEnglish(_configuration, surface);
            ImGui.BeginDisabled(!canShowEnglish);
            var showEnglish = preference.ShowEnglish;
            if (ImGui.Checkbox(SurfaceShowEnglishIds[(int)surface], ref showEnglish))
            {
                preference.ShowEnglish = showEnglish;
                ApplySettingsAndInvalidate();
            }

            ImGui.EndDisabled();
            if (surface == TranslationSurface.Talk
                && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.SetTooltip(Text.ShowSpeakerNameHint);
            }
        }

        if (showQuickToggleColumn)
        {
            ImGui.TableNextColumn();
            if (QuickTogglePolicy.SupportsQuickToggle(surface))
            {
                var canQuickToggle = ComponentPresets.CanShowQuickToggle(_configuration, surface);
                ImGui.BeginDisabled(!canQuickToggle);
                var showQuickToggle = preference.ShowQuickToggle;
                if (ImGui.Checkbox(SurfaceQuickToggleIds[(int)surface], ref showQuickToggle))
                {
                    preference.ShowQuickToggle = showQuickToggle;
                    ApplySettingsAndInvalidate();
                }

                ImGui.EndDisabled();
            }
        }
    }

    private void DrawCategoryMode(SurfaceCategory category)
    {
        var current = ComponentPresets.GetCategoryMode(_configuration, category, _effectiveUiMode);
        var label = current is { } mode ? ModeLabel(mode) : Text.ModeMixed;

        if (!ImGui.BeginCombo(CategoryBulkModeIds[(int)category], label))
            return;

        foreach (var option in ComponentPresets.AvailableModesForCategory(category))
        {
            if (!ImGui.Selectable(ModeLabel(option), current == option))
                continue;

            ComponentPresets.SetCategoryMode(_configuration, category, option);
            _groupUiState.OnBulkChange(_configuration, _effectiveUiMode);
            ApplySettingsAndInvalidate();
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
            ImGui.PushID("talkWidth");
            SliderFloat(text.OverlayWidth, _configuration.OverlayWidth, 280f, 1200f, "%.0f",
                value => _configuration.OverlayWidth = value);
            ImGui.PopID();
            ImGui.PushID("overlayOffsetX");
            SliderFloat(text.OverlayOffsetX, _configuration.OverlayOffsetX, -500f, 500f, "%.0f",
                value => _configuration.OverlayOffsetX = value);
            ImGui.PopID();
            ImGui.PushID("offsetFromBottom");
            SliderFloat(text.OffsetFromBottom, _configuration.OffsetFromBottom, 50f, 600f, "%.0f",
                value => _configuration.OffsetFromBottom = value);
            ImGui.PopID();
            if (ImGui.Button(text.ResetTalkLayout))
                ResetTalkLayout();
        }

        if (subtitleMode == DisplayMode.Overlay)
        {
            Section(text.TabSubtitles);
            ImGui.PushID("subtitleWidth");
            SliderFloat(text.OverlayWidth, _configuration.SubtitleOverlayWidth,
                280f, 1200f, "%.0f", value => _configuration.SubtitleOverlayWidth = value);
            ImGui.PopID();
            ImGui.PushID("subtitleOffsetX");
            SliderFloat(text.OverlayOffsetX, _configuration.SubtitleOverlayOffsetX,
                -500f, 500f, "%.0f", value => _configuration.SubtitleOverlayOffsetX = value);
            ImGui.PopID();
            ImGui.PushID("subtitleOffsetFromBottom");
            SliderFloat(text.OffsetFromBottom, _configuration.SubtitleOffsetFromBottom,
                20f, 400f, "%.0f", value => _configuration.SubtitleOffsetFromBottom = value);
            ImGui.PopID();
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

        ImGui.PushID("itemNameColor");
        ColorEdit(text.ColorTranslatedName, _configuration.ItemNameColor,
            value => _configuration.ItemNameColor = value);
        ImGui.PopID();
        ImGui.PushID("itemNameOriginalColor");
        ColorEdit(text.ColorEnglishName, _configuration.ItemNameOriginalColor,
            value => _configuration.ItemNameOriginalColor = value);
        ImGui.PopID();
        ImGui.PushID("itemNameOpacity");
        SliderFloat(text.BackgroundOpacity, _configuration.ItemNameOpacity,
            0f, 1f, "%.2f", value => _configuration.ItemNameOpacity = value);
        ImGui.PopID();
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

    private static int CountQuickToggleSupported(IReadOnlyList<SurfaceDescriptor> descriptors)
    {
        var count = 0;
        foreach (var descriptor in descriptors)
        {
            if (QuickTogglePolicy.SupportsQuickToggle(descriptor.Surface))
                count++;
        }

        return count;
    }

    private bool HasAnyPendingRestart(IReadOnlyList<SurfaceDescriptor> children)
    {
        foreach (var child in children)
        {
            if (NativeUiPolicy.GetSurfaceStatus(_configuration, child.Surface).PendingRestart)
                return true;
        }

        return false;
    }

    private string GetCachedRestartBadgeText(string badge)
    {
        if (!ReferenceEquals(badge, _cachedRestartBadgeSource))
        {
            _cachedRestartBadgeSource = badge;
            _cachedRestartBadgeText = string.Concat("[", badge, "]");
        }

        return _cachedRestartBadgeText;
    }

    private static Vector4 ActiveStatusColor(NativeUiPolicy.SurfaceRuntimeStatus status)
    {
        if (status.IsQuickTogglePaused)
            return WarningColor;

        if (status.IsSupersededActive)
            return ActiveGreenColor;

        return status.ActiveMode switch
        {
            DisplayMode.NativePage => ActiveGreenColor,
            DisplayMode.InGameText => AccentButtonHoverBg,
            DisplayMode.Overlay => OverlayDotColor,
            _ => MutedTextColor,
        };
    }

    private string ActiveStatusLabel(NativeUiPolicy.SurfaceRuntimeStatus status)
    {
        if (status.IsQuickTogglePaused)
            return Text.ModePausedEnglish;

        if (status.IsSupersededActive)
            return Text.ModeCoveredByFullNative;

        return ModeLabel(status.ActiveMode);
    }

    private string ConfiguredStatusLabel(NativeUiPolicy.SurfaceRuntimeStatus status)
        => status.IsSupersededConfigured
            ? Text.ModeCoveredByFullNative
            : ModeLabel(status.ConfiguredMode);

    private void DrawSurfaceStatusTooltip(NativeUiPolicy.SurfaceRuntimeStatus status)
    {
        if (status.PendingRestart)
        {
            UiTheme.DrawWrappedTooltip(
                string.Format(
                    Text.PendingRestartTooltip,
                    ActiveStatusLabel(status),
                    ConfiguredStatusLabel(status)),
                340f);
            return;
        }

        UiTheme.DrawWrappedTooltip(
            string.Format(Text.ActiveModeTooltip, ActiveStatusLabel(status)),
            320f);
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
        DisplayMode? forcedDisplay = null,
        string? forcedLabel = null)
    {
        var surface = descriptor.Surface;
        var preference = _configuration.SurfaceSettingsFor(surface);
        var displayed = forcedDisplay ?? EffectiveUiMode(surface);
        var previewLabel = forcedLabel ?? ModeLabel(displayed);

        if (!ImGui.BeginCombo(SurfaceModeIds[(int)surface], previewLabel))
            return;

        foreach (var mode in descriptor.AvailableModes())
        {
            if (!ImGui.Selectable(ModeLabel(mode), displayed == mode))
                continue;

            preference.Mode = mode;
            if (mode == DisplayMode.NativePage && !_configuration.NativeUiEnabled)
                _configuration.NativeUiEnabled = true;
            ApplySettingsAndInvalidate();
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
