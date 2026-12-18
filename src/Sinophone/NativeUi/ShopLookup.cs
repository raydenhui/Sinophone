using System.Text;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Dynamic lookup tables for compatible-native (<c>InGameText</c>) rendering of
/// <c>Items</c> and <c>Shops</c> across <c>Shop</c>, <c>InclusionShop</c>,
/// <c>ShopExchangeCurrency</c>, <c>ShopExchangeItem</c>, and
/// <c>MiragePrismPrismBoxCrystallize</c>.
/// </summary>
/// <remarks>
/// Reads all shop title/category/welcome sheets and <c>Item</c> / <c>EventItem</c> dynamically
/// from installed raw SqPack archives with zero hardcoded shop or item IDs, supporting OpenCC
/// conversion and primary-to-fallback variant filling automatically across future game patches.
/// </remarks>
public sealed class ShopLookup
{
    public const ulong HighQualityOffset = 1_000_000;
    public const ulong CollectibleOffset = 500_000;
    public const ulong EventItemStart = 2_000_000;

    /// <summary>
    /// Shop title, category, tab, filter, and welcome sheets indexed dynamically from raw SqPack
    /// archives (slot 0 on every sheet holds the localized display string; <c>LotteryExchangeShop</c>
    /// slot 1 is the internal script name and is intentionally excluded).
    /// </summary>
    public static readonly IReadOnlyList<string> ShopSheetNames =
    [
        "GilShop",
        "SpecialShop",
        "SpecialShopItemCategory",
        "TopicSelect",
        "InclusionShop",
        "InclusionShopCategory",
        "InclusionShopWelcomText",
        "CollectablesShop",
        "CollectablesShopItemGroup",
        "DisposalShop",
        "DisposalShopFilterType",
        "FccShop",
        "GCShopItemCategory",
        "LotteryExchangeShop",
        "FittingShopCategory",
        "FittingShopItemSet",
        "TomestoneConvert",
    ];

    private static readonly IReadOnlyDictionary<uint, string> EmptyUintMap = new Dictionary<uint, string>();
    private static readonly IReadOnlyDictionary<string, string> EmptyStringMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<uint, string>> EmptySheetMap =
        new Dictionary<string, IReadOnlyDictionary<uint, string>>(StringComparer.Ordinal);

    public static ShopLookup Empty { get; } = new(
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptySheetMap,
        EmptyStringMap);

    private readonly IReadOnlyDictionary<uint, string> _itemNameById;
    private readonly IReadOnlyDictionary<uint, string> _itemEnglishById;
    private readonly IReadOnlyDictionary<uint, string> _eventItemNameById;
    private readonly IReadOnlyDictionary<uint, string> _eventItemEnglishById;
    private readonly IReadOnlyDictionary<string, string> _itemNameByEnglish;
    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<uint, string>> _shopTextBySheetAndId;
    private readonly IReadOnlyDictionary<string, string> _shopTextByEnglish;

    private ShopLookup(
        IReadOnlyDictionary<uint, string> itemNameById,
        IReadOnlyDictionary<uint, string> itemEnglishById,
        IReadOnlyDictionary<uint, string> eventItemNameById,
        IReadOnlyDictionary<uint, string> eventItemEnglishById,
        IReadOnlyDictionary<string, string> itemNameByEnglish,
        IReadOnlyDictionary<string, IReadOnlyDictionary<uint, string>> shopTextBySheetAndId,
        IReadOnlyDictionary<string, string> shopTextByEnglish)
    {
        _itemNameById = itemNameById;
        _itemEnglishById = itemEnglishById;
        _eventItemNameById = eventItemNameById;
        _eventItemEnglishById = eventItemEnglishById;
        _itemNameByEnglish = itemNameByEnglish;
        _shopTextBySheetAndId = shopTextBySheetAndId;
        _shopTextByEnglish = shopTextByEnglish;
    }

    public int ItemCount => _itemNameById.Count;
    public int EventItemCount => _eventItemNameById.Count;
    public int ShopTextByEnglishCount => _shopTextByEnglish.Count;
    public int IndexedShopSheetCount => _shopTextBySheetAndId.Count;

    /// <summary>
    /// Converts a raw shop/inventory item id (stripping HQ &gt;= 1,000,000 and collectible
    /// &gt;= 500,000 offsets, and routing event items &gt;= 2,000,000) into its sheet and base row id.
    /// </summary>
    public static (string Sheet, uint BaseId) NormalizeItemId(ulong rawItemId)
    {
        if (rawItemId == 0)
            return ("Item", 0);

        if (rawItemId >= EventItemStart)
            return ("EventItem", (uint)rawItemId);

        if (rawItemId >= HighQualityOffset)
            return ("Item", (uint)(rawItemId - HighQualityOffset));

        if (rawItemId >= CollectibleOffset)
            return ("Item", (uint)(rawItemId - CollectibleOffset));

        return ("Item", (uint)rawItemId);
    }

