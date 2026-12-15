namespace Sinophone.Handlers;

/// <summary>Snapshot of one <c>ActionDetail</c> text node used by node-selection rules.</summary>
internal readonly record struct ActionDetailNodeInfo(
    uint NodeId,
    bool IsVisible,
    bool IsMultiLine,
    bool IsTitle,
    string TrimmedText);

/// <summary>
/// Pure width, wrap-fit, and node-selection rules for multi-line UI text swaps such as
/// <c>ActionDetail</c> and <c>Tooltip</c>.
/// </summary>
internal static class DrawNodeWrapPolicy
{
    public const uint ActionDetailTitleNodeId = 5;
    public const uint ActionDetailCategoryNodeId = 6;
    public const uint ActionDetailDescriptionNodeId = 19;
    public const ushort ActionDetailMinTitleWidth = 120;
    public const ushort ActionDetailDefaultTitleWidth = 306;
    public const ushort ActionDetailDefaultTitleHeight = 30;

    /// <summary>
    /// Controls whether <c>RestoreSwap</c> re-measures text layout after restoring modified styles.
    /// Text-flag-only restores (<c>GrowSingleLine</c>, <c>FitColumnEllipsis</c>) must never re-run
    /// <c>ResizeNodeForCurrentText</c>, or FFXIV shrinks fixed-width ULD nodes to short English words.
    /// </summary>
    public static bool ShouldResizeOnStyleRestore(
        bool fontSizeRestored,
        bool lineSpacingRestored,
        bool skipResize)
        => !skipResize && (fontSizeRestored || lineSpacingRestored);

