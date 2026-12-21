using System.Text;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Native;

namespace Sinophone.Handlers;

/// <summary>
/// Shared binary SeString read/write helpers for compatible-native (<c>InGameText</c>) handlers.
/// Decodes <see cref="MacroCode.NewLine"/>, <see cref="MacroCode.Hyphen"/>,
/// <see cref="MacroCode.NonBreakingSpace"/>, and <see cref="MacroCode.SoftHyphen"/> into clean
/// lookup text, re-encodes line breaks as binary SeString <c>NewLine</c> (<c>02 10 01 03</c>),
/// and rewrites SeString payloads while preserving outer formatting envelopes.
/// </summary>
internal static unsafe class SeStringNodeText
{
    internal delegate bool TryTranslatePlainTextDelegate<TState>(
        in TState state,
        string plainText,
        out string translated,
        out bool isMultiLine);

    private static readonly byte[] NewLineMacroBytes = [0x02, (byte)MacroCode.NewLine, 0x01, 0x03];

    public static bool HasSeStringMacros(ReadOnlySpan<byte> bytes)
        => bytes.Contains((byte)0x02);

    public static string ReadNodePlainText(AtkTextNode* node)
        => node is null ? string.Empty : DecodeSeStringPlainText(node->NodeText.AsSpan());

    public static string ReadUtf8PlainText(ref Utf8String text)
        => DecodeSeStringPlainText(text.AsSpan());

    /// <summary>
    /// Decodes a Dalamud <see cref="SeString"/> via <see cref="DecodeSeStringPlainText"/> so
    /// binary <c>Hyphen</c> (<c>02 1F 01 03</c>) maps to <c>'-'</c> and <c>NonBreakingSpace</c>
    /// (<c>02 1D 01 03</c>) maps to <c>' '</c> instead of <see cref="SeString.TextValue"/>'s
    /// en-dash and dropped space.
    /// </summary>
    public static string ReadCleanSeString(SeString? value)
    {
        if (value is null || value.Payloads.Count == 0)
            return string.Empty;

        var encoded = value.Encode();
        return encoded.Length > 0
            ? DecodeSeStringPlainText(encoded)
            : value.TextValue;
    }

