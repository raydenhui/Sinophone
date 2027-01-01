using System.Text;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Bounded on-demand LRU cache and background worker queue for per-quest EXD script tables
/// (<c>quest/{dir}/{scriptId}</c>). Keeps startup memory flat while loading <c>_TODO_</c> /
/// <c>_SEQ_</c> quest details asynchronously off the game thread.
/// </summary>
internal sealed class QuestScriptCache : IDisposable
{
    internal const int DefaultMaxCachedQuestScripts = 64;
    internal const int MaxConcurrentScriptLoads = 2;
    internal const long DefaultFailedScriptRetryCooldownMs = 5_000;
    private const int MaxLoggedErrors = 16;

    private readonly IReadOnlyDictionary<uint, string> _questScriptIdById;
    private readonly Func<string, Dictionary<uint, byte[][]>?>? _readPrimarySheet;
    private readonly Func<string, Dictionary<uint, byte[][]>?>? _readFallbackSheet;
    private readonly Func<string, byte[]?>? _readClientFile;
    private readonly Func<bool>? _isPrimaryDisposed;
    private readonly Func<bool>? _isFallbackDisposed;
    private readonly string _clientLanguageSuffix;
    private readonly ChineseConversion _fallbackConversion;
    private readonly ChineseConversion _outputConversion;
    private readonly int _maxCachedScripts;
    private readonly PluginLog? _log;

    private readonly object _cacheGate = new();
    private readonly object _clientFileGate = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Dictionary<uint, LinkedListNode<CachedQuestScript>> _scriptCache = [];
    private readonly LinkedList<CachedQuestScript> _scriptLru = [];
    private readonly HashSet<uint> _inFlightScripts = [];
    private readonly Queue<uint> _pendingQueue = [];
    private readonly List<Task> _workerTasks = [];
    private readonly Dictionary<uint, long> _failedScriptRetryUntilMs = [];
    private int _activeWorkers;
    private int _loggedErrorCount;
    private bool _batchCompletedAny;
    private bool _disposed;
    private long _scriptLoadVersion;

    public QuestScriptCache(
        IReadOnlyDictionary<uint, string> questScriptIdById,
        Func<string, Dictionary<uint, byte[][]>?>? readPrimarySheet,
        Func<string, Dictionary<uint, byte[][]>?>? readFallbackSheet,
        Func<string, byte[]?>? readClientFile,
        Func<bool>? isPrimaryDisposed,
        Func<bool>? isFallbackDisposed,
        string clientLanguageSuffix,
        ChineseConversion fallbackConversion,
        ChineseConversion outputConversion,
        int maxCachedScripts,
        PluginLog? log = null)
    {
        _questScriptIdById = questScriptIdById;
        _readPrimarySheet = readPrimarySheet;
        _readFallbackSheet = readFallbackSheet;
        _readClientFile = readClientFile;
        _isPrimaryDisposed = isPrimaryDisposed;
        _isFallbackDisposed = isFallbackDisposed;
        _clientLanguageSuffix = string.IsNullOrWhiteSpace(clientLanguageSuffix) ? "en" : clientLanguageSuffix;
        _fallbackConversion = fallbackConversion;
        _outputConversion = outputConversion;
        _maxCachedScripts = Math.Max(1, maxCachedScripts);
        _log = log;
    }

    public long ScriptLoadVersion => Volatile.Read(ref _scriptLoadVersion);

    public bool LoadScriptsSynchronously { get; set; }

    public long FailedScriptRetryCooldownMs { get; set; } = DefaultFailedScriptRetryCooldownMs;

    public int CachedScriptCount
    {
        get
        {
            lock (_cacheGate)
                return _scriptCache.Count;
        }
    }

    public int InFlightScriptCount
    {
        get
        {
            lock (_cacheGate)
                return _inFlightScripts.Count;
        }
    }

    public async Task WaitForPendingScriptsAsync()
    {
        while (true)
        {
            Task[] snapshot;
            lock (_cacheGate)
            {
                if (_workerTasks.Count == 0 && _inFlightScripts.Count == 0)
                    return;

                snapshot = [.. _workerTasks];
            }

            if (snapshot.Length > 0)
                await Task.WhenAll(snapshot).ConfigureAwait(false);
            else
                await Task.Yield();
        }
    }

