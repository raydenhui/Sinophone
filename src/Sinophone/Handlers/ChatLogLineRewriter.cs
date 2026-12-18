using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Native;

namespace Sinophone.Handlers;

/// <summary>
/// Pure binary SeString rewriter for <c>AddonChatLogPanel.ChatText</c>.
/// Splits lines on <c>\r</c>, <c>\n</c>, and <see cref="MacroCode.NewLine"/> while preserving
/// line separators, timestamps, and outer formatting payloads verbatim, and strictly leaving any
/// line containing an interactive <see cref="MacroCode.Link"/> payload completely untouched.
/// </summary>
internal static class ChatLogLineRewriter
{
    internal delegate bool TryTranslateLineDelegate(string englishBody, out string chineseBody);

    private readonly record struct LineToken(
        bool IsMacro,
        MacroCode MacroCode,
        int Start,
        int Length);

    /// <summary>
    /// Rewrites matched English lines inside a raw <c>ChatText->NodeText</c> byte buffer.
    /// Returns <see langword="false"/> with an empty array whenever nothing changed or the input
    /// is malformed so the caller performs zero mutations.
    /// </summary>
    public static bool TryRewrite(
        ReadOnlySpan<byte> rawBytes,
        TryTranslateLineDelegate tryTranslate,
        out byte[] rewrittenNullTerminated)
    {
        rewrittenNullTerminated = [];

        var span = TrimTrailingNull(rawBytes);
        if (span.IsEmpty)
            return false;

        var hasMacros = span.Contains((byte)0x02);
        if (hasMacros && !NativeSeString.TryValidate(span, out _))
            return false;

        var tokens = new List<LineToken>();
        var output = new List<byte>(span.Length + 64);
        var anyChanged = false;

        var pos = 0;
        var lineStart = 0;
        var lineHasLink = false;
        var lineHasUnsupportedMacro = false;

        if (hasMacros)
        {
            foreach (var payload in new ReadOnlySeStringSpan(span))
            {
                var payloadLen = payload.EnvelopeByteLength;
                if (payloadLen <= 0 || pos + payloadLen > span.Length)
                    return false;

                if (payload.Type == ReadOnlySePayloadType.Macro)
                {
                    var code = payload.MacroCode;
                    if (code == MacroCode.NewLine)
                    {
                        FlushLine(span, tokens, tryTranslate, output, lineStart, pos, pos, payloadLen, lineHasLink, lineHasUnsupportedMacro, hasMacros, ref anyChanged);
                        lineHasLink = false;
                        lineHasUnsupportedMacro = false;
                        pos += payloadLen;
                        lineStart = pos;
                        continue;
                    }

                    if (code == MacroCode.Link)
                        lineHasLink = true;
                    else if (!IsPreservableDisplayMacro(code))
                        lineHasUnsupportedMacro = true;

                    tokens.Add(new LineToken(true, code, pos, payloadLen));
                    pos += payloadLen;
                }
                else
                {
                    SplitTextSegmentIntoLines(
                        span,
                        pos,
                        payloadLen,
                        tokens,
                        tryTranslate,
                        output,
                        hasMacros,
                        ref lineStart,
                        ref lineHasLink,
                        ref lineHasUnsupportedMacro,
                        ref anyChanged);
                    pos += payloadLen;
                }
            }
        }
        else
        {
            SplitTextSegmentIntoLines(
                span,
                0,
                span.Length,
                tokens,
                tryTranslate,
                output,
                hasMacros,
                ref lineStart,
                ref lineHasLink,
                ref lineHasUnsupportedMacro,
                ref anyChanged);
            pos = span.Length;
        }

        if (lineStart < pos || tokens.Count > 0)
            FlushLine(span, tokens, tryTranslate, output, lineStart, pos, pos, 0, lineHasLink, lineHasUnsupportedMacro, hasMacros, ref anyChanged);

        if (!anyChanged)
            return false;

        output.Add(0);
        rewrittenNullTerminated = output.ToArray();
        return true;
    }

    private static void FlushLine(
        ReadOnlySpan<byte> span,
        List<LineToken> tokens,
        TryTranslateLineDelegate tryTranslate,
        List<byte> output,
        int lineStart,
        int lineEnd,
        int sepStart,
        int sepLength,
        bool lineHasLink,
        bool lineHasUnsupportedMacro,
        bool encodeSeNewLines,
        ref bool anyChanged)
    {
        var lineSlice = span[lineStart..lineEnd];
        if (!lineHasLink
            && !lineHasUnsupportedMacro
            && tokens.Count > 0
            && TryRewriteSingleLine(span, tokens, tryTranslate, encodeSeNewLines, output))
        {
            anyChanged = true;
        }
        else
        {
            AppendSpan(output, lineSlice);
        }

        if (sepLength > 0)
            AppendSpan(output, span[sepStart..(sepStart + sepLength)]);

        tokens.Clear();
    }

