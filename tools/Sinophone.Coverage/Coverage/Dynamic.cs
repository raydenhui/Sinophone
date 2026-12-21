using System.Text.RegularExpressions;
using Sinophone.Data;

namespace Sinophone.Coverage;

/// <summary>
/// The dynamic parts of a line, and the game values the harness feeds them.
/// </summary>
/// <remarks>
/// A row is not one case but several when it carries a value the game fills at runtime. Each
/// category gets plausible game values, so the line is measured with the substitutions the handlers
/// really perform rather than with the raw dump text.
/// </remarks>
internal static partial class Dynamic
{
    [GeneratedRegex(@"<If\(", RegexOptions.CultureInvariant)]
    private static partial Regex ConditionalPattern();

    [GeneratedRegex(@"<Sheet\(", RegexOptions.CultureInvariant)]
    private static partial Regex SheetPattern();

    [GeneratedRegex(@"IntegerParameter\(|ZeroPaddedValue\(", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"ObjectParameter\(", RegexOptions.CultureInvariant)]
    private static partial Regex ObjectPattern();

    [GeneratedRegex(@"Player Player|(?<!\w)Player(?!\w)", RegexOptions.CultureInvariant)]
    private static partial Regex PlayerPattern();

    /// <summary>
    /// True for a label the game assembles itself, such as <c>8:00 a.m.</c>, <c>Lv. UNKNOWN</c>, or
    /// <c>UNKNOWN/UNKNOWN</c>. The Chinese client builds those too, so counting them as misses
    /// understates coverage; the report counts them apart.
    /// </summary>
    public static bool IsRuntimeLabel(string english)
    {
        if (english.Contains("UNKNOWN", StringComparison.Ordinal))
            return true;

        var trimmed = english.Trim();
        return ClockPattern().IsMatch(trimmed) || LevelPattern().IsMatch(trimmed);
    }

    [GeneratedRegex(@"^\d{1,2}:\d{2}\s*[ap]\.m\.$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClockPattern();

    [GeneratedRegex(@"^Lv\.", RegexOptions.CultureInvariant)]
    private static partial Regex LevelPattern();

    /// <summary>
    /// Fills the dump's <c>UNKNOWN</c> placeholder with a value, which is what the game shows where
    /// the Addon sheet writes the word. A number is enough: the template matches any value there,
    /// and the report only asks whether the line asked the store a question it could answer.
    /// </summary>
    public static string FillUnknownPlaceholders(string english, string value = "42")
        => UnknownPattern().Replace(english, value);

    [GeneratedRegex(@"\bUNKNOWN\b", RegexOptions.CultureInvariant)]
    private static partial Regex UnknownPattern();

    /// <summary>The categories a line carries. Empty for a plain line.</summary>
    public static string[] Tags(string english)
    {
        var tags = new List<string>(4);

        if (ConditionalPattern().IsMatch(english))
            tags.Add("conditional");
        if (SheetPattern().IsMatch(english))
            tags.Add("sheet-name");
        if (IntegerPattern().IsMatch(english))
            tags.Add("integer");
        if (ObjectPattern().IsMatch(english))
            tags.Add("object");
        if (PlayerPattern().IsMatch(english))
            tags.Add("player-name");
        if (english.Contains("  ", StringComparison.Ordinal))
            tags.Add("blank-gap");

        return [.. tags];
    }

    /// <summary>
    /// True when the text contains at least one letter; numbers, punctuation, and empty strings
    /// carry no translatable wording.
    /// </summary>
    public static bool HasLetter(string text)
    {
        foreach (var ch in text)
        {
            if (char.IsLetter(ch))
                return true;
        }

        return false;
    }

    /// <summary>
    /// One string per conditional branch, so a row with a gender conditional gets a key for each
    /// wording the game can show.
    /// </summary>
    public static IReadOnlyList<string> SplitConditionals(string text)
    {
        if (!ConditionalText.HasConditional(text))
            return [text];

        var first = ConditionalText.Resolve(text, _ => true);
        var second = ConditionalText.Resolve(text, _ => false);
        return string.Equals(first, second, StringComparison.Ordinal) ? [first] : [first, second];
    }
}
