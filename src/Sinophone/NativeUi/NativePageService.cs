using System.Collections.Concurrent;
using System.Text.Json;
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
public sealed class NativePageService : IDisposable
{
    // Bump when the page bytes or the page file names change, so a stale cache is rebuilt. It also
    // retires a cache that a safer check would no longer write: a served page can crash the game at
    // startup, so the old pages must stop being served before anything else runs.
    private const int FormatVersion = 21;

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
    private Task<PrepareResult>? _prepareTask;
    private CancellationTokenSource? _prepareCancellation;
    private NativePagePool? _servingPool;
    private ActivePageManifest? _servingManifest;
    private string _servingEnvKey = string.Empty;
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

    /// <summary>True after a page-relevant setting was applied and a game restart will refresh cached sheets.</summary>
    public bool RestartPending => Volatile.Read(ref _restartPending);

    /// <summary>True when page settings were edited and are waiting for Apply game pages.</summary>
    public bool HasPendingChanges
        => _applyState.HasPendingChanges(
            _applyState.DesiredKey,
            _configuration.Enabled && (_configuration.NativeUiEnabled || _configuration.PageAllSheets));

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

        _rawStore.Poll(GameVersion());
        PollPreparation();

        if (_configuration.Enabled)
            _rawStore.EnsureAutomaticUpdate(GameVersion());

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
                false,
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
            if (_prepareTask is not null)
            {
                CancelPreparation();
                _keyDirty = true;
                return;
            }
        }

        if (_hook is not null && string.Equals(_applyState.ServingKey, key, StringComparison.Ordinal))
            return;

        if (DateTime.UtcNow < _nextPrepareAttempt)
        {
            // A failed prepare is retried after a delay, not on every tick.
            _keyDirty = true;
            return;
        }

        if (_prepareTask is null && _attemptedKey != key && _applyState.ShouldPrepare(key, enabled: true))
        {
            _attemptedKey = key;
            StartPreparation(envKey, key, rules);
        }
        else if (_prepareTask is null && _attemptedKey != key)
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
        var manifestLoaded = pool.TryLoadManifest(key, FormatVersion, out var manifest, out var routes, verifyFiles: false);
        var hookEnabled = manifestLoaded
                          && Enable(key, envKey, pool, manifest, routes, rules, isStartup: true);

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

    /// <summary>Rebuilds the current environment pool from scratch, for example after a pack change.</summary>
    public void RequestPreparation()
    {
        _log.Info("Native pages: rebuild preparation requested; restart pending.");
        _restartPending = true;
        _applyState.RequestRebuild();
        _keyDirty = true;
        _nextPrepareAttempt = DateTime.MinValue;
        _attemptedKey = string.Empty;
        _lastKey = string.Empty;
        CancelPreparation();
        PauseServing();

        try
        {
            var pool = new NativePagePool(EnvironmentDirectory(BuildEnvironmentKey()));
            if (!pool.ClearAsync())
                _log.Warning("Native pages: could not move the old cache aside for removal.");
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Native pages: could not remove the old cache.");
        }
    }

    /// <summary>Deletes the prepared pages and stops serving.</summary>
    public void Clear()
    {
        _applyState.DisableAutoPrepare();
        CancelPreparation();
        PauseServing();
        try
        {
            if (Directory.Exists(_cacheRoot))
            {
                foreach (var directory in Directory.EnumerateDirectories(_cacheRoot).ToArray())
                    NativePagePool.MoveAsideAndDeleteAsync(directory);
            }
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
        catch (Exception ex)
        {
            SetStatus(Status with { Error = ex.Message, Message = "The native page cache could not be cleared." });
        }
    }

    private void StartPreparation(string envKey, string key, IReadOnlyList<NativeSheetRule> rules)
    {
        if (_prepareTask is not null)
            return;

        var configSnapshot = SnapshotPrepareConfiguration(_configuration);
        var rawSource = _rawStore.Source;
        var fallbackRawSource = configSnapshot.UseFallbackVariant ? _rawStore.FallbackSource : null;

        var cancellation = new CancellationTokenSource();
        _prepareCancellation = cancellation;
        // Keep the persistent DoFileJob hook and current routes active while preparing a new config.
        _log.Info("Native pages: preparing {Sheets} sheet(s).", rules.Count);

        var poolRoot = EnvironmentDirectory(envKey);
        SetStatus(new NativePageStatus(
            true,
            true,
            true,
            NativeUiRuntime.Serving,
            Status.Sheets,
            Status.Pages,
            "Preparing native pages...",
            _rawStore.Root,
            poolRoot,
            null));

        _prepareTask = Task.Run(() =>
        {
            try
            {
                return Prepare(envKey, key, rules, configSnapshot, rawSource, fallbackRawSource, cancellation.Token);
            }
            catch (Exception ex)
            {
                return new PrepareResult(envKey, key, 0, 0, ex.Message, [], []);
            }
        }, cancellation.Token);
    }

    internal static Configuration SnapshotPrepareConfiguration(Configuration source)
    {
        var copy = new Configuration
        {
            Enabled = source.Enabled,
            Variant = source.Variant,
            Conversion = source.Conversion,
            UseFallbackVariant = source.UseFallbackVariant,
            StoryPages = source.StoryPages,
            PageSensitiveSheets = source.PageSensitiveSheets,
            PageAllSheets = source.PageAllSheets,
            NativeUiEnabled = source.NativeUiEnabled,
        };

        foreach (var surface in Enum.GetValues<TranslationSurface>())
        {
            var srcPref = source.SurfaceSettingsFor(surface);
            var dstPref = copy.SurfaceSettingsFor(surface);
            dstPref.Mode = srcPref.Mode;
            dstPref.ShowEnglish = srcPref.ShowEnglish;
        }

        return copy;
    }

    private PrepareResult Prepare(
        string envKey,
        string key,
        IReadOnlyList<NativeSheetRule> baseRules,
        Configuration config,
        NativeRawPageSource? rawSource,
        NativeRawPageSource? fallbackRawSource,
        CancellationToken token)
    {
        var pool = new NativePagePool(EnvironmentDirectory(envKey));
        if (pool.TryLoadManifest(key, FormatVersion, out var existingManifest, out var existingRoutes, verifyFiles: true))
        {
            var existingServed = existingManifest.Components
                .Select(name => Enum.TryParse<NativeComponent>(name, out var component) ? component : (NativeComponent?)null)
                .Where(component => component is not null)
                .Select(component => component!.Value)
                .ToArray();

            return new PrepareResult(
                envKey,
                key,
                existingManifest.Sheets,
                existingManifest.Pages,
                FormatRealErrors(existingManifest.Skipped) ?? string.Empty,
                existingManifest.Skipped,
                existingServed,
                existingManifest,
                existingRoutes);
        }

        if (rawSource is null && fallbackRawSource is null)
            return new PrepareResult(envKey, key, 0, 0, "The ixion data source is not loaded.", [], []);

        var availableSheets = new HashSet<string>(StringComparer.Ordinal);
        if (rawSource is not null)
        {
            foreach (var name in rawSource.ListSheets())
                availableSheets.Add(name);
        }

        if (fallbackRawSource is not null)
        {
            foreach (var name in fallbackRawSource.ListSheets())
                availableSheets.Add(name);
        }

        var rules = NativeUiPolicy.ExpandDynamicSheets(config, baseRules, availableSheets);

        var poolIndex = pool.LoadIndex(FormatVersion);
        var indexDirty = false;

        var language = LanguageSuffix(_dataManager.Language);
        var fallbackVariant = config.Variant == ChineseVariant.Traditional
            ? ChineseVariant.Simplified
            : ChineseVariant.Traditional;
        var fallbackConversion = fallbackVariant == ChineseVariant.Simplified
            ? ChineseConversion.SimplifiedToTraditional
            : ChineseConversion.TraditionalToSimplified;
        string ConvertFallback(string text) => ChineseConverter.Convert(text, fallbackConversion);
        var outputConversion = config.Conversion;
        string ConvertOutputText(string text) => ChineseConverter.Convert(text, outputConversion);

        var written = new Dictionary<string, (string Sheet, string Bucket)>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        var handledSheets = new HashSet<string>(StringComparer.Ordinal);
        var servedSheets = new HashSet<string>(StringComparer.Ordinal);
        var completeSheets = new HashSet<string>(StringComparer.Ordinal);
        var changedSheets = new HashSet<string>(StringComparer.Ordinal);
        var rulePages = new List<(NativeSheetRule Rule, string Bucket, List<string> Paths)>();
        var otherSheetsWritten = 0;
        Func<string, string>? convertOutput = outputConversion != ChineseConversion.None
            ? ConvertOutputText
            : null;

        try
        {
            foreach (var rule in rules)
            {
                token.ThrowIfCancellationRequested();

                if (NativeProtection.Default.IsBlockedSheet(rule.Sheet))
                {
                    _log.Debug("Native pages: skipped protected sheet {Sheet}.", rule.Sheet);
                    handledSheets.Add(rule.Sheet);
                    continue;
                }

                var mode = config.PageAllSheets ? NativePageTextMode.Chinese : rule.Mode(config);
                var rowFilter = config.PageAllSheets ? ScriptRowFilter.All : rule.RowFilter;
                var filterMode = config.PageAllSheets || rowFilter == ScriptRowFilter.All
                    ? RowFilterMode.None
                    : (rule.FilterMode == RowFilterMode.None ? RowFilterMode.ScriptKey : rule.FilterMode);
                var ruleAllowedSlots = config.PageAllSheets ? null : rule.AllowedSlotSet();
                var bucket = ResolveRuleBucket(rule, config);
                var entryKey = NativePagePool.EntryKey(bucket, rule.Sheet);

                if (poolIndex.Sheets.TryGetValue(entryKey, out var cached))
                {
                    if (!cached.Changed && cached.Pages.Count == 0)
                    {
                        handledSheets.Add(rule.Sheet);
                        continue;
                    }

                    if (pool.HasAllPages(bucket, cached.Pages))
                    {
                        foreach (var path in cached.Pages)
                            written[path] = (rule.Sheet, bucket);

                        handledSheets.Add(rule.Sheet);
                        servedSheets.Add(rule.Sheet);
                        completeSheets.Add(rule.Sheet);
                        if (cached.Changed)
                            changedSheets.Add(rule.Sheet);
                        rulePages.Add((rule, bucket, cached.Pages));
                        continue;
                    }
                }

                if (poolIndex.Skipped.TryGetValue(entryKey, out var cachedSkip))
                {
                    handledSheets.Add(rule.Sheet);
                    skipped.Add(cachedSkip);
                    continue;
                }

                var exh = _dataManager.GameData.GetFile($"exd/{rule.Sheet}.exh");
                if (exh is null)
                {
                    var reason = $"{rule.Sheet}: no EXH";
                    handledSheets.Add(rule.Sheet);
                    skipped.Add(reason);
                    poolIndex.Skipped[entryKey] = reason;
                    indexDirty = true;
                    continue;
                }

                ExhSchema schema;
                try
                {
                    schema = ExhSchema.Parse(exh.Data);
                }
                catch (NativeFormatException ex)
                {
                    var reason = $"{rule.Sheet}: {ex.Message}";
                    handledSheets.Add(rule.Sheet);
                    skipped.Add(reason);
                    poolIndex.Skipped[entryKey] = reason;
                    indexDirty = true;
                    continue;
                }

                if (!ShouldTranslateSchema(schema))
                {
                    _log.Debug("Native pages: skipped sheet {Sheet} because it has no localized string columns.", rule.Sheet);
                    handledSheets.Add(rule.Sheet);
                    poolIndex.Sheets[entryKey] = new PoolSheetEntry
                    {
                        Pages = [],
                        Changed = false,
                    };
                    poolIndex.Skipped.Remove(entryKey);
                    indexDirty = true;
                    continue;
                }

                var effectiveAllowedSlots = NativeProtection.Default.AllowedStringSlotsFor(
                    rule.Sheet,
                    schema,
                    ruleAllowedSlots);
                if (effectiveAllowedSlots is { Count: 0 })
                {
                    _log.Debug("Native pages: skipped sheet {Sheet} because all string columns are protected.", rule.Sheet);
                    handledSheets.Add(rule.Sheet);
                    poolIndex.Sheets[entryKey] = new PoolSheetEntry
                    {
                        Pages = [],
                        Changed = false,
                    };
                    poolIndex.Skipped.Remove(entryKey);
                    indexDirty = true;
                    continue;
                }

                var suffix = schema.PageSuffix(language);
                var rulePaths = schema.Pages
                    .Select(page => $"exd/{rule.Sheet}_{page.StartId}{suffix}.exd")
                    .ToList();
                var targetCache = pool.CacheFor(bucket);
                var bilingualSlots = mode == NativePageTextMode.Bilingual ? rule.BilingualSlotSet() : null;

                ExhSchema? sourceSchema = null;
                var primaryHasSchema = rawSource is not null
                                       && rawSource.TryGetSchema(rule.Sheet, out sourceSchema);
                var primaryRawCompatible = primaryHasSchema
                                           && NativeRawPageSource.CompatibleLayout(schema, sourceSchema!);
                var fallbackRawCompatible = fallbackRawSource is not null
                                            && fallbackRawSource.TryGetSchema(rule.Sheet, out var fallbackSchema)
                                            && NativeRawPageSource.CompatibleLayout(schema, fallbackSchema);
                // When the primary archive holds a sheet whose row count or fixed size differs from
                // live (for example TC trailing Global while CN matches), patch row-by-row when
                // primary is a script sheet or shares string column indices so primary translations
                // are preserved and fallback fills only missing/untranslated cells.
                var preferCrossPatchForPrimary = ShouldPreferCrossPatchForPrimary(
                    rule.Sheet,
                    schema,
                    primaryHasSchema ? sourceSchema : null,
                    primaryRawCompatible,
                    fallbackRawCompatible);

                var skippedBeforeRule = skipped.Count;
                int builtPages;
                bool anyChanged;
                bool noMatchingRows;
                if ((primaryRawCompatible || fallbackRawCompatible) && !preferCrossPatchForPrimary)
                {
                    (builtPages, anyChanged, noMatchingRows) = PrepareRawRule(
                        rule,
                        schema,
                        language,
                        primaryRawCompatible ? rawSource : null,
                        fallbackRawCompatible ? fallbackRawSource : null,
                        ConvertFallback,
                        convertOutput,
                        targetCache,
                        skipped,
                        bilingualSlots,
                        rowFilter,
                        filterMode,
                        effectiveAllowedSlots);
                }
                else
                {
                    (builtPages, anyChanged, noMatchingRows) = PrepareCrossPatchRule(
                        rule,
                        schema,
                        language,
                        rawSource,
                        fallbackRawSource,
                        ConvertFallback,
                        convertOutput,
                        mode,
                        bilingualSlots,
                        rowFilter,
                        targetCache,
                        skipped,
                        filterMode,
                        effectiveAllowedSlots);
                }

                if (noMatchingRows)
                {
                    handledSheets.Add(rule.Sheet);
                    poolIndex.Sheets[entryKey] = new PoolSheetEntry
                    {
                        Pages = [],
                        Changed = false,
                    };
                    poolIndex.Skipped.Remove(entryKey);
                    indexDirty = true;
                    continue;
                }

                if (rulePaths.Count > 0 && builtPages == rulePaths.Count)
                {
                    foreach (var path in rulePaths)
                        written[path] = (rule.Sheet, bucket);

                    handledSheets.Add(rule.Sheet);
                    servedSheets.Add(rule.Sheet);
                    completeSheets.Add(rule.Sheet);
                    if (anyChanged)
                        changedSheets.Add(rule.Sheet);
                    poolIndex.Sheets[entryKey] = new PoolSheetEntry
                    {
                        Pages = rulePaths,
                        Changed = anyChanged,
                    };
                    poolIndex.Skipped.Remove(entryKey);
                    indexDirty = true;
                    rulePages.Add((rule, bucket, rulePaths));
                    continue;
                }

                // A partial write is never safe to serve cleanly. Drop it so the fallback handler stays active.
                foreach (var path in rulePaths)
                    targetCache.Delete(path);

                handledSheets.Add(rule.Sheet);
                if (ShouldReportIncompletePageSet(builtPages, skippedBeforeRule, skipped.Count))
                    skipped.Add($"{rule.Sheet}: incomplete page set");
            }

            // Also cover any localized script sheets or unassigned sheets from the raw source so turning
            // on all components matches PageAllSheets without relying on the test switch.
            if (config.PageAllSheets && (rawSource is not null || fallbackRawSource is not null))
            {
                var all = PrepareEverySheet(
                    pool,
                    poolIndex,
                    language,
                    rawSource,
                    fallbackRawSource,
                    ConvertFallback,
                    convertOutput,
                    token,
                    skipped,
                    written,
                    handledSheets,
                    servedSheets,
                    completeSheets,
                    changedSheets);
                indexDirty |= all.IndexDirty;
                _log.Info(
                    "Native pages: every-sheet mode wrote {Sheets} sheet(s), {Pages} page(s).",
                    all.Sheets,
                    all.Pages);
            }
            else if (rawSource is not null || fallbackRawSource is not null)
            {
                var extra = PrepareExtraRawSheets(
                    config,
                    pool,
                    poolIndex,
                    language,
                    rawSource,
                    fallbackRawSource,
                    ConvertFallback,
                    convertOutput,
                    token,
                    skipped,
                    written,
                    handledSheets,
                    servedSheets,
                    completeSheets,
                    changedSheets,
                    rulePages);
                indexDirty |= extra.IndexDirty;
                otherSheetsWritten = extra.OtherSheets;
                if (extra.ScriptSheets > 0 || extra.OtherSheets > 0)
                {
                    _log.Info(
                        "Native pages: extra raw pass wrote {ScriptSheets} script sheet(s) and {OtherSheets} other sheet(s).",
                        extra.ScriptSheets,
                        extra.OtherSheets);
                }
            }
        }
        finally
        {
            if (indexDirty)
                pool.SaveIndex(poolIndex);
        }

        token.ThrowIfCancellationRequested();

        var served = Enum.GetValues<NativeComponent>()
            .Where(component => IsComponentServed(
                component,
                config,
                servedSheets,
                completeSheets,
                changedSheets,
                otherSheetsWritten,
                rules))
            .ToArray();

        // Keep every built file in the shared pool, and include only served components in this
        // configuration's active route manifest so disabling one component takes zero rebuild time.
        if (!config.PageAllSheets)
        {
            var servedSet = new HashSet<NativeComponent>(served);
            var activePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (rule, _, paths) in rulePages)
            {
                if (!rule.Components.Any(servedSet.Contains))
                    continue;

                foreach (var path in paths)
                    activePaths.Add(path);
            }

            foreach (var path in written.Keys.Where(path => !activePaths.Contains(path)).ToList())
                written.Remove(path);
        }

        var routes = new Dictionary<string, string>(written.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (path, (_, bucket)) in written)
            routes[NativePagePool.NormalizeGamePath(path)] = NativePagePool.RelativePoolPath(bucket, path);

        var pages = written.Count;
        var sheets = written.Values.Select(v => v.Sheet).Distinct(StringComparer.Ordinal).Count();

        if (pages == 0)
            return new PrepareResult(envKey, key, 0, 0, "No native page could be prepared.", skipped, []);

        var manifest = new ActivePageManifest
        {
            Key = key,
            FormatVersion = FormatVersion,
            Sheets = sheets,
            Pages = pages,
            Skipped = skipped,
            Components = served.Select(component => component.ToString()).ToList(),
            Routes = routes,
        };

        token.ThrowIfCancellationRequested();

        if (!TrySaveAndVerifyManifest(pool, key, FormatVersion, manifest, out var savedRoutes))
        {
            return new PrepareResult(
                envKey,
                key,
                0,
                0,
                "Could not save or verify the active native page manifest.",
                skipped,
                []);
        }

        var realError = FormatRealErrors(skipped);

        return new PrepareResult(
            envKey,
            key,
            sheets,
            pages,
            realError ?? string.Empty,
            skipped,
            served,
            manifest,
            savedRoutes);
    }

    internal static bool HasMatchingStringColumnIndices(ExhSchema target, ExhSchema source)
    {
        if (target.StringColumns.Length == 0 || target.StringColumns.Length != source.StringColumns.Length)
            return false;

        for (var i = 0; i < target.StringColumns.Length; i++)
        {
            if (target.StringColumns[i].Index != source.StringColumns[i].Index)
                return false;
        }

        return true;
    }

    internal static bool ShouldPreferCrossPatchForPrimary(
        string sheetName,
        ExhSchema targetSchema,
        ExhSchema? primarySchema,
        bool primaryRawCompatible,
        bool fallbackRawCompatible)
    {
        if (primaryRawCompatible || primarySchema is null)
            return false;

        if (NativeSheetCatalog.IsScriptSheet(sheetName))
            return true;

        return fallbackRawCompatible && HasMatchingStringColumnIndices(targetSchema, primarySchema);
    }

    internal static bool TrySaveAndVerifyManifest(
        NativePagePool pool,
        string key,
        int formatVersion,
        ActivePageManifest manifest,
        out Dictionary<string, string> resolvedRoutes)
    {
        resolvedRoutes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return pool.SaveManifest(key, manifest)
               && pool.TryLoadManifest(key, formatVersion, out _, out resolvedRoutes, verifyFiles: false)
               && resolvedRoutes.Count > 0;
    }

    internal static bool ShouldReportIncompletePageSet(int builtPages, int skippedBeforeRule, int skippedAfterRule)
        => builtPages > 0 || skippedAfterRule <= skippedBeforeRule;

    internal static string? FormatRealErrors(IEnumerable<string>? skipped)
    {
        if (skipped is null)
            return null;

        var realErrors = skipped
            .Where(static entry => !IsExpectedCrossVersionSkip(entry))
            .Take(6)
            .ToArray();

        return realErrors.Length == 0 ? null : string.Join("; ", realErrors);
    }

    private static bool IsExpectedCrossVersionSkip(string entry)
        => entry.EndsWith(": no EXH", StringComparison.Ordinal)
           || entry.EndsWith(": not in pack", StringComparison.Ordinal)
           || entry.EndsWith(": raw row layout differs", StringComparison.Ordinal)
           || entry.EndsWith(" missing", StringComparison.Ordinal)
           || entry.EndsWith(" carries other rows", StringComparison.Ordinal);

    internal static bool IsComponentServed(
        NativeComponent component,
        Configuration configuration,
        HashSet<string> servedSheets,
        HashSet<string> completeSheets,
        HashSet<string> changedSheets,
        int otherSheetsWritten,
        IReadOnlyList<NativeSheetRule>? rules = null)
    {
        if (!NativeUiPolicy.IsComponentEnabled(configuration, component))
            return false;

        if (component == NativeComponent.Others)
            return otherSheetsWritten > 0;

        var primary = NativeUiPolicy.PrimarySheet(component);
        if (IsSheetServedAndChanged(primary, servedSheets, completeSheets, changedSheets)
            && IsSheetRuleActiveForComponent(primary, component, configuration, rules))
        {
            return true;
        }

        if (component == NativeComponent.Subtitles)
        {
            return servedSheets.Any(static sheet => sheet.StartsWith("cut_scene/", StringComparison.OrdinalIgnoreCase));
        }

        if (component == NativeComponent.Selection)
        {
            return IsSheetServedAndChanged("GimmickYesNo", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("CustomTalk", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("GoldSaucerTalk", servedSheets, completeSheets, changedSheets)
                   || servedSheets.Any(sheet =>
                       completeSheets.Contains(sheet)
                       && changedSheets.Contains(sheet)
                       && NativeSheetCatalog.IsScriptSheet(sheet)
                       && NativeUiPolicy.ScriptOwnersFor(sheet).Contains(NativeComponent.Selection));
        }

        if (component == NativeComponent.QuestDetails)
        {
            return IsSheetServedAndChanged("QuestCustomTodo", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("GimmickBill", servedSheets, completeSheets, changedSheets)
                   || servedSheets.Any(sheet =>
                       completeSheets.Contains(sheet)
                       && changedSheets.Contains(sheet)
                       && sheet.StartsWith("quest/", StringComparison.OrdinalIgnoreCase));
        }

        if (component == NativeComponent.CodexAndNotes)
        {
            return IsSheetServedAndChanged("ScenarioTreeTips", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("LoadingTips", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.OverworldActivities)
        {
            return IsSheetServedAndChanged("Leve", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.MinionsAndPets)
        {
            return IsSheetServedAndChanged("Pet", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.CollectibleNames)
        {
            return IsSheetServedAndChanged("Title", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.OtherItemNames)
        {
            return IsSheetServedAndChanged("EventItem", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.ItemDescriptions)
        {
            return IsSheetServedAndChanged("Item", servedSheets, completeSheets, changedSheets)
                   && IsSheetRuleActiveForComponent("Item", NativeComponent.ItemDescriptions, configuration, rules);
        }

        if (component == NativeComponent.ItemCategories)
        {
            return IsSheetServedAndChanged("Stain", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("Orchestrion", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.Shops)
        {
            return IsSheetServedAndChanged("SpecialShop", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("TopicSelect", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.CraftingLogs)
        {
            return IsSheetServedAndChanged("NotebookDivision", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("SecretRecipeBook", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.ActionExtraSystems)
        {
            return IsSheetServedAndChanged("ClassJobCategory", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("ActionCategory", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.MapExtras)
        {
            return IsSheetServedAndChanged("FieldMarker", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("Marker", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.Voyages)
        {
            return IsSheetServedAndChanged("SubmarineExploration", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("AirshipExplorationPoint", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.OtherMenus)
        {
            return IsSheetServedAndChanged("MainCommand", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("Lobby", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.Guides)
        {
            return IsSheetServedAndChanged("Description", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("GuideTitle", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.DutyDescriptions)
        {
            return IsSheetServedAndChanged("ContentsNote", servedSheets, completeSheets, changedSheets)
                   && IsSheetRuleActiveForComponent("ContentsNote", NativeComponent.DutyDescriptions, configuration, rules);
        }

        if (component == NativeComponent.DutyExtraDetails)
        {
            return IsSheetServedAndChanged("ContentGauge", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("HWDAnnounce", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.CombatAndLinkedChatLog)
        {
            return IsSheetServedAndChanged("LogFilter", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.Housing)
        {
            return IsSheetServedAndChanged("MJIText", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("HousingPreset", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.Portraits)
        {
            return IsSheetServedAndChanged("CharaCardBase", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("GroupPoseStamp", servedSheets, completeSheets, changedSheets);
        }

        if (component == NativeComponent.GoldSaucer)
        {
            return IsSheetServedAndChanged("ChocoboRaceAbility", servedSheets, completeSheets, changedSheets)
                   || IsSheetServedAndChanged("RacingChocoboName", servedSheets, completeSheets, changedSheets);
        }

        return false;
    }

    private static bool IsSheetRuleActiveForComponent(
        string sheet,
        NativeComponent component,
        Configuration configuration,
        IReadOnlyList<NativeSheetRule>? rules)
    {
        if (!NativeUiPolicy.IsComponentEnabled(configuration, component))
            return false;

        if (rules is null)
            return true;

        foreach (var rule in rules)
        {
            if (!string.Equals(rule.Sheet, sheet, StringComparison.Ordinal))
                continue;

            if (!rule.Components.Contains(component))
                continue;

            if (configuration.PageAllSheets
                || rule.AllowedStringSlots is null
                || rule.SlotGroups is not { Length: > 0 })
            {
                return true;
            }

            foreach (var group in rule.SlotGroups)
            {
                if (group.Component == component
                    && group.Slots.Any(slot => rule.AllowedStringSlots.Contains(slot)))
                {
                    return true;
                }
            }

            return false;
        }

        return false;
    }

    private static bool IsSheetServedAndChanged(
        string sheet,
        HashSet<string> servedSheets,
        HashSet<string> completeSheets,
        HashSet<string> changedSheets)
        => !string.IsNullOrEmpty(sheet)
           && servedSheets.Contains(sheet)
           && completeSheets.Contains(sheet)
           && changedSheets.Contains(sheet);

    /// <summary>
    /// Writes every localized sheet the game can read from the exact raw source, under the game's
    /// own page names. A sheet whose raw EXH does not match the game's EXH is skipped.
    /// </summary>
    private (int Sheets, int Pages, bool IndexDirty) PrepareEverySheet(
        NativePagePool pool,
        PoolIndex poolIndex,
        string language,
        NativeRawPageSource? raw,
        NativeRawPageSource? fallbackRaw,
        Func<string, string> convertFallback,
        Func<string, string>? convertOutput,
        CancellationToken token,
        List<string> skipped,
        Dictionary<string, (string Sheet, string Bucket)> written,
        HashSet<string> handledSheets,
        HashSet<string> servedSheets,
        HashSet<string> completeSheets,
        HashSet<string> changedSheets)
    {
        var sheets = 0;
        var pages = 0;
        var indexDirty = false;
        const string bucket = NativePagePool.BucketChinese;

        foreach (var name in _dataManager.GameData.Excel.SheetNames)
        {
            token.ThrowIfCancellationRequested();

            if (handledSheets.Contains(name) || servedSheets.Contains(name))
                continue;

            if (NativeProtection.Default.IsBlockedSheet(name))
            {
                _log.Debug("Native pages: skipped protected sheet {Sheet}.", name);
                handledSheets.Add(name);
                continue;
            }

            var entryKey = NativePagePool.EntryKey(bucket, name);
            if (poolIndex.Sheets.TryGetValue(entryKey, out var cached))
            {
                if (!cached.Changed && cached.Pages.Count == 0)
                {
                    handledSheets.Add(name);
                    continue;
                }

                if (pool.HasAllPages(bucket, cached.Pages))
                {
                    foreach (var path in cached.Pages)
                        written[path] = (name, bucket);

                    handledSheets.Add(name);
                    servedSheets.Add(name);
                    completeSheets.Add(name);
                    if (cached.Changed)
                        changedSheets.Add(name);
                    sheets++;
                    pages += cached.Pages.Count;
                    continue;
                }
            }

            if (poolIndex.Skipped.TryGetValue(entryKey, out var cachedSkip))
            {
                handledSheets.Add(name);
                skipped.Add(cachedSkip);
                continue;
            }

            if (!PrepareRawSheetFromSource(
                    name, bucket, pool.ChineseCache, language, raw, fallbackRaw, convertFallback, convertOutput,
                    ScriptRowFilter.All, token, skipped, written, handledSheets, servedSheets, completeSheets,
                    changedSheets, poolIndex, entryKey, ref indexDirty, out var sheetPages, out _))
            {
                continue;
            }

            sheets++;
            pages += sheetPages;
        }

        return (sheets, pages, indexDirty);
    }

    /// <summary>
    /// Prepares any localized script sheets missing from the text pack and any localized sheets
    /// not assigned to a dedicated component when <see cref="NativeComponent.Others"/> is enabled.
    /// </summary>
    private (int ScriptSheets, int OtherSheets, bool IndexDirty) PrepareExtraRawSheets(
        Configuration config,
        NativePagePool pool,
        PoolIndex poolIndex,
        string language,
        NativeRawPageSource? raw,
        NativeRawPageSource? fallbackRaw,
        Func<string, string> convertFallback,
        Func<string, string>? convertOutput,
        CancellationToken token,
        List<string> skipped,
        Dictionary<string, (string Sheet, string Bucket)> written,
        HashSet<string> handledSheets,
        HashSet<string> servedSheets,
        HashSet<string> completeSheets,
        HashSet<string> changedSheets,
        List<(NativeSheetRule Rule, string Bucket, List<string> Paths)> rulePages)
    {
        var othersEnabled = NativeUiPolicy.IsComponentEnabled(config, NativeComponent.Others);
        var scriptSheets = 0;
        var otherSheets = 0;
        var indexDirty = false;

        foreach (var name in _dataManager.GameData.Excel.SheetNames)
        {
            token.ThrowIfCancellationRequested();

            if (handledSheets.Contains(name) || servedSheets.Contains(name))
                continue;

            if (NativeProtection.Default.IsBlockedSheet(name))
            {
                _log.Debug("Native pages: skipped protected sheet {Sheet}.", name);
                handledSheets.Add(name);
                continue;
            }

            var isScript = NativeSheetCatalog.IsScriptSheet(name);
            NativeComponent[] owners;
            ScriptRowFilter rowFilter;
            if (isScript)
            {
                owners = NativeUiPolicy.ScriptOwnersFor(name)
                    .Where(component => NativeUiPolicy.IsComponentEnabled(config, component))
                    .ToArray();
                if (owners.Length == 0)
                    continue;

                rowFilter = NativeUiPolicy.ScriptRowFilterFor(config, name);
                if (rowFilter == ScriptRowFilter.None)
                    continue;
            }
            else
            {
                if (!othersEnabled
                    || NativeUiPolicy.RuleFor(name) is not null
                    || NativeUiPolicy.ClassifyDynamicSheet(name) is not null)
                {
                    continue;
                }

                owners = [NativeComponent.Others];
                rowFilter = ScriptRowFilter.All;
            }

            var bucket = NativePagePool.BucketFor(
                NativePageTextMode.Chinese,
                rowFilter,
                allowedSlots: null,
                totalStringColumns: 0);
            var entryKey = NativePagePool.EntryKey(bucket, name);
            if (poolIndex.Sheets.TryGetValue(entryKey, out var cached))
            {
                if (!cached.Changed && cached.Pages.Count == 0)
                {
                    handledSheets.Add(name);
                    continue;
                }

                if (pool.HasAllPages(bucket, cached.Pages))
                {
                    foreach (var path in cached.Pages)
                        written[path] = (name, bucket);

                    handledSheets.Add(name);
                    servedSheets.Add(name);
                    completeSheets.Add(name);
                    if (cached.Changed)
                        changedSheets.Add(name);
                    rulePages.Add((new NativeSheetRule(name, owners, false, RowFilter: rowFilter), bucket, cached.Pages));
                    if (isScript)
                        scriptSheets++;
                    else
                        otherSheets++;
                    continue;
                }
            }

            if (poolIndex.Skipped.TryGetValue(entryKey, out var cachedSkip))
            {
                handledSheets.Add(name);
                skipped.Add(cachedSkip);
                continue;
            }

            if (!PrepareRawSheetFromSource(
                    name, bucket, pool.CacheFor(bucket), language, raw, fallbackRaw, convertFallback, convertOutput,
                    rowFilter, token, skipped, written, handledSheets, servedSheets, completeSheets, changedSheets,
                    poolIndex, entryKey, ref indexDirty, out _, out var sheetPaths))
            {
                continue;
            }

            rulePages.Add((new NativeSheetRule(name, owners, false, RowFilter: rowFilter), bucket, sheetPaths));
            if (isScript)
                scriptSheets++;
            else
                otherSheets++;
        }

        return (scriptSheets, otherSheets, indexDirty);
    }

    private bool PrepareRawSheetFromSource(
        string name,
        string bucket,
        NativePageCache cache,
        string language,
        NativeRawPageSource? raw,
        NativeRawPageSource? fallbackRaw,
        Func<string, string> convertFallback,
        Func<string, string>? convertOutput,
        ScriptRowFilter rowFilter,
        CancellationToken token,
        List<string> skipped,
        Dictionary<string, (string Sheet, string Bucket)> written,
        HashSet<string> handledSheets,
        HashSet<string> servedSheets,
        HashSet<string> completeSheets,
        HashSet<string> changedSheets,
        PoolIndex poolIndex,
        string entryKey,
        ref bool indexDirty,
        out int pageCount,
        out List<string> sheetPaths)
    {
        pageCount = 0;
        sheetPaths = [];

        if (NativeProtection.Default.IsBlockedSheet(name))
        {
            _log.Debug("Native pages: skipped protected sheet {Sheet}.", name);
            handledSheets.Add(name);
            return false;
        }

        var exh = _dataManager.GameData.GetFile($"exd/{name}.exh");
        if (exh is null)
            return false;

        ExhSchema schema;
        try
        {
            schema = ExhSchema.Parse(exh.Data);
        }
        catch (NativeFormatException ex)
        {
            var reason = $"{name}: {ex.Message}";
            handledSheets.Add(name);
            skipped.Add(reason);
            poolIndex.Skipped[entryKey] = reason;
            indexDirty = true;
            return false;
        }

        // Skip binary/identifier-only sheets with no localized strings.
        if (!ShouldTranslateSchema(schema))
            return false;

        var effectiveAllowedSlots = NativeProtection.Default.AllowedStringSlotsFor(name, schema);
        if (effectiveAllowedSlots is { Count: 0 })
        {
            _log.Debug("Native pages: skipped sheet {Sheet} because all string columns are protected.", name);
            handledSheets.Add(name);
            poolIndex.Sheets[entryKey] = new PoolSheetEntry
            {
                Pages = [],
                Changed = false,
            };
            poolIndex.Skipped.Remove(entryKey);
            indexDirty = true;
            return false;
        }

        // The two clients split some sheets into different pages, so the page table is not
        // part of the layout here. The row layout is, and a page the source does not have
        // stays unserved because TryRead looks it up by the game's own start id.
        var primaryOk = raw is not null
                        && raw.TryGetSchema(name, out var primarySchema)
                        && NativeRawPageSource.CompatibleLayout(schema, primarySchema);
        var fallbackOk = fallbackRaw is not null
                         && fallbackRaw.TryGetSchema(name, out var fallbackSchema)
                         && NativeRawPageSource.CompatibleLayout(schema, fallbackSchema);

        if (!primaryOk && !fallbackOk)
        {
            var reason = $"{name}: raw row layout differs";
            handledSheets.Add(name);
            skipped.Add(reason);
            poolIndex.Skipped[entryKey] = reason;
            indexDirty = true;
            return false;
        }

        var suffix = schema.PageSuffix(language);
        var prepared = new List<(string Path, byte[] Data)>(schema.Pages.Length);
        var complete = true;
        var anyPageChanged = rowFilter == ScriptRowFilter.All && effectiveAllowedSlots is null;
        var filledCells = 0;
        var addedRows = 0;
        foreach (var page in schema.Pages)
        {
            token.ThrowIfCancellationRequested();
            var path = $"exd/{name}_{page.StartId}{suffix}.exd";
            byte[]? gameBytes = null;
            if (rowFilter != ScriptRowFilter.All)
            {
                var gameFile = _dataManager.GameData.GetFile(path);
                if (gameFile is null)
                {
                    var reason = $"{path}: live page missing";
                    skipped.Add(reason);
                    complete = false;
                    break;
                }

                gameBytes = gameFile.Data;
                if (!ExdPageBuilder.HasMatchingScriptRow(gameBytes, schema, rowFilter))
                {
                    prepared.Add((path, gameBytes));
                    continue;
                }
            }

            byte[]? primaryBytes = null;
            if (primaryOk
                && raw!.TryRead(name, page.StartId, out var primaryCandidate)
                && NativeRawPageSource.CarriesExpectedRows(primaryCandidate, page))
            {
                primaryBytes = primaryCandidate;
            }

            byte[]? fallbackBytes = null;
            if (fallbackOk && fallbackRaw!.TryRead(name, page.StartId, out var fbCandidate))
            {
                if (primaryBytes is not null || NativeRawPageSource.CarriesExpectedRows(fbCandidate, page))
                    fallbackBytes = fbCandidate;
            }

            if (primaryBytes is null && fallbackBytes is null)
            {
                // A sheet is served whole or not at all. A missing page must not leave the
                // rest of the sheet in the cache.
                var reason = $"{name}: raw page {page.StartId} missing";
                skipped.Add(reason);
                poolIndex.Skipped[entryKey] = reason;
                indexDirty = true;
                complete = false;
                break;
            }

            gameBytes ??= _dataManager.GameData.GetFile(path)?.Data;
            var built = BuildRawPage(
                path,
                schema,
                page,
                primaryBytes,
                fallbackBytes,
                gameBytes,
                convertFallback,
                convertOutput,
                bilingualSlots: null,
                rowFilter,
                skipped,
                allowedStringSlots: effectiveAllowedSlots);
            if (built.Failed)
            {
                complete = false;
                break;
            }

            filledCells += built.FilledCells;
            addedRows += built.AddedRows;
            anyPageChanged |= built.Changed;
            prepared.Add((path, built.Data));
        }

        if (!complete)
            return false;

        if ((rowFilter != ScriptRowFilter.All || effectiveAllowedSlots is not null) && !anyPageChanged)
        {
            handledSheets.Add(name);
            poolIndex.Sheets[entryKey] = new PoolSheetEntry
            {
                Pages = [],
                Changed = false,
            };
            poolIndex.Skipped.Remove(entryKey);
            indexDirty = true;
            return false;
        }

        foreach (var (path, data) in prepared)
        {
            if (!cache.Write(path, data))
            {
                foreach (var writtenPath in sheetPaths)
                {
                    cache.Delete(writtenPath);
                    written.Remove(writtenPath);
                }

                sheetPaths.Clear();
                return false;
            }

            sheetPaths.Add(path);
        }

        if (sheetPaths.Count == 0)
            return false;

        if (filledCells > 0 || addedRows > 0)
        {
            _log.Info(
                "Native pages: {Sheet} took {Rows} row(s) and filled {Cells} cell(s) from the live page.",
                name,
                addedRows,
                filledCells);
        }

        foreach (var path in sheetPaths)
            written[path] = (name, bucket);

        handledSheets.Add(name);
        servedSheets.Add(name);
        completeSheets.Add(name);
        changedSheets.Add(name);
        poolIndex.Sheets[entryKey] = new PoolSheetEntry
        {
            Pages = sheetPaths,
            Changed = true,
        };
        poolIndex.Skipped.Remove(entryKey);
        indexDirty = true;

        pageCount = sheetPaths.Count;
        return true;
    }

    internal readonly record struct RawPageBuildOutcome(
        byte[] Data,
        bool Changed,
        bool Failed,
        int FilledCells,
        int AddedRows);

    /// <summary>
    /// Combines primary/fallback raw EXD bytes with optional OpenCC conversion, live-page fill,
    /// row/cell filtering or slot filtering, and optional bilingual formatting.
    /// </summary>
    internal static RawPageBuildOutcome BuildRawPage(
        string pagePath,
        ExhSchema schema,
        ExhPage page,
        byte[]? primaryRawBytes,
        byte[]? fallbackRawBytes,
        byte[]? gameBytes,
        Func<string, string> convertFallback,
        Func<string, string>? convertOutput,
        IReadOnlySet<int>? bilingualSlots,
        ScriptRowFilter rowFilter,
        List<string> skipped,
        RowFilterMode rowFilterMode = RowFilterMode.ScriptKey,
        IReadOnlySet<int>? allowedStringSlots = null)
    {
        if (allowedStringSlots is { Count: 0 })
        {
            if (gameBytes is null)
            {
                skipped.Add($"{pagePath}: live page missing");
                return new RawPageBuildOutcome([], Changed: false, Failed: true, 0, 0);
            }

            return new RawPageBuildOutcome(gameBytes, Changed: false, Failed: false, 0, 0);
        }

        byte[]? data = null;
        if (primaryRawBytes is not null)
        {
            data = primaryRawBytes;
            if (fallbackRawBytes is not null)
            {
                var mergedFb = ExdPageBuilder.MergeFallbackRaw(data, fallbackRawBytes, schema, convertFallback);
                if (mergedFb.Error is null)
                    data = mergedFb.Data;
            }
        }
        else if (fallbackRawBytes is not null)
        {
            var converted = ExdPageBuilder.ConvertRawPage(fallbackRawBytes, schema, convertFallback);
            data = converted.Error is null ? converted.Data : fallbackRawBytes;
        }

        if (data is null)
            return new RawPageBuildOutcome([], Changed: false, Failed: true, 0, 0);

        if (convertOutput is not null)
        {
            var outConverted = ExdPageBuilder.ConvertRawPage(data, schema, convertOutput);
            if (outConverted.Error is null)
                data = outConverted.Data;
        }

        var filledCells = 0;
        var addedRows = 0;
        var pageChanged = true;

        if (rowFilter != ScriptRowFilter.All)
        {
            if (gameBytes is null)
            {
                skipped.Add($"{pagePath}: live page missing");
                return new RawPageBuildOutcome([], Changed: false, Failed: true, 0, 0);
            }

            NativePageBuildResult filtered;
            string label;
            switch (rowFilterMode)
            {
                case RowFilterMode.ChoiceColumns:
                    filtered = ExdPageBuilder.FilterChoiceRows(data, gameBytes, schema, rowFilter, page);
                    label = "choice";
                    break;

                case RowFilterMode.NpcYellOutput:
                    filtered = ExdPageBuilder.FilterNpcYellRows(
                        data,
                        gameBytes,
                        schema,
                        rowFilter,
                        page,
                        allowedStringSlots);
                    label = "npc-yell";
                    break;

                case RowFilterMode.FateEventWidget:
                    filtered = ExdPageBuilder.FilterFateEventCells(
                        data,
                        gameBytes,
                        schema,
                        rowFilter,
                        page,
                        allowedStringSlots);
                    label = "fate-event";
                    break;

                default:
                    filtered = ExdPageBuilder.FilterScriptRows(data, gameBytes, schema, rowFilter, page);
                    label = "script";
                    break;
            }

            if (filtered.Error is not null)
            {
                skipped.Add($"{pagePath}: {label} row filter failed: {filtered.Error}");
                return new RawPageBuildOutcome([], Changed: false, Failed: true, 0, 0);
            }

            if (!filtered.Changed)
            {
                return new RawPageBuildOutcome(
                    filtered.Data,
                    Changed: false,
                    Failed: false,
                    FilledCells: 0,
                    AddedRows: filtered.AddedRows);
            }

            data = filtered.Data;
            pageChanged = true;
            addedRows = filtered.AddedRows;
        }
        else if (allowedStringSlots is not null)
        {
            if (gameBytes is null)
            {
                skipped.Add($"{pagePath}: live page missing");
                return new RawPageBuildOutcome([], Changed: false, Failed: true, 0, 0);
            }

            var merged = ExdPageBuilder.MergeSelectedSlots(data, gameBytes, schema, allowedStringSlots, page);
            if (merged.Error is not null)
            {
                skipped.Add($"{pagePath}: slot filter failed: {merged.Error}");
                return new RawPageBuildOutcome([], Changed: false, Failed: true, 0, 0);
            }

            data = merged.Data;
            pageChanged = merged.Changed;
            addedRows = merged.AddedRows;
        }
        else if (gameBytes is not null)
        {
            var filled = ExdPageBuilder.FillEmptyCells(data, gameBytes, schema, page);
            if (filled.Error is not null)
            {
                skipped.Add($"{pagePath}: live rows kept: {filled.Error}");
            }
            else
            {
                data = filled.Data;
                filledCells = filled.PatchedCells;
                addedRows = filled.AddedRows;
            }
        }

        if (bilingualSlots is { Count: > 0 } && gameBytes is not null)
        {
            var effectiveBilingualSlots = allowedStringSlots is null
                ? bilingualSlots
                : IntersectSlots(bilingualSlots, allowedStringSlots);
            if (effectiveBilingualSlots.Count > 0)
            {
                var combined = ExdPageBuilder.BuildBilingualFromRaw(data, gameBytes, schema, effectiveBilingualSlots, page);
                if (combined.Error is null)
                {
                    data = combined.Data;
                    pageChanged |= combined.Changed;
                }
                else
                {
                    skipped.Add($"{pagePath}: bilingual skipped: {combined.Error}");
                }
            }
        }

        return new RawPageBuildOutcome(data, pageChanged, Failed: false, filledCells, addedRows);
    }

    /// <summary>
    /// Copies every target page of one sheet from the raw CN/TC archive, applies row/cell or slot
    /// filtering and bilingual text when requested, and fills any missing/empty cells from the live
    /// game page.
    /// </summary>
    private (int BuiltPages, bool AnyChanged, bool NoMatchingRows) PrepareRawRule(
        NativeSheetRule rule,
        ExhSchema schema,
        string language,
        NativeRawPageSource? raw,
        NativeRawPageSource? fallbackRaw,
        Func<string, string> convertFallback,
        Func<string, string>? convertOutput,
        NativePageCache cache,
        List<string> skipped,
        IReadOnlySet<int>? bilingualSlots,
        ScriptRowFilter rowFilter,
        RowFilterMode filterMode = RowFilterMode.ScriptKey,
        IReadOnlySet<int>? allowedStringSlots = null)
    {
        var suffix = schema.PageSuffix(language);
        var prepared = new List<(string Path, byte[] Data)>(schema.Pages.Length);
        var filledCells = 0;
        var addedRows = 0;
        var anyChanged = rowFilter == ScriptRowFilter.All && allowedStringSlots is null;

        foreach (var page in schema.Pages)
        {
            var pagePath = $"exd/{rule.Sheet}_{page.StartId}{suffix}.exd";
            byte[]? gameBytes = null;
            if (rowFilter != ScriptRowFilter.All)
            {
                var gameFile = _dataManager.GameData.GetFile(pagePath);
                if (gameFile is null)
                {
                    skipped.Add($"{pagePath}: live page missing");
                    return (0, false, false);
                }

                gameBytes = gameFile.Data;
                if (!HasMatchingRow(gameBytes, schema, rowFilter, filterMode))
                {
                    prepared.Add((pagePath, gameBytes));
                    continue;
                }
            }

            byte[]? primaryBytes = null;
            if (raw is not null
                && raw.TryRead(rule.Sheet, page.StartId, out var primaryCandidate)
                && NativeRawPageSource.CarriesExpectedRows(primaryCandidate, page))
            {
                primaryBytes = primaryCandidate;
            }

            byte[]? fallbackBytes = null;
            if (fallbackRaw is not null && fallbackRaw.TryRead(rule.Sheet, page.StartId, out var fbCandidate))
            {
                if (primaryBytes is not null || NativeRawPageSource.CarriesExpectedRows(fbCandidate, page))
                    fallbackBytes = fbCandidate;
            }

            if (primaryBytes is null && fallbackBytes is null)
            {
                skipped.Add($"{rule.Sheet}: raw page {page.StartId} missing");
                return (0, false, false);
            }

            gameBytes ??= _dataManager.GameData.GetFile(pagePath)?.Data;
            var built = BuildRawPage(
                pagePath,
                schema,
                page,
                primaryBytes,
                fallbackBytes,
                gameBytes,
                convertFallback,
                convertOutput,
                bilingualSlots,
                rowFilter,
                skipped,
                filterMode,
                allowedStringSlots);
            if (built.Failed)
                return (0, false, false);

            filledCells += built.FilledCells;
            addedRows += built.AddedRows;
            anyChanged |= built.Changed;
            prepared.Add((pagePath, built.Data));
        }

        if ((rowFilter != ScriptRowFilter.All || allowedStringSlots is not null) && !anyChanged)
            return (0, false, true);

        foreach (var (path, data) in prepared)
        {
            if (!cache.Write(path, data))
            {
                skipped.Add($"{path}: raw write failed");
                return (0, false, false);
            }
        }

        if (filledCells > 0 || addedRows > 0)
        {
            _log.Info(
                "Native pages: {Sheet} took {Rows} row(s) and filled {Cells} cell(s) from the live page.",
                rule.Sheet,
                addedRows,
                filledCells);
        }

        return (prepared.Count, anyChanged, false);
    }

    /// <summary>
    /// Cross-patch fallback when the raw archive's EXH layout differs from the live client.
    /// Reads raw SeString cells by EXH column index and patches each live page row-by-row.
    /// </summary>
    private (int Pages, bool Changed, bool NoMatchingRows) PrepareCrossPatchRule(
        NativeSheetRule rule,
        ExhSchema targetSchema,
        string language,
        NativeRawPageSource? raw,
        NativeRawPageSource? fallbackRaw,
        Func<string, string> convertFallback,
        Func<string, string>? convertOutput,
        NativePageTextMode mode,
        IReadOnlySet<int>? bilingualSlots,
        ScriptRowFilter rowFilter,
        NativePageCache cache,
        List<string> skipped,
        RowFilterMode filterMode = RowFilterMode.ScriptKey,
        IReadOnlySet<int>? allowedStringSlots = null)
    {
        var suffix = targetSchema.PageSuffix(language);
        var isScriptSheet = NativeSheetCatalog.IsScriptSheet(rule.Sheet);
        var allowedSlots = isScriptSheet
            ? (allowedStringSlots is null ? ScriptDisplaySlots : IntersectSlots(ScriptDisplaySlots, allowedStringSlots))
            : allowedStringSlots;
        if (allowedSlots is { Count: 0 })
            return (0, false, true);

        var effectiveBilingualSlots = bilingualSlots is not null && allowedSlots is not null
            ? IntersectSlots(bilingualSlots, allowedSlots)
            : bilingualSlots;

        var prepared = new List<(string Path, byte[] Data)>(targetSchema.Pages.Length);
        var changed = false;
        var loadedRawStrings = false;
        Dictionary<uint, Dictionary<int, byte[]>>? primaryByCol = null;
        Dictionary<uint, Dictionary<int, byte[]>>? fallbackByCol = null;

        foreach (var page in targetSchema.Pages)
        {
            var pagePath = $"exd/{rule.Sheet}_{page.StartId}{suffix}.exd";
            var game = _dataManager.GameData.GetFile(pagePath);
            if (game is null)
            {
                skipped.Add($"{pagePath}: live page missing");
                return (0, false, false);
            }

            if (rowFilter != ScriptRowFilter.All && !HasMatchingRow(game.Data, targetSchema, rowFilter, filterMode))
            {
                prepared.Add((pagePath, game.Data));
                continue;
            }

            if (!loadedRawStrings)
            {
                primaryByCol = raw?.ReadSheetStringsByColumnIndex(rule.Sheet);
                fallbackByCol = fallbackRaw?.ReadSheetStringsByColumnIndex(rule.Sheet);
                loadedRawStrings = true;
                if (primaryByCol is null && fallbackByCol is null)
                {
                    skipped.Add($"{rule.Sheet}: raw row layout differs");
                    return (0, false, false);
                }

                if ((primaryByCol is null || primaryByCol.Count == 0)
                    && (fallbackByCol is null || fallbackByCol.Count == 0))
                {
                    return (0, false, true);
                }
            }

            var patched = ExdPageBuilder.PatchFromRawStrings(
                game.Data,
                targetSchema,
                primaryByCol,
                fallbackByCol,
                convertFallback,
                convertOutput,
                mode,
                allowedSlots,
                effectiveBilingualSlots,
                rowFilter,
                matchByScriptKey: isScriptSheet,
                rowFilterMode: filterMode);

            if (patched.Error is not null)
            {
                skipped.Add($"{pagePath}: {patched.Error}");
                return (0, false, false);
            }

            prepared.Add((pagePath, patched.Data));
            changed |= patched.Changed;
        }

        if ((rowFilter != ScriptRowFilter.All || allowedStringSlots is not null) && !changed)
            return (0, false, true);

        foreach (var (path, data) in prepared)
        {
            if (!cache.Write(path, data))
            {
                skipped.Add($"{path}: cross-patch write failed");
                return (0, false, false);
            }
        }

        return (prepared.Count, changed, false);
    }

    private static bool HasMatchingRow(
        ReadOnlySpan<byte> gameBytes,
        ExhSchema schema,
        ScriptRowFilter rowFilter,
        RowFilterMode filterMode)
        => filterMode switch
        {
            RowFilterMode.ChoiceColumns => ExdPageBuilder.HasMatchingChoiceRow(gameBytes, schema, rowFilter),
            RowFilterMode.NpcYellOutput => ExdPageBuilder.HasMatchingNpcYellRow(gameBytes, schema, rowFilter),
            RowFilterMode.FateEventWidget => ExdPageBuilder.HasMatchingFateEventRow(gameBytes, schema, rowFilter),
            _ => ExdPageBuilder.HasMatchingScriptRow(gameBytes, schema, rowFilter),
        };

    private static HashSet<int> IntersectSlots(IReadOnlySet<int> left, IReadOnlySet<int> right)
    {
        var result = new HashSet<int>();
        foreach (var slot in left)
        {
            if (right.Contains(slot))
                result.Add(slot);
        }

        return result;
    }

    private void PollPreparation()
    {
        Task<PrepareResult>? task;
        lock (_gate)
        {
            task = _prepareTask;
            if (task is null || !task.IsCompleted)
                return;

            _prepareTask = null;
            _prepareCancellation?.Dispose();
            _prepareCancellation = null;
        }

        if (!_configuration.Enabled || (!_configuration.NativeUiEnabled && !_configuration.PageAllSheets))
        {
            SetStatus(Status with
            {
                Preparing = false,
                Serving = false,
                Message = "Native pages are off.",
            });
            return;
        }

        PrepareResult result;
        try
        {
            result = task.IsCompletedSuccessfully
                ? task.Result
                : new PrepareResult(string.Empty, string.Empty, 0, 0, task.Exception?.GetBaseException().Message ?? "preparation failed", [], []);
        }
        catch (Exception ex)
        {
            result = new PrepareResult(string.Empty, string.Empty, 0, 0, ex.Message, [], []);
        }

        if (result.Skipped.Count > 0)
            _log.Info("Native pages: skipped {Count}: {Skipped}", result.Skipped.Count, string.Join("; ", result.Skipped.Take(12)));

        if (result.Pages == 0 || result.Manifest is null || result.Routes is null || result.Routes.Count == 0)
        {
            _log.Warning("Native pages: {Error}", result.Error);
            _attemptedKey = string.Empty;
            _keyDirty = true;
            _nextPrepareAttempt = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            SetStatus(Status with
            {
                Preparing = false,
                Serving = false,
                Message = "Native page preparation failed.",
                Error = result.Error.Length == 0 ? "The active native page manifest is missing or incomplete." : result.Error,
            });
            return;
        }

        var rules = NativeUiPolicy.EnabledRules(_configuration);
        var envKey = result.EnvKey.Length == 0 ? BuildEnvironmentKey() : result.EnvKey;
        var key = result.Key.Length == 0 ? BuildKey(rules, envKey) : result.Key;
        var pool = new NativePagePool(EnvironmentDirectory(envKey));

        if (!Enable(key, envKey, pool, result.Manifest, result.Routes, rules))
            return;

        _log.Info("Native pages: prepared {Sheets} sheet(s), {Pages} page(s).", result.Sheets, result.Pages);

        SetStatus(Status with
        {
            Preparing = false,
            Serving = _hook is not null,
            Sheets = result.Sheets,
            Pages = result.Pages,
            Message = _hook is not null
                ? "Game pages are active."
                : "Game pages are prepared, but the file reader could not be hooked.",
            Error = result.Error.Length == 0 ? null : result.Error,
            CachePath = pool.Root,
        });
    }

    private bool Enable(
        string key,
        string envKey,
        NativePagePool pool,
        ActivePageManifest manifest,
        Dictionary<string, string> routes,
        IReadOnlyList<NativeSheetRule> rules,
        bool isStartup = false)
    {
        var previousRoutes = _resolver.Snapshot();

        if (_hook is not null && string.Equals(_applyState.ServingKey, key, StringComparison.Ordinal))
        {
            _resolver.Update(routes);
            PublishStatus(rules, pool, serving: true);
            return true;
        }

        _resolver.Update(routes);

        if (_hook is null)
        {
            var hook = new GameFileRedirectHook(
                _interop,
                _sigScanner,
                _log,
                _resolver.Resolve,
                path =>
                {
                    if (_loggedReads.TryAdd(path, 0))
                        _log.Info("Native pages: game read {Path}", path);
                });

            if (!hook.Install(out var error))
            {
                _resolver.Clear();
                hook.Dispose();
                NativeUiRuntime.SetServed(null);
                NativeUiRuntime.Serving = false;
                _applyState.PauseServing();
                SetStatus(Status with
                {
                    Preparing = false,
                    Serving = false,
                    Message = "Native pages are prepared, but the file reader could not be hooked.",
                    Error = error,
                    CachePath = pool.Root,
                });
                return false;
            }

            _hook = hook;
        }

        _servingPool = pool;
        _servingManifest = manifest;
        _servingEnvKey = envKey;
        _applyState.MarkServing(key);

        NativePagePool.PruneOtherEnvironmentsAsync(_cacheRoot, Path.GetFileName(pool.Root));

        var served = manifest.Components
            .Select(name => Enum.TryParse<NativeComponent>(name, out var component) ? component : (NativeComponent?)null)
            .Where(component => component is not null)
            .Select(component => component!.Value)
            .ToArray();

        NativeUiRuntime.SetServed(served);
        NativeUiRuntime.Serving = true;
        _log.Info("Native pages: serving components {Components}.", string.Join(", ", served));
        PublishStatus(rules, pool, serving: true);

        if (!isStartup)
        {
            _loggedReads.Clear();
            _hook?.ClearLoggedMisses();
            var changedSheets = ExdCacheFlushPolicy.ComputeChangedSheets(previousRoutes, _resolver.Snapshot());
            FlushChangedSheetsAndTrackRestart(changedSheets);
            RoutesApplied?.Invoke();
        }

        return true;
    }

    private void RetryPreparationLater()
    {
        _attemptedKey = string.Empty;
        _keyDirty = true;
        _nextPrepareAttempt = DateTime.UtcNow + TimeSpan.FromSeconds(30);
    }

    private void PublishStatus(IReadOnlyList<NativeSheetRule> rules, NativePagePool? pool, bool serving)
    {
        var manifest = _servingManifest;
        SetStatus(new NativePageStatus(
            true,
            true,
            false,
            serving,
            manifest?.Sheets ?? rules.Count,
            manifest?.Pages ?? 0,
            serving
                ? "Game pages are active."
                : "Native pages are prepared but not serving.",
            _rawStore.Root,
            pool?.Root ?? string.Empty,
            FormatRealErrors(manifest?.Skipped)));
    }

    private void Stop(string message)
    {
        var wasActive = NativeUiRuntime.Serving
                        || _resolver.Count > 0
                        || Status.Serving
                        || Status.Enabled
                        || Status.Preparing;

        if (!wasActive && _prepareTask is null)
            return;

        PauseServing();
        lock (_gate)
        {
            _prepareCancellation?.Cancel();
            _prepareCancellation?.Dispose();
            _prepareCancellation = null;
            _prepareTask = null;
        }
        if (!wasActive)
            return;

        SetStatus(new NativePageStatus(
            false,
            _rawStore.Source is not null,
            false,
            false,
            0,
            0,
            message,
            _rawStore.Root,
            string.Empty,
            null));
    }

    private void CancelPreparation()
    {
        lock (_gate)
        {
            _prepareCancellation?.Cancel();
            _prepareCancellation?.Dispose();
            _prepareCancellation = null;
            _prepareTask = null;
        }
    }

    private void PauseServing(bool flushRingBuffer = true)
    {
        var previousRoutes = _resolver.Snapshot();
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        _resolver.Clear();
        _applyState.PauseServing();
        _servingPool = null;
        _servingManifest = null;
        _servingEnvKey = string.Empty;

        if (flushRingBuffer && previousRoutes.Count > 0 && !_disposed)
        {
            _loggedReads.Clear();
            _hook?.ClearLoggedMisses();
            var changedSheets = ExdCacheFlushPolicy.ComputeChangedSheets(previousRoutes, null);
            FlushChangedSheetsAndTrackRestart(changedSheets);
            RoutesApplied?.Invoke();
        }
    }

    private void FlushChangedSheetsAndTrackRestart(IReadOnlyList<string> changedSheets)
    {
        if (changedSheets.Count == 0)
            return;

        _ = _exdReloader.FlushRingBufferSheetsAsync(changedSheets).ContinueWith(
            task =>
            {
                if (_disposed)
                    return;

                if (task.IsFaulted || task.IsCanceled || ExdCacheFlushPolicy.RequiresRestart(task.Result))
                    Volatile.Write(ref _restartPending, true);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void RefreshDesiredKey(bool enabled)
    {
        if (!enabled)
        {
            _applyState.SetDesiredKey(string.Empty);
            return;
        }

        var rules = NativeUiPolicy.EnabledRules(_configuration);
        if (rules.Count == 0 && !NativeUiPolicy.IsComponentEnabled(_configuration, NativeComponent.Others))
        {
            _applyState.SetDesiredKey(string.Empty);
            return;
        }

        var (rawVersion, fallbackVersion) = ResolveActiveRawVersions(
            _rawStore.Source is not null,
            _rawStore.Version,
            _rawStore.IsFallbackReady(),
            _rawStore.FallbackVersion);
        if (rawVersion.Length == 0 && fallbackVersion.Length == 0)
            return;

        _applyState.SetDesiredKey(BuildKey(rules, BuildEnvironmentKey(rawVersion, fallbackVersion)));
    }

    private void DisposeHook()
    {
        PauseServing(flushRingBuffer: false);
        _hook?.Dispose();
        _hook = null;
    }

    private bool GubalLoaded()
        => _pluginInterface.InstalledPlugins.Any(plugin =>
            plugin.IsLoaded && string.Equals(plugin.InternalName, "Gubal", StringComparison.OrdinalIgnoreCase));

    internal static (string PrimaryVersion, string FallbackVersion) ResolveActiveRawVersions(
        bool hasPrimarySource,
        string primaryVersion,
        bool isFallbackReady,
        string fallbackVersion)
        => (hasPrimarySource ? primaryVersion : string.Empty,
            isFallbackReady ? fallbackVersion : string.Empty);

    private string BuildEnvironmentKey(string? rawVersion = null, string? fallbackRawVersion = null)
    {
        var (activePrimary, activeFallback) = ResolveActiveRawVersions(
            _rawStore.Source is not null,
            _rawStore.Version,
            _rawStore.IsFallbackReady(),
            _rawStore.FallbackVersion);
        return BuildEnvironmentKey(
            GameVersion(),
            _configuration,
            rawVersion ?? activePrimary,
            fallbackRawVersion ?? activeFallback,
            _dataManager.Language);
    }

    internal static string BuildEnvironmentKey(
        string gameVersion,
        Configuration configuration,
        string primaryVersion,
        string fallbackVersion,
        ClientLanguage clientLanguage)
    {
        var baseKey = NativePageCacheKey.Build(
            gameVersion,
            configuration.Variant.ToString(),
            primaryVersion,
            FormatVersion,
            []);

        var fallbackPart = fallbackVersion.Length > 0
            ? "|rawfb:" + fallbackVersion
            : string.Empty;

        return baseKey
               + fallbackPart
               + "|conversion:" + configuration.Conversion
               + "|language:" + clientLanguage;
    }

    private string BuildKey(
        IReadOnlyList<NativeSheetRule> rules,
        string environmentKey)
        => BuildKey(_configuration, rules, environmentKey);

    internal static string BuildKey(
        Configuration configuration,
        IReadOnlyList<NativeSheetRule> rules,
        string environmentKey)
    {
        var parts = rules
            .Select(rule => BuildRuleKeyPart(rule, configuration))
            .OrderBy(static value => value, StringComparer.Ordinal);

        // Script pages are selected from the pack at preparation time. Markers keep the early
        // hook's key equal to the prepared key without listing thousands of sheet names here.
        var scripts = NativeUiPolicy.ScriptComponents(configuration);
        var scriptPart = scripts.Count == 0
            ? string.Empty
            : "|scripts:" + string.Join(",", scripts.OrderBy(component => component.ToString(), StringComparer.Ordinal));

        var allPart = configuration.PageAllSheets ? "|all:1" : string.Empty;
        var othersPart = NativeUiPolicy.IsComponentEnabled(configuration, NativeComponent.Others) ? "|others:1" : string.Empty;

        return environmentKey
               + "|policy:" + NativeUiPolicy.ScriptPolicyVersion
               + "|rules:" + string.Join("|", parts)
               + scriptPart
               + allPart
               + othersPart;
    }

    internal static string BuildRuleKeyPart(NativeSheetRule rule, Configuration configuration)
    {
        var mode = configuration.PageAllSheets
            ? NativePageTextMode.Chinese
            : rule.Mode(configuration);
        var rowFilterPart = !configuration.PageAllSheets && rule.RowFilter != ScriptRowFilter.All
            ? $":f{(int)rule.RowFilter:x}"
            : string.Empty;
        var slotPart = !configuration.PageAllSheets && rule.AllowedStringSlots is { Length: > 0 }
            ? $":s{FormatSlotKey(rule.AllowedStringSlots)}"
            : string.Empty;
        return $"{rule.Sheet}:{(int)mode}{rowFilterPart}{slotPart}";
    }

    internal static string ResolveRuleBucket(NativeSheetRule rule, Configuration configuration)
    {
        var mode = configuration.PageAllSheets ? NativePageTextMode.Chinese : rule.Mode(configuration);
        var rowFilter = configuration.PageAllSheets ? ScriptRowFilter.All : rule.RowFilter;
        var ruleAllowedSlots = configuration.PageAllSheets ? null : rule.AllowedSlotSet();
        var ruleBilingualSlots = mode == NativePageTextMode.Bilingual ? rule.BilingualSlotSet() : null;
        var effectiveBilingualForBucket = ruleAllowedSlots is not null && ruleBilingualSlots is not null
            ? IntersectSlots(ruleBilingualSlots, ruleAllowedSlots)
            : null;

        return NativePagePool.BucketFor(
            mode,
            rowFilter,
            ruleAllowedSlots,
            totalStringColumns: 0,
            effectiveBilingualForBucket);
    }

    private static string FormatSlotKey(int[] slots)
    {
        var sorted = slots
            .Where(static slot => slot >= 0)
            .Distinct()
            .OrderBy(static slot => slot)
            .ToArray();
        if (sorted.Length == 0)
            return "0";

        if (sorted[^1] < 64)
        {
            ulong mask = 0;
            foreach (var slot in sorted)
                mask |= 1UL << slot;

            return mask.ToString("x");
        }

        return "l" + string.Join(",", sorted);
    }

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

    private static string LanguageSuffix(ClientLanguage language)
        => language switch
        {
            ClientLanguage.Japanese => "ja",
            ClientLanguage.German => "de",
            ClientLanguage.French => "fr",
            _ => "en",
        };

    private void SetStatus(NativePageStatus status) => Volatile.Write(ref _status, status);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        lock (_gate)
        {
            _prepareCancellation?.Cancel();
            _prepareCancellation?.Dispose();
            _prepareCancellation = null;
            _prepareTask = null;
        }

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
