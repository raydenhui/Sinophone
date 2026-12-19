using System.Text;
using Lumina.Text.Payloads;
using Sinophone.Native;

namespace Sinophone.Handlers;

internal enum ItemDescriptionSpliceResult
{
    Spliced,
    Replaced,
    AlreadyTranslated,
    FallbackReplace,
}

/// <summary>
/// Matches the game's own item description inside a live <c>AtkTextNode</c> SeString buffer and
/// splices the Chinese translation in place so game-appended lines and third-party plugin suffixes
/// (along with their formatting macros and icons) stay intact.
/// </summary>
internal static class ItemDescriptionSplicer
{
    private readonly record struct LiveRune(
        Rune Rune,
        int StartByte,
        int EndByte,
        bool PrecededByBoundary,
        bool FollowedByNewLine,
        bool IsBarrier);

    public static ItemDescriptionSpliceResult Splice(
        ReadOnlySpan<byte> liveNodeBytes,
        string? expectedSourceDescription,
        byte[] translatedDescUtf8,
        out byte[] payloadUtf8,
        out byte[] compactFallbackUtf8)
    {
        var live = TrimTrailingNull(liveNodeBytes);
        var translated = TrimTrailingNull(translatedDescUtf8);
        var hasLiveMacros = SeStringNodeText.HasSeStringMacros(live);
        var validSeString = hasLiveMacros && NativeSeString.TryValidate(live, out _);

        var liveRunes = new List<LiveRune>();
        CollectLiveRunes(live, validSeString, liveRunes);

        if (TryFindDescriptionSpan(liveRunes, expectedSourceDescription, out var matchStartByte, out var matchEndByte, out var hasVisibleTextBefore))
        {
            var effectiveStart = hasVisibleTextBefore ? matchStartByte : 0;
            var effectiveEnd = validSeString
                ? AdvancePastResetMacros(live, matchEndByte)
                : matchEndByte;

            var prefix = live[..effectiveStart];
            var suffix = live[effectiveEnd..];

            if (prefix.IsEmpty && suffix.IsEmpty)
            {
                payloadUtf8 = hasLiveMacros
                    ? SeStringNodeText.EnsureSeStringNewLines(translatedDescUtf8)
                    : translatedDescUtf8;
                compactFallbackUtf8 = SeStringCompact.CollapseNewLines(payloadUtf8);
                return ItemDescriptionSpliceResult.Replaced;
            }

            var outputHasMacros = SeStringNodeText.HasSeStringMacros(prefix)
                                  || SeStringNodeText.HasSeStringMacros(translated)
                                  || SeStringNodeText.HasSeStringMacros(suffix);
            var chinesePrepared = outputHasMacros
                ? SeStringNodeText.EnsureSeStringNewLines(translatedDescUtf8)
                : translatedDescUtf8;
            var chineseCompact = SeStringCompact.CollapseNewLines(chinesePrepared);

            payloadUtf8 = Concatenate(prefix, TrimTrailingNull(chinesePrepared), suffix);
            compactFallbackUtf8 = Concatenate(prefix, TrimTrailingNull(chineseCompact), suffix);
            return ItemDescriptionSpliceResult.Spliced;
        }

        // Guard against plugins that append lines after Sinophone has already translated the node.
        var translatedPlain = SeStringNodeText.DecodeSeStringPlainText(translated);
        if (TryFindDescriptionSpan(liveRunes, translatedPlain, out _, out _, out _))
        {
            payloadUtf8 = [];
            compactFallbackUtf8 = [];
            return ItemDescriptionSpliceResult.AlreadyTranslated;
        }

        payloadUtf8 = hasLiveMacros
            ? SeStringNodeText.EnsureSeStringNewLines(translatedDescUtf8)
            : translatedDescUtf8;
        compactFallbackUtf8 = SeStringCompact.CollapseNewLines(payloadUtf8);
        return ItemDescriptionSpliceResult.FallbackReplace;
    }

    private static void CollectLiveRunes(
        ReadOnlySpan<byte> live,
        bool validSeString,
        List<LiveRune> output)
    {
        var pos = 0;
        var precededByBoundary = true;

        while (pos < live.Length)
        {
            if (validSeString && live[pos] == 0x02)
            {
                var macroCode = (MacroCode)live[pos + 1];
                if (!NativeSeString.TryReadPackedUInt(live, pos + 2, out var len, out var bodyStart))
                    break;

                var payloadEnd = bodyStart + len + 1;
                if (payloadEnd > live.Length)
                    break;

                switch (macroCode)
                {
                    case MacroCode.NewLine:
                    case MacroCode.NonBreakingSpace:
                        precededByBoundary = true;
                        break;

                    case MacroCode.Hyphen:
                        output.Add(new LiveRune(
                            new Rune('-'),
                            StartByte: pos,
                            EndByte: payloadEnd,
                            PrecededByBoundary: precededByBoundary,
                            FollowedByNewLine: IsFollowedByNewLine(live, payloadEnd, validSeString),
                            IsBarrier: false));
                        precededByBoundary = false;
                        break;

                    case MacroCode.SoftHyphen:
                        break;

                    case MacroCode.Icon:
                    case MacroCode.Icon2:
                        output.Add(new LiveRune(
                            default,
                            StartByte: pos,
                            EndByte: payloadEnd,
                            PrecededByBoundary: precededByBoundary,
                            FollowedByNewLine: false,
                            IsBarrier: true));
                        precededByBoundary = true;
                        break;

                    default:
                        precededByBoundary = true;
                        break;
                }

                pos = payloadEnd;
                continue;
            }

            var status = Rune.DecodeFromUtf8(live[pos..], out var rune, out var consumed);
            if (consumed <= 0)
                consumed = 1;

            if (status != System.Buffers.OperationStatus.Done)
            {
                pos += consumed;
                precededByBoundary = true;
                continue;
            }

            if (rune.Value is '\r' or '\n' or '\u00A0' || Rune.IsWhiteSpace(rune))
            {
                precededByBoundary = true;
                pos += consumed;
                continue;
            }

            var endByte = pos + consumed;
            output.Add(new LiveRune(
                rune,
                StartByte: pos,
                EndByte: endByte,
                PrecededByBoundary: precededByBoundary,
                FollowedByNewLine: IsFollowedByNewLine(live, endByte, validSeString),
                IsBarrier: false));
            precededByBoundary = false;
            pos = endByte;
        }
    }

