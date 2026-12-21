using System.Text;

namespace Sinophone.Data;

/// <summary>
/// Replaces matching words in a normalized dialogue key with a single unit-separator token so
/// branch variants (gendered pronouns, gendered nouns, time-of-day words) map to one key.
/// </summary>
internal static class WordNeutralizer
{
    /// <summary>
    /// Stands in for every collapsed word. A unit separator never appears in normalized game text,
    /// so a collapsed key cannot collide with a real one.
    /// </summary>
    private const char Token = '\u001F';

    internal delegate bool WordPredicate(ReadOnlySpan<char> word);

    public static string Neutralize(string key, WordPredicate isMatch)
    {
        if (key.Length == 0)
            return key;

        StringBuilder? builder = null;
        var copied = 0;
        var index = 0;

        while (index < key.Length)
        {
            if (!IsWordChar(key[index]))
            {
                index++;
                continue;
            }

            var start = index;
            while (index < key.Length && IsWordChar(key[index]))
                index++;

            if (!isMatch(key.AsSpan(start, index - start)))
                continue;

            builder ??= new StringBuilder(key.Length);
            builder.Append(key, copied, start - copied);
            builder.Append(Token);
            copied = index;
        }

        if (builder is null)
            return key;

        builder.Append(key, copied, key.Length - copied);
        return builder.ToString();
    }

    internal static ReadOnlySpan<char> TrimContraction(ReadOnlySpan<char> word)
    {
        var apostrophe = word.IndexOf('\'');
        return apostrophe < 0 ? word : word[..apostrophe];
    }

    private static bool IsWordChar(char value) => char.IsLetter(value) || value == '\'';
}
