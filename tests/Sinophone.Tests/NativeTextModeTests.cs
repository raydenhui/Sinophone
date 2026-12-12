using Sinophone.Handlers;
using Sinophone.NativeUi;

using Sinophone.Display;

namespace Sinophone.Tests;

/// <summary>
/// The choice between the overlay and the game's own windows. The write itself needs a live
/// addon, so it is covered by docs/native-mode-checklist.md instead.
/// </summary>
public class NativeTextModeTests
{
    private static Configuration Config(System.Action<Configuration>? setup = null)
    {
        var configuration = new Configuration();
        setup?.Invoke(configuration);
        return configuration;
    }

    [Fact]
    public void ShouldUseNativeText_IsFalse_WhenTheSettingIsOff()
        => Assert.False(TalkHandler.ShouldUseNativeText(Config(), "Talk"));

    [Fact]
    public void ShouldUseNativeText_IsTrue_ForTalk_WhenTheSettingIsOn()
        => Assert.True(TalkHandler.ShouldUseNativeText(
            Config(c => c.TalkSettings.Mode = DisplayMode.InGameText), "Talk"));

    [Fact]
    public void ShouldUseNativeText_IsTrue_ForSubtitles_WhenTheSettingIsOn()
    {
        Assert.True(TalkHandler.ShouldUseNativeText(
            Config(c => c.SubtitleSettings.Mode = DisplayMode.InGameText), "TalkSubtitle"));
        Assert.False(TalkHandler.ShouldUseNativeText(
            Config(c =>
            {
                c.TalkSettings.Mode = DisplayMode.InGameText;
                c.SubtitleSettings.Mode = DisplayMode.Overlay;
            }),
            "TalkSubtitle"));
    }

    [Theory]
    [InlineData("Journal")]
    [InlineData("talk")]
    [InlineData("TalkSubtitles")]
    public void ShouldUseNativeText_IsFalse_ForEveryOtherAddon(string addonName)
        => Assert.False(TalkHandler.ShouldUseNativeText(
            Config(c =>
            {
                c.TalkSettings.Mode = DisplayMode.InGameText;
                c.SubtitleSettings.Mode = DisplayMode.InGameText;
            }),
            addonName));

    [Fact]
    public void ShouldWriteNativeText_IsTrue_ForTalk_WithoutTheValueHook()
        => Assert.True(TalkHandler.ShouldWriteNativeText(
            Config(c => c.TalkSettings.Mode = DisplayMode.InGameText), "Talk", valuesHooked: false));

    [Fact]
    public void ShouldWriteNativeText_IsTrue_ForASubtitle_WithTheValueHook()
        => Assert.True(TalkHandler.ShouldWriteNativeText(
            Config(c => c.SubtitleSettings.Mode = DisplayMode.InGameText), "TalkSubtitle", valuesHooked: true));

    [Fact]
    public void ShouldWriteNativeText_IsFalse_ForASubtitle_WithoutTheValueHook()
        => Assert.False(TalkHandler.ShouldWriteNativeText(
            Config(c => c.SubtitleSettings.Mode = DisplayMode.InGameText), "TalkSubtitle", valuesHooked: false));

    [Fact]
    public void ShouldWriteNativeText_IsFalse_WhenTheSettingIsOff()
        => Assert.False(TalkHandler.ShouldWriteNativeText(
            Config(), "TalkSubtitle", valuesHooked: true));

    [Fact]
    public void ShouldReapplyNativeText_IsTrue_ForTalk_WhenNativeModeIsOn()
        => Assert.True(TalkHandler.ShouldReapplyNativeText(
            Config(c => c.TalkSettings.Mode = DisplayMode.InGameText), "Talk"));

    [Fact]
    public void ShouldReapplyNativeText_IsFalse_WhenThePluginIsDisabled()
        => Assert.False(TalkHandler.ShouldReapplyNativeText(
            Config(c => { c.Enabled = false; c.TalkSettings.Mode = DisplayMode.InGameText; }), "Talk"));

    [Fact]
    public void ShouldReapplyNativeText_IsFalse_ForSubtitles()
        => Assert.False(TalkHandler.ShouldReapplyNativeText(
            Config(c => c.TalkSettings.Mode = DisplayMode.InGameText), "TalkSubtitle"));

