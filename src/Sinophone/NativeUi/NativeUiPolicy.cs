using Sinophone.Display;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>A group of sheets that one settings component controls.</summary>
public enum NativeComponent
{
    Talk,
    Subtitles,
    Selection,
    BattleTalk,
    ChatBubbles,
    Quests,
    Names,
    Items,
    Actions,
    ActionDescriptions,
    Map,
    Menus,
    Duties,
    ChatLog,
    Social,
    Others,
    QuestDetails,
    CollectibleNames,
    ItemDescriptions,
    StatusNames,
    StatusDescriptions,
    DutyDescriptions,
}

/// <summary>Maps one owner component to the zero-based string slots it controls on a shared sheet.</summary>
public readonly record struct SheetSlotGroup(NativeComponent Component, int[] Slots);

/// <summary>
/// Which native sheets a component owns, and which string slots carry short names eligible for
/// bilingual (<c>中文 (English)</c>) formatting.
/// </summary>
public sealed record NativeSheetRule(
    string Sheet,
    NativeComponent[] Components,
    bool Bilingual,
    int[]? BilingualStringSlots = null,
    ScriptRowFilter RowFilter = ScriptRowFilter.All,
    RowFilterMode FilterMode = RowFilterMode.None,
    int[]? AllowedStringSlots = null,
    SheetSlotGroup[]? SlotGroups = null)
{
    public bool IsEnabled(Configuration configuration)
        => Components.Any(component => NativeUiPolicy.IsComponentEnabled(configuration, component));

    public NativePageTextMode Mode(Configuration configuration)
    {
        if (!Bilingual
            || !Components.Any(component => NativeUiPolicy.IsBilingual(configuration, component)))
        {
            return NativePageTextMode.Chinese;
        }

        if (AllowedStringSlots is { Length: > 0 }
            && BilingualStringSlots is { Length: > 0 }
            && !BilingualStringSlots.Any(slot => AllowedStringSlots.Contains(slot)))
        {
            return NativePageTextMode.Chinese;
        }

        return NativePageTextMode.Bilingual;
    }

    public IReadOnlySet<int>? BilingualSlotSet()
        => BilingualStringSlots is { Length: > 0 }
            ? new HashSet<int>(BilingualStringSlots)
            : null;

    public HashSet<int>? AllowedSlotSet()
        => AllowedStringSlots is { Length: > 0 }
            ? new HashSet<int>(AllowedStringSlots)
            : null;
}

/// <summary>
/// The runtime switch that says the page hook is actually serving. A handler falls back to its
/// own path until this is true, so a missing pack or a failed preparation never removes the
/// translation the plugin already has.
/// </summary>
public static class NativeUiRuntime
{
    private static volatile bool _serving;
    private static HashSet<NativeComponent>? _served;

    public static bool Serving
    {
        get => _serving;
        set => _serving = value;
    }

    /// <summary>The components whose primary page was actually written for this cache.</summary>
    public static bool IsServed(NativeComponent component)
        => _served is not null && _served.Contains(component);

    public static void SetServed(IEnumerable<NativeComponent>? components)
        => _served = components is null ? null : new HashSet<NativeComponent>(components);
}

/// <summary>What the native page service owns, and how a component maps to settings.</summary>
public static class NativeUiPolicy
{
    /// <summary>
    /// Bump when script-root ownership or row-level filtering changes so cached route manifests
    /// regenerate cleanly.
    /// </summary>
    public const int ScriptPolicyVersion = 6;

