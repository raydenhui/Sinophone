using System.Text;

namespace Sinophone.Native;

/// <summary>
/// Looks at the literal text in a SeString to decide whether a raw page cell still needs a
/// translation. Macros and their binary payloads are skipped.
/// </summary>
public static class NativeTextScript
{
    private const int MaxRecursionDepth = 16;
    private const byte MacroIf = 0x08;
    private const byte MacroSwitch = 0x09;
    private const byte MacroIfPcGender = 0x0B;
    private const byte MacroIfPcName = 0x0C;
    private const byte MacroIfSelf = 0x0F;
    private const byte MacroRuby = 0x4A;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// True when the string has no Han characters, or has kana mixed in. A string that already
    /// holds Han text is treated as translated and left alone.
    /// </summary>
    public static bool IsProbablyUntranslated(ReadOnlySpan<byte> data)
    {
        if (!TryReadLiterals(data, out var text))
            return false;

        return IsProbablyUntranslated(text.AsSpan());
    }

    /// <summary>True when the span contains any Hiragana, Katakana, or halfwidth kana character.</summary>
    public static bool HasKana(ReadOnlySpan<char> text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsKana(rune.Value))
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when plain text has no Han characters, or has kana mixed in. Avoids UTF-8 round-trips
    /// when callers already hold decoded strings.
    /// </summary>
    public static bool IsProbablyUntranslated(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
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
    /// Converts every literal UTF-8 text span in a raw SeString using <paramref name="convert"/>,
    /// including embedded <c>0xFF</c> branch strings inside text-bearing conditional/switch/ruby
    /// macros, while preserving all other binary macro chunks byte for byte. Returns
    /// <see langword="false"/> with no output array allocation when the input is unchanged, empty,
    /// not a valid SeString, or contains invalid UTF-8.
    /// </summary>
    public static bool TryConvertLiterals(ReadOnlySpan<byte> data, Func<string, string> convert, out byte[] result)
    {
        result = [];
        if (data.IsEmpty || !NativeSeString.TryValidate(data, out _))
            return false;

        if (!TryConvertSeStringCore(data, convert, out var output, out var changed, depth: 0)
            || !changed
            || output is null)
        {
            return false;
        }

        var candidate = output.ToArray();
        if (Array.IndexOf(candidate, (byte)0) >= 0 || !NativeSeString.TryValidate(candidate, out _))
            return false;

        result = candidate;
        return true;
    }

    /// <summary>
    /// Converts every literal UTF-8 text span in a raw SeString using <paramref name="convert"/>,
    /// including embedded <c>0xFF</c> branch strings inside text-bearing conditional/switch/ruby
    /// macros, while preserving all other binary macro chunks byte for byte. Fails open by
    /// returning the original bytes when the input is not a valid SeString or contains invalid UTF-8.
    /// </summary>
    public static byte[] ConvertLiterals(ReadOnlySpan<byte> data, Func<string, string> convert)
        => TryConvertLiterals(data, convert, out var result) ? result : data.ToArray();

    private static bool TryConvertSeStringCore(
        ReadOnlySpan<byte> data,
        Func<string, string> convert,
        out List<byte>? output,
        out bool changed,
        int depth)
    {
        output = null;
        changed = false;
        if (depth > MaxRecursionDepth)
            return false;

        var position = 0;

        while (position < data.Length)
        {
            var marker = data[position..].IndexOf((byte)0x02);
            if (marker < 0)
                return AppendConvertedLiteral(data, position, data.Length - position, ref output, convert, ref changed);

            if (!AppendConvertedLiteral(data, position, marker, ref output, convert, ref changed))
                return false;

            position += marker;
            if (!TryReadMacroFrame(data, position, out var macroCode, out var bodyStart, out var length, out var end))
                return false;

            var body = data.Slice(bodyStart, length);
            var convertedMacro = IsTextBearingMacro(macroCode)
                                 && TryConvertMacroPayload(macroCode, body, data, position, convert, ref output, ref changed, depth + 1);
            if (!convertedMacro && output is not null)
                ExdRowReader.AppendSpan(output, data[position..(end + 1)]);

            position = end + 1;
        }

        return true;
    }

    private static bool TryConvertMacroPayload(
        byte macroCode,
        ReadOnlySpan<byte> body,
        ReadOnlySpan<byte> fullData,
        int frameStart,
        Func<string, string> convert,
        ref List<byte>? output,
        ref bool changed,
        int depth)
    {
        if (body.IsEmpty || depth > MaxRecursionDepth)
            return false;

        List<byte>? convertedBody = null;
        var bodyChanged = false;
        var firstTextIndex = FirstTextExpressionIndex(macroCode);
        var pos = 0;
        var exprIndex = 0;

        while (pos < body.Length)
        {
            var exprStart = pos;
            if (body[pos] == 0xFF && exprIndex >= firstTextIndex)
            {
                if (!NativeSeString.TryReadPackedUInt(body, pos + 1, out var strLen, out var strStart)
                    || strLen > body.Length - strStart)
                {
                    return false;
                }

                var embedded = body.Slice(strStart, strLen);
                pos = strStart + strLen;

                if (embedded.Length > 0
                    && NativeSeString.TryValidate(embedded, out _)
                    && TryConvertSeStringCore(embedded, convert, out var convertedEmbedded, out var embeddedChanged, depth + 1)
                    && embeddedChanged
                    && convertedEmbedded is not null)
                {
                    var targetBody = convertedBody ?? InitializePrefix(body, exprStart, body.Length);
                    var beforeEmbed = targetBody.Count;
                    targetBody.Add(0xFF);
                    if (!NativeSeString.TryWritePackedUInt(targetBody, convertedEmbedded.Count))
                    {
                        targetBody.RemoveRange(beforeEmbed, targetBody.Count - beforeEmbed);
                        return false;
                    }

                    targetBody.AddRange(convertedEmbedded);
                    convertedBody = targetBody;
                    bodyChanged = true;
                }
                else if (convertedBody is not null)
                {
                    AppendSpan(convertedBody, body[exprStart..pos]);
                }
            }
            else
            {
                if (!TrySkipExpression(body, ref pos, depth + 1))
                    return false;

                if (convertedBody is not null)
                    AppendSpan(convertedBody, body[exprStart..pos]);
            }

            exprIndex++;
        }

        if (!bodyChanged || convertedBody is null)
            return false;

        var target = output ?? InitializePrefix(fullData, frameStart, fullData.Length);
        var startCount = target.Count;
        target.Add(0x02);
        target.Add(macroCode);
        if (!NativeSeString.TryWritePackedUInt(target, convertedBody.Count))
        {
            target.RemoveRange(startCount, target.Count - startCount);
            return false;
        }

        target.AddRange(convertedBody);
        target.Add(0x03);
        output = target;
        changed = true;
        return true;
    }

    private static bool AppendConvertedLiteral(
        ReadOnlySpan<byte> fullData,
        int start,
        int length,
        ref List<byte>? output,
        Func<string, string> convert,
        ref bool changed)
    {
        if (length == 0)
            return true;

        var bytes = fullData.Slice(start, length);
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
            if (output is not null)
                AppendSpan(output, bytes);
            return true;
        }

        output ??= InitializePrefix(fullData, start, fullData.Length);
        var encoded = StrictUtf8.GetBytes(converted);
        output.AddRange(encoded);
        changed = true;
        return true;
    }

