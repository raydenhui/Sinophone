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
internal sealed unsafe partial class DrawNodeSwapper
{
    internal const int MaxEmptyScanRetries = 4;

    private readonly DrawNodeOperations _ops;
    private readonly Dictionary<string, AddonState> _addons = new(StringComparer.Ordinal);
    private readonly List<nint> _scratchNodes = [];
    private readonly List<nint> _staleScratch = [];
    private readonly HashSet<nint> _visitedTextNodes = [];
    private readonly HashSet<nint> _visitedResNodes = [];
    private readonly List<nint> _fingerprintNodes = [];
    private readonly HashSet<nint> _fingerprintVisitedText = [];
    private readonly HashSet<nint> _fingerprintVisitedRes = [];
    private readonly Func<string, int> _measureCandidateWidth;
    private readonly Func<string, string> _fitSingleLine;
    private readonly Func<string, bool, string> _fitSingleLineDecor;
    private readonly Func<string, string, bool, string> _fitHeadWithSuffix;
    private AtkTextNode* _fitNode;
    private int _fitMaxWidth;

    public DrawNodeSwapper()
        : this(DrawNodeOperations.Default)
    {
    }

    internal DrawNodeSwapper(DrawNodeOperations ops)
    {
        _ops = ops;
        _measureCandidateWidth = candidate => _ops.MeasureText(_fitNode, candidate).Width;
        _fitSingleLine = text => TextFitter.TruncateToFit(text, _fitMaxWidth, _measureCandidateWidth);
        _fitSingleLineDecor = (text, hasDecorIcon) =>
        {
            var budget = hasDecorIcon ? Math.Max(32, _fitMaxWidth - 22) : _fitMaxWidth;
            return TextFitter.TruncateToFit(text, budget, _measureCandidateWidth);
        };
        _fitHeadWithSuffix = (head, suffix, hasDecorIcon) =>
        {
            var totalBudget = hasDecorIcon ? Math.Max(32, _fitMaxWidth - 22) : _fitMaxWidth;
            if (suffix.Length == 0)
                return TextFitter.TruncateToFit(head, totalBudget, _measureCandidateWidth);

            // Always reserve width for trailing duplicate-enemy letters (" A".." Z") so
            // truncation never clips the enemy marker badge.
            var suffixWidth = _ops.MeasureText(_fitNode, suffix).Width;
            var headBudget = Math.Max(24, totalBudget - suffixWidth);
            var fittedHead = TextFitter.TruncateToFit(head, headBudget, _measureCandidateWidth);
            return string.Concat(fittedHead, suffix);
        };
    }

    public Func<string, string>? BindSingleLineFitter(string addonName, AtkTextNode* node, int minWidth = 80)
    {
        var maxWidth = GetColumnMaxWidth(addonName, node);
        if (maxWidth < minWidth)
            return null;

        _fitNode = node;
        _fitMaxWidth = maxWidth;
        return _fitSingleLine;
    }

    public Func<string, bool, string>? BindSingleLineDecorFitter(string addonName, AtkTextNode* node, int minWidth = 1)
    {
        var maxWidth = GetColumnMaxWidth(addonName, node);
        if (maxWidth < minWidth)
            return null;

        _fitNode = node;
        _fitMaxWidth = maxWidth;
        return _fitSingleLineDecor;
    }

    public Func<string, string, bool, string>? BindHeadWithSuffixFitter(string addonName, AtkTextNode* node, int minWidth)
    {
        var maxWidth = GetColumnMaxWidth(addonName, node);
        if (maxWidth < minWidth)
            return null;

        _fitNode = node;
        _fitMaxWidth = maxWidth;
        return _fitHeadWithSuffix;
    }

    public bool IsBoundTo(string addonName, AtkUnitBase* addon)
        => addon is not null
           && _addons.TryGetValue(addonName, out var state)
           && state.AddonAddress == (nint)addon;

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
            state.ResetEmptyRetry();
            state.ResetDiagnostics();
            state.ResetFingerprint();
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
    {
        var state = GetOrAddState(addonName);
        state.Dirty = true;
        state.ResetEmptyRetry();
        state.ResetDiagnostics();
    }

