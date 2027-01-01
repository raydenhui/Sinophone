using System.Text;
using Lumina.Text.Payloads;

namespace Sinophone.Data;

/// <summary>
/// Builds a match template from a script's raw SeString value. The game fills
/// dynamic spans such as the player name and Grand Company rank when it draws the
/// line; the dump keeps only the macros. A wildcard is placed only where the game
/// data says a span is dynamic, so the rest of the line still has to match exactly.
/// </summary>
public static partial class ScriptTextTemplate
{
    /// <summary>Private-use marker that cannot occur in normal dialogue.</summary>
    internal const char Wildcard = '\uE000';

    internal const string WildcardString = "\uE000";

    /// <summary>
    /// The least fixed text a template with a wildcard may keep and still say which line it
    /// belongs to. A value that sits entirely inside one conditional becomes a single wildcard,
    /// and that matches every line, so it proves nothing.
    /// </summary>
    internal const int MinIdentifyingLiteral = 4;
    internal const int MinUnanchoredIdentifyingLiteral = 8;

    [GeneratedRegex(@"\s+([.,!?;:])", RegexOptions.CultureInvariant)]
    private static partial Regex SpaceBeforePunctuation();

    [GeneratedRegex(@"^\(-[^)]*-\)", RegexOptions.CultureInvariant)]
    private static partial Regex SpeakerPrefix();

    [GeneratedRegex(@"\bPlayer(?:\s+Player)?\b", RegexOptions.CultureInvariant)]
    private static partial Regex PlayerPlaceholder();

    [GeneratedRegex(@"\bUNKNOWN\b", RegexOptions.CultureInvariant)]
    private static partial Regex UnknownPlaceholder();

    [GeneratedRegex(@"(\bUNKNOWN\b[”""']?)[?!.]", RegexOptions.CultureInvariant)]
    private static partial Regex LooseUnknownPlaceholder();

