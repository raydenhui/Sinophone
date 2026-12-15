namespace Sinophone.Handlers;

/// <summary>Snapshot of one direct child of <c>ActionDetail</c>'s root node for vertical reflow.</summary>
internal readonly record struct ActionDetailChildLayout(
    uint NodeId,
    float Y,
    ushort Height,
    bool IsDescriptionContainer);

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

        var deltaY = Math.Clamp(
            fittedDescHeight - originalDescHeight,
            -Math.Max(0, rootHeight - MinTooltipHeight),
            MaxExtraDescriptionHeight);
        if (deltaY == 0)
            return 0;

        newRootHeight = (ushort)Math.Clamp(rootHeight + deltaY, MinTooltipHeight, ushort.MaxValue);
        var actualDelta = newRootHeight - rootHeight;
        if (actualDelta == 0)
            return 0;

        var descTopInRoot = descContainerY + descNodeY;
        var englishDescBottomInRoot = descTopInRoot + originalDescHeight;
        var footerThresholdY = englishDescBottomInRoot - 12f;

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
            else if (MathF.Abs(child.Y) <= 1f && Math.Abs((int)child.Height - rootHeight) <= 4)
            {
                var newH = (ushort)Math.Clamp(child.Height + actualDelta, MinTooltipHeight, ushort.MaxValue);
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
            var newBottom = addonY + (int)MathF.Ceiling(newRootHeight * scale);
            if (newBottom > screenHeight)
                newAddonY = (short)Math.Max(0, addonY - (newBottom - screenHeight));
        }

        return actualDelta;
    }
}