    public bool IsDirty(string addonName)
        => !_addons.TryGetValue(addonName, out var state) || state.Dirty;

    public bool HasEntries(string addonName)
        => _addons.TryGetValue(addonName, out var state) && state.Swaps.Count > 0;

    public bool HasIntactSwap(string addonName, AtkTextNode* node)
        => node is not null
           && node->AtkResNode.Type == NodeType.Text
           && _addons.TryGetValue(addonName, out var state)
           && state.Swaps.TryGetValue((nint)node, out var swap)
           && node->NodeText.AsSpan().SequenceEqual(swap.AppliedBytes);

    public bool ShouldRetryEmptyScan(string addonName, long minIntervalMs)
    {
        if (!_addons.TryGetValue(addonName, out var state))
            return true;

        if (state.Swaps.Count > 0 || state.SettledEmpty)
            return false;

        if (state.Dirty)
            return true;

        return minIntervalMs >= 0
               && state.EmptyScanCount < MaxEmptyScanRetries
               && Environment.TickCount64 - state.LastScanTickMs >= minIntervalMs;
    }

    public void MarkScanned(string addonName, bool clearDirty = true, bool settledEmpty = false)
    {
        var state = GetOrAddState(addonName);
        state.LastScanTickMs = Environment.TickCount64;
        if (clearDirty)
            state.Dirty = false;

        if (state.Swaps.Count > 0)
        {
            state.ResetEmptyRetry();
        }
        else if (settledEmpty)
        {
            state.SettledEmpty = true;
        }
        else
        {
            state.EmptyScanCount++;
            if (state.EmptyScanCount >= MaxEmptyScanRetries)
            {
                state.SettledEmpty = true;
                state.Dirty = false;
            }
        }
    }

    public bool TryLatchDiagnosticKey(string addonName, string key)
    {
        var state = GetOrAddState(addonName);
        state.LoggedDiagnostics ??= new HashSet<string>(StringComparer.Ordinal);
        return state.LoggedDiagnostics.Count < 64 && state.LoggedDiagnostics.Add(key);
    }

    public bool NeedsRescan(
        string addonName,
        AtkUnitBase* addon,
        bool forceDirty,
        out bool changedByGame,
        long retryEmptyMs = 250)
    {
        changedByGame = false;
        if (addon is null)
            return false;

        if (BindAddon(addonName, addon))
            return true;

        if (forceDirty || IsDirty(addonName))
            return true;

        if (SyncForDraw(addonName))
        {
            changedByGame = true;
            return true;
        }

        return retryEmptyMs >= 0 && ShouldRetryEmptyScan(addonName, retryEmptyMs);
    }

    public bool NeedsRescan(string addonName, AtkUnitBase* addon, long retryEmptyMs = 250)
        => NeedsRescan(addonName, addon, forceDirty: false, out _, retryEmptyMs);

    public void ClearSwapsForRescan(string addonName, AtkUnitBase* addon)
    {
        if (HasEntries(addonName))
            ClearAddon(addonName, addon);
        else if (addon is not null)
            BindAddon(addonName, addon);
    }

    public bool ShouldCheckFingerprint(string addonName, long intervalMs = 150)
    {
        var state = GetOrAddState(addonName);
        var now = Environment.TickCount64;
        if (now - state.LastFingerprintTickMs < intervalMs)
            return false;

        state.LastFingerprintTickMs = now;
        return true;
    }

    public bool CheckPeriodicFingerprint(
        string addonName,
        AtkUnitBase* addon,
        bool includeListRenderers = true,
        bool skipEditableInputs = false,
        bool includeNestedListRenderers = false,
        long intervalMs = 150)
    {
        if (IsDirty(addonName) || !ShouldCheckFingerprint(addonName, intervalMs))
            return false;

        var fp = ComputeVisibleTextFingerprint(
            addon,
            includeListRenderers,
            excludedNodes: null,
            skipEditableInputs,
            includeNestedListRenderers);
        if (fp != GetOrAddState(addonName).Fingerprint)
        {
            MarkDirty(addonName);
            return true;
        }

        return false;
    }

