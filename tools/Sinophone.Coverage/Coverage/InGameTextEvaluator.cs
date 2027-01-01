using System.Text;
using Dalamud.Game.Gui;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.NativeUi;

namespace Sinophone.Coverage;

/// <summary>Bundle of prebuilt offline lookups for all Compatible Native (<c>InGameText</c>) surfaces.</summary>
internal sealed record DynamicLookupBundle(
    NativeSurfaceLookup SurfaceLookup,
    QuestLookup QuestLookup,
    DutyLookup DutyLookup,
    ShopLookup ShopLookup,
    MapLookup MapLookup,
    CollectibleLookup CollectibleLookup,
    CodexLookup CodexLookup,
    MenuLookup MenuLookup,
    ChatLogLookup ChatLogLookup);

/// <summary>
/// Evaluates all 24 <see cref="SurfaceDescriptor.SupportsInGameText"/> components through the real
/// shipped lookup pipelines (<see cref="TranslationStore"/> + all 9 dynamic <c>*Lookup</c> classes
/// and <c>*TextPolicy</c> rules) and tracks per-surface resolution, exactness, Show English parity,
/// intentional skips, and sheet reach vs <see cref="DisplayMode.NativePage"/>.
/// </summary>
internal sealed class InGameTextEvaluator
{
    private readonly ChineseVariant _variant;
    private readonly Dictionary<string, EnCsvTable> _tables = new(StringComparer.Ordinal);
    private readonly string _enDirectory;

    public InGameTextEvaluator(ChineseVariant variant, string enDirectory)
    {
        _variant = variant;
        _enDirectory = enDirectory;
    }

    /// <summary>All English CSV sheet names needed by the 9 dynamic Compatible Native lookups.</summary>
    public static IReadOnlyList<string> DynamicLookupSheets { get; } =
    [
        "Item",
        "EventItem",
        "EventItemHelp",
        "Action",
        "ActionTransient",
        "Trait",
        "TraitTransient",
        "Status",
        "CraftAction",
        "GeneralAction",
        "BuddyAction",
        "PetAction",
        "CompanyAction",
        "BgcArmyAction",
        "ExtraCommand",
        "ActionComboRoute",
        "PvPSelectTrait",
        "MKDTrait",
        "Perform",
        "Quest",
        "Leve",
        "JournalCategory",
        "JournalGenre",
        "JournalSection",
        "InstanceContentTextData",
        "MassivePcContentTextData",
        "PublicContentTextData",
        "WKSMissionText",
        "ContentFinderCondition",
        "ContentFinderConditionTransient",
        "ContentRoulette",
        "ContentsNote",
        "ContentType",
        "ContentUICategory",
        "DeepDungeon",
        "PlaceName",
        "Aetheryte",
        "HousingAethernet",
        "Weather",
        "ExVersion",
        "GatheringPointName",
        "Town",
        "Addon",
        "MainCommand",
        "MainCommandCategory",
        "ConfigKey",
        "ClassJob",
        "BaseParam",
        "BeastTribe",
        "LogFilter",
        "LogKind",
        "LogMessage",
        .. ShopLookup.ShopSheetNames,
        .. CollectibleLookup.CollectibleSheetNames,
        .. CodexLookup.CodexSheetNames,
    ];

    public Dictionary<TranslationSurface, Tally> Run(
        INativeRawSheetReader primaryRaw,
        INativeRawSheetReader? fallbackRaw,
        Dictionary<string, Tally> legacyStoreResults)
    {
        var results = new Dictionary<TranslationSurface, Tally>();

        MapLegacy(results, legacyStoreResults, TranslationSurface.Talk, "Talk");
        MapLegacy(results, legacyStoreResults, TranslationSurface.ChatBubbles, "Chat bubbles");
        MapLegacy(results, legacyStoreResults, TranslationSurface.BattleTalk, "Battle talk");
        MapLegacy(results, legacyStoreResults, TranslationSurface.Selection, "Selection");
        MapLegacy(results, legacyStoreResults, TranslationSurface.Nameplates, "Nameplates");
        MapLegacy(results, legacyStoreResults, TranslationSurface.Items, "Item name");

        // Subtitles and Interactables share store tables; evaluate subtitles here and interactables after Map runs.
        results[TranslationSurface.Subtitle] = CreateEmptyOrFromSubtitles(primaryRaw);

        var neededRawSheets = DynamicLookupSheets.Distinct(StringComparer.Ordinal).ToArray();
        var primaryMap = ReadRawMap(primaryRaw, neededRawSheets);
        var fallbackMap = fallbackRaw is not null ? ReadRawMap(fallbackRaw, neededRawSheets) : null;

        var bundle = BuildLookups(primaryMap, fallbackMap);
        EvaluateDynamicSurfaces(bundle, primaryMap, results);
        results[TranslationSurface.Interactables] = EvaluateStoreInteractables(
            legacyStoreResults,
            results.GetValueOrDefault(TranslationSurface.Map));

        return results;
    }

    /// <summary>
    /// Pure offline entry point taking prebuilt lookups and synthetic English tables, so unit
    /// tests can verify every Compatible Native surface probe without SqPack files on disk.
    /// </summary>
    internal static Dictionary<TranslationSurface, Tally> EvaluateFromBundle(
        DynamicLookupBundle bundle,
        IReadOnlyDictionary<string, EnCsvTable> englishTables,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRawSheets)
    {
        var results = new Dictionary<TranslationSurface, Tally>();
        EvaluateDynamicSurfacesStatic(
            bundle,
            sheet => englishTables.GetValueOrDefault(sheet),
            primaryRawSheets,
            results);
        return results;
    }

