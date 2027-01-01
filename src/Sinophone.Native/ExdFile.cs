namespace Sinophone.Native;

/// <summary>One row in an EXD page.</summary>
/// <param name="Key">The sheet row id.</param>
/// <param name="SubRowCount">1 for a normal row. Other values are kept verbatim without patching.</param>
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
        var dataStartLong = (long)tableStart + tableSize;
        var dataEndLong = dataStartLong + dataSize;
        if (dataEndLong > data.Length)
            throw new NativeFormatException("The EXD row table or body is cut off.");

        var dataStart = (int)dataStartLong;
        var dataEnd = (int)dataEndLong;

        var entryCount = (int)(tableSize / 8);
        var entries = new List<(uint Key, int Offset)>(entryCount);
        var seen = new HashSet<uint>(entryCount);
        var offsetsSorted = true;
        var prevOffset = -1;
        for (var at = tableStart; at < dataStart; at += 8)
        {
            var key = BigEndian.UInt32(data, at);
            var offset = BigEndian.UInt32(data, at + 4);
            if (offset < (ulong)dataStart || (ulong)offset + 6 > (ulong)dataEnd)
                throw new NativeFormatException($"EXD row {key} points outside the body.");
            if (!seen.Add(key))
                throw new NativeFormatException($"EXD row {key} appears twice.");

            var offsetInt = (int)offset;
            if (offsetInt < prevOffset)
                offsetsSorted = false;
            prevOffset = offsetInt;

            entries.Add((key, offsetInt));
        }

        (uint Key, int Offset)[]? ordered = null;
        Dictionary<uint, int>? physical = null;
        if (!offsetsSorted)
        {
            ordered = entries.OrderBy(static entry => entry.Offset).ToArray();
            physical = new Dictionary<uint, int>(ordered.Length);
            for (var i = 0; i < ordered.Length; i++)
                physical[ordered[i].Key] = i;
        }

        var rows = new List<ExdRow>(entries.Count);

        for (var i = 0; i < entries.Count; i++)
        {
            var (key, offset) = entries[i];
            var size = BigEndian.UInt32(data, offset);
            var count = BigEndian.UInt16(data, offset + 4);
            if (size > int.MaxValue)
                throw new NativeFormatException($"EXD row {key} is too large.");
            var payloadStartLong = (long)offset + 6;
            var payloadEndLong = payloadStartLong + size;
            if (payloadEndLong > dataEnd)
                throw new NativeFormatException($"EXD row {key} payload is cut off.");

            var payloadStart = (int)payloadStartLong;
            var payloadEnd = (int)payloadEndLong;

            int next;
            if (offsetsSorted)
            {
                next = i + 1 < entries.Count ? entries[i + 1].Offset : dataEnd;
            }
            else
            {
                var physicalIndex = physical![key];
                next = physicalIndex + 1 < ordered!.Length ? ordered[physicalIndex + 1].Offset : dataEnd;
            }

            var padding = next - payloadEnd;
            if (padding < 0)
                throw new NativeFormatException($"EXD row {key} overlaps the next row.");

            rows.Add(new ExdRow(key, count, data[payloadStart..payloadEnd].ToArray(), padding));
        }

        return new ExdFile(rows);
    }

    public byte[] Build()
    {
        var tableSizeLong = (long)Rows.Count * 8L;
        var dataStartLong = HeaderSize + tableSizeLong;
        if (dataStartLong > int.MaxValue)
            throw new NativeFormatException("The built EXD page is too large.");

        var tableSize = (int)tableSizeLong;
        var dataStart = (int)dataStartLong;

        long bodyLength = 0;
        for (var i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].Padding < 0)
                throw new NativeFormatException($"EXD row {Rows[i].Key} has negative padding.");

            bodyLength += 6L + Rows[i].Payload.Length + Rows[i].Padding;
            if (bodyLength > int.MaxValue - dataStart)
                throw new NativeFormatException("The built EXD page is too large.");
        }

        var result = new byte[dataStart + (int)bodyLength];
        result[0] = (byte)'E';
        result[1] = (byte)'X';
        result[2] = (byte)'D';
        result[3] = (byte)'F';
        result[4] = 0;
        result[5] = 2;
        BigEndian.WriteUInt32(result, 8, (uint)tableSize);
        BigEndian.WriteUInt32(result, 12, (uint)bodyLength);

        var bodyCursor = dataStart;
        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            var tableAt = HeaderSize + i * 8;
            BigEndian.WriteUInt32(result, tableAt, row.Key);
            BigEndian.WriteUInt32(result, tableAt + 4, (uint)bodyCursor);

            BigEndian.WriteUInt32(result, bodyCursor, (uint)row.Payload.Length);
            BigEndian.WriteUInt16(result, bodyCursor + 4, row.SubRowCount);
            bodyCursor += 6;

            row.Payload.CopyTo(result, bodyCursor);
            bodyCursor += row.Payload.Length + row.Padding;
        }

        return result;
    }

    /// <summary>Padding for a row this builder made, unless the original page says otherwise.</summary>
    public static int PaddingFor(int payloadLength)
        => (4 - payloadLength % 4) % 4;
}
