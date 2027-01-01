using System.Text;
using Dalamud.Game.Gui;
using Lumina.Text;
using Lumina.Text.Parse;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Native;

namespace Sinophone.NativeUi;

public readonly record struct ActionTooltipResult(
    string FormattedName,
    byte[]? EncodedDescriptionUtf8,
    string? ChineseName = null);

public readonly record struct StatusLookupEntry(
    string ChineseName,
    string CleanDescription);

public sealed record NativeSurfaceExtraSheets(
    IReadOnlySet<uint>? PlayerActionIds = null,
    IReadOnlyList<(uint Id, string Name)>? BuddyActions = null,
    IReadOnlyList<(uint Id, string Name)>? CraftActions = null,
    IReadOnlyList<(uint Id, string Name)>? ExtraCommands = null,
    IReadOnlyList<(uint Id, string Name)>? CompanyActions = null,
    IReadOnlyList<(uint Id, string Name)>? BgcArmyActions = null,
    IReadOnlyList<(uint Id, string Name, string InternalName)>? Performs = null,
    IReadOnlyList<(uint Id, string Name)>? ActionComboRoutes = null,
    IReadOnlyList<(uint Id, string Name)>? PvPSelectTraits = null,
    IReadOnlyList<(uint Id, string Name)>? MkdTraits = null,
    IReadOnlyDictionary<uint, uint>? AozActionToActionId = null,
    IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? PrimaryRawSheets = null,
    IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? FallbackRawSheets = null,
    QuestLookup? QuestLookup = null,
    DutyLookup? DutyLookup = null,
    MapLookup? MapLookup = null,
    ShopLookup? ShopLookup = null,
    CollectibleLookup? CollectibleLookup = null,
    CodexLookup? CodexLookup = null,
    MenuLookup? MenuLookup = null,
    ChatLogLookup? ChatLogLookup = null,
    IReadOnlyList<(uint Id, string Name, string Description)>? StatusDetails = null,
    IReadOnlyList<(uint Id, string Description)>? AozActionDescriptions = null,
    IReadOnlyList<(uint Id, string Description)>? ActionDescriptions = null);

/// <summary>
/// Prebuilt in-memory lookup tables for compatible native (<c>InGameText</c>) rendering of
/// actions, traits, main commands, status tooltips, and place/aetheryte names.
/// </summary>
public sealed partial class NativeSurfaceLookup : IDisposable
{
    private const int DescCacheCapacity = 16;
    private const int MaxLoggedEncodeErrors = 16;
    private const int ItemDescScope = -1;
    private const int EventItemDescScope = -2;

    private static readonly IReadOnlyDictionary<uint, string> EmptyUintMap = new Dictionary<uint, string>();

    private static readonly IReadOnlyDictionary<uint, DescSource> EmptyDescMap = new Dictionary<uint, DescSource>();

