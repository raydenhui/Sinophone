namespace Sinophone.Data;

/// <summary>
/// Collapses gendered nouns of address into one token so the male and female form
/// of a line produce the same lookup key.
/// </summary>
/// <remarks>
/// The English dump stores one gender branch. A warp inn greeter writes "Greetin's,
/// lass" for a female player, and the game shows "Greetin's, lad" to a male one.
/// Only nouns that name or address the player are listed; roles such as father and
/// mother are excluded. The collapsed key is tried only after an exact miss.
/// </remarks>
public static class GenderedNouns
{
    /// <summary>
    /// Replaces gendered nouns with a single token, returning the same string instance when
    /// nothing matches.
    /// </summary>
    public static string Neutralize(string key) => WordNeutralizer.Neutralize(key, IsMatch);

    /// <summary>
    /// True for a noun of address, with or without a contraction ("lad's" and "lad").
    /// </summary>
    internal static bool IsMatch(ReadOnlySpan<char> word)
    {
        var stem = WordNeutralizer.TrimContraction(word);

        return stem.Equals("lad", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("lass", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("sir", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("madam", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("master", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("mistress", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("milord", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("milady", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("prince", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("princess", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("man", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("woman", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("men", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("women", StringComparison.OrdinalIgnoreCase);
    }
}