    public bool UpdateFingerprintAndMarkDirtyIfChanged(string addonName, ulong fingerprint)
    {
        var state = GetOrAddState(addonName);
        if (fingerprint != state.Fingerprint)
        {
            state.Dirty = true;
            return true;
        }

        return false;
    }

    public void RecordFingerprint(string addonName, ulong fingerprint)
    {
        var state = GetOrAddState(addonName);
        state.Fingerprint = fingerprint;
        state.LastFingerprintTickMs = Environment.TickCount64;
    }

    public void RecordVisibleTextFingerprint(
        string addonName,
        AtkUnitBase* addon,
        bool includeListRenderers = true,
        bool skipEditableInputs = false,
        bool includeNestedListRenderers = false)
    {
        var fp = ComputeVisibleTextFingerprint(
            addon,
            includeListRenderers,
            excludedNodes: null,
            skipEditableInputs,
            includeNestedListRenderers);
        RecordFingerprint(addonName, fp);
    }

    public ulong GetFingerprint(string addonName)
        => _addons.TryGetValue(addonName, out var state) ? state.Fingerprint : 0;

    public void ResetFingerprint(string addonName)
    {
        if (_addons.TryGetValue(addonName, out var state))
            state.ResetFingerprint();
    }

    public bool SwapFittedPreserveLayout(
        string addonName,
        AtkTextNode* node,
        string text,
        int minColumnWidth = 80,
        ushort maxWrapExtraHeight = 0)
    {
        if (node is null || string.IsNullOrEmpty(text))
            return false;

        if (TryApplyExistingSwap(addonName, node, text, NodeFitMode.PreserveLayout))
            return true;

        if (_addons.TryGetValue(addonName, out var state)
            && state.Defaults.TryGetValue((nint)node, out var cachedDefaults))
        {
            node->FontSize = cachedDefaults.FontSize;
            node->LineSpacing = cachedDefaults.LineSpacing;
        }

        var maxWidth = GetColumnMaxWidth(addonName, node);
        var fittedText = maxWidth >= minColumnWidth
            ? TextFitter.TruncateToFit(
                text,
                maxWidth,
                candidate => _ops.MeasureText(node, candidate).Width)
            : text;
        return SwapUtf8(
            addonName,
            node,
            text,
            ToNullTerminatedUtf8(fittedText),
            NodeFitMode.PreserveLayout,
            maxWrapExtraHeight);
    }

    public bool SwapText(
        string addonName,
        AtkTextNode* node,
        string text,
        NodeFitMode fitMode = NodeFitMode.GrowSingleLine,
        ushort maxWrapExtraHeight = 32)
    {
        if (node is null || string.IsNullOrEmpty(text))
            return false;

        if (TryApplyExistingSwap(addonName, node, text, fitMode))
            return true;

        var displayKey = text;
        var fittedText = text;
        ushort explicitFitWidth = 0;

        if (fitMode == NodeFitMode.FitColumnEllipsis)
        {
            var effectiveFlags = node->TextFlags;
            var baseWidth = node->Width;
            if (_addons.TryGetValue(addonName, out var addonState))
            {
                if (addonState.Defaults.TryGetValue((nint)node, out var cachedDefaults))
                {
                    effectiveFlags = cachedDefaults.Flags;
                    node->FontSize = cachedDefaults.FontSize;
                    node->LineSpacing = cachedDefaults.LineSpacing;
                }

                if (addonState.Swaps.TryGetValue((nint)node, out var existingSwap))
                    baseWidth = existingSwap.OriginalWidth;
            }

            var maxWidth = ComputeColumnMaxWidth(node, baseWidth, effectiveFlags);
            if (maxWidth > 0)
            {
                fittedText = TextFitter.TruncateToFit(
                    text,
                    maxWidth,
                    candidate => _ops.MeasureText(node, candidate).Width);
                var (measuredW, _) = _ops.MeasureText(node, fittedText);
                explicitFitWidth = (ushort)Math.Clamp(measuredW, Math.Min((int)baseWidth, maxWidth), maxWidth);
            }
        }

        return SwapUtf8Core(addonName, node, displayKey, ToNullTerminatedUtf8(fittedText), fitMode, maxWrapExtraHeight, explicitFitWidth);
    }

