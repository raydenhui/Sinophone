using System.Text;
using Lumina.Excel.Sheets;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Dynamic lookup tables for compatible-native (<c>InGameText</c>) rendering of
/// <c>Duties</c> and <c>DutyDescriptions</c>.
/// </summary>
/// <remarks>
/// Reads <c>ContentFinderCondition</c>, <c>ContentFinderConditionTransient</c>,
/// <c>ContentRoulette</c>, <c>ContentType</c>, <c>ContentUICategory</c>, <c>ContentsNote</c>,
/// and <c>DeepDungeon</c> directly from installed raw SqPack archives with zero hardcoded duty
/// IDs, supporting OpenCC conversion and primary-to-fallback variant filling automatically across
/// future patches.
/// </remarks>
public sealed class DutyLookup
{
    private static readonly IReadOnlyDictionary<uint, string> EmptyUintMap = new Dictionary<uint, string>();
    private static readonly IReadOnlyDictionary<string, string> EmptyStringMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, uint> EmptyStringUintMap = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

    public static DutyLookup Empty { get; } = new(
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap);

    private readonly IReadOnlyDictionary<uint, string> _dutyNameById;
    private readonly IReadOnlyDictionary<uint, string> _dutyEnglishNameById;
    private readonly IReadOnlyDictionary<string, string> _dutyNameByEnglish;
    private readonly IReadOnlyDictionary<string, uint> _dutyIdByEnglish;
    private readonly IReadOnlyDictionary<uint, string> _dutyDescById;
    private readonly IReadOnlyDictionary<uint, string> _dutyEnglishDescById;
    private readonly IReadOnlyDictionary<string, string> _dutyDescByEnglish;

    private readonly IReadOnlyDictionary<uint, string> _rouletteNameById;
    private readonly IReadOnlyDictionary<uint, string> _rouletteEnglishNameById;
    private readonly IReadOnlyDictionary<string, string> _rouletteNameByEnglish;
    private readonly IReadOnlyDictionary<string, uint> _rouletteIdByEnglish;
    private readonly IReadOnlyDictionary<uint, string> _rouletteDescById;
    private readonly IReadOnlyDictionary<uint, string> _rouletteEnglishDescById;
    private readonly IReadOnlyDictionary<string, string> _rouletteDescByEnglish;

    private readonly IReadOnlyDictionary<string, string> _contentsNoteNameByEnglish;
    private readonly IReadOnlyDictionary<string, string> _contentsNoteDescByEnglish;
    private readonly IReadOnlyDictionary<string, string> _categoryLabelByEnglish;
    private readonly IReadOnlyDictionary<string, string> _deepDungeonNameByEnglish;

    private DutyLookup(
        IReadOnlyDictionary<uint, string> dutyNameById,
        IReadOnlyDictionary<uint, string> dutyEnglishNameById,
        IReadOnlyDictionary<string, string> dutyNameByEnglish,
        IReadOnlyDictionary<string, uint> dutyIdByEnglish,
        IReadOnlyDictionary<uint, string> dutyDescById,
        IReadOnlyDictionary<uint, string> dutyEnglishDescById,
        IReadOnlyDictionary<string, string> dutyDescByEnglish,
        IReadOnlyDictionary<uint, string> rouletteNameById,
        IReadOnlyDictionary<uint, string> rouletteEnglishNameById,
        IReadOnlyDictionary<string, string> rouletteNameByEnglish,
        IReadOnlyDictionary<string, uint> rouletteIdByEnglish,
        IReadOnlyDictionary<uint, string> rouletteDescById,
        IReadOnlyDictionary<uint, string> rouletteEnglishDescById,
        IReadOnlyDictionary<string, string> rouletteDescByEnglish,
        IReadOnlyDictionary<string, string> contentsNoteNameByEnglish,
        IReadOnlyDictionary<string, string> contentsNoteDescByEnglish,
        IReadOnlyDictionary<string, string> categoryLabelByEnglish,
        IReadOnlyDictionary<string, string> deepDungeonNameByEnglish)
    {
        _dutyNameById = dutyNameById;
        _dutyEnglishNameById = dutyEnglishNameById;
        _dutyNameByEnglish = dutyNameByEnglish;
        _dutyIdByEnglish = dutyIdByEnglish;
        _dutyDescById = dutyDescById;
        _dutyEnglishDescById = dutyEnglishDescById;
        _dutyDescByEnglish = dutyDescByEnglish;
        _rouletteNameById = rouletteNameById;
        _rouletteEnglishNameById = rouletteEnglishNameById;
        _rouletteNameByEnglish = rouletteNameByEnglish;
        _rouletteIdByEnglish = rouletteIdByEnglish;
        _rouletteDescById = rouletteDescById;
        _rouletteEnglishDescById = rouletteEnglishDescById;
        _rouletteDescByEnglish = rouletteDescByEnglish;
        _contentsNoteNameByEnglish = contentsNoteNameByEnglish;
        _contentsNoteDescByEnglish = contentsNoteDescByEnglish;
        _categoryLabelByEnglish = categoryLabelByEnglish;
        _deepDungeonNameByEnglish = deepDungeonNameByEnglish;
    }

