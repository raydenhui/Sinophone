namespace Sinophone.Handlers;

internal sealed unsafe partial class DrawNodeSwapper
{
    private void FitColumnEllipsis(
        AtkTextNode* node,
        byte[] chosenUtf8,
        TextFlags originalFlags,
        ushort originalWidth,
        ushort originalHeight,
        ushort explicitFitWidth,
        out TextFlags fittedFlags,
        out ushort fittedWidth)
    {
        fittedFlags = (originalFlags & ~(TextFlags.AutoAdjustNodeSize | TextFlags.WordWrap | TextFlags.MultiLine))
                      | TextFlags.Ellipsis
                      | TextFlags.OverflowHidden;
        fittedWidth = originalWidth;

        if (explicitFitWidth > 0)
        {
            // Apply target width and flags before SetText so FFXIV does not truncate NodeText
            // against a narrower originalWidth when Ellipsis is active.
            fittedWidth = explicitFitWidth;
            node->Width = fittedWidth;
            node->Height = originalHeight;
            node->TextFlags = fittedFlags;
            _ops.SetText(node, chosenUtf8);
            node->TextFlags = fittedFlags;
            node->Width = fittedWidth;
            node->Height = originalHeight;
            return;
        }

        if ((originalFlags & TextFlags.AutoAdjustNodeSize) != 0)
        {
            // Clear WordWrap and Ellipsis before SetText + MeasureNode so FFXIV measures the
            // untruncated text width before clamping to the column budget.
            var measureFlags = originalFlags & ~(TextFlags.AutoAdjustNodeSize
                                                 | TextFlags.WordWrap
                                                 | TextFlags.MultiLine
                                                 | TextFlags.Ellipsis
                                                 | TextFlags.OverflowHidden);
            node->TextFlags = measureFlags;
            _ops.SetText(node, chosenUtf8);
            var maxWidth = ComputeColumnMaxWidth(node, originalWidth, originalFlags);
            _ops.MeasureNode(node, out var w, out _);
            fittedWidth = (ushort)Math.Clamp(w, originalWidth, maxWidth);
            node->Width = fittedWidth;
            node->Height = originalHeight;
            node->TextFlags = fittedFlags;
            if (w > fittedWidth)
            {
                _ops.SetText(node, chosenUtf8);
                node->TextFlags = fittedFlags;
                node->Width = fittedWidth;
                node->Height = originalHeight;
            }

            return;
        }

        // Clear WordWrap before SetText so FFXIV does not insert wrap \r bytes that would
        // diverge from ApplySwap (which applies FittedFlags before SetText).
        node->Width = fittedWidth;
        node->Height = originalHeight;
        node->TextFlags = fittedFlags;
        _ops.SetText(node, chosenUtf8);
        node->TextFlags = fittedFlags;
        node->Width = fittedWidth;
        node->Height = originalHeight;
    }

    private void FitPreserveLayout(
        AtkTextNode* node,
        byte[] chosenUtf8,
        TextFlags originalFlags,
        ushort originalWidth,
        ushort originalHeight)
    {
        // Floating map-canvas labels rely on centered/right-aligned overflow without Ellipsis or
        // OverflowHidden; keep the node's original flags, font size, and dimensions verbatim.
        node->TextFlags = originalFlags;
        _ops.SetText(node, chosenUtf8);
        node->TextFlags = originalFlags;
        node->Width = originalWidth;
        node->Height = originalHeight;
    }

    private void FitGrowSingleLine(
        AtkTextNode* node,
        byte[] chosenUtf8,
        TextFlags originalFlags,
        ushort originalWidth,
        ushort originalHeight,
        out TextFlags fittedFlags,
        out ushort fittedWidth)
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

