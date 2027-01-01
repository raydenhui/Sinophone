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
    public void ParseRejectsBadMagicVersionAndUnalignedTableSize()
    {
        var badMagic = NativeTestData.BuildExd([(1u, Payload("one"), 0)]);
        badMagic[0] = (byte)'X';
        Assert.Throws<NativeFormatException>(() => ExdFile.Parse(badMagic));

        var badVersion = NativeTestData.BuildExd([(1u, Payload("one"), 0)]);
        badVersion[5] = 3;
        Assert.Throws<NativeFormatException>(() => ExdFile.Parse(badVersion));

        var badTable = NativeTestData.BuildExd([(1u, Payload("one"), 0)]);
        BinaryPrimitives.WriteUInt32BigEndian(badTable.AsSpan(8), 6u);
        Assert.Throws<NativeFormatException>(() => ExdFile.Parse(badTable));
    }

    [Fact]
    public void ParsePreservesSubRowCountAndOutOfPhysicalOrderOffsets()
    {
        // Build two rows where table order (10, 20) is reversed from physical body order (20, 10).
        var p10 = Payload("ten");
        var p20 = Payload("twenty");
        const int tableStart = 32;
        const int dataStart = tableStart + 16;
        var offset20 = dataStart;
        var offset10 = offset20 + 6 + p20.Length + 3; // 3 bytes padding after row 20
        var bodyLength = (offset10 - dataStart) + 6 + p10.Length + 1;

        var data = new byte[dataStart + bodyLength];
        data[0] = (byte)'E';
        data[1] = (byte)'X';
        data[2] = (byte)'D';
        data[3] = (byte)'F';
        data[5] = 2;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), 16u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12), (uint)bodyLength);

        // Table entry 0: key 10 -> offset10; entry 1: key 20 -> offset20
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(tableStart), 10u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(tableStart + 4), (uint)offset10);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(tableStart + 8), 20u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(tableStart + 12), (uint)offset20);

        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset20), (uint)p20.Length);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset20 + 4), 2);
        p20.CopyTo(data, offset20 + 6);

        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset10), (uint)p10.Length);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset10 + 4), 1);
        p10.CopyTo(data, offset10 + 6);

        var parsed = ExdFile.Parse(data);
        Assert.Equal([10u, 20u], parsed.Rows.Select(r => r.Key));
        Assert.Equal([(ushort)1, (ushort)2], parsed.Rows.Select(r => r.SubRowCount));
        Assert.Equal([1, 3], parsed.Rows.Select(r => r.Padding));

        var rebuilt = ExdFile.Parse(parsed.Build());
        Assert.Equal([10u, 20u], rebuilt.Rows.Select(r => r.Key));
        Assert.Equal([(ushort)1, (ushort)2], rebuilt.Rows.Select(r => r.SubRowCount));
    }

    [Fact]
    public void ParseRejectsOverlappingRows()
    {
        var data = NativeTestData.BuildExd([(10u, Payload("ten"), 0), (20u, Payload("twenty"), 0)]);
        // Inflate row 10 payload size so it extends past row 20's offset.
        var row10Offset = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(36));
        var row10Size = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(row10Offset));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(row10Offset), row10Size + 4);

        Assert.Throws<NativeFormatException>(() => ExdFile.Parse(data));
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

    [Fact]
    public void ParseRejectsOverflowingSizesAndOffsets()
    {
        var data = NativeTestData.BuildExd([(1u, Payload("one"), 0)]);
        // Set tableSize and dataSize near int.MaxValue (tableSize multiple of 8).
        var badTable = (byte[])data.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(badTable.AsSpan(8), 0x7FFF_FFF8u);
        BinaryPrimitives.WriteUInt32BigEndian(badTable.AsSpan(12), 0x7FFF_FFF0u);
        Assert.Throws<NativeFormatException>(() => ExdFile.Parse(badTable));

        // Set row offset near uint.MaxValue so offset + 6 would wrap around in 32-bit math.
        var badOffset = (byte[])data.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(badOffset.AsSpan(36), uint.MaxValue - 2);
        Assert.Throws<NativeFormatException>(() => ExdFile.Parse(badOffset));

        // Set row size near int.MaxValue so offset + 6 + size would overflow int.
        var badSize = (byte[])data.Clone();
        var rowOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(badSize.AsSpan(36));
        BinaryPrimitives.WriteUInt32BigEndian(badSize.AsSpan(rowOffset), int.MaxValue);
        Assert.Throws<NativeFormatException>(() => ExdFile.Parse(badSize));
    }

    [Fact]
    public void BuildRejectsNegativePadding()
    {
        var file = new ExdFile([new ExdRow(1u, 1, Payload("one"), Padding: -1)]);
        Assert.Throws<NativeFormatException>(() => file.Build());
    }
}