    private static List<byte> InitializePrefix(ReadOnlySpan<byte> source, int prefixLength, int capacity)
    {
        var list = new List<byte>(capacity);
        if (prefixLength > 0)
            ExdRowReader.AppendSpan(list, source[..prefixLength]);
        return list;
    }

    private static bool TryReadLiterals(ReadOnlySpan<byte> data, out string text)
    {
        text = string.Empty;
        if (!NativeSeString.TryValidate(data, out _))
            return false;

        var builder = new StringBuilder(data.Length);
        if (!TryReadLiteralsCore(data, builder, depth: 0))
            return false;

        text = builder.ToString();
        return true;
    }

    private static bool TryReadLiteralsCore(ReadOnlySpan<byte> data, StringBuilder builder, int depth)
    {
        if (depth > MaxRecursionDepth)
            return true;

        var position = 0;
        while (position < data.Length)
        {
            var marker = data[position..].IndexOf((byte)0x02);
            if (marker < 0)
                return AppendLiteral(builder, data[position..]);

            if (!AppendLiteral(builder, data[position..(position + marker)]))
                return false;

            position += marker;
            if (!TryReadMacroFrame(data, position, out var macroCode, out var bodyStart, out var length, out var end))
                return false;

            if (IsTextBearingMacro(macroCode) && length > 0)
            {
                if (!TryReadMacroEmbeddedLiterals(macroCode, data.Slice(bodyStart, length), builder, depth + 1))
                    return false;
            }

            position = end + 1;
        }

        return true;
    }

