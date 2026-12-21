using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Dalamud.Game;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Dynamic lookup tables and bounded on-demand quest-script cache for compatible-native
/// (<c>InGameText</c>) rendering of <c>Quests</c> and <c>QuestDetails</c>.
/// </summary>
/// <remarks>
/// Reads <c>Quest</c>, <c>Leve</c>, <c>JournalCategory</c>, <c>JournalGenre</c>, and
/// <c>JournalSection</c> directly from installed raw SqPack archives with zero hardcoded quest IDs.
/// Quest-specific <c>_TODO_</c> / <c>_SEQ_</c> script lines (<c>quest/{dir}/{id}</c>) are loaded
/// lazily on demand and bounded by an LRU cache so startup uses zero extra RAM and future-patch
/// quests work automatically.
/// </remarks>
public sealed class QuestLookup
{
    public const uint QuestRowIdOffset = 65_536;
    internal const int DefaultMaxCachedQuestScripts = 64;
    internal const int MaxConcurrentScriptLoads = 2;
    internal const long DefaultFailedScriptRetryCooldownMs = 5_000;

    private static readonly IReadOnlyDictionary<uint, string> EmptyUintMap = new Dictionary<uint, string>();
    private static readonly IReadOnlyDictionary<string, string> EmptyStringMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, uint> EmptyStringUintMap = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, uint[]> EmptyStringUintArrayMap = new Dictionary<string, uint[]>(StringComparer.OrdinalIgnoreCase);

    public static QuestLookup Empty { get; } = new(
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringUintMap,
        EmptyStringUintArrayMap,
        EmptyStringUintMap,
        EmptyStringUintArrayMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap,
        readPrimarySheet: null,
        readFallbackSheet: null,
        readClientFile: null,
        isPrimaryDisposed: null,
        isFallbackDisposed: null,
        clientLanguageSuffix: "en",
        fallbackConversion: ChineseConversion.None,
        outputConversion: ChineseConversion.None,
        maxCachedScripts: DefaultMaxCachedQuestScripts);

    private readonly IReadOnlyDictionary<uint, string> _questNameById;
    private readonly IReadOnlyDictionary<uint, string> _questEnglishNameById;
    private readonly IReadOnlyDictionary<uint, string> _questScriptIdById;
    private readonly IReadOnlyDictionary<string, string> _questNameByEnglish;
    private readonly IReadOnlyDictionary<string, uint> _questIdByEnglish;
    private readonly IReadOnlyDictionary<string, uint[]> _duplicateQuestIdsByEnglish;
    private readonly IReadOnlyDictionary<string, uint> _questIdByChinese;
    private readonly IReadOnlyDictionary<string, uint[]> _duplicateQuestIdsByChinese;
    private readonly IReadOnlyDictionary<uint, string> _leveNameById;
    private readonly IReadOnlyDictionary<string, string> _leveNameByEnglish;
    private readonly IReadOnlyDictionary<uint, string> _leveDescById;
    private readonly IReadOnlyDictionary<string, string> _leveDescByEnglish;
    private readonly IReadOnlyDictionary<string, string> _journalLabelByEnglish;
    private readonly IReadOnlyDictionary<string, string> _dutyObjectiveByEnglish;

    private readonly Func<string, Dictionary<uint, byte[][]>?>? _readPrimarySheet;
    private readonly Func<string, Dictionary<uint, byte[][]>?>? _readFallbackSheet;
    private readonly Func<string, byte[]?>? _readClientFile;
    private readonly Func<bool>? _isPrimaryDisposed;
    private readonly Func<bool>? _isFallbackDisposed;
    private readonly string _clientLanguageSuffix;
    private readonly ChineseConversion _fallbackConversion;
    private readonly ChineseConversion _outputConversion;
    private readonly int _maxCachedScripts;

    private readonly object _cacheGate = new();
    private readonly Dictionary<uint, LinkedListNode<CachedQuestScript>> _scriptCache = [];
    private readonly LinkedList<CachedQuestScript> _scriptLru = [];
    private readonly HashSet<uint> _inFlightScripts = [];
    private readonly Queue<uint> _pendingQueue = new();
    private readonly List<Task> _workerTasks = [];
    private readonly Dictionary<uint, long> _failedScriptRetryUntilMs = [];
    private int _activeWorkers;
    private bool _batchCompletedAny;
    private long _scriptLoadVersion;

    private QuestLookup(
        IReadOnlyDictionary<uint, string> questNameById,
        IReadOnlyDictionary<uint, string> questEnglishNameById,
        IReadOnlyDictionary<uint, string> questScriptIdById,
        IReadOnlyDictionary<string, string> questNameByEnglish,
        IReadOnlyDictionary<string, uint> questIdByEnglish,
        IReadOnlyDictionary<string, uint[]> duplicateQuestIdsByEnglish,
        IReadOnlyDictionary<string, uint> questIdByChinese,
        IReadOnlyDictionary<string, uint[]> duplicateQuestIdsByChinese,
        IReadOnlyDictionary<uint, string> leveNameById,
        IReadOnlyDictionary<string, string> leveNameByEnglish,
        IReadOnlyDictionary<uint, string> leveDescById,
        IReadOnlyDictionary<string, string> leveDescByEnglish,
        IReadOnlyDictionary<string, string> journalLabelByEnglish,
        IReadOnlyDictionary<string, string> dutyObjectiveByEnglish,
        Func<string, Dictionary<uint, byte[][]>?>? readPrimarySheet,
        Func<string, Dictionary<uint, byte[][]>?>? readFallbackSheet,
        Func<string, byte[]?>? readClientFile,
        Func<bool>? isPrimaryDisposed,
        Func<bool>? isFallbackDisposed,
        string clientLanguageSuffix,
        ChineseConversion fallbackConversion,
        ChineseConversion outputConversion,
        int maxCachedScripts)
    {
        _questNameById = questNameById;
        _questEnglishNameById = questEnglishNameById;
        _questScriptIdById = questScriptIdById;
        _questNameByEnglish = questNameByEnglish;
        _questIdByEnglish = questIdByEnglish;
        _duplicateQuestIdsByEnglish = duplicateQuestIdsByEnglish;
        _questIdByChinese = questIdByChinese;
        _duplicateQuestIdsByChinese = duplicateQuestIdsByChinese;
        _leveNameById = leveNameById;
        _leveNameByEnglish = leveNameByEnglish;
        _leveDescById = leveDescById;
        _leveDescByEnglish = leveDescByEnglish;
        _journalLabelByEnglish = journalLabelByEnglish;
        _dutyObjectiveByEnglish = dutyObjectiveByEnglish;
        _readPrimarySheet = readPrimarySheet;
        _readFallbackSheet = readFallbackSheet;
        _readClientFile = readClientFile;
        _isPrimaryDisposed = isPrimaryDisposed;
        _isFallbackDisposed = isFallbackDisposed;
        _clientLanguageSuffix = string.IsNullOrWhiteSpace(clientLanguageSuffix) ? "en" : clientLanguageSuffix;
        _fallbackConversion = fallbackConversion;
        _outputConversion = outputConversion;
        _maxCachedScripts = Math.Max(1, maxCachedScripts);
    }