    public int GetColumnMaxWidth(AtkTextNode* node)
        => node is null ? 0 : ComputeColumnMaxWidth(node, node->Width, node->TextFlags);

    public int GetColumnMaxWidth(string addonName, AtkTextNode* node)
    {
        if (node is null)
            return 0;

        var effectiveFlags = node->TextFlags;
        var baseWidth = node->Width;
        if (_addons.TryGetValue(addonName, out var state))
        {
            if (state.Defaults.TryGetValue((nint)node, out var cachedDefaults))
                effectiveFlags = cachedDefaults.Flags;

            if (state.Swaps.TryGetValue((nint)node, out var existingSwap))
                baseWidth = existingSwap.OriginalWidth;
        }

        return ComputeColumnMaxWidth(node, baseWidth, effectiveFlags);
    }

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

    private bool TryApplyExistingSwap(string addonName, AtkTextNode* node, string displayKey, NodeFitMode fitMode)
    {
        if (!_addons.TryGetValue(addonName, out var state)
            || !state.Swaps.TryGetValue((nint)node, out var existing))
        {
            return false;
        }

        var currentSpan = node->NodeText.AsSpan();
        if (!string.Equals(existing.DisplayKey, displayKey, StringComparison.Ordinal)
            || existing.FitMode != fitMode
            || (!currentSpan.SequenceEqual(existing.AppliedBytes)
                && !currentSpan.SequenceEqual(existing.OriginalBytes)))
        {
            return false;
        }

        ApplySwap(node, existing);
        return true;
    }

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
            if (TryApplyExistingSwap(addonName, node, displayKey, fitMode))
                return true;

