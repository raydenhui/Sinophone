using System.Collections.Concurrent;
using Sinophone.Display;
using Sinophone.Native;
using Action = System.Action;

namespace Sinophone.NativeUi;

/// <summary>What the settings tab shows about native pages.</summary>
public sealed record NativePageStatus(
    bool Enabled,
    bool PackLoaded,
    bool Preparing,
    bool Serving,
    int Sheets,
    int Pages,
    string Message,
    string PackPath,
    string CachePath,
    string? Error);

/// <summary>
/// Prepares native pages from the pack and the live target data, then serves them through the
/// game's file reader.
/// </summary>
/// <remarks>
/// Preparation runs on a worker task and writes a cache keyed by the game version, variant, pack
/// hash, and the enabled sheet rules. Only a complete cache is served. A missing pack, a failed
/// preparation, or a hook failure leaves <see cref="NativeUiRuntime.Serving"/> false, so the
/// existing handlers keep translating.
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed partial class NativePageService : IDisposable
{
    // Bump when the page bytes or the page file names change, so a stale cache is rebuilt. It also
    // retires a cache that a safer check would no longer write: a served page can crash the game at
    // startup, so the old pages must stop being served before anything else runs.
    private const int FormatVersion = 22;

    internal readonly record struct EarlyInstallState(
        bool KeyDirty,
        string LastKey,
        string AttemptedKey,
        string LastRawVersion,
        string LastFallbackRawVersion);

    private static readonly HashSet<int> ScriptDisplaySlots = [1];

    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IDataManager _dataManager;
    private readonly IGameInteropProvider _interop;
    private readonly ISigScanner _sigScanner;
    private readonly NativeRawDataStore _rawStore;
    private readonly PluginLog _log;
    private readonly ExdCacheReloader _exdReloader;
    private readonly string _cacheRoot;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, byte> _loggedReads = new(StringComparer.OrdinalIgnoreCase);

    private GameFileRedirectHook? _hook;
    private readonly GameFileRedirectResolver _resolver = new();
    private readonly NativePageApplyState _applyState = new();
    private readonly NativePagePoolQueue _poolQueue = new();
    private Task<PrepareResult>? _prepareTask;
    private CancellationTokenSource? _prepareCancellation;
    private ActivePageManifest? _servingManifest;

    private bool HasActivePrepare
    {
        get
        {
            lock (_gate)
                return _prepareTask is not null;
        }
    }
    private string _attemptedKey = string.Empty;
    private string _lastKey = string.Empty;
    private bool _keyDirty = true;
    private string _lastRawVersion = string.Empty;
    private string _lastFallbackRawVersion = string.Empty;
    private DateTime _nextGubalCheck;
    private DateTime _nextPrepareAttempt;
    private bool _gubalLoaded;
    private NativePageStatus _status;
    private string? _cachedGameVersion;
    private bool _disposed;
    private bool _restartPending;
    private bool _sessionLocked;
    private string _startupServingKey = string.Empty;
    private string _startupPoolDirectoryName = string.Empty;
    private bool _rebuiltSinceStartup;

    public NativePageService(
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        IDataManager dataManager,
        IGameInteropProvider interop,
        ISigScanner sigScanner,
        IFramework framework,
        NativeRawDataStore rawStore,
        IPluginLog log)
    {
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _dataManager = dataManager;
        _interop = interop;
        _sigScanner = sigScanner;
        _rawStore = rawStore;
        _log = new PluginLog(log, configuration, LogCategory.Data);
        _exdReloader = new ExdCacheReloader(framework, _log);
        _cacheRoot = Path.Combine(pluginInterface.GetPluginConfigDirectory(), "native", "pages");
        _status = new NativePageStatus(
            false,
            false,
            false,
            false,
            0,
            0,
            "Native pages are off.",
            rawStore.Root,
            string.Empty,
            null);
    }

    public NativePageStatus Status => Volatile.Read(ref _status);

    /// <summary>True when a page-relevant setting differs from the running session and requires a game restart.</summary>
    public bool RestartPending
        => Volatile.Read(ref _restartPending)
           || NativeUiPolicy.AnySurfacePendingRestart(_configuration);

    /// <summary>True when page settings were edited and are waiting for Apply game pages (prepare for restart).</summary>
    public bool HasPendingChanges
        => _applyState.HasPendingChanges(
            _applyState.DesiredKey,
            _configuration.Enabled && (_configuration.NativeUiEnabled || _configuration.PageAllSheets));

    /// <summary>
    /// Locks live page routing to the startup state. Later edits still prepare updated page caches
    /// on disk for the next launch without swapping live routes or flushing EXD caches mid-session.
    /// </summary>
    public void LockSession()
        => _sessionLocked = true;

    /// <summary>Raised on runtime route swaps so handlers can refresh displayed text.</summary>
    public event Action? RoutesApplied;

    public NativeRawDataStore RawStore => _rawStore;

    /// <summary>The running game version the raw archive must match.</summary>
    public string TargetGameVersion => GameVersion();

    /// <summary>Called from Plugin.OnTick. Polls the ixion store and starts or finishes preparation.</summary>
    public void Tick()
    {
        if (_disposed)
            return;

        PollPreparation();

        var rawVersion = _rawStore.Source is not null ? _rawStore.Version : string.Empty;
        var fallbackRawVersion = _rawStore.IsFallbackReady() ? _rawStore.FallbackVersion : string.Empty;
        if (!string.Equals(_lastRawVersion, rawVersion, StringComparison.Ordinal)
            || !string.Equals(_lastFallbackRawVersion, fallbackRawVersion, StringComparison.Ordinal))
        {
            _lastRawVersion = rawVersion;
            _lastFallbackRawVersion = fallbackRawVersion;
            _keyDirty = true;
        }

        if (!_configuration.Enabled || (!_configuration.NativeUiEnabled && !_configuration.PageAllSheets))
        {
            _applyState.SetDesiredKey(string.Empty);
            _applyState.MarkSettingsChanged(false, false);
            if (_sessionLocked && NativeUiRuntime.Serving)
            {
                CancelPreparation();
                _keyDirty = false;
                SetStatus(Status with
                {
                    Preparing = false,
                    Serving = true,
                    Message = "Game pages will turn off after restart.",
                });
                return;
            }

            Stop("Native pages are off.");
            return;
        }

        if (DateTime.UtcNow >= _nextGubalCheck)
        {
            _gubalLoaded = GubalLoaded();
            _nextGubalCheck = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        }

        if (_gubalLoaded)
        {
            if (_sessionLocked && NativeUiRuntime.Serving)
            {
                CancelPreparation();
                SetStatus(Status with
                {
                    Preparing = false,
                    Serving = true,
                    Message = "Gubal is loaded. Native pages will stay off after restart so two .exd redirects do not fight.",
                });
                return;
            }

            Stop("Gubal is loaded. Native pages stay off so two .exd redirects do not fight.");
            return;
        }

        if (_rawStore.Source is null && (!_configuration.UseFallbackVariant || _rawStore.FallbackSource is null))
        {
            if (!NativeUiRuntime.Serving
                && (Status.PackLoaded || !string.Equals(Status.Message, _rawStore.Status, StringComparison.Ordinal)))
            {
                SetStatus(new NativePageStatus(
                    true,
                    false,
                    false,
                    false,
                    0,
                    0,
                    _rawStore.Status,
                    _rawStore.Root,
                    string.Empty,
                    _rawStore.Error));
            }

            return;
        }

        if (_configuration.UseFallbackVariant && _rawStore.FallbackSource is null && _rawStore.IsBusy)
        {
            SetStatus(new NativePageStatus(
                true,
                true,
                false,
                NativeUiRuntime.Serving,
                0,
                0,
                "Loading fallback ixion archive...",
                _rawStore.Root,
                string.Empty,
                null));
            return;
        }

        if (!_keyDirty)
            return;

        var rules = NativeUiPolicy.EnabledRules(_configuration);
        if (rules.Count == 0 && !NativeUiPolicy.IsComponentEnabled(_configuration, NativeComponent.Others))
        {
            _applyState.SetDesiredKey(string.Empty);
            _keyDirty = false;
            if (_applyState.AwaitingManualApply && _applyState.ServingKey.Length > 0)
                return;

            if (_sessionLocked && NativeUiRuntime.Serving)
            {
                CancelPreparation();
                _applyState.MarkServing(string.Empty);
                SetStatus(Status with
                {
                    Preparing = false,
                    Serving = true,
                    Message = "Game pages will turn off after restart.",
                });
                return;
            }

            _applyState.MarkSettingsChanged(false, false);
            Stop("No native component is enabled.");
            return;
        }

        var envKey = BuildEnvironmentKey();
        var key = BuildKey(rules, envKey);
        _applyState.SetDesiredKey(key);
        _keyDirty = false;

        if (_applyState.AwaitingManualApply)
            return;

        if (key != _lastKey)
        {
            _lastKey = key;
            _attemptedKey = string.Empty;
            _nextPrepareAttempt = DateTime.MinValue;
            if (HasActivePrepare)
            {
                CancelPreparation();
                _keyDirty = true;
                return;
            }
        }

        if ((_hook is not null || _sessionLocked)
            && string.Equals(_applyState.ServingKey, key, StringComparison.Ordinal))
        {
            return;
        }

        if (DateTime.UtcNow < _nextPrepareAttempt)
        {
            // A failed prepare is retried after a delay, not on every tick.
            _keyDirty = true;
            return;
        }

        if (!HasActivePrepare && _attemptedKey != key && _applyState.ShouldPrepare(key, enabled: true))
        {
            _attemptedKey = key;
            StartPreparation(envKey, key, rules);
        }
        else if (!HasActivePrepare && _attemptedKey != key)
        {
            _attemptedKey = key;
            SetStatus(new NativePageStatus(
                true,
                true,
                false,
                NativeUiRuntime.Serving,
                0,
                0,
                "Native pages need preparation. Press Rebuild page cache to build them.",
                _rawStore.Root,
                EnvironmentDirectory(envKey),
                null));
        }
    }

    /// <summary>
    /// Installs the file hook during plugin load, before the game reads its sheets. The game reads
    /// some sheets at startup, so a hook installed on the first tick arrives too late for them.
    /// </summary>
    public void InstallEarly()
    {
        if (_disposed || !_configuration.Enabled || (!_configuration.NativeUiEnabled && !_configuration.PageAllSheets))
            return;

        // Tick refuses to run while Gubal is loaded, but boot reads happen before the first
        // tick. Both redirects must not be active at the same time.
        if (GubalLoaded())
        {
            _gubalLoaded = true;
            return;
        }

        var rawVersion = _rawStore.Source is not null ? _rawStore.Version : string.Empty;
        if (rawVersion.Length == 0)
            return;

        var rules = NativeUiPolicy.EnabledRules(_configuration);
        if (rules.Count == 0 && !NativeUiPolicy.IsComponentEnabled(_configuration, NativeComponent.Others))
            return;

        var fallbackRawVersion = _rawStore.IsFallbackReady() ? _rawStore.FallbackVersion : string.Empty;
        var envKey = BuildEnvironmentKey(rawVersion, fallbackRawVersion);
        var key = BuildKey(rules, envKey);
        _applyState.SetDesiredKey(key);

        var pool = new NativePagePool(EnvironmentDirectory(envKey));
        var manifestLoaded = pool.TryLoadManifest(key, FormatVersion, out var manifest, out var routes, verifyFiles: false)
                             && AllRoutesFitDescriptor(routes);
        var hookEnabled = manifestLoaded
                          && Enable(key, pool, manifest, routes, rules, isStartup: true);

        var earlyState = ComputeEarlyInstallState(key, rawVersion, fallbackRawVersion, manifestLoaded, hookEnabled);
        _keyDirty = earlyState.KeyDirty;
        _lastKey = earlyState.LastKey;
        _attemptedKey = earlyState.AttemptedKey;
        _lastRawVersion = earlyState.LastRawVersion;
        _lastFallbackRawVersion = earlyState.LastFallbackRawVersion;

        if (!manifestLoaded)
            _log.Debug("Native pages: no prepared cache at load; the first tick will prepare one.");
        else if (!hookEnabled)
            _log.Warning("Native pages: early hook failed at load; the first tick will retry.");
        else
            _log.Debug("Native pages: installed the early hook at plugin load from the prepared cache.");
    }

    internal static EarlyInstallState ComputeEarlyInstallState(
        string key,
        string rawVersion,
        string fallbackRawVersion,
        bool manifestLoaded,
        bool hookEnabled)
        => manifestLoaded && hookEnabled
            ? new EarlyInstallState(false, key, key, rawVersion, fallbackRawVersion)
            : new EarlyInstallState(true, string.Empty, string.Empty, string.Empty, string.Empty);

    internal static bool ShouldTranslateSchema(ExhSchema schema)
        => schema.HasLanguages && schema.StringColumns.Length > 0;

    /// <summary>
    /// Updates staged state after settings change. Editing component modes defers rebuilding/swapping
    /// until the user clicks Apply game pages once pages have already been active.
    /// </summary>
    public void ApplySettings(bool pageSettingsChanged = false)
    {
        var enabled = _configuration.Enabled
                      && (_configuration.NativeUiEnabled || _configuration.PageAllSheets);
        RefreshDesiredKey(enabled);
        _applyState.MarkSettingsChanged(pageSettingsChanged, enabled);

        if (pageSettingsChanged)
            _log.Info("Native pages: page settings changed (awaitingApply={Pending}).", _applyState.AwaitingManualApply);

        _keyDirty = true;
    }

    /// <summary>Applies staged game-page changes using existing cached pools when available.</summary>
    public void ApplyPendingChanges()
    {
        var enabled = _configuration.Enabled
                      && (_configuration.NativeUiEnabled || _configuration.PageAllSheets);
        RefreshDesiredKey(enabled);

        if (!string.Equals(_applyState.DesiredKey, _applyState.ServingKey, StringComparison.Ordinal)
            && enabled)
        {
            _restartPending = true;
        }

        _applyState.ApplyNow();
        _attemptedKey = string.Empty;
        _nextPrepareAttempt = DateTime.MinValue;
        _keyDirty = true;
        _log.Info("Native pages: applying staged game-page configuration.");
    }

    public IReadOnlyCollection<string> GetActiveRoutedSheets()
    {
        var sheets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in _resolver.Snapshot().Keys)
        {
            var sheet = ExdCacheFlushPolicy.ExtractSheetName(path);
            if (sheet is not null)
                sheets.Add(sheet);
        }

        return sheets.OrderBy(static name => name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public Task<ExdCacheFlushSummary> FlushRingBufferCachesAsync(IEnumerable<string>? extraSheets = null)
    {
        var sheets = new HashSet<string>(GetActiveRoutedSheets(), StringComparer.OrdinalIgnoreCase);
        if (extraSheets is not null)
        {
            foreach (var sheet in extraSheets)
            {
                if (!string.IsNullOrWhiteSpace(sheet))
                    sheets.Add(sheet.Trim());
            }
        }

        _loggedReads.Clear();
        _hook?.ClearLoggedMisses();
        return _exdReloader.FlushRingBufferSheetsAsync(sheets);
    }

    /// <summary>Re-enables automatic preparation from the existing pool without wiping it.</summary>
    public void ResumeAutoPrepare()
    {
        _applyState.ApplyNow();
        _keyDirty = true;
        _nextPrepareAttempt = DateTime.MinValue;
    }

    internal static bool ComputeRequiresRestart(
        bool rebuiltSinceStartup,
        string preparedKey,
        string startupServingKey)
        => rebuiltSinceStartup || !string.Equals(preparedKey, startupServingKey, StringComparison.Ordinal);

    /// <summary>Marks raw data updated so preparation rebuilds without stopping live startup pages.</summary>
    public void OnRawDataUpdated()
    {
        _applyState.ApplyNow();
        _attemptedKey = string.Empty;
        _nextPrepareAttempt = DateTime.MinValue;
        _keyDirty = true;
    }

    /// <summary>Rebuilds the current environment pool from scratch, for example after a pack change.</summary>
    public void RequestPreparation()
    {
        _log.Info("Native pages: rebuild preparation requested; restart pending.");
        Volatile.Write(ref _restartPending, true);
        _rebuiltSinceStartup = true;
        _applyState.RequestRebuild();
        _keyDirty = true;
        _nextPrepareAttempt = DateTime.MinValue;
        _attemptedKey = string.Empty;
        _lastKey = string.Empty;
        CancelPreparation();

        var envDir = EnvironmentDirectory(BuildEnvironmentKey());
        var startupDir = _startupPoolDirectoryName;
        if (_sessionLocked && NativeUiRuntime.Serving)
        {
            _poolQueue.Enqueue(() =>
            {
                try
                {
                    if (startupDir.Length > 0
                        && string.Equals(Path.GetFileName(envDir), startupDir, StringComparison.OrdinalIgnoreCase))
                    {
                        NativePagePool.InvalidatePoolMetadata(envDir);
                    }
                    else if (!new NativePagePool(envDir).ClearAsync())
                    {
                        _log.Warning("Native pages: could not move the old cache aside for removal.");
                    }
                }
                catch (Exception ex)
                {
                    _log.Warning(ex, "Native pages: could not invalidate the old cache.");
                }
            });
            return;
        }

        PauseServing(flushRingBuffer: !_sessionLocked);

        _poolQueue.Enqueue(() =>
        {
            try
            {
                var pool = new NativePagePool(envDir);
                if (!pool.ClearAsync())
                    _log.Warning("Native pages: could not move the old cache aside for removal.");
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "Native pages: could not remove the old cache.");
            }
        });
    }

    /// <summary>Deletes the prepared pages and stops serving.</summary>
    public void Clear()
    {
        _applyState.DisableAutoPrepare();
        CancelPreparation();

        var cacheRoot = _cacheRoot;
        var startupDir = _startupPoolDirectoryName;
        if (_sessionLocked && NativeUiRuntime.Serving)
        {
            Volatile.Write(ref _restartPending, true);
            _rebuiltSinceStartup = true;
            _poolQueue.Enqueue(() =>
            {
                try
                {
                    if (!Directory.Exists(cacheRoot))
                        return;

                    foreach (var directory in Directory.EnumerateDirectories(cacheRoot).ToArray())
                    {
                        if (startupDir.Length > 0
                            && string.Equals(Path.GetFileName(directory), startupDir, StringComparison.OrdinalIgnoreCase))
                        {
                            NativePagePool.InvalidatePoolMetadata(directory);
                        }
                        else
                        {
                            NativePagePool.MoveAsideAndDeleteAsync(directory);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _log.Warning(ex, "Native pages: could not clear the cache.");
                }
            });

            _lastKey = string.Empty;
            _attemptedKey = string.Empty;
            SetStatus(Status with
            {
                Preparing = false,
                Serving = NativeUiRuntime.Serving,
                Message = "Native page cache cleared for next restart. Rebuild cache, then restart.",
            });
            return;
        }

        PauseServing(flushRingBuffer: !_sessionLocked);
        _poolQueue.Enqueue(() =>
        {
            try
            {
                if (!Directory.Exists(cacheRoot))
                    return;

                foreach (var directory in Directory.EnumerateDirectories(cacheRoot).ToArray())
                    NativePagePool.MoveAsideAndDeleteAsync(directory);
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "Native pages: could not clear the cache.");
            }
        });

        _lastKey = string.Empty;
        _attemptedKey = string.Empty;
        SetStatus(Status with
        {
            Serving = false,
            Pages = 0,
            Message = "Native page cache cleared. Rebuild cache, then restart.",
            CachePath = string.Empty,
        });
    }

    private bool GubalLoaded()
        => _pluginInterface.InstalledPlugins.Any(plugin =>
            plugin.IsLoaded && string.Equals(plugin.InternalName, "Gubal", StringComparison.OrdinalIgnoreCase));

    private string GameVersion()
    {
        if (_cachedGameVersion is not null)
            return _cachedGameVersion;

        try
        {
            if (_dataManager.GameData.Repositories.TryGetValue("ffxiv", out var repository))
            {
                _cachedGameVersion = repository.Version;
                return _cachedGameVersion;
            }

            return "unknown";
        }
        catch
        {
            return "unknown";
        }
    }

    private string EnvironmentDirectory(string envKey)
        => Path.Combine(_cacheRoot, NativePagePool.EnvironmentDirectoryName(envKey));

    private void SetStatus(NativePageStatus status) => Volatile.Write(ref _status, status);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            try
            {
                _prepareCancellation?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            _prepareCancellation = null;
            _prepareTask = null;
        }

        // Do not block the UI thread on _poolQueue; workers finish and observe cancellation safely.
        DisposeHook();
    }

    private sealed record PrepareResult(
        string EnvKey,
        string Key,
        int Sheets,
        int Pages,
        string Error,
        IReadOnlyList<string> Skipped,
        IReadOnlyList<NativeComponent> ServedComponents,
        ActivePageManifest? Manifest = null,
        Dictionary<string, string>? Routes = null);
}

