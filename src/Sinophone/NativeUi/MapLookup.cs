using System.Text;
using Lumina.Excel.Sheets;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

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
    {
        var key = NormalizeKey(englishText);
        if (key.Length == 0)
        {
            value = string.Empty;
            return false;
        }

        if (map.TryGetValue(key, out var found))
        {
            value = found;
            return true;
        }

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishText, key, out var softHyphenKey)
            && map.TryGetValue(softHyphenKey, out found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static MapLookup BuildFromDataManager(
        IDataManager dataManager,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
    {
        var places = new List<(uint Id, string Name, string NameNoArticle)>();
        var placeSheet = dataManager.GetExcelSheet<PlaceName>();
        if (placeSheet is not null)
        {
            foreach (var row in placeSheet)
            {
                var name = row.Name.ExtractText();
                var noArticle = row.NameNoArticle.ExtractText();
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(noArticle))
                    places.Add((row.RowId, name, noArticle));
            }
        }

        var aetherytes = new List<(uint Id, uint PlaceNameId, uint AethernetNameId, string Singular, string Plural)>();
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
                    aetherytes.Add((row.RowId, placeId, aethernetId, singular, plural));
                }
            }
        }

        var housingAethernets = new List<(uint Id, uint PlaceNameId, string Name)>();
        var housingSheet = dataManager.GetExcelSheet<HousingAethernet>();
        if (housingSheet is not null)
        {
            foreach (var row in housingSheet)
            {
                var placeId = row.PlaceName.RowId;
                var placeName = row.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty;
                if (placeId != 0 || !string.IsNullOrWhiteSpace(placeName))
                    housingAethernets.Add((row.RowId, placeId, placeName));
            }
        }

        var weathers = new List<(uint Id, string Name, string Description)>();
        var weatherSheet = dataManager.GetExcelSheet<Weather>();
        if (weatherSheet is not null)
        {
            foreach (var row in weatherSheet)
            {
                var name = row.Name.ExtractText();
                var desc = row.Description.ExtractText();
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(desc))
                    weathers.Add((row.RowId, name, desc));
            }
        }

        var fishingSpots = new List<(uint Id, uint PlaceNameId, string Name)>();
        var fishingSheet = dataManager.GetExcelSheet<FishingSpot>();
        if (fishingSheet is not null)
        {
            foreach (var row in fishingSheet)
            {
                var placeId = row.PlaceName.RowId != 0
                    ? row.PlaceName.RowId
                    : row.PlaceNameSub.RowId != 0
                        ? row.PlaceNameSub.RowId
                        : row.PlaceNameMain.RowId;
                var spotName = row.PlaceName.ValueNullable?.Name.ExtractText();
                if (string.IsNullOrWhiteSpace(spotName))
                    spotName = row.PlaceNameSub.ValueNullable?.Name.ExtractText();
                if (string.IsNullOrWhiteSpace(spotName))
                    spotName = row.PlaceNameMain.ValueNullable?.Name.ExtractText();

                if (placeId != 0 || !string.IsNullOrWhiteSpace(spotName))
                    fishingSpots.Add((row.RowId, placeId, spotName ?? string.Empty));
            }
        }

        var gatheringPoints = new List<(uint Id, string Singular, string Plural)>();
        var gatheringSheet = dataManager.GetExcelSheet<GatheringPointName>();
        if (gatheringSheet is not null)
        {
            foreach (var row in gatheringSheet)
            {
                var singular = row.Singular.ExtractText();
                var plural = row.Plural.ExtractText();
                if (!string.IsNullOrWhiteSpace(singular) || !string.IsNullOrWhiteSpace(plural))
                    gatheringPoints.Add((row.RowId, singular, plural));
            }
        }

        var towns = new List<(uint Id, string Name)>();
        var townSheet = dataManager.GetExcelSheet<Town>();
        if (townSheet is not null)
        {
            foreach (var row in townSheet)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    towns.Add((row.RowId, name));
            }
        }

        var exVersions = new List<(uint Id, string Name)>();
        var exVersionSheet = dataManager.GetExcelSheet<ExVersion>();
        if (exVersionSheet is not null)
        {
            foreach (var row in exVersionSheet)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    exVersions.Add((row.RowId, name));
            }
        }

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

        // 1. PlaceName: EXH string slots 0 = Name, 1 = NameNoArticle.
        var placeNameById = new Dictionary<uint, string>();
        var placeNameEnglishById = new Dictionary<uint, string>();
        var placeNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexRawPlaces(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("PlaceName", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0 || placeNameById.ContainsKey(rowId))
                    continue;

                var cn = ResolveCellText("PlaceName", rowId, 0)
                         ?? ResolveCellText("PlaceName", rowId, 1);
                if (cn is not null)
                    placeNameById[rowId] = cn;
            }
        }

        IndexRawPlaces(primaryRawSheets);
        IndexRawPlaces(fallbackRawSheets);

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

        // 2. Aetheryte: EXH string slots 0 = Singular, 1 = Plural, plus PlaceName / AethernetName refs.
        var aetheryteById = new Dictionary<uint, string>();
        var aetheryteEnglishById = new Dictionary<uint, string>();

        void IndexRawAetherytes(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("Aetheryte", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0 || aetheryteById.ContainsKey(rowId))
                    continue;

                var cn = ResolveCellText("Aetheryte", rowId, 0)
                         ?? ResolveCellText("Aetheryte", rowId, 1);
                if (cn is not null)
                    aetheryteById[rowId] = cn;
            }
        }

        IndexRawAetherytes(primaryRawSheets);
        IndexRawAetherytes(fallbackRawSheets);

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

        // 3. HousingAethernet: links RowId -> PlaceName (and supports direct raw col 0 if present).
        var housingAethernetById = new Dictionary<uint, string>();

        void IndexRawHousingAethernet(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("HousingAethernet", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0 || housingAethernetById.ContainsKey(rowId))
                    continue;

                var cn = ResolveCellText("HousingAethernet", rowId, 0);
                if (cn is not null)
                    housingAethernetById[rowId] = cn;
            }
        }

        IndexRawHousingAethernet(primaryRawSheets);
        IndexRawHousingAethernet(fallbackRawSheets);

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
                var key = NormalizeKey(enName);
                if (key.Length > 0)
                    placeNameByEnglish.TryAdd(key, cn);
            }
        }

        // 4. Town: EXH string slot 0 = Name.
        var townById = new Dictionary<uint, string>();

        void IndexRawTowns(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("Town", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0 || townById.ContainsKey(rowId))
                    continue;

                var cn = ResolveCellText("Town", rowId, 0);
                if (cn is not null)
                    townById[rowId] = cn;
            }
        }

        IndexRawTowns(primaryRawSheets);
        IndexRawTowns(fallbackRawSheets);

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

        // 5. FishingSpot: links RowId -> PlaceName (falls back to raw slot 0 only when unlinked).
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
                else if (placeId == 0)
                    cn = ResolveCellText("FishingSpot", id, 0);

                if (cn is null)
                    continue;

                fishingSpotById[id] = cn;
                var key = NormalizeKey(enName);
                if (key.Length > 0)
                    placeNameByEnglish.TryAdd(key, cn);
            }
        }

        // 6. GatheringPointName: EXH string slots 0 = Singular, 1 = Plural.
        var gatheringPointById = new Dictionary<uint, string>();
        var gatheringPointByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexRawGatheringPoints(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("GatheringPointName", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0 || gatheringPointById.ContainsKey(rowId))
                    continue;

                var cn = ResolveCellText("GatheringPointName", rowId, 0)
                         ?? ResolveCellText("GatheringPointName", rowId, 1);
                if (cn is not null)
                    gatheringPointById[rowId] = cn;
            }
        }

        IndexRawGatheringPoints(primaryRawSheets);
        IndexRawGatheringPoints(fallbackRawSheets);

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

        // 7. Weather: EXH string slots 0 = Name, 1 = Description.
        var weatherById = new Dictionary<uint, string>();
        var weatherDescById = new Dictionary<uint, string>();
        var weatherByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var weatherDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexRawWeathers(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("Weather", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (rowId == 0)
                    continue;

                if (!weatherById.ContainsKey(rowId))
                {
                    var cnName = ResolveCellText("Weather", rowId, 0);
                    if (cnName is not null)
                        weatherById[rowId] = cnName;
                }

                if (!weatherDescById.ContainsKey(rowId))
                {
                    var cnDesc = ResolveCellText("Weather", rowId, 1);
                    if (cnDesc is not null)
                        weatherDescById[rowId] = cnDesc;
                }
            }
        }

        IndexRawWeathers(primaryRawSheets);
        IndexRawWeathers(fallbackRawSheets);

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

        // 8. ExVersion: EXH string slot 0 = Name (row 0 is "A Realm Reborn", so keep rowId == 0).
        var exVersionById = new Dictionary<uint, string>();
        var exVersionByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexRawExVersions(IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? raw)
        {
            if (raw is null || !raw.TryGetValue("ExVersion", out var map))
                return;

            foreach (var rowId in map.Keys)
            {
                if (exVersionById.ContainsKey(rowId))
                    continue;

                var cn = ResolveCellText("ExVersion", rowId, 0);
                if (cn is not null)
                    exVersionById[rowId] = cn;
            }
        }

        IndexRawExVersions(primaryRawSheets);
        IndexRawExVersions(fallbackRawSheets);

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
