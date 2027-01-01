using Dalamud.Game.Gui;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.NativeUi;

public sealed partial class NativeSurfaceLookup
{
    /// <summary>All EXD sheets preloaded from the raw ixion archive for Compatible Native lookups.</summary>
    internal static readonly string[] RawActionSheetNames =
    [
        "Action",
        "ActionTransient",
        "Trait",
        "TraitTransient",
        "MainCommand",
        "Status",
        "PlaceName",
        "Aetheryte",
        "HousingAethernet",
        "Weather",
        "GatheringPointName",
        "Town",
        "ExVersion",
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
        "Item",
        "EventItem",
        "EventItemHelp",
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
        "Quest",
        "Leve",
        "JournalCategory",
        "JournalGenre",
        "JournalSection",
        "ContentFinderCondition",
        "ContentFinderConditionTransient",
        "ContentRoulette",
        "ContentType",
        "ContentUICategory",
        "ContentsNote",
        "DeepDungeon",
        "InstanceContentTextData",
        "MassivePcContentTextData",
        "PublicContentTextData",
        "WKSMissionText",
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
        "Addon",
        "MainCommandCategory",
        "ConfigKey",
        "ClassJob",
        "BaseParam",
        "BeastTribe",
        "LogMessage",
        "LogFilter",
        "LogKind",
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

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static NativeSurfaceLookup BuildFromDataManager(
        IDataManager dataManager,
        NativeRawPageSource? primaryRaw,
        NativeRawPageSource? fallbackRaw,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
    {
        var actions = dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>();
        var englishActions = new List<(uint Id, string Name)>(actions?.Count ?? 0);
        var playerActionIds = new HashSet<uint>();
        if (actions is not null)
        {
            foreach (var row in actions)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    englishActions.Add((row.RowId, name));

                if (row.IsPlayerAction || row.IsPvP)
                    playerActionIds.Add(row.RowId);
            }
        }

        var englishTraits = ExcelSheetReader.ReadSingleCol<Trait>(dataManager, static r => r.Name.ExtractText());
        var englishCommands = ExcelSheetReader.ReadSingleCol<MainCommand>(dataManager, static r => r.Name.ExtractText());

        var generalActions = dataManager.GetExcelSheet<GeneralAction>();
        var linkedGeneralActions = new List<(uint Id, uint ActionId, string Name)>(generalActions?.Count ?? 0);
        if (generalActions is not null)
        {
            foreach (var row in generalActions)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    linkedGeneralActions.Add((row.RowId, row.Action.RowId, name));
            }
        }

        var petActions = dataManager.GetExcelSheet<PetAction>();
        var linkedPetActions = new List<(uint Id, uint ActionId, string Name)>(petActions?.Count ?? 0);
        if (petActions is not null)
        {
            foreach (var row in petActions)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    linkedPetActions.Add((row.RowId, row.Action.RowId, name));
            }
        }

        var buddyActions = ExcelSheetReader.ReadSingleCol<BuddyAction>(dataManager, static r => r.Name.ExtractText());
        var craftActions = ExcelSheetReader.ReadSingleCol<CraftAction>(dataManager, static r => r.Name.ExtractText());
        var extraCommands = ExcelSheetReader.ReadSingleCol<ExtraCommand>(dataManager, static r => r.Name.ExtractText());
        var companyActions = ExcelSheetReader.ReadSingleCol<CompanyAction>(dataManager, static r => r.Name.ExtractText());
        var bgcArmyActions = ExcelSheetReader.ReadSingleCol<BgcArmyAction>(dataManager, static r => r.Name.ExtractText());
        var actionComboRoutes = ExcelSheetReader.ReadSingleCol<ActionComboRoute>(dataManager, static r => r.Name.ExtractText());
        var pvpSelectTraits = ExcelSheetReader.ReadSingleCol<PvPSelectTrait>(dataManager, static r => r.Effect.ExtractText());
        var mkdTraits = ExcelSheetReader.ReadSingleCol<MKDTrait>(dataManager, static r => r.Name.ExtractText());

        var performSheet = dataManager.GetExcelSheet<Perform>();
        var performs = new List<(uint Id, string Name, string InternalName)>(performSheet?.Count ?? 0);
        if (performSheet is not null)
        {
            foreach (var row in performSheet)
            {
                var name = row.Instrument.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    performs.Add((row.RowId, name, row.Name.ExtractText()));
            }
        }

        var aozActionSheet = dataManager.GetExcelSheet<AozAction>();
        var aozActionToActionId = new Dictionary<uint, uint>();
        if (aozActionSheet is not null)
        {
            foreach (var row in aozActionSheet)
            {
                if (row.Action.RowId != 0)
                    aozActionToActionId[row.RowId] = row.Action.RowId;
            }
        }

