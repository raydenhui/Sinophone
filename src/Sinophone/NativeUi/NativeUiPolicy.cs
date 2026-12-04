using Sinophone.Display;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>A group of sheets that one settings checkbox controls.</summary>
public enum NativeComponent
{
    Talk,
    Selection,
    BattleTalk,
    ChatBubbles,
    Names,
    Items,
    Actions,
    Map,
    Menus,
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
        new("Warp", [NativeComponent.Selection], ["Question"], false),
        new("CustomTalk", [NativeComponent.Selection, NativeComponent.Menus], ["Name"], false),
        new("Quest", [NativeComponent.Menus], ["Name"], false),
        new("CompleteJournal", [NativeComponent.Menus], ["Name"], false),
        new("GimmickBill", [NativeComponent.Menus], ["Column0"], false),
        new("SpecialShop", [NativeComponent.Menus], ["Name"], false),
        new("TopicSelect", [NativeComponent.Menus], ["Name"], false),
        new("InclusionShopCategory", [NativeComponent.Menus], ["Name"], false),
        new("Treasure", [NativeComponent.Menus], ["Column0"], false),
        new("MainCommand", [NativeComponent.Menus], ["Name", "Description"], false),
        new("ContentFinderCondition", [NativeComponent.Menus], ["Name", "NameShort"], false),
        new("Addon", [NativeComponent.Selection, NativeComponent.Menus], [], false),
        new("AddonTransient", [NativeComponent.Menus], [], false),
        new("NpcYell", [NativeComponent.BattleTalk, NativeComponent.ChatBubbles], [], false),
        new("InstanceContentTextData", [NativeComponent.BattleTalk], [], false),
        new("ContentTalk", [NativeComponent.BattleTalk], [], false),
        new("Balloon", [NativeComponent.ChatBubbles], [], false),
        new("ENpcResident", [NativeComponent.Names], ["Singular", "Plural", "Title"], true, ["Singular"]),
        new("BNpcName", [NativeComponent.Names], ["Singular", "Plural"], true, ["Singular"]),
        new("EObjName", [NativeComponent.Names], ["Singular", "Plural"], true, ["Singular"]),
        new("SnipeTalkName", [NativeComponent.Names], ["Name"], true),
        new("Item", [NativeComponent.Items], ["Name", "Singular", "Plural", "Description"], true, ["Name", "Singular"]),
        new("EventItem", [NativeComponent.Items], ["Singular", "Plural", "Name"], true, ["Name", "Singular"]),
        new("Action", [NativeComponent.Actions], ["Name"], true),
        new("ActionTransient", [NativeComponent.Actions], ["Description"], false),
        new("Status", [NativeComponent.Actions], ["Name", "Description"], true, ["Name"]),
        new("Trait", [NativeComponent.Actions], ["Name"], true),
        new("ClassJob", [NativeComponent.Actions], ["Name"], true),
        new("PlaceName", [NativeComponent.Map], ["Name", "Name{NoArticle}"], true, ["Name", "Name{NoArticle}"]),
        new("Aetheryte", [NativeComponent.Map], ["Singular"], true),
        // The Map sheet's only string column is an internal path ("f1t1/00"), so its map name
        // comes from PlaceName. A Map rule would find no display text.
        new("TerritoryType", [NativeComponent.Map], ["Name"], true),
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

            var root = sheetName.Split('/', 2)[0];
            var owners = root switch
            {
                "custom" or "shop" or "system" => new[]
                {
                    NativeComponent.Talk,
                    NativeComponent.Selection,
                    NativeComponent.Menus,
                },
                "transport" or "warp" => new[]
                {
                    NativeComponent.Talk,
                    NativeComponent.Map,
                    NativeComponent.Menus,
                },
                _ => new[] { NativeComponent.Talk },
            };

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

    /// <summary>The script component groups that change the page cache key.</summary>
    public static IReadOnlyList<NativeComponent> ScriptComponents(Configuration configuration)
        => new[] { NativeComponent.Talk, NativeComponent.Selection, NativeComponent.Menus, NativeComponent.Map }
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
            NativeComponent.Selection => TranslationSurface.Selection,
            NativeComponent.BattleTalk => TranslationSurface.BattleTalk,
            NativeComponent.ChatBubbles => TranslationSurface.ChatBubbles,
            NativeComponent.Names => TranslationSurface.Nameplates,
            NativeComponent.Items => TranslationSurface.Items,
            NativeComponent.Actions => TranslationSurface.Actions,
            NativeComponent.Map => TranslationSurface.Map,
            NativeComponent.Menus => TranslationSurface.Menus,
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
            NativeComponent.Selection => "Addon",
            NativeComponent.BattleTalk => "NpcYell",
            NativeComponent.ChatBubbles => "Balloon",
            NativeComponent.Names => "ENpcResident",
            NativeComponent.Items => "Item",
            NativeComponent.Actions => "Action",
            NativeComponent.Map => "PlaceName",
            NativeComponent.Menus => "Addon",
            _ => string.Empty,
        };

    /// <summary>True when any enabled component needs the raw EXD source.</summary>
    public static bool UsesRawComponents(Configuration configuration)
        => configuration.PageAllSheets
           || IsComponentEnabled(configuration, NativeComponent.Talk)
           || IsComponentEnabled(configuration, NativeComponent.Selection)
           || IsComponentEnabled(configuration, NativeComponent.Menus)
           || IsComponentEnabled(configuration, NativeComponent.BattleTalk)
           || IsComponentEnabled(configuration, NativeComponent.ChatBubbles);

    /// <summary>
    /// Components whose pages can be served as exact raw EXD bytes. The bilingual short-name
    /// components stay on the text page builder so the English side can be appended.
    /// </summary>
    public static bool UsesRaw(NativeSheetRule rule)
        => rule.Components.Any(static component => component is
            NativeComponent.Talk
            or NativeComponent.Selection
            or NativeComponent.Menus
            or NativeComponent.BattleTalk
            or NativeComponent.ChatBubbles);

    public static bool IsBilingual(Configuration configuration, NativeComponent component)
    {
        if (!NameComponents.Contains(component) || !IsComponentEnabled(configuration, component))
            return false;

        var surface = SurfaceFor(component);
        return surface is not null && configuration.SurfaceSettingsFor(surface.Value).ShowEnglish;
    }
}
