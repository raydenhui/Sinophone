using System.Collections.Concurrent;
using System.Text.Json;
using Sinophone.Display;
using Sinophone.Native;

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
    private const int FormatVersion = 13;

    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IDataManager _dataManager;
    private readonly IGameInteropProvider _interop;
    private readonly ISigScanner _sigScanner;
    private readonly NativePackStore _packStore;
    private readonly NativeRawDataStore _rawStore;
    private readonly PluginLog _log;
    private readonly string _cacheRoot;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, byte> _loggedReads = new(StringComparer.OrdinalIgnoreCase);

    private GameFileRedirectHook? _hook;
    private Task<PrepareResult>? _prepareTask;
    private CancellationTokenSource? _prepareCancellation;
    private NativePagePool? _servingPool;
    private ActivePageManifest? _servingManifest;
    private string _servingKey = string.Empty;
    private string _servingEnvKey = string.Empty;
    private string _attemptedKey = string.Empty;
    private string _lastKey = string.Empty;
    private bool _autoPrepare = true;
    private bool _keyDirty = true;
    private string _lastPackHash = string.Empty;
    private string _lastFallbackHash = string.Empty;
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
        NativePackStore packStore,
        NativeRawDataStore rawStore,
        IPluginLog log)
    {
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _dataManager = dataManager;
        _interop = interop;
        _sigScanner = sigScanner;
        _packStore = packStore;
        _rawStore = rawStore;
        _log = new PluginLog(log, configuration, LogCategory.Data);
        _cacheRoot = Path.Combine(pluginInterface.GetPluginConfigDirectory(), "native", "pages");
        _status = new NativePageStatus(
            false,
            false,
            false,
            false,
            0,
            0,
            "Native pages are off.",
            packStore.PackPath,
            string.Empty,
            null);
    }

    public NativePageStatus Status => Volatile.Read(ref _status);

    /// <summary>True after a page-relevant setting changed and the game has not restarted.</summary>
    public bool RestartPending => Volatile.Read(ref _restartPending);

    public NativePackStore PackStore => _packStore;

    public NativeRawDataStore RawStore => _rawStore;

    /// <summary>The running game version the raw archive must match.</summary>
    public string TargetGameVersion => GameVersion();

    /// <summary>Called from Plugin.OnTick. Loads the pack and starts or finishes preparation.</summary>
    public void Tick()
    {
        if (_disposed)
            return;

        _packStore.Poll();
        _rawStore.Poll(GameVersion());
        PollPreparation();

        var rawVersion = _rawStore.IsReadyFor(GameVersion()) ? _rawStore.Version : string.Empty;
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
            Stop("Native pages are off.");
            if (_configuration.Enabled
                && (NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.Actions)
                    || NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.ActionDescriptions)
                    || NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.Map)))
            {
                _packStore.EnsureLoaded();
                if (NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.Actions)
                    || NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.ActionDescriptions))
                {
                    _rawStore.EnsureAutomaticUpdate(GameVersion());
                }
            }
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

        if (NativeUiPolicy.UsesRawComponents(_configuration)
            || NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.Actions)
            || NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.ActionDescriptions))
        {
            _rawStore.EnsureAutomaticUpdate(GameVersion());
        }

        _packStore.EnsureLoaded();
        if (!_packStore.IsLoaded)
        {
            // An early hook serves the prepared cache while the pack finishes loading. Keep the
            // serving status instead of replacing it with the pack's loading message.
            if (_hook is null
                && (Status.PackLoaded || !string.Equals(Status.Message, _packStore.Status, StringComparison.Ordinal)))
            {
                SetStatus(new NativePageStatus(
                    true,
                    false,
                    false,
                    false,
                    0,
                    0,
                    _packStore.Status,
                    _packStore.PackPath,
                    string.Empty,
                    null));
            }

            return;
        }

        if (_configuration.UseFallbackVariant && !_packStore.FallbackAttempted)
        {
            SetStatus(new NativePageStatus(
                true,
                true,
                false,
                false,
                0,
                0,
                "Loading the fallback native pack...",
                _packStore.PackPath,
                string.Empty,
                null));
            return;
        }

        var fallbackHash = _configuration.UseFallbackVariant ? _packStore.FallbackHash : string.Empty;
        if (!string.Equals(_lastPackHash, _packStore.Hash, StringComparison.Ordinal)
            || !string.Equals(_lastFallbackHash, fallbackHash, StringComparison.Ordinal))
        {
            _lastPackHash = _packStore.Hash;
            _lastFallbackHash = fallbackHash;
            _keyDirty = true;
        }

        if (!_keyDirty)
            return;

        var rules = NativeUiPolicy.EnabledRules(_configuration);
        if (rules.Count == 0 && !NativeUiPolicy.IsComponentEnabled(_configuration, NativeComponent.Others))
        {
            Stop("No native component is enabled.");
            return;
        }

        var envKey = BuildEnvironmentKey();
        var key = BuildKey(rules, envKey);
        _keyDirty = false;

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

        if (_hook is not null && _servingKey == key)
            return;

        if (DateTime.UtcNow < _nextPrepareAttempt)
        {
            // A failed prepare is retried after a delay, not on every tick.
            _keyDirty = true;
            return;
        }

        if (_prepareTask is null && _attemptedKey != key && _autoPrepare)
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
                false,
                0,
                0,
                "Native pages need preparation. Press Prepare pages to build them.",
                _packStore.PackPath,
                EnvironmentDirectory(envKey),
                null));
        }
    }

    /// <summary>
    /// Installs the file hook during plugin load, before the game reads its sheets. The game reads
    /// some sheets at startup, so a hook installed on the first tick arrives too late for them.
    /// This only needs the pack file's hash to find the prepared cache; the pack still loads on a
    /// worker as usual.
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

        if (_packStore.Artifact is not null)
            return;

        var rules = NativeUiPolicy.EnabledRules(_configuration);
        if (rules.Count == 0 && !NativeUiPolicy.IsComponentEnabled(_configuration, NativeComponent.Others))
            return;

        var hash = _packStore.HashOfFile();
        if (hash.Length == 0)
            return;

        _lastPackHash = hash;
        _lastFallbackHash = _configuration.UseFallbackVariant ? _packStore.FallbackHashOfFile() : string.Empty;
        _lastRawVersion = _rawStore.IsInstalledReadyFor(GameVersion()) ? _rawStore.Version : string.Empty;
        _lastFallbackRawVersion = _rawStore.IsFallbackInstalledReady() ? _rawStore.FallbackVersion : string.Empty;
        _keyDirty = false;
        _lastKey = string.Empty;

        var envKey = BuildEnvironmentKey(hash, _lastFallbackHash);
        var key = BuildKey(rules, envKey);
        _lastKey = key;

        var pool = new NativePagePool(EnvironmentDirectory(envKey));
        if (!pool.TryLoadManifest(key, FormatVersion, out var manifest, out var routes, verifyFiles: false))
        {
            _log.Debug("Native pages: no prepared cache at load; the first tick will prepare one.");
            return;
        }

        _attemptedKey = key;
        Enable(key, envKey, pool, manifest, routes, rules);
        _log.Debug("Native pages: installed the early hook at plugin load from the prepared cache.");
    }

    /// <summary>Marks the current key stale after a settings change.</summary>
    public void ApplySettings(bool pageSettingsChanged = false)
    {
        if (pageSettingsChanged)
        {
            _restartPending = true;
            _log.Info("Native pages: page settings changed; restart pending.");
        }

        _keyDirty = true;
    }

    /// <summary>Re-enables automatic preparation from the existing pool without wiping it.</summary>
    public void ResumeAutoPrepare()
    {
        _autoPrepare = true;
        _keyDirty = true;
        _nextPrepareAttempt = DateTime.MinValue;
    }

    /// <summary>Rebuilds the current environment pool from scratch, for example after a pack change.</summary>
    public void RequestPreparation()
    {
        _log.Info("Native pages: preparation requested; restart pending.");
        _restartPending = true;
        _autoPrepare = true;
        _keyDirty = true;
        _nextPrepareAttempt = DateTime.MinValue;
        _packStore.Reload();
        _attemptedKey = string.Empty;
        _lastKey = string.Empty;
        CancelPreparation();
        DisposeHook();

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
        _autoPrepare = false;
        CancelPreparation();
        DisposeHook();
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
                Message = "Native page cache cleared. Prepare again, then restart.",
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

        var cancellation = new CancellationTokenSource();
        _prepareCancellation = cancellation;
        // Keep the current hook and NativeUiRuntime.Serving active while preparing a new config
        // unless we are rebuilding in a different environment pool directory.
        if (_hook is not null && !string.Equals(_servingEnvKey, envKey, StringComparison.Ordinal))
            DisposeHook();
        _log.Info("Native pages: preparing {Sheets} sheet(s).", rules.Count);

        var poolRoot = EnvironmentDirectory(envKey);
        SetStatus(new NativePageStatus(
            true,
            true,
            true,
            _hook is not null,
            Status.Sheets,
            Status.Pages,
            "Preparing native pages...",
            _packStore.PackPath,
            poolRoot,
            null));

        _prepareTask = Task.Run(() =>
        {
            try
            {
                return Prepare(envKey, key, rules, cancellation.Token);
            }
            catch (Exception ex)
            {
                return new PrepareResult(envKey, key, 0, 0, ex.Message, [], []);
            }
        }, cancellation.Token);
    }

    private PrepareResult Prepare(
        string envKey,
        string key,
        IReadOnlyList<NativeSheetRule> baseRules,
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

        var artifact = _packStore.Artifact;
        if (artifact is null)
            return new PrepareResult(envKey, key, 0, 0, "The native pack is not loaded.", [], []);

        var fallbackArtifact = _configuration.UseFallbackVariant ? _packStore.FallbackArtifact : null;
        var rules = NativeUiPolicy.ExpandScripts(_configuration, baseRules, artifact, fallbackArtifact);

        var poolIndex = pool.LoadIndex(FormatVersion);
        var indexDirty = false;

        var language = LanguageSuffix(_dataManager.Language);
        var rawSource = _rawStore.IsReadyFor(GameVersion()) ? _rawStore.Source : null;
        var fallbackRawSource = _rawStore.IsFallbackReady() ? _rawStore.FallbackSource : null;
        var fallbackVariant = _configuration.Variant == ChineseVariant.Traditional
            ? ChineseVariant.Simplified
            : ChineseVariant.Traditional;
        var fallbackConversion = fallbackVariant == ChineseVariant.Simplified
            ? ChineseConversion.SimplifiedToTraditional
            : ChineseConversion.TraditionalToSimplified;
        string ConvertFallback(string text) => ChineseConverter.Convert(text, fallbackConversion);

        var written = new Dictionary<string, (string Sheet, string Bucket)>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        var servedSheets = new HashSet<string>(StringComparer.Ordinal);
        var completeSheets = new HashSet<string>(StringComparer.Ordinal);
        var changedSheets = new HashSet<string>(StringComparer.Ordinal);
        var rulePages = new List<(NativeSheetRule Rule, string Bucket, List<string> Paths)>();
        var otherSheetsWritten = 0;

        try
        {
            foreach (var rule in rules)
            {
                token.ThrowIfCancellationRequested();

                var mode = _configuration.PageAllSheets ? NativePageTextMode.Chinese : rule.Mode(_configuration);
                var bucket = mode == NativePageTextMode.Bilingual
                    ? NativePagePool.BucketBilingual
                    : NativePagePool.BucketChinese;
                var entryKey = NativePagePool.EntryKey(bucket, rule.Sheet);

                if (poolIndex.Sheets.TryGetValue(entryKey, out var cached)
                    && pool.HasAllPages(bucket, cached.Pages))
                {
                    foreach (var path in cached.Pages)
                        written[path] = (rule.Sheet, bucket);

                    servedSheets.Add(rule.Sheet);
                    completeSheets.Add(rule.Sheet);
                    if (cached.Changed)
                        changedSheets.Add(rule.Sheet);
                    rulePages.Add((rule, bucket, cached.Pages));
                    continue;
                }

                if (poolIndex.Skipped.TryGetValue(entryKey, out var cachedSkip))
                {
                    skipped.Add(cachedSkip);
                    continue;
                }

                var exh = _dataManager.GameData.GetFile($"exd/{rule.Sheet}.exh");
                if (exh is null)
                {
                    var reason = $"{rule.Sheet}: no EXH";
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
                    skipped.Add(reason);
                    poolIndex.Skipped[entryKey] = reason;
                    indexDirty = true;
                    continue;
                }

                var suffix = schema.PageSuffix(language);
                var rulePaths = schema.Pages
                    .Select(page => $"exd/{rule.Sheet}_{page.StartId}{suffix}.exd")
                    .ToList();
                var targetCache = pool.CacheFor(bucket);

                var rawSheet = artifact.Sheets.GetValueOrDefault(rule.Sheet);
                var fallbackSheet = fallbackArtifact?.Sheets.GetValueOrDefault(rule.Sheet);
                var mergedSheet = NativeSheetFallback.Merge(rawSheet, fallbackSheet, ConvertFallback);
                var sheet = mergedSheet is null ? null : NativeSheetFilter.Filter(mergedSheet, rule.Columns);

                // Serve exact raw EXD bytes whenever the rule does not need bilingual English text.
                if (_configuration.PageAllSheets || NativeUiPolicy.UsesRaw(rule, _configuration))
                {
                    var primaryRawCompatible = rawSource is not null
                                               && rawSource.TryGetSchema(rule.Sheet, out var sourceSchema)
                                               && NativeRawPageSource.CompatibleLayout(schema, sourceSchema);
                    var fallbackRawCompatible = fallbackRawSource is not null
                                                && fallbackRawSource.TryGetSchema(rule.Sheet, out var fallbackSchema)
                                                && NativeRawPageSource.CompatibleLayout(schema, fallbackSchema);

                    if (primaryRawCompatible || fallbackRawCompatible)
                    {
                        var rawPages = PrepareRawRule(
                            rule,
                            schema,
                            language,
                            primaryRawCompatible ? rawSource : null,
                            fallbackRawCompatible ? fallbackRawSource : null,
                            ConvertFallback,
                            targetCache,
                            skipped,
                            _configuration.UseFallbackVariant ? sheet : null);

                        if (rulePaths.Count > 0 && rawPages == rulePaths.Count)
                        {
                            foreach (var path in rulePaths)
                                written[path] = (rule.Sheet, bucket);

                            servedSheets.Add(rule.Sheet);
                            completeSheets.Add(rule.Sheet);
                            changedSheets.Add(rule.Sheet);
                            poolIndex.Sheets[entryKey] = new PoolSheetEntry
                            {
                                Pages = rulePaths,
                                Changed = true,
                            };
                            poolIndex.Skipped.Remove(entryKey);
                            indexDirty = true;
                            rulePages.Add((rule, bucket, rulePaths));
                            continue;
                        }

                        // A partial raw write is not a page source. The text route replaces it.
                        foreach (var path in rulePaths)
                            targetCache.Delete(path);
                    }
                }

                if (mergedSheet is null)
                {
                    var reason = $"{rule.Sheet}: not in pack";
                    skipped.Add(reason);
                    poolIndex.Skipped[entryKey] = reason;
                    indexDirty = true;
                    continue;
                }

                if (sheet is null)
                {
                    var reason = $"{rule.Sheet}: no matching column";
                    skipped.Add(reason);
                    poolIndex.Skipped[entryKey] = reason;
                    indexDirty = true;
                    continue;
                }

                var set = NativePageSetBuilder.Build(
                    rule.Sheet,
                    language,
                    schema,
                    sheet,
                    page => _dataManager.GameData.GetFile($"exd/{rule.Sheet}_{page}{suffix}.exd")?.Data,
                    mode,
                    (string text, out byte[] bytes, out NativeTextEncodeError error) =>
                        LuminaMacroEncoder.TryEncode(
                            ChineseConverter.Convert(text, _configuration.Conversion),
                            out bytes,
                            out error),
                    rule.BilingualColumnSet());

                if (set.Pages.Count == 0)
                {
                    skipped.Add($"{rule.Sheet}: no page read");
                    continue;
                }

                var writtenPaths = new List<string>(set.Pages.Count);
                foreach (var page in set.Pages)
                {
                    if (page.Result.Error is not null)
                    {
                        skipped.Add($"{page.GamePath}: {page.Result.Error}");
                        continue;
                    }

                    if (!targetCache.Write(page.GamePath, page.Data))
                    {
                        skipped.Add($"{page.GamePath}: write failed");
                        continue;
                    }

                    writtenPaths.Add(page.GamePath);
                }

                var complete = set.MissingPages == 0 && writtenPaths.Count == set.Pages.Count;
                if (!complete)
                {
                    // A partially written sheet is not a safe page source. Drop it and let the
                    // handler keep the surface, or let another component's complete pages win.
                    foreach (var path in writtenPaths)
                        targetCache.Delete(path);

                    skipped.Add($"{rule.Sheet}: incomplete page set");
                    continue;
                }

                var sheetChanged = set.ChangedPages > 0;
                foreach (var path in writtenPaths)
                    written[path] = (rule.Sheet, bucket);

                servedSheets.Add(rule.Sheet);
                completeSheets.Add(rule.Sheet);
                if (sheetChanged)
                    changedSheets.Add(rule.Sheet);

                poolIndex.Sheets[entryKey] = new PoolSheetEntry
                {
                    Pages = writtenPaths,
                    Changed = sheetChanged,
                };
                poolIndex.Skipped.Remove(entryKey);
                indexDirty = true;
                rulePages.Add((rule, bucket, writtenPaths));
            }

            // Also cover any localized script sheets or unassigned sheets from the raw source so turning
            // on all components matches PageAllSheets without relying on the test switch.
            if (_configuration.PageAllSheets && (rawSource is not null || fallbackRawSource is not null))
            {
                var all = PrepareEverySheet(
                    pool,
                    poolIndex,
                    language,
                    rawSource,
                    fallbackRawSource,
                    ConvertFallback,
                    token,
                    skipped,
                    written,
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
                    pool,
                    poolIndex,
                    language,
                    rawSource,
                    fallbackRawSource,
                    ConvertFallback,
                    token,
                    skipped,
                    written,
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

        var served = Enum.GetValues<NativeComponent>()
            .Where(component => IsComponentServed(
                component,
                _configuration,
                servedSheets,
                completeSheets,
                changedSheets,
                otherSheetsWritten))
            .ToArray();

        // Keep every built file in the shared pool, and include only served components in this
        // configuration's active route manifest so disabling one component takes zero rebuild time.
        if (!_configuration.PageAllSheets)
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

        pool.SaveManifest(key, manifest);
        var savedRoutes = pool.TryLoadManifest(key, FormatVersion, out _, out var resolvedRoutes, verifyFiles: false)
            ? resolvedRoutes
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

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

    private static bool IsComponentServed(
        NativeComponent component,
        Configuration configuration,
        HashSet<string> servedSheets,
        HashSet<string> completeSheets,
        HashSet<string> changedSheets,
        int otherSheetsWritten)
    {
        if (!NativeUiPolicy.IsComponentEnabled(configuration, component))
            return false;

        if (component == NativeComponent.Others)
            return otherSheetsWritten > 0;

        var primary = NativeUiPolicy.PrimarySheet(component);
        if (servedSheets.Contains(primary)
            && completeSheets.Contains(primary)
            && changedSheets.Contains(primary))
        {
            return true;
        }

        return component == NativeComponent.Subtitles
               && servedSheets.Any(static sheet => sheet.StartsWith("cut_scene/", StringComparison.OrdinalIgnoreCase));
    }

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
        CancellationToken token,
        List<string> skipped,
        Dictionary<string, (string Sheet, string Bucket)> written,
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

            if (servedSheets.Contains(name))
                continue;

            var entryKey = NativePagePool.EntryKey(bucket, name);
            if (poolIndex.Sheets.TryGetValue(entryKey, out var cached)
                && pool.HasAllPages(bucket, cached.Pages))
            {
                foreach (var path in cached.Pages)
                    written[path] = (name, bucket);

                servedSheets.Add(name);
                completeSheets.Add(name);
                if (cached.Changed)
                    changedSheets.Add(name);
                sheets++;
                pages += cached.Pages.Count;
                continue;
            }

            if (poolIndex.Skipped.TryGetValue(entryKey, out var cachedSkip))
            {
                skipped.Add(cachedSkip);
                continue;
            }

            if (!PrepareRawSheetFromSource(
                    name, bucket, pool.ChineseCache, language, raw, fallbackRaw, convertFallback,
                    token, skipped, written, servedSheets, completeSheets, changedSheets,
                    poolIndex, entryKey, ref indexDirty, out var sheetPages, out _))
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
        NativePagePool pool,
        PoolIndex poolIndex,
        string language,
        NativeRawPageSource? raw,
        NativeRawPageSource? fallbackRaw,
        Func<string, string> convertFallback,
        CancellationToken token,
        List<string> skipped,
        Dictionary<string, (string Sheet, string Bucket)> written,
        HashSet<string> servedSheets,
        HashSet<string> completeSheets,
        HashSet<string> changedSheets,
        List<(NativeSheetRule Rule, string Bucket, List<string> Paths)> rulePages)
    {
        var othersEnabled = NativeUiPolicy.IsComponentEnabled(_configuration, NativeComponent.Others);
        var scriptSheets = 0;
        var otherSheets = 0;
        var indexDirty = false;
        const string bucket = NativePagePool.BucketChinese;

        foreach (var name in _dataManager.GameData.Excel.SheetNames)
        {
            token.ThrowIfCancellationRequested();

            if (servedSheets.Contains(name))
                continue;

            var isScript = NativeSheetCatalog.IsScriptSheet(name);
            NativeComponent[] owners;
            if (isScript)
            {
                owners = NativeUiPolicy.ScriptOwnersFor(name)
                    .Where(component => NativeUiPolicy.IsComponentEnabled(_configuration, component))
                    .ToArray();
                if (owners.Length == 0)
                    continue;
            }
            else
            {
                if (!othersEnabled || NativeUiPolicy.RuleFor(name) is not null)
                    continue;

                owners = [NativeComponent.Others];
            }

            var entryKey = NativePagePool.EntryKey(bucket, name);
            if (poolIndex.Sheets.TryGetValue(entryKey, out var cached)
                && pool.HasAllPages(bucket, cached.Pages))
            {
                foreach (var path in cached.Pages)
                    written[path] = (name, bucket);

                servedSheets.Add(name);
                completeSheets.Add(name);
                if (cached.Changed)
                    changedSheets.Add(name);
                rulePages.Add((new NativeSheetRule(name, owners, [], false), bucket, cached.Pages));
                if (isScript)
                    scriptSheets++;
                else
                    otherSheets++;
                continue;
            }

            if (poolIndex.Skipped.TryGetValue(entryKey, out var cachedSkip))
            {
                skipped.Add(cachedSkip);
                continue;
            }

            if (!PrepareRawSheetFromSource(
                    name, bucket, pool.ChineseCache, language, raw, fallbackRaw, convertFallback,
                    token, skipped, written, servedSheets, completeSheets, changedSheets,
                    poolIndex, entryKey, ref indexDirty, out _, out var sheetPaths))
            {
                continue;
            }

            rulePages.Add((new NativeSheetRule(name, owners, [], false), bucket, sheetPaths));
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
        CancellationToken token,
        List<string> skipped,
        Dictionary<string, (string Sheet, string Bucket)> written,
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
            skipped.Add(reason);
            poolIndex.Skipped[entryKey] = reason;
            indexDirty = true;
            return false;
        }

        // Skip binary/identifier-only sheets with no localized strings.
        if (!schema.HasLanguages || schema.StringColumns.Length == 0)
            return false;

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
            skipped.Add(reason);
            poolIndex.Skipped[entryKey] = reason;
            indexDirty = true;
            return false;
        }

        var suffix = schema.PageSuffix(language);
        var complete = true;
        var filledCells = 0;
        var addedRows = 0;
        foreach (var page in schema.Pages)
        {
            token.ThrowIfCancellationRequested();
            byte[]? data = null;

            if (primaryOk
                && raw!.TryRead(name, page.StartId, out var primaryBytes)
                && NativeRawPageSource.CarriesExpectedRows(primaryBytes, page))
            {
                data = primaryBytes;
                if (fallbackOk && fallbackRaw!.TryRead(name, page.StartId, out var fbBytes))
                {
                    var mergedFb = ExdPageBuilder.MergeFallbackRaw(data, fbBytes, schema, convertFallback);
                    if (mergedFb.Error is null)
                        data = mergedFb.Data;
                }
            }
            else if (fallbackOk
                     && fallbackRaw!.TryRead(name, page.StartId, out var fbOnlyBytes)
                     && NativeRawPageSource.CarriesExpectedRows(fbOnlyBytes, page))
            {
                var converted = ExdPageBuilder.ConvertRawPage(fbOnlyBytes, schema, convertFallback);
                data = converted.Error is null ? converted.Data : fbOnlyBytes;
            }

            if (data is null)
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

            var path = $"exd/{name}_{page.StartId}{suffix}.exd";
            var merged = FillEmptyCellsFromGame(path, schema, page, data, skipped);
            filledCells += merged.PatchedCells;
            addedRows += merged.AddedRows;
            if (cache.Write(path, merged.Data))
                sheetPaths.Add(path);
        }

        if (!complete)
        {
            // A sheet is served whole or not at all: half a set leaves the game reading pages
            // from two different data versions.
            foreach (var path in sheetPaths)
            {
                cache.Delete(path);
                written.Remove(path);
            }

            sheetPaths.Clear();
            return false;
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

    /// <summary>
    /// Keeps the raw page's Chinese and takes the live client's text for cells the raw page leaves
    /// empty. It also adds a row the raw page lacks, because a row missing from the page is a row
    /// the game's lookup cannot find: the configuration sharing window came out blank this way.
    /// </summary>
    private NativePageBuildResult FillEmptyCellsFromGame(
        string gamePath,
        ExhSchema schema,
        ExhPage page,
        byte[] rawPage,
        List<string> skipped)
    {
        try
        {
            var game = _dataManager.GameData.GetFile(gamePath);
            if (game is null)
                return new NativePageBuildResult { Data = rawPage };

            var filled = ExdPageBuilder.FillEmptyCells(rawPage, game.Data, schema, page);
            if (filled.Error is not null)
            {
                skipped.Add($"{gamePath}: live rows kept: {filled.Error}");
                return new NativePageBuildResult { Data = rawPage };
            }

            return filled;
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Native pages: could not merge the live page into {Path}.", gamePath);
            return new NativePageBuildResult { Data = rawPage };
        }
    }

    /// <summary>
    /// Copies every target page of one sheet from the raw CN/TC archive. A missing source page
    /// returns zero so the caller can fall back to the text page builder. A <paramref name="fillSheet"/>
    /// replaces only cells whose raw text has no Han characters, such as an English line the TC
    /// client has not translated yet.
    /// </summary>
    private int PrepareRawRule(
        NativeSheetRule rule,
        ExhSchema schema,
        string language,
        NativeRawPageSource? raw,
        NativeRawPageSource? fallbackRaw,
        Func<string, string> convertFallback,
        NativePageCache cache,
        List<string> skipped,
        NativeSheet? fillSheet)
    {
        var suffix = schema.PageSuffix(language);
        var prepared = new List<(string Path, byte[] Data)>();
        var filledCells = 0;
        var addedRows = 0;

        // Read every page before writing any. A missing page falls back to the text route,
        // and a half-written raw set would otherwise be picked up as a complete sheet.
        foreach (var page in schema.Pages)
        {
            byte[]? data = null;
            if (raw is not null
                && raw.TryRead(rule.Sheet, page.StartId, out var primaryBytes)
                && NativeRawPageSource.CarriesExpectedRows(primaryBytes, page))
            {
                data = primaryBytes;
                if (fallbackRaw is not null && fallbackRaw.TryRead(rule.Sheet, page.StartId, out var fbBytes))
                {
                    var mergedFb = ExdPageBuilder.MergeFallbackRaw(data, fbBytes, schema, convertFallback);
                    if (mergedFb.Error is null)
                        data = mergedFb.Data;
                }
            }
            else if (fallbackRaw is not null
                     && fallbackRaw.TryRead(rule.Sheet, page.StartId, out var fbOnlyBytes)
                     && NativeRawPageSource.CarriesExpectedRows(fbOnlyBytes, page))
            {
                var converted = ExdPageBuilder.ConvertRawPage(fbOnlyBytes, schema, convertFallback);
                data = converted.Error is null ? converted.Data : fbOnlyBytes;
            }

            if (data is null)
            {
                skipped.Add($"{rule.Sheet}: raw page {page.StartId} missing");
                return 0;
            }

            var pagePath = $"exd/{rule.Sheet}_{page.StartId}{suffix}.exd";
            if (fillSheet is not null)
            {
                var patched = ExdPageBuilder.Patch(
                    data,
                    schema,
                    fillSheet,
                    NativePageTextMode.Chinese,
                    (string text, out byte[] encoded, out NativeTextEncodeError error) =>
                        LuminaMacroEncoder.TryEncode(
                            ChineseConverter.Convert(text, _configuration.Conversion),
                            out encoded,
                            out error),
                    bytes => NativeTextScript.IsProbablyUntranslated(bytes));

                if (patched.Error is null)
                {
                    data = patched.Data;
                }
                else
                {
                    skipped.Add($"{rule.Sheet}: raw fill skipped: {patched.Error}");
                }
            }

            // A cell the CN/TC client leaves empty draws nothing in the live client, and a row
            // the CN/TC page lacks cannot be found at all. Keep the Chinese the raw page has and
            // take the live text for the rest.
            var merged = FillEmptyCellsFromGame(pagePath, schema, page, data, skipped);
            filledCells += merged.PatchedCells;
            addedRows += merged.AddedRows;
            prepared.Add((pagePath, merged.Data));
        }

        foreach (var (path, data) in prepared)
        {
            if (!cache.Write(path, data))
            {
                skipped.Add($"{path}: raw write failed");
                return 0;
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

        return prepared.Count;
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

        if (result.Pages == 0 || result.Manifest is null || result.Routes is null)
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
        IReadOnlyList<NativeSheetRule> rules)
    {
        if (_hook is not null && _servingKey == key)
        {
            PublishStatus(rules, pool, serving: true);
            return true;
        }

        DisposeHook();
        var hook = new GameFileRedirectHook(
            _interop,
            _sigScanner,
            _log,
            path => routes.TryGetValue(NativePagePool.NormalizeGamePath(path), out var local) ? local : null,
            path =>
            {
                if (_loggedReads.TryAdd(path, 0))
                    _log.Info("Native pages: game read {Path}", path);
            });

        if (!hook.Install(out var error))
        {
            hook.Dispose();
            NativeUiRuntime.SetServed(null);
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
        _servingPool = pool;
        _servingManifest = manifest;
        _servingKey = key;
        _servingEnvKey = envKey;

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
            _packStore.PackPath,
            pool?.Root ?? string.Empty,
            FormatRealErrors(manifest?.Skipped)));
    }

    private void Stop(string message)
    {
        var wasActive = _hook is not null
                        || Status.Serving
                        || Status.Enabled
                        || Status.Preparing;

        if (!wasActive && _prepareTask is null)
            return;

        DisposeHook();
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
            _packStore.IsLoaded,
            false,
            false,
            0,
            0,
            message,
            _packStore.PackPath,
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

    private void DisposeHook()
    {
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        _hook?.Dispose();
        _hook = null;
        _servingPool = null;
        _servingManifest = null;
        _servingKey = string.Empty;
        _servingEnvKey = string.Empty;
    }

    private bool GubalLoaded()
        => _pluginInterface.InstalledPlugins.Any(plugin =>
            plugin.IsLoaded && string.Equals(plugin.InternalName, "Gubal", StringComparison.OrdinalIgnoreCase));

    private string BuildEnvironmentKey(string? hash = null, string? fallbackHash = null)
    {
        var baseKey = NativePageCacheKey.Build(
            GameVersion(),
            _configuration.Variant.ToString(),
            hash ?? _packStore.Hash,
            FormatVersion,
            []);

        var rawPart = _rawStore.IsReadyFor(GameVersion())
            ? "|raw:" + _rawStore.Version
            : string.Empty;

        var fallbackRawPart = _rawStore.IsFallbackReady()
            ? "|rawfb:" + _rawStore.FallbackVersion
            : string.Empty;

        var fallbackPart = _configuration.UseFallbackVariant
            ? "|fallback:" + (fallbackHash ?? _packStore.FallbackHash)
            : string.Empty;

        return baseKey
               + rawPart
               + fallbackRawPart
               + fallbackPart
               + "|conversion:" + _configuration.Conversion
               + "|language:" + _dataManager.Language;
    }

    private string BuildKey(
        IReadOnlyList<NativeSheetRule> rules,
        string environmentKey)
    {
        var parts = rules
            .Select(rule => NativeSheetFilter.CachePart(rule, _configuration.PageAllSheets
                ? NativePageTextMode.Chinese
                : rule.Mode(_configuration)))
            .OrderBy(static value => value, StringComparer.Ordinal);

        // Script pages are selected from the pack at preparation time. Markers keep the early
        // hook's key equal to the prepared key without listing thousands of sheet names here.
        var scripts = NativeUiPolicy.ScriptComponents(_configuration);
        var scriptPart = scripts.Count == 0
            ? string.Empty
            : "|scripts:" + string.Join(",", scripts.OrderBy(component => component.ToString(), StringComparer.Ordinal));

        var allPart = _configuration.PageAllSheets ? "|all:1" : string.Empty;
        var othersPart = NativeUiPolicy.IsComponentEnabled(_configuration, NativeComponent.Others) ? "|others:1" : string.Empty;

        return environmentKey
               + "|rules:" + string.Join("|", parts)
               + scriptPart
               + allPart
               + othersPart;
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
