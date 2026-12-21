using Sinophone.Native;

namespace Sinophone.NativeUi;

public static partial class NativeUiPolicy
{
    private static readonly NativeComponent[] AllScriptComponents =
    [
        NativeComponent.Talk,
        NativeComponent.Subtitles,
        NativeComponent.Selection,
        NativeComponent.BattleTalk,
        NativeComponent.ChatBubbles,
        NativeComponent.QuestDetails,
        NativeComponent.Shops,
        NativeComponent.OtherMenus,
    ];

    private static readonly NativeSheetRule[] RuleList =
    [
        // Story & Dialogue: Talk
        new("DefaultTalk", [NativeComponent.Talk], false),
        new("GimmickTalk", [NativeComponent.Talk], false),
        new("GimmickBill", [NativeComponent.Talk, NativeComponent.QuestDetails], false),
        new("GuildleveAssignmentTalk", [NativeComponent.Talk], false),
        new("CraftLeveTalk", [NativeComponent.Talk], false),
        new("SnipeTalk", [NativeComponent.Talk], false),
        new("WKSText", [NativeComponent.Talk], false),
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
        new("InstanceContentTextData", [NativeComponent.BattleTalk], false),
        new("MassivePcContentTextData", [NativeComponent.BattleTalk], false),
        new("PublicContentTextData", [NativeComponent.BattleTalk], false),
        new("ContentTalk", [NativeComponent.BattleTalk, NativeComponent.Talk], false),
        new("Balloon", [NativeComponent.ChatBubbles], false),
        new("ChatBubbleSampeTextList", [NativeComponent.ChatBubbles], false),
        new("ChatBubbleType", [NativeComponent.ChatBubbles], false),

        // Story & Dialogue: Quests & Journal
        new("Quest", [NativeComponent.Quests], true, [0]),
        // CompleteJournal is read directly by VFXEditor (docs/sheet-compatibility.md), so it stays
        // in the compatibility-sensitive Quests component instead of Tier-3 CodexAndNotes.
        new("CompleteJournal", [NativeComponent.Quests], false),
        new("CompleteJournalCategory", [NativeComponent.Quests], false),
        new("JournalCategory", [NativeComponent.Quests], false),
        new("JournalGenre", [NativeComponent.Quests], false),
        new("JournalSection", [NativeComponent.Quests], false),
        new("ContentTodo", [NativeComponent.QuestDetails], false),
        new("MassivePcContentTodo", [NativeComponent.QuestDetails], false),
        new("QuestCustomTodo", [NativeComponent.QuestDetails], false),
        new("WKSMissionToDo", [NativeComponent.QuestDetails], false),
        new("QuestChapter", [NativeComponent.CodexAndNotes], false),
        new("QuestSelectTitle", [NativeComponent.CodexAndNotes], false),
        new("DeliveryQuest", [NativeComponent.CodexAndNotes], false),
        new("LegacyQuest", [NativeComponent.CodexAndNotes], false),
        new("ScenarioType", [NativeComponent.CodexAndNotes], false),
        new("ScenarioTreeTips", [NativeComponent.CodexAndNotes], false),
        new("ScenarioTreeTipsClassQuest", [NativeComponent.CodexAndNotes], false),
        new("QuestRedoChapterUI", [NativeComponent.CodexAndNotes], false),
        new("QuestRedoChapterUICategory", [NativeComponent.CodexAndNotes], false),
        new("QuestRedoChapterUITab", [NativeComponent.CodexAndNotes], false),
        new("QuestRewardOther", [NativeComponent.CodexAndNotes], false),
        new("AkatsukiNoteString", [NativeComponent.CodexAndNotes], false),
        new("MYCWarResultNotebook", [NativeComponent.CodexAndNotes], false),
        new("VVDNotebookContents", [NativeComponent.CodexAndNotes], false),
        new("VVDNotebookSeries", [NativeComponent.CodexAndNotes], false),
        new("VVDVoteRouteLabel", [NativeComponent.CodexAndNotes], false),
        new("MKDLore", [NativeComponent.CodexAndNotes], false),
        new("WeeklyBingoText", [NativeComponent.CodexAndNotes], false),
        new("PhantomWeaponExTodo", [NativeComponent.CodexAndNotes], false),
        new("PhantomWeaponExTodoDetailTxt", [NativeComponent.CodexAndNotes], false),
        new("RelicNoteCategory", [NativeComponent.CodexAndNotes], false),
        new("LoadingTips", [NativeComponent.CodexAndNotes], false),
        new("LoadingTipsSub", [NativeComponent.CodexAndNotes], false),

        // Story & Dialogue: Overworld activities
        new("Leve", [NativeComponent.OverworldActivities], false),
        new("LeveAssignmentType", [NativeComponent.OverworldActivities], false),
        new("LeveClient", [NativeComponent.OverworldActivities], false),
        new("LeveString", [NativeComponent.OverworldActivities], false),
        new("GuildleveAssignment", [NativeComponent.OverworldActivities], false),
        new("GuildOrder", [NativeComponent.OverworldActivities], false),
        new("Fate", [NativeComponent.OverworldActivities], false),
        new("DynamicEvent", [NativeComponent.OverworldActivities], false),
        new("DynamicEventEnemyType", [NativeComponent.OverworldActivities], false),
        new("DynamicEventSingleBattle", [NativeComponent.OverworldActivities], false),
        new("BeastTribe", [NativeComponent.OverworldActivities], false),
        new("BeastReputationRank", [NativeComponent.OverworldActivities], false),
        new("MonsterNote", [NativeComponent.OverworldActivities], false),
        new("SkyIsland2Mission", [NativeComponent.OverworldActivities], false),
        new("SkyIsland2MissionDetail", [NativeComponent.OverworldActivities], false),
        new("Snipe", [NativeComponent.OverworldActivities], false),
        new("Adventure", [NativeComponent.OverworldActivities], false),

        // Names & World: Names, Interactables, Minions & Collectibles
        new("ENpcResident", [NativeComponent.Names], true, [0]),
        new("BNpcName", [NativeComponent.Names], true, [0]),
        new("SnipeTalkName", [NativeComponent.Names], true, [0]),
        new("EObjName", [NativeComponent.Interactables], true, [0]),
        new("Treasure", [NativeComponent.Interactables], true, [0]),
        new("Companion", [NativeComponent.MinionsAndPets], false),
        new("CompanionMove", [NativeComponent.MinionsAndPets], false),
        new("CompanionTransient", [NativeComponent.MinionsAndPets], false),
        new("Pet", [NativeComponent.MinionsAndPets], false),
        new("PetMirage", [NativeComponent.MinionsAndPets], false),
        new("MinionRace", [NativeComponent.MinionsAndPets], false),
        new("MinionSkillType", [NativeComponent.MinionsAndPets], false),
        new("Mount", [NativeComponent.CollectibleNames], false),
        new("MountTransient", [NativeComponent.CollectibleNames], false),
        new("Ornament", [NativeComponent.CollectibleNames], false),
        new("OrnamentTransient", [NativeComponent.CollectibleNames], false),
        new("Race", [NativeComponent.CollectibleNames], false),
        new("Tribe", [NativeComponent.CollectibleNames], false),
        new("GuardianDeity", [NativeComponent.CollectibleNames], false),
        new("Title", [NativeComponent.CollectibleNames], false),
        new("OnlineStatus", [NativeComponent.CollectibleNames], false),

        // Names & World: Items, Descriptions, Categories, Shops & Crafting Logs
        new("Item", [NativeComponent.OtherItemNames, NativeComponent.ItemDescriptions], true, [0, 3], SlotGroups: [new(NativeComponent.OtherItemNames, [0, 1, 3]), new(NativeComponent.ItemDescriptions, [2])]),
        new("EventItem", [NativeComponent.OtherItemNames], true, [0, 2]),
        new("McGuffinUIData", [NativeComponent.OtherItemNames], true, [0]),
        new("EventItemHelp", [NativeComponent.ItemDescriptions], false),
        new("EventItemCategory", [NativeComponent.ItemCategories], false),
        new("ItemSearchCategory", [NativeComponent.ItemCategories], false),
        new("ItemSeries", [NativeComponent.ItemCategories], false),
        new("ItemSpecialBonus", [NativeComponent.ItemCategories], false),
        new("ItemUICategory", [NativeComponent.ItemCategories], false),
        new("CabinetSubCategory", [NativeComponent.ItemCategories], false),
        new("Stain", [NativeComponent.ItemCategories], false),
        new("Glasses", [NativeComponent.ItemCategories], false),
        new("GlassesStyle", [NativeComponent.ItemCategories], false),
        new("BuddyEquip", [NativeComponent.ItemCategories], false),
        new("EurekaAetherItem", [NativeComponent.ItemCategories], false),
        new("DeepDungeonItem", [NativeComponent.ItemCategories], false),
        new("DeepDungeonEquipment", [NativeComponent.ItemCategories], false),
        new("MYCTemporaryItemUICategory", [NativeComponent.ItemCategories], false),
        new("FurnitureCatalogCategory", [NativeComponent.ItemCategories], false),
        new("YardCatalogCategory", [NativeComponent.ItemCategories], false),
        new("Orchestrion", [NativeComponent.ItemCategories], false),
        new("OrchestrionCategory", [NativeComponent.ItemCategories], false),
        new("TripleTriadCard", [NativeComponent.ItemCategories], false),
        new("TripleTriadCardType", [NativeComponent.ItemCategories], false),

        // Names & World: Shops & vendors
        new("GilShop", [NativeComponent.Shops], false),
        new("SpecialShop", [NativeComponent.Shops], false),
        new("SpecialShopItemCategory", [NativeComponent.Shops], false),
        new("TopicSelect", [NativeComponent.Shops], false),
        new("CollectablesShop", [NativeComponent.Shops], false),
        new("CollectablesShopItemGroup", [NativeComponent.Shops], false),
        new("DisposalShop", [NativeComponent.Shops], false),
        new("DisposalShopFilterType", [NativeComponent.Shops], false),
        new("FccShop", [NativeComponent.Shops], false),
        new("GCShopItemCategory", [NativeComponent.Shops], false),
        new("InclusionShop", [NativeComponent.Shops], false),
        new("InclusionShopCategory", [NativeComponent.Shops], false),
        new("InclusionShopWelcomText", [NativeComponent.Shops], false),
        new("LotteryExchangeShop", [NativeComponent.Shops], false),
        new("FittingShopCategory", [NativeComponent.Shops], false),
        new("FittingShopItemSet", [NativeComponent.Shops], false),
        new("TomestoneConvert", [NativeComponent.Shops], false),

        // Names & World: Crafting & gathering logs
        new("SecretRecipeBook", [NativeComponent.CraftingLogs], false),
        new("RecipeSubCategory", [NativeComponent.CraftingLogs], false),
        new("NotebookDivision", [NativeComponent.CraftingLogs], false),
        new("NotebookDivisionCategory", [NativeComponent.CraftingLogs], false),
        new("CompanyCraftDraft", [NativeComponent.CraftingLogs], false),
        new("CompanyCraftDraftCategory", [NativeComponent.CraftingLogs], false),
        new("CompanyCraftManufactoryState", [NativeComponent.CraftingLogs], false),
        new("CompanyCraftType", [NativeComponent.CraftingLogs], false),
        new("BankaCraftWorks", [NativeComponent.CraftingLogs], false),
        new("HugeCraftworksNpc", [NativeComponent.CraftingLogs], false),
        new("SharlayanCraftWorks", [NativeComponent.CraftingLogs], false),
        new("AnimaWeapon5Param", [NativeComponent.CraftingLogs], false),
        new("AnimaWeapon5PatternGroup", [NativeComponent.CraftingLogs], false),
        new("ValentionSweetsMaterial", [NativeComponent.CraftingLogs], false),
        new("ValentionSweetsRecipe", [NativeComponent.CraftingLogs], false),
        new("SpearfishingComboTarget", [NativeComponent.CraftingLogs], false),
        new("SpearfishingEcology", [NativeComponent.CraftingLogs], false),
        new("SpearfishingItem", [NativeComponent.CraftingLogs], false),
        new("AquariumWater", [NativeComponent.CraftingLogs], false),
        new("FishParameter", [NativeComponent.CraftingLogs], false),

        // Names & World: Actions, Jobs, Extra Systems & Status
        new("Action", [NativeComponent.Actions], true, [0]),
        new("ActionTransient", [NativeComponent.ActionDescriptions], false),
        new("Status", [NativeComponent.StatusNames, NativeComponent.StatusDescriptions], true, [0], SlotGroups: [new(NativeComponent.StatusNames, [0]), new(NativeComponent.StatusDescriptions, [1])]),
        new("Trait", [NativeComponent.Actions], true, [0]),
        new("ClassJob", [NativeComponent.Actions], true, [0]),
        new("ActionComboRoute", [NativeComponent.Actions], true, [0]),
        new("ActionComboRouteTransient", [NativeComponent.ActionDescriptions], false),
        new("CraftAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], true, [0], SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("GeneralAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], true, [0], SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("BuddyAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], true, [0], SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("PetAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], true, [0], SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("CompanyAction", [NativeComponent.Actions, NativeComponent.ActionDescriptions], true, [0], SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("BgcArmyAction", [NativeComponent.Actions], true, [0]),
        new("BgcArmyActionTransient", [NativeComponent.ActionDescriptions], false),
        new("AozActionTransient", [NativeComponent.ActionDescriptions], false),
        new("EventAction", [NativeComponent.Actions], true, [0]),
        new("ExtraCommand", [NativeComponent.Actions, NativeComponent.ActionDescriptions], true, [0], SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("TraitTransient", [NativeComponent.ActionDescriptions], false),
        new("PvPSelectTrait", [NativeComponent.Actions], true, [0]),
        new("PvPSelectTraitTransient", [NativeComponent.ActionDescriptions], false),
        new("MKDTrait", [NativeComponent.Actions, NativeComponent.ActionDescriptions], true, [0], SlotGroups: [new(NativeComponent.Actions, [0]), new(NativeComponent.ActionDescriptions, [1])]),
        new("Perform", [NativeComponent.Actions], false),
        new("PerformGuideScore", [NativeComponent.Actions], false),
        new("PerformTransient", [NativeComponent.ActionDescriptions], false),
        new("ActionCategory", [NativeComponent.ActionExtraSystems], false),
        new("ClassJobActionUICategory", [NativeComponent.ActionExtraSystems], false),
        new("ClassJobCategory", [NativeComponent.ActionExtraSystems], false),
        new("BaseParam", [NativeComponent.ActionExtraSystems], false),
        new("AttackType", [NativeComponent.ActionExtraSystems], false),
        new("GatheringCondition", [NativeComponent.ActionExtraSystems], false),
        new("GatheringPointBonusType", [NativeComponent.ActionExtraSystems], false),
        new("GatheringSubCategory", [NativeComponent.ActionExtraSystems], false),
        new("GatheringType", [NativeComponent.ActionExtraSystems], false),
        new("CraftType", [NativeComponent.ActionExtraSystems], false),
        new("MKDSupportJob", [NativeComponent.ActionExtraSystems], false),
        new("MiniGameTurnBreakAction", [NativeComponent.ActionExtraSystems], false),
        new("MiniGameTurnBreakStatus", [NativeComponent.ActionExtraSystems], false),
        new("DeepDungeon4GimmickEffectTransient", [NativeComponent.ActionExtraSystems], false),
        new("DeepDungeonDemiclone", [NativeComponent.ActionExtraSystems], false),
        new("DeepDungeonFloorEffectUI", [NativeComponent.ActionExtraSystems], false),
        new("DeepDungeonMagicStone", [NativeComponent.ActionExtraSystems], false),
        new("EurekaMagiciteItemType", [NativeComponent.ActionExtraSystems], false),
        new("Relic6Magicite", [NativeComponent.ActionExtraSystems], false),

        // Names & World: Map, Places, Extras & Voyages
        new("PlaceName", [NativeComponent.Map], true, [0]),
        new("Aetheryte", [NativeComponent.Map], true, [0]),
        new("HousingAethernet", [NativeComponent.Map], true, [0]),
        // Map and TerritoryType hold only internal paths/IDs (no localized display text), so map
        // names come from PlaceName and those sheets stay untouched.
        new("Town", [NativeComponent.Map], true, [0]),
        new("Weather", [NativeComponent.Map], true, [0]),
        new("ExVersion", [NativeComponent.Map], false),
        // FishingSpot string columns are big-fish alert messages (BigFishOnReach/End/Refresh);
        // fishing spot names come from PlaceName, which is already bilingual above.
        new("FishingSpot", [NativeComponent.Map], false),
        new("GatheringPointName", [NativeComponent.Map], true, [0]),
        new("ChocoboTaxiStand", [NativeComponent.MapExtras], false),
        new("EventSituationIconTooltip", [NativeComponent.MapExtras], false),
        new("FieldMarker", [NativeComponent.MapExtras], false),
        new("Marker", [NativeComponent.MapExtras], false),
        new("PlayerSearchLocation", [NativeComponent.MapExtras], false),
        new("PlayerSearchSubLocation", [NativeComponent.MapExtras], false),
        new("WorldPhysicalDC", [NativeComponent.MapExtras], false),
        new("WorldRegionGroup", [NativeComponent.MapExtras], false),
        new("SubmarineMap", [NativeComponent.Voyages], false),
        new("SubmarineExploration", [NativeComponent.Voyages], false),
        new("SubmarineExplorationLog", [NativeComponent.Voyages], false),
        new("SubmarineSpecCategory", [NativeComponent.Voyages], false),
        new("AirshipExplorationLog", [NativeComponent.Voyages], false),
        new("AirshipExplorationParamType", [NativeComponent.Voyages], false),
        new("AirshipExplorationPoint", [NativeComponent.Voyages], false),

        // UI & Systems: Menus, HUD & Guides
        new("Addon", [NativeComponent.OtherMenus], false),
        new("AddonTransient", [NativeComponent.OtherMenus], false),
        new("MainCommand", [NativeComponent.OtherMenus], false),
        new("MainCommandCategory", [NativeComponent.OtherMenus], false),
        new("Hud", [NativeComponent.OtherMenus], false),
        new("ConfigKey", [NativeComponent.OtherMenus], false),
        new("Lobby", [NativeComponent.OtherMenus], false),
        new("Error", [NativeComponent.OtherMenus], false),
        new("Completion", [NativeComponent.OtherMenus], false),
        new("QuickChat", [NativeComponent.OtherMenus], false),
        new("QuickChatTransient", [NativeComponent.OtherMenus], false),
        new("TextCommand", [NativeComponent.OtherMenus], false),
        new("ColorFilter", [NativeComponent.OtherMenus], false),
        new("Platform", [NativeComponent.OtherMenus], false),
        new("Attributive", [NativeComponent.OtherMenus], false),
        new("QTE", [NativeComponent.OtherMenus], false),
        new("CharaMakeName", [NativeComponent.OtherMenus], false),
        new("CharaMakeType", [NativeComponent.OtherMenus], false),
        new("CreditCast", [NativeComponent.Guides], false),
        new("CreditListText", [NativeComponent.Guides], false),
        new("WebGuidance", [NativeComponent.Guides], false),
        new("Description", [NativeComponent.Guides], false),
        new("DescriptionStandAloneTransient", [NativeComponent.Guides], false),
        new("DescriptionString", [NativeComponent.Guides], false),
        new("ContentsTutorial", [NativeComponent.Guides], false),
        new("ContentsTutorialPage", [NativeComponent.Guides], false),
        new("EventTutorial", [NativeComponent.Guides], false),
        new("EventTutorialPage", [NativeComponent.Guides], false),
        new("HowTo", [NativeComponent.Guides], false),
        new("HowToCategory", [NativeComponent.Guides], false),
        new("HowToPage", [NativeComponent.Guides], false),
        new("GuideTitle", [NativeComponent.Guides], false),
        new("GuidePageString", [NativeComponent.Guides], false),
        new("MultipleHelp", [NativeComponent.Guides], false),
        new("MultipleHelpString", [NativeComponent.Guides], false),

        // UI & Systems: Duties, Descriptions, Extra Details & Achievements
        new("ContentFinderCondition", [NativeComponent.Duties], true, [1, 2]),
        new("ContentFinderConditionTransient", [NativeComponent.DutyDescriptions], false),
        new("ContentEntry", [NativeComponent.Duties], false),
        new("ContentRoulette", [NativeComponent.Duties, NativeComponent.DutyDescriptions], true, [0, 1, 4], SlotGroups: [new(NativeComponent.Duties, [0, 1, 2, 4]), new(NativeComponent.DutyDescriptions, [3])]),
        new("ContentsNote", [NativeComponent.Duties, NativeComponent.DutyDescriptions], false, SlotGroups: [new(NativeComponent.Duties, [0]), new(NativeComponent.DutyDescriptions, [1])]),
        new("ContentsNoteCategory", [NativeComponent.DutyDescriptions], false),
        new("ContentType", [NativeComponent.Duties], false),
        new("ContentUICategory", [NativeComponent.Duties], false),
        new("PublicContent", [NativeComponent.Duties], false),
        new("MassivePcContent", [NativeComponent.Duties], false),
        new("DeepDungeon", [NativeComponent.Duties], true, [0]),
        new("ContentGauge", [NativeComponent.DutyExtraDetails], false),
        new("PartyContentTextData", [NativeComponent.DutyExtraDetails], false),
        new("PartyContentTransient", [NativeComponent.DutyExtraDetails], false),
        new("CSBonusTextData", [NativeComponent.DutyExtraDetails], false),
        new("DpsChallenge", [NativeComponent.DutyExtraDetails], false),
        new("AOZScore", [NativeComponent.DutyExtraDetails], false),
        new("ColosseumMatchRank", [NativeComponent.DutyExtraDetails], false),
        new("PvPRankTransient", [NativeComponent.DutyExtraDetails], false),
        new("ManeuversArmor", [NativeComponent.DutyExtraDetails], false),
        new("XPVPGroupActivity", [NativeComponent.DutyExtraDetails], false),
        new("IKDContentBonus", [NativeComponent.DutyExtraDetails], false),
        new("IKDPlayerMissionCondition", [NativeComponent.DutyExtraDetails], false),
        new("IKDRoute", [NativeComponent.DutyExtraDetails], false),
        new("WKSPlanetSelect", [NativeComponent.DutyExtraDetails], false),
        new("WKSCosmoToolName", [NativeComponent.DutyExtraDetails], false),
        new("WKSDevGrade", [NativeComponent.DutyExtraDetails], false),
        new("WKSEmergencyInfoText", [NativeComponent.DutyExtraDetails], false),
        new("WKSFateControl", [NativeComponent.DutyExtraDetails], false),
        new("WKSItemSubCategory", [NativeComponent.DutyExtraDetails], false),
        new("WKSMechaEventData", [NativeComponent.DutyExtraDetails], false),
        new("WKSMissionText", [NativeComponent.DutyExtraDetails], false),
        new("WKSMissionUnit", [NativeComponent.DutyExtraDetails], false),
        new("WKSNextPlanetGuidance", [NativeComponent.DutyExtraDetails], false),
        new("WKSPioneeringTrailString", [NativeComponent.DutyExtraDetails], false),
        new("WKSPraiseUI", [NativeComponent.DutyExtraDetails], false),
        new("MKDRelicGrowth2Category", [NativeComponent.DutyExtraDetails], false),
        new("MKDRelicGrowth2ContentList", [NativeComponent.DutyExtraDetails], false),
        new("MKDRelicGrowth2Monster", [NativeComponent.DutyExtraDetails], false),
        new("HWDAnnounce", [NativeComponent.DutyExtraDetails], false),
        new("HWDCrafterSupplyTerm", [NativeComponent.DutyExtraDetails], false),
        new("HWDDevLevelWebText", [NativeComponent.DutyExtraDetails], false),
        new("HWDGathereInspectTerm", [NativeComponent.DutyExtraDetails], false),
        new("HWDInfoBoardArticle", [NativeComponent.DutyExtraDetails], false),
        new("HWDInfoBoardArticleTransient", [NativeComponent.DutyExtraDetails], false),
        new("HWDInfoBoardArticleType", [NativeComponent.DutyExtraDetails], false),
        new("HWDInfoBoardBackNumber", [NativeComponent.DutyExtraDetails], false),
        new("DawnMemberUIParam", [NativeComponent.DutyExtraDetails], false),
        new("Achievement", [NativeComponent.Achievements], false),
        new("AchievementCategory", [NativeComponent.Achievements], false),
        new("AchievementKind", [NativeComponent.Achievements], false),
        new("WKSAchievement", [NativeComponent.Achievements], false),

        // UI & Systems: Chat log & System messages
        new("LogMessage", [NativeComponent.CombatAndLinkedChatLog], false),
        new("LogFilter", [NativeComponent.CombatAndLinkedChatLog], false),
        new("LogKind", [NativeComponent.CombatAndLinkedChatLog], false),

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
        // GcArmyExpedition is matched by DailyDuty against live GcArmyExpeditionResult addon text,
        // so it stays out of Tier-3 Social and falls to Others (Off in PluginSafe, NativePage in FullChinese).
        new("GcArmyExpeditionTrait", [NativeComponent.Social], false),
        new("GcArmyExpeditionTraitCond", [NativeComponent.Social], false),
        new("GcArmyExpeditionType", [NativeComponent.Social], false),
        new("GcArmyTraining", [NativeComponent.Social], false),
        new("CircleActivity", [NativeComponent.Social], false),
        new("WeddingBGM", [NativeComponent.Social], false),
        new("RetainerTaskRandom", [NativeComponent.Social], false),

        // UI & Systems: Housing & Island Sanctuary
        new("HousingAppeal", [NativeComponent.Housing], false),
        new("HousingEmploymentNpcRace", [NativeComponent.Housing], false),
        new("HousingMateAuthority", [NativeComponent.Housing], false),
        new("HousingMerchantPose", [NativeComponent.Housing], false),
        new("HousingPlacement", [NativeComponent.Housing], false),
        new("HousingPreset", [NativeComponent.Housing], false),
        new("HousingRenovation", [NativeComponent.Housing], false),
        new("HousingUnplacement", [NativeComponent.Housing], false),
        new("MateAuthorityCategory", [NativeComponent.Housing], false),
        new("MJICraftworksObjectTheme", [NativeComponent.Housing], false),
        new("MJIDisposalShopUICategory", [NativeComponent.Housing], false),
        new("MJIHudMode", [NativeComponent.Housing], false),
        new("MJIItemCategory", [NativeComponent.Housing], false),
        new("MJIName", [NativeComponent.Housing], false),
        new("MJIProgress", [NativeComponent.Housing], false),
        new("MJIText", [NativeComponent.Housing], false),

        // UI & Systems: Portraits, Adventurer Plates & Group Pose
        new("BannerBg", [NativeComponent.Portraits], false),
        new("BannerDecoration", [NativeComponent.Portraits], false),
        new("BannerDesignPreset", [NativeComponent.Portraits], false),
        new("BannerFrame", [NativeComponent.Portraits], false),
        new("BannerObtainHintType", [NativeComponent.Portraits], false),
        new("BannerTimeline", [NativeComponent.Portraits], false),
        new("CharaCardBase", [NativeComponent.Portraits], false),
        new("CharaCardDecoration", [NativeComponent.Portraits], false),
        new("CharaCardDesignCategory", [NativeComponent.Portraits], false),
        new("CharaCardDesignPreset", [NativeComponent.Portraits], false),
        new("CharaCardHeader", [NativeComponent.Portraits], false),
        new("CharaCardPlayStyle", [NativeComponent.Portraits], false),
        new("GroupPoseFrame", [NativeComponent.Portraits], false),
        new("GroupPoseStamp", [NativeComponent.Portraits], false),
        new("GroupPoseStampCategory", [NativeComponent.Portraits], false),
        new("GroupPoseStampFontColor", [NativeComponent.Portraits], false),
        new("TofuBg", [NativeComponent.Portraits], false),
        new("TofuEditParam", [NativeComponent.Portraits], false),
        new("TofuObject", [NativeComponent.Portraits], false),
        new("TofuObjectCategory", [NativeComponent.Portraits], false),
        new("TofuPreset", [NativeComponent.Portraits], false),
        new("TofuPresetCategory", [NativeComponent.Portraits], false),

        // UI & Systems: Gold Saucer & Minigames
        new("ChocoboRaceAbility", [NativeComponent.GoldSaucer], false),
        new("ChocoboRaceChallenge", [NativeComponent.GoldSaucer], false),
        new("ChocoboRaceItem", [NativeComponent.GoldSaucer], false),
        new("RacingChocoboName", [NativeComponent.GoldSaucer], false),
        new("RacingChocoboNameCategory", [NativeComponent.GoldSaucer], false),
        new("RacingChocoboParam", [NativeComponent.GoldSaucer], false),
        new("GoldSaucerArcadeMachine", [NativeComponent.GoldSaucer], false),
        // GoldSaucerTextData and TripleTriadRule are matched against live addons by Saucy and
        // TriadBuddy, so they stay out of Tier-3 GoldSaucer and fall to Others.
        new("RideShootingTextData", [NativeComponent.GoldSaucer], false),
        new("GFateClimbing", [NativeComponent.GoldSaucer], false),
        new("GFateStelth", [NativeComponent.GoldSaucer], false),
        new("FashionCheckThemeCategory", [NativeComponent.GoldSaucer], false),
        new("FashionCheckWeeklyTheme", [NativeComponent.GoldSaucer], false),
        new("TripleTriadCompetition", [NativeComponent.GoldSaucer], false),
        new("EmjAddon", [NativeComponent.GoldSaucer], false),
        new("EmjCostumeData", [NativeComponent.GoldSaucer], false),
        new("EmjVoiceNpc", [NativeComponent.GoldSaucer], false),
        new("FGSAddon", [NativeComponent.GoldSaucer], false),
        new("KTGTypeWordTextData", [NativeComponent.GoldSaucer], false),
        new("MinionRules", [NativeComponent.GoldSaucer], false),
        new("MinionStage", [NativeComponent.GoldSaucer], false),
        new("Omikuji", [NativeComponent.GoldSaucer], false),
        new("OmikujiGuidance", [NativeComponent.GoldSaucer], false),
        new("XBMActionEffectType", [NativeComponent.GoldSaucer], false),
        new("XBMActionTarget", [NativeComponent.GoldSaucer], false),
        new("XBMElement", [NativeComponent.GoldSaucer], false),
        new("XBMItem", [NativeComponent.GoldSaucer], false),
        new("XBMItemType", [NativeComponent.GoldSaucer], false),
        new("XBMPet", [NativeComponent.GoldSaucer], false),
        new("XBMScoreBonus", [NativeComponent.GoldSaucer], false),
        new("XBMScoreRank", [NativeComponent.GoldSaucer], false),
        new("YKW", [NativeComponent.GoldSaucer], false),
    ];

    private static readonly Dictionary<string, NativeSheetRule> RulesBySheet =
        RuleList.ToDictionary(rule => rule.Sheet, StringComparer.Ordinal);

    public static IReadOnlyList<NativeSheetRule> Rules => RuleList;

    public static NativeSheetRule? RuleFor(string sheet)
        => RulesBySheet.GetValueOrDefault(sheet);

    public static IReadOnlyList<NativeSheetRule> EnabledRules(Configuration configuration)
    {
        var enabled = new List<NativeSheetRule>();
        for (var i = 0; i < RuleList.Length; i++)
        {
            var rule = RuleList[i];
            if (!rule.IsEnabled(configuration))
                continue;

            var effective = WithEffectiveRowFilter(configuration, rule);
            if (effective.RowFilter != ScriptRowFilter.None)
                enabled.Add(effective);
        }

        return enabled;
    }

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
    /// roots carry a row-level <see cref="ScriptRowFilter"/> so dialogue, journal/objectives,
    /// choices, battle talk, bubbles, and UI rows stay separated when only a subset is enabled.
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

            var owners = ScriptOwnersFor(sheetName);
            var enabled = FilterEnabledComponents(configuration, owners);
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
        var root = ScriptRootSpan(sheetName);
        if (root.Equals("cut_scene", StringComparison.Ordinal))
            return [NativeComponent.Talk, NativeComponent.Subtitles, NativeComponent.Selection];

        if (root.Equals("quest", StringComparison.Ordinal)
            || root.Equals("story", StringComparison.Ordinal)
            || root.Equals("opening", StringComparison.Ordinal))
        {
            return
            [
                NativeComponent.Talk,
                NativeComponent.QuestDetails,
                NativeComponent.Selection,
                NativeComponent.BattleTalk,
                NativeComponent.ChatBubbles,
            ];
        }

        if (root.Equals("dungeon", StringComparison.Ordinal))
            return [NativeComponent.Talk, NativeComponent.Subtitles];

        if (root.Equals("raid", StringComparison.Ordinal)
            || root.Equals("warp", StringComparison.Ordinal)
            || root.Equals("content", StringComparison.Ordinal)
            || root.Equals("leve", StringComparison.Ordinal)
            || root.Equals("guild_order", StringComparison.Ordinal))
        {
            return [NativeComponent.Talk, NativeComponent.Selection];
        }

        // custom/ and transport/ hold SelectString menu rows matched by AutoRetainer,
        // Lifestream, Deliveroo, and Saucy whose keys lack MENU/SELECT tokens, so Talk
        // does not own them; Selection/OtherMenus own them instead.
        if (root.Equals("custom", StringComparison.Ordinal))
            return [NativeComponent.Selection, NativeComponent.OtherMenus];

        if (root.Equals("shop", StringComparison.Ordinal))
            return [NativeComponent.Selection, NativeComponent.Shops];

        if (root.Equals("system", StringComparison.Ordinal) || root.Equals("transport", StringComparison.Ordinal))
            return [NativeComponent.Selection];

        return [NativeComponent.Talk];
    }

    /// <summary>
    /// Row categories that should be translated inside <paramref name="sheetName"/> for the active
    /// configuration.
    /// </summary>
    public static ScriptRowFilter ScriptRowFilterFor(Configuration configuration, string sheetName)
    {
        if (!NativeSheetCatalog.IsScriptSheet(sheetName))
            return ScriptRowFilter.All;

        if (configuration.PageAllSheets)
            return ScriptRowFilter.All;

        var root = ScriptRootSpan(sheetName);
        if (root.Equals("quest", StringComparison.Ordinal)
            || root.Equals("story", StringComparison.Ordinal)
            || root.Equals("opening", StringComparison.Ordinal))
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

        if (root.Equals("cut_scene", StringComparison.Ordinal))
        {
            var dialogue = IsComponentEnabled(configuration, NativeComponent.Talk)
                           || IsComponentEnabled(configuration, NativeComponent.Subtitles);
            var selection = IsComponentEnabled(configuration, NativeComponent.Selection);
            return CombinePairFilter(dialogue, selection, ScriptRowFilter.Dialogue, ScriptRowFilter.Selection);
        }

        if (root.Equals("raid", StringComparison.Ordinal)
            || root.Equals("warp", StringComparison.Ordinal)
            || root.Equals("content", StringComparison.Ordinal)
            || root.Equals("leve", StringComparison.Ordinal)
            || root.Equals("guild_order", StringComparison.Ordinal))
        {
            return CombinePairFilter(
                IsComponentEnabled(configuration, NativeComponent.Talk),
                IsComponentEnabled(configuration, NativeComponent.Selection),
                ScriptRowFilter.Dialogue,
                ScriptRowFilter.Selection);
        }

        if (root.Equals("custom", StringComparison.Ordinal))
        {
            return CombinePairFilter(
                IsComponentEnabled(configuration, NativeComponent.Selection),
                IsComponentEnabled(configuration, NativeComponent.OtherMenus),
                ScriptRowFilter.Selection,
                ScriptRowFilter.Ui);
        }

        if (root.Equals("shop", StringComparison.Ordinal))
        {
            return CombinePairFilter(
                IsComponentEnabled(configuration, NativeComponent.Selection),
                IsComponentEnabled(configuration, NativeComponent.Shops),
                ScriptRowFilter.Selection,
                ScriptRowFilter.Ui);
        }

        var owners = ScriptOwnersFor(sheetName);
        for (var i = 0; i < owners.Length; i++)
        {
            if (IsComponentEnabled(configuration, owners[i]))
                return ScriptRowFilter.All;
        }

        return ScriptRowFilter.None;
    }

    /// <summary>The script component groups that change the page cache key.</summary>
    public static IReadOnlyList<NativeComponent> ScriptComponents(Configuration configuration)
        => FilterEnabledComponents(configuration, AllScriptComponents);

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
            NativeComponent.QuestDetails => "ContentTodo",
            NativeComponent.CodexAndNotes => "AkatsukiNoteString",
            NativeComponent.OverworldActivities => "Fate",
            NativeComponent.Names => "ENpcResident",
            NativeComponent.Interactables => "EObjName",
            NativeComponent.MinionsAndPets => "Companion",
            NativeComponent.CollectibleNames => "Mount",
            NativeComponent.OtherItemNames => "Item",
            NativeComponent.ItemDescriptions => "EventItemHelp",
            NativeComponent.ItemCategories => "ItemUICategory",
            NativeComponent.Shops => "GilShop",
            NativeComponent.CraftingLogs => "RecipeSubCategory",
            NativeComponent.Actions => "Action",
            NativeComponent.ActionDescriptions => "ActionTransient",
            NativeComponent.ActionExtraSystems => "BaseParam",
            NativeComponent.StatusNames => "Status",
            NativeComponent.StatusDescriptions => "Status",
            NativeComponent.Map => "PlaceName",
            NativeComponent.MapExtras => "ChocoboTaxiStand",
            NativeComponent.Voyages => "SubmarineMap",
            NativeComponent.OtherMenus => "Addon",
            NativeComponent.Guides => "HowTo",
            NativeComponent.Duties => "ContentFinderCondition",
            NativeComponent.DutyDescriptions => "ContentFinderConditionTransient",
            NativeComponent.DutyExtraDetails => "WKSMissionText",
            NativeComponent.Achievements => "Achievement",
            NativeComponent.CombatAndLinkedChatLog => "LogMessage",
            NativeComponent.Social => "Emote",
            NativeComponent.Housing => "HousingAppeal",
            NativeComponent.Portraits => "BannerBg",
            NativeComponent.GoldSaucer => "GoldSaucerArcadeMachine",
            _ => string.Empty,
        };

