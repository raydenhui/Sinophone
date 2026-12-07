using System.Diagnostics;
using FFXIVClientStructs.FFXIV.Common.Component.Excel;
using FFXIVClientStructs.FFXIV.Component.Excel;
using FFXIVClientStructs.FFXIV.Component.Exd;
using Action = System.Action;
using ClientFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace Sinophone.NativeUi;

/// <summary>
/// Result of triggering the engine's <c>ExdModule::ChangeLanguage</c> full EXD reload.
/// </summary>
public sealed record ExdFullReloadResult(
    bool Succeeded,
    long ElapsedMs,
    int LanguageBefore,
    int LanguageAfter,
    string Message);

/// <summary>
/// Clears safe lazy-loaded (<c>RingBuffer</c>) EXD sheet caches on the framework thread and
/// provides a dev-gated <c>ExdModule::ChangeLanguage</c> full-reload experiment.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class ExdCacheReloader
{
    private const int ExcelSheetRowCapacityOffset = 0xA8;
    private const int ExcelModulePendingLoadCountOffset = 0x7C0;
    private const string ChangeLanguageSignature =
        "48 89 5C 24 08 57 48 83 EC 20 8B 12 48 8B D9 48 8B 49 20 FF C2 E8";

    private readonly IFramework _framework;
    private readonly ISigScanner _sigScanner;
    private readonly PluginLog _log;

    private nint _changeLanguageAddress;
    private int _isReloading;

    public ExdCacheReloader(IFramework framework, ISigScanner sigScanner, PluginLog log)
    {
        _framework = framework;
        _sigScanner = sigScanner;
        _log = log;
    }

    public bool IsReloading => Volatile.Read(ref _isReloading) != 0;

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

    public Task<ExdFullReloadResult> TryReloadAllSheetsExperimentalAsync()
    {
        if (Interlocked.CompareExchange(ref _isReloading, 1, 0) != 0)
        {
            return Task.FromResult(new ExdFullReloadResult(
                false,
                0,
                0,
                0,
                "Full EXD reload is already running."));
        }

        try
        {
            return _framework.RunOnFrameworkThread(() =>
            {
                try
                {
                    return ReloadAllSheetsOnFrameworkThread();
                }
                finally
                {
                    Volatile.Write(ref _isReloading, 0);
                }
            });
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _isReloading, 0);
            return Task.FromResult(new ExdFullReloadResult(false, 0, 0, 0, ex.Message));
        }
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
                "Native pages: flushed {Flushed}/{Inspected} RingBuffer EXD sheet(s) ({Rows} row(s): {Sheets}).",
                flushed,
                inspected,
                rowsCleared,
                string.Join(", ", flushedSheets.Take(12)));
        }
        else
        {
            _log.Debug("Native pages: {Summary}", ExdCacheFlushPolicy.FormatFlushSummary(summary));
        }

        return summary;
    }

    private ExdFullReloadResult ReloadAllSheetsOnFrameworkThread()
    {
        if (_framework.IsFrameworkUnloading)
            return new ExdFullReloadResult(false, 0, 0, 0, "Framework is unloading.");

        var framework = ClientFramework.Instance();
        var exd = framework is null ? null : framework->ExdModule;
        var excel = exd is null ? null : exd->ExcelModule;
        if (exd is null || excel is null)
            return new ExdFullReloadResult(false, 0, 0, 0, "ExdModule or ExcelModule is unavailable.");

        var pendingLoads = *(uint*)((byte*)excel + ExcelModulePendingLoadCountOffset);
        if (pendingLoads != 0)
        {
            return new ExdFullReloadResult(
                false,
                0,
                (int)excel->Language,
                (int)excel->Language,
                $"ExcelModule is busy ({pendingLoads} pending load(s)).");
        }

        if (_changeLanguageAddress == 0
            && !_sigScanner.TryScanText(ChangeLanguageSignature, out _changeLanguageAddress))
        {
            return new ExdFullReloadResult(
                false,
                0,
                (int)excel->Language,
                (int)excel->Language,
                "ExdModule::ChangeLanguage signature not found.");
        }

        var currentLang = excel->Language;
        var (valid, clientLang) = ExdCacheFlushPolicy.ToClientLanguageArgument((int)currentLang);
        if (!valid)
        {
            return new ExdFullReloadResult(
                false,
                0,
                (int)currentLang,
                (int)currentLang,
                $"Unsupported ExcelLanguage {(int)currentLang} ({currentLang}).");
        }

        var sw = Stopwatch.StartNew();
        // ExcelModule::ChangeLanguage returns early if excel->Language already equals the target.
        excel->Language = ExcelLanguage.None;

        var fn = (delegate* unmanaged<ExdModule*, uint*, byte>)_changeLanguageAddress;
        var ok = fn(exd, &clientLang) != 0;
        sw.Stop();

        if (!ok && excel->Language == ExcelLanguage.None)
            excel->Language = currentLang;

        var afterLang = excel->Language;
        if (ok)
        {
            _log.Info(
                "Native pages: experimental ExdModule::ChangeLanguage succeeded in {ElapsedMs} ms (lang {Before} -> {After}).",
                sw.ElapsedMilliseconds,
                currentLang,
                afterLang);
            return new ExdFullReloadResult(
                true,
                sw.ElapsedMilliseconds,
                (int)currentLang,
                (int)afterLang,
                $"ExdModule::ChangeLanguage succeeded in {sw.ElapsedMilliseconds} ms (lang {(int)currentLang} -> {(int)afterLang}).");
        }

        _log.Warning(
            "Native pages: experimental ExdModule::ChangeLanguage returned false in {ElapsedMs} ms (lang {Before} -> {After}).",
            sw.ElapsedMilliseconds,
            currentLang,
            afterLang);
        return new ExdFullReloadResult(
            false,
            sw.ElapsedMilliseconds,
            (int)currentLang,
            (int)afterLang,
            $"ExdModule::ChangeLanguage returned false after {sw.ElapsedMilliseconds} ms (lang {(int)currentLang} -> {(int)afterLang}).");
    }
}
