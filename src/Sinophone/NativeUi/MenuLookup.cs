using Lumina.Excel.Sheets;
using Sinophone.Data;

namespace Sinophone.NativeUi;

/// <summary>
/// Dynamic lookup tables for compatible-native (<c>InGameText</c>) rendering of selective safe
/// static <c>Menus</c> chrome across character, config, keybind, HUD layout, main menu, and
/// currency windows.
/// </summary>
/// <remarks>
/// Reads static UI label sheets (<c>Addon</c>, <c>MainCommand</c>, <c>MainCommandCategory</c>,
/// <c>ConfigKey</c>, <c>ClassJob</c>, <c>BaseParam</c>, <c>BeastTribe</c>, <c>LogFilter</c>, and
/// <c>LogKind</c>) dynamically from installed raw SqPack archives with zero hardcoded row IDs.
/// Rows that contain runtime parameter or conditional macros (<c>&lt;Format&gt;</c>,
/// <c>&lt;IntegerParameter&gt;</c>, <c>&lt;StringParameter&gt;</c>, <c>&lt;If&gt;</c>,
/// <c>&lt;Switch&gt;</c>, etc.) are excluded so only exact static labels are indexed.
/// </remarks>
public sealed class MenuLookup
{
    /// <summary>All static menu/character/config chrome sheets indexed dynamically from raw SqPack.</summary>
    public static readonly IReadOnlyList<string> MenuSheetNames =
    [
        "Addon",
        "MainCommand",
        "MainCommandCategory",
        "ConfigKey",
        "ClassJob",
        "BaseParam",
        "BeastTribe",
        "LogFilter",
        "LogKind",
    ];

    private static readonly IReadOnlyDictionary<string, string> EmptyOrdinalMap =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly IReadOnlyDictionary<string, string> EmptyIgnoreCaseMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static MenuLookup Empty { get; } = new(EmptyOrdinalMap, EmptyIgnoreCaseMap, EmptyOrdinalMap, 0, 0);

    private readonly IReadOnlyDictionary<string, string> _domainExactByEnglish;
    private readonly IReadOnlyDictionary<string, string> _domainCaseInsensitiveByEnglish;
    private readonly IReadOnlyDictionary<string, string> _addonByEnglish;

    private MenuLookup(
        IReadOnlyDictionary<string, string> domainExactByEnglish,
        IReadOnlyDictionary<string, string> domainCaseInsensitiveByEnglish,
        IReadOnlyDictionary<string, string> addonByEnglish,
        int addonLabelCount,
        int indexedSheetCount)
    {
        _domainExactByEnglish = domainExactByEnglish;
        _domainCaseInsensitiveByEnglish = domainCaseInsensitiveByEnglish;
        _addonByEnglish = addonByEnglish;
        AddonLabelCount = addonLabelCount;
        IndexedSheetCount = indexedSheetCount;
    }

    public int TotalLabelCount =>
        _domainExactByEnglish.Count + _domainCaseInsensitiveByEnglish.Count + _addonByEnglish.Count;
    public int AddonLabelCount { get; }
    public int IndexedSheetCount { get; }

    internal static string NormalizeKey(string? text)
        => WrappedTextNormalizer.NormalizeKey(text);

