using System.Text;

namespace Sinophone.Native;

/// <summary>
/// Row categories stored together inside shared script EXD files (such as <c>quest/*</c> and
/// <c>cut_scene/*</c>), classified from the row's script text key in string column 0.
/// </summary>
[Flags]
public enum ScriptRowFilter
{
    None = 0,
    Dialogue = 1 << 0,
    Quest = 1 << 1,
    Selection = 1 << 2,
    BattleTalk = 1 << 3,
    ChatBubbles = 1 << 4,
    All = Dialogue | Quest | Selection | BattleTalk | ChatBubbles,
}

/// <summary>
/// Selects how a multi-component sheet filters rows when only a subset of its owner components is
/// enabled.
/// </summary>
public enum RowFilterMode
{
    None = 0,
    ScriptKey = 1,
    ChoiceColumns = 2,
}

/// <summary>
/// Classifies rows inside shared script EXD sheets using the underscore-delimited segments of
/// their column-0 script text key (for example <c>TEXT_CLSARC000_00021_SEQ_00</c>).
/// </summary>
public static class ScriptRowClassifier
{
    /// <summary>Returns the row category owned by <paramref name="scriptKey"/>.</summary>
    public static ScriptRowFilter Classify(ReadOnlySpan<char> scriptKey)
    {
        if (scriptKey.IsEmpty)
            return ScriptRowFilter.Dialogue;

        // Standard FFXIV script keys begin with TEXT_<SHEET>_...; skip those two prefix segments
        // so a sheet identifier cannot be mistaken for a row-category token.
        var startOffset = 0;
        if (TryReadSegment(scriptKey, 0, out var first, out var afterFirst)
            && first.Equals("TEXT", StringComparison.OrdinalIgnoreCase)
            && afterFirst < scriptKey.Length
            && TryReadSegment(scriptKey, afterFirst, out _, out var afterSecond))
        {
            startOffset = afterSecond;
        }

        var hasSelection = false;
        var hasChatBubbles = false;
        var hasBattleTalk = false;
        var hasQib = false;
        var hasSystem = false;

        ReadOnlySpan<char> previous = default;
        var pos = startOffset;
        while (pos < scriptKey.Length)
        {
            if (!TryReadSegment(scriptKey, pos, out var segment, out pos))
                break;

            if (segment.IsEmpty)
                continue;

            // Quest journal/objective markers win over QIB (for example _QIB_TODO_001).
            if (IsQuestSegment(segment))
                return ScriptRowFilter.Quest;

            if (IsSelectionSegment(segment)
                || (previous.Equals("EVENTAREA", StringComparison.OrdinalIgnoreCase)
                    && segment.Equals("WARP", StringComparison.OrdinalIgnoreCase))
                || IsStandaloneAnswerSegment(previous, segment, scriptKey, pos))
            {
                hasSelection = true;
            }
            else if (IsBalloonSegment(segment))
            {
                hasChatBubbles = true;
            }
            else if (segment.Equals("BATTLETALK", StringComparison.OrdinalIgnoreCase)
                     || (previous.Equals("BATTLE", StringComparison.OrdinalIgnoreCase)
                         && segment.Equals("TALK", StringComparison.OrdinalIgnoreCase)))
            {
                hasBattleTalk = true;
            }
            else if (segment.Equals("QIB", StringComparison.OrdinalIgnoreCase))
            {
                hasQib = true;
            }
            else if (segment.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase))
            {
                hasSystem = true;
            }

            previous = segment;
        }

        if (hasSelection)
            return ScriptRowFilter.Selection;

        if (hasChatBubbles)
            return ScriptRowFilter.ChatBubbles;

        if (hasBattleTalk || (hasQib && !hasSystem))
            return ScriptRowFilter.BattleTalk;

