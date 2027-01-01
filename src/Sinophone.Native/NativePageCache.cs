namespace Sinophone.Native;

/// <summary>
/// A cache key for prepared pages. Every input that changes page bytes belongs here.
/// </summary>
public static class NativePageCacheKey
{
    public static string Build(
        string gameVersion,
        string variant,
        string packHash,
        int formatVersion,
        IEnumerable<string> components)
    {
        var parts = new List<string>
        {
            Part(gameVersion),
            Part(variant),
            Part(packHash),
            Part(formatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };

        foreach (var component in components.OrderBy(static value => value, StringComparer.Ordinal))
            parts.Add(Part(component));

        return string.Join("|", parts);
    }

    /// <summary>
    /// A length prefix keeps two inputs from joining into one key, such as <c>a|bc</c> and
    /// <c>ab|c</c>.
    /// </summary>
    private static string Part(string value) => $"{value.Length}:{value}";
}

/// <summary>
/// Stores prepared EXD pages under the plugin's config folder.
/// </summary>
/// <remarks>
/// The game asks the file thread for a page; the hook must only read a file that is already
/// there. Building a page in that path would stall the game.
/// </remarks>
public sealed class NativePageCache
{
    private readonly string _root;

    public NativePageCache(string root)
    {
        _root = Path.GetFullPath(root);
    }

    public string Root => _root;

    public bool TryRead(string gamePath, out byte[] data)
    {
        data = [];
        if (!TryResolve(gamePath, out var path) || !File.Exists(path))
            return false;

        try
        {
            data = File.ReadAllBytes(path);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public bool TryGetPath(string gamePath, out string path)
        => TryResolve(gamePath, out path) && File.Exists(path);

    /// <summary>Writes a page. A failed write never leaves a partial file in place.</summary>
    public bool Write(string gamePath, ReadOnlySpan<byte> data)
        => TryResolve(gamePath, out var path) && WriteAtomicBytes(path, data);

    /// <summary>Deletes one prepared page. Used when a component is not served.</summary>
    public bool Delete(string gamePath)
    {
        if (!TryResolve(gamePath, out var path))
            return false;

        try
        {
            if (File.Exists(path))
                File.Delete(path);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public int CountFiles()
    {
        if (!Directory.Exists(_root))
            return 0;

        try
        {
            return Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
                .Count(static path => !path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Removes the prepared pages. Used by the probe and by a version change.</summary>
    public bool Clear()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool TryResolve(string gamePath, out string path)
        => TryResolveUnderRoot(_root, gamePath, out path);

    internal static bool TryResolveUnderRoot(string root, string relativePath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(relativePath))
            return false;

        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (normalized.Length == 0)
            return false;

        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(static part => part is "." or ".."))
            return false;

        var candidate = Path.GetFullPath(Path.Combine(root, Path.Combine(parts)));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        fullPath = candidate;
        return true;
    }

    internal static bool WriteAtomicBytes(string destinationPath, ReadOnlySpan<byte> data)
    {
        string? temporary = null;
        try
        {
            var directory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            // Preparation can be cancelled and restarted while an old page is still being
            // written, so two writes must not share one temporary file.
            temporary = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, destinationPath, overwrite: true);
            return true;
        }
        catch (IOException)
        {
            TryDeleteTemporary(temporary);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            TryDeleteTemporary(temporary);
            return false;
        }
    }

    internal static bool WriteAtomicText(string destinationPath, string content)
    {
        string? temporary = null;
        try
        {
            var directory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            temporary = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, content);
            File.Move(temporary, destinationPath, overwrite: true);
            return true;
        }
        catch (IOException)
        {
            TryDeleteTemporary(temporary);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            TryDeleteTemporary(temporary);
            return false;
        }
    }

    private static void TryDeleteTemporary(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
