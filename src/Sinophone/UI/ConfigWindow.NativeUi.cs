namespace Sinophone.UI;

public sealed partial class ConfigWindow
{
    /// <summary>
    /// Compact game-pages status and Prepare/Clear controls, shown at the top of the Components tab.
    /// </summary>
    private void DrawGamePagesBar()
    {
        var text = Text;
        var status = _nativePageService.Status;

        DrawCard("gamePagesCard", text.NativeMaster, () =>
        {
            var nativeUiEnabled = _configuration.NativeUiEnabled;
            if (ImGui.Checkbox(text.NativeMaster, ref nativeUiEnabled))
            {
                _configuration.NativeUiEnabled = nativeUiEnabled;
                if (!nativeUiEnabled)
                    NativeUiRuntime.Serving = false;

                _applySettings();

                // Run ResumeAutoPrepare after _applySettings so ApplySettings(pageSettingsChanged: true)
                // does not immediately put the re-enabled master switch back behind AwaitingManualApply.
                if (nativeUiEnabled)
                    _nativePageService.ResumeAutoPrepare();
            }
            HelpMarker(text.ModeLegend);

            ImGui.SameLine(0f, 16f);
            var canManagePages = !status.Preparing && (_configuration.NativeUiEnabled || _configuration.PageAllSheets);
            ImGui.BeginDisabled(!canManagePages);
            if (_nativePageService.HasPendingChanges)
            {
                if (UiTheme.DrawAccentButton($"{text.NativeApplyPages}###nativeApplyPages"))
                    _applyGamePages();
                ImGui.SameLine();
            }
            if (ImGui.Button($"{text.NativeRebuildCache}###nativeRebuildCache"))
                _nativePageService.RequestPreparation();
            ImGui.SameLine();
            if (ImGui.Button($"{text.NativeClear}###nativeClear"))
                _nativePageService.Clear();
            ImGui.EndDisabled();

            if (_nativePageService.HasPendingChanges)
            {
                ImGui.Spacing();
                DrawAlertBanner(WarningColor, FontAwesomeIcon.ExclamationTriangle, text.NativePendingChangesHint);
            }

            if (_configuration.NativeUiEnabled || _configuration.PageAllSheets)
            {
                ImGui.Spacing();
                var dotColor = status.Preparing
                    ? WarningColor
                    : status.PackLoaded && NativeUiRuntime.Serving
                        ? ActiveGreenColor
                        : MutedTextColor;
                var summary = status.PackLoaded
                    ? $"{status.Message} ({string.Format(text.NativeSummary, status.Sheets, status.Pages)})"
                    : status.Message;

                DrawStatusPill(dotColor, summary);

                if (!status.PackLoaded)
                {
                    if (ImGui.Button(text.DownloadUpdate))
                        _nativePageService.RawStore.StartDownload(_nativePageService.TargetGameVersion);
                }

                if (status.Error is not null)
                    ImGui.TextColored(ErrorColor, status.Error);
            }
        }, FontAwesomeIcon.ThLarge);
    }

    /// <summary>
    /// Technical paths and prepared cache stats for game pages, shown in the Data tab.
    /// </summary>
    private void DrawGamePagesDataSection()
    {
        var text = Text;
        var status = _nativePageService.Status;
        var raw = _nativePageService.RawStore;

        DrawCard("rawPagesCard", text.NativeStatus, () =>
        {
            ImGui.TextDisabled(string.Format(text.NativeSummary, status.Sheets, status.Pages));
            if (!string.IsNullOrEmpty(raw.DirectoryPath))
                ImGui.TextDisabled(raw.DirectoryPath);
            if (!string.IsNullOrEmpty(status.CachePath))
                ImGui.TextDisabled(status.CachePath);
        }, FontAwesomeIcon.Cog);
    }
}
