#if SINOPHONE_TESTING
using FFXIVClientStructs.FFXIV.Client.System.Resource;
using FFXIVClientStructs.FFXIV.Component.Excel;
using Sinophone.Fonts;
using Sinophone.NativeUi;
using ClientFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
#endif

namespace Sinophone.Diagnostics;

public sealed record ExdPinnedHandle(string Path, uint RefCount);

public sealed record ExdHandleSummary(
    int TotalHandles,
    int PinnedHandles,
    IReadOnlyList<ExdPinnedHandle> TopPinned,
    bool Truncated,
    string? Error);

public sealed record ExdSheetProbeEntry(
    string SheetName,
    bool Loaded,
    ushort SheetIndex,
    int Language,
    int Variant,
    uint RowCount,
    uint AllocatedRowCount,
    uint WaiterCount,
    ulong ResolverVTable,
    uint RowCapacity = 0,
    int PinnedRowCount = 0);

public sealed record FontManagerProbeSnapshot(
    bool Available,
    uint SetupState,
    int FontCount,
    int FontSetCount,
    int BuiltFonts,
    int ReadyFonts,
    bool IsUiReady,
    string UiScene,
    string ActivePackId,
    string AppliedPackId,
    bool HooksInstalled,
    bool IsReloading,
    int ActiveRoutes,
    int SessionRootedPaths,
    int SessionTextureCrcs,
    int AllocatedPointers,
    string? Error);

public sealed record ExdCacheProbeReport(
    DateTime CapturedUtc,
    ExdHandleSummary Handles,
    IReadOnlyList<ExdSheetProbeEntry> Sheets,
    FontManagerProbeSnapshot FontManager);

/// <summary>
/// Read-only diagnostic snapshot of live EXD caches (<c>ResourceManager</c> handles and
/// <c>ExdModule</c> sheets) and <c>AtkFontManager</c> state for the developer Testing tab.
/// Live capture methods are compiled only when <c>SINOPHONE_TESTING</c> is set.
/// </summary>
public static class ExdCacheProbe
{
#if SINOPHONE_TESTING
    private const int MaxHandlesToScan = 10_000;
#endif

    public static readonly IReadOnlyList<string> DefaultProbeSheets =
    [
        "Addon",
        "DefaultTalk",
        "Item",
        "Action",
        "ActionTransient",
        "ENpcResident",
        "PlaceName",
        "Quest",
        "LogMessage",
        "NpcYell",
    ];

    public static IReadOnlyList<string> BuildProbeSheetList(string? customSheet)
    {
        var list = new List<string>(DefaultProbeSheets.Count + 1);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sheet in DefaultProbeSheets)
        {
            if (seen.Add(sheet))
                list.Add(sheet);
        }

        var trimmed = customSheet?.Trim();
        if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
            list.Add(trimmed);

        return list;
    }

    /// <summary>
    /// Labels distinct non-zero <see cref="ExdSheetProbeEntry.ResolverVTable"/> pointers consistently
    /// so RingBuffer vs. HashTable resolvers can be grouped across live sheets without symbols.
    /// </summary>
    public static IReadOnlyDictionary<ulong, string> ClassifyResolvers(IReadOnlyList<ExdSheetProbeEntry> sheets)
    {
        var map = new Dictionary<ulong, string>();
        var index = 1;
        foreach (var sheet in sheets)
        {
            if (sheet.ResolverVTable == 0 || map.ContainsKey(sheet.ResolverVTable))
                continue;

            map[sheet.ResolverVTable] = $"Resolver#{index++}";
        }

        return map;
    }

    public static ExdHandleSummary SummarizeHandles(
        IEnumerable<ExdPinnedHandle> handles,
        int topLimit = 15,
        bool truncated = false,
        int? totalHandlesOverride = null,
        string? error = null)
    {
        var all = handles as IReadOnlyCollection<ExdPinnedHandle> ?? handles.ToArray();
        var pinned = all
            .Where(static handle => handle.RefCount > 0)
            .ToArray();

        var top = topLimit > 0
            ? pinned
                .OrderByDescending(static handle => handle.RefCount)
                .ThenBy(static handle => handle.Path, StringComparer.OrdinalIgnoreCase)
                .Take(topLimit)
                .ToArray()
            : [];

        return new ExdHandleSummary(
            totalHandlesOverride ?? all.Count,
            pinned.Length,
            top,
            truncated,
            error);
    }

#if SINOPHONE_TESTING
    public static unsafe ExdCacheProbeReport CaptureLive(FontReplacementService? fontService, string? customSheet = null)
    {
        var handles = CaptureExdHandles();
        var sheets = CaptureSheets(BuildProbeSheetList(customSheet));
        var fontManager = CaptureFontManager(fontService);
        return new ExdCacheProbeReport(DateTime.UtcNow, handles, sheets, fontManager);
    }
