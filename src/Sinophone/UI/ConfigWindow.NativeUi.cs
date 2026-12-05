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
            Checkbox(text.NativeMaster, _configuration.NativeUiEnabled, value =>
            {
                _configuration.NativeUiEnabled = value;
                NativeUiRuntime.Serving = false;
                if (value)
                    _nativePageService.ResumeAutoPrepare();
            });
            HelpMarker(text.ModeLegend);

            ImGui.SameLine(0f, 16f);
            ImGui.BeginDisabled(status.Preparing || (!_configuration.NativeUiEnabled && !_configuration.PageAllSheets));
            if (ImGui.Button(text.NativePrepare))
                _nativePageService.RequestPreparation();
            ImGui.SameLine();
            if (ImGui.Button(text.NativeClear))
                _nativePageService.Clear();
            ImGui.EndDisabled();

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
                        _dataUpdater.StartUpdate();
                }

                if (status.Error is not null)
                    ImGui.TextColored(ErrorColor, status.Error);
            }
        }, FontAwesomeIcon.ThLarge);
    }

    /// <summary>
    /// Raw game-pages archive download and technical paths, folded into the Data tab.
    /// </summary>
    private void DrawGamePagesDataSection()
    {
        var text = Text;
        var status = _nativePageService.Status;
        var raw = _nativePageService.RawStore;

        DrawCard("rawPagesCard", text.NativeRawTitle, () =>
        {
            ImGui.TextDisabled(text.NativeRawHint);
            ImGui.Spacing();
            ImGui.TextWrapped(raw.Status);

            if (!string.IsNullOrEmpty(raw.Version))
                ImGui.TextDisabled(string.Format(text.NativeRawVersion, raw.Version));
            if (_configuration.UseFallbackVariant && !string.IsNullOrEmpty(raw.FallbackVersion))
                ImGui.TextDisabled($"Fallback: {raw.FallbackVersion}");
            if (raw.Error is not null)
                ImGui.TextColored(ErrorColor, raw.Error);

            ImGui.Spacing();
            ImGui.BeginDisabled(raw.IsBusy);
            if (ImGui.Button(text.NativeRawDownload))
                raw.StartDownload(_nativePageService.TargetGameVersion);
            ImGui.SameLine();
            if (ImGui.Button(text.NativeRawClear))
                raw.Clear();
            ImGui.EndDisabled();

            if (raw.IsBusy)
                ImGui.ProgressBar(raw.Progress, new Vector2(-1f, 0f));

            if (ImGui.TreeNode($"{text.NativeStatus}###gamePagesDetails"))
            {
                ImGui.TextDisabled(string.Format(text.NativeSummary, status.Sheets, status.Pages));
                if (!string.IsNullOrEmpty(status.PackPath))
                    ImGui.TextDisabled(status.PackPath);
                if (!string.IsNullOrEmpty(status.CachePath))
                    ImGui.TextDisabled(status.CachePath);
                ImGui.TreePop();
            }
        }, FontAwesomeIcon.Cog);
    }
}
