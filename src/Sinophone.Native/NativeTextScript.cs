using System.Text;

namespace Sinophone.Native;

/// <summary>
/// Looks at the literal text in a SeString to decide whether a raw page cell still needs a
/// translation. Macros and their binary payloads are skipped.
/// </summary>
public static class NativeTextScript
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// True when the string has no Han characters, or has kana mixed in. A string that already
    /// holds Han text is treated as translated and left alone.
    /// </summary>
    public static bool IsProbablyUntranslated(ReadOnlySpan<byte> data)
    {
        if (!TryReadLiterals(data, out var text))
            return false;

        if (text.Length == 0)
            return true;

        var hasHan = false;
        var hasKana = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsKana(rune.Value))
                hasKana = true;
            else if (IsHan(rune.Value))
                hasHan = true;
        }

        return !hasHan || hasKana;
    }

    /// <summary>
    /// Converts every literal UTF-8 text span in a raw SeString using <paramref name="convert"/>
    /// while preserving all binary macro chunks (<c>0x02..0x03</c>) byte for byte. Fails open by
    /// returning the original bytes when the input is not a valid SeString or contains invalid UTF-8.
    /// </summary>
    public static byte[] ConvertLiterals(ReadOnlySpan<byte> data, Func<string, string> convert)
    {
        if (data.IsEmpty || !NativeSeString.TryValidate(data, out _))
            return data.ToArray();

        var output = new List<byte>(data.Length);
        var changed = false;
        var position = 0;

        while (position < data.Length)
        {
            var marker = data[position..].IndexOf((byte)0x02);
            if (marker < 0)
            {
                if (!AppendConvertedLiteral(output, data[position..], convert, ref changed))
                    return data.ToArray();

                break;
            }

            if (!AppendConvertedLiteral(output, data[position..(position + marker)], convert, ref changed))
                return data.ToArray();

            position += marker;
            if (!NativeSeString.TryReadPackedUInt(data, position + 2, out var length, out var bodyStart))
                return data.ToArray();

            var end = bodyStart + length;
            if (end >= data.Length || data[end] != 0x03)
                return data.ToArray();

            for (var i = position; i <= end; i++)
                output.Add(data[i]);

            position = end + 1;
        }

        if (!changed)
            return data.ToArray();

        var result = output.ToArray();
        return NativeSeString.TryValidate(result, out _) ? result : data.ToArray();
    }

    private static bool AppendConvertedLiteral(
        List<byte> output,
        ReadOnlySpan<byte> bytes,
        Func<string, string> convert,
        ref bool changed)
    {
        if (bytes.Length == 0)
            return true;

        string decoded;
        try
        {
            decoded = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        var converted = convert(decoded);
        if (converted.Contains('\0'))
            return false;

        if (string.Equals(converted, decoded, StringComparison.Ordinal))
        {
            for (var i = 0; i < bytes.Length; i++)
                output.Add(bytes[i]);
            return true;
        }

        var encoded = StrictUtf8.GetBytes(converted);
        output.AddRange(encoded);
        changed = true;
        return true;
    }

    private static bool TryReadLiterals(ReadOnlySpan<byte> data, out string text)
    {
        text = string.Empty;
        if (!NativeSeString.TryValidate(data, out _))
            return false;

        var builder = new StringBuilder(data.Length);
        var position = 0;
        while (position < data.Length)
        {
            var marker = data[position..].IndexOf((byte)0x02);
            if (marker < 0)
            {
                if (!AppendLiteral(builder, data[position..]))
                    return false;

                break;
            }

            if (!AppendLiteral(builder, data[position..(position + marker)]))
                return false;

            position += marker;
            if (!NativeSeString.TryReadPackedUInt(data, position + 2, out var length, out var bodyStart))
                return false;

            var end = bodyStart + length;
            if (end >= data.Length || data[end] != 0x03)
                return false;

            position = end + 1;
        }

        text = builder.ToString();
        return true;
    }

    private static bool AppendLiteral(StringBuilder builder, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
            return true;

        try
        {
            builder.Append(StrictUtf8.GetString(bytes));
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static bool IsKana(int value)
        => value is >= 0x3040 and <= 0x30FF
           or >= 0x31F0 and <= 0x31FF
           or >= 0xFF66 and <= 0xFF9D;

    private static bool IsHan(int value)
        => value is >= 0x3400 and <= 0x4DBF
           or >= 0x4E00 and <= 0x9FFF
           or >= 0xF900 and <= 0xFAFF
           or >= 0x20000 and <= 0x2FA1F;
}
