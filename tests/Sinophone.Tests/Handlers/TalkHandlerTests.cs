using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Covers reading the Talk text node. The node holds a SeString, and a line with
/// bold or italics carries a formatting macro inside it.
/// </summary>
[Collection("NativeUiRuntime")]
public class TalkHandlerTests
{
    [Fact]
    public void ExtractPlainText_DropsFormattingMacros_WhenTextNodeHasEmphasis()
    {
        // What the game puts in the node for "You may use your workshop's
        // **fabrication station** to begin...", read as raw UTF-8.
        var text = TalkHandler.ExtractPlainText(BuildEmphasizedText());

        Assert.Equal(
            "You may use your workshop's fabrication station to begin.",
            text);
    }

    [Fact]
    public void ExtractPlainText_ReturnsText_WhenThereAreNoMacros()
    {
        var text = TalkHandler.ExtractPlainText(Encoding.UTF8.GetBytes("Plain line."));

        Assert.Equal("Plain line.", text);
    }

    [Theory]
    [InlineData("阿莉塞", "Alisaie", true, "阿莉塞 (Alisaie)")]
    [InlineData("阿莉塞", "Alisaie", false, "阿莉塞")]
    [InlineData("", "Alisaie", true, "Alisaie")]
    [InlineData("", "Alisaie", false, "Alisaie")]
    [InlineData("阿莉塞", "", true, "阿莉塞")]
    [InlineData("阿莉塞", null, true, "阿莉塞")]
    [InlineData(null, "Alisaie", true, "Alisaie")]
    [InlineData("阿莉塞", "阿莉塞", true, "阿莉塞")]
    [InlineData("???", "Mysterious Voice", true, "???")]
    [InlineData("???", "Mysterious Voice", false, "???")]
    [InlineData("？？？", "Mysterious Voice", true, "？？？")]
    public void FormatSpeakerName_RespectsShowEnglishAndMasks(
        string? chinese,
        string? english,
        bool showEnglish,
        string expected)
        => Assert.Equal(expected, TalkHandler.FormatSpeakerName(chinese, english, showEnglish));

    [Theory]
    [InlineData("阿莉塞 (Alisaie)", true, "阿莉塞", "Alisaie")]
    [InlineData("某人 (Someone (Echo))", true, "某人", "Someone (Echo)")]
    [InlineData("Alisaie (Twin)", false, "", "")]
    [InlineData("阿莉塞 (備註)", false, "", "")]
    [InlineData("???", false, "", "")]
    [InlineData("阿莉塞", false, "", "")]
    public void TrySplitBilingualName_SplitsOnlyValidBilingualNames(
        string? raw,
        bool expectedMatched,
        string expectedChinese,
        string expectedEnglish)
    {
        var matched = TalkHandler.TrySplitBilingualName(raw, out var chinese, out var english);

        Assert.Equal(expectedMatched, matched);
        Assert.Equal(expectedChinese, chinese);
        Assert.Equal(expectedEnglish, english);
    }

    [Fact]
    public void ResolveSpeakerName_HandlesAllModesAndSettings()
    {
        var enpc = new FakeSheetDescriptor("ENpcResident", "Singular", true,
            new Dictionary<uint, string[]>
            {
                [1] = ["Alisaie"],
                [2] = ["Guard A"],
                [3] = ["Guard B"],
            });
        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "test",
            GeneratedAt = "2026-12-09T00:00:00Z",
            Sheets = new(StringComparer.Ordinal)
            {
                ["ENpcResident"] = new(StringComparer.Ordinal)
                {
                    ["1"] = new(StringComparer.Ordinal) { ["Singular"] = ["阿莉塞"] },
                    ["2"] = new(StringComparer.Ordinal) { ["Singular"] = ["衛兵"] },
                    ["3"] = new(StringComparer.Ordinal) { ["Singular"] = ["衛兵"] },
                },
            },
        };
        var artifacts = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(artifacts, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
        {
            System.Text.Json.JsonSerializer.Serialize(gzip, artifact);
        }
        artifacts.Position = 0;

        var store = TranslationStore.Load(
            [enpc],
            ChineseVariant.Traditional,
            false,
            _ =>
            {
                artifacts.Position = 0;
                return new MemoryStream(artifacts.ToArray());
            },
            new FakePluginLog());
        Assert.NotNull(store);

        var bilingualConfig = new Configuration { ShowSpeakerName = true };
        bilingualConfig.TalkSettings.ShowEnglish = true;

        var chineseOnlyConfig = new Configuration { ShowSpeakerName = true };
        chineseOnlyConfig.TalkSettings.ShowEnglish = false;

        var hiddenConfig = new Configuration { ShowSpeakerName = false };

        // English input
        Assert.Equal("阿莉塞 (Alisaie)", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "Alisaie"));
        Assert.Equal("阿莉塞", TalkHandler.ResolveSpeakerName(store, chineseOnlyConfig, "Alisaie"));
        Assert.Equal(string.Empty, TalkHandler.ResolveSpeakerName(store, hiddenConfig, "Alisaie"));

