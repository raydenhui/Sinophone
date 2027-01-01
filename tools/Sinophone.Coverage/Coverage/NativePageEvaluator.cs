using System.Text;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Coverage;

/// <summary>Minimal raw EXD sheet reader so <see cref="NativePageEvaluator"/> is unit-testable offline.</summary>
internal interface INativeRawSheetReader
{
    IReadOnlyList<string> ListSheets();
    bool TryGetSchema(string sheet, out ExhSchema schema);
    Dictionary<uint, byte[][]>? ReadSheetStrings(string sheet);
}

internal sealed class RawPageSourceAdapter : INativeRawSheetReader
{
    private readonly NativeRawPageSource _source;

    public RawPageSourceAdapter(NativeRawPageSource source) => _source = source;

    public IReadOnlyList<string> ListSheets() => _source.ListSheets();
    public bool TryGetSchema(string sheet, out ExhSchema schema) => _source.TryGetSchema(sheet, out schema);
    public Dictionary<uint, byte[][]>? ReadSheetStrings(string sheet) => _source.ReadSheetStrings(sheet);
}

internal sealed record SchemaWarning(
    string Component,
    string Sheet,
    string Kind,
    string Detail);

internal sealed class NativePageSheetTally
{
    public int WritableSlots;
    public int ProtectedSlots;
    public int BilingualSlots;
    public int TotalRows;
    public int TotalCells;
    public int TranslatedCells;
    public int FallbackFilledCells;
    public int NoChineseCells;
}

internal sealed class NativePageComponentTally
{
    public int StaticSheets;
    public int DynamicSheets;
    public int ScriptSheets;
    public int MissingSheets;
    public int TotalRows;
    public int TotalCells;
    public int TranslatedCells;
    public int FallbackFilledCells;
    public int NoChineseCells;
    public int BilingualCells;
    public readonly Dictionary<string, NativePageSheetTally> BySheet = new(StringComparer.Ordinal);
    public readonly List<SchemaWarning> Warnings = [];
}

internal sealed record NativePageEvaluationResult(
    Dictionary<TranslationSurface, NativePageComponentTally> BySurface,
    IReadOnlyList<SchemaWarning> AllWarnings);

/// <summary>
/// Evaluates every <see cref="SurfaceDescriptor.SupportsPage"/> component against a raw EXD
/// archive, computing effective writable slots after <see cref="NativeProtection.Default"/> and
/// <see cref="SheetSlotGroup"/> rules, bilingual slots, translated vs fallback vs gap cell counts,
/// and schema/slot sanity (including CJK-vs-ASCII slot inversion detection).
/// </summary>
internal sealed class NativePageEvaluator
{
    private const int MinRowsForAsciiSlotCheck = 20;
    private const double MaxCjkRatioForSuspiciousSlot = 0.05;
    private const double MinAsciiIdentifierRatioForSuspiciousSlot = 0.75;
    private const double MinNeighborCjkRatio = 0.50;

    private readonly INativeRawSheetReader _primary;
    private readonly INativeRawSheetReader? _fallback;

    public NativePageEvaluator(INativeRawSheetReader primary, INativeRawSheetReader? fallback = null)
    {
        _primary = primary;
        _fallback = fallback;
    }

    public NativePageEvaluationResult Run()
    {
        var allSheets = _primary.ListSheets();
        var bySurface = new Dictionary<TranslationSurface, NativePageComponentTally>();
        var allWarnings = new List<SchemaWarning>();

        foreach (var descriptor in SurfaceRegistry.All)
        {
            if (!descriptor.SupportsPage || descriptor.PageComponent is not { } component)
                continue;

            var tally = new NativePageComponentTally();
            var config = SingleComponentPageConfig(descriptor.Surface);

            if (component == NativeComponent.Others)
            {
                EvaluateOthersComponent(allSheets, tally, allWarnings);
                bySurface[descriptor.Surface] = tally;
                continue;
            }

            var baseRules = NativeUiPolicy.EnabledRules(config);
            var expanded = NativeUiPolicy.ExpandDynamicSheets(config, baseRules, allSheets);
            var staticSheetSet = new HashSet<string>(baseRules.Select(static r => r.Sheet), StringComparer.Ordinal);

            foreach (var rule in expanded)
            {
                if (NativeSheetCatalog.IsScriptSheet(rule.Sheet))
                {
                    tally.ScriptSheets++;
                    continue;
                }

                if (staticSheetSet.Contains(rule.Sheet))
                    tally.StaticSheets++;
                else
                    tally.DynamicSheets++;

                EvaluateSheet(descriptor.Surface.ToString(), rule, tally, allWarnings);
            }

            bySurface[descriptor.Surface] = tally;
        }

        ValidateRawSheetSpecsAgainstSchemas(allWarnings);
        ValidateProtectionColumnsAgainstSchemas(allWarnings);

        return new NativePageEvaluationResult(bySurface, allWarnings);
    }