    public QuestScriptTable? TryGetOrQueue(uint normalizedQuestRowId, out bool isPending)
    {
        isPending = false;
        CancellationToken token;

        lock (_cacheGate)
        {
            if (_disposed)
                return QuestScriptTable.Empty;

            if (_scriptCache.TryGetValue(normalizedQuestRowId, out var existing))
            {
                _scriptLru.Remove(existing);
                _scriptLru.AddFirst(existing);
                return existing.Value.Table;
            }

            if (!CanLoadQuestScript(normalizedQuestRowId))
                return QuestScriptTable.Empty;

            if (_failedScriptRetryUntilMs.TryGetValue(normalizedQuestRowId, out var retryUntil))
            {
                if (Environment.TickCount64 < retryUntil)
                    return QuestScriptTable.Empty;

                _failedScriptRetryUntilMs.Remove(normalizedQuestRowId);
            }

            if (!LoadScriptsSynchronously)
            {
                isPending = true;
                if (_inFlightScripts.Add(normalizedQuestRowId))
                {
                    _pendingQueue.Enqueue(normalizedQuestRowId);
                    EnsureWorkerStartedLocked();
                }

                return null;
            }

            token = _disposeCts.Token;
        }

        LoadScriptResult result;
        try
        {
            result = LoadQuestScript(normalizedQuestRowId, token);
        }
        catch (OperationCanceledException)
        {
            return QuestScriptTable.Empty;
        }
        catch (Exception ex)
        {
            LogRateLimited(ex, "QuestScriptCache sync load failed for quest {QuestRowId}", normalizedQuestRowId);
            result = new LoadScriptResult(QuestScriptTable.Empty, Cacheable: false);
        }

        lock (_cacheGate)
        {
            if (_disposed || token.IsCancellationRequested)
                return QuestScriptTable.Empty;

            if (result.Cacheable)
            {
                StoreCachedScriptLocked(normalizedQuestRowId, result.Table);
                _failedScriptRetryUntilMs.Remove(normalizedQuestRowId);
            }
            else if (FailedScriptRetryCooldownMs > 0)
            {
                RecordFailedCooldownLocked(normalizedQuestRowId);
            }

            Interlocked.Increment(ref _scriptLoadVersion);
        }

        return result.Table;
    }

