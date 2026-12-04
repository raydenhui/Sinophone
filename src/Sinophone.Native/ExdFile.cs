namespace Sinophone.Native;

/// <summary>One row in an EXD page.</summary>
/// <param name="Key">The sheet row id.</param>
/// <param name="SubRowCount">1 for a normal row. Other values are kept but not patched in Phase A.</param>
/// <param name="Payload">The fixed row and its string pool, without the six-byte row header.</param>
/// <param name="Padding">The bytes the original page put after this row. Kept so a rewrite does not change the page layout.</param>
public sealed record ExdRow(uint Key, ushort SubRowCount, byte[] Payload, int Padding);

/// <summary>
/// Reads and rebuilds an EXD page. The page is an ordered row table plus a body of rows.
/// </summary>
public sealed class ExdFile
{
    private const int HeaderSize = 32;

    internal ExdFile(IReadOnlyList<ExdRow> rows)
    {
        Rows = rows;
    }

    public IReadOnlyList<ExdRow> Rows { get; }

    public static ExdFile Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize
            || data[0] != (byte)'E'
            || data[1] != (byte)'X'
            || data[2] != (byte)'D'
            || data[3] != (byte)'F'
            || data[4] != 0
            || data[5] != 2)
        {
            throw new NativeFormatException("The EXD header is not EXDF version 2.");
        }

        var tableSize = BigEndian.UInt32(data, 8);
        var dataSize = BigEndian.UInt32(data, 12);
        if (tableSize % 8 != 0)
            throw new NativeFormatException("The EXD row table is not a multiple of eight bytes.");
        if (tableSize > int.MaxValue || dataSize > int.MaxValue)
            throw new NativeFormatException("The EXD page is too large.");

        var tableStart = HeaderSize;
        var dataStart = tableStart + (int)tableSize;
        var dataEnd = dataStart + (int)dataSize;
        if (dataEnd > data.Length)
            throw new NativeFormatException("The EXD row table or body is cut off.");

        var entries = new List<(uint Key, int Offset)>();
        var seen = new HashSet<uint>();
        for (var at = tableStart; at < dataStart; at += 8)
        {
            var key = BigEndian.UInt32(data, at);
            var offset = BigEndian.UInt32(data, at + 4);
            if (offset < (uint)dataStart || offset + 6 > (uint)dataEnd)
                throw new NativeFormatException($"EXD row {key} points outside the body.");
            if (!seen.Add(key))
                throw new NativeFormatException($"EXD row {key} appears twice.");

            entries.Add((key, (int)offset));
        }

        var ordered = entries.OrderBy(static entry => entry.Offset).ToArray();
        var physical = new Dictionary<uint, int>(ordered.Length);
        for (var i = 0; i < ordered.Length; i++)
            physical[ordered[i].Key] = i;

        var rows = new List<ExdRow>(entries.Count);

        for (var i = 0; i < entries.Count; i++)
        {
            var (key, offset) = entries[i];
            var size = BigEndian.UInt32(data, offset);
            var count = BigEndian.UInt16(data, offset + 4);
            if (size > int.MaxValue)
                throw new NativeFormatException($"EXD row {key} is too large.");
            var payloadStart = offset + 6;
            var payloadEnd = payloadStart + (int)size;
            if (payloadEnd > dataEnd)
                throw new NativeFormatException($"EXD row {key} payload is cut off.");

            var physicalIndex = physical[key];
            var next = physicalIndex + 1 < ordered.Length ? ordered[physicalIndex + 1].Offset : dataEnd;
            var padding = next - payloadEnd;
            if (padding < 0)
                throw new NativeFormatException($"EXD row {key} overlaps the next row.");

            rows.Add(new ExdRow(key, count, data[payloadStart..payloadEnd].ToArray(), padding));
        }

        return new ExdFile(rows);
    }

    public byte[] Build()
    {
        var tableSize = Rows.Count * 8;
        var dataStart = HeaderSize + tableSize;

        var table = new byte[tableSize];
        using var body = new MemoryStream();

        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            BigEndian.WriteUInt32(table, i * 8, row.Key);
            BigEndian.WriteUInt32(table, i * 8 + 4, (uint)(dataStart + body.Length));

            var header = new byte[6];
            BigEndian.WriteUInt32(header, 0, (uint)row.Payload.Length);
            BigEndian.WriteUInt16(header, 4, row.SubRowCount);
            body.Write(header);
            body.Write(row.Payload);

            for (var p = 0; p < row.Padding; p++)
                body.WriteByte(0);
        }

        var result = new byte[HeaderSize + table.Length + body.Length];
        result[0] = (byte)'E';
        result[1] = (byte)'X';
        result[2] = (byte)'D';
        result[3] = (byte)'F';
        result[4] = 0;
        result[5] = 2;
        BigEndian.WriteUInt32(result, 8, (uint)table.Length);
        BigEndian.WriteUInt32(result, 12, (uint)body.Length);

        table.CopyTo(result, HeaderSize);
        body.ToArray().CopyTo(result, HeaderSize + table.Length);
        return result;
    }

    /// <summary>Padding for a row this builder made, unless the original page says otherwise.</summary>
    public static int PaddingFor(int payloadLength)
        => (4 - payloadLength % 4) % 4;
}
