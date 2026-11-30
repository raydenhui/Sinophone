namespace Sinophone.Native;

/// <summary>
/// A sheet, page, or pack does not have the shape this phase understands.
/// </summary>
/// <remarks>
/// Callers turn this into the original page or an empty result. It never reaches the game as an
/// exception from a per-frame path.
/// </remarks>
public sealed class NativeFormatException : Exception
{
    public NativeFormatException(string message)
        : base(message)
    {
    }

    public NativeFormatException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

internal static class BigEndian
{
    public static ushort UInt16(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || offset + 2 > data.Length)
            throw new NativeFormatException($"16-bit read at {offset} is outside the buffer.");

        return (ushort)((data[offset] << 8) | data[offset + 1]);
    }

    public static uint UInt32(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || offset + 4 > data.Length)
            throw new NativeFormatException($"32-bit read at {offset} is outside the buffer.");

        return ((uint)data[offset] << 24)
            | ((uint)data[offset + 1] << 16)
            | ((uint)data[offset + 2] << 8)
            | data[offset + 3];
    }

    public static void WriteUInt16(Span<byte> data, int offset, ushort value)
    {
        data[offset] = (byte)(value >> 8);
        data[offset + 1] = (byte)value;
    }

    public static void WriteUInt32(Span<byte> data, int offset, uint value)
    {
        data[offset] = (byte)(value >> 24);
        data[offset + 1] = (byte)(value >> 16);
        data[offset + 2] = (byte)(value >> 8);
        data[offset + 3] = (byte)value;
    }
}
