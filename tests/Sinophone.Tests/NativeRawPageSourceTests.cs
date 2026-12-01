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
}
