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
    private readonly List<nint> _allocations = [];
    private readonly Dictionary<nint, byte[]> _nodeBuffers = [];
    private int _setTextCalls;
    private int _resizeCalls;
    private int _measureCalls;
    private Func<nint, byte[], (ushort Width, ushort Height)> _measureText =
        static (_, utf8) => ((ushort)(Math.Max(1, utf8.Length - 1) * 8), 20);

    public void Dispose()
    {
        foreach (var ptr in _allocations)
            NativeMemory.Free((void*)ptr);
        _allocations.Clear();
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
        _measureText = static (_, _) => (200, 38);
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
        _allocations.Add((nint)treeItems);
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
        _allocations.Add((nint)ddItems);
        ddItems[0].AtkComponentListItemRenderer = ddRenderer;
        ddList->ItemRendererList = ddItems;
        ddList->ListLength = 1;
        ddList->AllocatedItemRendererListLength = 1;
        ddComp->List = ddList;
        var ddNode = Alloc<AtkComponentNode>();
        ddNode->AtkResNode.Type = (NodeType)1003;
        ddNode->Component = &ddComp->AtkComponentBase;

        var nodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(3 * sizeof(AtkResNode*)));
        _allocations.Add((nint)nodeList);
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

    private DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            SetNodeText,
            ResizeNode,
            MeasureNode,
            static (_, text) => ((ushort)(text.Length * 8), 20)));

    private void SetNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
    {
        _setTextCalls++;
        WriteRawNodeText(node, utf8NullTerminated);
    }

    private void ResizeNode(AtkTextNode* node)
    {
        _resizeCalls++;
        var address = (nint)node;
        var buf = _nodeBuffers.GetValueOrDefault(address) ?? [0];
        var (w, h) = _measureText(address, buf);
        node->Width = w;
        node->Height = h;
    }

    private void MeasureNode(AtkTextNode* node, out ushort width, out ushort height)
    {
        _measureCalls++;
        var address = (nint)node;
        var buf = _nodeBuffers.GetValueOrDefault(address) ?? [0];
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
    {
        var copy = new byte[utf8NullTerminated.Length];
        Buffer.BlockCopy(utf8NullTerminated, 0, copy, 0, utf8NullTerminated.Length);
        var ptr = (byte*)NativeMemory.Alloc((nuint)copy.Length);
        _allocations.Add((nint)ptr);
        Marshal.Copy(copy, 0, (nint)ptr, copy.Length);

        node->NodeText.StringPtr = ptr;
        node->NodeText.BufSize = copy.Length;
        node->NodeText.BufUsed = copy.Length;
        node->NodeText.StringLength = copy.Length - 1;
        node->NodeText.IsEmpty = copy.Length <= 1;
        _nodeBuffers[(nint)node] = copy;
    }

    private static string ReadNodeText(AtkTextNode* node)
        => Encoding.UTF8.GetString(node->NodeText.AsSpan());

    private T* Alloc<T>() where T : unmanaged
    {
        var ptr = (T*)NativeMemory.AllocZeroed((nuint)sizeof(T));
        _allocations.Add((nint)ptr);
        return ptr;
    }
}
