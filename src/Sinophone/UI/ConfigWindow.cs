using Action = System.Action;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Utility;
using Sinophone.Display;

namespace Sinophone.UI;

/// <summary>
/// Settings window for Sinophone. Every change is applied and persisted immediately.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed partial class ConfigWindow : Window
{
    private static readonly Vector4 SectionColor = new(1f, 0.82f, 0.38f, 1f);
    private static readonly Vector4 ErrorColor = new(1f, 0.45f, 0.45f, 1f);
    private static readonly Vector4 WarningColor = new(1f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 ActiveGreenColor = new(0.36f, 0.84f, 0.48f, 1f);
    private static readonly Vector4 MutedTextColor = new(0.65f, 0.67f, 0.72f, 1f);
    private static readonly Vector4 CardHeaderBg = new(0.16f, 0.18f, 0.23f, 0.92f);
    private static readonly Vector4 CardBodyBg = new(0.11f, 0.12f, 0.15f, 0.60f);
    private static readonly Vector4 SidebarNavActiveBg = new(0.24f, 0.42f, 0.64f, 0.65f);
    private static readonly Vector4 AccentButtonBg = new(0.24f, 0.48f, 0.74f, 0.90f);
    private static readonly Vector4 AccentButtonHoverBg = new(0.30f, 0.56f, 0.84f, 0.95f);

    private const float SidebarWidth = 194f;

    private enum ConfigSection
    {
        General,
        Components,
        GameFont,
        Appearance,
        Data,
        Logs,
        Status,
#if SINOPHONE_TESTING
        Testing,
#endif
    }

    private const string FontSetupUrl =
        "https://github.com/raydenhui/Sinophone/blob/main/README.en.md#font-setup";

    private readonly Configuration _configuration;
    private readonly InterfaceText _text;
    private readonly FontManager _fontManager;
    private readonly Action _applySettings;
    private readonly Action<bool> _showPreview;
    private readonly Func<string> _statusText;
    private readonly Func<string> _dataSourceText;
    private readonly Func<string> _aboutText;
    private readonly FontReplacementService _fontReplacement;
    private readonly NativePageService _nativePageService;
    private readonly Action _openFirstRun;
    private readonly FileDialogManager _fileDialog = new();
    private ConfigSection _selectedSection = ConfigSection.General;

    private InterfaceStrings Text => _text.Strings;
#if SINOPHONE_TESTING
    // Set by the testing constructor, which chains into the main one.
    private readonly NativeTextProbe _nativeProbe = null!;
    private readonly TalkContextProbe _talkContextProbe = null!;
    private readonly IdentityProbe _identityProbe = null!;
    private readonly NativePageProbe _nativePageProbe = null!;
    private readonly HarnessHost? _harnessHost;
    private readonly IObjectTable? _objectTable;
    private readonly HarnessTabState _harness = new();
    private string _gameFontCheck = "Not checked yet.";
#endif

#if SINOPHONE_TESTING
    /// <summary>
    /// Testing build. Takes the probes and the run host, which add the "Testing" tab.
    /// The host is null when the build is not a dev plugin, so the tab still opens but the
    /// run controls say why they are off.
    /// </summary>
    public ConfigWindow(
        Configuration configuration,
        InterfaceText text,
        FontManager fontManager,
        Action applySettings,
        Action<bool> showPreview,
        Func<string> statusText,
        Func<string> dataSourceText,
        Func<string> aboutText,
        FontReplacementService fontReplacement,
        NativePageService nativePageService,
        Action openFirstRun,
        NativeTextProbe nativeProbe,
        TalkContextProbe talkContextProbe,
        IdentityProbe identityProbe,
        NativePageProbe nativePageProbe,
        HarnessHost? harnessHost,
        IObjectTable objectTable)
        : this(configuration, text, fontManager, applySettings, showPreview, statusText,
            dataSourceText, aboutText, fontReplacement, nativePageService, openFirstRun)
    {
        _nativeProbe = nativeProbe;
        _talkContextProbe = talkContextProbe;
        _identityProbe = identityProbe;
        _nativePageProbe = nativePageProbe;
        _harnessHost = harnessHost;
        _objectTable = objectTable;
    }
#endif

    public ConfigWindow(
        Configuration configuration,
        InterfaceText text,
        FontManager fontManager,
        Action applySettings,
        Action<bool> showPreview,
        Func<string> statusText,
        Func<string> dataSourceText,
        Func<string> aboutText,
        FontReplacementService fontReplacement,
        NativePageService nativePageService,
        Action openFirstRun)
        : base("Sinophone###SinophoneConfig", ImGuiWindowFlags.NoCollapse)
    {
        _configuration = configuration;
        _text = text;
        _fontManager = fontManager;
        _applySettings = applySettings;
        _showPreview = showPreview;
        _statusText = statusText;
        _dataSourceText = dataSourceText;
        _aboutText = aboutText;
        _fontReplacement = fontReplacement;
        _nativePageService = nativePageService;
        _openFirstRun = openFirstRun;

        Size = new Vector2(860f, 680f);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(680f, 480f),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        AllowPinning = false;
        ShowCloseButton = true;
        RespectCloseHotkey = true;
    }

    public override void Draw()
    {
        // The language can change in Dalamud's settings, so ask for the right font each frame.
        _fontManager.EnsureUiFont();
        var uiFont = _fontManager.UiHandle;
        using var font = uiFont is { Available: true } ? uiFont.Push() : null;

        _fileDialog.Draw();

        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 5f);
        try
        {
            DrawSidebar();
            ImGui.SameLine();
            DrawContentArea();
        }
        finally
        {
            ImGui.PopStyleVar(2);
        }
    }

    private void DrawSidebar()
    {
        var text = Text;
        if (!ImGui.BeginChild("###sinophoneSidebar", new Vector2(SidebarWidth, 0f), true))
        {
            ImGui.EndChild();
            return;
        }

        ImGui.TextColored(SectionColor, "Sinophone");
        DrawStatusPill(
            _configuration.Enabled ? ActiveGreenColor : MutedTextColor,
            _configuration.Enabled ? text.StatusActive : text.StatusPaused);

        Checkbox(text.GeneralEnable, _configuration.Enabled, v => _configuration.Enabled = v);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        DrawSidebarNavItem(ConfigSection.General, FontAwesomeIcon.SlidersH, text.TabGeneral);
        DrawSidebarNavItem(ConfigSection.Components, FontAwesomeIcon.ThLarge, text.TabComponents);
        DrawSidebarNavItem(ConfigSection.GameFont, FontAwesomeIcon.Font, text.TabGameFont);
        DrawSidebarNavItem(ConfigSection.Appearance, FontAwesomeIcon.Palette, text.TabAppearance);
        DrawSidebarNavItem(ConfigSection.Data, FontAwesomeIcon.Database, text.TabData);
        DrawSidebarNavItem(ConfigSection.Logs, FontAwesomeIcon.FileAlt, text.TabLogs);
        DrawSidebarNavItem(ConfigSection.Status, FontAwesomeIcon.InfoCircle, text.TabStatus);
#if SINOPHONE_TESTING
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        DrawSidebarNavItem(ConfigSection.Testing, FontAwesomeIcon.Flask, "Testing");
#endif

        // Anchor quick setup and restart notice to the bottom of the sidebar.
        var footerHeight = ImGui.GetFrameHeightWithSpacing() * 2f + 12f;
        var remaining = ImGui.GetContentRegionAvail().Y - footerHeight;
        if (remaining > 0f)
            ImGui.Dummy(new Vector2(0f, remaining));

        ImGui.Separator();
        ImGui.Spacing();

        var variantLabel = _configuration.Variant == ChineseVariant.Simplified
            ? text.StatusVariantSimplified
            : text.StatusVariantTraditional;
        if (_configuration.UseFallbackVariant)
            variantLabel = $"{variantLabel}{text.StatusFallbackSuffix}";
        ImGui.TextDisabled(variantLabel);

        if (ImGui.Button($"{text.OpenSetup}###sidebarSetup", new Vector2(-1f, 0f)))
            _openFirstRun();

        ImGui.EndChild();
    }

    private void DrawSidebarNavItem(ConfigSection section, FontAwesomeIcon icon, string label)
    {
        var selected = _selectedSection == section;
        var startPos = ImGui.GetCursorScreenPos();
        var rowHeight = ImGui.GetFrameHeight() + 2f;

        if (selected)
            ImGui.PushStyleColor(ImGuiCol.Header, SidebarNavActiveBg);

        var clicked = ImGui.Selectable($"###nav_{section}", selected, ImGuiSelectableFlags.None,
            new Vector2(0f, rowHeight));
        if (selected)
            ImGui.PopStyleColor();

        if (clicked)
            _selectedSection = section;

        // ImGui Selectable shifts GetItemRectMin().X left by WindowPadding.X * 0.5, so anchor
        // text/icons from startPos.X and restore ImGui's own nextCursor to prevent horizontal drift.
        var rectMin = ImGui.GetItemRectMin();
        var rectMax = ImGui.GetItemRectMax();
        var nextCursor = ImGui.GetCursorScreenPos();

        using (_fontManager.IconFixedHandle.Push())
        {
            var iconY = rectMin.Y + (rectMax.Y - rectMin.Y - ImGui.GetTextLineHeight()) * 0.5f;
            ImGui.SetCursorScreenPos(new Vector2(startPos.X + 4f, iconY));
            ImGui.TextColored(selected ? SectionColor : MutedTextColor, icon.ToIconString());
        }

        var labelY = rectMin.Y + (rectMax.Y - rectMin.Y - ImGui.GetTextLineHeight()) * 0.5f;
        ImGui.SetCursorScreenPos(new Vector2(startPos.X + 30f, labelY));
        ImGui.TextUnformatted(label);

        ImGui.SetCursorScreenPos(nextCursor);
    }

    private void DrawContentArea()
    {
        var text = Text;
        if (!ImGui.BeginChild("###sinophoneContent", Vector2.Zero, false))
        {
            ImGui.EndChild();
            return;
        }

        if (_nativePageService.RestartPending)
            DrawAlertBanner(WarningColor, FontAwesomeIcon.ExclamationTriangle, text.NativeRestart);

        switch (_selectedSection)
        {
            case ConfigSection.General:
                DrawTranslationSettings();
                break;
            case ConfigSection.Components:
                DrawComponentsContent();
                break;
            case ConfigSection.GameFont:
                DrawGameFontSettings();
                break;
            case ConfigSection.Appearance:
                DrawAppearanceSettings();
                break;
            case ConfigSection.Data:
                DrawDataTab();
                break;
            case ConfigSection.Logs:
                DrawLogsTab();
                break;
            case ConfigSection.Status:
                DrawStatusTab();
                break;
#if SINOPHONE_TESTING
            case ConfigSection.Testing:
                DrawTestingTab();
                break;
#endif
        }

        ImGui.EndChild();
    }

    private void DrawTranslationSettings()
    {
        var text = Text;

        DrawCard("generalInterface", text.SectionInterface, () =>
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(text.InterfaceLanguageLabel);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(220f);
            if (ImGui.BeginCombo("##interfaceLanguage", LanguageName(_configuration.InterfaceLanguage)))
            {
                foreach (var option in InterfaceLanguageOptions)
                {
                    var selected = _configuration.InterfaceLanguage == option;
                    if (ImGui.Selectable(LanguageName(option), selected) && !selected)
                    {
                        _configuration.InterfaceLanguage = option;
                        _applySettings();
                    }
                }

                ImGui.EndCombo();
            }

            HelpMarker(text.InterfaceLanguageHint);
            Checkbox(text.GeneralEnable, _configuration.Enabled, v => _configuration.Enabled = v);
        }, FontAwesomeIcon.SlidersH);

        ImGui.Spacing();

        DrawCard("generalSource", text.SectionChineseSource, () =>
        {
            ImGui.TextWrapped(text.GeneralSourceHelp);
            ImGui.Spacing();

            if (ImGui.RadioButton(text.VariantTraditional,
                    _configuration.Variant == ChineseVariant.Traditional))
            {
                _configuration.Variant = ChineseVariant.Traditional;
                _applySettings();
            }

            HelpMarker(text.VariantTraditionalHint);

            if (ImGui.RadioButton(text.VariantSimplified,
                    _configuration.Variant == ChineseVariant.Simplified))
            {
                _configuration.Variant = ChineseVariant.Simplified;
                _applySettings();
            }

            HelpMarker(text.VariantSimplifiedHint);

            ImGui.Spacing();
            Checkbox(text.GeneralFallback, _configuration.UseFallbackVariant,
                v => _configuration.UseFallbackVariant = v);
            HelpMarker(text.GeneralFallbackHint);
        }, FontAwesomeIcon.List);

        ImGui.Spacing();

        DrawCard("generalConversion", text.SectionConversion, () =>
        {
            ImGui.TextWrapped(text.GeneralConversionHelp);
            ImGui.Spacing();

            var currentLabel = ConversionLabel(_configuration.Conversion);
            ImGui.SetNextItemWidth(260f);
            if (ImGui.BeginCombo("##scriptConversion", currentLabel))
            {
                DrawConversionOption(ChineseConversion.None);
                DrawConversionOption(ChineseConversion.SimplifiedToTraditional);
                DrawConversionOption(ChineseConversion.TraditionalToSimplified);
                ImGui.EndCombo();
            }
        }, FontAwesomeIcon.Sync);
    }

    private void DrawConversionOption(ChineseConversion conversion)
    {
        var selected = _configuration.Conversion == conversion;
        if (ImGui.Selectable(ConversionLabel(conversion), selected) && !selected)
        {
            _configuration.Conversion = conversion;
            _applySettings();
        }
    }

    private string ConversionLabel(ChineseConversion conversion)
        => conversion switch
        {
            ChineseConversion.SimplifiedToTraditional => Text.ConversionToTraditional,
            ChineseConversion.TraditionalToSimplified => Text.ConversionToSimplified,
            _ => Text.ConversionNone,
        };

    private void DrawAppearanceSettings()
    {
        var text = Text;

        DrawCard("appearanceFontOverlay", text.SectionFontOverlay, () =>
        {
            ImGui.SetNextItemWidth(240f);
            SliderFloat(text.FontSize, _configuration.FontSize, 12f, 42f, "%.0f px",
                v => _configuration.FontSize = v);

            ImGui.SetNextItemWidth(240f);
            SliderFloat(text.OverlayOpacityDefault, _configuration.OverlayOpacity, 0f, 1f, "%.2f",
                v => _configuration.OverlayOpacity = v);

            ImGui.Spacing();
            ImGui.TextUnformatted(text.CustomFontPath);
            var fontPath = _configuration.CustomFontPath ?? string.Empty;
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.InputText("##customFontPath", ref fontPath, 512))
            {
                _configuration.CustomFontPath = fontPath;
                _applySettings();
            }
        }, FontAwesomeIcon.SlidersH);

        ImGui.Spacing();

        DrawCard("appearanceColors", text.SectionColors, () =>
        {
            ImGui.SetNextItemWidth(260f);
            ColorEdit(text.ColorNpcName, _configuration.SpeakerNameColor,
                v => _configuration.SpeakerNameColor = v);

            ImGui.SetNextItemWidth(260f);
            ColorEdit(text.ColorTranslatedText, _configuration.TranslatedTextColor,
                v => _configuration.TranslatedTextColor = v);

            ImGui.SetNextItemWidth(260f);
            ColorEdit(text.ColorOriginalText, _configuration.OriginalTextColor,
                v => _configuration.OriginalTextColor = v);

            ImGui.TextDisabled(text.GeneralColorHint);
        }, FontAwesomeIcon.Palette);

        ImGui.Spacing();

        DrawCard("appearanceActions", text.SectionSharedActions, () =>
        {
            if (ImGui.Button(text.UseDefaultColorsAll))
                UseGlobalAppearanceForAll();

            ImGui.SameLine();
            if (ImGui.Button(text.ResetAll))
                ResetAll();
        });
    }

    private static readonly InterfaceLanguage[] InterfaceLanguageOptions =
    [
        InterfaceLanguage.Auto,
        InterfaceLanguage.English,
        InterfaceLanguage.SimplifiedChinese,
        InterfaceLanguage.TraditionalChinese,
        InterfaceLanguage.Japanese,
    ];

    // Names are in the current language, not each language's own script: an English window uses a
    // font without CJK glyphs, so native names would draw as boxes.
    private string LanguageName(InterfaceLanguage language)
        => language switch
        {
            InterfaceLanguage.English => Text.LanguageEnglish,
            InterfaceLanguage.SimplifiedChinese => Text.LanguageSimplifiedChinese,
            InterfaceLanguage.TraditionalChinese => Text.LanguageTraditionalChinese,
            InterfaceLanguage.Japanese => Text.LanguageJapanese,
            _ => Text.InterfaceLanguageAuto,
        };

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
        var shown = _fontPacks!.Any(pack => string.Equals(pack.Id, active, StringComparison.Ordinal))
            ? active
            : string.Empty;

        DrawCard("gameFontGuide", text.TabGameFont, () =>
        {
            ImGui.TextWrapped(text.GameFontHint);
            ImGui.Spacing();

            if (ImGui.Button($"{text.OpenFontGuide}###generalFontGuide"))
                Util.OpenLink(FontSetupUrl);

            ImGui.Spacing();
            ImGui.TextWrapped(_fontReplacement.Status);

            var selectedPack = shown.Length > 0
                ? _fontPacks!.FirstOrDefault(pack => string.Equals(pack.Id, shown, StringComparison.Ordinal))
                : null;
            if (selectedPack is not null && selectedPack.SmallInGameFamilyList.Count > 0)
            {
                ImGui.Spacing();
                DrawAlertBanner(
                    WarningColor,
                    FontAwesomeIcon.ExclamationTriangle,
                    string.Format(
                        text.FontPackPartialCoverage,
                        string.Join(", ", selectedPack.SmallInGameFamilyList)));
            }
        }, FontAwesomeIcon.InfoCircle);

        ImGui.Spacing();

        DrawCard("gameFontPacks", text.SectionFontPacks, () =>
        {
            ImGui.TextWrapped(text.FontPackHint);
            ImGui.Spacing();

            if (ImGui.BeginTable("###fontPacksTable", 2,
                    ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("Pack", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, 96f);

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (ImGui.RadioButton($"{text.UseOriginalFont}###fontPackOriginal", shown.Length == 0))
                    SelectFontPack(string.Empty);
                ImGui.TableNextColumn();

                foreach (var pack in _fontPacks!)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    if (ImGui.RadioButton($"{pack.Name}###fontPack{pack.Id}", shown == pack.Id))
                        SelectFontPack(pack.Id);

                    ImGui.TableNextColumn();
                    if (ImGui.SmallButton($"{text.RemoveFontPack}###fontPackRemove{pack.Id}"))
                        RemoveFontPack(pack);
                }

                ImGui.EndTable();
            }

            if (_fontPacks!.Count == 0)
                ImGui.TextDisabled(text.FontPacksEmpty);
        }, FontAwesomeIcon.Font);

        ImGui.Spacing();

        DrawCard("gameFontAdd", text.DownloadCjkFont, () =>
        {
            ConsumeImport();
            ConsumeFontDownload();

            ImGui.BeginDisabled(_importTask is not null || _downloadTask is not null);
            if (ImGui.Button(text.AddFontPack))
                ChooseFontPack();
            ImGui.SameLine();
            if (ImGui.Button(text.DownloadCjkFont))
                StartFontDownload();
            ImGui.EndDisabled();

            if (_importTask is not null)
            {
                ImGui.Spacing();
                ImGui.TextDisabled(text.AddingFontPack);
            }
            else if (_downloadTask is not null)
            {
                ImGui.Spacing();
                ImGui.ProgressBar(_downloadProgress, new Vector2(-1f, 0f),
                    $"{text.DownloadingCjkFont} {_downloadProgress:P0}");
            }

            if (_downloadError is not null)
            {
                ImGui.Spacing();
                ImGui.TextColored(ErrorColor, _downloadError);
            }

            ImGui.Spacing();
            ImGui.TextWrapped(text.CjkFontHint);
            if (ImGui.SmallButton($"{text.CjkFontLicense}###fontLicense"))
                Util.OpenLink(FontPackDownload.LicenseUrl);
        }, FontAwesomeIcon.Download);
    }

    private List<FontPackInfo>? _fontPacks;
    private Task<FontPackImport>? _importTask;
    private Task<FontPackImport>? _downloadTask;
    private float _downloadProgress;
    private string? _downloadError;

    private void StartFontDownload()
    {
        if (_downloadTask is not null)
            return;

        _downloadError = null;
        _downloadProgress = 0;
        var variant = _configuration.Variant;
        _downloadTask = Task.Run(() => FontPackDownload.DownloadAndImportAsync(
            _fontReplacement.Packs,
            variant,
            progress => _downloadProgress = progress));
    }

    private void ConsumeFontDownload()
    {
        if (_downloadTask is not { IsCompleted: true } task)
            return;

        _downloadTask = null;
        var result = task.Result;
        _fontPacks = null;

        if (result is { Success: true, Pack: not null })
        {
            var previousId = _fontReplacement.ActivePackId;
            var previousName = previousId.Length > 0 ? _fontReplacement.Packs.GetName(previousId) : null;

            SelectFontPack(result.Pack.Id);

            // Replace an older download of the same Sinophone CJK pack so the list does not keep
            // duplicate entries with the same name.
            if (previousId.Length > 0
                && !string.Equals(previousId, result.Pack.Id, StringComparison.Ordinal)
                && string.Equals(previousName, result.Pack.Name, StringComparison.OrdinalIgnoreCase))
            {
                _fontReplacement.Remove(previousId);
                _fontPacks = null;
                EnsureFontPackList();
            }
        }
        else
        {
            _downloadError = result.Message;
        }
    }

    private void EnsureFontPackList() => _fontPacks ??= _fontReplacement.Packs.List().ToList();

    private void ChooseFontPack()
    {
        _fileDialog.OpenFileDialog(Text.AddFontPack, ".ttmp2", (ok, path) =>
        {
            if (!ok || string.IsNullOrWhiteSpace(path) || _importTask is not null)
                return;

            // Unpacking a pack is about half a gigabyte of disk work. Keep it off the draw
            // thread so the window and the game do not hitch for a second.
            _importTask = Task.Run(() => _fontReplacement.Import(path));
        });
    }

    private void ConsumeImport()
    {
        if (_importTask is not { IsCompleted: true } task)
            return;

        _importTask = null;
        var result = task.Result;
        _fontPacks = null;
        EnsureFontPackList();

        // The first pack becomes the active one; a later one waits for the user to pick it.
        if (result is { Success: true, Pack: not null } && _fontReplacement.ActivePackId.Length == 0)
        {
            _configuration.ActiveFontPack = result.Pack.Id;
            _applySettings();
        }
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

            var cnVersion = raw.VersionFor(ChineseVariant.Simplified);
            var tcVersion = raw.VersionFor(ChineseVariant.Traditional);
            if (cnVersion.Length > 0)
                ImGui.TextDisabled($"CN: {cnVersion}");
            if (tcVersion.Length > 0)
                ImGui.TextDisabled($"TC: {tcVersion}");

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
                        raw.Clear();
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

            ImGui.TableSetupColumn("Group", ImGuiTableColumnFlags.WidthFixed, 190f);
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
            DrawAlertBanner(WarningColor, FontAwesomeIcon.ExclamationTriangle, text.StatusWarning);

            var status = _statusText();
            if (!string.IsNullOrEmpty(status))
            {
                ImGui.Spacing();
                ImGui.TextWrapped(status);
            }
        }, FontAwesomeIcon.InfoCircle);
    }

    private void DrawCard(string id, string title, Action drawBody, FontAwesomeIcon? icon = null)
    {
        if (!ImGui.BeginTable($"###card_{id}", 1,
                ImGuiTableFlags.BordersOuter | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX))
        {
            return;
        }

        ImGui.TableNextRow();
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(CardHeaderBg));
        ImGui.TableNextColumn();

        if (icon is { } cardIcon)
        {
            using (_fontManager.IconFixedHandle.Push())
            {
                ImGui.TextColored(SectionColor, cardIcon.ToIconString());
            }

            ImGui.SameLine(0f, 8f);
        }

        ImGui.TextColored(SectionColor, title);

        ImGui.TableNextRow();
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(CardBodyBg));
        ImGui.TableNextColumn();
        drawBody();

        ImGui.EndTable();
    }

    private void HelpMarker(string tooltip)
    {
        if (string.IsNullOrEmpty(tooltip))
            return;

        ImGui.SameLine();
        using (_fontManager.IconHandle.Push())
        {
            ImGui.TextColored(MutedTextColor, FontAwesomeIcon.QuestionCircle.ToIconString());
        }

        if (!ImGui.IsItemHovered())
            return;

        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(380f);
        ImGui.TextUnformatted(tooltip);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private static void DrawStatusPill(Vector4 color, string label)
    {
        var drawList = ImGui.GetWindowDrawList();
        var cursor = ImGui.GetCursorScreenPos();
        var radius = 4.5f;
        var center = new Vector2(cursor.X + radius, cursor.Y + ImGui.GetTextLineHeight() * 0.5f);
        drawList.AddCircleFilled(center, radius, ImGui.GetColorU32(color));

        ImGui.Dummy(new Vector2(radius * 2f + 2f, ImGui.GetTextLineHeight()));
        ImGui.SameLine(0f, 4f);
        ImGui.TextColored(color, label);
    }

    private void DrawAlertBanner(Vector4 color, FontAwesomeIcon icon, string message)
    {
        var bg = new Vector4(color.X, color.Y, color.Z, 0.12f);
        if (!ImGui.BeginTable($"###banner_{message.GetHashCode()}", 1,
                ImGuiTableFlags.BordersOuter | ImGuiTableFlags.PadOuterX))
        {
            return;
        }

        ImGui.TableNextRow();
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(bg));
        ImGui.TableNextColumn();

        using (_fontManager.IconFixedHandle.Push())
        {
            ImGui.TextColored(color, icon.ToIconString());
        }

        ImGui.SameLine(0f, 8f);
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(message);
        ImGui.PopStyleColor();

        ImGui.EndTable();
    }

    private static void Section(string label)
    {
        ImGui.Spacing();
        ImGui.TextColored(SectionColor, label);
        ImGui.Separator();
    }

    private void Checkbox(string label, bool current, Action<bool> setter)
    {
        var value = current;
        if (ImGui.Checkbox(label, ref value))
        {
            setter(value);
            _applySettings();
        }
    }

    private void SliderFloat(string label, float current, float min, float max, string format, Action<float> setter)
    {
        var value = current;
        if (ImGui.SliderFloat(label, ref value, min, max, format))
        {
            setter(value);
            _applySettings();
        }
    }

    private void ColorEdit(string label, Vector4 current, Action<Vector4> setter)
    {
        var value = current;
        if (ImGui.ColorEdit4(label, ref value, ImGuiColorEditFlags.AlphaBar))
        {
            setter(value);
            _applySettings();
        }
    }

    private void UseGlobalAppearanceForAll()
    {
        _configuration.TalkUseGlobalAppearance = true;
        _configuration.ItemNameUseGlobalAppearance = true;
        _applySettings();
    }

    private void ResetTalkLayout()
    {
        var defaults = new Configuration();
        _configuration.OverlayWidth = defaults.OverlayWidth;
        _configuration.OverlayOffsetX = defaults.OverlayOffsetX;
        _configuration.OffsetFromBottom = defaults.OffsetFromBottom;
        _configuration.LockOverlay = defaults.LockOverlay;
        _configuration.AnchorOverlayBottom = defaults.AnchorOverlayBottom;
        _applySettings();
    }

    private void ResetSubtitleLayout()
    {
        var defaults = new Configuration();
        _configuration.SubtitleOverlayWidth = defaults.SubtitleOverlayWidth;
        _configuration.SubtitleOverlayOffsetX = defaults.SubtitleOverlayOffsetX;
        _configuration.SubtitleOffsetFromBottom = defaults.SubtitleOffsetFromBottom;
        _applySettings();
    }

    private void ResetAll()
    {
        // The interface language is left alone: it is not a translation setting, and resetting
        // it would change the window language under the button that was just clicked.
        var defaults = new Configuration();
        _configuration.Enabled = defaults.Enabled;
        _configuration.Variant = defaults.Variant;
        _configuration.Conversion = defaults.Conversion;
        _configuration.UseFallbackVariant = defaults.UseFallbackVariant;
        _configuration.DownloadBothVariants = defaults.DownloadBothVariants;
        _configuration.StoryPages = defaults.StoryPages;
        _configuration.PageSensitiveSheets = defaults.PageSensitiveSheets;
        _configuration.NativeUiEnabled = defaults.NativeUiEnabled;
        _configuration.NativeTalk = defaults.NativeTalk;
        _configuration.NativeSelection = defaults.NativeSelection;
        _configuration.NativeBattleTalk = defaults.NativeBattleTalk;
        _configuration.NativeChatBubbles = defaults.NativeChatBubbles;
        _configuration.NativeNames = defaults.NativeNames;
        _configuration.NativeItems = defaults.NativeItems;
        _configuration.NativeActions = defaults.NativeActions;
        _configuration.NativeMap = defaults.NativeMap;
        _configuration.NativeMenus = defaults.NativeMenus;
        _configuration.NativeBilingualNames = defaults.NativeBilingualNames;
        _configuration.NativeBilingualItems = defaults.NativeBilingualItems;
        _configuration.NativeBilingualActions = defaults.NativeBilingualActions;
        _configuration.NativeBilingualMap = defaults.NativeBilingualMap;
        _configuration.ShowInTalk = defaults.ShowInTalk;
        _configuration.ShowInTalkSubtitle = defaults.ShowInTalkSubtitle;
        _configuration.ShowInChatBubbles = defaults.ShowInChatBubbles;
        _configuration.ShowInBattleTalk = defaults.ShowInBattleTalk;
        _configuration.NativeTextMode = defaults.NativeTextMode;
        _configuration.SubtitleNativeTextMode = defaults.SubtitleNativeTextMode;
        _configuration.NativeTextSharesTranslation = defaults.NativeTextSharesTranslation;
        _configuration.ShowSpeakerName = defaults.ShowSpeakerName;
        _configuration.SpeakerNameColor = defaults.SpeakerNameColor;
        _configuration.TranslatedTextColor = defaults.TranslatedTextColor;
        _configuration.OriginalTextColor = defaults.OriginalTextColor;
        _configuration.ShowTargetName = defaults.ShowTargetName;
        _configuration.TargetNameShowEnglish = defaults.TargetNameShowEnglish;
        _configuration.ShowItemName = defaults.ShowItemName;
        _configuration.ItemNameNativeMode = defaults.ItemNameNativeMode;
        _configuration.ShowInSelectionDialogs = defaults.ShowInSelectionDialogs;
        _configuration.SelectionYesNo = defaults.SelectionYesNo;
        _configuration.SelectionString = defaults.SelectionString;
        _configuration.SelectionIconString = defaults.SelectionIconString;
        _configuration.SelectionOk = defaults.SelectionOk;
        _configuration.SelectionCutScene = defaults.SelectionCutScene;
        _configuration.SelectionSharesTranslation = defaults.SelectionSharesTranslation;
        _configuration.ShowOriginal = defaults.ShowOriginal;

        // Rebuild the per-surface preferences from the legacy defaults. Using
        // SurfacePreference's own defaults would leave every surface on Auto, which
        // resolves to native text when no page is serving.
        ConfigurationMigration.SyncLegacySurfaceSettings(_configuration);
        _configuration.HideWhenNoTranslation = defaults.HideWhenNoTranslation;
        _configuration.LockOverlay = defaults.LockOverlay;
        _configuration.Clickthrough = defaults.Clickthrough;
        _configuration.OverlayOpacity = defaults.OverlayOpacity;
        _configuration.TalkUseGlobalAppearance = defaults.TalkUseGlobalAppearance;
        _configuration.TalkSpeakerNameColor = defaults.TalkSpeakerNameColor;
        _configuration.TalkTranslatedTextColor = defaults.TalkTranslatedTextColor;
        _configuration.TalkOriginalTextColor = defaults.TalkOriginalTextColor;
        _configuration.TalkOverlayOpacity = defaults.TalkOverlayOpacity;
        _configuration.ItemNameUseGlobalAppearance = defaults.ItemNameUseGlobalAppearance;
        _configuration.ItemNameColor = defaults.ItemNameColor;
        _configuration.ItemNameOriginalColor = defaults.ItemNameOriginalColor;
        _configuration.ItemNameOpacity = defaults.ItemNameOpacity;
        _configuration.LogPlugin = defaults.LogPlugin;
        _configuration.LogDialogue = defaults.LogDialogue;
        _configuration.LogNativeText = defaults.LogNativeText;
        _configuration.LogSelectionDialogs = defaults.LogSelectionDialogs;
        _configuration.LogNamePlates = defaults.LogNamePlates;
        _configuration.LogItemNames = defaults.LogItemNames;
        _configuration.LogData = defaults.LogData;
        _configuration.LogDiagnostics = defaults.LogDiagnostics;
        _configuration.FontSize = defaults.FontSize;
        _configuration.OverlayWidth = defaults.OverlayWidth;
        _configuration.OverlayOffsetX = defaults.OverlayOffsetX;
        _configuration.OffsetFromBottom = defaults.OffsetFromBottom;
        _configuration.AnchorOverlayBottom = defaults.AnchorOverlayBottom;
        _configuration.SubtitleOverlayWidth = defaults.SubtitleOverlayWidth;
        _configuration.SubtitleOverlayOffsetX = defaults.SubtitleOverlayOffsetX;
        _configuration.SubtitleOffsetFromBottom = defaults.SubtitleOffsetFromBottom;
        _configuration.CustomFontPath = defaults.CustomFontPath;
        _configuration.ActiveFontPack = defaults.ActiveFontPack;
        _configuration.CheckForDataUpdates = defaults.CheckForDataUpdates;
        _applySettings();
    }
}
