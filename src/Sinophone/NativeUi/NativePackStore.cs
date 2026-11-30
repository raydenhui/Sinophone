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
    private NativeArtifact? _artifact;
    private NativeSheetIndex? _index;
    private string _hash = string.Empty;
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

    public NativeSheetIndex? Index => Volatile.Read(ref _index);

    public string Hash => Volatile.Read(ref _hash);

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
    {
        var path = PackPath;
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

            if (IsLoaded && _loadedVariant == _configuration.Variant)
                return;

            if (DateTime.UtcNow < _nextAttempt)
                return;

            _nextAttempt = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            var variant = _configuration.Variant;
            var path = Path.Combine(_directory, FileName(variant));
            Volatile.Write(ref _status, $"Loading {FileName(variant)}...");
            _pending = Task.Run(() => Load(variant, path));
        }
    }

    /// <summary>Forces a load on the next call, for example after the user adds a pack.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _pending = null;
            _artifact = null;
            _index = null;
            _hash = string.Empty;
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
            Volatile.Write(ref _index, null);
            Volatile.Write(ref _hash, string.Empty);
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
        Volatile.Write(ref _index, load.Index);
        Volatile.Write(ref _hash, load.Hash);
        _loadedVariant = load.Variant;
        Volatile.Write(
            ref _status,
            $"Loaded {FileName(load.Variant)}: {load.Artifact.Sheets.Count} sheet(s), {load.Index?.RowCount ?? 0} row(s).");
        _log.Info("Native pack: {Status}", _status);
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_gate)
        {
            _pending = null;
            _artifact = null;
            _index = null;
        }
    }

    private PackLoad Load(ChineseVariant variant, string path)
    {
        try
        {
            if (!File.Exists(path))
                return new PackLoad(null, null, string.Empty, $"Native pack not found: {path}");

            var bytes = File.ReadAllBytes(path);
            var artifact = NativePack.LoadBytes(bytes);
            var index = NativeSheetIndex.Build(artifact);
            var hash = NativePack.ComputeHash(bytes);
            return new PackLoad(artifact, index, hash, string.Empty) { Variant = variant };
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
    }
}
