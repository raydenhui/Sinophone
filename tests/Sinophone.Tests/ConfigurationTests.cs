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
        Assert.True(config.ShowInTalk);
        Assert.True(config.ShowInTalkSubtitle);
        Assert.False(config.NativeTextMode);
        Assert.True(config.ShowSpeakerName);
        Assert.Equal(new System.Numerics.Vector4(1f, 0.84f, 0.35f, 1f), config.SpeakerNameColor);
        Assert.Equal(new System.Numerics.Vector4(1f, 1f, 1f, 1f), config.TranslatedTextColor);
        Assert.Equal(new System.Numerics.Vector4(0.72f, 0.76f, 0.82f, 1f), config.OriginalTextColor);
        Assert.False(config.ShowTargetName);
        Assert.True(config.TargetNameShowEnglish);
        Assert.False(config.ShowItemName);
        // Native item names need a font mod, so the overlay is the default mode.
        Assert.False(config.ItemNameNativeMode);
        Assert.False(config.ShowInSelectionDialogs);
        Assert.True(config.SelectionYesNo);
        Assert.True(config.SelectionString);
        Assert.True(config.SelectionIconString);
        Assert.True(config.SelectionOk);
        Assert.True(config.SelectionCutScene);
        Assert.True(config.TalkUseGlobalAppearance);
        Assert.True(config.ItemNameUseGlobalAppearance);
        Assert.True(config.ShowOriginal);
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
        Assert.Equal(string.Empty, config.LastDataVersion);
        Assert.False(config.HasSimplifiedData);
        Assert.False(config.HasTraditionalData);
        Assert.Equal(StoryPagePolicy.All, config.StoryPages);
        Assert.False(config.PageSensitiveSheets);
        Assert.False(config.FirstRunCompleted);
        Assert.Equal(DisplayMode.Auto, config.TalkSettings.Mode);
    }

    [Fact]
    public void EnableEveryComponent_TurnsOnEverySwitch()
    {
        var config = new Configuration();

        config.EnableEveryComponent();

        Assert.True(config.Enabled);
        Assert.True(config.ShowInTalk);
        Assert.True(config.ShowInTalkSubtitle);
        Assert.True(config.ShowInChatBubbles);
        Assert.True(config.ShowInBattleTalk);
        Assert.True(config.ShowInSelectionDialogs);
        Assert.True(config.ShowTargetName);
        Assert.True(config.ShowItemName);
        Assert.True(config.NativeUiEnabled);
        Assert.True(config.NativeTalk);
        Assert.True(config.NativeNames);
        Assert.True(config.NativeItems);
        Assert.Equal(StoryPagePolicy.All, config.StoryPages);
        Assert.True(config.PageSensitiveSheets);
        Assert.Equal(DisplayMode.NativePage, config.TalkSettings.Mode);
        Assert.Equal(DisplayMode.NativePage, config.MenuSettings.Mode);
    }

    [Fact]
    public void NormalizeSurfaceSettingsReplacesNulls()
    {
        var config = new Configuration
        {
            TalkSettings = null!,
            NameplateSettings = null!,
            ItemNameSettings = null!,
        };

        config.NormalizeSurfaceSettings();

        Assert.NotNull(config.TalkSettings);
        Assert.True(config.NameplateSettings.ShowEnglish);
        Assert.True(config.ItemNameSettings.ShowEnglish);
    }

    [Fact]
    public void Version_StartsAtTwo()
        => Assert.Equal(2, new Configuration().Version);

    [Fact]
    public void SelectionDialog_DefaultsOff_AndEveryDialogTypeIsOn()
    {
        var config = new Configuration();

        Assert.False(config.ShowInSelectionDialogs);
        Assert.True(config.IsSelectionDialogEnabled("SelectYesno"));
        Assert.True(config.IsSelectionDialogEnabled("SelectString"));
        Assert.True(config.IsSelectionDialogEnabled("SelectIconString"));
        Assert.True(config.IsSelectionDialogEnabled("SelectOk"));
        Assert.True(config.IsSelectionDialogEnabled("CutSceneSelectString"));
        Assert.False(config.IsSelectionDialogEnabled("Talk"));
    }

    [Fact]
    public void SelectionDialog_RespectsOneDialogType()
    {
        var config = new Configuration { SelectionOk = false };

        Assert.False(config.IsSelectionDialogEnabled("SelectOk"));
        Assert.True(config.IsSelectionDialogEnabled("SelectYesno"));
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
}