    public void Dispose()
    {
        bool shouldCancel;
        lock (_cacheGate)
        {
            shouldCancel = !_disposed;
            _disposed = true;
            _pendingQueue.Clear();
            _inFlightScripts.Clear();
        }

        if (!shouldCancel)
            return;

        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            _disposeCts.Dispose();
        }
    }

    private void LogRateLimited(Exception ex, string messageTemplate, params object[] args)
    {
        if (_log is { } log && Interlocked.Increment(ref _loggedErrorCount) <= MaxLoggedErrors)
            log.Debug(ex, messageTemplate, args);
    }

    private bool CanLoadQuestScript(uint normalizedQuestRowId)
        => _readClientFile is not null
           && (_readPrimarySheet is not null || _readFallbackSheet is not null)
           && _questScriptIdById.TryGetValue(normalizedQuestRowId, out var scriptId)
           && QuestLookup.BuildQuestScriptSheetPath(normalizedQuestRowId, scriptId) is not null;

    private void EnsureWorkerStartedLocked()
    {
        if (_disposed || _activeWorkers >= MaxConcurrentScriptLoads)
            return;

        CancellationToken token;
        try
        {
            token = _disposeCts.Token;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        _activeWorkers++;
        Task? workerTask = null;
        workerTask = Task.Run(() =>
        {
            try
            {
                DrainScriptQueueWorker(token);
            }
            finally
            {
                lock (_cacheGate)
                    _workerTasks.Remove(workerTask!);
            }
        });
        _workerTasks.Add(workerTask);
    }

    private void DrainScriptQueueWorker(CancellationToken cancellationToken)
    {
        while (true)
        {
            uint nextQuestRowId;
            lock (_cacheGate)
            {
                if (_disposed || cancellationToken.IsCancellationRequested || _pendingQueue.Count == 0)
                {
                    _activeWorkers--;
                    if (!_disposed && _activeWorkers == 0 && _batchCompletedAny)
                    {
                        _batchCompletedAny = false;
                        Interlocked.Increment(ref _scriptLoadVersion);
                    }

                    return;
                }

                nextQuestRowId = _pendingQueue.Dequeue();
            }

            LoadScriptResult result;
            try
            {
                result = LoadQuestScript(nextQuestRowId, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                result = new LoadScriptResult(QuestScriptTable.Empty, Cacheable: false);
            }
            catch (Exception ex)
            {
                // Disposed raw sources or unreadable files must never crash a background worker or leak _inFlightScripts.
                LogRateLimited(ex, "QuestScriptCache worker load failed for quest {QuestRowId}", nextQuestRowId);
                result = new LoadScriptResult(QuestScriptTable.Empty, Cacheable: false);
            }

            lock (_cacheGate)
            {
                if (_disposed || cancellationToken.IsCancellationRequested)
                {
                    _inFlightScripts.Remove(nextQuestRowId);
                    continue;
                }

                if (result.Cacheable)
                {
                    StoreCachedScriptLocked(nextQuestRowId, result.Table);
                    _failedScriptRetryUntilMs.Remove(nextQuestRowId);
                }
                else if (FailedScriptRetryCooldownMs > 0)
                {
                    RecordFailedCooldownLocked(nextQuestRowId);
                }

                _inFlightScripts.Remove(nextQuestRowId);
                _batchCompletedAny = true;

                // Coalesce ScriptLoadVersion bumps across queued batches (e.g. duplicate-title
                // candidate sets) so JournalDetail does not flash and rescan once per script.
                if (_inFlightScripts.Count == 0 && _batchCompletedAny)
                {
                    _batchCompletedAny = false;
                    Interlocked.Increment(ref _scriptLoadVersion);
                }
            }
        }
    }

    private void RecordFailedCooldownLocked(uint normalizedQuestRowId)
    {
        var now = Environment.TickCount64;
        if (_failedScriptRetryUntilMs.Count >= 256)
        {
            var expired = new List<uint>();
            foreach (var (key, until) in _failedScriptRetryUntilMs)
            {
                if (now >= until)
                    expired.Add(key);
            }

            foreach (var key in expired)
                _failedScriptRetryUntilMs.Remove(key);
        }

        _failedScriptRetryUntilMs[normalizedQuestRowId] = now + FailedScriptRetryCooldownMs;
    }

    private void StoreCachedScriptLocked(uint normalizedQuestRowId, QuestScriptTable table)
    {
        if (_scriptCache.TryGetValue(normalizedQuestRowId, out var existing))
        {
            existing.Value = new CachedQuestScript(normalizedQuestRowId, table);
            _scriptLru.Remove(existing);
            _scriptLru.AddFirst(existing);
            return;
        }

        var node = new LinkedListNode<CachedQuestScript>(new CachedQuestScript(normalizedQuestRowId, table));
        _scriptLru.AddFirst(node);
        _scriptCache[normalizedQuestRowId] = node;

        while (_scriptCache.Count > _maxCachedScripts && _scriptLru.Last is { } oldest)
        {
            _scriptLru.RemoveLast();
            _scriptCache.Remove(oldest.Value.QuestRowId);
        }
    }

    private LoadScriptResult LoadQuestScript(uint normalizedQuestRowId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_readClientFile is null || (_readPrimarySheet is null && _readFallbackSheet is null))
            return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: true);

        if (!_questScriptIdById.TryGetValue(normalizedQuestRowId, out var scriptId))
            return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: true);

        var sheetPath = QuestLookup.BuildQuestScriptSheetPath(normalizedQuestRowId, scriptId);
        if (sheetPath is null)
            return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: true);

        var clientRows = ReadClientQuestScriptRows(sheetPath, cancellationToken, out var clientFaulted);
        cancellationToken.ThrowIfCancellationRequested();
        if (clientFaulted)
            return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: false);
        if (clientRows.Count == 0)
            return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: true);

        var primaryRows = TryReadSheet(_readPrimarySheet, sheetPath, out var primaryFaulted, out var primaryErr);
        if (primaryErr is not null)
            LogRateLimited(primaryErr, "QuestScriptCache failed reading primary sheet {SheetPath}", sheetPath);
        cancellationToken.ThrowIfCancellationRequested();
        var primaryDisposed = primaryRows is null && (_isPrimaryDisposed?.Invoke() ?? false);
        var primaryByKey = BuildScriptKeyIndex(primaryRows);

        Dictionary<uint, byte[][]>? fallbackRows = null;
        Dictionary<string, byte[]>? fallbackByKey = null;
        var fallbackLoaded = false;
        var fallbackFaulted = false;
        var fallbackDisposed = false;

        if (primaryRows is null)
        {
            fallbackRows = TryReadSheet(_readFallbackSheet, sheetPath, out fallbackFaulted, out var fallbackErr);
            if (fallbackErr is not null)
                LogRateLimited(fallbackErr, "QuestScriptCache failed reading fallback sheet {SheetPath}", sheetPath);
            cancellationToken.ThrowIfCancellationRequested();
            fallbackDisposed = fallbackRows is null && (_isFallbackDisposed?.Invoke() ?? false);
            fallbackLoaded = true;
            if (fallbackRows is null)
            {
                var transient = primaryFaulted || primaryDisposed || fallbackFaulted || fallbackDisposed;
                return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: !transient);
            }

            fallbackByKey = BuildScriptKeyIndex(fallbackRows);
        }

        var byEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rawPairs = new List<(string RawEnglish, string RawChinese)>();

        foreach (var (rowId, key, clientBytes) in clientRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryResolveScriptCellFromSource(primaryByKey, primaryRows, key, rowId, fromFallback: false, out var cnBytes))
            {
                if (!fallbackLoaded)
                {
                    fallbackLoaded = true;
                    fallbackRows = TryReadSheet(_readFallbackSheet, sheetPath, out fallbackFaulted, out var fallbackErr);
                    if (fallbackErr is not null)
                        LogRateLimited(fallbackErr, "QuestScriptCache failed reading fallback sheet {SheetPath}", sheetPath);
                    fallbackDisposed = fallbackRows is null && (_isFallbackDisposed?.Invoke() ?? false);
                    fallbackByKey = BuildScriptKeyIndex(fallbackRows);
                }

                if (!TryResolveScriptCellFromSource(fallbackByKey, fallbackRows, key, rowId, fromFallback: true, out cnBytes))
                    continue;
            }

            var rawEn = SeStringTextConverter.ToStoreText(clientBytes);
            var rawCn = SeStringTextConverter.ToStoreText(cnBytes);
            if (string.IsNullOrWhiteSpace(rawEn) || string.IsNullOrWhiteSpace(rawCn))
                continue;

            var cleanCn = NormalizeDisplayText(MacroNormalizer.CleanForDisplay(rawCn));
            if (!RawLookupHelpers.IsReservedOrEmpty(cleanCn)
                && !NativeTextScript.IsProbablyUntranslated(cleanCn.AsSpan()))
            {
                var enVariants = SeStringVariants.Extract(new ReadOnlySeString(clientBytes));
                IReadOnlyList<string>? cnVariants = null;
                if (enVariants.Count > 1 && !rawCn.Contains("ObjectParameter(", StringComparison.OrdinalIgnoreCase))
                {
                    var extractedCn = SeStringVariants.Extract(new ReadOnlySeString(cnBytes));
                    if (extractedCn.Count == enVariants.Count)
                        cnVariants = extractedCn;
                }

                var indexedVariant = false;
                for (var i = 0; i < enVariants.Count; i++)
                {
                    var normVariant = WrappedTextNormalizer.NormalizeKey(MacroNormalizer.CleanForDisplay(enVariants[i]));
                    if (normVariant.Length == 0)
                        continue;

                    var displayCn = cleanCn;
                    if (cnVariants is not null)
                    {
                        var candidateCn = NormalizeDisplayText(MacroNormalizer.CleanForDisplay(cnVariants[i]));
                        if (!RawLookupHelpers.IsReservedOrEmpty(candidateCn)
                            && !NativeTextScript.IsProbablyUntranslated(candidateCn.AsSpan()))
                        {
                            displayCn = candidateCn;
                        }
                    }

                    byEnglish.TryAdd(normVariant, displayCn);
                    indexedVariant = true;
                }

                // Also keep the plain stripped key (handles ObjectParameter(1) when playerName is null
                // or any client SeString whose variant extraction produced an empty span).
                if (!indexedVariant || rawEn.Contains("ObjectParameter(", StringComparison.OrdinalIgnoreCase))
                {
                    var normEn = WrappedTextNormalizer.NormalizeKey(MacroNormalizer.CleanForDisplay(rawEn));
                    if (normEn.Length > 0)
                        byEnglish.TryAdd(normEn, cleanCn);
                }

                if (MacroNormalizer.HasPlayerNameParameter(rawEn)
                    || MacroNormalizer.HasPlayerNameParameter(rawCn))
                {
                    AddPlayerNamePairs(rawPairs, rawEn, rawCn);
                }
            }
        }

        var cacheable = !(primaryFaulted || primaryDisposed || fallbackFaulted || fallbackDisposed);
        var table = byEnglish.Count == 0 && rawPairs.Count == 0
            ? QuestScriptTable.Empty
            : new QuestScriptTable(byEnglish, rawPairs);
        return new LoadScriptResult(table, cacheable);
    }

    private static void AddPlayerNamePairs(
        List<(string RawEnglish, string RawChinese)> rawPairs,
        string rawEn,
        string rawCn)
    {
        if (!ConditionalText.HasConditional(rawEn))
        {
            rawPairs.Add((rawEn, rawCn));
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var trueEn = ConditionalText.Resolve(rawEn, static _ => true);
        if (seen.Add(trueEn))
        {
            var trueCn = ConditionalText.HasConditional(rawCn)
                ? ConditionalText.Resolve(rawCn, static _ => true)
                : rawCn;
            rawPairs.Add((trueEn, trueCn));
        }

        var falseEn = ConditionalText.Resolve(rawEn, static _ => false);
        if (seen.Add(falseEn))
        {
            var falseCn = ConditionalText.HasConditional(rawCn)
                ? ConditionalText.Resolve(rawCn, static _ => false)
                : rawCn;
            rawPairs.Add((falseEn, falseCn));
        }

        if (rawEn.Contains("<Switch(", StringComparison.OrdinalIgnoreCase))
        {
            for (var caseIdx = 1; caseIdx <= 8; caseIdx++)
            {
                var idx = caseIdx;
                var caseEn = ConditionalText.Resolve(rawEn, evaluate: null, evaluateSwitch: _ => idx);
                if (seen.Add(caseEn))
                {
                    var caseCn = ConditionalText.HasConditional(rawCn)
                        ? ConditionalText.Resolve(rawCn, evaluate: null, evaluateSwitch: _ => idx)
                        : rawCn;
                    rawPairs.Add((caseEn, caseCn));
                }
            }
        }
    }

    private bool TryResolveScriptCellFromSource(
        Dictionary<string, byte[]>? byKey,
        Dictionary<uint, byte[][]>? byRowId,
        string key,
        uint rowId,
        bool fromFallback,
        out byte[] converted)
    {
        converted = [];
        if (!TryGetScriptTextBytes(byKey, byRowId, key, rowId, out var rawCell)
            || rawCell.Length == 0
            || NativeTextScript.IsProbablyUntranslated(rawCell))
        {
            return false;
        }

        var conversion = TextLanguageHelpers.EffectiveConversion(fromFallback, _fallbackConversion, _outputConversion);
        var bytes = conversion != ChineseConversion.None
            ? RawLookupHelpers.ConvertRawBytes(rawCell, conversion)
            : rawCell;

        if (bytes.Length == 0 || !NativeSeString.TryValidate(bytes, out _))
            return false;

        converted = bytes;
        return true;
    }

    private static bool TryGetScriptTextBytes(
        Dictionary<string, byte[]>? byKey,
        Dictionary<uint, byte[][]>? byRowId,
        string key,
        uint rowId,
        out byte[] textBytes)
    {
        if (byKey is not null && byKey.TryGetValue(key, out var keyed) && keyed.Length > 0)
        {
            textBytes = keyed;
            return true;
        }

        // Only fall back to row ID when the source row carries no column-0 key; never pair an
        // English TEXT_* key with a different non-empty TEXT_* key sitting at the same row index.
        if (byRowId is not null
            && byRowId.TryGetValue(rowId, out var cols)
            && cols.Length >= 2
            && cols[0].Length == 0
            && cols[1].Length > 0)
        {
            textBytes = cols[1];
            return true;
        }

        textBytes = [];
        return false;
    }

    private static Dictionary<string, byte[]>? BuildScriptKeyIndex(Dictionary<uint, byte[][]>? rows)
    {
        if (rows is null || rows.Count == 0)
            return null;

        var byKey = new Dictionary<string, byte[]>(rows.Count, StringComparer.Ordinal);
        foreach (var cols in rows.Values)
        {
            if (cols.Length < 2 || cols[0].Length == 0 || cols[1].Length == 0)
                continue;

            var key = Encoding.UTF8.GetString(cols[0]);
            byKey.TryAdd(key, cols[1]);
        }

        return byKey;
    }

    private byte[]? ReadClientFileLocked(string path)
    {
        if (_readClientFile is null)
            return null;

        lock (_clientFileGate)
            return _readClientFile(path);
    }

    private List<(uint RowId, string Key, byte[] TextBytes)> ReadClientQuestScriptRows(
        string sheetPath,
        CancellationToken cancellationToken,
        out bool faulted)
    {
        faulted = false;
        var result = new List<(uint RowId, string Key, byte[] TextBytes)>();
        if (_readClientFile is null)
            return result;

        cancellationToken.ThrowIfCancellationRequested();

        byte[]? exhBytes;
        try
        {
            exhBytes = ReadClientFileLocked($"exd/{sheetPath}.exh");
        }
        catch (Exception ex)
        {
            LogRateLimited(ex, "QuestScriptCache failed reading client EXH for {SheetPath}", sheetPath);
            faulted = true;
            return result;
        }

        if (exhBytes is null || exhBytes.Length == 0)
            return result;

        ExhSchema schema;
        try
        {
            schema = ExhSchema.Parse(exhBytes);
        }
        catch (NativeFormatException ex)
        {
            LogRateLimited(ex, "QuestScriptCache failed parsing client EXH for {SheetPath}", sheetPath);
            return result;
        }

        if (schema.StringColumns.Length < 2)
            return result;

        var keyOffset = schema.StringColumns[0].Offset;
        var textOffset = schema.StringColumns[1].Offset;

        foreach (var page in schema.Pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[]? pageBytes;
            try
            {
                pageBytes = ReadClientFileLocked($"exd/{sheetPath}_{page.StartId}_{_clientLanguageSuffix}.exd")
                            ?? ReadClientFileLocked($"exd/{sheetPath}_{page.StartId}.exd");
            }
            catch (Exception ex)
            {
                LogRateLimited(ex, "QuestScriptCache failed reading client EXD page {StartId} for {SheetPath}", page.StartId, sheetPath);
                faulted = true;
                return [];
            }

            if (pageBytes is null || pageBytes.Length == 0)
                continue;

            ExdFile exd;
            try
            {
                exd = ExdFile.Parse(pageBytes);
            }
            catch (NativeFormatException ex)
            {
                LogRateLimited(ex, "QuestScriptCache failed parsing client EXD page {StartId} for {SheetPath}", page.StartId, sheetPath);
                continue;
            }

            foreach (var row in exd.Rows)
            {
                if (row.SubRowCount != 1 || row.Payload.Length < schema.FixedSize)
                    continue;

                if (!ExdRowReader.TryReadStringCell(row.Payload, schema.FixedSize, keyOffset, out var keySpan))
                    continue;

                var key = Encoding.UTF8.GetString(keySpan);
                if (ScriptRowClassifier.Classify(key) != ScriptRowFilter.Quest)
                    continue;

                if (!ExdRowReader.TryReadStringCell(row.Payload, schema.FixedSize, textOffset, out var textSpan))
                    continue;

                result.Add((row.Key, key, textSpan.ToArray()));
            }
        }

        return result;
    }

    internal static Dictionary<uint, byte[][]>? TryReadSheet(
        Func<string, Dictionary<uint, byte[][]>?>? reader,
        string sheetPath,
        out bool faulted)
        => TryReadSheet(reader, sheetPath, out faulted, out _);

    internal static Dictionary<uint, byte[][]>? TryReadSheet(
        Func<string, Dictionary<uint, byte[][]>?>? reader,
        string sheetPath,
        out bool faulted,
        out Exception? error)
    {
        faulted = false;
        error = null;
        if (reader is null)
            return null;

        try
        {
            return reader(sheetPath);
        }
        catch (Exception ex)
        {
            faulted = true;
            error = ex;
            return null;
        }
    }

    internal static string NormalizeDisplayText(string text)
        => text.Contains('\u00A0') ? text.Replace('\u00A0', ' ') : text;

    private readonly record struct CachedQuestScript(uint QuestRowId, QuestScriptTable Table);
    private readonly record struct LoadScriptResult(QuestScriptTable Table, bool Cacheable);
}

