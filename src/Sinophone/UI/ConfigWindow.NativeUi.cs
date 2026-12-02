namespace Sinophone.UI;

public sealed partial class ConfigWindow
{
    /// <summary>
    /// Native page settings. Each group is one owner: when its page is served, the matching
    /// handler stops writing so a line is never translated twice.
    /// </summary>
    private void DrawNativeUiTab()
    {
        var text = Text;

        ImGui.TextWrapped(text.NativeIntro);
        ImGui.TextColored(WarningColor, text.TalkNativeWarning);

        Section(text.TabNativeUi);
        Checkbox(text.NativeMaster, _configuration.NativeUiEnabled, value =>
        {
            _configuration.NativeUiEnabled = value;
            NativeUiRuntime.Serving = false;
            if (value)
                _nativePageService.RequestPreparation();
        });
        ImGui.TextDisabled(text.NativeMasterHint);

        ImGui.Separator();
        Section(text.NativeStatus);

        var status = _nativePageService.Status;
        if (_nativePageService.RestartPending)
            ImGui.TextColored(ErrorColor, text.NativeRestart);

        ImGui.TextWrapped(status.Message);
        if (!status.PackLoaded)
        {
            ImGui.TextWrapped(text.NativePackMissing);
            ImGui.TextDisabled(_nativePageService.PackStore.PackPath);
            ImGui.BeginDisabled(!_configuration.NativeUiEnabled);
            if (ImGui.Button(text.DownloadUpdate))
                _dataUpdater.StartUpdate();
            ImGui.EndDisabled();
        }
        else
        {
            ImGui.TextDisabled(string.Format(text.NativeSummary, status.Sheets, status.Pages));
            ImGui.TextDisabled(status.PackPath);
            if (status.Serving)
                ImGui.TextColored(WarningColor, text.NativeRestart);
        }

        if (status.Error is not null)
            ImGui.TextColored(ErrorColor, status.Error);

        ImGui.BeginDisabled(status.Preparing || !_configuration.NativeUiEnabled);
        if (ImGui.Button(text.NativePrepare))
            _nativePageService.RequestPreparation();
        ImGui.SameLine();
        if (ImGui.Button(text.NativeClear))
            _nativePageService.Clear();
        ImGui.EndDisabled();

        if (!string.IsNullOrEmpty(status.CachePath))
            ImGui.TextDisabled(status.CachePath);

        ImGui.Separator();
        Section(text.NativeRawTitle);
        var raw = _nativePageService.RawStore;
        ImGui.TextWrapped(text.NativeRawHint);
        ImGui.TextWrapped(raw.Status);
        if (!string.IsNullOrEmpty(raw.Version))
            ImGui.TextDisabled(string.Format(text.NativeRawVersion, raw.Version));
        if (raw.Error is not null)
            ImGui.TextColored(ErrorColor, raw.Error);

        ImGui.BeginDisabled(raw.IsBusy || !_configuration.NativeUiEnabled);
        if (ImGui.Button(text.NativeRawDownload))
            raw.StartDownload(_nativePageService.TargetGameVersion);
        ImGui.SameLine();
        if (ImGui.Button(text.NativeRawClear))
            raw.Clear();
        ImGui.EndDisabled();

        if (raw.IsBusy)
            ImGui.ProgressBar(raw.Progress, new Vector2(-1f, 0f));
    }
}
