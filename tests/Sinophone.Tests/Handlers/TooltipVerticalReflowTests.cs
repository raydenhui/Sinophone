using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// Tests <see cref="TooltipVerticalReflow"/> against real allocated <c>AtkUnitBase</c>,
/// <c>AtkResNode</c>, and <c>AtkTextNode</c> trees modeled after <c>AddonItemDetail</c>.
/// </summary>
public sealed unsafe class TooltipVerticalReflowTests : IDisposable
{
    private readonly List<nint> _allocations = [];

    public void Dispose()
    {
        foreach (var ptr in _allocations)
            NativeMemory.Free((void*)ptr);
        _allocations.Clear();
    }

    [Fact]
    public void ApplyAndRestore_ReflowsItemDetailGroupsInnerSiblingsFrameAndViewportClamp()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 760;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->Height = 300;
        addon->RootNode = root;

        // Model AddonItemDetail direct children under RootNode.
        var background = AllocResNode(nodeId: 2, y: 0f, height: 300, parent: root);
        var headerGroup = AllocResNode(nodeId: 10, y: 8f, height: 64, parent: root);
        var descGroup = AllocResNode(nodeId: 20, y: 80f, height: 48, parent: root);
        var shopPriceGroup = AllocResNode(nodeId: 30, y: 132f, height: 22, parent: root);
        var effectsGroup = AllocResNode(nodeId: 40, y: 158f, height: 44, parent: root);
        var bonusesGroup = AllocResNode(nodeId: 50, y: 206f, height: 40, parent: root);
        var craftingGroup = AllocResNode(nodeId: 60, y: 250f, height: 32, parent: root);
        var controlHints = AllocResNode(nodeId: 70, y: 284f, height: 16, parent: root);

        LinkSiblings(root, background, headerGroup, descGroup, shopPriceGroup, effectsGroup, bonusesGroup, craftingGroup, controlHints);

        // Inside DescriptionGroup: DescriptionText + CrafterNameText below it.
        var descText = Alloc<AtkTextNode>();
        descText->AtkResNode.NodeId = 21;
        descText->AtkResNode.ParentNode = descGroup;
        descText->Y = 4f;
        descText->Height = 68; // Chinese wrapped taller than 32px English (+36px).

        var crafterText = AllocResNode(nodeId: 22, y: 38f, height: 16, parent: descGroup);
        LinkSiblings(descGroup, (AtkResNode*)descText, crafterText);

        var reflow = new TooltipVerticalReflow();
        var delta = reflow.Apply(
            addon,
            descText,
            originalDescHeight: 32,
            fittedDescHeight: 68,
            screenHeight: 1080,
            explicitDescContainer: descGroup);

        Assert.Equal(36, delta);
        Assert.True(reflow.HasActiveReflow);
        Assert.Equal((ushort)336, root->Height);
        // 760 + 336 = 1096 > 1080 -> clamped up by 16px to 744.
        Assert.Equal((short)744, addon->Y);

        Assert.Equal((ushort)336, background->Height);
        Assert.Equal(8f, headerGroup->Y);
        Assert.Equal((ushort)84, descGroup->Height);
        Assert.Equal(74f, crafterText->Y);
        Assert.Equal(168f, shopPriceGroup->Y);
        Assert.Equal(194f, effectsGroup->Y);
        Assert.Equal(242f, bonusesGroup->Y);
        Assert.Equal(286f, craftingGroup->Y);
        Assert.Equal(320f, controlHints->Y);

        // Simulate game resetting layout on a redraw frame; ReapplyIfReset restores our reflow.
        root->Height = 300;
        addon->Y = 760;
        shopPriceGroup->Y = 132f;
        crafterText->Y = 38f;
        reflow.ReapplyIfReset(addon, _ => true);

        Assert.Equal((ushort)336, root->Height);
        Assert.Equal((short)744, addon->Y);
        Assert.Equal(168f, shopPriceGroup->Y);
        Assert.Equal(74f, crafterText->Y);

        // Full restore puts every node, container, root height, and addon Y back verbatim.
        reflow.Restore(addon, _ => true);

