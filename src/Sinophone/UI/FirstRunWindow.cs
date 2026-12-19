using Action = System.Action;
using Dalamud.Interface.ImGuiFileDialog;
using Sinophone.Display;

namespace Sinophone.UI;

/// <summary>
/// Multi-step setup wizard matching <see cref="ConfigWindow"/>'s layout, including
/// instant language selection and a live native FFXIV window font check.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class FirstRunWindow : Window, IDisposable
{
    private const float FooterHeight = 42f;
    private const float FooterBackButtonWidth = 110f;
    private const float FooterActionButtonWidth = 148f;
    private const float FooterButtonGap = 12f;

    internal readonly record struct FooterLayout(
        float ActionX,
        bool ActionOnSameLine,
        bool ShowBlockedHintRow);

    /// <summary>
    /// Computes footer action-button placement from actual widget bounds so the Next button
    /// neither calls <c>SameLine</c> on an empty row nor overlaps the blocked-hint text.
    /// </summary>
    internal static FooterLayout ComputeFooterLayout(
        float contentMinX,
        float contentMaxX,
        float backButtonRightX,
        bool hasBackButton,
        bool showBlockedHint)
    {
        var actionX = MathF.Max(contentMinX, contentMaxX - FooterActionButtonWidth);
        var actionOnSameLine = hasBackButton && actionX > backButtonRightX + FooterButtonGap;
        return new FooterLayout(actionX, actionOnSameLine, showBlockedHint);
    }

    private static readonly (InterfaceLanguage Language, string NativeLabel)[] LanguageChoices =
    [
        (InterfaceLanguage.Auto, ""),
        (InterfaceLanguage.English, "English"),
        (InterfaceLanguage.SimplifiedChinese, "简体中文"),
        (InterfaceLanguage.TraditionalChinese, "繁體中文"),
        (InterfaceLanguage.Japanese, "日本語"),
    ];

    private static readonly ComponentPreset[] OrderedPresets =
    [
        ComponentPreset.PluginSafe,
        ComponentPreset.FullChinese,
        ComponentPreset.StoryOnly,
        ComponentPreset.OverlayOnly,
    ];

    private readonly Configuration _configuration;
    private readonly InterfaceText _text;
    private readonly FontManager _fontManager;
    private readonly FontReplacementService _fontReplacement;
    private readonly NativeRawDataStore _rawStore;
    private readonly NativeFontCheckPreview _nativeFontPreview;
    private readonly PluginLog _log;
    private readonly Action _applySettings;
    private readonly Action _onFinishSetup;
    private readonly FileDialogManager _fileDialog = new();
    private readonly SetupWizardState _state = new();
    private readonly CancellationTokenSource _disposeCts = new();

    private SetupStep _lastRenderedStep = SetupStep.Language;
    private List<FontPackInfo>? _fontPacks;
    private int _fontPacksVersion = -1;
    private Task<FontPackImport>? _fontDownloadTask;
    private Task<FontPackImport>? _fontImportTask;
    private float _fontDownloadProgress;
    private string? _fontActionError;
    private bool _disposed;

    public FirstRunWindow(
        Configuration configuration,
        InterfaceText text,
        FontManager fontManager,
        FontReplacementService fontReplacement,
        NativeRawDataStore rawStore,
        NativeFontCheckPreview nativeFontPreview,
        PluginLog log,
        Action applySettings,
        Action onFinishSetup)
        : base("Sinophone Setup###SinophoneFirstRun", ImGuiWindowFlags.NoCollapse)
    {
        _configuration = configuration;
        _text = text;
        _fontManager = fontManager;
        _fontReplacement = fontReplacement;
        _rawStore = rawStore;
        _nativeFontPreview = nativeFontPreview;
        _log = log;
        _applySettings = applySettings;
        _onFinishSetup = onFinishSetup;

        Size = new Vector2(760f, 560f);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(680f, 500f),
            MaximumSize = new Vector2(1280f, 960f),
        };
        AllowPinning = false;
        ShowCloseButton = true;
        RespectCloseHotkey = true;
    }

    public void Open()
    {
        _state.ResetFrom(_configuration);
        _lastRenderedStep = _state.CurrentStep;
        _fontPacks = null;
        _fontActionError = null;
        IsOpen = true;
        _log.Info("First-run setup opened.");
    }

    public override void OnClose()
    {
        _nativeFontPreview.Hide();
        base.OnClose();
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
        _fontManager.EnsureUiFont();
        _fontManager.EnsureCjkUiFont();
        var uiFont = _fontManager.UiHandle;
        using var font = uiFont is { Available: true } ? uiFont.Push() : null;

        _fileDialog.Draw();
        ConsumeFontTasks();
        SyncStepPreviewState();

        if (_state.CurrentStep == SetupStep.FontCheck)
            _nativeFontPreview.Tick();

        var activePack = FindActiveFontPack();

        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 5f);
        try
        {
            DrawSidebar(activePack is not null);
            ImGui.SameLine();
            DrawMainPane(activePack);
        }
        finally
        {
            ImGui.PopStyleVar(2);
        }
    }

    private void SyncStepPreviewState()
    {
        var current = _state.CurrentStep;
        if (current == _lastRenderedStep)
            return;

        if (_lastRenderedStep == SetupStep.FontCheck && current != SetupStep.FontCheck)
            _nativeFontPreview.Hide();
        else if (current == SetupStep.FontCheck)
        {
            _nativeFontPreview.Show();
        }

        _lastRenderedStep = current;
    }

    private void DrawSidebar(bool hasActivePack)
    {
        var text = _text.Strings;
        if (!ImGui.BeginChild("###sinophoneSetupSidebar", new Vector2(UiTheme.SidebarWidth, 0f), true))
        {
            ImGui.EndChild();
            return;
        }

        ImGui.TextColored(UiTheme.SectionColor, "Sinophone");
        ImGui.TextDisabled(text.SetupSubtitle);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        DrawStepNavItem(SetupStep.Language, FontAwesomeIcon.Globe, text.SetupStepLanguage, hasActivePack);
        DrawStepNavItem(SetupStep.FontCheck, FontAwesomeIcon.Font, text.SetupStepFont, hasActivePack);
        DrawStepNavItem(SetupStep.Variant, FontAwesomeIcon.Language, text.SetupStepSource, hasActivePack);
        DrawStepNavItem(SetupStep.Preset, FontAwesomeIcon.ThLarge, text.SetupStepMode, hasActivePack);
        DrawStepNavItem(SetupStep.Summary, FontAwesomeIcon.CheckCircle, text.SetupStepSummary, hasActivePack);

        var footerHeight = ImGui.GetFrameHeightWithSpacing() * 2f + 8f;
        var remaining = ImGui.GetContentRegionAvail().Y - footerHeight;
        if (remaining > 0f)
            ImGui.Dummy(new Vector2(0f, remaining));

        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.Button($"{text.SetupSkip}###setupSkip", new Vector2(-1f, 0f)))
        {
            _nativeFontPreview.Hide();
            ComponentPresets.Apply(_configuration, ComponentPreset.OverlayOnly);
            _configuration.FirstRunCompleted = false;
            _log.Info("First-run setup deferred; Overlay-only preset applied.");
            _onFinishSetup();
            IsOpen = false;
        }

        ImGui.EndChild();
    }

    private void DrawStepNavItem(SetupStep step, FontAwesomeIcon icon, string label, bool hasActivePack)
    {
        var isCurrent = _state.CurrentStep == step;
        var isCompleted = step < _state.CurrentStep;
        var canVisit = _state.CanGoTo(step, hasActivePack);
        var colorOverride = isCompleted ? UiTheme.ActiveGreenColor : (Vector4?)null;

        ImGui.BeginDisabled(!canVisit && !isCurrent);
        if (UiTheme.DrawSidebarNavItem(_fontManager, $"setupStep_{step}", icon, $"{(int)step + 1}. {label}", isCurrent, colorOverride))
            _state.GoTo(step, hasActivePack);
        ImGui.EndDisabled();
    }

    private void DrawMainPane(FontPackInfo? activePack)
    {
        if (!ImGui.BeginChild("###sinophoneSetupMain", Vector2.Zero, false))
        {
            ImGui.EndChild();
            return;
        }

        var hasActivePack = activePack is not null;
        var showBlockedHint = _state.CurrentStep == SetupStep.FontCheck && !_state.CanGoNext(hasActivePack);
        var footerHeight = showBlockedHint
            ? FooterHeight + ImGui.GetTextLineHeightWithSpacing() * 2f
            : FooterHeight;

        var contentHeight = Math.Max(120f, ImGui.GetContentRegionAvail().Y - footerHeight);
        if (ImGui.BeginChild("###sinophoneSetupBody", new Vector2(0f, contentHeight), false))
        {
            switch (_state.CurrentStep)
            {
                case SetupStep.Language:
                    DrawLanguageStep();
                    break;
                case SetupStep.FontCheck:
                    DrawFontCheckStep(activePack);
                    break;
                case SetupStep.Variant:
                    DrawVariantStep();
                    break;
                case SetupStep.Preset:
                    DrawPresetStep();
                    break;
                case SetupStep.Summary:
                    DrawSummaryStep(activePack);
                    break;
            }
        }

        ImGui.EndChild();

        ImGui.Separator();
        ImGui.Spacing();
        DrawFooter(hasActivePack, showBlockedHint);

        ImGui.EndChild();
    }

    private void DrawFooter(bool hasActivePack, bool showBlockedHint)
    {
        var text = _text.Strings;

        if (showBlockedHint)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, UiTheme.MutedTextColor);
            ImGui.TextWrapped(text.SetupFontNextBlockedHint);
            ImGui.PopStyleColor();
            ImGui.Spacing();
        }

        var contentMinX = ImGui.GetWindowContentRegionMin().X;
        var contentMaxX = ImGui.GetWindowContentRegionMax().X;
        var backButtonRightX = contentMinX;

        if (_state.CanGoBack)
        {
            if (ImGui.Button($"{text.SetupBack}###setupBack", new Vector2(FooterBackButtonWidth, 0f)))
                _state.GoBack();

            backButtonRightX = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X;
        }

        var layout = ComputeFooterLayout(
            contentMinX,
            contentMaxX,
            backButtonRightX,
            _state.CanGoBack,
            showBlockedHint);

        if (layout.ActionOnSameLine)
            ImGui.SameLine(layout.ActionX);
        else
            ImGui.SetCursorPosX(layout.ActionX);

        if (_state.CurrentStep == SetupStep.Summary)
        {
            if (UiTheme.DrawAccentButton($"{text.SetupFinish}###setupFinish", new Vector2(FooterActionButtonWidth, 0f)))
            {
                _nativeFontPreview.Hide();
                _state.ApplyTo(_configuration);
                _log.Info(
                    "First-run setup finished: Language={Language}, Variant={Variant}, Preset={Preset}, FontChoice={FontChoice}.",
                    _state.InterfaceLanguage,
                    _state.Variant,
                    _state.SelectedPreset,
                    _state.FontChoice);
                _onFinishSetup();
                IsOpen = false;
            }

            return;
        }

        var canAdvance = _state.CanGoNext(hasActivePack);
        ImGui.BeginDisabled(!canAdvance);
        if (UiTheme.DrawAccentButton($"{text.SetupNext}###setupNext", new Vector2(FooterActionButtonWidth, 0f)))
            _state.GoNext(hasActivePack);
        ImGui.EndDisabled();
    }

    private void DrawLanguageStep()
    {
        var text = _text.Strings;

        UiTheme.DrawCard(_fontManager, "setupWelcome", text.SetupOverviewTitle, () =>
        {
            ImGui.TextWrapped(text.SetupOverviewBody);
        }, FontAwesomeIcon.InfoCircle);

        ImGui.Spacing();

        UiTheme.DrawCard(_fontManager, "setupLanguage", text.SetupLanguageTitle, () =>
        {
            ImGui.TextDisabled(text.SetupLanguageIntro);
            ImGui.Spacing();

            foreach (var (language, nativeLabel) in LanguageChoices)
            {
                var display = language == InterfaceLanguage.Auto
                    ? text.InterfaceLanguageAuto
                    : nativeLabel;
                var selected = _state.InterfaceLanguage == language;

                var cjkFont = _fontManager.CjkUiHandle;
                using var _ = language is InterfaceLanguage.SimplifiedChinese
                                  or InterfaceLanguage.TraditionalChinese
                                  or InterfaceLanguage.Japanese
                                  && cjkFont is { Available: true }
                    ? cjkFont.Push()
                    : null;

                if (ImGui.RadioButton($"{display}###setupLang_{language}", selected) && !selected)
                {
                    _state.InterfaceLanguage = language;
                    _configuration.InterfaceLanguage = language;
                    _applySettings();
                }
            }
        }, FontAwesomeIcon.Globe);
    }

    private void DrawFontCheckStep(FontPackInfo? activePack)
    {
        var text = _text.Strings;

        UiTheme.DrawCard(_fontManager, "setupFontPreview", text.SetupFontPreviewTitle, () =>
        {
            ImGui.TextWrapped(text.SetupFontPreviewInstructions);
            ImGui.Spacing();

            if (!_nativeFontPreview.CanShowNativeWindow)
            {
                UiTheme.DrawAlertBanner(_fontManager, UiTheme.WarningColor, FontAwesomeIcon.ExclamationTriangle,
                    text.SetupFontLoginRequired);
                ImGui.Spacing();
            }

            ImGui.TextDisabled(text.SetupFontReferenceLabel);
            var cjkFont = _fontManager.CjkUiHandle;
            if (ImGui.BeginChild("###fontRefBox", new Vector2(-1f, 68f), true))
            {
                using var _ = cjkFont is { Available: true } ? cjkFont.Push() : null;
                ImGui.TextUnformatted(NativeFontCheckPreview.SampleText);
            }

            ImGui.EndChild();
            ImGui.Spacing();

            ImGui.BeginDisabled(!_nativeFontPreview.CanShowNativeWindow);
            if (ImGui.Button($"{text.SetupFontShowNative}###setupShowNativeHint"))
            {
                _nativeFontPreview.Show();
            }

            ImGui.EndDisabled();
        }, FontAwesomeIcon.Eye);

        ImGui.Spacing();

        UiTheme.DrawCard(_fontManager, "setupFontQuestion", text.SetupFontQuestion, () =>
        {
            FontChoiceOption(FontCheckChoice.CanReadChinese, text.SetupFontYes, text.SetupFontYesHint);
            FontChoiceOption(FontCheckChoice.InstallBuiltInFont, text.SetupFontNo, text.SetupFontNoHint);
            FontChoiceOption(FontCheckChoice.OverlayOnly, text.SetupFontOverlay, text.SetupFontOverlayHint);
        }, FontAwesomeIcon.QuestionCircle);

        if (_state.FontChoice == FontCheckChoice.InstallBuiltInFont)
        {
            ImGui.Spacing();
            DrawInlineFontInstaller(activePack);
        }
    }

    private void FontChoiceOption(FontCheckChoice choice, string label, string hint)
    {
        if (ImGui.RadioButton($"{label}###setupFontChoice_{choice}", _state.FontChoice == choice))
            _state.SelectFontChoice(choice);

        ImGui.Indent();
        ImGui.TextDisabled(hint);
        ImGui.Unindent();
    }

    private void DrawInlineFontInstaller(FontPackInfo? activePack)
    {
        var text = _text.Strings;
        EnsureFontPacksLoaded();

        UiTheme.DrawCard(_fontManager, "setupFontInstaller", text.SetupFontInstallTitle, () =>
        {
            if (_configuration.PenumbraSuppliesFonts)
            {
                UiTheme.DrawAlertBanner(_fontManager, UiTheme.WarningColor, FontAwesomeIcon.InfoCircle,
                    text.SetupFontPenumbraHint);
                ImGui.Spacing();
            }

            var busy = _fontDownloadTask is not null || _fontImportTask is not null;
            ImGui.BeginDisabled(busy);
            if (UiTheme.DrawAccentButton($"{text.SetupFontDownloadButton}###setupDownloadCjkFont"))
                StartFontDownload();

            ImGui.SameLine();
            if (ImGui.Button($"{text.AddFontPack}###setupImportFontPack"))
                ChooseFontPack();
            ImGui.EndDisabled();

            if (_fontImportTask is not null)
            {
                ImGui.Spacing();
                ImGui.TextDisabled(text.AddingFontPack);
            }
            else if (_fontDownloadTask is not null)
            {
                ImGui.Spacing();
                ImGui.ProgressBar(_fontDownloadProgress, new Vector2(-1f, 0f),
                    $"{text.DownloadingCjkFont} {_fontDownloadProgress:P0}");
            }

            if (_fontActionError is not null)
            {
                ImGui.Spacing();
                ImGui.TextColored(UiTheme.ErrorColor, _fontActionError);
            }

            if (_fontPacks is { Count: > 0 })
            {
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                var activeId = _fontReplacement.ActivePackId;
                foreach (var pack in _fontPacks)
                {
                    if (ImGui.RadioButton($"{pack.Name}###setupExistingPack_{pack.Id}", activeId == pack.Id))
                    {
                        _configuration.ActiveFontPack = pack.Id;
                        _state.FontInstalledDuringSetup = true;
                        _applySettings();
                    }
                }

                if (activePack is not null)
                {
                    ImGui.Spacing();
                    if (_fontReplacement.IsAppliedPack(activePack.Id))
                    {
                        UiTheme.DrawStatusPill(UiTheme.ActiveGreenColor, _fontReplacement.Status);
                    }
                    else
                    {
                        UiTheme.DrawStatusPill(UiTheme.ActiveGreenColor,
                            string.Format(text.SetupFontReadyPending, activePack.Name));
                        ImGui.Spacing();
                        ImGui.BeginDisabled(_fontReplacement.IsReloading || _configuration.PenumbraSuppliesFonts);
                        if (UiTheme.DrawAccentButton($"{text.FontApplyReload}###setupApplyReloadFont"))
                            _fontReplacement.ApplyAndReload(true);
                        ImGui.EndDisabled();
                    }
                }
            }
        }, FontAwesomeIcon.Download);
    }

    private void DrawVariantStep()
    {
        var text = _text.Strings;

        UiTheme.DrawCard(_fontManager, "setupVariant", text.SectionChineseSource, () =>
        {
            ImGui.TextWrapped(text.GeneralSourceHelp);
            ImGui.Spacing();

            if (ImGui.RadioButton($"{text.VariantTraditional}###setupVarTc",
                    _state.Variant == ChineseVariant.Traditional))
            {
                _state.SelectVariant(ChineseVariant.Traditional);
            }

            ImGui.Indent();
            ImGui.TextDisabled(text.VariantTraditionalHint);
            ImGui.Unindent();
            ImGui.Spacing();

            if (ImGui.RadioButton($"{text.VariantSimplified}###setupVarSc",
                    _state.Variant == ChineseVariant.Simplified))
            {
                _state.SelectVariant(ChineseVariant.Simplified);
            }

            ImGui.Indent();
            ImGui.TextDisabled(text.VariantSimplifiedHint);
            ImGui.Unindent();
        }, FontAwesomeIcon.List);

        ImGui.Spacing();

        UiTheme.DrawCard(_fontManager, "setupConversion", text.SectionConversion, () =>
        {
            var fallback = _state.UseFallbackVariant;
            if (ImGui.Checkbox($"{text.GeneralFallback}###setupFallback", ref fallback))
                _state.UseFallbackVariant = fallback;

            ImGui.Indent();
            ImGui.TextDisabled(text.GeneralFallbackHint);
            ImGui.Unindent();
            ImGui.Spacing();

            ImGui.TextWrapped(text.GeneralConversionHelp);
            ImGui.SetNextItemWidth(260f);
            if (ImGui.BeginCombo("##setupConversion", ConversionLabel(_state.Conversion)))
            {
                foreach (var option in new[]
                         {
                             ChineseConversion.None,
                             ChineseConversion.SimplifiedToTraditional,
                             ChineseConversion.TraditionalToSimplified,
                         })
                {
                    var selected = _state.Conversion == option;
                    if (ImGui.Selectable(ConversionLabel(option), selected) && !selected)
                        _state.Conversion = option;
                }

                ImGui.EndCombo();
            }

            ImGui.Spacing();
            ImGui.TextDisabled(text.SetupSourceDataNote);
        }, FontAwesomeIcon.Sync);
    }

    private void DrawPresetStep()
    {
        var text = _text.Strings;

        UiTheme.DrawCard(_fontManager, "setupPresets", text.SectionPresets, () =>
        {
            ImGui.TextDisabled(text.PresetsHint);
            ImGui.Spacing();

            foreach (var preset in OrderedPresets)
            {
                var (title, hint, recommended, restartNeeded) = DescribePreset(preset);
                var selected = _state.SelectedPreset == preset;
                if (ImGui.RadioButton($"{title}###setupPreset_{preset}", selected))
                    _state.SelectedPreset = preset;

                if (recommended)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(UiTheme.ActiveGreenColor, $"[{text.SetupBadgeRecommended}]");
                }

                ImGui.SameLine();
                ImGui.TextColored(
                    restartNeeded ? UiTheme.WarningColor : UiTheme.MutedTextColor,
                    restartNeeded ? $"[{text.SetupBadgeRestartRequired}]" : $"[{text.SetupBadgeNoRestart}]");

                ImGui.Indent();
                ImGui.TextDisabled(hint);
                ImGui.Unindent();
                ImGui.Spacing();
            }

            if (_state.SelectedPreset != ComponentPreset.OverlayOnly)
            {
                ImGui.Separator();
                ImGui.Spacing();
                var showEn = _state.ShowEnglishShortNames;
                if (ImGui.Checkbox($"{text.SetupShowEnglishShortNames}###setupShowEn", ref showEn))
                    _state.ShowEnglishShortNames = showEn;

                ImGui.Indent();
                ImGui.TextDisabled(text.SetupShowEnglishShortNamesHint);
                ImGui.Unindent();
            }
        }, FontAwesomeIcon.ThLarge);
    }

    private void DrawSummaryStep(FontPackInfo? activePack)
    {
        var text = _text.Strings;

        UiTheme.DrawCard(_fontManager, "setupSummary", text.SetupSummaryTitle, () =>
        {
            if (ImGui.BeginTable("###setupSummaryTable", 2,
                    ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("Setting", ImGuiTableColumnFlags.WidthFixed, 170f);
                ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch);

                SummaryRow(text.SetupSummaryLanguage, LanguageDisplay(_state.InterfaceLanguage));
                SummaryRow(text.SetupSummaryFont, FontSummaryText(activePack));
                SummaryRow(text.SetupSummarySource,
                    _state.Variant == ChineseVariant.Traditional ? text.VariantTraditional : text.VariantSimplified);
                SummaryRow(text.SetupSummaryMode, DescribePreset(_state.SelectedPreset).Title);

                if (_state.SelectedPreset != ComponentPreset.OverlayOnly)
                {
                    SummaryRow(
                        text.SetupSummaryBilingual,
                        _state.ShowEnglishShortNames ? text.SetupSummaryBilingualOn : text.SetupSummaryBilingualOff);
                }

                SummaryRow(text.SetupSummaryData, _rawStore.Status);
                ImGui.EndTable();
            }

            if (_state.NeedsGameRestart(_fontReplacement.IsAppliedPack(_fontReplacement.ActivePackId)))
            {
                ImGui.Spacing();
                UiTheme.DrawAlertBanner(_fontManager, UiTheme.WarningColor, FontAwesomeIcon.ExclamationTriangle,
                    text.SetupSummaryRestartNote);
            }
        }, FontAwesomeIcon.CheckCircle);
    }

    private static void SummaryRow(string label, string value)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextDisabled(label);
        ImGui.TableNextColumn();
        ImGui.TextWrapped(value);
    }

    private string FontSummaryText(FontPackInfo? activePack)
    {
        var text = _text.Strings;
        if (_state.FontChoice == FontCheckChoice.OverlayOnly)
            return text.SetupSummaryFontOverlay;

        if (_state.FontChoice == FontCheckChoice.InstallBuiltInFont)
        {
            var packId = activePack?.Id ?? _fontReplacement.ActivePackId;
            var packName = activePack?.Name ?? packId;
            return _fontReplacement.IsAppliedPack(packId)
                ? $"{packName} ({text.StatusActive})"
                : string.Format(text.SetupFontReadyPending, packName);
        }

        return text.SetupSummaryFontExisting;
    }

    private (string Title, string Hint, bool Recommended, bool RestartNeeded) DescribePreset(ComponentPreset preset)
    {
        var text = _text.Strings;
        return preset switch
        {
            ComponentPreset.PluginSafe => (text.PresetPluginSafe, text.PresetPluginSafeHint, true, true),
            ComponentPreset.FullChinese => (text.PresetFullChinese, text.PresetFullChineseHint, false, true),
            ComponentPreset.StoryOnly => (text.PresetStoryOnly, text.PresetStoryOnlyHint, false, true),
            _ => (text.PresetOverlayOnly, text.PresetOverlayOnlyHint, false, false),
        };
    }

    private string LanguageDisplay(InterfaceLanguage language)
    {
        var text = _text.Strings;
        return language switch
        {
            InterfaceLanguage.English => text.LanguageEnglish,
            InterfaceLanguage.SimplifiedChinese => text.LanguageSimplifiedChinese,
            InterfaceLanguage.TraditionalChinese => text.LanguageTraditionalChinese,
            InterfaceLanguage.Japanese => text.LanguageJapanese,
            _ => text.InterfaceLanguageAuto,
        };
    }

    private string ConversionLabel(ChineseConversion conversion)
    {
        var text = _text.Strings;
        return conversion switch
        {
            ChineseConversion.SimplifiedToTraditional => text.ConversionToTraditional,
            ChineseConversion.TraditionalToSimplified => text.ConversionToSimplified,
            _ => text.ConversionNone,
        };
    }

    private void EnsureFontPacksLoaded()
    {
        var version = _fontReplacement.PackListVersion;
        if (_fontPacks is not null && _fontPacksVersion == version)
            return;

        _fontPacks = _fontReplacement.ListVisiblePacks().ToList();
        _fontPacksVersion = version;
    }

    private FontPackInfo? FindActiveFontPack()
    {
        var activeId = _fontReplacement.ActivePackId;
        if (string.IsNullOrEmpty(activeId))
            return null;

        EnsureFontPacksLoaded();
        foreach (var pack in _fontPacks!)
        {
            if (string.Equals(pack.Id, activeId, StringComparison.Ordinal))
                return pack;
        }

        return null;
    }

    private void StartFontDownload()
    {
        if (_disposed || _fontDownloadTask is not null)
            return;

        _fontActionError = null;
        _fontDownloadProgress = 0f;
        var token = _disposeCts.Token;
        _fontDownloadTask = Task.Run(() => FontPackDownload.DownloadAndImportAsync(
            _fontReplacement.Packs,
            progress => _fontDownloadProgress = progress,
            token), token);
    }

    private void ChooseFontPack()
    {
        _fileDialog.OpenFileDialog(_text.Strings.AddFontPack, ".ttmp2", (ok, path) =>
        {
            if (_disposed || !ok || string.IsNullOrWhiteSpace(path) || _fontImportTask is not null)
                return;

            _fontActionError = null;
            _fontImportTask = Task.Run(() => _fontReplacement.Import(path));
        });
    }

    private void ConsumeFontTasks()
    {
        if (_disposed)
            return;

        if (_fontDownloadTask is { IsCompleted: true } download)
        {
            _fontDownloadTask = null;
            if (download.IsCanceled)
                return;

            if (download.IsFaulted)
            {
                _fontActionError = download.Exception?.GetBaseException().Message ?? "Font pack download failed.";
                return;
            }

            var result = download.Result;
            _fontPacks = null;
            EnsureFontPacksLoaded();
            if (result is { Success: true, Pack: not null })
            {
                _configuration.ActiveFontPack = result.Pack.Id;
                _state.FontInstalledDuringSetup = true;
                _applySettings();
            }
            else
            {
                _fontActionError = result.Message;
            }
        }

        if (_fontImportTask is { IsCompleted: true } import)
        {
            _fontImportTask = null;
            if (import.IsCanceled)
                return;

            if (import.IsFaulted)
            {
                _fontActionError = import.Exception?.GetBaseException().Message ?? "Font pack import failed.";
                return;
            }

            var result = import.Result;
            _fontPacks = null;
            EnsureFontPacksLoaded();
            if (result is { Success: true, Pack: not null })
            {
                _configuration.ActiveFontPack = result.Pack.Id;
                _state.FontInstalledDuringSetup = true;
                _applySettings();
            }
            else
            {
                _fontActionError = result.Message;
            }
        }
    }
}