    private bool FitWrapMultiLine(
        AtkTextNode* node,
        ref byte[] chosenUtf8,
        byte[] originalUtf8,
        byte[]? compactFallbackUtf8,
        TextFlags originalFlags,
        ushort originalWidth,
        ushort originalHeight,
        byte originalFontSize,
        byte originalLineSpacing,
        ushort explicitFitWidth,
        ushort maxWrapExtraHeight,
        bool allowShrinkHeight,
        ref bool skipResize,
        out ushort fittedWidth,
        out ushort fittedHeight,
        out byte fittedFontSize,
        out byte fittedLineSpacing)
    {
        // Measure live English rendered height before mutating the node. Container-owned panels
        // like AtkComponentJournalCanvas leave the text node at its stub ULD height (e.g. 22px)
        // while sizing the parent container to the measured draw height.
        _ops.MeasureNode(node, out _, out var originalDrawHeight);
        var wrapWidth = ComputeWrapWidth(node, originalWidth, explicitFitWidth);
        var heightBaseline = Math.Max(originalHeight, originalDrawHeight);
        var maxHeight = heightBaseline + maxWrapExtraHeight;
        var containerOwnsHeight = originalDrawHeight > originalHeight && !allowShrinkHeight;
        node->TextFlags = originalFlags;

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

        if (!fitSucceeded
            && compactFallbackUtf8 is { Length: > 1 }
            && TryFitWrap(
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

        if (!fitSucceeded)
        {
            // Multi-line text would overflow the panel; leave original English intact.
            node->FontSize = originalFontSize;
            node->LineSpacing = originalLineSpacing;
            RestoreOriginalTextWithoutRewrap(
                node,
                originalUtf8,
                originalFlags,
                originalWidth,
                originalHeight,
                _ops.SetText);
            fittedWidth = originalWidth;
            fittedHeight = originalHeight;
            return false;
        }

        if (containerOwnsHeight)
            skipResize = true;

        fittedWidth = wrapWidth;
        fittedHeight = containerOwnsHeight
            ? originalHeight
            : allowShrinkHeight || fittedHeight > originalHeight
                ? fittedHeight
                : originalHeight;
        node->Width = fittedWidth;
        node->Height = fittedHeight;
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

    private void ApplySwap(AtkTextNode* node, NodeSwap swap)
    {
        // FittedWidth and FittedHeight were already measured once in SwapUtf8Core, so re-applying
        // on PreDraw after a PostDraw restore skips ResizeNodeForCurrentText() completely.
        node->FontSize = swap.FittedFontSize;
        node->LineSpacing = swap.FittedLineSpacing;
        node->TextFlags = swap.FittedFlags;
        node->Width = swap.FittedWidth;
        node->Height = swap.FittedHeight;
        if (!node->NodeText.AsSpan().SequenceEqual(swap.AppliedBytes))
        {
            _ops.SetText(node, swap.ChineseUtf8);
            var postSpan = node->NodeText.AsSpan();
            if (!postSpan.SequenceEqual(swap.AppliedBytes))
                swap.AppliedUtf8 = SeStringNodeText.CopyNullTerminated(postSpan);
        }

        node->TextFlags = swap.FittedFlags;
        node->Width = swap.FittedWidth;
        node->Height = swap.FittedHeight;
    }

    internal static unsafe void RestoreOriginalTextWithoutRewrap(
        AtkTextNode* node,
        byte[] originalUtf8,
        TextFlags restoreFlags,
        ushort originalWidth,
        ushort originalHeight,
        SetNodeTextDelegate setText)
    {
        // originalUtf8 already holds the post-WordWrap/Ellipsis bytes FFXIV wrote into NodeText.
        // Clear WordWrap and Ellipsis during SetText so FFXIV does not re-wrap or re-truncate
        // already-wrapped lines (which inserts extra \r breaks on every restore), then restore
        // the original flags and dimensions.
        node->Width = originalWidth;
        node->Height = originalHeight;
        node->TextFlags = restoreFlags & ~(TextFlags.WordWrap | TextFlags.Ellipsis);
        try
        {
            setText(node, originalUtf8);
        }
        finally
        {
            node->TextFlags = restoreFlags;
            node->Width = originalWidth;
            node->Height = originalHeight;
        }
    }

    internal static unsafe void RestoreOriginalTextWithoutRewrap(
        AtkTextNode* node,
        string originalText,
        TextFlags restoreFlags,
        ushort originalWidth,
        ushort originalHeight,
        NativeTextWriter.SetStringNodeTextDelegate setText)
    {
        node->Width = originalWidth;
        node->Height = originalHeight;
        node->TextFlags = restoreFlags & ~(TextFlags.WordWrap | TextFlags.Ellipsis);
        try
        {
            setText(node, originalText);
        }
        finally
        {
            node->TextFlags = restoreFlags;
            node->Width = originalWidth;
            node->Height = originalHeight;
        }
    }

    private void RestoreSwap(AtkTextNode* node, NodeSwap swap)
    {
        if (node->NodeText.AsSpan().SequenceEqual(swap.AppliedBytes))
        {
            node->FontSize = swap.OriginalFontSize;
            node->LineSpacing = swap.OriginalLineSpacing;
            RestoreOriginalTextWithoutRewrap(
                node,
                swap.OriginalUtf8,
                swap.OriginalFlags,
                swap.OriginalWidth,
                swap.OriginalHeight,
                _ops.SetText);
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

        if (swap.FittedFlags != swap.OriginalFlags && node->TextFlags == swap.FittedFlags)
            node->TextFlags = swap.OriginalFlags;

        if (swap.FittedWidth != swap.OriginalWidth && node->Width == swap.FittedWidth)
            node->Width = swap.OriginalWidth;

        if (swap.FittedHeight != swap.OriginalHeight && node->Height == swap.FittedHeight)
            node->Height = swap.OriginalHeight;

        if (DrawNodeWrapPolicy.ShouldResizeOnStyleRestore(fontSizeRestored, lineSpacingRestored, swap.SkipResize))
        {
            var beforeWidth = node->Width;
            _ops.ResizeNode(node);
            if (node->Width < beforeWidth)
                node->Width = beforeWidth;
        }
    }
}