        var aozActionDescriptions = ExcelSheetReader.ReadSingleCol<AozActionTransient>(
            dataManager,
            static r => r.Description.ExtractText());
        var actionDescriptions = ExcelSheetReader.ReadSingleCol<ActionTransient>(
            dataManager,
            static r => r.Description.ExtractText());

        var statusSheet = dataManager.GetExcelSheet<Status>();
        var englishStatusDetails = new List<(uint Id, string Name, string Description)>(statusSheet?.Count ?? 0);
        if (statusSheet is not null)
        {
            foreach (var row in statusSheet)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    englishStatusDetails.Add((row.RowId, name, row.Description.ExtractText()));
            }
        }

        // Read PlaceName and Aetheryte once and share them with MapLookup to avoid duplicate sheet scans.
        var preReadPlaces = ExcelSheetReader.ReadTwoCol<PlaceName>(
            dataManager,
            static r => (r.Name.ExtractText(), r.NameNoArticle.ExtractText()));

        var aetheryteSheet = dataManager.GetExcelSheet<Aetheryte>();
        var preReadAetherytes = new List<(uint Id, uint PlaceNameId, uint AethernetNameId, string Singular, string Plural)>(aetheryteSheet?.Count ?? 0);
        var englishPlaces = new List<(uint Id, string Sheet, string Name)>(preReadPlaces.Count + (aetheryteSheet?.Count ?? 0));
        foreach (var (id, name, noArticle) in preReadPlaces)
        {
            if (!string.IsNullOrWhiteSpace(name))
                englishPlaces.Add((id, "PlaceName", name));

            if (!string.IsNullOrWhiteSpace(noArticle)
                && !string.Equals(noArticle, name, StringComparison.Ordinal))
            {
                englishPlaces.Add((id, "PlaceName", noArticle));
            }
        }

        if (aetheryteSheet is not null)
        {
            foreach (var row in aetheryteSheet)
            {
                var singular = row.Singular.ExtractText();
                var plural = row.Plural.ExtractText();
                var placeId = row.PlaceName.RowId;
                var aethernetId = row.AethernetName.RowId;
                if (!string.IsNullOrWhiteSpace(singular))
                    englishPlaces.Add((row.RowId, "Aetheryte", singular));

                if (!string.IsNullOrWhiteSpace(singular)
                    || !string.IsNullOrWhiteSpace(plural)
                    || placeId != 0
                    || aethernetId != 0)
                {
                    preReadAetherytes.Add((row.RowId, placeId, aethernetId, singular, plural));
                }
            }
        }

        var primaryRawSheets = ReadRawActionSheets(primaryRaw);
        var fallbackRawSheets = ReadRawActionSheets(fallbackRaw);
        var questLookup = QuestLookup.BuildFromDataManager(
            dataManager,
            primaryRaw,
            fallbackRaw,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var dutyLookup = DutyLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var mapLookup = MapLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion,
            preReadPlaces,
            preReadAetherytes);
        var shopLookup = ShopLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var collectibleLookup = CollectibleLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var codexLookup = CodexLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var menuLookup = MenuLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion,
            englishCommands);
        var chatLogLookup = ChatLogLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);

        var extras = new NativeSurfaceExtraSheets(
            PlayerActionIds: playerActionIds,
            BuddyActions: buddyActions,
            CraftActions: craftActions,
            ExtraCommands: extraCommands,
            CompanyActions: companyActions,
            BgcArmyActions: bgcArmyActions,
            Performs: performs,
            ActionComboRoutes: actionComboRoutes,
            PvPSelectTraits: pvpSelectTraits,
            MkdTraits: mkdTraits,
            AozActionToActionId: aozActionToActionId,
            PrimaryRawSheets: primaryRawSheets,
            FallbackRawSheets: fallbackRawSheets,
            QuestLookup: questLookup,
            DutyLookup: dutyLookup,
            MapLookup: mapLookup,
            ShopLookup: shopLookup,
            CollectibleLookup: collectibleLookup,
            CodexLookup: codexLookup,
            MenuLookup: menuLookup,
            ChatLogLookup: chatLogLookup,
            StatusDetails: englishStatusDetails,
            AozActionDescriptions: aozActionDescriptions,
            ActionDescriptions: actionDescriptions);

        return Build(
            primaryVariant,
            conversion,
            englishActions,
            englishTraits,
            englishCommands,
            englishStatuses: [],
            englishPlaces,
            linkedGeneralActions,
            linkedPetActions,
            extras);
    }

    public static NativeSurfaceLookup Build(
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyList<(uint Id, string Name)> englishActions,
        IReadOnlyList<(uint Id, string Name)> englishTraits,
        IReadOnlyList<(uint Id, string Name)> englishCommands,
        IReadOnlyList<(uint Id, string Name)> englishStatuses,
        IReadOnlyList<(uint Id, string Sheet, string Name)> englishPlaces,
        IReadOnlyList<(uint Id, uint ActionId, string Name)>? linkedGeneralActions = null,
        IReadOnlyList<(uint Id, uint ActionId, string Name)>? linkedPetActions = null,
        NativeSurfaceExtraSheets? extras = null)
    {
        var ctx = new RawBuildContext(
            extras?.PrimaryRawSheets,
            extras?.FallbackRawSheets,
            TextLanguageHelpers.FallbackConversionFor(primaryVariant),
            conversion);

        var actions = BuildActionTables(
            ctx,
            englishActions,
            englishTraits,
            englishCommands,
            linkedGeneralActions,
            linkedPetActions,
            extras);
        var statuses = BuildStatusTables(ctx, englishStatuses, extras);
        var (placeNameByText, mapLookup) = BuildPlaceTables(ctx, primaryVariant, englishPlaces, extras);
        var (itemDescById, eventItemDescById) = BuildItemDescriptions(ctx);

        var hasRaw = ctx.PrimaryRaw is not null || ctx.FallbackRaw is not null;
        var questLookup = extras?.QuestLookup
            ?? (hasRaw ? QuestLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : QuestLookup.Empty);
        var dutyLookup = extras?.DutyLookup
            ?? (hasRaw ? DutyLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : DutyLookup.Empty);
        var shopLookup = extras?.ShopLookup
            ?? (hasRaw ? ShopLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : ShopLookup.Empty);
        var collectibleLookup = extras?.CollectibleLookup
            ?? (hasRaw ? CollectibleLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : CollectibleLookup.Empty);
        var codexLookup = extras?.CodexLookup
            ?? (hasRaw ? CodexLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : CodexLookup.Empty);
        var menuLookup = extras?.MenuLookup
            ?? (hasRaw ? MenuLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : MenuLookup.Empty);
        var chatLogLookup = extras?.ChatLogLookup
            ?? (hasRaw ? ChatLogLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : ChatLogLookup.Empty);

        return new NativeSurfaceLookup(
            actions.ActionById,
            actions.ActionDescById,
            actions.TraitById,
            actions.MainCommandById,
            actions.MainCommandDescById,
            actions.ActionNameByText,
            statuses.StatusByName,
            placeNameByText,
            actions.GeneralActionById,
            actions.GeneralActionDescById,
            actions.PetActionById,
            actions.PetActionDescById,
            actions.ExtraNamesByKind,
            actions.DescSourcesByKind,
            statuses.StatusByChineseName,
            itemDescById,
            eventItemDescById,
            questLookup,
            dutyLookup,
            mapLookup,
            shopLookup,
            collectibleLookup,
            codexLookup,
            menuLookup,
            chatLogLookup,
            statuses.StatusCandidatesByEnglish,
            statuses.StatusCandidatesByChinese,
            actions.ActionDescByEnglish);
    }

    private readonly struct RawBuildContext(
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRaw,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRaw,
        ChineseConversion fallbackConversion,
        ChineseConversion conversion)
    {
        public readonly IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? PrimaryRaw = primaryRaw;
        public readonly IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? FallbackRaw = fallbackRaw;
        public readonly ChineseConversion FallbackConversion = fallbackConversion;
        public readonly ChineseConversion Conversion = conversion;

        public string? ResolveRawName(string sheet, uint rowId, int colIndex)
        {
            if (RawLookupHelpers.TryReadRawCellBytes(PrimaryRaw, FallbackRaw, sheet, rowId, colIndex, FallbackConversion, Conversion, out var converted))
            {
                var plain = RawLookupHelpers.DecodeSimplePlainText(converted).Trim();
                if (!RawLookupHelpers.IsReservedOrEmpty(plain) && !NativeTextScript.IsProbablyUntranslated(plain.AsSpan()))
                    return plain;
            }

            return null;
        }

        public DescSource ResolveRawDesc(string sheet, uint rowId, int colIndex)
        {
            if (!RawLookupHelpers.TryReadRawCellBytes(PrimaryRaw, FallbackRaw, sheet, rowId, colIndex, FallbackConversion, Conversion, out var converted))
                return default;

            // Check conditional macros before ExtractText() because pure top-level <switch>/<if>
            // SeStrings extract to empty plain text.
            if (SeStringCompact.HasIfOrSwitchMacro(converted))
            {
                var macroString = new ReadOnlySeString(converted).ToMacroString();
                return RawLookupHelpers.IsReservedOrEmpty(macroString)
                    ? default
                    : new DescSource(macroString, null);
            }

            if (RawLookupHelpers.IsReservedOrEmpty(RawLookupHelpers.DecodeSimplePlainText(converted)))
                return default;

            if (SeStringCompact.HasDynamicMacro(converted))
                return default;

            var nullTerminated = new byte[converted.Length + 1];
            Buffer.BlockCopy(converted, 0, nullTerminated, 0, converted.Length);
            return new DescSource(null, nullTerminated);
        }

        public Dictionary<uint, DescSource> BuildDynamicDescriptions(string sheet, int colIndex)
        {
            var result = new Dictionary<uint, DescSource>();
            foreach (var rowId in RawLookupHelpers.EnumerateRowIds(PrimaryRaw, FallbackRaw, sheet, skipZero: false))
            {
                var desc = ResolveRawDesc(sheet, rowId, colIndex);
                if (desc != default)
                    result[rowId] = desc;
            }

            return result;
        }
    }

    private readonly record struct ActionTableBuildResult(
        Dictionary<uint, string> ActionById,
        Dictionary<uint, string> ActionDescById,
        Dictionary<uint, string> TraitById,
        Dictionary<uint, string> MainCommandById,
        Dictionary<uint, string> MainCommandDescById,
        Dictionary<string, string> ActionNameByText,
        Dictionary<uint, string> GeneralActionById,
        Dictionary<uint, string> GeneralActionDescById,
        Dictionary<uint, string> PetActionById,
        Dictionary<uint, string> PetActionDescById,
        Dictionary<DetailKind, Dictionary<uint, string>> ExtraNamesByKind,
        Dictionary<DetailKind, Dictionary<uint, DescSource>> DescSourcesByKind,
        Dictionary<string, string> ActionDescByEnglish);

    private readonly record struct StatusTableBuildResult(
        Dictionary<string, StatusLookupEntry> StatusByName,
        Dictionary<string, StatusLookupEntry> StatusByChineseName,
        IReadOnlyDictionary<string, StatusCandidate[]>? StatusCandidatesByEnglish,
        IReadOnlyDictionary<string, StatusCandidate[]>? StatusCandidatesByChinese);

    private static ActionTableBuildResult BuildActionTables(
        RawBuildContext ctx,
        IReadOnlyList<(uint Id, string Name)> englishActions,
        IReadOnlyList<(uint Id, string Name)> englishTraits,
        IReadOnlyList<(uint Id, string Name)> englishCommands,
        IReadOnlyList<(uint Id, uint ActionId, string Name)>? linkedGeneralActions,
        IReadOnlyList<(uint Id, uint ActionId, string Name)>? linkedPetActions,
        NativeSurfaceExtraSheets? extras)
    {
        var actionById = new Dictionary<uint, string>(englishActions.Count);
        var actionDescById = new Dictionary<uint, string>();
        var actionDescSources = new Dictionary<uint, DescSource>();
        var actionNameByText = new Dictionary<string, string>(StringComparer.Ordinal);
        var playerActionIds = extras?.PlayerActionIds;
        var deferredMonsterActionNames = new List<(string English, string Chinese)>();

        foreach (var (id, en) in englishActions)
        {
            var cn = ctx.ResolveRawName("Action", id, 0);
            if (cn is not null)
            {
                actionById[id] = cn;
                var trimmed = en.Trim();
                if (playerActionIds is null || playerActionIds.Contains(id))
                    actionNameByText.TryAdd(trimmed, cn);
                else
                    deferredMonsterActionNames.Add((trimmed, cn));
            }

            var rawDesc = ctx.ResolveRawDesc("ActionTransient", id, 0);
            if (rawDesc != default)
            {
                actionDescSources[id] = rawDesc;
                if (rawDesc.LuminaTemplate is not null)
                    actionDescById[id] = rawDesc.LuminaTemplate;
            }
        }

        if (extras?.AozActionToActionId is { } aozMap)
        {
            foreach (var (aozId, actionId) in aozMap)
            {
                if (actionDescSources.ContainsKey(actionId))
                    continue;

                var aozDesc = ctx.ResolveRawDesc("AozActionTransient", aozId, 1);
                if (aozDesc != default)
                    actionDescSources[actionId] = aozDesc;
            }
        }

        // Index static (non-conditional) action descriptions by normalized English text so fixed
        // spellbook panels like AOZNotebook can translate selected descriptions on PreDraw.
        var actionDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexActionDescriptionsByEnglish(
            IReadOnlyList<(uint Id, string Description)>? rows,
            string sheetName,
            int colIndex)
        {
            if (rows is null || rows.Count == 0)
                return;

            foreach (var (id, enDesc) in rows)
            {
                var key = WrappedTextNormalizer.NormalizeKey(enDesc);
                if (key.Length == 0 || actionDescByEnglish.ContainsKey(key))
                    continue;

                if (!RawLookupHelpers.TryReadRawCellBytes(ctx.PrimaryRaw, ctx.FallbackRaw, sheetName, id, colIndex, ctx.FallbackConversion, ctx.Conversion, out var converted))
                    continue;

                if (SeStringCompact.HasDynamicMacro(converted))
                    continue;

                var plain = RawLookupHelpers.DecodeSimplePlainText(converted).Trim();
                if (RawLookupHelpers.IsReservedOrEmpty(plain) || NativeTextScript.IsProbablyUntranslated(plain.AsSpan()))
                    continue;

                actionDescByEnglish.TryAdd(key, plain);
            }
        }

        IndexActionDescriptionsByEnglish(extras?.AozActionDescriptions, "AozActionTransient", 1);
        IndexActionDescriptionsByEnglish(extras?.ActionDescriptions, "ActionTransient", 0);

        var descSourcesByKind = new Dictionary<DetailKind, Dictionary<uint, DescSource>>
        {
            [DetailKind.Action] = actionDescSources,
        };
        var extraNamesByKind = new Dictionary<DetailKind, Dictionary<uint, string>>();

        void PopulateLinkedActionKind(
            DetailKind kind,
            string sheetName,
            IReadOnlyList<(uint Id, uint ActionId, string Name)>? rows,
            Dictionary<uint, string> namesById,
            Dictionary<uint, string> descsById)
        {
            var sources = new Dictionary<uint, DescSource>();
            if (rows is not null)
            {
                foreach (var (id, actionId, en) in rows)
                {
                    var cn = ctx.ResolveRawName(sheetName, id, 0)
                             ?? (actionId != 0 && actionById.TryGetValue(actionId, out var linkedCn) ? linkedCn : null);
                    if (cn is not null)
                    {
                        namesById[id] = cn;
                        actionNameByText.TryAdd(en.Trim(), cn);
                    }

                    var rawDesc = ctx.ResolveRawDesc(sheetName, id, 1);
                    if (rawDesc != default)
                    {
                        sources[id] = rawDesc;
                    }
                    else if (actionId != 0 && actionDescSources.TryGetValue(actionId, out var linkedDesc))
                    {
                        sources[id] = linkedDesc;
                        if (linkedDesc.LuminaTemplate is not null)
                            descsById[id] = linkedDesc.LuminaTemplate;
                    }
                }
            }

            descSourcesByKind[kind] = sources;
        }

        var generalActionById = new Dictionary<uint, string>();
        var generalActionDescById = new Dictionary<uint, string>();
        PopulateLinkedActionKind(DetailKind.GeneralAction, "GeneralAction", linkedGeneralActions, generalActionById, generalActionDescById);

        var petActionById = new Dictionary<uint, string>();
        var petActionDescById = new Dictionary<uint, string>();
        PopulateLinkedActionKind(DetailKind.PetOrder, "PetAction", linkedPetActions, petActionById, petActionDescById);

        var traitById = new Dictionary<uint, string>(englishTraits.Count);
        var traitDescSources = new Dictionary<uint, DescSource>();
        foreach (var (id, en) in englishTraits)
        {
            var cn = ctx.ResolveRawName("Trait", id, 0);
            if (cn is not null)
            {
                traitById[id] = cn;
                actionNameByText.TryAdd(en.Trim(), cn);
            }

            var rawDesc = ctx.ResolveRawDesc("TraitTransient", id, 0);
            if (rawDesc != default)
                traitDescSources[id] = rawDesc;
        }
        descSourcesByKind[DetailKind.Trait] = traitDescSources;

        void PopulateKind(
            DetailKind kind,
            IReadOnlyList<(uint Id, string Name)>? rows,
            string nameSheet,
            int nameCol,
            string? descSheet,
            int descCol)
        {
            if (rows is null || rows.Count == 0)
                return;

            var names = new Dictionary<uint, string>(rows.Count);
            var descs = new Dictionary<uint, DescSource>();
            foreach (var (id, en) in rows)
            {
                var cn = ctx.ResolveRawName(nameSheet, id, nameCol);
                if (cn is not null)
                {
                    names[id] = cn;
                    actionNameByText.TryAdd(en.Trim(), cn);
                }

                if (descSheet is not null && descCol >= 0)
                {
                    var rawDesc = ctx.ResolveRawDesc(descSheet, id, descCol);
                    if (rawDesc != default)
                        descs[id] = rawDesc;
                }
            }

            extraNamesByKind[kind] = names;
            descSourcesByKind[kind] = descs;
        }

        PopulateKind(DetailKind.BuddyAction, extras?.BuddyActions, "BuddyAction", 0, "BuddyAction", 1);
        PopulateKind(DetailKind.CraftingAction, extras?.CraftActions, "CraftAction", 0, "CraftAction", 1);
        PopulateKind(DetailKind.ExtraCommand, extras?.ExtraCommands, "ExtraCommand", 0, "ExtraCommand", 1);
        PopulateKind(DetailKind.CompanyAction, extras?.CompanyActions, "CompanyAction", 0, "CompanyAction", 1);
        PopulateKind(DetailKind.BgcArmyAction, extras?.BgcArmyActions, "BgcArmyAction", 0, "BgcArmyActionTransient", 0);
        PopulateKind(DetailKind.ActionComboRoute, extras?.ActionComboRoutes, "ActionComboRoute", 0, "ActionComboRouteTransient", 0);
        PopulateKind(DetailKind.PvPSelectTrait, extras?.PvPSelectTraits, "PvPSelectTrait", 0, "PvPSelectTraitTransient", 0);
        PopulateKind(DetailKind.MKDTrait, extras?.MkdTraits, "MKDTrait", 0, "MKDTrait", 1);

        if (extras?.Performs is { Count: > 0 } performs)
        {
            var names = new Dictionary<uint, string>(performs.Count);
            var descs = new Dictionary<uint, DescSource>();
            foreach (var (id, en, internalName) in performs)
            {
                var col1 = ctx.ResolveRawName("Perform", id, 1);
                string? cn;
                if (col1 is not null && !string.Equals(col1, internalName, StringComparison.Ordinal))
                {
                    cn = col1;
                }
                else
                {
                    var col0 = ctx.ResolveRawName("Perform", id, 0);
                    cn = col0 is not null && !string.Equals(col0, internalName, StringComparison.Ordinal)
                        ? col0
                        : col1 ?? col0;
                }

                if (cn is not null)
                {
                    names[id] = cn;
                    actionNameByText.TryAdd(en.Trim(), cn);
                }

                var rawDesc = ctx.ResolveRawDesc("PerformTransient", id, 0);
                if (rawDesc != default)
                    descs[id] = rawDesc;
            }

            extraNamesByKind[DetailKind.Perform] = names;
            descSourcesByKind[DetailKind.Perform] = descs;
        }

        // Monster/NPC actions fill any remaining text keys only after all player/UI sheets have registered.
        foreach (var (en, cn) in deferredMonsterActionNames)
            actionNameByText.TryAdd(en, cn);

        // MainCommand names resolve only via DetailKind.MainCommand; keeping them out of ActionNameByText
        // prevents window titles such as "Actions & Traits" from being translated on the Actions surface.
        var mainCommandById = new Dictionary<uint, string>(englishCommands.Count);
        var mainCommandDescById = new Dictionary<uint, string>();
        var mainCommandDescSources = new Dictionary<uint, DescSource>();
        foreach (var (id, _) in englishCommands)
        {
            var cn = ctx.ResolveRawName("MainCommand", id, 0);
            if (cn is not null)
                mainCommandById[id] = cn;

            var desc = ctx.ResolveRawDesc("MainCommand", id, 1);
            if (desc != default)
            {
                mainCommandDescSources[id] = desc;
                if (desc.LuminaTemplate is not null)
                    mainCommandDescById[id] = desc.LuminaTemplate;
            }
        }
        descSourcesByKind[DetailKind.MainCommand] = mainCommandDescSources;

        return new ActionTableBuildResult(
            actionById,
            actionDescById,
            traitById,
            mainCommandById,
            mainCommandDescById,
            actionNameByText,
            generalActionById,
            generalActionDescById,
            petActionById,
            petActionDescById,
            extraNamesByKind,
            descSourcesByKind,
            actionDescByEnglish);
    }

    private static StatusTableBuildResult BuildStatusTables(
        RawBuildContext ctx,
        IReadOnlyList<(uint Id, string Name)> englishStatuses,
        NativeSurfaceExtraSheets? extras)
    {
        var statusByName = new Dictionary<string, StatusLookupEntry>(StringComparer.OrdinalIgnoreCase);
        var statusByChineseName = new Dictionary<string, StatusLookupEntry>(StringComparer.Ordinal);
        Dictionary<string, List<StatusCandidate>>? statusCandidateListsByEnglish = null;
        Dictionary<string, List<StatusCandidate>>? statusCandidateListsByChinese = null;
        Dictionary<uint, string>? englishStatusDescById = null;

        if (extras?.StatusDetails is { Count: > 0 } statusDetails)
        {
            statusCandidateListsByEnglish = new Dictionary<string, List<StatusCandidate>>(StringComparer.OrdinalIgnoreCase);
            statusCandidateListsByChinese = new Dictionary<string, List<StatusCandidate>>(StringComparer.Ordinal);
            englishStatusDescById = new Dictionary<uint, string>(statusDetails.Count);
            foreach (var (id, _, desc) in statusDetails)
                englishStatusDescById[id] = desc;
        }

        static void AddOrUpgradeStatusCandidate(
            Dictionary<string, List<StatusCandidate>> map,
            string key,
            StatusCandidate candidate)
        {
            if (!map.TryGetValue(key, out var list))
            {
                map[key] = [candidate];
                return;
            }

            for (var i = 0; i < list.Count; i++)
            {
                var existing = list[i];
                if (string.Equals(existing.ChineseName, candidate.ChineseName, StringComparison.Ordinal)
                    && string.Equals(existing.NormalizedEnglishDescription, candidate.NormalizedEnglishDescription, StringComparison.Ordinal))
                {
                    if (string.IsNullOrEmpty(existing.CleanDescription) && !string.IsNullOrEmpty(candidate.CleanDescription))
                        list[i] = candidate;
                    return;
                }
            }

            list.Add(candidate);
        }

        void IndexStatusRow(uint id, string en, string enDesc)
        {
            var cnName = ctx.ResolveRawName("Status", id, 0);
            if (cnName is null)
                return;

            var cleanDesc = string.Empty;
            if (RawLookupHelpers.TryReadRawCellBytes(ctx.PrimaryRaw, ctx.FallbackRaw, "Status", id, 1, ctx.FallbackConversion, ctx.Conversion, out var descBytes)
                && !SeStringCompact.HasDynamicMacro(descBytes))
            {
                cleanDesc = RawLookupHelpers.DecodeSimplePlainText(descBytes).Trim();
            }

            var enTrimmed = en.Trim();
            var entry = new StatusLookupEntry(cnName, cleanDesc);
            if (!statusByName.TryGetValue(enTrimmed, out var existingEn)
                || (string.IsNullOrEmpty(existingEn.CleanDescription) && !string.IsNullOrEmpty(cleanDesc)))
            {
                statusByName[enTrimmed] = entry;
            }

            if (!statusByChineseName.TryGetValue(cnName, out var existingCn)
                || (string.IsNullOrEmpty(existingCn.CleanDescription) && !string.IsNullOrEmpty(cleanDesc)))
            {
                statusByChineseName[cnName] = entry;
            }

            if (statusCandidateListsByEnglish is not null && statusCandidateListsByChinese is not null)
            {
                var candidate = new StatusCandidate(
                    cnName,
                    cleanDesc,
                    WrappedTextNormalizer.NormalizeKey(enDesc),
                    WrappedTextNormalizer.NormalizeKey(cleanDesc));
                AddOrUpgradeStatusCandidate(statusCandidateListsByEnglish, enTrimmed, candidate);
                AddOrUpgradeStatusCandidate(statusCandidateListsByChinese, cnName, candidate);
            }
        }

        if (extras?.StatusDetails is { Count: > 0 } providedStatusDetails && englishStatuses.Count == 0)
        {
            foreach (var (id, en, enDesc) in providedStatusDetails)
                IndexStatusRow(id, en, enDesc);
        }
        else
        {
            foreach (var (id, en) in englishStatuses)
            {
                var enDesc = englishStatusDescById is not null
                    && englishStatusDescById.TryGetValue(id, out var foundDesc)
                    ? foundDesc
                    : string.Empty;
                IndexStatusRow(id, en, enDesc);
            }
        }

        // Index Chinese names after English keys so mixed-mode Status tooltips
        // (StatusNames = NativePage, StatusDescriptions = InGameText) resolve cleanly.
        foreach (var (cnName, entry) in statusByChineseName)
            statusByName.TryAdd(cnName, entry);

        IReadOnlyDictionary<string, StatusCandidate[]>? statusCandidatesByEnglish = null;
        IReadOnlyDictionary<string, StatusCandidate[]>? statusCandidatesByChinese = null;
        if (statusCandidateListsByEnglish is not null && statusCandidateListsByChinese is not null)
        {
            var byEn = new Dictionary<string, StatusCandidate[]>(statusCandidateListsByEnglish.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in statusCandidateListsByEnglish)
                byEn[k] = v.ToArray();
            statusCandidatesByEnglish = byEn;

            var byCn = new Dictionary<string, StatusCandidate[]>(statusCandidateListsByChinese.Count, StringComparer.Ordinal);
            foreach (var (k, v) in statusCandidateListsByChinese)
                byCn[k] = v.ToArray();
            statusCandidatesByChinese = byCn;
        }

        return new StatusTableBuildResult(statusByName, statusByChineseName, statusCandidatesByEnglish, statusCandidatesByChinese);
    }

    private static (Dictionary<string, string> PlaceNameByText, MapLookup MapLookup) BuildPlaceTables(
        RawBuildContext ctx,
        ChineseVariant primaryVariant,
        IReadOnlyList<(uint Id, string Sheet, string Name)> englishPlaces,
        NativeSurfaceExtraSheets? extras)
    {
        var placeNameByText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, sheet, en) in englishPlaces)
        {
            var cn = ctx.ResolveRawName(sheet, id, 0);
            if (cn is not null)
                placeNameByText.TryAdd(en.Trim(), cn);
        }

        var mapLookup = extras?.MapLookup;
        if (mapLookup is null && (ctx.PrimaryRaw is not null || ctx.FallbackRaw is not null))
        {
            var placeRows = new List<(uint Id, string Name, string NameNoArticle)>();
            var aetheryteRows = new List<(uint Id, uint PlaceNameId, uint AethernetNameId, string Singular, string Plural)>();
            var townRows = new List<(uint Id, string Name)>();
            foreach (var (id, sheet, en) in englishPlaces)
            {
                if (string.Equals(sheet, "PlaceName", StringComparison.Ordinal))
                    placeRows.Add((id, en, string.Empty));
                else if (string.Equals(sheet, "Aetheryte", StringComparison.Ordinal))
                    aetheryteRows.Add((id, 0, 0, en, string.Empty));
                else if (string.Equals(sheet, "Town", StringComparison.Ordinal))
                    townRows.Add((id, en));
            }

            mapLookup = MapLookup.Build(
                primaryVariant,
                ctx.Conversion,
                primaryRawSheets: ctx.PrimaryRaw,
                fallbackRawSheets: ctx.FallbackRaw,
                englishPlaces: placeRows,
                englishAetherytes: aetheryteRows,
                englishTowns: townRows);
        }

        if (mapLookup is not null)
        {
            foreach (var (en, cn) in mapLookup.PlaceNameByEnglish)
                placeNameByText.TryAdd(en, cn);
        }
        else
        {
            mapLookup = MapLookup.FromPlaceNamesOnly(placeNameByText);
        }

        return (placeNameByText, mapLookup);
    }

    private static (Dictionary<uint, DescSource> ItemDescById, Dictionary<uint, DescSource> EventItemDescById) BuildItemDescriptions(
        RawBuildContext ctx)
        => (ctx.BuildDynamicDescriptions("Item", 2), ctx.BuildDynamicDescriptions("EventItemHelp", 0));

    internal static Dictionary<string, Dictionary<uint, byte[][]>>? ReadRawActionSheets(NativeRawPageSource? source)
    {
        if (source is null)
            return null;

        var map = new Dictionary<string, Dictionary<uint, byte[][]>>(RawActionSheetNames.Length, StringComparer.Ordinal);
        foreach (var sheetName in RawActionSheetNames)
        {
            var rows = source.ReadSheetStrings(sheetName);
            if (rows is not null && rows.Count > 0)
                map[sheetName] = rows;
        }

        return map.Count > 0 ? map : null;
    }

    internal static bool TryReadRawCellBytes(
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRaw,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRaw,
        string sheet,
        uint rowId,
        int colIndex,
        ChineseConversion fallbackConversion,
        ChineseConversion outputConversion,
        out byte[] converted)
        => RawLookupHelpers.TryReadRawCellBytes(
            primaryRaw,
            fallbackRaw,
            sheet,
            rowId,
            colIndex,
            fallbackConversion,
            outputConversion,
            out converted);

    internal static byte[] ConvertRawBytes(byte[] bytes, ChineseConversion conversion)
        => RawLookupHelpers.ConvertRawBytes(bytes, conversion);
}
