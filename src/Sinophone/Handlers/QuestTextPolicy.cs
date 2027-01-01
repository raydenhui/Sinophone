using System.Text;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Pure gating, title formatting, affix-preservation, and layout-fit rules for
/// compatible-native <c>Quests</c> and <c>QuestDetails</c> rendering.
/// </summary>
internal static class QuestTextPolicy
{
    public const string ToDoListAddon = "_ToDoList";
    public const string JournalAddon = "Journal";
    public const string JournalDetailAddon = "JournalDetail";
    public const string JournalAcceptAddon = "JournalAccept";
    public const string JournalResultAddon = "JournalResult";
    public const string ScenarioTreeAddon = "ScenarioTree";
    public const string RecommendListAddon = "RecommendList";

    public static bool IsQuestTitleInGameText(Configuration configuration)
        => configuration.Enabled
           && NativeUiPolicy.IsInGameText(configuration, TranslationSurface.Quests);

    public static bool IsQuestDetailsInGameText(Configuration configuration)
        => configuration.Enabled
           && NativeUiPolicy.IsInGameText(configuration, TranslationSurface.QuestDetails);

    public static bool IsAnyQuestInGameText(Configuration configuration)
        => IsQuestTitleInGameText(configuration) || IsQuestDetailsInGameText(configuration);

    /// <summary>
    /// True when <paramref name="addonName"/> has at least one active compatible-native surface.
    /// <c>Journal</c>, <c>ScenarioTree</c>, and <c>RecommendList</c> only display quest/leve titles
    /// and category headers, so they stay idle when only <c>QuestDetails</c> is enabled.
    /// </summary>
    public static bool IsAddonEnabled(Configuration configuration, string addonName)
        => addonName switch
        {
            JournalAddon or ScenarioTreeAddon or RecommendListAddon => IsQuestTitleInGameText(configuration),
            ToDoListAddon or JournalDetailAddon or JournalAcceptAddon or JournalResultAddon => IsAnyQuestInGameText(configuration),
            _ => false,
        };

    /// <summary>
    /// True for quest addons that other Dalamud plugins (such as TextAdvance and Questionable)
    /// scrape between frames and therefore require <c>PostDraw</c> English restoration.
    /// </summary>
    public static bool RequiresPostDrawRestore(string addonName)
        => string.Equals(addonName, JournalResultAddon, StringComparison.Ordinal)
           || string.Equals(addonName, JournalAcceptAddon, StringComparison.Ordinal);

    /// <summary>
    /// Formats a quest or leve title with an optional bilingual English suffix.
    /// </summary>
    public static string FormatQuestTitle(string chineseName, string? englishName, bool showEnglish)
        => NativeSurfaceLookup.FormatBilingual(chineseName, englishName?.Trim(), showEnglish);

    /// <summary>
    /// Selects a safe <see cref="NodeFitMode"/> for persistent <c>_ToDoList</c> nodes.
    /// Right-aligned HUD entries and single-line objectives keep <see cref="NodeFitMode.PreserveLayout"/>
    /// (paired with <c>TextFitter</c> trimming) instead of forcing <c>TextFlags.Ellipsis</c> onto
    /// reused persistent nodes, while multi-line objectives wrap in place without altering
    /// <c>ListPanel</c> row height.
    /// </summary>
    public static NodeFitMode ChooseToDoListFitMode(bool isTitle, bool isMultiLine, bool rightAligned)
    {
        if (isMultiLine)
            return NodeFitMode.WrapMultiLine;

        if (rightAligned)
            return NodeFitMode.PreserveLayout;

        return isTitle ? NodeFitMode.GrowSingleLine : NodeFitMode.PreserveLayout;
    }

    /// <summary>
    /// Splits dynamic runtime prefixes (PUA icon glyphs, bullets, level badges, whitespace) and
    /// trailing suffixes (progress counters such as <c>0/3</c>, <c>(1/5)</c>, <c>: 2/4</c>, or
    /// timers such as <c>14:25</c>) away from the translatable core text.
    /// </summary>
    public static (string Prefix, string Core, string Suffix) SplitAffixes(string input)
    {
        if (string.IsNullOrEmpty(input))
            return (string.Empty, string.Empty, string.Empty);

        var start = 0;
        var end = input.Length;

        // Peel leading whitespace, PUA icon characters, and bullet/list markers.
        while (start < end && IsLeadingMarker(input[start]))
            start++;

        // Peel optional leading level badge: "Lv. 90 ", "Lv90 ", "[90] ".
        start = SkipLeadingLevelBadge(input, start, end);

        // Peel trailing whitespace, progress counters ("0/3", "(1/5)", ": 2/4", "- 1/3"),
        // and timers ("14:25", "(05:00)", "01:23:45").
        while (end > start)
        {
            var nextEnd = StripOneTrailingSuffix(input, start, end);
            if (nextEnd == end)
                break;

            end = nextEnd;
        }

        // Trim any whitespace still sitting right before the stripped suffix so it stays in Suffix.
        while (end > start && char.IsWhiteSpace(input[end - 1]))
            end--;

        var prefix = start > 0 ? input[..start] : string.Empty;
        var core = end > start ? input[start..end] : string.Empty;
        var suffix = end < input.Length ? input[end..] : string.Empty;
        return (prefix, core, suffix);
    }

