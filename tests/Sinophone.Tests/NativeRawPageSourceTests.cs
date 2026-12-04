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
}
