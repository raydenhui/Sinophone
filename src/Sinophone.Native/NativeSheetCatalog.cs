namespace Sinophone.Native;

/// <summary>
/// Sheet lists the pack builder can use as a preset. Keep the list in one place so the plugin
/// rules and the data build do not drift.
/// </summary>
public static class NativeSheetCatalog
{
    /// <summary>
    /// Script-dump folders whose pages the game can show in a Talk surface. A page is a sheet
    /// such as <c>quest/006/ClsAlc350_00647</c>; its second string column is the spoken text.
    /// </summary>
    public static IReadOnlyList<string> ScriptRoots { get; } =
    [
        "content",
        "custom",
        "cut_scene",
        "dungeon",
        "guild_order",
        "leve",
        "opening",
        "quest",
        "raid",
        "shop",
        "story",
        "system",
        "transport",
        "warp",
    ];

    /// <summary>True for a script page such as <c>quest/006/ClsAlc350_00647</c>.</summary>
    public static bool IsScriptSheet(string sheet)
        => ScriptRoots.Any(root =>
            sheet.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase));

    /// <summary>Static sheets whose pages the game reads directly.</summary>
    public static IReadOnlyList<string> Alpha { get; } =
    [
        "DefaultTalk",
        "Warp",
        "GimmickTalk",
        "GuildleveAssignmentTalk",
        "CraftLeveTalk",
        "GimmickYesNo",
        "GoldSaucerTalk",
        "MassivePcContentTextData",
        "SnipeTalk",
        "WKSMissionText",
        "WKSText",
        "WKSEmergencyInfoText",
        "HWDDevLevelWebText",
        "InclusionShopWelcomText",
        "QuickChatTransient",
        "PublicContentTextData",
        "PartyContentTextData",
        "RideShootingTextData",
        "Addon",
        "AddonTransient",
        "NpcYell",
        "InstanceContentTextData",
        "ContentTalk",
        "Balloon",
        "ENpcBase",
        "ENpcResident",
        "BNpcName",
        "EObjName",
        "SnipeTalkName",
        "Item",
        "EventItem",
        "Action",
        // Action descriptions live in their own sheet; Action.csv has only the name.
        "ActionTransient",
        "Status",
        "Trait",
        "ClassJob",
        "PlaceName",
        // The Map sheet has only an internal path column, so its map name comes from PlaceName.
        "TerritoryType",
        "GimmickBill",
        "SpecialShop",
        "TopicSelect",
        "InclusionShopCategory",
        "Treasure",
        "Aetheryte",
        "MainCommand",
        "ContentFinderCondition",
        "Quest",
        "CompleteJournal",
        "CustomTalk",
    ];
}