    public static byte[] ToNullTerminatedUtf8(string text)
    {
        var count = Encoding.UTF8.GetByteCount(text);
        var bytes = new byte[count + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    public static byte[] CopyNullTerminated(ReadOnlySpan<byte> span)
    {
        var bytes = new byte[span.Length + 1];
        span.CopyTo(bytes);
        return bytes;
    }

    public static string DecodeSeStringPlainText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
            return string.Empty;

        if (!HasSeStringMacros(bytes) || !NativeSeString.TryValidate(bytes, out _))
        {
            var plain = Encoding.UTF8.GetString(bytes);
            return plain.Contains('\u00A0') ? plain.Replace('\u00A0', ' ') : plain;
        }

        var builder = new StringBuilder(bytes.Length);
        AppendPlainText(builder, new ReadOnlySeStringSpan(bytes));
        return builder.ToString();
    }

    /// <summary>
    /// Encodes a plain string containing <c>\r\n</c>, <c>\r</c>, or <c>\n</c> as a null-terminated
    /// byte buffer where every line break is binary SeString <c>NewLine</c> (<c>02 10 01 03</c>).
    /// </summary>
    public static byte[] EncodeSeStringWithNewLines(string text)
    {
        if (string.IsNullOrEmpty(text))
            return [0];

        var byteCount = MeasureTranslatedSeStringBytes(text);
        var output = new byte[byteCount + 1];
        WriteTranslatedSeStringBytes(text, output);
        return output;
    }

    /// <summary>
    /// Measures the UTF-8 byte length of <paramref name="text"/> with every <c>\r\n</c>,
    /// <c>\r</c>, or <c>\n</c> counted as a 4-byte binary SeString <c>NewLine</c> macro.
    /// </summary>
    public static int MeasureTranslatedSeStringBytes(string text)
    {
        if (text.IndexOfAny(['\r', '\n']) < 0)
            return Encoding.UTF8.GetByteCount(text);

        var bytes = 0;
        var pos = 0;
        while (pos < text.Length)
        {
            var nlRel = text.AsSpan(pos).IndexOfAny('\r', '\n');
            var segEnd = nlRel < 0 ? text.Length : pos + nlRel;
            if (segEnd > pos)
                bytes += Encoding.UTF8.GetByteCount(text.AsSpan(pos, segEnd - pos));

            if (segEnd >= text.Length)
                break;

            bytes += NewLineMacroBytes.Length;
            pos = text[segEnd] == '\r' && segEnd + 1 < text.Length && text[segEnd + 1] == '\n'
                ? segEnd + 2
                : segEnd + 1;
        }

        return bytes;
    }

    /// <summary>
    /// Writes <paramref name="text"/> into <paramref name="destination"/>, encoding every
    /// <c>\r\n</c>, <c>\r</c>, or <c>\n</c> as binary SeString <c>NewLine</c> (<c>02 10 01 03</c>).
    /// </summary>
    public static int WriteTranslatedSeStringBytes(string text, Span<byte> destination)
    {
        if (text.IndexOfAny(['\r', '\n']) < 0)
            return Encoding.UTF8.GetBytes(text, destination);

        var cursor = 0;
        var pos = 0;
        while (pos < text.Length)
        {
            var nlRel = text.AsSpan(pos).IndexOfAny('\r', '\n');
            var segEnd = nlRel < 0 ? text.Length : pos + nlRel;
            if (segEnd > pos)
                cursor += Encoding.UTF8.GetBytes(text.AsSpan(pos, segEnd - pos), destination[cursor..]);

            if (segEnd >= text.Length)
                break;

            NewLineMacroBytes.CopyTo(destination[cursor..]);
            cursor += NewLineMacroBytes.Length;
            pos = text[segEnd] == '\r' && segEnd + 1 < text.Length && text[segEnd + 1] == '\n'
                ? segEnd + 2
                : segEnd + 1;
        }

        return cursor;
    }

    /// <summary>
    /// Rebuilds a null-terminated binary SeString by replacing payloads in
    /// <c>[firstTextIndex, lastTextIndex]</c> with <paramref name="translated"/> while keeping
    /// outer macro envelopes intact and dropping any trailing closing <c>Italic</c> whose opening
    /// tag sat inside the replaced text span.
    /// </summary>
    public static byte[] BuildWholeSeStringOutput(
        ReadOnlySeStringSpan seString,
        int firstTextIndex,
        int lastTextIndex,
        string translated,
        bool encodeNewLinesAsMacro)
    {
        var skippedItalicCount = 0;
        var index = 0;
        var outputByteCount = encodeNewLinesAsMacro
            ? MeasureTranslatedSeStringBytes(translated)
            : Encoding.UTF8.GetByteCount(translated);

        foreach (var payload in seString)
        {
            if (index >= firstTextIndex && index <= lastTextIndex)
            {
                if (payload.Type == ReadOnlySePayloadType.Macro && payload.MacroCode == MacroCode.Italic)
                    skippedItalicCount++;
            }
            else if (index > lastTextIndex
                     && skippedItalicCount > 0
                     && payload.Type == ReadOnlySePayloadType.Macro
                     && payload.MacroCode == MacroCode.Italic)
            {
                // Drop trailing closing <Italic(0)> whose opening <Italic(1)> sat inside the
                // replaced phrase (such as "The <italic(1)>Astalicia<italic(0)>").
                skippedItalicCount--;
            }
            else
            {
                outputByteCount += payload.EnvelopeByteLength;
            }

            index++;
        }

        var output = new byte[outputByteCount + 1];
        var cursor = 0;
        var remainingSkippedItalics = 0;
        index = 0;
        foreach (var payload in seString)
        {
            if (index == firstTextIndex)
            {
                cursor += encodeNewLinesAsMacro
                    ? WriteTranslatedSeStringBytes(translated, output.AsSpan(cursor))
                    : Encoding.UTF8.GetBytes(translated, output.AsSpan(cursor));
            }

            if (index >= firstTextIndex && index <= lastTextIndex)
            {
                if (payload.Type == ReadOnlySePayloadType.Macro && payload.MacroCode == MacroCode.Italic)
                    remainingSkippedItalics++;
            }
            else if (index > lastTextIndex
                     && remainingSkippedItalics > 0
                     && payload.Type == ReadOnlySePayloadType.Macro
                     && payload.MacroCode == MacroCode.Italic)
            {
                remainingSkippedItalics--;
            }
            else
            {
                cursor += payload.WriteEnvelopeTo(output.AsSpan(cursor));
            }

            index++;
        }

        return output;
    }

    /// <summary>
    /// Translates raw SeString bytes while preserving outer formatting macros verbatim, decoding
    /// inline <c>Hyphen</c>/<c>NonBreakingSpace</c>/<c>SoftHyphen</c>/<c>NewLine</c>, and allowing
    /// balanced interior formatting pairs.
    /// </summary>
    public static bool TryTranslatePreservingOuterFormatting<TState>(
        ReadOnlySpan<byte> rawBytes,
        in TState state,
        TryTranslatePlainTextDelegate<TState> tryTranslatePlain,
        bool nodeIsMultiLine,
        Func<string, string>? fitPlainText,
        out string displayKey,
        out byte[] translatedUtf8,
        out bool isMultiLine)
    {
        displayKey = string.Empty;
        translatedUtf8 = [];
        isMultiLine = false;

        if (rawBytes.IsEmpty)
            return false;

        if (!HasSeStringMacros(rawBytes))
        {
            var plain = Encoding.UTF8.GetString(rawBytes);
            if (plain.Contains('\u00A0'))
                plain = plain.Replace('\u00A0', ' ');
            if (!tryTranslatePlain(in state, plain, out var chinese, out var textMultiLine))
                return false;

            isMultiLine = nodeIsMultiLine || textMultiLine;
            var fitted = !isMultiLine && fitPlainText is not null ? fitPlainText(chinese) : chinese;
            displayKey = chinese;
            translatedUtf8 = EnsureSeStringNewLines(ToNullTerminatedUtf8(fitted));
            return true;
        }

        if (!NativeSeString.TryValidate(rawBytes, out _))
            return false;

        var seString = new ReadOnlySeStringSpan(rawBytes);
        var firstTextIndex = -1;
        var lastTextIndex = -1;
        var payloadIndex = 0;
        foreach (var payload in seString)
        {
            if (IsTextContributingPayload(payload))
            {
                if (firstTextIndex < 0)
                    firstTextIndex = payloadIndex;
                lastTextIndex = payloadIndex;
            }

            payloadIndex++;
        }

        if (firstTextIndex < 0)
            return false;

        Dictionary<MacroCode, int>? leadingCounts = null;
        Dictionary<MacroCode, int>? interiorCounts = null;
        Dictionary<MacroCode, int>? trailingCounts = null;
        var textBuilder = new StringBuilder(rawBytes.Length);
        var idx = 0;
        foreach (var payload in seString)
        {
            if (idx < firstTextIndex)
            {
                if (payload.Type == ReadOnlySePayloadType.Macro && IsBenignFormattingMacro(payload.MacroCode))
                    IncrementCount(ref leadingCounts, payload.MacroCode);
            }
            else if (idx > lastTextIndex)
            {
                if (payload.Type == ReadOnlySePayloadType.Macro && IsBenignFormattingMacro(payload.MacroCode))
                    IncrementCount(ref trailingCounts, payload.MacroCode);
            }
            else if (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
            {
                var chunk = Encoding.UTF8.GetString(payload.Body);
                textBuilder.Append(chunk.Contains('\u00A0') ? chunk.Replace('\u00A0', ' ') : chunk);
            }
            else if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                switch (payload.MacroCode)
                {
                    case MacroCode.NewLine:
                        textBuilder.Append('\n');
                        break;
                    case MacroCode.Hyphen:
                        textBuilder.Append('-');
                        break;
                    case MacroCode.NonBreakingSpace:
                        textBuilder.Append(' ');
                        break;
                    case MacroCode.SoftHyphen:
                        break;
                    default:
                        if (!IsBenignFormattingMacro(payload.MacroCode))
                            return false;
                        IncrementCount(ref interiorCounts, payload.MacroCode);
                        break;
                }
            }

            idx++;
        }

        HashSet<MacroCode>? dropOuterFormatting = null;
        if (interiorCounts is not null)
        {
            foreach (var (code, interiorCount) in interiorCounts)
            {
                if ((interiorCount & 1) == 0)
                    continue;

                var leadCount = leadingCounts is not null ? leadingCounts.GetValueOrDefault(code) : 0;
                var trailCount = trailingCounts is not null ? trailingCounts.GetValueOrDefault(code) : 0;
                if (((leadCount + interiorCount + trailCount) & 1) != 0)
                    return false;

                dropOuterFormatting ??= [];
                dropOuterFormatting.Add(code);
            }
        }

        var combinedPlain = textBuilder.ToString();
        if (!tryTranslatePlain(in state, combinedPlain, out var translatedText, out var combinedMultiLine))
            return false;

        isMultiLine = nodeIsMultiLine || combinedMultiLine;
        var fittedText = !isMultiLine && fitPlainText is not null ? fitPlainText(translatedText) : translatedText;

        var totalBytes = MeasureTranslatedSeStringBytes(fittedText);
        idx = 0;
        foreach (var payload in seString)
        {
            if ((idx < firstTextIndex || idx > lastTextIndex)
                && payload.Type == ReadOnlySePayloadType.Macro
                && (dropOuterFormatting is null || !dropOuterFormatting.Contains(payload.MacroCode)))
            {
                totalBytes += payload.EnvelopeByteLength;
            }

            idx++;
        }

        var output = new byte[totalBytes + 1];
        var cursor = 0;
        var wroteText = false;
        idx = 0;
        foreach (var payload in seString)
        {
            if (idx >= firstTextIndex && !wroteText)
            {
                cursor += WriteTranslatedSeStringBytes(fittedText, output.AsSpan(cursor));
                wroteText = true;
            }

            if ((idx < firstTextIndex || idx > lastTextIndex)
                && payload.Type == ReadOnlySePayloadType.Macro
                && (dropOuterFormatting is null || !dropOuterFormatting.Contains(payload.MacroCode)))
            {
                cursor += payload.WriteEnvelopeTo(output.AsSpan(cursor));
            }

            idx++;
        }

        if (!wroteText)
            WriteTranslatedSeStringBytes(fittedText, output.AsSpan(cursor));

        displayKey = translatedText;
        translatedUtf8 = output;
        return true;
    }

    /// <summary>
    /// If <paramref name="nullTerminatedUtf8"/> is plain UTF-8 (no SeString macros) and contains
    /// raw CR/LF bytes, re-encodes those line breaks as SeString <c>NewLine</c> (<c>02 10 01 03</c>).
    /// Existing binary SeStrings and single-line buffers are returned unchanged.
    /// </summary>
    public static byte[] EnsureSeStringNewLines(byte[] nullTerminatedUtf8)
    {
        if (nullTerminatedUtf8.Length <= 1)
            return nullTerminatedUtf8;

        var contentLen = nullTerminatedUtf8[^1] == 0 ? nullTerminatedUtf8.Length - 1 : nullTerminatedUtf8.Length;
        var span = nullTerminatedUtf8.AsSpan(0, contentLen);
        if (HasSeStringMacros(span) || span.IndexOfAny((byte)'\r', (byte)'\n') < 0)
            return nullTerminatedUtf8;

        return EncodeSeStringWithNewLines(Encoding.UTF8.GetString(span));
    }

    private static bool IsTextContributingPayload(ReadOnlySePayloadSpan payload)
        => (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
           || (payload.Type == ReadOnlySePayloadType.Macro
               && payload.MacroCode is MacroCode.Hyphen or MacroCode.NonBreakingSpace);

    private static bool IsBenignFormattingMacro(MacroCode code)
        => code is MacroCode.Color
            or MacroCode.EdgeColor
            or MacroCode.ShadowColor
            or MacroCode.ColorType
            or MacroCode.EdgeColorType
            or MacroCode.Bold
            or MacroCode.Italic
            or MacroCode.Edge
            or MacroCode.Shadow;

    private static void IncrementCount(ref Dictionary<MacroCode, int>? counts, MacroCode code)
    {
        counts ??= [];
        counts[code] = counts.TryGetValue(code, out var n) ? n + 1 : 1;
    }

    private static void AppendPlainText(StringBuilder builder, ReadOnlySeStringSpan span)
    {
        foreach (var payload in span)
        {
            if (payload.Type == ReadOnlySePayloadType.Text)
            {
                if (payload.Body.IsEmpty)
                    continue;

                var chunk = Encoding.UTF8.GetString(payload.Body);
                builder.Append(chunk.Contains('\u00A0') ? chunk.Replace('\u00A0', ' ') : chunk);
                continue;
            }

            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            switch (payload.MacroCode)
            {
                case MacroCode.NewLine:
                    builder.Append('\n');
                    break;
                case MacroCode.Hyphen:
                    builder.Append('-');
                    break;
                case MacroCode.NonBreakingSpace:
                    builder.Append(' ');
                    break;
                case MacroCode.SoftHyphen:
                    break;
                case MacroCode.Ruby:
                    if (payload.TryGetExpression(out var baseText, out _)
                        && baseText.TryGetString(out var nested))
                    {
                        AppendPlainText(builder, nested);
                    }
                    break;
            }
        }
    }
}
