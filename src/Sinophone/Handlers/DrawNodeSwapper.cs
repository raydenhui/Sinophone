namespace Sinophone.Handlers;

internal enum NodeFitMode
{
    GrowSingleLine,
    FitColumnEllipsis,
    WrapMultiLine,
    PreserveLayout,
}

internal unsafe delegate void SetNodeTextDelegate(AtkTextNode* node, byte[] utf8NullTerminated);
internal unsafe delegate void ResizeNodeDelegate(AtkTextNode* node);
internal unsafe delegate void MeasureNodeDelegate(AtkTextNode* node, out ushort width, out ushort height);
internal unsafe delegate (ushort Width, ushort Height) MeasureTextDelegate(AtkTextNode* node, string text);

internal sealed unsafe class DrawNodeOperations
{
    public static DrawNodeOperations Default { get; } = new(
        static (node, utf8) => node->SetText(utf8),
        static node => node->ResizeNodeForCurrentText(),
        static (AtkTextNode* node, out ushort width, out ushort height) =>
        {
            ushort w = 0;
            ushort h = 0;
            node->GetTextDrawSize(&w, &h);
            width = w;
            height = h;
        },
        static (node, text) => AtkTextMeasure.Measure(node, text));

    public DrawNodeOperations(
        SetNodeTextDelegate setText,
        ResizeNodeDelegate resizeNode,
        MeasureNodeDelegate measureNode,
        MeasureTextDelegate? measureText = null)
    {
        SetText = setText;
        ResizeNode = resizeNode;
        MeasureNode = measureNode;
        MeasureText = measureText ?? (static (node, text) => AtkTextMeasure.Measure(node, text));
    }

    public SetNodeTextDelegate SetText { get; }
    public ResizeNodeDelegate ResizeNode { get; }
    public MeasureNodeDelegate MeasureNode { get; }
    public MeasureTextDelegate MeasureText { get; }
}

/// <summary>
/// Shared PreDraw/PostDraw byte-buffer swapper so compatible-native handlers display Chinese during
/// draw and immediately restore original English text afterwards with zero per-frame allocations.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
internal sealed unsafe class DrawNodeSwapper
{
    private readonly DrawNodeOperations _ops;
    private readonly Dictionary<string, AddonState> _addons = new(StringComparer.Ordinal);
    private readonly List<nint> _scratchNodes = [];
    private readonly List<nint> _staleScratch = [];
    private readonly HashSet<nint> _visitedTextNodes = [];
    private readonly HashSet<nint> _visitedResNodes = [];

    public DrawNodeSwapper()
        : this(DrawNodeOperations.Default)
    {
    }

    internal DrawNodeSwapper(DrawNodeOperations ops)
    {
        _ops = ops;
    }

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

