using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// Exercises <see cref="DrawNodeSwapper"/> against real allocated ATK node memory to verify
/// zero-re-measure <c>PostDraw</c> restore + <c>PreDraw</c> re-apply, steady-state no-op
/// <c>SyncForDraw</c>, <c>AddonAddress</c> recreation safety, and stale node pruning.
/// </summary>
public sealed unsafe class DrawNodeSwapperTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();
    private int _setTextCalls;
    private int _resizeCalls;
    private int _measureCalls;
    private Func<nint, byte[], (ushort Width, ushort Height)> _measureText =
        static (_, utf8) => ((ushort)(Math.Max(1, utf8.Length - 1) * 8), 20);

    public void Dispose()
    {
        _atk.Dispose();
    }

    [Fact]
    public void PostDrawRestoreAndApplyForDraw_SkipsResizeOnReapplyAndRestoresStylesBeforeText()
    {
        var addon = Alloc<AtkUnitBase>();
        var node = AllocTextNode("Original English", width: 120, height: 20, fontSize: 12, lineSpacing: 14,
            flags: TextFlags.WordWrap | TextFlags.Ellipsis);
        var swapper = CreateSwapper();
        swapper.BindAddon("Shop", addon);

        // Initial swap measures once.
        swapper.SwapText("Shop", node, "中文名稱", NodeFitMode.GrowSingleLine);
        Assert.Equal("中文名稱", ReadNodeText(node));
        Assert.Equal(1, _setTextCalls);
        Assert.Equal(1, _resizeCalls);
        Assert.Equal(1, _measureCalls);
        var fittedWidth = node->Width;
        Assert.True(fittedWidth >= 120);
        Assert.Equal((ushort)20, node->Height);
        Assert.Equal(TextFlags.None, node->TextFlags);

        // PostDraw restores original English and original flags/dimensions.
        swapper.RestoreAfterDraw("Shop", addon);
        Assert.Equal("Original English", ReadNodeText(node));
        Assert.Equal((ushort)120, node->Width);
        Assert.Equal((ushort)20, node->Height);
        Assert.Equal(TextFlags.WordWrap | TextFlags.Ellipsis, node->TextFlags);
        Assert.Equal(2, _setTextCalls);
        Assert.Equal(1, _resizeCalls);

        // Next PreDraw re-applies Chinese WITHOUT calling ResizeNodeForCurrentText or GetTextDrawSize.
        var changed = swapper.ApplyForDraw("Shop", addon);
        Assert.False(changed);
        Assert.Equal("中文名稱", ReadNodeText(node));
        Assert.Equal(fittedWidth, node->Width);
        Assert.Equal((ushort)20, node->Height);
        Assert.Equal(TextFlags.None, node->TextFlags);
        Assert.Equal(3, _setTextCalls);
        Assert.Equal(1, _resizeCalls);
        Assert.Equal(1, _measureCalls);

        // Persistent SyncForDraw when Chinese is already present does zero SetText and zero Resize.
        Assert.False(swapper.SyncForDraw("Shop", addon));
        Assert.Equal(3, _setTextCalls);
        Assert.Equal(1, _resizeCalls);

        // Repeated PostDraw/PreDraw cycles never re-measure.
        for (var frame = 0; frame < 5; frame++)
        {
            swapper.RestoreAfterDraw("Shop", addon);
            Assert.Equal("Original English", ReadNodeText(node));
            Assert.False(swapper.ApplyForDraw("Shop", addon));
            Assert.Equal("中文名稱", ReadNodeText(node));
        }

        Assert.Equal(1, _resizeCalls);
        Assert.Equal(1, _measureCalls);
    }

    [Fact]
    public void SwapUtf8_FastPathsSameKeyAfterPostDrawRestoreWithoutRemeasuring()
    {
        var addon = Alloc<AtkUnitBase>();
        var node = AllocTextNode("A potion.", width: 200, height: 24, fontSize: 12, lineSpacing: 14,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        _measureText = static (_, utf8) => utf8.Length > 0 && utf8[0] == (byte)'A'
            ? ((ushort)200, (ushort)24)
            : ((ushort)200, (ushort)38);
        var swapper = CreateSwapper();
        swapper.BindAddon("ItemDetail", addon);

        var chineseUtf8 = DrawNodeSwapper.ToNullTerminatedUtf8("恢復體力的藥水。");
        Assert.True(swapper.SwapUtf8("ItemDetail", node, "Item:4551", chineseUtf8, NodeFitMode.WrapMultiLine, maxWrapExtraHeight: 64));
        Assert.Equal(1, _resizeCalls);
        Assert.Equal((ushort)38, node->Height);

        swapper.RestoreAfterDraw("ItemDetail", addon);
        Assert.Equal("A potion.", ReadNodeText(node));
        Assert.Equal((ushort)24, node->Height);

        // Calling SwapUtf8 again with the same key while node holds restored English fast-paths ApplySwap.
        Assert.True(swapper.SwapUtf8("ItemDetail", node, "Item:4551", chineseUtf8, NodeFitMode.WrapMultiLine, maxWrapExtraHeight: 64));
        Assert.Equal("恢復體力的藥水。", ReadNodeText(node));
        Assert.Equal((ushort)38, node->Height);
        Assert.Equal(1, _resizeCalls);
    }

    [Fact]
    public void BindAddonAndDrawChecks_DropStaleStateWhenAddonIsRecreatedAtNewAddress()
    {
        var firstAddon = Alloc<AtkUnitBase>();
        var secondAddon = Alloc<AtkUnitBase>();
        var staleNode = AllocTextNode("Old Item", width: 100, height: 20);
        var swapper = CreateSwapper();

        Assert.False(swapper.BindAddon("ItemDetail", firstAddon));
        swapper.SwapText("ItemDetail", staleNode, "舊道具", NodeFitMode.GrowSingleLine);
        Assert.True(swapper.HasEntries("ItemDetail"));
        Assert.Equal("舊道具", ReadNodeText(staleNode));

        var setTextBeforeRecreation = _setTextCalls;

        // Addon recreated at a new address: SyncForDraw returns true and drops stale entries
        // WITHOUT touching staleNode.
        Assert.True(swapper.SyncForDraw("ItemDetail", secondAddon));
        Assert.False(swapper.HasEntries("ItemDetail"));
        Assert.True(swapper.IsDirty("ItemDetail"));
        Assert.Equal(setTextBeforeRecreation, _setTextCalls);
        Assert.Equal("舊道具", ReadNodeText(staleNode));

        // RestoreAfterDraw on recreated addon also drops safely without dereferencing old nodes.
        var thirdAddon = Alloc<AtkUnitBase>();
        var secondNode = AllocTextNode("Second Item", width: 100, height: 20);
        swapper.SwapText("ItemDetail", secondNode, "第二道具", NodeFitMode.GrowSingleLine);
        var setTextBeforeThird = _setTextCalls;

        swapper.RestoreAfterDraw("ItemDetail", thirdAddon);
        Assert.False(swapper.HasEntries("ItemDetail"));
        Assert.Equal(setTextBeforeThird, _setTextCalls);
        Assert.Equal("第二道具", ReadNodeText(secondNode));
    }

    [Fact]
    public void PruneToCollectedNodesAndPruneMissingNodes_RemoveRecycledNodePointers()
    {
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        var liveNode = AllocTextNode("Live Row", width: 120, height: 20);
        var recycledNode = AllocTextNode("Recycled Row", width: 120, height: 20);
        liveNode->AtkResNode.Type = NodeType.Text;
        recycledNode->AtkResNode.Type = NodeType.Text;

        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)liveNode;
        liveNode->AtkResNode.NextSiblingNode = (AtkResNode*)recycledNode;

        var swapper = CreateSwapper();
        swapper.BindAddon("TelepotTown", addon);

        var collected = swapper.CollectTextNodes(addon);
        Assert.Equal(2, collected.Count);

        swapper.SwapText("TelepotTown", liveNode, "現存項目", NodeFitMode.GrowSingleLine);
        swapper.SwapText("TelepotTown", recycledNode, "回收項目", NodeFitMode.GrowSingleLine);
        Assert.True(swapper.HasIntactSwap("TelepotTown", liveNode));
        Assert.True(swapper.HasIntactSwap("TelepotTown", recycledNode));

        // Simulate list scrolling recycling recycledNode out of the live tree.
        liveNode->AtkResNode.NextSiblingNode = null;
        var liveCollected = swapper.CollectTextNodes(addon);
        Assert.Single(liveCollected);

        var pruned = swapper.PruneToCollectedNodes("TelepotTown");
        Assert.Equal(1, pruned);
        Assert.True(swapper.HasIntactSwap("TelepotTown", liveNode));
        Assert.False(swapper.HasIntactSwap("TelepotTown", recycledNode));

        // RestoreAfterDraw touches ONLY liveNode and never touches recycledNode.
        var setTextBeforeRestore = _setTextCalls;
        swapper.RestoreAfterDraw("TelepotTown", addon);
        Assert.Equal(setTextBeforeRestore + 1, _setTextCalls);
        Assert.Equal("Live Row", ReadNodeText(liveNode));
        Assert.Equal("回收項目", ReadNodeText(recycledNode));

        // PruneMissingNodes with an empty live set removes the remaining tracked swap.
        Assert.Equal(1, swapper.PruneMissingNodes("TelepotTown", new HashSet<nint>()));
        Assert.False(swapper.HasEntries("TelepotTown"));
    }

    [Fact]
    public void CollectTextNodes_AndCollectTextNodesFrom_WalkPrevSiblingChainLikeLiveFfxivUld()
    {
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        var container = Alloc<AtkResNode>();
        var first = AllocTextNode("First", width: 100, height: 20);
        var second = AllocTextNode("Second", width: 100, height: 20);
        var third = AllocTextNode("Third", width: 100, height: 20);

        // Live FFXIV links Parent->ChildNode to the highest-id child and walks backwards via PrevSiblingNode.
        addon->RootNode = root;
        root->ChildNode = container;
        container->ParentNode = root;
        container->ChildNode = (AtkResNode*)third;
        third->AtkResNode.ParentNode = container;
        third->AtkResNode.PrevSiblingNode = (AtkResNode*)second;
        second->AtkResNode.ParentNode = container;
        second->AtkResNode.PrevSiblingNode = (AtkResNode*)first;
        first->AtkResNode.ParentNode = container;

        var swapper = CreateSwapper();
        var fromAddon = swapper.CollectTextNodes(addon);
        Assert.Equal(3, fromAddon.Count);
        Assert.Contains((nint)first, fromAddon);
        Assert.Contains((nint)second, fromAddon);
        Assert.Contains((nint)third, fromAddon);

        var fromContainer = swapper.CollectTextNodesFrom(container);
        Assert.Equal(3, fromContainer.Count);
        Assert.Contains((nint)first, fromContainer);
        Assert.Contains((nint)second, fromContainer);
        Assert.Contains((nint)third, fromContainer);
    }

    [Fact]
    public void RestoreSwap_RestoresNarrowedWidthWhenOriginalFlagsAlreadyHadEllipsisAndOverflowHidden()
    {
        var addon = Alloc<AtkUnitBase>();
        var parent = Alloc<AtkResNode>();
        parent->Width = 260;

        // Node already has Ellipsis | OverflowHidden in ULD (so FittedFlags == OriginalFlags).
        var node = AllocTextNode("Short", width: 200, height: 20, flags: TextFlags.Ellipsis | TextFlags.OverflowHidden);
        node->AtkResNode.ParentNode = parent;
        node->AtkResNode.X = 0f;

        var rightSibling = Alloc<AtkResNode>();
        rightSibling->ParentNode = parent;
        rightSibling->NodeFlags = NodeFlags.Visible;
        rightSibling->X = 128f;
        rightSibling->Y = 0f;
        rightSibling->Width = 40;
        rightSibling->Height = 20;
        node->AtkResNode.NextSiblingNode = rightSibling;

        var swapper = CreateSwapper();
        swapper.BindAddon("ContentsFinder", addon);
        swapper.SwapText("ContentsFinder", node, "中文", NodeFitMode.FitColumnEllipsis);
        Assert.Equal((ushort)120, node->Width);

        // Game reuses the node and overwrites NodeText with longer English text.
        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8("The Binding Coil of Bahamut"));
        Assert.True(swapper.SyncForDraw("ContentsFinder", addon));

        swapper.ClearAddon("ContentsFinder", addon);
        Assert.Equal((ushort)200, node->Width);
        Assert.Equal("The Binding Coil of Bahamut", ReadNodeText(node));
    }

    [Fact]
    public void SwapText_UsesCachedDefaultFlagsWhenComputingColumnMaxWidthOnReswap()
    {
        var addon = Alloc<AtkUnitBase>();
        var parent = Alloc<AtkResNode>();
        parent->Width = 240;

        var node = AllocTextNode("A", width: 40, height: 20, flags: TextFlags.AutoAdjustNodeSize);
        node->AtkResNode.ParentNode = parent;
        node->AtkResNode.X = 0f;

        var swapper = CreateSwapper();
        swapper.BindAddon("Journal", addon);

        // First swap strips AutoAdjustNodeSize from live node->TextFlags, caching original flags in Defaults.
        swapper.SwapText("Journal", node, "短名", NodeFitMode.FitColumnEllipsis);
        Assert.Equal(TextFlags.Ellipsis | TextFlags.OverflowHidden, node->TextFlags);

        // Direct re-swap with longer text must still use cached AutoAdjustNodeSize (budget = 232px), not clamp to 40px.
        swapper.SwapText("Journal", node, "這是一個比較長的任務標題", NodeFitMode.FitColumnEllipsis);
        Assert.True(node->Width > 40);
        Assert.Equal("這是一個比較長的任務標題", ReadNodeText(node));
    }

    [Fact]
    public void CollectComponentListRendererNodes_EnforcesAllocatedLengthBoundsAndSupportsAllListTypes()
    {
        var addon = Alloc<AtkUnitBase>();

        // 1. Unallocated list (AllocatedItemRendererListLength == 0, ListLength == 10, non-null invalid ptr): must NOT dereference.
        var unallocatedComp = Alloc<AtkComponentList>();
        var unallocatedInfo = Alloc<AtkUldComponentInfo>();
        unallocatedInfo->ComponentType = ComponentType.List;
        unallocatedComp->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)unallocatedInfo;
        unallocatedComp->AtkComponentBase.UldManager.ObjectCount = 1;
        unallocatedComp->ListLength = 10;
        unallocatedComp->AllocatedItemRendererListLength = 0;
        unallocatedComp->ItemRendererList = (AtkComponentList.ListItem*)0x1234;
        var unallocatedNode = Alloc<AtkComponentNode>();
        unallocatedNode->AtkResNode.Type = (NodeType)1001;
        unallocatedNode->Component = &unallocatedComp->AtkComponentBase;

        // 2. Valid TreeList with ListLength=5 but AllocatedItemRendererListLength=1: must read only index 0.
        var treeComp = Alloc<AtkComponentTreeList>();
        var treeInfo = Alloc<AtkUldComponentInfo>();
        treeInfo->ComponentType = ComponentType.TreeList;
        treeComp->AtkComponentList.AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)treeInfo;
        treeComp->AtkComponentList.AtkComponentBase.UldManager.ObjectCount = 1;
        var treeText = AllocTextNode("Tree Row 0", width: 120, height: 20);
        var treeRenderer = Alloc<AtkComponentListItemRenderer>();
        treeRenderer->ButtonTextNode = treeText;
        var treeItems = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed((nuint)sizeof(AtkComponentList.ListItem));
        _atk.Track((nint)treeItems);
        treeItems[0].AtkComponentListItemRenderer = treeRenderer;
        treeComp->AtkComponentList.ItemRendererList = treeItems;
        treeComp->AtkComponentList.ListLength = 5;
        treeComp->AtkComponentList.AllocatedItemRendererListLength = 1;
        var treeNode = Alloc<AtkComponentNode>();
        treeNode->AtkResNode.Type = (NodeType)1002;
        treeNode->Component = &treeComp->AtkComponentList.AtkComponentBase;

        // 3. DropDownList with inner List renderer text.
        var ddComp = Alloc<AtkComponentDropDownList>();
        var ddInfo = Alloc<AtkUldComponentInfo>();
        ddInfo->ComponentType = ComponentType.DropDownList;
        ddComp->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)ddInfo;
        ddComp->AtkComponentBase.UldManager.ObjectCount = 1;
        var ddList = Alloc<AtkComponentList>();
        var ddText = AllocTextNode("DropDown Row 0", width: 120, height: 20);
        var ddRenderer = Alloc<AtkComponentListItemRenderer>();
        ddRenderer->ButtonTextNode = ddText;
        var ddItems = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed((nuint)sizeof(AtkComponentList.ListItem));
        _atk.Track((nint)ddItems);
        ddItems[0].AtkComponentListItemRenderer = ddRenderer;
        ddList->ItemRendererList = ddItems;
        ddList->ListLength = 1;
        ddList->AllocatedItemRendererListLength = 1;
        ddComp->List = ddList;
        var ddNode = Alloc<AtkComponentNode>();
        ddNode->AtkResNode.Type = (NodeType)1003;
        ddNode->Component = &ddComp->AtkComponentBase;

        var nodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(3 * sizeof(AtkResNode*)));
        _atk.Track((nint)nodeList);
        nodeList[0] = (AtkResNode*)unallocatedNode;
        nodeList[1] = (AtkResNode*)treeNode;
        nodeList[2] = (AtkResNode*)ddNode;
        addon->UldManager.NodeList = nodeList;
        addon->UldManager.NodeListCount = 3;

        var swapper = CreateSwapper();
        var collected = swapper.CollectTextNodes(addon);
        var listOnly = new HashSet<nint>();
        swapper.CollectComponentListRendererNodes(addon, collected, listOnly);

        Assert.Contains((nint)treeText, collected);
        Assert.Contains((nint)ddText, collected);
        Assert.Equal(2, listOnly.Count);
    }

    [Fact]
    public void ComputeVisibleTextFingerprint_DetectsTextVisibilityAndParentContainerChanges()
    {
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->NodeFlags = NodeFlags.Visible;
        var tab = Alloc<AtkResNode>();
        tab->ParentNode = root;
        tab->NodeFlags = NodeFlags.Visible;
        var row = AllocTextNode("Heavy Swing", width: 120, height: 20);
        row->AtkResNode.ParentNode = tab;
        row->AtkResNode.NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;
        root->ChildNode = tab;
        tab->ChildNode = (AtkResNode*)row;

        var swapper = CreateSwapper();
        var fp1 = swapper.ComputeVisibleTextFingerprint(addon);
        Assert.Equal(fp1, swapper.ComputeVisibleTextFingerprint(addon));

        // Changing parent container visibility (tab switch) changes the fingerprint.
        tab->NodeFlags = 0;
        var fpTabHidden = swapper.ComputeVisibleTextFingerprint(addon);
        Assert.NotEqual(fp1, fpTabHidden);

        // Restoring tab and changing node text changes the fingerprint.
        tab->NodeFlags = NodeFlags.Visible;
        WriteRawNodeText(row, DrawNodeSwapper.ToNullTerminatedUtf8("Maim"));
        var fpTextChanged = swapper.ComputeVisibleTextFingerprint(addon);
        Assert.NotEqual(fp1, fpTextChanged);

        // Hiding the text node changes the fingerprint.
        row->AtkResNode.NodeFlags = 0;
        Assert.NotEqual(fpTextChanged, swapper.ComputeVisibleTextFingerprint(addon));
    }

    [Fact]
    public void SeStringNodeText_DecodesMacrosAndEncodesBinaryNewLines()
    {
        // ColorType + "Toto" + Hyphen + "Rak" + NewLine + "A" + NBSP + "B" + SoftHyphen + "C"
        byte[] raw =
        [
            0x02, 0x48, 0x02, 0x01, 0x03,
            (byte)'T', (byte)'o', (byte)'t', (byte)'o',
            0x02, 0x1F, 0x01, 0x03,
            (byte)'R', (byte)'a', (byte)'k',
            0x02, 0x10, 0x01, 0x03,
            (byte)'A',
            0x02, 0x1D, 0x01, 0x03,
            (byte)'B',
            0x02, 0x16, 0x01, 0x03,
            (byte)'C',
        ];

        Assert.True(SeStringNodeText.HasSeStringMacros(raw));
        Assert.Equal("Toto-Rak\nA BC", SeStringNodeText.DecodeSeStringPlainText(raw));

        // Plain UTF-8 NBSP (\u00A0) normalizes to ASCII space.
        var plainNbsp = Encoding.UTF8.GetBytes("Alpha\u00A0Beta");
        Assert.False(SeStringNodeText.HasSeStringMacros(plainNbsp));
        Assert.Equal("Alpha Beta", SeStringNodeText.DecodeSeStringPlainText(plainNbsp));

        // EncodeSeStringWithNewLines replaces \r\n and \n with binary 02 10 01 03 and null-terminates.
        var encoded = SeStringNodeText.EncodeSeStringWithNewLines("第一行\r\n第二行\n第三行");
        Assert.Equal(0, encoded[^1]);
        Assert.True(SeStringNodeText.HasSeStringMacros(encoded));
        Assert.Equal("第一行\n第二行\n第三行", SeStringNodeText.DecodeSeStringPlainText(encoded.AsSpan(0, encoded.Length - 1)));

        // EnsureSeStringNewLines encodes plain UTF-8 newlines but leaves existing binary SeStrings untouched.
        var plainMulti = DrawNodeSwapper.ToNullTerminatedUtf8("Line1\nLine2");
        var ensured = SeStringNodeText.EnsureSeStringNewLines(plainMulti);
        Assert.True(SeStringNodeText.HasSeStringMacros(ensured));
        Assert.Same(encoded, SeStringNodeText.EnsureSeStringNewLines(encoded));
    }

    [Fact]
    public void WrapMultiLine_UsesEnglishDrawHeightBudgetAndPreservesContainerOwnedHeight()
    {
        var addon = Alloc<AtkUnitBase>();
        var journalNode = AllocTextNode(
            "You have spoken with Alpha. Prepare yourself and enter Sigmascape V1.0.",
            width: 372,
            height: 22,
            fontSize: 14,
            lineSpacing: 20,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);

        _measureText = (_, utf8) =>
        {
            var text = Encoding.UTF8.GetString(utf8, 0, Math.Max(0, utf8.Length - 1));
            if (text.StartsWith("You have", StringComparison.Ordinal))
                return (372, 140);
            if (text.StartsWith("OVERFLOW", StringComparison.Ordinal))
                return (372, 180);
            return (372, 64);
        };

        var swapper = CreateSwapper();
        swapper.BindAddon("JournalDetail", addon);

        // 3-line Chinese (64px) fits within English draw height (140px) even with maxWrapExtraHeight = 0,
        // and leaves the container-owned stub Height (22px) untouched after TryFitWrap called ResizeNode.
        var chineseUtf8 = DrawNodeSwapper.ToNullTerminatedUtf8("和阿爾法進行了交談。\n\n※可以透過任務搜尋器參加。");
        Assert.True(swapper.SwapUtf8(
            "JournalDetail",
            journalNode,
            "Quest:68568",
            chineseUtf8,
            NodeFitMode.WrapMultiLine,
            maxWrapExtraHeight: 0,
            allowShrinkHeight: false));
        Assert.Equal((ushort)22, journalNode->Height);
        Assert.Equal((ushort)372, journalNode->Width);
        Assert.True(swapper.HasIntactSwap("JournalDetail", journalNode));
        Assert.False(swapper.SyncForDraw("JournalDetail", addon));

        swapper.RestoreAfterDraw("JournalDetail", addon);
        Assert.Equal("You have spoken with Alpha. Prepare yourself and enter Sigmascape V1.0.", ReadNodeText(journalNode));
        Assert.Equal((ushort)22, journalNode->Height);

        // Chinese exceeding the 140px English draw height budget still fails open and preserves stub height.
        var overflowUtf8 = DrawNodeSwapper.ToNullTerminatedUtf8("OVERFLOW");
        Assert.False(swapper.SwapUtf8(
            "JournalDetail",
            journalNode,
            "Quest:Overflow",
            overflowUtf8,
            NodeFitMode.WrapMultiLine,
            maxWrapExtraHeight: 0,
            allowShrinkHeight: false));
        Assert.Equal("You have spoken with Alpha. Prepare yourself and enter Sigmascape V1.0.", ReadNodeText(journalNode));
        Assert.Equal((ushort)22, journalNode->Height);

        // ActionDetail / ItemDetail (allowShrinkHeight: true) must still write fittedHeight for TooltipVerticalReflow.
        var tooltipNode = AllocTextNode(
            "You have a long tooltip description.",
            width: 300,
            height: 100,
            fontSize: 12,
            lineSpacing: 14,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        Assert.True(swapper.SwapUtf8(
            "ActionDetail",
            tooltipNode,
            "Action:9",
            chineseUtf8,
            NodeFitMode.WrapMultiLine,
            maxWrapExtraHeight: 32,
            allowShrinkHeight: true));
        Assert.Equal((ushort)64, tooltipNode->Height);
    }

    [Fact]
    public void WordWrapSetTextMutation_TracksAppliedBytesForSteadySyncRestoreAndReapply()
    {
        var addon = Alloc<AtkUnitBase>();
        const string originalEnglish = "You have spoken\rwith Alpha.\r\rDuty Finder.";
        var node = AllocTextNode(
            originalEnglish,
            width: 372,
            height: 22,
            fontSize: 14,
            lineSpacing: 20,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        var originalEnglishBytes = node->NodeText.AsSpan().ToArray();

        _measureText = static (_, utf8) => utf8.Length > 0 && utf8[0] == (byte)'Y'
            ? ((ushort)372, (ushort)120)
            : ((ushort)372, (ushort)64);

        var swapper = CreateWordWrapMutatingSwapper(wrapRunesPerLine: 16);
        swapper.BindAddon("JournalDetail", addon);

        // SeString-encoded Chinese with binary NewLine (02 10 01 03) x2 and a long first paragraph.
        var chineseInput = SeStringNodeText.EncodeSeStringWithNewLines(
            "和阿爾法進行了交談。做好充分的準備，前往西格瑪幻境！\n\n※可以透過任務搜尋器參加。");

        Assert.True(swapper.SwapUtf8(
            "JournalDetail",
            node,
            "Quest:68568",
            chineseInput,
            NodeFitMode.WrapMultiLine,
            maxWrapExtraHeight: 0,
            allowShrinkHeight: false));

        // Confirm mock SetText actually mutated NodeText (replaced 02 10 01 03 -> \r and inserted wrap \r).
        var appliedBytes = node->NodeText.AsSpan().ToArray();
        Assert.False(appliedBytes.AsSpan().SequenceEqual(chineseInput.AsSpan(0, chineseInput.Length - 1)));
        Assert.Contains((byte)'\r', appliedBytes);
        Assert.False(SeStringNodeText.HasSeStringMacros(appliedBytes));
        Assert.Equal((ushort)22, node->Height);
        Assert.True(swapper.HasIntactSwap("JournalDetail", node));

        var setTextAfterSwap = _setTextCalls;
        var resizeAfterSwap = _resizeCalls;

        // Steady-state SyncForDraw must recognize AppliedBytes: returns false with zero SetText/ResizeNode.
        Assert.False(swapper.SyncForDraw("JournalDetail", addon));
        Assert.Equal(setTextAfterSwap, _setTextCalls);
        Assert.Equal(resizeAfterSwap, _resizeCalls);

        // Fast-path SwapUtf8 with same key while node holds AppliedBytes also does zero SetText/ResizeNode.
        Assert.True(swapper.SwapUtf8(
            "JournalDetail",
            node,
            "Quest:68568",
            chineseInput,
            NodeFitMode.WrapMultiLine,
            maxWrapExtraHeight: 0,
            allowShrinkHeight: false));
        Assert.Equal(setTextAfterSwap, _setTextCalls);
        Assert.Equal(resizeAfterSwap, _resizeCalls);

        // RestoreAfterDraw restores the exact original English bytes.
        swapper.RestoreAfterDraw("JournalDetail", addon);
        Assert.True(node->NodeText.AsSpan().SequenceEqual(originalEnglishBytes));
        Assert.Equal((ushort)22, node->Height);
        Assert.Equal(setTextAfterSwap + 1, _setTextCalls);

        // ApplyForDraw re-applies cleanly without calling ResizeNode, producing identical AppliedBytes.
        Assert.False(swapper.ApplyForDraw("JournalDetail", addon));
        Assert.True(node->NodeText.AsSpan().SequenceEqual(appliedBytes));
        Assert.Equal(resizeAfterSwap, _resizeCalls);
        Assert.Equal(setTextAfterSwap + 2, _setTextCalls);

        // Following SyncForDraw stays a zero-work no-op.
        Assert.False(swapper.SyncForDraw("JournalDetail", addon));
        Assert.Equal(setTextAfterSwap + 2, _setTextCalls);
        Assert.Equal(resizeAfterSwap, _resizeCalls);
    }

    [Fact]
    public void RestoreSwap_RestoresHeightWhenGameOverwritesNode()
    {
        var addon = Alloc<AtkUnitBase>();
        var node = AllocTextNode(
            "Short English text.",
            width: 200,
            height: 40,
            fontSize: 12,
            lineSpacing: 14,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        _measureText = static (_, utf8) => utf8.Length > 0 && utf8[0] == (byte)'S'
            ? ((ushort)200, (ushort)40)
            : ((ushort)200, (ushort)68);

        var swapper = CreateSwapper();
        swapper.BindAddon("ItemDetail", addon);

        var chineseUtf8 = DrawNodeSwapper.ToNullTerminatedUtf8("比較長的中文道具說明文字。");
        Assert.True(swapper.SwapUtf8("ItemDetail", node, "Item:1", chineseUtf8, NodeFitMode.WrapMultiLine, maxWrapExtraHeight: 40));
        Assert.Equal((ushort)68, node->Height);

        // Game overwrites NodeText with new English without resetting Height (still 68 == FittedHeight).
        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8("Different English text."));
        Assert.True(swapper.SyncForDraw("ItemDetail", addon));

        swapper.ClearAddon("ItemDetail", addon);
        Assert.Equal((ushort)40, node->Height);
        Assert.Equal("Different English text.", ReadNodeText(node));

        // When the game already wrote its own new Height (!= FittedHeight), RestoreSwap leaves it untouched.
        var node2 = AllocTextNode(
            "Short English text.",
            width: 200,
            height: 40,
            fontSize: 12,
            lineSpacing: 14,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        Assert.True(swapper.SwapUtf8("ItemDetail", node2, "Item:2", chineseUtf8, NodeFitMode.WrapMultiLine, maxWrapExtraHeight: 40));
        Assert.Equal((ushort)68, node2->Height);
        WriteRawNodeText(node2, DrawNodeSwapper.ToNullTerminatedUtf8("Tall English text."));
        node2->Height = 92;
        swapper.ClearAddon("ItemDetail", addon);
        Assert.Equal((ushort)92, node2->Height);

        // Container-owned node where FontSize was shrunk: game overwrite must restore FontSize without
        // calling ResizeNode or clobbering the stub ULD Height (22px).
        var journalNode = AllocTextNode(
            "Short English text.",
            width: 372,
            height: 22,
            fontSize: 14,
            lineSpacing: 20,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        _measureText = (addr, utf8) =>
        {
            var current = (AtkTextNode*)addr;
            if (utf8.Length > 0 && utf8[0] == (byte)'S')
                return (372, 100);
            if (utf8.Length > 0 && utf8[0] == (byte)'N')
                return (372, 80);
            return current->FontSize >= 14 ? ((ushort)372, (ushort)120) : ((ushort)372, (ushort)90);
        };

        Assert.True(swapper.SwapUtf8(
            "JournalDetail",
            journalNode,
            "Quest:Shrink",
            chineseUtf8,
            NodeFitMode.WrapMultiLine,
            maxWrapExtraHeight: 0,
            allowShrinkHeight: false));
        Assert.True(journalNode->FontSize < 14);
        Assert.Equal((ushort)22, journalNode->Height);

        var resizeBeforeOverwriteRestore = _resizeCalls;
        WriteRawNodeText(journalNode, DrawNodeSwapper.ToNullTerminatedUtf8("Next quest English."));
        swapper.ClearAddon("JournalDetail", addon);
        Assert.Equal((byte)14, journalNode->FontSize);
        Assert.Equal((ushort)22, journalNode->Height);
        Assert.Equal(resizeBeforeOverwriteRestore, _resizeCalls);
    }

    [Fact]
    public void CollectTextNodesAndFingerprint_SkipEditableInputs_SkipsTextAndNumericInputSubtrees()
    {
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        var titleNode = AllocTextNode("Glamour Dresser", width: 180, height: 20);
        titleNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        titleNode->AtkResNode.ParentNode = root;

        var textInputComp = AllocComponentNode(ComponentType.TextInput, out var textInputChild, "search query");
        textInputComp->AtkResNode.ParentNode = root;

        var numericInputComp = AllocComponentNode(ComponentType.NumericInput, out var numericInputChild, "999");
        numericInputComp->AtkResNode.ParentNode = root;

        var buttonComp = AllocComponentNode(ComponentType.Button, out var buttonChild, "Search");
        buttonComp->AtkResNode.ParentNode = root;

        // Link as PrevSiblingNode chain (matching live FFXIV ULD layout).
        root->ChildNode = (AtkResNode*)buttonComp;
        buttonComp->AtkResNode.PrevSiblingNode = (AtkResNode*)numericInputComp;
        numericInputComp->AtkResNode.PrevSiblingNode = (AtkResNode*)textInputComp;
        textInputComp->AtkResNode.PrevSiblingNode = (AtkResNode*)titleNode;

        var swapper = CreateSwapper();

        // Default (skipEditableInputs: false) collects all 4 text nodes.
        var allNodes = swapper.CollectTextNodes(addon).ToList();
        Assert.Contains((nint)titleNode, allNodes);
        Assert.Contains((nint)textInputChild, allNodes);
        Assert.Contains((nint)numericInputChild, allNodes);
        Assert.Contains((nint)buttonChild, allNodes);
        Assert.Equal(4, allNodes.Count);

        // skipEditableInputs: true skips TextInput and NumericInput subtrees while keeping Button and normal nodes.
        var filteredNodes = swapper.CollectTextNodes(addon, skipEditableInputs: true).ToList();
        Assert.Contains((nint)titleNode, filteredNodes);
        Assert.Contains((nint)buttonChild, filteredNodes);
        Assert.DoesNotContain((nint)textInputChild, filteredNodes);
        Assert.DoesNotContain((nint)numericInputChild, filteredNodes);
        Assert.Equal(2, filteredNodes.Count);

        // ComputeVisibleTextFingerprint ignores live typing inside TextInput / NumericInput when skipEditableInputs: true.
        var fpSkipBefore = swapper.ComputeVisibleTextFingerprint(addon, skipEditableInputs: true);
        var fpIncludeBefore = swapper.ComputeVisibleTextFingerprint(addon, skipEditableInputs: false);

        WriteRawNodeText(textInputChild, DrawNodeSwapper.ToNullTerminatedUtf8("another search"));
        WriteRawNodeText(numericInputChild, DrawNodeSwapper.ToNullTerminatedUtf8("1234"));

        var fpSkipAfterInput = swapper.ComputeVisibleTextFingerprint(addon, skipEditableInputs: true);
        var fpIncludeAfterInput = swapper.ComputeVisibleTextFingerprint(addon, skipEditableInputs: false);
        Assert.Equal(fpSkipBefore, fpSkipAfterInput);
        Assert.NotEqual(fpIncludeBefore, fpIncludeAfterInput);

        // Changing a normal non-input text node still updates the fingerprint.
        WriteRawNodeText(titleNode, DrawNodeSwapper.ToNullTerminatedUtf8("Armoire"));
        var fpSkipAfterTitle = swapper.ComputeVisibleTextFingerprint(addon, skipEditableInputs: true);
        Assert.NotEqual(fpSkipBefore, fpSkipAfterTitle);
    }

    [Fact]
    public void FitColumnEllipsis_SetsWidthBeforeEllipsisSetText_ForExplicitAndAutoAdjustBranches()
    {
        var addon = Alloc<AtkUnitBase>();

        // Simulate FFXIV AtkTextNode::SetText with Ellipsis: if TextFlags.Ellipsis is set,
        // truncate text whenever it exceeds node->Width (at 10 px per rune).
        var observedSetTextWidths = new List<(ushort Width, TextFlags Flags)>();
        var ops = new DrawNodeOperations(
            (n, utf8) =>
            {
                _setTextCalls++;
                observedSetTextWidths.Add((n->Width, n->TextFlags));
                var text = Encoding.UTF8.GetString(utf8, 0, Math.Max(0, utf8.Length - 1));
                if ((n->TextFlags & TextFlags.Ellipsis) != 0 && text.Length * 10 > n->Width)
                {
                    var maxChars = Math.Max(1, n->Width / 10 - 1);
                    text = text[..Math.Min(text.Length, maxChars)] + "…";
                    WriteRawNodeText(n, DrawNodeSwapper.ToNullTerminatedUtf8(text));
                    return;
                }

                WriteRawNodeText(n, utf8);
            },
            ResizeNode,
            (AtkTextNode* n, out ushort w, out ushort h) =>
            {
                _measureCalls++;
                var text = ReadNodeText(n);
                w = (ushort)(text.Length * 10);
                h = 20;
            },
            static (_, text) => ((ushort)(text.Length * 10), 20));
        var swapper = new DrawNodeSwapper(ops);
        swapper.BindAddon("Shop", addon);

        // 1. Explicit fit width wider than originalWidth: Width must be widened BEFORE Ellipsis + SetText.
        var explicitNode = AllocTextNode("Short", width: 60, height: 20, flags: TextFlags.WordWrap | TextFlags.Ellipsis);
        swapper.SwapUtf8(
            "Shop",
            explicitNode,
            "十個字元的中文品名啊",
            DrawNodeSwapper.ToNullTerminatedUtf8("十個字元的中文品名啊"),
            NodeFitMode.FitColumnEllipsis,
            explicitFitWidth: 160);

        Assert.Equal((ushort)160, explicitNode->Width);
        Assert.Equal("十個字元的中文品名啊", ReadNodeText(explicitNode));
        Assert.Equal((ushort)160, observedSetTextWidths[0].Width);
        Assert.True((observedSetTextWidths[0].Flags & TextFlags.Ellipsis) != 0);

        // 2. AutoAdjustNodeSize branch: must clear Ellipsis/WordWrap before measurement SetText,
        //    grow Width up to parent budget (200 - 8 = 192px), and never falsely truncate text that fits.
        observedSetTextWidths.Clear();
        var container = Alloc<AtkResNode>();
        container->Width = 200;
        var autoNode = AllocTextNode("Hi", width: 40, height: 20, flags: TextFlags.AutoAdjustNodeSize | TextFlags.WordWrap | TextFlags.Ellipsis);
        autoNode->AtkResNode.ParentNode = container;
        swapper.SwapUtf8(
            "Shop",
            autoNode,
            "八個字元的中文名",
            DrawNodeSwapper.ToNullTerminatedUtf8("八個字元的中文名"),
            NodeFitMode.FitColumnEllipsis);

        // First SetText (for measure) must have Ellipsis and WordWrap cleared.
        Assert.Equal(TextFlags.None, observedSetTextWidths[0].Flags & (TextFlags.Ellipsis | TextFlags.WordWrap | TextFlags.OverflowHidden | TextFlags.MultiLine));
        Assert.Equal("八個字元的中文名", ReadNodeText(autoNode));
        Assert.Equal((ushort)80, autoNode->Width);

        // 3. AutoAdjustNodeSize branch when text exceeds parent budget (192px):
        //    re-applies Ellipsis AFTER widening Width to fittedWidth so truncation uses fittedWidth, not 40.
        observedSetTextWidths.Clear();
        var autoOverflowNode = AllocTextNode("Hi", width: 40, height: 20, flags: TextFlags.AutoAdjustNodeSize | TextFlags.Ellipsis);
        autoOverflowNode->AtkResNode.ParentNode = container;
        var longText = "這是一段非常長超過一百八十像素寬度的中文道具名稱文字內容";
        swapper.SwapUtf8(
            "Shop",
            autoOverflowNode,
            longText,
            DrawNodeSwapper.ToNullTerminatedUtf8(longText),
            NodeFitMode.FitColumnEllipsis);

        Assert.Equal(2, observedSetTextWidths.Count);
        Assert.Equal(TextFlags.None, observedSetTextWidths[0].Flags & TextFlags.Ellipsis);
        Assert.Equal((ushort)192, observedSetTextWidths[1].Width);
        Assert.True((observedSetTextWidths[1].Flags & TextFlags.Ellipsis) != 0);
        Assert.EndsWith("…", ReadNodeText(autoOverflowNode));
        Assert.True(ReadNodeText(autoOverflowNode).Length >= 18);
    }

    [Fact]
    public void NullAddonAndNonTextNodeGuards_NeverDereferenceStaleOrRecycledPointers()
    {
        var addon = Alloc<AtkUnitBase>();
        var node = AllocTextNode("Original", width: 120, height: 20);
        var swapper = CreateSwapper();
        swapper.BindAddon("Shop", addon);

        swapper.SwapText("Shop", node, "中文", NodeFitMode.GrowSingleLine);
        var setCallsAfterSwap = _setTextCalls;

        // Passing null addon to SyncForDraw / RestoreAfterDraw must fail safe without dereferencing.
        Assert.False(swapper.SyncForDraw("Shop", null));
        swapper.RestoreAfterDraw("Shop", null);
        Assert.Equal(setCallsAfterSwap, _setTextCalls);
        Assert.Equal("中文", ReadNodeText(node));

        // Passing null addon to ClearAddon drops entries and marks dirty without touching the node.
        swapper.ClearAddon("Shop", null);
        Assert.Equal(setCallsAfterSwap, _setTextCalls);
        Assert.False(swapper.HasEntries("Shop"));
        Assert.True(swapper.IsDirty("Shop"));
        Assert.Equal("中文", ReadNodeText(node));

        // Re-swap, then mutate the node's Type away from NodeType.Text (simulating a recycled node).
        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8("Original"));
        swapper.BindAddon("Shop", addon);
        swapper.SwapText("Shop", node, "中文", NodeFitMode.GrowSingleLine);
        setCallsAfterSwap = _setTextCalls;

        node->AtkResNode.Type = NodeType.Image;
        Assert.False(swapper.HasIntactSwap("Shop", node));
        Assert.True(swapper.SyncForDraw("Shop", addon));
        swapper.RestoreAfterDraw("Shop", addon);
        Assert.Equal(setCallsAfterSwap, _setTextCalls);
    }

    [Fact]
    public void RestoreSwapAndWrapFallback_ClearsWordWrapAndEllipsisWhenRestoringAlreadyWrappedOriginalText()
    {
        const string wrappedOriginal =
            "Using a glamour prism on the selected item and \rplacing it into the glamour dresser.";
        const TextFlags initialFlags = TextFlags.MultiLine | TextFlags.WordWrap | TextFlags.Ellipsis;

        var addon = Alloc<AtkUnitBase>();
        var node = AllocTextNode(wrappedOriginal, width: 460, height: 150, fontSize: 12, lineSpacing: 14, flags: initialFlags);

        var restoreCalls = new List<TextFlags>();
        var simulateOverflow = false;
        var ops = new DrawNodeOperations(
            (n, utf8) =>
            {
                _setTextCalls++;
                var raw = Encoding.UTF8.GetString(utf8, 0, Math.Max(0, utf8.Length - 1));
                if (string.Equals(raw, wrappedOriginal, StringComparison.Ordinal))
                    restoreCalls.Add(n->TextFlags);

                var normalized = raw.Replace('\n', '\r');
                if ((n->TextFlags & TextFlags.WordWrap) != 0)
                {
                    var maxPerLine = Math.Max(1, n->Width / 10);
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

                if ((n->TextFlags & TextFlags.Ellipsis) != 0)
                    normalized += "…";

                WriteRawNodeText(n, DrawNodeSwapper.ToNullTerminatedUtf8(normalized));
            },
            n =>
            {
                _resizeCalls++;
                n->Height = simulateOverflow ? (ushort)400 : (ushort)120;
            },
            (AtkTextNode* _, out ushort w, out ushort h) =>
            {
                _measureCalls++;
                w = 460;
                h = 150;
            },
            static (_, text) => ((ushort)(text.Length * 8), 20));

        var swapper = new DrawNodeSwapper(ops);
        swapper.BindAddon("SelectYesno", addon);

        // 1. RestoreAfterDraw path on an already-wrapped WordWrap | Ellipsis node.
        var chineseUtf8 = DrawNodeSwapper.ToNullTerminatedUtf8("確定要使用幻象稜晶\n將所選道具化為幻影嗎？");
        Assert.True(swapper.SwapUtf8("SelectYesno", node, "GlamourPrompt", chineseUtf8, NodeFitMode.WrapMultiLine, maxWrapExtraHeight: 0));
        for (var frame = 0; frame < 3; frame++)
        {
            swapper.RestoreAfterDraw("SelectYesno", addon);
            Assert.Equal(wrappedOriginal, ReadNodeText(node));
            Assert.DoesNotContain("\r\r", ReadNodeText(node), StringComparison.Ordinal);
            Assert.DoesNotContain("…", ReadNodeText(node), StringComparison.Ordinal);
            Assert.Equal(initialFlags, node->TextFlags);
            Assert.Equal((ushort)460, node->Width);
            Assert.Equal((ushort)150, node->Height);
            Assert.Equal(TextFlags.MultiLine, restoreCalls[^1]);

            Assert.False(swapper.ApplyForDraw("SelectYesno", addon));
        }

        // 2. WrapMultiLine overflow fallback path restores original bytes without re-wrapping or truncating.
        var fallbackNode = AllocTextNode(wrappedOriginal, width: 460, height: 150, fontSize: 12, lineSpacing: 14, flags: initialFlags);
        simulateOverflow = true;
        restoreCalls.Clear();
        Assert.False(swapper.SwapUtf8("SelectYesno", fallbackNode, "OverflowPrompt", chineseUtf8, NodeFitMode.WrapMultiLine, maxWrapExtraHeight: 0));
        Assert.Equal(wrappedOriginal, ReadNodeText(fallbackNode));
        Assert.DoesNotContain("\r\r", ReadNodeText(fallbackNode), StringComparison.Ordinal);
        Assert.DoesNotContain("…", ReadNodeText(fallbackNode), StringComparison.Ordinal);
        Assert.Equal(initialFlags, fallbackNode->TextFlags);
        Assert.Equal((ushort)460, fallbackNode->Width);
        Assert.Equal((ushort)150, fallbackNode->Height);
        Assert.Equal(TextFlags.MultiLine, restoreCalls[^1]);
    }

    [Fact]
    public void RestoreOriginalTextWithoutRewrap_RestoresFlagsAndDimensionsWhenSetTextThrows()
    {
        const TextFlags initialFlags = TextFlags.MultiLine | TextFlags.WordWrap | TextFlags.Ellipsis;
        var byteNode = AllocTextNode("Original", width: 460, height: 150, flags: initialFlags);
        byteNode->Width = 300;
        byteNode->Height = 90;

        TextFlags byteSeenFlags = default;
        Assert.Throws<InvalidOperationException>(() =>
            DrawNodeSwapper.RestoreOriginalTextWithoutRewrap(
                byteNode,
                DrawNodeSwapper.ToNullTerminatedUtf8("Original"),
                initialFlags,
                originalWidth: 460,
                originalHeight: 150,
                (n, _) =>
                {
                    byteSeenFlags = n->TextFlags;
                    throw new InvalidOperationException("boom");
                }));

        Assert.Equal(TextFlags.MultiLine, byteSeenFlags);
        Assert.Equal(initialFlags, byteNode->TextFlags);
        Assert.Equal((ushort)460, byteNode->Width);
        Assert.Equal((ushort)150, byteNode->Height);

        var stringNode = AllocTextNode("Original", width: 460, height: 150, flags: initialFlags);
        stringNode->Width = 300;
        stringNode->Height = 90;

        TextFlags stringSeenFlags = default;
        Assert.Throws<InvalidOperationException>(() =>
            DrawNodeSwapper.RestoreOriginalTextWithoutRewrap(
                stringNode,
                "Original",
                initialFlags,
                originalWidth: 460,
                originalHeight: 150,
                (n, _) =>
                {
                    stringSeenFlags = n->TextFlags;
                    throw new InvalidOperationException("boom");
                }));

        Assert.Equal(TextFlags.MultiLine, stringSeenFlags);
        Assert.Equal(initialFlags, stringNode->TextFlags);
        Assert.Equal((ushort)460, stringNode->Width);
        Assert.Equal((ushort)150, stringNode->Height);
    }

    [Fact]
    public void SwapUtf8_WhenNodeTextBecomesEmpty_EvictsExistingSwap()
    {
        var addon = Alloc<AtkUnitBase>();
        var node = AllocTextNode("Original", width: 120, height: 20);
        var swapper = CreateSwapper();
        swapper.BindAddon("Shop", addon);

        Assert.True(swapper.SwapText("Shop", node, "中文", NodeFitMode.GrowSingleLine));
        Assert.True(swapper.HasEntries("Shop"));

        WriteRawNodeText(node, [0]);
        Assert.False(swapper.SwapUtf8("Shop", node, "中文", DrawNodeSwapper.ToNullTerminatedUtf8("中文"), NodeFitMode.GrowSingleLine));
        Assert.False(swapper.HasEntries("Shop"));
    }

    [Fact]
    public void SwapFittedPreserveLayout_And_SwapText_ResetStyleDefaultsBeforeMeasuring()
    {
        var addon = Alloc<AtkUnitBase>();
        var node = AllocTextNode("Item A", width: 120, height: 20, fontSize: 12, lineSpacing: 14, flags: TextFlags.None);
        var observedFontSizes = new List<byte>();
        var swapper = new DrawNodeSwapper(new DrawNodeOperations(
            SetNodeText,
            ResizeNode,
            MeasureNode,
            (n, text) =>
            {
                observedFontSizes.Add(((AtkTextNode*)n)->FontSize);
                return ((ushort)(text.Length * 8), 20);
            }));

        swapper.BindAddon("Shop", addon);
        Assert.True(swapper.SwapText("Shop", node, "長道具名稱測試一", NodeFitMode.GrowSingleLine));

        // Simulate a reused node whose FontSize/LineSpacing were shrunk by an earlier wrap swap.
        node->FontSize = 9;
        node->LineSpacing = 10;
        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8("Item B"));
        observedFontSizes.Clear();

        Assert.True(swapper.SwapFittedPreserveLayout("Shop", node, "長道具名稱測試二"));
        Assert.Equal((byte)12, node->FontSize);
        Assert.Equal((byte)14, node->LineSpacing);
        Assert.NotEmpty(observedFontSizes);
        Assert.All(observedFontSizes, fs => Assert.Equal((byte)12, fs));
    }

    [Fact]
    public void SwapText_RepeatCallSkipsMeasureAndDoesNotRatchetWidth()
    {
        var addon = Alloc<AtkUnitBase>();
        var container = Alloc<AtkResNode>();
        container->Width = 240;
        var node = AllocTextNode("Original", width: 100, height: 20, flags: TextFlags.AutoAdjustNodeSize);
        node->AtkResNode.ParentNode = container;
        var measureTextCalls = 0;
        var swapper = new DrawNodeSwapper(new DrawNodeOperations(
            SetNodeText,
            ResizeNode,
            MeasureNode,
            (_, text) =>
            {
                measureTextCalls++;
                return ((ushort)(text.Length * 12), 20);
            }));

        swapper.BindAddon("Shop", addon);
        Assert.True(swapper.SwapText("Shop", node, "這是一段較長的道具名稱", NodeFitMode.FitColumnEllipsis));
        var firstWidth = node->Width;
        var firstCalls = measureTextCalls;
        Assert.True(firstCalls > 0);

        // Repeat swap with same display key skips MeasureText and keeps width stable.
        Assert.True(swapper.SwapText("Shop", node, "這是一段較長的道具名稱", NodeFitMode.FitColumnEllipsis));
        Assert.Equal(firstCalls, measureTextCalls);
        Assert.Equal(firstWidth, node->Width);

        // Updating with a different display key uses OriginalWidth (100), not the widened firstWidth.
        Assert.True(swapper.SwapText("Shop", node, "短名", NodeFitMode.FitColumnEllipsis));
        Assert.Equal((ushort)100, node->Width);
    }

    [Fact]
    public void ComputeVisibleTextFingerprint_DoesNotClobberCollectedNodesScratch()
    {
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->NodeFlags = NodeFlags.Visible;
        var n1 = AllocTextNode("First", width: 100, height: 20);
        n1->AtkResNode.ParentNode = root;
        n1->AtkResNode.NodeFlags = NodeFlags.Visible;
        root->ChildNode = (AtkResNode*)n1;
        addon->RootNode = root;

        var swapper = CreateSwapper();
        var collected = swapper.CollectTextNodes(addon);
        Assert.Single(collected);

        var fp = swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
        Assert.NotEqual(AtkHash.OffsetBasis, fp);
        Assert.Single(collected);
        Assert.Equal((nint)n1, collected[0]);
    }

    [Fact]
    public void ShouldRetryEmptyScan_CapsRetriesAndSettlesEmpty()
    {
        var addon = Alloc<AtkUnitBase>();
        var swapper = CreateSwapper();
        swapper.BindAddon("EmptyAddon", addon);

        for (var i = 0; i < DrawNodeSwapper.MaxEmptyScanRetries; i++)
        {
            Assert.True(swapper.ShouldRetryEmptyScan("EmptyAddon", minIntervalMs: 0));
            swapper.MarkScanned("EmptyAddon", clearDirty: true);
        }

        Assert.False(swapper.ShouldRetryEmptyScan("EmptyAddon", minIntervalMs: 0));

        // Explicit settledEmpty settles immediately on the first scan.
        swapper.BindAddon("SettledAddon", addon);
        swapper.MarkScanned("SettledAddon", clearDirty: true, settledEmpty: true);
        Assert.False(swapper.ShouldRetryEmptyScan("SettledAddon", minIntervalMs: 0));

        // MarkDirty resets the retry state so a real update scans again.
        swapper.MarkDirty("SettledAddon");
        Assert.True(swapper.ShouldRetryEmptyScan("SettledAddon", minIntervalMs: 0));
    }

    [Fact]
    public void NeedsRescan_ReturnsChangedByGameAndCallsSetTextOnce()
    {
        var addon = Alloc<AtkUnitBase>();
        var node = AllocTextNode("English A", width: 120, height: 20);
        var swapper = CreateSwapper();
        swapper.BindAddon("Shop", addon);

        Assert.True(swapper.NeedsRescan("Shop", addon, forceDirty: false, out var changedInitial, retryEmptyMs: 250));
        Assert.False(changedInitial);

        Assert.True(swapper.SwapText("Shop", node, "中文甲", NodeFitMode.GrowSingleLine));
        swapper.MarkScanned("Shop", clearDirty: true);
        var setCallsAfterInitial = _setTextCalls;

        // Clean steady-state frame: NeedsRescan returns false and performs 0 SetText calls.
        Assert.False(swapper.NeedsRescan("Shop", addon, forceDirty: false, out var changedClean, retryEmptyMs: 250));
        Assert.False(changedClean);
        Assert.Equal(setCallsAfterInitial, _setTextCalls);

        // Simulate FFXIV overwriting the node with new English text.
        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8("English B"));
        Assert.True(swapper.NeedsRescan("Shop", addon, forceDirty: false, out var changedByGame, retryEmptyMs: 250));
        Assert.True(changedByGame);

        swapper.ClearSwapsForRescan("Shop", addon);
        Assert.Equal(setCallsAfterInitial, _setTextCalls);
        Assert.True(swapper.SwapText("Shop", node, "中文乙", NodeFitMode.GrowSingleLine));
        Assert.Equal(setCallsAfterInitial + 1, _setTextCalls);
    }

    private AtkComponentNode* AllocComponentNode(ComponentType componentType, out AtkTextNode* childTextNode, string childText)
    {
        var compNode = Alloc<AtkComponentNode>();
        compNode->AtkResNode.Type = (NodeType)1001;
        compNode->AtkResNode.NodeFlags = NodeFlags.Visible;

        var component = Alloc<AtkComponentBase>();
        var uldData = Alloc<AtkUldComponentDataBase>();
        var compInfo = Alloc<AtkUldComponentInfo>();
        compInfo->ComponentType = componentType;
        component->UldManager.Objects = (AtkUldObjectInfo*)compInfo;
        component->UldManager.ObjectCount = 1;
        component->UldManager.ComponentData = uldData;

        var child = AllocTextNode(childText, width: 120, height: 20);
        child->AtkResNode.NodeFlags = NodeFlags.Visible;
        component->UldManager.RootNode = (AtkResNode*)child;

        var nodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)sizeof(AtkResNode*));
        _atk.Track((nint)nodeList);
        nodeList[0] = (AtkResNode*)child;
        component->UldManager.NodeList = nodeList;
        component->UldManager.NodeListCount = 1;

        compNode->Component = component;
        childTextNode = child;
        return compNode;
    }

    private DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            SetNodeText,
            ResizeNode,
            MeasureNode,
            static (_, text) => ((ushort)(text.Length * 8), 20)));

    private DrawNodeSwapper CreateWordWrapMutatingSwapper(int wrapRunesPerLine)
        => new(new DrawNodeOperations(
            (node, utf8) => SetNodeTextWithWordWrap(node, utf8, wrapRunesPerLine),
            ResizeNode,
            MeasureNode,
            static (_, text) => ((ushort)(text.Length * 8), 20)));

    private void SetNodeTextWithWordWrap(AtkTextNode* node, byte[] utf8NullTerminated, int wrapRunesPerLine)
    {
        _setTextCalls++;
        if ((node->TextFlags & TextFlags.WordWrap) == 0)
        {
            WriteRawNodeText(node, utf8NullTerminated);
            return;
        }

        // Simulate FFXIV AtkTextNode::SetText on WordWrap nodes: convert 02 10 01 03 (NewLine)
        // and \n into \r, then insert \r at wrap boundaries (leaving lines that already fit alone).
        var raw = utf8NullTerminated.AsSpan(0, Math.Max(0, utf8NullTerminated.Length - 1));
        var normalized = new List<byte>(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (i + 3 < raw.Length && raw[i] == 0x02 && raw[i + 1] == 0x10 && raw[i + 2] == 0x01 && raw[i + 3] == 0x03)
            {
                normalized.Add((byte)'\r');
                i += 3;
            }
            else if (raw[i] == (byte)'\n')
            {
                normalized.Add((byte)'\r');
            }
            else
            {
                normalized.Add(raw[i]);
            }
        }

        var decoded = Encoding.UTF8.GetString(normalized.ToArray());
        var sb = new StringBuilder(decoded.Length + 8);
        var lineLen = 0;
        var effectiveWrap = Math.Max(1, wrapRunesPerLine * Math.Max(1, (int)node->Width) / 372);
        foreach (var ch in decoded)
        {
            if (ch == '\r')
            {
                sb.Append('\r');
                lineLen = 0;
                continue;
            }

            if (lineLen >= effectiveWrap)
            {
                sb.Append('\r');
                lineLen = 0;
            }

            sb.Append(ch);
            lineLen++;
        }

        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(sb.ToString()));
    }

    private void SetNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
    {
        _setTextCalls++;
        WriteRawNodeText(node, utf8NullTerminated);
    }

    private void ResizeNode(AtkTextNode* node)
    {
        _resizeCalls++;
        var address = (nint)node;
        var buf = _atk.NodeBuffers.GetValueOrDefault(address) ?? [0];
        var (w, h) = _measureText(address, buf);
        node->Width = w;
        node->Height = h;
    }

    private void MeasureNode(AtkTextNode* node, out ushort width, out ushort height)
    {
        _measureCalls++;
        var address = (nint)node;
        var buf = _atk.NodeBuffers.GetValueOrDefault(address) ?? [0];
        (width, height) = _measureText(address, buf);
    }

    private AtkTextNode* AllocTextNode(
        string initialText,
        ushort width,
        ushort height,
        byte fontSize = 12,
        byte lineSpacing = 14,
        TextFlags flags = TextFlags.None)
    {
        var node = Alloc<AtkTextNode>();
        node->AtkResNode.Type = NodeType.Text;
        node->Width = width;
        node->Height = height;
        node->FontSize = fontSize;
        node->LineSpacing = lineSpacing;
        node->TextFlags = flags;
        WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(initialText));
        return node;
    }

    private void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
        => _atk.WriteRawNodeText(node, utf8NullTerminated);

    private static string ReadNodeText(AtkTextNode* node)
        => AtkNodeFixture.ReadNodeText(node);

    private T* Alloc<T>() where T : unmanaged => _atk.Alloc<T>();
}
