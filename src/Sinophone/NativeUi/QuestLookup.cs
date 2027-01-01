using System.Globalization;
using Lumina.Excel.Sheets;
using Sinophone.Data;

namespace Sinophone.NativeUi;

/// <summary>
/// Dynamic lookup tables and bounded on-demand quest-script cache for compatible-native
/// (<c>InGameText</c>) rendering of <c>Quests</c> and <c>QuestDetails</c>.
/// </summary>
/// <remarks>
/// Reads <c>Quest</c>, <c>Leve</c>, <c>JournalCategory</c>, <c>JournalGenre</c>, and
/// <c>JournalSection</c> directly from installed raw SqPack archives with zero hardcoded quest IDs.
/// Quest-specific <c>_TODO_</c> / <c>_SEQ_</c> script lines (<c>quest/{dir}/{id}</c>) are loaded
/// lazily on demand by <see cref="QuestScriptCache"/> so startup uses zero extra RAM.
/// </remarks>
public sealed class QuestLookup : IDisposable
{
    public const uint QuestRowIdOffset = 65_536;
    internal const int DefaultMaxCachedQuestScripts = QuestScriptCache.DefaultMaxCachedQuestScripts;
    internal const int MaxConcurrentScriptLoads = QuestScriptCache.MaxConcurrentScriptLoads;
    internal const long DefaultFailedScriptRetryCooldownMs = QuestScriptCache.DefaultFailedScriptRetryCooldownMs;

    private static readonly IReadOnlyDictionary<uint, string> EmptyUintMap = new Dictionary<uint, string>();
    private static readonly IReadOnlyDictionary<string, string> EmptyStringMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, uint> EmptyStringUintMap = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, uint[]> EmptyStringUintArrayMap = new Dictionary<string, uint[]>(StringComparer.OrdinalIgnoreCase);

    public static QuestLookup Empty { get; } = new(
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringUintMap,
        EmptyStringUintArrayMap,
        EmptyStringUintMap,
        EmptyStringUintArrayMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap,
        new QuestScriptCache(
            EmptyUintMap,
            readPrimarySheet: null,
            readFallbackSheet: null,
            readClientFile: null,
            isPrimaryDisposed: null,
            isFallbackDisposed: null,
            clientLanguageSuffix: "en",
            fallbackConversion: ChineseConversion.None,
            outputConversion: ChineseConversion.None,
            maxCachedScripts: DefaultMaxCachedQuestScripts));

    private readonly IReadOnlyDictionary<uint, string> _questNameById;
    private readonly IReadOnlyDictionary<uint, string> _questEnglishNameById;
    private readonly IReadOnlyDictionary<string, string> _questNameByEnglish;
    private readonly IReadOnlyDictionary<string, uint> _questIdByEnglish;
    private readonly IReadOnlyDictionary<string, uint[]> _duplicateQuestIdsByEnglish;
    private readonly IReadOnlyDictionary<string, uint> _questIdByChinese;
    private readonly IReadOnlyDictionary<string, uint[]> _duplicateQuestIdsByChinese;
    private readonly IReadOnlyDictionary<uint, string> _leveNameById;
    private readonly IReadOnlyDictionary<uint, string> _leveEnglishNameById;
    private readonly IReadOnlyDictionary<string, string> _leveNameByEnglish;
    private readonly IReadOnlyDictionary<uint, string> _leveDescById;
    private readonly IReadOnlyDictionary<uint, string> _leveEnglishDescById;
    private readonly IReadOnlyDictionary<string, string> _leveDescByEnglish;
    private readonly IReadOnlyDictionary<string, string> _journalLabelByEnglish;
    private readonly IReadOnlyDictionary<string, string> _dutyObjectiveByEnglish;
    private readonly QuestScriptCache _scriptCache;