    private void EvaluateOthersComponent(
        IReadOnlyList<string> allSheets,
        NativePageComponentTally tally,
        List<SchemaWarning> allWarnings)
    {
        foreach (var sheet in allSheets)
        {
            if (NativeSheetCatalog.IsScriptSheet(sheet)
                || NativeUiPolicy.RuleFor(sheet) is not null
                || NativeUiPolicy.ClassifyDynamicSheet(sheet) is not null
                || NativeProtection.Default.IsBlockedSheet(sheet))
            {
                continue;
            }

            tally.DynamicSheets++;
            var rule = new NativeSheetRule(sheet, [NativeComponent.Others], false);
            EvaluateSheet(TranslationSurface.Others.ToString(), rule, tally, allWarnings);
        }
    }

    private void EvaluateSheet(
        string componentName,
        NativeSheetRule rule,
        NativePageComponentTally tally,
        List<SchemaWarning> allWarnings)
    {
        if (!_primary.TryGetSchema(rule.Sheet, out var schema))
        {
            tally.MissingSheets++;
            return;
        }

        var totalSlots = schema.StringColumns.Length;
        if (totalSlots == 0)
            return;

        ValidateRuleSlots(componentName, rule, schema, totalSlots, tally, allWarnings);

        var effectiveAllowed = NativeProtection.Default.AllowedStringSlotsFor(
            rule.Sheet,
            schema,
            rule.AllowedSlotSet());

        var writableSlots = effectiveAllowed is null
            ? Enumerable.Range(0, totalSlots).ToArray()
            : effectiveAllowed.Where(slot => slot >= 0 && slot < totalSlots).OrderBy(static s => s).ToArray();

        if (writableSlots.Length == 0)
        {
            AddWarning(
                tally,
                allWarnings,
                new SchemaWarning(
                    componentName,
                    rule.Sheet,
                    "ZeroWritableSlots",
                    "All string slots are blocked or protected by NativeProtection.Default."));
            return;
        }

        var bilingualSet = rule.Bilingual ? rule.BilingualSlotSet() : null;
        var effectiveBilingualSlots = bilingualSet is null
            ? 0
            : writableSlots.Count(slot => bilingualSet.Contains(slot));

        var primaryRows = _primary.ReadSheetStrings(rule.Sheet);
        if (primaryRows is null || primaryRows.Count == 0)
            return;

        var fallbackRows = _fallback?.ReadSheetStrings(rule.Sheet);
        var sheetTally = new NativePageSheetTally
        {
            WritableSlots = writableSlots.Length,
            ProtectedSlots = totalSlots - writableSlots.Length,
            BilingualSlots = effectiveBilingualSlots,
            TotalRows = primaryRows.Count,
        };

        var decodedRows = TallySheetRows(
            primaryRows,
            fallbackRows,
            totalSlots,
            writableSlots,
            bilingualSet,
            sheetTally,
            tally);

        if (totalSlots >= 2)
        {
            foreach (var warning in CheckSlotCjkInversion(componentName, rule.Sheet, writableSlots, decodedRows))
                AddWarning(tally, allWarnings, warning);
        }

        tally.TotalRows += sheetTally.TotalRows;
        tally.TotalCells += sheetTally.TotalCells;
        tally.TranslatedCells += sheetTally.TranslatedCells;
        tally.FallbackFilledCells += sheetTally.FallbackFilledCells;
        tally.NoChineseCells += sheetTally.NoChineseCells;
        tally.BySheet[rule.Sheet] = sheetTally;
    }

