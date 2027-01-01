using Lumina.Excel.Sheets;
using Sinophone.Data;

namespace Sinophone.NativeUi;

/// <summary>
/// Dynamic lookup tables for compatible-native (<c>InGameText</c>) rendering of
/// <c>Map</c> surfaces across <c>AreaMap</c>, <c>_NaviMap</c>, <c>_LocationTitle*</c>,
/// <c>_DTR</c>, <c>Teleport</c>, <c>TelepotTown</c>, and map-marker <c>Tooltip</c>.
/// </summary>
/// <remarks>
/// Reads <c>PlaceName</c>, <c>Aetheryte</c>, <c>HousingAethernet</c>, <c>Weather</c>,
/// <c>FishingSpot</c>, <c>GatheringPointName</c>, <c>Town</c>, and <c>ExVersion</c> dynamically
/// from installed raw SqPack archives with zero hardcoded row IDs, supporting OpenCC conversion
/// and primary-to-fallback variant filling automatically across future game patches.
/// </remarks>
public sealed class MapLookup
{
    private static readonly IReadOnlyDictionary<uint, string> EmptyUintMap = new Dictionary<uint, string>();
    private static readonly IReadOnlyDictionary<string, string> EmptyStringMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static MapLookup Empty { get; } = new(
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap);

    private readonly IReadOnlyDictionary<uint, string> _placeNameById;
    private readonly IReadOnlyDictionary<uint, string> _placeNameEnglishById;
    private readonly IReadOnlyDictionary<uint, string> _aetheryteById;
    private readonly IReadOnlyDictionary<uint, string> _aetheryteEnglishById;
    private readonly IReadOnlyDictionary<uint, string> _housingAethernetById;
    private readonly IReadOnlyDictionary<uint, string> _weatherById;
    private readonly IReadOnlyDictionary<uint, string> _weatherDescById;
    private readonly IReadOnlyDictionary<uint, string> _fishingSpotById;
    private readonly IReadOnlyDictionary<uint, string> _gatheringPointById;
    private readonly IReadOnlyDictionary<uint, string> _townById;
    private readonly IReadOnlyDictionary<uint, string> _exVersionById;

    private readonly IReadOnlyDictionary<string, string> _placeNameByEnglish;
    private readonly IReadOnlyDictionary<string, string> _weatherByEnglish;
    private readonly IReadOnlyDictionary<string, string> _weatherDescByEnglish;
    private readonly IReadOnlyDictionary<string, string> _gatheringPointByEnglish;
    private readonly IReadOnlyDictionary<string, string> _exVersionByEnglish;

    private MapLookup(
        IReadOnlyDictionary<uint, string> placeNameById,
        IReadOnlyDictionary<uint, string> placeNameEnglishById,
        IReadOnlyDictionary<uint, string> aetheryteById,
        IReadOnlyDictionary<uint, string> aetheryteEnglishById,
        IReadOnlyDictionary<uint, string> housingAethernetById,
        IReadOnlyDictionary<uint, string> weatherById,
        IReadOnlyDictionary<uint, string> weatherDescById,
        IReadOnlyDictionary<uint, string> fishingSpotById,
        IReadOnlyDictionary<uint, string> gatheringPointById,
        IReadOnlyDictionary<uint, string> townById,
        IReadOnlyDictionary<uint, string> exVersionById,
        IReadOnlyDictionary<string, string> placeNameByEnglish,
        IReadOnlyDictionary<string, string> weatherByEnglish,
        IReadOnlyDictionary<string, string> weatherDescByEnglish,
        IReadOnlyDictionary<string, string> gatheringPointByEnglish,
        IReadOnlyDictionary<string, string> exVersionByEnglish)
    {
        _placeNameById = placeNameById;
        _placeNameEnglishById = placeNameEnglishById;
        _aetheryteById = aetheryteById;
        _aetheryteEnglishById = aetheryteEnglishById;
        _housingAethernetById = housingAethernetById;
        _weatherById = weatherById;
        _weatherDescById = weatherDescById;
        _fishingSpotById = fishingSpotById;
        _gatheringPointById = gatheringPointById;
        _townById = townById;
        _exVersionById = exVersionById;
        _placeNameByEnglish = placeNameByEnglish;
        _weatherByEnglish = weatherByEnglish;
        _weatherDescByEnglish = weatherDescByEnglish;
        _gatheringPointByEnglish = gatheringPointByEnglish;
        _exVersionByEnglish = exVersionByEnglish;
    }

