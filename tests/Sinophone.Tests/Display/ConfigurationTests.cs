using Sinophone.Display;

namespace Sinophone.Tests;

public class ConfigurationTests
{
    [Fact]
    public void Defaults_AreSensible()
    {
        var config = new Configuration();

        Assert.True(config.Enabled);
        Assert.Equal(ChineseVariant.Traditional, config.Variant);
        Assert.Equal(ChineseConversion.None, config.Conversion);
        // Off by default: loading both variants doubles load time for a few lines.
        Assert.False(config.UseFallbackVariant);
        Assert.True(config.DownloadBothVariants);
        Assert.Equal(DisplayMode.Overlay, config.TalkSettings.Mode);
        Assert.True(config.TalkSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Overlay, config.SubtitleSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.SelectionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.BattleTalkSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ChatBubblesSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.NameplateSettings.Mode);
        Assert.True(config.NameplateSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.CollectibleNameSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ItemNameSettings.Mode);
        Assert.True(config.ItemNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.ItemDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.ActionSettings.Mode);
        Assert.True(config.ActionSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.ActionDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.StatusNameSettings.Mode);
        Assert.True(config.StatusNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.StatusDescriptionSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.MapSettings.Mode);
        Assert.True(config.MapSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.MenuSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.QuestSettings.Mode);
        Assert.False(config.QuestSettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.QuestDetailSettings.Mode);
        Assert.Equal(DisplayMode.Off, config.DutySettings.Mode);
        Assert.False(config.DutySettings.ShowEnglish);
        Assert.Equal(DisplayMode.Off, config.DutyDescriptionSettings.Mode);
        Assert.True(config.ShowSpeakerName);
        Assert.Equal(new System.Numerics.Vector4(1f, 0.84f, 0.35f, 1f), config.SpeakerNameColor);
        Assert.Equal(new System.Numerics.Vector4(1f, 1f, 1f, 1f), config.TranslatedTextColor);
        Assert.Equal(new System.Numerics.Vector4(0.72f, 0.76f, 0.82f, 1f), config.OriginalTextColor);
        Assert.True(config.SelectionYesNo);
        Assert.True(config.SelectionString);
        Assert.True(config.SelectionIconString);
        Assert.True(config.SelectionOk);
        Assert.True(config.SelectionCutScene);
        Assert.True(config.TalkUseGlobalAppearance);
        Assert.True(config.ItemNameUseGlobalAppearance);
        Assert.True(config.HideWhenNoTranslation);
        Assert.True(config.LockOverlay);
        Assert.True(config.Clickthrough);
        Assert.Equal(0.72f, config.OverlayOpacity);
        Assert.Equal(20f, config.FontSize);
        Assert.Equal(620f, config.OverlayWidth);
        Assert.Equal(180f, config.OffsetFromBottom);
        Assert.Equal(0f, config.OverlayOffsetX);
        Assert.True(config.AnchorOverlayBottom);
        Assert.Equal(string.Empty, config.CustomFontPath);
        Assert.True(config.CheckForDataUpdates);
        Assert.Equal(StoryPagePolicy.All, config.StoryPages);
        Assert.False(config.PageSensitiveSheets);
        Assert.False(config.NativeUiEnabled);
        Assert.False(config.FirstRunCompleted);
        Assert.False(config.ShowQuickToggleButton);
        Assert.Equal(QuickToggleCorner.BottomRight, config.QuickTogglePosition);
    }

