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
    private readonly List<nint> _childScanScratch = [];
    private readonly List<nint> _cachedRootChildren = [];
    private readonly HashSet<nint> _seenChildrenScratch = [];

    private LayoutState? _state;
    private nint _targetAddon;
    private nint _targetDescNode;
    private nint _targetExplicitContainer;
    private nint _targetTopContainer;
    private float _targetDescOffsetInTopContainer;
    private int _targetScreenHeight;
    private nint _cachedChildrenAddon;
    private nint _cachedChildrenRoot;
    private nint _cachedChildrenFirstChild;
    private ushort _cachedChildrenNodeListCount;

    public bool HasActiveReflow => _state is not null;
    public int LastChildCount => _layoutChildAddresses.Count;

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

        var topContainer = ResolveTopLevelContainer(rootNode, directContainer, out var descOffsetInTopContainer, addon);
        if (topContainer is null)
        {
            ClearTarget();
            return 0;
        }

        _targetAddon = (nint)addon;
        _targetDescNode = (nint)descNode;
        _targetExplicitContainer = (nint)explicitDescContainer;
        _targetTopContainer = (nint)topContainer;
        _targetDescOffsetInTopContainer = descOffsetInTopContainer;
        _targetScreenHeight = screenHeight;

        var descNodeYInTopContainer = descOffsetInTopContainer + descNode->Y;

        CollectDirectChildren(rootNode, _layoutChildAddresses, _seenChildrenScratch, addon);
        CacheRootChildren(addon, rootNode, _layoutChildAddresses);

        var hasAnyVisibleFlag = false;
        for (var i = 0; i < _layoutChildAddresses.Count; i++)
        {
            var child = (AtkResNode*)_layoutChildAddresses[i];
            if ((child->NodeFlags & NodeFlags.Visible) != 0)
            {
                hasAnyVisibleFlag = true;
                break;
            }
        }

        _layoutChildren.Clear();
        _layoutAdjustments.Clear();

        for (var i = 0; i < _layoutChildAddresses.Count; i++)
        {
            var child = (AtkResNode*)_layoutChildAddresses[i];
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

        if (rootNode->Height != newRootHeight)
        {
            rootNode->Height = newRootHeight;
            MarkDirty(rootNode);
        }

        if (newAddonY != originalAddonY)
            addon->Y = newAddonY;

        _appliedLayoutScratch.Clear();
        foreach (var adjustment in _layoutAdjustments)
        {
            var child = (AtkResNode*)_layoutChildAddresses[adjustment.Index];
            var childChanged = false;
            if (adjustment.AdjustedY != adjustment.OriginalY)
            {
                child->Y = adjustment.AdjustedY;
                childChanged = true;
            }

            if (adjustment.AdjustedHeight != adjustment.OriginalHeight)
            {
                child->Height = adjustment.AdjustedHeight;
                childChanged = true;
            }

            if (childChanged)
                MarkDirty(child);

            _appliedLayoutScratch.Add(new AppliedNodeLayout(
                (nint)child,
                adjustment.OriginalY,
                adjustment.AdjustedY,
                adjustment.OriginalHeight,
                adjustment.AdjustedHeight));

            if ((ushort)child->Type >= 1000
                && adjustment.AdjustedHeight != adjustment.OriginalHeight
                && MathF.Abs(adjustment.OriginalY) <= 1f
                && adjustment.OriginalHeight >= topContainer->Y)
            {
                var component = ((AtkComponentNode*)child)->Component;
                if (component is not null && component->UldManager.NodeList is not null)
                {
                    var compRootHeight = component->UldManager.RootNode is not null
                        ? component->UldManager.RootNode->Height
                        : 0;
                    for (var i = 0; i < component->UldManager.NodeListCount; i++)
                    {
                        var inner = component->UldManager.NodeList[i];
                        if (inner is null || inner == child)
                            continue;

                        var matchesHeight = Math.Abs((int)inner->Height - adjustment.OriginalHeight) <= 4
                                            || (compRootHeight > 0 && Math.Abs((int)inner->Height - compRootHeight) <= 4);
                        if (MathF.Abs(inner->Y) <= 1f && matchesHeight)
                        {
                            var innerOldHeight = inner->Height;
                            var innerNewHeight = (ushort)Math.Clamp(
                                innerOldHeight + deltaY,
                                ActionDetailLayoutPolicy.MinTooltipHeight,
                                ushort.MaxValue);
                            if (innerNewHeight != innerOldHeight)
                            {
                                inner->Height = innerNewHeight;
                                MarkDirty(inner);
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
        CollectDirectChildren(directContainer, _childScanScratch, _seenChildrenScratch);
        for (var i = 0; i < _childScanScratch.Count; i++)
        {
            var sibling = (AtkResNode*)_childScanScratch[i];
            if (sibling == (AtkResNode*)descNode)
                continue;

            if (sibling->Y > descNode->Y && sibling->Y >= innerThresholdY)
            {
                var oldY = sibling->Y;
                var newY = MathF.Max(0f, oldY + deltaY);
                if (newY != oldY)
                {
                    sibling->Y = newY;
                    MarkDirty(sibling);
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
            {
                var priorState = state;
                var priorTarget = CaptureTarget();
                var delta = Apply(liveAddon, stateDescNode, stateDescNode->Height, stateDescNode->Height, _targetScreenHeight, stateExplicitContainer);
                if (delta == 0)
                {
                    _state = priorState;
                    if (_targetAddon == 0)
                        RestoreTarget(priorTarget);
                }
                else if (_state is { } recomputed)
                {
                    _state = MergeLayoutStates(priorState, recomputed);
                }
            }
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
        _targetTopContainer = 0;
        _targetDescOffsetInTopContainer = 0f;
        _targetScreenHeight = 0;
        _cachedRootChildren.Clear();
        _cachedChildrenAddon = 0;
        _cachedChildrenRoot = 0;
        _cachedChildrenFirstChild = 0;
        _cachedChildrenNodeListCount = 0;
    }

    private TargetSnapshot CaptureTarget()
        => new(
            _targetAddon,
            _targetDescNode,
            _targetExplicitContainer,
            _targetTopContainer,
            _targetDescOffsetInTopContainer,
            _targetScreenHeight);

    private void RestoreTarget(TargetSnapshot snapshot)
    {
        _targetAddon = snapshot.Addon;
        _targetDescNode = snapshot.DescNode;
        _targetExplicitContainer = snapshot.ExplicitContainer;
        _targetTopContainer = snapshot.TopContainer;
        _targetDescOffsetInTopContainer = snapshot.DescOffsetInTopContainer;
        _targetScreenHeight = snapshot.ScreenHeight;
    }

    private void CacheRootChildren(AtkUnitBase* addon, AtkResNode* rootNode, List<nint> children)
    {
        _cachedRootChildren.Clear();
        _cachedRootChildren.AddRange(children);
        _cachedChildrenAddon = (nint)addon;
        _cachedChildrenRoot = (nint)rootNode;
        _cachedChildrenFirstChild = (nint)rootNode->ChildNode;
        _cachedChildrenNodeListCount = addon->UldManager.NodeListCount;
    }

    private List<nint> GetCachedRootChildren(AtkUnitBase* addon, AtkResNode* rootNode)
    {
        if ((nint)addon != _cachedChildrenAddon
            || (nint)rootNode != _cachedChildrenRoot
            || (nint)rootNode->ChildNode != _cachedChildrenFirstChild
            || addon->UldManager.NodeListCount != _cachedChildrenNodeListCount)
        {
            CollectDirectChildren(rootNode, _cachedRootChildren, _seenChildrenScratch, addon);
            _cachedChildrenAddon = (nint)addon;
            _cachedChildrenRoot = (nint)rootNode;
            _cachedChildrenFirstChild = (nint)rootNode->ChildNode;
            _cachedChildrenNodeListCount = addon->UldManager.NodeListCount;
        }

        return _cachedRootChildren;
    }

    private bool HasOverlappingFooter(
        AtkUnitBase* addon,
        AtkTextNode* descNode,
        AtkResNode* explicitDescContainer)
    {
        if (addon is null || addon->RootNode is null || descNode is null)
            return false;

        var rootNode = addon->RootNode;
        AtkResNode* topContainer;
        float descOffsetInTopContainer;
        if ((nint)addon == _targetAddon
            && (nint)descNode == _targetDescNode
            && (nint)explicitDescContainer == _targetExplicitContainer
            && _targetTopContainer != 0)
        {
            topContainer = (AtkResNode*)_targetTopContainer;
            descOffsetInTopContainer = _targetDescOffsetInTopContainer;
        }
        else
        {
            var directContainer = explicitDescContainer is not null && explicitDescContainer != rootNode
                ? explicitDescContainer
                : descNode->ParentNode;
            if (directContainer is null || directContainer == rootNode)
                return false;

            topContainer = ResolveTopLevelContainer(rootNode, directContainer, out descOffsetInTopContainer, addon);
            if (topContainer is null)
                return false;
        }

        var rootChildren = GetCachedRootChildren(addon, rootNode);

        var hasAnyVisibleFlag = false;
        for (var i = 0; i < rootChildren.Count; i++)
        {
            var child = (AtkResNode*)rootChildren[i];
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

        for (var i = 0; i < rootChildren.Count; i++)
        {
            var child = (AtkResNode*)rootChildren[i];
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
        out float offsetY,
        AtkUnitBase* addon = null)
    {
        _ = addon;
        offsetY = 0f;
        var current = container;
        for (var depth = 0; depth < 8 && current is not null; depth++)
        {
            var parent = current->ParentNode;
            if (parent == rootNode)
                return current;

            if (parent is null)
            {
                // Fallback when ParentNode links are omitted: check root's child chains.
                var firstChild = rootNode->ChildNode;
                var steps = 0;
                for (var child = firstChild; child is not null && steps < 4096; child = child->PrevSiblingNode, steps++)
                {
                    if (child == current)
                        return current;
                }

                steps = 0;
                for (var child = firstChild is not null ? firstChild->NextSiblingNode : null;
                     child is not null && steps < 4096;
                     child = child->NextSiblingNode, steps++)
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

    private static bool AddUnique(List<nint> list, HashSet<nint> seen, nint address)
    {
        if (!seen.Add(address))
            return false;

        list.Add(address);
        return true;
    }

    private static void CollectDirectChildren(
        AtkResNode* parent,
        List<nint> output,
        HashSet<nint> seen,
        AtkUnitBase* addon = null)
    {
        output.Clear();
        seen.Clear();
        if (parent is null)
            return;

        // Live FFXIV ULD widgets point Parent->ChildNode to the highest-id child and link
        // siblings backwards via PrevSiblingNode (while tests often link via NextSiblingNode).
        var firstChild = parent->ChildNode;
        if (firstChild is not null)
        {
            AddUnique(output, seen, (nint)firstChild);

            var steps = 0;
            for (var child = firstChild->PrevSiblingNode; child is not null && steps < 4096; child = child->PrevSiblingNode, steps++)
            {
                if (!AddUnique(output, seen, (nint)child))
                    break;
            }

            steps = 0;
            for (var child = firstChild->NextSiblingNode; child is not null && steps < 4096; child = child->NextSiblingNode, steps++)
            {
                if (!AddUnique(output, seen, (nint)child))
                    break;
            }
        }

        if (addon is not null && addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
            {
                var candidate = addon->UldManager.NodeList[i];
                if (candidate is not null && candidate->ParentNode == parent)
                    AddUnique(output, seen, (nint)candidate);
            }
        }
    }

    private static void MarkDirty(AtkResNode* node)
    {
        if (node is not null)
            node->DrawFlags |= 1u;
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
            && rootNode->Height == expectedRootHeight
            && rootNode->Height != targetRootHeight)
        {
            rootNode->Height = targetRootHeight;
            MarkDirty(rootNode);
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

            var nodeChanged = false;
            if (entry.AdjustedY != entry.OriginalY)
            {
                var expectedY = applyAdjusted ? entry.OriginalY : entry.AdjustedY;
                var targetY = applyAdjusted ? entry.AdjustedY : entry.OriginalY;
                if (MathF.Abs(node->Y - expectedY) <= 0.5f && MathF.Abs(node->Y - targetY) > 0.5f)
                {
                    node->Y = targetY;
                    nodeChanged = true;
                }
            }

            if (entry.AdjustedHeight != entry.OriginalHeight)
            {
                var expectedH = applyAdjusted ? entry.OriginalHeight : entry.AdjustedHeight;
                var targetH = applyAdjusted ? entry.AdjustedHeight : entry.OriginalHeight;
                if (node->Height == expectedH && node->Height != targetH)
                {
                    node->Height = targetH;
                    nodeChanged = true;
                }
            }

            if (nodeChanged)
                MarkDirty(node);
        }
    }

    private static LayoutState MergeLayoutStates(LayoutState prior, LayoutState recomputed)
    {
        var originalRootHeight = recomputed.RootNodeAddress == prior.RootNodeAddress
                                 && recomputed.OriginalRootHeight == prior.AdjustedRootHeight
            ? prior.OriginalRootHeight
            : recomputed.OriginalRootHeight;

        var originalAddonY = recomputed.OriginalAddonY == prior.AdjustedAddonY
            ? prior.OriginalAddonY
            : recomputed.OriginalAddonY;

        var merged = new List<AppliedNodeLayout>(recomputed.Nodes.Length + prior.Nodes.Length);
        foreach (var entry in recomputed.Nodes)
        {
            var mergedEntry = entry;
            foreach (var priorEntry in prior.Nodes)
            {
                if (priorEntry.Address != entry.Address)
                    continue;

                var originalY = MathF.Abs(entry.OriginalY - priorEntry.AdjustedY) <= 0.5f
                    ? priorEntry.OriginalY
                    : entry.OriginalY;
                var originalHeight = entry.OriginalHeight == priorEntry.AdjustedHeight
                    ? priorEntry.OriginalHeight
                    : entry.OriginalHeight;

                mergedEntry = new AppliedNodeLayout(
                    entry.Address,
                    originalY,
                    entry.AdjustedY,
                    originalHeight,
                    entry.AdjustedHeight);
                break;
            }

            merged.Add(mergedEntry);
        }

        foreach (var priorEntry in prior.Nodes)
        {
            var seen = false;
            foreach (var entry in recomputed.Nodes)
            {
                if (entry.Address == priorEntry.Address)
                {
                    seen = true;
                    break;
                }
            }

            if (!seen)
                merged.Add(priorEntry);
        }

        return new LayoutState(
            recomputed.AddonAddress,
            recomputed.DescNodeAddress,
            recomputed.RootNodeAddress,
            originalRootHeight,
            recomputed.AdjustedRootHeight,
            originalAddonY,
            recomputed.AdjustedAddonY,
            merged.ToArray());
    }

    private readonly record struct TargetSnapshot(
        nint Addon,
        nint DescNode,
        nint ExplicitContainer,
        nint TopContainer,
        float DescOffsetInTopContainer,
        int ScreenHeight);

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