    public int DutyCount => _dutyNameById.Count;
    public int DutyDescriptionCount => _dutyDescById.Count;
    public int RouletteCount => _rouletteNameById.Count;
    public int ContentsNoteCount => _contentsNoteNameByEnglish.Count;
    public int CategoryLabelCount => _categoryLabelByEnglish.Count;
    public int DeepDungeonCount => _deepDungeonNameByEnglish.Count;

    public bool TryResolveDutyNameById(uint conditionId, out string chineseName)
    {
        if (conditionId != 0 && _dutyNameById.TryGetValue(conditionId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryGetEnglishDutyName(uint conditionId, out string englishName)
    {
        if (conditionId != 0 && _dutyEnglishNameById.TryGetValue(conditionId, out var name))
        {
            englishName = name;
            return true;
        }

        englishName = string.Empty;
        return false;
    }

    public bool TryResolveDutyNameByEnglish(string? englishName, out string chineseName, out uint conditionId)
    {
        var key = NormalizeKey(englishName);
        if (key.Length > 0 && _dutyNameByEnglish.TryGetValue(key, out var name))
        {
            chineseName = name;
            _dutyIdByEnglish.TryGetValue(key, out conditionId);
            return true;
        }

        chineseName = string.Empty;
        conditionId = 0;
        return false;
    }

    public bool TryResolveDutyDescriptionById(uint conditionId, out string chineseDesc)
    {
        if (conditionId != 0 && _dutyDescById.TryGetValue(conditionId, out var desc))
        {
            chineseDesc = desc;
            return true;
        }

        chineseDesc = string.Empty;
        return false;
    }

    public bool TryGetEnglishDutyDescription(uint conditionId, out string englishDesc)
    {
        if (conditionId != 0 && _dutyEnglishDescById.TryGetValue(conditionId, out var desc))
        {
            englishDesc = desc;
            return true;
        }

        englishDesc = string.Empty;
        return false;
    }

    public bool TryResolveDutyDescriptionByEnglish(string? englishDesc, out string chineseDesc)
    {
        var key = NormalizeKey(englishDesc);
        if (key.Length > 0 && _dutyDescByEnglish.TryGetValue(key, out var desc))
        {
            chineseDesc = desc;
            return true;
        }

        chineseDesc = string.Empty;
        return false;
    }

    public bool TryResolveRouletteNameById(uint rouletteId, out string chineseName)
    {
        if (rouletteId != 0 && _rouletteNameById.TryGetValue(rouletteId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryGetEnglishRouletteName(uint rouletteId, out string englishName)
    {
        if (rouletteId != 0 && _rouletteEnglishNameById.TryGetValue(rouletteId, out var name))
        {
            englishName = name;
            return true;
        }

        englishName = string.Empty;
        return false;
    }

    public bool TryResolveRouletteNameByEnglish(string? englishName, out string chineseName, out uint rouletteId)
    {
        var key = NormalizeKey(englishName);
        if (key.Length > 0 && _rouletteNameByEnglish.TryGetValue(key, out var name))
        {
            chineseName = name;
            _rouletteIdByEnglish.TryGetValue(key, out rouletteId);
            return true;
        }

        chineseName = string.Empty;
        rouletteId = 0;
        return false;
    }

    public bool TryResolveRouletteDescriptionById(uint rouletteId, out string chineseDesc)
    {
        if (rouletteId != 0 && _rouletteDescById.TryGetValue(rouletteId, out var desc))
        {
            chineseDesc = desc;
            return true;
        }

        chineseDesc = string.Empty;
        return false;
    }

    public bool TryGetEnglishRouletteDescription(uint rouletteId, out string englishDesc)
    {
        if (rouletteId != 0 && _rouletteEnglishDescById.TryGetValue(rouletteId, out var desc))
        {
            englishDesc = desc;
            return true;
        }

        englishDesc = string.Empty;
        return false;
    }

    public bool TryResolveRouletteDescriptionByEnglish(string? englishDesc, out string chineseDesc)
    {
        var key = NormalizeKey(englishDesc);
        if (key.Length > 0 && _rouletteDescByEnglish.TryGetValue(key, out var desc))
        {
            chineseDesc = desc;
            return true;
        }

        chineseDesc = string.Empty;
        return false;
    }

    public bool TryResolveContentsNoteNameByEnglish(string? englishName, out string chineseName)
    {
        var key = NormalizeKey(englishName);
        if (key.Length > 0 && _contentsNoteNameByEnglish.TryGetValue(key, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryResolveContentsNoteDescriptionByEnglish(string? englishDesc, out string chineseDesc)
    {
        var key = NormalizeKey(englishDesc);
        if (key.Length > 0 && _contentsNoteDescByEnglish.TryGetValue(key, out var desc))
        {
            chineseDesc = desc;
            return true;
        }

        chineseDesc = string.Empty;
        return false;
    }

    public bool TryResolveCategoryLabelByEnglish(string? englishLabel, out string chineseLabel)
    {
        var key = NormalizeKey(englishLabel);
        if (key.Length > 0 && _categoryLabelByEnglish.TryGetValue(key, out var label))
        {
            chineseLabel = label;
            return true;
        }

        chineseLabel = string.Empty;
        return false;
    }

    public bool TryResolveDeepDungeonNameByEnglish(string? englishName, out string chineseName)
    {
        var key = NormalizeKey(englishName);
        if (key.Length > 0 && _deepDungeonNameByEnglish.TryGetValue(key, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    /// <summary>
    /// Resolves any exact duty/roulette/deep-dungeon/challenge/category label by its English text.
    /// Sets <paramref name="supportsBilingual"/> true for duty/roulette/deep-dungeon titles and
    /// false for category/section headers.
    /// </summary>
    public bool TryResolveDutyOrCategoryByEnglish(
        string? englishText,
        bool includeContentsNote,
        out string chineseText,
        out bool supportsBilingual)
    {
        if (TryResolveDutyNameByEnglish(englishText, out chineseText, out _))
        {
            supportsBilingual = true;
            return true;
        }

        if (TryResolveRouletteNameByEnglish(englishText, out chineseText, out _))
        {
            supportsBilingual = true;
            return true;
        }

        if (TryResolveDeepDungeonNameByEnglish(englishText, out chineseText))
        {
            supportsBilingual = true;
            return true;
        }

        if (includeContentsNote && TryResolveContentsNoteNameByEnglish(englishText, out chineseText))
        {
            supportsBilingual = false;
            return true;
        }

        if (TryResolveCategoryLabelByEnglish(englishText, out chineseText))
        {
            supportsBilingual = false;
            return true;
        }

        chineseText = string.Empty;
        supportsBilingual = false;
        return false;
    }

    /// <summary>
    /// Resolves any duty/roulette/challenge description by exact normalized English text.
    /// </summary>
    public bool TryResolveAnyDescriptionByEnglish(string? englishDesc, out string chineseDesc)
    {
        if (TryResolveDutyDescriptionByEnglish(englishDesc, out chineseDesc))
            return true;

        if (TryResolveRouletteDescriptionByEnglish(englishDesc, out chineseDesc))
            return true;

        if (TryResolveContentsNoteDescriptionByEnglish(englishDesc, out chineseDesc))
            return true;

        chineseDesc = string.Empty;
        return false;
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static DutyLookup BuildFromDataManager(
        IDataManager dataManager,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
    {
        var conditions = new List<(uint Id, string Name, string NameShort)>();
        var conditionSheet = dataManager.GetExcelSheet<ContentFinderCondition>();
        if (conditionSheet is not null)
        {
            foreach (var row in conditionSheet)
            {
                var name = row.Name.ExtractText();
                var nameShort = row.NameShort.ExtractText();
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(nameShort))
                    conditions.Add((row.RowId, name, nameShort));
            }
        }

        var conditionDescs = new List<(uint Id, string Description)>();
        var transientSheet = dataManager.GetExcelSheet<ContentFinderConditionTransient>();
        if (transientSheet is not null)
        {
            foreach (var row in transientSheet)
            {
                var desc = row.Description.ExtractText();
                if (!string.IsNullOrWhiteSpace(desc))
                    conditionDescs.Add((row.RowId, desc));
            }
        }

        var roulettes = new List<(uint Id, string Name, string Category, string Description, string DutyType)>();
        var rouletteSheet = dataManager.GetExcelSheet<ContentRoulette>();
        if (rouletteSheet is not null)
        {
            foreach (var row in rouletteSheet)
            {
                var name = row.Name.ExtractText();
                var category = row.Category.ExtractText();
                var desc = row.Description.ExtractText();
                var dutyType = row.DutyType.ExtractText();
                if (!string.IsNullOrWhiteSpace(name)
                    || !string.IsNullOrWhiteSpace(category)
                    || !string.IsNullOrWhiteSpace(desc)
                    || !string.IsNullOrWhiteSpace(dutyType))
                {
                    roulettes.Add((row.RowId, name, category, desc, dutyType));
                }
            }
        }

        var contentsNotes = new List<(uint Id, string Name, string Description)>();
        var noteSheet = dataManager.GetExcelSheet<ContentsNote>();
        if (noteSheet is not null)
        {
            foreach (var row in noteSheet)
            {
                var name = row.Name.ExtractText();
                var desc = row.Description.ExtractText();
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(desc))
                    contentsNotes.Add((row.RowId, name, desc));
            }
        }

        var contentTypes = ReadNameList<ContentType>(dataManager, static r => r.Name.ExtractText());
        var contentUICategories = ReadNameList<ContentUICategory>(dataManager, static r => r.Name.ExtractText());
        var deepDungeons = ReadNameList<DeepDungeon>(dataManager, static r => r.Name.ExtractText());

        return Build(
            primaryVariant,
            conversion,
            primaryRawSheets,
            fallbackRawSheets,
            conditions,
            conditionDescs,
            roulettes,
            contentsNotes,
            contentTypes,
            contentUICategories,
            deepDungeons);
    }

    public static DutyLookup Build(
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets = null,
        IReadOnlyList<(uint Id, string Name, string NameShort)>? englishConditions = null,
        IReadOnlyList<(uint Id, string Description)>? englishConditionDescs = null,
        IReadOnlyList<(uint Id, string Name, string Category, string Description, string DutyType)>? englishRoulettes = null,
        IReadOnlyList<(uint Id, string Name, string Description)>? englishContentsNotes = null,
        IReadOnlyList<(uint Id, string Name)>? englishContentTypes = null,
        IReadOnlyList<(uint Id, string Name)>? englishContentUICategories = null,
        IReadOnlyList<(uint Id, string Name)>? englishDeepDungeons = null)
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

            var clean = ExtractCleanText(converted);
            if (IsReservedOrEmpty(clean) || NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(clean)))
                return null;

            return clean;
        }

        // ContentFinderCondition: EXH string slots 1 = Name, 2 = NameShort (slot 0 is ShortCode).
        var dutyNameById = new Dictionary<uint, string>();
        var dutyShortNameById = new Dictionary<uint, string>();
        var dutyEnglishNameById = new Dictionary<uint, string>();
        var dutyNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dutyIdByEnglish = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

        void IndexRawConditions(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("ContentFinderCondition", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0)
                    continue;

                if (!dutyNameById.ContainsKey(rowId))
                {
                    var cnName = ResolveCellText("ContentFinderCondition", rowId, 1)
                                 ?? ResolveCellText("ContentFinderCondition", rowId, 2);
                    if (cnName is not null)
                        dutyNameById[rowId] = cnName;
                }

                if (!dutyShortNameById.ContainsKey(rowId))
                {
                    var cnShort = ResolveCellText("ContentFinderCondition", rowId, 2);
                    if (cnShort is not null)
                        dutyShortNameById[rowId] = cnShort;
                }
            }
        }

        IndexRawConditions(primaryRawSheets);
        IndexRawConditions(fallbackRawSheets);

        if (englishConditions is not null)
        {
            foreach (var (id, enName, enShort) in englishConditions)
            {
                if (id == 0)
                    continue;

                var trimmedName = enName.Trim();
                if (trimmedName.Length > 0)
                    dutyEnglishNameById.TryAdd(id, trimmedName);

                if (!dutyNameById.TryGetValue(id, out var cnName))
                    continue;

                if (trimmedName.Length > 0)
                {
                    var key = NormalizeKey(trimmedName);
                    if (key.Length > 0)
                    {
                        dutyNameByEnglish.TryAdd(key, cnName);
                        dutyIdByEnglish.TryAdd(key, id);
                    }
                }

                var trimmedShort = enShort.Trim();
                if (trimmedShort.Length > 0)
                {
                    var shortKey = NormalizeKey(trimmedShort);
                    var cnShort = dutyShortNameById.GetValueOrDefault(id) ?? cnName;
                    if (shortKey.Length > 0)
                    {
                        dutyNameByEnglish.TryAdd(shortKey, cnShort);
                        dutyIdByEnglish.TryAdd(shortKey, id);
                    }
                }
            }
        }

        // ContentFinderConditionTransient: EXH string slot 0 = Description.
        var dutyDescById = new Dictionary<uint, string>();
        var dutyEnglishDescById = new Dictionary<uint, string>();
        var dutyDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexRawConditionDescs(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("ContentFinderConditionTransient", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0 || dutyDescById.ContainsKey(rowId))
                    continue;

                var cnDesc = ResolveCellText("ContentFinderConditionTransient", rowId, 0);
                if (cnDesc is not null)
                    dutyDescById[rowId] = cnDesc;
            }
        }

        IndexRawConditionDescs(primaryRawSheets);
        IndexRawConditionDescs(fallbackRawSheets);

        if (englishConditionDescs is not null)
        {
            foreach (var (id, enDesc) in englishConditionDescs)
            {
                if (id == 0)
                    continue;

                var key = NormalizeKey(enDesc);
                if (key.Length == 0)
                    continue;

                dutyEnglishDescById.TryAdd(id, key);
                if (dutyDescById.TryGetValue(id, out var cnDesc))
                    dutyDescByEnglish.TryAdd(key, cnDesc);
            }
        }

        // ContentRoulette: EXH string slots 0 = Name, 1 = Category, 2 = Unknown0, 3 = Description, 4 = DutyType.
        var rouletteNameById = new Dictionary<uint, string>();
        var rouletteEnglishNameById = new Dictionary<uint, string>();
        var rouletteNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rouletteIdByEnglish = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        var rouletteDescById = new Dictionary<uint, string>();
        var rouletteEnglishDescById = new Dictionary<uint, string>();
        var rouletteDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var categoryLabelByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexRawRoulettes(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("ContentRoulette", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0)
                    continue;

                if (!rouletteNameById.ContainsKey(rowId))
                {
                    var cnName = ResolveCellText("ContentRoulette", rowId, 0);
                    if (cnName is not null)
                        rouletteNameById[rowId] = cnName;
                }

                if (!rouletteDescById.ContainsKey(rowId))
                {
                    var cnDesc = ResolveCellText("ContentRoulette", rowId, 3);
                    if (cnDesc is not null)
                        rouletteDescById[rowId] = cnDesc;
                }
            }
        }

        IndexRawRoulettes(primaryRawSheets);
        IndexRawRoulettes(fallbackRawSheets);

        if (englishRoulettes is not null)
        {
            foreach (var (id, enName, enCategory, enDesc, enDutyType) in englishRoulettes)
            {
                if (id == 0)
                    continue;

                var trimmedName = enName.Trim();
                if (trimmedName.Length > 0)
                    rouletteEnglishNameById.TryAdd(id, trimmedName);

                if (rouletteNameById.TryGetValue(id, out var cnName) && trimmedName.Length > 0)
                {
                    var key = NormalizeKey(trimmedName);
                    if (key.Length > 0)
                    {
                        rouletteNameByEnglish.TryAdd(key, cnName);
                        rouletteIdByEnglish.TryAdd(key, id);
                    }
                }

                if (!string.IsNullOrWhiteSpace(enCategory))
                {
                    var cnCat = ResolveCellText("ContentRoulette", id, 1);
                    if (cnCat is not null)
                        categoryLabelByEnglish.TryAdd(NormalizeKey(enCategory), cnCat);
                }

                if (!string.IsNullOrWhiteSpace(enDutyType))
                {
                    var cnType = ResolveCellText("ContentRoulette", id, 4);
                    if (cnType is not null)
                        categoryLabelByEnglish.TryAdd(NormalizeKey(enDutyType), cnType);
                }

                if (!string.IsNullOrWhiteSpace(enDesc))
                {
                    var descKey = NormalizeKey(enDesc);
                    if (descKey.Length > 0)
                    {
                        rouletteEnglishDescById.TryAdd(id, descKey);
                        if (rouletteDescById.TryGetValue(id, out var cnDesc))
                            rouletteDescByEnglish.TryAdd(descKey, cnDesc);
                    }
                }
            }
        }

        // ContentsNote: EXH string slots 0 = Name, 1 = Description.
        var contentsNoteNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var contentsNoteDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (englishContentsNotes is not null)
        {
            foreach (var (id, enName, enDesc) in englishContentsNotes)
            {
                if (id == 0)
                    continue;

                if (!string.IsNullOrWhiteSpace(enName))
                {
                    var cnName = ResolveCellText("ContentsNote", id, 0);
                    if (cnName is not null)
                        contentsNoteNameByEnglish.TryAdd(NormalizeKey(enName), cnName);
                }

                if (!string.IsNullOrWhiteSpace(enDesc))
                {
                    var cnDesc = ResolveCellText("ContentsNote", id, 1);
                    if (cnDesc is not null)
                        contentsNoteDescByEnglish.TryAdd(NormalizeKey(enDesc), cnDesc);
                }
            }
        }

        // ContentType & ContentUICategory: EXH string slot 0 = Name.
        void IndexCategoryLabels(string sheet, IReadOnlyList<(uint Id, string Name)>? rows)
        {
            if (rows is null)
                return;

            foreach (var (id, enName) in rows)
            {
                if (id == 0 || string.IsNullOrWhiteSpace(enName))
                    continue;

                var cn = ResolveCellText(sheet, id, 0);
                if (cn is not null)
                    categoryLabelByEnglish.TryAdd(NormalizeKey(enName), cn);
            }
        }

        IndexCategoryLabels("ContentType", englishContentTypes);
        IndexCategoryLabels("ContentUICategory", englishContentUICategories);

        // DeepDungeon: EXH string slot 0 = Name.
        var deepDungeonNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (englishDeepDungeons is not null)
        {
            foreach (var (id, enName) in englishDeepDungeons)
            {
                if (id == 0 || string.IsNullOrWhiteSpace(enName))
                    continue;

                var cn = ResolveCellText("DeepDungeon", id, 0);
                if (cn is not null)
                    deepDungeonNameByEnglish.TryAdd(NormalizeKey(enName), cn);
            }
        }

        return new DutyLookup(
            dutyNameById,
            dutyEnglishNameById,
            dutyNameByEnglish,
            dutyIdByEnglish,
            dutyDescById,
            dutyEnglishDescById,
            dutyDescByEnglish,
            rouletteNameById,
            rouletteEnglishNameById,
            rouletteNameByEnglish,
            rouletteIdByEnglish,
            rouletteDescById,
            rouletteEnglishDescById,
            rouletteDescByEnglish,
            contentsNoteNameByEnglish,
            contentsNoteDescByEnglish,
            categoryLabelByEnglish,
            deepDungeonNameByEnglish);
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
        var clean = MacroNormalizer.CleanForDisplay(storeText).Trim();
        return clean.Contains('\u00A0') ? clean.Replace('\u00A0', ' ') : clean;
    }

    internal static string NormalizeKey(string? text)
        => QuestLookup.NormalizeKey(text);

    private static bool IsReservedOrEmpty(string value)
        => string.IsNullOrWhiteSpace(value)
           || value.StartsWith("_rsv_", StringComparison.OrdinalIgnoreCase);
}
