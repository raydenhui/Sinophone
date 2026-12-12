using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Sinophone.Native;

/// <summary>Cached prepared-page paths and change state for one sheet in a bucket.</summary>
public sealed class PoolSheetEntry
{
    public List<string> Pages { get; set; } = [];
    public bool Changed { get; set; }
}

/// <summary>Persistent index of every sheet already prepared in one environment pool.</summary>
public sealed class PoolIndex
{
    public int FormatVersion { get; set; }
    public Dictionary<string, PoolSheetEntry> Sheets { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Skipped { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Active route manifest mapping game <c>.exd</c> paths to pooled files for one config.</summary>
public sealed class ActivePageManifest
{
    public string Key { get; set; } = string.Empty;
    public int FormatVersion { get; set; }
    public int Sheets { get; set; }
    public int Pages { get; set; }
    public List<string> Skipped { get; set; } = [];
    public List<string> Components { get; set; } = [];
    public Dictionary<string, string> Routes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Shared per-environment pool of prepared <c>.exd</c> pages plus lightweight config manifests.
/// Toggling components reuses already-built sheets from the pool instead of rebuilding them.
/// </summary>
public sealed class NativePagePool
{
    public const string BucketChinese = "z";
    public const string BucketBilingual = "b";

    private readonly string _configsRoot;
    private readonly string _indexPath;
    private readonly ConcurrentDictionary<string, NativePageCache> _caches = new(StringComparer.Ordinal);

    public NativePagePool(string environmentRoot)
    {
        Root = Path.GetFullPath(environmentRoot);
        _configsRoot = Path.Combine(Root, "configs");
        _indexPath = Path.Combine(Root, "pool.json");
        ChineseCache = new NativePageCache(Path.Combine(Root, BucketChinese));
        BilingualCache = new NativePageCache(Path.Combine(Root, BucketBilingual));
        _caches[BucketChinese] = ChineseCache;
        _caches[BucketBilingual] = BilingualCache;
    }

    public string Root { get; }

    public NativePageCache ChineseCache { get; }

    public NativePageCache BilingualCache { get; }

    public NativePageCache CacheFor(string bucket)
    {
        if (string.Equals(bucket, BucketBilingual, StringComparison.Ordinal))
            return BilingualCache;

        if (string.IsNullOrEmpty(bucket) || string.Equals(bucket, BucketChinese, StringComparison.Ordinal))
            return ChineseCache;

        if (!IsValidBucketName(bucket))
            throw new ArgumentException($"Invalid native page pool bucket name '{bucket}'.", nameof(bucket));

        return _caches.GetOrAdd(bucket, name => new NativePageCache(Path.Combine(Root, name)));
    }

    public static bool IsValidBucketName(string bucket)
    {
        if (string.IsNullOrEmpty(bucket) || bucket.Length > 32)
            return false;

        foreach (var ch in bucket)
        {
            if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_'))
                return false;
        }

        return true;
    }

    public static string EnvironmentDirectoryName(string environmentKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(environmentKey));
        return "p_" + Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant();
    }

    public static string ConfigFileName(string configKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(configKey));
        return Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant() + ".json";
    }

    public static string EntryKey(string bucket, string sheetName)
        => $"{bucket}:{sheetName}";

    public static string NormalizeGamePath(string gamePath)
        => gamePath.Replace('\\', '/').TrimStart('/');

    public static string RelativePoolPath(string bucket, string gamePath)
        => $"{bucket}/{NormalizeGamePath(gamePath)}";

    public PoolIndex LoadIndex(int expectedFormatVersion)
    {
        if (!File.Exists(_indexPath))
            return new PoolIndex { FormatVersion = expectedFormatVersion };

        try
        {
            var index = JsonSerializer.Deserialize<PoolIndex>(File.ReadAllText(_indexPath));
            if (index is null || index.FormatVersion != expectedFormatVersion)
                return new PoolIndex { FormatVersion = expectedFormatVersion };

            return index;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new PoolIndex { FormatVersion = expectedFormatVersion };
        }
    }

    public bool SaveIndex(PoolIndex index)
        => WriteAtomic(_indexPath, JsonSerializer.Serialize(index));

    public bool HasAllPages(string bucket, IReadOnlyList<string> gamePaths)
    {
        if (gamePaths.Count == 0)
            return false;

        var cache = CacheFor(bucket);
        foreach (var path in gamePaths)
        {
            if (!cache.TryGetPath(path, out _))
                return false;
        }

        return true;
    }

    public bool TryLoadManifest(
        string configKey,
        int expectedFormatVersion,
        out ActivePageManifest manifest,
        out Dictionary<string, string> routeMap,
        bool verifyFiles = true)
    {
        manifest = new ActivePageManifest();
        routeMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var path = Path.Combine(_configsRoot, ConfigFileName(configKey));
        if (!File.Exists(path))
            return false;

        try
        {
            var loaded = JsonSerializer.Deserialize<ActivePageManifest>(File.ReadAllText(path));
            if (loaded is null
                || loaded.FormatVersion != expectedFormatVersion
                || !string.Equals(loaded.Key, configKey, StringComparison.Ordinal)
                || loaded.Routes.Count == 0)
            {
                return false;
            }

            var resolvedRoutes = new Dictionary<string, string>(loaded.Routes.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var (gamePath, relativePoolPath) in loaded.Routes)
            {
                if (!TryResolveUnderRoot(relativePoolPath, out var localPath))
                    return false;

                if (verifyFiles && !File.Exists(localPath))
                    return false;

                resolvedRoutes[NormalizeGamePath(gamePath)] = localPath;
            }

            manifest = loaded;
            routeMap = resolvedRoutes;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    public bool SaveManifest(string configKey, ActivePageManifest manifest)
        => WriteAtomic(Path.Combine(_configsRoot, ConfigFileName(configKey)), JsonSerializer.Serialize(manifest));

    public bool Clear()
        => DeleteDirectoryQuietly(Root);

    public bool ClearAsync()
        => MoveAsideAndDeleteAsync(Root);

    /// <summary>
    /// Moves a directory aside with an O(1) rename and deletes the moved copy on a background task
    /// so callers on the game thread never block on recursive file deletion.
    /// </summary>
    public static bool MoveAsideAndDeleteAsync(string directory)
    {
        var trimmed = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.Length == 0 || !Directory.Exists(trimmed))
            return true;

        var trash = $"{trimmed}.deleting.{Guid.NewGuid():N}";
        try
        {
            Directory.Move(trimmed, trash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        _ = Task.Run(() => DeleteDirectoryQuietly(trash));
        return true;
    }

    public static void PruneOtherEnvironmentsAsync(string cacheRoot, string activeEnvironmentDirectoryName)
        => _ = Task.Run(() => PruneOtherEnvironments(cacheRoot, activeEnvironmentDirectoryName));

    private static bool DeleteDirectoryQuietly(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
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

    public static void PruneOtherEnvironments(string cacheRoot, string activeEnvironmentDirectoryName)
    {
        if (!Directory.Exists(cacheRoot))
            return;

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(cacheRoot))
            {
                var name = Path.GetFileName(directory);
                if (string.Equals(name, activeEnvironmentDirectoryName, StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private bool TryResolveUnderRoot(string relativePath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(relativePath))
            return false;

        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(static part => part is "." or ".."))
            return false;

        var candidate = Path.GetFullPath(Path.Combine(Root, Path.Combine(parts)));
        var prefix = Root.EndsWith(Path.DirectorySeparatorChar)
            ? Root
            : Root + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        fullPath = candidate;
        return true;
    }

    private static bool WriteAtomic(string destinationPath, string content)
    {
        try
        {
            var directory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temporary = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, content);
            File.Move(temporary, destinationPath, overwrite: true);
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
}
