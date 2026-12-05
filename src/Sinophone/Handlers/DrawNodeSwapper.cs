namespace Sinophone.Handlers;

/// <summary>
/// Shared PreDraw/PostDraw byte-buffer swapper so compatible-native handlers display Chinese during
/// draw and immediately restore original English text afterwards with zero per-frame allocations.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
internal sealed unsafe class DrawNodeSwapper
{
    private readonly Dictionary<string, Dictionary<nint, NodeSwap>> _addons = new(StringComparer.Ordinal);
    private readonly List<nint> _scratchNodes = [];
    private readonly HashSet<nint> _visited = [];

    public List<nint> CollectTextNodes(AtkUnitBase* addon)
    {
        _scratchNodes.Clear();
        _visited.Clear();
        if (addon is null)
            return _scratchNodes;

        if (addon->RootNode is not null)
            Walk(addon->RootNode, 0);

        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
                Walk(addon->UldManager.NodeList[i], 0);
        }

        return _scratchNodes;
    }

    public void AddNode(AtkTextNode* node)
    {
        if (node is null)
            return;

        var address = (nint)node;
        if (_visited.Add(address))
            _scratchNodes.Add(address);
    }

    public void SwapText(string addonName, AtkTextNode* node, string text, bool singleLineGrowWidth, ushort maxWrapExtraHeight = 32)
        => SwapUtf8(addonName, node, text, ToNullTerminatedUtf8(text), singleLineGrowWidth, maxWrapExtraHeight);

    public void SwapUtf8(
        string addonName,
        AtkTextNode* node,
        string displayKey,
        byte[] chineseUtf8,
        bool singleLineGrowWidth,
        ushort maxWrapExtraHeight = 32)
    {
        if (node is null || chineseUtf8.Length <= 1)
            return;

        if (!_addons.TryGetValue(addonName, out var entries))
        {
            entries = new Dictionary<nint, NodeSwap>();
            _addons[addonName] = entries;
        }

        var address = (nint)node;
        if (entries.TryGetValue(address, out var existing))
        {
            if (string.Equals(existing.DisplayKey, displayKey, StringComparison.Ordinal)
                && node->NodeText.AsSpan().SequenceEqual(existing.ChineseBytes))
            {
                ApplySwap(node, existing);
                return;
            }

            if (node->NodeText.AsSpan().SequenceEqual(existing.ChineseBytes))
                RestoreSwap(node, existing);
        }

        var originalSpan = node->NodeText.AsSpan();
        if (originalSpan.IsEmpty)
            return;

        var originalUtf8 = CopyNullTerminated(originalSpan);
        var originalFlags = node->TextFlags;
        var originalWidth = node->Width;
        var originalHeight = node->Height;

        node->SetText(chineseUtf8);
        node->ResizeNodeForCurrentText();

        ushort fittedWidth = originalWidth;
        ushort fittedHeight = originalHeight;
        TextFlags fittedFlags = originalFlags;

        if (singleLineGrowWidth)
        {
            fittedFlags = originalFlags & ~(TextFlags.WordWrap | TextFlags.Ellipsis);
            node->TextFlags = fittedFlags;
            ushort w = 0;
            ushort h = 0;
            node->GetTextDrawSize(&w, &h);
            fittedWidth = w > originalWidth ? w : originalWidth;
            node->Width = fittedWidth;
            node->Height = originalHeight;
        }
        else
        {
            if (node->Height > originalHeight + maxWrapExtraHeight)
            {
                // Multi-line text would overflow the panel; leave original English intact.
                node->TextFlags = originalFlags;
                node->Width = originalWidth;
                node->Height = originalHeight;
                node->SetText(originalUtf8);
                entries.Remove(address);
                return;
            }

            fittedHeight = node->Height > originalHeight ? node->Height : originalHeight;
            node->Width = originalWidth;
            node->Height = fittedHeight;
        }

        entries[address] = new NodeSwap(
            displayKey,
            originalUtf8,
            chineseUtf8,
            originalFlags,
            fittedFlags,
            originalWidth,
            originalHeight,
            fittedWidth,
            fittedHeight);
    }

    public bool ApplyForDraw(string addonName)
    {
        if (!_addons.TryGetValue(addonName, out var entries) || entries.Count == 0)
            return false;

        var changedByGame = false;
        foreach (var (address, swap) in entries)
        {
            var node = (AtkTextNode*)address;
            if (node is null)
                continue;

            var current = node->NodeText.AsSpan();
            if (current.SequenceEqual(swap.ChineseBytes))
            {
                node->TextFlags = swap.FittedFlags;
                node->Width = swap.FittedWidth;
                node->Height = swap.FittedHeight;
                continue;
            }

            if (!current.SequenceEqual(swap.OriginalBytes))
            {
                changedByGame = true;
                continue;
            }

            ApplySwap(node, swap);
        }

        return changedByGame;
    }

    public void RestoreAfterDraw(string addonName)
    {
        if (!_addons.TryGetValue(addonName, out var entries) || entries.Count == 0)
            return;

        foreach (var (address, swap) in entries)
        {
            var node = (AtkTextNode*)address;
            if (node is not null)
                RestoreSwap(node, swap);
        }
    }

    public void ClearAddon(string addonName)
    {
        RestoreAfterDraw(addonName);
        _addons.Remove(addonName);
    }

    public void DropAddon(string addonName)
        => _addons.Remove(addonName);

    public void RestoreAll()
    {
        foreach (var addonName in _addons.Keys.ToArray())
            ClearAddon(addonName);
    }

    private void Walk(AtkResNode* node, int depth)
    {
        if (node is null || depth > 24)
            return;

        for (var current = node; current is not null; current = current->NextSiblingNode)
        {
            if (current->Type == NodeType.Text)
                AddNode(current->GetAsAtkTextNode());

            if ((ushort)current->Type >= 1000)
            {
                var component = ((AtkComponentNode*)current)->Component;
                if (component is not null && component->UldManager.NodeList is not null)
                {
                    for (var i = 0; i < component->UldManager.NodeListCount; i++)
                        Walk(component->UldManager.NodeList[i], depth + 1);
                }
            }

            if (current->ChildNode is not null)
                Walk(current->ChildNode, depth + 1);
        }
    }

    private static void ApplySwap(AtkTextNode* node, NodeSwap swap)
    {
        if (!node->NodeText.AsSpan().SequenceEqual(swap.ChineseBytes))
        {
            node->SetText(swap.ChineseUtf8);
            node->ResizeNodeForCurrentText();
        }

        node->TextFlags = swap.FittedFlags;
        node->Width = swap.FittedWidth;
        node->Height = swap.FittedHeight;
    }

    private static void RestoreSwap(AtkTextNode* node, NodeSwap swap)
    {
        if (!node->NodeText.AsSpan().SequenceEqual(swap.ChineseBytes))
            return;

        node->TextFlags = swap.OriginalFlags;
        node->Width = swap.OriginalWidth;
        node->Height = swap.OriginalHeight;
        node->SetText(swap.OriginalUtf8);
    }

    public static byte[] ToNullTerminatedUtf8(string text)
    {
        var count = Encoding.UTF8.GetByteCount(text);
        var bytes = new byte[count + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    private static byte[] CopyNullTerminated(ReadOnlySpan<byte> span)
    {
        var bytes = new byte[span.Length + 1];
        span.CopyTo(bytes);
        return bytes;
    }

    private sealed record NodeSwap(
        string DisplayKey,
        byte[] OriginalUtf8,
        byte[] ChineseUtf8,
        TextFlags OriginalFlags,
        TextFlags FittedFlags,
        ushort OriginalWidth,
        ushort OriginalHeight,
        ushort FittedWidth,
        ushort FittedHeight)
    {
        public ReadOnlySpan<byte> OriginalBytes => OriginalUtf8.AsSpan(0, OriginalUtf8.Length - 1);

        public ReadOnlySpan<byte> ChineseBytes => ChineseUtf8.AsSpan(0, ChineseUtf8.Length - 1);
    }
}
