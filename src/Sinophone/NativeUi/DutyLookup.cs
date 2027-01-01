using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Lumina.Excel.Sheets;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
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
public sealed partial class DutyLookup
{
    /// <summary>
    /// Internal placeholder standing in for CN <c>ContentRoulette</c> <c>&lt;SetResetTime&gt;&lt;If(...)&gt;</c>
    /// daily reset-hour macros until substituted from the live English/client reset time.
    /// </summary>
    internal const string ResetHourPlaceholder = "{SINOPHONE_RESET_HOUR}";

    [GeneratedRegex(
        @"resets at\s+(?:(?<h12>1[0-2]|0?[1-9])(?::(?<min>[0-5]\d))?\s*(?<meridiem>[ap])\.m\.|(?<h24>[01]?\d|2[0-3]):(?<min>[0-5]\d))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EnResetTimeRegex();

    [GeneratedRegex(
        @"\bum\s+(?<h24>2[0-4]|[01]?\d)(?::(?<min>[0-5]\d))?\s*Uhr\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeResetTimeRegex();

    [GeneratedRegex(
        @"(?<!\p{L})à\s+(?<h24>2[0-4]|[01]?\d)(?:\s*h(?:\s*(?<min>[0-5]\d))?|:(?<min>[0-5]\d))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FrResetTimeRegex();

    [GeneratedRegex(
        @"(?<prefix>(?:地球時間|毎日|リセット)[^\r\n。]{0,20}?)(?<h24>2[0-4]|[01]?\d)(?:時(?:(?<min>[0-5]\d)分)?|:(?<min>[0-5]\d))",
        RegexOptions.CultureInvariant)]
    private static partial Regex JaResetTimeRegex();

    private static readonly IReadOnlyDictionary<uint, string> EmptyUintMap = new Dictionary<uint, string>();
    private static readonly IReadOnlyDictionary<uint, string[]> EmptyUintArrayMap = new Dictionary<uint, string[]>();
    private static readonly IReadOnlyDictionary<string, string> EmptyStringMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, uint> EmptyStringUintMap = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

    public static DutyLookup Empty { get; } = new(
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringUintMap,
        EmptyUintMap,
        EmptyUintArrayMap,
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
    private readonly IReadOnlyDictionary<uint, string[]> _dutyEnglishDescsById;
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
        IReadOnlyDictionary<uint, string[]> dutyEnglishDescsById,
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
        _dutyEnglishDescsById = dutyEnglishDescsById;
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
        => TryResolveDutyNameByEnglish(englishName, out chineseName, out conditionId, out _);

    internal bool TryResolveDutyNameByEnglish(
        string? englishName,
        out string chineseName,
        out uint conditionId,
        out string matchedEnglishKey)
    {
        if (TryGetByNormalizedKey(_dutyNameByEnglish, englishName, out chineseName, out matchedEnglishKey))
        {
            _dutyIdByEnglish.TryGetValue(matchedEnglishKey, out conditionId);
            return true;
        }

        chineseName = string.Empty;
        conditionId = 0;
        matchedEnglishKey = string.Empty;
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
        if (conditionId != 0
            && _dutyEnglishDescsById.TryGetValue(conditionId, out var variants)
            && variants.Length > 0)
        {
            englishDesc = variants[0];
            return true;
        }

        englishDesc = string.Empty;
        return false;
    }

    /// <summary>
    /// True when <paramref name="conditionId"/> has no recorded English description or when
    /// <paramref name="nodeText"/> matches any expanded English branch (e.g. gender <c>&lt;If&gt;</c>
    /// branches on rows 243 and 658) for <paramref name="conditionId"/>.
    /// </summary>
    public bool MatchesEnglishDutyDescriptionOrUnknown(uint conditionId, string? nodeText)
    {
        if (conditionId == 0
            || !_dutyEnglishDescsById.TryGetValue(conditionId, out var variants)
            || variants.Length == 0)
        {
            return true;
        }

        foreach (var variant in variants)
        {
            if (MatchesSelectedDescription(nodeText, variant))
                return true;
        }

        return false;
    }

    public bool TryResolveDutyDescriptionByEnglish(string? englishDesc, out string chineseDesc)
        => TryGetByNormalizedKey(_dutyDescByEnglish, englishDesc, out chineseDesc, out _);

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
        => TryResolveRouletteNameByEnglish(englishName, out chineseName, out rouletteId, out _);

    internal bool TryResolveRouletteNameByEnglish(
        string? englishName,
        out string chineseName,
        out uint rouletteId,
        out string matchedEnglishKey)
    {
        if (TryGetByNormalizedKey(_rouletteNameByEnglish, englishName, out chineseName, out matchedEnglishKey))
        {
            _rouletteIdByEnglish.TryGetValue(matchedEnglishKey, out rouletteId);
            return true;
        }

        chineseName = string.Empty;
        rouletteId = 0;
        matchedEnglishKey = string.Empty;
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
        var normalized = NormalizeDescriptionForMatch(englishDesc);
        if (normalized.Length == 0)
        {
            chineseDesc = string.Empty;
            return false;
        }

        if (_rouletteDescByEnglish.TryGetValue(normalized, out var found))
        {
            chineseDesc = ApplyRouletteResetHour(found, englishDesc);
            return true;
        }

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishDesc, out var softKey))
        {
            var normalizedSoft = StripResetTime(softKey);
            if (!string.Equals(normalizedSoft, normalized, StringComparison.Ordinal)
                && _rouletteDescByEnglish.TryGetValue(normalizedSoft, out found))
            {
                chineseDesc = ApplyRouletteResetHour(found, englishDesc);
                return true;
            }
        }

        chineseDesc = string.Empty;
        return false;
    }

    /// <summary>
    /// True when <paramref name="rouletteId"/> has no recorded English description or when
    /// <paramref name="nodeText"/> matches its normalized EXD description (ignoring runtime-evaluated
    /// daily reset times).
    /// </summary>
    public bool MatchesEnglishRouletteDescriptionOrUnknown(uint rouletteId, string? nodeText)
    {
        if (rouletteId == 0 || !_rouletteEnglishDescById.TryGetValue(rouletteId, out var expectedEn))
            return true;

        return MatchesExpectedDescription(nodeText, expectedEn);
    }

    public bool TryResolveContentsNoteNameByEnglish(string? englishName, out string chineseName)
        => TryGetByNormalizedKey(_contentsNoteNameByEnglish, englishName, out chineseName, out _);

    public bool TryResolveContentsNoteDescriptionByEnglish(string? englishDesc, out string chineseDesc)
        => TryGetByNormalizedKey(_contentsNoteDescByEnglish, englishDesc, out chineseDesc, out _);

    public bool TryResolveCategoryLabelByEnglish(string? englishLabel, out string chineseLabel)
        => TryGetByNormalizedKey(_categoryLabelByEnglish, englishLabel, out chineseLabel, out _);

    public bool TryResolveDeepDungeonNameByEnglish(string? englishName, out string chineseName)
        => TryResolveDeepDungeonNameByEnglish(englishName, out chineseName, out _);

    internal bool TryResolveDeepDungeonNameByEnglish(
        string? englishName,
        out string chineseName,
        out string matchedEnglishKey)
        => TryGetByNormalizedKey(_deepDungeonNameByEnglish, englishName, out chineseName, out matchedEnglishKey);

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
        => TryResolveDutyOrCategoryByEnglish(
            englishText,
            includeContentsNote,
            out chineseText,
            out supportsBilingual,
            out _);

    internal bool TryResolveDutyOrCategoryByEnglish(
        string? englishText,
        bool includeContentsNote,
        out string chineseText,
        out bool supportsBilingual,
        out string matchedEnglishKey)
    {
        if (TryResolveDutyNameByEnglish(englishText, out chineseText, out var dutyId, out matchedEnglishKey))
        {
            if (TryGetEnglishDutyName(dutyId, out var expectedDutyEn))
                matchedEnglishKey = NormalizeKey(expectedDutyEn);
            supportsBilingual = true;
            return true;
        }

        if (TryResolveRouletteNameByEnglish(englishText, out chineseText, out var rouletteId, out matchedEnglishKey))
        {
            if (TryGetEnglishRouletteName(rouletteId, out var expectedRouletteEn))
                matchedEnglishKey = NormalizeKey(expectedRouletteEn);
            supportsBilingual = true;
            return true;
        }

        if (TryResolveDeepDungeonNameByEnglish(englishText, out chineseText, out matchedEnglishKey))
        {
            supportsBilingual = true;
            return true;
        }

        if (includeContentsNote && TryResolveContentsNoteNameByEnglish(englishText, out chineseText))
        {
            matchedEnglishKey = string.Empty;
            supportsBilingual = false;
            return true;
        }

        if (TryResolveCategoryLabelByEnglish(englishText, out chineseText))
        {
            matchedEnglishKey = string.Empty;
            supportsBilingual = false;
            return true;
        }

        chineseText = string.Empty;
        supportsBilingual = false;
        matchedEnglishKey = string.Empty;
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

        // Expand <If(gnum4,her,his)> branches (rows 243 & 658) so both live gender forms match.
        var conditionDescs = ExcelSheetReader.ReadVariantTextList<ContentFinderConditionTransient>(
            dataManager,
            static r => r.Description);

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

        var contentTypes = ExcelSheetReader.ReadSingleCol<ContentType>(dataManager, static r => r.Name.ExtractText());
        var contentUICategories = ExcelSheetReader.ReadSingleCol<ContentUICategory>(dataManager, static r => r.Name.ExtractText());
        var deepDungeons = ExcelSheetReader.ReadSingleCol<DeepDungeon>(dataManager, static r => r.Name.ExtractText());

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

        string? ResolveRouletteDescText(string sheet, uint rowId, int colIndex)
        {
            if (!RawLookupHelpers.TryReadRawCellBytes(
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

            var clean = ExtractCleanRouletteDescription(converted);
            if (RawLookupHelpers.IsReservedOrEmpty(clean) || NativeTextScript.IsProbablyUntranslated(clean.AsSpan()))
                return null;

            return clean;
        }

        // ContentFinderCondition EXH string slots: 1 = Name, 2 = NameShort (slot 0 is ShortCode).
        var dutyNameById = new Dictionary<uint, string>();
        var dutyShortNameById = new Dictionary<uint, string>();
        var dutyEnglishNameById = new Dictionary<uint, string>();
        var dutyNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dutyIdByEnglish = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

        foreach (var rowId in RawLookupHelpers.EnumerateRowIds(primaryRawSheets, fallbackRawSheets, "ContentFinderCondition"))
        {
            var cnShort = ResolveCellText("ContentFinderCondition", rowId, 2);
            var cnName = ResolveCellText("ContentFinderCondition", rowId, 1) ?? cnShort;
            if (cnName is not null)
                dutyNameById[rowId] = cnName;

            if (cnShort is not null)
                dutyShortNameById[rowId] = cnShort;
        }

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
        var dutyEnglishDescListsById = new Dictionary<uint, List<string>>();
        var dutyDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rowId in RawLookupHelpers.EnumerateRowIds(primaryRawSheets, fallbackRawSheets, "ContentFinderConditionTransient"))
        {
            var cnDesc = ResolveCellText("ContentFinderConditionTransient", rowId, 0);
            if (cnDesc is not null)
                dutyDescById[rowId] = cnDesc;
        }

        if (englishConditionDescs is not null)
        {
            foreach (var (id, enDesc) in englishConditionDescs)
            {
                if (id == 0)
                    continue;

                var key = NormalizeKey(enDesc);
                if (key.Length == 0)
                    continue;

                if (!dutyEnglishDescListsById.TryGetValue(id, out var variants))
                {
                    variants = [];
                    dutyEnglishDescListsById[id] = variants;
                }

                if (!variants.Contains(key, StringComparer.OrdinalIgnoreCase))
                    variants.Add(key);

                if (dutyDescById.TryGetValue(id, out var cnDesc))
                    dutyDescByEnglish.TryAdd(key, cnDesc);
            }
        }

        var dutyEnglishDescsById = new Dictionary<uint, string[]>(dutyEnglishDescListsById.Count);
        foreach (var (id, list) in dutyEnglishDescListsById)
            dutyEnglishDescsById[id] = list.ToArray();

        // ContentRoulette: EXH string slots 0 = Name, 1 = Category, 2 = Unknown0, 3 = Description, 4 = DutyType.
        var rouletteNameById = new Dictionary<uint, string>();
        var rouletteEnglishNameById = new Dictionary<uint, string>();
        var rouletteNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rouletteIdByEnglish = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        var rouletteDescById = new Dictionary<uint, string>();
        var rouletteEnglishDescById = new Dictionary<uint, string>();
        var rouletteDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var categoryLabelByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rowId in RawLookupHelpers.EnumerateRowIds(primaryRawSheets, fallbackRawSheets, "ContentRoulette"))
        {
            var cnName = ResolveCellText("ContentRoulette", rowId, 0);
            if (cnName is not null)
                rouletteNameById[rowId] = cnName;

            var cnDesc = ResolveRouletteDescText("ContentRoulette", rowId, 3);
            if (cnDesc is not null)
                rouletteDescById[rowId] = cnDesc;
        }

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
                    var descKey = NormalizeDescriptionForMatch(enDesc);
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
            dutyEnglishDescsById,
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

    /// <summary>
    /// Checks whether a visible Duty Finder / <c>JournalDetail</c> text node holds the currently
    /// selected duty's description reported by <c>AgentContentsFinder.InterfaceSub.Description</c>
    /// or <c>AgentRaidFinder.InterfaceSub.Description</c>, avoiding hardcoded ULD node IDs.
    /// </summary>
    internal static bool MatchesSelectedDescription(string? nodeText, string? agentDescription)
    {
        var normalizedNode = NormalizeKey(nodeText);
        var normalizedAgent = NormalizeKey(agentDescription);
        if (normalizedNode.Length == 0 || normalizedAgent.Length == 0)
            return false;

        if (string.Equals(normalizedNode, normalizedAgent, StringComparison.OrdinalIgnoreCase))
            return true;

        return WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(nodeText, normalizedNode, out var softHyphenNode)
               && string.Equals(softHyphenNode, normalizedAgent, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Normalizes a duty or roulette description for EXD lookup matching by collapsing wraps and
    /// stripping runtime-evaluated daily reset times across EN/DE/FR/JA client descriptions
    /// so live <c>ContentRoulette</c> nodes match macro-stripped EXD rows.
    /// </summary>
    internal static string NormalizeDescriptionForMatch(string? text)
    {
        var normalized = NormalizeKey(text);
        return normalized.Length == 0 ? string.Empty : StripResetTime(normalized);
    }

    /// <summary>
    /// Checks whether a live description node matches an EXD description, tolerating both
    /// soft-hyphen wraps and runtime-evaluated <c>ContentRoulette</c> daily reset times.
    /// </summary>
    internal static bool MatchesExpectedDescription(string? nodeText, string? expectedExdDescription)
    {
        var normalizedExpected = NormalizeDescriptionForMatch(expectedExdDescription);
        if (normalizedExpected.Length == 0)
            return false;

        var normalizedNode = NormalizeDescriptionForMatch(nodeText);
        if (normalizedNode.Length == 0)
            return false;

        if (string.Equals(normalizedNode, normalizedExpected, StringComparison.OrdinalIgnoreCase))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(nodeText, out var softNode))
            return string.Equals(StripResetTime(softNode), normalizedExpected, StringComparison.OrdinalIgnoreCase);

        return false;
    }

    /// <summary>
    /// Extracts the 24-hour daily reset hour (0..23) from a live <c>ContentRoulette</c>
    /// description in EN, DE, FR, or JA (mapping <c>24</c> midnight to <c>0</c>).
    /// </summary>
    internal static bool TryExtractResetHour24(string? clientText, out int hour24)
        => TryExtractResetTime24(clientText, out hour24, out _);

    /// <summary>
    /// Extracts the 24-hour daily reset time (<paramref name="hour24"/> 0..23,
    /// <paramref name="minute"/> 0..59) from a live <c>ContentRoulette</c> description in EN, DE,
    /// FR, or JA (mapping <c>24</c> midnight to <c>0</c>).
    /// </summary>
    internal static bool TryExtractResetTime24(string? clientText, out int hour24, out int minute)
    {
        hour24 = 0;
        minute = 0;
        if (string.IsNullOrWhiteSpace(clientText))
            return false;

        var normalized = NormalizeKey(clientText);
        if (normalized.Contains("resets at", StringComparison.OrdinalIgnoreCase))
        {
            var match = EnResetTimeRegex().Match(normalized);
            if (match.Success)
            {
                var h12Group = match.Groups["h12"];
                if (h12Group.Success
                    && int.TryParse(h12Group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var h12))
                {
                    var isPm = match.Groups["meridiem"].ValueSpan[0] is 'p' or 'P';
                    hour24 = isPm
                        ? (h12 == 12 ? 12 : h12 + 12)
                        : (h12 == 12 ? 0 : h12);
                    minute = ParseOptionalMinute(match.Groups["min"]);
                    return true;
                }

                if (TryParseHour24(match.Groups["h24"], out hour24))
                {
                    minute = ParseOptionalMinute(match.Groups["min"]);
                    return true;
                }
            }
        }

        if (normalized.Contains("um ", StringComparison.OrdinalIgnoreCase)
            && normalized.Contains("Uhr", StringComparison.OrdinalIgnoreCase))
        {
            var match = DeResetTimeRegex().Match(normalized);
            if (match.Success && TryParseHour24(match.Groups["h24"], out hour24))
            {
                minute = ParseOptionalMinute(match.Groups["min"]);
                return true;
            }
        }

        if ((normalized.Contains("à ", StringComparison.OrdinalIgnoreCase))
            && (normalized.Contains('h') || normalized.Contains('H') || normalized.Contains(':')))
        {
            var match = FrResetTimeRegex().Match(normalized);
            if (match.Success && TryParseHour24(match.Groups["h24"], out hour24))
            {
                minute = ParseOptionalMinute(match.Groups["min"]);
                return true;
            }
        }

        if (HasJapaneseResetHint(normalized))
        {
            var match = JaResetTimeRegex().Match(normalized);
            if (match.Success && TryParseHour24(match.Groups["h24"], out hour24))
            {
                minute = ParseOptionalMinute(match.Groups["min"]);
                return true;
            }
        }

        return false;
    }

    internal static bool TryExtractResetTime24(string? clientText, out string formattedTime24)
    {
        if (TryExtractResetTime24(clientText, out var hour24, out var minute))
        {
            formattedTime24 = minute > 0
                ? $"{hour24}:{minute:D2}"
                : hour24.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        formattedTime24 = string.Empty;
        return false;
    }

    /// <summary>
    /// Substitutes <see cref="ResetHourPlaceholder"/> in CN <c>ContentRoulette</c> descriptions
    /// using the 24-hour reset time read from the live client description (or local equivalent of
    /// FFXIV's 15:00 UTC daily reset when unavailable) so the placeholder never leaks to the UI.
    /// </summary>
    internal static string ApplyRouletteResetHour(
        string chineseDesc,
        string? liveClientDesc,
        int? fallbackHour24 = null)
    {
        if (string.IsNullOrEmpty(chineseDesc)
            || !chineseDesc.Contains(ResetHourPlaceholder, StringComparison.Ordinal))
        {
            return chineseDesc;
        }

        if (!TryExtractResetTime24(liveClientDesc, out var hour24, out var minute))
        {
            if (fallbackHour24.HasValue)
            {
                hour24 = fallbackHour24.Value;
                minute = 0;
            }
            else
            {
                var localReset = new DateTimeOffset(DateTime.UtcNow.Date.AddHours(15), TimeSpan.Zero).ToLocalTime();
                hour24 = localReset.Hour;
                minute = localReset.Minute;
            }
        }

        if (minute == 0)
        {
            return chineseDesc.Replace(
                ResetHourPlaceholder,
                hour24.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal);
        }

        var timeStr = $"{hour24}:{minute:D2}";
        return chineseDesc
            .Replace(ResetHourPlaceholder + "点", timeStr, StringComparison.Ordinal)
            .Replace(ResetHourPlaceholder + "點", timeStr, StringComparison.Ordinal)
            .Replace(ResetHourPlaceholder, timeStr, StringComparison.Ordinal);
    }

    private static string StripResetTime(string normalized)
    {
        if (normalized.Contains("resets at", StringComparison.OrdinalIgnoreCase))
            normalized = EnResetTimeRegex().Replace(normalized, "resets at");

        if (normalized.Contains("um ", StringComparison.OrdinalIgnoreCase)
            && normalized.Contains("Uhr", StringComparison.OrdinalIgnoreCase))
        {
            normalized = DeResetTimeRegex().Replace(normalized, "um Uhr");
        }

        if (normalized.Contains("à ", StringComparison.OrdinalIgnoreCase)
            && (normalized.Contains('h') || normalized.Contains('H') || normalized.Contains(':')))
        {
            normalized = FrResetTimeRegex().Replace(normalized, "à h");
        }

        if (HasJapaneseResetHint(normalized))
            normalized = JaResetTimeRegex().Replace(normalized, "${prefix}時");

        return normalized;
    }

    private static bool HasJapaneseResetHint(string text)
        => text.Contains("地球時間", StringComparison.Ordinal)
           || text.Contains("毎日", StringComparison.Ordinal)
           || text.Contains("リセット", StringComparison.Ordinal);

    private static bool TryParseHour24(Group group, out int hour24)
    {
        if (group.Success
            && int.TryParse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            && parsed is >= 0 and <= 24)
        {
            hour24 = parsed == 24 ? 0 : parsed;
            return true;
        }

        hour24 = 0;
        return false;
    }

    private static int ParseOptionalMinute(Group group)
        => group.Success
           && int.TryParse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
           && parsed is >= 0 and <= 59
            ? parsed
            : 0;

    internal static string ExtractCleanText(ReadOnlySpan<byte> seStringBytes)
        => RawLookupHelpers.DecodeDisplayText(seStringBytes);

    /// <summary>
    /// Converts raw <c>ContentRoulette</c> description bytes to clean text while preserving CN
    /// <c>&lt;SetResetTime&gt;&lt;If(t_hour,...)&gt;</c> macros as <see cref="ResetHourPlaceholder"/>
    /// instead of stripping or hardcoding them to hour 1.
    /// </summary>
    internal static string ExtractCleanRouletteDescription(ReadOnlySpan<byte> seStringBytes)
    {
        if (!seStringBytes.Contains((byte)0x02))
            return ExtractCleanText(seStringBytes);

        var span = new ReadOnlySeStringSpan(seStringBytes);
        var hasSetResetTime = false;
        foreach (var payload in span)
        {
            if (payload.Type == ReadOnlySePayloadType.Macro && payload.MacroCode == MacroCode.SetResetTime)
            {
                hasSetResetTime = true;
                break;
            }
        }

        if (!hasSetResetTime)
            return ExtractCleanText(seStringBytes);

        var builder = new StringBuilder(seStringBytes.Length);
        var pendingResetTime = false;
        foreach (var payload in span)
        {
            if (payload.Type == ReadOnlySePayloadType.Text)
            {
                if (pendingResetTime)
                {
                    builder.Append(ResetHourPlaceholder);
                    pendingResetTime = false;
                }

                builder.Append(Encoding.UTF8.GetString(payload.Body));
                continue;
            }

            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            if (payload.MacroCode == MacroCode.SetResetTime)
            {
                pendingResetTime = true;
                continue;
            }

            if (pendingResetTime && payload.MacroCode is MacroCode.If or MacroCode.Switch)
            {
                builder.Append(ResetHourPlaceholder);
                pendingResetTime = false;
                continue;
            }

            switch (payload.MacroCode)
            {
                case MacroCode.NewLine:
                    builder.Append('\n');
                    break;
                case MacroCode.Hyphen:
                    builder.Append('-');
                    break;
                case MacroCode.NonBreakingSpace:
                    builder.Append(' ');
                    break;
                case MacroCode.Ruby:
                    if (payload.TryGetExpression(out var baseText, out _)
                        && baseText.TryGetString(out var baseSpan))
                    {
                        builder.Append(SeStringTextConverter.ToStoreText(baseSpan.Data));
                    }
                    break;
            }
        }

        if (pendingResetTime)
            builder.Append(ResetHourPlaceholder);

        var clean = MacroNormalizer.CleanForDisplay(builder.ToString()).Trim();
        return clean.Contains('\u00A0') ? clean.Replace('\u00A0', ' ') : clean;
    }

    internal static string NormalizeKey(string? text)
        => WrappedTextNormalizer.NormalizeKey(text);

    private static bool TryGetByNormalizedKey(
        IReadOnlyDictionary<string, string> map,
        string? rawText,
        out string value,
        out string matchedKey)
        => WrappedTextNormalizer.TryLookup(map, rawText, out value, out matchedKey);
}