    private static readonly IReadOnlyDictionary<string, StatusCandidate[]> EmptyStatusCandidateMap =
        new Dictionary<string, StatusCandidate[]>(StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, string> EmptyIgnoreCaseMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private readonly record struct DescCacheKey(int Scope, uint Id, PlayerParameterContext PlayerContext);
    private readonly record struct DescCacheEntry(DescCacheKey Key, byte[] EncodedUtf8);

    internal readonly record struct DescSource(
        string? LuminaTemplate,
        byte[]? PreEncodedNullTerminatedUtf8);

    internal readonly record struct StatusCandidate(
        string ChineseName,
        string CleanDescription,
        string NormalizedEnglishDescription,
        string NormalizedChineseDescription);

    private readonly IReadOnlyDictionary<DetailKind, Dictionary<uint, string>> _extraNamesByKind;
    private readonly IReadOnlyDictionary<DetailKind, Dictionary<uint, DescSource>> _descSourcesByKind;
    private readonly IReadOnlyDictionary<string, StatusLookupEntry> _statusByChineseName;
    private readonly IReadOnlyDictionary<string, StatusCandidate[]> _statusCandidatesByEnglish;
    private readonly IReadOnlyDictionary<string, StatusCandidate[]> _statusCandidatesByChinese;
    private readonly IReadOnlyDictionary<uint, DescSource> _itemDescById;
    private readonly IReadOnlyDictionary<uint, DescSource> _eventItemDescById;
    private readonly IReadOnlyDictionary<string, string> _actionDescByEnglish;
    private readonly PluginLog? _log;
    private readonly object _descCacheGate = new();
    private readonly DescCacheEntry[] _descCache = new DescCacheEntry[DescCacheCapacity];
    private int _descCacheCursor;
    private int _descCacheCount;
    private int _loggedEncodeErrorCount;

    public NativeSurfaceLookup(
        IReadOnlyDictionary<uint, string> actionById,
        IReadOnlyDictionary<uint, string> actionDescById,
        IReadOnlyDictionary<uint, string> traitById,
        IReadOnlyDictionary<uint, string> mainCommandById,
        IReadOnlyDictionary<uint, string> mainCommandDescById,
        IReadOnlyDictionary<string, string> actionNameByText,
        IReadOnlyDictionary<string, StatusLookupEntry> statusByName,
        IReadOnlyDictionary<string, string> placeNameByText,
        IReadOnlyDictionary<uint, string>? generalActionById = null,
        IReadOnlyDictionary<uint, string>? generalActionDescById = null,
        IReadOnlyDictionary<uint, string>? petActionById = null,
        IReadOnlyDictionary<uint, string>? petActionDescById = null)
        : this(
            actionById,
            actionDescById,
            traitById,
            mainCommandById,
            mainCommandDescById,
            actionNameByText,
            statusByName,
            placeNameByText,
            generalActionById,
            generalActionDescById,
            petActionById,
            petActionDescById,
            extraNamesByKind: null,
            descSourcesByKind: null,
            statusByChineseName: null)
    {
    }

    internal NativeSurfaceLookup(
        IReadOnlyDictionary<uint, string> actionById,
        IReadOnlyDictionary<uint, string> actionDescById,
        IReadOnlyDictionary<uint, string> traitById,
        IReadOnlyDictionary<uint, string> mainCommandById,
        IReadOnlyDictionary<uint, string> mainCommandDescById,
        IReadOnlyDictionary<string, string> actionNameByText,
        IReadOnlyDictionary<string, StatusLookupEntry> statusByName,
        IReadOnlyDictionary<string, string> placeNameByText,
        IReadOnlyDictionary<uint, string>? generalActionById,
        IReadOnlyDictionary<uint, string>? generalActionDescById,
        IReadOnlyDictionary<uint, string>? petActionById,
        IReadOnlyDictionary<uint, string>? petActionDescById,
        IReadOnlyDictionary<DetailKind, Dictionary<uint, string>>? extraNamesByKind,
        IReadOnlyDictionary<DetailKind, Dictionary<uint, DescSource>>? descSourcesByKind,
        IReadOnlyDictionary<string, StatusLookupEntry>? statusByChineseName = null,
        IReadOnlyDictionary<uint, DescSource>? itemDescById = null,
        IReadOnlyDictionary<uint, DescSource>? eventItemDescById = null,
        QuestLookup? quests = null,
        DutyLookup? duties = null,
        MapLookup? maps = null,
        ShopLookup? shops = null,
        CollectibleLookup? collectibles = null,
        CodexLookup? codex = null,
        MenuLookup? menus = null,
        ChatLogLookup? chatLog = null,
        IReadOnlyDictionary<string, StatusCandidate[]>? statusCandidatesByEnglish = null,
        IReadOnlyDictionary<string, StatusCandidate[]>? statusCandidatesByChinese = null,
        IReadOnlyDictionary<string, string>? actionDescByEnglish = null,
        PluginLog? log = null)
    {
        ActionById = actionById;
        ActionDescById = actionDescById;
        TraitById = traitById;
        MainCommandById = mainCommandById;
        MainCommandDescById = mainCommandDescById;
        ActionNameByText = actionNameByText;
        StatusByName = statusByName;
        PlaceNameByText = placeNameByText;
        GeneralActionById = generalActionById ?? EmptyUintMap;
        GeneralActionDescById = generalActionDescById ?? EmptyUintMap;
        PetActionById = petActionById ?? EmptyUintMap;
        PetActionDescById = petActionDescById ?? EmptyUintMap;
        _extraNamesByKind = extraNamesByKind ?? new Dictionary<DetailKind, Dictionary<uint, string>>();
        _descSourcesByKind = descSourcesByKind ?? new Dictionary<DetailKind, Dictionary<uint, DescSource>>
        {
            [DetailKind.Action] = SeedMacroDescs(actionDescById),
            [DetailKind.MainCommand] = SeedMacroDescs(mainCommandDescById),
            [DetailKind.GeneralAction] = SeedMacroDescs(GeneralActionDescById),
            [DetailKind.PetOrder] = SeedMacroDescs(PetActionDescById),
        };
        _statusByChineseName = statusByChineseName ?? BuildStatusByChineseName(statusByName);
        _statusCandidatesByEnglish = statusCandidatesByEnglish ?? EmptyStatusCandidateMap;
        _statusCandidatesByChinese = statusCandidatesByChinese ?? EmptyStatusCandidateMap;
        _itemDescById = itemDescById ?? EmptyDescMap;
        _eventItemDescById = eventItemDescById ?? EmptyDescMap;
        _actionDescByEnglish = actionDescByEnglish ?? EmptyIgnoreCaseMap;
        _log = log;
        Quests = quests ?? QuestLookup.Empty;
        Duties = duties ?? DutyLookup.Empty;
        Maps = maps ?? MapLookup.FromPlaceNamesOnly(placeNameByText);
        Shops = shops ?? ShopLookup.Empty;
        Collectibles = collectibles ?? CollectibleLookup.Empty;
        Codex = codex ?? CodexLookup.Empty;
        Menus = menus ?? MenuLookup.Empty;
        ChatLog = chatLog ?? ChatLogLookup.Empty;
    }

    public IReadOnlyDictionary<uint, string> ActionById { get; }
    public IReadOnlyDictionary<uint, string> ActionDescById { get; }
    public IReadOnlyDictionary<uint, string> TraitById { get; }
    public IReadOnlyDictionary<uint, string> MainCommandById { get; }
    public IReadOnlyDictionary<uint, string> MainCommandDescById { get; }
    public IReadOnlyDictionary<string, string> ActionNameByText { get; }
    public IReadOnlyDictionary<string, StatusLookupEntry> StatusByName { get; }
    public IReadOnlyDictionary<string, string> PlaceNameByText { get; }
    public IReadOnlyDictionary<uint, string> GeneralActionById { get; }
    public IReadOnlyDictionary<uint, string> GeneralActionDescById { get; }
    public IReadOnlyDictionary<uint, string> PetActionById { get; }
    public IReadOnlyDictionary<uint, string> PetActionDescById { get; }
    public int ItemDescriptionCount => _itemDescById.Count;
    public int EventItemDescriptionCount => _eventItemDescById.Count;
    public QuestLookup Quests { get; }
    public DutyLookup Duties { get; }
    public MapLookup Maps { get; }
    public ShopLookup Shops { get; }
    public CollectibleLookup Collectibles { get; }
    public CodexLookup Codex { get; }
    public MenuLookup Menus { get; }
    public ChatLogLookup ChatLog { get; }

    public void Dispose()
    {
        Quests.Dispose();
    }

    /// <summary>
    /// Resolves a Chinese item description for a raw hovered item id (stripping HQ &gt;= 1,000,000
    /// and collectible &gt;= 500,000 offsets, and routing event items &gt;= 2,000,000 to
    /// <c>EventItemHelp</c>).
    /// </summary>
    public bool TryResolveItemDescription(
        ulong rawItemId,
        out byte[] encodedDescriptionUtf8,
        PlayerParameterContext playerContext = default)
    {
        encodedDescriptionUtf8 = [];
        var (sheet, baseId) = ShopLookup.NormalizeItemId(rawItemId);
        return baseId != 0
               && TryResolveItemDescription(sheet, baseId, out encodedDescriptionUtf8, playerContext);
    }

    /// <summary>
    /// Resolves a Chinese item description by sheet (<c>Item</c> or <c>EventItem</c>/<c>EventItemHelp</c>)
    /// and numeric row id. Works dynamically for every row present in the installed raw archive.
    /// </summary>
    public bool TryResolveItemDescription(
        string sheet,
        uint rowId,
        out byte[] encodedDescriptionUtf8,
        PlayerParameterContext playerContext = default)
    {
        encodedDescriptionUtf8 = [];
        if (rowId == 0)
            return false;

        var isEventItem = string.Equals(sheet, "EventItem", StringComparison.Ordinal)
                          || string.Equals(sheet, "EventItemHelp", StringComparison.Ordinal);
        var map = isEventItem
            ? _eventItemDescById
            : string.Equals(sheet, "Item", StringComparison.Ordinal)
                ? _itemDescById
                : null;
        if (map is null || !map.TryGetValue(rowId, out var descSource) || descSource == default)
            return false;

        var scope = isEventItem ? EventItemDescScope : ItemDescScope;
        return TryEncodeDescSource(descSource, scope, rowId, playerContext, out encodedDescriptionUtf8);
    }

    public static string FormatBilingual(string chinese, string? english, bool showEnglish)
    {
        if (!showEnglish
            || string.IsNullOrWhiteSpace(english)
            || string.Equals(chinese, english, StringComparison.Ordinal))
        {
            return chinese;
        }

        return $"{chinese} ({english})";
    }

    public bool TryResolveHoveredAction(
        DetailKind kind,
        uint actionId,
        uint baseActionId,
        string? englishName,
        bool showEnglish,
        out ActionTooltipResult result,
        PlayerParameterContext playerContext = default,
        bool includeDescription = true)
    {
        result = default;
        if (actionId == 0 && baseActionId == 0 && string.IsNullOrWhiteSpace(englishName))
            return false;

        string? chineseName = null;
        DescSource descSource = default;
        DetailKind matchedDescKind = default;
        uint matchedDescId = 0;

        switch (kind)
        {
            case DetailKind.Action:
            case DetailKind.PhantomAction:
                if (TryGetFirst(ActionById, actionId, baseActionId, out chineseName) && includeDescription)
                {
                    if (TryGetFirstDesc(DetailKind.Action, actionId, baseActionId, out descSource, out matchedDescId))
                        matchedDescKind = DetailKind.Action;
                }
                break;
            case DetailKind.GeneralAction:
                // GeneralAction puts its own row id in BaseActionId (e.g. Sprint = 4) and the linked Action in ActionId (3).
                if (TryGetFirst(GeneralActionById, baseActionId, actionId, out chineseName))
                {
                    if (includeDescription && TryGetFirstDesc(DetailKind.GeneralAction, baseActionId, actionId, out descSource, out matchedDescId))
                        matchedDescKind = DetailKind.GeneralAction;
                }
                else if (actionId != 0 && ActionById.TryGetValue(actionId, out chineseName))
                {
                    if (includeDescription && TryGetFirstDesc(DetailKind.Action, actionId, 0, out descSource, out matchedDescId))
                        matchedDescKind = DetailKind.Action;
                }
                break;
            case DetailKind.Trait:
                if (TryGetFirst(TraitById, actionId, baseActionId, out chineseName) && includeDescription)
                {
                    if (TryGetFirstDesc(DetailKind.Trait, actionId, baseActionId, out descSource, out matchedDescId))
                        matchedDescKind = DetailKind.Trait;
                }
                break;
            case DetailKind.MainCommand:
                if (TryGetFirst(MainCommandById, actionId, baseActionId, out chineseName) && includeDescription)
                {
                    if (TryGetFirstDesc(DetailKind.MainCommand, actionId, baseActionId, out descSource, out matchedDescId))
                        matchedDescKind = DetailKind.MainCommand;
                }
                break;
            case DetailKind.PetOrder:
                if (TryGetFirst(PetActionById, actionId, baseActionId, out chineseName) && includeDescription)
                {
                    if (TryGetFirstDesc(DetailKind.PetOrder, actionId, baseActionId, out descSource, out matchedDescId))
                        matchedDescKind = DetailKind.PetOrder;
                }
                break;
            case DetailKind.BuddyOrder:
            case DetailKind.BuddyAction:
            case DetailKind.CraftingAction:
            case DetailKind.ExtraCommand:
            case DetailKind.CompanyAction:
            case DetailKind.ActionComboRoute:
            case DetailKind.PvPSelectTrait:
            case DetailKind.BgcArmyAction:
            case DetailKind.Perform:
            case DetailKind.MKDTrait:
                var normalizedKind = kind == DetailKind.BuddyOrder ? DetailKind.BuddyAction : kind;
                if (_extraNamesByKind.TryGetValue(normalizedKind, out var kindNames)
                    && TryGetFirst(kindNames, actionId, baseActionId, out chineseName)
                    && includeDescription
                    && TryGetFirstDesc(normalizedKind, actionId, baseActionId, out descSource, out matchedDescId))
                {
                    matchedDescKind = normalizedKind;
                }
                break;
            case DetailKind.Companion:
            case DetailKind.Mount:
            case DetailKind.Ornament:
                return TryResolveCollectibleHoveredAction(
                    kind, actionId, baseActionId, englishName, showEnglish, includeDescription, out result);
            default:
                return false;
        }

        if (string.IsNullOrEmpty(chineseName) && kind != DetailKind.MainCommand && !string.IsNullOrWhiteSpace(englishName))
            ActionNameByText.TryGetValue(englishName.Trim(), out chineseName);

        if (string.IsNullOrEmpty(chineseName))
            return false;

        byte[]? encodedDesc = null;
        if (includeDescription
            && descSource != default
            && TryEncodeDescSource(descSource, ScopeForKind(matchedDescKind), matchedDescId, playerContext, out var bytes))
        {
            encodedDesc = bytes;
        }

        result = new ActionTooltipResult(
            FormatBilingual(chineseName, englishName, showEnglish),
            encodedDesc,
            chineseName);
        return true;
    }

    public bool TryResolveActionDescriptionByEnglish(string? englishDescription, out string chineseDescription)
    {
        chineseDescription = string.Empty;
        if (_actionDescByEnglish.Count == 0
            || !WrappedTextNormalizer.TryLookup(_actionDescByEnglish, englishDescription, out var cn))
        {
            return false;
        }

        chineseDescription = cn;
        return !string.Equals(cn, englishDescription, StringComparison.Ordinal);
    }

    public bool TryResolveActionName(string? englishText, bool showEnglish, out string formatted)
    {
        formatted = string.Empty;
        if (string.IsNullOrWhiteSpace(englishText))
            return false;

        var trimmed = englishText.Trim();
        if (!ActionNameByText.TryGetValue(trimmed, out var chinese) || string.IsNullOrEmpty(chinese))
            return false;

        formatted = FormatBilingual(chinese, trimmed, showEnglish);
        return !string.Equals(formatted, englishText, StringComparison.Ordinal);
    }

    public bool TryResolvePlaceName(string? englishText, bool showEnglish, out string formatted)
    {
        formatted = string.Empty;
        if (string.IsNullOrWhiteSpace(englishText))
            return false;

        var trimmed = englishText.Trim();
        if (trimmed.Length < 2 || LooksLikeCoordinates(trimmed))
            return false;

        if (!PlaceNameByText.TryGetValue(trimmed, out var chinese) || string.IsNullOrEmpty(chinese))
            return false;

        formatted = FormatBilingual(chinese, trimmed, showEnglish);
        return !string.Equals(formatted, englishText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Resolves a place name inside raw SeString bytes while preserving surrounding macros
    /// (such as inline flight wing <c>BitmapFontIcon.FlyZone</c> or color tags) and Private
    /// Use Area icon glyphs verbatim.
    /// </summary>
    public bool TryResolvePlaceNameSeString(
        ReadOnlySpan<byte> rawBytes,
        bool showEnglish,
        Func<string, bool, string>? fitPlainText,
        out string displayKey,
        out byte[] translatedUtf8)
    {
        displayKey = string.Empty;
        translatedUtf8 = [];
        if (rawBytes.IsEmpty)
            return false;

        var seString = new ReadOnlySeStringSpan(rawBytes);
        var hasDecorIcon = false;
        var matchedIndex = -1;
        var totalPayloadCount = 0;
        var prefix = string.Empty;
        var suffix = string.Empty;
        var fullTranslated = string.Empty;

        foreach (var payload in seString)
        {
            var currentIndex = totalPayloadCount++;
            if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                if (payload.MacroCode is MacroCode.Icon or MacroCode.Icon2)
                    hasDecorIcon = true;
                continue;
            }

            if (payload.Type != ReadOnlySePayloadType.Text || matchedIndex >= 0 || payload.Body.IsEmpty)
                continue;

            var text = Encoding.UTF8.GetString(payload.Body);
            if (!TrySplitPlaceCore(text, out var pPrefix, out var core, out var pSuffix, out var textHasPua))
                continue;

            if (TryResolvePlaceName(core, showEnglish, out var resolved))
            {
                matchedIndex = currentIndex;
                prefix = pPrefix;
                suffix = pSuffix;
                fullTranslated = resolved;
                if (textHasPua)
                    hasDecorIcon = true;
            }
        }

        if (matchedIndex < 0)
            return false;

        var fittedCore = fitPlainText is not null ? fitPlainText(fullTranslated, hasDecorIcon) : fullTranslated;
        var replacementText = string.Concat(prefix, fittedCore, suffix);
        var replacementByteCount = Encoding.UTF8.GetByteCount(replacementText);

        var outputByteCount = 0;
        var idx = 0;
        foreach (var payload in seString)
        {
            outputByteCount += idx == matchedIndex ? replacementByteCount : payload.EnvelopeByteLength;
            idx++;
        }

        var output = new byte[outputByteCount + 1];
        var cursor = 0;
        idx = 0;
        foreach (var payload in seString)
        {
            if (idx == matchedIndex)
            {
                Encoding.UTF8.GetBytes(replacementText, output.AsSpan(cursor, replacementByteCount));
                cursor += replacementByteCount;
            }
            else
            {
                cursor += payload.WriteEnvelopeTo(output.AsSpan(cursor));
            }

            idx++;
        }

        if (output.AsSpan(0, cursor).SequenceEqual(rawBytes))
            return false;

        displayKey = fullTranslated;
        translatedUtf8 = output;
        return true;
    }

    private bool TryResolveCollectibleHoveredAction(
        DetailKind kind,
        uint actionId,
        uint baseActionId,
        string? englishName,
        bool showEnglish,
        bool includeDescription,
        out ActionTooltipResult result)
    {
        result = default;
        string? chineseName = null;
        string? chineseDesc = null;
        uint matchedId = 0;

        switch (kind)
        {
            case DetailKind.Companion:
                if (actionId != 0 && Collectibles.TryResolveCompanionById(actionId, out var cCn1, out _))
                {
                    chineseName = cCn1;
                    matchedId = actionId;
                }
                else if (baseActionId != 0 && baseActionId != actionId
                         && Collectibles.TryResolveCompanionById(baseActionId, out var cCn2, out _))
                {
                    chineseName = cCn2;
                    matchedId = baseActionId;
                }
                else if (!string.IsNullOrWhiteSpace(englishName)
                         && Collectibles.TryResolveCompanionByEnglish(englishName, out var cCnByEn))
                {
                    chineseName = cCnByEn;
                }

                if (includeDescription && matchedId != 0 && Collectibles.TryResolveCompanionDetailById(matchedId, out var cDetail))
                {
                    chineseDesc = !string.IsNullOrWhiteSpace(cDetail.Description)
                        ? cDetail.Description
                        : cDetail.Tooltip;
                }

                break;

            case DetailKind.Mount:
                if (actionId != 0 && Collectibles.TryResolveMountById(actionId, out var mCn1, out _))
                {
                    chineseName = mCn1;
                    matchedId = actionId;
                }
                else if (baseActionId != 0 && baseActionId != actionId
                         && Collectibles.TryResolveMountById(baseActionId, out var mCn2, out _))
                {
                    chineseName = mCn2;
                    matchedId = baseActionId;
                }
                else if (!string.IsNullOrWhiteSpace(englishName)
                         && Collectibles.TryResolveMountByEnglish(englishName, out var mCnByEn))
                {
                    chineseName = mCnByEn;
                }

                if (includeDescription && matchedId != 0 && Collectibles.TryResolveMountDetailById(matchedId, out var mDetail))
                {
                    chineseDesc = !string.IsNullOrWhiteSpace(mDetail.Description)
                        ? mDetail.Description
                        : mDetail.Tooltip;
                }

                break;

            case DetailKind.Ornament:
                if (actionId != 0 && Collectibles.TryResolveOrnamentById(actionId, out var oCn1, out var oDesc1))
                {
                    chineseName = oCn1;
                    chineseDesc = oDesc1;
                }
                else if (baseActionId != 0 && baseActionId != actionId
                         && Collectibles.TryResolveOrnamentById(baseActionId, out var oCn2, out var oDesc2))
                {
                    chineseName = oCn2;
                    chineseDesc = oDesc2;
                }
                else if (!string.IsNullOrWhiteSpace(englishName)
                         && Collectibles.TryResolveOrnamentByEnglish(englishName, out var oCnByEn))
                {
                    chineseName = oCnByEn;
                }

                break;
        }

        if (string.IsNullOrEmpty(chineseName))
            return false;

        byte[]? encodedDesc = null;
        if (includeDescription && !string.IsNullOrWhiteSpace(chineseDesc))
        {
            var trimmedDesc = chineseDesc.Trim();
            var byteCount = Encoding.UTF8.GetByteCount(trimmedDesc);
            encodedDesc = new byte[byteCount + 1];
            Encoding.UTF8.GetBytes(trimmedDesc, encodedDesc);
        }

        result = new ActionTooltipResult(
            FormatBilingual(chineseName, englishName, showEnglish),
            encodedDesc,
            chineseName);
        return true;
    }

    private static int ScopeForKind(DetailKind kind)
        => (int)kind;

    private bool TryEncodeDescSource(
        DescSource descSource,
        int scope,
        uint id,
        PlayerParameterContext playerContext,
        out byte[] encoded)
    {
        if (descSource.PreEncodedNullTerminatedUtf8 is { Length: > 1 } rawUtf8)
        {
            encoded = rawUtf8;
            return true;
        }

        if (descSource.LuminaTemplate is { } lumina)
        {
            var key = new DescCacheKey(scope, id, playerContext);
            lock (_descCacheGate)
            {
                for (var i = 0; i < _descCacheCount; i++)
                {
                    if (_descCache[i].Key == key)
                    {
                        encoded = _descCache[i].EncodedUtf8;
                        return true;
                    }
                }
            }

            var evaluated = ActionDescriptionEvaluator.TryEvaluateAuto(lumina, playerContext);
            if (!string.IsNullOrWhiteSpace(evaluated) && TryEncodeLuminaMacro(evaluated, out var bytes))
            {
                lock (_descCacheGate)
                {
                    _descCache[_descCacheCursor] = new DescCacheEntry(key, bytes);
                    _descCacheCursor = (_descCacheCursor + 1) % DescCacheCapacity;
                    if (_descCacheCount < DescCacheCapacity)
                        _descCacheCount++;
                }

                encoded = bytes;
                return true;
            }
        }

        encoded = [];
        return false;
    }

    private bool TryGetFirstDesc(
        DetailKind kind,
        uint primaryId,
        uint secondaryId,
        out DescSource desc,
        out uint matchedId)
    {
        if (_descSourcesByKind.TryGetValue(kind, out var map))
        {
            if (primaryId != 0 && map.TryGetValue(primaryId, out desc) && desc != default)
            {
                matchedId = primaryId;
                return true;
            }

            if (secondaryId != 0 && secondaryId != primaryId && map.TryGetValue(secondaryId, out desc) && desc != default)
            {
                matchedId = secondaryId;
                return true;
            }
        }

        desc = default;
        matchedId = 0;
        return false;
    }

    private bool TryEncodeLuminaMacro(string macroString, out byte[] nullTerminated)
    {
        nullTerminated = [];
        try
        {
            var builder = new SeStringBuilder();
            builder.AppendMacroString(macroString, default(MacroStringParseOptions));
            var data = builder.ToArray();
            if (data.Length == 0
                || Array.IndexOf(data, (byte)0) >= 0
                || !NativeSeString.TryValidate(data, out _)
                || SeStringCompact.HasDynamicMacro(data))
            {
                return false;
            }

            nullTerminated = new byte[data.Length + 1];
            Buffer.BlockCopy(data, 0, nullTerminated, 0, data.Length);
            return true;
        }
        catch (Exception ex)
        {
            if (_log is { } log && Interlocked.Increment(ref _loggedEncodeErrorCount) <= MaxLoggedEncodeErrors)
                log.Debug(ex, "NativeSurfaceLookup failed encoding Lumina macro string");
            return false;
        }
    }

    private static Dictionary<uint, DescSource> SeedMacroDescs(IReadOnlyDictionary<uint, string> map)
    {
        var result = new Dictionary<uint, DescSource>(map.Count);
        foreach (var (id, desc) in map)
        {
            if (!string.IsNullOrEmpty(desc))
                result[id] = new DescSource(desc, null);
        }

        return result;
    }

    private static bool TrySplitPlaceCore(
        string text,
        out string prefix,
        out string core,
        out string suffix,
        out bool hasPua)
    {
        var start = 0;
        hasPua = false;
        while (start < text.Length && IsEdgeDecorOrSpace(text[start], ref hasPua))
            start++;

        var end = text.Length - 1;
        while (end >= start && IsEdgeDecorOrSpace(text[end], ref hasPua))
            end--;

        if (end < start)
        {
            prefix = string.Empty;
            core = string.Empty;
            suffix = string.Empty;
            return false;
        }

        prefix = text[..start];
        core = text[start..(end + 1)];
        suffix = text[(end + 1)..];
        return true;
    }

    private static bool IsEdgeDecorOrSpace(char c, ref bool hasPua)
    {
        if (c is >= '\uE000' and <= '\uF8FF')
        {
            hasPua = true;
            return true;
        }

        return char.IsWhiteSpace(c);
    }

    private static bool TryGetFirst(
        IReadOnlyDictionary<uint, string> map,
        uint primaryId,
        uint secondaryId,
        out string? value)
    {
        if (primaryId != 0 && map.TryGetValue(primaryId, out value))
            return true;

        if (secondaryId != 0 && secondaryId != primaryId && map.TryGetValue(secondaryId, out value))
            return true;

        value = null;
        return false;
    }

    private static bool LooksLikeCoordinates(string text)
        => text.Contains("X:", StringComparison.OrdinalIgnoreCase)
           || text.Contains("Y:", StringComparison.OrdinalIgnoreCase);
}
