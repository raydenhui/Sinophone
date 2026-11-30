using Sinophone.Native;
using System.Buffers.Binary;

namespace Sinophone.Tests;

public class ExdFileTests
{
    private static byte[] Payload(string text)
        => NativeTestData.BuildPayload(8, [0], text);

    [Fact]
    public void ParseReadsRowsInTableOrder()
    {
        var data = NativeTestData.BuildExd(
        [
            (10u, Payload("ten"), 0),
            (20u, Payload("twenty"), 2),
        ]);

        var page = ExdFile.Parse(data);

        Assert.Equal([10u, 20u], page.Rows.Select(row => row.Key));
        Assert.Equal([0, 2], page.Rows.Select(row => row.Padding));
        Assert.Equal(1, page.Rows[0].SubRowCount);
    }

    [Fact]
    public void BuildRoundTripsTheSameBytes()
    {
        var data = NativeTestData.BuildExd(
        [
            (10u, Payload("ten"), 0),
            (20u, Payload("twenty"), 2),
        ]);

        var rebuilt = ExdFile.Parse(data).Build();

        Assert.Equal(data, rebuilt);
    }

    [Fact]
    public void BuildKeepsThePaddingThePageHad()
    {
        var data = NativeTestData.BuildExd([(1u, Payload("one"), 3)]);

        Assert.Equal(data, ExdFile.Parse(data).Build());
    }

    [Fact]
    public void ParseRejectsDuplicateRows()
    {
        var data = NativeTestData.BuildExd([(1u, Payload("one"), 0), (1u, Payload("two"), 0)]);

        Assert.Throws<NativeFormatException>(() => ExdFile.Parse(data));
    }

    [Fact]
    public void ParseRejectsACutOffBody()
    {
        var data = NativeTestData.BuildExd([(1u, Payload("one"), 0)]);

        Assert.Throws<NativeFormatException>(() => ExdFile.Parse(data[..^2]));
    }

    [Fact]
    public void ParseRejectsARowOutsideTheBody()
    {
        var data = NativeTestData.BuildExd([(1u, Payload("one"), 0)]);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(36), (uint)data.Length + 8);

        Assert.Throws<NativeFormatException>(() => ExdFile.Parse(data));
    }

    [Fact]
    public void PaddingForAlignsThePayload()
    {
        Assert.Equal(0, ExdFile.PaddingFor(4));
        Assert.Equal(3, ExdFile.PaddingFor(5));
        Assert.Equal(2, ExdFile.PaddingFor(6));
        Assert.Equal(1, ExdFile.PaddingFor(7));
    }
}