    [Fact]
    public void SharesTranslation_IsAlwaysFalse_SoOtherPluginsReadOriginalText()
    {
        Assert.False(TalkHandler.SharesTranslation(Config(c => c.TalkSettings.Mode = DisplayMode.InGameText)));
        Assert.False(TalkHandler.SharesTranslation(Config()));
    }

    [Fact]
    public void IsLaidOutByHook_IsTrue_WhenTheValueAlreadyHoldsTheChineseLine()
        => Assert.True(TalkHandler.IsLaidOutByHook("你好，旅行者。", "你好，旅行者。"));

    [Fact]
    public void IsLaidOutByHook_IsFalse_WhenTheValueIsTheEnglishLine()
        => Assert.False(TalkHandler.IsLaidOutByHook("Hello, traveler.", "你好，旅行者。"));

    [Fact]
    public void IsLaidOutByHook_IsFalse_WhenNothingWasLaidOut()
    {
        Assert.False(TalkHandler.IsLaidOutByHook("Hello, traveler.", null));
        Assert.False(TalkHandler.IsLaidOutByHook(null, "你好，旅行者。"));
    }

    [Fact]
    public void ChooseFittingFontSize_KeepsTheStartingSize_WhenItAlreadyFits()
    {
        var measured = new List<byte>();

        var fitted = NativeTextWriter.ChooseFittingFontSize(14, 10, 100, size =>
        {
            measured.Add(size);
            return 90;
        });

        Assert.Equal((byte)14, fitted);
        Assert.Equal([(byte)14], measured);
    }

    [Fact]
    public void ChooseFittingFontSize_StepsDown_UntilTheTextFits()
    {
        // A smaller font wraps into fewer lines, so the height drops with the size.
        static ushort Height(byte size) => (ushort)(size * 10);

        var fitted = NativeTextWriter.ChooseFittingFontSize(14, 10, 115, Height);

        Assert.Equal((byte)11, fitted);
    }

    [Fact]
    public void ChooseFittingFontSize_ReturnsNull_WhenEvenTheSmallestSizeOverflows()
        => Assert.Null(NativeTextWriter.ChooseFittingFontSize(14, 10, 5, static _ => 500));

    [Fact]
    public void ChooseFittingFontSize_UsesTheSmallestSize_WhenItIsTheOnlyFit()
        => Assert.Equal(
            (byte)10,
            NativeTextWriter.ChooseFittingFontSize(
                14, 10, 100, static size => (ushort)(size == 10 ? 90 : 200)));

    [Fact]
    public void ChooseFittingFontSize_ReturnsNull_WhenTheMinimumIsAboveTheStart()
        => Assert.Null(NativeTextWriter.ChooseFittingFontSize(10, 14, 100, static _ => 10));

    [Fact]
    public void ComputeRepairedTalkWidth_RepairsNarrowNodesAndLeavesHealthyNodesAlone()
    {
        Assert.Equal((ushort)740, TalkHandler.ComputeRepairedTalkWidth(20, 900, 80f));
        Assert.Equal((ushort)772, TalkHandler.ComputeRepairedTalkWidth(0, 900, -10f));
        Assert.Equal((ushort)0, TalkHandler.ComputeRepairedTalkWidth(720, 900, 80f));
        Assert.Equal((ushort)0, TalkHandler.ComputeRepairedTalkWidth(20, 200, 10f));
    }

    [Theory]
    [InlineData("I'm afraid you're early for the drawing, sir.", true)]
    [InlineData("Möchtest du einen Spielschein kaufen?", true)]
    [InlineData("Bonjour à tous !", true)]
    [InlineData("くじテンダー", true)]
    [InlineData("いらっしゃいませ。漢字付き", true)]
    [InlineData("現在還沒到開獎時間。", false)]
    [InlineData("目前持有 100 MGP。", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("...", false)]
    [InlineData("……", false)]
    [InlineData("?!", false)]
    [InlineData("1234", false)]
    public void NeedsNativePageFallback_DetectsUntranslatedLinesWithoutTriggeringOnChineseOrPunctuation(
        string? text,
        bool expected)
    {
        Assert.Equal(expected, TalkHandler.NeedsNativePageFallback(text));
    }
}

[Collection("NativeUiRuntime")]
public class NativeTextSurfaceModeTests
{
    [Fact]
    public void PageModeStopsTheTalkTextWriter()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Talk]);
        try
        {
            Assert.False(TalkHandler.ShouldUseNativeText(configuration, "Talk"));
            Assert.False(TalkHandler.SharesTranslation(configuration));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }
}
