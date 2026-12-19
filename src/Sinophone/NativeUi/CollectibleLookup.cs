using System.Text;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>Localized and English detail texts for one minion (<c>CompanionTransient</c>) row.</summary>
public readonly record struct CompanionDetailEntry(
    string? Description,
    string? DescriptionEnhanced,
    string? Tooltip,
    string? SpecialActionName,
    string? SpecialActionDescription,
    string? EnglishDescription = null,
    string? EnglishDescriptionEnhanced = null,
    string? EnglishTooltip = null,
    string? EnglishSpecialActionName = null,
    string? EnglishSpecialActionDescription = null);

/// <summary>Localized and English detail texts for one mount (<c>MountTransient</c>) row.</summary>
public readonly record struct MountDetailEntry(
    string? Description,
    string? DescriptionEnhanced,
    string? Tooltip,
    string? EnglishDescription = null,
    string? EnglishDescriptionEnhanced = null,
    string? EnglishTooltip = null);

/// <summary>
/// Dynamic lookup tables for compatible-native (<c>InGameText</c>) rendering of
/// <c>MinionsAndPets</c> and <c>CollectibleNames</c> across <c>MinionNoteBook</c>,
/// <c>MountNoteBook</c>, <c>OrnamentNoteBook</c>, <c>TitleList</c>, <c>Character</c> /
/// <c>CharacterStatus</c>, minion nameplates, and minion target HUD bars.
/// </summary>
/// <remarks>
/// Reads all minion, mount, ornament, title, and character-profile sheets dynamically from
/// installed raw SqPack archives with zero hardcoded row IDs, supporting OpenCC conversion and
/// primary-to-fallback variant filling automatically across future game patches.
/// </remarks>
public sealed class CollectibleLookup
{
    /// <summary>All minion, pet, mount, ornament, title, and character-profile raw EXD sheets.</summary>
    public static readonly IReadOnlyList<string> CollectibleSheetNames =
    [
        "Companion",
        "CompanionTransient",
        "CompanionMove",
        "Pet",
        "MinionRace",
        "MinionSkillType",
        "Mount",
        "MountTransient",
        "Ornament",
        "OrnamentTransient",
        "Title",
        "Race",
        "Tribe",
        "GuardianDeity",
        "OnlineStatus",
    ];

    private static readonly IReadOnlyDictionary<uint, string> EmptyUintMap = new Dictionary<uint, string>();
    private static readonly IReadOnlyDictionary<uint, CompanionDetailEntry> EmptyCompanionDetailMap =
        new Dictionary<uint, CompanionDetailEntry>();
    private static readonly IReadOnlyDictionary<uint, MountDetailEntry> EmptyMountDetailMap =
        new Dictionary<uint, MountDetailEntry>();
    private static readonly IReadOnlyDictionary<string, string> EmptyStringMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static CollectibleLookup Empty { get; } = new(
        EmptyUintMap,
        EmptyUintMap,
        EmptyCompanionDetailMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyMountDetailMap,
        EmptyStringMap,
        EmptyUintMap,
        EmptyUintMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap,
        EmptyStringMap);

    private readonly IReadOnlyDictionary<uint, string> _companionNameById;
    private readonly IReadOnlyDictionary<uint, string> _companionEnglishById;
    private readonly IReadOnlyDictionary<uint, CompanionDetailEntry> _companionDetailById;
    private readonly IReadOnlyDictionary<string, string> _companionNameByEnglish;
    private readonly IReadOnlyDictionary<string, string> _minionTextByEnglish;

    private readonly IReadOnlyDictionary<uint, string> _mountNameById;
    private readonly IReadOnlyDictionary<uint, string> _mountEnglishById;
    private readonly IReadOnlyDictionary<uint, MountDetailEntry> _mountDetailById;
    private readonly IReadOnlyDictionary<string, string> _mountNameByEnglish;

    private readonly IReadOnlyDictionary<uint, string> _ornamentNameById;
    private readonly IReadOnlyDictionary<uint, string> _ornamentDescById;
    private readonly IReadOnlyDictionary<string, string> _ornamentNameByEnglish;

