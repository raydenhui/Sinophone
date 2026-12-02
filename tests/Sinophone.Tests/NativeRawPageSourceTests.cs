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
    public void CompatibleLayoutAcceptsADifferentPageTable()
    {
        // The two clients split some sheets into different pages, so the same row layout arrives
        // with another page table. Item, PlaceName, and Action were skipped for that reason.
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 100), (100, 100)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 50), (50, 50), (100, 100)], 5));

        Assert.False(NativeRawPageSource.Compatible(target, source));
        Assert.True(NativeRawPageSource.CompatibleLayout(target, source));
    }

    [Fact]
    public void CompatibleLayoutStillRejectsADifferentRow()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 100)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(20, [0, 4], [(0, 100)], 5));

        Assert.False(NativeRawPageSource.CompatibleLayout(target, source));
    }
}
