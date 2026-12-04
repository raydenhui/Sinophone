namespace Sinophone.Fonts;

/// <summary>
/// The game font files a pack must replace.
/// </summary>
/// <remarks>
/// The fonts share the two atlas files, so an <c>.fdt</c> left at its original points into an
/// atlas that was re-laid out. Numbers and titles would draw wrong glyphs. A pack must replace
/// the whole set or none of it.
/// </remarks>
public static class FontPackFiles
{
    /// <summary>The longest file path the game's file descriptor can hold.</summary>
    public const int MaxLocalPathLength = 260;

    /// <summary>
    /// The highest numbered atlas texture the global client loads in-game (<c>font1.tex</c>–<c>font7.tex</c>).
    /// A pack that spills into <c>font8.tex</c> or higher leaves glyphs pointing at an unloaded
    /// texture slot and crashes <c>AtkFontAnalyzerRenderer</c>.
    /// </summary>
    public const int MaxAtlasTextures = 7;

    /// <summary>
    /// The highest numbered atlas texture the global client loads on the title screen and character
    /// select lobby (<c>font_lobby1.tex</c>–<c>font_lobby6.tex</c>). Lobby fonts have one fewer
    /// texture slot than in-game fonts.
    /// </summary>
    public const int MaxLobbyAtlasTextures = 6;

    /// <summary>
    /// Every font file the global client loads, in the order the font pack lists them.
    /// </summary>
    public static IReadOnlyList<string> Required { get; } =
    [
        "common/font/axis_12.fdt",
        "common/font/axis_14.fdt",
        "common/font/axis_18.fdt",
        "common/font/axis_36.fdt",
        "common/font/axis_96.fdt",
        "common/font/jupiter_16.fdt",
        "common/font/jupiter_20.fdt",
        "common/font/jupiter_23.fdt",
        "common/font/jupiter_45.fdt",
        "common/font/jupiter_46.fdt",
        "common/font/jupiter_90.fdt",
        "common/font/meidinger_16.fdt",
        "common/font/meidinger_20.fdt",
        "common/font/meidinger_40.fdt",
        "common/font/miedingermid_10.fdt",
        "common/font/miedingermid_12.fdt",
        "common/font/miedingermid_14.fdt",
        "common/font/miedingermid_18.fdt",
        "common/font/miedingermid_36.fdt",
        "common/font/trumpgothic_184.fdt",
        "common/font/trumpgothic_23.fdt",
        "common/font/trumpgothic_34.fdt",
        "common/font/trumpgothic_68.fdt",
        "common/font/font1.tex",
        "common/font/font2.tex",
    ];

