namespace Sinophone.Native;

/// <summary>
/// Sheet lists the pack builder can use as a preset. Keep the list in one place so the plugin
/// rules and the data build do not drift.
/// </summary>
public static class NativeSheetCatalog
{
    /// <summary>Sheets Phase B-E reads through the native page path.</summary>
    public static IReadOnlyList<string> Alpha { get; } =
    [
        "DefaultTalk",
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
        "Status",
        "Trait",
        "ClassJob",
        "PlaceName",
        // The Map sheet has only an internal path column, so its map name comes from PlaceName.
        "TerritoryType",
    ];
}