/// <summary>
/// Strict submission-order FIFO queue for background pool directory mutations.
/// Updates <c>_tail</c> synchronously before returning and never passes a per-task cancellation token
/// to <see cref="Task.Run"/> so cancelled predecessors still preserve execution ordering.
/// </summary>
internal sealed class NativePagePoolQueue
{
    private readonly object _gate = new();
    private Task _tail = Task.CompletedTask;

    public Task Enqueue(Action work)
        => Enqueue(() =>
        {
            work();
            return true;
        });

    public Task<T> Enqueue<T>(Func<T> work)
        => EnqueueAsync(() => Task.FromResult(work()));

    public Task EnqueueAsync(Func<Task> work)
        => EnqueueAsync(async () =>
        {
            await work().ConfigureAwait(false);
            return true;
        });

    public Task<T> EnqueueAsync<T>(Func<Task<T>> work)
    {
        lock (_gate)
        {
            var previous = _tail;
            var next = Task.Run(async () =>
            {
                try
                {
                    await previous.ConfigureAwait(false);
                }
                catch
                {
                    // Absorb predecessor faults so the FIFO chain never breaks or leaks unobserved exceptions.
                }

                return await work().ConfigureAwait(false);
            }, CancellationToken.None);

            _tail = next;
            return next;
        }
    }
}
