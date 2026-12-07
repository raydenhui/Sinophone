using System.Globalization;

namespace Sinophone.NativeUi;

/// <summary>Outcome of checking whether one cached <c>ExcelSheet</c> can be cleared safely at runtime.</summary>
public enum ExdSheetFlushDecision
{
    Flush,
    SkipNotLoaded,
    SkipHashTable,
    SkipActiveWaiters,
    SkipPinnedRows,
    SkipEmpty,
}

/// <summary>Snapshot of one live <c>ExcelSheet</c> inspected for safe RingBuffer cache clearing.</summary>
public sealed record ExdSheetFlushCandidate(
    string SheetName,
    bool Loaded,
    uint RowCapacity,
    uint AllocatedRowCount,
    int WaiterCount,
    int PinnedRowCount);

/// <summary>Result of clearing safe RingBuffer EXD row caches.</summary>
public sealed record ExdCacheFlushSummary(
    int Inspected,
    int Flushed,
    int RowsCleared,
    int SkippedHashTable,
    int SkippedWaiters,
    int SkippedPinned,
    int SkippedEmpty,
    int SkippedNotLoaded,
    IReadOnlyList<string> FlushedSheets,
    string? Error = null);

/// <summary>
/// Pure rules for selecting changed EXD sheets and checking whether a sheet's row cache is safe
/// to clear at runtime without losing permanent hash-table rows or freeing pinned wrappers.
/// </summary>
public static class ExdCacheFlushPolicy
{
    private static readonly string[] KnownLanguageSuffixes =
    [
        "_en",
        "_ja",
        "_de",
        "_fr",
        "_chs",
        "_cht",
        "_ko",
    ];

    public static ExdSheetFlushDecision EvaluateSheet(ExdSheetFlushCandidate candidate)
    {
        if (!candidate.Loaded)
            return ExdSheetFlushDecision.SkipNotLoaded;

        // Sheets with RowCapacity == 0 use HashTableExcelPageRowResolver and never lazy-load from
        // disk in ExcelSheet::GetRowById; clearing them leaves callers with null rows.
        if (candidate.RowCapacity == 0)
            return ExdSheetFlushDecision.SkipHashTable;

        if (candidate.WaiterCount > 0)
            return ExdSheetFlushDecision.SkipActiveWaiters;

        if (candidate.PinnedRowCount > 0)
            return ExdSheetFlushDecision.SkipPinnedRows;

        if (candidate.AllocatedRowCount == 0)
            return ExdSheetFlushDecision.SkipEmpty;

        return ExdSheetFlushDecision.Flush;
    }

    public static string? ExtractSheetName(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return null;

        var normalized = gamePath.Trim().Replace('\\', '/').TrimStart('/');
        if (!normalized.StartsWith("exd/", StringComparison.OrdinalIgnoreCase)
            || !normalized.EndsWith(".exd", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var core = normalized["exd/".Length..^".exd".Length];
        if (core.Length == 0)
            return null;

        foreach (var suffix in KnownLanguageSuffixes)
        {
            if (core.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                core = core[..^suffix.Length];
                break;
            }
        }

        var lastUnderscore = core.LastIndexOf('_');
        if (lastUnderscore <= 0 || lastUnderscore == core.Length - 1)
            return null;

        var startIdPart = core[(lastUnderscore + 1)..];
        if (!uint.TryParse(startIdPart, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return null;

        var sheetName = core[..lastUnderscore];
        return sheetName.Length == 0 ? null : sheetName;
    }

    public static IReadOnlyList<string> ComputeChangedSheets(
        IReadOnlyDictionary<string, string>? previousRoutes,
        IReadOnlyDictionary<string, string>? nextRoutes)
    {
        var sheets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (previousRoutes is not null)
        {
            foreach (var (gamePath, previousLocal) in previousRoutes)
            {
                if (nextRoutes is null
                    || !nextRoutes.TryGetValue(gamePath, out var nextLocal)
                    || !StringComparer.OrdinalIgnoreCase.Equals(previousLocal, nextLocal))
                {
                    var sheet = ExtractSheetName(gamePath);
                    if (sheet is not null)
                        sheets.Add(sheet);
                }
            }
        }

        if (nextRoutes is not null)
        {
            foreach (var (gamePath, nextLocal) in nextRoutes)
            {
                if (previousRoutes is null
                    || !previousRoutes.TryGetValue(gamePath, out var previousLocal)
                    || !StringComparer.OrdinalIgnoreCase.Equals(previousLocal, nextLocal))
                {
                    var sheet = ExtractSheetName(gamePath);
                    if (sheet is not null)
                        sheets.Add(sheet);
                }
            }
        }

        var ordered = sheets.ToArray();
        Array.Sort(ordered, StringComparer.OrdinalIgnoreCase);
        return ordered;
    }

    public static (bool Valid, uint ClientLanguage) ToClientLanguageArgument(int excelLanguage)
    {
        // ExdModule::ChangeLanguage expects ClientLanguage (0=JA, 1=EN, 2=DE, 3=FR) and increments
        // it to ExcelLanguage (1..4) internally.
        if (excelLanguage is >= 1 and <= 4)
            return (true, (uint)(excelLanguage - 1));

        return (false, 0u);
    }

    public static string FormatFlushSummary(ExdCacheFlushSummary summary)
    {
        if (summary.Error is not null)
            return $"RingBuffer flush failed: {summary.Error}";

        return $"RingBuffer flush: cleared {summary.Flushed}/{summary.Inspected} sheet(s) ({summary.RowsCleared} row(s)), " +
               $"skipped HashTable={summary.SkippedHashTable}, Empty={summary.SkippedEmpty}, " +
               $"Pinned={summary.SkippedPinned}, Waiters={summary.SkippedWaiters}, NotLoaded={summary.SkippedNotLoaded}.";
    }
}