    private DynamicLookupBundle BuildLookups(
        Dictionary<string, Dictionary<uint, byte[][]>> primaryRaw,
        Dictionary<string, Dictionary<uint, byte[][]>>? fallbackRaw)
    {
        const ChineseConversion conversion = ChineseConversion.None;

        var actions = LoadColumn("Action", "Name");
        var traits = LoadColumn("Trait", "Name");
        var mainCommands = LoadColumn("MainCommand", "Name");
        var statuses = LoadThreeColumns("Status", "Name", "Description", "Name");
        var statusPairs = statuses.Select(static r => (r.Id, r.Col1)).ToList();
        var statusDetails = statuses.Select(static r => (r.Id, r.Col1, r.Col2)).ToList();

        var placeNames = LoadTwoColumns("PlaceName", "Name", "NameNoArticle");
        var placesForSurface = placeNames
            .Where(static p => !string.IsNullOrWhiteSpace(p.Col1))
            .Select(static p => (p.Id, "PlaceName", p.Col1))
            .ToList();

        var questLookup = QuestLookup.Build(
            _variant,
            conversion,
            englishQuests: LoadTwoColumns("Quest", "Name", "Id").Select(static q => (q.Id, q.Col1, q.Col2)).ToList(),
            englishLeves: LoadTwoColumns("Leve", "Name", "Description").Select(static l => (l.Id, l.Col1, l.Col2)).ToList(),
            englishJournalCategories: LoadColumn("JournalCategory", "Name"),
            englishJournalGenres: LoadColumn("JournalGenre", "Name"),
            englishJournalSections: LoadColumn("JournalSection", "Name"),
            primaryRawSheets: primaryRaw,
            fallbackRawSheets: fallbackRaw,
            englishInstanceContentTextData: LoadColumn("InstanceContentTextData", "Text"),
            englishMassivePcContentTextData: LoadColumn("MassivePcContentTextData", "Text"),
            englishPublicContentTextData: LoadColumn("PublicContentTextData", "TextData"),
            englishWksMissionText: LoadColumn("WKSMissionText", "Text"));

        var dutyLookup = DutyLookup.Build(
            _variant,
            conversion,
            primaryRaw,
            fallbackRaw,
            englishConditions: LoadTwoColumns("ContentFinderCondition", "Name", "NameShort"),
            englishConditionDescs: LoadColumn("ContentFinderConditionTransient", "Description"),
            englishRoulettes: LoadRoulettes(),
            englishContentsNotes: LoadTwoColumns("ContentsNote", "Name", "Description"),
            englishContentTypes: LoadColumn("ContentType", "Name"),
            englishContentUICategories: LoadColumn("ContentUICategory", "Name"),
            englishDeepDungeons: LoadColumn("DeepDungeon", "Name"));

        var shopSheets = new Dictionary<string, IReadOnlyList<(uint Id, string Text)>>(StringComparer.Ordinal);
        foreach (var sheet in ShopLookup.ShopSheetNames)
        {
            var rows = LoadColumn(sheet, "Name", "ShopName", "Text", "Unknown0");
            if (rows.Count > 0)
                shopSheets[sheet] = rows;
        }

        var shopLookup = ShopLookup.Build(
            _variant,
            conversion,
            primaryRaw,
            fallbackRaw,
            englishItems: LoadTwoColumns("Item", "Name", "Singular"),
            englishEventItems: LoadColumn("EventItem", "Name", "Singular"),
            englishShopSheets: shopSheets);

        var mapLookup = MapLookup.Build(
            _variant,
            conversion,
            primaryRaw,
            fallbackRaw,
            englishPlaces: placeNames,
            englishWeathers: LoadTwoColumns("Weather", "Name", "Description"),
            englishGatheringPoints: LoadTwoColumns("GatheringPointName", "Singular", "Plural"),
            englishTowns: LoadColumn("Town", "Name"),
            englishExVersions: LoadColumn("ExVersion", "Name"));

        var collectibleLookup = CollectibleLookup.Build(
            _variant,
            conversion,
            primaryRaw,
            fallbackRaw,
            englishCompanions: LoadTwoColumns("Companion", "Singular", "Plural"),
            englishCompanionMoves: LoadColumn("CompanionMove", "Name"),
            englishPets: LoadColumn("Pet", "Name"),
            englishMinionRaces: LoadColumn("MinionRace", "Name"),
            englishMinionSkillTypes: LoadColumn("MinionSkillType", "Name"),
            englishMounts: LoadTwoColumns("Mount", "Singular", "Plural"),
            englishOrnaments: LoadTwoColumns("Ornament", "Singular", "Plural"),
            englishOrnamentTransients: LoadColumn("OrnamentTransient", "Text", "Description"),
            englishTitles: LoadTwoColumns("Title", "Masculine", "Feminine"),
            englishRaces: LoadTwoColumns("Race", "Masculine", "Feminine"),
            englishTribes: LoadTwoColumns("Tribe", "Masculine", "Feminine"),
            englishGuardianDeities: LoadTwoColumns("GuardianDeity", "Name", "Description"),
            englishOnlineStatuses: LoadColumn("OnlineStatus", "Name"));

        var codexLookup = CodexLookup.Build(
            _variant,
            conversion,
            primaryRaw,
            fallbackRaw,
            akatsukiText: LoadColumn("AkatsukiNoteString", "Text"),
            mycNames: LoadColumn("MYCWarResultNotebook", "Name"),
            mycDescs: LoadColumn("MYCWarResultNotebook", "Description"),
            vvdNames: LoadColumn("VVDNotebookContents", "Name"),
            vvdDescs: LoadColumn("VVDNotebookContents", "Description"),
            vvdSeries: LoadColumn("VVDNotebookSeries", "Name"),
            vvdRouteLabels: LoadColumn("VVDVoteRouteLabel", "Text"),
            mkdNames: LoadColumn("MKDLore", "Name"),
            mkdDescs: LoadColumn("MKDLore", "Description"),
            weeklyBingoText: LoadColumn("WeeklyBingoText", "Description"),
            questRedoChapterNames: LoadColumn("QuestRedoChapterUI", "ChapterName"),
            questRedoChapterParts: LoadColumn("QuestRedoChapterUI", "ChapterPart"),
            questRedoTransients: LoadColumn("QuestRedoChapterUI", "Transient"),
            questRedoCategories: LoadColumn("QuestRedoChapterUICategory", "Expac"),
            questRedoTabs: LoadColumn("QuestRedoChapterUITab", "Text"),
            relicNoteCategories: LoadColumn("RelicNoteCategory", "Text"));

        var menuLookup = MenuLookup.Build(
            _variant,
            conversion,
            primaryRaw,
            fallbackRaw,
            englishAddons: LoadColumn("Addon", "Text")
                .Select(static a => (a.Id, a.Value, MenuLookup.ContainsRuntimeMacroText(a.Value)))
                .ToList(),
            englishMainCommands: mainCommands,
            englishMainCommandCategories: LoadColumn("MainCommandCategory", "Name"),
            englishConfigKeys: LoadColumn("ConfigKey", "Text"),
            englishClassJobs: LoadTwoColumns("ClassJob", "Name", "NameFemale"),
            englishBaseParams: LoadColumn("BaseParam", "Name"),
            englishBeastTribes: LoadThreeColumns("BeastTribe", "Name", "Plural", "NameRelation")
                .Select(static b => (b.Id, b.Col1, b.Col2, b.Col3))
                .ToList(),
            englishLogFilters: LoadColumn("LogFilter", "Name"),
            englishLogKinds: LoadColumn("LogKind", "Format"));

        var chatLogLookup = ChatLogLookup.Build(
            _variant,
            conversion,
            primaryRaw,
            fallbackRaw,
            englishLogMessages: LoadColumn("LogMessage", "Text")
                .Select(static r => (r.Id, Encoding.UTF8.GetBytes(r.Value)))
                .ToList());

        var extras = new NativeSurfaceExtraSheets(
            BuddyActions: LoadColumn("BuddyAction", "Name"),
            CraftActions: LoadColumn("CraftAction", "Name"),
            ExtraCommands: LoadColumn("ExtraCommand", "Name"),
            CompanyActions: LoadColumn("CompanyAction", "Name"),
            BgcArmyActions: LoadColumn("BgcArmyAction", "Name"),
            ActionComboRoutes: LoadColumn("ActionComboRoute", "Name"),
            PvPSelectTraits: LoadColumn("PvPSelectTrait", "Name"),
            MkdTraits: LoadColumn("MKDTrait", "Name"),
            Performs: LoadColumn("Perform", "Name").Select(static r => (r.Id, r.Value, string.Empty)).ToList(),
            PrimaryRawSheets: primaryRaw,
            FallbackRawSheets: fallbackRaw,
            QuestLookup: questLookup,
            DutyLookup: dutyLookup,
            MapLookup: mapLookup,
            ShopLookup: shopLookup,
            CollectibleLookup: collectibleLookup,
            CodexLookup: codexLookup,
            MenuLookup: menuLookup,
            ChatLogLookup: chatLogLookup,
            StatusDetails: statusDetails);

        var surfaceLookup = NativeSurfaceLookup.Build(
            _variant,
            conversion,
            actions,
            traits,
            mainCommands,
            statusPairs,
            placesForSurface,
            linkedGeneralActions: LoadLinkedActions("GeneralAction"),
            linkedPetActions: LoadLinkedActions("PetAction"),
            extras: extras);

        return new DynamicLookupBundle(
            surfaceLookup,
            questLookup,
            dutyLookup,
            shopLookup,
            mapLookup,
            collectibleLookup,
            codexLookup,
            menuLookup,
            chatLogLookup);
    }

