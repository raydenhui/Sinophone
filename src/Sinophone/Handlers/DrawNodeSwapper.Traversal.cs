namespace Sinophone.Handlers;

internal unsafe delegate void ComponentVisitCallback<TState>(
    AtkComponentBase* component,
    int depth,
    List<nint> nodes,
    HashSet<nint> visitedText,
    HashSet<nint> visitedRes,
    ref TState state);

internal sealed unsafe partial class DrawNodeSwapper
{
    private const int DefaultMaxTreeDepth = 24;

    public List<nint> CollectTextNodes(
        AtkUnitBase* addon,
        bool skipEditableInputs = false,
        bool includeNestedListRenderers = false)
        => CollectTextNodesInto(
            addon,
            skipEditableInputs,
            includeNestedListRenderers,
            _scratchNodes,
            _visitedTextNodes,
            _visitedResNodes);

    private List<nint> CollectTextNodesInto(
        AtkUnitBase* addon,
        bool skipEditableInputs,
        bool includeNestedListRenderers,
        List<nint> nodes,
        HashSet<nint> visitedText,
        HashSet<nint> visitedRes)
    {
        nodes.Clear();
        visitedText.Clear();
        visitedRes.Clear();
        if (addon is null)
            return nodes;

        if (addon->RootNode is not null)
            WalkTree(addon->RootNode, 0, skipEditableInputs, includeNestedListRenderers, nodes, visitedText, visitedRes);

        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
                VisitNodeAndChildren(addon->UldManager.NodeList[i], 0, skipEditableInputs, includeNestedListRenderers, nodes, visitedText, visitedRes);
        }

