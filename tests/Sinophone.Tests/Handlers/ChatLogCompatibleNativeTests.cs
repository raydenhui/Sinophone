using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

[Collection("NativeUiRuntime")]
public sealed unsafe class ChatLogCompatibleNativeTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();

    public void Dispose()
    {
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        _atk.Dispose();
    }

    // 1. Dynamic ChatLogLookup (synthetic SqPack, OpenCC, fallback, templates)

    [Fact]
    public void ChatLogLookup_SyntheticSqPack_IndexesLogMessageCol0WithFallbackOpenCcAndFuturePatchIds()
    {
        using var primarySource = CreateSyntheticRawSource(
            "chs",
            [
                (40u, "已进入安全区域。"),
                (41u, "You leave the sanctuary."), // untranslated -> must pull from fallback
                (999999u, "未来版本系统提示。"), // dynamic future-patch ID
                (500u, "_rsv_500_-1_1_C0_S"), // reserved placeholder -> must be skipped
            ]);

        using var fallbackSource = CreateSyntheticRawSource(
            "tc",
            [
                (41u, "已離開安全區域。"),
                (42u, "已儲存裝備套組。"),
            ]);

        var primaryRaw = NativeSurfaceLookup.ReadRawActionSheets(primarySource);
        var fallbackRaw = NativeSurfaceLookup.ReadRawActionSheets(fallbackSource);

        Assert.NotNull(primaryRaw);
        Assert.NotNull(fallbackRaw);
        Assert.True(primaryRaw!.ContainsKey("LogMessage"));

        var englishRows = new List<(uint Id, byte[] RawBytes)>
        {
            (40u, Encoding.UTF8.GetBytes("You have entered a sanctuary.")),
            (41u, Encoding.UTF8.GetBytes("You have left the sanctuary.")),
            (42u, Encoding.UTF8.GetBytes("Gear set saved.")),
            (500u, Encoding.UTF8.GetBytes("Reserved line.")),
            (999999u, Encoding.UTF8.GetBytes("Future patch system notice.")),
        };

        // Primary = Simplified, output conversion = SimplifiedToTraditional.
        var lookup = ChatLogLookup.Build(
            ChineseVariant.Simplified,
            ChineseConversion.SimplifiedToTraditional,
            primaryRaw,
            fallbackRaw,
            englishRows);

        Assert.Equal(4, lookup.StaticByIdCount);
        Assert.Equal(4, lookup.StaticByEnglishCount);

        // Primary Simplified row converted via OpenCC to Traditional.
        Assert.True(lookup.TryResolveLogMessage(40u, "You have entered a sanctuary.", out var cn40));
        Assert.Equal("已進入安全區域。", cn40);
        Assert.True(lookup.TryResolveStaticEnglish("You have entered a sanctuary.", out var cn40ByEn));
        Assert.Equal("已進入安全區域。", cn40ByEn);

        // Untranslated primary row filled from fallback variant.
        Assert.True(lookup.TryResolveLogMessage(41u, "You have left the sanctuary.", out var cn41));
        Assert.Equal("已離開安全區域。", cn41);

        // Row missing from primary filled from fallback.
        Assert.True(lookup.TryResolveLogMessage(42u, "Gear set saved.", out var cn42));
        Assert.Equal("已儲存裝備套組。", cn42);

        // Future-patch ID resolved dynamically.
        Assert.True(lookup.TryResolveLogMessage(999999u, "Future patch system notice.", out var cnFuture));
        Assert.Equal("未來版本系統提示。", cnFuture);

        // Reserved _rsv_ row skipped.
        Assert.False(lookup.TryResolveLogMessage(500u, "Reserved line.", out _));
    }

    [Fact]
    public void ChatLogLookup_ParameterizedTemplates_ResolveBinaryAndTextMacrosAndFailOpenOnComplexMacros()
    {
        // Build real binary SeString payloads with Lumina SeStringBuilder (lnum1 / lstr2).
        var enBinaryObtain = new SeStringBuilder()
            .AppendMacroString("You obtain <num(lnum1)> <string(lstr2)>.", default(Lumina.Text.Parse.MacroStringParseOptions))
            .ToArray();
        var cnBinaryObtain = new SeStringBuilder()
            .AppendMacroString("獲得了<string(lstr2)>×<num(lnum1)>。", default(Lumina.Text.Parse.MacroStringParseOptions))
            .ToArray();

        // Text-form macros (IntegerParameter / StringParameter / Format).
        var enTextGil = Encoding.UTF8.GetBytes("You obtain <Format(IntegerParameter(1),0)/> gil.");
        var cnTextGil = Encoding.UTF8.GetBytes("獲得了<IntegerParameter(1)/>金幣。");

        // Complex conditional <If(...)> macro -> MUST fail open (not indexed).
        var enConditional = new SeStringBuilder()
            .AppendMacroString("You obtain <if(lnum1,a ,some )>item.", default(Lumina.Text.Parse.MacroStringParseOptions))
            .ToArray();
        var cnConditional = Encoding.UTF8.GetBytes("獲得了<If(Equal(IntegerParameter(1),1))>一個<Else/>多個</If>道具。");

        // Complex <Sheet(...)> macro -> MUST fail open.
        var enSheet = Encoding.UTF8.GetBytes("You switch to <Sheet(ClassJob,IntegerParameter(1),0)/>.");
        var cnSheet = Encoding.UTF8.GetBytes("已切換為<Sheet(ClassJob,IntegerParameter(1),0)/>。");

        // Missing capture key in Chinese (references lstr9 not present in English) -> MUST fail open.
        var enMismatchKey = Encoding.UTF8.GetBytes("You greet <StringParameter(1)/>.");
        var cnMismatchKey = Encoding.UTF8.GetBytes("向<StringParameter(9)/>打招呼。");

        // Adjacent placeholders with no separator -> MUST fail open.
        var enAdjacent = Encoding.UTF8.GetBytes("Value: <StringParameter(1)/><IntegerParameter(2)/>.");
        var cnAdjacent = Encoding.UTF8.GetBytes("數值：<StringParameter(1)/><IntegerParameter(2)/>。");

        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["LogMessage"] = new()
            {
                [1001u] = [cnBinaryObtain],
                [1002u] = [cnTextGil],
                [1003u] = [cnConditional],
                [1004u] = [cnSheet],
                [1005u] = [cnMismatchKey],
                [1006u] = [cnAdjacent],
            },
        };

        var englishRows = new List<(uint Id, byte[] RawBytes)>
        {
            (1001u, enBinaryObtain),
            (1002u, enTextGil),
            (1003u, enConditional),
            (1004u, enSheet),
            (1005u, enMismatchKey),
            (1006u, enAdjacent),
        };

        var lookup = ChatLogLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishLogMessages: englishRows);

        Assert.Equal(2, lookup.TemplateCount);
        Assert.Equal(0, lookup.StaticByIdCount);

        // Reordered binary SeString placeholder substitution succeeds.
        Assert.True(lookup.TryResolveLogMessage(1001u, "You obtain 5 Hi-Potion.", out var cnObtain));
        Assert.Equal("獲得了Hi-Potion×5。", cnObtain);

        // Text-form Format(IntegerParameter) substitution succeeds.
        Assert.True(lookup.TryResolveLogMessage(1002u, "You obtain 1,250 gil.", out var cnGil));
        Assert.Equal("獲得了1,250金幣。", cnGil);

        // Non-matching rendered text for a known template ID fails open.
        Assert.False(lookup.TryResolveLogMessage(1002u, "Something completely different.", out _));

        // Conditional, Sheet, mismatched-key, and adjacent-placeholder rows all fail open.
        Assert.False(lookup.TryResolveLogMessage(1003u, "You obtain a item.", out _));
        Assert.False(lookup.TryResolveLogMessage(1004u, "You switch to Paladin.", out _));
        Assert.False(lookup.TryResolveLogMessage(1005u, "You greet Cid.", out _));
        Assert.False(lookup.TryResolveLogMessage(1006u, "Value: ABC123.", out _));
    }

    // 2. ChatLogTextPolicy, NativeUiPolicy.Claims, & Plugin.NeedsSurfaceLookup

    [Theory]
    [InlineData(XivChatType.Say)]
    [InlineData(XivChatType.Shout)]
    [InlineData(XivChatType.Yell)]
    [InlineData(XivChatType.TellIncoming)]
    [InlineData(XivChatType.TellOutgoing)]
    [InlineData(XivChatType.Party)]
    [InlineData(XivChatType.CrossParty)]
    [InlineData(XivChatType.Alliance)]
    [InlineData(XivChatType.FreeCompany)]
    [InlineData(XivChatType.FreeCompanyAnnouncement)]
    [InlineData(XivChatType.Ls1)]
    [InlineData(XivChatType.Ls8)]
    [InlineData(XivChatType.CrossLinkShell1)]
    [InlineData(XivChatType.CrossLinkShell8)]
    [InlineData(XivChatType.NoviceNetwork)]
    [InlineData(XivChatType.CustomEmote)]
    [InlineData(XivChatType.PvPTeam)]
    [InlineData(XivChatType.PvpTeamAnnouncement)]
    [InlineData(XivChatType.Echo)]
    [InlineData(XivChatType.Debug)]
    [InlineData(XivChatType.GmSay)]
    [InlineData(XivChatType.GmTell)]
    public void ChatLogTextPolicy_ExcludesAllPlayerGmAndEchoChannels(XivChatType channel)
    {
        Assert.True(ChatLogTextPolicy.IsExcludedChannel(channel));
        Assert.False(ChatLogTextPolicy.IsTranslatableChannel(channel));
    }

    [Theory]
    [InlineData(XivChatType.SystemMessage)]
    [InlineData(XivChatType.SystemError)]
    [InlineData(XivChatType.ErrorMessage)]
    [InlineData(XivChatType.Notice)]
    [InlineData(XivChatType.NPCDialogue)]
    [InlineData(XivChatType.NPCDialogueAnnouncements)]
    [InlineData(XivChatType.LootNotice)]
    [InlineData(XivChatType.Crafting)]
    [InlineData(XivChatType.Gathering)]
    [InlineData(XivChatType.GatheringSystemMessage)]
    [InlineData(XivChatType.GlamourNotifications)]
    [InlineData(XivChatType.Progress)]
    public void ChatLogTextPolicy_AllowsGameGeneratedSystemChannels(XivChatType channel)
    {
        Assert.False(ChatLogTextPolicy.IsExcludedChannel(channel));
        Assert.True(ChatLogTextPolicy.IsTranslatableChannel(channel));
    }

    [Fact]
    public void ChatLogTextPolicy_TimestampSplitting_PreservesValidTimestampsAndIgnoresNonTimestamps()
    {
        Assert.True(ChatLogTextPolicy.SplitTimestampPrefix("[12:34] You enter a sanctuary.", out var p1, out var b1));
        Assert.Equal("[12:34] ", p1);
        Assert.Equal("You enter a sanctuary.", b1);

        Assert.True(ChatLogTextPolicy.SplitTimestampPrefix("[08:05:59] Gear set saved.", out var p2, out var b2));
        Assert.Equal("[08:05:59] ", p2);
        Assert.Equal("Gear set saved.", b2);

        Assert.True(ChatLogTextPolicy.SplitTimestampPrefix("[1:23 PM] You obtain 500 gil.", out var p3, out var b3));
        Assert.Equal("[1:23 PM] ", p3);
        Assert.Equal("You obtain 500 gil.", b3);

        // Non-timestamp bracketed prefixes must not be stripped.
        Assert.False(ChatLogTextPolicy.SplitTimestampPrefix("[Party] Hello world", out var p4, out var b4));
        Assert.Equal(string.Empty, p4);
        Assert.Equal("[Party] Hello world", b4);
    }

    [Fact]
    public void ChatLogTextPolicy_RespectsNativeUiPolicyClaims_AndPluginNeedsSurfaceLookup()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };
        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;

        Assert.False(ChatLogTextPolicy.IsChatLogInGameText(config));
        Assert.False(Plugin.NeedsSurfaceLookup(config));

        config.ChatLogSettings.Mode = DisplayMode.InGameText;
        Assert.True(ChatLogTextPolicy.IsChatLogInGameText(config));
        Assert.True(Plugin.NeedsSurfaceLookup(config));

        // When NativePage is serving and claims CombatAndLinkedChatLog (e.g. PageAllSheets or
        // CombatAndLinkedChatLog=NativePage), ChatLogTextPolicy must yield immediately.
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.CombatAndLinkedChatLog]);
        config.NativeUiEnabled = true;
        config.PageAllSheets = true;
        Assert.True(NativeUiPolicy.Claims(config, NativeComponent.CombatAndLinkedChatLog));
        Assert.False(ChatLogTextPolicy.IsChatLogInGameText(config));

        config.PageAllSheets = false;
        config.CombatAndLinkedChatLogSettings.Mode = DisplayMode.NativePage;
        Assert.True(NativeUiPolicy.Claims(config, NativeComponent.CombatAndLinkedChatLog));
        Assert.False(ChatLogTextPolicy.IsChatLogInGameText(config));

        config.CombatAndLinkedChatLogSettings.Mode = DisplayMode.Off;
        NativeUiRuntime.SetServed(null);
        Assert.False(NativeUiPolicy.Claims(config, NativeComponent.CombatAndLinkedChatLog));
        Assert.True(ChatLogTextPolicy.IsChatLogInGameText(config));
    }

    // 3. ChatLogTranslationCache (bounded ring-buffer eviction & correlation)

    [Fact]
    public void ChatLogTranslationCache_EvictsOldestAtCapacity_AndCorrelatesPendingLogIds()
    {
        var cache = new ChatLogTranslationCache(capacity: 3, pendingCapacity: 4, pendingMaxAgeMs: 200);
        cache.Record("Line 1", "第一行");
        cache.Record("Line 2", "第二行");
        cache.Record("Line 3", "第三行");
        Assert.Equal(3, cache.Count);

        // Refresh Line 1 so Line 2 becomes oldest.
        cache.Record("Line 1", "第一行");
        cache.Record("Line 4", "第四行");

        Assert.Equal(3, cache.Count);
        Assert.True(cache.TryGetChinese("Line 1", out var cn1));
        Assert.Equal("第一行", cn1);
        Assert.False(cache.TryGetChinese("Line 2", out _));
        Assert.True(cache.TryGetChinese("Line 3", out _));
        Assert.True(cache.TryGetChinese("Line 4", out _));

        // Pending LogMessageId correlation consumes matching ID and expires stale IDs.
        cache.EnqueuePendingLogMessageId(100u, nowTickMs: 1000);
        cache.EnqueuePendingLogMessageId(200u, nowTickMs: 1050);

        Assert.True(cache.TryConsumePendingLogMessage(
            "You obtain 50 gil.",
            nowTickMs: 1100,
            static (id, _) => id == 200u ? "獲得了50金幣。" : null,
            out var matched));
        Assert.Equal("獲得了50金幣。", matched);

        // ID 100 expires once age > 200ms.
        Assert.False(cache.TryConsumePendingLogMessage(
            "Anything",
            nowTickMs: 1300,
            static (_, _) => "不該命中",
            out _));

        // StoryLineRestored helper populates both message and "Sender: Message" forms.
        ChatLogPanelHandler.RecordStoryLinePair(cache, "Alphinaud", "阿爾菲諾", "Let us make haste.", "我們快走吧。");
        Assert.True(cache.TryGetChinese("Let us make haste.", out var storyMsg));
        Assert.Equal("我們快走吧。", storyMsg);
        Assert.True(cache.TryGetChinese("Alphinaud: Let us make haste.", out var storyFull));
        Assert.Equal("阿爾菲諾：我們快走吧。", storyFull);
    }

    // 4. ChatLogLineRewriter (binary SeString splitting, colors, Link guard, idempotency)

    [Fact]
    public void ChatLogLineRewriter_RewritesLinesAcrossCrAndNewLineMacro_PreservesColorsTimestampsAndSkipsLinks()
    {
        var translations = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["You have entered a sanctuary."] = "已進入安全區域。",
            ["Gear set saved."] = "已儲存裝備套組。",
            ["You obtain a Bronze Sword."] = "獲得了青銅劍。",
        };

        bool TryTranslate(string en, out string cn) => translations.TryGetValue(en, out cn!);

        // Construct a realistic multi-line binary SeString buffer:
        // Line 1: [ColorType(56)] "[12:34] " [ColorType(0)] [ColorType(57)] "You have entered a sanctuary." [ColorType(0)] + '\r'
        // Line 2: [ColorType(57)] "[12:35] " [Link(item)] "You obtain a Bronze Sword." [Link(0)] [ColorType(0)] + MacroCode.NewLine
        // Line 3: "[12:36] Cloud Strife: hello everyone!" + '\r'
        // Line 4: [ColorType(57)] "[12:37] Gear set saved." [ColorType(0)]
        var builder = new SeStringBuilder();
        builder
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(56).EndMacro()
            .Append("[12:34] ")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro()
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(57).EndMacro()
            .Append("You have entered a sanctuary.")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro()
            .Append("\r")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(57).EndMacro()
            .Append("[12:35] ")
            .BeginMacro(MacroCode.Link).AppendUIntExpression(3).AppendUIntExpression(1601).EndMacro()
            .Append("You obtain a Bronze Sword.")
            .BeginMacro(MacroCode.Link).AppendUIntExpression(0).EndMacro()
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro()
            .AppendNewLine()
            .Append("[12:36] Cloud Strife: hello everyone!\r")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(57).EndMacro()
            .Append("[12:37] Gear set saved.")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro();

        var inputBytes = builder.ToArray();
        Assert.True(NativeSeString.TryValidate(inputBytes, out _));

        Assert.True(ChatLogLineRewriter.TryRewrite(inputBytes, TryTranslate, out var rewrittenNullTerminated));
        Assert.Equal((byte)0, rewrittenNullTerminated[^1]);

        var rewrittenSpan = rewrittenNullTerminated.AsSpan(0, rewrittenNullTerminated.Length - 1);
        Assert.True(NativeSeString.TryValidate(rewrittenSpan, out _));

        // Extract plain text and verify each line!
        var plain = new ReadOnlySeStringSpan(rewrittenSpan).ExtractText();
        Assert.Contains("[12:34] 已進入安全區域。\r", plain);
        // Line 2 had MacroCode.Link -> MUST remain untouched English even though its text is in the dictionary!
        Assert.Contains($"[12:35] You obtain a Bronze Sword.{Environment.NewLine}", plain);
        // Line 3 is player chat -> untouched!
        Assert.Contains("[12:36] Cloud Strife: hello everyone!\r", plain);
        // Line 4 translated with timestamp intact!
        Assert.Contains("[12:37] 已儲存裝備套組。", plain);

        // Verify ColorType and Link macros were preserved verbatim!
        var colorTypeCount = 0;
        var linkCount = 0;
        var newLineMacroCount = 0;
        foreach (var payload in new ReadOnlySeStringSpan(rewrittenSpan))
        {
            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            if (payload.MacroCode == MacroCode.ColorType)
                colorTypeCount++;
            else if (payload.MacroCode == MacroCode.Link)
                linkCount++;
            else if (payload.MacroCode == MacroCode.NewLine)
                newLineMacroCount++;
        }

        Assert.Equal(8, colorTypeCount);
        Assert.Equal(2, linkCount);
        Assert.Equal(1, newLineMacroCount);

        // Idempotency: rewriting the already-rewritten bytes must return false (zero mutation).
        Assert.False(ChatLogLineRewriter.TryRewrite(rewrittenNullTerminated, TryTranslate, out var secondAttempt));
        Assert.Empty(secondAttempt);
    }

    // 5. Allocated unmanaged AddonChatLogPanel tests (hash-gate, selection guard, restore)

    [Fact]
    public void ChatLogPanelHandler_AllocatedAddonChatLogPanel_HashGatedSwapSkipsSelectionAndRestoresOriginalBytes()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };
        config.ChatLogSettings.Mode = DisplayMode.InGameText;

        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["LogMessage"] = new()
            {
                [40u] = [Encoding.UTF8.GetBytes("已進入安全區域。")],
                [42u] = [Encoding.UTF8.GetBytes("已儲存裝備套組。")],
            },
        };
        var chatLookup = ChatLogLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            rawSheets,
            englishLogMessages:
            [
                (40u, Encoding.UTF8.GetBytes("You have entered a sanctuary.")),
                (42u, Encoding.UTF8.GetBytes("Gear set saved.")),
            ]);

        var cache = new ChatLogTranslationCache();
        cache.Record("You obtain 100 gil.", "獲得了100金幣。");

        var panel = Alloc<AddonChatLogPanel>();
        panel->AtkUnitBase.IsVisible = true;
        var chatTextNode = AllocTextNodeRaw(ToNullTerminated("[12:00] You have entered a sanctuary.\r[12:01] Cloud Strife: hi"));
        panel->ChatText = chatTextNode;
        panel->LogViewer.ChatText = chatTextNode;
        panel->LogViewer.IsSelectingText = false;

        var state = new ChatLogPanelBufferState();
        var setTextCalls = 0;

        void WriteNode(AtkTextNode* node, byte[] utf8)
        {
            setTextCalls++;
            WriteRawNodeText(node, utf8);
        }

        // Frame 1: translates matched system line, leaves player chat untouched.
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(1, setTextCalls);
        Assert.Equal("[12:00] 已進入安全區域。\r[12:01] Cloud Strife: hi", ReadNodeText(chatTextNode));
        Assert.True(state.HasAppliedSwap);

        // Frame 2 (steady frame, unchanged buffer): O(1) hash hit, ZERO SetText calls!
        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(1, setTextCalls);
        // No PostDraw restore: Chinese remains rendered in ChatText across frames.
        Assert.Equal("[12:00] 已進入安全區域。\r[12:01] Cloud Strife: hi", ReadNodeText(chatTextNode));

        // PostRefresh / PostShow calls ResetObservation() even when FFXIV does not rewrite ChatText.
        // OriginalEnglishUtf8 and HasAppliedSwap must remain intact so disable/restore still works.
        state.ResetObservation();
        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(1, setTextCalls);
        Assert.True(state.HasAppliedSwap);
        Assert.NotNull(state.OriginalEnglishUtf8);
        Assert.True(ChatLogPanelHandler.RestorePanelCore(panel, state, WriteNode));
        Assert.Equal(2, setTextCalls);
        Assert.Equal("[12:00] You have entered a sanctuary.\r[12:01] Cloud Strife: hi", ReadNodeText(chatTextNode));

        // Re-apply before testing selection guard.
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(3, setTextCalls);
        Assert.Equal("[12:00] 已進入安全區域。\r[12:01] Cloud Strife: hi", ReadNodeText(chatTextNode));

        // While user is drag-selecting text (LogViewer.IsSelectingText = true), even a new buffer MUST be skipped!
        var updatedEnglishWithSelection = "[12:00] You have entered a sanctuary.\r[12:02] You obtain 100 gil.";
        WriteRawNodeText(chatTextNode, ToNullTerminated(updatedEnglishWithSelection));
        panel->LogViewer.IsSelectingText = true;
        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(3, setTextCalls);
        Assert.Equal(updatedEnglishWithSelection, ReadNodeText(chatTextNode));

        // Selection ends -> new line immediately rewrites!
        panel->LogViewer.IsSelectingText = false;
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(4, setTextCalls);
        Assert.Equal("[12:00] 已進入安全區域。\r[12:02] 獲得了100金幣。", ReadNodeText(chatTextNode));

        // Switching ChatLog off restores exact original English bytes on PreDraw!
        config.ChatLogSettings.Mode = DisplayMode.Off;
        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(5, setTextCalls);
        Assert.Equal(updatedEnglishWithSelection, ReadNodeText(chatTextNode));
        Assert.False(state.HasAppliedSwap);

        // Re-enable -> rewrites again.
        config.ChatLogSettings.Mode = DisplayMode.InGameText;
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(6, setTextCalls);
        Assert.Equal("[12:00] 已進入安全區域。\r[12:02] 獲得了100金幣。", ReadNodeText(chatTextNode));

        // NativePage claim (NativeUiRuntime.Serving = true + CombatAndLinkedChatLog = NativePage) restores original English bytes!
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.CombatAndLinkedChatLog]);
        config.NativeUiEnabled = true;
        config.CombatAndLinkedChatLogSettings.Mode = DisplayMode.NativePage;
        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(7, setTextCalls);
        Assert.Equal(updatedEnglishWithSelection, ReadNodeText(chatTextNode));
        Assert.False(state.HasAppliedSwap);

        // Re-enable in InGameText, verify explicit RestorePanelCore (hide/close/dispose) restores exact bytes.
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        config.NativeUiEnabled = false;
        config.CombatAndLinkedChatLogSettings.Mode = DisplayMode.Off;
        config.ChatLogSettings.Mode = DisplayMode.InGameText;
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(8, setTextCalls);
        Assert.Equal("[12:00] 已進入安全區域。\r[12:02] 獲得了100金幣。", ReadNodeText(chatTextNode));

        Assert.True(ChatLogPanelHandler.RestorePanelCore(panel, state, WriteNode));
        Assert.Equal(9, setTextCalls);
        Assert.Equal(updatedEnglishWithSelection, ReadNodeText(chatTextNode));
        Assert.False(state.HasAppliedSwap);

        // Re-apply on real panel, then verify AddonAddress guard: a different panel pointer must NOT touch ChatText.
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, chatLookup, WriteNode));
        Assert.Equal(10, setTextCalls);
        var otherPanel = Alloc<AddonChatLogPanel>();
        otherPanel->ChatText = chatTextNode;
        Assert.False(ChatLogPanelHandler.RestorePanelCore(otherPanel, state, WriteNode));
        Assert.Equal(10, setTextCalls);
        Assert.Equal("[12:00] 已進入安全區域。\r[12:02] 獲得了100金幣。", ReadNodeText(chatTextNode));
    }

    // 6. Defensive hardening regressions (static-ID validation, weak templates,
    //    SeString Hyphen/NBSP/NewLine, and AddonChatLogPanel node-type guard)

    [Fact]
    public void ChatLogLookup_StaticIdValidation_RejectsMismatchedEnglishAndPreventsCachePoisoning()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["LogMessage"] = new()
            {
                [40u] = [Encoding.UTF8.GetBytes("已進入安全區域。")],
                [42u] = [Encoding.UTF8.GetBytes("已儲存裝備套組。")],
            },
        };
        var lookup = ChatLogLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishLogMessages:
            [
                (40u, Encoding.UTF8.GetBytes("You have entered a sanctuary.")),
                (42u, Encoding.UTF8.GetBytes("Gear set saved.")),
            ]);

        // Unrelated English text MUST NOT resolve against static LogMessageId 40.
        Assert.False(lookup.TryResolveLogMessage(40u, "You obtain 500 gil.", out _));
        Assert.False(lookup.TryResolveLogMessage(40u, "Alphinaud: Let us make haste.", out _));
        Assert.False(lookup.TryResolveLogMessage(40u, "", out _));

        // End-to-end pending queue correlation: an unrelated message arriving within 250ms
        // must NOT consume pending static ID 40 or poison the translation cache.
        var cache = new ChatLogTranslationCache();
        cache.EnqueuePendingLogMessageId(40u, nowTickMs: 1000);

        Assert.False(cache.TryConsumePendingLogMessage(
            "You obtain 500 gil.",
            nowTickMs: 1050,
            (id, en) => lookup.TryResolveLogMessage(id, en, out var cn) ? cn : null,
            out _));
        Assert.False(cache.TryGetChinese("You obtain 500 gil.", out _));

        // Pending ID 40 remains queued and resolves its true English line cleanly.
        Assert.True(cache.TryConsumePendingLogMessage(
            "You have entered a sanctuary.",
            nowTickMs: 1100,
            (id, en) => lookup.TryResolveLogMessage(id, en, out var cn) ? cn : null,
            out var matched));
        Assert.Equal("已進入安全區域。", matched);
    }

    [Fact]
    public void ChatLogLookup_TryBuildTemplate_RejectsWeakPunctuationAndShortConnectiveTemplates()
    {
        // Weak templates that MUST be rejected: punctuation-only or short unanchored connectives.
        (string En, string Cn)[] weakRows =
        [
            ("<StringParameter(1)/> and <StringParameter(2)/>.", "<StringParameter(1)/>和<StringParameter(2)/>。"),
            ("<StringParameter(1)/>: “<StringParameter(2)/>”.", "<StringParameter(1)/>：「<StringParameter(2)/>」。"),
            ("<StringParameter(1)/>, <StringParameter(2)/>, <StringParameter(3)/>, <StringParameter(4)/>, <StringParameter(5)/>",
                "<StringParameter(1)/>、<StringParameter(2)/>、<StringParameter(3)/>、<StringParameter(4)/>、<StringParameter(5)/>"),
            ("“<StringParameter(1)/>” - “<StringParameter(2)/>”", "「<StringParameter(1)/>」-「<StringParameter(2)/>」"),
            ("<StringParameter(1)/> with <StringParameter(2)/>.", "<StringParameter(1)/>與<StringParameter(2)/>。"),
        ];

        foreach (var (en, cn) in weakRows)
        {
            Assert.False(
                ChatLogLookup.TryBuildTemplate(Encoding.UTF8.GetBytes(en), Encoding.UTF8.GetBytes(cn), out _),
                $"Expected weak template to be rejected: {en}");
        }

        // Strong anchored & 8+-alphanumeric unanchored templates MUST still succeed.
        Assert.True(ChatLogLookup.TryBuildTemplate(
            Encoding.UTF8.GetBytes("<StringParameter(1)/> has joined the party."),
            Encoding.UTF8.GetBytes("<StringParameter(1)/>加入了小隊。"),
            out var anchoredTemplate));
        Assert.True(anchoredTemplate.TryResolve("Alphinaud has joined the party.", out var joinedCn));
        Assert.Equal("Alphinaud加入了小隊。", joinedCn);

        Assert.True(ChatLogLookup.TryBuildTemplate(
            Encoding.UTF8.GetBytes("<StringParameter(1)/> has been defeated by <StringParameter(2)/>."),
            Encoding.UTF8.GetBytes("<StringParameter(1)/>被<StringParameter(2)/>擊倒了。"),
            out var strongUnanchored));
        Assert.True(strongUnanchored.TryResolve("Ifrit has been defeated by Warrior of Light.", out var defeatCn));
        Assert.Equal("Ifrit被Warrior of Light擊倒了。", defeatCn);
    }

    [Fact]
    public void ChatLogLookupAndLineRewriter_HandleBinaryHyphenNbspSoftHyphenAndMultiLineSeNewLines()
    {
        // Build binary SeString LogMessage rows containing Hyphen, NonBreakingSpace, and SoftHyphen.
        var enStaticHyphen = new SeStringBuilder()
            .Append("Cross")
            .BeginMacro(MacroCode.Hyphen).EndMacro()
            .Append("world")
            .BeginMacro(MacroCode.NonBreakingSpace).EndMacro()
            .Append("party")
            .BeginMacro(MacroCode.SoftHyphen).EndMacro()
            .Append(" formed.")
            .ToArray();
        var cnStaticHyphen = new SeStringBuilder()
            .Append("已組成跨服")
            .BeginMacro(MacroCode.Hyphen).EndMacro()
            .Append("小隊。")
            .ToArray();

        var enTemplateHyphen = new SeStringBuilder()
            .Append("You obtain a ")
            .Append("Hi")
            .BeginMacro(MacroCode.Hyphen).EndMacro()
            .Append("Potion")
            .BeginMacro(MacroCode.NonBreakingSpace).EndMacro()
            .Append("from ")
            .BeginMacro(MacroCode.String).AppendLocalStringExpression(1).EndMacro()
            .Append(".")
            .ToArray();
        var cnTemplateHyphen = new SeStringBuilder()
            .Append("從")
            .BeginMacro(MacroCode.String).AppendLocalStringExpression(1).EndMacro()
            .Append("獲得了高級")
            .BeginMacro(MacroCode.Hyphen).EndMacro()
            .Append("治療藥。")
            .ToArray();

        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["LogMessage"] = new()
            {
                [2001u] = [cnStaticHyphen],
                [2002u] = [cnTemplateHyphen],
            },
        };
        var lookup = ChatLogLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishLogMessages:
            [
                (2001u, enStaticHyphen),
                (2002u, enTemplateHyphen),
            ]);

        // Hyphen -> '-', NonBreakingSpace -> ' ', SoftHyphen ignored, \u00A0 normalized.
        Assert.True(lookup.TryResolveStaticEnglish("Cross-world\u00A0party formed.", out var staticCn));
        Assert.Equal("已組成跨服-小隊。", staticCn);

        // Dalamud SeString (as delivered by IChatGui.ChatMessage) turns MacroCode.Hyphen into en-dash
        // and drops MacroCode.NonBreakingSpace in TextValue; ReadCleanSeString must decode raw bytes
        // consistently via SeStringNodeText so ChatLogLookup matches static & template rows.
        var dalamudStaticSeString = Dalamud.Game.Text.SeStringHandling.SeString.Parse(enStaticHyphen);
        var decodedStatic = ChatLogPanelHandler.ReadCleanSeString(dalamudStaticSeString);
        Assert.Equal("Cross-world party formed.", decodedStatic);
        Assert.True(lookup.TryResolveLogMessage(2001u, decodedStatic, out var staticCnFromDalamud));
        Assert.Equal("已組成跨服-小隊。", staticCnFromDalamud);

        var dalamudTemplateSeString = Dalamud.Game.Text.SeStringHandling.SeString.Parse(new SeStringBuilder()
            .Append("You obtain a Hi")
            .BeginMacro(MacroCode.Hyphen).EndMacro()
            .Append("Potion")
            .BeginMacro(MacroCode.NonBreakingSpace).EndMacro()
            .Append("from Cid.")
            .ToArray());
        var decodedTemplate = ChatLogPanelHandler.ReadCleanSeString(dalamudTemplateSeString);
        Assert.Equal("You obtain a Hi-Potion from Cid.", decodedTemplate);
        Assert.True(lookup.TryResolveLogMessage(2002u, decodedTemplate, out var tplCnFromDalamud));
        Assert.Equal("從Cid獲得了高級-治療藥。", tplCnFromDalamud);

        Assert.True(lookup.TryResolveLogMessage(2002u, "You obtain a Hi-Potion\u00A0from Cid.", out var tplCn));
        Assert.Equal("從Cid獲得了高級-治療藥。", tplCn);

        // ChatLogLineRewriter: odd count (1) of MacroCode.Hyphen + 1 NonBreakingSpace + 1 SoftHyphen
        // inside a colored line must NOT fail AreInteriorMacrosBalanced, and multiline Chinese output
        // inside a macro buffer must encode '\n' as binary MacroCode.NewLine (02 10 01 03).
        var dict = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Cross-world party formed."] = "已組成跨服-小隊。\n請準備出發。",
        };
        bool TryTranslate(string en, out string cn) => dict.TryGetValue(en, out cn!);

        var lineBytes = new SeStringBuilder()
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(57).EndMacro()
            .Append("[12:34] Cross")
            .BeginMacro(MacroCode.Hyphen).EndMacro()
            .Append("world")
            .BeginMacro(MacroCode.NonBreakingSpace).EndMacro()
            .Append("party")
            .BeginMacro(MacroCode.SoftHyphen).EndMacro()
            .Append(" formed.")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro()
            .ToArray();

        Assert.True(ChatLogLineRewriter.TryRewrite(lineBytes, TryTranslate, out var rewritten));
        var rewrittenSpan = rewritten.AsSpan(0, rewritten.Length - 1);
        Assert.True(NativeSeString.TryValidate(rewrittenSpan, out _));

        // Raw ASCII '\n' must NOT appear inside a SeString macro buffer; binary MacroCode.NewLine must be used.
        Assert.DoesNotContain((byte)'\n', rewrittenSpan.ToArray());
        var hasSeNewLine = false;
        var colorCount = 0;
        foreach (var payload in new ReadOnlySeStringSpan(rewrittenSpan))
        {
            if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                if (payload.MacroCode == MacroCode.NewLine)
                    hasSeNewLine = true;
                else if (payload.MacroCode == MacroCode.ColorType)
                    colorCount++;
            }
        }

        Assert.True(hasSeNewLine);
        Assert.Equal(2, colorCount);
        Assert.Equal("[12:34] 已組成跨服-小隊。\n請準備出發。", SeStringNodeText.DecodeSeStringPlainText(rewrittenSpan));
    }

    [Fact]
    public void ChatLogPanelHandler_NonTextChatTextNode_FailsOpenWithoutMutatingOrCrashing()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };
        config.ChatLogSettings.Mode = DisplayMode.InGameText;

        var panel = Alloc<AddonChatLogPanel>();
        panel->AtkUnitBase.IsVisible = true;
        var fakeNode = AllocTextNodeRaw(ToNullTerminated("[12:00] You have entered a sanctuary."));
        // Simulate a shifted AddonChatLogPanel struct pointing ChatText at a non-Text node.
        fakeNode->AtkResNode.Type = NodeType.Image;
        panel->ChatText = fakeNode;

        var state = new ChatLogPanelBufferState();
        var cache = new ChatLogTranslationCache();
        cache.Record("You have entered a sanctuary.", "已進入安全區域。");
        var setTextCalls = 0;

        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(
            panel,
            state,
            config,
            cache,
            ChatLogLookup.Empty,
            (_, _) => setTextCalls++));
        Assert.Equal(0, setTextCalls);
        Assert.False(state.HasAppliedSwap);

        // Even if state previously held a swap, RestorePanelCore must fail open when Type != NodeType.Text.
        state.AddonAddress = (nint)panel;
        state.ChatTextAddress = (nint)fakeNode;
        state.OriginalEnglishUtf8 = ToNullTerminated("orig");
        state.HasAppliedSwap = true;
        Assert.False(ChatLogPanelHandler.RestorePanelCore(panel, state, (_, _) => setTextCalls++));
        Assert.Equal(0, setTextCalls);
    }

    [Fact]
    public void ChatLogPanelHandler_WordWrapMutationOnSetText_PreservesFastPathAndRestoresOriginalEnglish()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };
        config.ChatLogSettings.Mode = DisplayMode.InGameText;

        var cache = new ChatLogTranslationCache();
        cache.Record("You have entered a sanctuary.", "已進入安全區域。\n請好好休息。");

        var panel = Alloc<AddonChatLogPanel>();
        panel->AtkUnitBase.IsVisible = true;
        var originalEnglish = "[12:00] You have entered a sanctuary.\r[12:01] Cloud Strife: hi";
        var chatTextNode = AllocTextNodeRaw(ToNullTerminated(originalEnglish));
        panel->ChatText = chatTextNode;
        panel->LogViewer.ChatText = chatTextNode;
        panel->LogViewer.IsSelectingText = false;

        var state = new ChatLogPanelBufferState();
        var setTextCalls = 0;

        // Simulate FFXIV AtkTextNode::SetText with WordWrap mutating \n to \r and inserting a wrap \r.
        void WriteNodeWithWordWrap(AtkTextNode* node, byte[] utf8)
        {
            setTextCalls++;
            var text = SeStringNodeText.DecodeSeStringPlainText(utf8.AsSpan(0, utf8.Length - 1));
            if (text.Contains("已進入安全區域。", StringComparison.Ordinal))
            {
                text = text.Replace("\n", "\r", StringComparison.Ordinal)
                           .Replace("安全區域。", "安全\r區域。", StringComparison.Ordinal);
                WriteRawNodeText(node, ToNullTerminated(text));
                return;
            }

            WriteRawNodeText(node, utf8);
        }

        // Frame 1: rewrites and captures live post-SetText wrapped bytes.
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNodeWithWordWrap));
        Assert.Equal(1, setTextCalls);
        Assert.Equal("[12:00] 已進入安全\r區域。\r請好好休息。\r[12:01] Cloud Strife: hi", ReadNodeText(chatTextNode));
        Assert.True(state.HasAppliedSwap);
        Assert.NotNull(state.OriginalEnglishUtf8);

        // Frame 2: O(1) steady-state fast path MUST hit even though SetText mutated the bytes.
        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNodeWithWordWrap));
        Assert.Equal(1, setTextCalls);
        Assert.True(state.HasAppliedSwap);
        Assert.NotNull(state.OriginalEnglishUtf8);

        // PostShow/PostRefresh resets observation -> self-guard still matches post-SetText hash/length!
        state.ResetObservation();
        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNodeWithWordWrap));
        Assert.Equal(1, setTextCalls);
        Assert.True(state.HasAppliedSwap);
        Assert.NotNull(state.OriginalEnglishUtf8);

        // RestorePanelCore matches post-SetText hash/length and restores exact original English bytes!
        Assert.True(ChatLogPanelHandler.RestorePanelCore(panel, state, WriteNodeWithWordWrap));
        Assert.Equal(2, setTextCalls);
        Assert.Equal(originalEnglish, ReadNodeText(chatTextNode));
        Assert.False(state.HasAppliedSwap);
    }

    [Fact]
    public void ChatLogPanelHandler_RefreshPanelCore_RestoresEnglishWithoutSynchronousRewrite()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };
        config.ChatLogSettings.Mode = DisplayMode.InGameText;

        var cache = new ChatLogTranslationCache();
        cache.Record("Gear set saved.", "已儲存裝備套組。");

        var panel = Alloc<AddonChatLogPanel>();
        panel->AtkUnitBase.IsVisible = true;
        var chatTextNode = AllocTextNodeRaw(ToNullTerminated("[12:00] Gear set saved."));
        panel->ChatText = chatTextNode;
        panel->LogViewer.ChatText = chatTextNode;

        var state = new ChatLogPanelBufferState();
        var setTextCalls = 0;
        void WriteNode(AtkTextNode* node, byte[] utf8)
        {
            setTextCalls++;
            WriteRawNodeText(node, utf8);
        }

        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNode));
        Assert.Equal("[12:00] 已儲存裝備套組。", ReadNodeText(chatTextNode));
        Assert.Equal(1, setTextCalls);

        // RefreshPanelCore restores English and resets observation without synchronously rewriting back to Chinese.
        Assert.True(ChatLogPanelHandler.RefreshPanelCore(panel, state, enabled: true, WriteNode));
        Assert.Equal(2, setTextCalls);
        Assert.Equal("[12:00] Gear set saved.", ReadNodeText(chatTextNode));
        Assert.False(state.HasAppliedSwap);
        Assert.Equal(0UL, state.LastObservedHash);

        // Next PreDraw translates cleanly.
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNode));
        Assert.Equal(3, setTextCalls);
        Assert.Equal("[12:00] 已儲存裝備套組。", ReadNodeText(chatTextNode));
    }

    [Fact]
    public void ChatLogLineRewriter_JoinsWrappedAndMultiLineSegmentsWithoutCrossingTimestampsOrLinks()
    {
        var translations = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Alphinaud: We must make haste to the clockwork-driven outpost."] =
                "阿爾菲諾：我們必須儘快前往發條驅動的前哨站。",
            ["Cid: Garlean mechanization advances swiftly."] =
                "席德：加雷馬的機械化進展迅速。",
            ["Y'shtola: First sentence.\nSecond sentence."] =
                "雅·修特拉：第一句。\n第二句。",
            ["Gear set saved."] = "已儲存裝備套組。",
            ["Unmatched line. Continuation with link."] = "不該跨越連結翻譯。",
        };

        bool TryTranslate(string en, out string cn) => translations.TryGetValue(en, out cn!);

        // Line 1-3: 3-line WordWrap with single outer ColorType + intra-word dash.
        // Line 4-5: 2-line WordWrap with soft-hyphen (-\r).
        // Line 6-7: 2-line explicit Story entry with per-line ColorType envelopes.
        // Line 8-9: unmatched line followed by a Link line (must NOT merge across Link!).
        // Line 10: new timestamped line (must NOT merge with previous unmatched line!).
        var builder = new SeStringBuilder();
        builder
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(61).EndMacro()
            .Append("[12:34] Alphinaud: We must make haste to the\r")
            .Append("clockwork-\rdriven outpost.")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro()
            .Append("\r")
            .Append("[12:34] Cid: Garlean mecha-\rnization advances swiftly.\r")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(61).EndMacro()
            .Append("[12:35] Y'shtola: First sentence.")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro()
            .AppendNewLine()
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(61).EndMacro()
            .Append("Second sentence.")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro()
            .Append("\r")
            .Append("[12:36] Unmatched line.\r")
            .BeginMacro(MacroCode.Link).AppendUIntExpression(3).AppendUIntExpression(1601).EndMacro()
            .Append("Continuation with link.")
            .BeginMacro(MacroCode.Link).AppendUIntExpression(0).EndMacro()
            .Append("\r")
            .Append("[12:37] Gear set saved.");

        var inputBytes = builder.ToArray();
        Assert.True(NativeSeString.TryValidate(inputBytes, out _));

        Assert.True(ChatLogLineRewriter.TryRewrite(inputBytes, TryTranslate, out var rewritten));
        var rewrittenSpan = rewritten.AsSpan(0, rewritten.Length - 1);
        Assert.True(NativeSeString.TryValidate(rewrittenSpan, out _));

        var plain = SeStringNodeText.DecodeSeStringPlainText(rewrittenSpan);
        Assert.Contains("[12:34] 阿爾菲諾：我們必須儘快前往發條驅動的前哨站。\r", plain);
        Assert.Contains("[12:34] 席德：加雷馬的機械化進展迅速。\r", plain);
        Assert.Contains("[12:35] 雅·修特拉：第一句。\n第二句。\r", plain);
        Assert.Contains("[12:36] Unmatched line.\rContinuation with link.\r", plain);
        Assert.Contains("[12:37] 已儲存裝備套組。", plain);

        // Idempotency: rewriting the already-rewritten buffer returns false.
        Assert.False(ChatLogLineRewriter.TryRewrite(rewritten, TryTranslate, out _));
    }

    [Fact]
    public void ChatLogLookup_BinaryMultiArgValueMacros_KiloDigitFixedFloat_ResolveTemplates()
    {
        var opts = default(Lumina.Text.Parse.MacroStringParseOptions);

        var enKilo = new SeStringBuilder().AppendMacroString("You obtain <kilo(lnum1,\\,)> gil.", in opts).ToArray();
        var cnKilo = new SeStringBuilder().AppendMacroString("獲得了<kilo(lnum1,\\,)>金幣。", in opts).ToArray();

        var enDigit = new SeStringBuilder().AppendMacroString("Time remaining: <digit(lnum1,2)> minutes.", in opts).ToArray();
        var cnDigit = new SeStringBuilder().AppendMacroString("剩餘時間：<digit(lnum1,2)>分鐘。", in opts).ToArray();

        var enFixed = new SeStringBuilder().AppendMacroString("Record length: <fixed(lnum1,2)> ilms.", in opts).ToArray();
        var cnFixed = new SeStringBuilder().AppendMacroString("紀錄尺寸：<fixed(lnum1,2)>星寸。", in opts).ToArray();

        var enFloat = new SeStringBuilder().AppendMacroString("Cast duration: <float(lnum1,2,\\.)> seconds.", in opts).ToArray();
        var cnFloat = new SeStringBuilder().AppendMacroString("詠唱時間：<float(lnum1,2,\\.)>秒。", in opts).ToArray();

        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["LogMessage"] = new()
            {
                [3001u] = [cnKilo],
                [3002u] = [cnDigit],
                [3003u] = [cnFixed],
                [3004u] = [cnFloat],
            },
        };

        var lookup = ChatLogLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishLogMessages:
            [
                (3001u, enKilo),
                (3002u, enDigit),
                (3003u, enFixed),
                (3004u, enFloat),
            ]);

        Assert.Equal(4, lookup.TemplateCount);

        Assert.True(lookup.TryResolveByLogMessageId(3001u, "You obtain 12,500 gil.", out var cn1));
        Assert.Equal("獲得了12,500金幣。", cn1);

        Assert.True(lookup.TryResolveByLogMessageId(3002u, "Time remaining: 05 minutes.", out var cn2));
        Assert.Equal("剩餘時間：05分鐘。", cn2);

        Assert.True(lookup.TryResolveByLogMessageId(3003u, "Record length: 42.50 ilms.", out var cn3));
        Assert.Equal("紀錄尺寸：42.50星寸。", cn3);

        Assert.True(lookup.TryResolveByLogMessageId(3004u, "Cast duration: 2.50 seconds.", out var cn4));
        Assert.Equal("詠唱時間：2.50秒。", cn4);
    }

    [Fact]
    public void ChatLogNormalization_NormalizesLoneCarriageReturn_AcrossLookupAndCache()
    {
        Assert.Equal("Line one.\nLine two.", ChatLogLookup.NormalizeKey("Line one.\rLine two."));
        Assert.Equal("Line one.\nLine two.", ChatLogTextPolicy.NormalizeLineKey("Line one.\rLine two."));

        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["LogMessage"] = new()
            {
                [4001u] = [Encoding.UTF8.GetBytes("第一行。\n第二行。")],
            },
        };
        var lookup = ChatLogLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            rawSheets,
            englishLogMessages: [(4001u, Encoding.UTF8.GetBytes("First line.\nSecond line."))]);

        Assert.True(lookup.TryResolveByLogMessageId(4001u, "First line.\rSecond line.", out var byId));
        Assert.Equal("第一行。\n第二行。", byId);
        Assert.True(lookup.TryResolveStaticEnglish("First line.\rSecond line.", out var byText));
        Assert.Equal("第一行。\n第二行。", byText);

        var cache = new ChatLogTranslationCache();
        cache.Record("Alphinaud: First line.\rSecond line.", "阿爾菲諾：第一行。\r第二行。");
        Assert.True(cache.TryGetChinese("Alphinaud: First line.\nSecond line.", out var cachedCn));
        Assert.Equal("阿爾菲諾：第一行。\n第二行。", cachedCn);
    }

    [Fact]
    public void ChatLogLookup_RejectsEmptyEnglishStaticRows_AndStrictIdLookupPreventsWrongPendingConsumption()
    {
        var benignOnlyEn = new SeStringBuilder()
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro()
            .ToArray();

        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["LogMessage"] = new()
            {
                [40u] = [Encoding.UTF8.GetBytes("已進入安全區域。")],
                [501u] = [Encoding.UTF8.GetBytes("不該污染快取")],
                [502u] = [Encoding.UTF8.GetBytes("保留列不該索引")],
            },
        };

        var lookup = ChatLogLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishLogMessages:
            [
                (40u, Encoding.UTF8.GetBytes("You have entered a sanctuary.")),
                (501u, benignOnlyEn), // cleans to empty -> must NOT enter staticById without validation
                (502u, Encoding.UTF8.GetBytes("_rsv_502_-1_1_C0_S")), // reserved English -> must NOT enter staticById
            ]);

        Assert.Equal(1, lookup.StaticByIdCount);
        Assert.False(lookup.TryResolveByLogMessageId(501u, "Any unrelated message.", out _));
        Assert.False(lookup.TryResolveByLogMessageId(502u, "Any unrelated message.", out _));

        // Unknown/unindexed non-zero LogMessageId MUST NOT fall back to TryResolveStaticEnglish.
        Assert.False(lookup.TryResolveByLogMessageId(9001u, "You have entered a sanctuary.", out _));
        Assert.False(lookup.TryResolveLogMessage(9001u, "You have entered a sanctuary.", out _));
        Assert.True(lookup.TryResolveLogMessage(0u, "You have entered a sanctuary.", out var zeroIdCn));
        Assert.Equal("已進入安全區域。", zeroIdCn);

        // Pending queue correlation: unindexed ID 9001 ahead of static ID 40 must NOT be consumed by ID 40's message.
        var cache = new ChatLogTranslationCache();
        cache.EnqueuePendingLogMessageId(9001u, nowTickMs: 1000);
        cache.EnqueuePendingLogMessageId(40u, nowTickMs: 1010);

        Assert.True(cache.TryConsumePendingLogMessage(
            "You have entered a sanctuary.",
            nowTickMs: 1050,
            (id, en) => lookup.TryResolveByLogMessageId(id, en, out var cn) ? cn : null,
            out var matched));
        Assert.Equal("已進入安全區域。", matched);

        // ID 40 was consumed, while ID 9001 remained queued (not falsely consumed).
        var seenIds = new List<uint>();
        Assert.False(cache.TryConsumePendingLogMessage(
            "Check remaining queue",
            nowTickMs: 1060,
            (id, _) =>
            {
                seenIds.Add(id);
                return null;
            },
            out _));
        Assert.Equal([9001u], seenIds);
    }

    [Fact]
    public void ChatLogPanelHandler_SupersededByCombatAndLinkedChatLogNativePage_YieldsRestoresAndRescansWhenReleased()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;

        config.ChatLogSettings.Mode = DisplayMode.InGameText;
        config.CombatAndLinkedChatLogSettings.Mode = DisplayMode.NativePage;

        var cache = new ChatLogTranslationCache();
        cache.Record("You have entered a sanctuary.", "已進入安全區域。");

        var panel = Alloc<AddonChatLogPanel>();
        panel->AtkUnitBase.IsVisible = true;
        var chatTextNode = AllocTextNodeRaw(ToNullTerminated("[12:00] You have entered a sanctuary."));
        panel->ChatText = chatTextNode;
        panel->LogViewer.ChatText = chatTextNode;

        var state = new ChatLogPanelBufferState();
        var setTextCalls = 0;
        void WriteNode(AtkTextNode* node, byte[] utf8)
        {
            setTextCalls++;
            WriteRawNodeText(node, utf8);
        }

        // 1. Before NativePage actively serves CombatAndLinkedChatLog, ChatLog InGameText still translates.
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.True(ChatLogTextPolicy.IsChatLogInGameText(config));
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNode));
        Assert.Equal("[12:00] 已進入安全區域。", ReadNodeText(chatTextNode));
        Assert.True(state.HasAppliedSwap);

        // 2. Once NativePage serves CombatAndLinkedChatLog, ChatLog yields cleanly and restores original English.
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.CombatAndLinkedChatLog]);
        Assert.False(ChatLogTextPolicy.IsChatLogInGameText(config));
        Assert.Equal(DisplayMode.Off, NativeUiPolicy.ModeFor(config, TranslationSurface.ChatLog));
        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNode));
        Assert.Equal("[12:00] You have entered a sanctuary.", ReadNodeText(chatTextNode));
        Assert.False(state.HasAppliedSwap);

        // 3. Even when no swap was active while superseded (unmatched buffer observed earlier), releasing
        //    CombatAndLinkedChatLog resets observation so the next PreDraw immediately rescans and translates.
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        var laterLine = "[12:05] Gear set saved.";
        WriteRawNodeText(chatTextNode, ToNullTerminated(laterLine));
        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNode));
        Assert.NotEqual(0UL, state.LastObservedHash);

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.CombatAndLinkedChatLog]);
        Assert.False(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNode));
        Assert.Equal(0UL, state.LastObservedHash);

        cache.Record("Gear set saved.", "已儲存裝備套組。");
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNode));
        Assert.Equal("[12:05] 已儲存裝備套組。", ReadNodeText(chatTextNode));
    }

    [Fact]
    public void ChatLogPanelHandler_RestorePanelCore_ClearsWordWrapAndEllipsisWithoutRewrappingOriginalText()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };
        config.ChatLogSettings.Mode = DisplayMode.InGameText;

        var cache = new ChatLogTranslationCache();
        cache.Record("Gear set saved.", "已儲存裝備套組。");

        const string wrappedOriginal =
            "[12:00] Using a glamour prism on the selected item and \rplacing it into the glamour dresser.\r[12:01] Gear set saved.";
        const TextFlags initialFlags = TextFlags.MultiLine | TextFlags.WordWrap | TextFlags.Ellipsis;

        var panel = Alloc<AddonChatLogPanel>();
        panel->AtkUnitBase.IsVisible = true;
        var chatTextNode = AllocTextNodeRaw(ToNullTerminated(wrappedOriginal));
        chatTextNode->Width = 460;
        chatTextNode->Height = 150;
        chatTextNode->TextFlags = initialFlags;
        panel->ChatText = chatTextNode;
        panel->LogViewer.ChatText = chatTextNode;
        panel->LogViewer.IsSelectingText = false;

        var state = new ChatLogPanelBufferState();
        var setTextFlags = new List<TextFlags>();
        void WriteNodeRewrappingTightLines(AtkTextNode* node, byte[] utf8)
        {
            setTextFlags.Add(node->TextFlags);
            var raw = Encoding.UTF8.GetString(utf8, 0, Math.Max(0, utf8.Length - 1));
            var normalized = raw.Replace('\n', '\r');
            if ((node->TextFlags & TextFlags.WordWrap) != 0)
            {
                var maxPerLine = Math.Max(1, node->Width / 10);
                var sb = new StringBuilder(normalized.Length + 4);
                var lineLen = 0;
                foreach (var ch in normalized)
                {
                    if (lineLen >= maxPerLine)
                    {
                        sb.Append('\r');
                        lineLen = 0;
                    }

                    sb.Append(ch);
                    lineLen = ch == '\r' ? 0 : lineLen + 1;
                }

                normalized = sb.ToString();
            }

            if ((node->TextFlags & TextFlags.Ellipsis) != 0)
                normalized += "…";

            WriteRawNodeText(node, ToNullTerminated(normalized));
        }

        // First translate and restore directly via RestorePanelCore.
        Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNodeRewrappingTightLines));
        Assert.True(ChatLogPanelHandler.RestorePanelCore(panel, state, WriteNodeRewrappingTightLines));
        Assert.Equal(TextFlags.MultiLine, setTextFlags[^1]);
        Assert.Equal(wrappedOriginal, ReadNodeText(chatTextNode));
        Assert.DoesNotContain("\r\r", ReadNodeText(chatTextNode), StringComparison.Ordinal);
        Assert.DoesNotContain("…", ReadNodeText(chatTextNode), StringComparison.Ordinal);
        Assert.Equal(initialFlags, chatTextNode->TextFlags);
        Assert.Equal((ushort)460, chatTextNode->Width);
        Assert.Equal((ushort)150, chatTextNode->Height);

        // Repeat 3 cycles through ProcessPanelPreDrawCore -> RefreshPanelCore.
        for (var cycle = 0; cycle < 3; cycle++)
        {
            Assert.True(ChatLogPanelHandler.ProcessPanelPreDrawCore(panel, state, config, cache, ChatLogLookup.Empty, WriteNodeRewrappingTightLines));
            Assert.True(ChatLogPanelHandler.RefreshPanelCore(panel, state, enabled: true, WriteNodeRewrappingTightLines));
            Assert.Equal(TextFlags.MultiLine, setTextFlags[^1]);
            Assert.Equal(wrappedOriginal, ReadNodeText(chatTextNode));
            Assert.DoesNotContain("\r\r", ReadNodeText(chatTextNode), StringComparison.Ordinal);
            Assert.DoesNotContain("…", ReadNodeText(chatTextNode), StringComparison.Ordinal);
            Assert.Equal(initialFlags, chatTextNode->TextFlags);
            Assert.Equal((ushort)460, chatTextNode->Width);
            Assert.Equal((ushort)150, chatTextNode->Height);
        }
    }

    // Helpers

    private static NativeRawPageSource CreateSyntheticRawSource(string languageSuffix, (uint Id, string Text)[] rows)
    {
        var exh = NativeTestData.BuildExh(
            fixedSize: 12,
            stringOffsets: [0],
            pages: rows.Select(static r => (r.Id, 1u)).ToArray(),
            languages: [5]);

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/LogMessage.exh"] = exh,
        };

        foreach (var (id, text) in rows)
        {
            files[$"exd/LogMessage_{id}_{languageSuffix}.exd"] = NativeTestData.BuildExd(
                [(id, NativeTestData.BuildPayload(12, [0], text), 0)]);
        }

        return new NativeRawPageSource(path => files.GetValueOrDefault(path), languageSuffix);
    }

    private T* Alloc<T>() where T : unmanaged => _atk.Alloc<T>();

    private AtkTextNode* AllocTextNodeRaw(byte[] utf8NullTerminated)
        => _atk.AllocTextNodeRaw(utf8NullTerminated, width: 0, height: 0);

    private void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
        => _atk.WriteRawNodeText(node, utf8NullTerminated);

    private static byte[] ToNullTerminated(string text)
        => DrawNodeSwapper.ToNullTerminatedUtf8(text);

    private static string ReadNodeText(AtkTextNode* node)
        => AtkNodeFixture.ReadNodeText(node);

    [Fact]
    public void LogMessageTemplate_TryResolve_BacktracksOnRepeatedLiteralsAndEnforcesStepLimit()
    {
        var template = LogMessageTemplate.Compile(
            [
                new TemplatePart(true, "p1"),
                new TemplatePart(false, " - "),
                new TemplatePart(true, "p2"),
                new TemplatePart(false, "!"),
            ],
            [
                new TemplatePart(true, "p1"),
                new TemplatePart(false, "："),
                new TemplatePart(true, "p2"),
                new TemplatePart(false, "！"),
            ]);

        Assert.True(template.TryResolve("Alpha - Beta - Gamma!", out var resolved));
        Assert.Equal("Alpha：Beta - Gamma！", resolved);

        var repeat = LogMessageTemplate.Compile(
            [
                new TemplatePart(true, "p1"),
                new TemplatePart(false, ":"),
                new TemplatePart(true, "p2"),
                new TemplatePart(false, ":"),
                new TemplatePart(true, "p1"),
            ],
            [
                new TemplatePart(true, "p1"),
                new TemplatePart(false, "="),
                new TemplatePart(true, "p2"),
            ]);

        // Greedy matching would bind p1="a", p2="b:a", failing the final p1 check; backtracking binds p1="a:b", p2="c".
        Assert.True(repeat.TryResolve("a:b:c:a:b", out var repeatResolved));
        Assert.Equal("a:b=c", repeatResolved);

        // Input with many repeated separators exceeding MaxBacktrackSteps fails cleanly.
        var bomb = LogMessageTemplate.Compile(
            [
                new TemplatePart(true, "a"),
                new TemplatePart(false, "x"),
                new TemplatePart(true, "b"),
                new TemplatePart(false, "x"),
                new TemplatePart(true, "c"),
                new TemplatePart(false, "x"),
                new TemplatePart(true, "a"),
                new TemplatePart(false, "Z"),
            ],
            [new TemplatePart(true, "a")]);
        Assert.False(bomb.TryResolve(new string('x', 40) + "Q" + new string('x', 40) + "Z", out _));
    }

    [Fact]
    public void ChatLogLineRewriter_PlainTextMultilineTranslation_EncodesBinarySeStringNewLine()
    {
        var raw = ToNullTerminated("[12:00] You have entered a sanctuary.");
        var rewritten = ChatLogLineRewriter.TryRewrite(
            raw.AsSpan(0, raw.Length - 1),
            (string body, out string translated) =>
            {
                if (body == "You have entered a sanctuary.")
                {
                    translated = "已進入安全區域。\n請好好休息。";
                    return true;
                }

                translated = string.Empty;
                return false;
            },
            out var output);

        Assert.True(rewritten);
        var payload = output.AsSpan(0, output.Length - 1);
        Assert.True(SeStringNodeText.HasSeStringMacros(payload));
        Assert.Equal("[12:00] 已進入安全區域。\n請好好休息。", SeStringNodeText.DecodeSeStringPlainText(payload));
    }

    [Fact]
    public void ChatLogTranslationCache_TryConsumePendingLogMessage_ReleasesLockDuringResolverEvaluation()
    {
        var cache = new ChatLogTranslationCache(capacity: 8, pendingCapacity: 24, pendingMaxAgeMs: 5000);
        for (uint id = 1; id <= 20; id++)
            cache.EnqueuePendingLogMessageId(id, nowTickMs: 1000);

        var otherThreadCompleted = false;
        var matched = cache.TryConsumePendingLogMessage(
            "Target line.",
            nowTickMs: 1010,
            (id, _) =>
            {
                if (id == 18u)
                {
                    var task = Task.Run(() =>
                    {
                        cache.Record("Side line", "旁路訊息");
                        Assert.True(cache.TryGetChinese("Side line", out var sideCn));
                        Assert.Equal("旁路訊息", sideCn);
                        cache.EnqueuePendingLogMessageId(999u, nowTickMs: 1020);
                        otherThreadCompleted = true;
                    });

                    Assert.True(task.Wait(TimeSpan.FromSeconds(5)), "Resolver ran while holding _gate lock.");
                    return "目標訊息。";
                }

                return null;
            },
            out var chinese);

        Assert.True(matched);
        Assert.True(otherThreadCompleted);
        Assert.Equal("目標訊息。", chinese);

        // Verify matched ID 18 was removed while unmatched IDs and newly enqueued ID 999 remain in order.
        var remaining = new List<uint>();
        Assert.False(cache.TryConsumePendingLogMessage(
            "Inspect remaining.",
            nowTickMs: 1030,
            (id, _) =>
            {
                remaining.Add(id);
                return null;
            },
            out _));
        Assert.Equal(20, remaining.Count);
        Assert.DoesNotContain(18u, remaining);
        Assert.Equal(999u, remaining[^1]);
    }

    [Fact]
    public void ChatLogLineRewriter_TimestampDisabled50LineBuffer_AvoidsCrossEntryJoinsAndPreservesWrappedColorEntries()
    {
        // 1. 50 distinct timestamp-disabled ColorType entries separated by '\r'.
        var formatted = new SeStringBuilder();
        for (var i = 0; i < 50; i++)
        {
            formatted
                .BeginMacro(MacroCode.ColorType).AppendUIntExpression(57).EndMacro()
                .Append($"Distinct formatted system line {i}.")
                .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro();
            if (i < 49)
                formatted.Append("\r");
        }

        // Append a timestamp-disabled wrapped multi-line ColorType entry with soft-hyphen (-\r).
        formatted
            .Append("\r")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(61).EndMacro()
            .Append("Cid: Garlean mecha-\rnization advances swiftly.")
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0).EndMacro();

        var formattedCalls = 0;
        bool TranslateFormatted(string en, out string cn)
        {
            formattedCalls++;
            if (en == "Distinct formatted system line 10.")
            {
                cn = "獨立格式化系統行10。";
                return true;
            }

            if (en == "Cid: Garlean mechanization advances swiftly.")
            {
                cn = "席德：加雷馬的機械化進展迅速。";
                return true;
            }

            cn = string.Empty;
            return false;
        }

        var formattedBytes = formatted.ToArray();
        Assert.True(ChatLogLineRewriter.TryRewrite(formattedBytes, TranslateFormatted, out var formattedOut));
        var formattedPlain = SeStringNodeText.DecodeSeStringPlainText(formattedOut.AsSpan(0, formattedOut.Length - 1));
        Assert.Contains("獨立格式化系統行10。", formattedPlain);
        Assert.Contains("席德：加雷馬的機械化進展迅速。", formattedPlain);
        // 50 single-line calls + at most 3 calls for the wrapped 2-line entry (line1, joined space, joined soft-hyphen).
        Assert.InRange(formattedCalls, 52, 54);

        // 2. 50 distinct timestamp-disabled entries separated by '\n' / MacroCode.NewLine.
        var hardBreak = new SeStringBuilder();
        for (var i = 0; i < 50; i++)
        {
            hardBreak.Append($"Distinct hard-break line {i}.");
            if (i == 24)
                hardBreak.AppendNewLine();
            else if (i < 49)
                hardBreak.Append("\n");
        }

        var hardBreakCalls = 0;
        bool TranslateHardBreak(string en, out string cn)
        {
            hardBreakCalls++;
            if (en == "Distinct hard-break line 7.")
            {
                cn = "獨立硬換行訊息7。";
                return true;
            }

            cn = string.Empty;
            return false;
        }

        var hardBreakBytes = hardBreak.ToArray();
        Assert.True(ChatLogLineRewriter.TryRewrite(hardBreakBytes, TranslateHardBreak, out var hardBreakOut));
        var hardBreakPlain = SeStringNodeText.DecodeSeStringPlainText(hardBreakOut.AsSpan(0, hardBreakOut.Length - 1));
        Assert.Contains("獨立硬換行訊息7。", hardBreakPlain);
        Assert.Equal(50, hardBreakCalls);
    }

    [Fact]
    public void ChatLogTextPolicy_NormalizeLineKey_FastPathReturnsOriginalInstanceWhenClean()
    {
        var clean = "You have entered a sanctuary.";
        var normalizedClean = ChatLogTextPolicy.NormalizeLineKey(clean);
        Assert.True(ReferenceEquals(clean, normalizedClean));

        Assert.Equal("Line one.\nLine two.", ChatLogTextPolicy.NormalizeLineKey("  Line one.\r\nLine two.  "));
        Assert.Equal("Cross world\nline", ChatLogTextPolicy.NormalizeLineKey("Cross\u00A0world\rline"));
        Assert.Equal(string.Empty, ChatLogTextPolicy.NormalizeLineKey("   "));
    }
}