    private static readonly HashSet<string> RequiredSet = new(Required, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Normalizes a pack path or a game path to the form the game uses: forward slashes and
    /// lower case.
    /// </summary>
    public static string Normalize(string path)
        => path.Replace('\\', '/').Trim().TrimStart('/').ToLowerInvariant();

    /// <summary>True when a game path is one of the files a pack has to replace.</summary>
    public static bool IsRequired(string gamePath)
        => RequiredSet.Contains(Normalize(gamePath));

    /// <summary>
    /// True when a game path is a required font file, an extra in-game atlas texture
    /// (<c>font3.tex</c>–<c>font7.tex</c>), or an optional lobby font file from a global pack.
    /// </summary>
    public static bool IsSupported(string gamePath)
    {
        var normalized = Normalize(gamePath);
        if (RequiredSet.Contains(normalized))
            return true;

        if (!normalized.StartsWith("common/font/", StringComparison.Ordinal))
            return false;

        if (normalized.EndsWith("_lobby.fdt", StringComparison.Ordinal))
            return true;

        var inGameAtlas = TryGetInGameAtlasIndex(normalized);
        if (inGameAtlas is >= 1 and <= MaxAtlasTextures)
            return true;

        var lobbyAtlas = TryGetLobbyAtlasIndex(normalized);
        return lobbyAtlas is >= 1 and <= MaxLobbyAtlasTextures;
    }

    /// <summary>
    /// Returns the 1-based atlas index for <c>common/font/font{N}.tex</c>, or null for any other path.
    /// </summary>
    public static int? TryGetInGameAtlasIndex(string gamePath)
        => TryParseNumberedTexture(Normalize(gamePath), "common/font/font");

    /// <summary>
    /// Returns the 1-based atlas index for <c>common/font/font_lobby{N}.tex</c>, or null for any other path.
    /// </summary>
    public static int? TryGetLobbyAtlasIndex(string gamePath)
        => TryParseNumberedTexture(Normalize(gamePath), "common/font/font_lobby");

    /// <summary>
    /// Returns the 1-based atlas index for <c>common/font/font{N}.tex</c> or
    /// <c>common/font/font_lobby{N}.tex</c>, or null for any other path.
    /// </summary>
    public static int? TryGetAtlasIndex(string gamePath)
    {
        var normalized = Normalize(gamePath);
        return TryParseNumberedTexture(normalized, "common/font/font")
               ?? TryParseNumberedTexture(normalized, "common/font/font_lobby");
    }

    /// <summary>
    /// True when any path in <paramref name="gamePaths"/> references an atlas texture beyond the
    /// game's limit (7 for <c>font{N}.tex</c>, 6 for <c>font_lobby{N}.tex</c>).
    /// </summary>
    public static bool ExceedsAtlasLimit(IEnumerable<string> gamePaths, out int maxAtlasIndex)
        => ExceedsAtlasLimit(gamePaths, out maxAtlasIndex, out _, out _);

    /// <summary>
    /// True when any path in <paramref name="gamePaths"/> exceeds the in-game or lobby atlas limit,
    /// returning the offending index, the limit that was exceeded, and whether it was a lobby atlas.
    /// </summary>
    public static bool ExceedsAtlasLimit(
        IEnumerable<string> gamePaths,
        out int maxAtlasIndex,
        out int limit,
        out bool isLobby)
    {
        var maxInGame = 0;
        var maxLobby = 0;
        foreach (var path in gamePaths)
        {
            var normalized = Normalize(path);
            var inGame = TryParseNumberedTexture(normalized, "common/font/font");
            if (inGame is not null && inGame.Value > maxInGame)
                maxInGame = inGame.Value;

            var lobby = TryParseNumberedTexture(normalized, "common/font/font_lobby");
            if (lobby is not null && lobby.Value > maxLobby)
                maxLobby = lobby.Value;
        }

        if (maxInGame > MaxAtlasTextures)
        {
            maxAtlasIndex = maxInGame;
            limit = MaxAtlasTextures;
            isLobby = false;
            return true;
        }

        if (maxLobby > MaxLobbyAtlasTextures)
        {
            maxAtlasIndex = maxLobby;
            limit = MaxLobbyAtlasTextures;
            isLobby = true;
            return true;
        }

        maxAtlasIndex = Math.Max(maxInGame, maxLobby);
        limit = MaxAtlasTextures;
        isLobby = false;
        return false;
    }

    /// <summary>True when <paramref name="gamePaths"/> already contains any title/lobby font file.</summary>
    public static bool HasLobbyFiles(IEnumerable<string> gamePaths)
    {
        foreach (var path in gamePaths)
        {
            var normalized = Normalize(path);
            if (!normalized.StartsWith("common/font/", StringComparison.Ordinal))
                continue;

            if (normalized.EndsWith("_lobby.fdt", StringComparison.Ordinal)
                || TryParseNumberedTexture(normalized, "common/font/font_lobby") is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Maps an in-game font path (<c>axis_12.fdt</c>, <c>font1.tex</c>) to its title/lobby
    /// counterpart (<c>axis_12_lobby.fdt</c>, <c>font_lobby1.tex</c>), or null when the path is
    /// already a lobby path or not a supported in-game font file.
    /// </summary>
    public static string? ToLobbyGamePath(string inGamePath)
    {
        var normalized = Normalize(inGamePath);
        if (!normalized.StartsWith("common/font/", StringComparison.Ordinal))
            return null;

        if (normalized.EndsWith(".fdt", StringComparison.Ordinal)
            && !normalized.EndsWith("_lobby.fdt", StringComparison.Ordinal))
        {
            return normalized[..^".fdt".Length] + "_lobby.fdt";
        }

        var inGameAtlas = TryParseNumberedTexture(normalized, "common/font/font");
        return inGameAtlas is >= 1 and <= MaxLobbyAtlasTextures
            ? $"common/font/font_lobby{inGameAtlas.Value}.tex"
            : null;
    }

    /// <summary>
    /// When a pack replaces only the in-game font set and fits within the lobby's
    /// <see cref="MaxLobbyAtlasTextures"/>-texture limit, adds redirect aliases for the matching
    /// <c>*_lobby.fdt</c> and <c>font_lobby{N}.tex</c> paths so title screen and lobby text use the
    /// same CJK font. A pack that already ships lobby files is left untouched so two different atlas
    /// layouts are never mixed.
    /// </summary>
    public static IReadOnlyDictionary<string, string> WithLobbyFallback(
        IReadOnlyDictionary<string, string> localPaths,
        out bool aliasedLobby)
    {
        aliasedLobby = false;
        if (localPaths.Count == 0 || HasLobbyFiles(localPaths.Keys))
            return localPaths;

        var maxInGameAtlas = 0;
        foreach (var path in localPaths.Keys)
        {
            var index = TryGetInGameAtlasIndex(path);
            if (index is not null && index.Value > maxInGameAtlas)
                maxInGameAtlas = index.Value;
        }

        if (maxInGameAtlas == 0 || maxInGameAtlas > MaxLobbyAtlasTextures)
            return localPaths;

        var merged = new Dictionary<string, string>(localPaths.Count * 2, StringComparer.OrdinalIgnoreCase);
        foreach (var (gamePath, localPath) in localPaths)
            merged[gamePath] = localPath;

        foreach (var (gamePath, localPath) in localPaths)
        {
            var lobbyPath = ToLobbyGamePath(gamePath);
            if (lobbyPath is not null && merged.TryAdd(lobbyPath, localPath))
                aliasedLobby = true;
        }

        return merged;
    }

    private static int? TryParseNumberedTexture(string normalized, string prefix)
    {
        if (!normalized.StartsWith(prefix, StringComparison.Ordinal)
            || !normalized.EndsWith(".tex", StringComparison.Ordinal))
        {
            return null;
        }

        var digits = normalized.AsSpan(prefix.Length, normalized.Length - prefix.Length - ".tex".Length);
        if (digits.IsEmpty)
            return null;

        foreach (var ch in digits)
        {
            if (ch is < '0' or > '9')
                return null;
        }

        return int.TryParse(digits, out var index) && index > 0 ? index : null;
    }

    /// <summary>The file name of a game path, without its folders.</summary>
    public static string NameOf(string gamePath)
        => gamePath[(gamePath.LastIndexOf('/') + 1)..];

    /// <summary>
    /// Every supported font file in a folder, by game path. A folder that does not exist gives
    /// an empty map.
    /// </summary>
    public static Dictionary<string, string> LocalPathsForFolder(string folder)
    {
        var localPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(folder))
            return localPaths;

        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var gamePath = $"common/font/{Path.GetFileName(file).ToLowerInvariant()}";
            if (IsSupported(gamePath))
                localPaths[gamePath] = Path.GetFullPath(file);
        }

        return localPaths;
    }

    /// <summary>The game paths from <see cref="Required"/> that a set of files does not replace.</summary>
    public static IReadOnlyList<string> MissingRequired(IReadOnlyDictionary<string, string> localPaths)
        => Required.Where(gamePath => !localPaths.ContainsKey(gamePath)).ToArray();

    /// <summary>True when the local path fits the game's fixed file descriptor buffer.</summary>
    public static bool FitsDescriptor(string localPath) => localPath.Length < MaxLocalPathLength;
}