    private readonly IReadOnlyDictionary<string, string> _titleMasculineByEnglish;
    private readonly IReadOnlyDictionary<string, string> _titleFeminineByEnglish;
    private readonly IReadOnlyDictionary<string, string> _characterCollectibleByEnglish;
    private readonly IReadOnlyDictionary<string, string> _collectibleTextByEnglish;

    private CollectibleLookup(
        IReadOnlyDictionary<uint, string> companionNameById,
        IReadOnlyDictionary<uint, string> companionEnglishById,
        IReadOnlyDictionary<uint, CompanionDetailEntry> companionDetailById,
        IReadOnlyDictionary<string, string> companionNameByEnglish,
        IReadOnlyDictionary<string, string> minionTextByEnglish,
        IReadOnlyDictionary<uint, string> mountNameById,
        IReadOnlyDictionary<uint, string> mountEnglishById,
        IReadOnlyDictionary<uint, MountDetailEntry> mountDetailById,
        IReadOnlyDictionary<string, string> mountNameByEnglish,
        IReadOnlyDictionary<uint, string> ornamentNameById,
        IReadOnlyDictionary<uint, string> ornamentDescById,
        IReadOnlyDictionary<string, string> ornamentNameByEnglish,
        IReadOnlyDictionary<string, string> titleMasculineByEnglish,
        IReadOnlyDictionary<string, string> titleFeminineByEnglish,
        IReadOnlyDictionary<string, string> characterCollectibleByEnglish,
        IReadOnlyDictionary<string, string> collectibleTextByEnglish)
    {
        _companionNameById = companionNameById;
        _companionEnglishById = companionEnglishById;
        _companionDetailById = companionDetailById;
        _companionNameByEnglish = companionNameByEnglish;
        _minionTextByEnglish = minionTextByEnglish;
        _mountNameById = mountNameById;
        _mountEnglishById = mountEnglishById;
        _mountDetailById = mountDetailById;
        _mountNameByEnglish = mountNameByEnglish;
        _ornamentNameById = ornamentNameById;
        _ornamentDescById = ornamentDescById;
        _ornamentNameByEnglish = ornamentNameByEnglish;
        _titleMasculineByEnglish = titleMasculineByEnglish;
        _titleFeminineByEnglish = titleFeminineByEnglish;
        _characterCollectibleByEnglish = characterCollectibleByEnglish;
        _collectibleTextByEnglish = collectibleTextByEnglish;
    }

    public int CompanionCount => _companionNameById.Count;
    public int CompanionDetailCount => _companionDetailById.Count;
    public int MountCount => _mountNameById.Count;
    public int MountDetailCount => _mountDetailById.Count;
    public int OrnamentCount => _ornamentNameById.Count;
    public int TitleCount => Math.Max(_titleMasculineByEnglish.Count, _titleFeminineByEnglish.Count);
    public int MinionTextCount => _minionTextByEnglish.Count;
    public int CollectibleTextCount => _collectibleTextByEnglish.Count;

    public bool TryResolveCompanionById(uint rowId, out string chineseName, out string? englishName)
    {
        if (rowId != 0 && _companionNameById.TryGetValue(rowId, out var cn))
        {
            chineseName = cn;
            englishName = _companionEnglishById.GetValueOrDefault(rowId);
            return true;
        }

        chineseName = string.Empty;
        englishName = null;
        return false;
    }

    public bool TryResolveCompanionDetailById(uint rowId, out CompanionDetailEntry detail)
    {
        if (rowId != 0 && _companionDetailById.TryGetValue(rowId, out detail))
            return true;

        detail = default;
        return false;
    }

    internal static string NormalizeKey(string? text)
        => WrappedTextNormalizer.NormalizeKey(text);

    public bool TryResolveCompanionByEnglish(string? englishName, out string chineseName)
        => TryResolveSingleMap(_companionNameByEnglish, englishName, out chineseName);