    private void EvaluateDynamicSurfaces(
        DynamicLookupBundle bundle,
        Dictionary<string, Dictionary<uint, byte[][]>> primaryRaw,
        Dictionary<TranslationSurface, Tally> results)
        => EvaluateDynamicSurfacesStatic(bundle, TryLoadTable, primaryRaw, results);

    private static void EvaluateDynamicSurfacesStatic(
        DynamicLookupBundle bundle,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw,
        Dictionary<TranslationSurface, Tally> results)
    {
        results[TranslationSurface.ItemDescriptions] = EvaluateItemDescriptions(bundle.SurfaceLookup, loadTable, primaryRaw);
        results[TranslationSurface.Shops] = EvaluateShops(bundle.ShopLookup, loadTable, primaryRaw);
        results[TranslationSurface.Actions] = EvaluateActions(bundle.SurfaceLookup, loadTable, primaryRaw);
        results[TranslationSurface.ActionDescriptions] = EvaluateActionDescriptions(bundle.SurfaceLookup, loadTable, primaryRaw);
        results[TranslationSurface.StatusNames] = EvaluateStatusNames(bundle.SurfaceLookup, loadTable, primaryRaw);
        results[TranslationSurface.StatusDescriptions] = EvaluateStatusDescriptions(bundle.SurfaceLookup, loadTable, primaryRaw);
        results[TranslationSurface.Quests] = EvaluateQuests(bundle.QuestLookup, loadTable, primaryRaw);
        results[TranslationSurface.QuestDetails] = EvaluateQuestDetails(bundle.QuestLookup, loadTable, primaryRaw);
        results[TranslationSurface.CodexAndNotes] = EvaluateCodexAndNotes(bundle.CodexLookup, loadTable, primaryRaw);
        results[TranslationSurface.Map] = EvaluateMap(bundle.MapLookup, loadTable, primaryRaw);
        results[TranslationSurface.MinionsAndPets] = EvaluateMinionsAndPets(bundle.CollectibleLookup, loadTable, primaryRaw);
        results[TranslationSurface.CollectibleNames] = EvaluateCollectibleNames(bundle.CollectibleLookup, loadTable, primaryRaw);
        results[TranslationSurface.Menus] = EvaluateMenus(bundle.MenuLookup, loadTable, primaryRaw);
        results[TranslationSurface.Duties] = EvaluateDuties(bundle.DutyLookup, loadTable, primaryRaw);
        results[TranslationSurface.DutyDescriptions] = EvaluateDutyDescriptions(bundle.DutyLookup, loadTable, primaryRaw);
        results[TranslationSurface.ChatLog] = EvaluateChatLog(bundle.ChatLogLookup, loadTable, primaryRaw);
    }

