using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Serilog.Events;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Unit and real allocated-ATK-node tests for <see cref="QuestTextPolicy"/> and
/// <see cref="QuestHandler"/> covering independent gating, bilingual title formatting,
/// <c>_ToDoList</c> affix/counter/right-alignment rules, persistent <c>PreDraw</c> swaps, and
/// mandatory <c>PostDraw</c> English restoration on <c>JournalResult</c> and <c>JournalAccept</c>.
/// </summary>
public sealed unsafe class QuestHandlerTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();
    private int _setTextCalls;
    private int _resizeCalls;

    public void Dispose()
    {
        _atk.Dispose();
    }

    [Theory]
    [InlineData("初出茅廬", "Close to Home", false, "初出茅廬")]
    [InlineData("初出茅廬", "Close to Home", true, "初出茅廬 (Close to Home)")]
    [InlineData("初出茅廬", "  Close to Home  ", true, "初出茅廬 (Close to Home)")]
    [InlineData("初出茅廬", "", true, "初出茅廬")]
    [InlineData("Same", "Same", true, "Same")]
    public void FormatQuestTitle_RespectsShowEnglish(string cn, string en, bool showEnglish, string expected)
        => Assert.Equal(expected, QuestTextPolicy.FormatQuestTitle(cn, en, showEnglish));

    [Theory]
    [InlineData("• Deliver supplies 0/3", "• ", "Deliver supplies", " 0/3")]
    [InlineData("・Slay Spriggans (1/5)", "・", "Slay Spriggans", " (1/5)")]
    [InlineData("\uE0BE Lv. 90 Speak with Alphinaud: 2/4", "\uE0BE Lv. 90 ", "Speak with Alphinaud", ": 2/4")]
    [InlineData("[90] Hold the line 04:30", "[90] ", "Hold the line", " 04:30")]
    [InlineData("- Defend the gate 0/3 (05:00)", "- ", "Defend the gate", " 0/3 (05:00)")]
    [InlineData("Plain objective text", "", "Plain objective text", "")]
    public void SplitAffixes_PreservesLeadingMarkersAndTrailingCountersOrTimers(
        string input,
        string expectedPrefix,
        string expectedCore,
        string expectedSuffix)
    {
        var (prefix, core, suffix) = QuestTextPolicy.SplitAffixes(input);
        Assert.Equal(expectedPrefix, prefix);
        Assert.Equal(expectedCore, core);
        Assert.Equal(expectedSuffix, suffix);
        Assert.Equal(input, prefix + core + suffix);
    }

    [Fact]
    public void TryTranslateMultiLine_PreservesPrefixesCountersTimersAndUntranslatedLines()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Deliver supplies"] = "運送物資",
            ["Speak with Baderon"] = "與巴德龍對話",
            ["Quest (Part 1)"] = "任務（第一部）",
        };

        // Verbatim title with parentheses matches directly without stripping.
        Assert.True(QuestTextPolicy.TryTranslateWithAffixes("Quest (Part 1)", s => map.GetValueOrDefault(s), out var verbatim));
        Assert.Equal("任務（第一部）", verbatim);

        // Multi-line _ToDoList block preserves prefix markers, progress counters, and line breaks.
        var block = "• Deliver supplies 0/3\n・Speak with Baderon (04:15)\nUntranslated extra line";
        Assert.True(QuestTextPolicy.TryTranslateMultiLine(block, s => map.GetValueOrDefault(s), out var translated));
        Assert.Equal("• 運送物資 0/3\n・與巴德龍對話 (04:15)\nUntranslated extra line", translated);
    }

    [Fact]
    public void TryTranslateMultiLine_TranslatesCompletedQuestParagraphsAndAdjacentMultiParagraphSeqEntries()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Miounne has given you three tasks to perform. As you make your way around Gridania, try approaching citizens who appear to be in need of help."]
                = "繆恩介紹了3處設施。在巡遊格里達尼亞的同時，試著積極地與有困難的市民進行對話。",
            ["You have completed all three tasks. Report back to Miounne at the Carline Canopy."]
                = "拜訪完了3處設施。回到魔女咖啡館，向繆恩報告。",
            ["Miounne explains that the three locations you visited will prove indispensable in your adventuring life. Heed well her advice, and travel further afield as your experience grows."]
                = "繆恩說，對於以格里達尼亞為據點的冒險者來說，這3處設施是不可或缺的。以這些設施為立足點，在認清自身能力的同時，適當拓寬行動範圍。",
            ["Denston mentions that Eynzahr had been hoping to speak with you."]
                = "丹斯頓提到艾恩札爾一直想和你談談。",
            ["With the mists parted, Denston deems it safe to set sail. ※Hullbreaker Isle (Hard) can be accessed via the Duty Finder."]
                = "船隻已經準備好了。突破謝爾達萊群島的黑渦傳說破艦島。\n\n※可以透過任務搜尋器參加。",
            ["Bear word of the day's events to Denston back in Limsa Lominsa."]
                = "回到利姆薩·羅敏薩向丹斯頓報告今天的經過。",
        };

        string? Lookup(string raw) => map.GetValueOrDefault(QuestLookup.NormalizeKey(raw));

        // 1. Completed quest with 3 paragraphs separated by \r\r and WordWrap single \r inside each paragraph.
        var completedBody =
            "Miounne has given you three tasks to perform. As you make your\rway around Gridania, try approaching citizens who appear to be in\rneed of help.\r\r"
            + "You have completed all three tasks. Report back to Miounne at the\rCarline Canopy.\r\r"
            + "Miounne explains that the three locations you visited will prove\rindispensable in your adventuring life. Heed well her advice, and\rtravel further afield as your experience grows.";

        Assert.True(QuestTextPolicy.TryTranslateMultiLine(completedBody, Lookup, out var translatedCompleted));
        Assert.Equal(
            "繆恩介紹了3處設施。在巡遊格里達尼亞的同時，試著積極地與有困難的市民進行對話。\n\n"
            + "拜訪完了3處設施。回到魔女咖啡館，向繆恩報告。\n\n"
            + "繆恩說，對於以格里達尼亞為據點的冒險者來說，這3處設施是不可或缺的。以這些設施為立足點，在認清自身能力的同時，適當拓寬行動範圍。",
            translatedCompleted);

        // 2. Completed quest where SEQ_02 itself contains \n\n※... alongside SEQ_01 and SEQ_03 in one node.
        var mixedSeqBody =
            "Denston mentions that Eynzahr\rhad been hoping to speak with you.\r\r"
            + "With the mists parted, Denston\rdeems it safe to set sail.\r\r"
            + "※Hullbreaker Isle (Hard) can be\raccessed via the Duty Finder.\r\r"
            + "Bear word of the day's events to\rDenston back in Limsa Lominsa.";

        Assert.True(QuestTextPolicy.TryTranslateMultiLine(mixedSeqBody, Lookup, out var translatedMixed));
        Assert.Equal(
            "丹斯頓提到艾恩札爾一直想和你談談。\n\n"
            + "船隻已經準備好了。突破謝爾達萊群島的黑渦傳說破艦島。\n\n※可以透過任務搜尋器參加。\n\n"
            + "回到利姆薩·羅敏薩向丹斯頓報告今天的經過。",
            translatedMixed);

        // 3. Partial match keeps an untranslated middle paragraph intact while preserving \n\n spacing.
        var partialBody =
            "You have completed all three tasks.\rReport back to Miounne at the Carline Canopy.\r\r"
            + "An untranslated future-patch\rparagraph stays English.\r\r"
            + "Bear word of the day's events to Denston back in Limsa Lominsa.";

        Assert.True(QuestTextPolicy.TryTranslateMultiLine(partialBody, Lookup, out var translatedPartial));
        Assert.Equal(
            "拜訪完了3處設施。回到魔女咖啡館，向繆恩報告。\n\n"
            + "An untranslated future-patch\rparagraph stays English.\n\n"
            + "回到利姆薩·羅敏薩向丹斯頓報告今天的經過。",
            translatedPartial);
    }

    [Theory]
    [InlineData(true, false, false, nameof(NodeFitMode.GrowSingleLine))]
    [InlineData(true, false, true, nameof(NodeFitMode.PreserveLayout))]
    [InlineData(false, false, false, nameof(NodeFitMode.PreserveLayout))]
    [InlineData(false, false, true, nameof(NodeFitMode.PreserveLayout))]
    [InlineData(false, true, false, nameof(NodeFitMode.WrapMultiLine))]
    [InlineData(false, true, true, nameof(NodeFitMode.WrapMultiLine))]
    [InlineData(true, true, true, nameof(NodeFitMode.WrapMultiLine))]
    public void ChooseToDoListFitMode_PreventsRightAlignedClipAndMultiLineOverflow(
        bool isTitle,
        bool isMultiLine,
        bool rightAligned,
        string expectedName)
        => Assert.Equal(
            Enum.Parse<NodeFitMode>(expectedName),
            QuestTextPolicy.ChooseToDoListFitMode(isTitle, isMultiLine, rightAligned));

    [Fact]
    public void RequiresPostDrawRestore_IsTrueOnlyForPluginScrapedJournalDialogs()
    {
        Assert.True(QuestTextPolicy.RequiresPostDrawRestore(QuestTextPolicy.JournalResultAddon));
        Assert.True(QuestTextPolicy.RequiresPostDrawRestore(QuestTextPolicy.JournalAcceptAddon));
        Assert.False(QuestTextPolicy.RequiresPostDrawRestore(QuestTextPolicy.ToDoListAddon));
        Assert.False(QuestTextPolicy.RequiresPostDrawRestore(QuestTextPolicy.JournalAddon));
        Assert.False(QuestTextPolicy.RequiresPostDrawRestore(QuestTextPolicy.JournalDetailAddon));
    }

    [Fact]
    public void JournalResult_AllocatedAtkNodes_TranslatesOnPreDrawAndRestoresExactEnglishOnPostDraw()
    {
        var lookup = CreateSampleQuestLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonJournalResult>();
        var root = Alloc<AtkResNode>();
        var titleNode = AllocTextNode("Close to Home", width: 220, height: 22);
        var summaryNode = AllocTextNode("Baderon wishes to introduce you to Limsa Lominsa.", width: 260, height: 48,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var rewardItemNode = AllocTextNode("Allagan Bronze Piece", width: 180, height: 20);
        var completeButtonText = AllocTextNode("Complete", width: 100, height: 20);

        addon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)titleNode;
        titleNode->AtkResNode.NextSiblingNode = (AtkResNode*)summaryNode;
        summaryNode->AtkResNode.NextSiblingNode = (AtkResNode*)rewardItemNode;
        rewardItemNode->AtkResNode.NextSiblingNode = (AtkResNode*)completeButtonText;
        addon->AtkTextNode250 = titleNode;
        addon->AtkTextNode258 = summaryNode;

        // Initial translate on PreDraw (JournalResult has no QuestId on Agent -> resolved via title!).
        var swapped = QuestHandler.TranslateJournalResultCore(
            swapper,
            addon,
            activeQuestId: 0,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: true,
            playerName: null);

        Assert.True(swapped);
        Assert.Equal("初出茅廬 (Close to Home)", ReadNodeText(titleNode));
        Assert.Equal("巴德龍想為你介紹利姆薩·羅敏薩。", ReadNodeText(summaryNode));
        // Reward item and Complete button are NEVER touched.
        Assert.Equal("Allagan Bronze Piece", ReadNodeText(rewardItemNode));
        Assert.Equal("Complete", ReadNodeText(completeButtonText));

        var resizeCallsAfterInitial = _resizeCalls;

        // PostDraw MUST restore exact original English bytes for TextAdvance & Questionable!
        swapper.RestoreAfterDraw(QuestTextPolicy.JournalResultAddon, &addon->AtkUnitBase);
        Assert.Equal("Close to Home", ReadNodeText(titleNode));
        Assert.Equal("Baderon wishes to introduce you to Limsa Lominsa.", ReadNodeText(summaryNode));
        Assert.Equal("Allagan Bronze Piece", ReadNodeText(rewardItemNode));
        Assert.Equal((ushort)220, titleNode->Width);
        Assert.Equal((ushort)48, summaryNode->Height);

        // Subsequent PreDraw/PostDraw cycles re-apply Chinese and restore English with ZERO re-measure.
        for (var frame = 0; frame < 3; frame++)
        {
            Assert.False(swapper.ApplyForDraw(QuestTextPolicy.JournalResultAddon, &addon->AtkUnitBase));
            Assert.Equal("初出茅廬 (Close to Home)", ReadNodeText(titleNode));
            Assert.Equal("巴德龍想為你介紹利姆薩·羅敏薩。", ReadNodeText(summaryNode));

            swapper.RestoreAfterDraw(QuestTextPolicy.JournalResultAddon, &addon->AtkUnitBase);
            Assert.Equal("Close to Home", ReadNodeText(titleNode));
            Assert.Equal("Baderon wishes to introduce you to Limsa Lominsa.", ReadNodeText(summaryNode));
        }

        Assert.Equal(resizeCallsAfterInitial, _resizeCalls);
    }

    [Fact]
    public void JournalAccept_AllocatedAtkNodes_TranslatesTitleAndCanvasTextAndRestoresOnPostDraw()
    {
        var lookup = CreateSampleQuestLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonJournalAccept>();
        var root = Alloc<AtkResNode>();
        var titleNode = AllocTextNode("Close to Home", width: 220, height: 22);
        var canvasNode = AllocTextNode("Speak with Baderon at the Drowning Wench.", width: 260, height: 48,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);

        addon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)titleNode;
        titleNode->AtkResNode.NextSiblingNode = (AtkResNode*)canvasNode;
        addon->QuestTitleText = titleNode;
        addon->JournalCanvasText = canvasNode;

        Assert.True(QuestHandler.TranslateJournalAcceptCore(
            swapper,
            addon,
            activeQuestId: 0,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: false,
            playerName: null));

        Assert.Equal("初出茅廬", ReadNodeText(titleNode));
        Assert.Equal("與沉溺海豚亭的巴德龍對話。", ReadNodeText(canvasNode));

        // PostDraw restores exact English bytes.
        swapper.RestoreAfterDraw(QuestTextPolicy.JournalAcceptAddon, &addon->AtkUnitBase);
        Assert.Equal("Close to Home", ReadNodeText(titleNode));
        Assert.Equal("Speak with Baderon at the Drowning Wench.", ReadNodeText(canvasNode));

        // Next PreDraw re-applies cleanly.
        Assert.False(swapper.ApplyForDraw(QuestTextPolicy.JournalAcceptAddon, &addon->AtkUnitBase));
        Assert.Equal("初出茅廬", ReadNodeText(titleNode));
        Assert.Equal("與沉溺海豚亭的巴德龍對話。", ReadNodeText(canvasNode));
    }

    [Fact]
    public void ToDoList_AllocatedAtkNodes_TranslatesTitlesAndObjectivesRespectingRightAlignedAndSteadySync()
    {
        var lookup = CreateSampleQuestLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AddonToDoList>();
        addon->RightAligned = true;
        var root = Alloc<AtkResNode>();
        root->Width = 280;
        var titleNode = AllocTextNode("Close to Home", width: 220, height: 20);
        var objectiveNode = AllocTextNode("• Speak with Baderon at the Drowning Wench. 0/1", width: 240, height: 20);
        titleNode->ParentNode = root;
        objectiveNode->ParentNode = root;

        addon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)titleNode;
        titleNode->AtkResNode.NextSiblingNode = (AtkResNode*)objectiveNode;

        var trackedByName = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            ["Close to Home"] = 65_537u,
        };

        // Compact ushort id 1 -> 65537.
        Assert.True(QuestHandler.TranslateToDoListCore(
            swapper,
            addon,
            trackedQuestIds: [1u],
            trackedLeveIds: [],
            trackedQuestIdByName: trackedByName,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: false,
            playerName: null));

        Assert.Equal("初出茅廬", ReadNodeText(titleNode));
        Assert.Equal("• 與沉溺海豚亭的巴德龍對話。 0/1", ReadNodeText(objectiveNode));

        // Persistent right-aligned HUD keeps PreserveLayout (never forcing Ellipsis|OverflowHidden
        // onto reused persistent nodes) while trimming narrow columns via TextFitter.
        Assert.Equal(TextFlags.None, titleNode->TextFlags);
        Assert.Equal(TextFlags.None, objectiveNode->TextFlags);

        // Persistent PreDraw SyncForDraw does zero SetText calls when Chinese is intact.
        var setTextBeforeSync = _setTextCalls;
        Assert.False(swapper.SyncForDraw(QuestTextPolicy.ToDoListAddon, &addon->AtkUnitBase));
        Assert.Equal(setTextBeforeSync, _setTextCalls);
    }

    [Fact]
    public void JournalDetailAndJournal_AllocatedAtkNodes_TranslateTitlesHeadersAndDetailsSafely()
    {
        var lookup = CreateSampleQuestLookup();
        var swapper = CreateSwapper();

        // JournalDetail: typed DutyNameTextNode + canvas summary node.
        var detail = Alloc<AddonJournalDetail>();
        var detailRoot = Alloc<AtkResNode>();
        var dutyTitle = AllocTextNode("Close to Home", width: 220, height: 22);
        var canvasBody = AllocTextNode("Baderon wishes to introduce you to Limsa Lominsa.", width: 280, height: 48,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        detail->AtkUnitBase.RootNode = detailRoot;
        detailRoot->ChildNode = (AtkResNode*)dutyTitle;
        dutyTitle->AtkResNode.NextSiblingNode = (AtkResNode*)canvasBody;
        detail->DutyNameTextNode = dutyTitle;

        Assert.True(QuestHandler.TranslateJournalDetailCore(
            swapper,
            detail,
            selectedQuestId: 65_537u,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: true,
            playerName: null));

        Assert.Equal("初出茅廬 (Close to Home)", ReadNodeText(dutyTitle));
        Assert.Equal("巴德龍想為你介紹利姆薩·羅敏薩。", ReadNodeText(canvasBody));
        // Persistent JournalDetail header must not force Ellipsis/OverflowHidden onto reused title nodes.
        Assert.Equal(0, (int)(dutyTitle->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden)));
        // Canvas body height must never exceed original height (maxWrapExtraHeight: 0).
        Assert.True(canvasBody->Height <= 48);

        // Journal (plain AtkUnitBase, zero magic node IDs): translates quest titles & genre labels
        // without forcing Ellipsis flags onto persistent list rows.
        var journal = Alloc<AtkUnitBase>();
        var journalRoot = Alloc<AtkResNode>();
        var genreNode = AllocTextNode("Seventh Umbral Era", width: 200, height: 20);
        var listQuestNode = AllocTextNode("Close to Home", width: 200, height: 20);
        journal->RootNode = journalRoot;
        journalRoot->ChildNode = (AtkResNode*)genreNode;
        genreNode->AtkResNode.NextSiblingNode = (AtkResNode*)listQuestNode;

        Assert.True(QuestHandler.TranslateJournalCore(
            swapper,
            journal,
            lookup,
            translateTitles: true,
            showEnglish: false));

        Assert.Equal("第七靈災篇", ReadNodeText(genreNode));
        Assert.Equal("初出茅廬", ReadNodeText(listQuestNode));
        Assert.Equal(0, (int)(genreNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden)));
        Assert.Equal(0, (int)(listQuestNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden)));
    }

    [Fact]
    public void JournalAndJournalDetail_CollectsSafeTreeListRenderersAndTracksTitleSignature()
    {
        var lookup = CreateSampleQuestLookup();
        var swapper = CreateSwapper();

        // Build a Journal addon with a ComponentType.TreeList (AllocatedItemRendererListLength > 0)
        // plus an unallocated second list (AllocatedItemRendererListLength == 0, ListLength == 4) to
        // prove zero-allocation bounds safety.
        var journal = Alloc<AtkUnitBase>();
        var treeCompNode = Alloc<AtkComponentNode>();
        treeCompNode->AtkResNode.Type = (NodeType)1001;
        var treeList = Alloc<AtkComponentTreeList>();
        var treeInfo = Alloc<AtkUldComponentInfo>();
        treeInfo->ComponentType = ComponentType.TreeList;
        treeList->AtkComponentList.AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)treeInfo;
        treeList->AtkComponentList.AtkComponentBase.UldManager.ObjectCount = 1;

        var renderer = Alloc<AtkComponentListItemRenderer>();
        var rendererTitle = AllocTextNode("Close to Home", width: 200, height: 20);
        renderer->ButtonTextNode = rendererTitle;
        var rendererList = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed((nuint)sizeof(AtkComponentList.ListItem));
        _atk.Track((nint)rendererList);
        rendererList[0].AtkComponentListItemRenderer = renderer;
        treeList->AtkComponentList.ItemRendererList = rendererList;
        treeList->AtkComponentList.ListLength = 1;
        treeList->AtkComponentList.AllocatedItemRendererListLength = 1;
        treeCompNode->Component = &treeList->AtkComponentList.AtkComponentBase;

        var emptyCompNode = Alloc<AtkComponentNode>();
        emptyCompNode->AtkResNode.Type = (NodeType)1002;
        var emptyList = Alloc<AtkComponentList>();
        var emptyInfo = Alloc<AtkUldComponentInfo>();
        emptyInfo->ComponentType = ComponentType.List;
        emptyList->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)emptyInfo;
        emptyList->AtkComponentBase.UldManager.ObjectCount = 1;
        emptyList->ItemRendererList = (AtkComponentList.ListItem*)0x1000; // must NOT be dereferenced!
        emptyList->ListLength = 4;
        emptyList->AllocatedItemRendererListLength = 0;
        emptyCompNode->Component = &emptyList->AtkComponentBase;

        var nodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(sizeof(AtkResNode*) * 2));
        _atk.Track((nint)nodeList);
        nodeList[0] = (AtkResNode*)treeCompNode;
        nodeList[1] = (AtkResNode*)emptyCompNode;
        journal->UldManager.NodeList = nodeList;
        journal->UldManager.NodeListCount = 2;

        Assert.True(QuestHandler.TranslateJournalCore(
            swapper,
            journal,
            lookup,
            translateTitles: true,
            showEnglish: false));
        Assert.Equal("初出茅廬", ReadNodeText(rendererTitle));
        Assert.Equal(0, (int)(rendererTitle->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden)));

        // JournalDetail signature must change when DutyNameTextNode changes even if SelectedQuestId lags.
        var detail = Alloc<AddonJournalDetail>();
        var titleNode = AllocTextNode("Close to Home", width: 220, height: 22);
        detail->DutyNameTextNode = titleNode;
        var sig1 = QuestHandler.ComputeJournalDetailSignature(selectedQuestId: 65_537u, detail);
        WriteRawNodeText(titleNode, DrawNodeSwapper.ToNullTerminatedUtf8("Storming the Hull"));
        var sig2 = QuestHandler.ComputeJournalDetailSignature(selectedQuestId: 65_537u, detail);
        Assert.NotEqual(sig1, sig2);
    }

    [Fact]
    public void JournalAcceptAndJournalResult_KeepAuthoritativeActiveQuestIdOnDuplicateTitles_AndExcludeButtons()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 100)], 1);
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);

        // Two starting-city quests sharing the EXACT same English name "Close to Home" but different
        // Chinese titles and scripts.
        var questPage = NativeTestData.BuildExd(
        [
            (65_537u, NativeTestData.BuildPayload(8, [0, 4], "初出茅廬（海都）", "ManFst001_00001"), 0),
            (65_538u, NativeTestData.BuildPayload(8, [0, 4], "初出茅廬（沙都）", "ManUld001_00002"), 0),
        ]);
        var clientScript1 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", "Speak with Baderon at the Drowning Wench."), 0),
        ]);
        var tcScript1 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", "與沉溺海豚亭的巴德龍對話。"), 0),
        ]);
        var clientScript2 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANULD001_00002_SEQ_00", "Speak with Momodi at the Quicksand."), 0),
        ]);
        var tcScript2 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANULD001_00002_SEQ_00", "與流沙屋的莫莫蒂對話。"), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_en.exd"] = clientScript1,
            ["exd/quest/000/ManUld001_00002.exh"] = scriptExh,
            ["exd/quest/000/ManUld001_00002_0_en.exd"] = clientScript2,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = questPage,
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_tc.exd"] = tcScript1,
            ["exd/quest/000/ManUld001_00002.exh"] = scriptExh,
            ["exd/quest/000/ManUld001_00002_0_tc.exd"] = tcScript2,
        };
        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_537u, "Close to Home", "ManFst001_00001"),
                (65_538u, "Close to Home", "ManUld001_00002"),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            readPrimarySheet: primarySource.ReadSheetStrings,
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");
        lookup.LoadScriptsSynchronously = true;

        // Dialogue store deliberately holds colliding button text (even sentence-length) and reward names.
        var artifact = new TranslationArtifact
        {
            Language = "tc",
            Scripts = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal)
            {
                ["TEXT_COLLIDE_01"] = new() { English = "Complete", Text = "誤譯按鈕！" },
                ["TEXT_COLLIDE_02"] = new() { English = "Accept this quest now.", Text = "誤譯按鈕長句！" },
                ["TEXT_COLLIDE_03"] = new() { English = "Allagan Bronze Piece", Text = "誤譯獎勵！" },
            },
        };
        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            [],
            ChineseVariant.Traditional,
            new FakePluginLog());

        var swapper = CreateSwapper();

        // 1. JournalAccept with authoritative activeQuestId = 65_538 (Ul'dah) must NOT be clobbered by 65_537.
        var accept = Alloc<AddonJournalAccept>();
        var acceptRoot = Alloc<AtkResNode>();
        var acceptTitle = AllocTextNode("Close to Home", width: 220, height: 22);
        var acceptCanvas = AllocTextNode("Speak with Momodi at the Quicksand.", width: 260, height: 48, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var acceptBtnText = AllocTextNode("Accept this quest now.", width: 120, height: 20);
        var acceptBtn = Alloc<AtkComponentButton>();
        acceptBtn->ButtonTextNode = acceptBtnText;
        accept->AtkUnitBase.RootNode = acceptRoot;
        acceptRoot->ChildNode = (AtkResNode*)acceptTitle;
        acceptTitle->AtkResNode.NextSiblingNode = (AtkResNode*)acceptCanvas;
        acceptCanvas->AtkResNode.NextSiblingNode = (AtkResNode*)acceptBtnText;
        accept->QuestTitleText = acceptTitle;
        accept->JournalCanvasText = acceptCanvas;
        accept->AcceptButton = acceptBtn;

        Assert.True(QuestHandler.TranslateJournalAcceptCore(
            swapper,
            accept,
            activeQuestId: 65_538u,
            lookup,
            store,
            translateTitles: true,
            translateDetails: true,
            showEnglish: false,
            playerName: null));
        Assert.Equal("初出茅廬（沙都）", ReadNodeText(acceptTitle));
        Assert.Equal("與流沙屋的莫莫蒂對話。", ReadNodeText(acceptCanvas));
        Assert.Equal("Accept this quest now.", ReadNodeText(acceptBtnText));

        // 2. JournalResult with authoritative activeQuestId = 65_538 keeps Ul'dah quest and excludes CompleteButton + rewards.
        var result = Alloc<AddonJournalResult>();
        var resultRoot = Alloc<AtkResNode>();
        var resultTitle = AllocTextNode("Close to Home", width: 220, height: 22);
        var resultSummary = AllocTextNode("Speak with Momodi at the Quicksand.", width: 260, height: 48, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var rewardNode = AllocTextNode("Allagan Bronze Piece", width: 180, height: 20);
        var completeBtnText = AllocTextNode("Complete", width: 100, height: 20);
        var completeBtn = Alloc<AtkComponentButton>();
        completeBtn->ButtonTextNode = completeBtnText;
        result->AtkUnitBase.RootNode = resultRoot;
        resultRoot->ChildNode = (AtkResNode*)resultTitle;
        resultTitle->AtkResNode.NextSiblingNode = (AtkResNode*)resultSummary;
        resultSummary->AtkResNode.NextSiblingNode = (AtkResNode*)rewardNode;
        rewardNode->AtkResNode.NextSiblingNode = (AtkResNode*)completeBtnText;
        result->AtkTextNode250 = resultTitle;
        result->AtkTextNode258 = resultSummary;
        result->CompleteButton = completeBtn;

        Assert.True(QuestHandler.TranslateJournalResultCore(
            swapper,
            result,
            activeQuestId: 65_538u,
            lookup,
            store,
            translateTitles: true,
            translateDetails: true,
            showEnglish: false,
            playerName: null));
        Assert.Equal("初出茅廬（沙都）", ReadNodeText(resultTitle));
        Assert.Equal("與流沙屋的莫莫蒂對話。", ReadNodeText(resultSummary));
        Assert.Equal("Allagan Bronze Piece", ReadNodeText(rewardNode));
        Assert.Equal("Complete", ReadNodeText(completeBtnText));
    }

    [Fact]
    public void JournalDetail_DecodesSeStringNewLinesAndPrefersDisplayedTitleOverStaleSelection()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 3000)], 1);
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);

        var questPage = NativeTestData.BuildExd(
        [
            (65_537u, NativeTestData.BuildPayload(8, [0, 4], "初出茅廬", "ManFst001_00001"), 0),
            (67_784u, NativeTestData.BuildPayload(8, [0, 4], "驚濤駭浪破艦島", "HeaVny102_02248"), 0),
        ]);

        byte[] newLineSe = [0x02, 0x10, 0x01, 0x03];
        static byte[] JoinWithTwoNewLines(string part1, byte[] nl, string part2)
        {
            var b1 = Encoding.UTF8.GetBytes(part1);
            var b2 = Encoding.UTF8.GetBytes(part2);
            var buf = new byte[b1.Length + nl.Length * 2 + b2.Length];
            Buffer.BlockCopy(b1, 0, buf, 0, b1.Length);
            Buffer.BlockCopy(nl, 0, buf, b1.Length, nl.Length);
            Buffer.BlockCopy(nl, 0, buf, b1.Length + nl.Length, nl.Length);
            Buffer.BlockCopy(b2, 0, buf, b1.Length + nl.Length * 2, b2.Length);
            return buf;
        }

        static byte[] BuildRawScriptRow(string key, byte[] textBytes)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            var payload = new byte[8 + keyBytes.Length + 1 + textBytes.Length + 1];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), 0u);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4, 4), (uint)(keyBytes.Length + 1));
            Buffer.BlockCopy(keyBytes, 0, payload, 8, keyBytes.Length);
            Buffer.BlockCopy(textBytes, 0, payload, 8 + keyBytes.Length + 1, textBytes.Length);
            return payload;
        }

        var enDescBody = JoinWithTwoNewLines(
            "With the mists around the Cieldalaes having obligingly parted, Denston deems it safe to set sail for Hullbreaker Isle.",
            newLineSe,
            "※Hullbreaker Isle (Hard) can be accessed via the Duty Finder.");
        var tcDescBody = JoinWithTwoNewLines(
            "船隻已經準備好了。突破謝爾達萊群島的黑渦傳說破艦島。",
            newLineSe,
            "※可以透過任務搜尋器參加。");

        var clientScript = NativeTestData.BuildExd(
        [
            (2u, BuildRawScriptRow("TEXT_HEAVNY102_02248_SEQ_02", enDescBody), 0),
        ]);
        var tcScript = NativeTestData.BuildExd(
        [
            (2u, BuildRawScriptRow("TEXT_HEAVNY102_02248_SEQ_02", tcDescBody), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/022/HeaVny102_02248.exh"] = scriptExh,
            ["exd/quest/022/HeaVny102_02248_0_en.exd"] = clientScript,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = questPage,
            ["exd/quest/022/HeaVny102_02248.exh"] = scriptExh,
            ["exd/quest/022/HeaVny102_02248_0_tc.exd"] = tcScript,
        };

        var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            primaryVariant: ChineseVariant.Traditional,
            conversion: ChineseConversion.None,
            englishQuests:
            [
                (65_537u, "Close to Home", "ManFst001_00001"),
                (67_784u, "Storming the Hull", "HeaVny102_02248"),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            readPrimarySheet: primarySource.ReadSheetStrings,
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");
        lookup.LoadScriptsSynchronously = true;

        var swapper = CreateSwapper();
        var addon = Alloc<AddonJournalDetail>();
        var root = Alloc<AtkResNode>();
        var titleNode = AllocTextNode("Storming the Hull", width: 220, height: 22);
        var descNode = AllocTextNode(string.Empty, width: 376, height: 120, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var enNullTerminated = new byte[enDescBody.Length + 1];
        Buffer.BlockCopy(enDescBody, 0, enNullTerminated, 0, enDescBody.Length);
        WriteRawNodeText(descNode, enNullTerminated);

        addon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)titleNode;
        titleNode->AtkResNode.NextSiblingNode = (AtkResNode*)descNode;
        addon->DutyNameTextNode = titleNode;

        // Pass stale selectedQuestId (65537 "Close to Home") while DutyNameTextNode shows "Storming the Hull".
        var swapped = QuestHandler.TranslateJournalDetailCore(
            swapper,
            addon,
            selectedQuestId: 65_537u,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: false,
            playerName: null);

        Assert.True(swapped);
        Assert.Equal("驚濤駭浪破艦島", ReadNodeText(titleNode));
        Assert.True(descNode->NodeText.AsSpan().SequenceEqual(tcDescBody));
    }

    [Fact]
    public void JournalDetail_MatchesWrappedTwoLineTitleAndMultiParagraphWrappedDescription()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 3000)], 1);
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var questPage = NativeTestData.BuildExd(
        [
            (65_537u, NativeTestData.BuildPayload(8, [0, 4], "初出茅廬", "ManFst001_00001"), 0),
            (67_784u, NativeTestData.BuildPayload(8, [0, 4], "驚濤駭浪破艦島", "HeaVny102_02248"), 0),
        ]);

        byte[] newLineSe = [0x02, 0x10, 0x01, 0x03];
        static byte[] JoinWithTwoNewLines(string part1, byte[] nl, string part2)
        {
            var b1 = Encoding.UTF8.GetBytes(part1);
            var b2 = Encoding.UTF8.GetBytes(part2);
            var buf = new byte[b1.Length + nl.Length * 2 + b2.Length];
            Buffer.BlockCopy(b1, 0, buf, 0, b1.Length);
            Buffer.BlockCopy(nl, 0, buf, b1.Length, nl.Length);
            Buffer.BlockCopy(nl, 0, buf, b1.Length + nl.Length, nl.Length);
            Buffer.BlockCopy(b2, 0, buf, b1.Length + nl.Length * 2, b2.Length);
            return buf;
        }

        static byte[] BuildRawScriptRow(string key, byte[] textBytes)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            var payload = new byte[8 + keyBytes.Length + 1 + textBytes.Length + 1];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), 0u);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4, 4), (uint)(keyBytes.Length + 1));
            Buffer.BlockCopy(keyBytes, 0, payload, 8, keyBytes.Length);
            Buffer.BlockCopy(textBytes, 0, payload, 8 + keyBytes.Length + 1, textBytes.Length);
            return payload;
        }

        var enDescBody = JoinWithTwoNewLines(
            "Denston deems it safe to re-enter Hullbreaker Isle.",
            newLineSe,
            "※Hullbreaker Isle (Hard) can be accessed via the Duty Finder.");
        var tcDescBody = JoinWithTwoNewLines(
            "船隻已經準備好了。突破謝爾達萊群島的黑渦傳說破艦島。",
            newLineSe,
            "※可以透過任務搜尋器參加。");

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/022/HeaVny102_02248.exh"] = scriptExh,
            ["exd/quest/022/HeaVny102_02248_0_en.exd"] = NativeTestData.BuildExd(
            [
                (2u, BuildRawScriptRow("TEXT_HEAVNY102_02248_SEQ_02", enDescBody), 0),
            ]),
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = questPage,
            ["exd/quest/022/HeaVny102_02248.exh"] = scriptExh,
            ["exd/quest/022/HeaVny102_02248_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (2u, BuildRawScriptRow("TEXT_HEAVNY102_02248_SEQ_02", tcDescBody), 0),
            ]),
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_537u, "Close to Home", "ManFst001_00001"),
                (67_784u, "Storming the Hull", "HeaVny102_02248"),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            readPrimarySheet: primarySource.ReadSheetStrings,
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");
        lookup.LoadScriptsSynchronously = true;

        var swapper = CreateSwapper();
        var addon = Alloc<AddonJournalDetail>();
        var root = Alloc<AtkResNode>();
        // Wrapped 2-line title in DutyNameTextNode + WordWrap-mutated description with \r and re-\renter.
        var titleNode = AllocTextNode("Storming the\rHull", width: 220, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var wrappedDesc = "Denston deems it safe to re-\renter\rHullbreaker Isle.\r\r※Hullbreaker Isle (Hard) can be accessed\rvia the Duty Finder.";
        var descNode = AllocTextNode(wrappedDesc, width: 376, height: 120, flags: TextFlags.MultiLine | TextFlags.WordWrap);

        addon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)titleNode;
        titleNode->AtkResNode.NextSiblingNode = (AtkResNode*)descNode;
        addon->DutyNameTextNode = titleNode;

        var swapped = QuestHandler.TranslateJournalDetailCore(
            swapper,
            addon,
            selectedQuestId: 65_537u,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: true,
            playerName: null);

        Assert.True(swapped);
        Assert.Equal("驚濤駭浪破艦島 (Storming the Hull)", ReadNodeText(titleNode));
        Assert.True(SeStringNodeText.HasSeStringMacros(descNode->NodeText.AsSpan()));
        Assert.Equal("船隻已經準備好了。突破謝爾達萊群島的黑渦傳說破艦島。\n\n※可以透過任務搜尋器參加。", SeStringNodeText.ReadNodePlainText(descNode));
    }

    [Fact]
    public void JournalDetail_WhenDetailSwapDoesNotFit_ReturnsFalseAndLogsSingleDebugMessage()
    {
        var lookup = CreateSampleQuestLookup();
        // Force ResizeNode to report height 96 > node height 22 so WrapMultiLine fails to fit.
        var failingSwapper = new DrawNodeSwapper(new DrawNodeOperations(
            SetNodeText,
            static node => { node->Height = 96; },
            MeasureNode,
            static (_, text) => ((ushort)Math.Min(220, Math.Max(16, text.Length * 8)), 20)));

        var addon = Alloc<AddonJournalDetail>();
        var root = Alloc<AtkResNode>();
        var body1 = AllocTextNode("Baderon wishes to introduce you to Limsa Lominsa.", width: 280, height: 22,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var body2 = AllocTextNode("Speak with Baderon at the Drowning Wench.", width: 280, height: 22,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        addon->AtkUnitBase.RootNode = root;
        root->ChildNode = (AtkResNode*)body1;
        body1->AtkResNode.NextSiblingNode = (AtkResNode*)body2;

        var fakeLog = new FakePluginLog();
        var pluginLog = new PluginLog(fakeLog);

        var swapped = QuestHandler.TranslateJournalDetailCore(
            failingSwapper,
            addon,
            selectedQuestId: 65_537u,
            lookup,
            store: null,
            translateTitles: false,
            translateDetails: true,
            showEnglish: false,
            playerName: null,
            pluginLog);

        Assert.False(swapped);
        Assert.Equal("Baderon wishes to introduce you to Limsa Lominsa.", ReadNodeText(body1));
        Assert.Equal("Speak with Baderon at the Drowning Wench.", ReadNodeText(body2));
        Assert.Single(fakeLog.Entries, e => e.Level == LogEventLevel.Debug);
    }

    [Fact]
    public void JournalDetail_CompletedQuest_TranslatesMultiParagraphBodyAndDuplicateTitlesWithOrWithoutSelectedId()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 3_000)], 1);
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var questPage = NativeTestData.BuildExd(
        [
            (65_621u, NativeTestData.BuildPayload(8, [0, 4], "冒險者入門", "ManFst002_00085"), 0),
            (65_644u, NativeTestData.BuildPayload(8, [0, 4], "冒險者入門", "ManSea002_00108"), 0),
            (67_784u, NativeTestData.BuildPayload(8, [0, 4], "驚濤駭浪破艦島", "HeaVny102_02248"), 0),
        ]);

        byte[] newLineSe = [0x02, 0x10, 0x01, 0x03];
        static byte[] JoinWithTwoNewLines(string part1, byte[] nl, string part2)
        {
            var b1 = Encoding.UTF8.GetBytes(part1);
            var b2 = Encoding.UTF8.GetBytes(part2);
            var buf = new byte[b1.Length + nl.Length * 2 + b2.Length];
            Buffer.BlockCopy(b1, 0, buf, 0, b1.Length);
            Buffer.BlockCopy(nl, 0, buf, b1.Length, nl.Length);
            Buffer.BlockCopy(nl, 0, buf, b1.Length + nl.Length, nl.Length);
            Buffer.BlockCopy(b2, 0, buf, b1.Length + nl.Length * 2, b2.Length);
            return buf;
        }

        static byte[] BuildRawScriptRow(string key, byte[] textBytes)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            var payload = new byte[8 + keyBytes.Length + 1 + textBytes.Length + 1];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), 0u);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4, 4), (uint)(keyBytes.Length + 1));
            Buffer.BlockCopy(keyBytes, 0, payload, 8, keyBytes.Length);
            Buffer.BlockCopy(textBytes, 0, payload, 8 + keyBytes.Length + 1, textBytes.Length);
            return payload;
        }

        // Gridania "Close to Home" (65621) — 3 _SEQ_ paragraphs.
        var gridaniaEn = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST002_00085_SEQ_01", "Miounne has given you three tasks to perform. As you make your way around Gridania, try approaching citizens who appear to be in need of help."), 0),
            (2u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST002_00085_SEQ_02", "You have completed all three tasks. Report back to Miounne at the Carline Canopy."), 0),
            (3u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST002_00085_SEQ_03", "Miounne explains that the three locations you visited will prove indispensable in your adventuring life. Heed well her advice, and travel further afield as your experience grows."), 0),
        ]);
        var gridaniaTc = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST002_00085_SEQ_01", "繆恩介紹了3處設施。在巡遊格里達尼亞的同時，試著積極地與有困難的市民進行對話。"), 0),
            (2u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST002_00085_SEQ_02", "拜訪完了3處設施。回到魔女咖啡館，向繆恩報告。"), 0),
            (3u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST002_00085_SEQ_03", "繆恩說，對於以格里達尼亞為據點的冒險者來說，這3處設施是不可或缺的。以這些設施為立足點，在認清自身能力的同時，適當拓寬行動範圍。"), 0),
        ]);

        // Limsa "Close to Home" (65644) — 3 _SEQ_ rows where SEQ_02 itself contains \n\n※...
        var limsaSeq2En = JoinWithTwoNewLines(
            "You have completed all three tasks. Report back to Baderon at the Drowning Wench.",
            newLineSe,
            "※The Drowning Wench is located on the upper decks.");
        var limsaSeq2Tc = JoinWithTwoNewLines(
            "拜訪完了3處設施。回到沉溺海豚亭，向巴德龍報告。",
            newLineSe,
            "※沉溺海豚亭位於上層甲板。");

        var limsaEn = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANSEA002_00108_SEQ_01", "Baderon has given you three tasks to perform. As you make your way around Limsa Lominsa, try approaching citizens who appear to be in need of help."), 0),
            (2u, BuildRawScriptRow("TEXT_MANSEA002_00108_SEQ_02", limsaSeq2En), 0),
            (3u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANSEA002_00108_SEQ_03", "Baderon explains that the three locations you visited will feature prominently in your adventuring life."), 0),
        ]);
        var limsaTc = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANSEA002_00108_SEQ_01", "巴德龍介紹了3處設施。在巡遊利姆薩·羅敏薩的同時，試著積極地與有困難的市民進行對話。"), 0),
            (2u, BuildRawScriptRow("TEXT_MANSEA002_00108_SEQ_02", limsaSeq2Tc), 0),
            (3u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANSEA002_00108_SEQ_03", "巴德龍說，這3處設施對你的冒險生涯至關重要。"), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/ManFst002_00085.exh"] = scriptExh,
            ["exd/quest/000/ManFst002_00085_0_en.exd"] = gridaniaEn,
            ["exd/quest/001/ManSea002_00108.exh"] = scriptExh,
            ["exd/quest/001/ManSea002_00108_0_en.exd"] = limsaEn,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = questPage,
            ["exd/quest/000/ManFst002_00085.exh"] = scriptExh,
            ["exd/quest/000/ManFst002_00085_0_tc.exd"] = gridaniaTc,
            ["exd/quest/001/ManSea002_00108.exh"] = scriptExh,
            ["exd/quest/001/ManSea002_00108_0_tc.exd"] = limsaTc,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var readSheets = new List<string>();
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_621u, "Close to Home", "ManFst002_00085"),
                (65_644u, "Close to Home", "ManSea002_00108"),
                (67_784u, "Storming the Hull", "HeaVny102_02248"),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            readPrimarySheet: sheet =>
            {
                readSheets.Add(sheet);
                return primarySource.ReadSheetStrings(sheet);
            },
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");
        lookup.LoadScriptsSynchronously = true;

        var gridaniaWrappedBody =
            "Miounne has given you three tasks to perform. As you make your\rway around Gridania, try approaching citizens who appear to be in\rneed of help.\r\r"
            + "You have completed all three tasks. Report back to Miounne at the\rCarline Canopy.\r\r"
            + "Miounne explains that the three locations you visited will prove\rindispensable in your adventuring life. Heed well her advice, and\rtravel further afield as your experience grows.";
        var expectedGridaniaTc =
            "繆恩介紹了3處設施。在巡遊格里達尼亞的同時，試著積極地與有困難的市民進行對話。\n\n"
            + "拜訪完了3處設施。回到魔女咖啡館，向繆恩報告。\n\n"
            + "繆恩說，對於以格里達尼亞為據點的冒險者來說，這3處設施是不可或缺的。以這些設施為立足點，在認清自身能力的同時，適當拓寬行動範圍。";

        var limsaWrappedBody =
            "Baderon has given you three tasks to perform. As you make your\rway around Limsa Lominsa, try approaching citizens who appear to be\rin need of help.\r\r"
            + "You have completed all three tasks. Report back to Baderon at the\rDrowning Wench.\r\r"
            + "※The Drowning Wench is located on\rthe upper decks.\r\r"
            + "Baderon explains that the three locations you visited will feature\rprominently in your adventuring life.";
        var expectedLimsaTc =
            "巴德龍介紹了3處設施。在巡遊利姆薩·羅敏薩的同時，試著積極地與有困難的市民進行對話。\n\n"
            + "拜訪完了3處設施。回到沉溺海豚亭，向巴德龍報告。\n\n※沉溺海豚亭位於上層甲板。\n\n"
            + "巴德龍說，這3處設施對你的冒險生涯至關重要。";

        // 1. Authoritative SelectedCompletedQuestId = 65621 (Gridania) translates all 3 paragraphs and loads ONLY Gridania's script.
        var swapper1 = CreateSwapper();
        var addon1 = Alloc<AddonJournalDetail>();
        var root1 = Alloc<AtkResNode>();
        var title1 = AllocTextNode("Close to Home", width: 340, height: 50, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var body1 = AllocTextNode(gridaniaWrappedBody, width: 376, height: 300, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        addon1->AtkUnitBase.RootNode = root1;
        root1->ChildNode = (AtkResNode*)title1;
        title1->AtkResNode.NextSiblingNode = (AtkResNode*)body1;
        addon1->DutyNameTextNode = title1;
        addon1->AtkTextNode2A8 = body1;

        Assert.True(QuestHandler.TranslateJournalDetailCore(
            swapper1,
            addon1,
            selectedQuestId: 65_621u,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: false,
            playerName: null));
        Assert.Equal("冒險者入門", ReadNodeText(title1));
        Assert.True(SeStringNodeText.HasSeStringMacros(body1->NodeText.AsSpan()));
        Assert.Equal(expectedGridaniaTc, SeStringNodeText.ReadNodePlainText(body1));
        Assert.Single(readSheets);
        Assert.Equal("quest/000/ManFst002_00085", readSheets[0]);

        // 2. Authoritative SelectedCompletedQuestId = 65644 (Limsa) translates Limsa's 3 _SEQ_ rows including internal \n\n※...
        var swapper2 = CreateSwapper();
        var addon2 = Alloc<AddonJournalDetail>();
        var root2 = Alloc<AtkResNode>();
        var title2 = AllocTextNode("Close to Home", width: 340, height: 50, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var body2 = AllocTextNode(limsaWrappedBody, width: 376, height: 300, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        addon2->AtkUnitBase.RootNode = root2;
        root2->ChildNode = (AtkResNode*)title2;
        title2->AtkResNode.NextSiblingNode = (AtkResNode*)body2;
        addon2->DutyNameTextNode = title2;
        addon2->AtkTextNode2A8 = body2;

        Assert.True(QuestHandler.TranslateJournalDetailCore(
            swapper2,
            addon2,
            selectedQuestId: 65_644u,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: false,
            playerName: null));
        Assert.Equal("冒險者入門", ReadNodeText(title2));
        Assert.True(SeStringNodeText.HasSeStringMacros(body2->NodeText.AsSpan()));
        Assert.Equal(expectedLimsaTc, SeStringNodeText.ReadNodePlainText(body2));

        // 3. SelectedCompletedQuestId == 0 (e.g. opened from link / lagging agent) displaying Limsa "Close to Home"
        // falls back across ALL duplicate-title quest IDs and still translates Limsa's body!
        var swapper3 = CreateSwapper();
        var addon3 = Alloc<AddonJournalDetail>();
        var root3 = Alloc<AtkResNode>();
        var title3 = AllocTextNode("Close to Home", width: 340, height: 50, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var body3 = AllocTextNode(limsaWrappedBody, width: 376, height: 300, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        addon3->AtkUnitBase.RootNode = root3;
        root3->ChildNode = (AtkResNode*)title3;
        title3->AtkResNode.NextSiblingNode = (AtkResNode*)body3;
        addon3->DutyNameTextNode = title3;
        addon3->AtkTextNode2A8 = body3;

        Assert.True(QuestHandler.TranslateJournalDetailCore(
            swapper3,
            addon3,
            selectedQuestId: 0u,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: false,
            playerName: null));
        Assert.Equal("冒險者入門", ReadNodeText(title3));
        Assert.True(SeStringNodeText.HasSeStringMacros(body3->NodeText.AsSpan()));
        Assert.Equal(expectedLimsaTc, SeStringNodeText.ReadNodePlainText(body3));

        // 4. Stale primary selectedQuestId (67784) + matching secondarySelectedQuestId (65644) resolves Limsa cleanly.
        var swapper4 = CreateSwapper();
        var addon4 = Alloc<AddonJournalDetail>();
        var root4 = Alloc<AtkResNode>();
        var title4 = AllocTextNode("Close to Home", width: 340, height: 50, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var body4 = AllocTextNode(limsaWrappedBody, width: 376, height: 300, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        addon4->AtkUnitBase.RootNode = root4;
        root4->ChildNode = (AtkResNode*)title4;
        title4->AtkResNode.NextSiblingNode = (AtkResNode*)body4;
        addon4->DutyNameTextNode = title4;
        addon4->AtkTextNode2A8 = body4;

        Assert.True(QuestHandler.TranslateJournalDetailCore(
            swapper4,
            addon4,
            selectedQuestId: 67_784u,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: false,
            playerName: null,
            log: null,
            secondarySelectedQuestId: 65_644u));
        Assert.Equal("冒險者入門", ReadNodeText(title4));
        Assert.True(SeStringNodeText.HasSeStringMacros(body4->NodeText.AsSpan()));
        Assert.Equal(expectedLimsaTc, SeStringNodeText.ReadNodePlainText(body4));

        // 5. SeString-bearing completed quest node re-encodes \n\n back to binary SeString NewLine (02 10 01 03).
        var swapper5 = CreateSwapper();
        var addon5 = Alloc<AddonJournalDetail>();
        var root5 = Alloc<AtkResNode>();
        var title5 = AllocTextNode("Close to Home", width: 340, height: 50, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var seBodyEn = SeStringNodeText.EncodeSeStringWithNewLines(gridaniaWrappedBody);
        var body5 = AllocTextNode(string.Empty, width: 376, height: 300, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        WriteRawNodeText(body5, seBodyEn);
        addon5->AtkUnitBase.RootNode = root5;
        root5->ChildNode = (AtkResNode*)title5;
        title5->AtkResNode.NextSiblingNode = (AtkResNode*)body5;
        addon5->DutyNameTextNode = title5;
        addon5->AtkTextNode2A8 = body5;

        Assert.True(QuestHandler.TranslateJournalDetailCore(
            swapper5,
            addon5,
            selectedQuestId: 65_621u,
            lookup,
            store: null,
            translateTitles: true,
            translateDetails: true,
            showEnglish: false,
            playerName: null));
        var expectedSeBytes = SeStringNodeText.EncodeSeStringWithNewLines(expectedGridaniaTc);
        Assert.True(body5->NodeText.AsSpan().SequenceEqual(expectedSeBytes.AsSpan(0, expectedSeBytes.Length - 1)));
    }

    private static QuestLookup CreateSampleQuestLookup(bool loadSynchronously = true)
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 100)], 1);
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100)], 1);
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);

        var questPage = NativeTestData.BuildExd(
        [
            (65_537u, NativeTestData.BuildPayload(8, [0, 4], "初出茅廬", "ManFst001_00001"), 0),
        ]);
        var genrePage = NativeTestData.BuildExd(
        [
            (2u, NativeTestData.BuildPayload(4, [0], "第七靈災篇"), 0),
        ]);
        var clientScript = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_TODO_00", "Speak with Baderon at the Drowning Wench."), 0),
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", "Baderon wishes to introduce you to Limsa Lominsa."), 0),
        ]);
        var tcScript = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_TODO_00", "與沉溺海豚亭的巴德龍對話。"), 0),
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", "巴德龍想為你介紹利姆薩·羅敏薩。"), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_en.exd"] = clientScript,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = questPage,
            ["exd/JournalGenre.exh"] = singleColExh,
            ["exd/JournalGenre_0_tc.exd"] = genrePage,
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_tc.exd"] = tcScript,
        };

        var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            primaryVariant: ChineseVariant.Traditional,
            conversion: ChineseConversion.None,
            englishQuests: [(65_537u, "Close to Home", "ManFst001_00001")],
            englishJournalGenres: [(2u, "Seventh Umbral Era")],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            readPrimarySheet: primarySource.ReadSheetStrings,
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");
        lookup.LoadScriptsSynchronously = loadSynchronously;
        return lookup;
    }

    internal DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            SetNodeText,
            ResizeNode,
            MeasureNode,
            static (_, text) => ((ushort)Math.Min(220, Math.Max(16, text.Length * 8)), 20)));

    private void SetNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
    {
        _setTextCalls++;
        WriteRawNodeText(node, utf8NullTerminated);
    }

    private void ResizeNode(AtkTextNode* node)
    {
        _resizeCalls++;
        var buf = _atk.NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        var len = Math.Max(1, buf.Length - 1);
        var width = node->Width > 0 ? node->Width : (ushort)200;
        node->Height = (node->TextFlags & TextFlags.MultiLine) != 0
            ? (ushort)Math.Min(44, Math.Max(20, (len / 24 + 1) * 16))
            : (ushort)20;
        node->Width = width;
    }

    private void MeasureNode(AtkTextNode* node, out ushort width, out ushort height)
    {
        var buf = _atk.NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        width = (ushort)Math.Min(220, Math.Max(16, (buf.Length - 1) * 6));
        height = 20;
    }

    internal AtkTextNode* AllocTextNode(
        string initialText,
        ushort width,
        ushort height,
        byte fontSize = 12,
        byte lineSpacing = 14,
        TextFlags flags = TextFlags.None)
    {
        var node = Alloc<AtkTextNode>();
        node->AtkResNode.Type = NodeType.Text;
        node->AtkResNode.NodeFlags = NodeFlags.Visible;
        node->Width = width;
        node->Height = height;
        node->FontSize = fontSize;
        node->LineSpacing = lineSpacing;
        node->TextFlags = flags;
        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(initialText));
        return node;
    }

    internal void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
        => _atk.WriteRawNodeText(node, utf8NullTerminated);

    internal static string ReadNodeText(AtkTextNode* node)
        => AtkNodeFixture.ReadNodeText(node);

    internal T* Alloc<T>() where T : unmanaged
    {
        var ptr = (T*)NativeMemory.AllocZeroed((nuint)sizeof(T));
        _atk.Track((nint)ptr);
        return ptr;
    }
}