    public bool TryResolveItemById(ulong rawItemId, out string chineseName, out string? englishName)
    {
        var (sheet, baseId) = NormalizeItemId(rawItemId);
        if (baseId == 0)
        {
            chineseName = string.Empty;
            englishName = null;
            return false;
        }

        if (string.Equals(sheet, "EventItem", StringComparison.Ordinal))
        {
            if (_eventItemNameById.TryGetValue(baseId, out var cnEvent))
            {
                chineseName = cnEvent;
                englishName = _eventItemEnglishById.GetValueOrDefault(baseId);
                return true;
            }
        }
        else if (_itemNameById.TryGetValue(baseId, out var cnItem))
        {
            chineseName = cnItem;
            englishName = _itemEnglishById.GetValueOrDefault(baseId);
            return true;
        }

        chineseName = string.Empty;
        englishName = null;
        return false;
    }

    public bool TryGetEnglishItemName(ulong rawItemId, out string englishName)
    {
        var (sheet, baseId) = NormalizeItemId(rawItemId);
        if (baseId == 0)
        {
            englishName = string.Empty;
            return false;
        }

        var map = string.Equals(sheet, "EventItem", StringComparison.Ordinal)
            ? _eventItemEnglishById
            : _itemEnglishById;
        if (map.TryGetValue(baseId, out var name))
        {
            englishName = name;
            return true;
        }

        englishName = string.Empty;
        return false;
    }

