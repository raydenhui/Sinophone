namespace Sinophone.Native;

/// <summary>
/// Checks the length framing of a SeString without interpreting its macros.
/// </summary>
/// <remarks>
/// The page builder does not need to know what a macro means. It only needs to know that a
/// payload has a length and a terminator, so the game can walk the string. A string the check
/// rejects is left as the game's text.
/// </remarks>
public static class NativeSeString
{
    /// <summary>
    /// Walks every <c>0x02</c> payload. Returns false when a marker, length, or terminator is
    /// malformed.
    /// </summary>
    public static bool TryValidate(ReadOnlySpan<byte> data, out int payloadCount)
    {
        payloadCount = 0;
        var position = 0;

        while (position < data.Length)
        {
            var start = data[position..].IndexOf((byte)0x02);
            if (start < 0)
                return true;

            position += start;
            if (!TryReadPackedUInt(data, position + 2, out var length, out var bodyStart))
                return false;

            if (length > data.Length - 1 - bodyStart)
                return false;

            var end = bodyStart + length;
            if (data[end] != 0x03)
                return false;

            payloadCount++;
            position = end + 1;
        }

        return true;
    }

    /// <summary>
    /// Reads the packed length used by a payload and the conditional expressions.
    /// </summary>
    public static bool TryReadPackedUInt(
        ReadOnlySpan<byte> data,
        int position,
        out int value,
        out int next)
    {
        value = 0;
        next = position;

        if (position < 0 || position >= data.Length)
            return false;

        var marker = data[position++];
        if (marker is >= 1 and < 0xD0)
        {
            value = marker - 1;
            next = position;
            return true;
        }

        if (marker < 0xF0 || marker >= 0xFF)
            return false;

        var mask = (marker + 1) & 0x0F;
        for (var shift = 24; shift >= 0; shift -= 8)
        {
            if ((mask & (1 << (shift / 8))) == 0)
                continue;

            if (position >= data.Length)
                return false;

            value |= data[position++] << shift;
        }

        next = position;
        return value >= 0;
    }

    /// <summary>
    /// Encodes a non-negative integer into FFXIV's NUL-free packed uint representation used for
    /// SeString payload lengths and embedded <c>0xFF</c> string lengths.
    /// </summary>
    public static bool TryWritePackedUInt(List<byte> output, int value)
    {
        if (value < 0)
            return false;

        if (value <= 0xCE)
        {
            output.Add((byte)(value + 1));
            return true;
        }

        var b3 = (byte)(value >> 24);
        var b2 = (byte)(value >> 16);
        var b1 = (byte)(value >> 8);
        var b0 = (byte)value;
        var mask = (b3 != 0 ? 8 : 0)
                   | (b2 != 0 ? 4 : 0)
                   | (b1 != 0 ? 2 : 0)
                   | (b0 != 0 ? 1 : 0);

        output.Add((byte)(0xEF + mask));
        if (b3 != 0)
            output.Add(b3);
        if (b2 != 0)
            output.Add(b2);
        if (b1 != 0)
            output.Add(b1);
        if (b0 != 0)
            output.Add(b0);

        return true;
    }
}
