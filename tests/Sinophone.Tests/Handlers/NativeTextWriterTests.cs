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
    private readonly AtkNodeFixture _atk = new();

    public void Dispose() => _atk.Dispose();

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

    [Fact]
    public void RestoreAndRestoreAt_ClearWordWrapAndEllipsisWhenRestoringAlreadyWrappedOriginalText()
    {
        const string wrappedOriginal =
            "Using a glamour prism on the selected item and \rplacing it into the glamour dresser.";
        const TextFlags initialFlags = TextFlags.MultiLine | TextFlags.WordWrap | TextFlags.Ellipsis;

        var talkNode = AllocTextNode(wrappedOriginal, width: 460, height: 150, fontSize: 12, lineSpacing: 14, flags: initialFlags);
        var fitNode = AllocTextNode(wrappedOriginal, width: 460, height: 150, fontSize: 12, lineSpacing: 14, flags: initialFlags);
        var bubbleNode = AllocTextNode(wrappedOriginal, width: 460, height: 150, fontSize: 12, lineSpacing: 14, flags: initialFlags);

        var setTextFlags = new List<TextFlags>();
        var simulateOverflow = false;
        void SetTextRewrappingTightLines(AtkTextNode* node, string text)
        {
            setTextFlags.Add(node->TextFlags);
            var normalized = text.Replace('\n', '\r');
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

            WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(normalized));
        }

        void ResizeNode(AtkTextNode* node)
        {
            node->Width = 420;
            node->Height = simulateOverflow ? (ushort)400 : (ushort)120;
        }

        var writer = new NativeTextWriter(
            new Configuration(),
            new FakePluginLog(),
            SetTextRewrappingTightLines,
            ResizeNode,
            (addon, id) => (addon, id) switch
            {
                ("Talk", NativeTextWriter.TalkTextNodeId) => talkNode,
                ("TalkOverflow", NativeTextWriter.TalkTextNodeId) => fitNode,
                _ => null,
            },
            addon => addon == "TalkOverflow" ? (ushort)20 : (ushort)200);

        // 1. Write + Restore on a Talk node.
        Assert.True(writer.Write("Talk", NativeTextWriter.TalkTextNodeId, "確定要使用幻象稜晶\n將所選道具化為幻影嗎？"));
        writer.Restore("Talk", NativeTextWriter.TalkTextNodeId);
        Assert.Equal(TextFlags.MultiLine, setTextFlags[^1]);
        Assert.Equal(wrappedOriginal, ReadNodeText(talkNode));
        Assert.DoesNotContain("\r\r", ReadNodeText(talkNode), StringComparison.Ordinal);
        Assert.DoesNotContain("…", ReadNodeText(talkNode), StringComparison.Ordinal);
        Assert.Equal(initialFlags, talkNode->TextFlags);
        Assert.Equal((ushort)460, talkNode->Width);
        Assert.Equal((ushort)150, talkNode->Height);
        Assert.Equal((byte)12, talkNode->FontSize);
        Assert.Equal((byte)14, talkNode->LineSpacing);

        // 2. WriteFitted overflow fallback triggers Restore when FitHeight fails.
        simulateOverflow = true;
        Assert.False(writer.WriteFitted("TalkOverflow", NativeTextWriter.TalkTextNodeId, "確定要使用幻象稜晶\n將所選道具化為幻影嗎？"));
        Assert.Equal(TextFlags.MultiLine, setTextFlags[^1]);
        Assert.Equal(wrappedOriginal, ReadNodeText(fitNode));
        Assert.DoesNotContain("\r\r", ReadNodeText(fitNode), StringComparison.Ordinal);
        Assert.DoesNotContain("…", ReadNodeText(fitNode), StringComparison.Ordinal);
        Assert.Equal(initialFlags, fitNode->TextFlags);
        Assert.Equal((ushort)460, fitNode->Width);
        Assert.Equal((ushort)150, fitNode->Height);
        Assert.Equal((byte)12, fitNode->FontSize);
        Assert.Equal((byte)14, fitNode->LineSpacing);

        // 3. WriteAt + RestoreAt on a _MiniTalk bubble node.
        simulateOverflow = false;
        Assert.True(writer.WriteAt("_MiniTalk", (nint)bubbleNode, "確定要使用幻象稜晶\n將所選道具化為幻影嗎？"));
        writer.RestoreAt("_MiniTalk", (nint)bubbleNode);
        Assert.Equal(TextFlags.MultiLine, setTextFlags[^1]);
        Assert.Equal(wrappedOriginal, ReadNodeText(bubbleNode));
        Assert.DoesNotContain("\r\r", ReadNodeText(bubbleNode), StringComparison.Ordinal);
        Assert.DoesNotContain("…", ReadNodeText(bubbleNode), StringComparison.Ordinal);
        Assert.Equal(initialFlags, bubbleNode->TextFlags);
        Assert.Equal((ushort)460, bubbleNode->Width);
        Assert.Equal((ushort)150, bubbleNode->Height);
        Assert.Equal((byte)12, bubbleNode->FontSize);
        Assert.Equal((byte)14, bubbleNode->LineSpacing);
    }

    [Fact]
    public void WriteAtAndRestoreAt_SkipStaleAddonAndNonTextNode_AndRestoreAddonIsScoped()
    {
        var talkNode = AllocTextNode("Hello", width: 200, height: 24);
        var bubbleNode = AllocTextNode("Hi!", width: 120, height: 24);
        var setTextCalls = new List<nint>();
        var aliveAddons = new HashSet<(string, nint)>();

        var writer = new NativeTextWriter(
            new Configuration(),
            new FakePluginLog(),
            (node, text) =>
            {
                setTextCalls.Add((nint)node);
                WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(text));
            },
            static _ => { },
            (addon, id) => addon == "Talk" && id == NativeTextWriter.TalkTextNodeId ? talkNode : null,
            isAddonAlive: (addon, addr) => aliveAddons.Contains((addon, addr)));

        aliveAddons.Add(("_MiniTalk", (nint)0x1000));
        Assert.True(writer.Write("Talk", NativeTextWriter.TalkTextNodeId, "你好"));
        Assert.True(writer.WriteAt("_MiniTalk", (nint)bubbleNode, "嗨！", addonAddress: 0x1000));

        // RestoreAddon("Talk") must not disturb _MiniTalk.
        writer.RestoreAddon("Talk");
        Assert.Equal("Hello", ReadNodeText(talkNode));
        Assert.True(writer.IsStillOursAt("_MiniTalk", (nint)bubbleNode));

        // If _MiniTalk closes/reopens at a different address, *At methods must not dereference.
        aliveAddons.Clear();
        setTextCalls.Clear();
        Assert.False(writer.IsStillOursAt("_MiniTalk", (nint)bubbleNode));
        Assert.False(writer.ReapplyAt("_MiniTalk", (nint)bubbleNode));
        writer.RestoreAt("_MiniTalk", (nint)bubbleNode);
        Assert.Empty(setTextCalls);
        Assert.Equal("嗨！", ReadNodeText(bubbleNode));

        // Recycled non-Text node must be rejected by WriteAt and RestoreAt.
        var recycled = AllocTextNode("Other", width: 100, height: 20);
        recycled->AtkResNode.Type = NodeType.Image;
        Assert.False(writer.WriteAt("_MiniTalk", (nint)recycled, "不應寫入"));
    }

    [Fact]
    public void RestoreAndRestoreAt_PreserveBinarySeStringBytesWithoutCallingResize_AndWriteResetsFittedStyles()
    {
        byte[] rawSeString = [0x02, 0x13, 0x06, 0xFE, 0xFF, 0xAA, 0xBB, 0x03, .. "Hi"u8, 0x00];
        var talkNode = AllocTextNode(string.Empty, width: 320, height: 48, fontSize: 16, lineSpacing: 22, flags: TextFlags.None);
        WriteRawNodeText(talkNode, rawSeString);
        var bubbleNode = AllocTextNode(string.Empty, width: 220, height: 32, fontSize: 12, lineSpacing: 14, flags: TextFlags.None);
        WriteRawNodeText(bubbleNode, rawSeString);

        var resizeCalls = 0;
        var seenFontOnPlainWrite = (byte)0;
        var seenFlagsOnPlainWrite = TextFlags.None;

        var writer = new NativeTextWriter(
            new Configuration(),
            new FakePluginLog(),
            (node, text) =>
            {
                seenFontOnPlainWrite = node->FontSize;
                seenFlagsOnPlainWrite = node->TextFlags;
                WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(text));
            },
            node =>
            {
                resizeCalls++;
                node->Height = (ushort)(node->FontSize * 5);
            },
            (addon, id) => addon == "Talk" && id == NativeTextWriter.TalkTextNodeId ? talkNode : null,
            _ => 56,
            setBytes: (node, utf8) => WriteRawNodeText(node, utf8));

        Assert.True(writer.WriteFitted("Talk", NativeTextWriter.TalkTextNodeId, "長中文句子需要縮小字體以配合框線高度"));
        Assert.True(talkNode->FontSize < 16);
        Assert.True((talkNode->TextFlags & TextFlags.WordWrap) != 0);

        // Plain Write after WriteFitted must reset FontSize, LineSpacing, and TextFlags back to defaults.
        Assert.True(writer.Write("Talk", NativeTextWriter.TalkTextNodeId, "短句"));
        Assert.Equal((byte)16, seenFontOnPlainWrite);
        Assert.Equal(TextFlags.None, seenFlagsOnPlainWrite);
        Assert.Equal((byte)16, talkNode->FontSize);
        Assert.Equal((byte)22, talkNode->LineSpacing);
        Assert.Equal(TextFlags.None, talkNode->TextFlags);

        var resizesBeforeRestore = resizeCalls;
        writer.Restore("Talk", NativeTextWriter.TalkTextNodeId);
        Assert.Equal(resizesBeforeRestore, resizeCalls);
        Assert.Equal(rawSeString[..^1], talkNode->NodeText.AsSpan().ToArray());

        Assert.True(writer.WriteAt("_MiniTalk", (nint)bubbleNode, "泡泡文字"));
        resizesBeforeRestore = resizeCalls;
        writer.RestoreAt("_MiniTalk", (nint)bubbleNode);
        Assert.Equal(resizesBeforeRestore, resizeCalls);
        Assert.Equal(rawSeString[..^1], bubbleNode->NodeText.AsSpan().ToArray());
    }

    private AtkTextNode* AllocTextNode(
        string initialText,
        ushort width,
        ushort height,
        byte fontSize = 12,
        byte lineSpacing = 14,
        TextFlags flags = TextFlags.None)
    {
        var node = _atk.AllocTextNode(initialText, width, height, flags);
        node->FontSize = fontSize;
        node->LineSpacing = lineSpacing;
        return node;
    }

    private void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
        => _atk.WriteRawNodeText(node, utf8NullTerminated);

    private static string ReadNodeText(AtkTextNode* node)
        => AtkNodeFixture.ReadNodeText(node);

    private T* Alloc<T>() where T : unmanaged => _atk.Alloc<T>();
}