    private static void SplitTextSegmentIntoLines(
        ReadOnlySpan<byte> span,
        int segmentStart,
        int segmentLength,
        List<LineToken> tokens,
        TryTranslateLineDelegate tryTranslate,
        List<byte> output,
        bool encodeSeNewLines,
        ref int lineStart,
        ref bool lineHasLink,
        ref bool lineHasUnsupportedMacro,
        ref bool anyChanged)
    {
        var end = segmentStart + segmentLength;
        var chunkStart = segmentStart;

        for (var i = segmentStart; i < end; i++)
        {
            var b = span[i];
            if (b != (byte)'\r' && b != (byte)'\n')
                continue;

            if (i > chunkStart)
                tokens.Add(new LineToken(false, default, chunkStart, i - chunkStart));

            var sepLen = (b == (byte)'\r' && i + 1 < end && span[i + 1] == (byte)'\n') ? 2 : 1;
            FlushLine(span, tokens, tryTranslate, output, lineStart, i, i, sepLen, lineHasLink, lineHasUnsupportedMacro, encodeSeNewLines, ref anyChanged);
            lineHasLink = false;
            lineHasUnsupportedMacro = false;

            i += sepLen - 1;
            chunkStart = i + 1;
            lineStart = chunkStart;
        }

        if (end > chunkStart)
            tokens.Add(new LineToken(false, default, chunkStart, end - chunkStart));
    }

    private static bool TryRewriteSingleLine(
        ReadOnlySpan<byte> span,
        List<LineToken> tokens,
        TryTranslateLineDelegate tryTranslate,
        bool encodeSeNewLines,
        List<byte> output)
    {
        var fullTextBuilder = new StringBuilder();
        var tokenTextStarts = new int[tokens.Count];
        var tokenTextEnds = new int[tokens.Count];
        var tokenStrings = new string?[tokens.Count];

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            tokenTextStarts[i] = fullTextBuilder.Length;
            if (!token.IsMacro)
            {
                var str = Encoding.UTF8.GetString(span[token.Start..(token.Start + token.Length)]);
                tokenStrings[i] = str;
                fullTextBuilder.Append(str.Contains('\u00A0') ? str.Replace('\u00A0', ' ') : str);
            }
            else if (token.MacroCode == MacroCode.Hyphen)
            {
                fullTextBuilder.Append('-');
            }
            else if (token.MacroCode == MacroCode.NonBreakingSpace)
            {
                fullTextBuilder.Append(' ');
            }

            tokenTextEnds[i] = fullTextBuilder.Length;
        }

        if (fullTextBuilder.Length == 0)
            return false;

        var fullLine = fullTextBuilder.ToString();
        ChatLogTextPolicy.SplitTimestampPrefix(fullLine, out var timestampPrefix, out var bodyAfterTimestamp);

        if (string.IsNullOrWhiteSpace(bodyAfterTimestamp))
            return false;

        // Trim leading/trailing whitespace around the body so we only replace the semantic message.
        var bodyOffset = timestampPrefix.Length;
        var leadWs = 0;
        while (leadWs < bodyAfterTimestamp.Length && char.IsWhiteSpace(bodyAfterTimestamp[leadWs]))
            leadWs++;

        var trailEnd = bodyAfterTimestamp.Length;
        while (trailEnd > leadWs && char.IsWhiteSpace(bodyAfterTimestamp[trailEnd - 1]))
            trailEnd--;

        if (trailEnd <= leadWs)
            return false;

        var trimmedBody = bodyAfterTimestamp[leadWs..trailEnd];
        if (!tryTranslate(trimmedBody, out var chineseBody)
            || string.IsNullOrWhiteSpace(chineseBody)
            || string.Equals(chineseBody, trimmedBody, StringComparison.Ordinal))
        {
            return false;
        }

        var replaceStart = bodyOffset + leadWs;
        var replaceEnd = bodyOffset + trailEnd;

        // Safety check: if any formatting macro lies strictly inside the replaced body range,
        // only drop interior macros when their codes appear in balanced pairs; otherwise fail open
        // so outer color/glow state can never become unbalanced.
        if (!AreInteriorMacrosBalanced(tokens, tokenTextStarts, replaceStart, replaceEnd))
            return false;