    public bool TryResolveMinionTextByEnglish(string? englishText, out string chineseText)
    {
        var key = NormalizeKey(englishText);
        if (TryResolveMinionKey(key, out chineseText))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishText, key, out var fallbackKey)
            && TryResolveMinionKey(fallbackKey, out chineseText))
        {
            return true;
        }

        chineseText = string.Empty;
        return false;
    }

    public bool TryResolveMountById(uint rowId, out string chineseName, out string? englishName)
    {
        if (rowId != 0 && _mountNameById.TryGetValue(rowId, out var cn))
        {
            chineseName = cn;
            englishName = _mountEnglishById.GetValueOrDefault(rowId);
            return true;
        }

        chineseName = string.Empty;
        englishName = null;
        return false;
    }

    public bool TryResolveMountDetailById(uint rowId, out MountDetailEntry detail)
    {
        if (rowId != 0 && _mountDetailById.TryGetValue(rowId, out detail))
            return true;

        detail = default;
        return false;
    }

    public bool TryResolveMountByEnglish(string? englishName, out string chineseName)
        => TryResolveSingleMap(_mountNameByEnglish, englishName, out chineseName);

    public bool TryResolveOrnamentById(uint rowId, out string chineseName, out string? description)
    {
        if (rowId != 0 && _ornamentNameById.TryGetValue(rowId, out var cn))
        {
            chineseName = cn;
            description = _ornamentDescById.GetValueOrDefault(rowId);
            return true;
        }

        chineseName = string.Empty;
        description = null;
        return false;
    }

    public bool TryResolveOrnamentByEnglish(string? englishName, out string chineseName)
        => TryResolveSingleMap(_ornamentNameByEnglish, englishName, out chineseName);

    public bool TryResolveTitleByEnglish(string? englishTitle, out string chineseTitle, bool isFemale = false)
        => TryResolveSingleMap(TitleMapFor(isFemale), englishTitle, out chineseTitle);

    /// <summary>
    /// Resolves <c>Title</c>, <c>Race</c>, <c>Tribe</c>, <c>GuardianDeity</c>, or
    /// <c>OnlineStatus</c> strings displayed on <c>Character</c> / <c>CharacterStatus</c>.
    /// </summary>
    public bool TryResolveCharacterCollectibleByEnglish(
        string? englishText,
        out string chineseText,
        bool isFemale = false)
    {
        var key = NormalizeKey(englishText);
        if (TryResolveCharacterCollectibleKey(key, isFemale, out chineseText))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishText, key, out var fallbackKey)
            && TryResolveCharacterCollectibleKey(fallbackKey, isFemale, out chineseText))
        {
            return true;
        }

        chineseText = string.Empty;
        return false;
    }

    public bool TryResolveCollectibleTextByEnglish(
        string? englishText,
        out string chineseText,
        bool isFemale = false)
    {
        var key = NormalizeKey(englishText);
        if (TryResolveCollectibleKey(key, isFemale, out chineseText))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishText, key, out var fallbackKey)
            && TryResolveCollectibleKey(fallbackKey, isFemale, out chineseText))
        {
            return true;
        }

        chineseText = string.Empty;
        return false;
    }

    private IReadOnlyDictionary<string, string> TitleMapFor(bool isFemale)
        => isFemale ? _titleFeminineByEnglish : _titleMasculineByEnglish;

    private static bool TryResolveSingleMap(
        IReadOnlyDictionary<string, string> map,
        string? englishText,
        out string chineseText)
    {
        var key = NormalizeKey(englishText);
        if (key.Length > 0 && map.TryGetValue(key, out var cn))
        {
            chineseText = cn;
            return true;
        }

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishText, key, out var fallbackKey)
            && map.TryGetValue(fallbackKey, out cn))
        {
            chineseText = cn;
            return true;
        }

        chineseText = string.Empty;
        return false;
    }

    private bool TryResolveMinionKey(string key, out string chineseText)
    {
        if (key.Length > 0)
        {
            if (_companionNameByEnglish.TryGetValue(key, out var cnName))
            {
                chineseText = cnName;
                return true;
            }

            if (_minionTextByEnglish.TryGetValue(key, out var cnText))
            {
                chineseText = cnText;
                return true;
            }
        }

        chineseText = string.Empty;
        return false;
    }

    private bool TryResolveCharacterCollectibleKey(string key, bool isFemale, out string chineseText)
    {
        if (key.Length > 0)
        {
            if (TitleMapFor(isFemale).TryGetValue(key, out var cnTitle))
            {
                chineseText = cnTitle;
                return true;
            }

            if (_characterCollectibleByEnglish.TryGetValue(key, out var cnChar))
            {
                chineseText = cnChar;
                return true;
            }
        }

        chineseText = string.Empty;
        return false;
    }

    private bool TryResolveCollectibleKey(string key, bool isFemale, out string chineseText)
    {
        if (key.Length > 0)
        {
            if (_mountNameByEnglish.TryGetValue(key, out var cnMount))
            {
                chineseText = cnMount;
                return true;
            }

            if (_ornamentNameByEnglish.TryGetValue(key, out var cnOrnament))
            {
                chineseText = cnOrnament;
                return true;
            }

            if (TitleMapFor(isFemale).TryGetValue(key, out var cnTitle))
            {
                chineseText = cnTitle;
                return true;
            }

            if (_collectibleTextByEnglish.TryGetValue(key, out var cnText))
            {
                chineseText = cnText;
                return true;
            }
        }

        chineseText = string.Empty;
        return false;
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static CollectibleLookup BuildFromDataManager(
        IDataManager dataManager,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
    {
        var companions = ReadTwoCol<Companion>(dataManager, static r => (r.Singular.ExtractText(), r.Plural.ExtractText()));
        var companionTransients = ReadFiveCol<CompanionTransient>(
            dataManager,
            static r => (
                r.Description.ExtractText(),
                r.DescriptionEnhanced.ExtractText(),
                r.Tooltip.ExtractText(),
                r.SpecialActionName.ExtractText(),
                r.SpecialActionDescription.ExtractText()));
        var companionMoves = ReadSingleCol<CompanionMove>(dataManager, static r => r.Name.ExtractText());
        var pets = ReadSingleCol<Pet>(dataManager, static r => r.Name.ExtractText());
        var minionRaces = ReadSingleCol<MinionRace>(dataManager, static r => r.Name.ExtractText());
        var minionSkillTypes = ReadSingleCol<MinionSkillType>(dataManager, static r => r.Name.ExtractText());

        var mounts = ReadTwoCol<Mount>(dataManager, static r => (r.Singular.ExtractText(), r.Plural.ExtractText()));
        var mountTransients = ReadThreeCol<MountTransient>(
            dataManager,
            static r => (
                r.Description.ExtractText(),
                r.DescriptionEnhanced.ExtractText(),
                r.Tooltip.ExtractText()));
        var ornaments = ReadTwoCol<Ornament>(dataManager, static r => (r.Singular.ExtractText(), r.Plural.ExtractText()));
        var ornamentTransients = ReadSingleCol<OrnamentTransient>(dataManager, static r => r.Text.ExtractText());

        var titles = ReadTwoCol<Title>(dataManager, static r => (r.Masculine.ExtractText(), r.Feminine.ExtractText()));
        var races = ReadTwoCol<Race>(dataManager, static r => (r.Masculine.ExtractText(), r.Feminine.ExtractText()));
        var tribes = ReadTwoCol<Tribe>(dataManager, static r => (r.Masculine.ExtractText(), r.Feminine.ExtractText()));
        var deities = ReadTwoCol<GuardianDeity>(dataManager, static r => (r.Name.ExtractText(), r.Description.ExtractText()));
        var onlineStatuses = ReadSingleCol<OnlineStatus>(dataManager, static r => r.Name.ExtractText());

        return Build(
            primaryVariant,
            conversion,
            primaryRawSheets,
            fallbackRawSheets,
            englishCompanions: companions,
            englishCompanionTransients: companionTransients,
            englishCompanionMoves: companionMoves,
            englishPets: pets,
            englishMinionRaces: minionRaces,
            englishMinionSkillTypes: minionSkillTypes,
            englishMounts: mounts,
            englishMountTransients: mountTransients,
            englishOrnaments: ornaments,
            englishOrnamentTransients: ornamentTransients,
            englishTitles: titles,
            englishRaces: races,
            englishTribes: tribes,
            englishGuardianDeities: deities,
            englishOnlineStatuses: onlineStatuses);
    }

    public static CollectibleLookup Build(
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets = null,
        IReadOnlyList<(uint Id, string Singular, string Plural)>? englishCompanions = null,
        IReadOnlyList<(uint Id, string Description, string DescriptionEnhanced, string Tooltip, string SpecialActionName, string SpecialActionDescription)>? englishCompanionTransients = null,
        IReadOnlyList<(uint Id, string Name)>? englishCompanionMoves = null,
        IReadOnlyList<(uint Id, string Name)>? englishPets = null,
        IReadOnlyList<(uint Id, string Name)>? englishMinionRaces = null,
        IReadOnlyList<(uint Id, string Name)>? englishMinionSkillTypes = null,
        IReadOnlyList<(uint Id, string Singular, string Plural)>? englishMounts = null,
        IReadOnlyList<(uint Id, string Description, string DescriptionEnhanced, string Tooltip)>? englishMountTransients = null,
        IReadOnlyList<(uint Id, string Singular, string Plural)>? englishOrnaments = null,
        IReadOnlyList<(uint Id, string Text)>? englishOrnamentTransients = null,
        IReadOnlyList<(uint Id, string Masculine, string Feminine)>? englishTitles = null,
        IReadOnlyList<(uint Id, string Masculine, string Feminine)>? englishRaces = null,
        IReadOnlyList<(uint Id, string Masculine, string Feminine)>? englishTribes = null,
        IReadOnlyList<(uint Id, string Name, string Description)>? englishGuardianDeities = null,
        IReadOnlyList<(uint Id, string Name)>? englishOnlineStatuses = null)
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

        IEnumerable<uint> AllRowIds(string sheet)
        {
            var seen = new HashSet<uint>();
            if (primaryRawSheets is not null && primaryRawSheets.TryGetValue(sheet, out var pMap))
            {
                foreach (var id in pMap.Keys)
                {
                    if (id != 0 && seen.Add(id))
                        yield return id;
                }
            }

            if (fallbackRawSheets is not null && fallbackRawSheets.TryGetValue(sheet, out var fMap))
            {
                foreach (var id in fMap.Keys)
                {
                    if (id != 0 && seen.Add(id))
                        yield return id;
                }
            }
        }

        static void TryAddText(Dictionary<string, string> map, string? english, string? chinese)
        {
            if (string.IsNullOrWhiteSpace(english) || string.IsNullOrWhiteSpace(chinese))
                return;

            var key = NormalizeKey(english);
            if (key.Length > 0)
                map.TryAdd(key, chinese);
        }

        // 1. Companion (slot 0 = Singular, slot 1 = Plural)
        var companionNameById = new Dictionary<uint, string>();
        var companionPluralById = new Dictionary<uint, string>();
        var companionEnglishById = new Dictionary<uint, string>();
        var companionNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var minionTextByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rowId in AllRowIds("Companion"))
        {
            var singular = ResolveCellText("Companion", rowId, 0);
            var plural = ResolveCellText("Companion", rowId, 1);
            var best = singular ?? plural;
            if (best is not null)
                companionNameById[rowId] = best;
            if (plural is not null)
                companionPluralById[rowId] = plural;
        }

        if (englishCompanions is not null)
        {
            foreach (var (id, enSingular, enPlural) in englishCompanions)
            {
                if (id == 0)
                    continue;

                var bestEn = !string.IsNullOrWhiteSpace(enSingular) ? enSingular.Trim() : enPlural.Trim();
                if (bestEn.Length > 0)
                    companionEnglishById.TryAdd(id, bestEn);

                if (companionNameById.TryGetValue(id, out var cnSingular))
                {
                    TryAddText(companionNameByEnglish, enSingular, cnSingular);
                    TryAddText(companionNameByEnglish, enPlural, companionPluralById.GetValueOrDefault(id) ?? cnSingular);
                }
            }
        }

        // 2. CompanionTransient (0=Description, 1=DescriptionEnhanced, 2=Tooltip, 3=SpecialActionName, 4=SpecialActionDescription)
        var companionDetailById = new Dictionary<uint, CompanionDetailEntry>();
        foreach (var rowId in AllRowIds("CompanionTransient"))
        {
            var desc = ResolveCellText("CompanionTransient", rowId, 0);
            var descEnh = ResolveCellText("CompanionTransient", rowId, 1);
            var tooltip = ResolveCellText("CompanionTransient", rowId, 2);
            var spName = ResolveCellText("CompanionTransient", rowId, 3);
            var spDesc = ResolveCellText("CompanionTransient", rowId, 4);
            if (desc is not null || descEnh is not null || tooltip is not null || spName is not null || spDesc is not null)
                companionDetailById[rowId] = new CompanionDetailEntry(desc, descEnh, tooltip, spName, spDesc);
        }

        if (englishCompanionTransients is not null)
        {
            foreach (var (id, enDesc, enDescEnh, enTooltip, enSpName, enSpDesc) in englishCompanionTransients)
            {
                if (!companionDetailById.TryGetValue(id, out var detail))
                    continue;

                companionDetailById[id] = detail with
                {
                    EnglishDescription = string.IsNullOrWhiteSpace(enDesc) ? null : enDesc,
                    EnglishDescriptionEnhanced = string.IsNullOrWhiteSpace(enDescEnh) ? null : enDescEnh,
                    EnglishTooltip = string.IsNullOrWhiteSpace(enTooltip) ? null : enTooltip,
                    EnglishSpecialActionName = string.IsNullOrWhiteSpace(enSpName) ? null : enSpName,
                    EnglishSpecialActionDescription = string.IsNullOrWhiteSpace(enSpDesc) ? null : enSpDesc,
                };

                TryAddText(minionTextByEnglish, enDesc, detail.Description);
                TryAddText(minionTextByEnglish, enDescEnh, detail.DescriptionEnhanced);
                TryAddText(minionTextByEnglish, enTooltip, detail.Tooltip);
                TryAddText(minionTextByEnglish, enSpName, detail.SpecialActionName);
                TryAddText(minionTextByEnglish, enSpDesc, detail.SpecialActionDescription);
            }
        }

        // 3. CompanionMove, Pet, MinionRace, MinionSkillType (all slot 0)
        void IndexSingleMinionSheet(string sheetName, IReadOnlyList<(uint Id, string Name)>? englishRows)
        {
            if (englishRows is null)
                return;

            foreach (var (id, en) in englishRows)
            {
                if (id == 0)
                    continue;

                var cn = ResolveCellText(sheetName, id, 0);
                TryAddText(minionTextByEnglish, en, cn);
            }
        }

        IndexSingleMinionSheet("CompanionMove", englishCompanionMoves);
        IndexSingleMinionSheet("Pet", englishPets);
        IndexSingleMinionSheet("MinionRace", englishMinionRaces);
        IndexSingleMinionSheet("MinionSkillType", englishMinionSkillTypes);

        // 4. Mount (slot 0 = Singular, slot 1 = Plural) & MountTransient (0=Description, 1=DescriptionEnhanced, 2=Tooltip)
        var mountNameById = new Dictionary<uint, string>();
        var mountPluralById = new Dictionary<uint, string>();
        var mountEnglishById = new Dictionary<uint, string>();
        var mountNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var collectibleTextByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rowId in AllRowIds("Mount"))
        {
            var singular = ResolveCellText("Mount", rowId, 0);
            var plural = ResolveCellText("Mount", rowId, 1);
            var best = singular ?? plural;
            if (best is not null)
                mountNameById[rowId] = best;
            if (plural is not null)
                mountPluralById[rowId] = plural;
        }

        if (englishMounts is not null)
        {
            foreach (var (id, enSingular, enPlural) in englishMounts)
            {
                if (id == 0)
                    continue;

                var bestEn = !string.IsNullOrWhiteSpace(enSingular) ? enSingular.Trim() : enPlural.Trim();
                if (bestEn.Length > 0)
                    mountEnglishById.TryAdd(id, bestEn);

                if (mountNameById.TryGetValue(id, out var cnSingular))
                {
                    TryAddText(mountNameByEnglish, enSingular, cnSingular);
                    TryAddText(mountNameByEnglish, enPlural, mountPluralById.GetValueOrDefault(id) ?? cnSingular);
                }
            }
        }

        var mountDetailById = new Dictionary<uint, MountDetailEntry>();
        foreach (var rowId in AllRowIds("MountTransient"))
        {
            var desc = ResolveCellText("MountTransient", rowId, 0);
            var descEnh = ResolveCellText("MountTransient", rowId, 1);
            var tooltip = ResolveCellText("MountTransient", rowId, 2);
            if (desc is not null || descEnh is not null || tooltip is not null)
                mountDetailById[rowId] = new MountDetailEntry(desc, descEnh, tooltip);
        }

        if (englishMountTransients is not null)
        {
            foreach (var (id, enDesc, enDescEnh, enTooltip) in englishMountTransients)
            {
                if (!mountDetailById.TryGetValue(id, out var detail))
                    continue;

                mountDetailById[id] = detail with
                {
                    EnglishDescription = string.IsNullOrWhiteSpace(enDesc) ? null : enDesc,
                    EnglishDescriptionEnhanced = string.IsNullOrWhiteSpace(enDescEnh) ? null : enDescEnh,
                    EnglishTooltip = string.IsNullOrWhiteSpace(enTooltip) ? null : enTooltip,
                };

                TryAddText(collectibleTextByEnglish, enDesc, detail.Description);
                TryAddText(collectibleTextByEnglish, enDescEnh, detail.DescriptionEnhanced);
                TryAddText(collectibleTextByEnglish, enTooltip, detail.Tooltip);
            }
        }

        // 5. Ornament (slot 0 = Singular, slot 1 = Plural) & OrnamentTransient (slot 0 = Text)
        var ornamentNameById = new Dictionary<uint, string>();
        var ornamentPluralById = new Dictionary<uint, string>();
        var ornamentDescById = new Dictionary<uint, string>();
        var ornamentNameByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rowId in AllRowIds("Ornament"))
        {
            var singular = ResolveCellText("Ornament", rowId, 0);
            var plural = ResolveCellText("Ornament", rowId, 1);
            var best = singular ?? plural;
            if (best is not null)
                ornamentNameById[rowId] = best;
            if (plural is not null)
                ornamentPluralById[rowId] = plural;
        }

        if (englishOrnaments is not null)
        {
            foreach (var (id, enSingular, enPlural) in englishOrnaments)
            {
                if (id != 0 && ornamentNameById.TryGetValue(id, out var cnSingular))
                {
                    TryAddText(ornamentNameByEnglish, enSingular, cnSingular);
                    TryAddText(ornamentNameByEnglish, enPlural, ornamentPluralById.GetValueOrDefault(id) ?? cnSingular);
                }
            }
        }

        foreach (var rowId in AllRowIds("OrnamentTransient"))
        {
            var desc = ResolveCellText("OrnamentTransient", rowId, 0);
            if (desc is not null)
                ornamentDescById[rowId] = desc;
        }

        if (englishOrnamentTransients is not null)
        {
            foreach (var (id, enText) in englishOrnamentTransients)
            {
                if (id != 0 && ornamentDescById.TryGetValue(id, out var cnDesc))
                    TryAddText(collectibleTextByEnglish, enText, cnDesc);
            }
        }

        // 6. Title (slot 0 = Masculine, slot 1 = Feminine)
        // Keep masculine and feminine maps separate so gender-neutral English titles whose Chinese
        // translations differ by gender resolve to the local player's gender instead of dropping slot 1.
        var titleMasculineByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var titleFeminineByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (englishTitles is not null)
        {
            foreach (var (id, enMasc, enFem) in englishTitles)
            {
                if (id == 0)
                    continue;

                var cnMasc = ResolveCellText("Title", id, 0);
                var cnFem = ResolveCellText("Title", id, 1) ?? cnMasc;
                cnMasc ??= cnFem;

                TryAddText(titleMasculineByEnglish, enMasc, cnMasc);
                TryAddText(titleMasculineByEnglish, enFem, cnFem);

                TryAddText(titleFeminineByEnglish, enFem, cnFem);
                TryAddText(titleFeminineByEnglish, enMasc, cnMasc);
            }
        }

        // 7. Race, Tribe, GuardianDeity, OnlineStatus -> character collectibles + general collectible text
        var characterCollectibleByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexTwoColCollectible(string sheetName, IReadOnlyList<(uint Id, string Col0, string Col1)>? englishRows, bool fallbackCol1ToCol0)
        {
            if (englishRows is null)
                return;

            foreach (var (id, en0, en1) in englishRows)
            {
                if (id == 0)
                    continue;

                var cn0 = ResolveCellText(sheetName, id, 0);
                var cn1 = ResolveCellText(sheetName, id, 1);
                if (fallbackCol1ToCol0)
                {
                    cn1 ??= cn0;
                    cn0 ??= cn1;
                }

                TryAddText(characterCollectibleByEnglish, en0, cn0);
                TryAddText(collectibleTextByEnglish, en0, cn0);
                TryAddText(characterCollectibleByEnglish, en1, cn1);
                TryAddText(collectibleTextByEnglish, en1, cn1);
            }
        }

        IndexTwoColCollectible("Race", englishRaces, fallbackCol1ToCol0: true);
        IndexTwoColCollectible("Tribe", englishTribes, fallbackCol1ToCol0: true);
        IndexTwoColCollectible("GuardianDeity", englishGuardianDeities, fallbackCol1ToCol0: false);

        if (englishOnlineStatuses is not null)
        {
            foreach (var (id, en) in englishOnlineStatuses)
            {
                if (id == 0)
                    continue;

                var cn = ResolveCellText("OnlineStatus", id, 0);
                TryAddText(characterCollectibleByEnglish, en, cn);
                TryAddText(collectibleTextByEnglish, en, cn);
            }
        }

        return new CollectibleLookup(
            companionNameById,
            companionEnglishById,
            companionDetailById,
            companionNameByEnglish,
            minionTextByEnglish,
            mountNameById,
            mountEnglishById,
            mountDetailById,
            mountNameByEnglish,
            ornamentNameById,
            ornamentDescById,
            ornamentNameByEnglish,
            titleMasculineByEnglish,
            titleFeminineByEnglish,
            characterCollectibleByEnglish,
            collectibleTextByEnglish);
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

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    private static List<(uint Id, string Col0, string Col1, string Col2, string Col3, string Col4)> ReadFiveCol<T>(
        IDataManager dataManager,
        Func<T, (string Col0, string Col1, string Col2, string Col3, string Col4)> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint, string, string, string, string, string)>(sheet.Count);
        foreach (var row in sheet)
        {
            var (c0, c1, c2, c3, c4) = selector(row);
            if (!string.IsNullOrWhiteSpace(c0)
                || !string.IsNullOrWhiteSpace(c1)
                || !string.IsNullOrWhiteSpace(c2)
                || !string.IsNullOrWhiteSpace(c3)
                || !string.IsNullOrWhiteSpace(c4))
            {
                list.Add((row.RowId, c0, c1, c2, c3, c4));
            }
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
