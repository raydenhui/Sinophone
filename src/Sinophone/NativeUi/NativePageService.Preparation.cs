using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Native;

namespace Sinophone.NativeUi;

public sealed partial class NativePageService
{
    private void StartPreparation(string envKey, string key, IReadOnlyList<NativeSheetRule> rules)
    {
        Configuration configSnapshot;
        NativeRawPageSource? rawSource;
        NativeRawPageSource? fallbackRawSource;
        string poolRoot;

        lock (_gate)
        {
            if (_disposed || _prepareTask is not null)
                return;

            configSnapshot = SnapshotPrepareConfiguration(_configuration);
            rawSource = _rawStore.Source;
            fallbackRawSource = configSnapshot.UseFallbackVariant ? _rawStore.FallbackSource : null;

            var cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            _prepareCancellation = cancellation;
            poolRoot = EnvironmentDirectory(envKey);

            // Enqueue synchronously while holding _gate so any prior Clear/Invalidate completes
            // strictly before Prepare touches the pool directory.
            _prepareTask = _poolQueue.Enqueue(() =>
            {
                try
                {
                    if (_disposed || token.IsCancellationRequested)
                        return new PrepareResult(envKey, key, 0, 0, "Preparation cancelled.", [], []);

                    return Prepare(envKey, key, rules, configSnapshot, rawSource, fallbackRawSource, token);
                }
                catch (OperationCanceledException)
                {
                    return new PrepareResult(envKey, key, 0, 0, "Preparation cancelled.", [], []);
                }
                catch (Exception ex)
                {
                    return new PrepareResult(envKey, key, 0, 0, ex.Message, [], []);
                }
                finally
                {
                    cancellation.Dispose();
                }
            });
        }

        // Keep the persistent DoFileJob hook and current routes active while preparing a new config.
        _log.Info("Native pages: preparing {Sheets} sheet(s).", rules.Count);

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
            return new PrepareResult(
                envKey,
                key,
                existingManifest.Sheets,
                existingManifest.Pages,
                FormatRealErrors(existingManifest.Skipped) ?? string.Empty,
                existingManifest.Skipped,
                ParseManifestComponents(existingManifest),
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

        var language = TextLanguageHelpers.ClientLanguageSuffix(_dataManager.Language);
        var fallbackConversion = TextLanguageHelpers.EffectiveFallbackConversion(config.Variant, config.Conversion);
        string ConvertFallbackText(string text) => ChineseConverter.Convert(text, fallbackConversion);
        Func<string, string>? convertFallback = fallbackConversion != ChineseConversion.None
            ? ConvertFallbackText
            : null;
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

                if (TryReusePoolCache(
                        pool, poolIndex, entryKey, rule.Sheet, bucket,
                        written, skipped, handledSheets, servedSheets, completeSheets, changedSheets,
                        out var cachedPages))
                {
                    if (cachedPages is not null)
                        rulePages.Add((rule, bucket, cachedPages));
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
                    RecordEmptyPoolSheet(poolIndex, entryKey, rule.Sheet, handledSheets, ref indexDirty);
                    continue;
                }

                var effectiveAllowedSlots = NativeProtection.Default.AllowedStringSlotsFor(
                    rule.Sheet,
                    schema,
                    ruleAllowedSlots);
                if (effectiveAllowedSlots is { Count: 0 })
                {
                    _log.Debug("Native pages: skipped sheet {Sheet} because all string columns are protected.", rule.Sheet);
                    RecordEmptyPoolSheet(poolIndex, entryKey, rule.Sheet, handledSheets, ref indexDirty);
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
                    (builtPages, anyChanged, noMatchingRows, _) = BuildAndWriteRawPages(
                        rule.Sheet,
                        schema,
                        language,
                        primaryRawCompatible ? rawSource : null,
                        fallbackRawCompatible ? fallbackRawSource : null,
                        convertFallback,
                        convertOutput,
                        targetCache,
                        skipped,
                        bilingualSlots,
                        rowFilter,
                        filterMode,
                        effectiveAllowedSlots,
                        token);
                }
                else
                {
                    (builtPages, anyChanged, noMatchingRows) = PrepareCrossPatchRule(
                        rule,
                        schema,
                        language,
                        rawSource,
                        fallbackRawSource,
                        convertFallback,
                        convertOutput,
                        mode,
                        bilingualSlots,
                        rowFilter,
                        targetCache,
                        skipped,
                        filterMode,
                        effectiveAllowedSlots,
                        token);
                }

                if (noMatchingRows)
                {
                    RecordEmptyPoolSheet(poolIndex, entryKey, rule.Sheet, handledSheets, ref indexDirty);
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

            if (config.PageAllSheets && (rawSource is not null || fallbackRawSource is not null))
            {
                var all = PrepareEverySheet(
                    pool,
                    poolIndex,
                    language,
                    rawSource,
                    fallbackRawSource,
                    convertFallback,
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
                    convertFallback,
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

    private static bool TryReusePoolCache(
        NativePagePool pool,
        PoolIndex poolIndex,
        string entryKey,
        string sheetName,
        string bucket,
        Dictionary<string, (string Sheet, string Bucket)> written,
        List<string> skipped,
        HashSet<string> handledSheets,
        HashSet<string> servedSheets,
        HashSet<string> completeSheets,
        HashSet<string> changedSheets,
        out List<string>? cachedPages)
    {
        cachedPages = null;
        if (poolIndex.Sheets.TryGetValue(entryKey, out var cached))
        {
            if (!cached.Changed && cached.Pages.Count == 0)
            {
                handledSheets.Add(sheetName);
                return true;
            }

            if (pool.HasAllPages(bucket, cached.Pages))
            {
                foreach (var path in cached.Pages)
                    written[path] = (sheetName, bucket);

                handledSheets.Add(sheetName);
                servedSheets.Add(sheetName);
                completeSheets.Add(sheetName);
                if (cached.Changed)
                    changedSheets.Add(sheetName);
                cachedPages = cached.Pages;
                return true;
            }
        }

        if (poolIndex.Skipped.TryGetValue(entryKey, out var cachedSkip))
        {
            handledSheets.Add(sheetName);
            skipped.Add(cachedSkip);
            return true;
        }

        return false;
    }

    private static void RecordEmptyPoolSheet(
        PoolIndex poolIndex,
        string entryKey,
        string sheetName,
        HashSet<string> handledSheets,
        ref bool indexDirty)
    {
        handledSheets.Add(sheetName);
        poolIndex.Sheets[entryKey] = new PoolSheetEntry
        {
            Pages = [],
            Changed = false,
        };
        poolIndex.Skipped.Remove(entryKey);
        indexDirty = true;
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
        Func<string, string>? convertFallback,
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
            if (TryReusePoolCache(
                    pool, poolIndex, entryKey, name, bucket,
                    written, skipped, handledSheets, servedSheets, completeSheets, changedSheets,
                    out var cachedPages))
            {
                if (cachedPages is not null)
                {
                    sheets++;
                    pages += cachedPages.Count;
                }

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
        Func<string, string>? convertFallback,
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
            if (TryReusePoolCache(
                    pool, poolIndex, entryKey, name, bucket,
                    written, skipped, handledSheets, servedSheets, completeSheets, changedSheets,
                    out var cachedPages))
            {
                if (cachedPages is not null)
                {
                    rulePages.Add((new NativeSheetRule(name, owners, false, RowFilter: rowFilter), bucket, cachedPages));
                    if (isScript)
                        scriptSheets++;
                    else
                        otherSheets++;
                }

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
        Func<string, string>? convertFallback,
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

        if (!ShouldTranslateSchema(schema))
            return false;

        var effectiveAllowedSlots = NativeProtection.Default.AllowedStringSlotsFor(name, schema);
        if (effectiveAllowedSlots is { Count: 0 })
        {
            _log.Debug("Native pages: skipped sheet {Sheet} because all string columns are protected.", name);
            RecordEmptyPoolSheet(poolIndex, entryKey, name, handledSheets, ref indexDirty);
            return false;
        }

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

        var skippedBefore = skipped.Count;
        var (builtPages, anyChanged, noMatchingRows, writtenPaths) = BuildAndWriteRawPages(
            name,
            schema,
            language,
            primaryOk ? raw : null,
            fallbackOk ? fallbackRaw : null,
            convertFallback,
            convertOutput,
            cache,
            skipped,
            bilingualSlots: null,
            rowFilter,
            RowFilterMode.ScriptKey,
            effectiveAllowedSlots,
            token);

        if (noMatchingRows)
        {
            RecordEmptyPoolSheet(poolIndex, entryKey, name, handledSheets, ref indexDirty);
            return false;
        }

        if (builtPages == 0 || writtenPaths.Count == 0)
        {
            if (skipped.Count > skippedBefore)
            {
                var lastReason = skipped[^1];
                if (lastReason.StartsWith(name + ": raw page ", StringComparison.Ordinal))
                {
                    poolIndex.Skipped[entryKey] = lastReason;
                    indexDirty = true;
                }
            }

            return false;
        }

        sheetPaths = writtenPaths;
        foreach (var path in sheetPaths)
            written[path] = (name, bucket);

        handledSheets.Add(name);
        servedSheets.Add(name);
        completeSheets.Add(name);
        if (anyChanged)
            changedSheets.Add(name);
        poolIndex.Sheets[entryKey] = new PoolSheetEntry
        {
            Pages = sheetPaths,
            Changed = anyChanged,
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
        Func<string, string>? convertFallback,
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
            if (convertOutput is not null)
            {
                var outConverted = ExdPageBuilder.ConvertRawPage(data, schema, convertOutput);
                if (outConverted.Error is null)
                    data = outConverted.Data;
            }

            if (fallbackRawBytes is not null)
            {
                var mergedFb = ExdPageBuilder.MergeFallbackRaw(data, fallbackRawBytes, schema, convertFallback);
                if (mergedFb.Error is null)
                    data = mergedFb.Data;
            }
        }
        else if (fallbackRawBytes is not null)
        {
            if (convertFallback is not null)
            {
                var converted = ExdPageBuilder.ConvertRawPage(fallbackRawBytes, schema, convertFallback);
                data = converted.Error is null ? converted.Data : fallbackRawBytes;
            }
            else
            {
                data = fallbackRawBytes;
            }
        }

        if (data is null)
            return new RawPageBuildOutcome([], Changed: false, Failed: true, 0, 0);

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
    private (int BuiltPages, bool AnyChanged, bool NoMatchingRows, List<string> WrittenPaths) BuildAndWriteRawPages(
        string sheetName,
        ExhSchema schema,
        string language,
        NativeRawPageSource? raw,
        NativeRawPageSource? fallbackRaw,
        Func<string, string>? convertFallback,
        Func<string, string>? convertOutput,
        NativePageCache cache,
        List<string> skipped,
        IReadOnlySet<int>? bilingualSlots,
        ScriptRowFilter rowFilter,
        RowFilterMode filterMode,
        IReadOnlySet<int>? allowedStringSlots,
        CancellationToken token)
    {
        var suffix = schema.PageSuffix(language);
        var prepared = new List<(string Path, byte[] Data)>(schema.Pages.Length);
        var filledCells = 0;
        var addedRows = 0;
        var anyChanged = rowFilter == ScriptRowFilter.All && allowedStringSlots is null;

        foreach (var page in schema.Pages)
        {
            token.ThrowIfCancellationRequested();
            var pagePath = $"exd/{sheetName}_{page.StartId}{suffix}.exd";
            byte[]? gameBytes = null;
            if (rowFilter != ScriptRowFilter.All)
            {
                var gameFile = _dataManager.GameData.GetFile(pagePath);
                if (gameFile is null)
                {
                    skipped.Add($"{pagePath}: live page missing");
                    return (0, false, false, []);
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
                && raw.TryRead(sheetName, page.StartId, out var primaryCandidate)
                && NativeRawPageSource.CarriesExpectedRows(primaryCandidate, page))
            {
                primaryBytes = primaryCandidate;
            }

            byte[]? fallbackBytes = null;
            if (fallbackRaw is not null && fallbackRaw.TryRead(sheetName, page.StartId, out var fbCandidate))
            {
                if (primaryBytes is not null || NativeRawPageSource.CarriesExpectedRows(fbCandidate, page))
                    fallbackBytes = fbCandidate;
            }

            if (primaryBytes is null && fallbackBytes is null)
            {
                skipped.Add($"{sheetName}: raw page {page.StartId} missing");
                return (0, false, false, []);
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
                return (0, false, false, []);

            filledCells += built.FilledCells;
            addedRows += built.AddedRows;
            anyChanged |= built.Changed;
            prepared.Add((pagePath, built.Data));
        }

        if ((rowFilter != ScriptRowFilter.All || allowedStringSlots is not null) && !anyChanged)
            return (0, false, true, []);

        var writtenPaths = new List<string>(prepared.Count);
        foreach (var (path, data) in prepared)
        {
            if (!cache.Write(path, data))
            {
                foreach (var writtenPath in writtenPaths)
                    cache.Delete(writtenPath);

                skipped.Add($"{path}: raw write failed");
                return (0, false, false, []);
            }

            writtenPaths.Add(path);
        }

        if (filledCells > 0 || addedRows > 0)
        {
            _log.Info(
                "Native pages: {Sheet} took {Rows} row(s) and filled {Cells} cell(s) from the live page.",
                sheetName,
                addedRows,
                filledCells);
        }

        return (writtenPaths.Count, anyChanged, false, writtenPaths);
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
        Func<string, string>? convertFallback,
        Func<string, string>? convertOutput,
        NativePageTextMode mode,
        IReadOnlySet<int>? bilingualSlots,
        ScriptRowFilter rowFilter,
        NativePageCache cache,
        List<string> skipped,
        RowFilterMode filterMode = RowFilterMode.ScriptKey,
        IReadOnlySet<int>? allowedStringSlots = null,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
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
            token.ThrowIfCancellationRequested();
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
                primaryByCol = raw?.ReadSheetStringsByColumnIndex(rule.Sheet, token);
                fallbackByCol = fallbackRaw?.ReadSheetStringsByColumnIndex(rule.Sheet, token);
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
            token.ThrowIfCancellationRequested();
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
}
