namespace Sinophone.Diagnostics;

/// <summary>
/// The Phase 1 rule for the yield fix, kept pure so it can be tested before the live probe proves
/// that <c>LuaTexts[yieldId]</c> is the displayed line. Nothing calls it from the lookup yet.
/// </summary>
/// <remarks>
/// The live probe is <see cref="TalkContextProbe"/>. When it shows that the yield id names the map
/// entry, <c>TalkEventReader</c> can put the returned key and row id in <c>DialogueContext</c> and
/// the existing row-id trust path resolves it without an English compare.
/// </remarks>
internal static class YieldIdentity
{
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

        var normalized = MacroNormalizer.NormalizeKey(displayed);
        if (normalized.Length == 0 || !ScriptTextTemplate.Matches(found.Template, normalized))
            return false;

        line = found;
        return true;
    }
}