[Collection("NativeUiRuntime")]
public sealed class QuestHandlerGatingTests : IDisposable
{
    private readonly bool _wasServing = NativeUiRuntime.Serving;

    public void Dispose()
    {
        NativeUiRuntime.Serving = _wasServing;
        NativeUiRuntime.SetServed(null);
    }

    [Fact]
    public void SurfaceGating_GatesQuestsAndQuestDetailsIndependently_AndYieldsWhenNativePageClaims()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        config.QuestSettings.Mode = DisplayMode.InGameText;
        config.QuestDetailSettings.Mode = DisplayMode.Off;

        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.True(QuestTextPolicy.IsQuestTitleInGameText(config));
        Assert.False(QuestTextPolicy.IsQuestDetailsInGameText(config));
        Assert.True(QuestTextPolicy.IsAnyQuestInGameText(config));

        // Quests owned by NativePage (claimed), QuestDetails stays InGameText.
        // Journal (titles/headers only) stays idle when Quests is not in InGameText.
        config.QuestSettings.Mode = DisplayMode.NativePage;
        config.QuestDetailSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Quests]);
        Assert.False(QuestTextPolicy.IsQuestTitleInGameText(config));
        Assert.True(QuestTextPolicy.IsQuestDetailsInGameText(config));
        Assert.False(QuestTextPolicy.IsAddonEnabled(config, QuestTextPolicy.JournalAddon));
        Assert.True(QuestTextPolicy.IsAddonEnabled(config, QuestTextPolicy.ToDoListAddon));
        Assert.True(QuestTextPolicy.IsAddonEnabled(config, QuestTextPolicy.JournalDetailAddon));

        // QuestDetails owned by NativePage (claimed), Quests stays InGameText.
        config.QuestSettings.Mode = DisplayMode.InGameText;
        config.QuestDetailSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.SetServed([NativeComponent.QuestDetails]);
        Assert.True(QuestTextPolicy.IsQuestTitleInGameText(config));
        Assert.False(QuestTextPolicy.IsQuestDetailsInGameText(config));
        Assert.True(QuestTextPolicy.IsAddonEnabled(config, QuestTextPolicy.JournalAddon));

        // Global PageAllSheets while serving claims both components -> both yield.
        config.PageAllSheets = true;
        NativeUiRuntime.SetServed([NativeComponent.Quests, NativeComponent.QuestDetails]);
        Assert.False(QuestTextPolicy.IsQuestTitleInGameText(config));
        Assert.False(QuestTextPolicy.IsQuestDetailsInGameText(config));
        Assert.False(QuestTextPolicy.IsAnyQuestInGameText(config));

        // Master switch off disables both.
        config.PageAllSheets = false;
        config.QuestSettings.Mode = DisplayMode.InGameText;
        config.QuestDetailSettings.Mode = DisplayMode.InGameText;
        config.Enabled = false;
        Assert.False(QuestTextPolicy.IsAnyQuestInGameText(config));
    }
}

