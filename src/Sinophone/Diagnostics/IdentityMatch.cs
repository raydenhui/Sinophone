namespace Sinophone.Diagnostics;

/// <summary>
/// The rules the identity probe uses to connect a displayed prompt to an Addon sheet row. Kept in
/// the core so they can be tested without the game.
/// </summary>
internal static class IdentityMatch
{
    /// <summary>
    /// Builds the template for an Addon row's English text. The two placeholder shapes are the
    /// literal word <c>UNKNOWN</c> and a run of two spaces, which is what the game fills a value
    /// into.
    /// </summary>
    public static string AddonTemplate(string text)
        => text.Contains("  ", StringComparison.Ordinal)
            ? ScriptTextTemplate.BuildBlankGapTemplate(text)
            : ScriptTextTemplate.BuildFromPlainText(text);

    /// <summary>True when the row's English template could be the displayed prompt.</summary>
    public static bool MatchesAddonRow(string rowText, string displayed)
    {
        var normalized = MacroNormalizer.NormalizeKey(displayed);
        return normalized.Length > 0 && ScriptTextTemplate.Matches(AddonTemplate(rowText), normalized);
    }
}