    /// <summary>
    /// Matches a visible <c>ActionDetail</c> title node against the hovered row's English names,
    /// tolerating line breaks inserted by FFXIV when <c>WordWrap</c> wraps long or narrowed titles.
    /// </summary>
    public static bool MatchesActionTitle(string trimmedNodeText, string? primary, string? secondary)
    {
        if (string.IsNullOrWhiteSpace(trimmedNodeText))
            return false;

        if (!string.IsNullOrWhiteSpace(primary)
            && string.Equals(trimmedNodeText, primary.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(secondary)
            && string.Equals(trimmedNodeText, secondary.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (trimmedNodeText.IndexOfAny(['\r', '\n']) < 0)
            return false;

        var nodeSpan = trimmedNodeText.AsSpan();
        return (!string.IsNullOrWhiteSpace(primary)
                && EqualsIgnoringLineBreaksAndSpaces(nodeSpan, primary.AsSpan().Trim()))
               || (!string.IsNullOrWhiteSpace(secondary)
                   && EqualsIgnoringLineBreaksAndSpaces(nodeSpan, secondary.AsSpan().Trim()));
    }

    /// <summary>
    /// Repairs an <c>ActionDetail</c> title node whose width was previously shrunk by
    /// <c>ResizeNodeForCurrentText</c> below <see cref="ActionDetailMinTitleWidth"/>.
    /// </summary>
    public static bool TryRepairNarrowActionDetailTitleSize(
        ushort currentWidth,
        ushort currentHeight,
        float nodeX,
        float parentWidth,
        out ushort repairedWidth,
        out ushort repairedHeight)
    {
        if (currentWidth >= ActionDetailMinTitleWidth)
        {
            repairedWidth = currentWidth;
            repairedHeight = currentHeight;
            return false;
        }

        var budget = (int)Math.Floor(parentWidth - nodeX - 6f);
        if (budget <= currentWidth && parentWidth > 0f)
        {
            repairedWidth = currentWidth;
            repairedHeight = currentHeight;
            return false;
        }

        var targetWidth = budget > 0
            ? Math.Min(budget, ActionDetailDefaultTitleWidth)
            : ActionDetailDefaultTitleWidth;
        repairedWidth = (ushort)Math.Clamp(targetWidth, currentWidth, ActionDetailDefaultTitleWidth);
        repairedHeight = currentHeight > ActionDetailDefaultTitleHeight
            ? ActionDetailDefaultTitleHeight
            : currentHeight;
        return repairedWidth != currentWidth || repairedHeight != currentHeight;
    }

    private static bool EqualsIgnoringLineBreaksAndSpaces(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        var ia = 0;
        var ib = 0;
        while (true)
        {
            while (ia < a.Length && a[ia] is '\r' or '\n' or ' ')
                ia++;
            while (ib < b.Length && b[ib] is '\r' or '\n' or ' ')
                ib++;

            if (ia >= a.Length || ib >= b.Length)
                return ia >= a.Length && ib >= b.Length;

            if (char.ToUpperInvariant(a[ia]) != char.ToUpperInvariant(b[ib]))
                return false;

            ia++;
            ib++;
        }
    }

    /// <summary>
    /// Selects which node in <c>ActionDetail</c> holds the action description. Uses the ULD
    /// description node (<c>19</c>) directly so short descriptions or metadata suffixes appended by
    /// other plugins to the subtitle (<c>6</c>) or affinity (<c>29</c>) rows are never chosen.
    /// Falls back to the longest visible non-title multi-line node outside nodes 5 and 6 if node
    /// <c>19</c> is unavailable.
    /// </summary>
    public static int SelectActionDetailDescriptionIndex(
        ReadOnlySpan<ActionDetailNodeInfo> nodes,
        Func<string, bool> isMetadataLabel)
    {
        for (var i = 0; i < nodes.Length; i++)
        {
            ref readonly var candidate = ref nodes[i];
            if (candidate.NodeId == ActionDetailDescriptionNodeId
                && candidate.IsVisible
                && !candidate.IsTitle
                && !string.IsNullOrWhiteSpace(candidate.TrimmedText))
            {
                return i;
            }
        }

        var bestIndex = -1;
        var longestLength = 0;
        for (var i = 0; i < nodes.Length; i++)
        {
            ref readonly var candidate = ref nodes[i];
            if (!candidate.IsVisible
                || candidate.IsTitle
                || candidate.NodeId == ActionDetailTitleNodeId
                || candidate.NodeId == ActionDetailCategoryNodeId
                || !candidate.IsMultiLine
                || string.IsNullOrWhiteSpace(candidate.TrimmedText)
                || isMetadataLabel(candidate.TrimmedText))
            {
                continue;
            }

            if (candidate.TrimmedText.Length > longestLength)
            {
                longestLength = candidate.TrimmedText.Length;
                bestIndex = i;
            }
        }

        return bestIndex;
    }
    /// <summary>
    /// Computes the horizontal wrap budget for a multi-line text node. FFXIV shrinks
    /// <c>ActionDetail</c>'s description node width to match short English text; wrapping
    /// Chinese against that shrunk width forces needless line breaks and shrinks the font
    /// even when the tooltip frame has plenty of horizontal room.
    /// </summary>
    public static ushort ComputeWrapWidth(
        ushort originalWidth,
        ushort explicitFitWidth,
        float nodeX,
        float parentWidth,
        float rightSiblingX)
    {
        if (explicitFitWidth > 0)
            return Math.Max(originalWidth, explicitFitWidth);

        var hasParentLimit = parentWidth > nodeX + 32f;
        var rightLimit = hasParentLimit ? parentWidth : float.MaxValue;
        var boundedBySibling = rightSiblingX > nodeX + 8f && rightSiblingX < rightLimit;
        if (boundedBySibling)
            rightLimit = rightSiblingX;

        if (rightLimit == float.MaxValue)
            return originalWidth;

        var rightPadding = boundedBySibling ? 8f : MathF.Max(nodeX, 8f);
        var available = (int)Math.Floor(rightLimit - nodeX - rightPadding);
        if (available > originalWidth)
            return (ushort)Math.Min(available, ushort.MaxValue);

        return originalWidth;
    }

    /// <summary>
    /// Picks the largest font size (and tightest spacing only when needed) whose wrapped
    /// height fits <paramref name="maxHeight"/>. Tightens line spacing slightly at the
    /// native font size before stepping <c>FontSize</c> down.
    /// </summary>
    public static bool TryChooseWrapFit(
        byte originalFontSize,
        byte originalLineSpacing,
        int maxHeight,
        Func<byte, byte, ushort> measureHeight,
        out byte fittedFontSize,
        out byte fittedLineSpacing,
        out ushort fittedHeight)
    {
        var startSize = originalFontSize > 0 ? originalFontSize : (byte)12;
        var minSize = (byte)Math.Min(startSize, (byte)10);

        var height = measureHeight(startSize, originalLineSpacing);
        if (height <= maxHeight)
        {
            fittedFontSize = startSize;
            fittedLineSpacing = originalLineSpacing;
            fittedHeight = height;
            return true;
        }

        if (originalLineSpacing > startSize)
        {
            var minLineSpacingAtFullSize = Math.Max((int)startSize, originalLineSpacing - 2);
            for (var spacing = originalLineSpacing - 1; spacing >= minLineSpacingAtFullSize; spacing--)
            {
                height = measureHeight(startSize, (byte)spacing);
                if (height <= maxHeight)
                {
                    fittedFontSize = startSize;
                    fittedLineSpacing = (byte)spacing;
                    fittedHeight = height;
                    return true;
                }
            }
        }

        for (var size = startSize - 1; size >= minSize; size--)
        {
            var spacing = originalLineSpacing == 0
                ? (byte)0
                : (byte)Math.Max(size + 2, (int)Math.Round(originalLineSpacing * (size / (double)startSize)));

            height = measureHeight((byte)size, spacing);
            if (height <= maxHeight)
            {
                fittedFontSize = (byte)size;
                fittedLineSpacing = spacing;
                fittedHeight = height;
                return true;
            }
        }

        fittedFontSize = originalFontSize;
        fittedLineSpacing = originalLineSpacing;
        fittedHeight = height;
        return false;
    }
}