    [GeneratedRegex(@"\s{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRun();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex AnySpaceRun();

    public static string Build(ReadOnlySeStringSpan span)
    {
        var builder = new StringBuilder();
        AppendSpan(span, builder, depth: 0);

        // Reuse the same whitespace and invisible-character rules as a lookup key.
        var template = MacroNormalizer.NormalizeKey(builder.ToString());

        // Dynamic macros often leave a space before the punctuation that follows
        // them ("Greetings,󠀠 ."), while the game draws the name without that space.
        template = SpaceBeforePunctuation().Replace(template, "$1");

        // The script dump prefixes some lines with a speaker hint such as
        // "(-Voidsent Children-)". The game draws that name in the speaker node,
        // not in the dialogue text, so it must not be part of the template.
        template = SpeakerPrefix().Replace(template, string.Empty);

        // The dumps use "Player" or "Player Player" where the game inserts the
        // real character name. Treat the placeholder as one dynamic span.
        return PlayerPlaceholder().Replace(template, WildcardString);
    }

    private static void AppendSpan(ReadOnlySeStringSpan span, StringBuilder builder, int depth)
    {
        if (depth > 8)
            return;

        foreach (var payload in span)
        {
            if (payload.Type == ReadOnlySePayloadType.Text)
            {
                builder.Append(Encoding.UTF8.GetString(payload.Body));
                continue;
            }

            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            switch (payload.MacroCode)
            {
                case MacroCode.Ruby:
                    if (payload.TryGetExpression(out var baseText, out _)
                        && baseText.TryGetString(out var baseSpan))
                    {
                        AppendSpan(baseSpan, builder, depth + 1);
                    }
                    break;

                // Dynamic conditionals, player names, runtime values, and sheet lookups can change
                // between players or calls and must be allowed to become arbitrary text.
                case MacroCode.If:
                case MacroCode.Switch:
                case MacroCode.SwitchPlatform:
                case MacroCode.PcName:
                case MacroCode.IfPcName:
                case MacroCode.IfPcGender:
                case MacroCode.IfSelf:
                case MacroCode.Sheet:
                case MacroCode.SheetSub:
                case MacroCode.Split:
                case MacroCode.String:
                case MacroCode.Head:
                case MacroCode.HeadAll:
                case MacroCode.Caps:
                case MacroCode.Lower:
                case MacroCode.LowerHead:
                case MacroCode.Num:
                case MacroCode.Hex:
                case MacroCode.Kilo:
                case MacroCode.Byte:
                case MacroCode.Sec:
                case MacroCode.Time:
                case MacroCode.Float:
                case MacroCode.Fixed:
                case MacroCode.Digit:
                case MacroCode.Ordinal:
                case MacroCode.EnNoun:
                case MacroCode.JaNoun:
                case MacroCode.DeNoun:
                case MacroCode.FrNoun:
                case MacroCode.ChNoun:
                    builder.Append(Wildcard);
                    break;

                case MacroCode.NewLine:
                case MacroCode.NonBreakingSpace:
                    builder.Append(' ');
                    break;

                case MacroCode.Hyphen:
                    builder.Append('-');
                    break;

                // Formatting macros do not add text. MacroNormalizer drops the rest
                // of these when it normalizes the template.
            }
        }
    }

    /// <summary>
    /// Builds a template from a plain English sheet string. The Addon sheet uses
    /// the literal word UNKNOWN where the game fills in a value at runtime.
    /// </summary>
    public static string BuildFromPlainText(string text)
    {
        var template = MacroNormalizer.NormalizeKey(text);
        return UnknownPlaceholder().Replace(template, WildcardString);
    }

    /// <summary>
    /// Like <see cref="BuildFromPlainText" />, but lets the wildcard absorb a
    /// following question mark, exclamation mark, or period. A quest name can end
    /// with that punctuation, so the live text has it inside the quotes while the
    /// sheet has it after the UNKNOWN placeholder.
    /// </summary>
    public static string BuildLooseFromPlainText(string text)
    {
        var template = MacroNormalizer.NormalizeKey(text);
        template = LooseUnknownPlaceholder().Replace(template, "$1");
        return UnknownPlaceholder().Replace(template, WildcardString);
    }

    /// <summary>
    /// Builds a template where runs of two or more spaces are wildcards. The
    /// English script dump uses that gap where a runtime value such as an item
    /// name is inserted.
    /// </summary>
    public static string BuildBlankGapTemplate(string text)
    {
        var withWildcards = MultiSpaceRun().Replace(text, WildcardString);
        return MacroNormalizer.NormalizeKey(withWildcards);
    }

    /// <summary>
    /// Number of non-wildcard characters in a template. A template with no literal
    /// text would match every string, so Addon indexing skips those.
    /// </summary>
    public static int LiteralLength(string template)
    {
        var count = 0;
        for (var i = 0; i < template.Length; i++)
        {
            if (template[i] != Wildcard)
                count++;
        }

        return count;
    }

    /// <summary>
    /// Counts only non-wildcard alphanumeric characters in <paramref name="template"/> so spaces
    /// and trailing punctuation cannot inflate a weak connective like <c>"\uE000 and \uE000."</c>.
    /// </summary>
    internal static int IdentifyingLiteralLength(string template)
    {
        var count = 0;
        for (var i = 0; i < template.Length; i++)
        {
            var c = template[i];
            if (c != Wildcard && char.IsLetterOrDigit(c))
                count++;
        }

        return count;
    }

    /// <summary>
    /// True when the template holds enough fixed text to identify the line. A template with no
    /// wildcard is an exact comparison, so any length counts. A template whose whole value sits in
    /// one conditional, such as the retainer bell's "My lady." line, matches every other line and
    /// must not be used to accept a script key. Unanchored templates that both start and end (modulo
    /// trailing punctuation) with a wildcard require <see cref="MinUnanchoredIdentifyingLiteral"/>
    /// alphanumeric characters so short connectives like <c>"\uE000 and \uE000."</c> never match
    /// unrelated multi-clause sentences.
    /// </summary>
    public static bool CanIdentify(string template)
    {
        if (template.IndexOf(Wildcard) < 0)
            return true;

        var letters = IdentifyingLiteralLength(template);
        if (letters < MinIdentifyingLiteral)
            return false;

        if (template[0] == Wildcard)
        {
            var lastWildcard = template.LastIndexOf(Wildcard);
            var hasTrailingLetterOrDigit = false;
            for (var i = lastWildcard + 1; i < template.Length; i++)
            {
                if (char.IsLetterOrDigit(template[i]))
                {
                    hasTrailingLetterOrDigit = true;
                    break;
                }
            }

            if (!hasTrailingLetterOrDigit)
                return letters >= MinUnanchoredIdentifyingLiteral;
        }

        return true;
    }

    /// <summary>
    /// Builds a template where each whitespace run is a wildcard. Addon rows with
    /// blank placeholders lose the dynamic words, leaving only their spaces.
    /// </summary>
    public static string BuildWordGapTemplate(string text)
    {
        var withWildcards = AnySpaceRun().Replace(text, WildcardString);
        return MacroNormalizer.NormalizeKey(withWildcards);
    }

    /// <summary>
    /// Matches and returns the text captured by each wildcard, in order.
    /// </summary>
    public static bool TryMatch(string template, string textKey, out string[] captures)
    {
        captures = [];

        if (template.Length == 0 || textKey.Length == 0)
            return template.Length == textKey.Length;

        var parts = template.Split(Wildcard);
        return TryMatchParts(parts, textKey, out captures);
    }

    /// <summary>
    /// Matches pre-split template segments against <paramref name="textKey"/> without allocating
    /// a segment array on every check. Returns false with zero allocations when the prefix or
    /// suffix does not match.
    /// </summary>
    internal static bool TryMatchParts(string[] parts, string textKey, out string[] captures)
    {
        captures = [];

        if (parts.Length == 0 || textKey.Length == 0)
            return parts.Length == 0 && textKey.Length == 0;

        if (parts.Length == 1)
            return string.Equals(parts[0], textKey, StringComparison.Ordinal);

        var first = parts[0];
        var last = parts[^1];

        if (!textKey.StartsWith(first, StringComparison.Ordinal)
            || !textKey.EndsWith(last, StringComparison.Ordinal)
            || textKey.Length < first.Length + last.Length)
        {
            return false;
        }

        var position = first.Length;
        var end = textKey.Length - last.Length;

        // Fast-path for single-wildcard templates (the common case): one bounds check and one slice.
        if (parts.Length == 2)
        {
            captures = [textKey[position..end]];
            return true;
        }

        var captureCount = parts.Length - 1;
        Span<int> starts = captureCount <= 16 ? stackalloc int[captureCount] : new int[captureCount];
        Span<int> lengths = captureCount <= 16 ? stackalloc int[captureCount] : new int[captureCount];

        for (var i = 1; i < parts.Length - 1; i++)
        {
            var part = parts[i];
            if (part.Length == 0)
            {
                starts[i - 1] = 0;
                lengths[i - 1] = 0;
                continue;
            }

            if (end < position)
                return false;

            var found = textKey.IndexOf(part, position, end - position, StringComparison.Ordinal);
            if (found < 0)
                return false;

            starts[i - 1] = position;
            lengths[i - 1] = found - position;
            position = found + part.Length;
        }

        if (end < position)
            return false;

        starts[captureCount - 1] = position;
        lengths[captureCount - 1] = end - position;

        var result = new string[captureCount];
        for (var i = 0; i < captureCount; i++)
            result[i] = lengths[i] == 0 ? string.Empty : textKey.Substring(starts[i], lengths[i]);

        captures = result;
        return true;
    }

    /// <summary>
    /// True when <paramref name="textKey" /> is exactly the template with each
    /// wildcard replaced by any text. Matching is ordinal and anchored at both ends.
    /// </summary>
    public static bool Matches(string template, string textKey)
    {
        if (template.Length == 0 || textKey.Length == 0)
            return template.Length == textKey.Length;

        return MatchesParts(template.Split(Wildcard), textKey);
    }

    /// <summary>
    /// Matches pre-split template segments against <paramref name="textKey"/> without allocating
    /// capture arrays or substrings on hits or misses.
    /// </summary>
    internal static bool MatchesParts(string[] parts, string textKey)
    {
        if (parts.Length == 0 || textKey.Length == 0)
            return parts.Length == 0 && textKey.Length == 0;

        if (parts.Length == 1)
            return string.Equals(parts[0], textKey, StringComparison.Ordinal);

        var first = parts[0];
        var last = parts[^1];

        if (!textKey.StartsWith(first, StringComparison.Ordinal)
            || !textKey.EndsWith(last, StringComparison.Ordinal)
            || textKey.Length < first.Length + last.Length)
        {
            return false;
        }

        var position = first.Length;
        var end = textKey.Length - last.Length;

        for (var i = 1; i < parts.Length - 1; i++)
        {
            var part = parts[i];
            if (part.Length == 0)
                continue;

            if (end < position)
                return false;

            var found = textKey.IndexOf(part, position, end - position, StringComparison.Ordinal);
            if (found < 0)
                return false;

            position = found + part.Length;
        }

        return position <= end;
    }
}
