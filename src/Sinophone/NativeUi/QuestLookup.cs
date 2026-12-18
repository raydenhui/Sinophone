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
        EmptyUintMap,
        EmptyStringMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringMap,
        readPrimarySheet: null,
        readFallbackSheet: null,
        readClientFile: null,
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
    private readonly IReadOnlyDictionary<uint, string> _leveNameById;
    private readonly IReadOnlyDictionary<string, string> _leveNameByEnglish;
    private readonly IReadOnlyDictionary<uint, string> _leveDescById;
    private readonly IReadOnlyDictionary<string, string> _leveDescByEnglish;
    private readonly IReadOnlyDictionary<string, string> _journalLabelByEnglish;

    private readonly Func<string, Dictionary<uint, byte[][]>?>? _readPrimarySheet;
    private readonly Func<string, Dictionary<uint, byte[][]>?>? _readFallbackSheet;
    private readonly Func<string, byte[]?>? _readClientFile;
    private readonly string _clientLanguageSuffix;
    private readonly ChineseConversion _fallbackConversion;
    private readonly ChineseConversion _outputConversion;
    private readonly int _maxCachedScripts;

    private readonly object _cacheGate = new();
    private readonly Dictionary<uint, LinkedListNode<CachedQuestScript>> _scriptCache = [];
    private readonly LinkedList<CachedQuestScript> _scriptLru = [];
    private readonly HashSet<uint> _inFlightScripts = [];
    private readonly Dictionary<uint, Task> _inFlightTasks = [];
    private long _scriptLoadVersion;

    private QuestLookup(
        IReadOnlyDictionary<uint, string> questNameById,
        IReadOnlyDictionary<uint, string> questEnglishNameById,
        IReadOnlyDictionary<uint, string> questScriptIdById,
        IReadOnlyDictionary<string, string> questNameByEnglish,
        IReadOnlyDictionary<string, uint> questIdByEnglish,
        IReadOnlyDictionary<string, uint[]> duplicateQuestIdsByEnglish,
        IReadOnlyDictionary<uint, string> leveNameById,
        IReadOnlyDictionary<string, string> leveNameByEnglish,
        IReadOnlyDictionary<uint, string> leveDescById,
        IReadOnlyDictionary<string, string> leveDescByEnglish,
        IReadOnlyDictionary<string, string> journalLabelByEnglish,
        Func<string, Dictionary<uint, byte[][]>?>? readPrimarySheet,
        Func<string, Dictionary<uint, byte[][]>?>? readFallbackSheet,
        Func<string, byte[]?>? readClientFile,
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
        _leveNameById = leveNameById;
        _leveNameByEnglish = leveNameByEnglish;
        _leveDescById = leveDescById;
        _leveDescByEnglish = leveDescByEnglish;
        _journalLabelByEnglish = journalLabelByEnglish;
        _readPrimarySheet = readPrimarySheet;
        _readFallbackSheet = readFallbackSheet;
        _readClientFile = readClientFile;
        _clientLanguageSuffix = string.IsNullOrWhiteSpace(clientLanguageSuffix) ? "en" : clientLanguageSuffix;
        _fallbackConversion = fallbackConversion;
        _outputConversion = outputConversion;
        _maxCachedScripts = Math.Max(1, maxCachedScripts);
    }

    public int QuestCount => _questNameById.Count;
    public int LeveCount => _leveNameById.Count;
    public int JournalLabelCount => _journalLabelByEnglish.Count;

    /// <summary>
    /// Monotonically incremented each time an asynchronous quest script load finishes so
    /// <c>QuestHandler</c> can mark affected addons dirty on the next <c>PreDraw</c>.
    /// </summary>
    public long ScriptLoadVersion => Volatile.Read(ref _scriptLoadVersion);

    /// <summary>
    /// Internal test seam only; production always loads quest scripts asynchronously off the game thread.
    /// </summary>
    internal bool LoadScriptsSynchronously { get; set; }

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
                if (_inFlightTasks.Count == 0)
                    return;

                snapshot = [.. _inFlightTasks.Values];
            }

            await Task.WhenAll(snapshot).ConfigureAwait(false);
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
    {
        var key = NormalizeKey(englishName);
        if (key.Length > 0 && _questIdByEnglish.TryGetValue(key, out questRowId))
            return true;

        questRowId = 0;
        return false;
    }

    /// <summary>
    /// Writes all canonical <c>Quest</c> row IDs matching <paramref name="englishName"/> into
    /// <paramref name="destination"/> (handling duplicate titles such as the 8 starting-city
    /// <c>Close to Home</c> quests) and returns the number of IDs written.
    /// </summary>
    public int GetQuestIdsByEnglishName(string? englishName, Span<uint> destination)
    {
        if (destination.IsEmpty)
            return 0;

        var key = NormalizeKey(englishName);
        if (key.Length == 0)
            return 0;

        if (_duplicateQuestIdsByEnglish.TryGetValue(key, out var multi))
        {
            var count = Math.Min(multi.Length, destination.Length);
            multi.AsSpan(0, count).CopyTo(destination);
            return count;
        }

        if (_questIdByEnglish.TryGetValue(key, out var single))
        {
            destination[0] = single;
            return 1;
        }

        return 0;
    }

    public bool TryResolveQuestNameByEnglish(string? englishName, out string chineseName, out uint questRowId)
    {
        var key = NormalizeKey(englishName);
        if (key.Length > 0 && _questNameByEnglish.TryGetValue(key, out var name))
        {
            chineseName = name;
            _questIdByEnglish.TryGetValue(key, out questRowId);
            return true;
        }

        chineseName = string.Empty;
        questRowId = 0;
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
    {
        var key = NormalizeKey(englishName);
        if (key.Length > 0 && _leveNameByEnglish.TryGetValue(key, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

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
    {
        var key = NormalizeKey(englishDesc);
        if (key.Length > 0 && _leveDescByEnglish.TryGetValue(key, out var desc))
        {
            chineseDesc = desc;
            return true;
        }

        chineseDesc = string.Empty;
        return false;
    }

    public bool TryResolveJournalLabel(string? englishLabel, out string chineseLabel)
    {
        var key = NormalizeKey(englishLabel);
        if (key.Length > 0 && _journalLabelByEnglish.TryGetValue(key, out var label))
        {
            chineseLabel = label;
            return true;
        }

        chineseLabel = string.Empty;
        return false;
    }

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

        if (!isPending && TryResolveLeveDescriptionByEnglish(englishLine, out var leveDesc))
        {
            chineseLine = leveDesc;
            return true;
        }

        if (!isPending
            && fallbackStore is not null
            && IsEligibleForDialogueFallback(key)
            && fallbackStore.TryGetDialogue(englishLine!, out var storeLine))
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
    {
        chineseLine = string.Empty;
        var key = NormalizeKey(englishLine);
        if (key.Length == 0)
            return false;

        var anyPending = false;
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

        if (TryResolveLeveDescriptionByEnglish(englishLine, out var leveDesc))
        {
            chineseLine = leveDesc;
            return true;
        }

        if (!anyPending
            && fallbackStore is not null
            && IsEligibleForDialogueFallback(key)
            && fallbackStore.TryGetDialogue(englishLine!, out var storeLine))
        {
            chineseLine = storeLine;
            return true;
        }

        return false;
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

        var clientLang = ClientLanguageSuffix(dataManager.Language);
        byte[]? ReadClientFile(string path)
        {
            try
            {
                return dataManager.GameData.GetFile(path)?.Data;
            }
            catch
            {
                return null;
            }
        }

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
            clientLang);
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
        int maxCachedScripts = DefaultMaxCachedQuestScripts)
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
                    if (!questIdByEnglish.TryAdd(normEn, rowId))
                    {
                        var firstId = questIdByEnglish[normEn];
                        if (firstId != rowId)
                        {
                            if (!duplicateQuestIdsBuilder.TryGetValue(normEn, out var ids))
                            {
                                ids = [firstId];
                                duplicateQuestIdsBuilder[normEn] = ids;
                            }

                            if (!ids.Contains(rowId))
                                ids.Add(rowId);
                        }
                    }
                }
            }
        }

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

        var duplicateQuestIdsByEnglish = duplicateQuestIdsBuilder.Count == 0
            ? EmptyStringUintArrayMap
            : duplicateQuestIdsBuilder.ToDictionary(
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
            leveNameById,
            leveNameByEnglish,
            leveDescById,
            leveDescByEnglish,
            journalLabelByEnglish,
            readPrimarySheet,
            readFallbackSheet,
            readClientFile,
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

            if (!LoadScriptsSynchronously)
            {
                isPending = true;
                if (_inFlightScripts.Add(normalizedQuestRowId))
                {
                    _inFlightTasks[normalizedQuestRowId] = Task.Run(() => LoadQuestScriptBackground(normalizedQuestRowId));
                }

                return null;
            }
        }

        var loaded = LoadQuestScript(normalizedQuestRowId);

        lock (_cacheGate)
        {
            StoreCachedScriptLocked(normalizedQuestRowId, loaded);
            Interlocked.Increment(ref _scriptLoadVersion);
        }

        return loaded;
    }

    private void LoadQuestScriptBackground(uint normalizedQuestRowId)
    {
        var loaded = QuestScriptTable.Empty;
        try
        {
            loaded = LoadQuestScript(normalizedQuestRowId);
        }
        catch
        {
            // Disposed raw sources or unreadable files must never crash a background worker or leak _inFlightScripts.
            loaded = QuestScriptTable.Empty;
        }
        finally
        {
            lock (_cacheGate)
            {
                StoreCachedScriptLocked(normalizedQuestRowId, loaded);
                _inFlightScripts.Remove(normalizedQuestRowId);
                _inFlightTasks.Remove(normalizedQuestRowId);
                Interlocked.Increment(ref _scriptLoadVersion);
            }
        }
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

    private QuestScriptTable LoadQuestScript(uint normalizedQuestRowId)
    {
        if (_readClientFile is null || (_readPrimarySheet is null && _readFallbackSheet is null))
            return QuestScriptTable.Empty;

        if (!_questScriptIdById.TryGetValue(normalizedQuestRowId, out var scriptId))
            return QuestScriptTable.Empty;

        var sheetPath = BuildQuestScriptSheetPath(normalizedQuestRowId, scriptId);
        if (sheetPath is null)
            return QuestScriptTable.Empty;

        var clientRows = ReadClientQuestScriptRows(sheetPath);
        if (clientRows.Count == 0)
            return QuestScriptTable.Empty;

        var primaryRows = SafeReadSheet(_readPrimarySheet, sheetPath);
        var primaryByKey = BuildScriptKeyIndex(primaryRows);

        Dictionary<uint, byte[][]>? fallbackRows = null;
        Dictionary<string, byte[]>? fallbackByKey = null;
        var fallbackLoaded = false;

        if (primaryRows is null)
        {
            fallbackRows = SafeReadSheet(_readFallbackSheet, sheetPath);
            fallbackLoaded = true;
            if (fallbackRows is null)
                return QuestScriptTable.Empty;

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
                    fallbackRows = SafeReadSheet(_readFallbackSheet, sheetPath);
                    fallbackByKey = BuildScriptKeyIndex(fallbackRows);
                }

                if (!TryResolveScriptCellFromSource(fallbackByKey, fallbackRows, key, rowId, fromFallback: true, out cnBytes))
                    continue;
            }

            var rawEn = SeStringTextConverter.ToStoreText(clientBytes);
            var rawCn = SeStringTextConverter.ToStoreText(cnBytes);
            if (string.IsNullOrWhiteSpace(rawEn) || string.IsNullOrWhiteSpace(rawCn))
                continue;

            var cleanEn = MacroNormalizer.CleanForDisplay(rawEn);
            var cleanCn = NormalizeDisplayText(MacroNormalizer.CleanForDisplay(rawCn));
            if (!string.IsNullOrWhiteSpace(cleanEn)
                && !IsReservedOrEmpty(cleanCn)
                && !NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(cleanCn)))
            {
                byEnglish.TryAdd(NormalizeKey(cleanEn), cleanCn);
            }

            if (rawEn.Contains("ObjectParameter(1)", StringComparison.OrdinalIgnoreCase)
                || rawCn.Contains("ObjectParameter(1)", StringComparison.OrdinalIgnoreCase))
            {
                rawPairs.Add((rawEn, rawCn));
            }
        }

        return byEnglish.Count == 0 && rawPairs.Count == 0
            ? QuestScriptTable.Empty
            : new QuestScriptTable(byEnglish, rawPairs);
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

        if (byRowId is not null
            && byRowId.TryGetValue(rowId, out var cols)
            && cols.Length >= 2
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

    private List<(uint RowId, string Key, byte[] TextBytes)> ReadClientQuestScriptRows(string sheetPath)
    {
        var result = new List<(uint RowId, string Key, byte[] TextBytes)>();
        if (_readClientFile is null)
            return result;

        var exhBytes = _readClientFile($"exd/{sheetPath}.exh");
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
            var pageBytes = _readClientFile($"exd/{sheetPath}_{page.StartId}_{_clientLanguageSuffix}.exd")
                            ?? _readClientFile($"exd/{sheetPath}_{page.StartId}.exd");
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

    private static Dictionary<uint, byte[][]>? SafeReadSheet(
        Func<string, Dictionary<uint, byte[][]>?>? reader,
        string sheetPath)
    {
        if (reader is null)
            return null;

        try
        {
            return reader(sheetPath);
        }
        catch
        {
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
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var trimmed = text.Trim();
        var sb = new StringBuilder(trimmed.Length);
        var lastWasSpace = false;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < trimmed.Length && trimmed[i + 1] == '\n')
                    i++;

                // Collapse FFXIV WordWrap-inserted \r/\n breaks to a single space so wrapped nodes
                // match unwrapped EXD rows, omitting the space after an intra-word '-' or '─'.
                if (!lastWasSpace && sb.Length > 0 && !EndsWithIntraWordDash(sb))
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            if (c == '\u00A0' || char.IsWhiteSpace(c))
            {
                if (!lastWasSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            sb.Append(c);
            lastWasSpace = false;
        }

        return sb.ToString().Trim();
    }

    private static bool EndsWithIntraWordDash(StringBuilder sb)
        => sb.Length >= 2
           && sb[^1] is '-' or '─' or '—' or '–'
           && sb[^2] != ' ';

    private static bool TryNormalizeWithoutSoftHyphenWraps(
        string? rawText,
        string primaryNormalizedKey,
        out string fallbackKey)
    {
        fallbackKey = string.Empty;
        if (string.IsNullOrEmpty(rawText) || !ContainsSoftHyphenBreak(rawText))
            return false;

        var sb = new StringBuilder(rawText.Length);
        for (var i = 0; i < rawText.Length; i++)
        {
            if (rawText[i] == '-'
                && i > 0
                && !char.IsWhiteSpace(rawText[i - 1])
                && i + 1 < rawText.Length
                && rawText[i + 1] is '\r' or '\n')
            {
                i++;
                if (rawText[i] == '\r' && i + 1 < rawText.Length && rawText[i + 1] == '\n')
                    i++;
                continue;
            }

            sb.Append(rawText[i]);
        }

        var normalized = NormalizeKey(sb.ToString());
        if (normalized.Length == 0 || string.Equals(normalized, primaryNormalizedKey, StringComparison.Ordinal))
            return false;

        fallbackKey = normalized;
        return true;
    }

    private static bool ContainsSoftHyphenBreak(string text)
    {
        for (var i = 1; i + 1 < text.Length; i++)
        {
            if (text[i] == '-' && !char.IsWhiteSpace(text[i - 1]) && text[i + 1] is '\r' or '\n')
                return true;
        }

        return false;
    }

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

            if (TryNormalizeWithoutSoftHyphenWraps(rawEnglish, normalizedEnglish, out var softHyphenKey)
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
