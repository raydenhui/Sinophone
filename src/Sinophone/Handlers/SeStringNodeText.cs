using System.Text;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Native;
using Sinophone.NativeUi;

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
        => RawLookupHelpers.DecodeSeStringPlainText(bytes);

    /// <summary>
    /// Encodes a plain string containing <c>\r\n</c>, <c>\r</c>, or <c>\n</c> as a null-terminated
    /// byte buffer where every line break is binary SeString <c>NewLine</c> (<c>02 10 01 03</c>).
    /// </summary>
    public static byte[] EncodeSeStringWithNewLines(string text)
        => RawLookupHelpers.EncodeSeStringWithNewLines(text);

    /// <summary>
    /// Measures the UTF-8 byte length of <paramref name="text"/> with every <c>\r\n</c>,
    /// <c>\r</c>, or <c>\n</c> counted as a 4-byte binary SeString <c>NewLine</c> macro.
    /// </summary>
    public static int MeasureTranslatedSeStringBytes(string text)
        => RawLookupHelpers.MeasureTranslatedSeStringBytes(text);

    /// <summary>
    /// Writes <paramref name="text"/> into <paramref name="destination"/>, encoding every
    /// <c>\r\n</c>, <c>\r</c>, or <c>\n</c> as binary SeString <c>NewLine</c> (<c>02 10 01 03</c>).
    /// </summary>
    public static int WriteTranslatedSeStringBytes(string text, Span<byte> destination)
        => RawLookupHelpers.WriteTranslatedSeStringBytes(text, destination);

    internal delegate bool RejectPlainTextDelegate<TState>(in TState state, string plainText)
        where TState : allows ref struct;

    internal delegate bool TryTranslateWholeSpanDelegate<TState>(
        in TState state,
        string plainText,
        bool hasDecorIcon,
        ref bool isMultiLine,
        out string displayKey,
        out string translated)
        where TState : allows ref struct;

    internal delegate bool TryTranslatePayloadDelegate<TState>(
        in TState state,
        string payloadText,
        bool hasDecorIcon,
        bool isMultiLine,
        out string replaced,
        out bool payloadHasPua)
        where TState : allows ref struct;

    internal readonly record struct SeStringTranslationOptions(
        bool AllowMultiLine = true,
        bool IgnoreTrailingWhitespaceAfterIcon = false,
        bool FallbackPerPayloadWithoutInteriorIcon = true,
        bool EncodePlainNewLinesAsMacro = true)
    {
        public static readonly SeStringTranslationOptions Default = new(
            AllowMultiLine: true,
            IgnoreTrailingWhitespaceAfterIcon: false,
            FallbackPerPayloadWithoutInteriorIcon: true,
            EncodePlainNewLinesAsMacro: true);
    }

    /// <summary>
    /// Rebuilds a null-terminated binary SeString by replacing payloads in
    /// <c>[firstTextIndex, lastTextIndex]</c> with <paramref name="translated"/> while preserving
    /// balanced outer formatting macros. Fails open (<see langword="false"/>) when any non-benign
    /// interior macro appears or when total parity across a benign formatting macro is odd.
    /// </summary>
    public static bool TryBuildWholeSeStringOutput(
        ReadOnlySeStringSpan seString,
        int firstTextIndex,
        int lastTextIndex,
        string translated,
        bool encodeNewLinesAsMacro,
        out byte[] output)
    {
        output = [];
        Dictionary<MacroCode, int>? leadingCounts = null;
        Dictionary<MacroCode, int>? interiorCounts = null;
        Dictionary<MacroCode, int>? trailingCounts = null;
        var index = 0;

        foreach (var payload in seString)
        {
            if (index < firstTextIndex)
            {
                if (payload.Type == ReadOnlySePayloadType.Macro && IsBenignFormattingMacro(payload.MacroCode))
                    IncrementCount(ref leadingCounts, payload.MacroCode);
            }
            else if (index > lastTextIndex)
            {
                if (payload.Type == ReadOnlySePayloadType.Macro && IsBenignFormattingMacro(payload.MacroCode))
                    IncrementCount(ref trailingCounts, payload.MacroCode);
            }
            else if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                switch (payload.MacroCode)
                {
                    case MacroCode.NewLine:
                    case MacroCode.Hyphen:
                    case MacroCode.NonBreakingSpace:
                    case MacroCode.SoftHyphen:
                        break;
                    default:
                        if (!IsBenignFormattingMacro(payload.MacroCode))
                            return false;
                        IncrementCount(ref interiorCounts, payload.MacroCode);
                        break;
                }
            }

            index++;
        }

        if (!TryComputeOuterFormattingBalance(leadingCounts, interiorCounts, trailingCounts, out var outerAdjustments))
            return false;

        var outputByteCount = encodeNewLinesAsMacro
            ? MeasureTranslatedSeStringBytes(translated)
            : Encoding.UTF8.GetByteCount(translated);

        Dictionary<MacroCode, int>? seenLeading = null;
        Dictionary<MacroCode, int>? skippedTrailing = null;
        index = 0;
        foreach (var payload in seString)
        {
            if ((index < firstTextIndex || index > lastTextIndex)
                && (payload.Type != ReadOnlySePayloadType.Macro
                    || ShouldKeepOuterMacro(
                        payload.MacroCode,
                        isLeading: index < firstTextIndex,
                        outerAdjustments,
                        ref seenLeading,
                        ref skippedTrailing)))
            {
                outputByteCount += payload.EnvelopeByteLength;
            }

            index++;
        }

        var buffer = new byte[outputByteCount + 1];
        var cursor = 0;
        seenLeading = null;
        skippedTrailing = null;
        index = 0;
        foreach (var payload in seString)
        {
            if (index == firstTextIndex)
            {
                cursor += encodeNewLinesAsMacro
                    ? WriteTranslatedSeStringBytes(translated, buffer.AsSpan(cursor))
                    : Encoding.UTF8.GetBytes(translated, buffer.AsSpan(cursor));
            }

            if ((index < firstTextIndex || index > lastTextIndex)
                && (payload.Type != ReadOnlySePayloadType.Macro
                    || ShouldKeepOuterMacro(
                        payload.MacroCode,
                        isLeading: index < firstTextIndex,
                        outerAdjustments,
                        ref seenLeading,
                        ref skippedTrailing)))
            {
                cursor += payload.WriteEnvelopeTo(buffer.AsSpan(cursor));
            }

            index++;
        }

        output = buffer;
        return true;
    }

    /// <summary>
    /// Shared SeString translation pipeline with plain-text fast path, mandatory
    /// <see cref="NativeSeString.TryValidate"/>, <c>Icon</c>/<c>Icon2</c> decor detection,
    /// balanced whole-span replacement, and optional per-payload fallback.
    /// </summary>
    public static bool TryTranslateWithIconFallback<TState>(
        ReadOnlySpan<byte> rawBytes,
        in TState state,
        TryTranslateWholeSpanDelegate<TState> tryTranslateWhole,
        TryTranslatePayloadDelegate<TState>? tryTranslatePayload,
        out string displayKey,
        out byte[] translatedUtf8,
        out bool isMultiLine,
        RejectPlainTextDelegate<TState>? shouldRejectPlainText = null,
        Func<string, bool, string>? fitPerPayload = null,
        SeStringTranslationOptions? options = null)
        where TState : allows ref struct
    {
        var opts = options ?? SeStringTranslationOptions.Default;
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
            if (string.IsNullOrWhiteSpace(plain))
                return false;

            isMultiLine = plain.IndexOfAny(['\r', '\n']) >= 0;
            if (!opts.AllowMultiLine && isMultiLine)
                return false;

            if (shouldRejectPlainText is not null && shouldRejectPlainText(in state, plain))
                return false;

            if (tryTranslateWhole(in state, plain, hasDecorIcon: false, ref isMultiLine, out var wholeKey, out var wholeTranslated)
                && !string.IsNullOrEmpty(wholeTranslated))
            {
                var encodeNewLines = opts.EncodePlainNewLinesAsMacro
                                     && (isMultiLine || wholeTranslated.IndexOfAny(['\r', '\n']) >= 0);
                var wholeBytes = encodeNewLines
                    ? EncodeSeStringWithNewLines(wholeTranslated)
                    : ToNullTerminatedUtf8(wholeTranslated);
                if (!wholeBytes.AsSpan(0, wholeBytes.Length - 1).SequenceEqual(rawBytes))
                {
                    displayKey = wholeKey;
                    translatedUtf8 = wholeBytes;
                    return true;
                }
            }

            if (isMultiLine && tryTranslatePayload is not null && opts.FallbackPerPayloadWithoutInteriorIcon)
            {
                if (tryTranslatePayload(in state, plain, hasDecorIcon: false, isMultiLine, out var replaced, out var payloadHasPua))
                {
                    if (!isMultiLine && fitPerPayload is not null && replaced.Length > 0)
                        replaced = fitPerPayload(replaced, payloadHasPua);

                    var fallbackBytes = opts.EncodePlainNewLinesAsMacro
                        ? EncodeSeStringWithNewLines(replaced)
                        : ToNullTerminatedUtf8(replaced);
                    if (!fallbackBytes.AsSpan(0, fallbackBytes.Length - 1).SequenceEqual(rawBytes))
                    {
                        displayKey = replaced;
                        translatedUtf8 = fallbackBytes;
                        return true;
                    }
                }
            }

            return false;
        }

        if (!NativeSeString.TryValidate(rawBytes, out _))
            return false;

        var seString = new ReadOnlySeStringSpan(rawBytes);
        var plainBuilder = new StringBuilder(rawBytes.Length);
        var hasDecorIcon = false;
        var hasNewLineMacro = false;
        var hasInteriorIcon = false;
        var seenIconAfterText = false;
        var firstTextIndex = -1;
        var lastTextIndex = -1;
        var payloadCount = 0;

        foreach (var payload in seString)
        {
            var currentIndex = payloadCount++;
            if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                switch (payload.MacroCode)
                {
                    case MacroCode.NewLine:
                        if (!opts.AllowMultiLine)
                            return false;
                        plainBuilder.Append('\n');
                        hasNewLineMacro = true;
                        isMultiLine = true;
                        break;
                    case MacroCode.Hyphen:
                        plainBuilder.Append('-');
                        break;
                    case MacroCode.NonBreakingSpace:
                        plainBuilder.Append(' ');
                        break;
                    case MacroCode.SoftHyphen:
                        break;
                    case MacroCode.Icon:
                    case MacroCode.Icon2:
                        hasDecorIcon = true;
                        if (firstTextIndex >= 0)
                            seenIconAfterText = true;
                        break;
                }

                continue;
            }

            if (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
            {
                var segment = Encoding.UTF8.GetString(payload.Body);
                if (segment.IndexOfAny(['\r', '\n']) >= 0)
                {
                    if (!opts.AllowMultiLine)
                        return false;
                    isMultiLine = true;
                }

                if (segment.Contains('\u00A0'))
                    segment = segment.Replace('\u00A0', ' ');

                if (opts.IgnoreTrailingWhitespaceAfterIcon
                    && seenIconAfterText
                    && string.IsNullOrWhiteSpace(segment))
                {
                    continue;
                }

                if (firstTextIndex < 0)
                    firstTextIndex = currentIndex;
                else if (seenIconAfterText)
                    hasInteriorIcon = true;

                lastTextIndex = currentIndex;
                plainBuilder.Append(segment);
            }
        }

        if (firstTextIndex < 0)
            return false;

        var plainText = plainBuilder.ToString();
        if (string.IsNullOrWhiteSpace(plainText))
            return false;

        if (shouldRejectPlainText is not null && shouldRejectPlainText(in state, plainText))
            return false;

        if (!hasInteriorIcon
            && tryTranslateWhole(in state, plainText, hasDecorIcon, ref isMultiLine, out var seWholeKey, out var seWholeTranslated)
            && !string.IsNullOrEmpty(seWholeTranslated))
        {
            var encodeNewLines = opts.EncodePlainNewLinesAsMacro
                                 && (hasNewLineMacro || isMultiLine || seWholeTranslated.IndexOfAny(['\r', '\n']) >= 0);
            if (TryBuildWholeSeStringOutput(seString, firstTextIndex, lastTextIndex, seWholeTranslated, encodeNewLines, out var wholeBytes)
                && !wholeBytes.AsSpan(0, wholeBytes.Length - 1).SequenceEqual(rawBytes))
            {
                displayKey = seWholeKey;
                translatedUtf8 = wholeBytes;
                return true;
            }
        }

        if (tryTranslatePayload is null || (!hasInteriorIcon && !opts.FallbackPerPayloadWithoutInteriorIcon))
            return false;

        string?[]? replacements = null;
        var anyTranslated = false;
        var anyPua = false;
        var firstTranslatedKey = string.Empty;
        var index = 0;

        foreach (var payload in seString)
        {
            var currentIndex = index++;
            if (payload.Type != ReadOnlySePayloadType.Text || payload.Body.IsEmpty)
                continue;

            var text = Encoding.UTF8.GetString(payload.Body);
            if (tryTranslatePayload(in state, text, hasDecorIcon, isMultiLine, out var replaced, out var payloadHasPua))
            {
                replacements ??= new string?[payloadCount];
                replacements[currentIndex] = replaced;
                anyTranslated = true;
                if (payloadHasPua)
                    anyPua = true;
                if (firstTranslatedKey.Length == 0)
                    firstTranslatedKey = replaced;
            }
        }

        if (!anyTranslated || replacements is null)
            return false;

        var decorPresent = hasDecorIcon || anyPua;
        if (!isMultiLine && fitPerPayload is not null)
        {
            for (var i = 0; i < replacements.Length; i++)
            {
                if (replacements[i] is { Length: > 0 } singleLine)
                    replacements[i] = fitPerPayload(singleLine, decorPresent);
            }
        }

        var outputByteCount = 0;
        index = 0;
        foreach (var payload in seString)
        {
            outputByteCount += replacements[index] is { } rep
                ? (opts.EncodePlainNewLinesAsMacro ? MeasureTranslatedSeStringBytes(rep) : Encoding.UTF8.GetByteCount(rep))
                : payload.EnvelopeByteLength;
            index++;
        }

        var output = new byte[outputByteCount + 1];
        var cursor = 0;
        index = 0;
        foreach (var payload in seString)
        {
            if (replacements[index] is { } rep)
            {
                cursor += opts.EncodePlainNewLinesAsMacro
                    ? WriteTranslatedSeStringBytes(rep, output.AsSpan(cursor))
                    : Encoding.UTF8.GetBytes(rep, output.AsSpan(cursor));
            }
            else
            {
                cursor += payload.WriteEnvelopeTo(output.AsSpan(cursor));
            }

            index++;
        }

        if (output.AsSpan(0, cursor).SequenceEqual(rawBytes))
            return false;

        displayKey = firstTranslatedKey;
        translatedUtf8 = output;
        return true;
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
            translatedUtf8 = EncodeSeStringWithNewLines(fitted);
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

        if (!TryComputeOuterFormattingBalance(leadingCounts, interiorCounts, trailingCounts, out var outerAdjustments))
            return false;

        var combinedPlain = textBuilder.ToString();
        if (!tryTranslatePlain(in state, combinedPlain, out var translatedText, out var combinedMultiLine))
            return false;

        isMultiLine = nodeIsMultiLine || combinedMultiLine;
        var fittedText = !isMultiLine && fitPlainText is not null ? fitPlainText(translatedText) : translatedText;

        var totalBytes = MeasureTranslatedSeStringBytes(fittedText);
        Dictionary<MacroCode, int>? seenLeading = null;
        Dictionary<MacroCode, int>? skippedTrailing = null;
        idx = 0;
        foreach (var payload in seString)
        {
            if ((idx < firstTextIndex || idx > lastTextIndex)
                && payload.Type == ReadOnlySePayloadType.Macro
                && ShouldKeepOuterMacro(
                    payload.MacroCode,
                    isLeading: idx < firstTextIndex,
                    outerAdjustments,
                    ref seenLeading,
                    ref skippedTrailing))
            {
                totalBytes += payload.EnvelopeByteLength;
            }

            idx++;
        }

        var output = new byte[totalBytes + 1];
        var cursor = 0;
        var wroteText = false;
        seenLeading = null;
        skippedTrailing = null;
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
                && ShouldKeepOuterMacro(
                    payload.MacroCode,
                    isLeading: idx < firstTextIndex,
                    outerAdjustments,
                    ref seenLeading,
                    ref skippedTrailing))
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

    private static bool TryComputeOuterFormattingBalance(
        Dictionary<MacroCode, int>? leadingCounts,
        Dictionary<MacroCode, int>? interiorCounts,
        Dictionary<MacroCode, int>? trailingCounts,
        out Dictionary<MacroCode, (int KeepLeading, int SkipTrailing)>? adjustments)
    {
        adjustments = null;
        if (interiorCounts is null)
            return true;

        foreach (var (code, interiorCount) in interiorCounts)
        {
            if ((interiorCount & 1) == 0)
                continue;

            var leadCount = leadingCounts is not null ? leadingCounts.GetValueOrDefault(code) : 0;
            var trailCount = trailingCounts is not null ? trailingCounts.GetValueOrDefault(code) : 0;
            if (((leadCount + interiorCount + trailCount) & 1) != 0)
                return false;

            var keep = Math.Min(leadCount, trailCount);
            (adjustments ??= [])[code] = (keep, trailCount - keep);
        }

        return true;
    }

    private static bool ShouldKeepOuterMacro(
        MacroCode code,
        bool isLeading,
        Dictionary<MacroCode, (int KeepLeading, int SkipTrailing)>? adjustments,
        ref Dictionary<MacroCode, int>? seenLeading,
        ref Dictionary<MacroCode, int>? skippedTrailing)
    {
        if (adjustments is null || !adjustments.TryGetValue(code, out var adj))
            return true;

        if (isLeading)
        {
            var seen = seenLeading is not null ? seenLeading.GetValueOrDefault(code) : 0;
            if (seen < adj.KeepLeading)
            {
                (seenLeading ??= [])[code] = seen + 1;
                return true;
            }

            return false;
        }

        var skipped = skippedTrailing is not null ? skippedTrailing.GetValueOrDefault(code) : 0;
        if (skipped < adj.SkipTrailing)
        {
            (skippedTrailing ??= [])[code] = skipped + 1;
            return false;
        }

        return true;
    }
}