    public bool TryResolveItemByEnglish(string? englishName, out string chineseName)
    {
        var key = NormalizeKey(englishName);
        if (key.Length > 0 && _itemNameByEnglish.TryGetValue(key, out var cn))
        {
            chineseName = cn;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryResolveShopTextById(string sheetName, uint rowId, out string chineseText)
    {
        if (rowId != 0
            && !string.IsNullOrEmpty(sheetName)
            && _shopTextBySheetAndId.TryGetValue(sheetName, out var sheetMap)
            && sheetMap.TryGetValue(rowId, out var cn))
        {
            chineseText = cn;
            return true;
        }

        chineseText = string.Empty;
        return false;
    }

    public bool TryResolveShopTextByEnglish(string? englishText, out string chineseText)
    {
        var key = NormalizeKey(englishText);
        if (key.Length > 0 && _shopTextByEnglish.TryGetValue(key, out var cn))
        {
            chineseText = cn;
            return true;
        }

        chineseText = string.Empty;
        return false;
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static ShopLookup BuildFromDataManager(
        IDataManager dataManager,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
    {
        var englishItems = new List<(uint Id, string Name, string Singular)>();
        var itemSheet = dataManager.GetExcelSheet<Item>();
        if (itemSheet is not null)
        {
            foreach (var row in itemSheet)
            {
                var name = row.Name.ExtractText();
                var singular = row.Singular.ExtractText();
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(singular))
                    englishItems.Add((row.RowId, name, singular));
            }
        }

        var englishEventItems = new List<(uint Id, string Name)>();
        var eventItemSheet = dataManager.GetExcelSheet<EventItem>();
        if (eventItemSheet is not null)
        {
            foreach (var row in eventItemSheet)
            {
                var name = row.Name.ExtractText();
                if (string.IsNullOrWhiteSpace(name))
                    name = row.Singular.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    englishEventItems.Add((row.RowId, name));
            }
        }

        var englishShopSheets = new Dictionary<string, IReadOnlyList<(uint Id, string Text)>>(ShopSheetNames.Count, StringComparer.Ordinal);
        AddEnglishSheet<GilShop>(dataManager, englishShopSheets, "GilShop", static r => r.Name.ExtractText());
        AddEnglishSheet<SpecialShop>(dataManager, englishShopSheets, "SpecialShop", static r => r.Name.ExtractText());
        AddEnglishSheet<SpecialShopItemCategory>(dataManager, englishShopSheets, "SpecialShopItemCategory", static r => r.Name.ExtractText());
        AddEnglishSheet<TopicSelect>(dataManager, englishShopSheets, "TopicSelect", static r => r.Name.ExtractText());
        AddEnglishSheet<InclusionShop>(dataManager, englishShopSheets, "InclusionShop", static r => r.ShopName.ExtractText());
        AddEnglishSheet<InclusionShopCategory>(dataManager, englishShopSheets, "InclusionShopCategory", static r => r.Name.ExtractText());
        AddEnglishSheet<InclusionShopWelcomText>(dataManager, englishShopSheets, "InclusionShopWelcomText", static r => r.Unknown0.ExtractText());
        AddEnglishSheet<CollectablesShop>(dataManager, englishShopSheets, "CollectablesShop", static r => r.Name.ExtractText());
        AddEnglishSheet<CollectablesShopItemGroup>(dataManager, englishShopSheets, "CollectablesShopItemGroup", static r => r.Name.ExtractText());
        AddEnglishSheet<DisposalShop>(dataManager, englishShopSheets, "DisposalShop", static r => r.ShopName.ExtractText());
        AddEnglishSheet<DisposalShopFilterType>(dataManager, englishShopSheets, "DisposalShopFilterType", static r => r.Category.ExtractText());
        AddEnglishSheet<FccShop>(dataManager, englishShopSheets, "FccShop", static r => r.Name.ExtractText());
        AddEnglishSheet<GCShopItemCategory>(dataManager, englishShopSheets, "GCShopItemCategory", static r => r.Name.ExtractText());
        AddEnglishSheet<LotteryExchangeShop>(dataManager, englishShopSheets, "LotteryExchangeShop", static r => r.Name.ExtractText());
        AddEnglishSheet<FittingShopCategory>(dataManager, englishShopSheets, "FittingShopCategory", static r => r.Name.ExtractText());
        AddEnglishSheet<FittingShopItemSet>(dataManager, englishShopSheets, "FittingShopItemSet", static r => r.Name.ExtractText());
        AddEnglishSheet<TomestoneConvert>(dataManager, englishShopSheets, "TomestoneConvert", static r => r.Unknown0.ExtractText());

        return Build(
            primaryVariant,
            conversion,
            primaryRawSheets,
            fallbackRawSheets,
            englishItems,
            englishEventItems,
            englishShopSheets);
    }

    public static ShopLookup Build(
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets = null,
        IReadOnlyList<(uint Id, string Name, string Singular)>? englishItems = null,
        IReadOnlyList<(uint Id, string Name)>? englishEventItems = null,
        IReadOnlyDictionary<string, IReadOnlyList<(uint Id, string Text)>>? englishShopSheets = null)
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

        // 1. Item: EXH string slots 0 = Singular, 1 = Plural, 2 = Description, 3 = Name.
        var itemNameById = new Dictionary<uint, string>();
        var itemEnglishById = new Dictionary<uint, string>();
        var itemNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexRawItems(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("Item", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0 || itemNameById.ContainsKey(rowId))
                    continue;

                var cn = ResolveCellText("Item", rowId, 3)
                         ?? ResolveCellText("Item", rowId, 0);
                if (cn is not null)
                    itemNameById[rowId] = cn;
            }
        }

        IndexRawItems(primaryRawSheets);
        IndexRawItems(fallbackRawSheets);

        if (englishItems is not null)
        {
            foreach (var (id, enName, enSingular) in englishItems)
            {
                if (id == 0)
                    continue;

                var trimmedName = enName.Trim();
                var trimmedSingular = enSingular.Trim();
                var bestEn = trimmedName.Length > 0 ? trimmedName : trimmedSingular;
                if (bestEn.Length > 0)
                    itemEnglishById.TryAdd(id, bestEn);

                if (!itemNameById.TryGetValue(id, out var cnName))
                    continue;

                if (trimmedName.Length > 0)
                    itemNameByEnglish.TryAdd(NormalizeKey(trimmedName), cnName);

                if (trimmedSingular.Length > 0)
                    itemNameByEnglish.TryAdd(NormalizeKey(trimmedSingular), cnName);
            }
        }

        // 2. EventItem: EXH string slots 0 = Singular, 2 = Name.
        var eventItemNameById = new Dictionary<uint, string>();
        var eventItemEnglishById = new Dictionary<uint, string>();

        void IndexRawEventItems(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("EventItem", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0 || eventItemNameById.ContainsKey(rowId))
                    continue;

                var cn = ResolveCellText("EventItem", rowId, 2)
                         ?? ResolveCellText("EventItem", rowId, 0);
                if (cn is not null)
                    eventItemNameById[rowId] = cn;
            }
        }

        IndexRawEventItems(primaryRawSheets);
        IndexRawEventItems(fallbackRawSheets);

        if (englishEventItems is not null)
        {
            foreach (var (id, enName) in englishEventItems)
            {
                if (id == 0)
                    continue;

                var trimmed = enName.Trim();
                if (trimmed.Length > 0)
                    eventItemEnglishById.TryAdd(id, trimmed);

                if (trimmed.Length > 0 && eventItemNameById.TryGetValue(id, out var cnEvent))
                    itemNameByEnglish.TryAdd(NormalizeKey(trimmed), cnEvent);
            }
        }

        // 3. Shop title / category / tab / welcome sheets (all slot 0).
        var shopTextBySheetAndId = new Dictionary<string, IReadOnlyDictionary<uint, string>>(StringComparer.Ordinal);
        var shopTextByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sheetName in ShopSheetNames)
        {
            var sheetMap = new Dictionary<uint, string>();

            void IndexRawShopSheet(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
            {
                if (raw is null || !raw.TryGetValue(sheetName, out var map))
                    return;

                foreach (var rowId in map.Keys)
                {
                    if (rowId == 0 || sheetMap.ContainsKey(rowId))
                        continue;

                    var cn = ResolveCellText(sheetName, rowId, 0);
                    if (cn is not null)
                        sheetMap[rowId] = cn;
                }
            }

            IndexRawShopSheet(primaryRawSheets);
            IndexRawShopSheet(fallbackRawSheets);

            if (sheetMap.Count > 0)
                shopTextBySheetAndId[sheetName] = sheetMap;

            if (englishShopSheets is not null
                && englishShopSheets.TryGetValue(sheetName, out var englishRows))
            {
                foreach (var (id, enText) in englishRows)
                {
                    if (id == 0 || !sheetMap.TryGetValue(id, out var cnText))
                        continue;

                    var key = NormalizeKey(enText);
                    if (key.Length > 0)
                        shopTextByEnglish.TryAdd(key, cnText);
                }
            }
        }

        return new ShopLookup(
            itemNameById,
            itemEnglishById,
            eventItemNameById,
            eventItemEnglishById,
            itemNameByEnglish,
            shopTextBySheetAndId,
            shopTextByEnglish);
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    private static void AddEnglishSheet<T>(
        IDataManager dataManager,
        Dictionary<string, IReadOnlyList<(uint Id, string Text)>> target,
        string sheetName,
        Func<T, string> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        if (sheet is null)
            return;

        var rows = new List<(uint Id, string Text)>(sheet.Count);
        foreach (var row in sheet)
        {
            var text = selector(row);
            if (!string.IsNullOrWhiteSpace(text))
                rows.Add((row.RowId, text));
        }

        if (rows.Count > 0)
            target[sheetName] = rows;
    }

    internal static string NormalizeKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var trimmed = text.Trim();
        var needsNormalize = false;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (c is '\r' or '\n' or '\t' or '\u3000' or '\u00A0' || (c == ' ' && i + 1 < trimmed.Length && trimmed[i + 1] == ' '))
            {
                needsNormalize = true;
                break;
            }
        }