        Assert.False(reflow.HasActiveReflow);
        Assert.Equal((ushort)300, root->Height);
        Assert.Equal((short)760, addon->Y);
        Assert.Equal((ushort)300, background->Height);
        Assert.Equal(8f, headerGroup->Y);
        Assert.Equal((ushort)48, descGroup->Height);
        Assert.Equal(38f, crafterText->Y);
        Assert.Equal(132f, shopPriceGroup->Y);
        Assert.Equal(158f, effectsGroup->Y);
        Assert.Equal(206f, bonusesGroup->Y);
        Assert.Equal(250f, craftingGroup->Y);
        Assert.Equal(284f, controlHints->Y);
    }

    [Fact]
    public void Apply_HandlesNestedDescriptionContainerAndInnerFullHeightComponentNodes()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 100;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->Height = 240;
        addon->RootNode = root;

        // Full-height component node (Type >= 1000) containing an inner NineGrid at full height.
        var frameComponentNode = Alloc<AtkComponentNode>();
        frameComponentNode->AtkResNode.NodeId = 3;
        frameComponentNode->AtkResNode.Type = (NodeType)1001;
        frameComponentNode->AtkResNode.ParentNode = root;
        frameComponentNode->AtkResNode.Y = 0f;
        frameComponentNode->AtkResNode.Height = 240;

        var innerFrameNode = AllocResNode(nodeId: 4, y: 0f, height: 240, parent: null);
        var component = Alloc<AtkComponentBase>();
        var nodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)sizeof(AtkResNode*));
        _allocations.Add((nint)nodeList);
        nodeList[0] = innerFrameNode;
        component->UldManager.NodeList = nodeList;
        component->UldManager.NodeListCount = 1;
        frameComponentNode->Component = component;

        var outerBody = AllocResNode(nodeId: 10, y: 60f, height: 120, parent: root);
        var nestedDescGroup = AllocResNode(nodeId: 11, y: 12f, height: 80, parent: outerBody);
        var footer = AllocResNode(nodeId: 20, y: 190f, height: 30, parent: root);
        LinkSiblings(root, (AtkResNode*)frameComponentNode, outerBody, footer);
        LinkSiblings(outerBody, nestedDescGroup);

        var descText = Alloc<AtkTextNode>();
        descText->AtkResNode.NodeId = 12;
        descText->AtkResNode.ParentNode = nestedDescGroup;
        descText->Y = 4f;
        descText->Height = 40; // Shorter than 70px English (-30px).
        LinkSiblings(nestedDescGroup, (AtkResNode*)descText);

        var reflow = new TooltipVerticalReflow();
        var delta = reflow.Apply(addon, descText, originalDescHeight: 70, fittedDescHeight: 40, screenHeight: 1080);

        Assert.Equal(-30, delta);
        Assert.Equal((ushort)210, root->Height);
        Assert.Equal((ushort)210, frameComponentNode->AtkResNode.Height);
        Assert.Equal((ushort)210, innerFrameNode->Height);
        Assert.Equal((ushort)90, outerBody->Height);
        Assert.Equal(160f, footer->Y);

        reflow.Restore(addon, _ => true);
        Assert.Equal((ushort)240, root->Height);
        Assert.Equal((ushort)240, frameComponentNode->AtkResNode.Height);
        Assert.Equal((ushort)240, innerFrameNode->Height);
        Assert.Equal((ushort)120, outerBody->Height);
        Assert.Equal(190f, footer->Y);
    }

    [Fact]
    public void Restore_SkipsTouchingNodesWhenAddonAddressDiffersOrSwapNoLongerIntact()
    {
        var addon = Alloc<AtkUnitBase>();
        var otherAddon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Height = 200;
        addon->RootNode = root;

        var descGroup = AllocResNode(nodeId: 10, y: 60f, height: 50, parent: root);
        var footer = AllocResNode(nodeId: 20, y: 120f, height: 20, parent: root);
        LinkSiblings(root, descGroup, footer);

        var descText = Alloc<AtkTextNode>();
        descText->AtkResNode.ParentNode = descGroup;
        descText->Y = 4f;
        descText->Height = 56;
        LinkSiblings(descGroup, (AtkResNode*)descText);

        var reflow = new TooltipVerticalReflow();
        Assert.Equal(24, reflow.Apply(addon, descText, originalDescHeight: 32, fittedDescHeight: 56, screenHeight: 1080));
        Assert.Equal(144f, footer->Y);

        // Wrong addon address: must drop state without modifying footer.
        reflow.Restore(otherAddon, _ => true);
        Assert.False(reflow.HasActiveReflow);
        Assert.Equal(144f, footer->Y);

        // Re-apply and test swap-not-intact guard.
        footer->Y = 120f;
        root->Height = 200;
        descGroup->Height = 50;
        Assert.Equal(24, reflow.Apply(addon, descText, originalDescHeight: 32, fittedDescHeight: 56, screenHeight: 1080));
        reflow.Restore(addon, _ => false);
        Assert.False(reflow.HasActiveReflow);
        Assert.Equal(144f, footer->Y);
    }

    [Fact]
    public void Apply_ClearsPriorStateWhenDeltaIsZeroSoStaleReflowIsNeverReapplied()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 100;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->Height = 200;
        addon->RootNode = root;

        var descGroup = AllocResNode(nodeId: 10, y: 60f, height: 50, parent: root);
        var footer = AllocResNode(nodeId: 20, y: 120f, height: 20, parent: root);
        LinkSiblings(root, descGroup, footer);

        var descText = Alloc<AtkTextNode>();
        descText->AtkResNode.ParentNode = descGroup;
        descText->Y = 4f;
        descText->Height = 56;
        LinkSiblings(descGroup, (AtkResNode*)descText);

        var reflow = new TooltipVerticalReflow();
        Assert.Equal(24, reflow.Apply(addon, descText, originalDescHeight: 32, fittedDescHeight: 56, screenHeight: 1080));
        Assert.True(reflow.HasActiveReflow);
        Assert.Equal(144f, footer->Y);

        // Simulate hovering to a second item whose game layout reset and whose Chinese height matches English (deltaY == 0).
        root->Height = 200;
        descGroup->Height = 50;
        footer->Y = 120f;
        descText->Height = 32;

        Assert.Equal(0, reflow.Apply(addon, descText, originalDescHeight: 32, fittedDescHeight: 32, screenHeight: 1080));
        Assert.False(reflow.HasActiveReflow);

        // ReapplyIfReset must be a no-op and never re-apply the prior item's +24px shift.
        reflow.ReapplyIfReset(addon, _ => true);
        Assert.Equal((ushort)200, root->Height);
        Assert.Equal((ushort)50, descGroup->Height);
        Assert.Equal(120f, footer->Y);
    }

    [Fact]
    public void ReapplyIfReset_ReflowsWhenInitialDeltaWasZeroButGameLaterOverlapsFooter()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 100;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->Height = 200;
        addon->RootNode = root;

        var descGroup = AllocResNode(nodeId: 10, y: 60f, height: 50, parent: root);
        var footer = AllocResNode(nodeId: 20, y: 128f, height: 20, parent: root);
        LinkSiblings(root, descGroup, footer);

        var descText = Alloc<AtkTextNode>();
        descText->AtkResNode.ParentNode = descGroup;
        descText->Y = 4f;
        descText->Height = 56;
        LinkSiblings(descGroup, (AtkResNode*)descText);

        var reflow = new TooltipVerticalReflow();
        Assert.Equal(0, reflow.Apply(addon, descText, originalDescHeight: 56, fittedDescHeight: 56, screenHeight: 1080));
        Assert.False(reflow.HasActiveReflow);

        // Late-frame game layout places footer at Y=90 under a 56px Chinese description (bottom = 60+4+56 = 120).
        footer->Y = 90f;
        reflow.ReapplyIfReset(addon, _ => true);

        // Required footer Y is 120 + MinFooterGap (4) = 124 -> +34px delta.
        Assert.True(reflow.HasActiveReflow);
        Assert.Equal(124f, footer->Y);
        Assert.Equal((ushort)234, root->Height);

        reflow.Restore(addon, _ => true);
        Assert.False(reflow.HasActiveReflow);
        Assert.Equal(90f, footer->Y);
        Assert.Equal((ushort)200, root->Height);
    }

    [Fact]
    public void Apply_IgnoresHiddenSiblingNodesWhenCheckingFooterOverlap()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 100;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->Height = 200;
        addon->RootNode = root;

        var descGroup = AllocResNode(nodeId: 10, y: 60f, height: 50, parent: root);
        descGroup->NodeFlags = NodeFlags.Visible;
        var hiddenChild = AllocResNode(nodeId: 15, y: 76f, height: 16, parent: root);
        hiddenChild->NodeFlags = 0;
        var visibleFooter = AllocResNode(nodeId: 20, y: 120f, height: 20, parent: root);
        visibleFooter->NodeFlags = NodeFlags.Visible;
        LinkSiblings(root, descGroup, hiddenChild, visibleFooter);

        var descText = Alloc<AtkTextNode>();
        descText->AtkResNode.ParentNode = descGroup;
        descText->Y = 4f;
        descText->Height = 40;
        LinkSiblings(descGroup, (AtkResNode*)descText);

        var reflow = new TooltipVerticalReflow();
        Assert.Equal(0, reflow.Apply(addon, descText, originalDescHeight: 40, fittedDescHeight: 40, screenHeight: 1080));
        Assert.False(reflow.HasActiveReflow);
        Assert.Equal(120f, visibleFooter->Y);
    }

    [Fact]
    public void ReapplyIfReset_RecomputesReflowWhenGameMovesFooterToNewOverlappingPosition()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 100;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->Height = 200;
        addon->RootNode = root;

        var descGroup = AllocResNode(nodeId: 10, y: 60f, height: 50, parent: root);
        var footer = AllocResNode(nodeId: 20, y: 120f, height: 20, parent: root);
        LinkSiblings(root, descGroup, footer);

        var descText = Alloc<AtkTextNode>();
        descText->AtkResNode.ParentNode = descGroup;
        descText->Y = 4f;
        descText->Height = 56;
        LinkSiblings(descGroup, (AtkResNode*)descText);

        var reflow = new TooltipVerticalReflow();
        Assert.Equal(24, reflow.Apply(addon, descText, originalDescHeight: 32, fittedDescHeight: 56, screenHeight: 1080));
        Assert.Equal(144f, footer->Y);
        Assert.True(reflow.HasActiveReflow);

        // Simulate FFXIV running a late layout pass that moves footer->Y to 95 (neither 120 nor 144) and root->Height to 190.
        footer->Y = 95f;
        root->Height = 190;
        reflow.ReapplyIfReset(addon, _ => true);

        Assert.True(reflow.HasActiveReflow);
        Assert.Equal(124f, footer->Y);
        Assert.Equal((ushort)219, root->Height);

        reflow.Restore(addon, _ => true);
        Assert.False(reflow.HasActiveReflow);
        Assert.Equal(95f, footer->Y);
        Assert.Equal((ushort)190, root->Height);
    }

    [Fact]
    public void Apply_WalksPrevSiblingChainFromChildNodeLikeLiveFfxivUld()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 100;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->NodeId = 1;
        root->Height = 200;
        addon->RootNode = root;

        var descGroup = AllocResNode(nodeId: 17, y: 106f, height: 64, parent: root);
        var footer = AllocResNode(nodeId: 21, y: 174f, height: 20, parent: root);

        var frameComp = Alloc<AtkComponentNode>();
        frameComp->AtkResNode.NodeId = 30;
        frameComp->AtkResNode.Type = (NodeType)1001;
        frameComp->AtkResNode.ParentNode = root;
        frameComp->AtkResNode.Y = 0f;
        frameComp->AtkResNode.Height = 200;

        var innerNineGrid = AllocResNode(nodeId: 2, y: 0f, height: 200, parent: null);
        var component = Alloc<AtkComponentBase>();
        var compNodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)sizeof(AtkResNode*));
        _allocations.Add((nint)compNodeList);
        compNodeList[0] = innerNineGrid;
        component->UldManager.NodeList = compNodeList;
        component->UldManager.NodeListCount = 1;
        frameComp->Component = component;

        var bgCollision = AllocResNode(nodeId: 32, y: 0f, height: 200, parent: root);

        // Link root's children strictly backwards via PrevSiblingNode with NextSiblingNode == null,
        // matching live FFXIV ULD widgets where RootNode->ChildNode is the highest-id child (Node 32).
        LinkPrevSiblingsOnly(root, bgCollision, (AtkResNode*)frameComp, footer, descGroup);

        var descText = Alloc<AtkTextNode>();
        descText->AtkResNode.NodeId = 19;
        descText->AtkResNode.ParentNode = descGroup;
        descText->Y = 6f;
        descText->Height = 84;
        var innerSibling = AllocResNode(nodeId: 18, y: 66f, height: 14, parent: descGroup);
        LinkPrevSiblingsOnly(descGroup, innerSibling, (AtkResNode*)descText);

        var reflow = new TooltipVerticalReflow();

        // 1. Growing (+28px): footer, full-height component/inner NineGrid/collision, inner sibling, and DrawFlags must update.
        var growDelta = reflow.Apply(addon, descText, originalDescHeight: 56, fittedDescHeight: 84, screenHeight: 1080);
        Assert.Equal(28, growDelta);
        Assert.Equal(202f, footer->Y);
        Assert.Equal(94f, innerSibling->Y);
        Assert.Equal((ushort)228, root->Height);
        Assert.Equal((ushort)228, frameComp->AtkResNode.Height);
        Assert.Equal((ushort)228, innerNineGrid->Height);
        Assert.Equal((ushort)228, bgCollision->Height);
        Assert.True((footer->DrawFlags & 1u) != 0);
        Assert.True((innerNineGrid->DrawFlags & 1u) != 0);

        // 2. Restore returns every node cleanly to pre-reflow dimensions.
        reflow.Restore(addon, _ => true);
        Assert.Equal(174f, footer->Y);
        Assert.Equal(66f, innerSibling->Y);
        Assert.Equal((ushort)200, root->Height);
        Assert.Equal((ushort)200, frameComp->AtkResNode.Height);
        Assert.Equal((ushort)200, innerNineGrid->Height);
        Assert.Equal((ushort)200, bgCollision->Height);

        // 3. Shrinking (-28px): taller English tooltip -> shorter Chinese description pulls footer and shrinks frame.
        root->Height = 228;
        descGroup->Height = 104;
        footer->Y = 216f;
        frameComp->AtkResNode.Height = 228;
        innerNineGrid->Height = 228;
        bgCollision->Height = 228;
        descText->Height = 70;

        var shrinkDelta = reflow.Apply(addon, descText, originalDescHeight: 98, fittedDescHeight: 70, screenHeight: 1080);
        Assert.Equal(-28, shrinkDelta);
        Assert.Equal(188f, footer->Y);
        Assert.Equal((ushort)200, root->Height);
        Assert.Equal((ushort)200, frameComp->AtkResNode.Height);
        Assert.Equal((ushort)200, innerNineGrid->Height);
        Assert.Equal((ushort)200, bgCollision->Height);
    }

    [Fact]
    public void ReapplyIfReset_PreservesOriginalDimensionsOnPartialFooterShiftAndZeroDeltaRecompute()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 100;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->NodeId = 1;
        root->Height = 200;
        addon->RootNode = root;

        var descGroup = AllocResNode(nodeId: 10, y: 60f, height: 50, parent: root);
        descGroup->NodeFlags = NodeFlags.Visible;
        var footer1 = AllocResNode(nodeId: 20, y: 120f, height: 20, parent: root);
        footer1->NodeFlags = NodeFlags.Visible;
        var footer2 = AllocResNode(nodeId: 21, y: 95f, height: 20, parent: root);
        footer2->NodeFlags = 0; // Initially hidden.
        LinkSiblings(root, descGroup, footer1, footer2);

        var descText = Alloc<AtkTextNode>();
        descText->AtkResNode.ParentNode = descGroup;
        descText->Y = 4f;
        descText->Height = 56;
        LinkSiblings(descGroup, (AtkResNode*)descText);

        var reflow = new TooltipVerticalReflow();
        Assert.Equal(24, reflow.Apply(addon, descText, originalDescHeight: 32, fittedDescHeight: 56, screenHeight: 1080));
        Assert.Equal((ushort)224, root->Height);
        Assert.Equal((ushort)74, descGroup->Height);
        Assert.Equal(144f, footer1->Y);

        // Partial shift: FFXIV reveals footer2 at overlapping Y=95; SyncLayoutState brings footer2 to 119
        // and the overlap check adds +5px on top of the active +24px reflow (total +29px).
        footer2->NodeFlags = NodeFlags.Visible;
        footer2->Y = 95f;
        reflow.ReapplyIfReset(addon, _ => true);

        // Required footer Y is 60 + 4 + 56 + 4 = 124 -> +5px extra delta on top of +24px.
        Assert.True(reflow.HasActiveReflow);
        Assert.Equal(124f, footer2->Y);
        Assert.Equal(149f, footer1->Y);
        Assert.Equal((ushort)229, root->Height);
        Assert.Equal((ushort)79, descGroup->Height);

        // Restore must return root, descGroup, footer1, and footer2 all the way back to their TRUE pre-reflow values (200, 50, 120, 95), not 224/74/144/119.
        reflow.Restore(addon, _ => true);
        Assert.False(reflow.HasActiveReflow);
        Assert.Equal((ushort)200, root->Height);
        Assert.Equal((ushort)50, descGroup->Height);
        Assert.Equal(120f, footer1->Y);
        Assert.Equal(95f, footer2->Y);

        // Zero-delta recompute edge case: if Apply returns 0 during ReapplyIfReset, prior _state must NOT be dropped.
        footer2->NodeFlags = 0;
        Assert.Equal(24, reflow.Apply(addon, descText, originalDescHeight: 32, fittedDescHeight: 56, screenHeight: 1080));
        Assert.True(reflow.HasActiveReflow);
        footer2->NodeFlags = NodeFlags.Visible;
        footer2->Y = 76f;
        descText->Height = 8; // Below MinDescriptionHeight (12) so recomputed Apply returns 0.
        // Footer2 at Y=76 overlaps descBottom=72+4=76? Set footer2->Y=75 to trigger HasOverlappingFooter with minFooterY=76? Set descText->Height=10 so minFooterY=76, required=78, footer2=76 triggers HasOverlappingFooter while ComputeVerticalReflow returns 0!
        descText->Height = 10;
        footer2->Y = 76f;
        reflow.ReapplyIfReset(addon, _ => true);
        Assert.True(reflow.HasActiveReflow);

        reflow.Restore(addon, _ => true);
        Assert.Equal((ushort)200, root->Height);
        Assert.Equal((ushort)50, descGroup->Height);
        Assert.Equal(120f, footer1->Y);
    }

    [Fact]
    public void ApplyAndRestore_ShrinksItemDetailFramesShorterThanRootUldDefault()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 100;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->NodeId = 1;
        root->Height = 320;
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        var header = AllocResNode(nodeId: 5, y: 0f, height: 61, parent: root);
        header->NodeFlags = NodeFlags.Visible;
        var descGroup = AllocResNode(nodeId: 40, y: 80f, height: 165, parent: root);
        descGroup->NodeFlags = NodeFlags.Visible;
        var controlHints = AllocResNode(nodeId: 97, y: 273f, height: 20, parent: root);
        controlHints->NodeFlags = NodeFlags.Visible;

        var frameComp = Alloc<AtkComponentNode>();
        frameComp->AtkResNode.NodeId = 102;
        frameComp->AtkResNode.Type = (NodeType)1001;
        frameComp->AtkResNode.ParentNode = root;
        frameComp->AtkResNode.Y = 0f;
        frameComp->AtkResNode.Height = 280;
        frameComp->AtkResNode.NodeFlags = NodeFlags.Visible;

        var innerNineGrid = AllocResNode(nodeId: 2, y: 0f, height: 280, parent: null);
        var component = Alloc<AtkComponentBase>();
        var compNodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)sizeof(AtkResNode*));
        _allocations.Add((nint)compNodeList);
        compNodeList[0] = innerNineGrid;
        component->UldManager.NodeList = compNodeList;
        component->UldManager.NodeListCount = 1;
        frameComp->Component = component;

        var collision = AllocResNode(nodeId: 104, y: 0f, height: 280, parent: root);
        collision->NodeFlags = NodeFlags.Visible;

        LinkPrevSiblingsOnly(root, collision, (AtkResNode*)frameComp, controlHints, descGroup, header);

        var descText = Alloc<AtkTextNode>();
        descText->AtkResNode.NodeId = 42;
        descText->AtkResNode.ParentNode = descGroup;
        descText->Y = 8f;
        descText->Height = 30;
        LinkPrevSiblingsOnly(descGroup, (AtkResNode*)descText);

        var reflow = new TooltipVerticalReflow();
        var delta = reflow.Apply(addon, descText, originalDescHeight: 157, fittedDescHeight: 30, screenHeight: 1080, explicitDescContainer: descGroup);

        Assert.Equal(-127, delta);
        Assert.Equal((ushort)193, root->Height);
        Assert.Equal((ushort)61, header->Height);
        Assert.Equal(146f, controlHints->Y);
        Assert.Equal((ushort)153, frameComp->AtkResNode.Height);
        Assert.Equal((ushort)153, innerNineGrid->Height);
        Assert.Equal((ushort)153, collision->Height);
        Assert.True((frameComp->AtkResNode.DrawFlags & 1u) != 0);
        Assert.True((innerNineGrid->DrawFlags & 1u) != 0);
        Assert.True((collision->DrawFlags & 1u) != 0);

        reflow.Restore(addon, _ => true);
        Assert.Equal((ushort)320, root->Height);
        Assert.Equal((ushort)61, header->Height);
        Assert.Equal(273f, controlHints->Y);
        Assert.Equal((ushort)280, frameComp->AtkResNode.Height);
        Assert.Equal((ushort)280, innerNineGrid->Height);
        Assert.Equal((ushort)280, collision->Height);
    }

    [Fact]
    public void ReapplyIfReset_WhenRecomputeRejectsStructurally_PreservesTargetSnapshot()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 100;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->NodeId = 1;
        root->Height = 200;
        addon->RootNode = root;

        var descGroup = AllocResNode(nodeId: 10, y: 60f, height: 50, parent: root);
        descGroup->NodeFlags = NodeFlags.Visible;
        var footer = AllocResNode(nodeId: 20, y: 120f, height: 20, parent: root);
        footer->NodeFlags = NodeFlags.Visible;
        LinkSiblings(root, descGroup, footer);

        var descText = Alloc<AtkTextNode>();
        descText->Y = 4f;
        descText->Height = 56;
        LinkSiblings(descGroup, (AtkResNode*)descText);
        // Clear ParentNode so Apply depends on _targetExplicitContainer surviving structural rejection.
        descText->AtkResNode.ParentNode = null;

        var reflow = new TooltipVerticalReflow();
        Assert.Equal(24, reflow.Apply(addon, descText, originalDescHeight: 32, fittedDescHeight: 56, screenHeight: 300, explicitDescContainer: descGroup));
        Assert.Equal((ushort)224, root->Height);
        Assert.Equal(144f, footer->Y);

        // Trigger structural rejection inside ReapplyIfReset: overlapping footer + detached descGroup.
        footer->Y = 95f;
        descGroup->ParentNode = null;
        root->ChildNode = footer;
        footer->PrevSiblingNode = null;
        footer->NextSiblingNode = null;

        reflow.ReapplyIfReset(addon, _ => true);
        Assert.True(reflow.HasActiveReflow);

        // Reattach descGroup with descText->ParentNode still null and leave footer overlapping at 95f.
        // Both _targetExplicitContainer and _targetScreenHeight (300) must have survived.
        LinkSiblings(root, descGroup, footer);
        reflow.ReapplyIfReset(addon, _ => true);

        Assert.Equal(124f, footer->Y);
        Assert.Equal((ushort)253, root->Height);
        Assert.True(addon->Y < 100);

        reflow.Restore(addon, _ => true);
        Assert.Equal((ushort)200, root->Height);
        Assert.Equal(95f, footer->Y);
        Assert.Equal((short)100, addon->Y);
    }

    [Fact]
    public void ReapplyIfReset_InvalidatesCachedRootChildrenWhenChildNodeChanges()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Y = 100;
        addon->Scale = 1f;

        var root = Alloc<AtkResNode>();
        root->NodeId = 1;
        root->Height = 200;
        addon->RootNode = root;

        var descGroup = AllocResNode(nodeId: 10, y: 60f, height: 50, parent: root);
        descGroup->NodeFlags = NodeFlags.Visible;
        var footerA = AllocResNode(nodeId: 20, y: 120f, height: 20, parent: root);
        footerA->NodeFlags = NodeFlags.Visible;
        LinkSiblings(root, descGroup, footerA);

        var descText = Alloc<AtkTextNode>();
        descText->Y = 4f;
        descText->Height = 56;
        LinkSiblings(descGroup, (AtkResNode*)descText);

        var reflow = new TooltipVerticalReflow();
        Assert.Equal(24, reflow.Apply(addon, descText, originalDescHeight: 32, fittedDescHeight: 56, screenHeight: 1080));
        Assert.Equal(144f, footerA->Y);
        Assert.Equal((ushort)224, root->Height);

        // Warm _cachedRootChildren without any overlap.
        reflow.ReapplyIfReset(addon, _ => true);
        Assert.Equal((ushort)224, root->Height);

        // Add overlapping footerB at head of RootNode->ChildNode chain so the cache must invalidate.
        var footerB = AllocResNode(nodeId: 21, y: 95f, height: 20, parent: root);
        footerB->NodeFlags = NodeFlags.Visible;
        LinkSiblings(root, footerB, descGroup, footerA);

        reflow.ReapplyIfReset(addon, _ => true);
        Assert.Equal(124f, footerB->Y);
        Assert.Equal((ushort)253, root->Height);
        Assert.Equal(173f, footerA->Y);

        reflow.Restore(addon, _ => true);
        Assert.Equal((ushort)200, root->Height);
        Assert.Equal(120f, footerA->Y);
        Assert.Equal(95f, footerB->Y);
    }

    private static void LinkPrevSiblingsOnly(AtkResNode* parent, params AtkResNode*[] childrenFromHead)
    {
        if (childrenFromHead.Length == 0)
            return;

        parent->ChildNode = childrenFromHead[0];
        for (var i = 0; i < childrenFromHead.Length; i++)
        {
            childrenFromHead[i]->ParentNode = parent;
            childrenFromHead[i]->NextSiblingNode = null;
            childrenFromHead[i]->PrevSiblingNode = i + 1 < childrenFromHead.Length ? childrenFromHead[i + 1] : null;
        }
    }

    private AtkResNode* AllocResNode(uint nodeId, float y, ushort height, AtkResNode* parent)
    {
        var node = Alloc<AtkResNode>();
        node->NodeId = nodeId;
        node->Y = y;
        node->Height = height;
        node->ParentNode = parent;
        return node;
    }

    private static void LinkSiblings(AtkResNode* parent, params AtkResNode*[] children)
    {
        if (children.Length == 0)
            return;

        parent->ChildNode = children[0];
        for (var i = 0; i < children.Length; i++)
        {
            children[i]->ParentNode = parent;
            children[i]->PrevSiblingNode = i > 0 ? children[i - 1] : null;
            children[i]->NextSiblingNode = i + 1 < children.Length ? children[i + 1] : null;
        }
    }

    private T* Alloc<T>() where T : unmanaged
    {
        var ptr = (T*)NativeMemory.AllocZeroed((nuint)sizeof(T));
        _allocations.Add((nint)ptr);
        return ptr;
    }
}
