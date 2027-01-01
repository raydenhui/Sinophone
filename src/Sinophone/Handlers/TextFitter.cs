namespace Sinophone.Handlers;

/// <summary>
/// Measures and truncates strings to fit fixed UI column widths, trimming English inside
/// bilingual <c>Chinese (English)</c> labels cleanly before trimming Chinese text.
/// </summary>
internal static class TextFitter
{
    public static string TruncateToFit(string text, int maxWidth, Func<string, int> measureWidth)
    {
        if (maxWidth <= 0 || string.IsNullOrEmpty(text))
            return text;

        if (measureWidth(text) <= maxWidth)
            return text;

        // If bilingual "Chinese (English)", truncate only the English copy inside parentheses first.
        if (TrySplitBilingualLabel(text, out var chinese, out var english))
        {
            var englishMinLen = FirstRuneLength(english);
            if (english.Length > englishMinLen)
            {
                var bestLen = BinarySearchFit(
                    englishMinLen,
                    english.Length - 1,
                    len =>
                    {
                        var aligned = AlignSurrogateEnd(english, len);
                        return aligned > 0 ? measureWidth($"{chinese} ({english[..aligned].TrimEnd()}…)") : int.MaxValue;
                    },
                    maxWidth);

                bestLen = AlignSurrogateEnd(english, bestLen);
                if (bestLen >= 3)
                    return $"{chinese} ({english[..bestLen].TrimEnd()}…)";
            }

            if (measureWidth(chinese) <= maxWidth)
                return chinese;
        }

        var firstLen = FirstRuneLength(text);
        if (text.Length <= firstLen)
            return text;

        var bestPlain = BinarySearchFit(
            firstLen,
            text.Length - 1,
            len =>
            {
                var aligned = AlignSurrogateEnd(text, len);
                return aligned > 0 ? measureWidth($"{text[..aligned].TrimEnd()}…") : int.MaxValue;
            },
            maxWidth);

        bestPlain = AlignSurrogateEnd(text, bestPlain);
        return bestPlain > 0 ? $"{text[..bestPlain].TrimEnd()}…" : text[..firstLen];
    }

    private static bool TrySplitBilingualLabel(string text, out string chinese, out string english)
    {
        chinese = string.Empty;
        english = string.Empty;
        if (!text.EndsWith(')'))
            return false;

        var depth = 0;
        var openIndex = -1;
        for (var i = text.Length - 1; i >= 0; i--)
        {
            if (text[i] == ')')
            {
                depth++;
            }
            else if (text[i] == '(')
            {
                depth--;
                if (depth == 0)
                {
                    openIndex = i;
                    break;
                }
            }
        }

        if (openIndex < 2 || text[openIndex - 1] != ' ')
            return false;

        var right = text[(openIndex + 1)..^1];
        if (right.Length == 0 || NativePageFallbackText.ContainsHan(right))
            return false;

        chinese = text[..(openIndex - 1)];
        english = right;
        return true;
    }

    private static int FirstRuneLength(string text)
        => text.Length >= 2 && char.IsHighSurrogate(text[0]) && char.IsLowSurrogate(text[1]) ? 2 : 1;

    private static int AlignSurrogateEnd(string text, int length)
    {
        if (length <= 0)
            return 0;

        if (length < text.Length && char.IsHighSurrogate(text[length - 1]))
            return length - 1;

        return Math.Min(length, text.Length);
    }

    private static int BinarySearchFit(int low, int high, Func<int, int> measureForLen, int maxWidth)
    {
        var best = 0;
        while (low <= high)
        {
            var mid = low + (high - low) / 2;
            if (measureForLen(mid) <= maxWidth)
            {
                best = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return best;
    }
}
