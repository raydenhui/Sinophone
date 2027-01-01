namespace Sinophone.Coverage;

/// <summary>How a component reads a row, and therefore which resolve the probe calls.</summary>
internal enum SourceKind
{
    TalkRow,
    Balloon,
    Yell,
    BattleTalkRow,
    BattleTalkText,
    SelectionAddon,
    SelectionRow,
    Name,
    Item,
}

/// <summary>One sheet field that some surface reads, and the component that shows it.</summary>
/// <param name="Component">Empty when the sheet is indexed but no handler shows it.</param>
/// <param name="Reason">Why an indexed sheet with no component stays English. Required when
/// <paramref name="Component"/> is empty, so the report cannot hide a forgotten surface.</param>
internal sealed record Source(
    string Component,
    string Sheet,
    string Field,
    bool IsName,
    SourceKind Kind,
    string? EnColumnName = null,
    string? Reason = null)
{
    /// <summary>
    /// Column in the English dump. It differs from <see cref="Field"/> where the datamining dump
    /// names the column instead of leaving it unnamed, which is what the Lumina field calls it.
    /// </summary>
    public string EnColumn => EnColumnName ?? Field;

    public override string ToString() => $"{Sheet}.{Field}";
}

/// <summary>
/// Which sheet feeds which component. This is the map the report measures against, so a sheet that
/// gains a handler has to gain a line here, or the report says it is shown by nobody.
/// </summary>
internal static class Sources
{
    public static readonly Source[] All =
    [
        // Talk window, overlay or native. Addon is a selection prompt, not a Talk line; counting
        // it here made Talk 42% Addon rows and hid the real dialogue number.
        new("Talk", "DefaultTalk", "Text", false, SourceKind.TalkRow),
        new("Talk", "GimmickTalk", "Message", false, SourceKind.TalkRow),
        new("Talk", "GimmickBill", "Text", false, SourceKind.TalkRow),
        new("Talk", "GuildleveAssignmentTalk", "Talk", false, SourceKind.TalkRow),
        new("Talk", "CraftLeveTalk", "Talk", false, SourceKind.TalkRow),
        new("Talk", "AnimaWeapon5SpiritTalkParam", "Prologue", false, SourceKind.TalkRow),
        new("Talk", "AnimaWeapon5SpiritTalkParam", "Epilogue", false, SourceKind.TalkRow),
        new("Talk", "AnimaWeaponFUITalkParam", "Prologue", false, SourceKind.TalkRow),
        new("Talk", "AnimaWeaponFUITalkParam", "Epilogue", false, SourceKind.TalkRow),
        new("Talk", "FateEvent", "Text", false, SourceKind.TalkRow),
        new("Talk", "GimmickYesNo", "Message", false, SourceKind.TalkRow),
        new("Talk", "GoldSaucerTalk", "Message", false, SourceKind.TalkRow),
        new("Talk", "MassivePcContentTextData", "Text", false, SourceKind.TalkRow),
        new("Talk", "SnipeTalk", "Text", false, SourceKind.TalkRow),
        new("Talk", "WKSMissionText", "Text", false, SourceKind.TalkRow),
        new("Talk", "WKSText", "Text", false, SourceKind.TalkRow),
        new("Talk", "WKSEmergencyInfoText", "Text", false, SourceKind.TalkRow),
        new("Talk", "HWDDevLevelWebText", "Unknown0", false, SourceKind.TalkRow, EnColumnName: "Text"),
        new("Talk", "HWDDevLevelWebText", "Unknown1", false, SourceKind.TalkRow, EnColumnName: "InProgressText"),
        new("Talk", "InclusionShopWelcomText", "Unknown0", false, SourceKind.TalkRow, EnColumnName: "Text"),
        new("Talk", "QuickChatTransient", "Text", false, SourceKind.TalkRow, EnColumnName: "TextOutput"),
        new("Talk", "PublicContentTextData", "TextData", false, SourceKind.TalkRow),
        new("Talk", "PartyContentTextData", "Data", false, SourceKind.TalkRow),
        new("Talk", "RideShootingTextData", "String", false, SourceKind.TalkRow),
        new("Talk", "MKDLore", "Description", false, SourceKind.TalkRow),

        // Chat bubbles.
        new("Chat bubbles", "Balloon", "Dialogue", false, SourceKind.Balloon),
        new("Chat bubbles", "NpcYell", "Text", false, SourceKind.Yell),

        // Battle talk.
        new("Battle talk", "NpcYell", "Text", false, SourceKind.BattleTalkRow),
        new("Battle talk", "InstanceContentTextData", "Text", false, SourceKind.BattleTalkText),
        new("Battle talk", "ContentTalk", "Text", false, SourceKind.BattleTalkText),

        // Selection dialogs.
        new("Selection", "Addon", "Text", false, SourceKind.SelectionAddon),
        new("Selection", "Error", "Unknown0", false, SourceKind.SelectionAddon),
        new("Selection", "Lobby", "Text", false, SourceKind.SelectionAddon),
        new("Selection", "Warp", "Name", false, SourceKind.SelectionRow),
        new("Selection", "Warp", "Question", false, SourceKind.SelectionRow),
        new("Selection", "WarpLogic", "Question", false, SourceKind.SelectionRow),
        new("Selection", "WarpLogic", "ResponseYes", false, SourceKind.SelectionRow),
        new("Selection", "WarpLogic", "ResponseNo", false, SourceKind.SelectionRow),
        new("Selection", "CustomTalk", "MainOption", false, SourceKind.SelectionRow),
        new("Selection", "CustomTalk", "SubOption", false, SourceKind.SelectionRow),
        new("Selection", "TopicSelect", "Name", false, SourceKind.SelectionRow),
        new("Selection", "SpecialShop", "Name", false, SourceKind.SelectionRow),
        new("Selection", "GilShop", "Name", false, SourceKind.SelectionRow),
        new("Selection", "InclusionShopCategory", "Name", false, SourceKind.SelectionAddon),
        new("Selection", "CollectablesShop", "Name", false, SourceKind.SelectionRow),
        new("Selection", "FccShop", "Name", false, SourceKind.SelectionRow),
        new("Selection", "DisposalShop", "ShopName", false, SourceKind.SelectionRow),
        new("Selection", "PointMenu", "Unknown0", false, SourceKind.SelectionAddon),
        new("Selection", "PointMenuString", "Unknown0", false, SourceKind.SelectionAddon),
        new("Selection", "HalloweenNpcSelect", "Description", false, SourceKind.SelectionAddon),
        new("Selection", "ChocoboTaxiStand", "PlaceName", false, SourceKind.SelectionRow),
        new("Selection", "GimmickYesNo", "YesButton", false, SourceKind.SelectionAddon),
        new("Selection", "GimmickYesNo", "NoButton", false, SourceKind.SelectionAddon),
        new("Selection", "GoldSaucerTalk", "ChoicesText", false, SourceKind.SelectionAddon),

        // Nameplates.
        new("Nameplates", "ENpcResident", "Singular", true, SourceKind.Name),
        new("Nameplates", "ENpcResident", "Title", true, SourceKind.Name),
        new("Nameplates", "BNpcName", "Singular", true, SourceKind.Name),
        new("Nameplates", "EObjName", "Singular", true, SourceKind.Name),
        new("Nameplates", "Treasure", "Unknown0", true, SourceKind.Name),
        new("Nameplates", "SnipeTalkName", "Name", true, SourceKind.Name),

        // Item name. EventItem ids are skipped by ItemNameHandler (>= 2,000,000), so measuring them
        // here only inflated the surface.
        new("Item name", "Item", "Name", true, SourceKind.Item),

        // Indexed, but no handler shows these. Each needs a written reason so the report cannot
        // quietly count a forgotten surface as covered.
        new("", "EventItem", "Singular", true, SourceKind.Item,
            Reason: "Indexed for the name lookup; item tooltips resolve event items (>= 2,000,000) via ShopLookup/ItemNameHandler rather than legacy Store Item probes."),
        new("", "CSBonusTextData", "Text", false, SourceKind.TalkRow,
            Reason: "Content bonus banner text; no covered surface watches it for 1.0."),
        new("", "GoldSaucerTextData", "Text", false, SourceKind.TalkRow,
            Reason: "Gold Saucer course names; the surface is not covered for 1.0."),
        new("", "MKDLore", "Name", true, SourceKind.Name,
            Reason: "Occult Crescent lore names; evaluated on CodexAndNotes via CodexLookup in InGameTextEvaluator."),
        new("", "PlaceName", "Name", true, SourceKind.Name,
            Reason: "Indexed for Selection option names (Aethernet) and Addon <Sheet(...)/> macros."),
        new("", "ClassJob", "Name", true, SourceKind.Name,
            Reason: "Indexed for Selection option names and Addon <Sheet(...)/> macros."),
        new("", "ContentFinderCondition", "Name", true, SourceKind.Name,
            Reason: "Indexed for Selection option names and Addon <Sheet(...)/> macros."),
        new("", "Quest", "Name", true, SourceKind.Name,
            Reason: "Indexed for Selection option names and Addon <Sheet(...)/> macros."),
        new("", "GrandCompany", "Name", true, SourceKind.Name, EnColumnName: "Singular",
            Reason: "Indexed for Selection option names and Addon <Sheet(...)/> macros."),
        new("", "FCAuthority", "Name", true, SourceKind.Name,
            Reason: "Indexed for Selection option names and Addon <Sheet(...)/> macros."),
        new("", "GcArmyExpedition", "Name", true, SourceKind.Name,
            Reason: "Indexed for Selection option names and Addon <Sheet(...)/> macros."),
    ];

