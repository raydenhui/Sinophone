using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Sinophone.Display;
using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// Allocated-ATK tests for <see cref="NativeTextWriter"/> verifying post-<c>SetText</c>
/// <c>AppliedUtf8</c> tracking under <c>WordWrap</c>/<c>\n -&gt; \r</c> mutations, style/wrap-flag
/// ordering before <c>SetText</c> in <c>Reapply</c>, <c>Blank</c> tracking, and <c>ForgetAddon</c>
/// use-after-free prevention.
/// </summary>
public sealed unsafe class NativeTextWriterTests : IDisposable
{
    private readonly List<nint> _allocations = [];
    private readonly Dictionary<nint, byte[]> _nodeBuffers = [];

    public void Dispose()
    {
        foreach (var ptr in _allocations)
            NativeMemory.Free((void*)ptr);
        _allocations.Clear();
    }

    [Fact]
    public void WriteReapplyAndRestore_TrackPostSetTextAppliedUtf8AndApplyFlagsBeforeSetText()
    {
        var talkNode = AllocTextNode("Hello, adventurer.", width: 400, height: 60, fontSize: 16, lineSpacing: 22, flags: TextFlags.None);
        var setTextCalls = 0;
        var seenFlagsOnSetText = new List<TextFlags>();
        var seenFontSizeOnSetText = new List<byte>();

        void SetTextMutating(AtkTextNode* node, string text)
        {
            setTextCalls++;
            seenFlagsOnSetText.Add(node->TextFlags);
            seenFontSizeOnSetText.Add(node->FontSize);

            // Simulate FFXIV AtkTextNode::SetText rewriting \n to \r and wrapping when WordWrap is set.
            var mutated = text.Replace('\n', '\r');
            if ((node->TextFlags & TextFlags.WordWrap) != 0 && mutated.Length > 10)
                mutated = mutated[..10] + "\r" + mutated[10..];
            WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(mutated));
        }

        void ResizeNode(AtkTextNode* node)
        {
            var text = ReadNodeText(node);
            var lines = text.Count(static c => c is '\r' or '\n') + 1;
            node->Height = (ushort)(lines * Math.Max((byte)10, node->FontSize) * 2);
        }

        var writer = new NativeTextWriter(
            new Configuration(),
            new FakePluginLog(),
            SetTextMutating,
            ResizeNode,
            (addon, id) => addon == "Talk" && id == NativeTextWriter.TalkTextNodeId ? talkNode : null,
            _ => 56);

        // WriteFitted writes multi-line Chinese text and shrinks font size to fit 56px;
        // AppliedUtf8 must stay synchronized with post-SetText \r bytes.
        Assert.True(writer.WriteFitted("Talk", NativeTextWriter.TalkTextNodeId, "你好，冒險者！\n歡迎來到艾歐澤亞。"));
        Assert.Equal(1, setTextCalls);
        Assert.Contains("\r", ReadNodeText(talkNode));
        Assert.True(writer.IsStillOurs("Talk", NativeTextWriter.TalkTextNodeId));
        var fittedFontSize = talkNode->FontSize;
        Assert.True(fittedFontSize < 16);
        var callsAfterFit = setTextCalls;

        // Steady-state Reapply must see AppliedUtf8 matches NodeText and do ZERO SetText calls.
        writer.Reapply("Talk", NativeTextWriter.TalkTextNodeId);
        Assert.Equal(callsAfterFit, setTextCalls);

        // Game overwrites node with English and resets flags/font size: Reapply must apply WordWrap
        // and fitted FontSize BEFORE calling SetText.
        WriteRawNodeText(talkNode, DrawNodeSwapper.ToNullTerminatedUtf8("Hello, adventurer."));
        talkNode->TextFlags = TextFlags.None;
        talkNode->FontSize = 16;
        talkNode->LineSpacing = 22;

        writer.Reapply("Talk", NativeTextWriter.TalkTextNodeId);
        Assert.Equal(callsAfterFit + 1, setTextCalls);
        Assert.True((seenFlagsOnSetText[^1] & TextFlags.WordWrap) != 0);
        Assert.Equal(fittedFontSize, seenFontSizeOnSetText[^1]);
        Assert.True(writer.IsStillOurs("Talk", NativeTextWriter.TalkTextNodeId));

        // ClearIfStillOurs recognizes mutated AppliedUtf8, restores original metrics, and clears stale text.
        Assert.True(writer.ClearIfStillOurs("Talk", NativeTextWriter.TalkTextNodeId));
        Assert.Equal(string.Empty, ReadNodeText(talkNode));
        Assert.Equal((byte)16, talkNode->FontSize);
        Assert.Equal((byte)22, talkNode->LineSpacing);
        Assert.Equal(TextFlags.None, talkNode->TextFlags);
        Assert.Equal(0, writer.ChangedNodeCount);