        return ScriptRowFilter.Dialogue;
    }

    /// <summary>Classifies a UTF-8 encoded column-0 script key without allocating for normal keys.</summary>
    public static ScriptRowFilter ClassifyUtf8(ReadOnlySpan<byte> scriptKeyUtf8)
    {
        if (scriptKeyUtf8.IsEmpty)
            return ScriptRowFilter.Dialogue;

        if (scriptKeyUtf8.Length <= 256)
        {
            Span<char> buffer = stackalloc char[256];
            var written = Encoding.UTF8.GetChars(scriptKeyUtf8, buffer);
            return Classify(buffer[..written]);
        }

        return Classify(Encoding.UTF8.GetString(scriptKeyUtf8));
    }

    /// <summary>True when <paramref name="scriptKey"/> belongs to a category enabled in <paramref name="allowed"/>.</summary>
    public static bool Matches(ReadOnlySpan<char> scriptKey, ScriptRowFilter allowed)
    {
        if (allowed == ScriptRowFilter.All)
            return true;

        if (allowed == ScriptRowFilter.None)
            return false;

        return (Classify(scriptKey) & allowed) != 0;
    }

    /// <summary>True when <paramref name="scriptKeyUtf8"/> belongs to a category enabled in <paramref name="allowed"/>.</summary>
    public static bool MatchesUtf8(ReadOnlySpan<byte> scriptKeyUtf8, ScriptRowFilter allowed)
    {
        if (allowed == ScriptRowFilter.All)
            return true;

        if (allowed == ScriptRowFilter.None)
            return false;

        return (ClassifyUtf8(scriptKeyUtf8) & allowed) != 0;
    }

    /// <summary>
    /// Pool bucket name for a script row filter. <see cref="ScriptRowFilter.All"/> reuses the
    /// standard Chinese bucket (<c>z</c>); partial filters get a deterministic <c>f_&lt;hex&gt;</c> bucket.
    /// </summary>
    public static string BucketFor(ScriptRowFilter filter)
        => filter == ScriptRowFilter.All
            ? NativePagePool.BucketChinese
            : $"f_{(int)(filter & ScriptRowFilter.All):x}";

    private static bool TryReadSegment(
        ReadOnlySpan<char> input,
        int start,
        out ReadOnlySpan<char> segment,
        out int nextStart)
    {
        if (start >= input.Length)
        {
            segment = default;
            nextStart = input.Length;
            return false;
        }

        var slice = input[start..];
        var sep = slice.IndexOf('_');
        if (sep < 0)
        {
            segment = slice;
            nextStart = input.Length;
            return true;
        }

        segment = slice[..sep];
        nextStart = start + sep + 1;
        return true;
    }

    private static bool IsQuestSegment(ReadOnlySpan<char> segment)
    {
        if (segment.Equals("SEQ", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("TODO", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("DUMMYTODO", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("SAYTODO", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Matches TODO001 / TODO01 etc., while rejecting unrelated words starting with TODO.
        return segment.Length > 4
               && segment[..4].Equals("TODO", StringComparison.OrdinalIgnoreCase)
               && AllAsciiDigits(segment[4..]);
    }

    private static bool IsBalloonSegment(ReadOnlySpan<char> segment)
    {
        if (segment.Equals("BALLOON", StringComparison.OrdinalIgnoreCase))
            return true;

        return segment.Length > 7
               && segment[..7].Equals("BALLOON", StringComparison.OrdinalIgnoreCase)
               && AllAsciiDigits(segment[7..]);
    }

    private static bool IsSelectionSegment(ReadOnlySpan<char> segment)
    {
        if (segment.Equals("Q", StringComparison.OrdinalIgnoreCase)
            || IsQuestionOrAnswerNumber(segment)
            || IsQuestionAnswerPair(segment))
        {
            return true;
        }

        if (segment.Equals("YESNO", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("YESNOCHECK", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("SELECT", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("SELECTION", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("CHOICE", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("PROMPT", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("CONFIRM", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Matches CHOICE1, CHOICE1Q1, CHOICE1A2, CHOICE2A1, etc.
        if (segment.Length > 6
            && segment[..6].Equals("CHOICE", StringComparison.OrdinalIgnoreCase))
        {
            var rest = segment[6..];
            var digitCount = 0;
            while (digitCount < rest.Length && IsAsciiDigit(rest[digitCount]))
                digitCount++;

            if (digitCount == 0)
                return false;

            if (digitCount == rest.Length)
                return true;

            return IsQuestionOrAnswerNumber(rest[digitCount..]);
        }

        return false;
    }

    /// <summary>
    /// Matches standalone <c>_A_</c> selection answers (for example <c>TEXT_OPENING..._SYSTEM_A_01</c>
    /// and <c>TEXT_CLSTHM100_00348_A_000_1</c>) while keeping NPC identifiers like
    /// <c>IMPERIALSOLDIER_A_000_050</c> as dialogue.
    /// </summary>
    private static bool IsStandaloneAnswerSegment(
        ReadOnlySpan<char> previous,
        ReadOnlySpan<char> segment,
        ReadOnlySpan<char> scriptKey,
        int nextPos)
    {
        if (!segment.Equals("A", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!previous.IsEmpty
            && !AllAsciiDigits(previous)
            && !previous.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return TryReadSegment(scriptKey, nextPos, out var next, out _)
               && AllAsciiDigits(next);
    }

    /// <summary>Matches combined question-answer tokens such as <c>Q2A1</c> and <c>Q2A4</c>.</summary>
    private static bool IsQuestionAnswerPair(ReadOnlySpan<char> segment)
    {
        if (segment.Length < 4 || segment[0] is not ('Q' or 'q'))
            return false;

        var aIndex = segment.IndexOfAny('A', 'a');
        if (aIndex < 2 || aIndex >= segment.Length - 1)
            return false;

        return IsQuestionOrAnswerNumber(segment[..aIndex])
               && IsQuestionOrAnswerNumber(segment[aIndex..]);
    }

    /// <summary>
    /// Matches <c>Q0</c>..<c>Q999</c> and <c>A0</c>..<c>A999</c>. Multi-digit zero-padded dialogue
    /// sequence ids such as <c>Q00010</c>, <c>A00010</c>, and <c>A00910</c> are excluded.
    /// </summary>
    private static bool IsQuestionOrAnswerNumber(ReadOnlySpan<char> segment)
    {
        if (segment.Length < 2)
            return false;

        var prefix = segment[0];
        if (prefix is not ('Q' or 'q' or 'A' or 'a'))
            return false;

        if (segment.Length == 2)
            return IsAsciiDigit(segment[1]);

        if (segment[1] < '1' || segment[1] > '9')
            return false;

        return AllAsciiDigits(segment[1..]);
    }

    private static bool AllAsciiDigits(ReadOnlySpan<char> span)
    {
        if (span.IsEmpty)
            return false;

        foreach (var ch in span)
        {
            if (!IsAsciiDigit(ch))
                return false;
        }

        return true;
    }

    private static bool IsAsciiDigit(char ch) => ch is >= '0' and <= '9';
}
