using Dalamud.Utility;

namespace Sinophone.UI;

public sealed partial class ConfigWindow
{
    private (string PackId, string Format) _partialCoverageCacheKey;
    private string _cachedPartialCoverageWarning = string.Empty;
    private List<FontPackInfo>? _fontPacks;
    private int _fontPacksVersion = -1;

    /// <summary>
    /// The game-wide font replacement. It lives here, not in a component tab, because every
    /// native surface draws with the same game font.
    /// </summary>
    private void DrawGameFontSettings()
    {
        var text = Text;

        EnsureFontPackList();
        var active = _fontReplacement.ActivePackId;
        // A pack that was deleted outside the settings leaves its id in the config. The game then
        // uses the original font, so the list shows that as the selection.
        FontPackInfo? selectedPack = null;
        foreach (var pack in _fontPacks!)
        {
            if (string.Equals(pack.Id, active, StringComparison.Ordinal))
            {
                selectedPack = pack;
                break;
            }
        }

        var shown = selectedPack is not null ? active : string.Empty;

        DrawGameFontGuideCard(text, selectedPack);
        ImGui.Spacing();
        DrawGameFontPacksCard(text, shown);
        ImGui.Spacing();
        DrawGameFontAddCard(text);
    }

    private void DrawGameFontGuideCard(InterfaceStrings text, FontPackInfo? selectedPack)
    {
        DrawCard("gameFontGuide", text.TabGameFont, () =>
        {
            ImGui.TextWrapped(text.GameFontHint);
            ImGui.Spacing();

            ImGui.PushID("generalFontGuide");
            if (ImGui.Button(text.OpenFontGuide))
                Util.OpenLink(FontSetupUrl);
            ImGui.PopID();

            ImGui.SameLine();
            ImGui.BeginDisabled(!_nativeFontPreview.CanShowNativeWindow);
            ImGui.PushID("generalFontTestNative");
            if (ImGui.Button(text.SetupFontTestNative))
                _nativeFontPreview.Show();
            ImGui.PopID();
            ImGui.EndDisabled();

            var hasPendingFont = _fontReplacement.HasPendingSelection;
            if (hasPendingFont)
            {
                ImGui.SameLine();
                var fontReloadBusy = _fontReplacement.IsReloading || _configuration.PenumbraSuppliesFonts;
                ImGui.BeginDisabled(fontReloadBusy);
                ImGui.PushID("generalFontApplyReload");
                if (UiTheme.DrawAccentButton(text.FontApplyReload))
                    _fontReplacement.ApplyAndReload(_configuration.Enabled);
                ImGui.PopID();
                ImGui.EndDisabled();

                ImGui.Spacing();
                DrawAlertBanner(WarningColor, FontAwesomeIcon.ExclamationTriangle, text.FontPendingApplyHint, "fontPending");
            }

            ImGui.Spacing();
            ImGui.TextWrapped(_fontReplacement.Status);

            if (selectedPack is not null && selectedPack.SmallInGameFamilyList.Count > 0)
            {
                ImGui.Spacing();
                DrawAlertBanner(
                    WarningColor,
                    FontAwesomeIcon.ExclamationTriangle,
                    GetPartialCoverageWarning(text.FontPackPartialCoverage, selectedPack),
                    "fontPartialCoverage");
            }
        }, FontAwesomeIcon.InfoCircle);
    }

    private void DrawGameFontPacksCard(InterfaceStrings text, string shown)
    {
        DrawCard("gameFontPacks", text.SectionFontPacks, () =>
        {
            ImGui.TextWrapped(text.FontPackHint);
            ImGui.Spacing();

            if (ImGui.BeginTable("###fontPacksTable", 2,
                    ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("Pack", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, 96f * ImGuiHelpers.GlobalScale);

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.PushID("fontPackOriginal");
                var usingOriginal = shown.Length == 0;
                if (ImGui.RadioButton(text.UseOriginalFont, usingOriginal) && !usingOriginal)
                    SelectFontPack(string.Empty);
                ImGui.PopID();
                ImGui.TableNextColumn();

                foreach (var pack in _fontPacks!)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.PushID(pack.Id);
                    var packSelected = shown == pack.Id;
                    if (ImGui.RadioButton(pack.Name, packSelected) && !packSelected)
                        SelectFontPack(pack.Id);

                    ImGui.TableNextColumn();
                    if (ImGui.SmallButton(text.RemoveFontPack))
                        RemoveFontPack(pack);
                    ImGui.PopID();
                }

                ImGui.EndTable();
            }

            if (_fontPacks!.Count == 0)
                ImGui.TextDisabled(text.FontPacksEmpty);
        }, FontAwesomeIcon.Font);
    }

    private void DrawGameFontAddCard(InterfaceStrings text)
    {
        DrawCard("gameFontAdd", text.DownloadCjkFont, () =>
        {
            ImGui.BeginDisabled(_fontPackOps.IsBusy);
            if (ImGui.Button(text.AddFontPack))
                ChooseFontPack();
            ImGui.SameLine();
            if (ImGui.Button(text.DownloadCjkFont))
                _fontPackOps.StartDownload();
            ImGui.EndDisabled();

            if (_fontPackOps.IsImporting)
            {
                ImGui.Spacing();
                ImGui.TextDisabled(text.AddingFontPack);
            }
            else if (_fontPackOps.IsDownloading)
            {
                var progress = _fontPackOps.DownloadProgress;
                ImGui.Spacing();
                ImGui.ProgressBar(progress, new Vector2(-1f, 0f),
                    $"{text.DownloadingCjkFont} {progress:P0}");
            }

            if (_fontPackOps.LastError is { } error)
            {
                ImGui.Spacing();
                ImGui.TextColored(ErrorColor, error);
            }

            ImGui.Spacing();
            ImGui.TextWrapped(text.CjkFontHint);
            ImGui.PushID("fontLicense");
            if (ImGui.SmallButton(text.CjkFontLicense))
                Util.OpenLink(FontPackDownload.LicenseUrl);
            ImGui.PopID();
        }, FontAwesomeIcon.Download);
    }

    private string GetPartialCoverageWarning(string format, FontPackInfo pack)
    {
        var key = (pack.Id, format);
        if (key != _partialCoverageCacheKey)
        {
            _partialCoverageCacheKey = key;
            _cachedPartialCoverageWarning = string.Format(
                format,
                string.Join(", ", pack.SmallInGameFamilyList));
        }

        return _cachedPartialCoverageWarning;
    }

    private void EnsureFontPackList()
    {
        var version = _fontReplacement.PackListVersion;
        if (_fontPacks is not null && _fontPacksVersion == version)
            return;

        _fontPacks = _fontReplacement.ListVisiblePacks().ToList();
        _fontPacksVersion = version;
    }

    private void ChooseFontPack()
    {
        _fileDialog.OpenFileDialog(Text.AddFontPack, ".ttmp2", (ok, path) =>
        {
            if (_disposed || !ok || string.IsNullOrWhiteSpace(path))
                return;

            _fontPackOps.StartImport(path, alwaysSelect: false);
        });
    }

    private void SelectFontPack(string id)
    {
        if (string.Equals(_configuration.ActiveFontPack, id, StringComparison.Ordinal))
            return;

        _configuration.ActiveFontPack = id;
        _applySettings();
    }

    private void RemoveFontPack(FontPackInfo pack)
    {
        _fontReplacement.Remove(pack.Id);
        _fontPacks = null;
        EnsureFontPackList();
        _applySettings();
    }
}
