using System.Runtime.InteropServices;

namespace Sinophone.Handlers;

internal unsafe delegate bool SwapIntactPredicate(AtkTextNode* node);

/// <summary>
/// Shared vertical reflow controller for tooltip addons (<c>ActionDetail</c>, <c>ItemDetail</c>,
/// <c>MiragePrismPrismItemDetail</c>) backed by <see cref="ActionDetailLayoutPolicy"/>.
/// Expands or shrinks the description container, shifts lower sibling groups and inner container
/// siblings, grows full-height background/frame nodes, clamps the addon vertically to the screen,
/// and restores every adjusted node cleanly on hover change, hide, or disable.
/// </summary>
internal sealed unsafe class TooltipVerticalReflow
{
    private readonly List<ActionDetailChildLayout> _layoutChildren = [];
    private readonly List<nint> _layoutChildAddresses = [];
    private readonly List<ActionDetailChildAdjustment> _layoutAdjustments = [];
    private readonly List<AppliedNodeLayout> _appliedLayoutScratch = [];

    private LayoutState? _state;
    private nint _targetAddon;
    private nint _targetDescNode;
    private nint _targetExplicitContainer;
    private int _targetScreenHeight;

    public bool HasActiveReflow => _state is not null;

    public int Apply(
        AtkUnitBase* addon,
        AtkTextNode* descNode,
        ushort originalDescHeight,
        ushort fittedDescHeight,
        AtkResNode* explicitDescContainer = null)
    {
        var screenHeight = AtkStage.Instance() is not null ? AtkStage.Instance()->ScreenSize.Height : 0;
        return Apply(addon, descNode, originalDescHeight, fittedDescHeight, screenHeight, explicitDescContainer);
    }

    internal int Apply(
        AtkUnitBase* addon,
        AtkTextNode* descNode,
        ushort originalDescHeight,
        ushort fittedDescHeight,
        int screenHeight,
        AtkResNode* explicitDescContainer = null)
    {
        _state = null;
        if (addon is null || addon->RootNode is null || descNode is null)
        {
            ClearTarget();
            return 0;
        }

        var rootNode = addon->RootNode;
        var directContainer = explicitDescContainer is not null && explicitDescContainer != rootNode
            ? explicitDescContainer
            : descNode->ParentNode;
        if (directContainer is null || directContainer == rootNode)
        {
            ClearTarget();
            return 0;
        }

        var topContainer = ResolveTopLevelContainer(rootNode, directContainer, out var descOffsetInTopContainer);
        if (topContainer is null)
        {
            ClearTarget();
            return 0;
        }

        _targetAddon = (nint)addon;
        _targetDescNode = (nint)descNode;
        _targetExplicitContainer = (nint)explicitDescContainer;
        _targetScreenHeight = screenHeight;

        var descNodeYInTopContainer = descOffsetInTopContainer + descNode->Y;

        var hasAnyVisibleFlag = false;
        for (var child = rootNode->ChildNode; child is not null; child = child->NextSiblingNode)
        {
            if ((child->NodeFlags & NodeFlags.Visible) != 0)
            {
                hasAnyVisibleFlag = true;
                break;
            }
        }

        _layoutChildren.Clear();
        _layoutChildAddresses.Clear();
        _layoutAdjustments.Clear();

        for (var child = rootNode->ChildNode; child is not null; child = child->NextSiblingNode)
        {
            _layoutChildAddresses.Add((nint)child);
            var isVisible = !hasAnyVisibleFlag || (child->NodeFlags & NodeFlags.Visible) != 0;
            _layoutChildren.Add(new ActionDetailChildLayout(
                child->NodeId,
                child->Y,
                child->Height,
                child == topContainer,
                isVisible));
        }

        if (_layoutChildren.Count == 0)
            return 0;

        var originalRootHeight = rootNode->Height;
        var originalAddonY = addon->Y;

        var deltaY = ActionDetailLayoutPolicy.ComputeVerticalReflow(
            topContainer->Y,
            topContainer->Height,
            descNodeYInTopContainer,
            originalDescHeight,
            fittedDescHeight,
            originalRootHeight,
            CollectionsMarshal.AsSpan(_layoutChildren),
            originalAddonY,
            addon->Scale,
            screenHeight,
            _layoutAdjustments,
            out var newRootHeight,
            out var newAddonY);
        if (deltaY == 0)
            return 0;

        rootNode->Height = newRootHeight;
        if (newAddonY != originalAddonY)
            addon->Y = newAddonY;

        _appliedLayoutScratch.Clear();
        foreach (var adjustment in _layoutAdjustments)
        {
            var child = (AtkResNode*)_layoutChildAddresses[adjustment.Index];
            if (adjustment.AdjustedY != adjustment.OriginalY)
                child->Y = adjustment.AdjustedY;

            if (adjustment.AdjustedHeight != adjustment.OriginalHeight)
                child->Height = adjustment.AdjustedHeight;

            _appliedLayoutScratch.Add(new AppliedNodeLayout(
                (nint)child,
                adjustment.OriginalY,
                adjustment.AdjustedY,
                adjustment.OriginalHeight,
                adjustment.AdjustedHeight));

            if ((ushort)child->Type >= 1000
                && adjustment.AdjustedHeight != adjustment.OriginalHeight
                && MathF.Abs(adjustment.OriginalY) <= 1f
                && Math.Abs((int)adjustment.OriginalHeight - originalRootHeight) <= 4)
            {
                var component = ((AtkComponentNode*)child)->Component;
                if (component is not null && component->UldManager.NodeList is not null)
                {
                    for (var i = 0; i < component->UldManager.NodeListCount; i++)
                    {
                        var inner = component->UldManager.NodeList[i];
                        if (inner is null || inner == child)
                            continue;

                        if (MathF.Abs(inner->Y) <= 1f
                            && Math.Abs((int)inner->Height - adjustment.OriginalHeight) <= 4)
                        {
                            var innerOldHeight = inner->Height;
                            var innerNewHeight = (ushort)Math.Clamp(
                                innerOldHeight + deltaY,
                                ActionDetailLayoutPolicy.MinTooltipHeight,
                                ushort.MaxValue);
                            if (innerNewHeight != innerOldHeight)
                            {
                                inner->Height = innerNewHeight;
                                _appliedLayoutScratch.Add(new AppliedNodeLayout(
                                    (nint)inner,
                                    inner->Y,
                                    inner->Y,
                                    innerOldHeight,
                                    innerNewHeight));
                            }
                        }
                    }
                }
            }
        }

        // Shift siblings placed below the description inside the same container (e.g. CrafterNameText
        // inside ItemDetail's DescriptionGroup) so taller Chinese descriptions never overlap them.
        var innerThresholdY = descNode->Y + originalDescHeight - 12f;
        for (var sibling = directContainer->ChildNode; sibling is not null; sibling = sibling->NextSiblingNode)
        {
            if (sibling == (AtkResNode*)descNode)
                continue;

            if (sibling->Y > descNode->Y && sibling->Y >= innerThresholdY)
            {
                var oldY = sibling->Y;
                var newY = MathF.Max(0f, oldY + deltaY);
                if (newY != oldY)
                {
                    sibling->Y = newY;
                    _appliedLayoutScratch.Add(new AppliedNodeLayout(
                        (nint)sibling,
                        oldY,
                        newY,
                        sibling->Height,
                        sibling->Height));
                }
            }
        }

        _state = new LayoutState(
            (nint)addon,
            (nint)descNode,
            (nint)rootNode,
            originalRootHeight,
            newRootHeight,
            originalAddonY,
            newAddonY,
            _appliedLayoutScratch.ToArray());
        return deltaY;
    }