            RestoreSwap(node, existing);
        }

        var originalSpan = node->NodeText.AsSpan();
        if (originalSpan.IsEmpty)
        {
            entries.Remove(address);
            return false;
        }

        // Cache pristine ULD defaults on first encounter per addon lifetime so reused tooltip
        // nodes (ActionDetail, Tooltip) never inherit a shrunk FontSize from an earlier hover.
        if (!state.Defaults.TryGetValue(address, out var defaults))
        {
            defaults = new NodeStyleDefaults(node->FontSize, node->LineSpacing, node->TextFlags);
            state.Defaults[address] = defaults;
        }

        var originalUtf8 = SeStringNodeText.CopyNullTerminated(originalSpan);
        var originalFlags = defaults.Flags;
        var originalWidth = node->Width;
        var originalHeight = node->Height;
        var originalFontSize = defaults.FontSize;
        var originalLineSpacing = defaults.LineSpacing;
        node->FontSize = originalFontSize;
        node->LineSpacing = originalLineSpacing;

        var chosenUtf8 = chineseUtf8;
        ushort fittedWidth = originalWidth;
        ushort fittedHeight = originalHeight;
        TextFlags fittedFlags = originalFlags;
        byte fittedFontSize = originalFontSize;
        byte fittedLineSpacing = originalLineSpacing;
        var skipResize = fitMode is NodeFitMode.FitColumnEllipsis or NodeFitMode.PreserveLayout;

        if (fitMode == NodeFitMode.FitColumnEllipsis)
        {
            FitColumnEllipsis(
                node,
                chosenUtf8,
                originalFlags,
                originalWidth,
                originalHeight,
                explicitFitWidth,
                out fittedFlags,
                out fittedWidth);
        }
        else if (fitMode == NodeFitMode.PreserveLayout)
        {
            FitPreserveLayout(node, chosenUtf8, originalFlags, originalWidth, originalHeight);
        }
        else if (fitMode == NodeFitMode.GrowSingleLine)
        {
            FitGrowSingleLine(
                node,
                chosenUtf8,
                originalFlags,
                originalWidth,
                originalHeight,
                out fittedFlags,
                out fittedWidth);
        }
        else if (!FitWrapMultiLine(
                     node,
                     ref chosenUtf8,
                     originalUtf8,
                     compactFallbackUtf8,
                     originalFlags,
                     originalWidth,
                     originalHeight,
                     originalFontSize,
                     originalLineSpacing,
                     explicitFitWidth,
                     maxWrapExtraHeight,
                     allowShrinkHeight,
                     ref skipResize,
                     out fittedWidth,
                     out fittedHeight,
                     out fittedFontSize,
                     out fittedLineSpacing))
        {
            entries.Remove(address);
            return false;
        }

        // Capture post-SetText bytes because WordWrap rewrites \n / NewLine macros to \r and
        // inserts \r at wrap boundaries.
        var appliedUtf8 = SeStringNodeText.CopyNullTerminated(node->NodeText.AsSpan());

        entries[address] = new NodeSwap(
            displayKey,
            originalUtf8,
            chosenUtf8,
            appliedUtf8,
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

    /// <summary>
    /// Persistent PreDraw check: when the node already holds our Chinese bytes, does nothing
    /// (zero <c>SetText</c>, zero glyph-cache invalidation). Re-applies only if the game
    /// rewrote the same English bytes (or <see cref="RestoreAfterDraw"/> restored them), and
    /// signals <see langword="true"/> when new text appeared or the addon was recreated.
    /// </summary>
    public bool SyncForDraw(string addonName, AtkUnitBase* addon)
    {
        if (addon is null)
            return false;

        if (BindAddon(addonName, addon))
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
            if (node is null || node->AtkResNode.Type != NodeType.Text)
            {
                changedByGame = true;
                continue;
            }

            var current = node->NodeText.AsSpan();
            if (current.SequenceEqual(swap.AppliedBytes))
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

    /// <summary>
    /// Detects swapped nodes where a third-party plugin appended or prepended bytes around our
    /// translated text, reconstructs <c>prefix + OriginalBytes + suffix</c>, restores original
    /// node styling, and removes those entries from active swaps so the subsequent rescan can
    /// splice cleanly while preserving the external suffix and full English restore capability.
    /// </summary>
    public bool RestoreSwapsWithExternalAffixes(string addonName, AtkUnitBase* addon)
    {
        if (addon is null
            || !_addons.TryGetValue(addonName, out var state)
            || state.AddonAddress != (nint)addon
            || state.Swaps.Count == 0)
        {
            return false;
        }

        _staleScratch.Clear();
        var restoredAny = false;

        foreach (var (address, swap) in state.Swaps)
        {
            var node = (AtkTextNode*)address;
            if (node is null || node->AtkResNode.Type != NodeType.Text)
                continue;

            var current = node->NodeText.AsSpan();
            if (current.IsEmpty
                || current.SequenceEqual(swap.AppliedBytes)
                || current.SequenceEqual(swap.OriginalBytes))
            {
                continue;
            }

            var needle = swap.AppliedBytes;
            var idx = needle.IsEmpty ? -1 : current.IndexOf(needle);
            if (idx < 0 && swap.ChineseUtf8.Length > 1)
            {
                needle = swap.ChineseUtf8.AsSpan(0, swap.ChineseUtf8.Length - 1);
                idx = needle.IsEmpty ? -1 : current.IndexOf(needle);
            }

            if (idx < 0 || current.Length <= needle.Length)
                continue;

            var prefix = current[..idx];
            var suffix = current[(idx + needle.Length)..];
            var original = swap.OriginalBytes;

            var merged = new byte[prefix.Length + original.Length + suffix.Length + 1];
            var cursor = 0;
            prefix.CopyTo(merged.AsSpan(cursor));
            cursor += prefix.Length;
            original.CopyTo(merged.AsSpan(cursor));
            cursor += original.Length;
            suffix.CopyTo(merged.AsSpan(cursor));

            if (swap.FittedFontSize != swap.OriginalFontSize && node->FontSize == swap.FittedFontSize)
                node->FontSize = swap.OriginalFontSize;
            if (swap.FittedLineSpacing != swap.OriginalLineSpacing && node->LineSpacing == swap.FittedLineSpacing)
                node->LineSpacing = swap.OriginalLineSpacing;

            RestoreOriginalTextWithoutRewrap(
                node,
                merged,
                swap.OriginalFlags,
                swap.OriginalWidth,
                swap.OriginalHeight,
                _ops.SetText);

            _staleScratch.Add(address);
            restoredAny = true;
        }

        for (var i = 0; i < _staleScratch.Count; i++)
            state.Swaps.Remove(_staleScratch[i]);

        return restoredAny;
    }

    public bool ApplyForDraw(string addonName)
        => SyncForDraw(addonName);

    public bool ApplyForDraw(string addonName, AtkUnitBase* addon)
        => SyncForDraw(addonName, addon);

    public void RestoreAfterDraw(string addonName, AtkUnitBase* addon)
    {
        if (addon is null || BindAddon(addonName, addon))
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
            if (node is not null && node->AtkResNode.Type == NodeType.Text)
                RestoreSwap(node, swap);
        }
    }

    public void ClearAddon(string addonName, AtkUnitBase* addon)
    {
        if (addon is null)
        {
            // Never dereference cached node pointers when the addon is no longer loaded.
            if (_addons.TryGetValue(addonName, out var state))
            {
                state.Swaps.Clear();
                state.Defaults.Clear();
                state.Dirty = true;
                state.ResetEmptyRetry();
                state.ResetDiagnostics();
                state.ResetFingerprint();
                state.AddonAddress = 0;
            }

            return;
        }

        if (BindAddon(addonName, addon))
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
            state.ResetEmptyRetry();
            state.ResetDiagnostics();
            state.ResetFingerprint();
        }
    }

    public void DropAddon(string addonName)
        => _addons.Remove(addonName);

    /// <summary>
    /// Safely restores every tracked addon by first verifying each addon's live pointer via
    /// <paramref name="gameGui"/> (or <paramref name="resolveAddon"/>), ensuring unloaded addons
    /// drop stale node pointers instead of dereferencing freed memory.
    /// </summary>
    public void RestoreAllLive(
        IGameGui gameGui,
        IReadOnlyList<string> addonNames,
        Func<string, nint>? resolveAddon = null)
    {
        for (var i = 0; i < addonNames.Count; i++)
        {
            var addonName = addonNames[i];
            if (!_addons.ContainsKey(addonName))
                continue;

            var liveAddon = resolveAddon is not null
                ? (AtkUnitBase*)resolveAddon(addonName)
                : (AtkUnitBase*)gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
            ClearAddon(addonName, liveAddon);
        }

        // Drop any remaining state for addons outside addonNames without dereferencing.
        foreach (var (_, state) in _addons)
        {
            if (state.Swaps.Count > 0)
            {
                state.Swaps.Clear();
                state.Defaults.Clear();
                state.Dirty = true;
                state.ResetEmptyRetry();
                state.ResetDiagnostics();
                state.ResetFingerprint();
                state.AddonAddress = 0;
            }
        }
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

    public static byte[] ToNullTerminatedUtf8(string text)
        => SeStringNodeText.ToNullTerminatedUtf8(text);

    private sealed class AddonState
    {
        public nint AddonAddress { get; set; }
        public Dictionary<nint, NodeSwap> Swaps { get; } = [];
        public Dictionary<nint, NodeStyleDefaults> Defaults { get; } = [];
        public bool Dirty { get; set; } = true;
        public long LastScanTickMs { get; set; }
        public ulong Fingerprint { get; set; }
        public long LastFingerprintTickMs { get; set; }
        public int EmptyScanCount { get; set; }
        public bool SettledEmpty { get; set; }
        public HashSet<string>? LoggedDiagnostics { get; set; }

        public void ResetFingerprint()
        {
            Fingerprint = 0;
            LastFingerprintTickMs = 0;
        }

        public void ResetEmptyRetry()
        {
            EmptyScanCount = 0;
            SettledEmpty = false;
        }

        public void ResetDiagnostics()
        {
            LoggedDiagnostics?.Clear();
        }
    }

    private readonly record struct NodeStyleDefaults(
        byte FontSize,
        byte LineSpacing,
        TextFlags Flags);

    private sealed record NodeSwap(
        string DisplayKey,
        byte[] OriginalUtf8,
        byte[] ChineseUtf8,
        byte[] AppliedUtf8,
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
        public byte[] AppliedUtf8 { get; set; } = AppliedUtf8;

        public ReadOnlySpan<byte> OriginalBytes => OriginalUtf8.AsSpan(0, OriginalUtf8.Length - 1);

        public ReadOnlySpan<byte> AppliedBytes => AppliedUtf8.AsSpan(0, AppliedUtf8.Length - 1);
    }
}
