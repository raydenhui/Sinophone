namespace Sinophone.Data;

/// <summary>
/// Collapses time-of-day words into one token so a line written for one time of
/// day still matches the one the game shows at another.
/// </summary>
/// <remarks>
/// A collapsed key that two lines share with different Chinese is dropped by
/// <see cref="TranslationStore"/>, and the collapsed key is tried only after an exact miss.
/// </remarks>
public static class TimeOfDayWords
{
    /// <summary>
    /// Replaces time-of-day words with a single token, returning the same string instance when
    /// nothing matches.
    /// </summary>
    public static string Neutralize(string key) => WordNeutralizer.Neutralize(key, IsMatch);

    /// <summary>
    /// True for a time of day, with or without a contraction ("morning's" and "morning").
    /// </summary>
    internal static bool IsMatch(ReadOnlySpan<char> word)
    {
        var stem = WordNeutralizer.TrimContraction(word);

        return stem.Equals("morning", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("mornin", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("afternoon", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("evening", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("evenin", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("noon", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("day", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("night", StringComparison.OrdinalIgnoreCase);
    }
}
