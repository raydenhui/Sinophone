namespace Sinophone.Handlers;

internal enum NodeFitMode
{
    GrowSingleLine,
    FitColumnEllipsis,
    WrapMultiLine,
}

/// <summary>
/// Shared PreDraw/PostDraw byte-buffer swapper so compatible-native handlers display Chinese during
/// draw and immediately restore original English text afterwards with zero per-frame allocations.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
internal sealed unsafe class DrawNodeSwapper
{
    private readonly Dictionary<string, AddonState> _addons = new(StringComparer.Ordinal);
    private readonly List<nint> _scratchNodes = [];
    private readonly HashSet<nint> _visitedTextNodes = [];
    private readonly HashSet<nint> _visitedResNodes = [];

    public List<nint> CollectTextNodes(AtkUnitBase* addon)
    {
        _scratchNodes.Clear();
        _visitedTextNodes.Clear();
        _visitedResNodes.Clear();
        if (addon is null)
            return _scratchNodes;

        if (addon->RootNode is not null)
            WalkTree(addon->RootNode, 0);

        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
                VisitNodeAndChildren(addon->UldManager.NodeList[i], 0);
        }

        return _scratchNodes;
    }

    public void AddNode(AtkTextNode* node)
    {
        if (node is null)
            return;

        var address = (nint)node;
        if (_visitedTextNodes.Add(address))
            _scratchNodes.Add(address);
    }

    public void MarkDirty(string addonName)
        => GetOrAddState(addonName).Dirty = true;

    public bool IsDirty(string addonName)
        => !_addons.TryGetValue(addonName, out var state) || state.Dirty;

    public bool HasEntries(string addonName)
        => _addons.TryGetValue(addonName, out var state) && state.Swaps.Count > 0;

    public bool ShouldRetryEmptyScan(string addonName, long minIntervalMs)
    {
        if (!_addons.TryGetValue(addonName, out var state))
            return true;

        if (state.Swaps.Count > 0)
            return false;

        return state.Dirty || Environment.TickCount64 - state.LastScanTickMs >= minIntervalMs;
    }

    public void MarkScanned(string addonName, bool clearDirty = true)
    {
        var state = GetOrAddState(addonName);
        state.LastScanTickMs = Environment.TickCount64;
        if (clearDirty)
            state.Dirty = false;
    }

    public void SwapText(
        string addonName,
        AtkTextNode* node,
        string text,
        NodeFitMode fitMode = NodeFitMode.GrowSingleLine,
        ushort maxWrapExtraHeight = 32)
    {
        if (node is null || string.IsNullOrEmpty(text))
            return;

        var displayKey = text;
        var fittedText = text;
        ushort explicitFitWidth = 0;

        if (fitMode == NodeFitMode.FitColumnEllipsis)
        {
            var maxWidth = ComputeColumnMaxWidth(node, node->Width, node->TextFlags);
            if (maxWidth > 0)
            {
                fittedText = TextFitter.TruncateToFit(
                    text,
                    maxWidth,
                    candidate => AtkTextMeasure.Measure(node, candidate).Width);
                var (measuredW, _) = AtkTextMeasure.Measure(node, fittedText);
                explicitFitWidth = (ushort)Math.Clamp(measuredW, Math.Min((int)node->Width, maxWidth), maxWidth);
            }
        }

        SwapUtf8Core(addonName, node, displayKey, ToNullTerminatedUtf8(fittedText), fitMode, maxWrapExtraHeight, explicitFitWidth);
    }

    public int GetColumnMaxWidth(AtkTextNode* node)
        => node is null ? 0 : ComputeColumnMaxWidth(node, node->Width, node->TextFlags);

    public void SwapUtf8(
        string addonName,
        AtkTextNode* node,
        string displayKey,
        byte[] chineseUtf8,
        NodeFitMode fitMode = NodeFitMode.GrowSingleLine,
        ushort maxWrapExtraHeight = 32,
        ushort explicitFitWidth = 0)
        => SwapUtf8Core(addonName, node, displayKey, chineseUtf8, fitMode, maxWrapExtraHeight, explicitFitWidth);

    private void SwapUtf8Core(
        string addonName,
        AtkTextNode* node,
        string displayKey,
        byte[] chineseUtf8,
        NodeFitMode fitMode,
        ushort maxWrapExtraHeight,
        ushort explicitFitWidth)
    {
        if (node is null || chineseUtf8.Length <= 1)
            return;

        var state = GetOrAddState(addonName);
        var entries = state.Swaps;

        var address = (nint)node;
        if (entries.TryGetValue(address, out var existing))
        {
            if (string.Equals(existing.DisplayKey, displayKey, StringComparison.Ordinal)
                && existing.SkipResize == (fitMode == NodeFitMode.FitColumnEllipsis)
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

        ushort fittedWidth = originalWidth;
        ushort fittedHeight = originalHeight;
        TextFlags fittedFlags = originalFlags;
        var skipResize = fitMode == NodeFitMode.FitColumnEllipsis;

        if (fitMode == NodeFitMode.FitColumnEllipsis)
        {
            fittedFlags = (originalFlags & ~(TextFlags.AutoAdjustNodeSize | TextFlags.WordWrap | TextFlags.MultiLine))
                          | TextFlags.Ellipsis
                          | TextFlags.OverflowHidden;

            node->SetText(chineseUtf8);
            node->TextFlags = fittedFlags;

            if (explicitFitWidth > 0)
            {
                fittedWidth = explicitFitWidth;
            }
            else if ((originalFlags & TextFlags.AutoAdjustNodeSize) != 0)
            {
                var maxWidth = ComputeColumnMaxWidth(node, originalWidth, originalFlags);
                ushort w = 0;
                ushort h = 0;
                node->GetTextDrawSize(&w, &h);
                fittedWidth = (ushort)Math.Clamp(w, originalWidth, maxWidth);
            }

            node->Width = fittedWidth;
            node->Height = originalHeight;
        }
        else if (fitMode == NodeFitMode.GrowSingleLine)
        {
            node->SetText(chineseUtf8);
            node->ResizeNodeForCurrentText();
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
            node->SetText(chineseUtf8);
            node->ResizeNodeForCurrentText();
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
            fittedHeight,
            skipResize);
    }

    /// <summary>
    /// Persistent PreDraw check: when the node already holds our Chinese bytes, does nothing
    /// (zero <c>SetText</c>, zero glyph-cache invalidation). Re-applies only if the game
    /// rewrote the same English bytes, and signals <see langword="true"/> when new text appeared.
    /// </summary>
    public bool SyncForDraw(string addonName)
    {
        if (!_addons.TryGetValue(addonName, out var state) || state.Swaps.Count == 0)
            return false;

        var changedByGame = false;
        foreach (var (address, swap) in state.Swaps)
        {
            var node = (AtkTextNode*)address;
            if (node is null)
                continue;

            var current = node->NodeText.AsSpan();
            if (current.SequenceEqual(swap.ChineseBytes))
                continue;

            if (!current.SequenceEqual(swap.OriginalBytes))
            {
                changedByGame = true;
                continue;
            }

            ApplySwap(node, swap);
        }

        return changedByGame;
    }

    public bool ApplyForDraw(string addonName)
        => SyncForDraw(addonName);

    public void RestoreAfterDraw(string addonName)
    {
        if (!_addons.TryGetValue(addonName, out var state) || state.Swaps.Count == 0)
            return;

        foreach (var (address, swap) in state.Swaps)
        {
            var node = (AtkTextNode*)address;
            if (node is not null)
                RestoreSwap(node, swap);
        }
    }

    public void ClearAddon(string addonName)
    {
        RestoreAfterDraw(addonName);
        if (_addons.TryGetValue(addonName, out var state))
        {
            state.Swaps.Clear();
            state.Dirty = true;
        }
    }

    public void DropAddon(string addonName)
        => _addons.Remove(addonName);

    public void RestoreAll()
    {
        foreach (var addonName in _addons.Keys.ToArray())
            ClearAddon(addonName);
    }

    private AddonState GetOrAddState(string addonName)
    {
        if (!_addons.TryGetValue(addonName, out var state))
        {
            state = new AddonState();
            _addons[addonName] = state;
        }

        return state;
    }

    private static int ComputeColumnMaxWidth(AtkTextNode* node, ushort originalWidth, TextFlags originalFlags)
    {
        var rightLimit = float.MaxValue;
        var parent = node->ParentNode;
        if (parent is not null && parent->Width > node->X + 8f)
            rightLimit = parent->Width;

        var nodeTop = node->Y;
        var nodeBottom = nodeTop + MathF.Max(node->Height, 16f);

        for (var sib = node->PrevSiblingNode; sib is not null; sib = sib->PrevSiblingNode)
        {
            if (IsBlockingRightSibling(node, sib, nodeTop, nodeBottom) && sib->X < rightLimit)
                rightLimit = sib->X;
        }

        for (var sib = node->NextSiblingNode; sib is not null; sib = sib->NextSiblingNode)
        {
            if (IsBlockingRightSibling(node, sib, nodeTop, nodeBottom) && sib->X < rightLimit)
                rightLimit = sib->X;
        }

        var siblingBudget = rightLimit < float.MaxValue
            ? (int)Math.Floor(rightLimit - node->X - 8f)
            : 0;

        if ((originalFlags & TextFlags.AutoAdjustNodeSize) == 0 && originalWidth >= 32)
        {
            return siblingBudget >= 32
                ? Math.Min(originalWidth, siblingBudget)
                : originalWidth;
        }

        return siblingBudget >= 32
            ? Math.Max(originalWidth, siblingBudget)
            : originalWidth >= 32
                ? originalWidth
                : ushort.MaxValue;
    }

    private static bool IsBlockingRightSibling(AtkTextNode* node, AtkResNode* sib, float nodeTop, float nodeBottom)
    {
        if (sib == (AtkResNode*)node || !sib->IsVisible() || sib->X <= node->X + 8f || sib->Width == 0)
            return false;

        var sibTop = sib->Y;
        var sibBottom = sibTop + MathF.Max(sib->Height, 16f);
        return sibTop < nodeBottom && nodeTop < sibBottom;
    }

    private void WalkTree(AtkResNode* node, int depth)
    {
        if (node is null || depth > 24)
            return;

        for (var current = node; current is not null; current = current->NextSiblingNode)
            VisitNodeAndChildren(current, depth);
    }

    private void VisitNodeAndChildren(AtkResNode* node, int depth)
    {
        if (node is null || depth > 24 || !_visitedResNodes.Add((nint)node))
            return;

        if (node->Type == NodeType.Text)
            AddNode(node->GetAsAtkTextNode());

        if ((ushort)node->Type >= 1000)
        {
            var component = ((AtkComponentNode*)node)->Component;
            if (component is not null && component->UldManager.NodeList is not null)
            {
                for (var i = 0; i < component->UldManager.NodeListCount; i++)
                    VisitNodeAndChildren(component->UldManager.NodeList[i], depth + 1);
            }
        }

        if (node->ChildNode is not null)
            WalkTree(node->ChildNode, depth + 1);
    }

    private static void ApplySwap(AtkTextNode* node, NodeSwap swap)
    {
        if (!node->NodeText.AsSpan().SequenceEqual(swap.ChineseBytes))
        {
            node->SetText(swap.ChineseUtf8);
            if (!swap.SkipResize)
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

    private sealed class AddonState
    {
        public Dictionary<nint, NodeSwap> Swaps { get; } = [];
        public bool Dirty { get; set; } = true;
        public long LastScanTickMs { get; set; }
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
        ushort FittedHeight,
        bool SkipResize)
    {
        public ReadOnlySpan<byte> OriginalBytes => OriginalUtf8.AsSpan(0, OriginalUtf8.Length - 1);

        public ReadOnlySpan<byte> ChineseBytes => ChineseUtf8.AsSpan(0, ChineseUtf8.Length - 1);
    }
}
