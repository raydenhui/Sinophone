using System.Buffers.Binary;
using System.Text;
using Sinophone.Native;

namespace Sinophone.Tests;

/// <summary>
/// Small EXH and EXD pages for the native tests. The real formats are big-endian tables; these
/// helpers build the same shape without a game install.
/// </summary>
internal static class NativeTestData
{
    public static byte[] BuildExh(
        int fixedSize,
        int[] stringOffsets,
        (uint StartId, uint RowCount)[] pages,
        params int[] languages)
    {
        var columnStart = 32;
        var pageStart = columnStart + stringOffsets.Length * 4;
        var languageStart = pageStart + pages.Length * 8;
        var total = languageStart + languages.Length * 2;
        var data = new byte[total];

        data[0] = (byte)'E';
        data[1] = (byte)'X';
        data[2] = (byte)'H';
        data[3] = (byte)'F';
        data[4] = 0;
        data[5] = 3;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), (ushort)fixedSize);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), (ushort)stringOffsets.Length);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(10), (ushort)pages.Length);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), (ushort)languages.Length);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 1);

        for (var i = 0; i < stringOffsets.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(columnStart + i * 4), 0);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(columnStart + i * 4 + 2), (ushort)stringOffsets[i]);
        }

        for (var i = 0; i < pages.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(pageStart + i * 8), pages[i].StartId);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(pageStart + i * 8 + 4), pages[i].RowCount);
        }

        for (var i = 0; i < languages.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(languageStart + i * 2), (ushort)languages[i]);

        return data;
    }

    public static byte[] BuildExhWithColumns(
        int fixedSize,
        (ushort Kind, int Offset)[] columns,
        (uint StartId, uint RowCount)[] pages,
        params int[] languages)
    {
        var columnStart = 32;
        var pageStart = columnStart + columns.Length * 4;
        var languageStart = pageStart + pages.Length * 8;
        var total = languageStart + languages.Length * 2;
        var data = new byte[total];

        data[0] = (byte)'E';
        data[1] = (byte)'X';
        data[2] = (byte)'H';
        data[3] = (byte)'F';
        data[4] = 0;
        data[5] = 3;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), (ushort)fixedSize);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), (ushort)columns.Length);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(10), (ushort)pages.Length);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), (ushort)languages.Length);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 1);

        for (var i = 0; i < columns.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(columnStart + i * 4), columns[i].Kind);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(columnStart + i * 4 + 2), (ushort)columns[i].Offset);
        }

        for (var i = 0; i < pages.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(pageStart + i * 8), pages[i].StartId);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(pageStart + i * 8 + 4), pages[i].RowCount);
        }

        for (var i = 0; i < languages.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(languageStart + i * 2), (ushort)languages[i]);

        return data;
    }

    /// <summary>Builds a payload with a fixed part and one string pool.</summary>
    public static byte[] BuildPayload(
        int fixedSize,
        int[] stringOffsets,
        params string[] values)
    {
        if (values.Length != stringOffsets.Length)
            throw new ArgumentException("One value per string offset is required.");

        var pool = new List<byte>();
        var payload = new byte[fixedSize];

        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(stringOffsets[i]), (uint)pool.Count);
            pool.AddRange(Encoding.UTF8.GetBytes(values[i]));
            pool.Add(0);
        }

        var result = new byte[fixedSize + pool.Count];
        payload.CopyTo(result, 0);
        pool.CopyTo(result, fixedSize);
        return result;
    }

    public static byte[] BuildExd(IEnumerable<(uint Key, byte[] Payload, int Padding)> rows)
        => BuildExd(rows.Select(static r => (r.Key, (ushort)1, r.Payload, r.Padding)));

    public static byte[] BuildExd(IEnumerable<(uint Key, ushort SubRowCount, byte[] Payload, int Padding)> rows)
    {
        var list = rows.ToArray();
        var tableSize = list.Length * 8;
        var dataStart = 32 + tableSize;
        var table = new byte[tableSize];
        var body = new List<byte>();

        for (var i = 0; i < list.Length; i++)
        {
            var (key, subRowCount, payload, padding) = list[i];
            BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(i * 8), key);
            BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(i * 8 + 4), (uint)(dataStart + body.Count));

            var header = new byte[6];
            BinaryPrimitives.WriteUInt32BigEndian(header, (uint)payload.Length);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), subRowCount);
            body.AddRange(header);
            body.AddRange(payload);
            body.AddRange(new byte[padding]);
        }

        var result = new byte[32 + tableSize + body.Count];
        result[0] = (byte)'E';
        result[1] = (byte)'X';
        result[2] = (byte)'D';
        result[3] = (byte)'F';
        result[4] = 0;
        result[5] = 2;
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(8), (uint)tableSize);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(12), (uint)body.Count);
        table.CopyTo(result, 32);
        body.CopyTo(result, 32 + tableSize);
        return result;
    }

    public static byte[] BuildPayloadBytes(int fixedSize, int[] stringOffsets, params byte[][] values)
    {
        if (values.Length != stringOffsets.Length)
            throw new ArgumentException("One value per string offset is required.");

        var pool = new List<byte>();
        var payload = new byte[fixedSize];

        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(stringOffsets[i]), (uint)pool.Count);
            pool.AddRange(values[i]);
            pool.Add(0);
        }

        var result = new byte[fixedSize + pool.Count];
        payload.CopyTo(result, 0);
        pool.CopyTo(result, fixedSize);
        return result;
    }

    public static byte[] MacroBytes(string macro)
        => ((ReadOnlySpan<byte>)Lumina.Text.ReadOnly.ReadOnlySeString.FromMacroString(macro)).ToArray();

    public static Dictionary<uint, Dictionary<int, byte[]>> BuildRawStrings(
        Dictionary<uint, string[]> rows)
        => rows.ToDictionary(
            pair => pair.Key,
            pair => pair.Value
                .Select((value, index) => (index, Encoding.UTF8.GetBytes(value)))
                .ToDictionary(cell => cell.index, cell => cell.Item2));

    public static string ReadString(byte[] page, uint rowId, int fixedSize, int offset)
        => ReadString(ExdFile.Parse(page).Rows.Single(row => row.Key == rowId), fixedSize, offset);

    public static string ReadString(ExdRow row, int fixedSize, int offset)
        => Encoding.UTF8.GetString(ReadBytes(row, fixedSize, offset));

    public static byte[] ReadBytes(byte[] page, uint rowId, int fixedSize, int offset)
        => ReadBytes(ExdFile.Parse(page).Rows.Single(row => row.Key == rowId), fixedSize, offset);

    public static byte[] ReadBytes(ExdRow row, int fixedSize, int offset)
    {
        var pointer = BinaryPrimitives.ReadUInt32BigEndian(row.Payload.AsSpan(offset));
        var pool = row.Payload.AsSpan(fixedSize);
        var end = pool[(int)pointer..].IndexOf((byte)0);
        return pool.Slice((int)pointer, end).ToArray();
    }
}