    /// <summary>
    /// Collects text nodes under a single container subtree without walking sibling trees.
    /// </summary>
    public List<nint> CollectTextNodesFrom(AtkResNode* rootNode)
    {
        _scratchNodes.Clear();
        _visitedTextNodes.Clear();
        _visitedResNodes.Clear();
        if (rootNode is not null)
            VisitNodeAndChildren(rootNode, 0);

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

    public bool BindAddon(string addonName, AtkUnitBase* addon)
    {
        if (addon is null)
            return false;

        var address = (nint)addon;
        var state = GetOrAddState(addonName);
        if (state.AddonAddress != 0 && state.AddonAddress != address)
        {
            // The addon was recreated at a new address; never dereference stale node pointers.
            state.Swaps.Clear();
            state.Defaults.Clear();
            state.Dirty = true;
            state.AddonAddress = address;
            return true;
        }

        state.AddonAddress = address;
        return false;
    }

    /// <summary>
    /// Prunes tracked swaps and style defaults that are no longer in the last collected node set
    /// so recycled list or tree renderers are never dereferenced on later PreDraw/PostDraw calls.
    /// </summary>
    public int PruneToCollectedNodes(string addonName)
        => PruneMissingNodes(addonName, _visitedTextNodes);

    public int PruneMissingNodes(string addonName, IReadOnlySet<nint> liveNodes)
    {
        if (!_addons.TryGetValue(addonName, out var state))
            return 0;

        var removed = PruneDictionary(state.Swaps, liveNodes);
        PruneDictionary(state.Defaults, liveNodes);
        return removed;
    }

    private int PruneDictionary<TValue>(Dictionary<nint, TValue> map, IReadOnlySet<nint> liveNodes)
    {
        if (map.Count == 0)
            return 0;

        _staleScratch.Clear();
        foreach (var address in map.Keys)
        {
            if (!liveNodes.Contains(address))
                _staleScratch.Add(address);
        }

        foreach (var stale in _staleScratch)
            map.Remove(stale);

        return _staleScratch.Count;
    }

    public void MarkDirty(string addonName)
        => GetOrAddState(addonName).Dirty = true;

    public bool IsDirty(string addonName)
        => !_addons.TryGetValue(addonName, out var state) || state.Dirty;

    public bool HasEntries(string addonName)
        => _addons.TryGetValue(addonName, out var state) && state.Swaps.Count > 0;

    public bool HasIntactSwap(string addonName, AtkTextNode* node)
        => node is not null
           && _addons.TryGetValue(addonName, out var state)
           && state.Swaps.TryGetValue((nint)node, out var swap)
           && node->NodeText.AsSpan().SequenceEqual(swap.ChineseBytes);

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
                    candidate => _ops.MeasureText(node, candidate).Width);
                var (measuredW, _) = _ops.MeasureText(node, fittedText);
                explicitFitWidth = (ushort)Math.Clamp(measuredW, Math.Min((int)node->Width, maxWidth), maxWidth);
            }
        }

        SwapUtf8Core(addonName, node, displayKey, ToNullTerminatedUtf8(fittedText), fitMode, maxWrapExtraHeight, explicitFitWidth);
    }

    public int GetColumnMaxWidth(AtkTextNode* node)
        => node is null ? 0 : ComputeColumnMaxWidth(node, node->Width, node->TextFlags);

    public (ushort Width, ushort Height) MeasureText(AtkTextNode* node, string text)
        => node is null ? ((ushort)0, (ushort)0) : _ops.MeasureText(node, text);

    public ushort MeasureCurrentWrappedHeight(AtkTextNode* node)
    {
        if (node is null)
            return 0;

        _ops.MeasureNode(node, out _, out var height);
        return height > 0 ? height : node->Height;
    }

    public bool SwapUtf8(
        string addonName,
        AtkTextNode* node,
        string displayKey,
        byte[] chineseUtf8,
        NodeFitMode fitMode = NodeFitMode.GrowSingleLine,
        ushort maxWrapExtraHeight = 32,
        ushort explicitFitWidth = 0,
        byte[]? compactFallbackUtf8 = null,
        bool allowShrinkHeight = false)
        => SwapUtf8Core(addonName, node, displayKey, chineseUtf8, fitMode, maxWrapExtraHeight, explicitFitWidth, compactFallbackUtf8, allowShrinkHeight);

    private bool SwapUtf8Core(
        string addonName,
        AtkTextNode* node,
        string displayKey,
        byte[] chineseUtf8,
        NodeFitMode fitMode,
        ushort maxWrapExtraHeight,
        ushort explicitFitWidth,
        byte[]? compactFallbackUtf8 = null,
        bool allowShrinkHeight = false)
    {
        if (node is null || chineseUtf8.Length <= 1)
            return false;

        var state = GetOrAddState(addonName);
        var entries = state.Swaps;

        var address = (nint)node;
        if (entries.TryGetValue(address, out var existing))
        {
            var currentSpan = node->NodeText.AsSpan();
            if (string.Equals(existing.DisplayKey, displayKey, StringComparison.Ordinal)
                && existing.FitMode == fitMode
                && (currentSpan.SequenceEqual(existing.ChineseBytes)
                    || currentSpan.SequenceEqual(existing.OriginalBytes)))
            {
                ApplySwap(node, existing);
                return true;
            }

            RestoreSwap(node, existing);
        }

        var originalSpan = node->NodeText.AsSpan();
        if (originalSpan.IsEmpty)
            return false;

        // Cache pristine ULD defaults on first encounter per addon lifetime so reused tooltip
        // nodes (ActionDetail, Tooltip) never inherit a shrunk FontSize from an earlier hover.
        if (!state.Defaults.TryGetValue(address, out var defaults))
        {
            defaults = new NodeStyleDefaults(node->FontSize, node->LineSpacing, node->TextFlags);
            state.Defaults[address] = defaults;
        }

        var originalUtf8 = CopyNullTerminated(originalSpan);
        var originalFlags = defaults.Flags;
        var originalWidth = node->Width;
        var originalHeight = node->Height;
        var originalFontSize = defaults.FontSize;
        var originalLineSpacing = defaults.LineSpacing;

        var chosenUtf8 = chineseUtf8;
        ushort fittedWidth = originalWidth;
        ushort fittedHeight = originalHeight;
        TextFlags fittedFlags = originalFlags;
        byte fittedFontSize = originalFontSize;
        byte fittedLineSpacing = originalLineSpacing;
        var skipResize = fitMode is NodeFitMode.FitColumnEllipsis or NodeFitMode.PreserveLayout;

        if (fitMode == NodeFitMode.FitColumnEllipsis)
        {
            fittedFlags = (originalFlags & ~(TextFlags.AutoAdjustNodeSize | TextFlags.WordWrap | TextFlags.MultiLine))
                          | TextFlags.Ellipsis
                          | TextFlags.OverflowHidden;

            _ops.SetText(node, chosenUtf8);
            node->TextFlags = fittedFlags;

            if (explicitFitWidth > 0)
            {
                fittedWidth = explicitFitWidth;
            }
            else if ((originalFlags & TextFlags.AutoAdjustNodeSize) != 0)
            {
                var maxWidth = ComputeColumnMaxWidth(node, originalWidth, originalFlags);
                _ops.MeasureNode(node, out var w, out _);
                fittedWidth = (ushort)Math.Clamp(w, originalWidth, maxWidth);
            }

            node->Width = fittedWidth;
            node->Height = originalHeight;
        }
        else if (fitMode == NodeFitMode.PreserveLayout)
        {
            // Floating map-canvas labels rely on centered/right-aligned overflow without Ellipsis or
            // OverflowHidden; keep the node's original flags, font size, and dimensions verbatim.
            _ops.SetText(node, chosenUtf8);
            node->TextFlags = originalFlags;
            node->Width = originalWidth;
            node->Height = originalHeight;
        }
        else if (fitMode == NodeFitMode.GrowSingleLine)
        {
            fittedFlags = originalFlags & ~(TextFlags.WordWrap | TextFlags.Ellipsis);
            node->TextFlags = fittedFlags;
            _ops.SetText(node, chosenUtf8);
            _ops.ResizeNode(node);
            _ops.MeasureNode(node, out var w, out _);
            fittedWidth = w > originalWidth ? w : originalWidth;
            node->Width = fittedWidth;
            node->Height = originalHeight;
        }
        else
        {
            var wrapWidth = ComputeWrapWidth(node, originalWidth, explicitFitWidth);
            var maxHeight = originalHeight + maxWrapExtraHeight;
            var fitSucceeded = TryFitWrap(
                node,
                chosenUtf8,
                wrapWidth,
                maxHeight,
                originalFontSize,
                originalLineSpacing,
                out fittedFontSize,
                out fittedLineSpacing,
                out fittedHeight);

            if (!fitSucceeded && compactFallbackUtf8 is { Length: > 1 })
            {
                if (TryFitWrap(
                        node,
                        compactFallbackUtf8,
                        wrapWidth,
                        maxHeight,
                        originalFontSize,
                        originalLineSpacing,
                        out fittedFontSize,
                        out fittedLineSpacing,
                        out fittedHeight))
                {
                    chosenUtf8 = compactFallbackUtf8;
                    fitSucceeded = true;
                }
            }

            if (!fitSucceeded)
            {
                // Multi-line text would overflow the panel; leave original English intact.
                node->FontSize = originalFontSize;
                node->LineSpacing = originalLineSpacing;
                node->TextFlags = originalFlags;
                node->Width = originalWidth;
                node->Height = originalHeight;
                _ops.SetText(node, originalUtf8);
                entries.Remove(address);
                return false;
            }

            fittedWidth = wrapWidth;
            fittedHeight = allowShrinkHeight || fittedHeight > originalHeight ? fittedHeight : originalHeight;
            node->Width = fittedWidth;
            node->Height = fittedHeight;
        }

        entries[address] = new NodeSwap(
            displayKey,
            originalUtf8,
            chosenUtf8,
            originalFlags,
            fittedFlags,
            originalWidth,
            originalHeight,
            fittedWidth,
            fittedHeight,
            originalFontSize,
            fittedFontSize,
            originalLineSpacing,
            fittedLineSpacing,
            fitMode,
            skipResize);
        return true;
    }

    private static ushort ComputeWrapWidth(AtkTextNode* node, ushort originalWidth, ushort explicitFitWidth)
    {
        var parent = node->ParentNode;
        var parentWidth = parent is not null ? (float)parent->Width : 0f;
        var rightLimit = float.MaxValue;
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

        return DrawNodeWrapPolicy.ComputeWrapWidth(originalWidth, explicitFitWidth, node->X, parentWidth, rightLimit);
    }

    private bool TryFitWrap(
        AtkTextNode* node,
        byte[] candidateUtf8,
        ushort wrapWidth,
        int maxHeight,
        byte originalFontSize,
        byte originalLineSpacing,
        out byte fittedFontSize,
        out byte fittedLineSpacing,
        out ushort fittedHeight)
    {
        var address = (nint)node;
        var ops = _ops;
        return DrawNodeWrapPolicy.TryChooseWrapFit(
            originalFontSize,
            originalLineSpacing,
            maxHeight,
            (size, spacing) =>
            {
                var current = (AtkTextNode*)address;
                current->FontSize = size;
                current->LineSpacing = spacing;
                current->Width = wrapWidth;
                ops.SetText(current, candidateUtf8);
                ops.ResizeNode(current);
                return current->Height;
            },
            out fittedFontSize,
            out fittedLineSpacing,
            out fittedHeight);
    }

    /// <summary>
    /// Persistent PreDraw check: when the node already holds our Chinese bytes, does nothing
    /// (zero <c>SetText</c>, zero glyph-cache invalidation). Re-applies only if the game
    /// rewrote the same English bytes (or <see cref="RestoreAfterDraw"/> restored them), and
    /// signals <see langword="true"/> when new text appeared or the addon was recreated.
    /// </summary>
    public bool SyncForDraw(string addonName, AtkUnitBase* addon)
    {
        if (addon is not null && BindAddon(addonName, addon))
            return true;

        return SyncForDraw(addonName);
    }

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

    public bool ApplyForDraw(string addonName, AtkUnitBase* addon)
        => SyncForDraw(addonName, addon);

    public void RestoreAfterDraw(string addonName, AtkUnitBase* addon)
    {
        if (addon is not null && BindAddon(addonName, addon))
            return;

        RestoreAfterDraw(addonName);
    }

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

    public void ClearAddon(string addonName, AtkUnitBase* addon)
    {
        if (addon is not null && BindAddon(addonName, addon))
            return;

        ClearAddon(addonName);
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
        if (sib == (AtkResNode*)node
            || (sib->NodeFlags & NodeFlags.Visible) == 0
            || sib->X <= node->X + 8f
            || sib->Width == 0)
        {
            return false;
        }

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
            AddNode((AtkTextNode*)node);

        if ((ushort)node->Type >= 1000)
        {
            var component = ((AtkComponentNode*)node)->Component;
            if (component is not null)
            {
                if (component->UldManager.RootNode is not null)
                    WalkTree(component->UldManager.RootNode, depth + 1);

                if (component->UldManager.NodeList is not null)
                {
                    for (var i = 0; i < component->UldManager.NodeListCount; i++)
                        VisitNodeAndChildren(component->UldManager.NodeList[i], depth + 1);
                }
            }
        }

        if (node->ChildNode is not null)
            WalkTree(node->ChildNode, depth + 1);
    }

    private void ApplySwap(AtkTextNode* node, NodeSwap swap)
    {
        // FittedWidth and FittedHeight were already measured once in SwapUtf8Core, so re-applying
        // on PreDraw after a PostDraw restore skips ResizeNodeForCurrentText() completely.
        node->FontSize = swap.FittedFontSize;
        node->LineSpacing = swap.FittedLineSpacing;
        node->TextFlags = swap.FittedFlags;
        node->Width = swap.FittedWidth;
        node->Height = swap.FittedHeight;
        if (!node->NodeText.AsSpan().SequenceEqual(swap.ChineseBytes))
            _ops.SetText(node, swap.ChineseUtf8);

        node->TextFlags = swap.FittedFlags;
        node->Width = swap.FittedWidth;
        node->Height = swap.FittedHeight;
    }

    private void RestoreSwap(AtkTextNode* node, NodeSwap swap)
    {
        if (node->NodeText.AsSpan().SequenceEqual(swap.ChineseBytes))
        {
            node->FontSize = swap.OriginalFontSize;
            node->LineSpacing = swap.OriginalLineSpacing;
            node->TextFlags = swap.OriginalFlags;
            node->Width = swap.OriginalWidth;
            node->Height = swap.OriginalHeight;
            _ops.SetText(node, swap.OriginalUtf8);
            return;
        }

        // FFXIV overwrites NodeText on reused tooltip nodes without resetting FontSize or
        // LineSpacing; leave the game's new text alone while restoring any styles we changed.
        var fontSizeRestored = false;
        if (swap.FittedFontSize != swap.OriginalFontSize && node->FontSize == swap.FittedFontSize)
        {
            node->FontSize = swap.OriginalFontSize;
            fontSizeRestored = true;
        }

        var lineSpacingRestored = false;
        if (swap.FittedLineSpacing != swap.OriginalLineSpacing && node->LineSpacing == swap.FittedLineSpacing)
        {
            node->LineSpacing = swap.OriginalLineSpacing;
            lineSpacingRestored = true;
        }

        var flagsRestored = false;
        if (swap.FittedFlags != swap.OriginalFlags && node->TextFlags == swap.FittedFlags)
        {
            node->TextFlags = swap.OriginalFlags;
            flagsRestored = true;
        }

        if ((fontSizeRestored || lineSpacingRestored || flagsRestored)
            && swap.FittedWidth != swap.OriginalWidth
            && node->Width == swap.FittedWidth)
        {
            node->Width = swap.OriginalWidth;
        }

        if (DrawNodeWrapPolicy.ShouldResizeOnStyleRestore(fontSizeRestored, lineSpacingRestored, swap.SkipResize))
        {
            var beforeWidth = node->Width;
            _ops.ResizeNode(node);
            if (node->Width < beforeWidth)
                node->Width = beforeWidth;
        }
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
        public nint AddonAddress { get; set; }
        public Dictionary<nint, NodeSwap> Swaps { get; } = [];
        public Dictionary<nint, NodeStyleDefaults> Defaults { get; } = [];
        public bool Dirty { get; set; } = true;
        public long LastScanTickMs { get; set; }
    }

    private readonly record struct NodeStyleDefaults(
        byte FontSize,
        byte LineSpacing,
        TextFlags Flags);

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
        byte OriginalFontSize,
        byte FittedFontSize,
        byte OriginalLineSpacing,
        byte FittedLineSpacing,
        NodeFitMode FitMode,
        bool SkipResize)
    {
        public ReadOnlySpan<byte> OriginalBytes => OriginalUtf8.AsSpan(0, OriginalUtf8.Length - 1);

        public ReadOnlySpan<byte> ChineseBytes => ChineseUtf8.AsSpan(0, ChineseUtf8.Length - 1);
    }
}
