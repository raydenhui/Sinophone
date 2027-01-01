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

    private const int MaxWrappedLineSpan = 6;

    private readonly record struct LineToken(
        bool IsMacro,
        MacroCode MacroCode,
        int Start,
        int Length);

    private readonly record struct ParsedLine(
        int LineStart,
        int LineEnd,
        int SepStart,
        int SepLength,
        int TokenStart,
        int TokenCount,
        bool HasLink,
        bool HasUnsupportedMacro);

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

        var allTokens = new List<LineToken>();
        var lines = new List<ParsedLine>();

        var pos = 0;
        var lineStart = 0;
        var tokenStart = 0;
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
                        RecordLine(lines, lineStart, pos, pos, payloadLen, tokenStart, allTokens.Count, lineHasLink, lineHasUnsupportedMacro);
                        tokenStart = allTokens.Count;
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

                    allTokens.Add(new LineToken(true, code, pos, payloadLen));
                    pos += payloadLen;
                }
                else
                {
                    SplitTextSegmentIntoLines(
                        span,
                        pos,
                        payloadLen,
                        allTokens,
                        lines,
                        ref lineStart,
                        ref tokenStart,
                        ref lineHasLink,
                        ref lineHasUnsupportedMacro);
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
                allTokens,
                lines,
                ref lineStart,
                ref tokenStart,
                ref lineHasLink,
                ref lineHasUnsupportedMacro);
            pos = span.Length;
        }

        if (lineStart < pos || allTokens.Count > tokenStart)
            RecordLine(lines, lineStart, pos, pos, 0, tokenStart, allTokens.Count, lineHasLink, lineHasUnsupportedMacro);

        var output = new List<byte>(span.Length + 64);
        var anyChanged = false;
        var i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];
            if (!line.HasLink
                && !line.HasUnsupportedMacro
                && line.TokenCount > 0)
            {
                if (TryRewriteLineSpan(span, allTokens, lines, i, 1, tryTranslate, hasMacros, output))
                {
                    if (line.SepLength > 0)
                        AppendSpan(output, span[line.SepStart..(line.SepStart + line.SepLength)]);
                    anyChanged = true;
                    i++;
                    continue;
                }

                // Try joining consecutive continuation segments for wrapped chat lines (WordWrap
                // \r breaks) and multi-line Story entries (\n breaks) without crossing Links or
                // timestamp-prefixed new chat entries.
                var maxSpan = Math.Min(MaxWrappedLineSpan, lines.Count - i);
                var matchedSpan = false;
                for (var spanLen = 2; spanLen <= maxSpan; spanLen++)
                {
                    var nextLine = lines[i + spanLen - 1];
                    if (nextLine.HasLink
                        || nextLine.HasUnsupportedMacro
                        || nextLine.TokenCount == 0
                        || LineStartsWithTimestamp(span, allTokens, nextLine))
                    {
                        break;
                    }

                    if (TryRewriteLineSpan(span, allTokens, lines, i, spanLen, tryTranslate, hasMacros, output))
                    {
                        if (nextLine.SepLength > 0)
                            AppendSpan(output, span[nextLine.SepStart..(nextLine.SepStart + nextLine.SepLength)]);
                        anyChanged = true;
                        i += spanLen;
                        matchedSpan = true;
                        break;
                    }
                }

                if (matchedSpan)
                    continue;
            }

            AppendSpan(output, span[line.LineStart..line.LineEnd]);
            if (line.SepLength > 0)
                AppendSpan(output, span[line.SepStart..(line.SepStart + line.SepLength)]);
            i++;
        }

        if (!anyChanged)
            return false;

        output.Add(0);
        rewrittenNullTerminated = output.ToArray();
        return true;
    }

    private static void RecordLine(
        List<ParsedLine> lines,
        int lineStart,
        int lineEnd,
        int sepStart,
        int sepLength,
        int tokenStart,
        int tokenEnd,
        bool hasLink,
        bool hasUnsupportedMacro)
    {
        lines.Add(new ParsedLine(
            lineStart,
            lineEnd,
            sepStart,
            sepLength,
            tokenStart,
            tokenEnd - tokenStart,
            hasLink,
            hasUnsupportedMacro));
    }

    private static void SplitTextSegmentIntoLines(
        ReadOnlySpan<byte> span,
        int segmentStart,
        int segmentLength,
        List<LineToken> allTokens,
        List<ParsedLine> lines,
        ref int lineStart,
        ref int tokenStart,
        ref bool lineHasLink,
        ref bool lineHasUnsupportedMacro)
    {
        var end = segmentStart + segmentLength;
        var chunkStart = segmentStart;

        for (var i = segmentStart; i < end; i++)
        {
            var b = span[i];
            if (b != (byte)'\r' && b != (byte)'\n')
                continue;

            if (i > chunkStart)
                allTokens.Add(new LineToken(false, default, chunkStart, i - chunkStart));

            var sepLen = (b == (byte)'\r' && i + 1 < end && span[i + 1] == (byte)'\n') ? 2 : 1;
            RecordLine(lines, lineStart, i, i, sepLen, tokenStart, allTokens.Count, lineHasLink, lineHasUnsupportedMacro);
            tokenStart = allTokens.Count;
            lineHasLink = false;
            lineHasUnsupportedMacro = false;

            i += sepLen - 1;
            chunkStart = i + 1;
            lineStart = chunkStart;
        }

        if (end > chunkStart)
            allTokens.Add(new LineToken(false, default, chunkStart, end - chunkStart));
    }

    private static bool LineStartsWithTimestamp(
        ReadOnlySpan<byte> span,
        List<LineToken> allTokens,
        ParsedLine line)
    {
        var sb = new StringBuilder(20);
        var tokenEnd = line.TokenStart + line.TokenCount;
        for (var i = line.TokenStart; i < tokenEnd && sb.Length < 20; i++)
        {
            var token = allTokens[i];
            if (!token.IsMacro)
            {
                var str = Encoding.UTF8.GetString(span[token.Start..(token.Start + token.Length)]);
                sb.Append(str.Contains('\u00A0') ? str.Replace('\u00A0', ' ') : str);
            }
            else if (token.MacroCode == MacroCode.Hyphen)
            {
                sb.Append('-');
            }
            else if (token.MacroCode == MacroCode.NonBreakingSpace)
            {
                sb.Append(' ');
            }
        }

        return sb.Length > 0
               && sb[0] == '['
               && ChatLogTextPolicy.SplitTimestampPrefix(sb.ToString(), out _, out _);
    }

    private static bool TryRewriteLineSpan(
        ReadOnlySpan<byte> span,
        List<LineToken> allTokens,
        List<ParsedLine> lines,
        int startLineIndex,
        int lineCount,
        TryTranslateLineDelegate tryTranslate,
        bool encodeSeNewLines,
        List<byte> output)
    {
        var totalTokens = 0;
        for (var s = 0; s < lineCount; s++)
            totalTokens += lines[startLineIndex + s].TokenCount;

        if (totalTokens == 0)
            return false;

        var combinedTokens = new List<LineToken>(totalTokens);
        var fullTextBuilder = new StringBuilder();
        StringBuilder? newLineTextBuilder = lineCount > 1 ? new StringBuilder() : null;
        StringBuilder? softHyphenTextBuilder = lineCount > 1 ? new StringBuilder() : null;
        var hasSoftHyphenBreak = false;

        var tokenTextStarts = new int[totalTokens];
        var tokenTextEnds = new int[totalTokens];
        var tokenStrings = new string?[totalTokens];
        var tokenIdx = 0;

        for (var s = 0; s < lineCount; s++)
        {
            var seg = lines[startLineIndex + s];
            var segEnd = seg.TokenStart + seg.TokenCount;

            if (s > 0)
            {
                newLineTextBuilder!.Append('\n');

                var nextStartsWithWs = SegmentStartsWithWhitespace(span, allTokens, seg);
                if (fullTextBuilder.Length > 0
                    && !char.IsWhiteSpace(fullTextBuilder[^1])
                    && !EndsWithIntraWordDash(fullTextBuilder)
                    && !nextStartsWithWs)
                {
                    fullTextBuilder.Append(' ');
                }

                if (softHyphenTextBuilder!.Length >= 2
                    && softHyphenTextBuilder[^1] == '-'
                    && !char.IsWhiteSpace(softHyphenTextBuilder[^2]))
                {
                    softHyphenTextBuilder.Length--;
                    hasSoftHyphenBreak = true;
                }
                else if (softHyphenTextBuilder.Length > 0
                         && !char.IsWhiteSpace(softHyphenTextBuilder[^1])
                         && !EndsWithIntraWordDash(softHyphenTextBuilder)
                         && !nextStartsWithWs)
                {
                    softHyphenTextBuilder.Append(' ');
                }
            }

            for (var k = seg.TokenStart; k < segEnd; k++)
            {
                var token = allTokens[k];
                combinedTokens.Add(token);
                tokenTextStarts[tokenIdx] = fullTextBuilder.Length;

                if (!token.IsMacro)
                {
                    var str = Encoding.UTF8.GetString(span[token.Start..(token.Start + token.Length)]);
                    tokenStrings[tokenIdx] = str;
                    var clean = str.Contains('\u00A0') ? str.Replace('\u00A0', ' ') : str;
                    fullTextBuilder.Append(clean);
                    newLineTextBuilder?.Append(clean);
                    softHyphenTextBuilder?.Append(clean);
                }
                else if (token.MacroCode == MacroCode.Hyphen)
                {
                    fullTextBuilder.Append('-');
                    newLineTextBuilder?.Append('-');
                    softHyphenTextBuilder?.Append('-');
                }
                else if (token.MacroCode == MacroCode.NonBreakingSpace)
                {
                    fullTextBuilder.Append(' ');
                    newLineTextBuilder?.Append(' ');
                    softHyphenTextBuilder?.Append(' ');
                }

                tokenTextEnds[tokenIdx] = fullTextBuilder.Length;
                tokenIdx++;
            }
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
        var matchedBody = trimmedBody;
        var translated = tryTranslate(trimmedBody, out var chineseBody);

        if (!translated && lineCount > 1 && hasSoftHyphenBreak)
        {
            var softFull = softHyphenTextBuilder!.ToString();
            var softBody = ExtractTrimmedBody(softFull, timestampPrefix.Length);
            if (softBody.Length > 0
                && !string.Equals(softBody, trimmedBody, StringComparison.Ordinal)
                && tryTranslate(softBody, out chineseBody))
            {
                matchedBody = softBody;
                translated = true;
            }
        }

        if (!translated && lineCount > 1)
        {
            var nlFull = newLineTextBuilder!.ToString();
            var nlBody = ExtractTrimmedBody(nlFull, timestampPrefix.Length);
            if (nlBody.Length > 0
                && !string.Equals(nlBody, trimmedBody, StringComparison.Ordinal)
                && tryTranslate(nlBody, out chineseBody))
            {
                matchedBody = nlBody;
                translated = true;
            }
        }

        if (!translated
            || string.IsNullOrWhiteSpace(chineseBody)
            || string.Equals(chineseBody, matchedBody, StringComparison.Ordinal))
        {
            return false;
        }

        var replaceStart = bodyOffset + leadWs;
        var replaceEnd = bodyOffset + trailEnd;

        // Safety check: if any formatting macro lies strictly inside the replaced body range,
        // only drop interior macros when their codes appear in balanced pairs; otherwise fail open
        // so outer color/glow state can never become unbalanced.
        if (!AreInteriorMacrosBalanced(combinedTokens, tokenTextStarts, replaceStart, replaceEnd))
            return false;

        var insertedChinese = false;

        for (var i = 0; i < combinedTokens.Count; i++)
        {
            var token = combinedTokens[i];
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

    private static string ExtractTrimmedBody(string fullLine, int timestampPrefixLength)
        => timestampPrefixLength < fullLine.Length
            ? fullLine[timestampPrefixLength..].Trim()
            : string.Empty;

    private static bool SegmentStartsWithWhitespace(
        ReadOnlySpan<byte> span,
        List<LineToken> allTokens,
        ParsedLine line)
    {
        var tokenEnd = line.TokenStart + line.TokenCount;
        for (var i = line.TokenStart; i < tokenEnd; i++)
        {
            var token = allTokens[i];
            if (!token.IsMacro)
            {
                var str = Encoding.UTF8.GetString(span[token.Start..(token.Start + token.Length)]);
                if (str.Length > 0)
                    return char.IsWhiteSpace(str[0]) || str[0] == '\u00A0';
            }
            else if (token.MacroCode == MacroCode.NonBreakingSpace)
            {
                return true;
            }
            else if (token.MacroCode == MacroCode.Hyphen)
            {
                return false;
            }
        }

        return false;
    }

    private static bool EndsWithIntraWordDash(StringBuilder sb)
        => sb.Length >= 2
           && sb[^1] is '-' or '─' or '—' or '–'
           && !char.IsWhiteSpace(sb[^2]);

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
        _ = encodeSeNewLines;
        if (chineseBody.IndexOfAny(['\r', '\n']) >= 0)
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
