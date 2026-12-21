namespace Sinophone.Data;

/// <summary>
/// Collapses gendered pronouns into one token so the male and female form of a line
/// produce the same lookup key.
/// </summary>
/// <remarks>
/// Script lines come from one resolved gender branch. Roles are not kept ("his" and "him"
/// both collapse) so "on her spirit" matches "on his spirit". Tried only after an exact miss.
/// </remarks>
public static class GenderedPronouns
{
    /// <summary>
    /// Replaces gendered pronouns with a single token, returning the same string instance when
    /// nothing matches.
    /// </summary>
    public static string Neutralize(string key) => WordNeutralizer.Neutralize(key, IsMatch);

    /// <summary>
    /// True for a pronoun, with or without a contraction ("she's" and "he's").
    /// </summary>
    internal static bool IsMatch(ReadOnlySpan<char> word)
    {
        var stem = WordNeutralizer.TrimContraction(word);

        return stem.Equals("he", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("him", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("his", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("himself", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("she", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("her", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("hers", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("herself", StringComparison.OrdinalIgnoreCase);
    }
}