    public void Restore(AtkUnitBase* liveAddon, SwapIntactPredicate isSwapIntact)
    {
        ClearTarget();
        if (_state is not { } state)
            return;

        _state = null;
        if (liveAddon is null || (nint)liveAddon != state.AddonAddress)
            return;

        if (!isSwapIntact((AtkTextNode*)state.DescNodeAddress))
            return;

        SyncLayoutState(liveAddon, state, applyAdjusted: false);
    }

    public void ReapplyIfReset(AtkUnitBase* liveAddon, SwapIntactPredicate isSwapIntact)
    {
        if (_state is { } state)
        {
            if (liveAddon is null || (nint)liveAddon != state.AddonAddress)
            {
                Drop();
                return;
            }

            var stateDescNode = (AtkTextNode*)state.DescNodeAddress;
            if (!isSwapIntact(stateDescNode))
                return;

            SyncLayoutState(liveAddon, state, applyAdjusted: true);

            var stateExplicitContainer = (AtkResNode*)_targetExplicitContainer;
            if (HasOverlappingFooter(liveAddon, stateDescNode, stateExplicitContainer))
                Apply(liveAddon, stateDescNode, stateDescNode->Height, stateDescNode->Height, _targetScreenHeight, stateExplicitContainer);
            return;
        }

        if (_targetAddon == 0 || _targetDescNode == 0)
            return;

        if (liveAddon is null || (nint)liveAddon != _targetAddon)
        {
            ClearTarget();
            return;
        }

        var descNode = (AtkTextNode*)_targetDescNode;
        if (!isSwapIntact(descNode))
            return;

        var explicitContainer = (AtkResNode*)_targetExplicitContainer;
        if (!HasOverlappingFooter(liveAddon, descNode, explicitContainer))
            return;

        Apply(liveAddon, descNode, descNode->Height, descNode->Height, _targetScreenHeight, explicitContainer);
    }

    public void Drop()
    {
        _state = null;
        ClearTarget();
    }

    private void ClearTarget()
    {
        _targetAddon = 0;
        _targetDescNode = 0;
        _targetExplicitContainer = 0;
        _targetScreenHeight = 0;
    }