    public int QuestCount => _questNameById.Count;
    public int LeveCount => _leveNameById.Count;
    public int JournalLabelCount => _journalLabelByEnglish.Count;
    public int DutyObjectiveCount => _dutyObjectiveByEnglish.Count;

    /// <summary>
    /// Monotonically incremented when a batch of asynchronous quest script loads finishes so
    /// <c>QuestHandler</c> can mark affected addons dirty on the next <c>PreDraw</c>.
    /// </summary>
    public long ScriptLoadVersion => Volatile.Read(ref _scriptLoadVersion);

    /// <summary>
    /// Internal test seam only; production always loads quest scripts asynchronously off the game thread.
    /// </summary>
    internal bool LoadScriptsSynchronously { get; set; }

    /// <summary>
    /// Internal test seam for controlling retry backoff after a transient/disposed script read failure.
    /// </summary>
    internal long FailedScriptRetryCooldownMs { get; set; } = DefaultFailedScriptRetryCooldownMs;

    internal int CachedScriptCount
    {
        get
        {
            lock (_cacheGate)
                return _scriptCache.Count;
        }
    }

    internal int InFlightScriptCount
    {
        get
        {
            lock (_cacheGate)
                return _inFlightScripts.Count;
        }
    }

    internal async Task WaitForPendingScriptsAsync()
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

    /// <summary>
    /// Converts a compact 16-bit quest id (such as <c>QuestTodoList.TrackedQuest.QuestId</c>)
    /// or full <c>Quest</c> sheet row id into the canonical <c>Quest</c> row id (<c>&gt;= 65536</c>).
    /// </summary>
    public static uint NormalizeQuestRowId(uint rawQuestId)
    {
        if (rawQuestId == 0)
            return 0;

        return rawQuestId < QuestRowIdOffset
            ? rawQuestId + QuestRowIdOffset
            : rawQuestId;
    }

    /// <summary>
    /// Computes the relative EXD script sheet path (<c>quest/{dir}/{scriptId}</c>) for a quest
    /// row id and its <c>Quest.Id</c> string column (for example <c>ClsAlc350_00647</c> -&gt;
    /// <c>quest/006/ClsAlc350_00647</c>).
    /// </summary>
    public static string? BuildQuestScriptSheetPath(uint questRowId, string? questScriptId)
    {
        if (string.IsNullOrWhiteSpace(questScriptId))
            return null;

        var trimmed = questScriptId.Trim();
        if (trimmed.Contains('/') || trimmed.Contains('\\') || trimmed.Contains("..", StringComparison.Ordinal))
            return null;

        string? dir = null;
        var underscore = trimmed.LastIndexOf('_');
        if (underscore >= 0 && underscore + 3 < trimmed.Length)
        {
            var suffix = trimmed.AsSpan(underscore + 1);
            if (suffix.Length >= 3 && IsAsciiDigits(suffix))
                dir = suffix[..3].ToString();
        }

        if (dir is null)
        {
            var normalized = NormalizeQuestRowId(questRowId);
            if (normalized < QuestRowIdOffset)
                return null;

            var bucket = (normalized - QuestRowIdOffset) / 100u;
            dir = bucket.ToString("D3", CultureInfo.InvariantCulture);
        }

        return $"quest/{dir}/{trimmed}";
    }

