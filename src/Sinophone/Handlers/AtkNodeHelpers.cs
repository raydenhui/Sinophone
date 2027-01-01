using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using InteropGenerator.Runtime;
using Sinophone.Data;

// Lumina also has a sheet called NpcYell; this is the game's rolling yell state.
using GameNpcYell = FFXIVClientStructs.FFXIV.Client.Game.UI.NpcYell;

namespace Sinophone.Handlers;

/// <summary>
/// Shared low-level ATK node, player-parameter, and rolling <c>NpcYell</c> helpers used across
/// multiple handlers.
/// </summary>
internal static unsafe class AtkNodeHelpers
{
    public static bool IsNodeVisible(AtkTextNode* node)
        => node is not null && (node->AtkResNode.NodeFlags & NodeFlags.Visible) != 0;

    public static bool IsNodeVisibleInTree(AtkResNode* node)
    {
        if (node is null)
            return false;

        var current = node;
        for (var depth = 0; depth < 16 && current is not null; depth++)
        {
            if ((current->NodeFlags & NodeFlags.Visible) == 0)
                return false;
            current = current->ParentNode;
        }

        return true;
    }

    public static PlayerParameterContext ReadPlayerParameterContext()
    {
        var uiState = UIState.Instance();
        if (uiState is null)
            return default;

        ref readonly var playerState = ref uiState->PlayerState;
        var actual = playerState.CurrentLevel > 0 ? playerState.CurrentLevel : 1;
        var effective = playerState.IsLevelSynced && playerState.SyncedLevel > 0
            ? playerState.SyncedLevel
            : actual;
        return new PlayerParameterContext(playerState.CurrentClassJobId, actual, effective);
    }

    public static void CollectButtonSubtreeNodes(AtkComponentButton* button, ref HashSet<nint>? excluded)
    {
        if (button is null)
            return;

        excluded ??= [];
        if (button->ButtonTextNode is not null)
            excluded.Add((nint)button->ButtonTextNode);

        var uld = &button->AtkComponentBase.UldManager;
        if (uld->RootNode is not null)
            CollectExcludedSubtree(uld->RootNode, excluded, 0);

        if (uld->NodeList is not null)
        {
            for (var i = 0; i < uld->NodeListCount; i++)
                CollectExcludedNodeAndChildren(uld->NodeList[i], excluded, 0);
        }
    }

    private static void CollectExcludedSubtree(AtkResNode* node, HashSet<nint> excluded, int depth)
    {
        if (node is null || depth > 12)
            return;

        CollectExcludedNodeAndChildren(node, excluded, depth);
        for (var prev = node->PrevSiblingNode; prev is not null; prev = prev->PrevSiblingNode)
        {
            if (!CollectExcludedNodeAndChildren(prev, excluded, depth))
                break;
        }

        for (var next = node->NextSiblingNode; next is not null; next = next->NextSiblingNode)
        {
            if (!CollectExcludedNodeAndChildren(next, excluded, depth))
                break;
        }
    }

    private static bool CollectExcludedNodeAndChildren(AtkResNode* node, HashSet<nint> excluded, int depth)
    {
        if (node is null || depth > 12 || !excluded.Add((nint)node))
            return false;

        if (node->ChildNode is not null)
            CollectExcludedSubtree(node->ChildNode, excluded, depth + 1);

        return true;
    }

    /// <summary>
    /// Searches the game's rolling <c>NpcYell</c> buffer for an active entry matching
    /// <paramref name="englishText"/> and <paramref name="requiredOutputFlag"/>.
    /// </summary>
    public static bool TryReadNpcYell(
        string englishText,
        GameNpcYell.NpcYellOutputFlags requiredOutputFlag,
        out DialogueContext context,
        out List<int>? parameters,
        out string speakerName,
        out bool hideSpeakerName)
    {
        context = default;
        parameters = null;
        speakerName = string.Empty;
        hideSpeakerName = false;

        var yells = GameNpcYell.Instance();
        if (yells is null)
            return false;

        for (var i = 0; i < yells->YellInfo.Length; i++)
        {
            ref var info = ref yells->YellInfo[i];
            if (info.NpcYellRowId == 0 || (info.OutputType & requiredOutputFlag) == 0)
                continue;

            if (!string.Equals(SeStringNodeText.ReadUtf8PlainText(ref info.Message).Trim(), englishText, StringComparison.Ordinal))
                continue;

            var values = info.MessageParams;
            parameters = new List<int>(values.Length);
            foreach (var value in values)
                parameters.Add(unchecked((int)value));

            context = new DialogueContext(new DialogueRowId("NpcYell", info.NpcYellRowId, "Text"));
            speakerName = SeStringNodeText.ReadUtf8PlainText(ref info.Name).Trim();
            hideSpeakerName = (info.Flags & GameNpcYell.NpcYellFlags.HideSpeakerName) != 0;
            return true;
        }

        return false;
    }
}

/// <summary>
/// Bounded ring of unmanaged null-terminated UTF-8 buffers handed to FFXIV hooks as
/// <see cref="CStringPointer"/>. Keeps the last few buffers alive in case the game copies after
/// the hooked call returns, then frees the oldest entry.
/// </summary>
internal sealed class NativeCStringRing : IDisposable
{
    private readonly int _capacity;
    private readonly Queue<nint> _buffers;

    public NativeCStringRing(int capacity = 8)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _buffers = new Queue<nint>(capacity + 1);
    }

    public unsafe CStringPointer Allocate(string text)
    {
        var byteCount = Encoding.UTF8.GetByteCount(text);
        var pointer = Marshal.AllocHGlobal(byteCount + 1);
        var destination = new Span<byte>((void*)pointer, byteCount + 1);
        var written = Encoding.UTF8.GetBytes(text.AsSpan(), destination);
        destination[written] = 0;

        _buffers.Enqueue(pointer);
        while (_buffers.Count > _capacity)
            Marshal.FreeHGlobal(_buffers.Dequeue());

        return new CStringPointer((byte*)pointer);
    }

    public void Clear()
    {
        while (_buffers.Count > 0)
            Marshal.FreeHGlobal(_buffers.Dequeue());
    }

    public void Dispose() => Clear();
}