    private static void ValidateRuleSlots(
        string componentName,
        NativeSheetRule rule,
        ExhSchema schema,
        int totalSlots,
        NativePageComponentTally tally,
        List<SchemaWarning> allWarnings)
    {
        if (rule.AllowedStringSlots is { Length: > 0 } allowedRequested)
        {
            foreach (var slot in allowedRequested)
            {
                if (slot < 0 || slot >= totalSlots)
                {
                    AddWarning(
                        tally,
                        allWarnings,
                        new SchemaWarning(
                            componentName,
                            rule.Sheet,
                            "SlotOutOfRange",
                            $"AllowedStringSlots contains slot {slot}, but EXH has only {totalSlots} string slot(s)."));
                }
            }
        }

        if (rule.Bilingual && rule.BilingualStringSlots is { Length: > 0 } bilingualSlots)
        {
            foreach (var slot in bilingualSlots)
            {
                if (slot < 0 || slot >= totalSlots)
                {
                    AddWarning(
                        tally,
                        allWarnings,
                        new SchemaWarning(
                            componentName,
                            rule.Sheet,
                            "BilingualSlotOutOfRange",
                            $"BilingualStringSlots contains slot {slot}, but EXH has only {totalSlots} string slot(s)."));
                }
                else if (NativeProtection.Default.IsProtected(rule.Sheet, schema.StringColumns[slot].Index))
                {
                    AddWarning(
                        tally,
                        allWarnings,
                        new SchemaWarning(
                            componentName,
                            rule.Sheet,
                            "ProtectedBilingualSlot",
                            $"Bilingual slot {slot} (EXH col {schema.StringColumns[slot].Index}) is protected by NativeProtection.Default."));
                }
            }
        }
    }

    private static List<string[]> TallySheetRows(
        Dictionary<uint, byte[][]> primaryRows,
        Dictionary<uint, byte[][]>? fallbackRows,
        int totalSlots,
        int[] writableSlots,
        IReadOnlySet<int>? bilingualSet,
        NativePageSheetTally sheetTally,
        NativePageComponentTally tally)
    {
        var decodedRows = new List<string[]>(primaryRows.Count);

        foreach (var (rowId, rawCells) in primaryRows)
        {
            var decoded = new string[totalSlots];
            for (var s = 0; s < totalSlots && s < rawCells.Length; s++)
                decoded[s] = DecodePlainText(rawCells[s]);
            decodedRows.Add(decoded);

            byte[][]? fbCells = null;
            fallbackRows?.TryGetValue(rowId, out fbCells);

            foreach (var slot in writableSlots)
            {
                if (slot >= rawCells.Length)
                    continue;

                var text = decoded[slot];
                var hasPrimaryText = !string.IsNullOrWhiteSpace(text);
                if (ContainsHan(text))
                {
                    sheetTally.TotalCells++;
                    sheetTally.TranslatedCells++;
                    if (bilingualSet is not null && bilingualSet.Contains(slot))
                        tally.BilingualCells++;
                    continue;
                }

                var fbText = fbCells is not null && slot < fbCells.Length ? DecodePlainText(fbCells[slot]) : string.Empty;
                if (ContainsHan(fbText))
                {
                    sheetTally.TotalCells++;
                    sheetTally.TranslatedCells++;
                    sheetTally.FallbackFilledCells++;
                    if (bilingualSet is not null && bilingualSet.Contains(slot))
                        tally.BilingualCells++;
                    continue;
                }

                if (hasPrimaryText)
                {
                    sheetTally.TotalCells++;
                    sheetTally.NoChineseCells++;
                }
            }
        }

        return decodedRows;
    }

    private void ValidateRawSheetSpecsAgainstSchemas(List<SchemaWarning> allWarnings)
    {
        foreach (var spec in RawExdTranslationLoader.SheetSpecs)
        {
            if (!_primary.TryGetSchema(spec.SheetName, out var schema))
                continue;

            var totalSlots = schema.StringColumns.Length;
            foreach (var field in spec.Fields)
            {
                foreach (var slot in field.StringSlots)
                {
                    if (slot < 0 || slot >= totalSlots)
                    {
                        allWarnings.Add(new SchemaWarning(
                            "RawExdTranslationLoader",
                            spec.SheetName,
                            "SheetSpecSlotOutOfRange",
                            $"Field '{field.FieldName}' references slot {slot}, but EXH has {totalSlots} string slot(s)."));
                    }
                }
            }
        }
    }

    private void ValidateProtectionColumnsAgainstSchemas(List<SchemaWarning> allWarnings)
    {
        foreach (var (sheet, columnIndex) in NativeProtection.Default.EnumerateProtectedColumns())
        {
            if (!_primary.TryGetSchema(sheet, out var schema))
                continue;

            if (!schema.HasColumnIndex(columnIndex))
            {
                allWarnings.Add(new SchemaWarning(
                    "NativeProtection",
                    sheet,
                    "ProtectedColumnNotString",
                    $"Protected EXH column {columnIndex} is not a string column in EXH ({schema.StringColumns.Length} string slot(s), {schema.Columns.Length} total column(s))."));
            }
        }
    }

