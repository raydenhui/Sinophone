namespace Sinophone.Handlers;

/// <summary>Snapshot of one direct child of <c>ActionDetail</c>'s root node for vertical reflow.</summary>
internal readonly record struct ActionDetailChildLayout(
    uint NodeId,
    float Y,
    ushort Height,
    bool IsDescriptionContainer,
    bool IsVisible = true);

/// <summary>Computed Y/height adjustment for one <c>ActionDetail</c> child node.</summary>
internal readonly record struct ActionDetailChildAdjustment(
    int Index,
    float OriginalY,
    float AdjustedY,
    ushort OriginalHeight,
    ushort AdjustedHeight);

/// <summary>
/// Pure vertical reflow policy for compatible-native <c>ActionDetail</c> tooltips so taller
/// descriptions push footer rows down instead of overlapping, and shorter descriptions pull them
/// up instead of leaving a large gap.
/// </summary>
internal static class ActionDetailLayoutPolicy
{
    public const ushort MaxExtraDescriptionHeight = 160;
    public const ushort MinDescriptionHeight = 12;
    public const ushort MinTooltipHeight = 48;
    public const ushort MinContainerHeight = 24;
    public const float MinFooterGap = 4f;

    /// <summary>
    /// Computes child height/Y adjustments, new root height, and optional viewport-clamped addon Y
    /// when a translated description height differs from the English description height.
    /// </summary>
    public static int ComputeVerticalReflow(
        float descContainerY,
        ushort descContainerHeight,
        float descNodeY,
        ushort originalDescHeight,
        ushort fittedDescHeight,
        ushort rootHeight,
        ReadOnlySpan<ActionDetailChildLayout> rootChildren,
        short addonY,
        float addonScale,
        int screenHeight,
        List<ActionDetailChildAdjustment> adjustments,
        out ushort newRootHeight,
        out short newAddonY)
    {
        adjustments.Clear();
        newRootHeight = rootHeight;
        newAddonY = addonY;

        if (originalDescHeight < MinDescriptionHeight
            || fittedDescHeight < MinDescriptionHeight
            || rootHeight < MinTooltipHeight)
        {
            return 0;
        }

        var descTopInRoot = descContainerY + descNodeY;
        var fittedDescBottomInRoot = descTopInRoot + fittedDescHeight;
        var firstVisibleFooterY = FindFirstVisibleFooterY(rootChildren, descContainerY, descTopInRoot, rootHeight);
        var overlapDelta = !float.IsPositiveInfinity(firstVisibleFooterY)
            ? (int)MathF.Ceiling((fittedDescBottomInRoot + MinFooterGap) - firstVisibleFooterY)
            : 0;

        var rawDelta = fittedDescHeight - originalDescHeight;
        if (overlapDelta > 0 && overlapDelta > rawDelta)
            rawDelta = overlapDelta;

        var deltaY = Math.Clamp(
            rawDelta,
            -Math.Max(0, rootHeight - MinTooltipHeight),
            MaxExtraDescriptionHeight);
        if (deltaY == 0)
            return 0;

        newRootHeight = (ushort)Math.Clamp(rootHeight + deltaY, MinTooltipHeight, ushort.MaxValue);
        var actualDelta = newRootHeight - rootHeight;
        if (actualDelta == 0)
            return 0;

        var englishDescBottomInRoot = descTopInRoot + originalDescHeight;
        var footerThresholdY = MathF.Min(englishDescBottomInRoot - 12f, firstVisibleFooterY);

        var contentBottom = englishDescBottomInRoot;
        for (var i = 0; i < rootChildren.Length; i++)
        {
            ref readonly var child = ref rootChildren[i];
            if (child.IsVisible
                && !child.IsDescriptionContainer
                && child.Y > descContainerY
                && child.Y >= footerThresholdY)
            {
                contentBottom = MathF.Max(contentBottom, child.Y);
            }
        }

        // Frame nodes can be shorter than RootNode.Height when the addon keeps its ULD default height
        // (e.g. ItemDetail leaves RootNode at 320 for shorter tooltips). Match visible full-height
        // backdrops that span down past the description/content while skipping short top header groups.
        var minFrameHeight = Math.Max(
            (int)MathF.Ceiling(descContainerY) + MinDescriptionHeight,
            (int)MathF.Floor(MathF.Min(contentBottom, rootHeight)) - 8);

        var maxAdjustedFrameHeight = 0;
        for (var i = 0; i < rootChildren.Length; i++)
        {
            ref readonly var child = ref rootChildren[i];
            if (child.IsDescriptionContainer)
            {
                if (child.Height >= originalDescHeight)
                {
                    var newH = (ushort)Math.Clamp(child.Height + actualDelta, MinContainerHeight, ushort.MaxValue);
                    if (newH != child.Height)
                        adjustments.Add(new ActionDetailChildAdjustment(i, child.Y, child.Y, child.Height, newH));
                }
            }
            else if (MathF.Abs(child.Y) <= 1f
                     && (Math.Abs((int)child.Height - rootHeight) <= 4
                         || (child.IsVisible && child.Height >= minFrameHeight)))
            {
                var newH = (ushort)Math.Clamp(child.Height + actualDelta, MinTooltipHeight, ushort.MaxValue);
                if (newH > maxAdjustedFrameHeight)
                    maxAdjustedFrameHeight = newH;
                if (newH != child.Height)
                    adjustments.Add(new ActionDetailChildAdjustment(i, child.Y, child.Y, child.Height, newH));
            }
            else if (child.Y > descContainerY && child.Y >= footerThresholdY)
            {
                var newY = MathF.Max(0f, child.Y + actualDelta);
                if (newY != child.Y)
                    adjustments.Add(new ActionDetailChildAdjustment(i, child.Y, newY, child.Height, child.Height));
            }
        }

        if (actualDelta > 0 && screenHeight > 0)
        {
            var scale = addonScale > 0f ? addonScale : 1f;
            var effectiveNewHeight = maxAdjustedFrameHeight > 0
                ? maxAdjustedFrameHeight
                : (int)newRootHeight;
            var newBottom = addonY + (int)MathF.Ceiling(effectiveNewHeight * scale);
            if (newBottom > screenHeight)
                newAddonY = (short)Math.Max(0, addonY - (newBottom - screenHeight));
        }

        return actualDelta;
    }

    private static float FindFirstVisibleFooterY(
        ReadOnlySpan<ActionDetailChildLayout> rootChildren,
        float descContainerY,
        float descTopInRoot,
        ushort rootHeight)
    {
        var minY = float.PositiveInfinity;
        var minFooterY = descTopInRoot + MinDescriptionHeight;
        for (var i = 0; i < rootChildren.Length; i++)
        {
            ref readonly var child = ref rootChildren[i];
            if (!child.IsVisible || child.IsDescriptionContainer)
                continue;

            if (MathF.Abs(child.Y) <= 1f && Math.Abs((int)child.Height - rootHeight) <= 4)
                continue;

            if (child.Y > descContainerY && child.Y >= minFooterY && child.Y < minY)
                minY = child.Y;
        }

        return minY;
    }
}
