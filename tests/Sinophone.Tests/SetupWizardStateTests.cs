using Sinophone.Display;

namespace Sinophone.Tests;

public class SetupWizardStateTests
{
    [Fact]
    public void ResetFrom_AutoDetectsCanReadChineseWhenNoGlyphsAreMissing()
    {
        var config = new Configuration
        {
            InterfaceLanguage = InterfaceLanguage.TraditionalChinese,
            Variant = ChineseVariant.Traditional,
            UseFallbackVariant = false,
            Conversion = ChineseConversion.None,
        };
        ComponentPresets.Apply(config, ComponentPreset.FullChinese);
        config.NameplateSettings.ShowEnglish = false;

        var state = new SetupWizardState();
        state.ResetFrom(config, missingGlyphCount: 0);

        Assert.Equal(SetupStep.Language, state.CurrentStep);
        Assert.Equal(InterfaceLanguage.TraditionalChinese, state.InterfaceLanguage);
        Assert.Equal(FontCheckChoice.CanReadChinese, state.FontChoice);
        Assert.Equal(ComponentPreset.FullChinese, state.SelectedPreset);
        Assert.False(state.ShowEnglishShortNames);
        Assert.False(state.FontInstalledDuringSetup);
    }

    [Fact]
    public void ResetFrom_LeavesFontQuestionUnansweredWhenGlyphsMissingOrUnreadable()
    {
        var config = new Configuration();
        var state = new SetupWizardState();

        state.ResetFrom(config, missingGlyphCount: 12);
        Assert.Equal(FontCheckChoice.Unanswered, state.FontChoice);

        state.ResetFrom(config, missingGlyphCount: -1);
        Assert.Equal(FontCheckChoice.Unanswered, state.FontChoice);
    }

    [Fact]
    public void SelectFontChoice_SyncsOverlayAndNonOverlayPresets()
    {
        var state = new SetupWizardState();
        state.ResetFrom(new Configuration(), missingGlyphCount: 5);
        Assert.Equal(ComponentPreset.PluginSafe, state.SelectedPreset);

        state.SelectFontChoice(FontCheckChoice.OverlayOnly);
        Assert.Equal(ComponentPreset.OverlayOnly, state.SelectedPreset);

        state.SelectFontChoice(FontCheckChoice.InstallBuiltInFont);
        Assert.Equal(ComponentPreset.PluginSafe, state.SelectedPreset);

        state.SelectFontChoice(FontCheckChoice.OverlayOnly);
        state.SelectFontChoice(FontCheckChoice.CanReadChinese);
        Assert.Equal(ComponentPreset.PluginSafe, state.SelectedPreset);
    }

    [Fact]
    public void CanGoNextAndCanGoTo_EnforceFontCheckBeforeAdvancing()
    {
        var state = new SetupWizardState();
        state.ResetFrom(new Configuration(), missingGlyphCount: 10);

        Assert.False(state.CanGoBack);
        Assert.True(state.CanGoNext(hasActiveFontPack: false));
        Assert.True(state.CanGoTo(SetupStep.FontCheck, hasActiveFontPack: false));
        Assert.False(state.CanGoTo(SetupStep.Variant, hasActiveFontPack: false));

        Assert.True(state.GoNext(hasActiveFontPack: false));
        Assert.Equal(SetupStep.FontCheck, state.CurrentStep);
        Assert.True(state.CanGoBack);
        Assert.False(state.CanGoNext(hasActiveFontPack: false));

        state.SelectFontChoice(FontCheckChoice.InstallBuiltInFont);
        Assert.False(state.CanGoNext(hasActiveFontPack: false));
        Assert.True(state.CanGoNext(hasActiveFontPack: true));

        state.SelectFontChoice(FontCheckChoice.OverlayOnly);
        Assert.True(state.CanGoNext(hasActiveFontPack: false));
        Assert.True(state.CanGoTo(SetupStep.Summary, hasActiveFontPack: false));

        Assert.True(state.GoTo(SetupStep.Summary, hasActiveFontPack: false));
        Assert.False(state.CanGoNext(hasActiveFontPack: true));
    }

    [Theory]
    [InlineData(ComponentPreset.PluginSafe, false, false, false)]
    [InlineData(ComponentPreset.OverlayOnly, false, false, false)]
    [InlineData(ComponentPreset.PluginSafe, true, false, true)]
    [InlineData(ComponentPreset.PluginSafe, true, true, false)]
    [InlineData(ComponentPreset.FullChinese, false, false, true)]
    [InlineData(ComponentPreset.StoryOnly, false, false, true)]
    public void NeedsGameRestart_ReflectsNewFontPackOrFullNativePages(
        ComponentPreset preset,
        bool fontInstalledDuringSetup,
        bool fontAlreadyActive,
        bool expectedRestart)
    {
        var state = new SetupWizardState
        {
            SelectedPreset = preset,
            FontInstalledDuringSetup = fontInstalledDuringSetup,
        };

        Assert.Equal(expectedRestart, state.NeedsGameRestart(fontAlreadyActive));
    }

    [Fact]
    public void ApplyTo_WritesAllChoicesPresetAndBilingualShortNames()
    {
        var config = new Configuration();
        var state = new SetupWizardState
        {
            InterfaceLanguage = InterfaceLanguage.SimplifiedChinese,
            UseFallbackVariant = false,
            Conversion = ChineseConversion.TraditionalToSimplified,
            SelectedPreset = ComponentPreset.PluginSafe,
            ShowEnglishShortNames = false,
        };
        state.SelectVariant(ChineseVariant.Simplified);

        state.ApplyTo(config);

        Assert.True(config.FirstRunCompleted);
        Assert.Equal(InterfaceLanguage.SimplifiedChinese, config.InterfaceLanguage);
        Assert.Equal(ChineseVariant.Simplified, config.Variant);
        Assert.False(config.UseFallbackVariant);
        Assert.Equal(ChineseConversion.TraditionalToSimplified, config.Conversion);
        Assert.Equal(DisplayMode.InGameText, config.TalkSettings.Mode);
        Assert.False(config.NameplateSettings.ShowEnglish);
        Assert.False(config.ItemNameSettings.ShowEnglish);
        Assert.False(config.ActionSettings.ShowEnglish);
        Assert.False(config.MapSettings.ShowEnglish);
    }
}