public sealed class QuestHandlerAsyncTests
{
    [Fact]
    public async Task JournalDetail_AsyncScriptLoad_SwapsTitleImmediatelyThenSwapsDetailsAfterVersionChange()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 100)], 1);
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var questPage = NativeTestData.BuildExd(
        [
            (65_537u, NativeTestData.BuildPayload(8, [0, 4], "初出茅廬", "ManFst001_00001"), 0),
        ]);
        var clientScript = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", "Baderon wishes to introduce you to Limsa Lominsa."), 0),
        ]);
        var tcScript = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", "巴德龍想為你介紹利姆薩·羅敏薩。"), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_en.exd"] = clientScript,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = questPage,
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_tc.exd"] = tcScript,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var readerEntered = new ManualResetEventSlim(false);
        using var releaseReader = new ManualResetEventSlim(false);
        using var harness = new QuestHandlerTests();

        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(65_537u, "Close to Home", "ManFst001_00001")],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            readPrimarySheet: sheet =>
            {
                readerEntered.Set();
                releaseReader.Wait(TimeSpan.FromSeconds(5));
                return primarySource.ReadSheetStrings(sheet);
            },
            readClientFile: p =>
            {
                readerEntered.Set();
                releaseReader.Wait(TimeSpan.FromSeconds(5));
                return clientFiles.GetValueOrDefault(p);
            },
            clientLanguageSuffix: "en");

        var swapper = harness.CreateSwapper();
        nint addonPtr = 0;
        nint titlePtr = 0;
        nint bodyPtr = 0;
        var versionTracker = default(QuestHandler.AddonScriptVersionState);

        try
        {
            unsafe
            {
                var addon = harness.Alloc<AddonJournalDetail>();
                var root = harness.Alloc<AtkResNode>();
                var titleNode = harness.AllocTextNode("Close to Home", width: 220, height: 22);
                var bodyNode = harness.AllocTextNode("Baderon wishes to introduce you to Limsa Lominsa.", width: 280, height: 48,
                    flags: TextFlags.MultiLine | TextFlags.WordWrap);
                addon->AtkUnitBase.RootNode = root;
                root->ChildNode = (AtkResNode*)titleNode;
                titleNode->AtkResNode.NextSiblingNode = (AtkResNode*)bodyNode;
                addon->DutyNameTextNode = titleNode;

                addonPtr = (nint)addon;
                titlePtr = (nint)titleNode;
                bodyPtr = (nint)bodyNode;

                // Frame 0: initial lookup seen -> dirty -> title swaps immediately while script loads off-thread.
                Assert.True(versionTracker.SyncAndDetectChange(lookup));
                Assert.True(QuestHandler.TranslateJournalDetailCore(
                    swapper,
                    addon,
                    selectedQuestId: 65_537u,
                    lookup,
                    store: null,
                    translateTitles: true,
                    translateDetails: true,
                    showEnglish: false,
                    playerName: null));
                swapper.MarkScanned(QuestTextPolicy.JournalDetailAddon, clearDirty: true);

                Assert.True(readerEntered.Wait(TimeSpan.FromSeconds(5)));
                Assert.Equal("初出茅廬", QuestHandlerTests.ReadNodeText(titleNode));
                Assert.Equal("Baderon wishes to introduce you to Limsa Lominsa.", QuestHandlerTests.ReadNodeText(bodyNode));
                Assert.False(versionTracker.SyncAndDetectChange(lookup));
            }
        }
        finally
        {
            releaseReader.Set();
        }

        await lookup.WaitForPendingScriptsAsync();

        unsafe
        {
            var addon = (AddonJournalDetail*)addonPtr;
            var titleNode = (AtkTextNode*)titlePtr;
            var bodyNode = (AtkTextNode*)bodyPtr;

            // Next PreDraw detects ScriptLoadVersion increment -> marks dirty -> re-scans and swaps body!
            Assert.True(versionTracker.SyncAndDetectChange(lookup));
            swapper.MarkDirty(QuestTextPolicy.JournalDetailAddon);
            swapper.ClearAddon(QuestTextPolicy.JournalDetailAddon, &addon->AtkUnitBase);

            Assert.True(QuestHandler.TranslateJournalDetailCore(
                swapper,
                addon,
                selectedQuestId: 65_537u,
                lookup,
                store: null,
                translateTitles: true,
                translateDetails: true,
                showEnglish: false,
                playerName: null));
            swapper.MarkScanned(QuestTextPolicy.JournalDetailAddon, clearDirty: true);

            Assert.Equal("初出茅廬", QuestHandlerTests.ReadNodeText(titleNode));
            Assert.Equal("巴德龍想為你介紹利姆薩·羅敏薩。", QuestHandlerTests.ReadNodeText(bodyNode));
            Assert.False(versionTracker.SyncAndDetectChange(lookup));
        }
    }

    [Fact]
    public async Task JournalDetail_EndToEnd_AsyncScriptLoad_StubHeight_AndWordWrapMutatingSetText()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 3000)], 1);
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var questPage = NativeTestData.BuildExd(
        [
            (65_537u, NativeTestData.BuildPayload(8, [0, 4], "初出茅廬", "ManFst001_00001"), 0),
            (67_784u, NativeTestData.BuildPayload(8, [0, 4], "驚濤駭浪破艦島", "HeaVny102_02248"), 0),
        ]);

        byte[] newLineSe = [0x02, 0x10, 0x01, 0x03];
        static byte[] JoinWithTwoNewLines(string part1, byte[] nl, string part2)
        {
            var b1 = Encoding.UTF8.GetBytes(part1);
            var b2 = Encoding.UTF8.GetBytes(part2);
            var buf = new byte[b1.Length + nl.Length * 2 + b2.Length];
            Buffer.BlockCopy(b1, 0, buf, 0, b1.Length);
            Buffer.BlockCopy(nl, 0, buf, b1.Length, nl.Length);
            Buffer.BlockCopy(nl, 0, buf, b1.Length + nl.Length, nl.Length);
            Buffer.BlockCopy(b2, 0, buf, b1.Length + nl.Length * 2, b2.Length);
            return buf;
        }

        static byte[] BuildRawScriptRow(string key, byte[] textBytes)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            var payload = new byte[8 + keyBytes.Length + 1 + textBytes.Length + 1];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), 0u);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4, 4), (uint)(keyBytes.Length + 1));
            Buffer.BlockCopy(keyBytes, 0, payload, 8, keyBytes.Length);
            Buffer.BlockCopy(textBytes, 0, payload, 8 + keyBytes.Length + 1, textBytes.Length);
            return payload;
        }

        static byte[] SimulateWordWrapMutation(byte[] utf8NullTerminated)
        {
            // Simulate FFXIV AtkTextNode.SetText with TextFlags.WordWrap:
            // 1) Convert SeString NewLine (02 10 01 03) and \n (0x0A) into \r (0x0D).
            // 2) Insert a wrap \r after the first Chinese full stop ("。") in multi-paragraph text.
            var len = utf8NullTerminated.Length > 0 && utf8NullTerminated[^1] == 0
                ? utf8NullTerminated.Length - 1
                : utf8NullTerminated.Length;
            var output = new List<byte>(len + 4);
            var insertedWrap = false;
            for (var i = 0; i < len; i++)
            {
                if (i + 3 < len
                    && utf8NullTerminated[i] == 0x02
                    && utf8NullTerminated[i + 1] == 0x10
                    && utf8NullTerminated[i + 2] == 0x01
                    && utf8NullTerminated[i + 3] == 0x03)
                {
                    output.Add((byte)'\r');
                    i += 3;
                    continue;
                }

                if (utf8NullTerminated[i] == (byte)'\n')
                {
                    output.Add((byte)'\r');
                    continue;
                }

                output.Add(utf8NullTerminated[i]);

                // UTF-8 bytes for "。" are E3 80 82.
                if (!insertedWrap
                    && i >= 2
                    && utf8NullTerminated[i - 2] == 0xE3
                    && utf8NullTerminated[i - 1] == 0x80
                    && utf8NullTerminated[i] == 0x82)
                {
                    output.Add((byte)'\r');
                    insertedWrap = true;
                }
            }

            output.Add(0);
            return [.. output];
        }

        var enDescBody = JoinWithTwoNewLines(
            "With the mists around the Cieldalaes having obligingly parted, Denston deems it safe to re-enter Hullbreaker Isle.",
            newLineSe,
            "※Hullbreaker Isle (Hard) can be accessed via the Duty Finder.");
        var tcDescBody = JoinWithTwoNewLines(
            "船隻已經準備好了。突破謝爾達萊群島的黑渦傳說破艦島。",
            newLineSe,
            "※可以透過任務搜尋器參加。");

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/022/HeaVny102_02248.exh"] = scriptExh,
            ["exd/quest/022/HeaVny102_02248_0_en.exd"] = NativeTestData.BuildExd(
            [
                (2u, BuildRawScriptRow("TEXT_HEAVNY102_02248_SEQ_02", enDescBody), 0),
            ]),
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = questPage,
            ["exd/quest/022/HeaVny102_02248.exh"] = scriptExh,
            ["exd/quest/022/HeaVny102_02248_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (2u, BuildRawScriptRow("TEXT_HEAVNY102_02248_SEQ_02", tcDescBody), 0),
            ]),
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var readerEntered = new ManualResetEventSlim(false);
        using var releaseReader = new ManualResetEventSlim(false);
        using var harness = new QuestHandlerTests();

        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_537u, "Close to Home", "ManFst001_00001"),
                (67_784u, "Storming the Hull", "HeaVny102_02248"),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            readPrimarySheet: sheet =>
            {
                readerEntered.Set();
                releaseReader.Wait(TimeSpan.FromSeconds(5));
                return primarySource.ReadSheetStrings(sheet);
            },
            readClientFile: p =>
            {
                readerEntered.Set();
                releaseReader.Wait(TimeSpan.FromSeconds(5));
                return clientFiles.GetValueOrDefault(p);
            },
            clientLanguageSuffix: "en");

        var setTextCalls = 0;
        var resizeCalls = 0;
        nint addonPtr = 0;
        nint titlePtr = 0;
        nint descPtr = 0;

        DrawNodeSwapper swapper;
        unsafe
        {
            swapper = new DrawNodeSwapper(new DrawNodeOperations(
                (node, utf8) =>
                {
                    setTextCalls++;
                    var written = (node->TextFlags & TextFlags.WordWrap) != 0
                        ? SimulateWordWrapMutation(utf8)
                        : utf8;
                    harness.WriteRawNodeText(node, written);
                },
                node =>
                {
                    resizeCalls++;
                    if ((nint)node == descPtr)
                    {
                        var text = QuestHandlerTests.ReadNodeText(node);
                        node->Height = text.Contains('船') ? (ushort)96 : (ushort)140;
                    }
                    else
                    {
                        node->Height = 22;
                    }
                },
                (AtkTextNode* node, out ushort width, out ushort height) =>
                {
                    if ((nint)node == descPtr)
                    {
                        width = 376;
                        var text = QuestHandlerTests.ReadNodeText(node);
                        height = text.Contains('船') ? (ushort)96 : (ushort)140;
                        return;
                    }

                    width = 180;
                    height = 22;
                },
                static (_, text) => ((ushort)Math.Min(220, Math.Max(16, text.Length * 8)), 20)));
        }

        var versionTracker = default(QuestHandler.AddonScriptVersionState);

        try
        {
            unsafe
            {
                var addon = harness.Alloc<AddonJournalDetail>();
                var root = harness.Alloc<AtkResNode>();
                var titleNode = harness.AllocTextNode(
                    "Storming the\rHull",
                    width: 220,
                    height: 40,
                    flags: TextFlags.MultiLine | TextFlags.WordWrap);

                // Stub ULD Height = 22 on AtkComponentJournalCanvas while live English draw height is 140,
                // carrying both SeString NewLine macros (02 10 01 03) and WordWrap-inserted \r + re-\renter.
                var wrappedEnDescBytes = JoinWithTwoNewLines(
                    "With the mists around the Cieldalaes having obligingly parted,\rDenston deems it safe to re-\renter Hullbreaker Isle.",
                    newLineSe,
                    "※Hullbreaker Isle (Hard) can be accessed\rvia the Duty Finder.");
                var wrappedEnNullTerminated = new byte[wrappedEnDescBytes.Length + 1];
                Buffer.BlockCopy(wrappedEnDescBytes, 0, wrappedEnNullTerminated, 0, wrappedEnDescBytes.Length);
                var descNode = harness.AllocTextNode(
                    string.Empty,
                    width: 376,
                    height: 22,
                    flags: TextFlags.MultiLine | TextFlags.WordWrap);
                harness.WriteRawNodeText(descNode, wrappedEnNullTerminated);

                addon->AtkUnitBase.RootNode = root;
                root->ChildNode = (AtkResNode*)titleNode;
                titleNode->AtkResNode.NextSiblingNode = (AtkResNode*)descNode;
                addon->DutyNameTextNode = titleNode;

                addonPtr = (nint)addon;
                titlePtr = (nint)titleNode;
                descPtr = (nint)descNode;

                // Frame 0: title swaps immediately without blocking while script loads asynchronously.
                Assert.True(versionTracker.SyncAndDetectChange(lookup));
                Assert.True(QuestHandler.TranslateJournalDetailCore(
                    swapper,
                    addon,
                    selectedQuestId: 65_537u,
                    lookup,
                    store: null,
                    translateTitles: true,
                    translateDetails: true,
                    showEnglish: false,
                    playerName: null));
                swapper.MarkScanned(QuestTextPolicy.JournalDetailAddon, clearDirty: true);

                Assert.True(readerEntered.Wait(TimeSpan.FromSeconds(5)));
                Assert.Equal("驚濤駭浪破艦島", QuestHandlerTests.ReadNodeText(titleNode));
                Assert.True(descNode->NodeText.AsSpan().SequenceEqual(wrappedEnDescBytes));
                Assert.Equal((ushort)22, descNode->Height);
                Assert.False(versionTracker.SyncAndDetectChange(lookup));
            }
        }
        finally
        {
            releaseReader.Set();
        }

        await lookup.WaitForPendingScriptsAsync();

        unsafe
        {
            var addon = (AddonJournalDetail*)addonPtr;
            var titleNode = (AtkTextNode*)titlePtr;
            var descNode = (AtkTextNode*)descPtr;

            // Frame 1: ScriptLoadVersion bumped -> re-scan swaps multi-paragraph Chinese cleanly,
            // fitting within English draw height 140 while preserving stub Height = 22.
            Assert.True(versionTracker.SyncAndDetectChange(lookup));
            swapper.MarkDirty(QuestTextPolicy.JournalDetailAddon);
            swapper.ClearAddon(QuestTextPolicy.JournalDetailAddon, &addon->AtkUnitBase);

            Assert.True(QuestHandler.TranslateJournalDetailCore(
                swapper,
                addon,
                selectedQuestId: 65_537u,
                lookup,
                store: null,
                translateTitles: true,
                translateDetails: true,
                showEnglish: false,
                playerName: null));
            swapper.MarkScanned(QuestTextPolicy.JournalDetailAddon, clearDirty: true);

            Assert.Equal("驚濤駭浪破艦島", QuestHandlerTests.ReadNodeText(titleNode));
            Assert.Equal(
                "船隻已經準備好了。\r突破謝爾達萊群島的黑渦傳說破艦島。\r\r※可以透過任務搜尋器參加。",
                QuestHandlerTests.ReadNodeText(descNode));
            Assert.Equal((ushort)22, descNode->Height);
            Assert.False(versionTracker.SyncAndDetectChange(lookup));

            // Frame 2: steady SyncForDraw recognizes WordWrap-mutated AppliedUtf8 bytes ->
            // returns false with zero extra SetText or ResizeNode calls.
            var setTextBeforeFrame2 = setTextCalls;
            var resizeBeforeFrame2 = resizeCalls;
            Assert.False(swapper.SyncForDraw(QuestTextPolicy.JournalDetailAddon, &addon->AtkUnitBase));
            Assert.Equal(setTextBeforeFrame2, setTextCalls);
            Assert.Equal(resizeBeforeFrame2, resizeCalls);
            Assert.Equal((ushort)22, descNode->Height);
        }
    }

    [Fact]
    public async Task MixedModeNativePageTitles_ValidateBilingualAuthoritativeIdAndFallbackToChineseAndBilingualLookup()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 3_000)], 1);
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);

        var questPage = NativeTestData.BuildExd(
        [
            (65_621u, NativeTestData.BuildPayload(8, [0, 4], "森之都的冒險者", "ManFst002_00085"), 0),
            (65_644u, NativeTestData.BuildPayload(8, [0, 4], "海之都的冒險者", "ManSea002_00108"), 0),
        ]);
        var gridaniaClient = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_FST_00085_SEQ_00", "Miounne welcomes you to Gridania."), 0),
        ]);
        var gridaniaTc = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_FST_00085_SEQ_00", "繆恩歡迎你來到格里達尼亞。"), 0),
        ]);
        var limsaClient = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_SEA_00108_SEQ_00", "Baderon welcomes you to Limsa Lominsa."), 0),
        ]);
        var limsaTc = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_SEA_00108_SEQ_00", "巴德龍歡迎你來到利姆薩·羅敏薩。"), 0),
        ]);

        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/ManFst002_00085.exh"] = scriptExh,
            ["exd/quest/000/ManFst002_00085_0_en.exd"] = gridaniaClient,
            ["exd/quest/001/ManSea002_00108.exh"] = scriptExh,
            ["exd/quest/001/ManSea002_00108_0_en.exd"] = limsaClient,
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = questPage,
            ["exd/quest/000/ManFst002_00085.exh"] = scriptExh,
            ["exd/quest/000/ManFst002_00085_0_tc.exd"] = gridaniaTc,
            ["exd/quest/001/ManSea002_00108.exh"] = scriptExh,
            ["exd/quest/001/ManSea002_00108_0_tc.exd"] = limsaTc,
        };

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var readSheets = new List<string>();
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_621u, "Close to Home", "ManFst002_00085"),
                (65_644u, "Close to Home", "ManSea002_00108"),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
            readPrimarySheet: sheet =>
            {
                lock (readSheets)
                    readSheets.Add(sheet);
                return primarySource.ReadSheetStrings(sheet);
            },
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");

        using var harness = new QuestHandlerTests();

        // 1. JournalDetail in mixed mode (Quests = NativePage + ShowEnglish = true, QuestDetails = InGameText):
        // bilingual title "海之都的冒險者 (Close to Home)" validates primary selectedQuestId 65_644 directly
        // without queuing secondarySelectedQuestId 65_621!
        nint detailAddonPtr = 0;
        nint detailBodyPtr = 0;
        var swapper1 = harness.CreateSwapper();
        unsafe
        {
            var addon = harness.Alloc<AddonJournalDetail>();
            var root = harness.Alloc<AtkResNode>();
            var title = harness.AllocTextNode("海之都的冒險者 (Close to Home)", width: 320, height: 22);
            var body = harness.AllocTextNode("Baderon welcomes you to Limsa Lominsa.", width: 360, height: 60, flags: TextFlags.MultiLine | TextFlags.WordWrap);
            addon->AtkUnitBase.RootNode = root;
            root->ChildNode = (AtkResNode*)title;
            title->AtkResNode.NextSiblingNode = (AtkResNode*)body;
            addon->DutyNameTextNode = title;
            detailAddonPtr = (nint)addon;
            detailBodyPtr = (nint)body;

            Assert.False(QuestHandler.TranslateJournalDetailCore(
                swapper1,
                addon,
                selectedQuestId: 65_644u,
                lookup,
                store: null,
                translateTitles: false,
                translateDetails: true,
                showEnglish: true,
                playerName: null,
                out var pending,
                secondarySelectedQuestId: 65_621u));
            Assert.True(pending);
        }

        await lookup.WaitForPendingScriptsAsync();
        lock (readSheets)
            Assert.Equal(["quest/001/ManSea002_00108"], readSheets);

        unsafe
        {
            var addon = (AddonJournalDetail*)detailAddonPtr;
            var body = (AtkTextNode*)detailBodyPtr;
            Assert.True(QuestHandler.TranslateJournalDetailCore(
                swapper1,
                addon,
                selectedQuestId: 65_644u,
                lookup,
                store: null,
                translateTitles: false,
                translateDetails: true,
                showEnglish: true,
                playerName: null,
                out var pendingAfter,
                secondarySelectedQuestId: 65_621u));
            Assert.False(pendingAfter);
            Assert.Equal("巴德龍歡迎你來到利姆薩·羅敏薩。", QuestHandlerTests.ReadNodeText(body));
        }

        // 2. JournalResult in mixed mode with ShowEnglish = false ("森之都的冒險者") and activeQuestId = 0:
        // resolves quest ID 65_621 from the Chinese title and translates the summary!
        nint resultAddonPtr = 0;
        nint resultBodyPtr = 0;
        var swapper2 = harness.CreateSwapper();
        unsafe
        {
            var addon = harness.Alloc<AddonJournalResult>();
            var root = harness.Alloc<AtkResNode>();
            var title = harness.AllocTextNode("森之都的冒險者", width: 260, height: 22);
            var summary = harness.AllocTextNode("Miounne welcomes you to Gridania.", width: 320, height: 60, flags: TextFlags.MultiLine | TextFlags.WordWrap);
            addon->AtkUnitBase.RootNode = root;
            root->ChildNode = (AtkResNode*)title;
            title->AtkResNode.NextSiblingNode = (AtkResNode*)summary;
            addon->AtkTextNode250 = title;
            resultAddonPtr = (nint)addon;
            resultBodyPtr = (nint)summary;

            Assert.False(QuestHandler.TranslateJournalResultCore(
                swapper2,
                addon,
                activeQuestId: 0u,
                lookup,
                store: null,
                translateTitles: false,
                translateDetails: true,
                showEnglish: false,
                playerName: null,
                out var pendingResult));
            Assert.True(pendingResult);
        }

        await lookup.WaitForPendingScriptsAsync();

        unsafe
        {
            var addon = (AddonJournalResult*)resultAddonPtr;
            var summary = (AtkTextNode*)resultBodyPtr;
            Assert.True(QuestHandler.TranslateJournalResultCore(
                swapper2,
                addon,
                activeQuestId: 0u,
                lookup,
                store: null,
                translateTitles: false,
                translateDetails: true,
                showEnglish: false,
                playerName: null,
                out var pendingResultAfter));
            Assert.False(pendingResultAfter);
            Assert.Equal("繆恩歡迎你來到格里達尼亞。", QuestHandlerTests.ReadNodeText(summary));
        }

        // 3. JournalAccept in mixed mode with ShowEnglish = true ("森之都的冒險者 (Close to Home)") and activeQuestId = 0:
        // resolves quest ID 65_621 directly from the already-cached bilingual match!
        var swapper3 = harness.CreateSwapper();
        unsafe
        {
            var addon = harness.Alloc<AddonJournalAccept>();
            var root = harness.Alloc<AtkResNode>();
            var title = harness.AllocTextNode("森之都的冒險者 (Close to Home)", width: 280, height: 22);
            var canvas = harness.AllocTextNode("Miounne welcomes you to Gridania.", width: 320, height: 60, flags: TextFlags.MultiLine | TextFlags.WordWrap);
            addon->AtkUnitBase.RootNode = root;
            root->ChildNode = (AtkResNode*)title;
            title->AtkResNode.NextSiblingNode = (AtkResNode*)canvas;
            addon->QuestTitleText = title;
            addon->JournalCanvasText = canvas;

            Assert.True(QuestHandler.TranslateJournalAcceptCore(
                swapper3,
                addon,
                activeQuestId: 0u,
                lookup,
                store: null,
                translateTitles: false,
                translateDetails: true,
                showEnglish: true,
                playerName: null,
                out var pendingAccept));
            Assert.False(pendingAccept);
            Assert.Equal("繆恩歡迎你來到格里達尼亞。", QuestHandlerTests.ReadNodeText(canvas));
        }
    }

    [Fact]
    public async Task PendingScripts_AbortParagraphFanOutAndDoNotTriggerToDoListRescans()
    {
        // 1. QuestTextPolicy.TryTranslateMultiLine aborts immediately when shouldAbort flips true,
        // avoiding paragraph, span (2..6), and per-line fan-out on multi-paragraph wrapped blocks.
        var multiParagraphBlock =
            "Paragraph one line one\rline two.\r\r"
            + "Paragraph two line one\rline two.\r\r"
            + "Paragraph three line one\rline two.\r\r"
            + "Paragraph four line one\rline two.";
        var lookupCalls = 0;
        var pendingFlag = false;
        Assert.False(QuestTextPolicy.TryTranslateMultiLine(
            multiParagraphBlock,
            _ =>
            {
                lookupCalls++;
                pendingFlag = true;
                return null;
            },
            out _,
            shouldAbort: () => pendingFlag));
        Assert.Equal(1, lookupCalls);

        // 2. Per-addon AddonScriptVersionState.RecordScan isolates _ToDoList from JournalDetail loads.
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var clientFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Detail_00001.exh"] = scriptExh,
            ["exd/quest/000/Detail_00001_0_en.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_DETAIL_00001_SEQ_00", "Detail paragraph."), 0),
            ]),
        };
        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/quest/000/Detail_00001.exh"] = scriptExh,
            ["exd/quest/000/Detail_00001_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_DETAIL_00001_SEQ_00", "詳細段落。"), 0),
            ]),
        };
        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(65_537u, "Detail Quest", "Detail_00001")],
            readPrimarySheet: primarySource.ReadSheetStrings,
            readClientFile: p => clientFiles.GetValueOrDefault(p),
            clientLanguageSuffix: "en");

        var toDoState = default(QuestHandler.AddonScriptVersionState);
        var detailState = default(QuestHandler.AddonScriptVersionState);

        // _ToDoList scanned with zero pending scripts; JournalDetail scanned with pending scripts.
        var versionBefore = lookup.ScriptLoadVersion;
        toDoState.RecordScan(lookup, versionBefore, hasPendingScripts: false);
        Assert.False(lookup.TryResolveQuestDetailLineForAny([65_537u], "Detail paragraph.", null, out _, out var detailPending));
        Assert.True(detailPending);
        detailState.RecordScan(lookup, versionBefore, hasPendingScripts: true);

        await lookup.WaitForPendingScriptsAsync();
        Assert.Equal(versionBefore + 1, lookup.ScriptLoadVersion);

        // _ToDoList MUST NOT trigger a rescan when JournalDetail's script finishes;
        // JournalDetail MUST detect the version bump once, then stay quiet!
        Assert.False(toDoState.SyncAndDetectChange(lookup));
        Assert.True(detailState.SyncAndDetectChange(lookup));
        Assert.False(detailState.SyncAndDetectChange(lookup));
    }

    [Fact]
    public void WrappedQuestTitles_NormalizeBilingualShowEnglishWithoutLeakingCarriageReturns()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 100)], 1);
        var leveExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = NativeTestData.BuildExd(
            [
                (65_537u, NativeTestData.BuildPayload(8, [0, 4], "非凡的冒險", "Extra_00001"), 0),
            ]),
            ["exd/Leve.exh"] = leveExh,
            ["exd/Leve_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (101u, NativeTestData.BuildPayload(8, [0, 4], "意外之喜", "委託內容。"), 0),
                (102u, NativeTestData.BuildPayload(8, [0, 4], "非凡委託", "委託內容二。"), 0),
            ]),
        };
        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(65_537u, "Extraordinary Endeavor", "Extra_00001")],
            englishLeves:
            [
                (101u, "Out-of-the-Blue", "Leve body."),
                (102u, "Extraordinary Leve", "Leve body 2."),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source));

        using var harness = new QuestHandlerTests();
        var swapper = harness.CreateSwapper();

        unsafe
        {
            // 1. Journal list rows: soft-hyphen quest, real-hyphen wrapped Leve, and soft-hyphen Leve.
            var journal = harness.Alloc<AtkUnitBase>();
            var jRoot = harness.Alloc<AtkResNode>();
            var jTitle = harness.AllocTextNode("Extraor-\rdinary\rEndeavor", width: 320, height: 22);
            var jHyphenLeve = harness.AllocTextNode("Out-\rof-the-Blue", width: 320, height: 22);
            var jSoftLeve = harness.AllocTextNode("Extraor-\rdinary Leve", width: 320, height: 22);
            journal->RootNode = jRoot;
            jRoot->ChildNode = (AtkResNode*)jTitle;
            jTitle->AtkResNode.NextSiblingNode = (AtkResNode*)jHyphenLeve;
            jHyphenLeve->AtkResNode.NextSiblingNode = (AtkResNode*)jSoftLeve;

            Assert.True(QuestHandler.TranslateJournalCore(swapper, journal, lookup, translateTitles: true, showEnglish: true));
            Assert.Equal("非凡的冒險 (Extraordinary Endeavor)", QuestHandlerTests.ReadNodeText(jTitle));
            Assert.Equal("意外之喜 (Out-of-the-Blue)", QuestHandlerTests.ReadNodeText(jHyphenLeve));
            Assert.Equal("非凡委託 (Extraordinary Leve)", QuestHandlerTests.ReadNodeText(jSoftLeve));
            Assert.DoesNotContain('\r', QuestHandlerTests.ReadNodeText(jTitle));

            // 2. _ToDoList tracked quest title + wrapped real-hyphen Leve title with ShowEnglish.
            var todo = harness.Alloc<AddonToDoList>();
            var tRoot = harness.Alloc<AtkResNode>();
            var tTitle = harness.AllocTextNode("Extraor-\rdinary\rEndeavor", width: 320, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
            var tLeve = harness.AllocTextNode("Out-\rof-the-Blue", width: 320, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
            todo->AtkUnitBase.RootNode = tRoot;
            tRoot->ChildNode = (AtkResNode*)tTitle;
            tTitle->AtkResNode.NextSiblingNode = (AtkResNode*)tLeve;
            var trackedMap = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
            {
                ["Extraordinary Endeavor"] = 65_537u,
            };

            Assert.True(QuestHandler.TranslateToDoListCore(
                swapper,
                todo,
                trackedQuestIds: [65_537u],
                trackedLeveIds: [101u],
                trackedQuestIdByName: trackedMap,
                lookup,
                store: null,
                translateTitles: true,
                translateDetails: false,
                showEnglish: true,
                playerName: null));
            Assert.Equal("非凡的冒險 (Extraordinary Endeavor)", QuestHandlerTests.ReadNodeText(tTitle));
            Assert.Equal("意外之喜 (Out-of-the-Blue)", QuestHandlerTests.ReadNodeText(tLeve));
            Assert.DoesNotContain('\r', QuestHandlerTests.ReadNodeText(tTitle));
        }
    }

    [Fact]
    public void JournalDetailHost_SimultaneousJournalAndContentsFinderWithCollidingTitle_RoutesEachOwnerCleanly()
    {
        using var harness = new QuestHandlerTests();

        unsafe
        {
            var cf = harness.Alloc<AddonContentsFinder>();
            cf->AtkUnitBase.Id = 201;
            cf->AtkUnitBase.IsVisible = true;

            var journal = harness.Alloc<AtkUnitBase>();
            journal->Id = 202;
            journal->IsVisible = true;

            // Both JournalDetail instances show the colliding title "Syrcus Tower" (which exists
            // as both a Quest and a ContentFinderCondition).
            var jdDuty = harness.Alloc<AddonJournalDetail>();
            jdDuty->AtkUnitBase.HostId = 201;
            jdDuty->DutyNameTextNode = harness.AllocTextNode("Syrcus Tower", width: 340, height: 50, flags: TextFlags.MultiLine | TextFlags.WordWrap);

            var jdQuest = harness.Alloc<AddonJournalDetail>();
            jdQuest->AtkUnitBase.HostId = 202;
            jdQuest->DutyNameTextNode = harness.AllocTextNode("Syrcus Tower", width: 340, height: 50, flags: TextFlags.MultiLine | TextFlags.WordWrap);

            Assert.True(JournalDetailHost.IsDutyOwned(
                JournalDetailHost.ResolveOwnerCore(&jdDuty->AtkUnitBase, &cf->AtkUnitBase, null, journal, null)));
            Assert.False(JournalDetailHost.IsDutyOwned(
                JournalDetailHost.ResolveOwnerCore(&jdQuest->AtkUnitBase, &cf->AtkUnitBase, null, journal, null)));

            // QuestHandler's swapper bound to jdQuest must not consider itself bound to jdDuty.
            var questSwapper = harness.CreateSwapper();
            questSwapper.BindAddon(QuestTextPolicy.JournalDetailAddon, &jdQuest->AtkUnitBase);
            Assert.True(questSwapper.IsBoundTo(QuestTextPolicy.JournalDetailAddon, &jdQuest->AtkUnitBase));
            Assert.False(questSwapper.IsBoundTo(QuestTextPolicy.JournalDetailAddon, &jdDuty->AtkUnitBase));
        }
    }

    [Fact]
    public void ScenarioTreeAndRecommendList_PolicyGatingAndNoPostDrawRestore()
    {
        Assert.False(QuestTextPolicy.RequiresPostDrawRestore(QuestTextPolicy.ScenarioTreeAddon));
        Assert.False(QuestTextPolicy.RequiresPostDrawRestore(QuestTextPolicy.RecommendListAddon));

        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        config.QuestSettings.Mode = DisplayMode.InGameText;
        config.QuestDetailSettings.Mode = DisplayMode.Off;

        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.True(QuestTextPolicy.IsAddonEnabled(config, QuestTextPolicy.ScenarioTreeAddon));
        Assert.True(QuestTextPolicy.IsAddonEnabled(config, QuestTextPolicy.RecommendListAddon));

        // When only QuestDetails is InGameText (Quests is Off), title-only addons stay idle.
        config.QuestSettings.Mode = DisplayMode.Off;
        config.QuestDetailSettings.Mode = DisplayMode.InGameText;
        Assert.False(QuestTextPolicy.IsAddonEnabled(config, QuestTextPolicy.ScenarioTreeAddon));
        Assert.False(QuestTextPolicy.IsAddonEnabled(config, QuestTextPolicy.RecommendListAddon));
        Assert.True(QuestTextPolicy.IsAddonEnabled(config, QuestTextPolicy.ToDoListAddon));
        Assert.False(QuestTextPolicy.IsAddonEnabled(config, "UnknownAddon"));
    }

    [Fact]
    public void ScenarioTree_AllocatedAtkNodes_UsesCandidateIdsRespectsShowEnglishAndPreservesLayout()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 200)], 1);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = NativeTestData.BuildExd(
            [
                // Two quests share the English title "Close to Home": candidate ID must disambiguate!
                (65_621u, NativeTestData.BuildPayload(8, [0, 4], "森之都的冒險者", "ManFst002_00085"), 0),
                (65_644u, NativeTestData.BuildPayload(8, [0, 4], "海之都的冒險者", "ManSea002_00108"), 0),
                (66_010u, NativeTestData.BuildPayload(8, [0, 4], "劍術師的考驗", "ClsGla001_00474"), 0),
                (66_011u, NativeTestData.BuildPayload(8, [0, 4], "未列於候選的任務", "Other_00475"), 0),
            ]),
        };
        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_621u, "Close to Home", "ManFst002_00085"),
                (65_644u, "Close to Home", "ManSea002_00108"),
                (66_010u, "Way of the Gladiator", "ClsGla001_00474"),
                (66_011u, "Fallback Quest Title", "Other_00475"),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source));

        using var harness = new QuestHandlerTests();
        var swapper = harness.CreateSwapper();

        unsafe
        {
            var addon = harness.Alloc<AtkUnitBase>();
            var root = harness.Alloc<AtkResNode>();
            var msqNode = harness.AllocTextNode("Close to Home", width: 260, height: 22);
            var jobNode = harness.AllocTextNode("Way of the Gladiator", width: 260, height: 22);
            var fallbackNode = harness.AllocTextNode("Fallback Quest Title", width: 260, height: 22);
            addon->RootNode = root;
            root->ChildNode = (AtkResNode*)msqNode;
            msqNode->AtkResNode.NextSiblingNode = (AtkResNode*)jobNode;
            jobNode->AtkResNode.NextSiblingNode = (AtkResNode*)fallbackNode;

            // Compact 16-bit IDs (108 -> 65644, 474 -> 66010) from AgentScenarioTreeData pick
            // Limsa's "海之都的冒險者" over Gridania's "森之都的冒險者".
            Assert.True(QuestHandler.TranslateScenarioTreeCore(
                swapper,
                addon,
                scenarioQuestIds: [108u, 474u],
                lookup,
                translateTitles: true,
                showEnglish: true));

            Assert.Equal("海之都的冒險者 (Close to Home)", QuestHandlerTests.ReadNodeText(msqNode));
            Assert.Equal("劍術師的考驗 (Way of the Gladiator)", QuestHandlerTests.ReadNodeText(jobNode));
            Assert.Equal("未列於候選的任務 (Fallback Quest Title)", QuestHandlerTests.ReadNodeText(fallbackNode));
            Assert.Equal(TextFlags.None, msqNode->TextFlags & TextFlags.Ellipsis);
            Assert.Equal(TextFlags.None, jobNode->TextFlags & TextFlags.Ellipsis);

            // ShowEnglish OFF produces pure Chinese titles.
            swapper.ClearAddon(QuestTextPolicy.ScenarioTreeAddon, addon);
            Assert.True(QuestHandler.TranslateScenarioTreeCore(
                swapper,
                addon,
                scenarioQuestIds: [108u, 474u],
                lookup,
                translateTitles: true,
                showEnglish: false));
            Assert.Equal("海之都的冒險者", QuestHandlerTests.ReadNodeText(msqNode));
            Assert.Equal("劍術師的考驗", QuestHandlerTests.ReadNodeText(jobNode));
        }
    }

    [Fact]
    public void RecommendList_AllocatedAtkNodes_SwapsQuestLeveAndJournalLabelsWithAffixes()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 100)], 1);
        var leveExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100)], 1);
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100)], 1);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = NativeTestData.BuildExd(
            [
                (65_537u, NativeTestData.BuildPayload(8, [0, 4], "初出茅廬", "ManFst001_00001"), 0),
            ]),
            ["exd/Leve.exh"] = leveExh,
            ["exd/Leve_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (101u, NativeTestData.BuildPayload(8, [0, 4], "討伐魔物委託", "前往黑衣森林討伐魔物。"), 0),
            ]),
            ["exd/JournalSection.exh"] = singleColExh,
            ["exd/JournalSection_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (1u, NativeTestData.BuildPayload(4, [0], "主要任務"), 0),
            ]),
        };
        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(65_537u, "Close to Home", "ManFst001_00001")],
            englishLeves: [(101u, "Slay the Spriggans", "Venture into the Black Shroud.")],
            englishJournalSections: [(1u, "Main Scenario")],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source));

        using var harness = new QuestHandlerTests();
        var swapper = harness.CreateSwapper();

        unsafe
        {
            var addon = harness.Alloc<AtkUnitBase>();
            var root = harness.Alloc<AtkResNode>();
            var questNode = harness.AllocTextNode("Lv. 1 Close to Home", width: 320, height: 22);
            var leveNode = harness.AllocTextNode("Slay the Spriggans", width: 320, height: 22);
            var sectionNode = harness.AllocTextNode("Main Scenario", width: 200, height: 22);
            addon->RootNode = root;
            root->ChildNode = (AtkResNode*)questNode;
            questNode->AtkResNode.NextSiblingNode = (AtkResNode*)leveNode;
            leveNode->AtkResNode.NextSiblingNode = (AtkResNode*)sectionNode;

            Assert.True(QuestHandler.TranslateRecommendListCore(
                swapper,
                addon,
                lookup,
                translateTitles: true,
                showEnglish: true));

            Assert.Equal("Lv. 1 初出茅廬 (Close to Home)", QuestHandlerTests.ReadNodeText(questNode));
            Assert.Equal("討伐魔物委託 (Slay the Spriggans)", QuestHandlerTests.ReadNodeText(leveNode));
            Assert.Equal("主要任務", QuestHandlerTests.ReadNodeText(sectionNode));
            Assert.Equal(TextFlags.None, questNode->TextFlags & TextFlags.Ellipsis);
        }
    }

    [Fact]
    public void ToDoList_AllocatedAtkNodes_TranslatesShortInstanceAndCosmicObjectivesWithoutTrackedQuests()
    {
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100)], 1);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/InstanceContentTextData.exh"] = singleColExh,
            ["exd/InstanceContentTextData_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (10u, NativeTestData.BuildPayload(4, [0], "打倒頭目"), 0),
            ]),
            ["exd/WKSMissionText.exh"] = singleColExh,
            ["exd/WKSMissionText_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (20u, NativeTestData.BuildPayload(4, [0], "採集星海樣本"), 0),
            ]),
        };
        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            readPrimarySheet: source.ReadSheetStrings,
            englishInstanceContentTextData: [(10u, "Defeat the boss")],
            englishWksMissionText: [(20u, "Gather lunar ore")]);

        using var harness = new QuestHandlerTests();
        var swapper = harness.CreateSwapper();

        unsafe
        {
            var todo = harness.Alloc<AddonToDoList>();
            var root = harness.Alloc<AtkResNode>();
            var instanceObj = harness.AllocTextNode("• Defeat the boss 0/1", width: 260, height: 22);
            var cosmicObj = harness.AllocTextNode("• Gather lunar ore 2/5", width: 260, height: 22);
            todo->AtkUnitBase.RootNode = root;
            root->ChildNode = (AtkResNode*)instanceObj;
            instanceObj->AtkResNode.NextSiblingNode = (AtkResNode*)cosmicObj;

            Assert.True(QuestHandler.TranslateToDoListCore(
                swapper,
                todo,
                trackedQuestIds: [],
                trackedLeveIds: [],
                trackedQuestIdByName: null,
                lookup,
                store: null,
                translateTitles: false,
                translateDetails: true,
                showEnglish: false,
                playerName: null));

            Assert.Equal("• 打倒頭目 0/1", QuestHandlerTests.ReadNodeText(instanceObj));
            Assert.Equal("• 採集星海樣本 2/5", QuestHandlerTests.ReadNodeText(cosmicObj));
        }
    }

    [Fact]
    public void MenuLookup_TryResolveAddonLabel_OnlyResolvesAddonSheetLabels()
    {
        var menuLookup = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
            {
                ["Addon"] = new()
                {
                    [450u] = [Encoding.UTF8.GetBytes("日誌")],
                    [543u] = [Encoding.UTF8.GetBytes("概要")],
                },
                ["ClassJob"] = new()
                {
                    [19u] = [Encoding.UTF8.GetBytes("騎士"), Encoding.UTF8.GetBytes("騎士"), Encoding.UTF8.GetBytes("騎士")],
                },
            },
            englishAddons: [(450u, "Journal", false), (543u, "Description", false)],
            englishClassJobs: [(19u, "paladin", "paladin")]);

        Assert.True(menuLookup.TryResolveAddonLabel("Journal", out var journalCn));
        Assert.Equal("日誌", journalCn);
        Assert.True(menuLookup.TryResolveAddonLabel("Description", out var descCn));
        Assert.Equal("概要", descCn);
        Assert.False(menuLookup.TryResolveAddonLabel("Paladin", out _));
        Assert.False(menuLookup.TryResolveAddonLabel("paladin", out _));
    }

    [Fact]
    public void Journal_AllocatedAtkNodes_TranslatesRegionHeadersAndAddonChromeWhileSkippingCountersAndInputs()
    {
        var questLookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(67_784u, "Storming the Hull", "HeaVny102_02248")],
            englishJournalSections: [(8u, "Levequests")],
            primaryRawSheets: new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
            {
                ["Quest"] = new()
                {
                    [67_784u] = [Encoding.UTF8.GetBytes("驚濤駭浪破艦島"), Encoding.UTF8.GetBytes("HeaVny102_02248")],
                },
                ["JournalSection"] = new()
                {
                    [8u] = [Encoding.UTF8.GetBytes("理符")],
                },
            });

        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishPlaces:
            [
                (27u, "Limsa Lominsa", "Limsa Lominsa"),
                (2284u, "The Interdimensional Rift", "The Interdimensional Rift"),
                (67u, "Mor Dhona", "Mor Dhona"),
                (2100u, "The Sea of Clouds", "The Sea of Clouds"),
                (3709u, "Thavnair", "Thavnair"),
                (3706u, "Old Sharlayan", "Old Sharlayan"),
            ],
            primaryRawSheets: new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
            {
                ["PlaceName"] = new()
                {
                    [27u] = [Encoding.UTF8.GetBytes("利姆薩·羅敏薩")],
                    [2284u] = [Encoding.UTF8.GetBytes("次元夾縫")],
                    [67u] = [Encoding.UTF8.GetBytes("摩杜納")],
                    [2100u] = [Encoding.UTF8.GetBytes("阿巴拉提亞雲海")],
                    [3709u] = [Encoding.UTF8.GetBytes("薩維奈島")],
                    [3706u] = [Encoding.UTF8.GetBytes("舊薩雷安")],
                },
            });

        var menuLookup = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
            {
                ["Addon"] = new()
                {
                    [450u] = [Encoding.UTF8.GetBytes("日誌")],
                    [452u] = [Encoding.UTF8.GetBytes("進行中")],
                    [453u] = [Encoding.UTF8.GetBytes("已完成")],
                    [454u] = [Encoding.UTF8.GetBytes("任務")],
                    [455u] = [Encoding.UTF8.GetBytes("理符任務")],
                    [456u] = [Encoding.UTF8.GetBytes("受理限額")],
                },
            },
            englishAddons:
            [
                (450u, "Journal", false),
                (452u, "Current", false),
                (453u, "Complete", false),
                (454u, "Quests", false),
                (455u, "Levequests", false),
                (456u, "Allowances", false),
            ]);

        using var harness = new QuestHandlerTests();
        var swapper = harness.CreateSwapper();

        unsafe
        {
            var journal = harness.Alloc<AtkUnitBase>();
            var root = harness.Alloc<AtkResNode>();
            journal->RootNode = root;

            var title = harness.AllocTextNode("Journal", width: 120, height: 22);
            var current = harness.AllocTextNode("Current", width: 120, height: 22);
            var complete = harness.AllocTextNode("Complete", width: 120, height: 22);
            var quests = harness.AllocTextNode("Quests", width: 120, height: 22);
            var leves = harness.AllocTextNode("Levequests", width: 120, height: 22);
            var allowances = harness.AllocTextNode("Allowances", width: 120, height: 22);
            var questTitle = harness.AllocTextNode("Storming the Hull", width: 220, height: 22);
            var place1 = harness.AllocTextNode("Limsa Lominsa", width: 220, height: 22);
            var place2 = harness.AllocTextNode("The Interdimensional Rift", width: 220, height: 22);
            var place3 = harness.AllocTextNode("Mor Dhona", width: 220, height: 22);
            var place4 = harness.AllocTextNode("The Sea of Clouds", width: 220, height: 22);
            var place5 = harness.AllocTextNode("Thavnair", width: 220, height: 22);
            var place6 = harness.AllocTextNode("Old Sharlayan", width: 220, height: 22);
            var counter1 = harness.AllocTextNode("5/30", width: 60, height: 22);
            var counter2 = harness.AllocTextNode("1/16", width: 60, height: 22);
            var counter3 = harness.AllocTextNode("36", width: 60, height: 22);

            // Editable search input box on Complete tab must be skipped.
            var inputCompNode = harness.Alloc<AtkComponentNode>();
            inputCompNode->AtkResNode.Type = (NodeType)1001;
            inputCompNode->AtkResNode.NodeFlags = NodeFlags.Visible;
            var inputComp = harness.Alloc<AtkComponentBase>();
            var inputInfo = harness.Alloc<AtkUldComponentInfo>();
            inputInfo->ComponentType = ComponentType.TextInput;
            inputComp->UldManager.Objects = (AtkUldObjectInfo*)inputInfo;
            inputComp->UldManager.ObjectCount = 1;
            var inputText = harness.AllocTextNode("Journal", width: 160, height: 22);
            inputComp->UldManager.RootNode = (AtkResNode*)inputText;
            inputCompNode->Component = inputComp;

            AtkResNode*[] chain =
            [
                (AtkResNode*)title, (AtkResNode*)current, (AtkResNode*)complete,
                (AtkResNode*)quests, (AtkResNode*)leves, (AtkResNode*)allowances,
                (AtkResNode*)questTitle, (AtkResNode*)place1, (AtkResNode*)place2,
                (AtkResNode*)place3, (AtkResNode*)place4, (AtkResNode*)place5,
                (AtkResNode*)place6, (AtkResNode*)counter1, (AtkResNode*)counter2,
                (AtkResNode*)counter3, (AtkResNode*)inputCompNode,
            ];
            root->ChildNode = chain[0];
            for (var i = 0; i < chain.Length - 1; i++)
                chain[i]->NextSiblingNode = chain[i + 1];

            Assert.True(QuestHandler.TranslateJournalCore(
                swapper,
                journal,
                questLookup,
                translateTitles: true,
                showEnglish: false,
                mapLookup: mapLookup,
                menuLookup: menuLookup));

            Assert.Equal("日誌", QuestHandlerTests.ReadNodeText(title));
            Assert.Equal("進行中", QuestHandlerTests.ReadNodeText(current));
            Assert.Equal("已完成", QuestHandlerTests.ReadNodeText(complete));
            Assert.Equal("任務", QuestHandlerTests.ReadNodeText(quests));
            // JournalSection wins over Addon for Levequests.
            Assert.Equal("理符", QuestHandlerTests.ReadNodeText(leves));
            Assert.Equal("受理限額", QuestHandlerTests.ReadNodeText(allowances));
            Assert.Equal("驚濤駭浪破艦島", QuestHandlerTests.ReadNodeText(questTitle));
            Assert.Equal("利姆薩·羅敏薩", QuestHandlerTests.ReadNodeText(place1));
            Assert.Equal("次元夾縫", QuestHandlerTests.ReadNodeText(place2));
            Assert.Equal("摩杜納", QuestHandlerTests.ReadNodeText(place3));
            Assert.Equal("阿巴拉提亞雲海", QuestHandlerTests.ReadNodeText(place4));
            Assert.Equal("薩維奈島", QuestHandlerTests.ReadNodeText(place5));
            Assert.Equal("舊薩雷安", QuestHandlerTests.ReadNodeText(place6));
            Assert.Equal("5/30", QuestHandlerTests.ReadNodeText(counter1));
            Assert.Equal("1/16", QuestHandlerTests.ReadNodeText(counter2));
            Assert.Equal("36", QuestHandlerTests.ReadNodeText(counter3));
            Assert.Equal("Journal", QuestHandlerTests.ReadNodeText(inputText));
        }
    }

    [Fact]
    public void JournalDetail_AllocatedAtkNodes_TranslatesSectionHeadingsAndButtonsViaAddonChromeOnly()
    {
        var questExh = NativeTestData.BuildExh(8, [0, 4], [(65_536, 100)], 1);
        var scriptExh = NativeTestData.BuildExh(8, [0, 4], [(0, 10)], 1);
        var questFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = questExh,
            ["exd/Quest_65536_tc.exd"] = NativeTestData.BuildExd(
            [
                (65_537u, NativeTestData.BuildPayload(8, [0, 4], "初出茅廬", "ManFst001_00001"), 0),
            ]),
            ["exd/quest/000/ManFst001_00001.exh"] = scriptExh,
            ["exd/quest/000/ManFst001_00001_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", "巴德龍想為你介紹利姆薩·羅敏薩。"), 0),
            ]),
            ["exd/quest/000/ManFst001_00001_0_en.exd"] = NativeTestData.BuildExd(
            [
                (0u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_MANFST001_00001_SEQ_00", "Baderon wishes to introduce you to Limsa Lominsa."), 0),
            ]),
        };
        using var questSource = new NativeRawPageSource(p => questFiles.GetValueOrDefault(p), "tc");
        var questLookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(65_537u, "Close to Home", "ManFst001_00001")],
            primaryRawSheets: new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
            {
                ["Quest"] = questSource.ReadSheetStrings("Quest")!,
            },
            readPrimarySheet: questSource.ReadSheetStrings,
            readClientFile: p => questFiles.GetValueOrDefault(p));
        questLookup.LoadScriptsSynchronously = true;

        var menuLookup = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
            {
                ["Addon"] = new()
                {
                    [462u] = [Encoding.UTF8.GetBytes("目的")],
                    [467u] = [Encoding.UTF8.GetBytes("地圖")],
                    [469u] = [Encoding.UTF8.GetBytes("放棄")],
                    [476u] = [Encoding.UTF8.GetBytes("履歷摘要")],
                    [543u] = [Encoding.UTF8.GetBytes("概要")],
                },
            },
            englishAddons:
            [
                (462u, "Objectives", false),
                (467u, "Map", false),
                (469u, "Abandon", false),
                (476u, "Summary", false),
                (543u, "Description", false),
            ]);

        // Put a conflicting dialogue entry in TranslationStore for "Map" to confirm buttons
        // never fall through to TryTranslateDetailBlock.
        var storeArtifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "7.4",
            Sheets = new()
            {
                ["DefaultTalk"] = new()
                {
                    ["1"] = new() { ["Text"] = ["錯誤對話"] },
                },
            },
        };
        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, storeArtifact, null),
            [new FakeSheetDescriptor("DefaultTalk", "Text", false, new Dictionary<uint, string[]> { [1] = ["Map"] })],
            ChineseVariant.Traditional,
            new FakePluginLog());

        using var harness = new QuestHandlerTests();
        var swapper = harness.CreateSwapper();

        unsafe
        {
            var detail = harness.Alloc<AddonJournalDetail>();
            var root = harness.Alloc<AtkResNode>();
            detail->AtkUnitBase.RootNode = root;

            var titleNode = harness.AllocTextNode("Close to Home", width: 220, height: 22);
            var bodyNode = harness.AllocTextNode("Baderon wishes to introduce you to Limsa Lominsa.", width: 280, height: 48,
                flags: TextFlags.MultiLine | TextFlags.WordWrap);
            var descHeading = harness.AllocTextNode("Description", width: 120, height: 22);
            var objHeading = harness.AllocTextNode("Objectives", width: 120, height: 22);
            var sumHeading = harness.AllocTextNode("Summary", width: 120, height: 22);
            var gilNode = harness.AllocTextNode("5000", width: 80, height: 22);

            var mapBtn = harness.Alloc<AtkComponentButton>();
            var mapBtnText = harness.AllocTextNode("Map", width: 100, height: 22);
            mapBtn->ButtonTextNode = mapBtnText;
            var abandonBtn = harness.Alloc<AtkComponentButton>();
            var abandonBtnText = harness.AllocTextNode("Abandon", width: 100, height: 22);
            abandonBtn->ButtonTextNode = abandonBtnText;

            detail->DutyNameTextNode = titleNode;
            detail->AcceptMapButton = mapBtn;
            detail->AbandonDeclineButton = abandonBtn;

            AtkResNode*[] chain =
            [
                (AtkResNode*)titleNode, (AtkResNode*)bodyNode, (AtkResNode*)descHeading,
                (AtkResNode*)objHeading, (AtkResNode*)sumHeading, (AtkResNode*)gilNode,
                (AtkResNode*)mapBtnText, (AtkResNode*)abandonBtnText,
            ];
            root->ChildNode = chain[0];
            for (var i = 0; i < chain.Length - 1; i++)
                chain[i]->NextSiblingNode = chain[i + 1];

            Assert.True(QuestHandler.TranslateJournalDetailCore(
                swapper,
                detail,
                selectedQuestId: 65_537u,
                questLookup,
                store,
                translateTitles: true,
                translateDetails: true,
                showEnglish: false,
                playerName: null,
                menuLookup: menuLookup));

            Assert.Equal("初出茅廬", QuestHandlerTests.ReadNodeText(titleNode));
            Assert.Equal("巴德龍想為你介紹利姆薩·羅敏薩。", QuestHandlerTests.ReadNodeText(bodyNode));
            Assert.Equal("概要", QuestHandlerTests.ReadNodeText(descHeading));
            Assert.Equal("目的", QuestHandlerTests.ReadNodeText(objHeading));
            Assert.Equal("履歷摘要", QuestHandlerTests.ReadNodeText(sumHeading));
            Assert.Equal("地圖", QuestHandlerTests.ReadNodeText(mapBtnText));
            Assert.Equal("放棄", QuestHandlerTests.ReadNodeText(abandonBtnText));
            Assert.Equal("5000", QuestHandlerTests.ReadNodeText(gilNode));
        }
    }

    [Fact]
    public void ToDoList_TwoTrackedLeves_MatchesEachLeveByOwnIdFirst()
    {
        var twoColExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100), (0, 200)], 1);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Leve.exh"] = twoColExh,
            ["exd/Leve_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (101u, NativeTestData.BuildPayload(8, [0, 4], "委託甲", "前往黑衣森林討伐史萊姆。"), 0),
                (102u, NativeTestData.BuildPayload(8, [0, 4], "委託乙", "前往西拉諾西亞收集礦石。"), 0),
            ]),
        };
        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishLeves:
            [
                (101u, "Shared Leve", "Slay slimes in the Black Shroud."),
                (102u, "Shared Leve", "Gather ore in Western La Noscea."),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source));

        using var harness = new QuestHandlerTests();
        var swapper = harness.CreateSwapper();

        unsafe
        {
            var addon = harness.Alloc<AddonToDoList>();
            var root = harness.Alloc<AtkResNode>();
            var titleNode = harness.AllocTextNode("Shared Leve", width: 280, height: 22);
            var desc1 = harness.AllocTextNode("Slay slimes in the Black Shroud.", width: 280, height: 22);
            var desc2 = harness.AllocTextNode("Gather ore in Western La Noscea.", width: 280, height: 22);
            addon->AtkUnitBase.RootNode = root;
            root->ChildNode = (AtkResNode*)titleNode;
            titleNode->AtkResNode.NextSiblingNode = (AtkResNode*)desc1;
            desc1->AtkResNode.NextSiblingNode = (AtkResNode*)desc2;

            Assert.True(QuestHandler.TranslateToDoListCore(
                swapper,
                addon,
                trackedQuestIds: [],
                trackedLeveIds: [102u, 101u],
                trackedQuestIdByName: null,
                lookup,
                store: null,
                translateTitles: true,
                translateDetails: true,
                showEnglish: false,
                playerName: null));

            Assert.Equal("委託乙", QuestHandlerTests.ReadNodeText(titleNode));
            Assert.Equal("前往黑衣森林討伐史萊姆。", QuestHandlerTests.ReadNodeText(desc1));
            Assert.Equal("前往西拉諾西亞收集礦石。", QuestHandlerTests.ReadNodeText(desc2));
        }
    }

    [Fact]
    public void JournalDetail_SimultaneousJournalAndGuildLeve_UseSeparateSwapperKeys()
    {
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100)], 1);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Quest.exh"] = NativeTestData.BuildExh(8, [0, 4], [(0, 100), (0, 100)], 1),
            ["exd/Quest_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (65_537u, NativeTestData.BuildPayload(8, [0, 4], "任務甲", "ManFst001_00001"), 0),
                (65_538u, NativeTestData.BuildPayload(8, [0, 4], "任務乙", "ManFst001_00002"), 0),
            ]),
            ["exd/JournalSection.exh"] = singleColExh,
        };
        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");
        var lookup = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests:
            [
                (65_537u, "Quest One", "ManFst001_00001"),
                (65_538u, "Quest Two", "ManFst001_00002"),
            ],
            primaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source));

        using var harness = new QuestHandlerTests();
        var swapper = harness.CreateSwapper();

        unsafe
        {
            var journalDetail = harness.Alloc<AddonJournalDetail>();
            var journalRoot = harness.Alloc<AtkResNode>();
            var journalTitle = harness.AllocTextNode("Quest One", width: 280, height: 22);
            journalDetail->AtkUnitBase.RootNode = journalRoot;
            journalRoot->ChildNode = (AtkResNode*)journalTitle;
            journalDetail->DutyNameTextNode = journalTitle;

            var leveDetail = harness.Alloc<AddonJournalDetail>();
            var leveRoot = harness.Alloc<AtkResNode>();
            var leveTitle = harness.AllocTextNode("Quest Two", width: 280, height: 22);
            leveDetail->AtkUnitBase.RootNode = leveRoot;
            leveRoot->ChildNode = (AtkResNode*)leveTitle;
            leveDetail->DutyNameTextNode = leveTitle;

            var journalKey = JournalDetailHost.QuestSwapperKeyFor(JournalDetailOwner.Journal);
            var leveKey = JournalDetailHost.QuestSwapperKeyFor(JournalDetailOwner.GuildLeve);

            Assert.True(QuestHandler.TranslateJournalDetailCore(
                swapper, journalDetail, 65_537u, lookup, null, true, false, false, null, swapperKey: journalKey));
            Assert.True(QuestHandler.TranslateJournalDetailCore(
                swapper, leveDetail, 65_538u, lookup, null, true, false, false, null, swapperKey: leveKey));

            Assert.Equal("任務甲", QuestHandlerTests.ReadNodeText(journalTitle));
            Assert.Equal("任務乙", QuestHandlerTests.ReadNodeText(leveTitle));

            swapper.ClearAddon(journalKey, &journalDetail->AtkUnitBase);
            Assert.Equal("Quest One", QuestHandlerTests.ReadNodeText(journalTitle));
            Assert.Equal("任務乙", QuestHandlerTests.ReadNodeText(leveTitle));
            Assert.True(swapper.HasEntries(leveKey));
        }
    }

    [Fact]
    public void JournalAccept_PreSwapFingerprint_DetectsTextChangeAfterPostDrawRestore()
    {
        using var harness = new QuestHandlerTests();
        var swapper = harness.CreateSwapper();

        unsafe
        {
            var addon = harness.Alloc<AtkUnitBase>();
            var root = harness.Alloc<AtkResNode>();
            var textNode = harness.AllocTextNode("First Quest", width: 260, height: 22);
            addon->RootNode = root;
            root->ChildNode = (AtkResNode*)textNode;

            // Capture pre-swap English fingerprint before swapping, then simulate PostDraw restore.
            swapper.RecordVisibleTextFingerprint(QuestTextPolicy.JournalAcceptAddon, addon, includeListRenderers: false);
            Assert.True(swapper.SwapText(QuestTextPolicy.JournalAcceptAddon, textNode, "第一個任務", NodeFitMode.PreserveLayout));
            swapper.MarkScanned(QuestTextPolicy.JournalAcceptAddon, clearDirty: true, settledEmpty: true);
            swapper.RestoreAfterDraw(QuestTextPolicy.JournalAcceptAddon, addon);
            Assert.Equal("First Quest", QuestHandlerTests.ReadNodeText(textNode));

            // Game changes the live English text without firing a refresh event.
            harness.WriteRawNodeText(textNode, DrawNodeSwapper.ToNullTerminatedUtf8("Second Quest"));
            Assert.True(swapper.CheckPeriodicFingerprint(QuestTextPolicy.JournalAcceptAddon, addon, includeListRenderers: false, intervalMs: 0));
            Assert.True(swapper.IsDirty(QuestTextPolicy.JournalAcceptAddon));
        }
    }
}
