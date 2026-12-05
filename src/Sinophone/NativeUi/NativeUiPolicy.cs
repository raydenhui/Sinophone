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
}

/// <summary>
/// Which native sheets a component owns, and whether the short name is bilingual.
/// </summary>
/// <remarks>
/// One sheet appears once. A sheet shared by two components, such as <c>NpcYell</c>, is
/// served when either component is on. A short-name rule keeps only the columns that hold the
/// name, because a description should not grow a bracketed English copy.
/// </remarks>
public sealed record NativeSheetRule(
    string Sheet,
    NativeComponent[] Components,
    string[] Columns,
    bool Bilingual,
    string[]? BilingualColumns = null)
{
    public bool IsEnabled(Configuration configuration)
        => Components.Any(component => NativeUiPolicy.IsComponentEnabled(configuration, component));

    public NativePageTextMode Mode(Configuration configuration)
        => Bilingual
           && Components.Any(component => NativeUiPolicy.IsBilingual(configuration, component))
            ? NativePageTextMode.Bilingual
            : NativePageTextMode.Chinese;

    public IReadOnlySet<string>? BilingualColumnSet()
        => BilingualColumns is { Length: > 0 }
            ? new HashSet<string>(BilingualColumns, StringComparer.Ordinal)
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
    private static readonly NativeSheetRule[] RuleList =
    [
        // Story & Dialogue: Talk
        new("DefaultTalk", [NativeComponent.Talk], [], false),
        new("GimmickTalk", [NativeComponent.Talk], [], false),
        new("GuildleveAssignmentTalk", [NativeComponent.Talk], [], false),
        new("CraftLeveTalk", [NativeComponent.Talk], [], false),
        new("GimmickYesNo", [NativeComponent.Talk, NativeComponent.Selection], [], false),
        new("GoldSaucerTalk", [NativeComponent.Talk, NativeComponent.Selection], [], false),
        new("MassivePcContentTextData", [NativeComponent.Talk], [], false),
        new("SnipeTalk", [NativeComponent.Talk], [], false),
        new("WKSMissionText", [NativeComponent.Talk], [], false),
        new("WKSText", [NativeComponent.Talk], [], false),
        new("WKSEmergencyInfoText", [NativeComponent.Talk], [], false),
        new("HWDDevLevelWebText", [NativeComponent.Talk], [], false),
        new("InclusionShopWelcomText", [NativeComponent.Talk], [], false),
        new("QuickChatTransient", [NativeComponent.Talk], [], false),
        new("PublicContentTextData", [NativeComponent.Talk], [], false),
        new("PartyContentTextData", [NativeComponent.Talk], [], false),
        new("RideShootingTextData", [NativeComponent.Talk], [], false),
        new("AnimaWeapon5SpiritTalkParam", [NativeComponent.Talk], [], false),
        new("AnimaWeaponFUITalkParam", [NativeComponent.Talk], [], false),
        new("CSBonusTextData", [NativeComponent.Talk], [], false),
        new("GoldSaucerTextData", [NativeComponent.Talk], [], false),

        // Story & Dialogue: Subtitles
        new("MovieSubtitle", [NativeComponent.Subtitles], [], false),
        new("MovieSubtitle500", [NativeComponent.Subtitles], [], false),
        new("MovieSubtitleVoyage", [NativeComponent.Subtitles], [], false),
        new("CutsceneName", [NativeComponent.Subtitles], [], false),

        // Story & Dialogue: Selection
        new("Warp", [NativeComponent.Selection], ["Question"], false),
        new("WarpLogic", [NativeComponent.Selection], [], false),
        new("CustomTalk", [NativeComponent.Selection, NativeComponent.Menus], ["Name"], false),
        new("Addon", [NativeComponent.Selection, NativeComponent.Menus], [], false),
        new("PreHandler", [NativeComponent.Selection], [], false),
        new("PointMenu", [NativeComponent.Selection], [], false),
        new("PointMenuString", [NativeComponent.Selection], [], false),
        new("HalloweenNpcSelect", [NativeComponent.Selection], [], false),

        // Story & Dialogue: Battle talk & Chat bubbles
        new("NpcYell", [NativeComponent.BattleTalk, NativeComponent.ChatBubbles], [], false),
        new("InstanceContentTextData", [NativeComponent.BattleTalk], [], false),
        new("ContentTalk", [NativeComponent.BattleTalk], [], false),
        new("Balloon", [NativeComponent.ChatBubbles], [], false),
        new("ChatBubbleSampeTextList", [NativeComponent.ChatBubbles], [], false),
        new("ChatBubbleType", [NativeComponent.ChatBubbles], [], false),

        // Story & Dialogue: Quests & Journal
        new("Quest", [NativeComponent.Quests], ["Name"], false),
        new("CompleteJournal", [NativeComponent.Quests], ["Name"], false),
        new("CompleteJournalCategory", [NativeComponent.Quests], [], false),
        new("QuestChapter", [NativeComponent.Quests], [], false),
        new("ScenarioTree", [NativeComponent.Quests], [], false),
        new("ScenarioTreeTips", [NativeComponent.Quests], [], false),
        new("ScenarioTreeTipsClassQuest", [NativeComponent.Quests], [], false),
        new("ContentTodo", [NativeComponent.Quests], [], false),
        new("MassivePcContentTodo", [NativeComponent.Quests], [], false),
        new("QuestCustomTodo", [NativeComponent.Quests], [], false),
        new("QuestSelectTitle", [NativeComponent.Quests], [], false),
        new("WKSMissionToDo", [NativeComponent.Quests], [], false),
        new("DeliveryQuest", [NativeComponent.Quests], [], false),
        new("LegacyQuest", [NativeComponent.Quests], [], false),
        new("JournalCategory", [NativeComponent.Quests], [], false),
        new("JournalGenre", [NativeComponent.Quests], [], false),
        new("JournalSection", [NativeComponent.Quests], [], false),
        new("QuestRedoChapterUI", [NativeComponent.Quests], [], false),
        new("QuestRedoChapterUICategory", [NativeComponent.Quests], [], false),
        new("QuestRedoChapterUITab", [NativeComponent.Quests], [], false),
        new("QuestRewardOther", [NativeComponent.Quests], [], false),
        new("ScenarioType", [NativeComponent.Quests], [], false),
        new("Leve", [NativeComponent.Quests], [], false),
        new("LeveAssignmentType", [NativeComponent.Quests], [], false),
        new("LeveClient", [NativeComponent.Quests], [], false),
        new("LeveString", [NativeComponent.Quests], [], false),
        new("GuildleveAssignment", [NativeComponent.Quests], [], false),
        new("GuildOrder", [NativeComponent.Quests], [], false),
        new("Fate", [NativeComponent.Quests], [], false),
        new("FateEvent", [NativeComponent.Quests], [], false),
        new("DynamicEvent", [NativeComponent.Quests], [], false),
        new("DynamicEventEnemyType", [NativeComponent.Quests], [], false),
        new("DynamicEventSingleBattle", [NativeComponent.Quests], [], false),
        new("BeastTribe", [NativeComponent.Quests], [], false),
        new("BeastReputationRank", [NativeComponent.Quests], [], false),
        new("AkatsukiNoteString", [NativeComponent.Quests], [], false),
        new("MYCWarResultNotebook", [NativeComponent.Quests], [], false),
        new("VVDNotebookContents", [NativeComponent.Quests], [], false),
        new("VVDNotebookSeries", [NativeComponent.Quests], [], false),
        new("VVDVoteRouteLabel", [NativeComponent.Quests], [], false),
        new("MKDLore", [NativeComponent.Quests], [], false),
        new("McGuffinUIData", [NativeComponent.Quests], [], false),
        new("MonsterNote", [NativeComponent.Quests], [], false),
        new("WeeklyBingoText", [NativeComponent.Quests], [], false),
        new("PhantomWeaponExTodo", [NativeComponent.Quests], [], false),
        new("PhantomWeaponExTodoDetailTxt", [NativeComponent.Quests], [], false),
        new("RelicNoteCategory", [NativeComponent.Quests], [], false),
        new("SkyIsland2Mission", [NativeComponent.Quests], [], false),
        new("SkyIsland2MissionDetail", [NativeComponent.Quests], [], false),
        new("Description", [NativeComponent.Quests], [], false),
        new("DescriptionStandAloneTransient", [NativeComponent.Quests], [], false),
        new("DescriptionString", [NativeComponent.Quests], [], false),
        new("LoadingTips", [NativeComponent.Quests], [], false),
        new("LoadingTipsSub", [NativeComponent.Quests], [], false),
        new("ContentsTutorial", [NativeComponent.Quests], [], false),
        new("ContentsTutorialPage", [NativeComponent.Quests], [], false),
        new("EventTutorial", [NativeComponent.Quests], [], false),
        new("EventTutorialPage", [NativeComponent.Quests], [], false),
        new("HowTo", [NativeComponent.Quests], [], false),
        new("HowToCategory", [NativeComponent.Quests], [], false),
        new("HowToPage", [NativeComponent.Quests], [], false),
        new("GuideTitle", [NativeComponent.Quests], [], false),
        new("GuidePageString", [NativeComponent.Quests], [], false),
        new("MultipleHelp", [NativeComponent.Quests], [], false),
        new("MultipleHelpString", [NativeComponent.Quests], [], false),
        new("Adventure", [NativeComponent.Quests], [], false),

        // Names & World: Names
        new("ENpcResident", [NativeComponent.Names], ["Singular", "Plural", "Title"], true, ["Singular"]),
        new("BNpcName", [NativeComponent.Names], ["Singular", "Plural"], true, ["Singular"]),
        new("EObjName", [NativeComponent.Names], ["Singular", "Plural"], true, ["Singular"]),
        new("SnipeTalkName", [NativeComponent.Names], ["Name"], true),
        new("Companion", [NativeComponent.Names], [], false),
        new("CompanionMove", [NativeComponent.Names], [], false),
        new("CompanionTransient", [NativeComponent.Names], [], false),
        new("Mount", [NativeComponent.Names], [], false),
        new("MountTransient", [NativeComponent.Names], [], false),
        new("Pet", [NativeComponent.Names], [], false),
        new("PetMirage", [NativeComponent.Names], [], false),
        new("MinionRace", [NativeComponent.Names], [], false),
        new("MinionRules", [NativeComponent.Names], [], false),
        new("MinionSkillType", [NativeComponent.Names], [], false),
        new("MinionStage", [NativeComponent.Names], [], false),
        new("Ornament", [NativeComponent.Names], [], false),
        new("OrnamentTransient", [NativeComponent.Names], [], false),
        new("Race", [NativeComponent.Names], [], false),
        new("Tribe", [NativeComponent.Names], [], false),
        new("GuardianDeity", [NativeComponent.Names], [], false),
        new("CharaMakeName", [NativeComponent.Names], [], false),
        new("CharaMakeType", [NativeComponent.Names], [], false),
        new("DawnMemberUIParam", [NativeComponent.Names], [], false),
        new("HugeCraftworksNpc", [NativeComponent.Names], [], false),
        new("EmjVoiceNpc", [NativeComponent.Names], [], false),
        new("Title", [NativeComponent.Names], [], false),
        new("OnlineStatus", [NativeComponent.Names], [], false),

        // Names & World: Items & Shops
        new("Item", [NativeComponent.Items], ["Name", "Singular", "Plural", "Description"], true, ["Name", "Singular"]),
        new("EventItem", [NativeComponent.Items], ["Singular", "Plural", "Name"], true, ["Name", "Singular"]),
        new("EventItemCategory", [NativeComponent.Items], [], false),
        new("EventItemHelp", [NativeComponent.Items], [], false),
        new("ItemSearchCategory", [NativeComponent.Items], [], false),
        new("ItemSeries", [NativeComponent.Items], [], false),
        new("ItemSpecialBonus", [NativeComponent.Items], [], false),
        new("ItemUICategory", [NativeComponent.Items], [], false),
        new("CabinetSubCategory", [NativeComponent.Items], [], false),
        new("Stain", [NativeComponent.Items], [], false),
        new("Glasses", [NativeComponent.Items], [], false),
        new("GlassesStyle", [NativeComponent.Items], [], false),
        new("SpecialShopItemCategory", [NativeComponent.Items], [], false),
        new("GilShop", [NativeComponent.Items], [], false),
        new("CollectablesShop", [NativeComponent.Items], [], false),
        new("CollectablesShopItemGroup", [NativeComponent.Items], [], false),
        new("DisposalShop", [NativeComponent.Items], [], false),
        new("DisposalShopFilterType", [NativeComponent.Items], [], false),
        new("FccShop", [NativeComponent.Items], [], false),
        new("GCShopItemCategory", [NativeComponent.Items], [], false),
        new("InclusionShop", [NativeComponent.Items], [], false),
        new("LotteryExchangeShop", [NativeComponent.Items], [], false),
        new("FittingShopCategory", [NativeComponent.Items], [], false),
        new("FittingShopItemSet", [NativeComponent.Items], [], false),
        new("TomestoneConvert", [NativeComponent.Items], [], false),
        new("BuddyEquip", [NativeComponent.Items], [], false),
        new("EurekaAetherItem", [NativeComponent.Items], [], false),
        new("DeepDungeonItem", [NativeComponent.Items], [], false),
        new("DeepDungeonEquipment", [NativeComponent.Items], [], false),
        new("MYCTemporaryItemUICategory", [NativeComponent.Items], [], false),
        new("FishParameter", [NativeComponent.Items], [], false),
        new("SpearfishingComboTarget", [NativeComponent.Items], [], false),
        new("SpearfishingEcology", [NativeComponent.Items], [], false),
        new("SpearfishingItem", [NativeComponent.Items], [], false),
        new("AquariumWater", [NativeComponent.Items], [], false),
        new("FurnitureCatalogCategory", [NativeComponent.Items], [], false),
        new("YardCatalogCategory", [NativeComponent.Items], [], false),
        new("SecretRecipeBook", [NativeComponent.Items], [], false),
        new("RecipeSubCategory", [NativeComponent.Items], [], false),
        new("NotebookDivision", [NativeComponent.Items], [], false),
        new("NotebookDivisionCategory", [NativeComponent.Items], [], false),
        new("CompanyCraftDraft", [NativeComponent.Items], [], false),
        new("CompanyCraftDraftCategory", [NativeComponent.Items], [], false),
        new("CompanyCraftManufactoryState", [NativeComponent.Items], [], false),
        new("CompanyCraftType", [NativeComponent.Items], [], false),
        new("BankaCraftWorks", [NativeComponent.Items], [], false),
        new("SharlayanCraftWorks", [NativeComponent.Items], [], false),
        new("ValentionSweetsMaterial", [NativeComponent.Items], [], false),
        new("ValentionSweetsRecipe", [NativeComponent.Items], [], false),
        new("Orchestrion", [NativeComponent.Items], [], false),
        new("OrchestrionCategory", [NativeComponent.Items], [], false),
        new("TripleTriadCard", [NativeComponent.Items], [], false),
        new("TripleTriadCardType", [NativeComponent.Items], [], false),

        // Names & World: Actions, Jobs & Status
        new("Action", [NativeComponent.Actions], ["Name"], true),
        new("ActionTransient", [NativeComponent.ActionDescriptions], ["Description"], false),
        new("Status", [NativeComponent.Actions], ["Name", "Description"], true, ["Name"]),
        new("Trait", [NativeComponent.Actions], ["Name"], true),
        new("ClassJob", [NativeComponent.Actions], ["Name"], true),
        new("ActionCategory", [NativeComponent.Actions], [], false),
        new("ActionComboRoute", [NativeComponent.Actions], [], false),
        new("ActionComboRouteTransient", [NativeComponent.ActionDescriptions], [], false),
        new("CraftAction", [NativeComponent.Actions], [], false),
        new("GeneralAction", [NativeComponent.Actions], [], false),
        new("BuddyAction", [NativeComponent.Actions], [], false),
        new("PetAction", [NativeComponent.Actions], [], false),
        new("CompanyAction", [NativeComponent.Actions], [], false),
        new("BgcArmyAction", [NativeComponent.Actions], [], false),
        new("BgcArmyActionTransient", [NativeComponent.ActionDescriptions], [], false),
        new("AozActionTransient", [NativeComponent.ActionDescriptions], [], false),
        new("EventAction", [NativeComponent.Actions], [], false),
        new("ExtraCommand", [NativeComponent.Actions], [], false),
        new("TraitTransient", [NativeComponent.ActionDescriptions], [], false),
        new("PvPSelectTrait", [NativeComponent.Actions], [], false),
        new("PvPSelectTraitTransient", [NativeComponent.ActionDescriptions], [], false),
        new("ClassJobActionUICategory", [NativeComponent.Actions], [], false),
        new("ClassJobCategory", [NativeComponent.Actions], [], false),
        new("BaseParam", [NativeComponent.Actions], [], false),
        new("AttackType", [NativeComponent.Actions], [], false),
        new("GatheringCondition", [NativeComponent.Actions], [], false),
        new("GatheringPointBonusType", [NativeComponent.Actions], [], false),
        new("GatheringSubCategory", [NativeComponent.Actions], [], false),
        new("GatheringType", [NativeComponent.Actions], [], false),
        new("CraftType", [NativeComponent.Actions], [], false),
        new("MKDSupportJob", [NativeComponent.Actions], [], false),
        new("MKDTrait", [NativeComponent.Actions], [], false),
        new("MiniGameTurnBreakAction", [NativeComponent.Actions], [], false),
        new("MiniGameTurnBreakStatus", [NativeComponent.Actions], [], false),
        new("DeepDungeon", [NativeComponent.Actions], [], false),
        new("DeepDungeon4GimmickEffectTransient", [NativeComponent.ActionDescriptions], [], false),
        new("DeepDungeonDemiclone", [NativeComponent.Actions], [], false),
        new("DeepDungeonFloorEffectUI", [NativeComponent.Actions], [], false),
        new("DeepDungeonMagicStone", [NativeComponent.Actions], [], false),
        new("EurekaMagiciteItemType", [NativeComponent.Actions], [], false),
        new("Relic6Magicite", [NativeComponent.Actions], [], false),
        new("Perform", [NativeComponent.Actions], [], false),
        new("PerformGuideScore", [NativeComponent.Actions], [], false),
        new("PerformTransient", [NativeComponent.ActionDescriptions], [], false),

        // Names & World: Map & Places
        new("PlaceName", [NativeComponent.Map], ["Name", "Name{NoArticle}"], true, ["Name", "Name{NoArticle}"]),
        new("Aetheryte", [NativeComponent.Map], ["Singular"], true),
        // The Map sheet's only string column is an internal path ("f1t1/00"), so its map name
        // comes from PlaceName. A Map rule would find no display text.
        new("TerritoryType", [NativeComponent.Map], ["Name"], true),
        new("Town", [NativeComponent.Map], [], false),
        new("Weather", [NativeComponent.Map], [], false),
        new("ExVersion", [NativeComponent.Map], [], false),
        new("ChocoboTaxiStand", [NativeComponent.Map], [], false),
        new("FishingSpot", [NativeComponent.Map], [], false),
        new("GatheringPointName", [NativeComponent.Map], [], false),
        new("FieldMarker", [NativeComponent.Map], [], false),
        new("Marker", [NativeComponent.Map], [], false),
        new("PlayerSearchLocation", [NativeComponent.Map], [], false),
        new("PlayerSearchSubLocation", [NativeComponent.Map], [], false),
        new("WorldPhysicalDC", [NativeComponent.Map], [], false),
        new("WorldRegionGroup", [NativeComponent.Map], [], false),
        new("SubmarineMap", [NativeComponent.Map], [], false),
        new("SubmarineExploration", [NativeComponent.Map], [], false),
        new("SubmarineExplorationLog", [NativeComponent.Map], [], false),
        new("SubmarineSpecCategory", [NativeComponent.Map], [], false),
        new("AirshipExplorationLog", [NativeComponent.Map], [], false),
        new("AirshipExplorationParamType", [NativeComponent.Map], [], false),
        new("AirshipExplorationPoint", [NativeComponent.Map], [], false),
        new("IKDRoute", [NativeComponent.Map], [], false),
        new("WKSPlanetSelect", [NativeComponent.Map], [], false),

        // UI & Systems: Menus & HUD
        new("GimmickBill", [NativeComponent.Menus], ["Column0"], false),
        new("SpecialShop", [NativeComponent.Menus], ["Name"], false),
        new("TopicSelect", [NativeComponent.Menus], ["Name"], false),
        new("InclusionShopCategory", [NativeComponent.Menus], ["Name"], false),
        new("Treasure", [NativeComponent.Menus], ["Column0"], false),
        new("MainCommand", [NativeComponent.Menus], ["Name", "Description"], false),
        new("AddonTransient", [NativeComponent.Menus], [], false),
        new("MainCommandCategory", [NativeComponent.Menus], [], false),
        new("Hud", [NativeComponent.Menus], [], false),
        new("ConfigKey", [NativeComponent.Menus], [], false),
        new("Lobby", [NativeComponent.Menus], [], false),
        new("Error", [NativeComponent.Menus], [], false),
        new("Completion", [NativeComponent.Menus], [], false),
        new("QuickChat", [NativeComponent.Menus], [], false),
        new("TextCommand", [NativeComponent.Menus], [], false),
        new("TextCommandParam", [NativeComponent.Menus], [], false),
        new("ColorFilter", [NativeComponent.Menus], [], false),
        new("Platform", [NativeComponent.Menus], [], false),
        new("WebGuidance", [NativeComponent.Menus], [], false),
        new("WebURL", [NativeComponent.Menus], [], false),
        new("Attributive", [NativeComponent.Menus], [], false),
        new("CreditCast", [NativeComponent.Menus], [], false),
        new("CreditListText", [NativeComponent.Menus], [], false),
        new("QTE", [NativeComponent.Menus], [], false),

        // UI & Systems: Duties, PvP & Achievements
        new("ContentFinderCondition", [NativeComponent.Duties], ["Name", "NameShort"], false),
        new("ContentFinderConditionTransient", [NativeComponent.Duties], [], false),
        new("ContentEntry", [NativeComponent.Duties], [], false),
        new("ContentGauge", [NativeComponent.Duties], [], false),
        new("ContentRoulette", [NativeComponent.Duties], [], false),
        new("ContentsNote", [NativeComponent.Duties], [], false),
        new("ContentsNoteCategory", [NativeComponent.Duties], [], false),
        new("ContentType", [NativeComponent.Duties], [], false),
        new("ContentUICategory", [NativeComponent.Duties], [], false),
        new("PublicContent", [NativeComponent.Duties], [], false),
        new("MassivePcContent", [NativeComponent.Duties], [], false),
        new("PartyContentTransient", [NativeComponent.Duties], [], false),
        new("DpsChallenge", [NativeComponent.Duties], [], false),
        new("AOZScore", [NativeComponent.Duties], [], false),
        new("ColosseumMatchRank", [NativeComponent.Duties], [], false),
        new("PvPRankTransient", [NativeComponent.Duties], [], false),
        new("ManeuversArmor", [NativeComponent.Duties], [], false),
        new("XPVPGroupActivity", [NativeComponent.Duties], [], false),
        new("Achievement", [NativeComponent.Duties], [], false),
        new("AchievementCategory", [NativeComponent.Duties], [], false),
        new("AchievementKind", [NativeComponent.Duties], [], false),
        new("IKDContentBonus", [NativeComponent.Duties], [], false),
        new("IKDPlayerMissionCondition", [NativeComponent.Duties], [], false),
        new("WKSAchievement", [NativeComponent.Duties], [], false),
        new("WKSCosmoToolName", [NativeComponent.Duties], [], false),
        new("WKSDevGrade", [NativeComponent.Duties], [], false),
        new("WKSFateControl", [NativeComponent.Duties], [], false),
        new("WKSItemSubCategory", [NativeComponent.Duties], [], false),
        new("WKSMechaEventData", [NativeComponent.Duties], [], false),
        new("WKSMissionUnit", [NativeComponent.Duties], [], false),
        new("WKSNextPlanetGuidance", [NativeComponent.Duties], [], false),
        new("WKSPioneeringTrailString", [NativeComponent.Duties], [], false),
        new("WKSPraiseUI", [NativeComponent.Duties], [], false),
        new("MKDRelicGrowth2Category", [NativeComponent.Duties], [], false),
        new("MKDRelicGrowth2ContentList", [NativeComponent.Duties], [], false),
        new("MKDRelicGrowth2Monster", [NativeComponent.Duties], [], false),
        new("HWDAnnounce", [NativeComponent.Duties], [], false),
        new("HWDCrafterSupplyTerm", [NativeComponent.Duties], [], false),
        new("HWDGathereInspectTerm", [NativeComponent.Duties], [], false),
        new("HWDInfoBoardArticle", [NativeComponent.Duties], [], false),
        new("HWDInfoBoardArticleTransient", [NativeComponent.Duties], [], false),
        new("HWDInfoBoardArticleType", [NativeComponent.Duties], [], false),
        new("HWDInfoBoardBackNumber", [NativeComponent.Duties], [], false),

        // UI & Systems: Chat log & System messages
        new("LogMessage", [NativeComponent.ChatLog], [], false),
        new("LogFilter", [NativeComponent.ChatLog], [], false),
        new("LogKind", [NativeComponent.ChatLog], [], false),

        // UI & Systems: Social, FC & Housing
        new("Emote", [NativeComponent.Social], [], false),
        new("EmoteCategory", [NativeComponent.Social], [], false),
        new("EmoteTransient", [NativeComponent.Social], [], false),
        new("FCActivity", [NativeComponent.Social], [], false),
        new("FCActivityCategory", [NativeComponent.Social], [], false),
        new("FCAuthority", [NativeComponent.Social], [], false),
        new("FCAuthorityCategory", [NativeComponent.Social], [], false),
        new("FCChestName", [NativeComponent.Social], [], false),
        new("FCHierarchy", [NativeComponent.Social], [], false),
        new("FCProfile", [NativeComponent.Social], [], false),
        new("FCReputation", [NativeComponent.Social], [], false),
        new("FCRights", [NativeComponent.Social], [], false),
        new("GrandCompany", [NativeComponent.Social], [], false),
        new("GCRankGridaniaFemaleText", [NativeComponent.Social], [], false),
        new("GCRankGridaniaMaleText", [NativeComponent.Social], [], false),
        new("GCRankLimsaFemaleText", [NativeComponent.Social], [], false),
        new("GCRankLimsaMaleText", [NativeComponent.Social], [], false),
        new("GCRankUldahFemaleText", [NativeComponent.Social], [], false),
        new("GCRankUldahMaleText", [NativeComponent.Social], [], false),
        new("GcArmyCandidateCategory", [NativeComponent.Social], [], false),
        new("GcArmyExpedition", [NativeComponent.Social], [], false),
        new("GcArmyExpeditionTrait", [NativeComponent.Social], [], false),
        new("GcArmyExpeditionTraitCond", [NativeComponent.Social], [], false),
        new("GcArmyExpeditionType", [NativeComponent.Social], [], false),
        new("GcArmyTraining", [NativeComponent.Social], [], false),
        new("HousingAppeal", [NativeComponent.Social], [], false),
        new("HousingEmploymentNpcRace", [NativeComponent.Social], [], false),
        new("HousingMateAuthority", [NativeComponent.Social], [], false),
        new("HousingMerchantPose", [NativeComponent.Social], [], false),
        new("HousingPlacement", [NativeComponent.Social], [], false),
        new("HousingPreset", [NativeComponent.Social], [], false),
        new("HousingRenovation", [NativeComponent.Social], [], false),
        new("HousingUnplacement", [NativeComponent.Social], [], false),
        new("MateAuthorityCategory", [NativeComponent.Social], [], false),
        new("BannerBg", [NativeComponent.Social], [], false),
        new("BannerDecoration", [NativeComponent.Social], [], false),
        new("BannerDesignPreset", [NativeComponent.Social], [], false),
        new("BannerFrame", [NativeComponent.Social], [], false),
        new("BannerObtainHintType", [NativeComponent.Social], [], false),
        new("BannerTimeline", [NativeComponent.Social], [], false),
        new("CharaCardBase", [NativeComponent.Social], [], false),
        new("CharaCardDecoration", [NativeComponent.Social], [], false),
        new("CharaCardDesignCategory", [NativeComponent.Social], [], false),
        new("CharaCardDesignPreset", [NativeComponent.Social], [], false),
        new("CharaCardHeader", [NativeComponent.Social], [], false),
        new("CharaCardPlayStyle", [NativeComponent.Social], [], false),
        new("GroupPoseFrame", [NativeComponent.Social], [], false),
        new("GroupPoseStamp", [NativeComponent.Social], [], false),
        new("GroupPoseStampCategory", [NativeComponent.Social], [], false),
        new("GroupPoseStampFontColor", [NativeComponent.Social], [], false),
        new("TofuBg", [NativeComponent.Social], [], false),
        new("TofuEditParam", [NativeComponent.Social], [], false),
        new("TofuObject", [NativeComponent.Social], [], false),
        new("TofuObjectCategory", [NativeComponent.Social], [], false),
        new("TofuPreset", [NativeComponent.Social], [], false),
        new("TofuPresetCategory", [NativeComponent.Social], [], false),
        new("MJICraftworksObjectTheme", [NativeComponent.Social], [], false),
        new("MJIDisposalShopUICategory", [NativeComponent.Social], [], false),
        new("MJIHudMode", [NativeComponent.Social], [], false),
        new("MJIItemCategory", [NativeComponent.Social], [], false),
        new("MJIName", [NativeComponent.Social], [], false),
        new("MJIProgress", [NativeComponent.Social], [], false),
        new("MJIText", [NativeComponent.Social], [], false),
        new("ChocoboRaceAbility", [NativeComponent.Social], [], false),
        new("ChocoboRaceChallenge", [NativeComponent.Social], [], false),
        new("ChocoboRaceItem", [NativeComponent.Social], [], false),
        new("RacingChocoboName", [NativeComponent.Social], [], false),
        new("RacingChocoboNameCategory", [NativeComponent.Social], [], false),
        new("RacingChocoboParam", [NativeComponent.Social], [], false),
        new("GoldSaucerArcadeMachine", [NativeComponent.Social], [], false),
        new("GFateClimbing", [NativeComponent.Social], [], false),
        new("GFateStelth", [NativeComponent.Social], [], false),
        new("FashionCheckThemeCategory", [NativeComponent.Social], [], false),
        new("FashionCheckWeeklyTheme", [NativeComponent.Social], [], false),
        new("TripleTriadCompetition", [NativeComponent.Social], [], false),
        new("TripleTriadRule", [NativeComponent.Social], [], false),
        new("EmjAddon", [NativeComponent.Social], [], false),
        new("EmjCostumeData", [NativeComponent.Social], [], false),
        new("FGSAddon", [NativeComponent.Social], [], false),
        new("CircleActivity", [NativeComponent.Social], [], false),
        new("Omikuji", [NativeComponent.Social], [], false),
        new("OmikujiGuidance", [NativeComponent.Social], [], false),
        new("WeddingBGM", [NativeComponent.Social], [], false),
        new("RetainerTaskRandom", [NativeComponent.Social], [], false),
        new("XBMActionEffectType", [NativeComponent.Social], [], false),
        new("XBMActionTarget", [NativeComponent.Social], [], false),
        new("XBMElement", [NativeComponent.Social], [], false),
        new("XBMItem", [NativeComponent.Social], [], false),
        new("XBMItemType", [NativeComponent.Social], [], false),
        new("XBMPet", [NativeComponent.Social], [], false),
        new("XBMScoreBonus", [NativeComponent.Social], [], false),
        new("XBMScoreRank", [NativeComponent.Social], [], false),
        new("YKW", [NativeComponent.Social], [], false),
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
        => RuleList.Where(rule => rule.IsEnabled(configuration)).ToArray();

    /// <summary>
    /// Script pages and the components that can show them. Quest and duty pages belong to Talk;
    /// custom and shop pages also carry choices and menus, so they follow Selection and Menus even
    /// when Talk is off. The first string column is the dump text key and is never written.
    /// </summary>
    public static IReadOnlyList<NativeSheetRule> ScriptRules(
        Configuration configuration,
        NativeArtifact artifact)
        => ScriptRules(configuration, artifact, null);

    /// <summary>
    /// Script pages from both variants. The selected pack's columns win when both have the sheet.
    /// </summary>
    public static IReadOnlyList<NativeSheetRule> ScriptRules(
        Configuration configuration,
        NativeArtifact artifact,
        NativeArtifact? fallback)
    {
        var rules = new List<NativeSheetRule>();

        var sheets = new Dictionary<string, NativeSheet>(artifact.Sheets, StringComparer.Ordinal);
        if (fallback is not null)
        {
            foreach (var (sheetName, sheet) in fallback.Sheets)
                sheets.TryAdd(sheetName, sheet);
        }

        foreach (var (sheetName, sheet) in sheets)
        {
            if (!NativeSheetCatalog.IsScriptSheet(sheetName))
                continue;

            var owners = ScriptOwnersFor(sheetName);

            var enabled = owners
                .Where(component => IsComponentEnabled(configuration, component))
                .ToArray();

            if (enabled.Length == 0)
                continue;

            // The first string column is the dump text key. Every other string column can
            // hold display text (dialogue, choices, or the event's own caption). Do not
            // match the generated name: a dump can name the key column.
            var columns = sheet.Columns
                .Skip(1)
                .Select(column => column.Name)
                .ToArray();

            if (columns.Length > 0)
                rules.Add(new NativeSheetRule(sheetName, enabled, columns, false));
        }

        rules.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Sheet, right.Sheet));
        return rules;
    }

    /// <summary>Compatibility name for the tests and callers that only ask about Talk.</summary>
    public static IReadOnlyList<NativeSheetRule> TalkScriptRules(
        Configuration configuration,
        NativeArtifact artifact)
        => ScriptRules(configuration, artifact);

    /// <summary>Adds the script pages the pack actually holds to the fixed rules.</summary>
    public static IReadOnlyList<NativeSheetRule> ExpandScripts(
        Configuration configuration,
        IReadOnlyList<NativeSheetRule> rules,
        NativeArtifact artifact)
        => ExpandScripts(configuration, rules, artifact, null);

    public static IReadOnlyList<NativeSheetRule> ExpandScripts(
        Configuration configuration,
        IReadOnlyList<NativeSheetRule> rules,
        NativeArtifact artifact,
        NativeArtifact? fallback)
    {
        var scripts = ScriptRules(configuration, artifact, fallback);
        return scripts.Count == 0 ? rules : rules.Concat(scripts).ToArray();
    }

    /// <summary>Owners of a script sheet based on its folder root.</summary>
    public static NativeComponent[] ScriptOwnersFor(string sheetName)
    {
        var root = sheetName.Split('/', 2)[0];
        return root switch
        {
            "cut_scene" => [NativeComponent.Talk, NativeComponent.Subtitles],
            "quest" or "story" or "opening" or "leve" => [NativeComponent.Talk, NativeComponent.Quests],
            "guild_order" => [NativeComponent.Talk, NativeComponent.Quests, NativeComponent.Duties],
            "content" or "dungeon" or "raid" => [NativeComponent.Talk, NativeComponent.Duties],
            "custom" or "shop" or "system" =>
            [
                NativeComponent.Talk,
                NativeComponent.Selection,
                NativeComponent.Menus,
            ],
            "transport" or "warp" =>
            [
                NativeComponent.Talk,
                NativeComponent.Map,
                NativeComponent.Menus,
            ],
            _ => [NativeComponent.Talk],
        };
    }

    /// <summary>The script component groups that change the page cache key.</summary>
    public static IReadOnlyList<NativeComponent> ScriptComponents(Configuration configuration)
        => new[]
            {
                NativeComponent.Talk,
                NativeComponent.Subtitles,
                NativeComponent.Selection,
                NativeComponent.Quests,
                NativeComponent.Duties,
                NativeComponent.Menus,
                NativeComponent.Map,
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
            NativeComponent.Names => TranslationSurface.Nameplates,
            NativeComponent.Items => TranslationSurface.Items,
            NativeComponent.Actions => TranslationSurface.Actions,
            NativeComponent.ActionDescriptions => TranslationSurface.ActionDescriptions,
            NativeComponent.Map => TranslationSurface.Map,
            NativeComponent.Menus => TranslationSurface.Menus,
            NativeComponent.Duties => TranslationSurface.Duties,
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
            NativeComponent.Selection => "Addon",
            NativeComponent.BattleTalk => "NpcYell",
            NativeComponent.ChatBubbles => "Balloon",
            NativeComponent.Quests => "Quest",
            NativeComponent.Names => "ENpcResident",
            NativeComponent.Items => "Item",
            NativeComponent.Actions => "Action",
            NativeComponent.ActionDescriptions => "ActionTransient",
            NativeComponent.Map => "PlaceName",
            NativeComponent.Menus => "Addon",
            NativeComponent.Duties => "ContentFinderCondition",
            NativeComponent.ChatLog => "LogMessage",
            NativeComponent.Social => "Emote",
            _ => string.Empty,
        };

    /// <summary>True when any enabled component needs the raw EXD source.</summary>
    public static bool UsesRawComponents(Configuration configuration)
        => configuration.PageAllSheets
           || IsComponentEnabled(configuration, NativeComponent.Talk)
           || IsComponentEnabled(configuration, NativeComponent.Subtitles)
           || IsComponentEnabled(configuration, NativeComponent.Selection)
           || IsComponentEnabled(configuration, NativeComponent.Menus)
           || IsComponentEnabled(configuration, NativeComponent.BattleTalk)
           || IsComponentEnabled(configuration, NativeComponent.ChatBubbles)
           || IsComponentEnabled(configuration, NativeComponent.Quests)
           || IsComponentEnabled(configuration, NativeComponent.Duties)
           || IsComponentEnabled(configuration, NativeComponent.ChatLog)
           || IsComponentEnabled(configuration, NativeComponent.Social)
           || IsComponentEnabled(configuration, NativeComponent.Others)
           || IsComponentEnabled(configuration, NativeComponent.ActionDescriptions)
           || (IsComponentEnabled(configuration, NativeComponent.Names) && !IsBilingual(configuration, NativeComponent.Names))
           || (IsComponentEnabled(configuration, NativeComponent.Items) && !IsBilingual(configuration, NativeComponent.Items))
           || (IsComponentEnabled(configuration, NativeComponent.Actions) && !IsBilingual(configuration, NativeComponent.Actions))
           || (IsComponentEnabled(configuration, NativeComponent.Map) && !IsBilingual(configuration, NativeComponent.Map));

    /// <summary>
    /// True when <paramref name="rule"/> can be served from the raw EXD archive instead of
    /// requiring the text page builder for bilingual formatting.
    /// </summary>
    public static bool UsesRaw(NativeSheetRule rule)
        => !rule.Bilingual;

    /// <summary>
    /// True when <paramref name="rule"/> should use raw EXD pages under <paramref name="configuration"/>.
    /// Bilingual short names stay on the text page builder when <c>ShowEnglish</c> is enabled.
    /// </summary>
    public static bool UsesRaw(NativeSheetRule rule, Configuration configuration)
        => !(rule.Bilingual && rule.Mode(configuration) == NativePageTextMode.Bilingual);

    public static bool IsBilingual(Configuration configuration, NativeComponent component)
    {
        if (!NameComponents.Contains(component) || !IsComponentEnabled(configuration, component))
            return false;

        var surface = SurfaceFor(component);
        return surface is not null && configuration.SurfaceSettingsFor(surface.Value).ShowEnglish;
    }
}
