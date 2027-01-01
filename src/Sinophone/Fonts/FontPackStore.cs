using System.Text.Json;

namespace Sinophone.Fonts;

/// <summary>One added font pack: the folder it lives in, the name the settings show, and any Latin-only families.</summary>
public sealed record FontPackInfo(
    string Id,
    string Name,
    int FileCount,
    IReadOnlyList<string>? SmallInGameFamilies = null)
{
    public IReadOnlyList<string> SmallInGameFamilyList => SmallInGameFamilies ?? [];
}

/// <summary>The outcome of adding or adopting a pack, so the settings can say what went wrong.</summary>
public sealed record FontPackImport(bool Success, FontPackInfo? Pack, string Message)
{
    public static FontPackImport Ok(FontPackInfo pack, string message) => new(true, pack, message);

    public static FontPackImport Failure(string message) => new(false, null, message);
}

/// <summary>
/// The font packs the user added. A pack is imported once and kept as its extracted files under
/// the plugin config folder, so the game never depends on the downloaded <c>.ttmp2</c> staying
/// where it was. Adding, listing and removing packs is all this class does; the service builds
/// the file redirect from the active pack's folder.
/// </summary>
public sealed class FontPackStore
{
    internal const string InfoFileName = "pack.json";
    internal const string PacksDirectoryName = "fontPacks";

    private const int MaxIdLength = 60;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _root;
    private int _version;

    public FontPackStore(string pluginConfigDirectory)
        => _root = Path.Combine(pluginConfigDirectory, PacksDirectoryName);

    /// <summary>Where the packs live.</summary>
    public string Root => _root;

    /// <summary>Monotonically incremented whenever a pack is added, adopted, or removed.</summary>
    public int Version => Volatile.Read(ref _version);