    internal static MapLookup FromPlaceNamesOnly(IReadOnlyDictionary<string, string> placeNameByText)
        => placeNameByText.Count == 0
            ? Empty
            : new MapLookup(
                EmptyUintMap,
                EmptyUintMap,
                EmptyUintMap,
                EmptyUintMap,
                EmptyUintMap,
                EmptyUintMap,
                EmptyUintMap,
                EmptyUintMap,
                EmptyUintMap,
                EmptyUintMap,
                EmptyUintMap,
                placeNameByText,
                EmptyStringMap,
                EmptyStringMap,
                EmptyStringMap,
                EmptyStringMap);

    public int PlaceNameCount => _placeNameById.Count;
    public int AetheryteCount => _aetheryteById.Count;
    public int HousingAethernetCount => _housingAethernetById.Count;
    public int WeatherCount => _weatherById.Count;
    public int FishingSpotCount => _fishingSpotById.Count;
    public int GatheringPointCount => _gatheringPointById.Count;
    public int TownCount => _townById.Count;
    public int ExVersionCount => _exVersionById.Count;

    public IReadOnlyDictionary<string, string> PlaceNameByEnglish => _placeNameByEnglish;

    public bool TryResolvePlaceNameById(uint placeNameId, out string chineseName)
    {
        if (placeNameId != 0 && _placeNameById.TryGetValue(placeNameId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryGetEnglishPlaceName(uint placeNameId, out string englishName)
    {
        if (placeNameId != 0 && _placeNameEnglishById.TryGetValue(placeNameId, out var name))
        {
            englishName = name;
            return true;
        }

        englishName = string.Empty;
        return false;
    }

    public bool TryResolveAetheryteById(uint aetheryteId, out string chineseName)
    {
        if (aetheryteId != 0 && _aetheryteById.TryGetValue(aetheryteId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryGetEnglishAetheryteName(uint aetheryteId, out string englishName)
    {
        if (aetheryteId != 0 && _aetheryteEnglishById.TryGetValue(aetheryteId, out var name))
        {
            englishName = name;
            return true;
        }

        englishName = string.Empty;
        return false;
    }

    /// <summary>
    /// Resolves one <c>AgentTelepotTownData.AetheryteEntry</c> by its authoritative row IDs
    /// (<c>PlaceNameId</c>, <c>PlaceNameId2</c>, then <c>AetheryteId</c> / <c>HousingAethernet</c>).
    /// </summary>
    public bool TryResolveTelepotTownEntry(
        uint aetheryteId,
        uint placeNameId,
        uint placeNameId2,
        out string chineseName,
        out string? englishName)
    {
        if (placeNameId != 0 && _placeNameById.TryGetValue(placeNameId, out var cnPlace1))
        {
            chineseName = cnPlace1;
            englishName = _placeNameEnglishById.GetValueOrDefault(placeNameId);
            return true;
        }

        if (placeNameId2 != 0 && _placeNameById.TryGetValue(placeNameId2, out var cnPlace2))
        {
            chineseName = cnPlace2;
            englishName = _placeNameEnglishById.GetValueOrDefault(placeNameId2);
            return true;
        }

        if (aetheryteId != 0 && _aetheryteById.TryGetValue(aetheryteId, out var cnAetheryte))
        {
            chineseName = cnAetheryte;
            englishName = _aetheryteEnglishById.GetValueOrDefault(aetheryteId);
            return true;
        }

        if (aetheryteId != 0 && _housingAethernetById.TryGetValue(aetheryteId, out var cnHousing))
        {
            chineseName = cnHousing;
            englishName = null;
            return true;
        }

        chineseName = string.Empty;
        englishName = null;
        return false;
    }

    public bool TryResolveHousingAethernetById(uint rowId, out string chineseName)
    {
        if (rowId != 0 && _housingAethernetById.TryGetValue(rowId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryResolveWeatherById(uint weatherId, out string chineseName)
    {
        if (weatherId != 0 && _weatherById.TryGetValue(weatherId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryResolveWeatherDescriptionById(uint weatherId, out string chineseDesc)
    {
        if (weatherId != 0 && _weatherDescById.TryGetValue(weatherId, out var desc))
        {
            chineseDesc = desc;
            return true;
        }

        chineseDesc = string.Empty;
        return false;
    }

    public bool TryResolveWeatherByEnglish(string? englishName, out string chineseName)
        => TryLookupWithSoftHyphenRetry(_weatherByEnglish, englishName, out chineseName);

    public bool TryResolveWeatherDescriptionByEnglish(string? englishDesc, out string chineseDesc)
        => TryLookupWithSoftHyphenRetry(_weatherDescByEnglish, englishDesc, out chineseDesc);

    public bool TryResolveFishingSpotById(uint fishingSpotId, out string chineseName)
    {
        if (fishingSpotId != 0 && _fishingSpotById.TryGetValue(fishingSpotId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryResolveGatheringPointById(uint gatheringPointNameId, out string chineseName)
    {
        if (gatheringPointNameId != 0 && _gatheringPointById.TryGetValue(gatheringPointNameId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryResolveGatheringPointByEnglish(string? englishName, out string chineseName)
        => TryLookupWithSoftHyphenRetry(_gatheringPointByEnglish, englishName, out chineseName);

    public bool TryResolveTownById(uint townId, out string chineseName)
    {
        if (townId != 0 && _townById.TryGetValue(townId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryResolveExVersionById(uint exVersionId, out string chineseName)
    {
        // Row 0 is "A Realm Reborn", so unlike PlaceName we never skip rowId == 0.
        if (_exVersionById.TryGetValue(exVersionId, out var name))
        {
            chineseName = name;
            return true;
        }

        chineseName = string.Empty;
        return false;
    }

    public bool TryResolveExVersionByEnglish(string? englishName, out string chineseName)
        => TryLookupWithSoftHyphenRetry(_exVersionByEnglish, englishName, out chineseName);

    public bool TryResolvePlaceNameByEnglish(string? englishText, out string chineseName)
        => TryLookupWithSoftHyphenRetry(_placeNameByEnglish, englishText, out chineseName);

    internal bool TryResolvePlaceNameByEnglish(
        string? englishText,
        out string chineseName,
        out string matchedEnglishKey)
        => WrappedTextNormalizer.TryLookup(_placeNameByEnglish, englishText, out chineseName, out matchedEnglishKey);

    /// <summary>
    /// Resolves a map or tooltip label by exact English text. When
    /// <paramref name="includeTooltipCategories"/> is true, also checks
    /// <c>GatheringPointName</c> and <c>Weather</c> (names and descriptions).
    /// </summary>
    public bool TryResolveLabelByEnglish(
        string? englishText,
        bool includeTooltipCategories,
        out string chineseText,
        out bool supportsBilingual)
        => TryResolveLabelByEnglish(
            englishText,
            includeTooltipCategories,
            out chineseText,
            out supportsBilingual,
            out _);

    internal bool TryResolveLabelByEnglish(
        string? englishText,
        bool includeTooltipCategories,
        out string chineseText,
        out bool supportsBilingual,
        out string matchedEnglishKey)
    {
        var key = NormalizeKey(englishText);
        if (key.Length == 0)
        {
            chineseText = string.Empty;
            supportsBilingual = false;
            matchedEnglishKey = string.Empty;
            return false;
        }

        if (TryResolveNormalizedLabel(key, includeTooltipCategories, out chineseText, out supportsBilingual))
        {
            matchedEnglishKey = key;
            return true;
        }

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishText, key, out var softHyphenKey)
            && TryResolveNormalizedLabel(softHyphenKey, includeTooltipCategories, out chineseText, out supportsBilingual))
        {
            matchedEnglishKey = softHyphenKey;
            return true;
        }

        chineseText = string.Empty;
        supportsBilingual = false;
        matchedEnglishKey = string.Empty;
        return false;
    }

    private bool TryResolveNormalizedLabel(
        string key,
        bool includeTooltipCategories,
        out string chineseText,
        out bool supportsBilingual)
    {
        if (_placeNameByEnglish.TryGetValue(key, out var placeCn))
        {
            chineseText = placeCn;
            supportsBilingual = true;
            return true;
        }

        if (_exVersionByEnglish.TryGetValue(key, out var exVersionCn))
        {
            chineseText = exVersionCn;
            supportsBilingual = false;
            return true;
        }

        if (includeTooltipCategories)
        {
            if (_gatheringPointByEnglish.TryGetValue(key, out var gatheringCn))
            {
                chineseText = gatheringCn;
                supportsBilingual = true;
                return true;
            }

            if (_weatherByEnglish.TryGetValue(key, out var weatherCn))
            {
                chineseText = weatherCn;
                supportsBilingual = true;
                return true;
            }

            if (_weatherDescByEnglish.TryGetValue(key, out var weatherDescCn))
            {
                chineseText = weatherDescCn;
                supportsBilingual = false;
                return true;
            }
        }

        chineseText = string.Empty;
        supportsBilingual = false;
        return false;
    }

    private static bool TryLookupWithSoftHyphenRetry(
        IReadOnlyDictionary<string, string> map,
        string? englishText,
        out string value)
        => WrappedTextNormalizer.TryLookup(map, englishText, out value);

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static MapLookup BuildFromDataManager(
        IDataManager dataManager,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyList<(uint Id, string Name, string NameNoArticle)>? preReadPlaces = null,
        IReadOnlyList<(uint Id, uint PlaceNameId, uint AethernetNameId, string Singular, string Plural)>? preReadAetherytes = null)
    {
        var places = preReadPlaces ?? ExcelSheetReader.ReadTwoCol<PlaceName>(
            dataManager,
            static r => (r.Name.ExtractText(), r.NameNoArticle.ExtractText()));

        IReadOnlyList<(uint Id, uint PlaceNameId, uint AethernetNameId, string Singular, string Plural)> aetherytes;
        if (preReadAetherytes is not null)
        {
            aetherytes = preReadAetherytes;
        }
        else
        {
            var aetheryteList = new List<(uint Id, uint PlaceNameId, uint AethernetNameId, string Singular, string Plural)>();
            var aetheryteSheet = dataManager.GetExcelSheet<Aetheryte>();
            if (aetheryteSheet is not null)
            {
                foreach (var row in aetheryteSheet)
                {
                    var singular = row.Singular.ExtractText();
                    var plural = row.Plural.ExtractText();
                    var placeId = row.PlaceName.RowId;
                    var aethernetId = row.AethernetName.RowId;
                    if (!string.IsNullOrWhiteSpace(singular)
                        || !string.IsNullOrWhiteSpace(plural)
                        || placeId != 0
                        || aethernetId != 0)
                    {
                        aetheryteList.Add((row.RowId, placeId, aethernetId, singular, plural));
                    }
                }
            }

            aetherytes = aetheryteList;
        }

        var placeNameById = new Dictionary<uint, string>(places.Count);
        foreach (var (id, name, _) in places)
        {
            if (id != 0 && !string.IsNullOrWhiteSpace(name))
                placeNameById[id] = name;
        }

        var housingAethernets = new List<(uint Id, uint PlaceNameId, string Name)>();
        var housingSheet = dataManager.GetExcelSheet<HousingAethernet>();
        if (housingSheet is not null)
        {
            foreach (var row in housingSheet)
            {
                var placeId = row.PlaceName.RowId;
                var placeName = placeId != 0 ? placeNameById.GetValueOrDefault(placeId, string.Empty) : string.Empty;
                if (placeId != 0 || !string.IsNullOrWhiteSpace(placeName))
                    housingAethernets.Add((row.RowId, placeId, placeName));
            }
        }

        var weathers = ExcelSheetReader.ReadTwoCol<Weather>(
            dataManager,
            static r => (r.Name.ExtractText(), r.Description.ExtractText()));

        var fishingSpots = new List<(uint Id, uint PlaceNameId, string Name)>();
        var fishingSheet = dataManager.GetExcelSheet<FishingSpot>();
        if (fishingSheet is not null)
        {
            foreach (var row in fishingSheet)
            {
                var primaryId = row.PlaceName.RowId;
                var subId = row.PlaceNameSub.RowId;
                var mainId = row.PlaceNameMain.RowId;
                var placeId = primaryId != 0 ? primaryId : subId != 0 ? subId : mainId;
                var spotName = primaryId != 0 ? placeNameById.GetValueOrDefault(primaryId) : null;
                if (string.IsNullOrWhiteSpace(spotName) && subId != 0)
                    spotName = placeNameById.GetValueOrDefault(subId);
                if (string.IsNullOrWhiteSpace(spotName) && mainId != 0)
                    spotName = placeNameById.GetValueOrDefault(mainId);

                if (placeId != 0 || !string.IsNullOrWhiteSpace(spotName))
                    fishingSpots.Add((row.RowId, placeId, spotName ?? string.Empty));
            }
        }

        var gatheringPoints = ExcelSheetReader.ReadTwoCol<GatheringPointName>(
            dataManager,
            static r => (r.Singular.ExtractText(), r.Plural.ExtractText()));
        var towns = ExcelSheetReader.ReadSingleCol<Town>(dataManager, static r => r.Name.ExtractText());
        var exVersions = ExcelSheetReader.ReadSingleCol<ExVersion>(dataManager, static r => r.Name.ExtractText());

        return Build(
            primaryVariant,
            conversion,
            primaryRawSheets,
            fallbackRawSheets,
            places,
            aetherytes,
            housingAethernets,
            weathers,
            fishingSpots,
            gatheringPoints,
            towns,
            exVersions);
    }

    public static MapLookup Build(
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets = null,
        IReadOnlyList<(uint Id, string Name, string NameNoArticle)>? englishPlaces = null,
        IReadOnlyList<(uint Id, uint PlaceNameId, uint AethernetNameId, string Singular, string Plural)>? englishAetherytes = null,
        IReadOnlyList<(uint Id, uint PlaceNameId, string Name)>? englishHousingAethernets = null,
        IReadOnlyList<(uint Id, string Name, string Description)>? englishWeathers = null,
        IReadOnlyList<(uint Id, uint PlaceNameId, string Name)>? englishFishingSpots = null,
        IReadOnlyList<(uint Id, string Singular, string Plural)>? englishGatheringPoints = null,
        IReadOnlyList<(uint Id, string Name)>? englishTowns = null,
        IReadOnlyList<(uint Id, string Name)>? englishExVersions = null)
    {
        var fallbackConversion = TextLanguageHelpers.FallbackConversionFor(primaryVariant);

        string? ResolveCellText(string sheet, uint rowId, int colIndex)
            => RawLookupHelpers.TryResolvePlainCell(
                primaryRawSheets,
                fallbackRawSheets,
                sheet,
                rowId,
                colIndex,
                fallbackConversion,
                conversion);

        Dictionary<uint, string> IndexRawSheet(string sheet, int primarySlot, int fallbackSlot = -1, bool skipZero = true)
        {
            var result = new Dictionary<uint, string>();
            foreach (var rowId in RawLookupHelpers.EnumerateRowIds(primaryRawSheets, fallbackRawSheets, sheet, skipZero))
            {
                var cn = ResolveCellText(sheet, rowId, primarySlot)
                         ?? (fallbackSlot >= 0 ? ResolveCellText(sheet, rowId, fallbackSlot) : null);
                if (cn is not null)
                    result[rowId] = cn;
            }

            return result;
        }

        var placeNameById = IndexRawSheet("PlaceName", 0, 1);
        var placeNameEnglishById = new Dictionary<uint, string>();
        var placeNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (englishPlaces is not null)
        {
            foreach (var (id, enName, enNoArticle) in englishPlaces)
            {
                if (id == 0)
                    continue;

                var trimmedName = enName.Trim();
                var trimmedNoArticle = enNoArticle.Trim();
                var bestEn = trimmedName.Length > 0 ? trimmedName : trimmedNoArticle;
                if (bestEn.Length > 0)
                    placeNameEnglishById.TryAdd(id, bestEn);

                if (!placeNameById.TryGetValue(id, out var cnName))
                    continue;

                if (trimmedName.Length > 0)
                    placeNameByEnglish.TryAdd(NormalizeKey(trimmedName), cnName);

                if (trimmedNoArticle.Length > 0)
                    placeNameByEnglish.TryAdd(NormalizeKey(trimmedNoArticle), cnName);
            }
        }

        var aetheryteById = IndexRawSheet("Aetheryte", 0, 1);
        var aetheryteEnglishById = new Dictionary<uint, string>();

        if (englishAetherytes is not null)
        {
            foreach (var (id, placeId, aethernetId, enSingular, enPlural) in englishAetherytes)
            {
                if (id == 0)
                    continue;

                var trimmedSingular = enSingular.Trim();
                var trimmedPlural = enPlural.Trim();

                if (!aetheryteById.TryGetValue(id, out var cn))
                {
                    if (aethernetId != 0 && placeNameById.TryGetValue(aethernetId, out var cnAethernet))
                        cn = cnAethernet;
                    else if (placeId != 0 && placeNameById.TryGetValue(placeId, out var cnPlace))
                        cn = cnPlace;

                    if (cn is not null)
                        aetheryteById[id] = cn;
                }

                var bestEn = trimmedSingular.Length > 0
                    ? trimmedSingular
                    : aethernetId != 0 && placeNameEnglishById.TryGetValue(aethernetId, out var enAethernet)
                        ? enAethernet
                        : placeId != 0 && placeNameEnglishById.TryGetValue(placeId, out var enPlace)
                            ? enPlace
                            : trimmedPlural;
                if (bestEn.Length > 0)
                    aetheryteEnglishById.TryAdd(id, bestEn);

                if (cn is null)
                    continue;

                if (trimmedSingular.Length > 0)
                    placeNameByEnglish.TryAdd(NormalizeKey(trimmedSingular), cn);

                if (trimmedPlural.Length > 0)
                    placeNameByEnglish.TryAdd(NormalizeKey(trimmedPlural), cn);
            }
        }

        var housingAethernetById = IndexRawSheet("HousingAethernet", 0);

        if (englishHousingAethernets is not null)
        {
            foreach (var (id, placeId, enName) in englishHousingAethernets)
            {
                if (id == 0)
                    continue;

                string? cn = null;
                if (placeId != 0 && placeNameById.TryGetValue(placeId, out var cnPlace))
                    cn = cnPlace;
                else if (housingAethernetById.TryGetValue(id, out var cnDirect))
                    cn = cnDirect;

                if (cn is null)
                    continue;

                housingAethernetById[id] = cn;
                var effectiveEn = string.IsNullOrWhiteSpace(enName) && placeId != 0
                    ? placeNameEnglishById.GetValueOrDefault(placeId)
                    : enName;
                var key = NormalizeKey(effectiveEn);
                if (key.Length > 0)
                    placeNameByEnglish.TryAdd(key, cn);
            }
        }

        var townById = IndexRawSheet("Town", 0);

        if (englishTowns is not null)
        {
            foreach (var (id, enName) in englishTowns)
            {
                if (id == 0 || !townById.TryGetValue(id, out var cn))
                    continue;

                var key = NormalizeKey(enName);
                if (key.Length > 0)
                    placeNameByEnglish.TryAdd(key, cn);
            }
        }

        var fishingSpotById = new Dictionary<uint, string>();

        if (englishFishingSpots is not null)
        {
            foreach (var (id, placeId, enName) in englishFishingSpots)
            {
                if (id == 0)
                    continue;

                string? cn = null;
                if (placeId != 0 && placeNameById.TryGetValue(placeId, out var cnPlace))
                    cn = cnPlace;

                if (cn is null)
                    continue;

                fishingSpotById[id] = cn;
                var effectiveEn = string.IsNullOrWhiteSpace(enName) && placeId != 0
                    ? placeNameEnglishById.GetValueOrDefault(placeId)
                    : enName;
                var key = NormalizeKey(effectiveEn);
                if (key.Length > 0)
                    placeNameByEnglish.TryAdd(key, cn);
            }
        }

        var gatheringPointById = IndexRawSheet("GatheringPointName", 0, 1);
        var gatheringPointByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (englishGatheringPoints is not null)
        {
            foreach (var (id, enSingular, enPlural) in englishGatheringPoints)
            {
                if (id == 0 || !gatheringPointById.TryGetValue(id, out var cn))
                    continue;

                var singularKey = NormalizeKey(enSingular);
                if (singularKey.Length > 0)
                    gatheringPointByEnglish.TryAdd(singularKey, cn);

                var pluralKey = NormalizeKey(enPlural);
                if (pluralKey.Length > 0)
                {
                    var cnPlural = ResolveCellText("GatheringPointName", id, 1) ?? cn;
                    gatheringPointByEnglish.TryAdd(pluralKey, cnPlural);
                }
            }
        }

        var weatherById = new Dictionary<uint, string>();
        var weatherDescById = new Dictionary<uint, string>();
        var weatherByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var weatherDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rowId in RawLookupHelpers.EnumerateRowIds(primaryRawSheets, fallbackRawSheets, "Weather"))
        {
            var cnName = ResolveCellText("Weather", rowId, 0);
            if (cnName is not null)
                weatherById[rowId] = cnName;

            var cnDesc = ResolveCellText("Weather", rowId, 1);
            if (cnDesc is not null)
                weatherDescById[rowId] = cnDesc;
        }

        if (englishWeathers is not null)
        {
            foreach (var (id, enName, enDesc) in englishWeathers)
            {
                if (id == 0)
                    continue;

                if (weatherById.TryGetValue(id, out var cnName))
                {
                    var nameKey = NormalizeKey(enName);
                    if (nameKey.Length > 0)
                        weatherByEnglish.TryAdd(nameKey, cnName);
                }

                if (weatherDescById.TryGetValue(id, out var cnDesc))
                {
                    var descKey = NormalizeKey(enDesc);
                    if (descKey.Length > 0)
                        weatherDescByEnglish.TryAdd(descKey, cnDesc);
                }
            }
        }

        // Row 0 of ExVersion is "A Realm Reborn", so retain rowId == 0.
        var exVersionById = IndexRawSheet("ExVersion", 0, skipZero: false);
        var exVersionByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (englishExVersions is not null)
        {
            foreach (var (id, enName) in englishExVersions)
            {
                if (!exVersionById.TryGetValue(id, out var cn))
                    continue;

                var key = NormalizeKey(enName);
                if (key.Length > 0)
                    exVersionByEnglish.TryAdd(key, cn);
            }
        }

        return new MapLookup(
            placeNameById,
            placeNameEnglishById,
            aetheryteById,
            aetheryteEnglishById,
            housingAethernetById,
            weatherById,
            weatherDescById,
            fishingSpotById,
            gatheringPointById,
            townById,
            exVersionById,
            placeNameByEnglish,
            weatherByEnglish,
            weatherDescByEnglish,
            gatheringPointByEnglish,
            exVersionByEnglish);
    }

    internal static string NormalizeKey(string? text)
        => WrappedTextNormalizer.NormalizeKey(text);
}
