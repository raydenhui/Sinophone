using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Dynamic lookup tables for compatible-native (<c>InGameText</c>) rendering of
/// <c>CodexAndNotes</c> across The Unending Codex (<c>AkatsukiNote</c>), Wondrous Tails
/// (<c>WeeklyBingo</c>), Bozja Field Record (<c>MYCWarResultNotebook</c>), Variant Dungeon Survey
/// Record (<c>VVDNotebook</c>), Occult Crescent Field Notes (<c>MKDLoreBook</c>), New Game+
/// (<c>QuestRedo</c>), and Trials of the Braves (<c>RelicNoteBook</c>).
/// </summary>
/// <remarks>
/// Reads all localized codex and note EXD sheets dynamically from installed raw SqPack archives
/// with zero hardcoded row IDs, supporting OpenCC conversion, primary-to-fallback variant filling,
/// conditional branch expansion, and unique ellipsis-prefix matching for truncated list titles.
/// </remarks>
public sealed class CodexLookup
{
    internal const int MinEllipsisPrefixLength = 8;
    internal const int MaxTitleKeyLength = 80;
    internal const int MaxTitleChineseLength = 60;

    /// <summary>All localized Codex &amp; Notes raw EXD sheets indexed dynamically from SqPack.</summary>
    public static readonly IReadOnlyList<string> CodexSheetNames =
    [
        "AkatsukiNoteString",
        "MYCWarResultNotebook",
        "VVDNotebookContents",
        "VVDNotebookSeries",
        "VVDVoteRouteLabel",
        "MKDLore",
        "WeeklyBingoText",
        "QuestRedoChapterUI",
        "QuestRedoChapterUICategory",
        "QuestRedoChapterUITab",
        "RelicNoteCategory",
    ];

    private static readonly IReadOnlyDictionary<string, string> EmptyIgnoreCaseMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static CodexLookup Empty { get; } = new(EmptyIgnoreCaseMap, []);

    private readonly IReadOnlyDictionary<string, string> _textByEnglish;
    private readonly (string NormalizedEnglish, string Chinese)[] _titleEntries;

    private CodexLookup(
        IReadOnlyDictionary<string, string> textByEnglish,
        (string NormalizedEnglish, string Chinese)[] titleEntries)
    {
        _textByEnglish = textByEnglish;
        _titleEntries = titleEntries;
    }

    public int EntryCount => _textByEnglish.Count;

    internal static string NormalizeKey(string? text)
        => WrappedTextNormalizer.NormalizeKey(text);

