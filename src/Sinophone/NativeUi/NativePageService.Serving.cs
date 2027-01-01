using Sinophone.Native;

namespace Sinophone.NativeUi;

public sealed partial class NativePageService
{
    private static readonly Dictionary<NativeComponent, string[]> FallbackProofSheets = new()
    {
        [NativeComponent.Selection] = ["GimmickYesNo", "CustomTalk", "GoldSaucerTalk"],
        [NativeComponent.QuestDetails] = ["QuestCustomTodo", "GimmickBill"],
        [NativeComponent.CodexAndNotes] = ["ScenarioTreeTips", "LoadingTips"],
        [NativeComponent.OverworldActivities] = ["Leve"],
        [NativeComponent.MinionsAndPets] = ["Pet"],
        [NativeComponent.CollectibleNames] = ["Title"],
        [NativeComponent.OtherItemNames] = ["EventItem"],
        [NativeComponent.ItemCategories] = ["Stain", "Orchestrion"],
        [NativeComponent.Shops] = ["SpecialShop", "TopicSelect"],
        [NativeComponent.CraftingLogs] = ["NotebookDivision", "SecretRecipeBook"],
        [NativeComponent.ActionExtraSystems] = ["ClassJobCategory", "ActionCategory"],
        [NativeComponent.MapExtras] = ["FieldMarker", "Marker"],
        [NativeComponent.Voyages] = ["SubmarineExploration", "AirshipExplorationPoint"],
        [NativeComponent.OtherMenus] = ["MainCommand", "Lobby"],
        [NativeComponent.Guides] = ["Description", "GuideTitle"],
        [NativeComponent.DutyExtraDetails] = ["ContentGauge", "HWDAnnounce"],
        [NativeComponent.CombatAndLinkedChatLog] = ["LogFilter"],
        [NativeComponent.Housing] = ["MJIText", "HousingPreset"],
        [NativeComponent.Portraits] = ["CharaCardBase", "GroupPoseStamp"],
        [NativeComponent.GoldSaucer] = ["ChocoboRaceAbility", "RacingChocoboName"],
    };

    private static readonly Dictionary<NativeComponent, string> SlotCheckedFallbackProofSheet = new()
    {
        [NativeComponent.ItemDescriptions] = "Item",
        [NativeComponent.DutyDescriptions] = "ContentsNote",
    };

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

        if (SlotCheckedFallbackProofSheet.TryGetValue(component, out var slotSheet))
        {
            return IsSheetServedAndChanged(slotSheet, servedSheets, completeSheets, changedSheets)
                   && IsSheetRuleActiveForComponent(slotSheet, component, configuration, rules);
        }

        if (FallbackProofSheets.TryGetValue(component, out var proofs))
        {
            for (var i = 0; i < proofs.Length; i++)
            {
                if (IsSheetServedAndChanged(proofs[i], servedSheets, completeSheets, changedSheets))
                    return true;
            }
        }

        return component switch
        {
            NativeComponent.Subtitles => servedSheets.Any(
                static sheet => sheet.StartsWith("cut_scene/", StringComparison.OrdinalIgnoreCase)),
            NativeComponent.Selection => servedSheets.Any(sheet =>
                completeSheets.Contains(sheet)
                && changedSheets.Contains(sheet)
                && NativeSheetCatalog.IsScriptSheet(sheet)
                && NativeUiPolicy.ScriptOwnersFor(sheet).Contains(NativeComponent.Selection)),
            NativeComponent.QuestDetails => servedSheets.Any(sheet =>
                completeSheets.Contains(sheet)
                && changedSheets.Contains(sheet)
                && sheet.StartsWith("quest/", StringComparison.OrdinalIgnoreCase)),
            _ => false,
        };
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

    private static NativeComponent[] ParseManifestComponents(ActivePageManifest manifest)
    {
        var components = new List<NativeComponent>(manifest.Components.Count);
        foreach (var name in manifest.Components)
        {
            if (Enum.TryParse<NativeComponent>(name, out var component))
                components.Add(component);
        }

        return components.ToArray();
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
            _prepareCancellation = null;
        }

        if (!_configuration.Enabled || (!_configuration.NativeUiEnabled && !_configuration.PageAllSheets))
        {
            SetStatus(Status with
            {
                Preparing = false,
                Serving = NativeUiRuntime.Serving,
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
                Serving = NativeUiRuntime.Serving,
                Message = "Native page preparation failed.",
                Error = result.Error.Length == 0 ? "The active native page manifest is missing or incomplete." : result.Error,
            });
            return;
        }

        var rules = NativeUiPolicy.EnabledRules(_configuration);
        var envKey = result.EnvKey.Length == 0 ? BuildEnvironmentKey() : result.EnvKey;
        var key = result.Key.Length == 0 ? BuildKey(rules, envKey) : result.Key;
        var pool = new NativePagePool(EnvironmentDirectory(envKey));

        if (_sessionLocked)
        {
            // Keep live startup routes untouched for this session; the prepared cache on disk will
            // be picked up by InstallEarly() on the next game restart.
            _applyState.MarkServing(key);
            var protectedStartupDir = NativeUiRuntime.Serving && _startupPoolDirectoryName.Length > 0
                ? _startupPoolDirectoryName
                : null;
            var keepDir = Path.GetFileName(pool.Root);
            _poolQueue.Enqueue(() => NativePagePool.PruneOtherEnvironmentsAsync(_cacheRoot, keepDir, protectedStartupDir));
            var requiresRestart = ComputeRequiresRestart(_rebuiltSinceStartup, key, _startupServingKey);
            Volatile.Write(ref _restartPending, requiresRestart);
            _log.Info(
                "Native pages: prepared {Sheets} sheet(s), {Pages} page(s) for next restart (requiresRestart={Restart}).",
                result.Sheets,
                result.Pages,
                requiresRestart);

            SetStatus(Status with
            {
                Preparing = false,
                Serving = NativeUiRuntime.Serving,
                Sheets = result.Sheets,
                Pages = result.Pages,
                Message = requiresRestart
                    ? "Game pages prepared. Restart the game to apply."
                    : "Game pages are active.",
                Error = result.Error.Length == 0 ? null : result.Error,
                CachePath = pool.Root,
            });
            return;
        }

        if (!Enable(key, pool, result.Manifest, result.Routes, rules))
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

        _servingManifest = manifest;
        _applyState.MarkServing(key);
        if (isStartup)
        {
            _startupServingKey = key;
            _startupPoolDirectoryName = Path.GetFileName(pool.Root);
        }

        var keepDir = Path.GetFileName(pool.Root);
        _poolQueue.Enqueue(() => NativePagePool.PruneOtherEnvironmentsAsync(_cacheRoot, keepDir));

        var served = ParseManifestComponents(manifest);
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
        if (_sessionLocked && NativeUiRuntime.Serving)
        {
            CancelPreparation();
            SetStatus(Status with
            {
                Preparing = false,
                Serving = true,
                Message = message,
            });
            return;
        }

        var wasActive = NativeUiRuntime.Serving
                        || _resolver.Count > 0
                        || Status.Serving
                        || Status.Enabled
                        || Status.Preparing;

        if (!wasActive && !HasActivePrepare)
            return;

        PauseServing();
        CancelPreparation();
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
            try
            {
                _prepareCancellation?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            // Leave CTS disposal to the worker's finally block so cancellation never races Dispose.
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
        _servingManifest = null;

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
}
