using Sinophone.Display;

namespace Sinophone.NativeUi;

/// <summary>
/// Demand-driven sections of <see cref="NativeSurfaceLookup"/> derived from the active
/// compatible-native (<c>InGameText</c>) surfaces. Cross-surface dependencies are included so
/// handlers never lose fallback lookups when a sibling surface is off or in game-page mode.
/// </summary>
[Flags]
public enum SurfaceLookupSections
{
    None = 0,
    Actions = 1 << 0,
    Statuses = 1 << 1,
    Maps = 1 << 2,
    ItemDescriptions = 1 << 3,
    ShopItems = 1 << 4,
    ShopText = 1 << 5,
    Quests = 1 << 6,
    Duties = 1 << 7,
    Collectibles = 1 << 8,
    Codex = 1 << 9,
    MenuAddon = 1 << 10,
    Menus = 1 << 11,
    ChatLog = 1 << 12,
    All = Actions
          | Statuses
          | Maps
          | ItemDescriptions
          | ShopItems
          | ShopText
          | Quests
          | Duties
          | Collectibles
          | Codex
          | MenuAddon
          | Menus
          | ChatLog,
}

/// <summary>
/// Maps <see cref="Configuration"/> surface modes to <see cref="SurfaceLookupSections"/> and
/// lists the raw EXD sheets consumed by each section.
/// </summary>
public static class SurfaceLookupSectionMap
{
    internal static readonly string[] ActionRawSheets =
    [
        "Action",
        "ActionTransient",
        "Trait",
        "TraitTransient",
        "MainCommand",
        "GeneralAction",
        "BuddyAction",
        "PetAction",
        "CraftAction",
        "ExtraCommand",
        "CompanyAction",
        "BgcArmyAction",
        "BgcArmyActionTransient",
        "Perform",
        "PerformTransient",
        "ActionComboRoute",
        "ActionComboRouteTransient",
        "AozActionTransient",
        "PvPSelectTrait",
        "PvPSelectTraitTransient",
        "MKDTrait",
    ];

    internal static readonly string[] StatusRawSheets =
    [
        "Status",
    ];

    internal static readonly string[] MapRawSheets =
    [
        "PlaceName",
        "Aetheryte",
        "HousingAethernet",
        "Weather",
        "GatheringPointName",
        "Town",
        "ExVersion",
    ];

    internal static readonly string[] ItemDescRawSheets =
    [
        "Item",
        "EventItemHelp",
    ];

    internal static readonly string[] ShopItemRawSheets =
    [
        "Item",
        "EventItem",
    ];

    internal static readonly string[] ShopTextRawSheets =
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

    internal static readonly string[] QuestRawSheets =
    [
        "Quest",
        "Leve",
        "JournalCategory",
        "JournalGenre",
        "JournalSection",
        "InstanceContentTextData",
        "MassivePcContentTextData",
        "PublicContentTextData",
        "WKSMissionText",
    ];

    internal static readonly string[] DutyRawSheets =
    [
        "ContentFinderCondition",
        "ContentFinderConditionTransient",
        "ContentRoulette",
        "ContentType",
        "ContentUICategory",
        "ContentsNote",
        "DeepDungeon",
    ];

    internal static readonly string[] CollectibleRawSheets =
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

    internal static readonly string[] CodexRawSheets =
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

    internal static readonly string[] MenuAddonRawSheets =
    [
        "Addon",
    ];

    internal static readonly string[] MenuDomainRawSheets =
    [
        "MainCommand",
        "MainCommandCategory",
        "ConfigKey",
        "ClassJob",
        "BaseParam",
        "BeastTribe",
        "LogFilter",
        "LogKind",
    ];

    internal static readonly string[] ChatLogRawSheets =
    [
        "LogMessage",
    ];

