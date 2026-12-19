using Sinophone.Handlers;

namespace Sinophone.Tests;

public class ActionDetailLayoutPolicyTests
{
    private static ActionDetailChildLayout[] CreateStandardChildren(
        ushort descContainerHeight,
        float footerOffset,
        ushort rootHeight)
        =>
        [
            new(2, 0f, 59, IsDescriptionContainer: false),
            new(7, 38f, 21, IsDescriptionContainer: false),
            new(10, 38f, 21, IsDescriptionContainer: false),
            new(13, 60f, 45, IsDescriptionContainer: false),
            new(17, 106f, descContainerHeight, IsDescriptionContainer: true),
            new(20, 102f, 21, IsDescriptionContainer: false),
            new(21, footerOffset, 20, IsDescriptionContainer: false),
            new(27, footerOffset + 17f, 16, IsDescriptionContainer: false),
            new(30, 0f, rootHeight, IsDescriptionContainer: false),
            new(31, 0f, 10, IsDescriptionContainer: false),
            new(32, 0f, rootHeight, IsDescriptionContainer: false),
        ];

    [Fact]
    public void ComputeVerticalReflow_GrowsTooltipAndPushesFootersDownForTallerChinese()
    {
        // Byregot's Blessing style case: 5 English lines (72px) -> 6 Chinese lines (86px), +14px.
        var children = CreateStandardChildren(descContainerHeight: 78, footerOffset: 188f, rootHeight: 234);
        var adjustments = new List<ActionDetailChildAdjustment>();

        var delta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 78,
            descNodeY: 6f,
            originalDescHeight: 72,
            fittedDescHeight: 86,
            rootHeight: 234,
            rootChildren: children,
            addonY: 100,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out var newRootHeight,
            out var newAddonY);

        Assert.Equal(14, delta);
        Assert.Equal((ushort)248, newRootHeight);
        Assert.Equal((short)100, newAddonY);

