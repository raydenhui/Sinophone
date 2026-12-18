using System.Text;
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
/// lookup text, and re-encodes line breaks as binary SeString <c>NewLine</c> (<c>02 10 01 03</c>)
/// when writing into SeString-bearing <c>AtkTextNode</c>s.
/// </summary>
internal static unsafe class SeStringNodeText
{
    public static bool HasSeStringMacros(ReadOnlySpan<byte> bytes)
        => bytes.Contains((byte)0x02);

    public static string ReadNodePlainText(AtkTextNode* node)
        => node is null ? string.Empty : DecodeSeStringPlainText(node->NodeText.AsSpan());

    public static string ReadUtf8PlainText(ref Utf8String text)
        => DecodeSeStringPlainText(text.AsSpan());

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

        var byteCount = 0;
        var runStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch != '\r' && ch != '\n')
                continue;

            if (i > runStart)
                byteCount += Encoding.UTF8.GetByteCount(text.AsSpan(runStart, i - runStart));

            byteCount += 4;
            if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                i++;
            runStart = i + 1;
        }

        if (runStart < text.Length)
            byteCount += Encoding.UTF8.GetByteCount(text.AsSpan(runStart));

        var output = new byte[byteCount + 1];
        var cursor = 0;
        runStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch != '\r' && ch != '\n')
                continue;

            if (i > runStart)
                cursor += Encoding.UTF8.GetBytes(text.AsSpan(runStart, i - runStart), output.AsSpan(cursor));

            output[cursor++] = 0x02;
            output[cursor++] = (byte)MacroCode.NewLine;
            output[cursor++] = 0x01;
            output[cursor++] = 0x03;
            if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                i++;
            runStart = i + 1;
        }

        if (runStart < text.Length)
            Encoding.UTF8.GetBytes(text.AsSpan(runStart), output.AsSpan(cursor));

        return output;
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