        // Bilingual paged input
        Assert.Equal("阿莉塞 (Alisaie)", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "阿莉塞 (Alisaie)"));
        Assert.Equal("阿莉塞", TalkHandler.ResolveSpeakerName(store, chineseOnlyConfig, "阿莉塞 (Alisaie)"));

        // Chinese-only paged input (reverse lookup)
        Assert.Equal("阿莉塞 (Alisaie)", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "阿莉塞"));
        Assert.Equal("阿莉塞", TalkHandler.ResolveSpeakerName(store, chineseOnlyConfig, "阿莉塞"));

        // Ambiguous Chinese speaker fails open without guessing an English name
        Assert.Equal("衛兵", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "衛兵"));

        // Unknown English name stays English; masked name stays masked
        Assert.Equal("Stranger", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "Stranger"));
        Assert.Equal("???", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "???"));
    }

    [Theory]
    [InlineData("我們按照你的要求進行了調查。", "我們按照你的要求進行了調查。")]
    [InlineData("第一行\n第二行", "第一行")]
    [InlineData("\n第二行", "(blank line first)")]
    [InlineData("", "(empty)")]
    [InlineData(null, "(empty)")]
    public void FirstLineOf_ReturnsTheFirstLine_ForLogs(string? text, string expected)
        => Assert.Equal(expected, TalkHandler.FirstLineOf(text));

    [Fact]
    public void FirstLineOf_ShortensALongFirstLine()
    {
        var line = new string('あ', 40);

        var first = TalkHandler.FirstLineOf($"{line}\nsecond");

        Assert.EndsWith("...", first);
        Assert.Equal(27, first.Length);
    }

    [Theory]
    [InlineData(AtkValueType.String, true)]
    [InlineData(AtkValueType.ManagedString, true)]
    [InlineData(AtkValueType.Int, false)]
    [InlineData(AtkValueType.UInt, false)]
    [InlineData(AtkValueType.Bool, false)]
    [InlineData(AtkValueType.Float, false)]
    public void IsStringValue_AcceptsBothStringKinds(AtkValueType type, bool expected)
        => Assert.Equal(expected, TalkHandler.IsStringValue(type));

    [Theory]
    [InlineData(AddonEvent.PostClose, true)]
    [InlineData(AddonEvent.PostHide, true)]
    [InlineData(AddonEvent.PreFinalize, true)]
    [InlineData(AddonEvent.PreSetup, false)]
    [InlineData(AddonEvent.PreRefresh, false)]
    public void ShouldHideOverlay_ReturnsTrue_WhenAddonIsGone(AddonEvent eventType, bool expected)
        => Assert.Equal(expected, TalkHandler.ShouldHideOverlay(eventType));

    [Fact]
    public void ApplySceneMemory_LearnsRemembersIsolatesByAddonAndClears()
    {
        var store = BuildTalkWorkflowStore();
        var scenes = new Dictionary<string, uint>(StringComparer.Ordinal);

        // 1. A line unique to cutscene 6006 populates memory and returns the updated context.
        var learned = TalkHandler.ApplySceneMemory(scenes, store, "Talk", "Unique line in scene 6006.", default);
        Assert.Equal(6006u, learned.CutsceneId);
        Assert.Equal(6006u, scenes["Talk"]);

        // 2. A later shared line inherits the remembered scene for that addon.
        var inherited = TalkHandler.ApplySceneMemory(scenes, store, "Talk", "Shared cutscene line.", default);
        Assert.Equal(6006u, inherited.CutsceneId);

        // 3. Another addon stays isolated from Talk's remembered scene.
        var otherAddon = TalkHandler.ApplySceneMemory(scenes, store, "TalkSubtitle", "Shared cutscene line.", default);
        Assert.Equal(0u, otherAddon.CutsceneId);

        // 4. An explicit live CutsceneId overrides memory and updates it.
        var explicitCtx = TalkHandler.ApplySceneMemory(
            scenes, store, "Talk", "Shared cutscene line.", new DialogueContext(CutsceneId: 6004));
        Assert.Equal(6004u, explicitCtx.CutsceneId);
        Assert.Equal(6004u, scenes["Talk"]);

        // 5. Clearing the addon's memory stops the old scene from leaking to the next conversation.
        scenes.Remove("Talk");
        var afterClear = TalkHandler.ApplySceneMemory(scenes, store, "Talk", "Shared cutscene line.", default);
        Assert.Equal(0u, afterClear.CutsceneId);
    }

    [Fact]
    public void RecoverEnglishSpeakerName_HandlesBilingualChineseAmbiguousPlainAndBlank()
    {
        var store = BuildTalkWorkflowStore();

        Assert.Equal("Alisaie", TalkHandler.RecoverEnglishSpeakerName(store, "阿莉塞 (Alisaie)"));
        Assert.Equal("Alisaie", TalkHandler.RecoverEnglishSpeakerName(store, "阿莉塞"));
        Assert.Equal("衛兵", TalkHandler.RecoverEnglishSpeakerName(store, "衛兵"));
        Assert.Equal("Alisaie", TalkHandler.RecoverEnglishSpeakerName(store, "Alisaie"));
        Assert.Null(TalkHandler.RecoverEnglishSpeakerName(store, null));
        Assert.Equal("   ", TalkHandler.RecoverEnglishSpeakerName(store, "   "));
    }

    [Fact]
    public void Resolve_CoversContextAliasesPagedSpeakerDisambiguationParametersAndStyle()
    {
        var store = BuildTalkWorkflowStore();
        var config = new Configuration { ShowSpeakerName = true, HideWhenNoTranslation = true };
        config.TalkSettings.ShowEnglish = true;

        // 1. DialogueContext.Row resolves by sheet row ID even when English text differs.
        var byRow = TalkHandler.Resolve(
            store,
            config,
            "Different text",
            "Alisaie",
            new DialogueContext(new DialogueRowId("DefaultTalk", 10, "Text", 0)));
        Assert.NotNull(byRow);
        Assert.Equal("預設對話第一行。", byRow!.Value.ChineseText);
        Assert.Equal("阿莉塞 (Alisaie)", byRow.Value.ChineseName);

        // 2. DialogueContext.CutsceneId picks the matching cutscene script line.
        var byScene = TalkHandler.Resolve(
            store, config, "Shared cutscene line.", null, new DialogueContext(CutsceneId: 6006));
        Assert.Equal("場景6006台詞。", byScene!.Value.ChineseText);
        var byScene2 = TalkHandler.Resolve(
            store, config, "Shared cutscene line.", null, new DialogueContext(CutsceneId: 6004));
        Assert.Equal("場景6004台詞。", byScene2!.Value.ChineseText);

        // 3. DialogueContext.ScriptKeys picks the exact script key.
        var byKey = TalkHandler.Resolve(
            store,
            config,
            "You bastard!",
            null,
            new DialogueContext(ScriptKeys: ["TEXT_Q_001_00010_ALISAIE"]));
        Assert.Equal("阿莉塞版混帳！", byKey!.Value.ChineseText);

        // 4. DialogueContext.ChocoboTaxiStandUnlocked picks unlock vs regular greeting.
        var standLocked = TalkHandler.Resolve(
            store, config, "Care for a ride?", "Chocobokeep", new DialogueContext(ChocoboTaxiStandUnlocked: false));
        var standUnlocked = TalkHandler.Resolve(
            store, config, "Care for a ride?", "Chocobokeep", new DialogueContext(ChocoboTaxiStandUnlocked: true));
        Assert.Equal("首次解鎖陸行鳥驛站！", standLocked!.Value.ChineseText);
        Assert.Equal("歡迎搭乘陸行鳥！", standUnlocked!.Value.ChineseText);

        // 5. Paged Chinese and bilingual speaker names recover English speaker for shared-line disambiguation.
        var fromChineseSpeaker = TalkHandler.Resolve(store, config, "You bastard!", "阿莉塞");
        Assert.Equal("阿莉塞版混帳！", fromChineseSpeaker!.Value.ChineseText);
        Assert.Equal("阿莉塞 (Alisaie)", fromChineseSpeaker.Value.ChineseName);

        var fromBilingualSpeaker = TalkHandler.Resolve(store, config, "You bastard!", "桑克瑞德 (Thancred)");
        Assert.Equal("桑克瑞德版混帳！", fromBilingualSpeaker!.Value.ChineseText);
        Assert.Equal("桑克瑞德 (Thancred)", fromBilingualSpeaker.Value.ChineseName);

        // 6. Leading (-Alias-) prefix replaces the player's name with the alias and preserves line-specific alias label.
        var sharedAlias = TalkHandler.Resolve(store, config, "(-All-)For Eorzea!", "Player Name");
        Assert.NotNull(sharedAlias);
        Assert.Equal("為了艾歐澤亞！", sharedAlias!.Value.ChineseText);
        Assert.Equal("眾人 (All)", sharedAlias.Value.ChineseName);

        var extractedAlias = TalkHandler.Resolve(store, config, "(-Alisaie-)Let us move!", "Player Name");
        Assert.NotNull(extractedAlias);
        Assert.Equal("我們走吧！", extractedAlias!.Value.ChineseText);
        Assert.Equal("阿莉塞 (Alisaie)", extractedAlias.Value.ChineseName);

        // 7. Integer parameters substitute into the resolved text.
        var withParams = TalkHandler.Resolve(
            store, config, "You earned 500 gil.", "Alisaie", default, integerParameters: [500]);
        Assert.Equal("你獲得了500金幣。", withParams!.Value.ChineseText);

        // 8. UiTextStyle parsed from UIForeground / UIGlow markup is attached to OverlayContent.
        var styled = TalkHandler.Resolve(store, config, "Glowing echo voice.", "Alisaie");
        Assert.NotNull(styled);
        Assert.Equal("閃耀的回音。", styled!.Value.ChineseText);
        Assert.Equal(new UiTextStyle(0x01F4, 0x01F5), styled.Value.Style);
    }

    [Theory]
    [InlineData("你好。", "你好。", true)]
    [InlineData("Hello.", "你好。", false)]
    [InlineData("", "", false)]
    [InlineData(null, "你好。", false)]
    [InlineData("你好。", null, false)]
    public void IsLaidOutByHook_MatchesOnlyNonEmptyEqualChineseText(string? valueText, string? laidOutChinese, bool expected)
        => Assert.Equal(expected, TalkHandler.IsLaidOutByHook(valueText, laidOutChinese));

    [Theory]
    [InlineData(DisplayMode.Off, false)]
    [InlineData(DisplayMode.Overlay, false)]
    [InlineData(DisplayMode.NativePage, false)]
    [InlineData(DisplayMode.InGameText, true)]
    public void ShouldUseAndReapplyNativeText_HonorsTalkDisplayMode(DisplayMode mode, bool expected)
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = mode == DisplayMode.NativePage,
        };
        config.TalkSettings.Mode = mode;
        config.SubtitleSettings.Mode = mode;

        try
        {
            if (mode == DisplayMode.NativePage)
            {
                NativeUiRuntime.Serving = true;
                NativeUiRuntime.SetServed([NativeComponent.Talk, NativeComponent.Subtitles]);
            }
            else
            {
                NativeUiRuntime.Reset();
            }

            Assert.Equal(expected, TalkHandler.ShouldUseNativeText(config, "Talk"));
            Assert.Equal(expected, TalkHandler.ShouldReapplyNativeText(config, "Talk"));
            Assert.Equal(expected, TalkHandler.ShouldUseNativeText(config, "TalkSubtitle"));
            Assert.False(TalkHandler.ShouldReapplyNativeText(config, "TalkSubtitle"));
        }
        finally
        {
            NativeUiRuntime.Reset();
        }
    }

    private static TranslationStore BuildTalkWorkflowStore()
    {
        var enpc = new FakeSheetDescriptor("ENpcResident", "Singular", true,
            new Dictionary<uint, string[]>
            {
                [1] = ["Alisaie"],
                [2] = ["Thancred"],
                [3] = ["Guard A"],
                [4] = ["Guard B"],
            });
        var defaultTalk = new FakeSheetDescriptor("DefaultTalk", "Text", false,
            new Dictionary<uint, string[]>
            {
                [10] = ["Default talk line one."],
                [11] = ["You earned 500 gil."],
                [12] = ["Glowing echo voice."],
            });
        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "test",
            GeneratedAt = "2026-12-09T00:00:00Z",
            Sheets = new(StringComparer.Ordinal)
            {
                ["ENpcResident"] = new(StringComparer.Ordinal)
                {
                    ["1"] = new(StringComparer.Ordinal) { ["Singular"] = ["阿莉塞"] },
                    ["2"] = new(StringComparer.Ordinal) { ["Singular"] = ["桑克瑞德"] },
                    ["3"] = new(StringComparer.Ordinal) { ["Singular"] = ["衛兵"] },
                    ["4"] = new(StringComparer.Ordinal) { ["Singular"] = ["衛兵"] },
                },
                ["DefaultTalk"] = new(StringComparer.Ordinal)
                {
                    ["10"] = new(StringComparer.Ordinal) { ["Text"] = ["預設對話第一行。"] },
                    ["11"] = new(StringComparer.Ordinal) { ["Text"] = ["你獲得了<Value>IntegerParameter(1)</Value>金幣。"] },
                    ["12"] = new(StringComparer.Ordinal) { ["Text"] = ["<UIForeground>01F4</UIForeground><UIGlow>01F5</UIGlow>閃耀的回音。"] },
                },
            },
            Scripts = new(StringComparer.Ordinal)
            {
                ["TEXT_VOICEMAN_06006_00010_NONE"] = new() { English = "Unique line in scene 6006.", Text = "場景6006唯一台詞。" },
                ["TEXT_VOICEMAN_06006_00020_NONE"] = new() { English = "Shared cutscene line.", Text = "場景6006台詞。" },
                ["TEXT_VOICEMAN_06004_00020_NONE"] = new() { English = "Shared cutscene line.", Text = "場景6004台詞。" },
                ["TEXT_Q_001_00010_ALISAIE"] = new() { English = "You bastard!", Text = "阿莉塞版混帳！" },
                ["TEXT_Q_001_00020_THANCRED"] = new() { English = "You bastard!", Text = "桑克瑞德版混帳！" },
                ["TEXT_CHOCOBOTAXI_00000_Q1_000_000"] = new() { English = "Care for a ride?", Text = "歡迎搭乘陸行鳥！" },
                ["TEXT_CHOCOBOTAXI_00000_Q1_000_UNLOCK"] = new() { English = "Care for a ride?", Text = "首次解鎖陸行鳥驛站！" },
                ["TEXT_Q_002_00010_ALL"] = new() { English = "(-All-)For Eorzea!", Text = "(-眾人-)為了艾歐澤亞！" },
                ["TEXT_Q_002_00020_ALISAIE"] = new() { English = "Let us move!", Text = "我們走吧！" },
            },
        };

        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            [enpc, defaultTalk],
            ChineseVariant.Traditional,
            new FakePluginLog());
        Assert.NotNull(store);
        return store!;
    }

    private static byte[] BuildEmphasizedText()
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.UTF8.GetBytes("You may use your workshop's "));
        AppendFormattingMacro(bytes, 0x48);
        bytes.AddRange(Encoding.UTF8.GetBytes("fabrication station"));
        AppendFormattingMacro(bytes, 0x49);
        bytes.AddRange(Encoding.UTF8.GetBytes(" to begin."));
        return bytes.ToArray();
    }

    [Fact]
    public void ApplySubtitleInstanceContentIdentity_TriesSubtitleClipThenDirectorAndFailsOpen()
    {
        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "7.4",
            Sheets = new()
            {
                ["InstanceContentTextData"] = new()
                {
                    ["10"] = new() { ["Text"] = ["開始作戰！"] },
                    ["11"] = new() { ["Text"] = ["撤離！"] },
                },
            },
        };
        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            [
                new FakeSheetDescriptor("InstanceContentTextData", "Text", false, new Dictionary<uint, string[]>
                {
                    [10] = ["Begin operation!"],
                    [11] = ["Withdraw!"],
                }),
            ],
            ChineseVariant.Traditional,
            new FakePluginLog());
        Assert.NotNull(store);

        // Subtitle clip hit wins without calling director.
        var directorCalled = false;
        var clipHit = TalkHandler.ApplySubtitleInstanceContentIdentity(
            store!,
            "Begin operation!",
            default,
            new InstanceContentTextClipSnapshot(10, 0, IsSubtitle: true),
            _ => { directorCalled = true; return new DialogueRowId("InstanceContentTextData", 11, "Text"); });
        Assert.Equal(new DialogueRowId("InstanceContentTextData", 10, "Text"), clipHit.Row);
        Assert.False(directorCalled);

        // Battle-talk clip is ignored so director runs.
        var fromDirector = TalkHandler.ApplySubtitleInstanceContentIdentity(
            store!,
            "Begin operation!",
            default,
            new InstanceContentTextClipSnapshot(10, 0, IsSubtitle: false),
            _ => new DialogueRowId("InstanceContentTextData", 10, "Text"));
        Assert.Equal(new DialogueRowId("InstanceContentTextData", 10, "Text"), fromDirector.Row);

        // Mismatched clip fails open to director; mismatched director fails open cleanly.
        var afterMismatch = TalkHandler.ApplySubtitleInstanceContentIdentity(
            store!,
            "Begin operation!",
            default,
            new InstanceContentTextClipSnapshot(11, 0, IsSubtitle: true),
            _ => new DialogueRowId("InstanceContentTextData", 10, "Text"));
        Assert.Equal(new DialogueRowId("InstanceContentTextData", 10, "Text"), afterMismatch.Row);

        var bothMismatch = TalkHandler.ApplySubtitleInstanceContentIdentity(
            store!,
            "Begin operation!",
            default,
            new InstanceContentTextClipSnapshot(11, 0, IsSubtitle: true),
            _ => new DialogueRowId("InstanceContentTextData", 11, "Text"));
        Assert.Null(bothMismatch.Row);

        // Existing ScriptRow or Row is preserved.
        var withScriptRow = new DialogueContext(ScriptRow: new DialogueRowId("VoiceMan", 99, "Text"));
        Assert.Equal(withScriptRow, TalkHandler.ApplySubtitleInstanceContentIdentity(
            store!,
            "Begin operation!",
            withScriptRow,
            new InstanceContentTextClipSnapshot(10, 0, IsSubtitle: true),
            _ => new DialogueRowId("InstanceContentTextData", 10, "Text")));

        var withRow = new DialogueContext(new DialogueRowId("DefaultTalk", 5, "Text"));
        Assert.Equal(withRow, TalkHandler.ApplySubtitleInstanceContentIdentity(
            store!,
            "Begin operation!",
            withRow,
            new InstanceContentTextClipSnapshot(10, 0, IsSubtitle: true),
            _ => new DialogueRowId("InstanceContentTextData", 10, "Text")));
    }

    private static void AppendFormattingMacro(List<byte> target, byte code)
    {
        target.Add(0x02); // payload start
        target.Add(code);
        target.Add(3);    // payload length 2, as a SeString integer
        target.Add(0x01);
        target.Add(0x01);
        target.Add(0x03); // payload end
    }
}