    /// <summary>
    /// Detects the PR #390 bug class (such as <c>ConfigKey</c> slot 0 internal ASCII <c>Label</c>
    /// vs slot 1 localized <c>Text</c>): flags any writable/mapped slot whose non-empty rows are
    /// overwhelmingly ASCII identifiers while a neighboring slot in the same sheet is localized CJK.
    /// </summary>
    internal static IReadOnlyList<SchemaWarning> CheckSlotCjkInversion(
        string componentName,
        string sheetName,
        IReadOnlyList<int> targetSlots,
        IReadOnlyList<string[]> decodedRows)
    {
        if (decodedRows.Count < MinRowsForAsciiSlotCheck || targetSlots.Count == 0)
            return [];

        var slotCount = decodedRows[0].Length;
        if (slotCount < 2)
            return [];

        var nonEmpty = new int[slotCount];
        var withHan = new int[slotCount];
        var asciiIdent = new int[slotCount];

        foreach (var row in decodedRows)
        {
            var len = Math.Min(slotCount, row.Length);
            for (var s = 0; s < len; s++)
            {
                var cell = row[s];
                if (string.IsNullOrWhiteSpace(cell))
                    continue;

                nonEmpty[s]++;
                if (ContainsHan(cell))
                    withHan[s]++;
                else if (IsAsciiIdentifier(cell))
                    asciiIdent[s]++;
            }
        }

        var bestCjkSlot = -1;
        var bestCjkRatio = 0.0;
        for (var s = 0; s < slotCount; s++)
        {
            if (nonEmpty[s] < MinRowsForAsciiSlotCheck)
                continue;

            var ratio = (double)withHan[s] / nonEmpty[s];
            if (ratio > bestCjkRatio)
            {
                bestCjkRatio = ratio;
                bestCjkSlot = s;
            }
        }

        if (bestCjkSlot < 0 || bestCjkRatio < MinNeighborCjkRatio)
            return [];

        var warnings = new List<SchemaWarning>();
        foreach (var slot in targetSlots)
        {
            if (slot < 0 || slot >= slotCount || slot == bestCjkSlot)
                continue;

            if (nonEmpty[slot] < MinRowsForAsciiSlotCheck)
                continue;

            var cjkRatio = (double)withHan[slot] / nonEmpty[slot];
            var asciiRatio = (double)asciiIdent[slot] / nonEmpty[slot];
            if (cjkRatio < MaxCjkRatioForSuspiciousSlot && asciiRatio >= MinAsciiIdentifierRatioForSuspiciousSlot)
            {
                warnings.Add(new SchemaWarning(
                    componentName,
                    sheetName,
                    "SuspiciousAsciiSlot",
                    $"Writable slot {slot} is {asciiRatio:P0} ASCII identifiers ({cjkRatio:P1} CJK across {nonEmpty[slot]} rows), while slot {bestCjkSlot} is {bestCjkRatio:P0} CJK."));
            }
        }

        return warnings;
    }

    internal static bool ContainsHan(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (NativeTextScript.IsHan(rune.Value))
                return true;
        }

        return false;
    }

    internal static bool IsAsciiIdentifier(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
            return false;

        var hasLetter = false;
        foreach (var ch in trimmed)
        {
            if (ch > 0x7F)
                return false;
            if (char.IsLetter(ch))
                hasLetter = true;
            else if (!(char.IsDigit(ch) || ch is '_' or '-' or '.' or '/' or ':' or ' '))
                return false;
        }

        return hasLetter;
    }

    internal static string DecodePlainText(byte[] rawBytes)
        => RawLookupHelpers.DecodeSeStringPlainText(rawBytes);

    private static Configuration SingleComponentPageConfig(TranslationSurface surface)
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            PageAllSheets = false,
            StoryPages = StoryPagePolicy.All,
            PageSensitiveSheets = true,
        };
        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;

        config.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
        if (SurfaceRegistry.For(surface).SupportsShowEnglish)
            config.SurfaceSettingsFor(surface).ShowEnglish = true;
        return config;
    }

    private static void AddWarning(
        NativePageComponentTally tally,
        List<SchemaWarning> allWarnings,
        SchemaWarning warning)
    {
        tally.Warnings.Add(warning);
        allWarnings.Add(warning);
    }
}