    /// <summary>Distinct sheet and field pairs, one descriptor each.</summary>
    public static IEnumerable<(string Sheet, string Field, string EnColumn, bool IsName)> Descriptors()
        => All
            .GroupBy(source => (source.Sheet, source.Field))
            .Select(group => (group.Key.Sheet, group.Key.Field, group.First().EnColumn, group.First().IsName));

    public static IEnumerable<string> SheetsInUse()
        => All.Select(source => source.Sheet).Distinct(StringComparer.Ordinal).OrderBy(sheet => sheet, StringComparer.Ordinal);

    /// <summary>
    /// Sheets required by the requested scope: <c>store</c> (59 TranslationStore sheets),
    /// <c>in-game</c> (store + all 8 dynamic Compatible Native lookup sheets), <c>page</c> (all
    /// static <see cref="Sinophone.NativeUi.NativeUiPolicy.Rules"/> sheets), or <c>all</c>.
    /// </summary>
    public static IEnumerable<string> SheetsForScope(string scope)
    {
        IEnumerable<string> set = scope.ToLowerInvariant() switch
        {
            "store" => SheetsInUse(),
            "in-game" => SheetsInUse().Concat(InGameTextEvaluator.DynamicLookupSheets),
            "page" => Sinophone.NativeUi.NativeUiPolicy.Rules.Select(static r => r.Sheet),
            "all" => SheetsInUse()
                .Concat(InGameTextEvaluator.DynamicLookupSheets)
                .Concat(Sinophone.NativeUi.NativeUiPolicy.Rules.Select(static r => r.Sheet)),
            _ => throw new ArgumentException($"Unknown --list-sheets scope: '{scope}'. Use all, store, in-game, or page."),
        };

        return set.Distinct(StringComparer.Ordinal).OrderBy(static sheet => sheet, StringComparer.Ordinal);
    }
}
