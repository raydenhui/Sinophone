using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativeRawPageSourceTests
{
    [Fact]
    public void CompatibleAcceptsTheSameRowAndStringColumns()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 0)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 0)], 5));

        Assert.True(NativeRawPageSource.Compatible(target, source));
    }

    [Fact]
    public void CompatibleRejectsADifferentFixedRow()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 0)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(16, [0, 4], [(100, 0)], 5));

        Assert.False(NativeRawPageSource.Compatible(target, source));
    }

    [Fact]
    public void CompatibleRejectsADifferentStringOffset()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 0)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 8], [(100, 0)], 5));

        Assert.False(NativeRawPageSource.Compatible(target, source));
    }

    [Fact]
    public void CompatibleLayoutAcceptsAnExtraSourcePage()
    {
        // One client can carry a page the other does not. Every page the game asks for still has
        // to exist with the same row count, because the game sizes its row resolver from its EXH.
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 100), (100, 100)], 1));
        var source = ExhSchema.Parse(
            NativeTestData.BuildExh(12, [0, 4], [(0, 100), (100, 100), (200, 100)], 5));

        Assert.False(NativeRawPageSource.Compatible(target, source));
        Assert.True(NativeRawPageSource.CompatibleLayout(target, source));
    }

    [Fact]
    public void CompatibleLayoutRejectsAnotherRowCountForTheSamePage()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 100)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 50)], 5));

        Assert.False(NativeRawPageSource.CompatibleLayout(target, source));
    }

    [Fact]
    public void CompatibleLayoutStillRejectsADifferentRow()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 100)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(20, [0, 4], [(0, 100)], 5));

        Assert.False(NativeRawPageSource.CompatibleLayout(target, source));
    }

    [Fact]
    public void CarriesExpectedRowsAcceptsDenseAndSparsePagesWithinWindow()
    {
        var dense = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "a", "b"), 0),
            (101u, NativeTestData.BuildPayload(12, [0, 4], "c", "d"), 0),
        ]);

        var sparse = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(12, [0, 4], "a", "b"), 0),
            (500u, NativeTestData.BuildPayload(12, [0, 4], "c", "d"), 0),
        ]);

        Assert.True(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(100, 2)));
        Assert.True(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(100, 3)));
        Assert.True(NativeRawPageSource.CarriesExpectedRows(sparse, new ExhPage(0, 1000)));
        // Reject pages whose keys fall outside the EXH window or exceed RowCount.
        Assert.False(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(100, 1)));
        Assert.False(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(101, 2)));
        Assert.False(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(99, 2)));
        Assert.False(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(100, 0)));
    }

    [Fact]
    public void InstanceMethods_ReadRootExlSchemasLocalizedAndAgnosticPagesStringsAndHandleDispose()
    {
        // Mixed EXH: col 0 = string@0, col 1 = uint8@8, col 2 = string@4, col 3 = uint32@12.
        var mixedExh = NativeTestData.BuildExhWithColumns(
            fixedSize: 16,
            columns: [(0, 0), (3, 8), (0, 4), (6, 12)],
            pages: [(0, 2), (100, 1)],
            languages: [1]);
        var page0 = NativeTestData.BuildExd(
        [
            (0u, 1, NativeTestData.BuildPayload(16, [0, 4], "名稱", ""), 0),
            (1u, 1, NativeTestData.BuildPayload(16, [0, 4], "", "說明"), 0),
            (2u, 2, new byte[16], 0), // SubRowCount != 1 must be skipped
        ]);
        var corruptPage100 = new byte[] { 0x00, 0x01, 0x02 };

        var agnosticExh = NativeTestData.BuildExh(8, [0], [(0, 1)], 0);
        var agnosticPage = NativeTestData.BuildExd([(0u, NativeTestData.BuildPayload(8, [0], "無語言頁"), 0)]);

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/root.exl"] = System.Text.Encoding.UTF8.GetBytes("EXLT,2\r\nMixedSheet,1\nAgnosticSheet,-1\n\n"),
            ["exd/MixedSheet.exh"] = mixedExh,
            ["exd/MixedSheet_0_tc.exd"] = page0,
            ["exd/MixedSheet_100_tc.exd"] = corruptPage100,
            ["exd/AgnosticSheet.exh"] = agnosticExh,
            ["exd/AgnosticSheet_0.exd"] = agnosticPage,
            ["exd/CorruptExh.exh"] = [1, 2, 3],
        };

        var source = new NativeRawPageSource(path => files.GetValueOrDefault(path), "tc");

        // ListSheets parses root.exl, skips EXLT header, strips ",id", and caches the list.
        var sheets = source.ListSheets();
        Assert.Equal(["MixedSheet", "AgnosticSheet"], sheets);
        Assert.Same(sheets, source.ListSheets());

        // TryGetSchema parses valid EXH and rejects missing/corrupt EXH.
        Assert.True(source.TryGetSchema("MixedSheet", out var schema));
        Assert.Equal(2, schema.StringColumns.Length);
        Assert.False(source.TryGetSchema("MissingSheet", out _));
        Assert.False(source.TryGetSchema("CorruptExh", out _));

        // TryRead reads localized _{suffix}.exd and falls back to language-agnostic .exd.
        Assert.True(source.TryRead("MixedSheet", 0, out var readMixed));
        Assert.Equal(page0, readMixed);
        Assert.True(source.TryRead("AgnosticSheet", 0, out var readAgnostic));
        Assert.Equal(agnosticPage, readAgnostic);
        Assert.False(source.TryRead("MixedSheet", 999, out _));

        // ReadSheetStrings skips SubRowCount != 1 and gracefully skips corrupt page 100.
        var strings = source.ReadSheetStrings("MixedSheet");
        Assert.NotNull(strings);
        Assert.Equal(2, strings!.Count);
        Assert.Equal("名稱", System.Text.Encoding.UTF8.GetString(strings[0][0]));
        Assert.Empty(strings[0][1]);
        Assert.Empty(strings[1][0]);
        Assert.Equal("說明", System.Text.Encoding.UTF8.GetString(strings[1][1]));

        // ReadSheetStringsByColumnIndex preserves EXH column indices (0 and 2, skipping fixed col 1) and omits empty cells.
        var byCol = source.ReadSheetStringsByColumnIndex("MixedSheet");
        Assert.NotNull(byCol);
        Assert.Single(byCol![0]);
        Assert.Equal("名稱", System.Text.Encoding.UTF8.GetString(byCol[0][0]));
        Assert.Single(byCol[1]);
        Assert.Equal("說明", System.Text.Encoding.UTF8.GetString(byCol[1][2]));

        // After Dispose, all instance reads fail closed.
        source.Dispose();
        Assert.Empty(source.ListSheets());
        Assert.False(source.TryGetSchema("MixedSheet", out _));
        Assert.False(source.TryRead("MixedSheet", 0, out _));
        Assert.Null(source.ReadSheetStrings("MixedSheet"));
        Assert.Null(source.ReadSheetStringsByColumnIndex("MixedSheet"));
    }
}