#endif

    public static string FormatReport(ExdCacheProbeReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Captured UTC: {report.CapturedUtc:O}");
        sb.AppendLine();

        sb.AppendLine("=== Font Manager & Session Registry ===");
        var fm = report.FontManager;
        if (!fm.Available)
        {
            sb.AppendLine($"AtkFontManager: unavailable ({fm.Error ?? "not initialized"})");
        }
        else
        {
            sb.AppendLine(
                $"SetupState={fm.SetupState}, Fonts={fm.FontCount} (Built={fm.BuiltFonts}, Ready={fm.ReadyFonts}), " +
                $"FontSets={fm.FontSetCount}, UIReady={fm.IsUiReady}, Scene={fm.UiScene}");
        }

        sb.AppendLine(
            $"SelectedPack='{fm.ActivePackId}', AppliedPack='{fm.AppliedPackId}', " +
            $"HooksInstalled={fm.HooksInstalled}, Reloading={fm.IsReloading}");
        sb.AppendLine(
            $"ActiveRoutes={fm.ActiveRoutes}, SessionRootedPaths={fm.SessionRootedPaths}, " +
            $"SessionTextureCrcs={fm.SessionTextureCrcs}, AllocatedPointers={fm.AllocatedPointers}");
        sb.AppendLine();

        sb.AppendLine("=== ResourceManager EXD Handles ===");
        if (report.Handles.Error is not null)
        {
            sb.AppendLine($"Error: {report.Handles.Error}");
        }
        else
        {
            sb.AppendLine(
                $"Total={report.Handles.TotalHandles}{(report.Handles.Truncated ? "+" : string.Empty)}, " +
                $"Pinned (RefCount > 0)={report.Handles.PinnedHandles}");
            foreach (var handle in report.Handles.TopPinned)
                sb.AppendLine($"  RefCount={handle.RefCount,4}  {handle.Path}");
        }

        sb.AppendLine();
        sb.AppendLine("=== ExdModule Sheet Caches ===");
        var resolverLabels = ClassifyResolvers(report.Sheets);
        foreach (var sheet in report.Sheets)
        {
            if (!sheet.Loaded)
            {
                sb.AppendLine($"  {sheet.SheetName,-22}  (not loaded)");
                continue;
            }

            var resolverLabel = sheet.ResolverVTable == 0
                ? "none"
                : $"{resolverLabels[sheet.ResolverVTable]} (0x{sheet.ResolverVTable:X})";
            var typeLabel = sheet.RowCapacity > 0
                ? $"Ring(cap={sheet.RowCapacity},pin={sheet.PinnedRowCount})"
                : "HashTable";
            sb.AppendLine(
                $"  {sheet.SheetName,-22}  idx={sheet.SheetIndex,4}  lang={sheet.Language}  var={sheet.Variant}  " +
                $"rows={sheet.AllocatedRowCount}/{sheet.RowCount}  waiters={sheet.WaiterCount}  type={typeLabel}  {resolverLabel}");
        }

        return sb.ToString().TrimEnd();
    }