internal sealed class QuestScriptTable(
    Dictionary<string, string> byEnglish,
    List<(string RawEnglish, string RawChinese)> playerNamePairs)
{
    private sealed record ExpandedPlayerSnapshot(
        string PlayerName,
        Dictionary<string, string> ExpandedByEnglish);

    private ExpandedPlayerSnapshot? _expandedSnapshot;

    public static QuestScriptTable Empty { get; } = new(
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        []);

    public bool TryResolve(
        string normalizedEnglish,
        string? playerName,
        out string chinese,
        string? rawEnglish = null)
    {
        if (TryResolveNormalized(normalizedEnglish, playerName, out chinese))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawEnglish, normalizedEnglish, out var softHyphenKey)
            && TryResolveNormalized(softHyphenKey, playerName, out chinese))
        {
            return true;
        }

        chinese = string.Empty;
        return false;
    }

    private bool TryResolveNormalized(string normalizedEnglish, string? playerName, out string chinese)
    {
        if (byEnglish.TryGetValue(normalizedEnglish, out chinese!))
            return true;

        if (!string.IsNullOrWhiteSpace(playerName) && playerNamePairs.Count > 0)
        {
            var snapshot = Volatile.Read(ref _expandedSnapshot);
            if (snapshot is null || !string.Equals(snapshot.PlayerName, playerName, StringComparison.Ordinal))
            {
                var expanded = new Dictionary<string, string>(playerNamePairs.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var (rawEn, rawCn) in playerNamePairs)
                {
                    var expandedEn = WrappedTextNormalizer.NormalizeKey(MacroNormalizer.CleanForDisplay(rawEn, null, playerName));
                    if (expandedEn.Length == 0)
                        continue;

                    var expandedCn = QuestScriptCache.NormalizeDisplayText(MacroNormalizer.CleanForDisplay(rawCn, null, playerName));
                    if (!string.IsNullOrWhiteSpace(expandedCn))
                        expanded.TryAdd(expandedEn, expandedCn);
                }

                snapshot = new ExpandedPlayerSnapshot(playerName, expanded);
                Volatile.Write(ref _expandedSnapshot, snapshot);
            }

            if (snapshot.ExpandedByEnglish.TryGetValue(normalizedEnglish, out chinese!))
                return true;
        }

        chinese = string.Empty;
        return false;
    }
}
