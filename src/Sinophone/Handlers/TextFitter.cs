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
        if (text.EndsWith(')') && text.IndexOf(" (", StringComparison.Ordinal) is > 0 and var parenIndex)
        {
            var chinese = text[..parenIndex];
            var english = text[(parenIndex + 2)..^1];
            if (english.Length > 1)
            {
                var bestLen = BinarySearchFit(
                    1,
                    english.Length - 1,
                    len => measureWidth($"{chinese} ({english[..len].TrimEnd()}…)"),
                    maxWidth);

                if (bestLen >= 3)
                    return $"{chinese} ({english[..bestLen].TrimEnd()}…)";
            }

            if (measureWidth(chinese) <= maxWidth)
                return chinese;
        }

        if (text.Length == 1)
            return text;

        var bestPlain = BinarySearchFit(
            1,
            text.Length - 1,
            len => measureWidth($"{text[..len].TrimEnd()}…"),
            maxWidth);

        return bestPlain > 0 ? $"{text[..bestPlain].TrimEnd()}…" : text[..1];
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
