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

    private DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            SetNodeText,
            ResizeNode,
            MeasureNode));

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