    [Fact]
    public void EnableEveryComponent_TurnsOnEverySwitch()
    {
        var config = new Configuration();

        config.EnableEveryComponent();

        Assert.True(config.Enabled);
        Assert.True(config.NativeUiEnabled);
        Assert.Equal(StoryPagePolicy.All, config.StoryPages);
        Assert.True(config.PageSensitiveSheets);
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var expected = descriptor.SupportsPage ? DisplayMode.NativePage : DisplayMode.Off;
            Assert.Equal(expected, config.SurfaceSettingsFor(descriptor.Surface).Mode);
        }
    }

    [Fact]
    public void NormalizeSurfaceSettingsReplacesNulls()
    {
        var config = new Configuration
        {
            TalkSettings = null!,
            NameplateSettings = null!,
            CollectibleNameSettings = null!,
            ItemNameSettings = null!,
            ItemDescriptionSettings = null!,
            StatusNameSettings = null!,
            StatusDescriptionSettings = null!,
            QuestSettings = null!,
            QuestDetailSettings = null!,
            DutySettings = null!,
            DutyDescriptionSettings = null!,
        };

        config.NormalizeSurfaceSettings();

        Assert.NotNull(config.TalkSettings);
        Assert.True(config.TalkSettings.ShowEnglish);
        Assert.True(config.NameplateSettings.ShowEnglish);
        Assert.NotNull(config.CollectibleNameSettings);
        Assert.True(config.ItemNameSettings.ShowEnglish);
        Assert.NotNull(config.ItemDescriptionSettings);
        Assert.NotNull(config.StatusNameSettings);
        Assert.True(config.StatusNameSettings.ShowEnglish);
        Assert.NotNull(config.StatusDescriptionSettings);
        Assert.NotNull(config.QuestSettings);
        Assert.False(config.QuestSettings.ShowEnglish);
        Assert.NotNull(config.QuestDetailSettings);
        Assert.NotNull(config.DutySettings);
        Assert.False(config.DutySettings.ShowEnglish);
        Assert.NotNull(config.DutyDescriptionSettings);
    }

    [Fact]
    public void NewConfiguration_StartsAtCurrentVersion()
    {
        Assert.Equal(Configuration.CurrentVersion, new Configuration().Version);
    }

    [Fact]
    public void SelectionDialog_DefaultsOff_AndEveryDialogTypeIsOn()
    {
        var config = new Configuration();

        Assert.Equal(DisplayMode.Off, config.SelectionSettings.Mode);
        Assert.True(config.IsSelectionDialogEnabled("SelectYesno"));
        Assert.True(config.IsSelectionDialogEnabled("DifficultySelectYesNo"));
        Assert.True(config.IsSelectionDialogEnabled("SelectString"));
        Assert.True(config.IsSelectionDialogEnabled("SelectIconString"));
        Assert.True(config.IsSelectionDialogEnabled("SelectOk"));
        Assert.True(config.IsSelectionDialogEnabled("CutSceneSelectString"));
        Assert.False(config.IsSelectionDialogEnabled("Talk"));
    }

    [Fact]
    public void SelectionDialog_RespectsOneDialogType()
    {
        var config = new Configuration { SelectionOk = false, SelectionYesNo = false };

        Assert.False(config.IsSelectionDialogEnabled("SelectOk"));
        Assert.False(config.IsSelectionDialogEnabled("SelectYesno"));
        Assert.False(config.IsSelectionDialogEnabled("DifficultySelectYesNo"));
        Assert.True(config.IsSelectionDialogEnabled("SelectString"));
    }

    [Fact]
    public void IsLogEnabled_MapsEveryLogCategoryIndependently()
    {
        var allOn = new Configuration();
        foreach (var category in Enum.GetValues<LogCategory>())
            Assert.True(allOn.IsLogEnabled(category));

        Assert.False(new Configuration { LogPlugin = false }.IsLogEnabled(LogCategory.Plugin));
        Assert.False(new Configuration { LogDialogue = false }.IsLogEnabled(LogCategory.Dialogue));
        Assert.False(new Configuration { LogNativeText = false }.IsLogEnabled(LogCategory.NativeText));
        Assert.False(new Configuration { LogSelectionDialogs = false }.IsLogEnabled(LogCategory.SelectionDialogs));
        Assert.False(new Configuration { LogNamePlates = false }.IsLogEnabled(LogCategory.NamePlates));
        Assert.False(new Configuration { LogItemNames = false }.IsLogEnabled(LogCategory.ItemNames));
        Assert.False(new Configuration { LogData = false }.IsLogEnabled(LogCategory.Data));
        Assert.False(new Configuration { LogDiagnostics = false }.IsLogEnabled(LogCategory.Diagnostics));
        Assert.True(allOn.IsLogEnabled((LogCategory)999));
    }

    [Fact]
    public void Appearance_UsesGlobalValues_UntilTheOverrideIsOff()
    {
        var config = new Configuration();

        Assert.Equal(config.SpeakerNameColor, config.GetTalkSpeakerNameColor());
        Assert.Equal(config.TranslatedTextColor, config.GetTalkTranslatedTextColor());
        Assert.Equal(config.OriginalTextColor, config.GetTalkOriginalTextColor());
        Assert.Equal(config.OverlayOpacity, config.GetTalkOpacity());

        config.TalkUseGlobalAppearance = false;
        config.TalkSpeakerNameColor = new System.Numerics.Vector4(0.1f, 0.2f, 0.3f, 1f);

        Assert.Equal(config.TalkSpeakerNameColor, config.GetTalkSpeakerNameColor());
    }

    [Fact]
    public void ItemAppearance_UsesItsOwnOverride()
    {
        var config = new Configuration
        {
            ItemNameUseGlobalAppearance = false,
            ItemNameColor = new System.Numerics.Vector4(0.7f, 0.8f, 0.9f, 1f),
        };

        Assert.Equal(config.ItemNameColor, config.GetItemNameColor());
    }

    [Fact]
    public void Variant_HasStableNumericValues()
    {
        // These values are persisted in the plugin config file. Changing them
        // would silently flip a user's setting.
        Assert.Equal(0, (int)ChineseVariant.Simplified);
        Assert.Equal(1, (int)ChineseVariant.Traditional);
    }

    [Fact]
    public void Conversion_HasStableNumericValues()
    {
        // Persisted the same way as the variant.
        Assert.Equal(0, (int)ChineseConversion.None);
        Assert.Equal(1, (int)ChineseConversion.SimplifiedToTraditional);
        Assert.Equal(2, (int)ChineseConversion.TraditionalToSimplified);
    }

    [Fact]
    public void QuickToggleCorner_HasStableNumericValues()
    {
        // Persisted in the plugin config file; numeric values must stay stable.
        Assert.Equal(0, (int)QuickToggleCorner.BottomRight);
        Assert.Equal(1, (int)QuickToggleCorner.BottomLeft);
        Assert.Equal(2, (int)QuickToggleCorner.TopRight);
        Assert.Equal(3, (int)QuickToggleCorner.TopLeft);
    }

    [Fact]
    public void NormalizeSurfaceSettings_ClampsInvalidQuickTogglePosition()
    {
        foreach (var valid in Enum.GetValues<QuickToggleCorner>())
        {
            var config = new Configuration { QuickTogglePosition = valid };
            config.NormalizeSurfaceSettings();
            Assert.Equal(valid, config.QuickTogglePosition);
        }

        foreach (var invalid in new[] { (QuickToggleCorner)(-1), (QuickToggleCorner)4, (QuickToggleCorner)99 })
        {
            var config = new Configuration { QuickTogglePosition = invalid };
            config.NormalizeSurfaceSettings();
            Assert.Equal(QuickToggleCorner.BottomRight, config.QuickTogglePosition);
        }
    }
}