        // Re-write and verify Restore puts back the original English text and metrics.
        WriteRawNodeText(talkNode, DrawNodeSwapper.ToNullTerminatedUtf8("Hello, adventurer."));
        Assert.True(writer.WriteFitted("Talk", NativeTextWriter.TalkTextNodeId, "你好，冒險者！\n歡迎來到艾歐澤亞。"));
        Assert.True(writer.IsStillOurs("Talk", NativeTextWriter.TalkTextNodeId));
        writer.Restore("Talk", NativeTextWriter.TalkTextNodeId);
        Assert.Equal("Hello, adventurer.", ReadNodeText(talkNode));
        Assert.Equal((byte)16, talkNode->FontSize);
        Assert.Equal((byte)22, talkNode->LineSpacing);
        Assert.Equal(TextFlags.None, talkNode->TextFlags);
        Assert.Equal(0, writer.ChangedNodeCount);
    }

    [Fact]
    public void WriteAtReapplyAtAndClearIfStillOursAt_HandleWordWrapNewLineMutation()
    {
        var bubbleNode = AllocTextNode("Hold the line!", width: 220, height: 40, flags: TextFlags.WordWrap);
        var setTextCalls = 0;

        void SetTextMutating(AtkTextNode* node, string text)
        {
            setTextCalls++;
            WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(text.Replace('\n', '\r')));
        }

        var writer = new NativeTextWriter(
            new Configuration(),
            new FakePluginLog(),
            SetTextMutating,
            static _ => { },
            static (_, _) => null);

        var addr = (nint)bubbleNode;
        Assert.True(writer.WriteAt("ChatBubble", addr, "守住防線！\n不要退縮！"));
        Assert.Equal(1, setTextCalls);
        Assert.Equal("守住防線！\r不要退縮！", ReadNodeText(bubbleNode));
        Assert.True(writer.IsStillOursAt("ChatBubble", addr));

        // ReapplyAt is a no-op when NodeText matches post-SetText AppliedUtf8.
        writer.ReapplyAt("ChatBubble", addr);
        Assert.Equal(1, setTextCalls);

        // If game overwrites bubble text, ReapplyAt restores Chinese and refreshes AppliedUtf8.
        WriteRawNodeText(bubbleNode, DrawNodeSwapper.ToNullTerminatedUtf8("Hold the line!"));
        writer.ReapplyAt("ChatBubble", addr);
        Assert.Equal(2, setTextCalls);
        Assert.True(writer.IsStillOursAt("ChatBubble", addr));

        // ClearIfStillOursAt recognizes mutated AppliedUtf8 (\r) and clears stale Chinese text.
        Assert.True(writer.ClearIfStillOursAt("ChatBubble", addr));
        Assert.Equal(string.Empty, ReadNodeText(bubbleNode));
        Assert.False(writer.IsStillOursAt("ChatBubble", addr));
    }

    [Fact]
    public void BlankAndForgetAddon_StoreBlankByNodeIdAndDropEntriesWithoutDereferencing()
    {
        var nameNode = AllocTextNode("Alphinaud", width: 160, height: 20);
        var bodyNode = AllocTextNode("Forward!", width: 320, height: 40);
        var extraNode = AllocTextNode("Balloon", width: 180, height: 24);
        var otherAddonNode = AllocTextNode("Other line", width: 200, height: 24);

        var setTextNodes = new List<nint>();
        void SetTextSpy(AtkTextNode* node, string text)
        {
            setTextNodes.Add((nint)node);
            WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(text));
        }

        var writer = new NativeTextWriter(
            new Configuration(),
            new FakePluginLog(),
            SetTextSpy,
            static _ => { },
            (addon, id) => (addon, id) switch
            {
                ("Talk", NativeTextWriter.TalkNameNodeId) => nameNode,
                ("Talk", NativeTextWriter.TalkTextNodeId) => bodyNode,
                ("Other", 3) => otherAddonNode,
                _ => null,
            });

        // Blank(addonName, nodeId) must be stored in _saved[(addonName, nodeId)], enabling
        // IsStillOurs, Reapply, ClearIfStillOurs, and Restore by node id.
        Assert.True(writer.Blank("Talk", NativeTextWriter.TalkNameNodeId));
        Assert.Equal(string.Empty, ReadNodeText(nameNode));
        Assert.True(writer.IsStillOurs("Talk", NativeTextWriter.TalkNameNodeId));

        // If game rewrites speaker name, Reapply blanks it again.
        WriteRawNodeText(nameNode, DrawNodeSwapper.ToNullTerminatedUtf8("Alphinaud"));
        writer.Reapply("Talk", NativeTextWriter.TalkNameNodeId);
        Assert.Equal(string.Empty, ReadNodeText(nameNode));

        // Restore("Talk", TalkNameNodeId) restores the blanked node cleanly.
        writer.Restore("Talk", NativeTextWriter.TalkNameNodeId);
        Assert.Equal("Alphinaud", ReadNodeText(nameNode));
        Assert.False(writer.IsStillOurs("Talk", NativeTextWriter.TalkNameNodeId));

        // Write both keyed (_saved) and address-keyed (_savedAt) entries for Talk plus one for Other.
        Assert.True(writer.Blank("Talk", NativeTextWriter.TalkNameNodeId));
        Assert.True(writer.Write("Talk", NativeTextWriter.TalkTextNodeId, "前進！"));
        Assert.True(writer.WriteAt("Talk", (nint)extraNode, "氣泡"));
        Assert.True(writer.Write("Other", 3, "其他文字"));
        Assert.Equal(4, writer.ChangedNodeCount);

        // ForgetAddon("Talk") drops both _saved and _savedAt Talk entries WITHOUT touching any node.
        setTextNodes.Clear();
        writer.ForgetAddon("Talk");
        Assert.Empty(setTextNodes);
        Assert.Equal(1, writer.ChangedNodeCount);
        Assert.False(writer.IsStillOurs("Talk", NativeTextWriter.TalkNameNodeId));
        Assert.False(writer.IsStillOurs("Talk", NativeTextWriter.TalkTextNodeId));
        Assert.False(writer.IsStillOursAt("Talk", (nint)extraNode));
        Assert.True(writer.IsStillOurs("Other", 3));

        // Subsequent RestoreAll only touches Other, never any forgotten Talk pointer.
        writer.RestoreAll();
        Assert.Single(setTextNodes);
        Assert.Equal((nint)otherAddonNode, setTextNodes[0]);
        Assert.Equal("Other line", ReadNodeText(otherAddonNode));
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