    private static ReadOnlySpan<char> ScriptRootSpan(string sheetName)
    {
        var slash = sheetName.IndexOf('/');
        return slash < 0 ? sheetName.AsSpan() : sheetName.AsSpan(0, slash);
    }

    private static ScriptRowFilter CombinePairFilter(
        bool firstEnabled,
        bool secondEnabled,
        ScriptRowFilter firstFlag,
        ScriptRowFilter secondFlag)
    {
        if (firstEnabled && secondEnabled)
            return ScriptRowFilter.All;

        var filter = ScriptRowFilter.None;
        if (firstEnabled)
            filter |= firstFlag;
        if (secondEnabled)
            filter |= secondFlag;
        return filter;
    }

    private static NativeComponent[] FilterEnabledComponents(Configuration configuration, NativeComponent[] components)
    {
        var count = 0;
        for (var i = 0; i < components.Length; i++)
        {
            if (IsComponentEnabled(configuration, components[i]))
                count++;
        }

        if (count == 0)
            return [];

        if (count == components.Length)
            return components;

        var result = new NativeComponent[count];
        var cursor = 0;
        for (var i = 0; i < components.Length; i++)
        {
            if (IsComponentEnabled(configuration, components[i]))
                result[cursor++] = components[i];
        }

        return result;
    }
}