    private QuestLookup(
        IReadOnlyDictionary<uint, string> questNameById,
        IReadOnlyDictionary<uint, string> questEnglishNameById,
        IReadOnlyDictionary<string, string> questNameByEnglish,
        IReadOnlyDictionary<string, uint> questIdByEnglish,
        IReadOnlyDictionary<string, uint[]> duplicateQuestIdsByEnglish,
        IReadOnlyDictionary<string, uint> questIdByChinese,
        IReadOnlyDictionary<string, uint[]> duplicateQuestIdsByChinese,
        IReadOnlyDictionary<uint, string> leveNameById,
        IReadOnlyDictionary<uint, string> leveEnglishNameById,
        IReadOnlyDictionary<string, string> leveNameByEnglish,
        IReadOnlyDictionary<uint, string> leveDescById,
        IReadOnlyDictionary<uint, string> leveEnglishDescById,
        IReadOnlyDictionary<string, string> leveDescByEnglish,
        IReadOnlyDictionary<string, string> journalLabelByEnglish,
        IReadOnlyDictionary<string, string> dutyObjectiveByEnglish,
        QuestScriptCache scriptCache)
    {
        _questNameById = questNameById;
        _questEnglishNameById = questEnglishNameById;
        _questNameByEnglish = questNameByEnglish;
        _questIdByEnglish = questIdByEnglish;
        _duplicateQuestIdsByEnglish = duplicateQuestIdsByEnglish;
        _questIdByChinese = questIdByChinese;
        _duplicateQuestIdsByChinese = duplicateQuestIdsByChinese;
        _leveNameById = leveNameById;
        _leveEnglishNameById = leveEnglishNameById;
        _leveNameByEnglish = leveNameByEnglish;
        _leveDescById = leveDescById;
        _leveEnglishDescById = leveEnglishDescById;
        _leveDescByEnglish = leveDescByEnglish;
        _journalLabelByEnglish = journalLabelByEnglish;
        _dutyObjectiveByEnglish = dutyObjectiveByEnglish;
        _scriptCache = scriptCache;
    }

    public int QuestCount => _questNameById.Count;
    public int LeveCount => _leveNameById.Count;
    public int JournalLabelCount => _journalLabelByEnglish.Count;
    public int DutyObjectiveCount => _dutyObjectiveByEnglish.Count;

    /// <summary>
    /// Monotonically incremented when a batch of asynchronous quest script loads finishes so
    /// <c>QuestHandler</c> can mark affected addons dirty on the next <c>PreDraw</c>.
    /// </summary>
    public long ScriptLoadVersion => _scriptCache.ScriptLoadVersion;

    /// <summary>
    /// Internal test seam only; production always loads quest scripts asynchronously off the game thread.
    /// </summary>
    internal bool LoadScriptsSynchronously
    {
        get => _scriptCache.LoadScriptsSynchronously;
        set => _scriptCache.LoadScriptsSynchronously = value;
    }

    /// <summary>
    /// Internal test seam for controlling retry backoff after a transient/disposed script read failure.
    /// </summary>
    internal long FailedScriptRetryCooldownMs
    {
        get => _scriptCache.FailedScriptRetryCooldownMs;
        set => _scriptCache.FailedScriptRetryCooldownMs = value;
    }

    internal int CachedScriptCount => _scriptCache.CachedScriptCount;

    internal int InFlightScriptCount => _scriptCache.InFlightScriptCount;

    internal Task WaitForPendingScriptsAsync() => _scriptCache.WaitForPendingScriptsAsync();

    public void Dispose()
    {
        if (ReferenceEquals(this, Empty))
            return;

        _scriptCache.Dispose();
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
            if (suffix.Length >= 3 && TextLanguageHelpers.IsAsciiDigits(suffix))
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
        => WrappedTextNormalizer.TryLookup(_questIdByEnglish, englishName, out questRowId);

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
        if (WrappedTextNormalizer.TryLookup(_questNameByEnglish, englishName, out chineseName, out matchedEnglishKey))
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

    public bool TryGetEnglishLeveName(uint leveId, out string englishName)
    {
        if (leveId != 0 && _leveEnglishNameById.TryGetValue(leveId, out var name))
        {
            englishName = name;
            return true;
        }

        englishName = string.Empty;
        return false;
    }

    public bool TryResolveLeveNameByEnglish(string? englishName, out string chineseName)
        => TryResolveLeveNameByEnglish(englishName, out chineseName, out _);

    internal bool TryResolveLeveNameByEnglish(
        string? englishName,
        out string chineseName,
        out string matchedEnglishKey)
        => WrappedTextNormalizer.TryLookup(_leveNameByEnglish, englishName, out chineseName, out matchedEnglishKey);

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

    public bool TryGetEnglishLeveDescription(uint leveId, out string englishDescription)
    {
        if (leveId != 0 && _leveEnglishDescById.TryGetValue(leveId, out var desc))
        {
            englishDescription = desc;
            return true;
        }

        englishDescription = string.Empty;
        return false;
    }

    public bool TryResolveLeveDescriptionByEnglish(string? englishDesc, out string chineseDesc)
        => WrappedTextNormalizer.TryLookup(_leveDescByEnglish, englishDesc, out chineseDesc);

    public bool TryResolveJournalLabel(string? englishLabel, out string chineseLabel)
        => WrappedTextNormalizer.TryLookup(_journalLabelByEnglish, englishLabel, out chineseLabel);

    /// <summary>
    /// Resolves a duty, field-operation, or Cosmic Exploration <c>_ToDoList</c> objective string
    /// indexed from <c>InstanceContentTextData</c>, <c>MassivePcContentTextData</c>,
    /// <c>PublicContentTextData</c>, or <c>WKSMissionText</c>.
    /// </summary>
    public bool TryResolveDutyObjectiveByEnglish(string? englishLine, out string chineseLine)
        => WrappedTextNormalizer.TryLookup(_dutyObjectiveByEnglish, englishLine, out chineseLine);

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
            var script = _scriptCache.TryGetOrQueue(rowId, out isPending);
            if (script is not null && script.TryResolve(key, playerName, out var scriptChinese, englishLine))
            {
                chineseLine = scriptChinese;
                return true;
            }
        }

