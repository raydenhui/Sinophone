namespace Sinophone.Display;

public enum SetupStep
{
    Language = 0,
    FontCheck = 1,
    Variant = 2,
    Preset = 3,
    Summary = 4,
}

public enum FontCheckChoice
{
    Unanswered,
    CanReadChinese,
    InstallBuiltInFont,
    OverlayOnly,
}

/// <summary>
/// Tracks and applies the multi-step first-run setup wizard choices without ImGui dependencies.
/// </summary>
public sealed class SetupWizardState
{
    public SetupStep CurrentStep { get; private set; } = SetupStep.Language;

    public InterfaceLanguage InterfaceLanguage { get; set; } = InterfaceLanguage.Auto;

    public FontCheckChoice FontChoice { get; private set; } = FontCheckChoice.Unanswered;

    public ChineseVariant Variant { get; private set; } = ChineseVariant.Traditional;

    public bool UseFallbackVariant { get; set; } = true;

    public ChineseConversion Conversion { get; set; } = ChineseConversion.None;

    public ComponentPreset SelectedPreset { get; set; } = ComponentPreset.PluginSafe;

    public bool ShowEnglishShortNames { get; set; } = true;

    public bool FontInstalledDuringSetup { get; set; }

    public ChineseVariant SelectedFontPackVariant { get; set; } = ChineseVariant.Traditional;

    public bool CanGoBack => CurrentStep > SetupStep.Language;

    public void ResetFrom(Configuration config, int missingGlyphCount)
    {
        CurrentStep = SetupStep.Language;
        InterfaceLanguage = config.InterfaceLanguage;
        Variant = config.Variant;
        SelectedFontPackVariant = config.Variant;
        UseFallbackVariant = config.UseFallbackVariant;
        Conversion = config.Conversion;
        ShowEnglishShortNames = config.NameplateSettings.ShowEnglish;
        SelectedPreset = ComponentPresets.DetectActivePreset(config) ?? ComponentPreset.PluginSafe;
        FontChoice = missingGlyphCount == 0
            ? FontCheckChoice.CanReadChinese
            : FontCheckChoice.Unanswered;
        FontInstalledDuringSetup = false;
    }

    public void SelectFontChoice(FontCheckChoice choice)
    {
        FontChoice = choice;
        if (choice == FontCheckChoice.OverlayOnly)
        {
            SelectedPreset = ComponentPreset.OverlayOnly;
        }
        else if (choice is FontCheckChoice.CanReadChinese or FontCheckChoice.InstallBuiltInFont
                 && SelectedPreset == ComponentPreset.OverlayOnly)
        {
            SelectedPreset = ComponentPreset.PluginSafe;
        }
    }

    public void SelectVariant(ChineseVariant variant)
    {
        Variant = variant;
        SelectedFontPackVariant = variant;
    }

    public bool CanGoNext(bool hasActiveFontPack)
        => CurrentStep switch
        {
            SetupStep.FontCheck => FontChoice is FontCheckChoice.CanReadChinese or FontCheckChoice.OverlayOnly
                                   || (FontChoice == FontCheckChoice.InstallBuiltInFont && hasActiveFontPack),
            SetupStep.Summary => false,
            _ => true,
        };

    public bool CanGoTo(SetupStep target, bool hasActiveFontPack)
    {
        if (target <= CurrentStep)
            return true;

        var step = CurrentStep;
        while (step < target)
        {
            if (!CanAdvanceFrom(step, hasActiveFontPack))
                return false;
            step++;
        }

        return true;
    }

    public bool GoNext(bool hasActiveFontPack)
    {
        if (!CanGoNext(hasActiveFontPack))
            return false;

        CurrentStep++;
        return true;
    }

    public bool GoBack()
    {
        if (!CanGoBack)
            return false;

        CurrentStep--;
        return true;
    }

    public bool GoTo(SetupStep target, bool hasActiveFontPack)
    {
        if (!CanGoTo(target, hasActiveFontPack))
            return false;

        CurrentStep = target;
        return true;
    }

    public bool NeedsGameRestart(bool isBuiltInFontAlreadyActive)
        => (FontInstalledDuringSetup && !isBuiltInFontAlreadyActive)
           || SelectedPreset is ComponentPreset.FullChinese or ComponentPreset.StoryOnly;

    public void ApplyTo(Configuration config)
    {
        config.InterfaceLanguage = InterfaceLanguage;
        config.Variant = Variant;
        config.UseFallbackVariant = UseFallbackVariant;
        config.Conversion = Conversion;

        ComponentPresets.Apply(config, SelectedPreset);

        foreach (var descriptor in SurfaceRegistry.InCategory(SurfaceCategory.NamesWorld))
            config.SurfaceSettingsFor(descriptor.Surface).ShowEnglish = ShowEnglishShortNames;

        config.FirstRunCompleted = true;
    }

    private bool CanAdvanceFrom(SetupStep step, bool hasActiveFontPack)
        => step switch
        {
            SetupStep.FontCheck => FontChoice is FontCheckChoice.CanReadChinese or FontCheckChoice.OverlayOnly
                                   || (FontChoice == FontCheckChoice.InstallBuiltInFont && hasActiveFontPack),
            SetupStep.Summary => false,
            _ => true,
        };
}