    /// <summary>
    /// Resolves a codex title, subtitle, lore body, or truncated list label to Chinese.
    /// Retries soft-hyphen wraps and unique ellipsis-truncated single-line titles.
    /// </summary>
    public bool TryResolveCodexText(string? englishText, out string chineseText)
    {
        var key = NormalizeKey(englishText);
        if (TryResolveNormalizedKey(key, out chineseText))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishText, key, out var fallbackKey)
            && TryResolveNormalizedKey(fallbackKey, out chineseText))
        {
            return true;
        }

        if (TryResolveEllipsisPrefix(englishText, out chineseText))
            return true;

        chineseText = string.Empty;
        return false;
    }

    private bool TryResolveNormalizedKey(string key, out string chineseText)
    {
        if (key.Length > 1 && _textByEnglish.TryGetValue(key, out var exact))
        {
            chineseText = exact;
            return true;
        }

        chineseText = string.Empty;
        return false;
    }

    private bool TryResolveEllipsisPrefix(string? englishText, out string chineseText)
    {
        chineseText = string.Empty;
        if (_titleEntries.Length == 0 || string.IsNullOrWhiteSpace(englishText))
            return false;

        var trimmed = englishText.Trim();
        string? prefix = null;
        if (trimmed.EndsWith("...", StringComparison.Ordinal))
            prefix = trimmed[..^3];
        else if (trimmed.EndsWith('…'))
            prefix = trimmed[..^1];

        if (prefix is null)
            return false;

        var normalizedPrefix = NormalizeKey(prefix);
        if (normalizedPrefix.Length < MinEllipsisPrefixLength)
            return false;

        string? match = null;
        for (var i = 0; i < _titleEntries.Length; i++)
        {
            var (titleKey, titleChinese) = _titleEntries[i];
            if (!titleKey.StartsWith(normalizedPrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            if (match is null)
                match = titleChinese;
            else if (!string.Equals(match, titleChinese, StringComparison.Ordinal))
                return false;
        }

        if (match is null)
            return false;

        chineseText = match;
        return true;
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static CodexLookup BuildFromDataManager(
        IDataManager dataManager,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
    {
        if (primaryRawSheets is null && fallbackRawSheets is null)
            return Empty;

        var akatsukiText = ExcelSheetReader.ReadVariantTextList<AkatsukiNoteString>(
            dataManager, static r => r.Text);

        // MYCWarResultNotebook raw slot 0 (col 8) is protected NameJP; Name is slot 1 (col 9)
        // and Description is slot 2 (col 10).
        var mycNames = new List<(uint Id, string Text)>();
        var mycDescs = new List<(uint Id, string Text)>();
        var mycSheet = dataManager.GetExcelSheet<MYCWarResultNotebook>();
        if (mycSheet is not null)
        {
            foreach (var row in mycSheet)
            {
                AppendVariants(mycNames, row.RowId, row.Name);
                AppendVariants(mycDescs, row.RowId, row.Description);
            }
        }

        var vvdNames = new List<(uint Id, string Text)>();
        var vvdDescs = new List<(uint Id, string Text)>();
        var vvdSheet = dataManager.GetExcelSheet<VVDNotebookContents>();
        if (vvdSheet is not null)
        {
            foreach (var row in vvdSheet)
            {
                AppendVariants(vvdNames, row.RowId, row.Name);
                AppendVariants(vvdDescs, row.RowId, row.Description);
            }
        }

        var vvdSeries = ExcelSheetReader.ReadVariantTextList<VVDNotebookSeries>(
            dataManager, static r => r.Name);
        var vvdRouteLabels = ExcelSheetReader.ReadVariantTextList<VVDVoteRouteLabel>(
            dataManager, static r => r.Text);

        var mkdNames = new List<(uint Id, string Text)>();
        var mkdDescs = new List<(uint Id, string Text)>();
        var mkdSheet = dataManager.GetExcelSheet<MKDLore>();
        if (mkdSheet is not null)
        {
            foreach (var row in mkdSheet)
            {
                AppendVariants(mkdNames, row.RowId, row.Name);
                AppendVariants(mkdDescs, row.RowId, row.Description);
            }
        }

        var weeklyBingoText = ExcelSheetReader.ReadVariantTextList<WeeklyBingoText>(
            dataManager, static r => r.Description);

        var questRedoChapterNames = new List<(uint Id, string Text)>();
        var questRedoChapterParts = new List<(uint Id, string Text)>();
        var questRedoTransients = new List<(uint Id, string Text)>();
        var questRedoSheet = dataManager.GetExcelSheet<QuestRedoChapterUI>();
        if (questRedoSheet is not null)
        {
            foreach (var row in questRedoSheet)
            {
                AppendVariants(questRedoChapterNames, row.RowId, row.ChapterName);
                AppendVariants(questRedoChapterParts, row.RowId, row.ChapterPart);
                AppendVariants(questRedoTransients, row.RowId, row.Transient);
            }
        }

        var questRedoCategories = ExcelSheetReader.ReadVariantTextList<QuestRedoChapterUICategory>(
            dataManager, static r => r.Expac);
        var questRedoTabs = ExcelSheetReader.ReadVariantTextList<QuestRedoChapterUITab>(
            dataManager, static r => r.Text);

        var relicNoteCategories = ExcelSheetReader.ReadVariantTextList<RelicNoteCategory>(
            dataManager, static r => r.Text);

        return Build(
            primaryVariant,
            conversion,
            primaryRawSheets,
            fallbackRawSheets,
            akatsukiText,
            mycNames,
            mycDescs,
            vvdNames,
            vvdDescs,
            vvdSeries,
            vvdRouteLabels,
            mkdNames,
            mkdDescs,
            weeklyBingoText,
            questRedoChapterNames,
            questRedoChapterParts,
            questRedoTransients,
            questRedoCategories,
            questRedoTabs,
            relicNoteCategories);
    }

    public static CodexLookup Build(
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        IReadOnlyList<(uint Id, string Text)>? akatsukiText = null,
        IReadOnlyList<(uint Id, string Text)>? mycNames = null,
        IReadOnlyList<(uint Id, string Text)>? mycDescs = null,
        IReadOnlyList<(uint Id, string Text)>? vvdNames = null,
        IReadOnlyList<(uint Id, string Text)>? vvdDescs = null,
        IReadOnlyList<(uint Id, string Text)>? vvdSeries = null,
        IReadOnlyList<(uint Id, string Text)>? vvdRouteLabels = null,
        IReadOnlyList<(uint Id, string Text)>? mkdNames = null,
        IReadOnlyList<(uint Id, string Text)>? mkdDescs = null,
        IReadOnlyList<(uint Id, string Text)>? weeklyBingoText = null,
        IReadOnlyList<(uint Id, string Text)>? questRedoChapterNames = null,
        IReadOnlyList<(uint Id, string Text)>? questRedoChapterParts = null,
        IReadOnlyList<(uint Id, string Text)>? questRedoTransients = null,
        IReadOnlyList<(uint Id, string Text)>? questRedoCategories = null,
        IReadOnlyList<(uint Id, string Text)>? questRedoTabs = null,
        IReadOnlyList<(uint Id, string Text)>? relicNoteCategories = null)
    {
        if (primaryRawSheets is null && fallbackRawSheets is null)
            return Empty;

        var fallbackConversion = TextLanguageHelpers.FallbackConversionFor(primaryVariant);
        var textByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var titleEntries = new List<(string NormalizedEnglish, string Chinese)>();
        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void IndexField(
            IReadOnlyList<(uint Id, string Text)>? rows,
            string sheetName,
            int rawSlot,
            bool isTitle)
        {
            if (rows is null || rows.Count == 0)
                return;

            var rowCount = rows.Count;
            var index = 0;
            while (index < rowCount)
            {
                var id = rows[index].Id;
                var groupEnd = index + 1;
                while (groupEnd < rowCount && rows[groupEnd].Id == id)
                    groupEnd++;

                if (id != 0
                    && RawLookupHelpers.TryReadRawCellBytes(
                        primaryRawSheets,
                        fallbackRawSheets,
                        sheetName,
                        id,
                        rawSlot,
                        fallbackConversion,
                        conversion,
                        out var cnBytes))
                {
                    var defaultCn = RawLookupHelpers.DecodeDisplayText(cnBytes);
                    if (!RawLookupHelpers.IsReservedOrEmpty(defaultCn)
                        && !NativeTextScript.IsProbablyUntranslated(defaultCn.AsSpan()))
                    {
                        var groupLength = groupEnd - index;
                        IReadOnlyList<string>? cnVariants = null;
                        if (groupLength > 1)
                        {
                            var rawCn = SeStringTextConverter.ToStoreText(cnBytes);
                            if (!MacroNormalizer.HasObjectParameter(rawCn))
                            {
                                var extractedCn = SeStringVariants.Extract(new ReadOnlySeString(cnBytes));
                                if (extractedCn.Count == groupLength)
                                    cnVariants = extractedCn;
                            }
                        }

                        for (var i = index; i < groupEnd; i++)
                        {
                            var enRaw = rows[i].Text;
                            if (string.IsNullOrWhiteSpace(enRaw))
                                continue;

                            var key = NormalizeKey(enRaw);
                            if (key.Length <= 1)
                                continue;

                            var cn = defaultCn;
                            if (cnVariants is not null)
                            {
                                var branchCn = MacroNormalizer.CleanForDisplay(cnVariants[i - index]).Trim();
                                if (branchCn.Contains('\u00A0'))
                                    branchCn = branchCn.Replace('\u00A0', ' ');

                                if (!RawLookupHelpers.IsReservedOrEmpty(branchCn)
                                    && !NativeTextScript.IsProbablyUntranslated(branchCn.AsSpan()))
                                {
                                    cn = branchCn;
                                }
                            }

                            textByEnglish.TryAdd(key, cn);

                            if (isTitle
                                && key.Length <= MaxTitleKeyLength
                                && cn.Length <= MaxTitleChineseLength
                                && enRaw.IndexOfAny(['\r', '\n']) < 0
                                && cn.IndexOf('\n') < 0
                                && seenTitles.Add(key))
                            {
                                titleEntries.Add((key, cn));
                            }
                        }
                    }
                }

                index = groupEnd;
            }
        }

        IndexField(akatsukiText, "AkatsukiNoteString", 0, isTitle: true);

        // MYCWarResultNotebook raw slot 0 is NameJP (protected); Name is slot 1, Description is slot 2.
        IndexField(mycNames, "MYCWarResultNotebook", 1, isTitle: true);
        IndexField(mycDescs, "MYCWarResultNotebook", 2, isTitle: false);

        IndexField(vvdNames, "VVDNotebookContents", 0, isTitle: true);
        IndexField(vvdDescs, "VVDNotebookContents", 1, isTitle: false);
        IndexField(vvdSeries, "VVDNotebookSeries", 0, isTitle: true);
        IndexField(vvdRouteLabels, "VVDVoteRouteLabel", 0, isTitle: false);

        IndexField(mkdNames, "MKDLore", 0, isTitle: true);
        IndexField(mkdDescs, "MKDLore", 1, isTitle: false);

        IndexField(weeklyBingoText, "WeeklyBingoText", 0, isTitle: true);

        IndexField(questRedoChapterNames, "QuestRedoChapterUI", 0, isTitle: true);
        IndexField(questRedoChapterParts, "QuestRedoChapterUI", 1, isTitle: true);
        IndexField(questRedoTransients, "QuestRedoChapterUI", 2, isTitle: false);
        IndexField(questRedoCategories, "QuestRedoChapterUICategory", 0, isTitle: true);
        IndexField(questRedoTabs, "QuestRedoChapterUITab", 0, isTitle: true);

        IndexField(relicNoteCategories, "RelicNoteCategory", 0, isTitle: true);

        return textByEnglish.Count == 0
            ? Empty
            : new CodexLookup(textByEnglish, titleEntries.ToArray());
    }

    private static void AppendVariants(List<(uint Id, string Text)> target, uint rowId, ReadOnlySeString value)
    {
        var variants = SeStringVariants.Extract(value);
        for (var i = 0; i < variants.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(variants[i]))
                target.Add((rowId, variants[i]));
        }
    }
}
