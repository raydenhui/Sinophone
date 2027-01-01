using System.Text;
using System.Text.RegularExpressions;

namespace Sinophone.Data;

/// <summary>
/// Removes SeString macros and invisible characters so English text read from
/// the game can be matched against English text read from Lumina.
/// </summary>
public static partial class MacroNormalizer
{
    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LineBreakPattern();

    [GeneratedRegex(@"<[^<>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex MacroPattern();

    /// <summary>
    /// Macros whose payload is binary data, not text: the UI colors, and the macros the
    /// dumps could not name. The whole pair must go, or characters such as 0262 show in
    /// the line.
    /// </summary>
    [GeneratedRegex(@"<(UIForeground|UIGlow|Unknown[0-9A-Fa-f]{2})>.*?</\1>",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TaggedPayloadPattern();

    [GeneratedRegex(@"ObjectParameter\((\d+)(?:,(\d+))?\)", RegexOptions.CultureInvariant)]
    private static partial Regex ObjectParameterPattern();

    [GeneratedRegex(@"IntegerParameter\((\d+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerParameterPattern();

    [GeneratedRegex(@"^\s*\(-[^\r\n]*?-\)", RegexOptions.CultureInvariant)]
    private static partial Regex SpeakerPrefixPattern();

    /// <summary>
    /// The script dumps wrap italics in one asterisk and bold in two. The game draws
    /// the same emphasis, but its text node carries control codes, not asterisks, so
    /// a line with any emphasis never matched without this strip.
    /// </summary>
    [GeneratedRegex(@"\*+", RegexOptions.CultureInvariant)]
    private static partial Regex EmphasisPattern();

    /// <summary>
    /// Removes SeString macros, but keeps a lowercase word in angle brackets. The dumps write a
    /// sound a character makes that way, such as <c>&lt;squeal&gt;</c>, and the game draws it as it
    /// stands, so it is text rather than a macro. Keeping it also gives a line that holds only
    /// sounds a key at all; stripping every tag left such a line with an empty key, so it was
    /// skipped and never translated.
    /// </summary>
    private static string StripMacros(string text)
    {
        var builder = new StringBuilder(text.Length);
        var index = 0;

        while (index < text.Length)
        {
            var open = text.IndexOf('<', index);
            if (open < 0)
            {
                builder.Append(text, index, text.Length - index);
                break;
            }

            builder.Append(text, index, open - index);

            var close = text.IndexOf('>', open + 1);
            if (close < 0)
            {
                builder.Append(text, open, text.Length - open);
                break;
            }

            var nextOpen = text.IndexOf('<', open + 1);
            if (nextOpen >= 0 && nextOpen < close)
            {
                builder.Append(text, open, nextOpen - open);
                index = nextOpen;
                continue;
            }

            if (IsSoundMarker(text.AsSpan(open + 1, close - open - 1)))
                builder.Append(text, open, close - open + 1);

            index = close + 1;
        }

        return builder.ToString();
    }

    /// <summary>
    /// True for a lowercase sound description such as <c>squeal</c> or <c>moist noises</c>. Real
    /// macros carry a capital, digits, a bracket, or a slash (<c>&lt;Sheet(...)/&gt;</c>,
    /// <c>&lt;Highlight&gt;</c>), so they are not matched; <c>&lt;br&gt;</c> is a lowercase macro
    /// but has already been replaced by a space.
    /// </summary>
    internal static bool IsSoundMarker(ReadOnlySpan<char> inner)
    {
        var letters = 0;
        var capital = false;
        var space = false;

        foreach (var character in inner)
        {
            if (character is >= 'a' and <= 'z')
            {
                letters++;
                continue;
            }

            if (character is >= 'A' and <= 'Z')
            {
                letters++;
                capital = true;
                continue;
            }

            // A description can hold spaces and hyphens: <heavy breathing>, <ka-klunk>.
            if (character == '-')
                continue;

            if (character == ' ')
            {
                space = true;
                continue;
            }

            return false;
        }

        if (letters < 2)
            return false;

        // A capital on its own is a macro name (<Highlight>). A description may name a creature
        // (<Laladile smile>), so a capital is allowed once the tag holds a space.
        return !capital || space;
    }

    /// <summary>
    /// True when a key holds nothing but sound markers, such as <c>&lt;squeal&gt; &lt;squeal&gt;</c>.
    /// Punctuation between the markers is allowed, because a squeal can end in a question mark.
    /// </summary>
    internal static bool IsOnlySoundMarkers(string key)
    {
        var markers = 0;
        var index = 0;

        while (index < key.Length)
        {
            if (key[index] == '<')
            {
                var close = key.IndexOf('>', index + 1);
                if (close < 0 || !IsSoundMarker(key.AsSpan(index + 1, close - index - 1)))
                    return false;

                markers++;
                index = close + 1;
                continue;
            }

            if (char.IsLetterOrDigit(key[index]))
                return false;

            index++;
        }

        return markers > 0;
    }

    /// <summary>
    /// What the dumps write where a line names the player. The live game writes the
    /// player's real name there instead, so the two do not match without help.
    /// </summary>
    public const string PlayerNamePlaceholder = "Player Player";

    /// <summary>
    /// The other placeholder form in the dumps. Some lines write one "Player" rather
    /// than two, for example "Player...and Jullus.".
    /// </summary>
    public const string SinglePlayerNamePlaceholder = "Player";

    /// <summary>
    /// Parameter index that holds the player's name in stored Chinese text. Index 1
    /// is the player; the only other indices in the current data are a chocobo (55)
    /// and one other object (56).
    /// </summary>
    public const int PlayerNameParameter = 1;

    /// <summary>
    /// Puts <see cref="PlayerNamePlaceholder" /> back where a key has the player's
    /// name. The dumps write the placeholder, so a line the game has filled in with
    /// the real name only matches once the name is swapped back.
    /// </summary>
    /// <returns>
    /// The same string instance when there is nothing to replace, so a miss does not
    /// pay for a copy.
    /// </returns>
    public static string RestorePlayerNamePlaceholder(string key, string? playerName)
        => RestorePlayerName(key, playerName, PlayerNamePlaceholder);

    /// <summary>
    /// Puts the single <see cref="SinglePlayerNamePlaceholder" /> back where a key
    /// has the player's name. Used after the double placeholder misses.
    /// </summary>
    public static string RestoreSinglePlayerNamePlaceholder(string key, string? playerName)
        => RestorePlayerName(key, playerName, SinglePlayerNamePlaceholder);

    private static string RestorePlayerName(string key, string? playerName, string placeholder)
    {
        if (key.Length == 0 || string.IsNullOrWhiteSpace(playerName))
            return key;

        var name = playerName.Trim();

        // Replacing the placeholder with itself would only churn the dictionary.
        if (name.Length == 0
            || name.Contains(placeholder, StringComparison.Ordinal)
            || !key.Contains(name, StringComparison.Ordinal))
        {
            return key;
        }

        return key.Replace(name, placeholder, StringComparison.Ordinal);
    }

    /// <summary>
    /// True when stored text carries <c>ObjectParameter(n)</c>. Such text cannot be
    /// resolved at load time, because the answer depends on the player.
    /// </summary>
    public static bool HasObjectParameter(string? text)
        => text is not null && text.Contains("ObjectParameter(", StringComparison.Ordinal);

    /// <summary>
    /// True when stored text carries the player-name object parameter (<c>ObjectParameter(1)</c>,
    /// <c>ObjectParameter(1,1)</c>, or <c>ObjectParameter(1,2)</c>).
    /// </summary>
    internal static bool HasPlayerNameParameter(string? text)
        => text is not null
           && (text.Contains("ObjectParameter(1)", StringComparison.OrdinalIgnoreCase)
               || text.Contains("ObjectParameter(1,", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Splits a player's full name into given name and optional distinct family name.
    /// </summary>
    internal static bool TrySplitPlayerName(string? playerName, out string firstName, out string? lastName)
    {
        firstName = string.Empty;
        lastName = null;

        var trimmed = playerName?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return false;

        var separator = trimmed.IndexOf(' ');
        if (separator <= 0)
        {
            firstName = trimmed;
            return true;
        }

        firstName = trimmed[..separator].TrimEnd();
        var lastSeparator = trimmed.LastIndexOf(' ');
        if (lastSeparator > 0)
        {
            var candidate = trimmed[(lastSeparator + 1)..].TrimStart();
            if (candidate.Length > 0
                && !string.Equals(candidate, firstName, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                lastName = candidate;
            }
        }

        return firstName.Length > 0;
    }

    /// <summary>
    /// Fills <c>ObjectParameter(n)</c> and split player-name parameters
    /// (<c>ObjectParameter(1,1)</c> for given name, <c>ObjectParameter(1,2)</c> for family name)
    /// in stored Chinese text. Only the player's own name is known to the plugin; other
    /// parameters are dropped rather than shown as the literal macro text.
    /// </summary>
    private static string ResolveObjectParameters(string text, string? playerName)
        => ObjectParameterPattern().Replace(text, match =>
        {
            if (!int.TryParse(match.Groups[1].Value, out var index) || index != PlayerNameParameter)
                return string.Empty;

            var trimmed = playerName?.Trim();
            if (string.IsNullOrEmpty(trimmed))
                return string.Empty;

            if (match.Groups[2].Success && int.TryParse(match.Groups[2].Value, out var part))
            {
                if (!TrySplitPlayerName(trimmed, out var firstName, out var lastName))
                    return string.Empty;

                return part switch
                {
                    1 => firstName,
                    2 => lastName ?? firstName,
                    _ => trimmed,
                };
            }

            return trimmed;
        });

    /// <summary>
    /// Replaces <c>IntegerParameter(n)</c> left in stored text after macro
    /// stripping. The values come from the addon's numeric AtkValues. A missing
    /// value is removed rather than shown as the macro name.
    /// </summary>
    public static string ResolveIntegerParameters(string? text, IReadOnlyList<int>? parameters)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("IntegerParameter(", StringComparison.Ordinal))
            return text ?? string.Empty;

        return IntegerParameterPattern().Replace(text, match =>
        {
            if (!int.TryParse(match.Groups[1].Value, out var index) || parameters is null)
                return string.Empty;

            return index > 0 && index <= parameters.Count
                ? parameters[index - 1].ToString()
                : string.Empty;
        });
    }

    /// <summary>
    /// Reads the name inside a leading speaker alias such as "(-Distant Echo-)".
    /// Returns an empty string when the line has no alias.
    /// </summary>
    public static string ExtractSpeakerPrefix(string? text)
    {
        if (string.IsNullOrEmpty(text) || !StartsWithSpeakerPrefix(text))
            return string.Empty;

        var match = SpeakerPrefixPattern().Match(text);
        return match.Success ? match.Value.Trim()[2..^2] : string.Empty;
    }

    /// <summary>
    /// Removes a leading speaker alias such as "(-Radio-)". The script dumps put
    /// the alias in the English line, but the game draws it in the speaker node,
    /// not in the dialogue text.
    /// </summary>
    public static string StripSpeakerPrefix(string? text)
        => string.IsNullOrEmpty(text) || !StartsWithSpeakerPrefix(text)
            ? text ?? string.Empty
            : SpeakerPrefixPattern().Replace(text, string.Empty);

    /// <summary>
    /// Cheap test before the speaker regex. Every script line goes through this at
    /// load, and almost none carry an alias.
    /// </summary>
    private static bool StartsWithSpeakerPrefix(string text)
    {
        var index = 0;
        while (index < text.Length && char.IsWhiteSpace(text[index]))
            index++;

        return index + 1 < text.Length && text[index] == '(' && text[index + 1] == '-';
    }

    /// <summary>
    /// Normalizes text for use as a dictionary key. All whitespace, including
    /// line breaks, is collapsed to a single space.
    /// </summary>
    public static string NormalizeKey(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        // The script dumps write a speaker alias such as "(-Voice from the Past-)" into the
        // English line. Sheet and script keys strip it at load, and battle talk can pass the
        // live line with the alias still attached, so strip it here for every lookup.
        var cleaned = StripInvisible(StripSpeakerPrefix(text));

        // Most lines carry no macro. Running a regex per line costs more at load
        // than the character scan below, so test for the brackets first.
        if (cleaned.Contains('<'))
        {
            // Turn <br> into a space before the generic macro strip, which would
            // otherwise glue the words on either side together.
            cleaned = LineBreakPattern().Replace(cleaned, " ");
            cleaned = StripMacros(cleaned);
        }

        if (cleaned.Contains('*'))
            cleaned = EmphasisPattern().Replace(cleaned, string.Empty);

        // A line with single spaces and no leading or trailing whitespace is
        // already the key. Copying it into a builder would only cost time.
        if (!NeedsWhitespaceCollapse(cleaned))
            return cleaned;

        var builder = new StringBuilder(cleaned.Length);
        var previousWasWhitespace = false;

        foreach (var ch in cleaned)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (builder.Length > 0 && !previousWasWhitespace)
                {
                    builder.Append(' ');
                    previousWasWhitespace = true;
                }

                continue;
            }

            builder.Append(ch);
            previousWasWhitespace = false;
        }

        return builder.ToString().Trim();
    }

    /// <summary>
    /// True when the text has a run of whitespace, whitespace that is not a plain
    /// space, or whitespace at either end.
    /// </summary>
    private static bool NeedsWhitespaceCollapse(string text)
    {
        if (text.Length == 0)
            return false;

        if (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))
            return true;

        var previousWasWhitespace = false;

        foreach (var ch in text)
        {
            if (!char.IsWhiteSpace(ch))
            {
                previousWasWhitespace = false;
                continue;
            }

            if (previousWasWhitespace || ch != ' ')
                return true;

            previousWasWhitespace = true;
        }

        return false;
    }

    /// <summary>
    /// Prepares Chinese text for display: conditionals are resolved, macros are
    /// stripped, line breaks are preserved, and trailing whitespace on each line is
    /// trimmed.
    /// </summary>
    /// <param name="text">Text from the artifact.</param>
    /// <param name="evaluate">
    /// Answers a conditional expression. Null means the condition is unknown; the
    /// first branch is shown.
    /// </param>
    /// <param name="playerName">
    /// The player's full name, used to fill <c>ObjectParameter(1)</c>. Null leaves
    /// that parameter empty.
    /// </param>
    public static string CleanForDisplay(string? text, Func<string, bool?>? evaluate = null, string? playerName = null)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var cleaned = StripInvisible(text);
        cleaned = cleaned.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        // Text without a bracket cannot hold a macro, and most lines have none.
        if (cleaned.Contains('<'))
        {
            cleaned = LineBreakPattern().Replace(cleaned, "\n");
            cleaned = ConditionalText.Resolve(cleaned, evaluate);
        }

        // The script dumps prefix some lines with a speaker alias such as
        // "(-Pattin-)". The game draws that name in the speaker node, so it is
        // metadata, not part of the dialogue the overlay should show.
        cleaned = StripSpeakerPrefix(cleaned);

        // Before the macro strip: that strip removes <Highlight> and </Highlight> but
        // leaves the parameter text between them sitting in the sentence.
        if (cleaned.Contains("ObjectParameter(", StringComparison.Ordinal))
            cleaned = ResolveObjectParameters(cleaned, playerName);

        if (cleaned.Contains('<'))
        {
            // UI color tags and unnamed macros carry a payload such as F20223 or 0262
            // between the tags. Remove the whole pair, not just the tags.
            cleaned = TaggedPayloadPattern().Replace(cleaned, string.Empty);
            cleaned = MacroPattern().Replace(cleaned, string.Empty);
        }

        if (cleaned.IndexOf('\n') < 0)
            return cleaned.Trim();

        var lines = cleaned.Split('\n');
        var builder = new StringBuilder(cleaned.Length);

        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                builder.Append('\n');

            builder.Append(lines[i].TrimEnd());
        }

        return builder.ToString().Trim();
    }

    private static string StripInvisible(string text)
    {
        if (!HasInvisible(text))
            return text;

        var builder = new StringBuilder(text.Length);

        foreach (var ch in text)
        {
            switch (ch)
            {
                case '­': // soft hyphen
                case '​': // zero width space
                case '‌': // zero width non-joiner
                case '‍': // zero width joiner
                case '﻿': // zero width no-break space / BOM
                case '�': // replacement character from malformed UTF-8
                    continue;
                case ' ': // non-breaking space
                    builder.Append(' ');
                    break;
                case '\t': // whitespace stays so key collapsing and display
                case '\n': // line breaks keep working
                case '\r':
                    builder.Append(ch);
                    break;
                default:
                    // The Talk addon wraps oblique words in raw SeString control
                    // bytes (U+0002, U+0003, etc.). The sheet text has no such
                    // markers, so drop every other control character.
                    if (char.IsControl(ch))
                        continue;

                    builder.Append(ch);
                    break;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// True when the text holds a character <see cref="StripInvisible"/> would
    /// change. Almost no line does, so the scan saves a copy for every key.
    /// </summary>
    private static bool HasInvisible(string text)
    {
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '­': // soft hyphen
                case '​': // zero width space
                case '‌': // zero width non-joiner
                case '‍': // zero width joiner
                case '﻿': // zero width no-break space / BOM
                case '�': // replacement character from malformed UTF-8
                case ' ': // non-breaking space
                    return true;
                case '\t':
                case '\n':
                case '\r':
                    continue;
                default:
                    if (char.IsControl(ch))
                        return true;
                    break;
            }
        }

        return false;
    }
}