    public bool TryResolveQuestNameById(uint rawQuestId, out string chineseName)
    {
        var rowId = NormalizeQuestRowId(rawQuestId);
        if (rowId != 0 && _questNameById.TryGetValue(rowId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryGetEnglishQuestName(uint rawQuestId, out string englishName)
    {
        var rowId = NormalizeQuestRowId(rawQuestId);
        if (rowId != 0 && _questEnglishNameById.TryGetValue(rowId, out var name))
        {
            englishName = name;
            return true;
        }

        englishName = string.Empty;
        return false;
    }

    public bool TryGetQuestIdByEnglishName(string? englishName, out uint questRowId)
        => TryGetByNormalizedKey(_questIdByEnglish, englishName, out questRowId, out _);

    /// <summary>
    /// Writes all canonical <c>Quest</c> row IDs matching <paramref name="englishName"/> into
    /// <paramref name="destination"/> (handling duplicate titles such as the 8 starting-city
    /// <c>Close to Home</c> quests) and returns the number of IDs written.
    /// </summary>
    public int GetQuestIdsByEnglishName(string? englishName, Span<uint> destination)
        => GetQuestIdsFromIndex(englishName, _questIdByEnglish, _duplicateQuestIdsByEnglish, destination);

    /// <summary>
    /// Writes all canonical <c>Quest</c> row IDs matching a localized Chinese quest title into
    /// <paramref name="destination"/> and returns the number of IDs written.
    /// </summary>
    public int GetQuestIdsByChineseName(string? chineseName, Span<uint> destination)
        => GetQuestIdsFromIndex(chineseName, _questIdByChinese, _duplicateQuestIdsByChinese, destination);

    /// <summary>
    /// Writes all canonical <c>Quest</c> row IDs matching an English, Chinese, or mixed-mode
    /// bilingual (<c>中文 (English)</c>) quest title into <paramref name="destination"/>.
    /// </summary>
    public int GetQuestIdsByTitle(string? title, Span<uint> destination)
    {
        if (destination.IsEmpty)
            return 0;

        var count = GetQuestIdsByEnglishName(title, destination);
        if (count > 0)
            return count;

        count = GetQuestIdsByChineseName(title, destination);
        if (count > 0)
            return count;

        if (TrySplitBilingualTitle(title, out var chinesePart, out var englishPart))
        {
            var scratchLen = Math.Min(destination.Length, 32);
            Span<uint> enIds = stackalloc uint[scratchLen];
            var enCount = GetQuestIdsByEnglishName(englishPart, enIds);
            Span<uint> cnIds = stackalloc uint[scratchLen];
            var cnCount = GetQuestIdsByChineseName(chinesePart, cnIds);

            if (enCount > 0 && cnCount > 0)
            {
                var matched = 0;
                var cnSlice = cnIds[..cnCount];
                for (var i = 0; i < enCount && matched < destination.Length; i++)
                {
                    if (cnSlice.Contains(enIds[i]))
                        destination[matched++] = enIds[i];
                }

                if (matched > 0)
                    return matched;
            }

            if (enCount > 0)
            {
                enIds[..enCount].CopyTo(destination);
                return enCount;
            }

            if (cnCount > 0)
            {
                cnIds[..cnCount].CopyTo(destination);
                return cnCount;
            }
        }

        return 0;
    }

    public bool TryResolveQuestNameByEnglish(string? englishName, out string chineseName, out uint questRowId)
        => TryResolveQuestNameByEnglish(englishName, out chineseName, out questRowId, out _);

    internal bool TryResolveQuestNameByEnglish(
        string? englishName,
        out string chineseName,
        out uint questRowId,
        out string matchedEnglishKey)
    {
        if (TryGetByNormalizedKey(_questNameByEnglish, englishName, out chineseName, out matchedEnglishKey))
        {
            _questIdByEnglish.TryGetValue(matchedEnglishKey, out questRowId);
            return true;
        }

        chineseName = string.Empty;
        questRowId = 0;
        matchedEnglishKey = string.Empty;
        return false;
    }

    public bool TryResolveLeveNameById(uint leveId, out string chineseName)
    {
        if (leveId != 0 && _leveNameById.TryGetValue(leveId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryResolveLeveNameByEnglish(string? englishName, out string chineseName)
        => TryResolveLeveNameByEnglish(englishName, out chineseName, out _);

    internal bool TryResolveLeveNameByEnglish(
        string? englishName,
        out string chineseName,
        out string matchedEnglishKey)
        => TryGetByNormalizedKey(_leveNameByEnglish, englishName, out chineseName, out matchedEnglishKey);

    public bool TryResolveLeveDescriptionById(uint leveId, out string chineseDesc)
    {
        if (leveId != 0 && _leveDescById.TryGetValue(leveId, out var desc))
        {
            chineseDesc = desc;
            return true;
        }

        chineseDesc = string.Empty;
        return false;
    }

    public bool TryResolveLeveDescriptionByEnglish(string? englishDesc, out string chineseDesc)
        => TryGetByNormalizedKey(_leveDescByEnglish, englishDesc, out chineseDesc, out _);

    public bool TryResolveJournalLabel(string? englishLabel, out string chineseLabel)
        => TryGetByNormalizedKey(_journalLabelByEnglish, englishLabel, out chineseLabel, out _);

    /// <summary>
    /// Resolves a duty, field-operation, or Cosmic Exploration <c>_ToDoList</c> objective string
    /// indexed from <c>InstanceContentTextData</c>, <c>MassivePcContentTextData</c>,
    /// <c>PublicContentTextData</c>, or <c>WKSMissionText</c>.
    /// </summary>
    public bool TryResolveDutyObjectiveByEnglish(string? englishLine, out string chineseLine)
        => TryGetByNormalizedKey(_dutyObjectiveByEnglish, englishLine, out chineseLine, out _);

    /// <summary>
    /// Resolves a quest objective (<c>_TODO_</c>) or journal summary (<c>_SEQ_</c>) line for
    /// <paramref name="rawQuestId"/> using the on-demand cached <c>quest/{dir}/{id}</c> script,
    /// with fallback to <c>Leve</c> descriptions and <paramref name="fallbackStore"/>.
    /// </summary>
    public bool TryResolveQuestDetailLine(
        uint rawQuestId,
        string? englishLine,
        TranslationStore? fallbackStore,
        out string chineseLine,
        string? playerName = null)
    {
        chineseLine = string.Empty;
        var key = NormalizeKey(englishLine);
        if (key.Length == 0)
            return false;

        var isPending = false;
        var rowId = NormalizeQuestRowId(rawQuestId);
        if (rowId != 0)
        {
            var script = TryGetOrQueueQuestScript(rowId, out isPending);
            if (script is not null && script.TryResolve(key, playerName, out var scriptChinese, englishLine))
            {
                chineseLine = scriptChinese;
                return true;
            }
        }

        if (!isPending && TryResolveLeveDescriptionByNormalizedKey(key, englishLine, out var leveDesc))
        {
            chineseLine = leveDesc;
            return true;
        }

        if (!isPending && TryResolveDutyObjectiveByNormalizedKey(key, englishLine, out var dutyObjective))
        {
            chineseLine = dutyObjective;
            return true;
        }

        if (!isPending && TryResolveDialogueFallback(fallbackStore, key, englishLine, out var storeLine))
        {
            chineseLine = storeLine;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves a quest detail line across a set of active tracked quest ids (for example in
    /// <c>_ToDoList</c> when an objective node does not directly carry its parent quest row id).
    /// </summary>
    public bool TryResolveQuestDetailLineForAny(
        ReadOnlySpan<uint> candidateQuestRowIds,
        string? englishLine,
        TranslationStore? fallbackStore,
        out string chineseLine,
        string? playerName = null)
        => TryResolveQuestDetailLineForAny(
            candidateQuestRowIds,
            englishLine,
            fallbackStore,
            out chineseLine,
            out _,
            playerName);

    /// <summary>
    /// Resolves a quest detail line across <paramref name="candidateQuestRowIds"/> and reports
    /// via <paramref name="anyPending"/> whether any candidate script load is still in flight so
    /// callers can abort multi-paragraph/line fan-out while scripts load asynchronously.
    /// </summary>
    public bool TryResolveQuestDetailLineForAny(
        ReadOnlySpan<uint> candidateQuestRowIds,
        string? englishLine,
        TranslationStore? fallbackStore,
        out string chineseLine,
        out bool anyPending,
        string? playerName = null)
    {
        chineseLine = string.Empty;
        anyPending = false;
        var key = NormalizeKey(englishLine);
        if (key.Length == 0)
            return false;

        for (var i = 0; i < candidateQuestRowIds.Length; i++)
        {
            var rowId = NormalizeQuestRowId(candidateQuestRowIds[i]);
            if (rowId == 0)
                continue;

            var script = TryGetOrQueueQuestScript(rowId, out var isPending);
            if (isPending)
            {
                anyPending = true;
                continue;
            }

            if (script is not null && script.TryResolve(key, playerName, out var scriptChinese, englishLine))
            {
                chineseLine = scriptChinese;
                return true;
            }
        }

        if (!anyPending && TryResolveLeveDescriptionByNormalizedKey(key, englishLine, out var leveDesc))
        {
            chineseLine = leveDesc;
            return true;
        }

        if (!anyPending && TryResolveDutyObjectiveByNormalizedKey(key, englishLine, out var dutyObjective))
        {
            chineseLine = dutyObjective;
            return true;
        }

        if (!anyPending && TryResolveDialogueFallback(fallbackStore, key, englishLine, out var storeLine))
        {
            chineseLine = storeLine;
            return true;
        }

        return false;
    }

    private bool TryResolveLeveDescriptionByNormalizedKey(string normalizedKey, string? rawEnglish, out string chineseDesc)
    {
        if (_leveDescByEnglish.TryGetValue(normalizedKey, out var desc))
        {
            chineseDesc = desc;
            return true;
        }

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawEnglish, normalizedKey, out var softKey)
            && _leveDescByEnglish.TryGetValue(softKey, out desc))
        {
            chineseDesc = desc;
            return true;
        }

        chineseDesc = string.Empty;
        return false;
    }

    private bool TryResolveDutyObjectiveByNormalizedKey(string normalizedKey, string? rawEnglish, out string chineseObjective)
    {
        if (_dutyObjectiveByEnglish.TryGetValue(normalizedKey, out var objective))
        {
            chineseObjective = objective;
            return true;
        }

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawEnglish, normalizedKey, out var softKey)
            && _dutyObjectiveByEnglish.TryGetValue(softKey, out objective))
        {
            chineseObjective = objective;
            return true;
        }

        chineseObjective = string.Empty;
        return false;
    }

    private static bool TryResolveDialogueFallback(
        TranslationStore? fallbackStore,
        string normalizedKey,
        string? rawEnglishLine,
        out string chineseLine)
    {
        chineseLine = string.Empty;
        if (fallbackStore is null)
            return false;

        if (IsEligibleForDialogueFallback(normalizedKey)
            && fallbackStore.TryGetDialogue(normalizedKey, out chineseLine))
        {
            return true;
        }

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawEnglishLine, normalizedKey, out var softKey)
            && IsEligibleForDialogueFallback(softKey)
            && fallbackStore.TryGetDialogue(softKey, out chineseLine))
        {
            return true;
        }

        return false;
    }

    private static bool TryGetByNormalizedKey<TValue>(
        IReadOnlyDictionary<string, TValue> map,
        string? rawText,
        out TValue value,
        out string matchedKey)
    {
        matchedKey = NormalizeKey(rawText);
        if (matchedKey.Length == 0)
        {
            value = default!;
            return false;
        }

        if (map.TryGetValue(matchedKey, out value!))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawText, matchedKey, out var softKey)
            && map.TryGetValue(softKey, out value!))
        {
            matchedKey = softKey;
            return true;
        }

        value = default!;
        return false;
    }

    private static int GetQuestIdsFromIndex(
        string? rawTitle,
        IReadOnlyDictionary<string, uint> singleMap,
        IReadOnlyDictionary<string, uint[]> duplicateMap,
        Span<uint> destination)
    {
        if (destination.IsEmpty)
            return 0;

        var key = NormalizeKey(rawTitle);
        if (key.Length == 0)
            return 0;

        var count = CopyQuestIdsForKey(key, singleMap, duplicateMap, destination);
        if (count > 0)
            return count;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawTitle, key, out var softKey))
            return CopyQuestIdsForKey(softKey, singleMap, duplicateMap, destination);