#if SINOPHONE_TESTING
    private static unsafe ExdHandleSummary CaptureExdHandles()
    {
        try
        {
            var rm = ResourceManager.Instance();
            if (rm is null || rm->ResourceGraph is null)
                return SummarizeHandles([], error: "ResourceManager is not available.");

            ref var container = ref rm->ResourceGraph->GetContainer(ResourceCategory.Exd);
            var total = 0;
            var truncated = false;
            var pinned = new List<ExdPinnedHandle>();

            foreach (var mapPtr in container.CategoryMaps)
            {
                if (mapPtr.Value is null)
                    continue;

                foreach (var typeEntry in *mapPtr.Value)
                {
                    if (typeEntry.Item2.Value is null)
                        continue;

                    foreach (var hashEntry in *typeEntry.Item2.Value)
                    {
                        var handle = hashEntry.Item2.Value;
                        if (handle is null)
                            continue;

                        total++;
                        if (handle->RefCount > 0)
                        {
                            var path = FontReplacementService.ReadGamePath(handle)
                                       ?? $"handle@0x{(nint)handle:X}";
                            pinned.Add(new ExdPinnedHandle(path, handle->RefCount));
                        }

                        if (total >= MaxHandlesToScan)
                        {
                            truncated = true;
                            break;
                        }
                    }

                    if (truncated)
                        break;
                }

                if (truncated)
                    break;
            }

            return SummarizeHandles(pinned, topLimit: 15, truncated: truncated, totalHandlesOverride: total);
        }
        catch (Exception ex)
        {
            return SummarizeHandles([], error: ex.Message);
        }
    }

    private static unsafe IReadOnlyList<ExdSheetProbeEntry> CaptureSheets(IReadOnlyList<string> sheetNames)
    {
        var results = new List<ExdSheetProbeEntry>(sheetNames.Count);
        try
        {
            var framework = ClientFramework.Instance();
            var exd = framework is null ? null : framework->ExdModule;
            foreach (var name in sheetNames)
            {
                if (exd is null)
                {
                    results.Add(new ExdSheetProbeEntry(name, false, 0, 0, 0, 0, 0, 0, 0));
                    continue;
                }

                var sheet = exd->GetSheetByName(name);
                if (sheet is null)
                {
                    results.Add(new ExdSheetProbeEntry(name, false, 0, 0, 0, 0, 0, 0, 0));
                    continue;
                }

                var resolverVtable = sheet->RowResolver is null
                    ? 0UL
                    : (ulong)(nint)sheet->RowResolver->VirtualTable;
                var rowCapacity = *(uint*)((byte*)sheet + ExdCacheReloader.ExcelSheetRowCapacityOffset);
                var allocatedRows = sheet->RowResolver is not null
                    ? sheet->RowResolver->GetAllocatedRowCount()
                    : sheet->GetAllocatedRowCount();
                var pinnedRows = rowCapacity > 0 && sheet->RowResolver is not null
                    ? ExdCacheReloader.CountPinnedRingBufferRows((RingBufferExcelPageRowResolver*)sheet->RowResolver)
                    : 0;
                results.Add(new ExdSheetProbeEntry(
                    name,
                    true,
                    sheet->SheetIndex,
                    (int)sheet->Language,
                    (int)sheet->Variant,
                    sheet->RowCount,
                    allocatedRows,
                    (uint)Math.Max(0, sheet->Waiters.Count),
                    resolverVtable,
                    rowCapacity,
                    pinnedRows));
            }
        }
        catch
        {
            while (results.Count < sheetNames.Count)
                results.Add(new ExdSheetProbeEntry(sheetNames[results.Count], false, 0, 0, 0, 0, 0, 0, 0));
        }

        return results;
    }

    private static unsafe FontManagerProbeSnapshot CaptureFontManager(FontReplacementService? fontService)
    {
        var stats = fontService?.GetSessionStats() ?? default;
        try
        {
            var stage = AtkStage.Instance();
            var fontManager = stage is null ? null : stage->AtkFontManager;
            var framework = ClientFramework.Instance();
            var uiModule = framework is null ? null : framework->GetUIModule();
            var raptureAtk = uiModule is null ? null : uiModule->GetRaptureAtkModule();
            var isReady = raptureAtk is not null && raptureAtk->AtkModule.IsUIReady();
            var uiScene = raptureAtk is not null ? raptureAtk->UIScene.ToString() : "Unavailable";

            if (fontManager is null)
            {
                return new FontManagerProbeSnapshot(
                    false,
                    0,
                    0,
                    0,
                    0,
                    0,
                    isReady,
                    uiScene,
                    stats.ActivePackId ?? string.Empty,
                    stats.AppliedPackId ?? string.Empty,
                    stats.HooksInstalled,
                    stats.IsReloading,
                    stats.ActiveRoutes,
                    stats.SessionRootedPaths,
                    stats.SessionTextureCrcs,
                    stats.AllocatedPointers,
                    "AtkStage or AtkFontManager unavailable.");
            }

            var built = 0;
            var ready = 0;
            foreach (var font in fontManager->FontSpan)
            {
                if ((font.Flags & AtkFontManager.FontFlags.Built) != 0)
                    built++;
                if ((font.Flags & AtkFontManager.FontFlags.Ready) != 0)
                    ready++;
            }

            return new FontManagerProbeSnapshot(
                true,
                fontManager->SetupState,
                fontManager->FontCount,
                AtkFontManager.FontSetCount,
                built,
                ready,
                isReady,
                uiScene,
                stats.ActivePackId ?? string.Empty,
                stats.AppliedPackId ?? string.Empty,
                stats.HooksInstalled,
                stats.IsReloading,
                stats.ActiveRoutes,
                stats.SessionRootedPaths,
                stats.SessionTextureCrcs,
                stats.AllocatedPointers,
                null);
        }
        catch (Exception ex)
        {
            return new FontManagerProbeSnapshot(
                false,
                0,
                0,
                0,
                0,
                0,
                false,
                "Error",
                stats.ActivePackId ?? string.Empty,
                stats.AppliedPackId ?? string.Empty,
                stats.HooksInstalled,
                stats.IsReloading,
                stats.ActiveRoutes,
                stats.SessionRootedPaths,
                stats.SessionTextureCrcs,
                stats.AllocatedPointers,
                ex.Message);
        }
    }
#endif
}