    /// <summary>
    /// Resolves a static English UI chrome label to Chinese. Domain sheets win over generic
    /// <c>Addon</c> strings: exact case-sensitive domain sheets (<c>BaseParam</c>,
    /// <c>MainCommand</c>, <c>MainCommandCategory</c>, <c>ConfigKey</c>, <c>LogFilter</c>,
    /// <c>LogKind</c>) are checked first, then case-insensitive domain sheets (<c>ClassJob</c> and
    /// <c>BeastTribe</c>, because English EXD stores some entries in lowercase such as
    /// <c>"paladin"</c>, <c>"sylphs"</c>, <c>"kobolds"</c>, <c>"moogles"</c>, <c>"pixies"</c>, and
    /// <c>"dwarves"</c> while the UI capitalizes them), then exact case-sensitive <c>Addon</c>
    /// labels. Retries soft-hyphen wraps (<c>-\r</c> / <c>-\n</c>) when the primary normalized key
    /// misses.
    /// </summary>
    public bool TryResolveMenuLabel(string? englishText, out string chineseText)
    {
        var key = NormalizeKey(englishText);
        if (TryResolveNormalizedKey(key, out chineseText))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishText, key, out var fallbackKey)
            && TryResolveNormalizedKey(fallbackKey, out chineseText))
        {
            return true;
        }

        chineseText = string.Empty;
        return false;
    }

    /// <summary>
    /// Resolves an exact case-sensitive static <c>Addon</c> UI chrome label without consulting
    /// domain sheets (<c>ClassJob</c>, <c>BeastTribe</c>, <c>BaseParam</c>, etc.).
    /// </summary>
    public bool TryResolveAddonLabel(string? englishText, out string chineseText)
    {
        var key = NormalizeKey(englishText);
        if (key.Length > 1 && _addonByEnglish.TryGetValue(key, out chineseText!))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishText, key, out var fallbackKey)
            && fallbackKey.Length > 1
            && _addonByEnglish.TryGetValue(fallbackKey, out chineseText!))
        {
            return true;
        }

        chineseText = string.Empty;
        return false;
    }

    private bool TryResolveNormalizedKey(string key, out string chineseText)
    {
        if (key.Length > 1)
        {
            if (_domainExactByEnglish.TryGetValue(key, out var exact))
            {
                chineseText = exact;
                return true;
            }

            if (_domainCaseInsensitiveByEnglish.TryGetValue(key, out var domain))
            {
                chineseText = domain;
                return true;
            }

            if (_addonByEnglish.TryGetValue(key, out var addon))
            {
                chineseText = addon;
                return true;
            }
        }

        chineseText = string.Empty;
        return false;
    }

    /// <summary>
    /// True when raw SeString bytes contain any runtime parameter, conditional, sheet, or format
    /// macro (such as <c>IntegerParameter</c>, <c>StringParameter</c>, <c>Format</c>, <c>If</c>,
    /// or <c>Switch</c>), as opposed to purely static text and benign formatting tags.
    /// </summary>
    internal static bool ContainsRuntimeMacro(ReadOnlySpan<byte> rawBytes)
        => RawLookupHelpers.ContainsRuntimeMacro(rawBytes, allowNewLine: true);

    internal static bool ContainsRuntimeMacroText(string? text)
        => RawLookupHelpers.ContainsRuntimeMacroText(text);

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static MenuLookup BuildFromDataManager(
        IDataManager dataManager,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyList<(uint Id, string Name)>? preReadMainCommands = null)
    {
        var addons = new List<(uint Id, string Text, bool HasRuntimeMacro)>();
        var addonSheet = dataManager.GetExcelSheet<Addon>();
        if (addonSheet is not null)
        {
            foreach (var row in addonSheet)
            {
                var rawSpan = row.Text.AsSpan();
                if (rawSpan.IsEmpty)
                    continue;

                var hasMacro = ContainsRuntimeMacro(rawSpan);
                var plain = hasMacro ? string.Empty : row.Text.ExtractText();
                if (!hasMacro && !string.IsNullOrWhiteSpace(plain))
                    addons.Add((row.RowId, plain, false));
                else if (hasMacro)
                    addons.Add((row.RowId, string.Empty, true));
            }
        }

        var mainCommands = preReadMainCommands ?? ExcelSheetReader.ReadSingleCol<MainCommand>(dataManager, static r => r.Name.ExtractText());
        var mainCommandCategories = ExcelSheetReader.ReadSingleCol<MainCommandCategory>(dataManager, static r => r.Name.ExtractText());
        var configKeys = ExcelSheetReader.ReadSingleCol<ConfigKey>(dataManager, static r => r.Text.ExtractText());
        var classJobs = ExcelSheetReader.ReadTwoCol<ClassJob>(dataManager, static r => (r.Name.ExtractText(), r.NameFemale.ExtractText()));
        var baseParams = ExcelSheetReader.ReadSingleCol<BaseParam>(dataManager, static r => r.Name.ExtractText());
        var beastTribes = ExcelSheetReader.ReadThreeCol<BeastTribe>(
            dataManager,
            static r => (r.Name.ExtractText(), r.Plural.ExtractText(), r.NameRelation.ExtractText()));
        var logFilters = ExcelSheetReader.ReadSingleCol<LogFilter>(dataManager, static r => r.Name.ExtractText());

        var logKinds = new List<(uint Id, string Format)>();
        var logKindSheet = dataManager.GetExcelSheet<LogKind>();
        if (logKindSheet is not null)
        {
            foreach (var row in logKindSheet)
            {
                var rawSpan = row.Format.AsSpan();
                if (rawSpan.IsEmpty || ContainsRuntimeMacro(rawSpan))
                    continue;

                var plain = row.Format.ExtractText();
                if (!string.IsNullOrWhiteSpace(plain))
                    logKinds.Add((row.RowId, plain));
            }
        }

        return Build(
            primaryVariant,
            conversion,
            primaryRawSheets,
            fallbackRawSheets,
            englishAddons: addons,
            englishMainCommands: mainCommands,
            englishMainCommandCategories: mainCommandCategories,
            englishConfigKeys: configKeys,
            englishClassJobs: classJobs,
            englishBaseParams: baseParams,
            englishBeastTribes: beastTribes,
            englishLogFilters: logFilters,
            englishLogKinds: logKinds);
    }

    public static MenuLookup Build(
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets = null,
        IReadOnlyList<(uint Id, string Text, bool HasRuntimeMacro)>? englishAddons = null,
        IReadOnlyList<(uint Id, string Name)>? englishMainCommands = null,
        IReadOnlyList<(uint Id, string Name)>? englishMainCommandCategories = null,
        IReadOnlyList<(uint Id, string Text)>? englishConfigKeys = null,
        IReadOnlyList<(uint Id, string Name, string NameFemale)>? englishClassJobs = null,
        IReadOnlyList<(uint Id, string Name)>? englishBaseParams = null,
        IReadOnlyList<(uint Id, string Name, string Plural, string NameRelation)>? englishBeastTribes = null,
        IReadOnlyList<(uint Id, string Name)>? englishLogFilters = null,
        IReadOnlyList<(uint Id, string Format)>? englishLogKinds = null)
    {
        var fallbackConversion = TextLanguageHelpers.FallbackConversionFor(primaryVariant);

        string? ResolveStaticCellText(string sheet, uint rowId, int colIndex)
            => RawLookupHelpers.TryResolvePlainCell(
                primaryRawSheets,
                fallbackRawSheets,
                sheet,
                rowId,
                colIndex,
                fallbackConversion,
                conversion,
                rejectRuntimeMacros: true);

        var domainExactMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var domainCaseInsensitiveMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var addonMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var indexedSheets = new HashSet<string>(StringComparer.Ordinal);

        void TryAddExact(string sheetName, string? english, string? chinese)
        {
            if (string.IsNullOrWhiteSpace(english) || string.IsNullOrWhiteSpace(chinese))
                return;

            var key = NormalizeKey(english);
            if (key.Length <= 1 || RawLookupHelpers.IsPureNumericOrSymbol(key))
                return;

            if (domainExactMap.TryAdd(key, chinese))
                indexedSheets.Add(sheetName);
        }

        void TryAddCaseInsensitive(string sheetName, string? english, string? chinese)
        {
            if (string.IsNullOrWhiteSpace(english) || string.IsNullOrWhiteSpace(chinese))
                return;

            var key = NormalizeKey(english);
            if (key.Length <= 1 || RawLookupHelpers.IsPureNumericOrSymbol(key))
                return;

            if (domainCaseInsensitiveMap.TryAdd(key, chinese))
                indexedSheets.Add(sheetName);
        }

        void IndexSingleColumnSheet(string sheetName, IReadOnlyList<(uint Id, string Text)>? rows, int colIndex, bool filterMacros = false)
        {
            if (rows is null)
                return;

            foreach (var (id, en) in rows)
            {
                if (id == 0 || (filterMacros && ContainsRuntimeMacroText(en)))
                    continue;

                TryAddExact(sheetName, en, ResolveStaticCellText(sheetName, id, colIndex));
            }
        }

        // Priority order: domain-specific character/config sheets first, generic static Addon last.
        IndexSingleColumnSheet("BaseParam", englishBaseParams, 0);

        // ClassJob skips slot 1 (Abbreviation).
        if (englishClassJobs is not null)
        {
            foreach (var (id, enName, enFemale) in englishClassJobs)
            {
                if (id == 0)
                    continue;

                var cnName = ResolveStaticCellText("ClassJob", id, 0);
                var cnFemale = ResolveStaticCellText("ClassJob", id, 2) ?? cnName;
                TryAddCaseInsensitive("ClassJob", enName, cnName);
                TryAddCaseInsensitive("ClassJob", enFemale, cnFemale);
            }
        }

        if (englishBeastTribes is not null)
        {
            foreach (var (id, enName, enPlural, enRelation) in englishBeastTribes)
            {
                if (id == 0)
                    continue;

                var cnName = ResolveStaticCellText("BeastTribe", id, 0);
                var cnPlural = ResolveStaticCellText("BeastTribe", id, 1) ?? cnName;
                var cnRelation = ResolveStaticCellText("BeastTribe", id, 2);
                TryAddCaseInsensitive("BeastTribe", enName, cnName);
                TryAddCaseInsensitive("BeastTribe", enPlural, cnPlural);
                TryAddCaseInsensitive("BeastTribe", enRelation, cnRelation);
            }
        }

        IndexSingleColumnSheet("MainCommand", englishMainCommands, 0);
        IndexSingleColumnSheet("MainCommandCategory", englishMainCommandCategories, 0);
        // ConfigKey slot 0 is the protected internal ASCII label; display text is slot 1.
        IndexSingleColumnSheet("ConfigKey", englishConfigKeys, 1);
        IndexSingleColumnSheet("LogFilter", englishLogFilters, 0, filterMacros: true);
        IndexSingleColumnSheet("LogKind", englishLogKinds, 0, filterMacros: true);

        // Strictly static, non-parameterized Addon rows only; never shadows domain sheets.
        var addonLabelCount = 0;
        if (englishAddons is not null)
        {
            foreach (var (id, enText, hasRuntimeMacro) in englishAddons)
            {
                if (id == 0 || hasRuntimeMacro || ContainsRuntimeMacroText(enText))
                    continue;

                var cn = ResolveStaticCellText("Addon", id, 0);
                if (cn is null)
                    continue;

                var key = NormalizeKey(enText);
                if (key.Length <= 1 || RawLookupHelpers.IsPureNumericOrSymbol(key))
                    continue;

                if (domainExactMap.ContainsKey(key) || domainCaseInsensitiveMap.ContainsKey(key))
                    continue;

                if (addonMap.TryAdd(key, cn))
                {
                    addonLabelCount++;
                    indexedSheets.Add("Addon");
                }
            }
        }

        return new MenuLookup(
            domainExactMap,
            domainCaseInsensitiveMap,
            addonMap,
            addonLabelCount,
            indexedSheets.Count);
    }
}
