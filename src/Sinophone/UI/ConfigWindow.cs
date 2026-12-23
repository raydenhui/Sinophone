using Action = System.Action;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Utility;
using Sinophone.Display;

namespace Sinophone.UI;

/// <summary>
/// Settings window for Sinophone. Every change is applied and persisted immediately.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed partial class ConfigWindow : Window, IDisposable
{
    private static Vector4 SectionColor => UiTheme.SectionColor;
    private static Vector4 ErrorColor => UiTheme.ErrorColor;
    private static Vector4 WarningColor => UiTheme.WarningColor;
    private static Vector4 ActiveGreenColor => UiTheme.ActiveGreenColor;
    private static Vector4 MutedTextColor => UiTheme.MutedTextColor;
    private static Vector4 AccentButtonBg => UiTheme.AccentButtonBg;
    private static Vector4 AccentButtonHoverBg => UiTheme.AccentButtonHoverBg;

    private const float SidebarWidth = UiTheme.SidebarWidth;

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

    private const string ComponentCoverageUrl =
        "https://github.com/raydenhui/Sinophone/blob/main/docs/component-coverage.md";

    private readonly Configuration _configuration;
    private readonly InterfaceText _text;
    private readonly FontManager _fontManager;
    private readonly Action _applySettings;
    private readonly Action _applyGamePages;
    private readonly Func<string> _statusText;
    private readonly Func<string> _dataSourceText;
    private readonly Func<string> _aboutText;
    private readonly FontReplacementService _fontReplacement;
    private readonly NativePageService _nativePageService;
    private readonly NativeFontCheckPreview _nativeFontPreview;
    private readonly Action _openFirstRun;
    private readonly Action _resumeAllQuickToggles;
    private readonly FileDialogManager _fileDialog = new();
    private readonly ComponentGroupUiState _groupUiState = new();
    private readonly Func<TranslationSurface, DisplayMode> _effectiveUiMode;
    private readonly CancellationTokenSource _disposeCts = new();
    private ConfigSection _selectedSection = ConfigSection.General;
    private bool _disposed;
    private bool _activePresetCacheValid;
    private bool _cachedPresetEnabled;
    private bool _cachedPresetPageAllSheets;
    private ComponentPreset? _cachedActivePreset;
    private int? _cachedActiveCustomSlot;
    private string? _profileStatusMessage;
    private bool _profileStatusIsError;
    private int _renamingProfileSlot = -1;
    private string _renameProfileBuffer = string.Empty;
    private (string Format, int Count) _quickTogglePausedCacheKey;
    private string _cachedQuickTogglePausedText = string.Empty;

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
        Action applyGamePages,
        Func<string> statusText,
        Func<string> dataSourceText,
        Func<string> aboutText,
        FontReplacementService fontReplacement,
        NativePageService nativePageService,
        NativeFontCheckPreview nativeFontPreview,
        Action openFirstRun,
        Action resumeAllQuickToggles,
        NativeTextProbe nativeProbe,
        TalkContextProbe talkContextProbe,
        IdentityProbe identityProbe,
        NativePageProbe nativePageProbe,
        HarnessHost? harnessHost,
        IObjectTable objectTable)
        : this(configuration, text, fontManager, applySettings, applyGamePages, statusText,
            dataSourceText, aboutText, fontReplacement, nativePageService, nativeFontPreview, openFirstRun,
            resumeAllQuickToggles)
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
        Action applyGamePages,
        Func<string> statusText,
        Func<string> dataSourceText,
        Func<string> aboutText,
        FontReplacementService fontReplacement,
        NativePageService nativePageService,
        NativeFontCheckPreview nativeFontPreview,
        Action openFirstRun,
        Action resumeAllQuickToggles)
        : base("Sinophone###SinophoneConfig", ImGuiWindowFlags.NoCollapse)
    {
        _configuration = configuration;
        _text = text;
        _fontManager = fontManager;
        _applySettings = applySettings;
        _applyGamePages = applyGamePages;
        _statusText = statusText;
        _dataSourceText = dataSourceText;
        _aboutText = aboutText;
        _fontReplacement = fontReplacement;
        _nativePageService = nativePageService;
        _nativeFontPreview = nativeFontPreview;
        _openFirstRun = openFirstRun;
        _resumeAllQuickToggles = resumeAllQuickToggles;
        _effectiveUiMode = EffectiveUiMode;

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

    internal void OnBulkSettingsChanged()
    {
        _groupUiState.OnBulkChange(_configuration, _effectiveUiMode);
        _fontPacks = null;
        _dataVersionCacheValid = false;
        _activePresetCacheValid = false;
    }

    public override void OnOpen()
    {
        _fontPacks = null;
        _dataVersionCacheValid = false;
        _activePresetCacheValid = false;
        _profileStatusMessage = null;
        _profileStatusIsError = false;
        base.OnOpen();
    }

    private void ApplySettingsAndInvalidate()
    {
        _activePresetCacheValid = false;
        _applySettings();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _disposeCts.Cancel();
        _disposeCts.Dispose();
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

        // Anchor variant label and quick setup button to the bottom of the sidebar.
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

        ImGui.PushID("sidebarSetup");
        if (ImGui.Button(text.OpenSetup, new Vector2(-1f, 0f)))
            _openFirstRun();
        ImGui.PopID();

        ImGui.EndChild();
    }

    private static readonly string[] SidebarNavIds = Enum.GetNames<ConfigSection>()
        .Select(static name => "nav_" + name)
        .ToArray();

    private void DrawSidebarNavItem(ConfigSection section, FontAwesomeIcon icon, string label)
    {
        if (UiTheme.DrawSidebarNavItem(_fontManager, SidebarNavIds[(int)section], icon, label, _selectedSection == section))
            _selectedSection = section;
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
            DrawAlertBanner(WarningColor, FontAwesomeIcon.ExclamationTriangle, text.NativeRestart, "restartPending");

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

        ImGui.Spacing();

        DrawCard("generalQuickToggle", text.SectionQuickToggle, () =>
        {
            Checkbox(text.QuickToggleEnable, _configuration.ShowQuickToggleButton,
                v => _configuration.ShowQuickToggleButton = v);
            ImGui.PushStyleColor(ImGuiCol.Text, MutedTextColor);
            ImGui.TextWrapped(text.QuickToggleEnableHint);
            ImGui.PopStyleColor();
            ImGui.Spacing();

            ImGui.BeginDisabled(!_configuration.ShowQuickToggleButton);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(text.QuickTogglePositionLabel);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(220f);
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
                ImGui.Spacing();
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
        }, FontAwesomeIcon.ToggleOn);
    }

    private static readonly QuickToggleCorner[] QuickToggleCornerOptions =
    [
        QuickToggleCorner.BottomRight,
        QuickToggleCorner.BottomLeft,
        QuickToggleCorner.TopRight,
        QuickToggleCorner.TopLeft,
    ];

    private string QuickToggleCornerLabel(QuickToggleCorner corner)
        => corner switch
        {
            QuickToggleCorner.BottomLeft => Text.QuickToggleBottomLeft,
            QuickToggleCorner.TopRight => Text.QuickToggleTopRight,
            QuickToggleCorner.TopLeft => Text.QuickToggleTopLeft,
            _ => Text.QuickToggleBottomRight,
        };

    private string GetCachedQuickTogglePausedText(string format, int count)
    {
        var key = (format, count);
        if (key != _quickTogglePausedCacheKey)
        {
            _quickTogglePausedCacheKey = key;
            _cachedQuickTogglePausedText = string.Format(format, count);
        }

        return _cachedQuickTogglePausedText;
    }

    private void DrawConversionOption(ChineseConversion conversion)
    {
        var selected = _configuration.Conversion == conversion;
        if (ImGui.Selectable(ConversionLabel(conversion), selected) && !selected)
        {
            _configuration.Conversion = conversion;
            ApplySettingsAndInvalidate();
        }
    }

    private string ConversionLabel(ChineseConversion conversion)
        => UiTheme.ConversionLabel(Text, conversion);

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

    private string LanguageName(InterfaceLanguage language)
        => UiTheme.LanguageName(Text, language);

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
                ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, 96f);

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.PushID("fontPackOriginal");
                if (ImGui.RadioButton(text.UseOriginalFont, shown.Length == 0))
                    SelectFontPack(string.Empty);
                ImGui.PopID();
                ImGui.TableNextColumn();

                foreach (var pack in _fontPacks!)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.PushID(pack.Id);
                    if (ImGui.RadioButton(pack.Name, shown == pack.Id))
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
            ImGui.PushID("fontLicense");
            if (ImGui.SmallButton(text.CjkFontLicense))
                Util.OpenLink(FontPackDownload.LicenseUrl);
            ImGui.PopID();
        }, FontAwesomeIcon.Download);
    }

    private (string PackId, string Format) _partialCoverageCacheKey;
    private string _cachedPartialCoverageWarning = string.Empty;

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

    private List<FontPackInfo>? _fontPacks;
    private int _fontPacksVersion = -1;
    private Task<FontPackImport>? _importTask;
    private Task<FontPackImport>? _downloadTask;
    private float _downloadProgress;
    private string? _downloadError;

    private bool _dataVersionCacheValid;
    private (ChineseVariant Variant, string PrimaryVersion, string FallbackVersion, bool IsBusy, string Status) _dataVersionCacheKey;
    private string _cachedCnVersion = string.Empty;
    private string _cachedTcVersion = string.Empty;

    private void StartFontDownload()
    {
        if (_disposed || _downloadTask is not null)
            return;

        _downloadError = null;
        _downloadProgress = 0;
        var token = _disposeCts.Token;
        _downloadTask = Task.Run(() => FontPackDownload.DownloadAndImportAsync(
            _fontReplacement.Packs,
            progress => _downloadProgress = progress,
            token), token);
    }

    private void ConsumeFontDownload()
    {
        if (_disposed || _downloadTask is not { IsCompleted: true } task)
            return;

        _downloadTask = null;
        if (task.IsCanceled)
            return;

        if (task.IsFaulted)
        {
            _downloadError = task.Exception?.GetBaseException().Message ?? "Font pack download failed.";
            return;
        }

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
            if (_disposed || !ok || string.IsNullOrWhiteSpace(path) || _importTask is not null)
                return;

            // Unpacking a pack is about half a gigabyte of disk work. Keep it off the draw
            // thread so the window and the game do not hitch for a second.
            _importTask = Task.Run(() => _fontReplacement.Import(path));
        });
    }

    private void ConsumeImport()
    {
        if (_disposed || _importTask is not { IsCompleted: true } task)
            return;

        _importTask = null;
        if (task.IsCanceled || task.IsFaulted)
            return;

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
            DrawAlertBanner(WarningColor, FontAwesomeIcon.ExclamationTriangle, text.StatusWarning, "statusWarning");

            var status = _statusText();
            if (!string.IsNullOrEmpty(status))
            {
                ImGui.Spacing();
                ImGui.TextWrapped(status);
            }
        }, FontAwesomeIcon.InfoCircle);
    }

    private void DrawCard(string id, string title, Action drawBody, FontAwesomeIcon? icon = null)
        => UiTheme.DrawCard(_fontManager, id, title, drawBody, icon);

    private void HelpMarker(string tooltip)
    {
        if (string.IsNullOrEmpty(tooltip))
            return;

        ImGui.SameLine();
        using (_fontManager.IconHandle.Push())
        {
            ImGui.TextColored(MutedTextColor, FontAwesomeIcon.QuestionCircle.ToIconString());
        }

        if (ImGui.IsItemHovered())
            UiTheme.DrawWrappedTooltip(tooltip, 380f);
    }

    private static void DrawStatusPill(Vector4 color, string label)
        => UiTheme.DrawStatusPill(color, label);

    private void DrawAlertBanner(Vector4 color, FontAwesomeIcon icon, string message, string? id = null)
        => UiTheme.DrawAlertBanner(_fontManager, color, icon, message, id);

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
            ApplySettingsAndInvalidate();
        }
    }

    private void SliderFloat(string label, float current, float min, float max, string format, Action<float> setter)
    {
        var value = current;
        if (ImGui.SliderFloat(label, ref value, min, max, format))
        {
            setter(value);
            ApplySettingsAndInvalidate();
        }
    }

    private void ColorEdit(string label, Vector4 current, Action<Vector4> setter)
    {
        var value = current;
        if (ImGui.ColorEdit4(label, ref value, ImGuiColorEditFlags.AlphaBar))
        {
            setter(value);
            ApplySettingsAndInvalidate();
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
        _configuration.PageAllSheets = defaults.PageAllSheets;
        _configuration.NativeUiEnabled = defaults.NativeUiEnabled;
        _configuration.ShowSpeakerName = defaults.ShowSpeakerName;
        _configuration.SpeakerNameColor = defaults.SpeakerNameColor;
        _configuration.TranslatedTextColor = defaults.TranslatedTextColor;
        _configuration.OriginalTextColor = defaults.OriginalTextColor;
        _configuration.SelectionYesNo = defaults.SelectionYesNo;
        _configuration.SelectionString = defaults.SelectionString;
        _configuration.SelectionIconString = defaults.SelectionIconString;
        _configuration.SelectionOk = defaults.SelectionOk;
        _configuration.SelectionCutScene = defaults.SelectionCutScene;

        foreach (var surface in Enum.GetValues<TranslationSurface>())
        {
            var source = defaults.SurfaceSettingsFor(surface);
            var target = _configuration.SurfaceSettingsFor(surface);
            target.Mode = source.Mode;
            target.ShowEnglish = source.ShowEnglish;
        }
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
        _configuration.ShowQuickToggleButton = defaults.ShowQuickToggleButton;
        _configuration.QuickTogglePosition = defaults.QuickTogglePosition;
        _groupUiState.OnBulkChange(_configuration, _effectiveUiMode);
        ApplySettingsAndInvalidate();
    }
}