        if (!needsNormalize)
            return trimmed;

        var sb = new StringBuilder(trimmed.Length);
        var prevSpace = false;
        foreach (var c in trimmed)
        {
            if (c is '\r' or '\n' or '\t' or '\u3000' or '\u00A0' or ' ')
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(c);
                prevSpace = false;
            }
        }

        if (sb.Length > 0 && sb[^1] == ' ')
            sb.Length--;

        return sb.ToString();
    }

    private static string ExtractCleanText(byte[] convertedBytes)
    {
        if (convertedBytes.Length == 0)
            return string.Empty;

        string plain;
        if (Array.IndexOf(convertedBytes, (byte)0x02) < 0)
        {
            plain = Encoding.UTF8.GetString(convertedBytes);
            if (plain.Contains('\u00A0'))
                plain = plain.Replace('\u00A0', ' ');
        }
        else
        {
            var sb = new StringBuilder(convertedBytes.Length);
            foreach (var payload in new ReadOnlySeStringSpan(convertedBytes))
            {
                if (payload.Type == ReadOnlySePayloadType.Macro)
                {
                    switch (payload.MacroCode)
                    {
                        case MacroCode.NewLine:
                            sb.Append('\n');
                            break;
                        case MacroCode.Hyphen:
                            sb.Append('-');
                            break;
                        case MacroCode.NonBreakingSpace:
                            sb.Append(' ');
                            break;
                    }

                    continue;
                }

                if (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
                {
                    var chunk = Encoding.UTF8.GetString(payload.Body);
                    sb.Append(chunk.Contains('\u00A0') ? chunk.Replace('\u00A0', ' ') : chunk);
                }
            }

            plain = sb.ToString();
        }

        return plain.Replace("\r\n", "\n", StringComparison.Ordinal)
                    .Replace('\r', '\n')
                    .Trim();
    }

    private static bool IsReservedOrEmpty(string value)
        => string.IsNullOrWhiteSpace(value)
           || value.StartsWith("_rsv_", StringComparison.OrdinalIgnoreCase);
}
