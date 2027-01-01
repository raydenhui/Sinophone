using System.Text;

namespace Sinophone.NativeUi;

/// <summary>
/// Normalizes live wrapped <c>AtkTextNode</c> text for EXD lookup keys. Collapses FFXIV
/// <c>WordWrap</c>-inserted line breaks to spaces while keeping intra-word dashes intact, and
/// offers a soft-hyphen (<c>-\r</c> / <c>-\n</c>) retry for words broken at a line boundary.
/// </summary>
internal static class WrappedTextNormalizer
{
    /// <summary>
    /// Collapses line breaks and whitespace runs to single spaces while preserving intra-word
    /// dashes (<c>-</c>, <c>─</c>, <c>—</c>, <c>–</c>) across line wraps, normalizing
    /// non-breaking spaces (<c>\u00A0</c>), and trimming surrounding whitespace.
    /// </summary>
    internal static string NormalizeKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        if (!NeedsNormalization(text))
            return text;

        var trimmed = text.Trim();
        var sb = new StringBuilder(trimmed.Length);
        var lastWasSpace = false;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < trimmed.Length && trimmed[i + 1] == '\n')
                    i++;

                // Collapse FFXIV WordWrap-inserted \r/\n breaks to a single space so wrapped nodes
                // match unwrapped EXD rows, omitting the space after an intra-word '-' or '─'.
                if (!lastWasSpace && sb.Length > 0 && !EndsWithIntraWordDash(sb))
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            if (c == '\u00A0' || char.IsWhiteSpace(c))
            {
                if (!lastWasSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            sb.Append(c);
            lastWasSpace = false;
        }

        while (sb.Length > 0 && sb[^1] == ' ')
            sb.Length--;

        return sb.ToString();
    }

    private static bool NeedsNormalization(string text)
    {
        if (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))
            return true;

        var prevSpace = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == ' ')
            {
                if (prevSpace)
                    return true;
                prevSpace = true;
                continue;
            }

            if (c is '\r' or '\n' or '\u00A0' || char.IsWhiteSpace(c))
                return true;

            prevSpace = false;
        }

        return false;
    }

    /// <summary>
    /// Produces a fallback lookup key with soft-hyphen line wraps (<c>-\r</c>, <c>-\n</c>,
    /// <c>-\r\n</c> after a non-whitespace character) removed, returning <see langword="false"/>
    /// when <paramref name="rawText"/> contains no soft-hyphen wrap.
    /// </summary>
    internal static bool TryNormalizeWithoutSoftHyphenWraps(string? rawText, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrEmpty(rawText) || !ContainsSoftHyphenBreak(rawText))
            return false;

        var sb = new StringBuilder(rawText.Length);
        for (var i = 0; i < rawText.Length; i++)
        {
            if (rawText[i] == '-'
                && i > 0
                && !char.IsWhiteSpace(rawText[i - 1])
                && i + 1 < rawText.Length
                && rawText[i + 1] is '\r' or '\n')
            {
                i++;
                if (rawText[i] == '\r' && i + 1 < rawText.Length && rawText[i + 1] == '\n')
                    i++;
                continue;
            }

            sb.Append(rawText[i]);
        }

        var candidate = NormalizeKey(sb.ToString());
        if (candidate.Length == 0)
            return false;

        normalized = candidate;
        return true;
    }

    /// <summary>
    /// Variant of <see cref="TryNormalizeWithoutSoftHyphenWraps(string?, out string)"/> that also
    /// skips returning a fallback identical to <paramref name="primaryNormalizedKey"/>.
    /// </summary>
    internal static bool TryNormalizeWithoutSoftHyphenWraps(
        string? rawText,
        string primaryNormalizedKey,
        out string normalized)
    {
        if (!TryNormalizeWithoutSoftHyphenWraps(rawText, out var candidate)
            || string.Equals(candidate, primaryNormalizedKey, StringComparison.Ordinal))
        {
            normalized = string.Empty;
            return false;
        }

        normalized = candidate;
        return true;
    }

    /// <summary>
    /// Looks up <paramref name="rawText"/> in <paramref name="map"/> using normalized wrapped-text
    /// keys and retrying with soft-hyphen line wraps stripped on a miss.
    /// </summary>
    internal static bool TryLookup<TValue>(
        IReadOnlyDictionary<string, TValue> map,
        string? rawText,
        out TValue value,
        out string matchedKey)
    {
        matchedKey = NormalizeKey(rawText);
        if (matchedKey.Length == 0)
        {
            value = default!;
            return false;
        }

        if (map.TryGetValue(matchedKey, out value!))
            return true;

        if (TryNormalizeWithoutSoftHyphenWraps(rawText, matchedKey, out var softKey)
            && map.TryGetValue(softKey, out value!))
        {
            matchedKey = softKey;
            return true;
        }

        value = default!;
        return false;
    }

    internal static bool TryLookup<TValue>(
        IReadOnlyDictionary<string, TValue> map,
        string? rawText,
        out TValue value)
        => TryLookup(map, rawText, out value, out _);

    private static bool EndsWithIntraWordDash(StringBuilder sb)
        => sb.Length >= 2
           && sb[^1] is '-' or '─' or '—' or '–'
           && sb[^2] != ' ';

    private static bool ContainsSoftHyphenBreak(string text)
    {
        for (var i = 1; i + 1 < text.Length; i++)
        {
            if (text[i] == '-' && !char.IsWhiteSpace(text[i - 1]) && text[i + 1] is '\r' or '\n')
                return true;
        }

        return false;
    }
}
