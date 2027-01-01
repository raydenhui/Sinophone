using System.Text.Json;

using Lumina.Data;
using Lumina.Data.Structs;

namespace Sinophone.Fonts;

/// <summary>
/// One file inside a <c>.ttmp2</c> pack. <c>Offset</c> points at its SqPack file header inside
/// <c>TTMPD.mpd</c>, and <c>Size</c> is the compressed span from that header to the last block.
/// </summary>
public readonly record struct Ttmp2Entry(long Offset, long Size);

/// <summary>
/// Copies the font files out of a user-supplied pack into the plugin folder. The pack itself is
/// only read. The plugin ships no font data.
/// </summary>
public static class FontPackExtractor
{
    internal const string ManifestEntryName = "TTMPL.mpl";
    internal const string DataEntryName = "TTMPD.mpd";

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// Copies every required font file from <paramref name="sourcePath"/> into
    /// <paramref name="destinationDirectory"/>. The source is a <c>.ttmp2</c> file or a folder
    /// that holds the files, such as an unpacked mod.
    /// </summary>
    public static FontPackResult Extract(string sourcePath, string destinationDirectory)
        => Extract(sourcePath, destinationDirectory, validatePathDirectory: null);

    internal static FontPackResult Extract(
        string sourcePath,
        string destinationDirectory,
        string? validatePathDirectory)
    {
        try
        {
            if (Directory.Exists(sourcePath))
                return ExtractFolder(sourcePath, destinationDirectory, validatePathDirectory);

            if (File.Exists(sourcePath))
                return ExtractTtmp2(sourcePath, destinationDirectory, validatePathDirectory);

            return FontPackResult.Failure($"The font pack path does not exist: {sourcePath}");
        }
        catch (Exception ex)
        {
            return FontPackResult.Failure($"Could not read the font pack: {ex.Message}");
        }
    }

    private static FontPackResult ExtractTtmp2(
        string packPath,
        string destinationDirectory,
        string? validatePathDirectory)
    {
        using var archive = ZipFile.OpenRead(packPath);
        var manifest = FindEntry(archive, ManifestEntryName);
        if (manifest is null)
            return FontPackResult.Failure($"The font pack has no {ManifestEntryName} manifest.");

        Dictionary<string, Ttmp2Entry> entries;
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var stream = manifest.Open())
        {
            if (!TryParseManifest(stream, out entries, out var error, seenPaths))
                return FontPackResult.Failure(error);
        }

        var missing = MissingFiles(entries.Keys);
        if (missing.Count > 0)
        {
            var hint = UnsupportedPackHint(seenPaths);
            return hint is null ? MissingResult(missing) : FontPackResult.Failure(hint);
        }

        if (FontPackFiles.ExceedsAtlasLimit(seenPaths, out var maxAtlas, out var limit, out var isLobby))
            return ExceedsAtlasLimitResult(maxAtlas, limit, isLobby);

        var data = FindEntry(archive, DataEntryName);
        if (data is null)
            return FontPackResult.Failure($"The font pack has no {DataEntryName} data file.");

        Directory.CreateDirectory(destinationDirectory);
        var localPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var dataStream = data.Open();

        // A zip entry stream is forward-only, and the entries are byte ranges at arbitrary
        // offsets. Copy a non-seekable data file into memory so the ranges can be read in any
        // order. A stored entry of a real pack is about 25 MB.
        using var buffer = dataStream.CanSeek ? null : CopyToMemory(dataStream);
        Stream dataSource = buffer ?? dataStream;
        using var sqPack = new SqPackStream(dataSource, PlatformId.Win32);

        foreach (var (gamePath, entry) in entries)
        {
            if (!IsWithinDataBounds(entry.Offset, entry.Size, dataSource.Length))
            {
                return FontPackResult.Failure(
                    $"The font pack entry for {gamePath} points outside its data file.");
            }

            // TTMPD.mpd is an SqPack block container, not a flat blob: the entry is a file header
            // followed by compressed blocks. Copying the span would write a chunk of packed data
            // where the game expects a font file. The header is checked first so a pack that is
            // not an SqPack blob, or is truncated, is refused instead of allocating its claim.
            FileResource file;
            try
            {
                var info = sqPack.GetFileMetadata(entry.Offset);
                if (!IsSaneFileHeader(info, entry.Offset, dataSource.Length))
                {
                    return FontPackResult.Failure(
                        $"The font pack entry for {gamePath} is not a readable SqPack block.");
                }

                file = sqPack.ReadFile<FileResource>(entry.Offset);
            }
            catch (Exception ex)
            {
                return FontPackResult.Failure(
                    $"The font pack entry for {gamePath} could not be unpacked ({ex.Message}).");
            }

            var target = Path.Combine(destinationDirectory, FontPackFiles.NameOf(gamePath));
            File.WriteAllBytes(target, file.Data);
            localPaths[gamePath] = Path.GetFullPath(target);
        }