    private static bool IsFollowedByNewLine(ReadOnlySpan<byte> live, int index, bool validSeString)
    {
        if (index >= live.Length)
            return false;

        if (live[index] is (byte)'\r' or (byte)'\n')
            return true;

        return validSeString
               && index + 4 <= live.Length
               && live[index] == 0x02
               && live[index + 1] == (byte)MacroCode.NewLine
               && live[index + 2] == 0x01
               && live[index + 3] == 0x03;
    }

    private static bool TryFindDescriptionSpan(
        List<LiveRune> liveRunes,
        string? expectedText,
        out int matchStartByte,
        out int matchEndByte,
        out bool hasVisibleTextBefore)
    {
        matchStartByte = 0;
        matchEndByte = 0;
        hasVisibleTextBefore = false;

        if (string.IsNullOrWhiteSpace(expectedText) || liveRunes.Count == 0)
            return false;

        var expectedRunes = new List<Rune>(expectedText.Length);
        foreach (var rune in expectedText.EnumerateRunes())
        {
            if (rune.Value == '\u00A0' || Rune.IsWhiteSpace(rune))
                continue;

            expectedRunes.Add(rune);
        }

        if (expectedRunes.Count == 0)
            return false;

        for (var startIdx = 0; startIdx < liveRunes.Count; startIdx++)
        {
            var start = liveRunes[startIdx];
            if (start.IsBarrier || (startIdx > 0 && !start.PrecededByBoundary))
                continue;

            var li = startIdx;
            var ei = 0;
            while (li < liveRunes.Count && ei < expectedRunes.Count)
            {
                var current = liveRunes[li];
                if (current.IsBarrier)
                    break;

                if (current.Rune == expectedRunes[ei])
                {
                    li++;
                    ei++;
                    continue;
                }

                // Skip FFXIV WordWrap-inserted soft-hyphens ("-\r" or "-\n") that are absent from the sheet row.
                if (current.Rune.Value == '-' && current.FollowedByNewLine && expectedRunes[ei].Value != '-')
                {
                    li++;
                    continue;
                }

                break;
            }

            if (ei != expectedRunes.Count)
                continue;

            if (li < liveRunes.Count && !liveRunes[li].PrecededByBoundary)
                continue;

            matchStartByte = liveRunes[startIdx].StartByte;
            matchEndByte = liveRunes[li - 1].EndByte;
            hasVisibleTextBefore = startIdx > 0;
            return true;
        }

        return false;
    }

    private static int AdvancePastResetMacros(ReadOnlySpan<byte> live, int pos)
    {
        while (pos < live.Length && live[pos] == 0x02)
        {
            var macroCode = (MacroCode)live[pos + 1];
            if (!NativeSeString.TryReadPackedUInt(live, pos + 2, out var len, out var bodyStart))
                break;

            var payloadEnd = bodyStart + len + 1;
            if (payloadEnd > live.Length)
                break;

            var isReset = macroCode switch
            {
                MacroCode.ColorType or MacroCode.EdgeColorType
                    => len == 0 || (len == 1 && live[bodyStart] == 0x01),
                MacroCode.Italic or MacroCode.Color or MacroCode.EdgeColor
                    => len == 1 && live[bodyStart] == 0x01,
                _ => false,
            };

            if (!isReset)
                break;

            pos = payloadEnd;
        }

        return pos;
    }

    private static byte[] Concatenate(
        ReadOnlySpan<byte> prefix,
        ReadOnlySpan<byte> middle,
        ReadOnlySpan<byte> suffix)
    {
        var result = new byte[prefix.Length + middle.Length + suffix.Length + 1];
        var cursor = 0;
        prefix.CopyTo(result.AsSpan(cursor));
        cursor += prefix.Length;
        middle.CopyTo(result.AsSpan(cursor));
        cursor += middle.Length;
        suffix.CopyTo(result.AsSpan(cursor));
        return result;
    }

    private static ReadOnlySpan<byte> TrimTrailingNull(ReadOnlySpan<byte> bytes)
        => bytes.Length > 0 && bytes[^1] == 0 ? bytes[..^1] : bytes;
}