    /// <summary>
    /// Every added pack, sorted by name. A folder without its info file is still listed under its
    /// folder name, so a broken pack can be removed.
    /// </summary>
    public IReadOnlyList<FontPackInfo> List()
    {
        if (!Directory.Exists(_root))
            return [];

        IEnumerable<string> directories;
        try
        {
            directories = Directory.EnumerateDirectories(_root).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        var packs = new List<FontPackInfo>();
        foreach (var directory in directories)
        {
            try
            {
                var id = Path.GetFileName(directory);
                if (id.StartsWith('.'))
                    continue;

                var files = FontPackFiles.LocalPathsForFolder(directory);
                var coverage = FontPackCoverage.AnalyzePaths(files);
                packs.Add(new FontPackInfo(id, ReadName(directory) ?? id, files.Count, coverage.SmallInGameFamilies));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Skip unreadable pack folders so valid packs remain visible.
            }
        }

        return packs.OrderBy(pack => pack.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Removes leftover hidden staging directories from interrupted downloads or imports.</summary>
    internal void PruneStaleTempDirectories(string? keepDirectory = null)
    {
        if (!Directory.Exists(_root))
            return;

        string? keepFull = string.IsNullOrEmpty(keepDirectory) ? null : Path.GetFullPath(keepDirectory);
        string[] directories;
        try
        {
            directories = Directory.GetDirectories(_root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var directory in directories)
        {
            var name = Path.GetFileName(directory);
            if (!name.StartsWith(".download-", StringComparison.OrdinalIgnoreCase)
                && !name.StartsWith(".import-", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (keepFull is not null && string.Equals(Path.GetFullPath(directory), keepFull, StringComparison.OrdinalIgnoreCase))
                continue;

            TryDelete(directory);
        }
    }

    /// <summary>The folder a pack's files live in, or null when it is not there.</summary>
    public string? GetFolder(string id)
    {
        var folder = Resolve(id);
        return folder is not null && Directory.Exists(folder) ? folder : null;
    }

    /// <summary>The name a pack shows, or null when the pack is not there.</summary>
    public string? GetName(string id)
    {
        var folder = GetFolder(id);
        return folder is null ? null : ReadName(folder) ?? id;
    }

    /// <summary>
    /// Copies a <c>.ttmp2</c> into a new pack folder and extracts its fonts there. The folder is
    /// removed again when the pack cannot be read, so a failed import leaves nothing behind.
    /// </summary>
    public FontPackImport Import(string sourcePath)
    {
        var source = sourcePath.Trim().Trim('"');
        if (Directory.Exists(source))
            return FontPackImport.Failure("Choose a .ttmp2 file, not a folder.");

        if (!File.Exists(source))
            return FontPackImport.Failure($"The font pack file does not exist: {source}");

        var name = FontPackExtractor.TryReadPackName(source)
                   ?? Path.GetFileNameWithoutExtension(source);
        var id = CreateId(name);

        // Extract into a hidden folder and move it into place at the end, so the settings never
        // list a pack that is still being written.
        var staging = Path.Combine(_root, ".import-" + Guid.NewGuid().ToString("N")[..8]);
        var target = Path.Combine(_root, id);

        try
        {
            Directory.CreateDirectory(_root);
            Directory.CreateDirectory(staging);
            var extracted = FontPackExtractor.Extract(source, staging, validatePathDirectory: target);
            if (!extracted.Success)
            {
                TryDelete(staging);
                return FontPackImport.Failure(extracted.Message);
            }

            var coverage = FontPackCoverage.AnalyzePaths(extracted.LocalPaths);
            WriteName(staging, name);
            Directory.Move(staging, target);
            Interlocked.Increment(ref _version);
            return FontPackImport.Ok(
                new FontPackInfo(id, name, extracted.LocalPaths.Count, coverage.SmallInGameFamilies),
                $"Added {name}: {extracted.LocalPaths.Count} files.");
        }
        catch (Exception ex)
        {
            TryDelete(staging);
            return FontPackImport.Failure($"The font pack could not be added ({ex.Message}).");
        }
    }

    /// <summary>
    /// Takes over an already extracted folder, such as the old single staging folder. The folder
    /// is moved, not copied, so the disk does not hold two copies of a pack.
    /// </summary>
    public FontPackImport Adopt(string folder, string name)
    {
        if (!Directory.Exists(folder))
            return FontPackImport.Failure($"The font folder does not exist: {folder}");

        var rawGamePaths = Directory.EnumerateFiles(folder)
            .Select(static file => $"common/font/{Path.GetFileName(file).ToLowerInvariant()}")
            .ToArray();
        if (FontPackFiles.ExceedsAtlasLimit(rawGamePaths, out var maxAtlas, out var limit, out var isLobby))
        {
            var prefix = isLobby ? "font_lobby" : "font";
            var scope = isLobby ? "lobby atlas textures" : "atlas textures";
            return FontPackImport.Failure(
                $"The font pack needs {maxAtlas} {scope}, but the game only loads " +
                $"{limit} ({prefix}1.tex–{prefix}{limit}.tex). Loading it would crash the game.");
        }

        var files = FontPackFiles.LocalPathsForFolder(folder);
        var missing = FontPackFiles.MissingRequired(files);
        if (missing.Count > 0)
        {
            return FontPackImport.Failure(
                $"The font folder is missing {missing.Count} of the {FontPackFiles.Required.Count} " +
                $"required files. Missing: {string.Join(", ", missing)}.");
        }

        var id = CreateId(name);
        var target = Path.Combine(_root, id);
        foreach (var gamePath in files.Keys)
        {
            var finalPath = Path.GetFullPath(Path.Combine(target, FontPackFiles.NameOf(gamePath)));
            if (!FontPackFiles.FitsDescriptor(finalPath))
            {
                return FontPackImport.Failure(
                    "The plugin folder path is too long for the game's file name buffer. " +
                    "Move XIVLauncher's plugin configuration folder to a shorter path, or turn the font pack off.");
            }
        }

        try
        {
            var coverage = FontPackCoverage.AnalyzePaths(files);
            Directory.CreateDirectory(_root);
            Directory.Move(folder, target);
            WriteName(target, name);
            Interlocked.Increment(ref _version);
            return FontPackImport.Ok(
                new FontPackInfo(id, name, files.Count, coverage.SmallInGameFamilies),
                $"Added {name}: {files.Count} files.");
        }
        catch (Exception ex)
        {
            return FontPackImport.Failure($"The font folder could not be moved ({ex.Message}).");
        }
    }

    /// <summary>Deletes a pack and its files. Removing an unknown pack is not an error.</summary>
    public bool Remove(string id)
    {
        var folder = Resolve(id);
        if (folder is null || !Directory.Exists(folder))
            return false;

        TryDelete(folder);
        Interlocked.Increment(ref _version);
        return true;
    }

    private string CreateId(string name)
    {
        var slug = Slug(name);
        var id = slug;
        for (var suffix = 2; Directory.Exists(Path.Combine(_root, id)); ++suffix)
            id = $"{slug} ({suffix})";

        return id;
    }

    /// <summary>A folder name safe on every file system, short enough to leave room for paths.</summary>
    internal static string Slug(string name)
    {
        var builder = new System.Text.StringBuilder(name.Length);
        foreach (var character in name)
        {
            if (char.IsLetterOrDigit(character) || character is ' ' or '-' or '_')
                builder.Append(character);
            else
                builder.Append('_');
        }

        var slug = builder.ToString().Trim().Trim('.');
        while (slug.Contains("  ", StringComparison.Ordinal))
            slug = slug.Replace("  ", " ", StringComparison.Ordinal);

        if (slug.Length > MaxIdLength)
            slug = slug[..MaxIdLength].TrimEnd();

        return slug.Length == 0 ? "font-pack" : slug;
    }

    /// <summary>
    /// Resolves an id to a folder under the store, or null when the id would leave it. The id
    /// comes from the configuration file, so it is not trusted as a path.
    /// </summary>
    private string? Resolve(string id)
    {
        if (string.IsNullOrWhiteSpace(id)
            || id.Contains('/')
            || id.Contains('\\')
            || id.Contains("..", StringComparison.Ordinal)
            || id == "."
            || Path.IsPathRooted(id))
        {
            return null;
        }

        var folder = Path.GetFullPath(Path.Combine(_root, id));
        var root = Path.GetFullPath(_root);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
            root += Path.DirectorySeparatorChar;
        return folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? folder : null;
    }

    private static string? ReadName(string folder)
    {
        var info = Path.Combine(folder, InfoFileName);
        if (!File.Exists(info))
            return null;

        try
        {
            var stored = JsonSerializer.Deserialize<PackInfoFile>(File.ReadAllBytes(info), JsonOptions);
            var name = stored?.Name?.Trim();
            return string.IsNullOrEmpty(name) ? null : name;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteName(string folder, string name)
        => File.WriteAllBytes(
            Path.Combine(folder, InfoFileName),
            JsonSerializer.SerializeToUtf8Bytes(new PackInfoFile(name), JsonOptions));

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch
        {
            // A file the game still holds open is cleaned up on the next remove.
        }
    }

    private sealed record PackInfoFile(string Name);
}