    public static SurfaceLookupSections RequiredFor(Configuration configuration)
    {
        if (!configuration.Enabled)
            return SurfaceLookupSections.None;

        var sections = SurfaceLookupSections.None;

        static bool IsInGame(Configuration config, TranslationSurface surface)
            => NativeUiPolicy.ModeForIgnoringQuickToggle(config, surface) == DisplayMode.InGameText;

        if (IsInGame(configuration, TranslationSurface.Interactables))
            sections |= SurfaceLookupSections.Maps;

        if (IsInGame(configuration, TranslationSurface.Items))
            sections |= SurfaceLookupSections.ShopItems;

        if (IsInGame(configuration, TranslationSurface.ItemDescriptions))
            sections |= SurfaceLookupSections.ItemDescriptions;

        if (IsInGame(configuration, TranslationSurface.Shops))
            sections |= SurfaceLookupSections.ShopItems | SurfaceLookupSections.ShopText;

        if (IsInGame(configuration, TranslationSurface.Actions)
            || IsInGame(configuration, TranslationSurface.ActionDescriptions))
        {
            sections |= SurfaceLookupSections.Actions | SurfaceLookupSections.Collectibles;
        }

        if (IsInGame(configuration, TranslationSurface.StatusNames)
            || IsInGame(configuration, TranslationSurface.StatusDescriptions))
        {
            sections |= SurfaceLookupSections.Statuses;
        }

        if (IsInGame(configuration, TranslationSurface.Map))
            sections |= SurfaceLookupSections.Maps | SurfaceLookupSections.Statuses;

        if (IsInGame(configuration, TranslationSurface.Quests)
            || IsInGame(configuration, TranslationSurface.QuestDetails))
        {
            sections |= SurfaceLookupSections.Quests | SurfaceLookupSections.Maps | SurfaceLookupSections.MenuAddon;
        }

        if (IsInGame(configuration, TranslationSurface.CodexAndNotes))
        {
            sections |= SurfaceLookupSections.Codex
                        | SurfaceLookupSections.Duties
                        | SurfaceLookupSections.Maps
                        | SurfaceLookupSections.Quests
                        | SurfaceLookupSections.MenuAddon
                        | SurfaceLookupSections.Menus;
        }

        if (IsInGame(configuration, TranslationSurface.Duties)
            || IsInGame(configuration, TranslationSurface.DutyDescriptions))
        {
            sections |= SurfaceLookupSections.Duties | SurfaceLookupSections.Maps;
        }

        if (IsInGame(configuration, TranslationSurface.MinionsAndPets)
            || IsInGame(configuration, TranslationSurface.CollectibleNames))
        {
            sections |= SurfaceLookupSections.Collectibles;
        }

        if (IsInGame(configuration, TranslationSurface.Menus))
            sections |= SurfaceLookupSections.MenuAddon | SurfaceLookupSections.Menus;

        if (IsInGame(configuration, TranslationSurface.ChatLog))
            sections |= SurfaceLookupSections.ChatLog;

        return sections;
    }

    internal static IReadOnlyList<string> RawSheetsFor(SurfaceLookupSections sections)
    {
        if (sections == SurfaceLookupSections.None)
            return [];

        var result = new List<string>(sections == SurfaceLookupSections.All ? 100 : 32);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddRange(string[] sheets)
        {
            for (var i = 0; i < sheets.Length; i++)
            {
                if (seen.Add(sheets[i]))
                    result.Add(sheets[i]);
            }
        }

        if ((sections & SurfaceLookupSections.Actions) != 0)
            AddRange(ActionRawSheets);
        if ((sections & SurfaceLookupSections.Statuses) != 0)
            AddRange(StatusRawSheets);
        if ((sections & SurfaceLookupSections.Maps) != 0)
            AddRange(MapRawSheets);
        if ((sections & SurfaceLookupSections.ItemDescriptions) != 0)
            AddRange(ItemDescRawSheets);
        if ((sections & SurfaceLookupSections.ShopItems) != 0)
            AddRange(ShopItemRawSheets);
        if ((sections & SurfaceLookupSections.ShopText) != 0)
            AddRange(ShopTextRawSheets);
        if ((sections & SurfaceLookupSections.Quests) != 0)
            AddRange(QuestRawSheets);
        if ((sections & SurfaceLookupSections.Duties) != 0)
            AddRange(DutyRawSheets);
        if ((sections & SurfaceLookupSections.Collectibles) != 0)
            AddRange(CollectibleRawSheets);
        if ((sections & SurfaceLookupSections.Codex) != 0)
            AddRange(CodexRawSheets);
        if ((sections & SurfaceLookupSections.MenuAddon) != 0)
            AddRange(MenuAddonRawSheets);
        if ((sections & SurfaceLookupSections.Menus) != 0)
            AddRange(MenuDomainRawSheets);
        if ((sections & SurfaceLookupSections.ChatLog) != 0)
            AddRange(ChatLogRawSheets);

        return result;
    }
}