        return nodes;
    }

    /// <summary>
    /// Collects text nodes under a single container subtree without walking sibling trees.
    /// </summary>
    public List<nint> CollectTextNodesFrom(
        AtkResNode* rootNode,
        bool skipEditableInputs = false,
        bool includeNestedListRenderers = false)
    {
        _scratchNodes.Clear();
        _visitedTextNodes.Clear();
        _visitedResNodes.Clear();
        if (rootNode is not null)
        {
            VisitNodeAndChildren(
                rootNode,
                0,
                skipEditableInputs,
                includeNestedListRenderers,
                _scratchNodes,
                _visitedTextNodes,
                _visitedResNodes);
        }

        return _scratchNodes;
    }

    /// <summary>
    /// Appends text nodes from an embedded component's ULD tree into the current scratch
    /// collection without clearing previously collected nodes, keeping cycle detection intact.
    /// </summary>
    public void AppendComponentTextNodes(
        AtkComponentBase* component,
        bool skipEditableInputs = false,
        bool includeNestedListRenderers = false)
    {
        if (component is null)
            return;

        if (component->UldManager.RootNode is not null)
        {
            WalkTree(
                component->UldManager.RootNode,
                0,
                skipEditableInputs,
                includeNestedListRenderers,
                _scratchNodes,
                _visitedTextNodes,
                _visitedResNodes);
        }

        if (component->UldManager.NodeList is not null)
        {
            for (var i = 0; i < component->UldManager.NodeListCount; i++)
            {
                VisitNodeAndChildren(
                    component->UldManager.NodeList[i],
                    0,
                    skipEditableInputs,
                    includeNestedListRenderers,
                    _scratchNodes,
                    _visitedTextNodes,
                    _visitedResNodes);
            }
        }
    }

    public void AddNode(AtkTextNode* node)
        => AddNode(node, _scratchNodes, _visitedTextNodes);

    private static void AddNode(AtkTextNode* node, List<nint> nodes, HashSet<nint> visitedText)
    {
        if (node is null)
            return;

        var address = (nint)node;
        if (visitedText.Add(address))
            nodes.Add(address);
    }

    /// <summary>
    /// Discovers <see cref="ComponentType.List"/>, <see cref="ComponentType.TreeList"/>, and
    /// <see cref="ComponentType.DropDownList"/> item renderer text nodes from
    /// <c>addon-&gt;UldManager.NodeList</c> without casting to version-fragile <c>Addon*</c> structs.
    /// Enforces <c>ListLength &gt; 0 &amp;&amp; AllocatedItemRendererListLength &gt; 0</c> before
    /// indexing <c>ItemRendererList</c>.
    /// </summary>
    public void CollectComponentListRendererNodes(
        AtkUnitBase* addon,
        List<nint> results,
        HashSet<nint>? listNodesOut = null)
        => CollectComponentListRendererNodesInto(addon, results, localSeen: null, listNodesOut);

    private void CollectComponentListRendererNodesInto(
        AtkUnitBase* addon,
        List<nint> results,
        HashSet<nint>? localSeen,
        HashSet<nint>? listNodesOut)
    {
        if (addon is null || addon->UldManager.NodeList is null)
            return;

        var trackIntoScratch = localSeen is null && ReferenceEquals(results, _scratchNodes);
        localSeen ??= trackIntoScratch ? null : new HashSet<nint>(results);

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var resNode = addon->UldManager.NodeList[i];
            if (resNode is null || (ushort)resNode->Type < 1000)
                continue;

            var component = ((AtkComponentNode*)resNode)->Component;
            if (!TryGetComponentType(component, out var componentType))
                continue;

            AtkComponentList* list = componentType switch
            {
                ComponentType.List => (AtkComponentList*)component,
                ComponentType.TreeList => &((AtkComponentTreeList*)component)->AtkComponentList,
                ComponentType.DropDownList => ((AtkComponentDropDownList*)component)->List,
                _ => null,
            };

            if (list is not null)
                AddComponentListRendererNodes(list, results, trackIntoScratch, localSeen, listNodesOut);
        }
    }

    public static bool TryGetComponentType(AtkComponentBase* component, out ComponentType componentType)
    {
        if (component is null || component->UldManager.Objects is null || component->UldManager.ObjectCount == 0)
        {
            componentType = default;
            return false;
        }

        componentType = ((AtkUldComponentInfo*)component->UldManager.Objects)->ComponentType;
        return true;
    }

    public static bool IsEditableInputComponent(AtkComponentBase* component)
        => TryGetComponentType(component, out var componentType)
           && componentType is ComponentType.TextInput or ComponentType.NumericInput;

    public void AddComponentListRendererNodes(
        AtkComponentList* list,
        HashSet<nint>? listNodesOut = null)
        => AddComponentListRendererNodes(list, _scratchNodes, trackIntoScratch: true, localSeen: null, listNodesOut);

    /// <summary>
    /// Zero-allocation FNV-1a fingerprint over visible collected text nodes (address, ancestor
    /// visibility bits, and raw text bytes) for periodic late-population and tab-switch detection.
    /// </summary>
    public ulong ComputeVisibleTextFingerprint(
        AtkUnitBase* addon,
        bool includeListRenderers = true,
        IReadOnlySet<nint>? excludedNodes = null,
        bool skipEditableInputs = false,
        bool includeNestedListRenderers = false)
    {
        if (addon is null)
            return AtkHash.OffsetBasis;

        var nodes = CollectTextNodesInto(
            addon,
            skipEditableInputs,
            includeNestedListRenderers,
            _fingerprintNodes,
            _fingerprintVisitedText,
            _fingerprintVisitedRes);
        if (includeListRenderers && !includeNestedListRenderers)
            CollectComponentListRendererNodesInto(addon, nodes, _fingerprintVisitedText, listNodesOut: null);

        return ComputeVisibleTextFingerprint(nodes, excludedNodes);
    }

    public static ulong ComputeVisibleTextFingerprint(
        IReadOnlyList<nint> nodes,
        IReadOnlySet<nint>? excludedNodes = null)
    {
        var hash = AtkHash.OffsetBasis;
        for (var i = 0; i < nodes.Count; i++)
        {
            var address = nodes[i];
            if (excludedNodes is not null && excludedNodes.Contains(address))
                continue;

            var node = (AtkTextNode*)address;
            if (node is null || (node->AtkResNode.NodeFlags & NodeFlags.Visible) == 0 || node->NodeText.IsEmpty)
                continue;

            var parentVisibleBits = 0u;
            var parent = node->AtkResNode.ParentNode;
            for (var depth = 0; depth < 8 && parent is not null; depth++, parent = parent->ParentNode)
            {
                if ((parent->NodeFlags & NodeFlags.Visible) != 0)
                    parentVisibleBits |= 1u << depth;
            }

            hash = AtkHash.MixUInt(hash, (uint)address);
            hash = AtkHash.MixUInt(hash, (uint)(address >> 32));
            hash = AtkHash.MixUInt(hash, parentVisibleBits);
            hash = AtkHash.MixNodeText(hash, node);
        }

        return hash;
    }

    private void AddComponentListRendererNodes(
        AtkComponentList* list,
        List<nint> results,
        bool trackIntoScratch,
        HashSet<nint>? localSeen,
        HashSet<nint>? listNodesOut)
    {
        if (list is null
            || list->ItemRendererList is null
            || list->ListLength <= 0
            || list->AllocatedItemRendererListLength <= 0)
        {
            return;
        }

        var count = Math.Min(Math.Min(list->ListLength, list->AllocatedItemRendererListLength), 256);
        for (var i = 0; i < count; i++)
        {
            var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
            if (renderer is null)
                continue;

            if (renderer->ButtonTextNode is not null)
                RecordRendererTextNode(renderer->ButtonTextNode, results, trackIntoScratch, localSeen, listNodesOut);

            var uld = &renderer->AtkComponentButton.AtkComponentBase.UldManager;
            if (uld->NodeList is not null)
            {
                for (var j = 0; j < uld->NodeListCount; j++)
                {
                    var child = uld->NodeList[j];
                    if (child is not null && child->Type == NodeType.Text)
                        RecordRendererTextNode((AtkTextNode*)child, results, trackIntoScratch, localSeen, listNodesOut);
                }
            }
        }
    }

    private void RecordRendererTextNode(
        AtkTextNode* node,
        List<nint> results,
        bool trackIntoScratch,
        HashSet<nint>? localSeen,
        HashSet<nint>? listNodesOut)
    {
        var address = (nint)node;
        listNodesOut?.Add(address);
        if (trackIntoScratch)
        {
            AddNode(node);
        }
        else if (localSeen!.Add(address))
        {
            results.Add(address);
        }
    }

    internal static void WalkTreeCore<TState>(
        AtkResNode* node,
        int depth,
        int maxDepth,
        List<nint> nodes,
        HashSet<nint> visitedText,
        HashSet<nint> visitedRes,
        ref TState state,
        ComponentVisitCallback<TState>? onComponent = null,
        bool skipEditableInputs = false,
        bool includeNestedListRenderers = false)
    {
        if (node is null || depth > maxDepth)
            return;

        // Live FFXIV ULD widgets point Parent->ChildNode to the highest-id child and link
        // siblings backwards via PrevSiblingNode (while tests often link via NextSiblingNode).
        VisitNodeAndChildrenCore(
            node,
            depth,
            maxDepth,
            nodes,
            visitedText,
            visitedRes,
            ref state,
            onComponent,
            skipEditableInputs,
            includeNestedListRenderers);

        var steps = 0;
        for (var current = node->PrevSiblingNode;
             current is not null && current != node && steps < 4096;
             current = current->PrevSiblingNode, steps++)
        {
            VisitNodeAndChildrenCore(
                current,
                depth,
                maxDepth,
                nodes,
                visitedText,
                visitedRes,
                ref state,
                onComponent,
                skipEditableInputs,
                includeNestedListRenderers);
        }

        steps = 0;
        for (var current = node->NextSiblingNode;
             current is not null && current != node && steps < 4096;
             current = current->NextSiblingNode, steps++)
        {
            VisitNodeAndChildrenCore(
                current,
                depth,
                maxDepth,
                nodes,
                visitedText,
                visitedRes,
                ref state,
                onComponent,
                skipEditableInputs,
                includeNestedListRenderers);
        }
    }

    internal static void VisitNodeAndChildrenCore<TState>(
        AtkResNode* node,
        int depth,
        int maxDepth,
        List<nint> nodes,
        HashSet<nint> visitedText,
        HashSet<nint> visitedRes,
        ref TState state,
        ComponentVisitCallback<TState>? onComponent = null,
        bool skipEditableInputs = false,
        bool includeNestedListRenderers = false)
    {
        if (node is null || depth > maxDepth || !visitedRes.Add((nint)node))
            return;

        if (node->Type == NodeType.Text)
            AddNode((AtkTextNode*)node, nodes, visitedText);

        if ((ushort)node->Type >= 1000)
        {
            var component = ((AtkComponentNode*)node)->Component;
            if (skipEditableInputs && IsEditableInputComponent(component))
                return;

            if (component is not null)
            {
                onComponent?.Invoke(component, depth, nodes, visitedText, visitedRes, ref state);

                if (component->UldManager.RootNode is not null)
                {
                    WalkTreeCore(
                        component->UldManager.RootNode,
                        depth + 1,
                        maxDepth,
                        nodes,
                        visitedText,
                        visitedRes,
                        ref state,
                        onComponent,
                        skipEditableInputs,
                        includeNestedListRenderers);
                }

                if (component->UldManager.NodeList is not null)
                {
                    for (var i = 0; i < component->UldManager.NodeListCount; i++)
                    {
                        VisitNodeAndChildrenCore(
                            component->UldManager.NodeList[i],
                            depth + 1,
                            maxDepth,
                            nodes,
                            visitedText,
                            visitedRes,
                            ref state,
                            onComponent,
                            skipEditableInputs,
                            includeNestedListRenderers);
                    }
                }

                if (includeNestedListRenderers)
                {
                    VisitNestedComponentListRenderers(
                        component,
                        depth + 1,
                        maxDepth,
                        nodes,
                        visitedText,
                        visitedRes,
                        skipEditableInputs);
                }
            }
        }

        if (node->ChildNode is not null)
        {
            WalkTreeCore(
                node->ChildNode,
                depth + 1,
                maxDepth,
                nodes,
                visitedText,
                visitedRes,
                ref state,
                onComponent,
                skipEditableInputs,
                includeNestedListRenderers);
        }
    }

    private static void WalkTree(
        AtkResNode* node,
        int depth,
        bool skipEditableInputs,
        bool includeNestedListRenderers,
        List<nint> nodes,
        HashSet<nint> visitedText,
        HashSet<nint> visitedRes)
    {
        byte noState = 0;
        WalkTreeCore(
            node,
            depth,
            DefaultMaxTreeDepth,
            nodes,
            visitedText,
            visitedRes,
            ref noState,
            onComponent: null,
            skipEditableInputs,
            includeNestedListRenderers);
    }

    private static void VisitNodeAndChildren(
        AtkResNode* node,
        int depth,
        bool skipEditableInputs,
        bool includeNestedListRenderers,
        List<nint> nodes,
        HashSet<nint> visitedText,
        HashSet<nint> visitedRes)
    {
        byte noState = 0;
        VisitNodeAndChildrenCore(
            node,
            depth,
            DefaultMaxTreeDepth,
            nodes,
            visitedText,
            visitedRes,
            ref noState,
            onComponent: null,
            skipEditableInputs,
            includeNestedListRenderers);
    }

    private static void VisitNestedComponentListRenderers(
        AtkComponentBase* component,
        int depth,
        int maxDepth,
        List<nint> nodes,
        HashSet<nint> visitedText,
        HashSet<nint> visitedRes,
        bool skipEditableInputs)
    {
        if (depth > maxDepth || !TryGetComponentType(component, out var componentType))
            return;

        AtkComponentList* list = componentType switch
        {
            ComponentType.List => (AtkComponentList*)component,
            ComponentType.TreeList => &((AtkComponentTreeList*)component)->AtkComponentList,
            ComponentType.DropDownList => ((AtkComponentDropDownList*)component)->List,
            _ => null,
        };

        if (list is null
            || list->ItemRendererList is null
            || list->ListLength <= 0
            || list->AllocatedItemRendererListLength <= 0)
        {
            return;
        }

        byte noState = 0;
        var count = Math.Min(Math.Min(list->ListLength, list->AllocatedItemRendererListLength), 256);
        for (var i = 0; i < count; i++)
        {
            var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
            if (renderer is null)
                continue;

            if (renderer->ButtonTextNode is not null)
            {
                VisitNodeAndChildrenCore(
                    (AtkResNode*)renderer->ButtonTextNode,
                    depth,
                    maxDepth,
                    nodes,
                    visitedText,
                    visitedRes,
                    ref noState,
                    onComponent: null,
                    skipEditableInputs,
                    includeNestedListRenderers: true);
            }

            var uld = &renderer->AtkComponentButton.AtkComponentBase.UldManager;
            if (uld->RootNode is not null)
            {
                WalkTreeCore(
                    uld->RootNode,
                    depth,
                    maxDepth,
                    nodes,
                    visitedText,
                    visitedRes,
                    ref noState,
                    onComponent: null,
                    skipEditableInputs,
                    includeNestedListRenderers: true);
            }

            if (uld->NodeList is not null)
            {
                for (var j = 0; j < uld->NodeListCount; j++)
                {
                    VisitNodeAndChildrenCore(
                        uld->NodeList[j],
                        depth,
                        maxDepth,
                        nodes,
                        visitedText,
                        visitedRes,
                        ref noState,
                        onComponent: null,
                        skipEditableInputs,
                        includeNestedListRenderers: true);
                }
            }
        }
    }
}
