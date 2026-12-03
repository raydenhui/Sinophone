namespace Sinophone.Fonts;

/// <summary>What kind of file a font pack entry is for CJK coverage checks.</summary>
public enum FontFileKind
{
    Texture,
    TextTable,
    DigitTable,
}

/// <summary>One font file's size and whether it is too small to hold CJK glyphs.</summary>
public sealed record FontFileCoverage(
    string GamePath,
    string FileName,
    long Size,
    FontFileKind Kind,
    bool IsSmall);

/// <summary>
/// Coverage summary for a font pack. A pack whose in-game text tables are small leaves window
/// titles, tabs, or HUD labels as the missing-glyph mark even when dialogue renders.
/// </summary>
public sealed record FontPackCoverageReport(
    IReadOnlyList<FontFileCoverage> Files,
    IReadOnlyList<string> SmallInGameFamilies,
    IReadOnlyList<string> SmallLobbyFamilies)
{
    public int SmallTableCount => Files.Count(static file => file.IsSmall);

    public bool HasSmallTables => SmallTableCount > 0;

    public bool HasSmallInGameTables => SmallInGameFamilies.Count > 0;
}

/// <summary>
/// Checks whether a font pack's glyph tables are large enough to carry CJK glyphs.
/// </summary>
/// <remarks>
/// A CJK glyph table in FFXIV is roughly 340–460 KB, while a Latin-only table is under 40 KB.
/// Five tables (<c>jupiter_45</c>, <c>jupiter_90</c>, and <c>meidinger_16/20/40</c>) hold only
/// damage or bar numbers in the game and stay small even in a full CJK pack.
/// </remarks>
public static class FontPackCoverage
{
    /// <summary>Minimum byte size expected of a text <c>.fdt</c> table that carries CJK glyphs.</summary>
    public const long CjkTableFloor = 100_000;

    public static FontFileKind Classify(string gamePath)
    {
        var name = FontPackFiles.NameOf(FontPackFiles.Normalize(gamePath));
        if (name.EndsWith(".tex", StringComparison.Ordinal))
            return FontFileKind.Texture;

        var stem = name.EndsWith("_lobby.fdt", StringComparison.Ordinal)
            ? name[..^"_lobby.fdt".Length]
            : name.EndsWith(".fdt", StringComparison.Ordinal)
                ? name[..^".fdt".Length]
                : name;

        if (stem is "jupiter_45" or "jupiter_90" || stem.StartsWith("meidinger_", StringComparison.Ordinal))
            return FontFileKind.DigitTable;

        return FontFileKind.TextTable;
    }

    public static bool IsLobby(string gamePath)
        => FontPackFiles.NameOf(FontPackFiles.Normalize(gamePath))
            .EndsWith("_lobby.fdt", StringComparison.Ordinal);

    public static string FamilyOf(string gamePath)
    {
        var name = FontPackFiles.NameOf(FontPackFiles.Normalize(gamePath));
        var separator = name.IndexOf('_');
        return separator > 0 ? name[..separator] : Path.GetFileNameWithoutExtension(name);
    }

    public static FontPackCoverageReport Analyze(IReadOnlyDictionary<string, long> sizesByGamePath)
    {
        var files = new List<FontFileCoverage>(sizesByGamePath.Count);
        var smallInGame = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var smallLobby = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (gamePath, size) in sizesByGamePath.OrderBy(
                     static pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var normalized = FontPackFiles.Normalize(gamePath);
            var fileName = FontPackFiles.NameOf(normalized);
            var kind = Classify(normalized);
            var isSmall = kind switch
            {
                FontFileKind.TextTable => size < CjkTableFloor,
                FontFileKind.DigitTable => size <= 0,
                _ => false,
            };

            files.Add(new FontFileCoverage(normalized, fileName, size, kind, isSmall));
            if (!isSmall)
                continue;

            var family = FamilyOf(normalized);
            if (IsLobby(normalized))
                smallLobby.Add(family);
            else
                smallInGame.Add(family);
        }

        return new FontPackCoverageReport(files, smallInGame.ToArray(), smallLobby.ToArray());
    }

    public static FontPackCoverageReport AnalyzePaths(IReadOnlyDictionary<string, string> localPaths)
    {
        var sizes = new Dictionary<string, long>(localPaths.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (gamePath, localPath) in localPaths)
            sizes[gamePath] = File.Exists(localPath) ? new FileInfo(localPath).Length : 0;

        return Analyze(sizes);
    }

    public static FontPackCoverageReport AnalyzeFolder(string folder)
        => AnalyzePaths(FontPackFiles.LocalPathsForFolder(folder));
}