    private static bool TryReadMacroEmbeddedLiterals(
        byte macroCode,
        ReadOnlySpan<byte> body,
        StringBuilder builder,
        int depth)
    {
        if (depth > MaxRecursionDepth)
            return true;

        var firstTextIndex = FirstTextExpressionIndex(macroCode);
        var temp = new StringBuilder(body.Length);
        var pos = 0;
        var exprIndex = 0;

        while (pos < body.Length)
        {
            if (body[pos] == 0xFF && exprIndex >= firstTextIndex)
            {
                if (!NativeSeString.TryReadPackedUInt(body, pos + 1, out var strLen, out var strStart)
                    || strLen > body.Length - strStart)
                {
                    return true;
                }

                var embedded = body.Slice(strStart, strLen);
                pos = strStart + strLen;

                if (embedded.Length > 0 && NativeSeString.TryValidate(embedded, out _))
                {
                    if (!TryReadLiteralsCore(embedded, temp, depth + 1))
                        return false;
                }
            }
            else if (!TrySkipExpression(body, ref pos, depth + 1))
            {
                return true;
            }

            exprIndex++;
        }

        if (temp.Length > 0)
            builder.Append(temp);

        return true;
    }

    private static bool TrySkipExpression(ReadOnlySpan<byte> data, ref int pos, int depth)
    {
        if (depth > MaxRecursionDepth || pos < 0 || pos >= data.Length)
            return false;

        var marker = data[pos];
        if (marker is >= 0x01 and <= 0xCF or >= 0xD8 and <= 0xDF or 0xEC)
        {
            pos++;
            return true;
        }

        if (marker is >= 0xF0 and <= 0xFE)
            return NativeSeString.TryReadPackedUInt(data, pos, out _, out pos);

        if (marker is >= 0xE8 and <= 0xEB)
        {
            pos++;
            return TrySkipExpression(data, ref pos, depth + 1);
        }

        if (marker is >= 0xE0 and <= 0xE5)
        {
            pos++;
            return TrySkipExpression(data, ref pos, depth + 1)
                   && TrySkipExpression(data, ref pos, depth + 1);
        }

        if (marker == 0xFF)
        {
            if (!NativeSeString.TryReadPackedUInt(data, pos + 1, out var strLen, out var strStart)
                || strLen > data.Length - strStart)
            {
                return false;
            }

            pos = strStart + strLen;
            return true;
        }

        return false;
    }

    private static bool TryReadMacroFrame(
        ReadOnlySpan<byte> data,
        int position,
        out byte macroCode,
        out int bodyStart,
        out int length,
        out int end)
    {
        macroCode = 0;
        bodyStart = 0;
        length = 0;
        end = 0;

        if (position + 1 >= data.Length)
            return false;

        macroCode = data[position + 1];
        if (!NativeSeString.TryReadPackedUInt(data, position + 2, out length, out bodyStart))
            return false;

        if (length > data.Length - 1 - bodyStart)
            return false;

        end = bodyStart + length;
        return data[end] == 0x03;
    }

    private static bool IsTextBearingMacro(byte macroCode)
        => macroCode is MacroIf or MacroSwitch or MacroIfPcGender or MacroIfPcName or MacroIfSelf or MacroRuby;

    private static int FirstTextExpressionIndex(byte macroCode)
        => macroCode switch
        {
            MacroIf or MacroSwitch => 1,
            MacroIfPcName => 2,
            _ => 0,
        };

    private static void AppendSpan(List<byte> output, ReadOnlySpan<byte> bytes)
        => ExdRowReader.AppendSpan(output, bytes);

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

    // Matches KanaText.HasKana: excludes katakana middle dot (U+30FB), prolonged sound mark
    // (U+30FC), and halfwidth prolonged mark (U+FF70) because Chinese translations can use them.
    private static bool IsKana(int value)
        => value is >= 0x3041 and <= 0x3096
           or >= 0x3099 and <= 0x309F
           or >= 0x30A1 and <= 0x30FA
           or >= 0x30FD and <= 0x30FE
           or >= 0x31F0 and <= 0x31FF
           or (>= 0xFF66 and <= 0xFF9D and not 0xFF70);

    private static bool IsHan(int value)
        => value is >= 0x3400 and <= 0x4DBF
           or >= 0x4E00 and <= 0x9FFF
           or >= 0xF900 and <= 0xFAFF
           or >= 0x20000 and <= 0x2FA1F;
}
