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
    /// True when a game path is a required font file or an optional lobby font file from a
    /// global pack.
    /// </summary>
    public static bool IsSupported(string gamePath)
    {
        var normalized = Normalize(gamePath);
        if (RequiredSet.Contains(normalized))
            return true;

        return normalized.StartsWith("common/font/", StringComparison.Ordinal)
               && (normalized.EndsWith("_lobby.fdt", StringComparison.Ordinal)
                   || (normalized.StartsWith("common/font/font_lobby", StringComparison.Ordinal)
                       && normalized.EndsWith(".tex", StringComparison.Ordinal)));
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
