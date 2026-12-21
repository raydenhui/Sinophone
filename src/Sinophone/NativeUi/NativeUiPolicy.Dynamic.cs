using Sinophone.Native;

namespace Sinophone.NativeUi;

public static partial class NativeUiPolicy
{
    /// <summary>
    /// Dynamically classifies an unlisted non-script EXD sheet to its owning component so future
    /// FFXIV patch sheets automatically follow the right component instead of leaking into
    /// <see cref="NativeComponent.Others"/>. Explicit rules in <see cref="Rules"/> and
    /// <see cref="NativeProtection"/> always take precedence.
    /// </summary>
    public static NativeComponent? ClassifyDynamicSheet(string sheetName)
    {
        if (string.IsNullOrWhiteSpace(sheetName)
            || sheetName.Contains('/')
            || NativeProtection.Default.IsBlockedSheet(sheetName)
            || RulesBySheet.ContainsKey(sheetName))
        {
            return null;
        }

        // Guard internal-ID-only sheets, slash-command sheets, and plugin-matched sheets that
        // intentionally fall to Others instead of Tier-3 components.
        if (sheetName.Equals("TerritoryType", StringComparison.OrdinalIgnoreCase)
            || sheetName.Equals("ScenarioTree", StringComparison.OrdinalIgnoreCase)
            || sheetName.Equals("World", StringComparison.OrdinalIgnoreCase)
            || sheetName.Equals("GcArmyExpedition", StringComparison.OrdinalIgnoreCase)
            || sheetName.Equals("GoldSaucerTextData", StringComparison.OrdinalIgnoreCase)
            || sheetName.Equals("TripleTriadRule", StringComparison.OrdinalIgnoreCase)
            || sheetName.StartsWith("TextCommand", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Tier-1 / Tier-2 sensitive prefixes first so future variants never leak into Tier-3 or Others.
        if (StartsWithAny(sheetName, "Addon", "Lobby", "MainCommand", "QuickChat", "ConfigKey", "CharaMake"))
            return NativeComponent.OtherMenus;

        if (StartsWithAny(sheetName, "LogMessage", "LogFilter", "LogKind"))
            return NativeComponent.CombatAndLinkedChatLog;

        if (StartsWithAny(sheetName, "EObjName", "Treasure"))
            return NativeComponent.Interactables;

        if (StartsWithAny(sheetName, "ENpcResident", "BNpcName"))
            return NativeComponent.Names;

        if (sheetName.StartsWith("PetAction", StringComparison.OrdinalIgnoreCase))
            return NativeComponent.Actions;

        if (StartsWithAny(sheetName, "MinionRules", "MinionStage", "XBMPet"))
            return NativeComponent.GoldSaucer;

        if (StartsWithAny(sheetName, "Companion", "Minion", "Pet"))
            return NativeComponent.MinionsAndPets;

        if (sheetName.StartsWith("FishParameter", StringComparison.OrdinalIgnoreCase))
            return NativeComponent.CraftingLogs;

        if (StartsWithAny(sheetName, "HousingAethernet", "Aetheryte", "PlaceName", "FishingSpot"))
            return NativeComponent.Map;

        if (StartsWithAny(sheetName, "CustomTalk", "Warp", "GimmickYesNo", "PreHandler", "PointMenu"))
            return NativeComponent.Selection;

        if (StartsWithAny(sheetName, "CompleteJournal", "Journal"))
            return NativeComponent.Quests;

        if (sheetName.StartsWith("ContentFinderConditionTransient", StringComparison.OrdinalIgnoreCase))
            return NativeComponent.DutyDescriptions;

        if (StartsWithAny(sheetName, "ContentFinderCondition", "ContentEntry", "ContentType", "ContentUICategory"))
            return NativeComponent.Duties;

        if (sheetName.StartsWith("EventItemHelp", StringComparison.OrdinalIgnoreCase))
            return NativeComponent.ItemDescriptions;

        if (StartsWithAny(
                sheetName,
                "ItemSearchCategory",
                "ItemSeries",
                "ItemSpecialBonus",
                "ItemUICategory",
                "EventItemCategory",
                "Cabinet",
                "FurnitureCatalog",
                "YardCatalog",
                "Orchestrion",
                "MYCTemporaryItem",
                "Stain",
                "Glasses",
                "BuddyEquip",
                "EurekaAetherItem",
                "DeepDungeonItem",
                "DeepDungeonEquipment"))
        {
            return NativeComponent.ItemCategories;
        }

        if (StartsWithAny(sheetName, "EventItem", "McGuffin"))
            return NativeComponent.OtherItemNames;

        if (StartsWithAny(
                sheetName,
                "GilShop",
                "SpecialShop",
                "InclusionShop",
                "CollectablesShop",
                "DisposalShop",
                "FccShop",
                "GCShop",
                "GCScripShop",
                "FateShop",
                "LotteryExchangeShop",
                "FittingShop",
                "TopicSelect",
                "TomestoneConvert"))
        {
            return NativeComponent.Shops;
        }

        if (EndsWithAny(sheetName, "Shop", "ShopCategory", "ShopItemCategory", "ShopItemGroup"))
            return NativeComponent.Shops;

        // Tier-3 safe prefixes: guides, achievements, voyages, housing, portraits, minigames, social.
        if (StartsWithAny(
                sheetName,
                "HowTo",
                "Guide",
                "ContentsTutorial",
                "EventTutorial",
                "MultipleHelp",
                "Description",
                "Credit",
                "WebGuidance"))
        {
            return NativeComponent.Guides;
        }

        if (StartsWithAny(sheetName, "Achievement", "WKSAchievement"))
            return NativeComponent.Achievements;

        if (StartsWithAny(sheetName, "Submarine", "Airship"))
            return NativeComponent.Voyages;

        if (StartsWithAny(sheetName, "Housing", "MJI", "MateAuthority"))
            return NativeComponent.Housing;

        if (StartsWithAny(sheetName, "Banner", "CharaCard", "GroupPose", "Tofu"))
            return NativeComponent.Portraits;

        if (StartsWithAny(
                sheetName,
                "GoldSaucer",
                "ChocoboRace",
                "RacingChocobo",
                "GFate",
                "FashionCheck",
                "TripleTriad",
                "Emj",
                "FGS",
                "KTG",
                "Omikuji",
                "XBM",
                "RideShooting"))
        {
            return NativeComponent.GoldSaucer;
        }

        if (StartsWithAny(
                sheetName,
                "Emote",
                "FCActivity",
                "FCAuthority",
                "FCChest",
                "FCHierarchy",
                "FCProfile",
                "FCReputation",
                "FCRights",
                "GrandCompany",
                "GCRank",
                "GcArmy",
                "CircleActivity",
                "Wedding",
                "RetainerTask"))
        {
            return NativeComponent.Social;
        }

        if (StartsWithAny(sheetName, "Mount", "Ornament", "Title", "OnlineStatus"))
            return NativeComponent.CollectibleNames;

        if (StartsWithAny(
                sheetName,
                "Recipe",
                "SecretRecipeBook",
                "NotebookDivision",
                "CompanyCraft",
                "Spearfishing",
                "Aquarium",
                "Satisfaction",
                "AnimaWeapon5Param",
                "AnimaWeapon5Pattern")
            || sheetName.Contains("CraftWorks", StringComparison.OrdinalIgnoreCase))
        {
            return NativeComponent.CraftingLogs;
        }

        if (StartsWithAny(
                sheetName,
                "ActionTransient",
                "TraitTransient",
                "PerformTransient",
                "BgcArmyActionTransient",
                "AozActionTransient",
                "PvPSelectTraitTransient",
                "ActionComboRouteTransient"))
        {
            return NativeComponent.ActionDescriptions;
        }

        if (StartsWithAny(
                sheetName,
                "ActionCategory",
                "ClassJobActionUICategory",
                "ClassJobCategory",
                "BaseParam",
                "AttackType",
                "GatheringCondition",
                "GatheringPointBonus",
                "GatheringSubCategory",
                "GatheringType",
                "CraftType",
                "EurekaMagicite",
                "Relic6Magicite",
                "MKDSupportJob",
                "MiniGameTurnBreak",
                "DeepDungeonDemiclone",
                "DeepDungeonFloorEffect",
                "DeepDungeonMagicStone",
                "DeepDungeon4Gimmick"))
        {
            return NativeComponent.ActionExtraSystems;
        }

        if (StartsWithAny(
                sheetName,
                "Action",
                "CraftAction",
                "GeneralAction",
                "BuddyAction",
                "CompanyAction",
                "BgcArmyAction",
                "EventAction",
                "ExtraCommand",
                "Trait",
                "ClassJob",
                "Perform",
                "MKDTrait"))
        {
            return NativeComponent.Actions;
        }

        if (StartsWithAny(
                sheetName,
                "ContentTodo",
                "MassivePcContentTodo",
                "QuestCustomTodo",
                "WKSMissionToDo"))
        {
            return NativeComponent.QuestDetails;
        }

        if (StartsWithAny(
                sheetName,
                "VVD",
                "MYCWarResult",
                "MKDLore",
                "ScenarioTreeTips",
                "QuestRedo",
                "QuestReward",
                "QuestSelect",
                "QuestChapter",
                "DeliveryQuest",
                "LegacyQuest",
                "ScenarioType",
                "WeeklyBingo",
                "PhantomWeapon",
                "RelicNote",
                "AkatsukiNote",
                "LoadingTips"))
        {
            return NativeComponent.CodexAndNotes;
        }

        if (StartsWithAny(
                sheetName,
                "Leve",
                "Guildleve",
                "GuildOrder",
                "Fate",
                "DynamicEvent",
                "BeastTribe",
                "BeastReputation",
                "MonsterNote",
                "SkyIsland",
                "Adventure"))
        {
            return NativeComponent.OverworldActivities;
        }

        if (StartsWithAny(
                sheetName,
                "PublicContentText",
                "InstanceContentText",
                "MassivePcContentText"))
        {
            return NativeComponent.BattleTalk;
        }

        if (sheetName.StartsWith("ContentsNoteCategory", StringComparison.OrdinalIgnoreCase))
            return NativeComponent.DutyDescriptions;

        if (sheetName.StartsWith("ContentsNote", StringComparison.OrdinalIgnoreCase))
            return NativeComponent.Duties;

        if (StartsWithAny(
                sheetName,
                "WKS",
                "MKD",
                "HWD",
                "IKD",
                "PartyContent",
                "ContentGauge",
                "CSBonus",
                "DpsChallenge",
                "AOZScore",
                "Colosseum",
                "PvPRank",
                "XPVP",
                "Maneuvers",
                "DawnMemberUI"))
        {
            return NativeComponent.DutyExtraDetails;
        }

        if (StartsWithAny(sheetName, "MovieSubtitle", "CutsceneName"))
            return NativeComponent.Subtitles;

        if (StartsWithAny(sheetName, "Balloon", "ChatBubble"))
            return NativeComponent.ChatBubbles;

        if (StartsWithAny(sheetName, "DefaultTalk", "GimmickTalk", "SnipeTalk", "ContentTalk"))
            return NativeComponent.Talk;

        if (StartsWithAny(
                sheetName,
                "ChocoboTaxi",
                "FieldMarker",
                "PlayerSearchLocation",
                "PlayerSearchSubLocation",
                "WorldPhysicalDC",
                "WorldRegionGroup"))
        {
            return NativeComponent.MapExtras;
        }

        if (StartsWithAny(sheetName, "Weather", "ExVersion", "GatheringPointName"))
            return NativeComponent.Map;

        return null;
    }

    /// <summary>
    /// Builds rules for unlisted non-script sheets whose dynamic owner component is enabled.
    /// Explicit rules in <see cref="Rules"/> and <see cref="NativeProtection"/> always win.
    /// </summary>
    public static IReadOnlyList<NativeSheetRule> DynamicRules(
        Configuration configuration,
        IEnumerable<string> sheetNames)
    {
        var rules = new List<NativeSheetRule>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var sheetName in sheetNames)
        {
            if (NativeSheetCatalog.IsScriptSheet(sheetName)
                || RulesBySheet.ContainsKey(sheetName)
                || NativeProtection.Default.IsBlockedSheet(sheetName)
                || !seen.Add(sheetName))
            {
                continue;
            }

            var owner = ClassifyDynamicSheet(sheetName);
            if (owner is null || !IsComponentEnabled(configuration, owner.Value))
                continue;

            rules.Add(new NativeSheetRule(sheetName, [owner.Value], false));
        }

        rules.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Sheet, right.Sheet));
        return rules;
    }

    /// <summary>Adds script pages and dynamically classified future-patch sheets to the fixed rules.</summary>
    public static IReadOnlyList<NativeSheetRule> ExpandDynamicSheets(
        Configuration configuration,
        IReadOnlyList<NativeSheetRule> rules,
        IEnumerable<string> sheetNames)
    {
        var sheetList = sheetNames as IReadOnlyCollection<string> ?? sheetNames.ToArray();
        var scripts = ScriptRules(configuration, sheetList);
        var dynamic = DynamicRules(configuration, sheetList);
        if (scripts.Count == 0 && dynamic.Count == 0)
            return rules;

        return rules.Concat(scripts).Concat(dynamic).ToArray();
    }

    private static bool StartsWithAny(string value, params ReadOnlySpan<string> prefixes)
    {
        foreach (var prefix in prefixes)
        {
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool EndsWithAny(string value, params ReadOnlySpan<string> suffixes)
    {
        foreach (var suffix in suffixes)
        {
            if (value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
