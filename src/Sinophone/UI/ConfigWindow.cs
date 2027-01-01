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
    private readonly FontPackOperationCoordinator _fontPackOps;
    private readonly NativePageService _nativePageService;
    private readonly NativeFontCheckPreview _nativeFontPreview;
    private readonly Action _openFirstRun;
    private readonly Action _resumeAllQuickToggles;
    private readonly FileDialogManager _fileDialog = new();
    private readonly ComponentGroupUiState _groupUiState = new();
    private readonly Func<TranslationSurface, DisplayMode> _effectiveUiMode;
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
        FontPackOperationCoordinator fontPackOps,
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
            dataSourceText, aboutText, fontReplacement, fontPackOps, nativePageService, nativeFontPreview, openFirstRun,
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
        FontPackOperationCoordinator fontPackOps,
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
        _fontPackOps = fontPackOps;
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
        _disposed = true;
    }

    public override void Draw()
    {
        // The language can change in Dalamud's settings, so ask for the right font each frame.
        _fontManager.EnsureUiFont();
        var uiFont = _fontManager.UiHandle;
        using var font = uiFont is { Available: true } ? uiFont.Push() : null;

        _fileDialog.Draw();

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 5f * scale);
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
        if (!ImGui.BeginChild("###sinophoneSidebar", new Vector2(UiTheme.ScaledSidebarWidth, 0f), true))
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
        var footerHeight = ImGui.GetFrameHeightWithSpacing() * 2f + 12f * ImGuiHelpers.GlobalScale;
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
            ImGui.SetNextItemWidth(220f * ImGuiHelpers.GlobalScale);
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
                    _configuration.Variant == ChineseVariant.Traditional)
                && _configuration.Variant != ChineseVariant.Traditional)
            {
                _configuration.Variant = ChineseVariant.Traditional;
                _applySettings();
            }

            HelpMarker(text.VariantTraditionalHint);

            if (ImGui.RadioButton(text.VariantSimplified,
                    _configuration.Variant == ChineseVariant.Simplified)
                && _configuration.Variant != ChineseVariant.Simplified)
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
            ImGui.SetNextItemWidth(260f * ImGuiHelpers.GlobalScale);
            if (ImGui.BeginCombo("##scriptConversion", currentLabel))
            {
                DrawConversionOption(ChineseConversion.None);
                DrawConversionOption(ChineseConversion.SimplifiedToTraditional);
                DrawConversionOption(ChineseConversion.TraditionalToSimplified);
                ImGui.EndCombo();
            }
        }, FontAwesomeIcon.Sync);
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
        var scale = ImGuiHelpers.GlobalScale;

        DrawCard("appearanceFontOverlay", text.SectionFontOverlay, () =>
        {
            ImGui.SetNextItemWidth(240f * scale);
            var fontSize = _configuration.FontSize;
            if (ImGui.SliderFloat(text.FontSize, ref fontSize, 12f, 42f, "%.0f px"))
                _configuration.FontSize = fontSize;
            if (ImGui.IsItemDeactivatedAfterEdit())
                ApplySettingsAndInvalidate();

            ImGui.SetNextItemWidth(240f * scale);
            SliderFloat(text.OverlayOpacityDefault, _configuration.OverlayOpacity, 0f, 1f, "%.2f",
                v => _configuration.OverlayOpacity = v);

            ImGui.Spacing();
            ImGui.TextUnformatted(text.CustomFontPath);
            var fontPath = _configuration.CustomFontPath ?? string.Empty;
            ImGui.SetNextItemWidth(-1f);
            if (ImGui.InputText("##customFontPath", ref fontPath, 512))
                _configuration.CustomFontPath = fontPath;
            if (ImGui.IsItemDeactivatedAfterEdit())
                ApplySettingsAndInvalidate();
        }, FontAwesomeIcon.SlidersH);

        ImGui.Spacing();

        DrawCard("appearanceColors", text.SectionColors, () =>
        {
            ImGui.SetNextItemWidth(260f * scale);
            ColorEdit(text.ColorNpcName, _configuration.SpeakerNameColor,
                v => _configuration.SpeakerNameColor = v);

            ImGui.SetNextItemWidth(260f * scale);
            ColorEdit(text.ColorTranslatedText, _configuration.TranslatedTextColor,
                v => _configuration.TranslatedTextColor = v);

            ImGui.SetNextItemWidth(260f * scale);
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
        // CustomProfiles are preserved so resetting settings does not wipe saved user profiles.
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
            target.ShowQuickToggle = source.ShowQuickToggle;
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
        _configuration.LogFailureFiles = defaults.LogFailureFiles;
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