        return !isPending && TryResolveDetailFallbacks(key, englishLine, fallbackStore, out chineseLine);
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

            var script = _scriptCache.TryGetOrQueue(rowId, out var isPending);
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

        return !anyPending && TryResolveDetailFallbacks(key, englishLine, fallbackStore, out chineseLine);
    }

    private bool TryResolveDetailFallbacks(
        string normalizedKey,
        string? rawEnglishLine,
        TranslationStore? fallbackStore,
        out string chineseLine)
    {
        if (TryLookupNormalized(_leveDescByEnglish, normalizedKey, rawEnglishLine, out chineseLine))
            return true;

        if (TryLookupNormalized(_dutyObjectiveByEnglish, normalizedKey, rawEnglishLine, out chineseLine))
            return true;

        return TryResolveDialogueFallback(fallbackStore, normalizedKey, rawEnglishLine, out chineseLine);
    }

    private static bool TryLookupNormalized(
        IReadOnlyDictionary<string, string> map,
        string normalizedKey,
        string? rawEnglish,
        out string value)
    {
        if (map.TryGetValue(normalizedKey, out value!))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawEnglish, normalizedKey, out var softKey)
            && map.TryGetValue(softKey, out value!))
        {
            return true;
        }

        value = string.Empty;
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

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static QuestLookup BuildFromDataManager(
        IDataManager dataManager,
        NativeRawPageSource? primaryRaw,
        NativeRawPageSource? fallbackRaw,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        PluginLog? log = null)
    {
        var questRows = ExcelSheetReader.ReadTwoCol<Quest>(
            dataManager,
            static r => (r.Name.ExtractText(), r.Id.ExtractText()));
        var leveRows = ExcelSheetReader.ReadTwoCol<Leve>(
            dataManager,
            static r => (r.Name.ExtractText(), r.Description.ExtractText()));
        var journalCategories = ExcelSheetReader.ReadSingleCol<JournalCategory>(dataManager, static r => r.Name.ExtractText());
        var journalGenres = ExcelSheetReader.ReadSingleCol<JournalGenre>(dataManager, static r => r.Name.ExtractText());
        var journalSections = ExcelSheetReader.ReadSingleCol<JournalSection>(dataManager, static r => r.Name.ExtractText());
        var instanceContentTextData = ExcelSheetReader.ReadVariantTextList<InstanceContentTextData>(dataManager, static r => r.Text);
        var massivePcContentTextData = ExcelSheetReader.ReadVariantTextList<MassivePcContentTextData>(dataManager, static r => r.Text);
        var publicContentTextData = ExcelSheetReader.ReadVariantTextList<PublicContentTextData>(dataManager, static r => r.TextData);
        var wksMissionText = ExcelSheetReader.ReadVariantTextList<WKSMissionText>(dataManager, static r => r.Text);

        var clientLang = TextLanguageHelpers.ClientLanguageSuffix(dataManager.Language);
        byte[]? ReadClientFile(string path) => dataManager.GameData.GetFile(path)?.Data;

        Func<bool>? isPrimaryDisposed = primaryRaw is null ? null : () => primaryRaw.IsDisposed;
        Func<bool>? isFallbackDisposed = fallbackRaw is null ? null : () => fallbackRaw.IsDisposed;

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
            wksMissionText,
            log);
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
        IReadOnlyList<(uint Id, string Text)>? englishWksMissionText = null,
        PluginLog? log = null)
    {
        var fallbackConversion = TextLanguageHelpers.FallbackConversionFor(primaryVariant);

        string? ResolveCellText(string sheet, uint rowId, int colIndex)
            => RawLookupHelpers.TryResolveDisplayCell(
                primaryRawSheets,
                fallbackRawSheets,
                sheet,
                rowId,
                colIndex,
                fallbackConversion,
                conversion);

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

        // Index all Quest rows in raw primary/fallback archives first so row-ID lookups work
        // even without live English sheet inputs (including future-patch rows).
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
                    var scriptId = RawLookupHelpers.DecodeSimplePlainText(cols[1]).Trim();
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
            }
        }

        // Index all Quest rows in ascending row-ID order so Chinese-title lookups stay deterministic.
        foreach (var (rowId, cn) in questNameById.OrderBy(static kv => kv.Key))
            IndexQuestTitleId(questIdByChinese, duplicateQuestIdsByChineseBuilder, NormalizeKey(cn), rowId);

        var leveNameById = new Dictionary<uint, string>();
        var leveEnglishNameById = new Dictionary<uint, string>();
        var leveNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var leveDescById = new Dictionary<uint, string>();
        var leveEnglishDescById = new Dictionary<uint, string>();
        var leveDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rowId in RawLookupHelpers.EnumerateRowIds(primaryRawSheets, fallbackRawSheets, "Leve", skipZero: false))
        {
            var cnName = ResolveCellText("Leve", rowId, 0);
            if (cnName is not null)
                leveNameById[rowId] = cnName;

            var cnDesc = ResolveCellText("Leve", rowId, 1);
            if (cnDesc is not null)
                leveDescById[rowId] = cnDesc;
        }

        if (englishLeves is not null)
        {
            foreach (var (id, enName, enDesc) in englishLeves)
            {
                if (id == 0)
                    continue;

                if (!string.IsNullOrWhiteSpace(enName))
                {
                    var trimmedName = enName.Trim();
                    leveEnglishNameById[id] = trimmedName;
                    if (leveNameById.TryGetValue(id, out var cnName))
                        leveNameByEnglish.TryAdd(NormalizeKey(trimmedName), cnName);
                }

                if (!string.IsNullOrWhiteSpace(enDesc))
                {
                    var trimmedDesc = enDesc.Trim();
                    leveEnglishDescById[id] = trimmedDesc;
                    if (leveDescById.TryGetValue(id, out var cnDesc))
                        leveDescByEnglish.TryAdd(NormalizeKey(trimmedDesc), cnDesc);
                }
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

        var dutyObjectiveByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void IndexDutyObjectives(string sheet, IReadOnlyList<(uint Id, string Text)>? rows)
        {
            if (rows is null || rows.Count == 0)
                return;

            Exception? primaryErr = null;
            var primarySheetMap = primaryRawSheets?.GetValueOrDefault(sheet)
                                  ?? QuestScriptCache.TryReadSheet(readPrimarySheet, sheet, out _, out primaryErr);
            if (primaryErr is not null)
                log?.Debug(primaryErr, "QuestLookup failed reading primary sheet {Sheet}", sheet);
            Exception? fallbackErr = null;
            var fallbackSheetMap = fallbackRawSheets?.GetValueOrDefault(sheet)
                                   ?? QuestScriptCache.TryReadSheet(readFallbackSheet, sheet, out _, out fallbackErr);
            if (fallbackErr is not null)
                log?.Debug(fallbackErr, "QuestLookup failed reading fallback sheet {Sheet}", sheet);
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

                var plain = RawLookupHelpers.TryResolveDisplayCell(
                    singlePrimary,
                    singleFallback,
                    sheet,
                    id,
                    colIndex: 0,
                    fallbackConversion,
                    conversion);
                if (plain is not null)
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

        var scriptCache = new QuestScriptCache(
            questScriptIdById,
            readPrimarySheet,
            readFallbackSheet,
            readClientFile,
            isPrimaryDisposed,
            isFallbackDisposed,
            clientLanguageSuffix,
            fallbackConversion,
            conversion,
            maxCachedScripts,
            log);

        return new QuestLookup(
            questNameById,
            questEnglishNameById,
            questNameByEnglish,
            questIdByEnglish,
            duplicateQuestIdsByEnglish,
            questIdByChinese,
            duplicateQuestIdsByChinese,
            leveNameById,
            leveEnglishNameById,
            leveNameByEnglish,
            leveDescById,
            leveEnglishDescById,
            leveDescByEnglish,
            journalLabelByEnglish,
            dutyObjectiveByEnglish,
            scriptCache);
    }

    internal static string ExtractCleanText(ReadOnlySpan<byte> seStringBytes)
        => RawLookupHelpers.DecodeDisplayText(seStringBytes);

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
        var hasCjkOrKana = false;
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
                if (c >= '\u3040')
                    hasCjkOrKana = true;
            }
        }

        if (inWord && wordHasLetter)
            wordCount++;

        var end = normalizedKey.Length - 1;
        while (end >= 0 && normalizedKey[end] is '"' or '\'' or '”' or '’' or '」' or '』' or '》' or '】' or ')' or '）')
            end--;

        var hasSentencePunctuation = end >= 0 && normalizedKey[end] is '.' or '!' or '?' or '…' or '。' or '！' or '？';
        if (hasCjkOrKana)
            return hasSentencePunctuation ? letterCount >= 6 : letterCount >= 12;

        if (hasSentencePunctuation)
            return wordCount >= 2 && letterCount >= 6;

        return wordCount >= 4 && letterCount >= 16;
    }

    internal static string NormalizeKey(string? text)
        => WrappedTextNormalizer.NormalizeKey(text);
}