    internal delegate string? TranslateTextWithState<TState>(ref TState state, string text)
        where TState : allows ref struct;

    internal delegate bool ShouldAbortWithState<TState>(ref TState state)
        where TState : allows ref struct;

    private readonly record struct DelegateTranslateState(
        Func<string, string?> Translate,
        Func<bool>? ShouldAbort);

    private static string? InvokeDelegateTranslate(ref DelegateTranslateState state, string text)
        => state.Translate(text);

    private static bool InvokeDelegateAbort(ref DelegateTranslateState state)
        => state.ShouldAbort?.Invoke() == true;

    /// <summary>
    /// Attempts to translate a single line while preserving any runtime prefix/suffix affixes.
    /// Tries the full trimmed string first so titles naturally containing digits or parentheses
    /// match verbatim before affix stripping is attempted.
    /// </summary>
    public static bool TryTranslateWithAffixes(
        string input,
        Func<string, string?> translateCore,
        out string translated,
        Func<bool>? shouldAbort = null)
    {
        var state = new DelegateTranslateState(translateCore, shouldAbort);
        return TryTranslateWithAffixes(
            input,
            ref state,
            static (ref s, text) => InvokeDelegateTranslate(ref s, text),
            out translated,
            shouldAbort is not null ? static (ref s) => InvokeDelegateAbort(ref s) : null);
    }

    internal static bool TryTranslateWithAffixes<TState>(
        string input,
        ref TState state,
        TranslateTextWithState<TState> translateCore,
        out string translated,
        ShouldAbortWithState<TState>? shouldAbort = null)
        where TState : allows ref struct
    {
        translated = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var leadWs = 0;
        while (leadWs < input.Length && char.IsWhiteSpace(input[leadWs]))
            leadWs++;

        var trailWs = input.Length;
        while (trailWs > leadWs && char.IsWhiteSpace(input[trailWs - 1]))
            trailWs--;

        var fullCore = input[leadWs..trailWs];
        var direct = translateCore(ref state, fullCore);
        if (!string.IsNullOrEmpty(direct))
        {
            translated = leadWs == 0 && trailWs == input.Length
                ? direct
                : string.Concat(input.AsSpan(0, leadWs), direct, input.AsSpan(trailWs));
            return true;
        }

        if (shouldAbort is not null && shouldAbort(ref state))
            return false;

        var (prefix, core, suffix) = SplitAffixes(input);
        if (core.Length == 0 || string.Equals(core, fullCore, StringComparison.Ordinal))
            return false;

        var mapped = translateCore(ref state, core);
        if (string.IsNullOrEmpty(mapped))
            return false;

        translated = string.Concat(prefix, mapped, suffix);
        return true;
    }

    private const int MaxParagraphSpan = 6;

    /// <summary>
    /// Translates a potentially multi-line quest objective or journal block, trying the whole
    /// block first, then paragraph-level translation across blank-line breaks (<c>\r\r</c> /
    /// <c>\n\n</c>, including adjacent-paragraph spans for <c>_SEQ_</c> entries that contain
    /// internal blank lines such as <c>\n\n※...</c>), and finally line-by-line fallback while
    /// preserving line and paragraph breaks.
    /// </summary>
    public static bool TryTranslateMultiLine(
        string input,
        Func<string, string?> translateLine,
        out string translated,
        Func<bool>? shouldAbort = null)
    {
        var state = new DelegateTranslateState(translateLine, shouldAbort);
        return TryTranslateMultiLine(
            input,
            ref state,
            static (ref s, text) => InvokeDelegateTranslate(ref s, text),
            out translated,
            shouldAbort is not null ? static (ref s) => InvokeDelegateAbort(ref s) : null);
    }

