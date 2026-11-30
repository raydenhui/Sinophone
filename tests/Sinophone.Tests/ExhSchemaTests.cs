using Sinophone.Native;

namespace Sinophone.Tests;

public class ExhSchemaTests
{
    [Fact]
    public void ParseReadsFixedSizeColumnsPagesAndLanguages()
    {
        var data = NativeTestData.BuildExh(12, [0, 4], [(100, 0), (200, 1)], 1, 5);

        var schema = ExhSchema.Parse(data);

        Assert.Equal(12, schema.FixedSize);
        Assert.Equal(1, schema.Variant);
        Assert.Equal([0, 4], schema.StringOffsets);
        Assert.Equal(2, schema.Pages.Length);
        Assert.Equal((100u, 0u), (schema.Pages[0].StartId, schema.Pages[0].Index));
        Assert.Equal((200u, 1u), (schema.Pages[1].StartId, schema.Pages[1].Index));
        Assert.Equal([1, 5], schema.Languages);
    }

    [Fact]
    public void ParseRejectsAnotherMagic()
    {
        var data = NativeTestData.BuildExh(8, [0], [(1, 0)], 1);
        data[0] = (byte)'X';

        Assert.Throws<NativeFormatException>(() => ExhSchema.Parse(data));
    }

    [Fact]
    public void ParseRejectsACutOffTable()
    {
        var data = NativeTestData.BuildExh(8, [0], [(1, 0)], 1);

        Assert.Throws<NativeFormatException>(() => ExhSchema.Parse(data[..20]));
    }

    [Fact]
    public void ParseRejectsAStringOffsetOutsideTheFixedRow()
    {
        var data = NativeTestData.BuildExh(4, [8], [(1, 0)], 1);

        Assert.Throws<NativeFormatException>(() => ExhSchema.Parse(data));
    }

    [Fact]
    public void HasOffset_ChecksTheStringColumnsOnly()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, [0, 4], [(1, 0)], 1));

        Assert.True(schema.HasOffset(4));
        Assert.False(schema.HasOffset(8));
    }
}
