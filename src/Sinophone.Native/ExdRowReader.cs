using System.Runtime.InteropServices;

namespace Sinophone.Native;

/// <summary>
/// Shared binary EXD row string-pool readers and span-append helpers so EXD parsing and page
/// building never duplicate big-endian pointer decoding or allocate temporary cell arrays.
/// </summary>
public static class ExdRowReader
{
    /// <summary>
    /// Reads a NUL-terminated string cell from a row's fixed bytes and string pool, throwing
    /// <see cref="NativeFormatException"/> when the pointer is out of bounds or unterminated.
    /// </summary>
    public static ReadOnlySpan<byte> ReadStringCell(
        ReadOnlySpan<byte> rowFixed,
        ReadOnlySpan<byte> pool,
        int columnOffset,
        uint rowKey)
    {
        var pointer = BigEndian.UInt32(rowFixed, columnOffset);
        if (pointer > (uint)pool.Length)
            throw new NativeFormatException($"Row {rowKey} has a string pointer outside its pool.");

        var slice = pool[(int)pointer..];
        var terminator = slice.IndexOf((byte)0);
        if (terminator < 0)
            throw new NativeFormatException($"Row {rowKey} has an unterminated string.");

        return slice[..terminator];
    }

    /// <summary>
    /// Leniently reads a NUL-terminated string cell from a row payload. Returns
    /// <see langword="false"/> when the offset or pointer is invalid or the string is empty.
    /// </summary>
    public static bool TryReadStringCell(
        ReadOnlySpan<byte> payload,
        int fixedSize,
        int columnOffset,
        out ReadOnlySpan<byte> cell)
    {
        cell = default;
        if (columnOffset < 0 || fixedSize < 0 || fixedSize > payload.Length || columnOffset > fixedSize - 4)
            return false;

        var pointer = BigEndian.UInt32(payload, columnOffset);
        var pool = payload[fixedSize..];
        if (pointer >= (uint)pool.Length)
            return false;

        var slice = pool[(int)pointer..];
        var terminator = slice.IndexOf((byte)0);
        if (terminator < 0)
            return false;

        if (terminator == 0)
            return false;

        cell = slice[..terminator];
        return true;
    }

    /// <summary>
    /// Leniently reads a NUL-terminated string cell from pre-sliced fixed and pool spans.
    /// Returns <see langword="false"/> when the pointer is out of bounds, unterminated, or empty.
    /// </summary>
    public static bool TryReadNonEmptyCell(
        ReadOnlySpan<byte> rowFixed,
        ReadOnlySpan<byte> pool,
        int columnOffset,
        out ReadOnlySpan<byte> cell)
    {
        cell = default;
        if (columnOffset < 0 || columnOffset > rowFixed.Length - 4)
            return false;

        var pointer = BigEndian.UInt32(rowFixed, columnOffset);
        if (pointer >= (uint)pool.Length)
            return false;

        var slice = pool[(int)pointer..];
        var terminator = slice.IndexOf((byte)0);
        if (terminator <= 0)
            return false;

        cell = slice[..terminator];
        return true;
    }

    /// <summary>Appends <paramref name="bytes"/> to <paramref name="output"/> without allocating.</summary>
    internal static void AppendSpan(List<byte> output, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
            return;

        var oldCount = output.Count;
        CollectionsMarshal.SetCount(output, oldCount + bytes.Length);
        bytes.CopyTo(CollectionsMarshal.AsSpan(output).Slice(oldCount, bytes.Length));
    }
}
