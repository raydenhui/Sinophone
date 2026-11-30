using System.Globalization;

namespace Sinophone.Data;

/// <summary>
/// Ties a cached index to the inputs it was built from. The index is keyed on the
/// live client's text, so the client language is part of the key: after a launcher
/// language change the old index must not be reused.
/// </summary>
internal static class StoreCacheKey
{
    public static string Build(
        ChineseVariant variant,
        bool useFallbackVariant,
        ChineseConversion conversion,
        int indexFormatVersion,
        string gameDataVersion,
        ClientLanguage clientLanguage,
        string primarySourceIdentity,
        string fallbackSourceIdentity)
        => string.Join(
            "|",
            Part(variant.ToString()),
            Part(useFallbackVariant ? "1" : "0"),
            Part(conversion.ToString()),
            Part(indexFormatVersion.ToString(CultureInfo.InvariantCulture)),
            Part(gameDataVersion),
            Part(clientLanguage.ToString()),
            Part(primarySourceIdentity),
            Part(fallbackSourceIdentity));

    /// <summary>
    /// Length-prefixes one part. The separator is a pipe, so a value that holds a pipe
    /// must not be able to shift the next field into its place; a source identity or a
    /// version string is not trusted to avoid the character.
    /// </summary>
    private static string Part(string value) => $"{value.Length}:{value}";
}