        var byNodeId = adjustments.ToDictionary(a => children[a.Index].NodeId);
        Assert.Equal(5, byNodeId.Count);
        Assert.Equal((ushort)92, byNodeId[17].AdjustedHeight);
        Assert.Equal(202f, byNodeId[21].AdjustedY);
        Assert.Equal(219f, byNodeId[27].AdjustedY);
        Assert.Equal((ushort)248, byNodeId[30].AdjustedHeight);
        Assert.Equal((ushort)248, byNodeId[32].AdjustedHeight);
        Assert.False(byNodeId.ContainsKey(2));
        Assert.False(byNodeId.ContainsKey(13));
        Assert.False(byNodeId.ContainsKey(20));
        Assert.False(byNodeId.ContainsKey(31));
    }

    [Fact]
    public void ComputeVerticalReflow_ShrinksTooltipAndPullsFootersUpForShorterChinese()
    {
        // Precise Touch style case: 8 English lines (114px) -> 5 Chinese lines (72px), -42px.
        var children = CreateStandardChildren(descContainerHeight: 120, footerOffset: 230f, rootHeight: 276);
        var adjustments = new List<ActionDetailChildAdjustment>();

        var delta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 120,
            descNodeY: 6f,
            originalDescHeight: 114,
            fittedDescHeight: 72,
            rootHeight: 276,
            rootChildren: children,
            addonY: 120,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out var newRootHeight,
            out var newAddonY);

        Assert.Equal(-42, delta);
        Assert.Equal((ushort)234, newRootHeight);
        Assert.Equal((short)120, newAddonY);

        var byNodeId = adjustments.ToDictionary(a => children[a.Index].NodeId);
        Assert.Equal(5, byNodeId.Count);
        Assert.Equal((ushort)78, byNodeId[17].AdjustedHeight);
        Assert.Equal(188f, byNodeId[21].AdjustedY);
        Assert.Equal(205f, byNodeId[27].AdjustedY);
        Assert.Equal((ushort)234, byNodeId[30].AdjustedHeight);
        Assert.Equal((ushort)234, byNodeId[32].AdjustedHeight);
    }

    [Fact]
    public void ComputeVerticalReflow_ReturnsZeroWhenHeightUnchanged()
    {
        var children = CreateStandardChildren(descContainerHeight: 78, footerOffset: 188f, rootHeight: 234);
        var adjustments = new List<ActionDetailChildAdjustment>();

        var delta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 78,
            descNodeY: 6f,
            originalDescHeight: 72,
            fittedDescHeight: 72,
            rootHeight: 234,
            rootChildren: children,
            addonY: 100,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out var newRootHeight,
            out var newAddonY);

        Assert.Equal(0, delta);
        Assert.Equal((ushort)234, newRootHeight);
        Assert.Equal((short)100, newAddonY);
        Assert.Empty(adjustments);
    }

    [Fact]
    public void ComputeVerticalReflow_SkipsShrinkingDefault24PxContainerWhileStillReflowingFootersAndBackground()
    {
        // ULD leaves node 17 at 24px even when node 19 is 114px tall; do not shrink node 17 below 24px.
        var children = CreateStandardChildren(descContainerHeight: 24, footerOffset: 230f, rootHeight: 276);
        var adjustments = new List<ActionDetailChildAdjustment>();

        var delta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 24,
            descNodeY: 6f,
            originalDescHeight: 114,
            fittedDescHeight: 72,
            rootHeight: 276,
            rootChildren: children,
            addonY: 120,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out var newRootHeight,
            out _);

        Assert.Equal(-42, delta);
        Assert.Equal((ushort)234, newRootHeight);

        var byNodeId = adjustments.ToDictionary(a => children[a.Index].NodeId);
        Assert.Equal(4, byNodeId.Count);
        Assert.False(byNodeId.ContainsKey(17));
        Assert.Equal(188f, byNodeId[21].AdjustedY);
        Assert.Equal(205f, byNodeId[27].AdjustedY);
        Assert.Equal((ushort)234, byNodeId[30].AdjustedHeight);
        Assert.Equal((ushort)234, byNodeId[32].AdjustedHeight);
    }

    [Fact]
    public void ComputeVerticalReflow_ClampsAddonYWhenGrowingPastScreenBottomAndLeavesUnchangedWhenShrinking()
    {
        var growChildren = CreateStandardChildren(descContainerHeight: 78, footerOffset: 188f, rootHeight: 234);
        var adjustments = new List<ActionDetailChildAdjustment>();

        var growDelta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 78,
            descNodeY: 6f,
            originalDescHeight: 72,
            fittedDescHeight: 100,
            rootHeight: 234,
            rootChildren: growChildren,
            addonY: 850,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out var grownRootHeight,
            out var clampedAddonY);

        Assert.Equal(28, growDelta);
        Assert.Equal((ushort)262, grownRootHeight);
        Assert.Equal((short)818, clampedAddonY);

        var shrinkChildren = CreateStandardChildren(descContainerHeight: 120, footerOffset: 230f, rootHeight: 276);
        var shrinkDelta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 120,
            descNodeY: 6f,
            originalDescHeight: 114,
            fittedDescHeight: 72,
            rootHeight: 276,
            rootChildren: shrinkChildren,
            addonY: 850,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out var shrunkRootHeight,
            out var shrinkAddonY);

        Assert.Equal(-42, shrinkDelta);
        Assert.Equal((ushort)234, shrunkRootHeight);
        Assert.Equal((short)850, shrinkAddonY);
    }

    [Fact]
    public void ComputeVerticalReflow_ClampsExtremeDeltasToPolicyBounds()
    {
        var children = CreateStandardChildren(descContainerHeight: 78, footerOffset: 188f, rootHeight: 234);
        var adjustments = new List<ActionDetailChildAdjustment>();

        var maxGrowDelta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 78,
            descNodeY: 6f,
            originalDescHeight: 72,
            fittedDescHeight: 500,
            rootHeight: 234,
            rootChildren: children,
            addonY: 100,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out var grownRootHeight,
            out _);

        Assert.Equal(ActionDetailLayoutPolicy.MaxExtraDescriptionHeight, maxGrowDelta);
        Assert.Equal((ushort)(234 + ActionDetailLayoutPolicy.MaxExtraDescriptionHeight), grownRootHeight);

        var minChildren = CreateStandardChildren(descContainerHeight: 220, footerOffset: 330f, rootHeight: 260);
        var maxShrinkDelta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 220,
            descNodeY: 6f,
            originalDescHeight: 250,
            fittedDescHeight: 18,
            rootHeight: 260,
            rootChildren: minChildren,
            addonY: 100,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out var shrunkRootHeight,
            out _);

        Assert.Equal(-(260 - ActionDetailLayoutPolicy.MinTooltipHeight), maxShrinkDelta);
        Assert.Equal(ActionDetailLayoutPolicy.MinTooltipHeight, shrunkRootHeight);
    }

    [Fact]
    public void ComputeVerticalReflow_HandlesScaledViewportClampFloorZeroScreenAndMinGuards()
    {
        var children = CreateStandardChildren(descContainerHeight: 78, footerOffset: 188f, rootHeight: 234);
        var adjustments = new List<ActionDetailChildAdjustment>();

        // addonScale = 1.5f: newRootHeight = 262, Ceiling(262 * 1.5) = 393, 750 + 393 = 1143 > 1080 -> 750 - 63 = 687.
        var scaledDelta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            106f, 78, 6f, 72, 100, 234, children,
            addonY: 750, addonScale: 1.5f, screenHeight: 1080,
            adjustments, out var scaledRootHeight, out var scaledAddonY);
        Assert.Equal(28, scaledDelta);
        Assert.Equal((ushort)262, scaledRootHeight);
        Assert.Equal((short)687, scaledAddonY);

        // Floor clamp at 0 when scaled tooltip exceeds the entire screen height.
        ActionDetailLayoutPolicy.ComputeVerticalReflow(
            106f, 78, 6f, 72, 100, 234, children,
            addonY: 50, addonScale: 1.5f, screenHeight: 300,
            adjustments, out _, out var flooredAddonY);
        Assert.Equal((short)0, flooredAddonY);

        // screenHeight == 0 skips viewport clamp even when growing.
        ActionDetailLayoutPolicy.ComputeVerticalReflow(
            106f, 78, 6f, 72, 100, 234, children,
            addonY: 900, addonScale: 1.5f, screenHeight: 0,
            adjustments, out _, out var unclampedAddonY);
        Assert.Equal((short)900, unclampedAddonY);

        // Below-minimum guards return 0 and leave adjustments empty.
        Assert.Equal(0, ActionDetailLayoutPolicy.ComputeVerticalReflow(
            106f, 78, 6f, originalDescHeight: 11, fittedDescHeight: 40, rootHeight: 234, children,
            addonY: 100, addonScale: 1f, screenHeight: 1080, adjustments, out var r1, out var y1));
        Assert.Empty(adjustments);
        Assert.Equal((ushort)234, r1);
        Assert.Equal((short)100, y1);

        Assert.Equal(0, ActionDetailLayoutPolicy.ComputeVerticalReflow(
            106f, 78, 6f, originalDescHeight: 40, fittedDescHeight: 11, rootHeight: 234, children,
            addonY: 100, addonScale: 1f, screenHeight: 1080, adjustments, out _, out _));
        Assert.Empty(adjustments);

        Assert.Equal(0, ActionDetailLayoutPolicy.ComputeVerticalReflow(
            106f, 78, 6f, originalDescHeight: 40, fittedDescHeight: 60, rootHeight: 47, children,
            addonY: 100, addonScale: 1f, screenHeight: 1080, adjustments, out _, out _));
        Assert.Empty(adjustments);
    }

    [Fact]
    public void ComputeVerticalReflow_PushesOverlappingFooterWhenOriginalDescHeightIsStale()
    {
        // Stale original height (84px) matches fitted Chinese (84px), while game positioned footers
        // for a shorter English description at Y=170 (desc bottom is 106+6+84 = 196).
        var children = CreateStandardChildren(descContainerHeight: 64, footerOffset: 170f, rootHeight: 216);
        var adjustments = new List<ActionDetailChildAdjustment>();

        var delta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 64,
            descNodeY: 6f,
            originalDescHeight: 84,
            fittedDescHeight: 84,
            rootHeight: 216,
            rootChildren: children,
            addonY: 100,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out var newRootHeight,
            out _);

        // Required footer Y is 196 + MinFooterGap (4) = 200 -> 200 - 170 = 30.
        Assert.Equal(30, delta);
        Assert.Equal((ushort)246, newRootHeight);

        var footer21 = Assert.Single(adjustments, a => children[a.Index].NodeId == 21);
        Assert.Equal(200f, footer21.AdjustedY);

        var footer27 = Assert.Single(adjustments, a => children[a.Index].NodeId == 27);
        Assert.Equal(217f, footer27.AdjustedY);
    }

    [Fact]
    public void ComputeVerticalReflow_IgnoresHiddenChildrenWhenCheckingFooterOverlap()
    {
        var baseChildren = CreateStandardChildren(descContainerHeight: 78, footerOffset: 196f, rootHeight: 242);
        var children = new ActionDetailChildLayout[baseChildren.Length + 1];
        baseChildren.CopyTo(children, 0);
        // Hidden placeholder overlapping the description area must not trigger overlap reflow.
        children[^1] = new(99, 140f, 16, IsDescriptionContainer: false, IsVisible: false);

        var adjustments = new List<ActionDetailChildAdjustment>();

        var delta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 78,
            descNodeY: 6f,
            originalDescHeight: 72,
            fittedDescHeight: 72,
            rootHeight: 242,
            rootChildren: children,
            addonY: 100,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out var newRootHeight,
            out _);

        Assert.Equal(0, delta);
        Assert.Equal((ushort)242, newRootHeight);
        Assert.Empty(adjustments);
    }

    [Fact]
    public void ComputeVerticalReflow_ResizesFullHeightFramesWhenRootHeightStaysAtUldDefault()
    {
        // RootNode.Height remains at ULD default 180 while Nodes 30 & 32 hold the live frame height 240.
        var children = CreateStandardChildren(descContainerHeight: 92, footerOffset: 202f, rootHeight: 240);
        var adjustments = new List<ActionDetailChildAdjustment>();

        var delta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 106f,
            descContainerHeight: 92,
            descNodeY: 6f,
            originalDescHeight: 84,
            fittedDescHeight: 56,
            rootHeight: 180,
            rootChildren: children,
            addonY: 100,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out _,
            out _);

        Assert.Equal(-28, delta);

        var comp30 = Assert.Single(adjustments, a => children[a.Index].NodeId == 30);
        Assert.Equal((ushort)212, comp30.AdjustedHeight);

        var frame32 = Assert.Single(adjustments, a => children[a.Index].NodeId == 32);
        Assert.Equal((ushort)212, frame32.AdjustedHeight);

        var footer21 = Assert.Single(adjustments, a => children[a.Index].NodeId == 21);
        Assert.Equal(174f, footer21.AdjustedY);

        var footer27 = Assert.Single(adjustments, a => children[a.Index].NodeId == 27);
        Assert.Equal(191f, footer27.AdjustedY);
    }

    [Fact]
    public void ComputeVerticalReflow_ResizesShorterThanRootDefaultItemDetailFramesWhileSkippingHeaders()
    {
        // Salvaged Necklace on ItemDetail: RootNode stays at ULD default 320 while live frame nodes
        // 102 and 104 are 280px (< 320). Short top headers and hidden groups must stay untouched.
        var children = new ActionDetailChildLayout[]
        {
            new(5, 0f, 61, IsDescriptionContainer: false, IsVisible: true),
            new(7, 0f, 100, IsDescriptionContainer: false, IsVisible: false),
            new(17, 0f, 79, IsDescriptionContainer: false, IsVisible: false),
            new(60, 0f, 137, IsDescriptionContainer: false, IsVisible: false),
            new(40, 80f, 165, IsDescriptionContainer: true, IsVisible: true),
            new(50, 249f, 22, IsDescriptionContainer: false, IsVisible: true),
            new(97, 273f, 20, IsDescriptionContainer: false, IsVisible: true),
            new(102, 0f, 280, IsDescriptionContainer: false, IsVisible: true),
            new(103, 0f, 10, IsDescriptionContainer: false, IsVisible: true),
            new(104, 0f, 280, IsDescriptionContainer: false, IsVisible: true),
        };
        var adjustments = new List<ActionDetailChildAdjustment>();

        var delta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 80f,
            descContainerHeight: 165,
            descNodeY: 8f,
            originalDescHeight: 157,
            fittedDescHeight: 30,
            rootHeight: 320,
            rootChildren: children,
            addonY: 100,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out _,
            out _);

        Assert.Equal(-127, delta);
        var byNodeId = adjustments.ToDictionary(a => children[a.Index].NodeId);
        Assert.Equal((ushort)153, byNodeId[102].AdjustedHeight);
        Assert.Equal((ushort)153, byNodeId[104].AdjustedHeight);
        Assert.Equal(122f, byNodeId[50].AdjustedY);
        Assert.Equal(146f, byNodeId[97].AdjustedY);
        Assert.False(byNodeId.ContainsKey(5));
        Assert.False(byNodeId.ContainsKey(7));
        Assert.False(byNodeId.ContainsKey(17));
        Assert.False(byNodeId.ContainsKey(60));
        Assert.False(byNodeId.ContainsKey(103));
    }

    [Fact]
    public void ComputeVerticalReflow_ResizesMixedLiveAndUldDefaultFrameHeights()
    {
        // Node 102 holds live height 280 while Node 104 stayed at ULD default 320; both must shrink.
        var children = new ActionDetailChildLayout[]
        {
            new(5, 0f, 61, IsDescriptionContainer: false, IsVisible: true),
            new(40, 80f, 165, IsDescriptionContainer: true, IsVisible: true),
            new(50, 249f, 22, IsDescriptionContainer: false, IsVisible: true),
            new(97, 273f, 20, IsDescriptionContainer: false, IsVisible: true),
            new(102, 0f, 280, IsDescriptionContainer: false, IsVisible: true),
            new(103, 0f, 10, IsDescriptionContainer: false, IsVisible: true),
            new(104, 0f, 320, IsDescriptionContainer: false, IsVisible: true),
        };
        var adjustments = new List<ActionDetailChildAdjustment>();

        var delta = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            descContainerY: 80f,
            descContainerHeight: 165,
            descNodeY: 8f,
            originalDescHeight: 157,
            fittedDescHeight: 30,
            rootHeight: 320,
            rootChildren: children,
            addonY: 100,
            addonScale: 1f,
            screenHeight: 1080,
            adjustments,
            out _,
            out _);

        Assert.Equal(-127, delta);
        var byNodeId = adjustments.ToDictionary(a => children[a.Index].NodeId);
        Assert.Equal((ushort)153, byNodeId[102].AdjustedHeight);
        Assert.Equal((ushort)193, byNodeId[104].AdjustedHeight);
        Assert.False(byNodeId.ContainsKey(5));
        Assert.False(byNodeId.ContainsKey(103));
    }
}