    internal static bool TryTranslateMultiLine<TState>(
        string input,
        ref TState state,
        TranslateTextWithState<TState> translateLine,
        out string translated,
        ShouldAbortWithState<TState>? shouldAbort = null)
        where TState : allows ref struct
    {
        if (TryTranslateWithAffixes(input, ref state, translateLine, out translated, shouldAbort))
            return true;

        if ((shouldAbort is not null && shouldAbort(ref state)) || input.IndexOfAny(['\r', '\n']) < 0)
            return false;

        var paragraphs = SplitParagraphs(input);
        if (paragraphs.Count > 1)
            return TryTranslateParagraphs(paragraphs, ref state, translateLine, out translated, shouldAbort);

        return TryTranslateByLine(input, ref state, translateLine, out translated, shouldAbort);
    }

    private readonly record struct ParagraphSegment(string Text, int FollowingBreakCount);

    private static List<ParagraphSegment> SplitParagraphs(string input)
    {
        var paragraphs = new List<ParagraphSegment>();
        var paraStart = 0;
        var i = 0;
        while (i < input.Length)
        {
            if (input[i] is not ('\r' or '\n'))
            {
                i++;
                continue;
            }

            var breakStart = i;
            var breaks = 0;
            var afterLastBreak = i;
            var scan = i;

            while (scan < input.Length)
            {
                if (input[scan] == '\r')
                {
                    scan += scan + 1 < input.Length && input[scan + 1] == '\n' ? 2 : 1;
                    breaks++;
                    afterLastBreak = scan;
                }
                else if (input[scan] == '\n')
                {
                    scan++;
                    breaks++;
                    afterLastBreak = scan;
                }
                else if (input[scan] is ' ' or '\t')
                {
                    scan++;
                }
                else
                {
                    break;
                }
            }

            if (breaks >= 2)
            {
                paragraphs.Add(new ParagraphSegment(input[paraStart..breakStart], breaks));
                paraStart = afterLastBreak;
                i = afterLastBreak;
            }
            else
            {
                i = afterLastBreak;
            }
        }

        if (paraStart < input.Length || paragraphs.Count == 0)
            paragraphs.Add(new ParagraphSegment(input[paraStart..], 0));

        return paragraphs;
    }

    private static bool TryTranslateParagraphs<TState>(
        List<ParagraphSegment> paragraphs,
        ref TState state,
        TranslateTextWithState<TState> translateLine,
        out string translated,
        ShouldAbortWithState<TState>? shouldAbort)
        where TState : allows ref struct
    {
        var builder = new StringBuilder();
        var anyTranslated = false;
        var i = 0;

        while (i < paragraphs.Count)
        {
            if (shouldAbort is not null && shouldAbort(ref state))
            {
                translated = string.Empty;
                return false;
            }

            var current = paragraphs[i];
            if (string.IsNullOrWhiteSpace(current.Text))
            {
                builder.Append(current.Text);
                AppendNewLines(builder, current.FollowingBreakCount);
                i++;
                continue;
            }

            if (TryTranslateWithAffixes(current.Text, ref state, translateLine, out var singleTranslated, shouldAbort))
            {
                builder.Append(singleTranslated);
                AppendNewLines(builder, current.FollowingBreakCount);
                anyTranslated = true;
                i++;
                continue;
            }

            if (shouldAbort is not null && shouldAbort(ref state))
            {
                translated = string.Empty;
                return false;
            }

            var matchedSpan = false;
            var maxSpan = Math.Min(MaxParagraphSpan, paragraphs.Count - i);
            if (maxSpan >= 2)
            {
                var spanBuilder = new StringBuilder(current.Text);
                for (var spanLen = 2; spanLen <= maxSpan; spanLen++)
                {
                    var prev = paragraphs[i + spanLen - 2];
                    var next = paragraphs[i + spanLen - 1];
                    AppendNewLines(spanBuilder, prev.FollowingBreakCount);
                    spanBuilder.Append(next.Text);

                    // Skip re-testing the entire input block (already attempted before splitting).
                    if (i == 0 && spanLen == paragraphs.Count)
                        continue;

                    if (TryTranslateWithAffixes(spanBuilder.ToString(), ref state, translateLine, out var spanTranslated, shouldAbort))
                    {
                        builder.Append(spanTranslated);
                        AppendNewLines(builder, next.FollowingBreakCount);
                        anyTranslated = true;
                        i += spanLen;
                        matchedSpan = true;
                        break;
                    }

                    if (shouldAbort is not null && shouldAbort(ref state))
                    {
                        translated = string.Empty;
                        return false;
                    }
                }
            }

            if (matchedSpan)
                continue;

            if (current.Text.IndexOfAny(['\r', '\n']) >= 0
                && TryTranslateByLine(current.Text, ref state, translateLine, out var lineTranslated, shouldAbort))
            {
                builder.Append(lineTranslated);
                anyTranslated = true;
            }
            else
            {
                builder.Append(current.Text);
            }

            AppendNewLines(builder, current.FollowingBreakCount);
            i++;
        }

        if (!anyTranslated)
        {
            translated = string.Empty;
            return false;
        }

        translated = builder.ToString();
        return true;
    }

