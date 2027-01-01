namespace Sinophone.Native;

/// <summary>
/// Sheet lists the pack builder can use as a preset. Keep the list in one place so the plugin
/// rules and the data build do not drift.
/// </summary>
public static class NativeSheetCatalog
{
    /// <summary>
    /// Script-dump folders whose pages the game can show in a Talk surface. A page is a sheet
    /// such as <c>quest/006/ClsAlc350_00647</c>; its second string column is the spoken text.
    /// </summary>
    public static IReadOnlyList<string> ScriptRoots { get; } =
    [
        "content",
        "custom",
        "cut_scene",
        "dungeon",
        "guild_order",
        "leve",
        "opening",
        "quest",
        "raid",
        "shop",
        "story",
        "system",
        "transport",
        "warp",
    ];

    private static readonly string[] ScriptRootPrefixes = ScriptRoots
        .Select(static root => root + "/")
        .ToArray();

    /// <summary>True for a script page such as <c>quest/006/ClsAlc350_00647</c>.</summary>
    public static bool IsScriptSheet(string sheet)
    {
        foreach (var prefix in ScriptRootPrefixes)
        {
            if (sheet.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
