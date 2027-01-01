using FFXIVClientStructs.FFXIV.Component.Excel;
using ClientFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace Sinophone.NativeUi;

/// <summary>
/// Clears safe lazy-loaded (<c>RingBuffer</c>) EXD sheet caches on the framework thread on demand.
/// Production game pages are restart-locked; this helper is used by the dev Testing tab and
/// <c>ExdCacheProbe</c>.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class ExdCacheReloader
{
    internal const int ExcelSheetRowCapacityOffset = 0xA8;

    private readonly IFramework _framework;
    private readonly PluginLog _log;

    public ExdCacheReloader(IFramework framework, PluginLog log)
    {
        _framework = framework;
        _log = log;
    }

    /// <summary>
    /// Walks the ring buffer's active row list and counts entries whose <c>RowWrapper.RefCount</c>
    /// is still non-zero. If the list looks malformed, fails closed so callers skip clearing.
    /// </summary>
    public static int CountPinnedRingBufferRows(RingBufferExcelPageRowResolver* ring)
    {
        if (ring is null)
            return 0;

        var sentinel = (nint)(&ring->Last);
        var maxSteps = (int)Math.Min(Math.Max(ring->RowsAllocated, ring->RowsCapacity) + 64u, 100_000u);
        var pinned = 0;
        var steps = 0;

        for (var node = ring->First.Next;
             node is not null && (nint)node != sentinel && steps < maxSteps;
             node = node->LinkedList.Next, steps++)
        {
            if (node->RowWrapper.RefCount > 0)
                pinned++;
        }

        if (steps >= maxSteps)
            return Math.Max(pinned, 1);

        return pinned;
    }

    public Task<ExdCacheFlushSummary> FlushRingBufferSheetsAsync(IReadOnlyCollection<string> sheetNames)
    {
        if (sheetNames.Count == 0)
            return Task.FromResult(new ExdCacheFlushSummary(0, 0, 0, 0, 0, 0, 0, 0, []));

        return _framework.RunOnFrameworkThread(() => FlushRingBufferSheetsOnFrameworkThread(sheetNames));
    }

    private ExdCacheFlushSummary FlushRingBufferSheetsOnFrameworkThread(IReadOnlyCollection<string> sheetNames)
    {
        if (_framework.IsFrameworkUnloading)
        {
            return new ExdCacheFlushSummary(
                0, 0, 0, 0, 0, 0, 0, 0, [], Error: "Framework is unloading.");
        }

        var framework = ClientFramework.Instance();
        var exd = framework is null ? null : framework->ExdModule;
        if (exd is null)
        {
            return new ExdCacheFlushSummary(
                0, 0, 0, 0, 0, 0, 0, 0, [], Error: "ExdModule is unavailable.");
        }

        var uniqueNames = new HashSet<string>(sheetNames, StringComparer.OrdinalIgnoreCase);
        var inspected = 0;
        var flushed = 0;
        var rowsCleared = 0;
        var skippedHashTable = 0;
        var skippedWaiters = 0;
        var skippedPinned = 0;
        var skippedEmpty = 0;
        var skippedNotLoaded = 0;
        var flushedSheets = new List<string>();

        foreach (var name in uniqueNames)
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;

            inspected++;
            var sheet = exd->GetSheetByName(name);
            ExdSheetFlushCandidate candidate;
            if (sheet is null)
            {
                candidate = new ExdSheetFlushCandidate(name, false, 0, 0, 0, 0);
            }
            else
            {
                var rowCapacity = *(uint*)((byte*)sheet + ExcelSheetRowCapacityOffset);
                var allocated = sheet->RowResolver is null ? 0u : sheet->RowResolver->GetAllocatedRowCount();
                var waiters = sheet->Waiters.Count;
                var pinned = rowCapacity > 0 && sheet->RowResolver is not null
                    ? CountPinnedRingBufferRows((RingBufferExcelPageRowResolver*)sheet->RowResolver)
                    : 0;
                candidate = new ExdSheetFlushCandidate(
                    name,
                    true,
                    rowCapacity,
                    allocated,
                    waiters,
                    pinned);
            }

            switch (ExdCacheFlushPolicy.EvaluateSheet(candidate))
            {
                case ExdSheetFlushDecision.Flush:
                    sheet->RowResolver->Clear();
                    flushed++;
                    rowsCleared += (int)candidate.AllocatedRowCount;
                    flushedSheets.Add(name);
                    break;
                case ExdSheetFlushDecision.SkipNotLoaded:
                    skippedNotLoaded++;
                    break;
                case ExdSheetFlushDecision.SkipHashTable:
                    skippedHashTable++;
                    break;
                case ExdSheetFlushDecision.SkipActiveWaiters:
                    skippedWaiters++;
                    break;
                case ExdSheetFlushDecision.SkipPinnedRows:
                    skippedPinned++;
                    break;
                case ExdSheetFlushDecision.SkipEmpty:
                    skippedEmpty++;
                    break;
            }
        }

        var summary = new ExdCacheFlushSummary(
            inspected,
            flushed,
            rowsCleared,
            skippedHashTable,
            skippedWaiters,
            skippedPinned,
            skippedEmpty,
            skippedNotLoaded,
            flushedSheets);

        if (flushed > 0)
        {
            _log.Info(
                "Native pages: flushed {Flushed}/{Inspected} RingBuffer EXD sheet(s) ({Rows} row(s): {Sheets}); skipped HashTable={HashTable}, Pinned={Pinned}, Waiters={Waiters}, Empty={Empty}, NotLoaded={NotLoaded}.",
                flushed,
                inspected,
                rowsCleared,
                string.Join(", ", flushedSheets.Take(12)),
                skippedHashTable,
                skippedPinned,
                skippedWaiters,
                skippedEmpty,
                skippedNotLoaded);
        }
        else
        {
            _log.Debug("Native pages: {Summary}", ExdCacheFlushPolicy.FormatFlushSummary(summary));
        }

        return summary;
    }
}
