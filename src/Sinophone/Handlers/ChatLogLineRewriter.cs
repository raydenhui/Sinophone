using System.Runtime.InteropServices;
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

    private enum LineSeparatorKind : byte
    {
        None,
        CarriageReturn,
        HardBreak,
    }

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
        bool HasUnsupportedMacro,
        LineSeparatorKind Separator,
        bool StartsWithTimestamp,
        uint FormattingParityMask,
        bool HasFormattingMacro,
        bool StartsWithFormattingMacro);

    private sealed class SpanScratch
    {
        public readonly List<LineToken> CombinedTokens = new(16);
        public readonly List<int> TokenTextStarts = new(16);
        public readonly List<int> TokenTextEnds = new(16);
        public readonly List<string?> TokenStrings = new(16);
        public readonly StringBuilder FullText = new(128);
        public readonly StringBuilder NewLineText = new(128);
        public readonly StringBuilder TimestampProbe = new(24);
        public StringBuilder? SoftHyphenText;
    }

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
        var scratch = new SpanScratch();

        var pos = 0;
        var lineStart = 0;
        var tokenStart = 0;
        var lineHasLink = false;
        var lineHasUnsupportedMacro = false;
        uint lineParityMask = 0;
        var lineHasFormattingMacro = false;
        var lineStartsWithFormattingMacro = false;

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
                        RecordLine(
                            span,
                            allTokens,
                            lines,
                            scratch.TimestampProbe,
                            lineStart,
                            pos,
                            pos,
                            payloadLen,
                            tokenStart,
                            allTokens.Count,
                            lineHasLink,
                            lineHasUnsupportedMacro,
                            LineSeparatorKind.HardBreak,
                            lineParityMask,
                            lineHasFormattingMacro,
                            lineStartsWithFormattingMacro);
                        tokenStart = allTokens.Count;
                        lineHasLink = false;
                        lineHasUnsupportedMacro = false;
                        lineParityMask = 0;
                        lineHasFormattingMacro = false;
                        lineStartsWithFormattingMacro = false;
                        pos += payloadLen;
                        lineStart = pos;
                        continue;
                    }

                    if (code == MacroCode.Link)
                    {
                        lineHasLink = true;
                    }
                    else if (!IsPreservableDisplayMacro(code))
                    {
                        lineHasUnsupportedMacro = true;
                    }
                    else
                    {
                        var bit = FormattingMacroBit(code);
                        if (bit != 0)
                        {
                            if (allTokens.Count == tokenStart)
                                lineStartsWithFormattingMacro = true;
                            lineHasFormattingMacro = true;
                            lineParityMask ^= bit;
                        }
                    }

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
                        scratch.TimestampProbe,
                        ref lineStart,
                        ref tokenStart,
                        ref lineHasLink,
                        ref lineHasUnsupportedMacro,
                        ref lineParityMask,
                        ref lineHasFormattingMacro,
                        ref lineStartsWithFormattingMacro);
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
                scratch.TimestampProbe,
                ref lineStart,
                ref tokenStart,
                ref lineHasLink,
                ref lineHasUnsupportedMacro,
                ref lineParityMask,
                ref lineHasFormattingMacro,
                ref lineStartsWithFormattingMacro);
            pos = span.Length;
        }

        if (lineStart < pos || allTokens.Count > tokenStart)
        {
            RecordLine(
                span,
                allTokens,
                lines,
                scratch.TimestampProbe,
                lineStart,
                pos,
                pos,
                0,
                tokenStart,
                allTokens.Count,
                lineHasLink,
                lineHasUnsupportedMacro,
                LineSeparatorKind.None,
                lineParityMask,
                lineHasFormattingMacro,
                lineStartsWithFormattingMacro);
        }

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
                if (TryRewriteLineSpan(span, allTokens, lines, i, 1, tryTranslate, hasMacros, scratch, output))
                {
                    if (line.SepLength > 0)
                        AppendSpan(output, span[line.SepStart..(line.SepStart + line.SepLength)]);
                    anyChanged = true;
                    i++;
                    continue;
                }

                // Try joining consecutive continuation segments for wrapped chat lines (WordWrap
                // \r breaks) and timestamped multi-line Story entries (\n breaks) without crossing
                // Links, timestamps, or distinct timestamp-off formatted/hard-break entries.
                var maxSpan = Math.Min(MaxWrappedLineSpan, lines.Count - i);
                var runningParity = line.FormattingParityMask;
                var matchedSpan = false;
                for (var spanLen = 2; spanLen <= maxSpan; spanLen++)
                {
                    var prevLine = lines[i + spanLen - 2];
                    var nextLine = lines[i + spanLen - 1];
                    if (nextLine.HasLink
                        || nextLine.HasUnsupportedMacro
                        || nextLine.TokenCount == 0
                        || nextLine.StartsWithTimestamp
                        || !CanJoinAcrossBoundary(line, prevLine, nextLine, runningParity))
                    {
                        break;
                    }

                    if (TryRewriteLineSpan(span, allTokens, lines, i, spanLen, tryTranslate, hasMacros, scratch, output))
                    {
                        if (nextLine.SepLength > 0)
                            AppendSpan(output, span[nextLine.SepStart..(nextLine.SepStart + nextLine.SepLength)]);
                        anyChanged = true;
                        i += spanLen;
                        matchedSpan = true;
                        break;
                    }

                    runningParity ^= nextLine.FormattingParityMask;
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

    private static bool CanJoinAcrossBoundary(
        ParsedLine startLine,
        ParsedLine prevLine,
        ParsedLine nextLine,
        uint runningParity)
    {
        if (prevLine.Separator == LineSeparatorKind.HardBreak)
            return startLine.StartsWithTimestamp;

        if (prevLine.Separator == LineSeparatorKind.CarriageReturn
            && !startLine.StartsWithTimestamp
            && runningParity == 0
            && (prevLine.HasFormattingMacro || nextLine.HasFormattingMacro))
        {
            return false;
        }

        return true;
    }

    private static void RecordLine(
        ReadOnlySpan<byte> span,
        List<LineToken> allTokens,
        List<ParsedLine> lines,
        StringBuilder timestampProbe,
        int lineStart,
        int lineEnd,
        int sepStart,
        int sepLength,
        int tokenStart,
        int tokenEnd,
        bool hasLink,
        bool hasUnsupportedMacro,
        LineSeparatorKind separator,
        uint formattingParityMask,
        bool hasFormattingMacro,
        bool startsWithFormattingMacro)
    {
        var tokenCount = tokenEnd - tokenStart;
        var startsWithTimestamp = !hasLink
                                  && tokenCount > 0
                                  && ComputeStartsWithTimestamp(span, allTokens, tokenStart, tokenCount, timestampProbe);

        lines.Add(new ParsedLine(
            lineStart,
            lineEnd,
            sepStart,
            sepLength,
            tokenStart,
            tokenCount,
            hasLink,
            hasUnsupportedMacro,
            separator,
            startsWithTimestamp,
            formattingParityMask,
            hasFormattingMacro,
            startsWithFormattingMacro));
    }

    private static void SplitTextSegmentIntoLines(
        ReadOnlySpan<byte> span,
        int segmentStart,
        int segmentLength,
        List<LineToken> allTokens,
        List<ParsedLine> lines,
        StringBuilder timestampProbe,
        ref int lineStart,
        ref int tokenStart,
        ref bool lineHasLink,
        ref bool lineHasUnsupportedMacro,
        ref uint lineParityMask,
        ref bool lineHasFormattingMacro,
        ref bool lineStartsWithFormattingMacro)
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

            var isCrLf = b == (byte)'\r' && i + 1 < end && span[i + 1] == (byte)'\n';
            var sepLen = isCrLf ? 2 : 1;
            var sepKind = (isCrLf || b == (byte)'\n')
                ? LineSeparatorKind.HardBreak
                : LineSeparatorKind.CarriageReturn;

            RecordLine(
                span,
                allTokens,
                lines,
                timestampProbe,
                lineStart,
                i,
                i,
                sepLen,
                tokenStart,
                allTokens.Count,
                lineHasLink,
                lineHasUnsupportedMacro,
                sepKind,
                lineParityMask,
                lineHasFormattingMacro,
                lineStartsWithFormattingMacro);
            tokenStart = allTokens.Count;
            lineHasLink = false;
            lineHasUnsupportedMacro = false;
            lineParityMask = 0;
            lineHasFormattingMacro = false;
            lineStartsWithFormattingMacro = false;

            i += sepLen - 1;
            chunkStart = i + 1;
            lineStart = chunkStart;
        }

        if (end > chunkStart)
            allTokens.Add(new LineToken(false, default, chunkStart, end - chunkStart));
    }

    private static bool ComputeStartsWithTimestamp(
        ReadOnlySpan<byte> span,
        List<LineToken> allTokens,
        int tokenStart,
        int tokenCount,
        StringBuilder sb)
    {
        var tokenEnd = tokenStart + tokenCount;
        var firstVisibleIndex = -1;
        for (var i = tokenStart; i < tokenEnd; i++)
        {
            var token = allTokens[i];
            if (!token.IsMacro)
            {
                if (token.Length == 0 || span[token.Start] != (byte)'[')
                    return false;

                firstVisibleIndex = i;
                break;
            }

            if (FormattingMacroBit(token.MacroCode) != 0)
                continue;

            return false;
        }

        if (firstVisibleIndex < 0)
            return false;

        sb.Clear();
        for (var i = firstVisibleIndex; i < tokenEnd && sb.Length < 20; i++)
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
        SpanScratch scratch,
        List<byte> output)
    {
        var totalTokens = 0;
        for (var s = 0; s < lineCount; s++)
            totalTokens += lines[startLineIndex + s].TokenCount;

        if (totalTokens == 0)
            return false;

        var combinedTokens = scratch.CombinedTokens;
        var tokenTextStarts = scratch.TokenTextStarts;
        var tokenTextEnds = scratch.TokenTextEnds;
        var tokenStrings = scratch.TokenStrings;
        var fullTextBuilder = scratch.FullText;
        var newLineTextBuilder = scratch.NewLineText;
        StringBuilder? softHyphenTextBuilder = null;

        combinedTokens.Clear();
        tokenTextStarts.Clear();
        tokenTextEnds.Clear();
        tokenStrings.Clear();
        fullTextBuilder.Clear();
        if (lineCount > 1)
            newLineTextBuilder.Clear();

        var hasSoftHyphenBreak = false;

        for (var s = 0; s < lineCount; s++)
        {
            var seg = lines[startLineIndex + s];
            var segEnd = seg.TokenStart + seg.TokenCount;

            if (s > 0)
            {
                newLineTextBuilder.Append('\n');

                var nextStartsWithWs = SegmentStartsWithWhitespace(span, allTokens, seg);
                if (softHyphenTextBuilder is null
                    && fullTextBuilder.Length >= 2
                    && fullTextBuilder[^1] == '-'
                    && !char.IsWhiteSpace(fullTextBuilder[^2]))
                {
                    scratch.SoftHyphenText ??= new StringBuilder(fullTextBuilder.Length + 32);
                    softHyphenTextBuilder = scratch.SoftHyphenText;
                    softHyphenTextBuilder.Clear();
                    softHyphenTextBuilder.Append(fullTextBuilder, 0, fullTextBuilder.Length - 1);
                    hasSoftHyphenBreak = true;
                }
                else if (softHyphenTextBuilder is not null)
                {
                    if (softHyphenTextBuilder.Length >= 2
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

                if (fullTextBuilder.Length > 0
                    && !char.IsWhiteSpace(fullTextBuilder[^1])
                    && !EndsWithIntraWordDash(fullTextBuilder)
                    && !nextStartsWithWs)
                {
                    fullTextBuilder.Append(' ');
                }
            }

            for (var k = seg.TokenStart; k < segEnd; k++)
            {
                var token = allTokens[k];
                combinedTokens.Add(token);
                tokenTextStarts.Add(fullTextBuilder.Length);

                if (!token.IsMacro)
                {
                    var str = Encoding.UTF8.GetString(span[token.Start..(token.Start + token.Length)]);
                    tokenStrings.Add(str);
                    var clean = str.Contains('\u00A0') ? str.Replace('\u00A0', ' ') : str;
                    fullTextBuilder.Append(clean);
                    if (lineCount > 1)
                        newLineTextBuilder.Append(clean);
                    softHyphenTextBuilder?.Append(clean);
                }
                else if (token.MacroCode == MacroCode.Hyphen)
                {
                    tokenStrings.Add(null);
                    fullTextBuilder.Append('-');
                    if (lineCount > 1)
                        newLineTextBuilder.Append('-');
                    softHyphenTextBuilder?.Append('-');
                }
                else if (token.MacroCode == MacroCode.NonBreakingSpace)
                {
                    tokenStrings.Add(null);
                    fullTextBuilder.Append(' ');
                    if (lineCount > 1)
                        newLineTextBuilder.Append(' ');
                    softHyphenTextBuilder?.Append(' ');
                }
                else
                {
                    tokenStrings.Add(null);
                }

                tokenTextEnds.Add(fullTextBuilder.Length);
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

        if (!translated && lineCount > 1 && hasSoftHyphenBreak && softHyphenTextBuilder is not null)
        {
            var softFull = softHyphenTextBuilder.ToString();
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
            var nlFull = newLineTextBuilder.ToString();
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
                AppendUtf8(output, text.AsSpan(0, replaceStart - tStart));

            if (!insertedChinese)
            {
                AppendChineseBody(output, chineseBody, encodeSeNewLines);
                insertedChinese = true;
            }

            if (tEnd > replaceEnd)
                AppendUtf8(output, text.AsSpan(replaceEnd - tStart));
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
        List<int> tokenTextStarts,
        int replaceStart,
        int replaceEnd)
    {
        uint parity = 0;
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

            var bit = FormattingMacroBit(token.MacroCode);
            if (bit != 0)
                parity ^= bit;
        }

        return parity == 0;
    }

    private static uint FormattingMacroBit(MacroCode code) => code switch
    {
        MacroCode.Color => 1u << 0,
        MacroCode.EdgeColor => 1u << 1,
        MacroCode.ShadowColor => 1u << 2,
        MacroCode.ColorType => 1u << 3,
        MacroCode.EdgeColorType => 1u << 4,
        MacroCode.Bold => 1u << 5,
        MacroCode.Italic => 1u << 6,
        MacroCode.Edge => 1u << 7,
        MacroCode.Shadow => 1u << 8,
        _ => 0u,
    };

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

        AppendUtf8(output, chineseBody.AsSpan());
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
        if (slice.IsEmpty)
            return;

        var oldCount = output.Count;
        CollectionsMarshal.SetCount(output, oldCount + slice.Length);
        slice.CopyTo(CollectionsMarshal.AsSpan(output)[oldCount..]);
    }

    private static void AppendUtf8(List<byte> output, ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
            return;

        var byteCount = Encoding.UTF8.GetByteCount(text);
        var oldCount = output.Count;
        CollectionsMarshal.SetCount(output, oldCount + byteCount);
        Encoding.UTF8.GetBytes(text, CollectionsMarshal.AsSpan(output)[oldCount..]);
    }

    private static ReadOnlySpan<byte> TrimTrailingNull(ReadOnlySpan<byte> bytes)
        => bytes.Length > 0 && bytes[^1] == 0 ? bytes[..^1] : bytes;
}
