using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// Unmanaged ATK memory arena and <see cref="DrawNodeSwapper"/> harness shared by allocated-node
/// handler tests. Frees every allocation on <see cref="Dispose"/>.
/// </summary>
internal sealed unsafe class AtkNodeFixture : IDisposable
{
    private readonly List<nint> _allocations = [];

    public Dictionary<nint, byte[]> NodeBuffers { get; } = [];
    public Dictionary<nint, (ushort Width, ushort Height)> ResizeOverrides { get; } = [];
    public int SetTextCalls { get; set; }
    public int ResizeCalls { get; set; }

    public void Track(nint ptr) => _allocations.Add(ptr);

    public T* Alloc<T>() where T : unmanaged
    {
        var ptr = (T*)NativeMemory.AllocZeroed((nuint)sizeof(T));
        _allocations.Add((nint)ptr);
        return ptr;
    }

    public T* AllocArray<T>(int count) where T : unmanaged
    {
        var ptr = (T*)NativeMemory.AllocZeroed((nuint)(count * sizeof(T)));
        _allocations.Add((nint)ptr);
        return ptr;
    }

    public byte* AllocBytes(ReadOnlySpan<byte> data)
    {
        var ptr = (byte*)NativeMemory.AllocZeroed((nuint)Math.Max(1, data.Length));
        _allocations.Add((nint)ptr);
        if (!data.IsEmpty)
            data.CopyTo(new Span<byte>(ptr, data.Length));
        return ptr;
    }

    public AtkTextNode* AllocTextNode(
        string text,
        ushort width = 120,
        ushort height = 20,
        TextFlags flags = TextFlags.None,
        AtkResNode* parent = null,
        ushort nodeId = 0)
        => AllocTextNodeRaw(SeStringNodeText.ToNullTerminatedUtf8(text), width, height, flags, parent, nodeId);

    public AtkTextNode* AllocTextNodeRaw(
        byte[] utf8NullTerminated,
        ushort width = 120,
        ushort height = 20,
        TextFlags flags = TextFlags.None,
        AtkResNode* parent = null,
        ushort nodeId = 0)
    {
        var node = Alloc<AtkTextNode>();
        node->AtkResNode.Type = NodeType.Text;
        node->AtkResNode.NodeId = nodeId;
        node->AtkResNode.NodeFlags = NodeFlags.Visible;
        node->AtkResNode.ParentNode = parent;
        node->Width = width;
        node->Height = height;
        node->FontSize = 12;
        node->LineSpacing = 14;
        node->TextFlags = flags;
        WriteRawNodeText(node, utf8NullTerminated);
        return node;
    }

    public AtkResNode* AllocResNode(uint nodeId = 0, float y = 0, ushort height = 0, AtkResNode* parent = null)
    {
        var node = Alloc<AtkResNode>();
        node->Type = NodeType.Res;
        node->NodeId = nodeId;
        node->NodeFlags = NodeFlags.Visible;
        node->Y = y;
        node->Height = height;
        node->ParentNode = parent;
        return node;
    }

    public AtkComponentNode* AllocComponentNode(ComponentType componentType, params AtkTextNode*[] children)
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

        if (children.Length > 0)
        {
            component->UldManager.RootNode = (AtkResNode*)children[0];
            var nodeList = AllocArray<nint>(children.Length);
            for (var i = 0; i < children.Length; i++)
            {
                children[i]->AtkResNode.NodeFlags = NodeFlags.Visible;
                nodeList[i] = (nint)children[i];
                if (i + 1 < children.Length)
                    children[i]->AtkResNode.NextSiblingNode = (AtkResNode*)children[i + 1];
            }

            component->UldManager.NodeList = (AtkResNode**)nodeList;
            component->UldManager.NodeListCount = (ushort)children.Length;
        }

        compNode->Component = component;
        return compNode;
    }

    public AtkComponentNode* AllocListComponentNode(
        AtkTextNode* rowText,
        int allocatedLength,
        int listLength)
    {
        var compNode = Alloc<AtkComponentNode>();
        compNode->AtkResNode.Type = (NodeType)1001;
        compNode->AtkResNode.NodeFlags = NodeFlags.Visible;

        var listComp = Alloc<AtkComponentList>();
        var objInfo = Alloc<AtkUldComponentInfo>();
        objInfo->ComponentType = ComponentType.List;
        listComp->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)objInfo;
        listComp->AtkComponentBase.UldManager.ObjectCount = 1;
        listComp->ListLength = listLength;
        listComp->AllocatedItemRendererListLength = allocatedLength;

        if (allocatedLength > 0)
        {
            var renderers = AllocArray<AtkComponentList.ListItem>(allocatedLength);
            var itemRenderer = Alloc<AtkComponentListItemRenderer>();
            itemRenderer->ButtonTextNode = rowText;
            renderers[0].AtkComponentListItemRenderer = itemRenderer;
            listComp->ItemRendererList = renderers;
        }

        compNode->Component = &listComp->AtkComponentBase;
        return compNode;
    }

    public static void ChainSiblings(AtkResNode* parent, params AtkTextNode*[] nodes)
    {
        if (nodes.Length == 0)
            return;

        parent->ChildNode = (AtkResNode*)nodes[0];
        for (var i = 0; i < nodes.Length - 1; i++)
            nodes[i]->AtkResNode.NextSiblingNode = (AtkResNode*)nodes[i + 1];
    }

    public void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
    {
        var copy = (byte[])utf8NullTerminated.Clone();
        var ptr = AllocBytes(copy);
        node->NodeText.StringPtr = ptr;
        node->NodeText.BufSize = copy.Length;
        node->NodeText.BufUsed = copy.Length;
        node->NodeText.StringLength = Math.Max(0, copy.Length - 1);
        node->NodeText.IsEmpty = copy.Length <= 1;
        NodeBuffers[(nint)node] = copy;
    }

    public static string ReadNodeText(AtkTextNode* node)
        => Encoding.UTF8.GetString(node->NodeText.AsSpan());

    public void SetNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
    {
        SetTextCalls++;
        WriteRawNodeText(node, utf8NullTerminated);
    }

    public void ResizeNode(AtkTextNode* node)
    {
        ResizeCalls++;
        if (ResizeOverrides.TryGetValue((nint)node, out var size))
        {
            node->Width = size.Width;
            node->Height = size.Height;
            return;
        }

        var buf = NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        node->Width = (ushort)Math.Max(node->Width, Math.Max(0, buf.Length - 1) * 8);
        node->Height = 40;
    }

    public void MeasureNode(AtkTextNode* node, out ushort width, out ushort height)
    {
        var buf = NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        width = (ushort)Math.Max(1, Math.Max(0, buf.Length - 1) * 8);
        height = node->Height > 0 ? node->Height : (ushort)20;
    }

    public DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            SetNodeText,
            ResizeNode,
            MeasureNode,
            static (_, text) => ((ushort)(text.Length * 8), 20)));

    public void Dispose()
    {
        foreach (var ptr in _allocations)
            NativeMemory.Free((void*)ptr);
        _allocations.Clear();
    }
}