    private static bool TryTranslateByLine<TState>(
        string input,
        ref TState state,
        TranslateTextWithState<TState> translateLine,
        out string translated,
        ShouldAbortWithState<TState>? shouldAbort)
        where TState : allows ref struct
    {
        var builder = new StringBuilder(input.Length);
        var anyTranslated = false;
        var pos = 0;
        while (pos < input.Length)
        {
            if (shouldAbort is not null && shouldAbort(ref state))
            {
                translated = string.Empty;
                return false;
            }

            var nl = input.IndexOfAny(['\r', '\n'], pos);
            var lineEnd = nl < 0 ? input.Length : nl;
            var line = input[pos..lineEnd];

            if (!string.IsNullOrWhiteSpace(line) && TryTranslateWithAffixes(line, ref state, translateLine, out var lineTranslated, shouldAbort))
            {
                builder.Append(lineTranslated);
                anyTranslated = true;
            }
            else if (shouldAbort is not null && shouldAbort(ref state))
            {
                translated = string.Empty;
                return false;
            }
            else
            {
                builder.Append(line);
            }

            if (nl < 0)
                break;

            if (input[nl] == '\r' && nl + 1 < input.Length && input[nl + 1] == '\n')
            {
                builder.Append("\r\n");
                pos = nl + 2;
            }
            else
            {
                builder.Append(input[nl]);
                pos = nl + 1;
            }
        }

        if (!anyTranslated)
        {
            translated = string.Empty;
            return false;
        }

        translated = builder.ToString();
        return true;
    }

    private static void AppendNewLines(StringBuilder builder, int count)
    {
        for (var i = 0; i < count; i++)
            builder.Append('\n');
    }

    private static bool IsLeadingMarker(char c)
        => char.IsWhiteSpace(c)
           || (c >= '\uE000' && c <= '\uF8FF')
           || c is '•' or '・' or '·' or '▪' or '▫' or '▸' or '▹' or '◆' or '◇' or '-' or '–' or '—' or '*';

    private static int SkipLeadingLevelBadge(string input, int start, int end)
    {
        var remaining = end - start;
        if (remaining < 3)
            return start;

        // "[90] ..."
        if (input[start] == '[')
        {
            var i = start + 1;
            var digits = 0;
            while (i < end && IsAsciiDigit(input[i]))
            {
                i++;
                digits++;
            }

            if (digits is >= 1 and <= 3 && i < end && input[i] == ']')
            {
                i++;
                while (i < end && char.IsWhiteSpace(input[i]))
                    i++;

                if (i < end)
                    return i;
            }
        }

        // "Lv. 90 ..." or "Lv90 ..." or "LV 90 ..."
        if (remaining >= 4
            && (input[start] is 'L' or 'l')
            && (input[start + 1] is 'v' or 'V'))
        {
            var i = start + 2;
            if (i < end && input[i] == '.')
                i++;
            while (i < end && char.IsWhiteSpace(input[i]))
                i++;

            var digits = 0;
            while (i < end && IsAsciiDigit(input[i]))
            {
                i++;
                digits++;
            }

            if (digits is >= 1 and <= 3 && i < end && char.IsWhiteSpace(input[i]))
            {
                while (i < end && char.IsWhiteSpace(input[i]))
                    i++;

                if (i < end)
                    return i;
            }
        }

        return start;
    }

