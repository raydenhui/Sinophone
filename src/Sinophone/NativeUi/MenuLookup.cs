using System.Text;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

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

    public static MenuLookup Empty { get; } = new(EmptyOrdinalMap, EmptyIgnoreCaseMap, 0, 0);

    private readonly IReadOnlyDictionary<string, string> _labelByExactEnglish;
    private readonly IReadOnlyDictionary<string, string> _classJobByEnglish;

    private MenuLookup(
        IReadOnlyDictionary<string, string> labelByExactEnglish,
        IReadOnlyDictionary<string, string> classJobByEnglish,
        int addonLabelCount,
        int indexedSheetCount)
    {
        _labelByExactEnglish = labelByExactEnglish;
        _classJobByEnglish = classJobByEnglish;
        AddonLabelCount = addonLabelCount;
        IndexedSheetCount = indexedSheetCount;
    }

    public int TotalLabelCount => _labelByExactEnglish.Count + _classJobByEnglish.Count;
    public int AddonLabelCount { get; }
    public int IndexedSheetCount { get; }

    internal static string NormalizeKey(string? text)
        => WrappedTextNormalizer.NormalizeKey(text);

    /// <summary>
    /// Resolves a static English UI chrome label to Chinese. Uses exact case-sensitive matching for
    /// <c>Addon</c>/<c>ConfigKey</c>/<c>MainCommand</c>/<c>BaseParam</c>/<c>BeastTribe</c>, with a
    /// case-insensitive fallback for <c>ClassJob</c> (because English <c>ClassJob.Name</c> rows are
    /// lowercase such as <c>"paladin"</c> while the UI renders <c>"Paladin"</c>), and retries
    /// soft-hyphen wraps (<c>-\r</c> / <c>-\n</c>) when the primary normalized key misses.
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

    private bool TryResolveNormalizedKey(string key, out string chineseText)
    {
        if (key.Length > 1)
        {
            if (_labelByExactEnglish.TryGetValue(key, out var exact))
            {
                chineseText = exact;
                return true;
            }

            if (_classJobByEnglish.TryGetValue(key, out var job))
            {
                chineseText = job;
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
    {
        if (rawBytes.IsEmpty)
            return false;

        if (rawBytes.Contains((byte)0x02))
        {
            foreach (var payload in new ReadOnlySeStringSpan(rawBytes))
            {
                if (payload.Type != ReadOnlySePayloadType.Macro)
                    continue;

                if (!IsBenignFormattingMacro(payload.MacroCode))
                    return true;
            }
        }

        // Also guard against literal macro syntax (e.g. text-form macros in synthetic rows).
        if (rawBytes.IndexOf((byte)'<') >= 0)
        {
            var text = Encoding.UTF8.GetString(rawBytes);
            if (ContainsRuntimeMacroText(text))
                return true;
        }

        return false;
    }

    internal static bool ContainsRuntimeMacroText(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0)
            return false;

        return text.Contains("<Format(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<IntegerParameter(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<StringParameter(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<PlayerParameter(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<ObjectParameter(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<TopLevelParameter(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<If(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Switch(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Sheet(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<SheetSub(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Time(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Digit(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Num(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Value(", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBenignFormattingMacro(MacroCode code)
        => code is MacroCode.NewLine
            or MacroCode.SoftHyphen
            or MacroCode.Hyphen
            or MacroCode.NonBreakingSpace
            or MacroCode.Color
            or MacroCode.EdgeColor
            or MacroCode.ShadowColor
            or MacroCode.ColorType
            or MacroCode.EdgeColorType
            or MacroCode.Bold
            or MacroCode.Italic
            or MacroCode.Edge
            or MacroCode.Shadow;

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static MenuLookup BuildFromDataManager(
        IDataManager dataManager,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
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

        var mainCommands = ReadSingleCol<MainCommand>(dataManager, static r => r.Name.ExtractText());
        var mainCommandCategories = ReadSingleCol<MainCommandCategory>(dataManager, static r => r.Name.ExtractText());
        var configKeys = ReadSingleCol<ConfigKey>(dataManager, static r => r.Text.ExtractText());
        var classJobs = ReadTwoCol<ClassJob>(dataManager, static r => (r.Name.ExtractText(), r.NameFemale.ExtractText()));
        var baseParams = ReadSingleCol<BaseParam>(dataManager, static r => r.Name.ExtractText());
        var beastTribes = ReadThreeCol<BeastTribe>(
            dataManager,
            static r => (r.Name.ExtractText(), r.Plural.ExtractText(), r.NameRelation.ExtractText()));
        var logFilters = ReadSingleCol<LogFilter>(dataManager, static r => r.Name.ExtractText());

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
        var fallbackConversion = primaryVariant == ChineseVariant.Traditional
            ? ChineseConversion.SimplifiedToTraditional
            : ChineseConversion.TraditionalToSimplified;

        string? ResolveStaticCellText(string sheet, uint rowId, int colIndex, bool rejectRuntimeMacros)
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

            if (rejectRuntimeMacros && ContainsRuntimeMacro(converted))
                return null;

            var clean = ExtractCleanText(converted);
            if (IsReservedOrEmpty(clean) || NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(clean)))
                return null;

            return clean;
        }

        var exactMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var classJobMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var indexedSheets = new HashSet<string>(StringComparer.Ordinal);

        void TryAddExact(string sheetName, string? english, string? chinese)
        {
            if (string.IsNullOrWhiteSpace(english) || string.IsNullOrWhiteSpace(chinese))
                return;

            var key = NormalizeKey(english);
            if (key.Length <= 1 || IsPureNumericOrSymbol(key))
                return;

            if (exactMap.TryAdd(key, chinese))
                indexedSheets.Add(sheetName);
        }

        // Priority order: domain-specific character/config sheets first, generic static Addon last.

        // 1. BaseParam (slot 0 = Name)
        if (englishBaseParams is not null)
        {
            foreach (var (id, en) in englishBaseParams)
            {
                if (id == 0)
                    continue;

                var cn = ResolveStaticCellText("BaseParam", id, 0, rejectRuntimeMacros: true);
                TryAddExact("BaseParam", en, cn);
            }
        }

        // 2. ClassJob (slot 0 = Name, slot 2 = NameFemale; skip slot 1 Abbreviation)
        if (englishClassJobs is not null)
        {
            foreach (var (id, enName, enFemale) in englishClassJobs)
            {
                if (id == 0)
                    continue;

                var cnName = ResolveStaticCellText("ClassJob", id, 0, rejectRuntimeMacros: true);
                var cnFemale = ResolveStaticCellText("ClassJob", id, 2, rejectRuntimeMacros: true) ?? cnName;
                if (cnName is not null)
                {
                    var key = NormalizeKey(enName);
                    if (key.Length > 1 && classJobMap.TryAdd(key, cnName))
                        indexedSheets.Add("ClassJob");
                }

                if (cnFemale is not null)
                {
                    var femKey = NormalizeKey(enFemale);
                    if (femKey.Length > 1 && classJobMap.TryAdd(femKey, cnFemale))
                        indexedSheets.Add("ClassJob");
                }
            }
        }

        // 3. BeastTribe (slot 0 = Name, slot 1 = Plural, slot 2 = NameRelation)
        if (englishBeastTribes is not null)
        {
            foreach (var (id, enName, enPlural, enRelation) in englishBeastTribes)
            {
                if (id == 0)
                    continue;

                var cnName = ResolveStaticCellText("BeastTribe", id, 0, rejectRuntimeMacros: true);
                var cnPlural = ResolveStaticCellText("BeastTribe", id, 1, rejectRuntimeMacros: true) ?? cnName;
                var cnRelation = ResolveStaticCellText("BeastTribe", id, 2, rejectRuntimeMacros: true);
                TryAddExact("BeastTribe", enName, cnName);
                TryAddExact("BeastTribe", enPlural, cnPlural);
                TryAddExact("BeastTribe", enRelation, cnRelation);
            }
        }

        // 4. MainCommand (slot 0 = Name) & MainCommandCategory (slot 0 = Name)
        if (englishMainCommands is not null)
        {
            foreach (var (id, en) in englishMainCommands)
            {
                if (id == 0)
                    continue;

                var cn = ResolveStaticCellText("MainCommand", id, 0, rejectRuntimeMacros: true);
                TryAddExact("MainCommand", en, cn);
            }
        }

        if (englishMainCommandCategories is not null)
        {
            foreach (var (id, en) in englishMainCommandCategories)
            {
                if (id == 0)
                    continue;

                var cn = ResolveStaticCellText("MainCommandCategory", id, 0, rejectRuntimeMacros: true);
                TryAddExact("MainCommandCategory", en, cn);
            }
        }

        // 5. ConfigKey (slot 0 = internal ASCII Label [protected, skipped], slot 1 = display Text)
        if (englishConfigKeys is not null)
        {
            foreach (var (id, enText) in englishConfigKeys)
            {
                if (id == 0)
                    continue;

                var cnText = ResolveStaticCellText("ConfigKey", id, 1, rejectRuntimeMacros: true);
                TryAddExact("ConfigKey", enText, cnText);
            }
        }

        // 6. LogFilter (slot 0 = Name; skip slot 1 = Example) & LogKind (slot 0 = static Format)
        if (englishLogFilters is not null)
        {
            foreach (var (id, enName) in englishLogFilters)
            {
                if (id == 0 || ContainsRuntimeMacroText(enName))
                    continue;

                var cnName = ResolveStaticCellText("LogFilter", id, 0, rejectRuntimeMacros: true);
                TryAddExact("LogFilter", enName, cnName);
            }
        }

        if (englishLogKinds is not null)
        {
            foreach (var (id, enFormat) in englishLogKinds)
            {
                if (id == 0 || ContainsRuntimeMacroText(enFormat))
                    continue;

                var cnFormat = ResolveStaticCellText("LogKind", id, 0, rejectRuntimeMacros: true);
                TryAddExact("LogKind", enFormat, cnFormat);
            }
        }

        // 7. Addon (slot 0 = Text) — strictly static, non-parameterized rows only!
        var addonLabelCount = 0;
        if (englishAddons is not null)
        {
            foreach (var (id, enText, hasRuntimeMacro) in englishAddons)
            {
                if (id == 0 || hasRuntimeMacro || ContainsRuntimeMacroText(enText))
                    continue;

                var cn = ResolveStaticCellText("Addon", id, 0, rejectRuntimeMacros: true);
                if (cn is null)
                    continue;

                var key = NormalizeKey(enText);
                if (key.Length <= 1 || IsPureNumericOrSymbol(key))
                    continue;

                if (exactMap.TryAdd(key, cn))
                {
                    addonLabelCount++;
                    indexedSheets.Add("Addon");
                }
            }
        }

        return new MenuLookup(exactMap, classJobMap, addonLabelCount, indexedSheets.Count);
    }

    private static bool IsPureNumericOrSymbol(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsLetter(text[i]))
                return false;
        }

        return true;
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    private static List<(uint Id, string Text)> ReadSingleCol<T>(
        IDataManager dataManager,
        Func<T, string> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint, string)>(sheet.Count);
        foreach (var row in sheet)
        {
            var text = selector(row);
            if (!string.IsNullOrWhiteSpace(text))
                list.Add((row.RowId, text));
        }

        return list;
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    private static List<(uint Id, string Col0, string Col1)> ReadTwoCol<T>(
        IDataManager dataManager,
        Func<T, (string Col0, string Col1)> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint, string, string)>(sheet.Count);
        foreach (var row in sheet)
        {
            var (c0, c1) = selector(row);
            if (!string.IsNullOrWhiteSpace(c0) || !string.IsNullOrWhiteSpace(c1))
                list.Add((row.RowId, c0, c1));
        }

        return list;
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    private static List<(uint Id, string Col0, string Col1, string Col2)> ReadThreeCol<T>(
        IDataManager dataManager,
        Func<T, (string Col0, string Col1, string Col2)> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint, string, string, string)>(sheet.Count);
        foreach (var row in sheet)
        {
            var (c0, c1, c2) = selector(row);
            if (!string.IsNullOrWhiteSpace(c0) || !string.IsNullOrWhiteSpace(c1) || !string.IsNullOrWhiteSpace(c2))
                list.Add((row.RowId, c0, c1, c2));
        }

        return list;
    }

    private static string ExtractCleanText(byte[] convertedBytes)
    {
        if (convertedBytes.Length == 0)
            return string.Empty;

        var plain = Sinophone.Handlers.SeStringNodeText.DecodeSeStringPlainText(convertedBytes);
        return plain.Replace("\r\n", "\n", StringComparison.Ordinal)
                    .Replace('\r', '\n')
                    .Trim();
    }

    private static bool IsReservedOrEmpty(string value)
        => string.IsNullOrWhiteSpace(value)
           || value.StartsWith("_rsv_", StringComparison.OrdinalIgnoreCase);
}