        return Validate(localPaths, validatePathDirectory);
    }

    internal const long MaxDataEntryBytes = 512L * 1024 * 1024;

    internal static bool IsWithinDataBounds(long offset, long size, long dataLength)
        => offset >= 0 && size > 0 && offset <= dataLength && size <= dataLength - offset;

    private static bool IsSaneFileHeader(SqPackFileInfo info, long offset, long dataLength)
    {
        // A font atlas is about 67 MB. The caps keep a corrupt header from claiming gigabytes.
        const uint maxRawSize = 512u * 1024 * 1024;
        const uint maxBlocks = 1_000_000;

        if (info.Type is not (FileType.Standard or FileType.Model or FileType.Texture))
            return false;

        if (info.RawFileSize is 0 or > maxRawSize || info.NumberOfBlocks is 0 or > maxBlocks)
            return false;

        return info.Size >= 0x18 && IsWithinDataBounds(offset, info.Size, dataLength);
    }

    /// <summary>
    /// The name the pack gives itself in its manifest, for the settings list. Null when the pack
    /// cannot be read or has no name.
    /// </summary>
    public static string? TryReadPackName(string packPath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(packPath);
            var manifest = FindEntry(archive, ManifestEntryName);
            if (manifest is null)
                return null;

            using var stream = manifest.Open();
            using var memory = CopyToMemory(stream);
            var jsonMemory = TrimBomMemory(memory);

            using var document = JsonDocument.Parse(jsonMemory);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !TryGetProperty(document.RootElement, "Name", out var name)
                || name.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var value = name.GetString()?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        catch
        {
            return null;
        }
    }

    private static FontPackResult ExtractFolder(
        string folder,
        string destinationDirectory,
        string? validatePathDirectory)
    {
        var filesByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            filesByName.TryAdd(Path.GetFileName(file), file);

        var missing = FontPackFiles.Required
            .Where(gamePath => !filesByName.ContainsKey(FontPackFiles.NameOf(gamePath)))
            .ToArray();
        if (missing.Length > 0)
        {
            var hint = UnsupportedPackHint(filesByName.Keys);
            return hint is null ? MissingResult(missing) : FontPackResult.Failure(hint);
        }

        var folderGamePaths = filesByName.Keys
            .Select(static name => $"common/font/{name.ToLowerInvariant()}");
        if (FontPackFiles.ExceedsAtlasLimit(folderGamePaths, out var maxAtlas, out var limit, out var isLobby))
            return ExceedsAtlasLimitResult(maxAtlas, limit, isLobby);

        Directory.CreateDirectory(destinationDirectory);
        var localPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (fileName, sourceFile) in filesByName)
        {
            var gamePath = $"common/font/{fileName.ToLowerInvariant()}";
            if (!FontPackFiles.IsSupported(gamePath))
                continue;

            var target = Path.Combine(destinationDirectory, fileName);
            CopyFile(sourceFile, target);
            localPaths[gamePath] = Path.GetFullPath(target);
        }

        return Validate(localPaths, validatePathDirectory);
    }

    /// <summary>
    /// Reads a TexTools manifest and keeps the entries that name a required font file. The
    /// format is a JSON object with a <c>SimpleModsList</c> array. Field names are matched
    /// without case, because packs written by other tools vary.
    /// </summary>
    public static bool TryParseManifest(
        Stream stream,
        out Dictionary<string, Ttmp2Entry> entries,
        out string error)
        => TryParseManifest(stream, out entries, out error, null);

    internal static bool TryParseManifest(
        Stream stream,
        out Dictionary<string, Ttmp2Entry> entries,
        out string error,
        ICollection<string>? seenPaths)
    {
        entries = new Dictionary<string, Ttmp2Entry>(StringComparer.OrdinalIgnoreCase);
        error = string.Empty;

        try
        {
            using var memory = CopyToMemory(stream);
            var jsonMemory = TrimBomMemory(memory);

            using var document = JsonDocument.Parse(jsonMemory);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !TryGetProperty(document.RootElement, "SimpleModsList", out var list)
                || list.ValueKind != JsonValueKind.Array)
            {
                error = $"The {ManifestEntryName} manifest lists no files.";
                return false;
            }

            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !TryGetProperty(item, "FullPath", out var pathElement)
                    || pathElement.ValueKind != JsonValueKind.String
                    || !TryGetProperty(item, "ModOffset", out var offsetElement)
                    || offsetElement.ValueKind != JsonValueKind.Number
                    || !TryGetProperty(item, "ModSize", out var sizeElement)
                    || sizeElement.ValueKind != JsonValueKind.Number)
                {
                    error = $"The {ManifestEntryName} manifest has an entry without a path, offset or size.";
                    return false;
                }

                var gamePath = FontPackFiles.Normalize(pathElement.GetString() ?? string.Empty);
                seenPaths?.Add(gamePath);
                if (!FontPackFiles.IsSupported(gamePath))
                    continue;

                entries[gamePath] = new Ttmp2Entry(offsetElement.GetInt64(), sizeElement.GetInt64());
            }

            return true;
        }
        catch (JsonException ex)
        {
            error = $"The {ManifestEntryName} manifest is not valid JSON: {ex.Message}";
            return false;
        }
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive archive, string name)
        => archive.GetEntry(name)
           ?? archive.Entries.FirstOrDefault(entry =>
               string.Equals(entry.FullName, name, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<string> MissingFiles(IEnumerable<string> provided)
    {
        var present = new HashSet<string>(provided, StringComparer.OrdinalIgnoreCase);
        return FontPackFiles.Required.Where(gamePath => !present.Contains(gamePath)).ToArray();
    }

    private static FontPackResult MissingResult(IReadOnlyList<string> missing)
        => FontPackResult.Failure(
            $"The font pack is missing {missing.Count} of the {FontPackFiles.Required.Count} font " +
            $"files the game loads. A partial pack garbles the fonts it leaves out. Missing: " +
            string.Join(", ", missing) + ".");

    private static FontPackResult ExceedsAtlasLimitResult(int maxAtlas, int limit, bool isLobby)
    {
        var prefix = isLobby ? "font_lobby" : "font";
        var scope = isLobby ? "lobby atlas textures" : "atlas textures";
        return FontPackResult.Failure(
            $"The font pack needs {maxAtlas} {scope}, but the game only loads " +
            $"{limit} ({prefix}1.tex–{prefix}{limit}.tex). Loading it would crash the game.");
    }

    /// <summary>
    /// A pack for the Chinese client replaces different font files, so on the global client it
    /// would leave the game font unchanged. Say that instead of only listing the missing files.
    /// </summary>
    private static string? UnsupportedPackHint(IEnumerable<string> provided)
    {
        var chineseClientPack = provided.Any(static path =>
            path.Contains("chnaxis", StringComparison.OrdinalIgnoreCase)
            || path.Contains("font_chn", StringComparison.OrdinalIgnoreCase));

        return chineseClientPack
            ? "This pack is for the Chinese client: it replaces chnaxis_*.fdt and font_chn_*.tex. " +
              "The global client loads common/font/axis_*.fdt and font1/font2.tex. Use a global-client " +
              "font pack or download the built-in Sinophone CJK font."
            : null;
    }

    private static FontPackResult Validate(
        Dictionary<string, string> localPaths,
        string? validatePathDirectory)
    {
        foreach (var (gamePath, localPath) in localPaths)
        {
            if (!File.Exists(localPath))
                return FontPackResult.Failure($"The font file for {gamePath} could not be written: {localPath}");

            var pathToCheck = validatePathDirectory is null
                ? localPath
                : Path.GetFullPath(Path.Combine(validatePathDirectory, FontPackFiles.NameOf(gamePath)));
            if (!FontPackFiles.FitsDescriptor(pathToCheck))
            {
                return FontPackResult.Failure(
                    "The plugin folder path is too long for the game's file name buffer. " +
                    "Move XIVLauncher's plugin configuration folder to a shorter path, or turn the font pack off.");
            }
        }

        return new FontPackResult(
            true,
            $"Loaded {localPaths.Count} font files from the pack.",
            localPaths);
    }

    internal static MemoryStream CopyToMemory(Stream stream, long maxBytes = MaxDataEntryBytes)
    {
        var memory = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                memory.Dispose();
                throw new InvalidDataException($"Font pack entry exceeds maximum supported size ({maxBytes / (1024 * 1024)} MiB).");
            }

            memory.Write(buffer, 0, read);
        }

        memory.Position = 0;
        return memory;
    }

    private static ReadOnlyMemory<byte> TrimBomMemory(MemoryStream memory)
    {
        var length = (int)memory.Length;
        var raw = memory.GetBuffer();
        var offset = raw.AsSpan(0, length).StartsWith(Utf8Bom) ? Utf8Bom.Length : 0;
        return new ReadOnlyMemory<byte>(raw, offset, length - offset);
    }

    private static void CopyFile(string source, string target)
    {
        var temporary = target + ".tmp";
        try
        {
            File.Copy(source, temporary, overwrite: true);
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}

/// <summary>The outcome of reading a pack: the local file for each game path, or a reason.</summary>
public sealed record FontPackResult(
    bool Success,
    string Message,
    IReadOnlyDictionary<string, string> LocalPaths)
{
    private static readonly IReadOnlyDictionary<string, string> NoPaths =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static FontPackResult Failure(string message) => new(false, message, NoPaths);
}