    private static int StripOneTrailingSuffix(string input, int start, int end)
    {
        var i = end;
        while (i > start && char.IsWhiteSpace(input[i - 1]))
            i--;

        if (i <= start)
            return end;

        var tokenEnd = i;
        var wrapped = false;
        char openBracket = '\0';
        if (input[i - 1] == ')')
        {
            wrapped = true;
            openBracket = '(';
            i--;
        }
        else if (input[i - 1] == ']')
        {
            wrapped = true;
            openBracket = '[';
            i--;
        }

        // Try counter: digits '/' digits (with optional spaces around '/')
        // or timer: digits ':' digits (optionally ':' digits)
        var innerEnd = i;
        while (innerEnd > start && char.IsWhiteSpace(input[innerEnd - 1]))
            innerEnd--;

        var sepPos = -1;
        var isCounter = false;
        var isTimer = false;
        var p = innerEnd;

        var rightDigits = 0;
        while (p > start && IsAsciiDigit(input[p - 1]))
        {
            p--;
            rightDigits++;
        }

        if (rightDigits > 0)
        {
            var beforeRight = p;
            while (beforeRight > start && char.IsWhiteSpace(input[beforeRight - 1]))
                beforeRight--;

            if (beforeRight > start && input[beforeRight - 1] == '/')
            {
                var beforeSlash = beforeRight - 1;
                while (beforeSlash > start && char.IsWhiteSpace(input[beforeSlash - 1]))
                    beforeSlash--;

                var leftDigits = 0;
                while (beforeSlash > start && IsAsciiDigit(input[beforeSlash - 1]))
                {
                    beforeSlash--;
                    leftDigits++;
                }

                if (leftDigits > 0)
                {
                    sepPos = beforeSlash;
                    isCounter = true;
                }
            }
            else if (beforeRight > start && input[beforeRight - 1] == ':' && rightDigits == 2)
            {
                var beforeColon = beforeRight - 1;
                var midDigits = 0;
                while (beforeColon > start && IsAsciiDigit(input[beforeColon - 1]))
                {
                    beforeColon--;
                    midDigits++;
                }

                if (midDigits is 1 or 2)
                {
                    var candidate = beforeColon;
                    if (midDigits == 2 && candidate > start && input[candidate - 1] == ':')
                    {
                        var beforeHourColon = candidate - 1;
                        var hourDigits = 0;
                        while (beforeHourColon > start && IsAsciiDigit(input[beforeHourColon - 1]))
                        {
                            beforeHourColon--;
                            hourDigits++;
                        }

                        if (hourDigits is 1 or 2)
                            candidate = beforeHourColon;
                    }

                    sepPos = candidate;
                    isTimer = true;
                }
            }
        }

        if (!isCounter && !isTimer)
            return end;

        var tokenStart = sepPos;
        if (wrapped)
        {
            while (tokenStart > start && char.IsWhiteSpace(input[tokenStart - 1]))
                tokenStart--;

            if (tokenStart <= start || input[tokenStart - 1] != openBracket)
                return end;

            tokenStart--;
        }
        else
        {
            // Unwrapped counter/timer must sit at a separator boundary (whitespace, ':', '：', '-', '—').
            if (tokenStart > start && !IsSuffixDelimiter(input[tokenStart - 1]))
                return end;
        }

        // Peel optional preceding separator punctuation (":", "：", "-") before the counter/timer.
        var trimmedStart = tokenStart;
        while (trimmedStart > start && char.IsWhiteSpace(input[trimmedStart - 1]))
            trimmedStart--;

        if (trimmedStart > start && input[trimmedStart - 1] is ':' or '：' or '-' or '–' or '—')
            trimmedStart--;

        return trimmedStart < tokenEnd ? trimmedStart : end;
    }

    /// <summary>
    /// Resolves static single-line <c>Addon</c> UI chrome labels inside <c>Journal</c> and
    /// <c>JournalDetail</c> (such as <c>Journal</c>, <c>Current</c>, <c>Complete</c>,
    /// <c>Quests</c>, <c>Allowances</c>, <c>Description</c>, <c>Objectives</c>, <c>Summary</c>,
    /// <c>Map</c>, and <c>Abandon</c>), rejecting multi-line text and pure numeric counters.
    /// </summary>
    public static bool TryResolveJournalChromeLabel(
        string? text,
        MenuLookup? menuLookup,
        TranslationStore? store,
        out string translated)
    {
        translated = string.Empty;
        if (string.IsNullOrWhiteSpace(text) || text.IndexOfAny(['\r', '\n']) >= 0)
            return false;

        var trimmed = text.Trim();
        if (!ContainsLetter(trimmed))
            return false;

        if (menuLookup is not null && menuLookup.TryResolveAddonLabel(trimmed, out var menuAddon)
            && !string.IsNullOrWhiteSpace(menuAddon)
            && !string.Equals(menuAddon, trimmed, StringComparison.Ordinal))
        {
            translated = menuAddon;
            return true;
        }

        if (store is not null && store.TryGetAddonLabel(trimmed, out var storeAddon)
            && !string.IsNullOrWhiteSpace(storeAddon)
            && !string.Equals(storeAddon, trimmed, StringComparison.Ordinal))
        {
            translated = storeAddon;
            return true;
        }

        return false;
    }

    private static bool ContainsLetter(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsLetter(text[i]))
                return true;
        }

        return false;
    }

    private static bool IsSuffixDelimiter(char c)
        => char.IsWhiteSpace(c) || c is ':' or '：' or '-' or '–' or '—';

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';
}
