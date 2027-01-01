using Sinophone.Diagnostics;

namespace Sinophone.Tests;

public class ExdCacheProbeTests
{
    [Fact]
    public void BuildProbeSheetList_IncludesDefaultsAndCustomWithoutDuplicates()
    {
        var defaultsOnly = ExdCacheProbe.BuildProbeSheetList(null);
        Assert.Equal(ExdCacheProbe.DefaultProbeSheets.Count, defaultsOnly.Count);
        Assert.Contains("Addon", defaultsOnly);
        Assert.Contains("DefaultTalk", defaultsOnly);

        var duplicateCustom = ExdCacheProbe.BuildProbeSheetList("  addon ");
        Assert.Equal(ExdCacheProbe.DefaultProbeSheets.Count, duplicateCustom.Count);

        var custom = ExdCacheProbe.BuildProbeSheetList("  quest/000/Cls_00001  ");
        Assert.Equal(ExdCacheProbe.DefaultProbeSheets.Count + 1, custom.Count);
        Assert.Equal("quest/000/Cls_00001", custom[^1]);
    }

    [Fact]
    public void ExcelSheetRowCapacityOffset_MatchesExpectedOffset()
        => Assert.Equal(0xA8, Sinophone.NativeUi.ExdCacheReloader.ExcelSheetRowCapacityOffset);

    [Fact]
    public void ClassifyResolvers_AssignsStableOrdinalLabelsPerDistinctNonZeroVTable()
    {
        var sheets = new[]
        {
            new ExdSheetProbeEntry("Addon", true, 1, 1, 1, 100, 100, 0, 0x1111),
            new ExdSheetProbeEntry("Item", true, 2, 1, 1, 500, 200, 0, 0x2222),
            new ExdSheetProbeEntry("DefaultTalk", true, 3, 1, 1, 300, 50, 0, 0x1111),
            new ExdSheetProbeEntry("Quest", false, 0, 0, 0, 0, 0, 0, 0),
        };

        var labels = ExdCacheProbe.ClassifyResolvers(sheets);

        Assert.Equal(2, labels.Count);
        Assert.Equal("Resolver#1", labels[0x1111]);
        Assert.Equal("Resolver#2", labels[0x2222]);
        Assert.False(labels.ContainsKey(0));
    }

    [Fact]
    public void SummarizeHandles_CountsAllHandlesOrdersTopPinnedAndPreservesTruncation()
    {
        var handles = new[]
        {
            new ExdPinnedHandle("exd/Unpinned.exd", 0),
            new ExdPinnedHandle("exd/Addon_0_en.exd", 4),
            new ExdPinnedHandle("exd/Item_0_en.exd", 12),
            new ExdPinnedHandle("exd/Action_0_en.exd", 12),
            new ExdPinnedHandle("exd/Quest_0_en.exd", 1),
        };

        var summary = ExdCacheProbe.SummarizeHandles(handles, topLimit: 2, truncated: true);

        Assert.Equal(5, summary.TotalHandles);
        Assert.Equal(3 + 1, summary.PinnedHandles);
        Assert.True(summary.Truncated);
        Assert.Equal(2, summary.TopPinned.Count);
        Assert.Equal("exd/Action_0_en.exd", summary.TopPinned[0].Path);
        Assert.Equal(12u, summary.TopPinned[0].RefCount);
        Assert.Equal("exd/Item_0_en.exd", summary.TopPinned[1].Path);
    }

    [Fact]
    public void FormatReport_FormatsPopulatedAndUnavailableReportsCleanly()
    {
        var report = new ExdCacheProbeReport(
            new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc),
            new ExdHandleSummary(
                142,
                2,
                [new ExdPinnedHandle("exd/Addon_0_en.exd", 3)],
                Truncated: false,
                Error: null),
            [
                new ExdSheetProbeEntry("Addon", true, 12, 1, 1, 16000, 4000, 0, 0xABCD),
                new ExdSheetProbeEntry("Item", true, 10, 2, 0, 52801, 600, 0, 0xBCDE, RowCapacity: 600, PinnedRowCount: 0),
                new ExdSheetProbeEntry("Custom", false, 0, 0, 0, 0, 0, 0, 0),
            ],
            new FontManagerProbeSnapshot(
                Available: true,
                SetupState: 3,
                FontCount: 16,
                FontSetCount: 4,
                BuiltFonts: 16,
                ReadyFonts: 16,
                IsUiReady: true,
                UiScene: "GameMain",
                ActivePackId: "SinophoneCJK",
                AppliedPackId: "SinophoneCJK",
                HooksInstalled: true,
                IsReloading: false,
                ActiveRoutes: 58,
                SessionRootedPaths: 58,
                SessionTextureCrcs: 12,
                AllocatedPointers: 58,
                Error: null));

        var formatted = ExdCacheProbe.FormatReport(report);

        Assert.Contains("SetupState=3, Fonts=16 (Built=16, Ready=16)", formatted);
        Assert.Contains("SelectedPack='SinophoneCJK', AppliedPack='SinophoneCJK'", formatted);
        Assert.Contains("Total=142, Pinned (RefCount > 0)=2", formatted);
        Assert.Contains("RefCount=   3  exd/Addon_0_en.exd", formatted);
        Assert.Contains("rows=4000/16000", formatted);
        Assert.Contains("type=HashTable", formatted);
        Assert.Contains("Resolver#1 (0xABCD)", formatted);
        Assert.Contains("type=Ring(cap=600,pin=0)", formatted);
        Assert.Contains("Custom                  (not loaded)", formatted);

        var unavailable = new ExdCacheProbeReport(
            DateTime.UtcNow,
            ExdCacheProbe.SummarizeHandles([], error: "No RM"),
            [],
            new FontManagerProbeSnapshot(false, 0, 0, 0, 0, 0, false, "Unavailable", "", "", false, false, 0, 0, 0, 0, "No AtkStage"));

        var unavailableText = ExdCacheProbe.FormatReport(unavailable);
        Assert.Contains("AtkFontManager: unavailable (No AtkStage)", unavailableText);
        Assert.Contains("Error: No RM", unavailableText);
    }

#if SINOPHONE_TESTING
    [Fact]
    public void CaptureLive_OutsideGameReturnsSafeUnavailableReportWithoutThrowing()
    {
        var report = ExdCacheProbe.CaptureLive(fontService: null, customSheet: "CustomSheet");

        Assert.False(report.FontManager.Available);
        Assert.Equal(ExdCacheProbe.DefaultProbeSheets.Count + 1, report.Sheets.Count);
        Assert.All(report.Sheets, static sheet => Assert.False(sheet.Loaded));
    }
#endif
}
