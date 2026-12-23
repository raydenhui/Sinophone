namespace Sinophone.UI;

public sealed partial class ConfigWindow
{
    private (string Message, bool PackLoaded, int Sheets, int Pages, string Format) _nativeSummaryKey;
    private string _cachedNativePillSummary = string.Empty;
    private string _cachedNativeStatsSummary = string.Empty;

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
                if (!nativeUiEnabled && !NativeUiRuntime.SessionLocked)
                    NativeUiRuntime.Serving = false;

                ApplySettingsAndInvalidate();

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
                ImGui.PushID("nativeApplyPages");
                if (UiTheme.DrawAccentButton(text.NativeApplyPages))
                    _applyGamePages();
                ImGui.PopID();
                ImGui.SameLine();
            }
            ImGui.PushID("nativeRebuildCache");
            if (ImGui.Button(text.NativeRebuildCache))
                _nativePageService.RequestPreparation();
            ImGui.PopID();
            ImGui.SameLine();
            ImGui.PushID("nativeClear");
            if (ImGui.Button(text.NativeClear))
                _nativePageService.Clear();
            ImGui.PopID();
            ImGui.EndDisabled();

            if (_nativePageService.HasPendingChanges)
            {
                ImGui.Spacing();
                DrawAlertBanner(WarningColor, FontAwesomeIcon.ExclamationTriangle, text.NativePendingChangesHint, "nativePending");
            }

            if (_configuration.NativeUiEnabled || _configuration.PageAllSheets)
            {
                ImGui.Spacing();
                var dotColor = status.Preparing
                    ? WarningColor
                    : status.PackLoaded && NativeUiRuntime.Serving
                        ? ActiveGreenColor
                        : MutedTextColor;

                RefreshNativeSummaryCache(status, text.NativeSummary);
                DrawStatusPill(dotColor, _cachedNativePillSummary);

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
            RefreshNativeSummaryCache(status, text.NativeSummary);
            ImGui.TextDisabled(_cachedNativeStatsSummary);
            if (!string.IsNullOrEmpty(raw.DirectoryPath))
                ImGui.TextDisabled(raw.DirectoryPath);
            if (!string.IsNullOrEmpty(status.CachePath))
                ImGui.TextDisabled(status.CachePath);
        }, FontAwesomeIcon.Cog);
    }

    private void RefreshNativeSummaryCache(NativePageStatus status, string summaryFormat)
    {
        var key = (status.Message, status.PackLoaded, status.Sheets, status.Pages, summaryFormat);
        if (key == _nativeSummaryKey)
            return;

        _nativeSummaryKey = key;
        _cachedNativeStatsSummary = string.Format(summaryFormat, status.Sheets, status.Pages);
        _cachedNativePillSummary = status.PackLoaded
            ? $"{status.Message} ({_cachedNativeStatsSummary})"
            : status.Message;
    }
}