        return 0;
    }

    private static int CopyQuestIdsForKey(
        string key,
        IReadOnlyDictionary<string, uint> singleMap,
        IReadOnlyDictionary<string, uint[]> duplicateMap,
        Span<uint> destination)
    {
        if (duplicateMap.TryGetValue(key, out var multi))
        {
            var count = Math.Min(multi.Length, destination.Length);
            multi.AsSpan(0, count).CopyTo(destination);
            return count;
        }

        if (singleMap.TryGetValue(key, out var single))
        {
            destination[0] = single;
            return 1;
        }

        return 0;
    }

    /// <summary>
    /// Splits a bilingual <c>NativePage</c> title formatted as <c>中文 (English)</c> into its
    /// Chinese and English parts while handling balanced nested parentheses inside the English title
    /// (for example <c>任務 (Quest (Part 1))</c>).
    /// </summary>
    internal static bool TrySplitBilingualTitle(string? title, out string chinesePart, out string englishPart)
    {
        chinesePart = string.Empty;
        englishPart = string.Empty;

        if (string.IsNullOrWhiteSpace(title))
            return false;

        var trimmed = title.Trim();
        if (trimmed.Length < 5 || trimmed[^1] != ')')
            return false;

        var depth = 0;
        var openParen = -1;
        for (var i = trimmed.Length - 1; i >= 0; i--)
        {
            var c = trimmed[i];
            if (c == ')')
            {
                depth++;
            }
            else if (c == '(')
            {
                depth--;
                if (depth == 0)
                {
                    openParen = i;
                    break;
                }
            }
        }

        if (openParen <= 1 || !char.IsWhiteSpace(trimmed[openParen - 1]))
            return false;

        var cn = trimmed[..(openParen - 1)].Trim();
        var en = trimmed[(openParen + 1)..^1].Trim();
        if (cn.Length == 0 || en.Length == 0)
            return false;

        chinesePart = cn;
        englishPart = en;
        return true;
    }

    public static QuestLookup BuildFromDataManager(
        IDataManager dataManager,
        NativeRawPageSource? primaryRaw,
        NativeRawPageSource? fallbackRaw,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
    {
        var questRows = new List<(uint Id, string Name, string ScriptId)>();
        var questSheet = dataManager.GetExcelSheet<Quest>();
        if (questSheet is not null)
        {
            foreach (var row in questSheet)
            {
                var name = row.Name.ExtractText();
                var scriptId = row.Id.ExtractText();
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(scriptId))
                    questRows.Add((row.RowId, name, scriptId));
            }
        }

        var leveRows = new List<(uint Id, string Name, string Description)>();
        var leveSheet = dataManager.GetExcelSheet<Leve>();
        if (leveSheet is not null)
        {
            foreach (var row in leveSheet)
            {
                var name = row.Name.ExtractText();
                var desc = row.Description.ExtractText();
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(desc))
                    leveRows.Add((row.RowId, name, desc));
            }
        }

        var journalCategories = ReadNameList<JournalCategory>(dataManager, static r => r.Name.ExtractText());
        var journalGenres = ReadNameList<JournalGenre>(dataManager, static r => r.Name.ExtractText());
        var journalSections = ReadNameList<JournalSection>(dataManager, static r => r.Name.ExtractText());
        var instanceContentTextData = ReadVariantTextList<InstanceContentTextData>(dataManager, static r => r.Text);
        var massivePcContentTextData = ReadVariantTextList<MassivePcContentTextData>(dataManager, static r => r.Text);
        var publicContentTextData = ReadVariantTextList<PublicContentTextData>(dataManager, static r => r.TextData);
        var wksMissionText = ReadVariantTextList<WKSMissionText>(dataManager, static r => r.Text);

        var clientLang = ClientLanguageSuffix(dataManager.Language);
        byte[]? ReadClientFile(string path) => dataManager.GameData.GetFile(path)?.Data;

        var primaryHadSheetList = primaryRaw is not null && primaryRaw.ListSheets().Count > 0;
        var primaryProbeSheet = primaryRawSheets is { Count: > 0 } ? primaryRawSheets.Keys.First() : null;
        Func<bool>? isPrimaryDisposed = primaryRaw is null
            ? null
            : () => primaryHadSheetList
                ? primaryRaw.ListSheets().Count == 0
                : primaryProbeSheet is not null && !primaryRaw.TryGetSchema(primaryProbeSheet, out _);

        var fallbackHadSheetList = fallbackRaw is not null && fallbackRaw.ListSheets().Count > 0;
        var fallbackProbeSheet = fallbackRawSheets is { Count: > 0 } ? fallbackRawSheets.Keys.First() : null;
        Func<bool>? isFallbackDisposed = fallbackRaw is null
            ? null
            : () => fallbackHadSheetList
                ? fallbackRaw.ListSheets().Count == 0
                : fallbackProbeSheet is not null && !fallbackRaw.TryGetSchema(fallbackProbeSheet, out _);

        return Build(
            primaryVariant,
            conversion,
            questRows,
            leveRows,
            journalCategories,
            journalGenres,
            journalSections,
            primaryRawSheets,
            fallbackRawSheets,
            primaryRaw is not null ? primaryRaw.ReadSheetStrings : null,
            fallbackRaw is not null ? fallbackRaw.ReadSheetStrings : null,
            ReadClientFile,
            clientLang,
            DefaultMaxCachedQuestScripts,
            isPrimaryDisposed,
            isFallbackDisposed,
            instanceContentTextData,
            massivePcContentTextData,
            publicContentTextData,
            wksMissionText);
    }

    public static QuestLookup Build(
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyList<(uint Id, string Name, string ScriptId)>? englishQuests = null,
        IReadOnlyList<(uint Id, string Name, string Description)>? englishLeves = null,
        IReadOnlyList<(uint Id, string Name)>? englishJournalCategories = null,
        IReadOnlyList<(uint Id, string Name)>? englishJournalGenres = null,
        IReadOnlyList<(uint Id, string Name)>? englishJournalSections = null,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets = null,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets = null,
        Func<string, Dictionary<uint, byte[][]>?>? readPrimarySheet = null,
        Func<string, Dictionary<uint, byte[][]>?>? readFallbackSheet = null,
        Func<string, byte[]?>? readClientFile = null,
        string clientLanguageSuffix = "en",
        int maxCachedScripts = DefaultMaxCachedQuestScripts,
        Func<bool>? isPrimaryDisposed = null,
        Func<bool>? isFallbackDisposed = null,
        IReadOnlyList<(uint Id, string Text)>? englishInstanceContentTextData = null,
        IReadOnlyList<(uint Id, string Text)>? englishMassivePcContentTextData = null,
        IReadOnlyList<(uint Id, string Text)>? englishPublicContentTextData = null,
        IReadOnlyList<(uint Id, string Text)>? englishWksMissionText = null)
    {
        var fallbackConversion = primaryVariant == ChineseVariant.Traditional
            ? ChineseConversion.SimplifiedToTraditional
            : ChineseConversion.TraditionalToSimplified;

        string? ResolveCellText(string sheet, uint rowId, int colIndex)
        {
            if (!NativeSurfaceLookup.TryReadRawCellBytes(
                    primaryRawSheets,
                    fallbackRawSheets,
                    sheet,
                    rowId,
                    colIndex,
                    fallbackConversion,
                    conversion,
                    out var converted))
            {
                return null;
            }

            var plain = ExtractCleanText(converted);
            if (IsReservedOrEmpty(plain) || NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(plain)))
                return null;

            return plain;
        }

        var questNameById = new Dictionary<uint, string>();
        var questEnglishNameById = new Dictionary<uint, string>();
        var questScriptIdById = new Dictionary<uint, string>();
        var questNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var questIdByEnglish = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        var duplicateQuestIdsBuilder = new Dictionary<string, List<uint>>(StringComparer.OrdinalIgnoreCase);
        var questIdByChinese = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        var duplicateQuestIdsByChineseBuilder = new Dictionary<string, List<uint>>(StringComparer.OrdinalIgnoreCase);

        static void IndexQuestTitleId(
            Dictionary<string, uint> singleMap,
            Dictionary<string, List<uint>> duplicateMap,
            string normalizedTitle,
            uint rowId)
        {
            if (normalizedTitle.Length == 0)
                return;

            if (!singleMap.TryAdd(normalizedTitle, rowId))
            {
                var firstId = singleMap[normalizedTitle];
                if (firstId != rowId)
                {
                    if (!duplicateMap.TryGetValue(normalizedTitle, out var ids))
                    {
                        ids = [firstId];
                        duplicateMap[normalizedTitle] = ids;
                    }

                    if (!ids.Contains(rowId))
                        ids.Add(rowId);
                }
            }
        }

        // Index all Quest rows present in raw primary/fallback archives first so row-ID lookups
        // work even without live English sheet inputs (including future-patch rows).
        void IndexRawQuestSheet(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("Quest", out var questMap))
                return;

            foreach (var (rowId, cols) in questMap)
            {
                if (!questNameById.ContainsKey(rowId))
                {
                    var cn = ResolveCellText("Quest", rowId, 0);
                    if (cn is not null)
                        questNameById[rowId] = cn;
                }

                if (!questScriptIdById.ContainsKey(rowId) && cols.Length > 1 && cols[1].Length > 0)
                {
                    var scriptId = ExtractPlainText(cols[1]).Trim();
                    if (scriptId.Length > 0)
                        questScriptIdById[rowId] = scriptId;
                }
            }
        }

        IndexRawQuestSheet(primaryRawSheets);
        IndexRawQuestSheet(fallbackRawSheets);

        if (englishQuests is not null)
        {
            foreach (var (rawId, enName, scriptId) in englishQuests)
            {
                var rowId = NormalizeQuestRowId(rawId);
                if (rowId == 0)
                    continue;

                if (!string.IsNullOrWhiteSpace(scriptId))
                    questScriptIdById[rowId] = scriptId.Trim();

                var enTrimmed = enName?.Trim() ?? string.Empty;
                if (enTrimmed.Length > 0)
                    questEnglishNameById[rowId] = enTrimmed;

                if (!questNameById.TryGetValue(rowId, out var cn))
                {
                    cn = ResolveCellText("Quest", rowId, 0);
                    if (cn is not null)
                        questNameById[rowId] = cn;
                }

                if (cn is not null && enTrimmed.Length > 0)
                {
                    var normEn = NormalizeKey(enTrimmed);
                    questNameByEnglish.TryAdd(normEn, cn);
                    IndexQuestTitleId(questIdByEnglish, duplicateQuestIdsBuilder, normEn, rowId);
                }

                if (cn is not null)
                    IndexQuestTitleId(questIdByChinese, duplicateQuestIdsByChineseBuilder, NormalizeKey(cn), rowId);
            }
        }

        // Index any raw-only Quest rows (not present in englishQuests) in ascending row-ID order
        // so Chinese-title lookups work even for future-patch or synthetic raw-only rows.
        foreach (var (rowId, cn) in questNameById.OrderBy(static kv => kv.Key))
            IndexQuestTitleId(questIdByChinese, duplicateQuestIdsByChineseBuilder, NormalizeKey(cn), rowId);

        var leveNameById = new Dictionary<uint, string>();
        var leveNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var leveDescById = new Dictionary<uint, string>();
        var leveDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexRawLeveSheet(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("Leve", out var leveMap))
                return;

            foreach (var rowId in leveMap.Keys)
            {
                if (!leveNameById.ContainsKey(rowId))
                {
                    var cnName = ResolveCellText("Leve", rowId, 0);
                    if (cnName is not null)
                        leveNameById[rowId] = cnName;
                }

                if (!leveDescById.ContainsKey(rowId))
                {
                    var cnDesc = ResolveCellText("Leve", rowId, 1);
                    if (cnDesc is not null)
                        leveDescById[rowId] = cnDesc;
                }
            }
        }

        IndexRawLeveSheet(primaryRawSheets);
        IndexRawLeveSheet(fallbackRawSheets);

        if (englishLeves is not null)
        {
            foreach (var (id, enName, enDesc) in englishLeves)
            {
                if (id == 0)
                    continue;

                if (leveNameById.TryGetValue(id, out var cnName) && !string.IsNullOrWhiteSpace(enName))
                    leveNameByEnglish.TryAdd(NormalizeKey(enName), cnName);

                if (leveDescById.TryGetValue(id, out var cnDesc) && !string.IsNullOrWhiteSpace(enDesc))
                    leveDescByEnglish.TryAdd(NormalizeKey(enDesc), cnDesc);
            }
        }

        var journalLabelByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void IndexJournalLabels(string sheet, IReadOnlyList<(uint Id, string Name)>? rows)
        {
            if (rows is null)
                return;

            foreach (var (id, en) in rows)
            {
                if (string.IsNullOrWhiteSpace(en))
                    continue;

                var cn = ResolveCellText(sheet, id, 0);
                if (cn is not null)
                    journalLabelByEnglish.TryAdd(NormalizeKey(en), cn);
            }
        }

        IndexJournalLabels("JournalCategory", englishJournalCategories);
        IndexJournalLabels("JournalGenre", englishJournalGenres);
        IndexJournalLabels("JournalSection", englishJournalSections);

        // Index duty, field-op, and Cosmic Exploration _ToDoList objective sheets (EXH slot 0).
        // When a sheet is not preloaded in primaryRawSheets/fallbackRawSheets, fall back to the
        // raw sheet reader so QuestLookup works even if the caller did not preload it.
        var dutyObjectiveByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void IndexDutyObjectives(string sheet, IReadOnlyList<(uint Id, string Text)>? rows)
        {
            if (rows is null || rows.Count == 0)
                return;

            var primarySheetMap = primaryRawSheets?.GetValueOrDefault(sheet)
                                  ?? TryReadSheet(readPrimarySheet, sheet, out _);
            var fallbackSheetMap = fallbackRawSheets?.GetValueOrDefault(sheet)
                                   ?? TryReadSheet(readFallbackSheet, sheet, out _);
            if (primarySheetMap is null && fallbackSheetMap is null)
                return;

            IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? singlePrimary = primarySheetMap is not null
                ? new Dictionary<string, Dictionary<uint, byte[][]>>(1, StringComparer.Ordinal) { [sheet] = primarySheetMap }
                : null;
            IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? singleFallback = fallbackSheetMap is not null
                ? new Dictionary<string, Dictionary<uint, byte[][]>>(1, StringComparer.Ordinal) { [sheet] = fallbackSheetMap }
                : null;

            foreach (var (id, en) in rows)
            {
                var key = NormalizeKey(en);
                if (key.Length == 0 || dutyObjectiveByEnglish.ContainsKey(key))
                    continue;

                if (!NativeSurfaceLookup.TryReadRawCellBytes(
                        singlePrimary,
                        singleFallback,
                        sheet,
                        id,
                        colIndex: 0,
                        fallbackConversion,
                        conversion,
                        out var converted))
                {
                    continue;
                }

                var plain = ExtractCleanText(converted);
                if (IsReservedOrEmpty(plain) || NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(plain)))
                    continue;

                dutyObjectiveByEnglish.TryAdd(key, plain);
            }
        }

        IndexDutyObjectives("InstanceContentTextData", englishInstanceContentTextData);
        IndexDutyObjectives("MassivePcContentTextData", englishMassivePcContentTextData);
        IndexDutyObjectives("PublicContentTextData", englishPublicContentTextData);
        IndexDutyObjectives("WKSMissionText", englishWksMissionText);

        var duplicateQuestIdsByEnglish = duplicateQuestIdsBuilder.Count == 0
            ? EmptyStringUintArrayMap
            : duplicateQuestIdsBuilder.ToDictionary(
                static kv => kv.Key,
                static kv => kv.Value.ToArray(),
                StringComparer.OrdinalIgnoreCase);

        var duplicateQuestIdsByChinese = duplicateQuestIdsByChineseBuilder.Count == 0
            ? EmptyStringUintArrayMap
            : duplicateQuestIdsByChineseBuilder.ToDictionary(
                static kv => kv.Key,
                static kv => kv.Value.ToArray(),
                StringComparer.OrdinalIgnoreCase);

        return new QuestLookup(
            questNameById,
            questEnglishNameById,
            questScriptIdById,
            questNameByEnglish,
            questIdByEnglish,
            duplicateQuestIdsByEnglish,
            questIdByChinese,
            duplicateQuestIdsByChinese,
            leveNameById,
            leveNameByEnglish,
            leveDescById,
            leveDescByEnglish,
            journalLabelByEnglish,
            dutyObjectiveByEnglish,
            readPrimarySheet,
            readFallbackSheet,
            readClientFile,
            isPrimaryDisposed,
            isFallbackDisposed,
            clientLanguageSuffix,
            fallbackConversion,
            conversion,
            maxCachedScripts);
    }

    private bool CanLoadQuestScript(uint normalizedQuestRowId)
        => _readClientFile is not null
           && (_readPrimarySheet is not null || _readFallbackSheet is not null)
           && _questScriptIdById.TryGetValue(normalizedQuestRowId, out var scriptId)
           && BuildQuestScriptSheetPath(normalizedQuestRowId, scriptId) is not null;

    private QuestScriptTable? TryGetOrQueueQuestScript(uint normalizedQuestRowId, out bool isPending)
    {
        isPending = false;

        lock (_cacheGate)
        {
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
        }

        LoadScriptResult result;
        try
        {
            result = LoadQuestScript(normalizedQuestRowId);
        }
        catch
        {
            result = new LoadScriptResult(QuestScriptTable.Empty, Cacheable: false);
        }

        lock (_cacheGate)
        {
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

    private void EnsureWorkerStartedLocked()
    {
        if (_activeWorkers >= MaxConcurrentScriptLoads)
            return;

        _activeWorkers++;
        Task? workerTask = null;
        workerTask = Task.Run(() =>
        {
            try
            {
                DrainScriptQueueWorker();
            }
            finally
            {
                lock (_cacheGate)
                    _workerTasks.Remove(workerTask!);
            }
        });
        _workerTasks.Add(workerTask);
    }

    private void DrainScriptQueueWorker()
    {
        while (true)
        {
            uint nextQuestRowId;
            lock (_cacheGate)
            {
                if (_pendingQueue.Count == 0)
                {
                    _activeWorkers--;
                    if (_activeWorkers == 0 && _batchCompletedAny)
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
                result = LoadQuestScript(nextQuestRowId);
            }
            catch
            {
                // Disposed raw sources or unreadable files must never crash a background worker or leak _inFlightScripts.
                result = new LoadScriptResult(QuestScriptTable.Empty, Cacheable: false);
            }

            lock (_cacheGate)
            {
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
            var expired = _failedScriptRetryUntilMs
                .Where(kv => now >= kv.Value)
                .Select(static kv => kv.Key)
                .ToList();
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

    private LoadScriptResult LoadQuestScript(uint normalizedQuestRowId)
    {
        if (_readClientFile is null || (_readPrimarySheet is null && _readFallbackSheet is null))
            return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: true);

        if (!_questScriptIdById.TryGetValue(normalizedQuestRowId, out var scriptId))
            return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: true);

        var sheetPath = BuildQuestScriptSheetPath(normalizedQuestRowId, scriptId);
        if (sheetPath is null)
            return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: true);

        var clientRows = ReadClientQuestScriptRows(sheetPath, out var clientFaulted);
        if (clientFaulted)
            return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: false);
        if (clientRows.Count == 0)
            return new LoadScriptResult(QuestScriptTable.Empty, Cacheable: true);

        var primaryRows = TryReadSheet(_readPrimarySheet, sheetPath, out var primaryFaulted);
        var primaryDisposed = primaryRows is null && (_isPrimaryDisposed?.Invoke() ?? false);
        var primaryByKey = BuildScriptKeyIndex(primaryRows);

        Dictionary<uint, byte[][]>? fallbackRows = null;
        Dictionary<string, byte[]>? fallbackByKey = null;
        var fallbackLoaded = false;
        var fallbackFaulted = false;
        var fallbackDisposed = false;

        if (primaryRows is null)
        {
            fallbackRows = TryReadSheet(_readFallbackSheet, sheetPath, out fallbackFaulted);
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
            if (!TryResolveScriptCellFromSource(primaryByKey, primaryRows, key, rowId, fromFallback: false, out var cnBytes))
            {
                if (!fallbackLoaded)
                {
                    fallbackLoaded = true;
                    fallbackRows = TryReadSheet(_readFallbackSheet, sheetPath, out fallbackFaulted);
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
            if (!IsReservedOrEmpty(cleanCn)
                && !NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(cleanCn)))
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
                    var normVariant = NormalizeKey(MacroNormalizer.CleanForDisplay(enVariants[i]));
                    if (normVariant.Length == 0)
                        continue;

                    var displayCn = cleanCn;
                    if (cnVariants is not null)
                    {
                        var candidateCn = NormalizeDisplayText(MacroNormalizer.CleanForDisplay(cnVariants[i]));
                        if (!IsReservedOrEmpty(candidateCn)
                            && !NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(candidateCn)))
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
                    var cleanEn = MacroNormalizer.CleanForDisplay(rawEn);
                    var normEn = NormalizeKey(cleanEn);
                    if (normEn.Length > 0)
                        byEnglish.TryAdd(normEn, cleanCn);
                }
            }

            if (rawEn.Contains("ObjectParameter(1)", StringComparison.OrdinalIgnoreCase)
                || rawCn.Contains("ObjectParameter(1)", StringComparison.OrdinalIgnoreCase))
            {
                AddPlayerNamePairs(rawPairs, rawEn, rawCn);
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

        var bytes = rawCell;
        if (fromFallback && _fallbackConversion != ChineseConversion.None)
            bytes = NativeSurfaceLookup.ConvertRawBytes(bytes, _fallbackConversion);

        if (_outputConversion != ChineseConversion.None)
            bytes = NativeSurfaceLookup.ConvertRawBytes(bytes, _outputConversion);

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

    private List<(uint RowId, string Key, byte[] TextBytes)> ReadClientQuestScriptRows(
        string sheetPath,
        out bool faulted)
    {
        faulted = false;
        var result = new List<(uint RowId, string Key, byte[] TextBytes)>();
        if (_readClientFile is null)
            return result;

        byte[]? exhBytes;
        try
        {
            exhBytes = _readClientFile($"exd/{sheetPath}.exh");
        }
        catch
        {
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
        catch (NativeFormatException)
        {
            return result;
        }

        if (schema.StringColumns.Length < 2)
            return result;

        var keyOffset = schema.StringColumns[0].Offset;
        var textOffset = schema.StringColumns[1].Offset;

        foreach (var page in schema.Pages)
        {
            byte[]? pageBytes;
            try
            {
                pageBytes = _readClientFile($"exd/{sheetPath}_{page.StartId}_{_clientLanguageSuffix}.exd")
                            ?? _readClientFile($"exd/{sheetPath}_{page.StartId}.exd");
            }
            catch
            {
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
            catch (NativeFormatException)
            {
                continue;
            }

            foreach (var row in exd.Rows)
            {
                if (row.SubRowCount != 1 || row.Payload.Length < schema.FixedSize)
                    continue;

                var keyBytes = ReadStringPoolCell(row.Payload, schema.FixedSize, keyOffset);
                if (keyBytes.Length == 0)
                    continue;

                var key = Encoding.UTF8.GetString(keyBytes);
                if (ScriptRowClassifier.Classify(key) != ScriptRowFilter.Quest)
                    continue;

                var textBytes = ReadStringPoolCell(row.Payload, schema.FixedSize, textOffset);
                if (textBytes.Length == 0)
                    continue;

                result.Add((row.Key, key, textBytes));
            }
        }

        return result;
    }

    private static Dictionary<uint, byte[][]>? TryReadSheet(
        Func<string, Dictionary<uint, byte[][]>?>? reader,
        string sheetPath,
        out bool faulted)
    {
        faulted = false;
        if (reader is null)
            return null;

        try
        {
            return reader(sheetPath);
        }
        catch
        {
            faulted = true;
            return null;
        }
    }

    private static byte[] ReadStringPoolCell(byte[] payload, int fixedSize, int cellOffset)
    {
        if (cellOffset + 4 > fixedSize || fixedSize > payload.Length)
            return [];

        var relativeOffset = BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(cellOffset, 4));
        var start = (long)fixedSize + relativeOffset;
        if (start < fixedSize || start >= payload.Length)
            return [];

        var startInt = (int)start;
        var end = Array.IndexOf(payload, (byte)0, startInt);
        if (end < 0)
            end = payload.Length;

        return end <= startInt ? [] : payload[startInt..end];
    }

    private static List<(uint Id, string Name)> ReadNameList<T>(IDataManager dm, Func<T, string> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dm.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint Id, string Name)>(sheet.Count);
        foreach (var row in sheet)
        {
            var name = selector(row);
            if (!string.IsNullOrWhiteSpace(name))
                list.Add((row.RowId, name));
        }

        return list;
    }

    private static List<(uint Id, string Text)> ReadVariantTextList<T>(
        IDataManager dm,
        Func<T, ReadOnlySeString> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dm.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint Id, string Text)>(sheet.Count);
        foreach (var row in sheet)
        {
            var variants = SeStringVariants.Extract(selector(row));
            for (var i = 0; i < variants.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(variants[i]))
                    list.Add((row.RowId, variants[i]));
            }
        }

        return list;
    }

    internal static string ExtractCleanText(ReadOnlySpan<byte> seStringBytes)
    {
        var storeText = SeStringTextConverter.ToStoreText(seStringBytes);
        return NormalizeDisplayText(MacroNormalizer.CleanForDisplay(storeText).Trim());
    }

    private static string NormalizeDisplayText(string text)
        => text.Contains('\u00A0') ? text.Replace('\u00A0', ' ') : text;

    /// <summary>
    /// Rejects short 1-2 word UI chrome labels (such as <c>Complete</c>, <c>Decline</c>,
    /// <c>Accept</c>, or reward item titles without sentence punctuation) before consulting the
    /// general dialogue store so buttons and rewards are never overwritten with unrelated NPC lines.
    /// </summary>
    internal static bool IsEligibleForDialogueFallback(string normalizedKey)
    {
        if (string.IsNullOrWhiteSpace(normalizedKey))
            return false;

        var wordCount = 0;
        var letterCount = 0;
        var inWord = false;
        var wordHasLetter = false;

        for (var i = 0; i < normalizedKey.Length; i++)
        {
            var c = normalizedKey[i];
            if (char.IsWhiteSpace(c))
            {
                if (inWord && wordHasLetter)
                    wordCount++;
                inWord = false;
                wordHasLetter = false;
                continue;
            }

            inWord = true;
            if (char.IsLetter(c))
            {
                letterCount++;
                wordHasLetter = true;
            }
        }

        if (inWord && wordHasLetter)
            wordCount++;

        var lastChar = normalizedKey[^1];
        var hasSentencePunctuation = lastChar is '.' or '!' or '?' or '…' or '。' or '！' or '？';
        if (hasSentencePunctuation)
            return wordCount >= 2 && letterCount >= 6;

        return wordCount >= 4 && letterCount >= 16;
    }

    private static string ExtractPlainText(ReadOnlySpan<byte> seStringBytes)
    {
        if (seStringBytes.IsEmpty)
            return string.Empty;

        if (!seStringBytes.Contains((byte)0x02))
            return Encoding.UTF8.GetString(seStringBytes);

        return new ReadOnlySeStringSpan(seStringBytes).ExtractText();
    }

    internal static string NormalizeKey(string? text)
        => WrappedTextNormalizer.NormalizeKey(text);

    private static bool IsReservedOrEmpty(string value)
        => string.IsNullOrWhiteSpace(value)
           || value.StartsWith("_rsv_", StringComparison.OrdinalIgnoreCase);

    private static bool IsAsciiDigits(ReadOnlySpan<char> span)
    {
        if (span.IsEmpty)
            return false;

        foreach (var ch in span)
        {
            if (ch is < '0' or > '9')
                return false;
        }

        return true;
    }

    private static string ClientLanguageSuffix(ClientLanguage language)
        => language switch
        {
            ClientLanguage.Japanese => "ja",
            ClientLanguage.German => "de",
            ClientLanguage.French => "fr",
            _ => "en",
        };

    private readonly record struct CachedQuestScript(uint QuestRowId, QuestScriptTable Table);
    private readonly record struct LoadScriptResult(QuestScriptTable Table, bool Cacheable);

    private sealed class QuestScriptTable(
        Dictionary<string, string> byEnglish,
        List<(string RawEnglish, string RawChinese)> playerNamePairs)
    {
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
                foreach (var (rawEn, rawCn) in playerNamePairs)
                {
                    var expandedEn = NormalizeKey(MacroNormalizer.CleanForDisplay(rawEn, null, playerName));
                    if (!string.Equals(expandedEn, normalizedEnglish, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var expandedCn = NormalizeDisplayText(MacroNormalizer.CleanForDisplay(rawCn, null, playerName));
                    if (!string.IsNullOrWhiteSpace(expandedCn))
                    {
                        chinese = expandedCn;
                        return true;
                    }
                }
            }

            chinese = string.Empty;
            return false;
        }
    }
}
