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

    private const string FontSetupUrl =
        "https://github.com/raydenhui/Sinophone/blob/main/README.en.md#font-setup";

    private readonly Configuration _configuration;
    private readonly InterfaceText _text;
    private readonly FontManager _fontManager;
    private readonly Action _applySettings;
    private readonly Action<bool> _showPreview;
    private readonly Func<string> _statusText;
    private readonly TranslationDataUpdater _dataUpdater;
    private readonly Func<string> _dataSourceText;
    private readonly Func<string> _aboutText;
    private readonly FontReplacementService _fontReplacement;
    private readonly NativePageService _nativePageService;
    private readonly Action _openFirstRun;
    private readonly FileDialogManager _fileDialog = new();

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
        TranslationDataUpdater dataUpdater,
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
        : this(configuration, text, fontManager, applySettings, showPreview, statusText, dataUpdater,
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
        TranslationDataUpdater dataUpdater,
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
        _dataUpdater = dataUpdater;
        _dataSourceText = dataSourceText;
        _aboutText = aboutText;
        _fontReplacement = fontReplacement;
        _nativePageService = nativePageService;
        _openFirstRun = openFirstRun;

        Size = new Vector2(540f, 680f);
        SizeCondition = ImGuiCond.FirstUseEver;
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

        if (!ImGui.BeginTabBar("SinophoneTabs"))
            return;

        var text = Text;

        if (ImGui.BeginTabItem($"{text.TabGeneral}###General"))
        {
            DrawGeneralTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabComponents}###Components"))
        {
            DrawComponentsTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabData}###Data"))
        {
            DrawDataTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabLogs}###Logs"))
        {
            DrawLogsTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabStatus}###Status"))
        {
            DrawStatusTab();
            ImGui.EndTabItem();
        }

#if SINOPHONE_TESTING
        if (ImGui.BeginTabItem("Testing"))
        {
            DrawTestingTab();
            ImGui.EndTabItem();
        }
#endif

        ImGui.EndTabBar();
    }

    private void DrawGeneralTab()
    {
        if (!ImGui.BeginTabBar("SinophoneGeneralTabs"))
            return;

        var text = Text;

        if (ImGui.BeginTabItem($"{text.TabTranslation}###GeneralTranslation"))
        {
            DrawScrolled("###generalTranslationScroll", DrawTranslationSettings);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabAppearance}###GeneralAppearance"))
        {
            DrawScrolled("###generalAppearanceScroll", DrawAppearanceSettings);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{text.TabGameFont}###GeneralGameFont"))
        {
            DrawScrolled("###generalGameFontScroll", DrawGameFontSettings);
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    /// <summary>A sub-tab's content, scrolling when the window is too short for it.</summary>
    private static void DrawScrolled(string id, Action draw)
    {
        if (ImGui.BeginChild(id))
            draw();

        ImGui.EndChild();
    }

    private void DrawTranslationSettings()
    {
        var text = Text;

        Section(text.SectionInterface);
        ImGui.TextUnformatted(text.InterfaceLanguageLabel);
        ImGui.SetNextItemWidth(-1f);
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

        ImGui.TextDisabled(text.InterfaceLanguageHint);

        Checkbox(text.GeneralEnable, _configuration.Enabled, v => _configuration.Enabled = v);

        Section(text.SectionChineseSource);
        ImGui.TextWrapped(text.GeneralSourceHelp);

        if (ImGui.RadioButton(text.VariantTraditional,
                _configuration.Variant == ChineseVariant.Traditional))
        {
            _configuration.Variant = ChineseVariant.Traditional;
            _applySettings();
        }

        ImGui.Indent();
        ImGui.TextDisabled(text.VariantTraditionalHint);
        ImGui.Unindent();

        if (ImGui.RadioButton(text.VariantSimplified,
                _configuration.Variant == ChineseVariant.Simplified))
        {
            _configuration.Variant = ChineseVariant.Simplified;
            _applySettings();
        }

        ImGui.Indent();
        ImGui.TextDisabled(text.VariantSimplifiedHint);
        ImGui.Unindent();

        Checkbox(text.GeneralFallback, _configuration.UseFallbackVariant,
            v => _configuration.UseFallbackVariant = v);
        ImGui.Indent();
        ImGui.TextDisabled(text.GeneralFallbackHint);
        ImGui.Unindent();

        Section(text.SectionConversion);
        ImGui.TextWrapped(text.GeneralConversionHelp);

        if (ImGui.RadioButton(text.ConversionNone,
                _configuration.Conversion == ChineseConversion.None))
        {
            _configuration.Conversion = ChineseConversion.None;
            _applySettings();
        }

        if (ImGui.RadioButton(text.ConversionToTraditional,
                _configuration.Conversion == ChineseConversion.SimplifiedToTraditional))
        {
            _configuration.Conversion = ChineseConversion.SimplifiedToTraditional;
            _applySettings();
        }

        if (ImGui.RadioButton(text.ConversionToSimplified,
                _configuration.Conversion == ChineseConversion.TraditionalToSimplified))
        {
            _configuration.Conversion = ChineseConversion.TraditionalToSimplified;
            _applySettings();
        }

        ImGui.Spacing();
        if (ImGui.Button(text.OpenSetup))
            _openFirstRun();
    }

    private void DrawAppearanceSettings()
    {
        var text = Text;

        Section(text.SectionFontOverlay);
        SliderFloat(text.FontSize, _configuration.FontSize, 12f, 42f, "%.0f px",
            v => _configuration.FontSize = v);
        SliderFloat(text.OverlayOpacityDefault, _configuration.OverlayOpacity, 0f, 1f, "%.2f",
            v => _configuration.OverlayOpacity = v);

        ImGui.TextUnformatted(text.CustomFontPath);
        var fontPath = _configuration.CustomFontPath ?? string.Empty;
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.InputText("##customFontPath", ref fontPath, 512))
        {
            _configuration.CustomFontPath = fontPath;
            _applySettings();
        }

        Section(text.SectionColors);
        ColorEdit(text.ColorNpcName, _configuration.SpeakerNameColor,
            v => _configuration.SpeakerNameColor = v);
        ColorEdit(text.ColorTranslatedText, _configuration.TranslatedTextColor,
            v => _configuration.TranslatedTextColor = v);
        ColorEdit(text.ColorOriginalText, _configuration.OriginalTextColor,
            v => _configuration.OriginalTextColor = v);

        ImGui.TextDisabled(text.GeneralColorHint);

        Section(text.SectionSharedActions);
        if (ImGui.Button(text.UseDefaultColorsAll))
            UseGlobalAppearanceForAll();

        ImGui.SameLine();
        if (ImGui.Button(text.ResetAll))
            ResetAll();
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

        ImGui.TextWrapped(text.GameFontHint);

        if (ImGui.Selectable($"{text.OpenFontGuide}###generalFontGuide"))
            Util.OpenLink(FontSetupUrl);

        ImGui.TextDisabled(FontSetupUrl);

        Section(text.SectionFontPacks);
        ImGui.TextWrapped(text.FontPackHint);

        EnsureFontPackList();
        var active = _fontReplacement.ActivePackId;
        // A pack that was deleted outside the settings leaves its id in the config. The game then
        // uses the original font, so the list shows that as the selection.
        var shown = _fontPacks!.Any(pack => string.Equals(pack.Id, active, StringComparison.Ordinal))
            ? active
            : string.Empty;

        if (ImGui.RadioButton($"{text.UseOriginalFont}###fontPackOriginal", shown.Length == 0))
            SelectFontPack(string.Empty);

        foreach (var pack in _fontPacks!)
        {
            if (ImGui.RadioButton($"{pack.Name}###fontPack{pack.Id}", shown == pack.Id))
                SelectFontPack(pack.Id);

            ImGui.SameLine();
            if (ImGui.SmallButton($"{text.RemoveFontPack}###fontPackRemove{pack.Id}"))
                RemoveFontPack(pack);
        }

        if (_fontPacks!.Count == 0)
            ImGui.TextDisabled(text.FontPacksEmpty);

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
            ImGui.SameLine();
            ImGui.TextDisabled(text.AddingFontPack);
        }
        else if (_downloadTask is not null)
        {
            ImGui.SameLine();
            ImGui.TextDisabled($"{text.DownloadingCjkFont} {_downloadProgress:P0}");
        }

        ImGui.TextWrapped(text.CjkFontHint);
        if (ImGui.Selectable($"{text.CjkFontLicense}###fontLicense"))
            Util.OpenLink(FontPackDownload.LicenseUrl);

        if (_downloadError is not null)
            ImGui.TextWrapped(_downloadError);

        ImGui.TextWrapped(_fontReplacement.Status);

        var selectedPack = shown.Length > 0
            ? _fontPacks!.FirstOrDefault(pack => string.Equals(pack.Id, shown, StringComparison.Ordinal))
            : null;
        if (selectedPack is not null && selectedPack.SmallInGameFamilyList.Count > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, WarningColor);
            ImGui.TextWrapped(string.Format(
                text.FontPackPartialCoverage,
                string.Join(", ", selectedPack.SmallInGameFamilyList)));
            ImGui.PopStyleColor();
        }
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

        ImGui.TextWrapped(_dataSourceText());

        Checkbox(text.DataDownloadOnLoad, _configuration.CheckForDataUpdates,
            v => _configuration.CheckForDataUpdates = v);
        ImGui.TextDisabled(text.DataDownloadOnLoadHint);

        Checkbox(text.DataDownloadBoth, _configuration.DownloadBothVariants,
            v => _configuration.DownloadBothVariants = v);
        ImGui.TextDisabled(text.DataDownloadBothHint);

        var state = _dataUpdater.State;

        if (state.IsBusy)
        {
            if (ImGui.Button(text.Cancel))
                _dataUpdater.Cancel();
        }
        else
        {
            if (ImGui.Button(state.HasUpdate ? text.DownloadUpdate : text.DownloadOrUpdate))
                _dataUpdater.StartUpdate();

            ImGui.SameLine();
            if (ImGui.Button(text.CheckForUpdates))
                _dataUpdater.StartCheck();
        }

        if (state.IsBusy)
            ImGui.ProgressBar(state.Progress, new Vector2(-1f, 0f));

        ImGui.TextWrapped(state.Status);

        if (!string.IsNullOrEmpty(state.LastError))
            ImGui.TextColored(ErrorColor, state.LastError);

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

        ImGui.TextWrapped(text.LogsIntro);

        ImGui.Spacing();
        if (ImGui.Button(text.ShowEveryGroup))
            SetAllLogGroups(true);

        ImGui.SameLine();
        if (ImGui.Button(text.HideEveryDetail))
            SetAllLogGroups(false);

        Section(text.SectionGroups);
        LogGroup(text.LogDialogue, _configuration.LogDialogue,
            v => _configuration.LogDialogue = v,
            text.LogDialogueHint);

        LogGroup(text.LogNativeText, _configuration.LogNativeText,
            v => _configuration.LogNativeText = v,
            text.LogNativeTextHint);

        LogGroup(text.LogSelection, _configuration.LogSelectionDialogs,
            v => _configuration.LogSelectionDialogs = v,
            text.LogSelectionHint);

        LogGroup(text.LogNameplates, _configuration.LogNamePlates,
            v => _configuration.LogNamePlates = v,
            text.LogNameplatesHint);

        LogGroup(text.LogItemNames, _configuration.LogItemNames,
            v => _configuration.LogItemNames = v,
            text.LogItemNamesHint);

        LogGroup(text.LogData, _configuration.LogData,
            v => _configuration.LogData = v,
            text.LogDataHint);

        LogGroup(text.LogPlugin, _configuration.LogPlugin,
            v => _configuration.LogPlugin = v,
            text.LogPluginHint);

#if SINOPHONE_TESTING
        LogGroup("Debug probes", _configuration.LogDiagnostics,
            v => _configuration.LogDiagnostics = v,
            "The testing tab's own messages in developer builds.");
#endif
    }

    private void LogGroup(string label, bool current, Action<bool> setter, string hint)
    {
        Checkbox(label, current, setter);
        ImGui.Indent();
        ImGui.TextDisabled(hint);
        ImGui.Unindent();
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
        ImGui.TextColored(SectionColor, _aboutText());

        ImGui.PushStyleColor(ImGuiCol.Text, WarningColor);
        ImGui.TextWrapped(Text.StatusWarning);
        ImGui.PopStyleColor();

        ImGui.Spacing();
        ImGui.Separator();

        var status = _statusText();
        if (!string.IsNullOrEmpty(status))
            ImGui.TextWrapped(status);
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
