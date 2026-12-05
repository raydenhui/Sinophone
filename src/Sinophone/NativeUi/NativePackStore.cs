using System.Security.Cryptography;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Loads the native pack for the selected variant. The pack is separate from the dialogue
/// artifact and is loaded on a worker task.
/// </summary>
public sealed class NativePackStore : IDisposable
{
    private readonly Configuration _configuration;
    private readonly string _directory;
    private readonly PluginLog _log;
    private readonly object _gate = new();

    private Task<PackLoad>? _pending;
    private ChineseVariant _loadedVariant;
    private bool _loadedFallback;
    private NativeArtifact? _artifact;
    private NativeArtifact? _fallbackArtifact;
    private NativeSheetIndex? _index;
    private NativeSheetIndex? _fallbackIndex;
    private string _hash = string.Empty;
    private string _fallbackHash = string.Empty;
    private string _status = "Native pack not loaded.";
    private DateTime _nextAttempt = DateTime.MinValue;
    private string _lastError = string.Empty;
    private bool _disposed;

    public NativePackStore(Configuration configuration, string pluginConfigDirectory, IPluginLog log)
    {
        _configuration = configuration;
        _directory = Path.Combine(pluginConfigDirectory, "native");
        _log = new PluginLog(log, configuration, LogCategory.Data);
    }

    public string Directory => _directory;

    public string PackPath => Path.Combine(_directory, FileName(_configuration.Variant));

    public NativeArtifact? Artifact => Volatile.Read(ref _artifact);

    /// <summary>The other variant's pack, loaded only when the user turns on the fallback.</summary>
    public NativeArtifact? FallbackArtifact => Volatile.Read(ref _fallbackArtifact);

    public NativeSheetIndex? Index => Volatile.Read(ref _index);

    public NativeSheetIndex? FallbackIndex => Volatile.Read(ref _fallbackIndex);

    public string Hash => Volatile.Read(ref _hash);

    public string FallbackHash => Volatile.Read(ref _fallbackHash);

    /// <summary>True after a load that asked for the fallback pack has finished.</summary>
    public bool FallbackAttempted => _loadedFallback;

    public string Status => Volatile.Read(ref _status);

    public bool IsLoaded => Artifact is not null;

    public static string FileName(ChineseVariant variant)
        => variant == ChineseVariant.Traditional
            ? "Sinophone.native.tc.json.gz"
            : "Sinophone.native.cn.json.gz";

    /// <summary>
    /// The pack file's SHA-256, or an empty string when the file is missing. Reads the file in
    /// a stream so a plugin load can find the prepared cache before the pack finishes loading.
    /// </summary>
    public string HashOfFile()
        => HashOfFile(_configuration.Variant);

    public string FallbackHashOfFile()
        => HashOfFile(_configuration.Variant == ChineseVariant.Traditional
            ? ChineseVariant.Simplified
            : ChineseVariant.Traditional);

    private string HashOfFile(ChineseVariant variant)
    {
        var path = Path.Combine(_directory, FileName(variant));
        try
        {
            if (!File.Exists(path))
                return string.Empty;

            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    /// <summary>Starts loading the pack when the variant changed or the first load failed.</summary>
    public void EnsureLoaded()
    {
        if (_disposed)
            return;

        lock (_gate)
        {
            if (_pending is not null)
                return;

            var useFallback = _configuration.UseFallbackVariant;
            var fallbackVariant = _configuration.Variant == ChineseVariant.Traditional
                ? ChineseVariant.Simplified
                : ChineseVariant.Traditional;
            var now = DateTime.UtcNow;
            var fallbackAppeared = false;
            if (IsLoaded && _loadedVariant == _configuration.Variant && _loadedFallback == useFallback)
            {
                if (!useFallback || _fallbackArtifact is not null || now < _nextAttempt)
                    return;

                fallbackAppeared = File.Exists(Path.Combine(_directory, FileName(fallbackVariant)));
                if (!fallbackAppeared)
                {
                    _nextAttempt = now + TimeSpan.FromSeconds(5);
                    return;
                }
            }

            if (!fallbackAppeared && now < _nextAttempt)
                return;

            _nextAttempt = now + TimeSpan.FromSeconds(5);
            var variant = _configuration.Variant;
            var path = Path.Combine(_directory, FileName(variant));
            Volatile.Write(ref _status, $"Loading {FileName(variant)}...");
            _pending = Task.Run(() => Load(variant, path, useFallback));
        }
    }

    /// <summary>Forces a load on the next call, for example after the user adds a pack.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _pending = null;
            _artifact = null;
            _fallbackArtifact = null;
            _index = null;
            _fallbackIndex = null;
            _hash = string.Empty;
            _fallbackHash = string.Empty;
            _loadedFallback = false;
            _nextAttempt = DateTime.MinValue;
            _lastError = string.Empty;
            _status = "Native pack will be reloaded.";
        }
    }