    private static bool HasOverlappingFooter(
        AtkUnitBase* addon,
        AtkTextNode* descNode,
        AtkResNode* explicitDescContainer)
    {
        if (addon is null || addon->RootNode is null || descNode is null)
            return false;

        var rootNode = addon->RootNode;
        var directContainer = explicitDescContainer is not null && explicitDescContainer != rootNode
            ? explicitDescContainer
            : descNode->ParentNode;
        if (directContainer is null || directContainer == rootNode)
            return false;

        var topContainer = ResolveTopLevelContainer(rootNode, directContainer, out var descOffsetInTopContainer);
        if (topContainer is null)
            return false;

        var hasAnyVisibleFlag = false;
        for (var child = rootNode->ChildNode; child is not null; child = child->NextSiblingNode)
        {
            if ((child->NodeFlags & NodeFlags.Visible) != 0)
            {
                hasAnyVisibleFlag = true;
                break;
            }
        }

        var descBottomInRoot = topContainer->Y + descOffsetInTopContainer + descNode->Y + descNode->Height;
        var minFooterY = topContainer->Y + descOffsetInTopContainer + descNode->Y + ActionDetailLayoutPolicy.MinDescriptionHeight;
        var requiredFooterY = descBottomInRoot + ActionDetailLayoutPolicy.MinFooterGap;
        var rootHeight = rootNode->Height;

        for (var child = rootNode->ChildNode; child is not null; child = child->NextSiblingNode)
        {
            if (child == topContainer)
                continue;

            var isVisible = !hasAnyVisibleFlag || (child->NodeFlags & NodeFlags.Visible) != 0;
            if (!isVisible)
                continue;

            if (MathF.Abs(child->Y) <= 1f && Math.Abs((int)child->Height - rootHeight) <= 4)
                continue;

            if (child->Y > topContainer->Y && child->Y >= minFooterY && child->Y < requiredFooterY)
                return true;
        }

        return false;
    }

    private static AtkResNode* ResolveTopLevelContainer(
        AtkResNode* rootNode,
        AtkResNode* container,
        out float offsetY)
    {
        offsetY = 0f;
        var current = container;
        for (var depth = 0; depth < 8 && current is not null; depth++)
        {
            var parent = current->ParentNode;
            if (parent == rootNode)
                return current;

            if (parent is null)
            {
                // Fallback when ParentNode links are omitted: verify whether current is a direct child of root.
                for (var child = rootNode->ChildNode; child is not null; child = child->NextSiblingNode)
                {
                    if (child == current)
                        return current;
                }

                return null;
            }

            offsetY += current->Y;
            current = parent;
        }

        return null;
    }

    private static void SyncLayoutState(
        AtkUnitBase* addon,
        LayoutState state,
        bool applyAdjusted)
    {
        var expectedRootHeight = applyAdjusted ? state.OriginalRootHeight : state.AdjustedRootHeight;
        var targetRootHeight = applyAdjusted ? state.AdjustedRootHeight : state.OriginalRootHeight;
        var rootNode = addon->RootNode;
        if (rootNode is not null
            && (nint)rootNode == state.RootNodeAddress
            && rootNode->Height == expectedRootHeight)
        {
            rootNode->Height = targetRootHeight;
        }

        if (state.AdjustedAddonY != state.OriginalAddonY)
        {
            var expectedAddonY = applyAdjusted ? state.OriginalAddonY : state.AdjustedAddonY;
            var targetAddonY = applyAdjusted ? state.AdjustedAddonY : state.OriginalAddonY;
            if (addon->Y == expectedAddonY)
                addon->Y = targetAddonY;
        }

        foreach (var entry in state.Nodes)
        {
            var node = (AtkResNode*)entry.Address;
            if (node is null)
                continue;

            if (entry.AdjustedY != entry.OriginalY)
            {
                var expectedY = applyAdjusted ? entry.OriginalY : entry.AdjustedY;
                var targetY = applyAdjusted ? entry.AdjustedY : entry.OriginalY;
                if (node->Y == expectedY)
                    node->Y = targetY;
            }

            if (entry.AdjustedHeight != entry.OriginalHeight)
            {
                var expectedH = applyAdjusted ? entry.OriginalHeight : entry.AdjustedHeight;
                var targetH = applyAdjusted ? entry.AdjustedHeight : entry.OriginalHeight;
                if (node->Height == expectedH)
                    node->Height = targetH;
            }
        }
    }

    private readonly record struct AppliedNodeLayout(
        nint Address,
        float OriginalY,
        float AdjustedY,
        ushort OriginalHeight,
        ushort AdjustedHeight);

    private sealed record LayoutState(
        nint AddonAddress,
        nint DescNodeAddress,
        nint RootNodeAddress,
        ushort OriginalRootHeight,
        ushort AdjustedRootHeight,
        short OriginalAddonY,
        short AdjustedAddonY,
        AppliedNodeLayout[] Nodes);
}
