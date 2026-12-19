namespace Sinophone.Handlers;

/// <summary>
/// The last few Chinese lines this handler gave a yell. The game copies the line into the bubble
/// text node, so the per-frame sync would otherwise read it as a new English line and look it up
/// again. Comparing the bytes is allocation-free and exact, so a different line never matches.
/// </summary>
internal sealed class RecentBubbleTexts
{
    private const int Capacity = 8;

    private readonly byte[][] _texts = new byte[Capacity][];
    private int _next;

    /// <summary>Remembers a line this handler wrote before the game measured the bubble.</summary>
    public void Remember(string text)
    {
        if (text.Length == 0)
            return;

        var normalized = StripLineBreaks(text);
        if (normalized.Length == 0)
            return;

        _texts[_next] = Encoding.UTF8.GetBytes(normalized);
        _next = (_next + 1) % Capacity;
    }

    /// <summary>
    /// True when the bytes match one of the remembered lines, ignoring FFXIV's post-SetText
    /// line-break mutations (<c>\r</c>, <c>\n</c>, and binary SeString <c>NewLine</c> <c>02 10 01 03</c>).
    /// </summary>
    public bool Contains(ReadOnlySpan<byte> text)
    {
        if (text.IsEmpty)
            return false;

        foreach (var known in _texts)
        {
            if (known is not null && EqualsIgnoringLineBreaks(text, known))
                return true;
        }

        return false;
    }

    private static string StripLineBreaks(string text)
    {
        if (text.IndexOfAny(['\r', '\n']) < 0)
            return text;

        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is not ('\r' or '\n'))
                builder.Append(ch);
        }

        return builder.ToString();
    }

    private static bool EqualsIgnoringLineBreaks(ReadOnlySpan<byte> live, ReadOnlySpan<byte> known)
    {
        var i = 0;
        var j = 0;
        while (i < live.Length)
        {
            var b = live[i];
            if (b is (byte)'\r' or (byte)'\n')
            {
                i++;
                continue;
            }

            if (b == 0x02
                && i + 3 < live.Length
                && live[i + 1] == 0x10
                && live[i + 2] == 0x01
                && live[i + 3] == 0x03)
            {
                i += 4;
                continue;
            }

            if (j >= known.Length || b != known[j])
                return false;

            i++;
            j++;
        }

        return j == known.Length;
    }
}