    private static readonly NativeSheetRule[] RuleList =
    [
        // Story & Dialogue: Talk
        new("DefaultTalk", [NativeComponent.Talk], false),
        new("GimmickTalk", [NativeComponent.Talk], false),
        new("GimmickBill", [NativeComponent.Talk, NativeComponent.QuestDetails], false),
        new("GuildleveAssignmentTalk", [NativeComponent.Talk], false),
        new("CraftLeveTalk", [NativeComponent.Talk], false),
        new("SnipeTalk", [NativeComponent.Talk], false),
        new("WKSText", [NativeComponent.Talk, NativeComponent.DutyDescriptions], false),
        new("AnimaWeapon5SpiritTalkParam", [NativeComponent.Talk], false),
        new("AnimaWeaponFUITalkParam", [NativeComponent.Talk], false),

        // Story & Dialogue: Subtitles
        new("MovieSubtitle", [NativeComponent.Subtitles], false),
        new("MovieSubtitle500", [NativeComponent.Subtitles], false),
        new("MovieSubtitleVoyage", [NativeComponent.Subtitles], false),
        new("CutsceneName", [NativeComponent.Subtitles], false),

        // Story & Dialogue: Selection
        new("Warp", [NativeComponent.Selection], false),
        new("WarpLogic", [NativeComponent.Selection], false),
        new("CustomTalk", [NativeComponent.Selection], false),
        new("PreHandler", [NativeComponent.Selection], false),
        new("PointMenu", [NativeComponent.Selection], false),
        new("PointMenuString", [NativeComponent.Selection], false),
        new("HalloweenNpcSelect", [NativeComponent.Selection], false),
        new("GimmickYesNo", [NativeComponent.Selection], false),
        new("EventPathMove", [NativeComponent.Selection], false),
        new("OpenContentCandidateName", [NativeComponent.Selection], false),
        new("GoldSaucerTalk", [NativeComponent.Talk, NativeComponent.Selection], false, FilterMode: RowFilterMode.ChoiceColumns),
        new("FateEvent", [NativeComponent.Talk, NativeComponent.Selection], false, FilterMode: RowFilterMode.FateEventWidget),

        // Story & Dialogue: Battle talk & Chat bubbles
        new("NpcYell", [NativeComponent.BattleTalk, NativeComponent.ChatBubbles], false, FilterMode: RowFilterMode.NpcYellOutput),
        new("InstanceContentTextData", [NativeComponent.BattleTalk, NativeComponent.DutyDescriptions], false),
        new("MassivePcContentTextData", [NativeComponent.BattleTalk, NativeComponent.DutyDescriptions], false),
        new("ContentTalk", [NativeComponent.BattleTalk, NativeComponent.Talk], false),
        new("Balloon", [NativeComponent.ChatBubbles], false),
        new("ChatBubbleSampeTextList", [NativeComponent.ChatBubbles], false),
        new("ChatBubbleType", [NativeComponent.ChatBubbles], false),

        // Story & Dialogue: Quests & Journal (Quest names vs Journal & objectives)
        new("Quest", [NativeComponent.Quests], true, [0]),
        new("CompleteJournal", [NativeComponent.Quests], false),
        new("CompleteJournalCategory", [NativeComponent.Quests], false),
        new("QuestChapter", [NativeComponent.Quests], false),
        new("ScenarioTreeTips", [NativeComponent.QuestDetails], false),
        new("ScenarioTreeTipsClassQuest", [NativeComponent.QuestDetails], false),
        new("ContentTodo", [NativeComponent.QuestDetails], false),
        new("MassivePcContentTodo", [NativeComponent.QuestDetails], false),
        new("QuestCustomTodo", [NativeComponent.QuestDetails], false),
        new("QuestSelectTitle", [NativeComponent.Quests], false),
        new("WKSMissionToDo", [NativeComponent.QuestDetails], false),
        new("DeliveryQuest", [NativeComponent.Quests], false),
        new("LegacyQuest", [NativeComponent.Quests], false),
        new("JournalCategory", [NativeComponent.Quests], false),
        new("JournalGenre", [NativeComponent.Quests], false),
        new("JournalSection", [NativeComponent.Quests], false),
        new("QuestRedoChapterUI", [NativeComponent.QuestDetails], false),
        new("QuestRedoChapterUICategory", [NativeComponent.Quests], false),
        new("QuestRedoChapterUITab", [NativeComponent.Quests], false),
        new("QuestRewardOther", [NativeComponent.QuestDetails], false),
        new("ScenarioType", [NativeComponent.Quests], false),
        new("Leve", [NativeComponent.QuestDetails], false),
        new("LeveAssignmentType", [NativeComponent.QuestDetails], false),
        new("LeveClient", [NativeComponent.QuestDetails], false),
        new("LeveString", [NativeComponent.QuestDetails], false),
        new("GuildleveAssignment", [NativeComponent.QuestDetails], false),
        new("GuildOrder", [NativeComponent.QuestDetails], false),
        new("Fate", [NativeComponent.QuestDetails], false),
        new("DynamicEvent", [NativeComponent.QuestDetails], false),
        new("DynamicEventEnemyType", [NativeComponent.QuestDetails], false),
        new("DynamicEventSingleBattle", [NativeComponent.QuestDetails], false),
        new("BeastTribe", [NativeComponent.QuestDetails], false),
        new("BeastReputationRank", [NativeComponent.QuestDetails], false),
        new("AkatsukiNoteString", [NativeComponent.QuestDetails], false),
        new("MYCWarResultNotebook", [NativeComponent.QuestDetails], false),
        new("VVDNotebookContents", [NativeComponent.QuestDetails], false),
        new("VVDNotebookSeries", [NativeComponent.QuestDetails], false),
        new("VVDVoteRouteLabel", [NativeComponent.QuestDetails], false),
        new("MKDLore", [NativeComponent.QuestDetails], false),
        new("McGuffinUIData", [NativeComponent.QuestDetails], false),
        new("MonsterNote", [NativeComponent.QuestDetails], false),
        new("WeeklyBingoText", [NativeComponent.QuestDetails], false),
        new("PhantomWeaponExTodo", [NativeComponent.QuestDetails], false),
        new("PhantomWeaponExTodoDetailTxt", [NativeComponent.QuestDetails], false),
        new("RelicNoteCategory", [NativeComponent.QuestDetails], false),
        new("SkyIsland2Mission", [NativeComponent.QuestDetails], false),
        new("SkyIsland2MissionDetail", [NativeComponent.QuestDetails], false),
        new("Snipe", [NativeComponent.QuestDetails], false),
        new("LoadingTips", [NativeComponent.QuestDetails], false),
        new("LoadingTipsSub", [NativeComponent.QuestDetails], false),
        new("Adventure", [NativeComponent.QuestDetails], false),

        // Names & World: Names & Collectibles
        new("ENpcResident", [NativeComponent.Names], true, [0]),
        new("BNpcName", [NativeComponent.Names], true, [0]),
        new("EObjName", [NativeComponent.Names], true, [0]),
        new("SnipeTalkName", [NativeComponent.Names], true, [0]),
        new("Treasure", [NativeComponent.Names], false),
        new("Companion", [NativeComponent.CollectibleNames], false),
        new("CompanionMove", [NativeComponent.CollectibleNames], false),
        new("CompanionTransient", [NativeComponent.CollectibleNames], false),
        new("Mount", [NativeComponent.CollectibleNames], false),
        new("MountTransient", [NativeComponent.CollectibleNames], false),
        new("Pet", [NativeComponent.Names], false),
        new("PetMirage", [NativeComponent.Names], false),
        new("MinionRace", [NativeComponent.CollectibleNames], false),
        new("MinionRules", [NativeComponent.CollectibleNames], false),
        new("MinionSkillType", [NativeComponent.CollectibleNames], false),
        new("MinionStage", [NativeComponent.CollectibleNames], false),
        new("Ornament", [NativeComponent.CollectibleNames], false),
        new("OrnamentTransient", [NativeComponent.CollectibleNames], false),
        new("Race", [NativeComponent.CollectibleNames], false),
        new("Tribe", [NativeComponent.CollectibleNames], false),
        new("GuardianDeity", [NativeComponent.CollectibleNames], false),
        new("CharaMakeName", [NativeComponent.CollectibleNames], false),
        new("CharaMakeType", [NativeComponent.CollectibleNames], false),
        new("DawnMemberUIParam", [NativeComponent.Names], false),
        new("EmjVoiceNpc", [NativeComponent.Names], false),
        new("Title", [NativeComponent.CollectibleNames], false),
        new("OnlineStatus", [NativeComponent.CollectibleNames], false),

        // Names & World: Items & Shops (Item names vs Item descriptions & details)
        new("Item", [NativeComponent.Items, NativeComponent.ItemDescriptions], true, [0, 3], SlotGroups: [new(NativeComponent.Items, [0, 1, 3]), new(NativeComponent.ItemDescriptions, [2])]),
        new("EventItem", [NativeComponent.Items], true, [0, 2]),
        new("EventItemCategory", [NativeComponent.ItemDescriptions], false),
        new("EventItemHelp", [NativeComponent.ItemDescriptions], false),
        new("ItemSearchCategory", [NativeComponent.ItemDescriptions], false),
        new("ItemSeries", [NativeComponent.ItemDescriptions], false),
        new("ItemSpecialBonus", [NativeComponent.ItemDescriptions], false),
        new("ItemUICategory", [NativeComponent.ItemDescriptions], false),
        new("CabinetSubCategory", [NativeComponent.ItemDescriptions], false),
        new("Stain", [NativeComponent.Items], false),
        new("Glasses", [NativeComponent.Items, NativeComponent.ItemDescriptions], false, SlotGroups: [new(NativeComponent.Items, [0, 1, 3]), new(NativeComponent.ItemDescriptions, [2])]),
        new("GlassesStyle", [NativeComponent.Items], false),
        new("SpecialShopItemCategory", [NativeComponent.ItemDescriptions], false),
        new("GilShop", [NativeComponent.ItemDescriptions], false),
        new("CollectablesShop", [NativeComponent.ItemDescriptions], false),
        new("CollectablesShopItemGroup", [NativeComponent.ItemDescriptions], false),
        new("DisposalShop", [NativeComponent.ItemDescriptions], false),
        new("DisposalShopFilterType", [NativeComponent.ItemDescriptions], false),
        new("FccShop", [NativeComponent.ItemDescriptions], false),
        new("GCShopItemCategory", [NativeComponent.ItemDescriptions], false),
        new("InclusionShop", [NativeComponent.ItemDescriptions], false),
        new("InclusionShopWelcomText", [NativeComponent.ItemDescriptions], false),
        new("LotteryExchangeShop", [NativeComponent.ItemDescriptions], false),
        new("FittingShopCategory", [NativeComponent.ItemDescriptions], false),
        new("FittingShopItemSet", [NativeComponent.ItemDescriptions], false),
        new("TomestoneConvert", [NativeComponent.ItemDescriptions], false),
        new("BuddyEquip", [NativeComponent.Items], false),
        new("EurekaAetherItem", [NativeComponent.Items], false),
        new("DeepDungeonItem", [NativeComponent.Items, NativeComponent.ItemDescriptions], false, SlotGroups: [new(NativeComponent.Items, [0, 1, 2]), new(NativeComponent.ItemDescriptions, [3])]),
        new("DeepDungeonEquipment", [NativeComponent.Items, NativeComponent.ItemDescriptions], false, SlotGroups: [new(NativeComponent.Items, [0, 1, 2]), new(NativeComponent.ItemDescriptions, [3])]),
        new("MYCTemporaryItemUICategory", [NativeComponent.ItemDescriptions], false),
        new("FishParameter", [NativeComponent.ItemDescriptions], false),
        new("SpearfishingComboTarget", [NativeComponent.ItemDescriptions], false),
        new("SpearfishingEcology", [NativeComponent.ItemDescriptions], false),
        new("SpearfishingItem", [NativeComponent.ItemDescriptions], false),
        new("AquariumWater", [NativeComponent.ItemDescriptions], false),
        new("FurnitureCatalogCategory", [NativeComponent.ItemDescriptions], false),
        new("YardCatalogCategory", [NativeComponent.ItemDescriptions], false),
        new("SecretRecipeBook", [NativeComponent.ItemDescriptions], false),
        new("RecipeSubCategory", [NativeComponent.ItemDescriptions], false),
        new("NotebookDivision", [NativeComponent.ItemDescriptions], false),
        new("NotebookDivisionCategory", [NativeComponent.ItemDescriptions], false),
        new("CompanyCraftDraft", [NativeComponent.ItemDescriptions], false),
        new("CompanyCraftDraftCategory", [NativeComponent.ItemDescriptions], false),
        new("CompanyCraftManufactoryState", [NativeComponent.ItemDescriptions], false),
        new("CompanyCraftType", [NativeComponent.ItemDescriptions], false),
        new("BankaCraftWorks", [NativeComponent.ItemDescriptions], false),
        new("HugeCraftworksNpc", [NativeComponent.ItemDescriptions], false),
        new("SharlayanCraftWorks", [NativeComponent.ItemDescriptions], false),
        new("AnimaWeapon5Param", [NativeComponent.ItemDescriptions], false),
        new("AnimaWeapon5PatternGroup", [NativeComponent.ItemDescriptions], false),
        new("ValentionSweetsMaterial", [NativeComponent.ItemDescriptions], false),
        new("ValentionSweetsRecipe", [NativeComponent.ItemDescriptions], false),
        new("Orchestrion", [NativeComponent.Items, NativeComponent.ItemDescriptions], false, SlotGroups: [new(NativeComponent.Items, [0]), new(NativeComponent.ItemDescriptions, [1])]),
        new("OrchestrionCategory", [NativeComponent.ItemDescriptions], false),
        new("TripleTriadCard", [NativeComponent.Items, NativeComponent.ItemDescriptions], false, SlotGroups: [new(NativeComponent.Items, [0, 1]), new(NativeComponent.ItemDescriptions, [2])]),
        new("TripleTriadCardType", [NativeComponent.ItemDescriptions], false),

        // Names & World: Actions, Jobs & Status
        new("Action", [NativeComponent.Actions], true, [0]),
        new("ActionTransient", [NativeComponent.ActionDescriptions], false),
        new("Status", [NativeComponent.StatusNames, NativeComponent.StatusDescriptions], true, [0], SlotGroups: [new(NativeComponent.StatusNames, [0]), new(NativeComponent.StatusDescriptions, [1])]),
        new("Trait", [NativeComponent.Actions], true, [0]),
        new("ClassJob", [NativeComponent.Actions], true, [0]),
        new("ActionCategory", [NativeComponent.Actions], false),
        new("ActionComboRoute", [NativeComponent.Actions], false),
        new("ActionComboRouteTransient", [NativeComponent.ActionDescriptions], false),
        new("CraftAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("GeneralAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("BuddyAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("PetAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("CompanyAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("BgcArmyAction", [NativeComponent.Actions], false),
        new("BgcArmyActionTransient", [NativeComponent.ActionDescriptions], false),
        new("AozActionTransient", [NativeComponent.ActionDescriptions], false),
        new("EventAction", [NativeComponent.Actions], false),
        new("ExtraCommand", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("TraitTransient", [NativeComponent.ActionDescriptions], false),
        new("PvPSelectTrait", [NativeComponent.Actions], false),
        new("PvPSelectTraitTransient", [NativeComponent.ActionDescriptions], false),
        new("ClassJobActionUICategory", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("ClassJobCategory", [NativeComponent.Actions], false),
        new("BaseParam", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("AttackType", [NativeComponent.Actions], false),
        new("GatheringCondition", [NativeComponent.Actions], false),
        new("GatheringPointBonusType", [NativeComponent.Actions], false),
        new("GatheringSubCategory", [NativeComponent.Actions], false),
        new("GatheringType", [NativeComponent.Actions], false),
        new("CraftType", [NativeComponent.Actions], false),
        new("MKDSupportJob", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0, 1, 2]), new(NativeComponent.ActionDescriptions, [3])]),
        new("MKDTrait", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("MiniGameTurnBreakAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("MiniGameTurnBreakStatus", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("DeepDungeon4GimmickEffectTransient", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("DeepDungeonDemiclone", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0, 1, 2]), new(NativeComponent.ActionDescriptions, [3])]),
        new("DeepDungeonFloorEffectUI", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("DeepDungeonMagicStone", [NativeComponent.Actions, NativeComponent.ActionDescriptions], false, SlotGroups: [new(NativeComponent.Actions, [0, 1, 2]), new(NativeComponent.ActionDescriptions, [3])]),
        new("EurekaMagiciteItemType", [NativeComponent.Actions], false),
        new("Relic6Magicite", [NativeComponent.Actions], false),
        new("Perform", [NativeComponent.Actions], false),
        new("PerformGuideScore", [NativeComponent.Actions], false),
        new("PerformTransient", [NativeComponent.ActionDescriptions], false),

        // Names & World: Map & Places
        new("PlaceName", [NativeComponent.Map], true, [0]),
        new("Aetheryte", [NativeComponent.Map], true, [0]),
        // Map and TerritoryType hold only internal paths/IDs (no localized display text), so map
        // names come from PlaceName and those sheets stay untouched.
        new("Town", [NativeComponent.Map], false),
        new("Weather", [NativeComponent.Map], false),
        new("ExVersion", [NativeComponent.Map], false),
        new("ChocoboTaxiStand", [NativeComponent.Map], false),
        new("EventSituationIconTooltip", [NativeComponent.Map], false),
        new("FishingSpot", [NativeComponent.Map], false),
        new("GatheringPointName", [NativeComponent.Map], false),
        new("FieldMarker", [NativeComponent.Map], false),
        new("Marker", [NativeComponent.Map], false),
        new("PlayerSearchLocation", [NativeComponent.Map], false),
        new("PlayerSearchSubLocation", [NativeComponent.Map], false),
        new("WorldPhysicalDC", [NativeComponent.Map], false),
        new("WorldRegionGroup", [NativeComponent.Map], false),
        new("SubmarineMap", [NativeComponent.Map], false),
        new("SubmarineExploration", [NativeComponent.Map], false),
        new("SubmarineExplorationLog", [NativeComponent.Map], false),
        new("SubmarineSpecCategory", [NativeComponent.Map], false),
        new("AirshipExplorationLog", [NativeComponent.Map], false),
        new("AirshipExplorationParamType", [NativeComponent.Map], false),
        new("AirshipExplorationPoint", [NativeComponent.Map], false),
        new("IKDRoute", [NativeComponent.Map], false),
        new("WKSPlanetSelect", [NativeComponent.Map], false),

        // UI & Systems: Menus & HUD
        new("Addon", [NativeComponent.Menus], false),
        new("AddonTransient", [NativeComponent.Menus], false),
        new("SpecialShop", [NativeComponent.Menus], false),
        new("TopicSelect", [NativeComponent.Menus], false),
        new("InclusionShopCategory", [NativeComponent.Menus], false),
        new("MainCommand", [NativeComponent.Menus], false),
        new("MainCommandCategory", [NativeComponent.Menus], false),
        new("Hud", [NativeComponent.Menus], false),
        new("ConfigKey", [NativeComponent.Menus], false),
        new("Lobby", [NativeComponent.Menus], false),
        new("Error", [NativeComponent.Menus], false),
        new("Completion", [NativeComponent.Menus], false),
        new("QuickChat", [NativeComponent.Menus], false),
        new("QuickChatTransient", [NativeComponent.Menus], false),
        new("TextCommand", [NativeComponent.Menus], false),
        new("TextCommandParam", [NativeComponent.Menus], false),
        new("ColorFilter", [NativeComponent.Menus], false),
        new("Platform", [NativeComponent.Menus], false),
        new("WebGuidance", [NativeComponent.Menus], false),
        new("WebURL", [NativeComponent.Menus], false),
        new("Attributive", [NativeComponent.Menus], false),
        new("CreditCast", [NativeComponent.Menus], false),
        new("CreditListText", [NativeComponent.Menus], false),
        new("QTE", [NativeComponent.Menus], false),
        new("Description", [NativeComponent.Menus], false),
        new("DescriptionStandAloneTransient", [NativeComponent.Menus], false),
        new("DescriptionString", [NativeComponent.Menus], false),
        new("ContentsTutorial", [NativeComponent.Menus], false),
        new("ContentsTutorialPage", [NativeComponent.Menus], false),
        new("EventTutorial", [NativeComponent.Menus], false),
        new("EventTutorialPage", [NativeComponent.Menus], false),
        new("HowTo", [NativeComponent.Menus], false),
        new("HowToCategory", [NativeComponent.Menus], false),
        new("HowToPage", [NativeComponent.Menus], false),
        new("GuideTitle", [NativeComponent.Menus], false),
        new("GuidePageString", [NativeComponent.Menus], false),
        new("MultipleHelp", [NativeComponent.Menus], false),
        new("MultipleHelpString", [NativeComponent.Menus], false),

        // UI & Systems: Duties, PvP & Achievements (Duty names vs Duty descriptions & details)
        new("ContentFinderCondition", [NativeComponent.Duties], true, [1, 2]),
        new("ContentFinderConditionTransient", [NativeComponent.DutyDescriptions], false),
        new("ContentEntry", [NativeComponent.Duties], false),
        new("ContentGauge", [NativeComponent.DutyDescriptions], false),
        new("ContentRoulette", [NativeComponent.Duties, NativeComponent.DutyDescriptions], false, SlotGroups: [new(NativeComponent.Duties, [0, 1, 2, 4]), new(NativeComponent.DutyDescriptions, [3])]),
        new("ContentsNote", [NativeComponent.Duties, NativeComponent.DutyDescriptions], false, SlotGroups: [new(NativeComponent.Duties, [0]), new(NativeComponent.DutyDescriptions, [1])]),
        new("ContentsNoteCategory", [NativeComponent.DutyDescriptions], false),
        new("ContentType", [NativeComponent.Duties], false),
        new("ContentUICategory", [NativeComponent.Duties], false),
        new("PublicContent", [NativeComponent.Duties], false),
        new("PublicContentTextData", [NativeComponent.DutyDescriptions, NativeComponent.BattleTalk], false),
        new("MassivePcContent", [NativeComponent.Duties], false),
        new("PartyContentTextData", [NativeComponent.DutyDescriptions], false),
        new("PartyContentTransient", [NativeComponent.DutyDescriptions], false),
        new("DeepDungeon", [NativeComponent.Duties], false),
        new("CSBonusTextData", [NativeComponent.DutyDescriptions], false),
        new("DpsChallenge", [NativeComponent.Duties, NativeComponent.DutyDescriptions], false, SlotGroups: [new(NativeComponent.Duties, [0]), new(NativeComponent.DutyDescriptions, [1])]),
        new("AOZScore", [NativeComponent.Duties, NativeComponent.DutyDescriptions], false, SlotGroups: [new(NativeComponent.Duties, [0]), new(NativeComponent.DutyDescriptions, [1])]),
        new("ColosseumMatchRank", [NativeComponent.DutyDescriptions], false),
        new("PvPRankTransient", [NativeComponent.DutyDescriptions], false),
        new("ManeuversArmor", [NativeComponent.Duties, NativeComponent.DutyDescriptions], false, SlotGroups: [new(NativeComponent.Duties, [0]), new(NativeComponent.DutyDescriptions, [1])]),
        new("XPVPGroupActivity", [NativeComponent.DutyDescriptions], false),
        new("Achievement", [NativeComponent.Duties, NativeComponent.DutyDescriptions], false, SlotGroups: [new(NativeComponent.Duties, [0]), new(NativeComponent.DutyDescriptions, [1])]),
        new("AchievementCategory", [NativeComponent.DutyDescriptions], false),
        new("AchievementKind", [NativeComponent.DutyDescriptions], false),
        new("IKDContentBonus", [NativeComponent.Duties, NativeComponent.DutyDescriptions], false, SlotGroups: [new(NativeComponent.Duties, [0]), new(NativeComponent.DutyDescriptions, [1])]),
        new("IKDPlayerMissionCondition", [NativeComponent.DutyDescriptions], false),
        new("WKSAchievement", [NativeComponent.DutyDescriptions], false),
        new("WKSCosmoToolName", [NativeComponent.DutyDescriptions], false),
        new("WKSDevGrade", [NativeComponent.DutyDescriptions], false),
        new("WKSEmergencyInfoText", [NativeComponent.DutyDescriptions], false),
        new("WKSFateControl", [NativeComponent.DutyDescriptions], false),
        new("WKSItemSubCategory", [NativeComponent.DutyDescriptions], false),
        new("WKSMechaEventData", [NativeComponent.DutyDescriptions], false),
        new("WKSMissionText", [NativeComponent.DutyDescriptions], false),
        new("WKSMissionUnit", [NativeComponent.DutyDescriptions], false),
        new("WKSNextPlanetGuidance", [NativeComponent.DutyDescriptions], false),
        new("WKSPioneeringTrailString", [NativeComponent.DutyDescriptions], false),
        new("WKSPraiseUI", [NativeComponent.DutyDescriptions], false),
        new("MKDRelicGrowth2Category", [NativeComponent.DutyDescriptions], false),
        new("MKDRelicGrowth2ContentList", [NativeComponent.DutyDescriptions], false),
        new("MKDRelicGrowth2Monster", [NativeComponent.DutyDescriptions], false),
        new("HWDAnnounce", [NativeComponent.DutyDescriptions], false),
        new("HWDCrafterSupplyTerm", [NativeComponent.DutyDescriptions], false),
        new("HWDDevLevelWebText", [NativeComponent.DutyDescriptions], false),
        new("HWDGathereInspectTerm", [NativeComponent.DutyDescriptions], false),
        new("HWDInfoBoardArticle", [NativeComponent.DutyDescriptions], false),
        new("HWDInfoBoardArticleTransient", [NativeComponent.DutyDescriptions], false),
        new("HWDInfoBoardArticleType", [NativeComponent.DutyDescriptions], false),
        new("HWDInfoBoardBackNumber", [NativeComponent.DutyDescriptions], false),

        // UI & Systems: Chat log & System messages
        new("LogMessage", [NativeComponent.ChatLog], false),
        new("LogFilter", [NativeComponent.ChatLog], false),
        new("LogKind", [NativeComponent.ChatLog], false),

        // UI & Systems: Social, FC & Housing
        new("Emote", [NativeComponent.Social], false),
        new("EmoteCategory", [NativeComponent.Social], false),
        new("EmoteTransient", [NativeComponent.Social], false),
        new("FCActivity", [NativeComponent.Social], false),
        new("FCActivityCategory", [NativeComponent.Social], false),
        new("FCAuthority", [NativeComponent.Social], false),
        new("FCAuthorityCategory", [NativeComponent.Social], false),
        new("FCChestName", [NativeComponent.Social], false),
        new("FCHierarchy", [NativeComponent.Social], false),
        new("FCProfile", [NativeComponent.Social], false),
        new("FCReputation", [NativeComponent.Social], false),
        new("FCRights", [NativeComponent.Social], false),
        new("GrandCompany", [NativeComponent.Social], false),
        new("GCRankGridaniaFemaleText", [NativeComponent.Social], false),
        new("GCRankGridaniaMaleText", [NativeComponent.Social], false),
        new("GCRankLimsaFemaleText", [NativeComponent.Social], false),
        new("GCRankLimsaMaleText", [NativeComponent.Social], false),
        new("GCRankUldahFemaleText", [NativeComponent.Social], false),
        new("GCRankUldahMaleText", [NativeComponent.Social], false),
        new("GcArmyCandidateCategory", [NativeComponent.Social], false),
        new("GcArmyExpedition", [NativeComponent.Social], false),
        new("GcArmyExpeditionTrait", [NativeComponent.Social], false),
        new("GcArmyExpeditionTraitCond", [NativeComponent.Social], false),
        new("GcArmyExpeditionType", [NativeComponent.Social], false),
        new("GcArmyTraining", [NativeComponent.Social], false),
        new("HousingAppeal", [NativeComponent.Social], false),
        new("HousingEmploymentNpcRace", [NativeComponent.Social], false),
        new("HousingMateAuthority", [NativeComponent.Social], false),
        new("HousingMerchantPose", [NativeComponent.Social], false),
        new("HousingPlacement", [NativeComponent.Social], false),
        new("HousingPreset", [NativeComponent.Social], false),
        new("HousingRenovation", [NativeComponent.Social], false),
        new("HousingUnplacement", [NativeComponent.Social], false),
        new("MateAuthorityCategory", [NativeComponent.Social], false),
        new("BannerBg", [NativeComponent.Social], false),
        new("BannerDecoration", [NativeComponent.Social], false),
        new("BannerDesignPreset", [NativeComponent.Social], false),
        new("BannerFrame", [NativeComponent.Social], false),
        new("BannerObtainHintType", [NativeComponent.Social], false),
        new("BannerTimeline", [NativeComponent.Social], false),
        new("CharaCardBase", [NativeComponent.Social], false),
        new("CharaCardDecoration", [NativeComponent.Social], false),
        new("CharaCardDesignCategory", [NativeComponent.Social], false),
        new("CharaCardDesignPreset", [NativeComponent.Social], false),
        new("CharaCardHeader", [NativeComponent.Social], false),
        new("CharaCardPlayStyle", [NativeComponent.Social], false),
        new("GroupPoseFrame", [NativeComponent.Social], false),
        new("GroupPoseStamp", [NativeComponent.Social], false),
        new("GroupPoseStampCategory", [NativeComponent.Social], false),
        new("GroupPoseStampFontColor", [NativeComponent.Social], false),
        new("TofuBg", [NativeComponent.Social], false),
        new("TofuEditParam", [NativeComponent.Social], false),
        new("TofuObject", [NativeComponent.Social], false),
        new("TofuObjectCategory", [NativeComponent.Social], false),
        new("TofuPreset", [NativeComponent.Social], false),
        new("TofuPresetCategory", [NativeComponent.Social], false),
        new("MJICraftworksObjectTheme", [NativeComponent.Social], false),
        new("MJIDisposalShopUICategory", [NativeComponent.Social], false),
        new("MJIHudMode", [NativeComponent.Social], false),
        new("MJIItemCategory", [NativeComponent.Social], false),
        new("MJIName", [NativeComponent.Social], false),
        new("MJIProgress", [NativeComponent.Social], false),
        new("MJIText", [NativeComponent.Social], false),
        new("ChocoboRaceAbility", [NativeComponent.Social], false),
        new("ChocoboRaceChallenge", [NativeComponent.Social], false),
        new("ChocoboRaceItem", [NativeComponent.Social], false),
        new("RacingChocoboName", [NativeComponent.Social], false),
        new("RacingChocoboNameCategory", [NativeComponent.Social], false),
        new("RacingChocoboParam", [NativeComponent.Social], false),
        new("GoldSaucerArcadeMachine", [NativeComponent.Social], false),
        new("GoldSaucerTextData", [NativeComponent.Social], false),
        new("RideShootingTextData", [NativeComponent.Social], false),
        new("GFateClimbing", [NativeComponent.Social], false),
        new("GFateStelth", [NativeComponent.Social], false),
        new("FashionCheckThemeCategory", [NativeComponent.Social], false),
        new("FashionCheckWeeklyTheme", [NativeComponent.Social], false),
        new("TripleTriadCompetition", [NativeComponent.Social], false),
        new("TripleTriadRule", [NativeComponent.Social], false),
        new("EmjAddon", [NativeComponent.Social], false),
        new("EmjCostumeData", [NativeComponent.Social], false),
        new("FGSAddon", [NativeComponent.Social], false),
        new("KTGTypeWordTextData", [NativeComponent.Social], false),
        new("CircleActivity", [NativeComponent.Social], false),
        new("Omikuji", [NativeComponent.Social], false),
        new("OmikujiGuidance", [NativeComponent.Social], false),
        new("WeddingBGM", [NativeComponent.Social], false),
        new("RetainerTaskRandom", [NativeComponent.Social], false),
        new("XBMActionEffectType", [NativeComponent.Social], false),
        new("XBMActionTarget", [NativeComponent.Social], false),
        new("XBMElement", [NativeComponent.Social], false),
        new("XBMItem", [NativeComponent.Social], false),
        new("XBMItemType", [NativeComponent.Social], false),
        new("XBMPet", [NativeComponent.Social], false),
        new("XBMScoreBonus", [NativeComponent.Social], false),
        new("XBMScoreRank", [NativeComponent.Social], false),
        new("YKW", [NativeComponent.Social], false),
    ];

    private static readonly Dictionary<string, NativeSheetRule> RulesBySheet =
        RuleList.ToDictionary(rule => rule.Sheet, StringComparer.Ordinal);

    public static IReadOnlyList<NativeSheetRule> Rules => RuleList;

    /// <summary>
    /// The components whose sheets show a short name. They share one bilingual rule: a name
    /// sheet gets the English text only when its own surface has Show English on.
    /// </summary>
    public static IReadOnlyList<NativeComponent> NameComponents { get; } =
        SurfaceRegistry.NameSurfaces
            .Select(descriptor => descriptor.PageComponent!.Value)
            .ToArray();

    public static NativeSheetRule? RuleFor(string sheet)
        => RulesBySheet.GetValueOrDefault(sheet);

    public static IReadOnlyList<NativeSheetRule> EnabledRules(Configuration configuration)
        => RuleList
            .Where(rule => rule.IsEnabled(configuration))
            .Select(rule => WithEffectiveRowFilter(configuration, rule))
            .Where(rule => rule.RowFilter != ScriptRowFilter.None)
            .ToArray();

    private static NativeSheetRule WithEffectiveRowFilter(Configuration configuration, NativeSheetRule rule)
    {
        if (configuration.PageAllSheets)
        {
            return rule.FilterMode == RowFilterMode.None && rule.AllowedStringSlots is null
                ? rule
                : rule with { RowFilter = ScriptRowFilter.All, FilterMode = RowFilterMode.None, AllowedStringSlots = null };
        }

        if (rule.SlotGroups is { Length: > 0 } slotGroups)
        {
            var allEnabled = true;
            for (var i = 0; i < slotGroups.Length; i++)
            {
                if (!IsComponentEnabled(configuration, slotGroups[i].Component))
                {
                    allEnabled = false;
                    break;
                }
            }

            if (allEnabled)
            {
                if (rule.AllowedStringSlots is not null)
                    rule = rule with { AllowedStringSlots = null };
            }
            else
            {
                var slots = new SortedSet<int>();
                foreach (var group in slotGroups)
                {
                    if (!IsComponentEnabled(configuration, group.Component))
                        continue;

                    foreach (var slot in group.Slots)
                        slots.Add(slot);
                }

                if (slots.Count == 0)
                    return rule with { RowFilter = ScriptRowFilter.None, AllowedStringSlots = null };

                rule = rule with { AllowedStringSlots = slots.ToArray() };
            }
        }

        if (rule.FilterMode == RowFilterMode.None)
            return rule;

        switch (rule.FilterMode)
        {
            case RowFilterMode.ChoiceColumns:
            case RowFilterMode.FateEventWidget:
            {
                var dialogue = IsComponentEnabled(configuration, NativeComponent.Talk);
                var selection = IsComponentEnabled(configuration, NativeComponent.Selection);
                if (dialogue && selection)
                    return rule with { RowFilter = ScriptRowFilter.All, FilterMode = RowFilterMode.None };

                var filter = ScriptRowFilter.None;
                if (dialogue)
                    filter |= ScriptRowFilter.Dialogue;
                if (selection)
                    filter |= ScriptRowFilter.Selection;

                return rule with { RowFilter = filter };
            }

            case RowFilterMode.NpcYellOutput:
            {
                var battleTalk = IsComponentEnabled(configuration, NativeComponent.BattleTalk);
                var chatBubbles = IsComponentEnabled(configuration, NativeComponent.ChatBubbles);
                if (battleTalk && chatBubbles)
                    return rule with { RowFilter = ScriptRowFilter.All, FilterMode = RowFilterMode.None };

                var filter = ScriptRowFilter.None;
                if (battleTalk)
                    filter |= ScriptRowFilter.BattleTalk;
                if (chatBubbles)
                    filter |= ScriptRowFilter.ChatBubbles;

                return rule with { RowFilter = filter };
            }

            default:
                return rule;
        }
    }

    /// <summary>
    /// Script pages and the components that can show them. Shared story and mixed NPC/menu script
    /// roots (<c>quest/</c>, <c>story/</c>, <c>opening/</c>, <c>cut_scene/</c>, <c>custom/</c>,
    /// <c>content/</c>, <c>raid/</c>, <c>warp/</c>, <c>transport/</c>, <c>leve/</c>,
    /// <c>guild_order/</c>, and <c>shop/</c>) carry a row-level <see cref="ScriptRowFilter"/> so
    /// dialogue, journal/objectives, choices, battle talk, bubbles, and UI rows stay separated
    /// when only a subset of those components is enabled. The first string column is the dump
    /// text key and is never written.
    /// </summary>
    public static IReadOnlyList<NativeSheetRule> ScriptRules(
        Configuration configuration,
        IEnumerable<string> sheetNames)
    {
        var rules = new List<NativeSheetRule>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var sheetName in sheetNames)
        {
            if (!NativeSheetCatalog.IsScriptSheet(sheetName) || !seen.Add(sheetName))
                continue;

            var enabled = ScriptOwnersFor(sheetName)
                .Where(component => IsComponentEnabled(configuration, component))
                .ToArray();

            if (enabled.Length == 0)
                continue;

            var rowFilter = ScriptRowFilterFor(configuration, sheetName);
            if (rowFilter == ScriptRowFilter.None)
                continue;

            var filterMode = rowFilter == ScriptRowFilter.All ? RowFilterMode.None : RowFilterMode.ScriptKey;
            rules.Add(new NativeSheetRule(sheetName, enabled, false, RowFilter: rowFilter, FilterMode: filterMode));
        }

        rules.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Sheet, right.Sheet));
        return rules;
    }

    /// <summary>Compatibility helper for tests asking about Talk script rules.</summary>
    public static IReadOnlyList<NativeSheetRule> TalkScriptRules(
        Configuration configuration,
        IEnumerable<string> sheetNames)
        => ScriptRules(configuration, sheetNames);

    /// <summary>Adds the script pages the raw source holds to the fixed rules.</summary>
    public static IReadOnlyList<NativeSheetRule> ExpandScripts(
        Configuration configuration,
        IReadOnlyList<NativeSheetRule> rules,
        IEnumerable<string> sheetNames)
    {
        var scripts = ScriptRules(configuration, sheetNames);
        return scripts.Count == 0 ? rules : rules.Concat(scripts).ToArray();
    }

    /// <summary>Owners of a script sheet based on its folder root.</summary>
    public static NativeComponent[] ScriptOwnersFor(string sheetName)
    {
        var root = sheetName.Split('/', 2)[0];
        return root switch
        {
            "cut_scene" => [NativeComponent.Talk, NativeComponent.Subtitles, NativeComponent.Selection],
            "quest" or "story" or "opening" =>
            [
                NativeComponent.Talk,
                NativeComponent.QuestDetails,
                NativeComponent.Selection,
                NativeComponent.BattleTalk,
                NativeComponent.ChatBubbles,
            ],
            "dungeon" => [NativeComponent.Talk, NativeComponent.Subtitles],
            "raid" or "warp" or "transport" or "content" or "leve" or "guild_order" =>
                [NativeComponent.Talk, NativeComponent.Selection],
            "custom" => [NativeComponent.Talk, NativeComponent.Selection, NativeComponent.Menus],
            "shop" => [NativeComponent.Selection, NativeComponent.Menus],
            "system" => [NativeComponent.Selection],
            _ => [NativeComponent.Talk],
        };
    }

    /// <summary>
    /// Row categories that should be translated inside <paramref name="sheetName"/> for the active
    /// configuration. Shared story and mixed NPC/menu roots filter rows by their column-0 script
    /// key; single-category roots (<c>dungeon/</c>, <c>system/</c>) and
    /// <see cref="Configuration.PageAllSheets"/> translate all rows when enabled.
    /// </summary>
    public static ScriptRowFilter ScriptRowFilterFor(Configuration configuration, string sheetName)
    {
        if (!NativeSheetCatalog.IsScriptSheet(sheetName))
            return ScriptRowFilter.All;

        if (configuration.PageAllSheets)
            return ScriptRowFilter.All;

        var root = sheetName.Split('/', 2)[0];
        switch (root)
        {
            case "quest":
            case "story":
            case "opening":
            {
                var filter = ScriptRowFilter.None;
                if (IsComponentEnabled(configuration, NativeComponent.Talk))
                    filter |= ScriptRowFilter.Dialogue;
                if (IsComponentEnabled(configuration, NativeComponent.QuestDetails))
                    filter |= ScriptRowFilter.Quest | ScriptRowFilter.Ui;
                if (IsComponentEnabled(configuration, NativeComponent.Selection))
                    filter |= ScriptRowFilter.Selection;
                if (IsComponentEnabled(configuration, NativeComponent.BattleTalk))
                    filter |= ScriptRowFilter.BattleTalk;
                if (IsComponentEnabled(configuration, NativeComponent.ChatBubbles))
                    filter |= ScriptRowFilter.ChatBubbles;
                return filter;
            }

            case "cut_scene":
            {
                var dialogue = IsComponentEnabled(configuration, NativeComponent.Talk)
                               || IsComponentEnabled(configuration, NativeComponent.Subtitles);
                var selection = IsComponentEnabled(configuration, NativeComponent.Selection);
                if (dialogue && selection)
                    return ScriptRowFilter.All;

                var filter = ScriptRowFilter.None;
                if (dialogue)
                    filter |= ScriptRowFilter.Dialogue;
                if (selection)
                    filter |= ScriptRowFilter.Selection;
                return filter;
            }

            case "raid":
            case "warp":
            case "transport":
            case "content":
            case "leve":
            case "guild_order":
            {
                var dialogue = IsComponentEnabled(configuration, NativeComponent.Talk);
                var selection = IsComponentEnabled(configuration, NativeComponent.Selection);
                if (dialogue && selection)
                    return ScriptRowFilter.All;

                var filter = ScriptRowFilter.None;
                if (dialogue)
                    filter |= ScriptRowFilter.Dialogue;
                if (selection)
                    filter |= ScriptRowFilter.Selection;
                return filter;
            }

            case "custom":
            {
                var dialogue = IsComponentEnabled(configuration, NativeComponent.Talk);
                var selection = IsComponentEnabled(configuration, NativeComponent.Selection);
                var ui = IsComponentEnabled(configuration, NativeComponent.Menus);
                if (dialogue && selection && ui)
                    return ScriptRowFilter.All;

                var filter = ScriptRowFilter.None;
                if (dialogue)
                    filter |= ScriptRowFilter.Dialogue;
                if (selection)
                    filter |= ScriptRowFilter.Selection;
                if (ui)
                    filter |= ScriptRowFilter.Ui;
                return filter;
            }

            case "shop":
            {
                var selection = IsComponentEnabled(configuration, NativeComponent.Selection);
                var ui = IsComponentEnabled(configuration, NativeComponent.Menus);
                if (selection && ui)
                    return ScriptRowFilter.All;

                var filter = ScriptRowFilter.None;
                if (selection)
                    filter |= ScriptRowFilter.Selection;
                if (ui)
                    filter |= ScriptRowFilter.Ui;
                return filter;
            }

            default:
                return ScriptOwnersFor(sheetName).Any(component => IsComponentEnabled(configuration, component))
                    ? ScriptRowFilter.All
                    : ScriptRowFilter.None;
        }
    }

    /// <summary>The script component groups that change the page cache key.</summary>
    public static IReadOnlyList<NativeComponent> ScriptComponents(Configuration configuration)
        => new[]
            {
                NativeComponent.Talk,
                NativeComponent.Subtitles,
                NativeComponent.Selection,
                NativeComponent.BattleTalk,
                NativeComponent.ChatBubbles,
                NativeComponent.QuestDetails,
                NativeComponent.Menus,
            }
            .Where(component => IsComponentEnabled(configuration, component))
            .ToArray();

    /// <summary>True when the configuration asks the page service to prepare this component.</summary>
    public static bool IsComponentEnabled(Configuration configuration, NativeComponent component)
        => PageRequested(configuration, component);

    /// <summary>The surface that owns a page component.</summary>
    public static TranslationSurface? SurfaceFor(NativeComponent component)
        => component switch
        {
            NativeComponent.Talk => TranslationSurface.Talk,
            NativeComponent.Subtitles => TranslationSurface.Subtitle,
            NativeComponent.Selection => TranslationSurface.Selection,
            NativeComponent.BattleTalk => TranslationSurface.BattleTalk,
            NativeComponent.ChatBubbles => TranslationSurface.ChatBubbles,
            NativeComponent.Quests => TranslationSurface.Quests,
            NativeComponent.QuestDetails => TranslationSurface.QuestDetails,
            NativeComponent.Names => TranslationSurface.Nameplates,
            NativeComponent.CollectibleNames => TranslationSurface.CollectibleNames,
            NativeComponent.Items => TranslationSurface.Items,
            NativeComponent.ItemDescriptions => TranslationSurface.ItemDescriptions,
            NativeComponent.Actions => TranslationSurface.Actions,
            NativeComponent.ActionDescriptions => TranslationSurface.ActionDescriptions,
            NativeComponent.StatusNames => TranslationSurface.StatusNames,
            NativeComponent.StatusDescriptions => TranslationSurface.StatusDescriptions,
            NativeComponent.Map => TranslationSurface.Map,
            NativeComponent.Menus => TranslationSurface.Menus,
            NativeComponent.Duties => TranslationSurface.Duties,
            NativeComponent.DutyDescriptions => TranslationSurface.DutyDescriptions,
            NativeComponent.ChatLog => TranslationSurface.ChatLog,
            NativeComponent.Social => TranslationSurface.Social,
            NativeComponent.Others => TranslationSurface.Others,
            _ => null,
        };

    /// <summary>Resolve the active mode for a surface. Page availability comes from the hook.</summary>
    public static DisplayMode ModeFor(Configuration configuration, TranslationSurface surface)
    {
        var descriptor = SurfaceRegistry.For(surface);
        var pageServed = descriptor.PageComponent is { } component
                         && NativeUiRuntime.Serving
                         && NativeUiRuntime.IsServed(component);

        // Font availability is gated by the first-run check and the native-mode warning in
        // settings. The resolver keeps the parameter so a future live probe can use it.
        return DisplayModeResolver.Resolve(
            configuration,
            surface,
            pageServed,
            fontAvailable: true,
            automationPluginInstalled: false).Mode;
    }

    public static bool IsSurfaceEnabled(Configuration configuration, TranslationSurface surface)
        => ModeFor(configuration, surface) != DisplayMode.Off;

    public static bool IsInGameText(Configuration configuration, TranslationSurface surface)
        => ModeFor(configuration, surface) == DisplayMode.InGameText;

    public static bool IsOverlay(Configuration configuration, TranslationSurface surface)
        => ModeFor(configuration, surface) == DisplayMode.Overlay;

    /// <summary>True when the configuration asks for a page for this component.</summary>
    public static bool PageRequested(Configuration configuration, NativeComponent component)
    {
        if (!configuration.Enabled || (!configuration.NativeUiEnabled && !configuration.PageAllSheets))
            return false;

        if (configuration.PageAllSheets)
            return true;

        var surface = SurfaceFor(component);
        if (surface is null)
            return false;

        return DisplayModeResolver.Resolve(
            configuration,
            surface.Value,
            pageServed: true,
            fontAvailable: true,
            automationPluginInstalled: false).Mode == DisplayMode.NativePage;
    }

    /// <summary>
    /// True when the page hook owns this component right now. Handlers check this so a pack
    /// that is missing or still preparing leaves the existing path working.
    /// </summary>
    public static bool Claims(Configuration configuration, NativeComponent component)
    {
        var surface = SurfaceFor(component);
        return surface is not null && ModeFor(configuration, surface.Value) == DisplayMode.NativePage;
    }

    /// <summary>
    /// The sheet whose page proves a component is covered. A missing secondary sheet does not
    /// take the handler down for the whole component.
    /// </summary>
    public static string PrimarySheet(NativeComponent component)
        => component switch
        {
            NativeComponent.Talk => "DefaultTalk",
            NativeComponent.Subtitles => "MovieSubtitle",
            NativeComponent.Selection => "Warp",
            NativeComponent.BattleTalk => "NpcYell",
            NativeComponent.ChatBubbles => "Balloon",
            NativeComponent.Quests => "Quest",
            NativeComponent.QuestDetails => "Fate",
            NativeComponent.Names => "ENpcResident",
            NativeComponent.CollectibleNames => "Mount",
            NativeComponent.Items => "Item",
            NativeComponent.ItemDescriptions => "EventItemHelp",
            NativeComponent.Actions => "Action",
            NativeComponent.ActionDescriptions => "ActionTransient",
            NativeComponent.StatusNames => "Status",
            NativeComponent.StatusDescriptions => "Status",
            NativeComponent.Map => "PlaceName",
            NativeComponent.Menus => "Addon",
            NativeComponent.Duties => "ContentFinderCondition",
            NativeComponent.DutyDescriptions => "ContentFinderConditionTransient",
            NativeComponent.ChatLog => "LogMessage",
            NativeComponent.Social => "Emote",
            _ => string.Empty,
        };

    /// <summary>True when any enabled component needs the raw EXD source.</summary>
    public static bool UsesRawComponents(Configuration configuration)
        => configuration.Enabled && EnabledRules(configuration).Count > 0;

    public static bool IsBilingual(Configuration configuration, NativeComponent component)
    {
        if (!NameComponents.Contains(component) || !IsComponentEnabled(configuration, component))
            return false;

        var surface = SurfaceFor(component);
        return surface is not null && configuration.SurfaceSettingsFor(surface.Value).ShowEnglish;
    }
}