    /// <summary>Applies a finished load. Call from the game thread.</summary>
    public void Poll()
    {
        PackLoad? load = null;
        lock (_gate)
        {
            if (_pending is { IsCompleted: true })
            {
                load = _pending.IsCompletedSuccessfully
                    ? _pending.Result
                    : new PackLoad(null, null, string.Empty, _pending.Exception?.GetBaseException().Message ?? "load failed");

                _pending = null;
            }
        }

        if (load is null)
            return;

        if (load.Artifact is null)
        {
            Volatile.Write(ref _artifact, null);
            Volatile.Write(ref _fallbackArtifact, null);
            Volatile.Write(ref _index, null);
            Volatile.Write(ref _fallbackIndex, null);
            Volatile.Write(ref _hash, string.Empty);
            Volatile.Write(ref _fallbackHash, string.Empty);
            Volatile.Write(ref _status, load.Error);

            // The pack is retried every few seconds, so a missing or bad file must not warn
            // on every attempt. Only a new reason is worth a line.
            if (!string.Equals(_lastError, load.Error, StringComparison.Ordinal))
            {
                _lastError = load.Error;
                _log.Warning("Native pack: {Error}", load.Error);
            }

            return;
        }

        _lastError = string.Empty;

        Volatile.Write(ref _artifact, load.Artifact);
        Volatile.Write(ref _fallbackArtifact, load.FallbackArtifact);
        Volatile.Write(ref _index, load.Index);
        Volatile.Write(ref _fallbackIndex, load.FallbackIndex);
        Volatile.Write(ref _hash, load.Hash);
        Volatile.Write(ref _fallbackHash, load.FallbackHash);
        _loadedVariant = load.Variant;
        _loadedFallback = load.UsedFallback;
        Volatile.Write(
            ref _status,
            load.FallbackArtifact is null
                ? $"Loaded {FileName(load.Variant)}: {load.Artifact.Sheets.Count} sheet(s), {load.Index?.RowCount ?? 0} row(s)."
                : $"Loaded {FileName(load.Variant)} and its fallback: {load.Artifact.Sheets.Count} sheet(s), {load.Index?.RowCount ?? 0} row(s).");
        _log.Info("Native pack: {Status}", _status);
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_gate)
        {
            _pending = null;
            _artifact = null;
            _fallbackArtifact = null;
            _index = null;
            _fallbackIndex = null;
            _hash = string.Empty;
            _fallbackHash = string.Empty;
        }
    }

    private PackLoad Load(ChineseVariant variant, string path, bool useFallback)
    {
        try
        {
            if (!File.Exists(path))
                return new PackLoad(null, null, string.Empty, $"Native pack not found: {path}");

            var bytes = File.ReadAllBytes(path);
            var artifact = NativePack.LoadBytes(bytes);
            var index = NativeSheetIndex.Build(artifact);
            var hash = NativePack.ComputeHash(bytes);

            NativeArtifact? fallback = null;
            NativeSheetIndex? fallbackIndex = null;
            var fallbackHash = string.Empty;
            if (useFallback)
            {
                var fallbackVariant = variant == ChineseVariant.Traditional
                    ? ChineseVariant.Simplified
                    : ChineseVariant.Traditional;
                var fallbackPath = Path.Combine(_directory, FileName(fallbackVariant));
                if (File.Exists(fallbackPath))
                {
                    try
                    {
                        var fallbackBytes = File.ReadAllBytes(fallbackPath);
                        fallback = NativePack.LoadBytes(fallbackBytes);
                        fallbackIndex = NativeSheetIndex.Build(fallback);
                        fallbackHash = NativePack.ComputeHash(fallbackBytes);
                    }
                    catch (Exception ex)
                    {
                        // A bad fallback must not stop the selected variant from loading.
                        _log.Warning("Native pack fallback could not be read: {Error}", ex.Message);
                    }
                }
            }

            return new PackLoad(artifact, index, hash, string.Empty)
            {
                Variant = variant,
                UsedFallback = useFallback,
                FallbackArtifact = fallback,
                FallbackIndex = fallbackIndex,
                FallbackHash = fallbackHash,
            };
        }
        catch (Exception ex)
        {
            return new PackLoad(null, null, string.Empty, $"Native pack could not be read: {ex.Message}");
        }
    }

    private sealed record PackLoad(
        NativeArtifact? Artifact,
        NativeSheetIndex? Index,
        string Hash,
        string Error)
    {
        public ChineseVariant Variant { get; init; }

        public bool UsedFallback { get; init; }

        public NativeArtifact? FallbackArtifact { get; init; }

        public NativeSheetIndex? FallbackIndex { get; init; }

        public string FallbackHash { get; init; } = string.Empty;
    }
}
