using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// Allocated-ATK tests for <see cref="SelectionDialogHandler"/> covering post-<c>SetText</c>
/// <c>AppliedUtf8</c> tracking, <c>RestoreAfterDraw</c> null-addon / <c>NodeType.Text</c> UAF
/// guards, <c>AllocatedItemRendererListLength</c> bounds checks, and bidirectional sibling +
/// component <c>RootNode</c> traversal.
/// </summary>
public sealed unsafe class SelectionDialogHandlerTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();

    public void Dispose() => _atk.Dispose();

    [Fact]
    public void CreateApplyAndRestore_TrackPostSetTextAppliedBytesAndSetDimensionsBeforeSetText()
    {
        var addon = Alloc<AtkUnitBase>();
        var promptNode = AllocTextNode(
            "Proceed?",
            width: 180,
            height: 24,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);

        var setTextSizes = new List<(ushort Width, ushort Height, string RawText)>();
        void SetTextWithWordWrap(AtkTextNode* node, byte[] utf8)
        {
            var raw = Encoding.UTF8.GetString(utf8, 0, Math.Max(0, utf8.Length - 1));
            setTextSizes.Add((node->Width, node->Height, raw));

            // Simulate FFXIV rewriting \n to \r and wrapping lines longer than node->Width / 10.
            var normalized = raw.Replace('\n', '\r');
            if ((node->TextFlags & TextFlags.WordWrap) != 0)
            {
                var maxPerLine = Math.Max(1, node->Width / 10);
                var sb = new StringBuilder(normalized.Length + 4);
                var lineLen = 0;
                foreach (var ch in normalized)
                {
                    if (ch == '\r')
                    {
                        sb.Append('\r');
                        lineLen = 0;
                        continue;
                    }

                    if (lineLen >= maxPerLine)
                    {
                        sb.Append('\r');
                        lineLen = 0;
                    }

                    sb.Append(ch);
                    lineLen++;
                }

                normalized = sb.ToString();
            }

            WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(normalized));
        }

        void ResizeNode(AtkTextNode* node)
        {
            node->Width = 240;
            node->Height = 40;
        }

        var originalBytes = promptNode->NodeText.AsSpan();
        var translation = SelectionDialogHandler.CreateTranslationCore(
            promptNode,
            SelectionNodeRole.Other,
            originalBytes,
            "確定要前往下一個區域嗎？\n移動後將無法返回。",
            SetTextWithWordWrap,
            ResizeNode);

        Assert.NotNull(translation);
        // After CreateTranslationCore, node is restored back to original English and original size.
        Assert.Equal("Proceed?", ReadNodeText(promptNode));
        Assert.Equal((ushort)180, promptNode->Width);
        Assert.Equal((ushort)24, promptNode->Height);
        // AppliedBytes captured post-SetText \r form (not pre-SetText \n form).
        Assert.Contains((byte)'\r', translation.AppliedBytes.ToArray());
        Assert.DoesNotContain((byte)'\n', translation.AppliedBytes.ToArray());

        var state = new SelectionDialogHandler.DialogState((nint)addon);
        state.Translations[(nint)promptNode] = translation;
        state.Observed[(nint)promptNode] = new SelectionDialogHandler.NodeFingerprint(
            SelectionLayoutPolicy.HashBytes(translation.OriginalBytes),
            translation.OriginalBytes.Length);

        // PreDraw ApplyStateEntriesCore sets FittedWidth/FittedHeight BEFORE SetText.
        setTextSizes.Clear();
        var changed = SelectionDialogHandler.ApplyStateEntriesCore(state, SetTextWithWordWrap);
        Assert.False(changed);
        Assert.Single(setTextSizes);
        Assert.Equal(translation.FittedWidth, setTextSizes[0].Width);
        Assert.Equal(translation.FittedHeight, setTextSizes[0].Height);
        Assert.True(promptNode->NodeText.AsSpan().SequenceEqual(translation.AppliedBytes));

        // HasObservedNodeChanged and steady-state ApplyStateEntriesCore recognize AppliedBytes (no churn!).
        Assert.False(SelectionDialogHandler.HasObservedNodeChanged("SelectYesno", addon, state));
        setTextSizes.Clear();
        Assert.False(SelectionDialogHandler.ApplyStateEntriesCore(state, SetTextWithWordWrap));
        Assert.Empty(setTextSizes);

        // PostDraw RestoreStateForLiveAddonCore recognizes AppliedBytes (with \r) and restores English!
        var restored = SelectionDialogHandler.RestoreStateForLiveAddonCore(state, addon, SetTextWithWordWrap);
        Assert.True(restored);
        Assert.Equal("Proceed?", ReadNodeText(promptNode));
        Assert.Equal((ushort)180, promptNode->Width);
        Assert.Equal((ushort)24, promptNode->Height);
    }

    [Fact]
    public void RestoreStateForLiveAddonCore_RefusesNullRecreatedOrNonTextNodesWithoutDereferencing()
    {
        var originalAddon = Alloc<AtkUnitBase>();
        var recreatedAddon = Alloc<AtkUnitBase>();

        var danglingState = new SelectionDialogHandler.DialogState((nint)originalAddon);
        var dummyEntry = new SelectionDialogHandler.NodeTranslation(
            DrawNodeSwapper.ToNullTerminatedUtf8("Yes"),
            DrawNodeSwapper.ToNullTerminatedUtf8("是"),
            DrawNodeSwapper.ToNullTerminatedUtf8("是"),
            100, 20, 100, 20);
        // Deliberately invalid dangling address 0x1234: dereferencing would segfault!
        danglingState.Translations[(nint)0x1234] = dummyEntry;

        var setTextCalls = 0;
        void SetTextSpy(AtkTextNode* node, byte[] utf8)
        {
            setTextCalls++;
            WriteRawNodeText(node, utf8);
        }

        // Null liveAddon must return false without touching 0x1234.
        Assert.False(SelectionDialogHandler.RestoreStateForLiveAddonCore(danglingState, null, SetTextSpy));
        Assert.Equal(0, setTextCalls);

        // Recreated addon at different address must return false without touching 0x1234.
        Assert.False(SelectionDialogHandler.RestoreStateForLiveAddonCore(danglingState, recreatedAddon, SetTextSpy));
        Assert.Equal(0, setTextCalls);

        // Live addon with a node whose Type changed away from NodeType.Text must skip without writing.
        var recycledNode = AllocTextNode("是", width: 100, height: 20);
        recycledNode->AtkResNode.Type = NodeType.Image;
        var liveState = new SelectionDialogHandler.DialogState((nint)originalAddon);
        liveState.Translations[(nint)recycledNode] = dummyEntry;

        Assert.True(SelectionDialogHandler.RestoreStateForLiveAddonCore(liveState, originalAddon, SetTextSpy));
        Assert.Equal(0, setTextCalls);
        Assert.Equal("是", ReadNodeText(recycledNode));
    }

    [Fact]
    public void CollectListNodesAndHasUntrackedListNode_GuardAllocatedItemRendererListLengthAndNullArray()
    {
        var nodes = new List<nint>();
        var nodeSet = new HashSet<nint>();
        var roles = new Dictionary<nint, SelectionNodeRole>();
        var state = new SelectionDialogHandler.DialogState(0x1000);

        // 1. Null ItemRendererList with non-zero ListLength must not crash.
        var nullList = Alloc<AtkComponentList>();
        nullList->ListLength = 5;
        nullList->AllocatedItemRendererListLength = 5;
        nullList->ItemRendererList = null;

        SelectionDialogHandler.CollectListNodesCore(nullList, nodes, nodeSet, roles);
        Assert.Empty(nodes);
        Assert.False(SelectionDialogHandler.HasUntrackedListNode(nullList, state));

        // 2. AllocatedItemRendererListLength == 0 with non-zero ListLength must not read ItemRendererList.
        var zeroAllocList = Alloc<AtkComponentList>();
        zeroAllocList->ListLength = 5;
        zeroAllocList->AllocatedItemRendererListLength = 0;
        zeroAllocList->ItemRendererList = (AtkComponentList.ListItem*)0x1234; // would crash if indexed!

        SelectionDialogHandler.CollectListNodesCore(zeroAllocList, nodes, nodeSet, roles);
        Assert.Empty(nodes);
        Assert.False(SelectionDialogHandler.HasUntrackedListNode(zeroAllocList, state));

        // 3. ListLength (5) > AllocatedItemRendererListLength (2): only indices 0..1 are read.
        var partialList = Alloc<AtkComponentList>();
        partialList->ListLength = 5;
        partialList->AllocatedItemRendererListLength = 2;
        var items = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed((nuint)(2 * sizeof(AtkComponentList.ListItem)));
        _atk.Track((nint)items);

        var renderer0 = Alloc<AtkComponentListItemRenderer>();
        var text0 = AllocTextNode("Option A", width: 140, height: 20);
        renderer0->ButtonTextNode = text0;
        items[0].AtkComponentListItemRenderer = renderer0;

        var renderer1 = Alloc<AtkComponentListItemRenderer>();
        var text1 = AllocTextNode("Option B", width: 140, height: 20);
        renderer1->ButtonTextNode = text1;
        items[1].AtkComponentListItemRenderer = renderer1;

        partialList->ItemRendererList = items;

        SelectionDialogHandler.CollectListNodesCore(partialList, nodes, nodeSet, roles);
        Assert.Equal(2, nodes.Count);
        Assert.Contains((nint)text0, nodes);
        Assert.Contains((nint)text1, nodes);
        Assert.Equal(SelectionNodeRole.ListItem, roles[(nint)text0]);
        Assert.Equal(SelectionNodeRole.ListItem, roles[(nint)text1]);
        Assert.True(SelectionDialogHandler.HasUntrackedListNode(partialList, state));

        state.Observed[(nint)text0] = default;
        state.Observed[(nint)text1] = default;
        Assert.False(SelectionDialogHandler.HasUntrackedListNode(partialList, state));
    }

    [Fact]
    public void CollectTextNodesCore_WalksBothSiblingDirectionsComponentRootNodeAndSurvivesCycles()
    {
        var root = Alloc<AtkResNode>();
        var prevNode = AllocTextNode("Previous sibling", width: 120, height: 20);
        var midNode = AllocTextNode("Middle child", width: 120, height: 20);
        var nextNode = AllocTextNode("Next sibling", width: 120, height: 20);

        // Component node with text ONLY under component->UldManager.RootNode (NodeList is null).
        var compNode = Alloc<AtkComponentNode>();
        compNode->AtkResNode.Type = (NodeType)1001;
        var component = Alloc<AtkComponentBase>();
        var compRootText = AllocTextNode("Inside Component RootNode", width: 120, height: 20);
        component->UldManager.RootNode = (AtkResNode*)compRootText;
        compNode->Component = component;

        // Wire middle child with BOTH PrevSiblingNode and NextSiblingNode, plus a cycle!
        root->ChildNode = (AtkResNode*)midNode;
        midNode->AtkResNode.PrevSiblingNode = (AtkResNode*)prevNode;
        midNode->AtkResNode.NextSiblingNode = (AtkResNode*)nextNode;
        nextNode->AtkResNode.NextSiblingNode = (AtkResNode*)compNode;
        compNode->AtkResNode.NextSiblingNode = (AtkResNode*)midNode; // deliberate cycle!

        var nodes = new List<nint>();
        var nodeSet = new HashSet<nint>();
        var visited = new HashSet<nint>();
        var roles = new Dictionary<nint, SelectionNodeRole>();

        SelectionDialogHandler.CollectTextNodesCore(root, 0, nodes, nodeSet, visited, roles);

        Assert.Equal(4, nodes.Count);
        Assert.Contains((nint)prevNode, nodes);
        Assert.Contains((nint)midNode, nodes);
        Assert.Contains((nint)nextNode, nodes);
        Assert.Contains((nint)compRootText, nodes);
    }

    [Fact]
    public void CreateApplyAndRestore_ClearsWordWrapWhenRestoringAlreadyWrappedOriginalText()
    {
        const string wrappedOriginal =
            "Using a glamour prism on the selected item and \rplacing it into the glamour dresser.";
        const TextFlags initialFlags = TextFlags.MultiLine | TextFlags.WordWrap;

        var addon = Alloc<AtkUnitBase>();
        var promptNode = AllocTextNode(
            wrappedOriginal,
            width: 460,
            height: 150,
            flags: initialFlags);

        var setTextCalls = new List<(TextFlags Flags, string Text)>();
        void SetTextRewrappingTightLines(AtkTextNode* node, byte[] utf8)
        {
            var raw = Encoding.UTF8.GetString(utf8, 0, Math.Max(0, utf8.Length - 1));
            setTextCalls.Add((node->TextFlags, raw));

            var normalized = raw.Replace('\n', '\r');
            if ((node->TextFlags & TextFlags.WordWrap) != 0)
            {
                // Reproduce FFXIV inserting an extra \r before an existing \r when a line
                // exceeds width / 10 (line 1 is 47 chars > 460 / 10 = 46).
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

            WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(normalized));
        }

        static void ResizeNode(AtkTextNode* node)
        {
            node->Width = 420;
            node->Height = 140;
        }

        var translation = SelectionDialogHandler.CreateTranslationCore(
            promptNode,
            SelectionNodeRole.Prompt,
            promptNode->NodeText.AsSpan(),
            "確定要使用幻象稜晶\n將所選道具化為幻影保存進投影臺嗎？",
            SetTextRewrappingTightLines,
            ResizeNode);

        Assert.NotNull(translation);
        Assert.Equal(wrappedOriginal, ReadNodeText(promptNode));
        Assert.DoesNotContain("\r\r", ReadNodeText(promptNode), StringComparison.Ordinal);
        Assert.Equal(initialFlags, promptNode->TextFlags);
        Assert.Equal((ushort)460, promptNode->Width);
        Assert.Equal((ushort)150, promptNode->Height);
        Assert.Equal(TextFlags.MultiLine, setTextCalls[^1].Flags);

        var state = new SelectionDialogHandler.DialogState((nint)addon);
        state.Translations[(nint)promptNode] = translation;
        state.Observed[(nint)promptNode] = new SelectionDialogHandler.NodeFingerprint(
            SelectionLayoutPolicy.HashBytes(translation.OriginalBytes),
            translation.OriginalBytes.Length);

        for (var frame = 0; frame < 5; frame++)
        {
            Assert.False(SelectionDialogHandler.HasObservedNodeChanged("SelectYesno", addon, state));
            Assert.False(SelectionDialogHandler.ApplyStateEntriesCore(state, SetTextRewrappingTightLines));
            Assert.True(promptNode->NodeText.AsSpan().SequenceEqual(translation.AppliedBytes));

            Assert.True(SelectionDialogHandler.RestoreStateForLiveAddonCore(state, addon, SetTextRewrappingTightLines));
            Assert.Equal(wrappedOriginal, ReadNodeText(promptNode));
            Assert.DoesNotContain("\r\r", ReadNodeText(promptNode), StringComparison.Ordinal);
            Assert.Equal(initialFlags, promptNode->TextFlags);
            Assert.Equal((ushort)460, promptNode->Width);
            Assert.Equal((ushort)150, promptNode->Height);
            Assert.Equal(TextFlags.MultiLine, setTextCalls[^1].Flags);
        }
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(12, 12)]
    [InlineData(256, 256)]
    [InlineData(1024, 256)]
    public void ClampPopupEntryCount_BoundsNegativeZeroAndOversizedCounts(int rawCount, int expected)
        => Assert.Equal(expected, SelectionDialogHandler.ClampPopupEntryCount(rawCount));

    [Fact]
    public void HasObservedNodeChanged_DetectsLatePopulatedCutSceneSelectStringOptionList()
    {
        var cutScene = Alloc<FFXIVClientStructs.FFXIV.Client.UI.AddonCutSceneSelectString>();
        var list = Alloc<AtkComponentList>();
        list->ListLength = 1;
        list->AllocatedItemRendererListLength = 1;
        var items = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed((nuint)sizeof(AtkComponentList.ListItem));
        _atk.Track((nint)items);

        var renderer = Alloc<AtkComponentListItemRenderer>();
        var optionNode = AllocTextNode("Late option", width: 140, height: 20);
        renderer->ButtonTextNode = optionNode;
        items[0].AtkComponentListItemRenderer = renderer;
        list->ItemRendererList = items;
        cutScene->OptionList = list;

        var state = new SelectionDialogHandler.DialogState((nint)cutScene);
        Assert.True(SelectionDialogHandler.HasObservedNodeChanged(
            "CutSceneSelectString",
            (AtkUnitBase*)cutScene,
            state));

        state.Observed[(nint)optionNode] = new SelectionDialogHandler.NodeFingerprint(
            SelectionLayoutPolicy.HashBytes(optionNode->NodeText.AsSpan()),
            optionNode->NodeText.AsSpan().Length);
        Assert.False(SelectionDialogHandler.HasObservedNodeChanged(
            "CutSceneSelectString",
            (AtkUnitBase*)cutScene,
            state));
    }

    [Fact]
    public void TryResolveNodeAddonRow_MatchesOnlyPositiveTextIdWithAddonSheetType()
    {
        Assert.True(SelectionDialogHandler.TryResolveNodeAddonRow(1234, SelectionDialogHandler.AddonTextSheetType, out var row));
        Assert.Equal(new Sinophone.Data.DialogueRowId("Addon", 1234, "Text"), row);

        Assert.False(SelectionDialogHandler.TryResolveNodeAddonRow(0, SelectionDialogHandler.AddonTextSheetType, out _));
        Assert.False(SelectionDialogHandler.TryResolveNodeAddonRow(1234, 1, out _));
    }

    private AtkTextNode* AllocTextNode(
        string initialText,
        ushort width,
        ushort height,
        TextFlags flags = TextFlags.None)
        => _atk.AllocTextNode(initialText, width, height, flags);

    private void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
        => _atk.WriteRawNodeText(node, utf8NullTerminated);

    private static string ReadNodeText(AtkTextNode* node)
        => AtkNodeFixture.ReadNodeText(node);

    private T* Alloc<T>() where T : unmanaged => _atk.Alloc<T>();
}
