namespace Sinophone.Diagnostics;

/// <summary>
/// Resolves an event yield against a handler's <c>LuaTexts</c> map. Kept pure so it can be unit
/// tested without the game.
/// </summary>
internal static class YieldIdentity
{
    /// <summary>Default maximum age in milliseconds for a yield to qualify a Talk line.</summary>
    public const long DefaultMaxAgeMs = 5_000;

    /// <summary>The Lua text whose map key is the yield id, or null when the map has no entry.</summary>
    public static LuaTextLine? Find(YieldRecord yield, IReadOnlyList<LuaTextLine>? lines)
    {
        if (lines is null)
            return null;

        foreach (var line in lines)
        {
            if (line.RowId == yield.YieldId)
                return line;
        }

        return null;
    }

    /// <summary>
    /// The exact line when the yield id names it and the game's own template could have drawn the
    /// displayed text. A different text means the key was reused, so the caller keeps the fallback.
    /// A pure-wildcard template is rejected so it can never match a stale yield.
    /// </summary>
    public static bool TryResolve(
        YieldRecord yield,
        IReadOnlyList<LuaTextLine>? lines,
        string displayed,
        out LuaTextLine line)
    {
        line = default;

        if (Find(yield, lines) is not { } found)
            return false;

        if (!ScriptTextTemplate.CanIdentify(found.Template))
            return false;

        var normalized = MacroNormalizer.NormalizeKey(displayed);
        if (normalized.Length == 0 || !ScriptTextTemplate.Matches(found.Template, normalized))
            return false;

        line = found;
        return true;
    }

    /// <summary>
    /// Walks newest-first yields and returns the first fresh entry matching the handler's event id
    /// (and scene when both are non-negative) whose <c>LuaTexts[yieldId]</c> template identifies
    /// and matches <paramref name="displayed"/>.
    /// </summary>
    public static bool TryResolveFromHistory(
        IReadOnlyList<YieldRecord> yields,
        uint eventId,
        short handlerScene,
        IReadOnlyList<LuaTextLine>? lines,
        string displayed,
        long nowMs,
        out LuaTextLine line,
        out YieldRecord matchedYield,
        long maxAgeMs = DefaultMaxAgeMs)
    {
        line = default;
        matchedYield = default!;

        if (yields.Count == 0 || lines is null || lines.Count == 0 || string.IsNullOrWhiteSpace(displayed))
            return false;

        foreach (var yield in yields)
        {
            if (IsStale(yield, nowMs, maxAgeMs))
                continue;

            if (yield.EventId != eventId)
                continue;

            if (handlerScene >= 0 && yield.Scene >= 0 && yield.Scene != handlerScene)
                continue;

            if (TryResolve(yield, lines, displayed, out line))
            {
                matchedYield = yield;
                return true;
            }
        }

        return false;
    }

    /// <summary>True when at least one non-stale yield exists for <paramref name="eventId"/>.</summary>
    public static bool HasFreshYieldForEvent(
        IReadOnlyList<YieldRecord> yields,
        uint eventId,
        long nowMs,
        long maxAgeMs = DefaultMaxAgeMs)
    {
        foreach (var yield in yields)
        {
            if (yield.EventId == eventId && !IsStale(yield, nowMs, maxAgeMs))
                return true;
        }

        return false;
    }

    private static bool IsStale(YieldRecord yield, long nowMs, long maxAgeMs)
        => nowMs > 0 && (nowMs - yield.Timestamp > maxAgeMs || yield.Timestamp > nowMs + maxAgeMs);
}
