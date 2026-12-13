using Sinophone.Display;

namespace Sinophone.Handlers;

/// <summary>
/// Detects when a line shown in <see cref="DisplayMode.NativePage"/> mode still holds
/// untranslated client text (including mixed lines where a paged sheet substituted a Han name),
/// so handlers can fall back to <see cref="TranslationStore"/> without touching already
/// translated Chinese lines.
/// </summary>
internal static class NativePageFallbackText
{
    /// <summary>
    /// Returns true when <paramref name="text"/> looks untranslated and should fall back to store
    /// lookup in native-page mode.
    /// </summary>
    public static bool NeedsFallback(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (KanaText.HasKana(text))
            return true;

        if (!ContainsHan(text))
            return ContainsLetter(text);

        return ContainsUntranslatedNonCjkProse(text.AsSpan());
    }

    /// <summary>Returns true when <paramref name="text"/> contains at least one CJK Han rune.</summary>
    public static bool ContainsHan(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsHan(rune))
                return true;
        }

        return false;
    }

    private static bool ContainsLetter(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsLetter(rune))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Checks mixed Han + non-CJK text for untranslated Latin/European prose while ignoring
    /// bilingual parenthesized annotations (<c>中文 (English)</c>), uppercase acronyms
    /// (<c>MGP</c>, <c>HQ</c>, <c>FFXIV</c>), camelCase tokens (<c>PvP</c>, <c>iLv</c>),
    /// short technical abbreviations (<c>Lv</c>, <c>Gil</c>), and English proper names embedded
    /// inside Chinese sentences.
    /// </summary>
    private static bool ContainsUntranslatedNonCjkProse(ReadOnlySpan<char> span)
    {
        var hasCjkSentencePunctuation = false;
        var hasAsciiSentencePunctuation = false;
        var hasTitleCaseProseWord = false;
        var firstLetterSeen = false;
        var firstLetterIsNonCjk = false;
        var lastLetterIsNonCjk = false;
        var lastNonWhitespaceIsAsciiSentencePunct = false;
        var prevAllowsBilingualParen = false;

        var i = 0;
        while (i < span.Length)
        {
            Rune.DecodeFromUtf16(span[i..], out var rune, out var len);
            if (len <= 0)
                len = 1;

            // Paged bilingual entity names append " (English)" after the Chinese name; skip
            // those annotations so a Chinese line mentioning a bilingual place or item stays quiet.
            if (prevAllowsBilingualParen
                && (rune.Value == '(' || rune.Value == '（')
                && TryFindBilingualParenEnd(span, i, out var afterParen))
            {
                i = afterParen;
                prevAllowsBilingualParen = false;
                continue;
            }

            if (Rune.IsLetter(rune) && !IsHan(rune))
            {
                prevAllowsBilingualParen = false;
                lastNonWhitespaceIsAsciiSentencePunct = false;

                var wordStart = i;
                var runeCount = 0;
                var upperCount = 0;
                var lowerCount = 0;
                var hasInternalUpper = false;
                var hasApostrophe = false;

                while (i < span.Length)
                {
                    Rune.DecodeFromUtf16(span[i..], out var wr, out var wlen);
                    if (wlen <= 0)
                        wlen = 1;

                    if (!Rune.IsLetter(wr) || IsHan(wr))
                    {
                        if ((wr.Value == '\'' || wr.Value == '\u2019')
                            && i + wlen < span.Length
                            && IsNonHanLetterAt(span, i + wlen))
                        {
                            hasApostrophe = true;
                            i += wlen;
                            continue;
                        }

                        break;
                    }

                    if (Rune.IsUpper(wr))
                    {
                        if (runeCount > 0)
                            hasInternalUpper = true;

                        upperCount++;
                    }
                    else if (Rune.IsLower(wr))
                    {
                        lowerCount++;
                    }

                    runeCount++;
                    i += wlen;
                }

                var word = span[wordStart..i];
                if (IsIgnoredToken(word, runeCount, upperCount, lowerCount, hasInternalUpper, hasApostrophe))
                    continue;

                if (!firstLetterSeen)
                {
                    firstLetterSeen = true;
                    firstLetterIsNonCjk = true;
                }

                lastLetterIsNonCjk = true;

                // Any non-technical all-lowercase word (for example "received", "from", "to")
                // marks untranslated European prose: player and world names are capitalized.
                if (upperCount == 0)
                    return true;

                hasTitleCaseProseWord = true;
                continue;
            }

            if (IsHan(rune))
            {
                if (!firstLetterSeen)
                {
                    firstLetterSeen = true;
                    firstLetterIsNonCjk = false;
                }

                lastLetterIsNonCjk = false;
                prevAllowsBilingualParen = true;
                lastNonWhitespaceIsAsciiSentencePunct = false;
            }
            else if (!Rune.IsWhiteSpace(rune))
            {
                if (IsCjkSentencePunctuation(rune))
                    hasCjkSentencePunctuation = true;

                if (IsAsciiSentencePunctuation(span, i, len, rune))
                    hasAsciiSentencePunctuation = true;

                lastNonWhitespaceIsAsciiSentencePunct = rune.Value is '.' or '?' or '!';
                prevAllowsBilingualParen = rune.Value is '」' or '』' or '】' or '》' or '〉';
            }

            i += len;
        }

        if (!hasTitleCaseProseWord)
            return false;

        if (!hasCjkSentencePunctuation
            && (firstLetterIsNonCjk || lastLetterIsNonCjk || hasAsciiSentencePunctuation))
        {
            return true;
        }

        return firstLetterIsNonCjk && lastNonWhitespaceIsAsciiSentencePunct;
    }

    private static bool IsIgnoredToken(
        ReadOnlySpan<char> word,
        int runeCount,
        int upperCount,
        int lowerCount,
        bool hasInternalUpper,
        bool hasApostrophe)
    {
        if (lowerCount == 0 || hasInternalUpper || runeCount <= 1)
            return true;

        if (!hasApostrophe && runeCount == 2 && upperCount == 1)
            return true;

        return word.Length <= 3 && IsTechnicalToken(word);
    }

    private static bool IsTechnicalToken(ReadOnlySpan<char> word)
        => word.Equals("gil", StringComparison.OrdinalIgnoreCase)
           || word.Equals("exp", StringComparison.OrdinalIgnoreCase)
           || word.Equals("ver", StringComparison.OrdinalIgnoreCase)
           || word.Equals("lvl", StringComparison.OrdinalIgnoreCase)
           || word.Equals("fps", StringComparison.OrdinalIgnoreCase)
           || word.Equals("sec", StringComparison.OrdinalIgnoreCase)
           || word.Equals("ms", StringComparison.OrdinalIgnoreCase)
           || word.Equals("px", StringComparison.OrdinalIgnoreCase)
           || word.Equals("kb", StringComparison.OrdinalIgnoreCase)
           || word.Equals("mb", StringComparison.OrdinalIgnoreCase)
           || word.Equals("gb", StringComparison.OrdinalIgnoreCase)
           || word.Equals("hz", StringComparison.OrdinalIgnoreCase)
           || word.Equals("vs", StringComparison.OrdinalIgnoreCase)
           || word.Equals("max", StringComparison.OrdinalIgnoreCase)
           || word.Equals("min", StringComparison.OrdinalIgnoreCase);

    private static bool TryFindBilingualParenEnd(ReadOnlySpan<char> span, int openIndex, out int afterClose)
    {
        afterClose = openIndex;
        var opener = span[openIndex];
        var closer = opener == '(' ? ')' : '）';
        var depth = 0;
        var hasInnerChar = false;

        var i = openIndex;
        while (i < span.Length)
        {
            Rune.DecodeFromUtf16(span[i..], out var rune, out var len);
            if (len <= 0)
                len = 1;

            if (rune.Value == opener)
            {
                depth++;
            }
            else if (rune.Value == closer)
            {
                depth--;
                if (depth == 0)
                {
                    afterClose = i + len;
                    return hasInnerChar;
                }
            }
            else
            {
                if (IsHan(rune))
                    return false;

                if (!Rune.IsWhiteSpace(rune))
                    hasInnerChar = true;
            }

            i += len;
        }

        return false;
    }

    private static bool IsNonHanLetterAt(ReadOnlySpan<char> span, int index)
    {
        Rune.DecodeFromUtf16(span[index..], out var rune, out _);
        return Rune.IsLetter(rune) && !IsHan(rune);
    }

    private static bool IsHan(Rune rune)
        => rune.Value is >= 0x3400 and <= 0x4DBF
            or >= 0x4E00 and <= 0x9FFF
            or >= 0xF900 and <= 0xFAFF
            or >= 0x20000 and <= 0x2FA1F;

    private static bool IsCjkSentencePunctuation(Rune rune)
        => rune.Value is '，' or '。' or '！' or '？' or '、' or '；';

    private static bool IsAsciiSentencePunctuation(ReadOnlySpan<char> span, int index, int len, Rune rune)
    {
        if (rune.Value == '.')
        {
            var next = index + len;
            return next >= span.Length || span[next] is not (>= '0' and <= '9');
        }

        return rune.Value is '?' or '!' or ',' or ';' or ':';
    }
}
