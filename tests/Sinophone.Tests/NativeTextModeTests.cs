using System.IO.Compression;
using System.Text;

using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.NativeUi;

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
    [InlineData("I received 藥水 from the broker.", true)]
    [InlineData("Welcome to 烏爾達哈, adventurer!", true)]
    [InlineData("Willkommen in 烏爾達哈!", true)]
    [InlineData("Acheter 藥水 ?", true)]
    [InlineData("Exit 樂園?", true)]
    [InlineData("Enter 樂園?", true)]
    [InlineData("Buy 藥水?", true)]
    [InlineData("Exit 金碟遊樂場 (The Gold Saucer)?", true)]
    [InlineData("現在還沒到開獎時間。", false)]
    [InlineData("目前持有 100 MGP。", false)]
    [InlineData("獲得了 HQ 道具！", false)]
    [InlineData("Lv.90 任務", false)]
    [InlineData("PvP 積分", false)]
    [InlineData("PvP 對戰", false)]
    [InlineData("FFXIV 測試", false)]
    [InlineData("A區與B區", false)]
    [InlineData("Gil 不足", false)]
    [InlineData("已獲得 100 Exp。", false)]
    [InlineData("iLv 710 裝備", false)]
    [InlineData("利姆薩・羅敏薩 (Limsa Lominsa)", false)]
    [InlineData("利姆薩・羅敏薩（Limsa Lominsa）", false)]
    [InlineData("「金碟遊樂場」 (The Gold Saucer)", false)]
    [InlineData("任務 (use 藥水)", true)]
    [InlineData("I'm 藥水", true)]
    [InlineData("藥水 don't", true)]
    [InlineData("歡迎 Alice，版本 3.5", false)]
    [InlineData("\U00020000", false)]
    [InlineData("歡迎回來，Alice Rivers！", false)]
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
        Assert.Equal(expected, NativePageFallbackText.NeedsFallback(text));
    }

    [Theory]
    [InlineData("SelectYesno", true)]
    [InlineData("DifficultySelectYesNo", true)]
    [InlineData("SelectString", true)]
    [InlineData("SelectIconString", true)]
    [InlineData("SelectOk", true)]
    [InlineData("CutSceneSelectString", true)]
    [InlineData("Talk", false)]
    [InlineData("Journal", false)]
    [InlineData("", false)]
    public void SelectionDialogHandler_IsSelectionAddon_RecognizesAllSixAddons(string addonName, bool expected)
        => Assert.Equal(expected, SelectionDialogHandler.IsSelectionAddon(addonName));

    [Theory]
    [InlineData(false, "Yes", true)]
    [InlineData(false, "是", true)]
    [InlineData(false, "   ", false)]
    [InlineData(false, null, false)]
    [InlineData(true, "Yes", true)]
    [InlineData(true, "Exit 樂園?", true)]
    [InlineData(true, "はい", true)]
    [InlineData(true, "是", false)]
    [InlineData(true, "進入副本。", false)]
    [InlineData(true, "利姆薩・羅敏薩 (Limsa Lominsa)", false)]
    [InlineData(true, "   ", false)]
    [InlineData(true, null, false)]
    public void SelectionDialogHandler_ShouldTranslateText_SkipsChineseOnlyInNativePageFallback(
        bool isNativePageFallback,
        string? text,
        bool expected)
        => Assert.Equal(expected, SelectionDialogHandler.ShouldTranslateText(isNativePageFallback, text));

    [Fact]
    public void BattleTalkHandler_ResolveNativePageSpeakerName_FormatsTranslatesAndHidesSafely()
    {
        var store = BuildBattleTalkStore();

        var bilingual = Config(c =>
        {
            c.ShowSpeakerName = true;
            c.TalkSettings.ShowEnglish = true;
        });
        var chineseOnly = Config(c =>
        {
            c.ShowSpeakerName = true;
            c.TalkSettings.ShowEnglish = false;
        });
        var hidden = Config(c => c.ShowSpeakerName = false);

        // Blank/null speaker needs no change.
        Assert.Null(BattleTalkHandler.ResolveNativePageSpeakerName(store, bilingual, null));
        Assert.Null(BattleTalkHandler.ResolveNativePageSpeakerName(store, bilingual, "   "));

        // Hidden speaker returns empty string even with null store.
        Assert.Equal(string.Empty, BattleTalkHandler.ResolveNativePageSpeakerName(null, hidden, "Alphinaud"));
        Assert.Equal(string.Empty, BattleTalkHandler.ResolveNativePageSpeakerName(store, bilingual, "Alphinaud", hideSpeakerName: true));

        // Null store leaves non-hidden speaker untouched.
        Assert.Null(BattleTalkHandler.ResolveNativePageSpeakerName(null, bilingual, "Alphinaud"));

        // English speaker translates according to TalkSettings.ShowEnglish.
        Assert.Equal("阿爾菲諾 (Alphinaud)", BattleTalkHandler.ResolveNativePageSpeakerName(store, bilingual, "Alphinaud"));
        Assert.Equal("阿爾菲諾", BattleTalkHandler.ResolveNativePageSpeakerName(store, chineseOnly, "Alphinaud"));

        // Already-bilingual speaker: unchanged when ShowEnglish=true, stripped when ShowEnglish=false.
        Assert.Null(BattleTalkHandler.ResolveNativePageSpeakerName(store, bilingual, "阿爾菲諾 (Alphinaud)"));
        Assert.Equal("阿爾菲諾", BattleTalkHandler.ResolveNativePageSpeakerName(store, chineseOnly, "阿爾菲諾 (Alphinaud)"));

        // Already-Chinese speaker: adds English when ShowEnglish=true and reverse lookup hits, unchanged when ShowEnglish=false.
        Assert.Equal("阿爾菲諾 (Alphinaud)", BattleTalkHandler.ResolveNativePageSpeakerName(store, bilingual, "阿爾菲諾"));
        Assert.Null(BattleTalkHandler.ResolveNativePageSpeakerName(store, chineseOnly, "阿爾菲諾"));

        // Unknown English name stays untouched (returns null).
        Assert.Null(BattleTalkHandler.ResolveNativePageSpeakerName(store, bilingual, "Unknown Adventurer"));
    }

    internal static TranslationStore BuildBattleTalkStore()
    {
        const string json = """
            {
              "FormatVersion": 1,
              "Language": "TC",
              "GeneratedAt": "test",
              "GameVersion": "test",
              "Sheets": {
                "ENpcResident": {
                  "1": { "Singular": ["阿爾菲諾"] }
                },
                "NpcYell": {
                  "100": { "Text": ["守住防線！"] }
                }
              },
              "Scripts": {
                "TEXT_Q_001_QIB_10": {
                  "English": "Hold the line!",
                  "Text": "守住防線！"
                },
                "TEXT_Q_001_QIB_20": {
                  "English": "Exit 樂園?",
                  "Text": "要離開樂園嗎？"
                },
                "TEXT_Q_001_QIB_30": {
                  "English": "Take 500 damage!",
                  "Text": "承受<Value>IntegerParameter(1)</Value>點傷害！"
                }
              }
            }
            """;

        var nameSheet = new FakeSheetDescriptor(
            "ENpcResident",
            "Singular",
            isNameSheet: true,
            new Dictionary<uint, string[]> { [1u] = ["Alphinaud"] });
        var yellSheet = new FakeSheetDescriptor(
            "NpcYell",
            "Text",
            isNameSheet: false,
            new Dictionary<uint, string[]> { [100u] = ["Hold the line!"] });

        var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
            writer.Write(json);
        output.Position = 0;

        var store = TranslationStore.Load(
            [nameSheet, yellSheet],
            ChineseVariant.Traditional,
            false,
            _ => output,
            new FakePluginLog());
        Assert.NotNull(store);
        return store;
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

    [Fact]
    public void TalkHandler_ShouldTryNativePageFallback_CoversTalkAndSubtitleAndRespectsPageAllSheets()
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            SubtitleSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        // Not serving -> ModeFor falls back to InGameText -> false.
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.False(TalkHandler.ShouldTryNativePageFallback(config, "Talk"));
        Assert.False(TalkHandler.ShouldTryNativePageFallback(config, "TalkSubtitle"));

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Talk, NativeComponent.Subtitles]);
        try
        {
            Assert.True(TalkHandler.ShouldTryNativePageFallback(config, "Talk"));
            Assert.True(TalkHandler.ShouldTryNativePageFallback(config, "TalkSubtitle"));
            Assert.False(TalkHandler.ShouldTryNativePageFallback(config, "Journal"));
            Assert.False(TalkHandler.ShouldTryNativePageFallback(config, "SelectString"));

            // PageAllSheets suppresses runtime fallback.
            config.PageAllSheets = true;
            Assert.False(TalkHandler.ShouldTryNativePageFallback(config, "Talk"));
            Assert.False(TalkHandler.ShouldTryNativePageFallback(config, "TalkSubtitle"));

            // Disabled plugin suppresses runtime fallback.
            config.PageAllSheets = false;
            config.Enabled = false;
            Assert.False(TalkHandler.ShouldTryNativePageFallback(config, "Talk"));
            Assert.False(TalkHandler.ShouldTryNativePageFallback(config, "TalkSubtitle"));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }

    [Fact]
    public void SelectionDialogHandler_ShouldHandleAddon_CoversAllSixAddonsInNativePageAndCheckboxesInInGameText()
    {
        string[] allSixAddons =
        [
            "SelectYesno",
            "DifficultySelectYesNo",
            "SelectString",
            "SelectIconString",
            "SelectOk",
            "CutSceneSelectString",
        ];

        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            SelectionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            // Disable all per-dialog InGameText checkboxes to verify NativePage fallback still covers all 6 addons.
            SelectionYesNo = false,
            SelectionString = false,
            SelectionIconString = false,
            SelectionOk = false,
            SelectionCutScene = false,
        };

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Selection]);
        try
        {
            Assert.True(SelectionDialogHandler.IsNativePageFallback(config));
            foreach (var addon in allSixAddons)
                Assert.True(SelectionDialogHandler.ShouldHandleAddon(config, addon), $"{addon} should be handled in NativePage mode.");
            Assert.False(SelectionDialogHandler.ShouldHandleAddon(config, "Talk"));

            // PageAllSheets turns off runtime selection fallback for all 6 addons.
            config.PageAllSheets = true;
            Assert.False(SelectionDialogHandler.IsNativePageFallback(config));
            foreach (var addon in allSixAddons)
                Assert.False(SelectionDialogHandler.ShouldHandleAddon(config, addon), $"{addon} should be skipped under PageAllSheets.");

            // Disabled plugin turns off handling.
            config.PageAllSheets = false;
            config.Enabled = false;
            Assert.False(SelectionDialogHandler.ShouldHandleAddon(config, "SelectString"));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }

        // In InGameText mode, per-dialog checkboxes gate each addon individually.
        var inGameText = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = false,
            SelectionSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            SelectionYesNo = true,
            SelectionString = false,
            SelectionIconString = true,
            SelectionOk = false,
            SelectionCutScene = true,
        };

        Assert.False(SelectionDialogHandler.IsNativePageFallback(inGameText));
        Assert.True(SelectionDialogHandler.ShouldHandleAddon(inGameText, "SelectYesno"));
        Assert.True(SelectionDialogHandler.ShouldHandleAddon(inGameText, "DifficultySelectYesNo"));
        Assert.False(SelectionDialogHandler.ShouldHandleAddon(inGameText, "SelectString"));
        Assert.True(SelectionDialogHandler.ShouldHandleAddon(inGameText, "SelectIconString"));
        Assert.False(SelectionDialogHandler.ShouldHandleAddon(inGameText, "SelectOk"));
        Assert.True(SelectionDialogHandler.ShouldHandleAddon(inGameText, "CutSceneSelectString"));
    }

    [Fact]
    public void BattleTalkHandler_ResolveNativePage_HandlesFallbackHitMissSpeakerFormattingAndPageAllSheets()
    {
        var store = NativeTextModeTests.BuildBattleTalkStore();
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            ShowSpeakerName = true,
            TalkSettings = new SurfacePreference { ShowEnglish = true },
            BattleTalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.BattleTalk]);
        try
        {
            Assert.True(BattleTalkHandler.IsNativePageMode(config));

            // 1. Untranslated line hits TranslationStore fallback and formats speaker name.
            var hit = BattleTalkHandler.ResolveNativePage(store, config, "Hold the line!", "Alphinaud");
            Assert.True(hit.IsFallback);
            Assert.True(hit.HasChanges);
            Assert.Equal("守住防線！", hit.Text);
            Assert.Equal("阿爾菲諾 (Alphinaud)", hit.SpeakerName);

            // 2. Mixed EN+Han untranslated line also triggers fallback.
            var mixedHit = BattleTalkHandler.ResolveNativePage(store, config, "Exit 樂園?", "Alphinaud");
            Assert.True(mixedHit.IsFallback);
            Assert.Equal("要離開樂園嗎？", mixedHit.Text);
            Assert.Equal("阿爾菲諾 (Alphinaud)", mixedHit.SpeakerName);

            // 3. Untranslated line that misses store still translates speaker name.
            var miss = BattleTalkHandler.ResolveNativePage(store, config, "Unknown battle shout!", "Alphinaud");
            Assert.True(miss.IsFallback);
            Assert.True(miss.HasChanges);
            Assert.Null(miss.Text);
            Assert.Equal("阿爾菲諾 (Alphinaud)", miss.SpeakerName);

            // 4. Already-Chinese body skips text fallback (Text == null, IsFallback == false),
            //    but still formats English/Chinese/bilingual speaker names per settings.
            var pagedBodyEnglishName = BattleTalkHandler.ResolveNativePage(store, config, "守住防線！", "Alphinaud");
            Assert.False(pagedBodyEnglishName.IsFallback);
            Assert.True(pagedBodyEnglishName.HasChanges);
            Assert.Null(pagedBodyEnglishName.Text);
            Assert.Equal("阿爾菲諾 (Alphinaud)", pagedBodyEnglishName.SpeakerName);

            var pagedBodyAlreadyMatching = BattleTalkHandler.ResolveNativePage(
                store, config, "守住防線！", "阿爾菲諾 (Alphinaud)");
            Assert.False(pagedBodyAlreadyMatching.IsFallback);
            Assert.False(pagedBodyAlreadyMatching.HasChanges);
            Assert.Null(pagedBodyAlreadyMatching.Text);
            Assert.Null(pagedBodyAlreadyMatching.SpeakerName);

            config.TalkSettings.ShowEnglish = false;
            var pagedBodyStripEnglish = BattleTalkHandler.ResolveNativePage(
                store, config, "守住防線！", "阿爾菲諾 (Alphinaud)");
            Assert.False(pagedBodyStripEnglish.IsFallback);
            Assert.Null(pagedBodyStripEnglish.Text);
            Assert.Equal("阿爾菲諾", pagedBodyStripEnglish.SpeakerName);

            // 5. Hiding speaker name blanks the speaker on both fallback hit and paged Chinese body.
            config.ShowSpeakerName = false;
            var hiddenHit = BattleTalkHandler.ResolveNativePage(store, config, "Hold the line!", "Alphinaud");
            Assert.Equal("守住防線！", hiddenHit.Text);
            Assert.Equal(string.Empty, hiddenHit.SpeakerName);

            var hiddenPaged = BattleTalkHandler.ResolveNativePage(store, config, "守住防線！", "阿爾菲諾");
            Assert.Null(hiddenPaged.Text);
            Assert.Equal(string.Empty, hiddenPaged.SpeakerName);

            // 5b. Null store leaves speaker untouched unless hideSpeakerName is set; originalName vs
            //     effectiveName and integerParameters work in fallback mode.
            config.ShowSpeakerName = true;
            config.TalkSettings.ShowEnglish = true;
            var nullStoreVisible = BattleTalkHandler.ResolveNativePage(null, config, "Hold the line!", "Alphinaud");
            Assert.True(nullStoreVisible.IsFallback);
            Assert.False(nullStoreVisible.HasChanges);
            Assert.Null(nullStoreVisible.SpeakerName);

            var nullStoreHidden = BattleTalkHandler.ResolveNativePage(
                null, config, "Hold the line!", "Alphinaud", hideSpeakerName: true);
            Assert.True(nullStoreHidden.IsFallback);
            Assert.Equal(string.Empty, nullStoreHidden.SpeakerName);

            var originalVsEffective = BattleTalkHandler.ResolveNativePage(
                store, config, "Unknown battle shout!", effectiveName: "Other", originalName: "Alphinaud");
            Assert.Equal("阿爾菲諾 (Alphinaud)", originalVsEffective.SpeakerName);

            var withParams = BattleTalkHandler.ResolveNativePage(
                store, config, "Take 500 damage!", "Alphinaud", integerParameters: [500]);
            Assert.True(withParams.IsFallback);
            Assert.Equal("承受500點傷害！", withParams.Text);

            // 6. PageAllSheets turns off BattleTalk native-page resolution completely.
            config.ShowSpeakerName = true;
            config.PageAllSheets = true;
            Assert.False(BattleTalkHandler.IsNativePageMode(config));
            var pageAll = BattleTalkHandler.ResolveNativePage(store, config, "Hold the line!", "Alphinaud");
            Assert.False(pageAll.HasChanges);
            Assert.False(pageAll.IsFallback);
            Assert.Null(pageAll.Text);
            Assert.Null(pageAll.SpeakerName);
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }
}