    private static Tally EvaluateItemDescriptions(
        NativeSurfaceLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "Item.Description", loadTable("Item"), ["Description"], primaryRaw, "Item", 2,
            (id, _) => lookup.TryResolveItemDescription(id, out var bytes) && bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : null,
            (id, _) => lookup.TryResolveItemDescription(id, out var bytes) && bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : null);
        ProbeByRow(tally, "EventItemHelp.Description", loadTable("EventItemHelp"), ["Description"], primaryRaw, "EventItemHelp", 0,
            (id, _) => lookup.TryResolveItemDescription("EventItemHelp", id, out var bytes) && bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : null,
            (id, _) => lookup.TryResolveItemDescription("EventItemHelp", id, out var bytes) && bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : null);
        return tally;
    }

    private static Tally EvaluateShops(
        ShopLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        foreach (var sheet in ShopLookup.ShopSheetNames)
        {
            ProbeByRow(tally, $"{sheet}.Name", loadTable(sheet), ["Name", "ShopName", "Text", "Unknown0"], primaryRaw, sheet, 0,
                (_, en) => lookup.TryResolveShopTextByEnglish(en, out var zh) ? zh : null,
                (id, _) => lookup.TryResolveShopTextById(sheet, id, out var zh) ? zh : null);
        }

        return tally;
    }

    private static Tally EvaluateActions(
        NativeSurfaceLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        (string Sheet, int RawSlot)[] sheets =
        [
            ("Action", 0),
            ("Trait", 0),
            ("CraftAction", 0),
            ("GeneralAction", 0),
            ("BuddyAction", 0),
            ("PetAction", 0),
            ("CompanyAction", 0),
            ("BgcArmyAction", 0),
            ("ExtraCommand", 0),
            ("ActionComboRoute", 0),
            ("PvPSelectTrait", 0),
            ("MKDTrait", 0),
            ("Perform", 1),
        ];
        foreach (var (sheet, rawSlot) in sheets)
        {
            ProbeByRow(tally, $"{sheet}.Name", loadTable(sheet), ["Name"], primaryRaw, sheet, rawSlot,
                (_, en) => lookup.TryResolveActionName(en, showEnglish: false, out var zh) ? zh : null,
                (_, en) => lookup.TryResolveActionName(en, showEnglish: false, out var zh) ? zh : null,
                resolveShowEnglish: (_, en) => lookup.TryResolveActionName(en, showEnglish: true, out var zh) ? zh : null);
        }

        return tally;
    }

    private static Tally EvaluateActionDescriptions(
        NativeSurfaceLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        var ctx = new PlayerParameterContext(ClassJobId: 1, ActualLevel: 100, EffectiveLevel: 100);
        ProbeByRow(tally, "ActionTransient.Description", loadTable("ActionTransient"), ["Description"], primaryRaw, "ActionTransient", 0,
            (id, _) => lookup.TryResolveHoveredAction(DetailKind.Action, id, id, null, showEnglish: false, out var res, ctx) && res.EncodedDescriptionUtf8 is { Length: > 0 } ? Encoding.UTF8.GetString(res.EncodedDescriptionUtf8) : null,
            (id, _) => lookup.TryResolveHoveredAction(DetailKind.Action, id, id, null, showEnglish: false, out var res, ctx) && res.EncodedDescriptionUtf8 is { Length: > 0 } ? Encoding.UTF8.GetString(res.EncodedDescriptionUtf8) : null);
        ProbeByRow(tally, "TraitTransient.Description", loadTable("TraitTransient"), ["Description"], primaryRaw, "TraitTransient", 0,
            (id, _) => lookup.TryResolveHoveredAction(DetailKind.Trait, id, id, null, showEnglish: false, out var res, ctx) && res.EncodedDescriptionUtf8 is { Length: > 0 } ? Encoding.UTF8.GetString(res.EncodedDescriptionUtf8) : null,
            (id, _) => lookup.TryResolveHoveredAction(DetailKind.Trait, id, id, null, showEnglish: false, out var res, ctx) && res.EncodedDescriptionUtf8 is { Length: > 0 } ? Encoding.UTF8.GetString(res.EncodedDescriptionUtf8) : null);
        return tally;
    }

    private static Tally EvaluateStatusNames(
        NativeSurfaceLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        var table = loadTable("Status");
        if (table is null)
            return tally;

        var rawRows = primaryRaw.GetValueOrDefault("Status");
        var sourceTally = new SourceTally();
        tally.BySource["Status.Name"] = sourceTally;

        foreach (var id in table.RowIds)
        {
            var name = table.GetValue(id, "Name");
            if (!Dynamic.HasLetter(name))
                continue;

            var desc = table.GetValue(id, "Description");
            var tooltip = string.IsNullOrWhiteSpace(desc) ? $"{name}\nEffect" : $"{name}\n{desc}";
            var hasChinese = rawRows is not null
                             && rawRows.TryGetValue(id, out var cells)
                             && cells.Length > 0
                             && cells[0].Length > 0;

            tally.Total++;
            sourceTally.Total++;
            if (!hasChinese)
            {
                tally.NoChinese++;
                sourceTally.NoChinese++;
                continue;
            }

            if (lookup.TryResolveStatusTooltip(tooltip, translateName: true, translateDescription: false, showEnglish: false, out _))
            {
                tally.Resolved++;
                tally.ResolvedById++;
                sourceTally.Resolved++;
            }
            else
            {
                tally.Unresolved++;
                sourceTally.Unresolved++;
            }

            if (lookup.TryResolveStatusTooltip(tooltip, translateName: true, translateDescription: false, showEnglish: true, out _))
                tally.ResolvedShowEnglish++;
        }

        return tally;
    }

    private static Tally EvaluateStatusDescriptions(
        NativeSurfaceLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        var table = loadTable("Status");
        if (table is null)
            return tally;

        var rawRows = primaryRaw.GetValueOrDefault("Status");
        var sourceTally = new SourceTally();
        tally.BySource["Status.Description"] = sourceTally;

        foreach (var id in table.RowIds)
        {
            var name = table.GetValue(id, "Name");
            var desc = table.GetValue(id, "Description");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(desc))
                continue;

            var hasChinese = rawRows is not null
                             && rawRows.TryGetValue(id, out var cells)
                             && cells.Length > 1
                             && cells[1].Length > 0;
            tally.Total++;
            sourceTally.Total++;
            if (!hasChinese)
            {
                tally.NoChinese++;
                sourceTally.NoChinese++;
                continue;
            }

            var tooltip = $"{name}\n{desc}";
            if (lookup.TryResolveStatusTooltip(tooltip, translateName: false, translateDescription: true, showEnglish: false, out var translated)
                && !string.Equals(translated, tooltip, StringComparison.Ordinal))
            {
                tally.Resolved++;
                tally.ResolvedById++;
                sourceTally.Resolved++;
            }
            else
            {
                tally.Unresolved++;
                sourceTally.Unresolved++;
            }
        }

        return tally;
    }

    private static Tally EvaluateQuests(
        QuestLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "Quest.Name", loadTable("Quest"), ["Name"], primaryRaw, "Quest", 0,
            (_, en) => lookup.TryResolveQuestNameByEnglish(en, out var zh, out _) ? zh : null,
            (id, _) => lookup.TryResolveQuestNameById(id, out var zh) ? zh : null);
        ProbeByRow(tally, "JournalCategory.Name", loadTable("JournalCategory"), ["Name"], primaryRaw, "JournalCategory", 0,
            (_, en) => lookup.TryResolveJournalLabel(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveJournalLabel(en, out var zh) ? zh : null);
        ProbeByRow(tally, "JournalGenre.Name", loadTable("JournalGenre"), ["Name"], primaryRaw, "JournalGenre", 0,
            (_, en) => lookup.TryResolveJournalLabel(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveJournalLabel(en, out var zh) ? zh : null);
        ProbeByRow(tally, "JournalSection.Name", loadTable("JournalSection"), ["Name"], primaryRaw, "JournalSection", 0,
            (_, en) => lookup.TryResolveJournalLabel(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveJournalLabel(en, out var zh) ? zh : null);
        return tally;
    }

    private static Tally EvaluateQuestDetails(
        QuestLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "Leve.Description", loadTable("Leve"), ["Description"], primaryRaw, "Leve", 1,
            (_, en) => lookup.TryResolveLeveDescriptionByEnglish(en, out var zh) ? zh : null,
            (id, _) => lookup.TryResolveLeveDescriptionById(id, out var zh) ? zh : null);
        ProbeByRow(tally, "InstanceContentTextData.Text", loadTable("InstanceContentTextData"), ["Text"], primaryRaw, "InstanceContentTextData", 0,
            (_, en) => lookup.TryResolveDutyObjectiveByEnglish(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveDutyObjectiveByEnglish(en, out var zh) ? zh : null);
        ProbeByRow(tally, "MassivePcContentTextData.Text", loadTable("MassivePcContentTextData"), ["Text"], primaryRaw, "MassivePcContentTextData", 0,
            (_, en) => lookup.TryResolveDutyObjectiveByEnglish(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveDutyObjectiveByEnglish(en, out var zh) ? zh : null);
        ProbeByRow(tally, "PublicContentTextData.TextData", loadTable("PublicContentTextData"), ["TextData"], primaryRaw, "PublicContentTextData", 0,
            (_, en) => lookup.TryResolveDutyObjectiveByEnglish(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveDutyObjectiveByEnglish(en, out var zh) ? zh : null);
        ProbeByRow(tally, "WKSMissionText.Text", loadTable("WKSMissionText"), ["Text"], primaryRaw, "WKSMissionText", 0,
            (_, en) => lookup.TryResolveDutyObjectiveByEnglish(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveDutyObjectiveByEnglish(en, out var zh) ? zh : null);
        return tally;
    }

    private static Tally EvaluateCodexAndNotes(
        CodexLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "AkatsukiNoteString.Text", loadTable("AkatsukiNoteString"), ["Text"], primaryRaw, "AkatsukiNoteString", 0,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        // MYCWarResultNotebook slot 0 is protected NameJP; slot 1 is Name and slot 2 is Description.
        ProbeByRow(tally, "MYCWarResultNotebook.Name", loadTable("MYCWarResultNotebook"), ["Name"], primaryRaw, "MYCWarResultNotebook", 1,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "MYCWarResultNotebook.Description", loadTable("MYCWarResultNotebook"), ["Description"], primaryRaw, "MYCWarResultNotebook", 2,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "VVDNotebookContents.Name", loadTable("VVDNotebookContents"), ["Name"], primaryRaw, "VVDNotebookContents", 0,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "VVDNotebookContents.Description", loadTable("VVDNotebookContents"), ["Description"], primaryRaw, "VVDNotebookContents", 1,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "VVDNotebookSeries.Name", loadTable("VVDNotebookSeries"), ["Name"], primaryRaw, "VVDNotebookSeries", 0,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "VVDVoteRouteLabel.Text", loadTable("VVDVoteRouteLabel"), ["Text"], primaryRaw, "VVDVoteRouteLabel", 0,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "MKDLore.Name", loadTable("MKDLore"), ["Name"], primaryRaw, "MKDLore", 0,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "MKDLore.Description", loadTable("MKDLore"), ["Description"], primaryRaw, "MKDLore", 1,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "WeeklyBingoText.Description", loadTable("WeeklyBingoText"), ["Description"], primaryRaw, "WeeklyBingoText", 0,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "QuestRedoChapterUI.ChapterName", loadTable("QuestRedoChapterUI"), ["ChapterName"], primaryRaw, "QuestRedoChapterUI", 0,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "QuestRedoChapterUI.ChapterPart", loadTable("QuestRedoChapterUI"), ["ChapterPart"], primaryRaw, "QuestRedoChapterUI", 1,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "QuestRedoChapterUI.Transient", loadTable("QuestRedoChapterUI"), ["Transient"], primaryRaw, "QuestRedoChapterUI", 2,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "QuestRedoChapterUICategory.Expac", loadTable("QuestRedoChapterUICategory"), ["Expac"], primaryRaw, "QuestRedoChapterUICategory", 0,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "QuestRedoChapterUITab.Text", loadTable("QuestRedoChapterUITab"), ["Text"], primaryRaw, "QuestRedoChapterUITab", 0,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        ProbeByRow(tally, "RelicNoteCategory.Text", loadTable("RelicNoteCategory"), ["Text"], primaryRaw, "RelicNoteCategory", 0,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveCodexText(en, out var zh) ? zh : null);
        return tally;
    }

    private static Tally EvaluateMap(
        MapLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "PlaceName.Name", loadTable("PlaceName"), ["Name"], primaryRaw, "PlaceName", 0,
            (_, en) => lookup.TryResolvePlaceNameByEnglish(en, out var zh) ? zh : null,
            (id, _) => lookup.TryResolvePlaceNameById(id, out var zh) ? zh : null);
        ProbeByRow(tally, "Weather.Name", loadTable("Weather"), ["Name"], primaryRaw, "Weather", 0,
            (_, en) => lookup.TryResolveWeatherByEnglish(en, out var zh) ? zh : null,
            (id, _) => lookup.TryResolveWeatherById(id, out var zh) ? zh : null);
        ProbeByRow(tally, "Town.Name", loadTable("Town"), ["Name"], primaryRaw, "Town", 0,
            (_, en) => lookup.TryResolveLabelByEnglish(en, includeTooltipCategories: true, out var zh, out bool _) ? zh : null,
            (id, _) => lookup.TryResolveTownById(id, out var zh) ? zh : null);
        ProbeByRow(tally, "GatheringPointName.Singular", loadTable("GatheringPointName"), ["Singular"], primaryRaw, "GatheringPointName", 0,
            (_, en) => lookup.TryResolveGatheringPointByEnglish(en, out var zh) ? zh : null,
            (id, _) => lookup.TryResolveGatheringPointById(id, out var zh) ? zh : null);
        ProbeByRow(tally, "ExVersion.Name", loadTable("ExVersion"), ["Name"], primaryRaw, "ExVersion", 0,
            (_, en) => lookup.TryResolveExVersionByEnglish(en, out var zh) ? zh : null,
            (id, _) => lookup.TryResolveExVersionById(id, out var zh) ? zh : null);
        return tally;
    }

    private static Tally EvaluateMinionsAndPets(
        CollectibleLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "Companion.Singular", loadTable("Companion"), ["Singular"], primaryRaw, "Companion", 0,
            (_, en) => lookup.TryResolveCompanionByEnglish(en, out var zh) ? zh : null,
            (id, _) => lookup.TryResolveCompanionById(id, out var zh, out string? _) ? zh : null);
        ProbeByRow(tally, "Pet.Name", loadTable("Pet"), ["Name"], primaryRaw, "Pet", 0,
            (_, en) => lookup.TryResolveMinionTextByEnglish(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveMinionTextByEnglish(en, out var zh) ? zh : null);
        return tally;
    }

    private static Tally EvaluateCollectibleNames(
        CollectibleLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "Mount.Singular", loadTable("Mount"), ["Singular"], primaryRaw, "Mount", 0,
            (_, en) => lookup.TryResolveMountByEnglish(en, out var zh) ? zh : null,
            (id, _) => lookup.TryResolveMountById(id, out var zh, out string? _) ? zh : null);
        ProbeByRow(tally, "Ornament.Singular", loadTable("Ornament"), ["Singular"], primaryRaw, "Ornament", 0,
            (_, en) => lookup.TryResolveOrnamentByEnglish(en, out var zh) ? zh : null,
            (id, _) => lookup.TryResolveOrnamentById(id, out var zh, out string? _) ? zh : null);
        ProbeByRow(tally, "Title.Masculine", loadTable("Title"), ["Masculine"], primaryRaw, "Title", 0,
            (_, en) => lookup.TryResolveTitleByEnglish(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveTitleByEnglish(en, out var zh) ? zh : null);
        return tally;
    }

    private static Tally EvaluateMenus(
        MenuLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "MainCommand.Name", loadTable("MainCommand"), ["Name"], primaryRaw, "MainCommand", 0,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null);
        ProbeByRow(tally, "MainCommandCategory.Name", loadTable("MainCommandCategory"), ["Name"], primaryRaw, "MainCommandCategory", 0,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null);
        // ConfigKey slot 1 is display Text (slot 0 is internal ASCII Label — PR #390 fix).
        ProbeByRow(tally, "ConfigKey.Text", loadTable("ConfigKey"), ["Text"], primaryRaw, "ConfigKey", 1,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null);
        ProbeByRow(tally, "LogFilter.Name", loadTable("LogFilter"), ["Name"], primaryRaw, "LogFilter", 0,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null);
        ProbeByRow(tally, "LogKind.Format", loadTable("LogKind"), ["Format"], primaryRaw, "LogKind", 0,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null,
            skipPredicate: static en => MenuLookup.ContainsRuntimeMacroText(en));
        ProbeByRow(tally, "Addon.Text", loadTable("Addon"), ["Text"], primaryRaw, "Addon", 0,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveMenuLabel(en, out var zh) ? zh : null,
            skipPredicate: static en => MenuLookup.ContainsRuntimeMacroText(en) || Dynamic.IsRuntimeLabel(en));
        return tally;
    }

    private static Tally EvaluateDuties(
        DutyLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "ContentFinderCondition.Name", loadTable("ContentFinderCondition"), ["Name"], primaryRaw, "ContentFinderCondition", 1,
            (_, en) => lookup.TryResolveDutyNameByEnglish(en, out var zh, out _) ? zh : null,
            (id, _) => lookup.TryResolveDutyNameById(id, out var zh) ? zh : null);
        ProbeByRow(tally, "ContentRoulette.Name", loadTable("ContentRoulette"), ["Name"], primaryRaw, "ContentRoulette", 0,
            (_, en) => lookup.TryResolveRouletteNameByEnglish(en, out var zh, out _) ? zh : null,
            (id, _) => lookup.TryResolveRouletteNameById(id, out var zh) ? zh : null);
        ProbeByRow(tally, "DeepDungeon.Name", loadTable("DeepDungeon"), ["Name"], primaryRaw, "DeepDungeon", 0,
            (_, en) => lookup.TryResolveDeepDungeonNameByEnglish(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveDeepDungeonNameByEnglish(en, out var zh) ? zh : null);
        return tally;
    }

    private static Tally EvaluateDutyDescriptions(
        DutyLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "ContentFinderConditionTransient.Description", loadTable("ContentFinderConditionTransient"), ["Description"], primaryRaw, "ContentFinderConditionTransient", 0,
            (_, en) => lookup.TryResolveDutyDescriptionByEnglish(en, out var zh) ? zh : null,
            (id, _) => lookup.TryResolveDutyDescriptionById(id, out var zh) ? zh : null);
        ProbeByRow(tally, "ContentRoulette.Description", loadTable("ContentRoulette"), ["Description"], primaryRaw, "ContentRoulette", 3,
            (_, en) => lookup.TryResolveRouletteDescriptionByEnglish(en, out var zh) ? zh : null,
            (id, _) => lookup.TryResolveRouletteDescriptionById(id, out var zh) ? zh : null);
        ProbeByRow(tally, "ContentsNote.Description", loadTable("ContentsNote"), ["Description"], primaryRaw, "ContentsNote", 1,
            (_, en) => lookup.TryResolveContentsNoteDescriptionByEnglish(en, out var zh) ? zh : null,
            (_, en) => lookup.TryResolveContentsNoteDescriptionByEnglish(en, out var zh) ? zh : null);
        return tally;
    }

    private static Tally EvaluateChatLog(
        ChatLogLookup lookup,
        Func<string, EnCsvTable?> loadTable,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw)
    {
        var tally = new Tally();
        ProbeByRow(tally, "LogMessage.Text", loadTable("LogMessage"), ["Text"], primaryRaw, "LogMessage", 0,
            (_, en) => lookup.TryResolveStaticEnglish(en, out var zh) ? zh : null,
            (id, en) => lookup.TryResolveLogMessage(id, en, out var zh) ? zh : null,
            skipPredicate: static en => ChatLogLookup.ContainsRawMacroSyntax(en) || en.Contains("UNKNOWN", StringComparison.Ordinal));
        return tally;
    }

    private static void ProbeByRow(
        Tally tally,
        string sourceKey,
        EnCsvTable? table,
        string[] candidateColumns,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>> primaryRaw,
        string rawSheetName,
        int rawSlot,
        Func<uint, string, string?> resolveByText,
        Func<uint, string, string?> resolveById,
        Func<string, bool>? skipPredicate = null,
        Func<uint, string, string?>? resolveShowEnglish = null)
    {
        if (table is null)
            return;

        var rawRows = primaryRaw.GetValueOrDefault(rawSheetName);
        if (!tally.BySource.TryGetValue(sourceKey, out var sourceTally))
        {
            sourceTally = new SourceTally();
            tally.BySource[sourceKey] = sourceTally;
        }

        foreach (var id in table.RowIds)
        {
            var en = table.GetValueOrFirst(id, candidateColumns);
            if (!Dynamic.HasLetter(en))
                continue;

            if (skipPredicate is not null && skipPredicate(en))
            {
                tally.Skipped++;
                continue;
            }

            var hasChinese = rawRows is not null
                             && rawRows.TryGetValue(id, out var cells)
                             && rawSlot < cells.Length
                             && cells[rawSlot].Length > 0;

            tally.Total++;
            sourceTally.Total++;

            if (!hasChinese)
            {
                tally.NoChinese++;
                sourceTally.NoChinese++;
                continue;
            }

            var byText = resolveByText(id, en);
            var byId = resolveById(id, en);

            if (!string.IsNullOrWhiteSpace(byId))
                tally.ResolvedById++;

            if (resolveShowEnglish is not null && !string.IsNullOrWhiteSpace(resolveShowEnglish(id, en)))
                tally.ResolvedShowEnglish++;

            if (!string.IsNullOrWhiteSpace(byText))
            {
                tally.Resolved++;
                sourceTally.Resolved++;
            }
            else
            {
                tally.Unresolved++;
                sourceTally.Unresolved++;
                if (tally.Misses.Count < 200)
                    tally.Misses.Add(new Miss(sourceKey, sourceKey, Outcome.Unresolved, "in-game", en));
            }
        }
    }

    private static void MapLegacy(
        Dictionary<TranslationSurface, Tally> results,
        Dictionary<string, Tally> legacy,
        TranslationSurface surface,
        string legacyKey)
    {
        results[surface] = legacy.TryGetValue(legacyKey, out var tally) ? tally : new Tally();
    }

    internal static Tally CreateEmptyOrFromSubtitles(INativeRawSheetReader primaryRaw)
    {
        var tally = new Tally();
        foreach (var sheet in new[] { "MovieSubtitle", "MovieSubtitle500", "MovieSubtitleVoyage" })
        {
            var rows = primaryRaw.ReadSheetStrings(sheet);
            if (rows is null)
                continue;

            var st = new SourceTally();
            foreach (var cells in rows.Values)
            {
                var anyNonWhitespace = false;
                var hasHan = false;
                for (var c = 0; c < cells.Length; c++)
                {
                    var decoded = NativePageEvaluator.DecodePlainText(cells[c]);
                    if (string.IsNullOrWhiteSpace(decoded))
                        continue;

                    anyNonWhitespace = true;
                    if (NativePageEvaluator.ContainsHan(decoded))
                    {
                        hasHan = true;
                        break;
                    }
                }

                if (!anyNonWhitespace)
                    continue;

                tally.Total++;
                st.Total++;
                if (hasHan)
                {
                    tally.Resolved++;
                    tally.ResolvedById++;
                    st.Resolved++;
                }
                else
                {
                    tally.NoChinese++;
                    st.NoChinese++;
                }
            }

            if (st.Total > 0)
                tally.BySource[$"{sheet}.Text"] = st;
        }

        return tally;
    }

    internal static Tally EvaluateStoreInteractables(Dictionary<string, Tally> legacy, Tally? mapTally = null)
    {
        var tally = new Tally();
        if (legacy.TryGetValue("Nameplates", out var np))
        {
            AddSource(tally, np.BySource, "EObjName.Singular");
            AddSource(tally, np.BySource, "Treasure.Unknown0");
        }

        if (mapTally is not null)
            AddSource(tally, mapTally.BySource, "GatheringPointName.Singular");

        return tally;

        static void AddSource(Tally target, Dictionary<string, SourceTally> sources, string key)
        {
            if (!sources.TryGetValue(key, out var src))
                return;

            target.Total += src.Total;
            target.NoChinese += src.NoChinese;
            target.Resolved += src.Resolved;
            target.ResolvedById += src.Resolved;
            target.Unresolved += src.Unresolved;
            target.Exact += src.Exact;
            target.ExactTotal += src.ExactTotal;
            target.ExactById += src.ExactById;
            target.ExactByIdTotal += src.ExactByIdTotal;
            target.BySource[key] = src;
        }
    }

    private static Dictionary<string, Dictionary<uint, byte[][]>> ReadRawMap(
        INativeRawSheetReader reader,
        IEnumerable<string> sheetNames)
    {
        var map = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal);
        foreach (var sheet in sheetNames)
        {
            var rows = reader.ReadSheetStrings(sheet);
            if (rows is not null && rows.Count > 0)
                map[sheet] = rows;
        }

        return map;
    }

    private EnCsvTable? TryLoadTable(string sheet)
    {
        if (_tables.TryGetValue(sheet, out var cached))
            return cached;

        var path = Path.Combine(_enDirectory, sheet + ".csv");
        if (!File.Exists(path))
            return null;

        try
        {
            var table = EnCsvTable.Load(path);
            _tables[sheet] = table;
            return table;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private List<(uint Id, string Value)> LoadColumn(string sheet, params string[] columns)
        => TryLoadTable(sheet)?.ReadColumn(columns) ?? [];

    private List<(uint Id, uint ActionId, string Name)> LoadLinkedActions(string sheet)
    {
        var table = TryLoadTable(sheet);
        if (table is null)
            return [];

        var list = new List<(uint Id, uint ActionId, string Name)>();
        foreach (var id in table.RowIds)
        {
            var name = table.GetValue(id, "Name");
            if (string.IsNullOrWhiteSpace(name))
                continue;

            var rawAction = table.GetValue(id, "Action");
            _ = uint.TryParse(rawAction, out var actionId);
            list.Add((id, actionId, name));
        }

        return list;
    }

    private List<(uint Id, string Col1, string Col2)> LoadTwoColumns(string sheet, string col1, string col2)
        => TryLoadTable(sheet)?.ReadTwoColumns(col1, col2) ?? [];

    private List<(uint Id, string Col1, string Col2, string Col3)> LoadThreeColumns(
        string sheet,
        string col1,
        string col2,
        string col3)
        => TryLoadTable(sheet)?.ReadThreeColumns(col1, col2, col3) ?? [];

    private List<(uint Id, string Name, string Category, string Description, string DutyType)> LoadRoulettes()
    {
        var table = TryLoadTable("ContentRoulette");
        if (table is null)
            return [];

        var list = new List<(uint Id, string Name, string Category, string Description, string DutyType)>();
        foreach (var id in table.RowIds)
        {
            var name = table.GetValue(id, "Name");
            var category = table.GetValue(id, "Category");
            var desc = table.GetValue(id, "Description");
            var dutyType = table.GetValue(id, "DutyType");
            if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(desc))
                list.Add((id, name, category, desc, dutyType));
        }

        return list;
    }
}
