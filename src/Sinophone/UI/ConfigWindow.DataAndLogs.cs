using Action = System.Action;

namespace Sinophone.UI;

public sealed partial class ConfigWindow
{
    private bool _dataVersionCacheValid;
    private (ChineseVariant Variant, string PrimaryVersion, string FallbackVersion, bool IsBusy, string Status) _dataVersionCacheKey;
    private string _cachedCnVersion = string.Empty;
    private string _cachedTcVersion = string.Empty;

    private void DrawDataTab()
    {
        var text = Text;
        var raw = _nativePageService.RawStore;
        var targetVersion = _nativePageService.TargetGameVersion;

        DrawCard("dataArtifacts", text.TabData, () =>
        {
            ImGui.TextWrapped(_dataSourceText());
            ImGui.TextDisabled(text.NativeRawHint);
            ImGui.Spacing();

            Checkbox(text.DataDownloadOnLoad, _configuration.CheckForDataUpdates,
                v => _configuration.CheckForDataUpdates = v);
            HelpMarker(text.DataDownloadOnLoadHint);

            Checkbox(text.DataDownloadBoth, _configuration.DownloadBothVariants,
                v => _configuration.DownloadBothVariants = v);
            HelpMarker(text.DataDownloadBothHint);

            var (cnVersion, tcVersion) = GetCachedDataVersions(raw);
            if (cnVersion.Length > 0)
                ImGui.TextDisabled(cnVersion);
            if (tcVersion.Length > 0)
                ImGui.TextDisabled(tcVersion);

            ImGui.Spacing();
            if (raw.IsBusy)
            {
                if (ImGui.Button(text.Cancel))
                    raw.Cancel();
                ImGui.ProgressBar(raw.Progress, new Vector2(-1f, 0f));
            }
            else
            {
                if (ImGui.Button(raw.HasUpdate ? text.DownloadUpdate : text.DownloadOrUpdate))
                    raw.StartDownload(targetVersion);

                ImGui.SameLine();
                if (ImGui.Button(text.CheckForUpdates))
                    raw.StartCheck(targetVersion);

                if (cnVersion.Length > 0 || tcVersion.Length > 0)
                {
                    ImGui.SameLine();
                    if (ImGui.Button(text.NativeRawClear))
                    {
                        raw.Clear();
                        _dataVersionCacheValid = false;
                    }
                }
            }

            if (!string.IsNullOrEmpty(raw.Status))
            {
                ImGui.Spacing();
                ImGui.TextWrapped(raw.Status);
            }

            if (!string.IsNullOrEmpty(raw.Error))
                ImGui.TextColored(ErrorColor, raw.Error);
        }, FontAwesomeIcon.Database);

        ImGui.Spacing();
        DrawGamePagesDataSection();
    }

    private (string CnVersion, string TcVersion) GetCachedDataVersions(NativeRawDataStore raw)
    {
        var key = (_configuration.Variant, raw.Version, raw.FallbackVersion, raw.IsBusy, raw.Status);
        if (!_dataVersionCacheValid || key != _dataVersionCacheKey)
        {
            var cn = raw.VersionFor(ChineseVariant.Simplified);
            var tc = raw.VersionFor(ChineseVariant.Traditional);
            _cachedCnVersion = cn.Length > 0 ? $"CN: {cn}" : string.Empty;
            _cachedTcVersion = tc.Length > 0 ? $"TC: {tc}" : string.Empty;
            _dataVersionCacheKey = key;
            _dataVersionCacheValid = true;
        }

        return (_cachedCnVersion, _cachedTcVersion);
    }

    /// <summary>
    /// Group switches for the plugin's own log messages. A group off hides its debug
    /// and info lines. Warnings and errors are not filtered, so a failure is never
    /// silent.
    /// </summary>
    private void DrawLogsTab()
    {
        var text = Text;

        DrawCard("logsGroups", text.SectionGroups, () =>
        {
            ImGui.TextWrapped(text.LogsIntro);
            ImGui.Spacing();

            if (ImGui.Button(text.ShowEveryGroup))
                SetAllLogGroups(true);

            ImGui.SameLine();
            if (ImGui.Button(text.HideEveryDetail))
                SetAllLogGroups(false);

            ImGui.Spacing();
            if (!ImGui.BeginTable("###logsTable", 2,
                    ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                return;
            }

            ImGui.TableSetupColumn("Group", ImGuiTableColumnFlags.WidthFixed, 190f * ImGuiHelpers.GlobalScale);
            ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthStretch);

            LogGroupRow(text.LogDialogue, _configuration.LogDialogue,
                v => _configuration.LogDialogue = v,
                text.LogDialogueHint);

            LogGroupRow(text.LogNativeText, _configuration.LogNativeText,
                v => _configuration.LogNativeText = v,
                text.LogNativeTextHint);

            LogGroupRow(text.LogSelection, _configuration.LogSelectionDialogs,
                v => _configuration.LogSelectionDialogs = v,
                text.LogSelectionHint);

            LogGroupRow(text.LogNameplates, _configuration.LogNamePlates,
                v => _configuration.LogNamePlates = v,
                text.LogNameplatesHint);

            LogGroupRow(text.LogItemNames, _configuration.LogItemNames,
                v => _configuration.LogItemNames = v,
                text.LogItemNamesHint);

            LogGroupRow(text.LogData, _configuration.LogData,
                v => _configuration.LogData = v,
                text.LogDataHint);

            LogGroupRow(text.LogPlugin, _configuration.LogPlugin,
                v => _configuration.LogPlugin = v,
                text.LogPluginHint);

#if SINOPHONE_TESTING
            LogGroupRow("Debug probes", _configuration.LogDiagnostics,
                v => _configuration.LogDiagnostics = v,
                "The testing tab's own messages in developer builds.");
#endif

            ImGui.EndTable();
        }, FontAwesomeIcon.FileAlt);
    }

    private void LogGroupRow(string label, bool current, Action<bool> setter, string hint)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        Checkbox(label, current, setter);

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(hint);
    }

    private void SetAllLogGroups(bool enabled)
    {
        _configuration.LogPlugin = enabled;
        _configuration.LogDialogue = enabled;
        _configuration.LogNativeText = enabled;
        _configuration.LogSelectionDialogs = enabled;
        _configuration.LogNamePlates = enabled;
        _configuration.LogItemNames = enabled;
        _configuration.LogData = enabled;
        _configuration.LogDiagnostics = enabled;
        _applySettings();
    }

    private void DrawStatusTab()
    {
        var text = Text;

        DrawCard("statusOverview", _aboutText(), () =>
        {
            DrawAlertBanner(WarningColor, FontAwesomeIcon.ExclamationTriangle, text.StatusWarning, "statusWarning");

            var status = _statusText();
            if (!string.IsNullOrEmpty(status))
            {
                ImGui.Spacing();
                ImGui.TextWrapped(status);
            }
        }, FontAwesomeIcon.InfoCircle);
    }
}
