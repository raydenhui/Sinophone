namespace Sinophone.Handlers;

/// <summary>
/// Allocation-free 64-bit FNV-1a hashing helpers for ATK node text, list renderers, and addon
/// state signatures on per-frame <c>PreDraw</c> paths.
/// </summary>
internal static unsafe class AtkHash
{
    public const ulong OffsetBasis = 14695981039346656037UL;
    public const ulong Prime = 1099511628211UL;

    public static ulong MixUInt(ulong hash, uint value)
    {
        hash ^= value;
        return hash * Prime;
    }

    public static ulong MixULong(ulong hash, ulong value)
    {
        hash ^= value;
        return hash * Prime;
    }

    public static ulong HashBytes(ReadOnlySpan<byte> bytes)
        => MixBytes(OffsetBasis, bytes);

    public static ulong MixBytes(ulong hash, ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= Prime;
        }

        return hash;
    }

    public static ulong MixUtf8Span(ulong hash, ReadOnlySpan<byte> bytes)
    {
        hash ^= 0xFE;
        hash *= Prime;
        return MixBytes(hash, bytes);
    }

    public static ulong MixNodeText(ulong hash, AtkTextNode* node)
    {
        hash ^= 0xFF;
        hash *= Prime;
        if (node is null)
            return hash;

        return MixBytes(hash, node->NodeText.AsSpan());
    }

    public static ulong MixComponentList(
        ulong hash,
        AtkComponentList* list,
        int maxRows,
        int maxChildNodes = 12,
        bool includeSelectedIndex = true)
    {
        hash = MixUInt(hash, 0xA5);
        if (list is null)
            return hash;

        hash = MixUInt(hash, (uint)list->ListLength);
        hash = MixUInt(hash, (uint)list->FirstVisibleItemIndex);
        hash = MixUInt(hash, (uint)list->ScrollOffset);
        if (includeSelectedIndex)
            hash = MixUInt(hash, (uint)list->SelectedItemIndex);

        if (list->ItemRendererList is null
            || list->ListLength <= 0
            || list->AllocatedItemRendererListLength <= 0)
        {
            return hash;
        }

        var count = Math.Min(Math.Min(list->ListLength, list->AllocatedItemRendererListLength), maxRows);
        for (var i = 0; i < count; i++)
        {
            var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
            if (renderer is null)
                continue;

            hash = MixNodeText(hash, renderer->ButtonTextNode);
            var uld = &renderer->AtkComponentButton.AtkComponentBase.UldManager;
            if (uld->NodeList is not null)
            {
                var nodeLimit = Math.Min((int)uld->NodeListCount, maxChildNodes);
                for (var j = 0; j < nodeLimit; j++)
                {
                    var child = uld->NodeList[j];
                    if (child is not null && child->Type == NodeType.Text)
                        hash = MixNodeText(hash, (AtkTextNode*)child);
                }
            }
        }

        return hash;
    }
}
