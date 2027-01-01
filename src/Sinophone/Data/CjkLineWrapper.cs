namespace Sinophone.Data;

/// <summary>
/// Wraps Chinese text into lines that fit a width, with the punctuation rules the game's own
/// wrapping does not apply.
/// </summary>
/// <remarks>
/// The Chinese data is already broken for the Chinese client's text box. The English client's box
/// is a little narrower with the CJK font, so the game breaks the line again at the last character
/// and a closing mark such as the full stop starts the next line. Wrapping the line before the game
/// does keeps each line inside the box, and the rules keep a closing mark off a line start and an
/// opening mark off a line end.
/// </remarks>
internal static class CjkLineWrapper
{
    /// <summary>Marks that must not start a line.</summary>
    private const string NoLineStart = "。，、．；：？！）］｝」』】〉》”’…—～・.,!?;:)]}";

    /// <summary>Marks that must not end a line.</summary>
    private const string NoLineEnd = "（［｛「『【〈《“‘";

    /// <summary>
    /// Wraps <paramref name="text"/> so no line is wider than <paramref name="maxWidth"/>.
    /// Existing line breaks are kept as paragraph breaks.
    /// </summary>
    /// <param name="text">Text to wrap.</param>
    /// <param name="maxWidth">Widest line allowed, in pixels. Zero or less returns the text as is.</param>
    /// <param name="measureWidth">Measures one candidate line, in pixels.</param>
    public static string Wrap(string? text, int maxWidth, Func<string, int> measureWidth)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 0)
            return text ?? string.Empty;

        var paragraphs = text.Split('\n');
        var builder = new System.Text.StringBuilder(text.Length + paragraphs.Length);

        for (var index = 0; index < paragraphs.Length; index++)
        {
            if (index > 0)
                builder.Append('\n');

            WrapParagraph(builder, paragraphs[index], maxWidth, measureWidth);
        }

        return builder.ToString();
    }

    private static void WrapParagraph(
        System.Text.StringBuilder builder,
        string paragraph,
        int maxWidth,
        Func<string, int> measureWidth)
    {
        var lines = new List<string>(4);
        var start = 0;
        var paragraphWidth = -1;
        var lastLineWidth = 0;

        while (start < paragraph.Length)
        {
            var remaining = paragraph[start..];
            var remainingWidth = measureWidth(remaining);
            if (start == 0)
                paragraphWidth = remainingWidth;

            if (remainingWidth <= maxWidth)
            {
                lines.Add(remaining);
                lastLineWidth = remainingWidth;
                break;
            }

            var fit = LongestFittingPrefix(remaining, maxWidth, measureWidth);
            fit = KeepMarksWithTheirCharacter(remaining, fit);

            lines.Add(remaining[..fit]);
            start += fit;
        }

        var knownCombinedWidth = lines.Count == 2 ? paragraphWidth : -1;
        BalanceLastLines(lines, maxWidth, lastLineWidth, knownCombinedWidth, measureWidth);

        for (var index = 0; index < lines.Count; index++)
        {
            if (index > 0)
                builder.Append('\n');

            builder.Append(lines[index]);
        }
    }

    private static int NextCharBoundary(string text, int index)
        => index + 1 < text.Length && char.IsSurrogatePair(text, index) ? index + 2 : index + 1;

    private static int PrevCharBoundary(string text, int index)
        => index >= 2 && char.IsSurrogatePair(text, index - 2) ? index - 2 : index - 1;

    private static bool IsValidBalanceCut(string text, int cut)
        => cut > 0
           && cut < text.Length
           && !char.IsLowSurrogate(text[cut])
           && !NoLineStart.Contains(text[cut])
           && !NoLineEnd.Contains(text[cut - 1]);

    /// <summary>
    /// Longest prefix of <paramref name="text"/> that fits. Binary search keeps the number of
    /// game measurements small: a line of 50 characters costs about six.
    /// </summary>
    private static int LongestFittingPrefix(string text, int maxWidth, Func<string, int> measureWidth)
    {
        var minFit = NextCharBoundary(text, 0);
        if (minFit >= text.Length)
            return text.Length;

        var low = minFit;
        var high = PrevCharBoundary(text, text.Length);
        var fit = minFit;

        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (char.IsLowSurrogate(text[middle]))
            {
                if (middle - 1 >= low)
                    middle--;
                else if (middle + 1 <= high)
                    middle++;
                else
                    break;
            }

            if (measureWidth(text[..middle]) <= maxWidth)
            {
                fit = middle;
                low = NextCharBoundary(text, middle);
            }
            else
            {
                high = PrevCharBoundary(text, middle);
            }
        }

        return fit;
    }

    /// <summary>
    /// Moves a break so no line starts with a closing mark and none ends with an opening mark.
    /// The break moves over the whole run of marks, because "」。", "……" and "」！" are as bad as
    /// a lone full stop.
    /// </summary>
    private static int KeepMarksWithTheirCharacter(string text, int fit)
    {
        var minFit = NextCharBoundary(text, 0);
        // Pull the break backward so no line starts with a closing mark, splits a surrogate pair,
        // or ends with an opening mark (keeping opening marks on the next line without exceeding maxWidth).
        while (fit > minFit
               && (char.IsLowSurrogate(text[fit])
                   || (fit < text.Length && NoLineStart.Contains(text[fit]))
                   || NoLineEnd.Contains(text[fit - 1])))
        {
            fit = PrevCharBoundary(text, fit);
        }

        return Math.Clamp(fit, minFit, text.Length);
    }

    /// <summary>
    /// Re-splits the last two lines when the last one is much shorter than the width. A line that
    /// keeps one character and its mark looks like a mistake, so the two lines are split near
    /// their middle instead, as long as both still fit.
    /// </summary>
    private static void BalanceLastLines(
        List<string> lines,
        int maxWidth,
        int lastLineWidth,
        int knownCombinedWidth,
        Func<string, int> measureWidth)
    {
        if (lines.Count < 2)
            return;

        // A last line at a quarter of the width or more reads as intentional.
        if (lastLineWidth * 4 >= maxWidth)
            return;

        var combined = lines[^2] + lines[^1];
        var minCut = NextCharBoundary(combined, 0);
        var maxCut = PrevCharBoundary(combined, combined.Length);
        if (minCut > maxCut)
            return;

        var totalWidth = knownCombinedWidth >= 0 ? knownCombinedWidth : measureWidth(combined);
        var low = minCut;
        var high = maxCut;
        var crossover = maxCut + 1;
        var crossoverFirst = -1;
        var cachedCut = -1;
        var cachedFirst = -1;

        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (char.IsLowSurrogate(combined[middle]))
            {
                if (middle - 1 >= low)
                    middle--;
                else if (middle + 1 <= high)
                    middle++;
                else
                    break;
            }

            var first = measureWidth(combined[..middle]);
            if (first * 2 >= totalWidth)
            {
                crossover = middle;
                crossoverFirst = first;
                high = PrevCharBoundary(combined, middle);
            }
            else
            {
                cachedCut = middle;
                cachedFirst = first;
                low = NextCharBoundary(combined, middle);
            }
        }

        var rightCut = -1;
        for (var cut = crossover; cut <= maxCut; cut = NextCharBoundary(combined, cut))
        {
            if (IsValidBalanceCut(combined, cut))
            {
                rightCut = cut;
                break;
            }
        }

        var leftStart = crossover <= maxCut ? PrevCharBoundary(combined, crossover) : maxCut;
        var leftCut = -1;
        for (var cut = leftStart; cut >= minCut; cut = PrevCharBoundary(combined, cut))
        {
            if (IsValidBalanceCut(combined, cut))
            {
                leftCut = cut;
                break;
            }
        }

        var best = 0;
        var bestDifference = int.MaxValue;

        if (rightCut > 0)
        {
            var first = rightCut == crossover ? crossoverFirst : measureWidth(combined[..rightCut]);
            if (first <= maxWidth)
            {
                var second = measureWidth(combined[rightCut..]);
                if (second <= maxWidth)
                {
                    best = rightCut;
                    bestDifference = Math.Abs(first - second);
                }
            }
        }

        if (bestDifference != 0 && leftCut > 0)
        {
            var first = leftCut == cachedCut ? cachedFirst : measureWidth(combined[..leftCut]);
            if (first <= maxWidth)
            {
                var second = measureWidth(combined[leftCut..]);
                if (second <= maxWidth)
                {
                    var difference = Math.Abs(first - second);
                    if (difference <= bestDifference)
                    {
                        best = leftCut;
                        bestDifference = difference;
                    }
                }
            }
        }

        if (best == 0)
            return;

        lines[^2] = combined[..best];
        lines[^1] = combined[best..];
    }
}