        var insertedChinese = false;

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var tStart = tokenTextStarts[i];
            var tEnd = tokenTextEnds[i];

            if (token.IsMacro)
            {
                if (IsCharacterMacro(token.MacroCode))
                {
                    if (tEnd <= replaceStart || tStart >= replaceEnd)
                    {
                        AppendSpan(output, span[token.Start..(token.Start + token.Length)]);
                    }
                    else if (!insertedChinese)
                    {
                        AppendChineseBody(output, chineseBody, encodeSeNewLines);
                        insertedChinese = true;
                    }
                }
                else if (tStart <= replaceStart || tStart >= replaceEnd)
                {
                    // Preserve every zero-width formatting macro before or after the replaced
                    // body range verbatim. Interior formatting macros were verified balanced above.
                    AppendSpan(output, span[token.Start..(token.Start + token.Length)]);
                }

                continue;
            }

            // Text token strictly outside [replaceStart, replaceEnd) -> copy original bytes verbatim.
            if (tEnd <= replaceStart || tStart >= replaceEnd)
            {
                AppendSpan(output, span[token.Start..(token.Start + token.Length)]);
                continue;
            }

            var text = tokenStrings[i]!;
            if (tStart < replaceStart)
            {
                var keepPrefix = text[..(replaceStart - tStart)];
                AppendUtf8(output, keepPrefix);
            }

            if (!insertedChinese)
            {
                AppendChineseBody(output, chineseBody, encodeSeNewLines);
                insertedChinese = true;
            }

            if (tEnd > replaceEnd)
            {
                var keepSuffix = text[(replaceEnd - tStart)..];
                AppendUtf8(output, keepSuffix);
            }
        }

        return insertedChinese;
    }

    private static bool AreInteriorMacrosBalanced(
        List<LineToken> tokens,
        int[] tokenTextStarts,
        int replaceStart,
        int replaceEnd)
    {
        Dictionary<MacroCode, int>? counts = null;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (!token.IsMacro)
                continue;

            var pos = tokenTextStarts[i];
            if (pos <= replaceStart || pos >= replaceEnd)
                continue;

            // Self-contained single-payload character macros have no open/close parity.
            if (token.MacroCode is MacroCode.Hyphen or MacroCode.NonBreakingSpace or MacroCode.SoftHyphen)
                continue;

            // Icons inside the replaced body cannot be safely repositioned into translated Chinese.
            if (token.MacroCode is MacroCode.Icon or MacroCode.Icon2)
                return false;

            counts ??= [];
            counts[token.MacroCode] = counts.TryGetValue(token.MacroCode, out var n) ? n + 1 : 1;
        }

        if (counts is null)
            return true;

        foreach (var count in counts.Values)
        {
            if ((count & 1) != 0)
                return false;
        }

        return true;
    }

    private static bool IsCharacterMacro(MacroCode code)
        => code is MacroCode.Hyphen or MacroCode.NonBreakingSpace or MacroCode.SoftHyphen;

    private static void AppendChineseBody(List<byte> output, string chineseBody, bool encodeSeNewLines)
    {
        if (encodeSeNewLines && chineseBody.IndexOfAny(['\r', '\n']) >= 0)
        {
            var encoded = SeStringNodeText.EncodeSeStringWithNewLines(chineseBody);
            if (encoded.Length > 1)
                AppendSpan(output, encoded.AsSpan(0, encoded.Length - 1));
            return;
        }

        AppendUtf8(output, chineseBody);
    }

    private static bool IsPreservableDisplayMacro(MacroCode code)
        => code is MacroCode.Color
            or MacroCode.EdgeColor
            or MacroCode.ShadowColor
            or MacroCode.ColorType
            or MacroCode.EdgeColorType
            or MacroCode.Bold
            or MacroCode.Italic
            or MacroCode.Edge
            or MacroCode.Shadow
            or MacroCode.SoftHyphen
            or MacroCode.Hyphen
            or MacroCode.NonBreakingSpace
            or MacroCode.Icon
            or MacroCode.Icon2;

    private static void AppendSpan(List<byte> output, ReadOnlySpan<byte> slice)
    {
        for (var i = 0; i < slice.Length; i++)
            output.Add(slice[i]);
    }

    private static void AppendUtf8(List<byte> output, string text)
    {
        if (text.Length == 0)
            return;

        var bytes = Encoding.UTF8.GetBytes(text);
        output.AddRange(bytes);
    }

    private static ReadOnlySpan<byte> TrimTrailingNull(ReadOnlySpan<byte> bytes)
        => bytes.Length > 0 && bytes[^1] == 0 ? bytes[..^1] : bytes;
}
