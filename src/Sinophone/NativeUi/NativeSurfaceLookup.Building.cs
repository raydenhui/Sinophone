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
        ChineseConversion conversion,
        SurfaceLookupSections sections = SurfaceLookupSections.All)
    {
        var snapshot = SurfaceLookupExtraction.ReadAllSync(dataManager, sections);
        return BuildFromSnapshot(snapshot, primaryRaw, fallbackRaw, primaryVariant, conversion);
    }

    /// <summary>
    /// Builds a <see cref="NativeSurfaceLookup"/> purely from a pre-extracted managed snapshot and
    /// raw ixion SqPack sources. Performs zero <see cref="IDataManager"/>, Lumina row, or RSV reads,
    /// loads raw sheets per enabled section, and releases each section's raw buffers as soon as its
    /// domain builder completes.
    /// </summary>
    internal static NativeSurfaceLookup BuildFromSnapshot(
        SurfaceLookupSnapshot snapshot,
        NativeRawPageSource? primaryRaw,
        NativeRawPageSource? fallbackRaw,
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        CancellationToken cancellationToken = default)
    {
        var sections = snapshot.Sections;
        if (sections == SurfaceLookupSections.None)
            return EmptyLookup();

        var needActions = (sections & SurfaceLookupSections.Actions) != 0;
        var needStatuses = (sections & SurfaceLookupSections.Statuses) != 0;
        var needMaps = (sections & SurfaceLookupSections.Maps) != 0;
        var needItemDesc = (sections & SurfaceLookupSections.ItemDescriptions) != 0;
        var needShopItems = (sections & SurfaceLookupSections.ShopItems) != 0;
        var needShopText = (sections & SurfaceLookupSections.ShopText) != 0;
        var needQuests = (sections & SurfaceLookupSections.Quests) != 0;
        var needDuties = (sections & SurfaceLookupSections.Duties) != 0;
        var needCollectibles = (sections & SurfaceLookupSections.Collectibles) != 0;
        var needCodex = (sections & SurfaceLookupSections.Codex) != 0;
        var needMenuAddon = (sections & SurfaceLookupSections.MenuAddon) != 0;
        var needMenus = (sections & SurfaceLookupSections.Menus) != 0;
        var needChatLog = (sections & SurfaceLookupSections.ChatLog) != 0;

        Dictionary<string, Dictionary<uint, byte[][]>>? LoadSheets(string[] sheetNames, string? skipSheet = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ReadRawSheets(primaryRaw, sheetNames, cancellationToken, skipSheet);
        }

        Dictionary<string, Dictionary<uint, byte[][]>>? LoadFallbackSheets(string[] sheetNames, string? skipSheet = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ReadRawSheets(fallbackRaw, sheetNames, cancellationToken, skipSheet);
        }

        Dictionary<uint, byte[][]>? sharedPrimaryMainCommand = null;
        Dictionary<uint, byte[][]>? sharedFallbackMainCommand = null;
        if (needActions && needMenus)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sharedPrimaryMainCommand = primaryRaw?.ReadSheetStrings("MainCommand", cancellationToken);
            sharedFallbackMainCommand = fallbackRaw?.ReadSheetStrings("MainCommand", cancellationToken);
        }

        void AttachShared(
            ref Dictionary<string, Dictionary<uint, byte[][]>>? map,
            string sheetName,
            Dictionary<uint, byte[][]>? sharedRows)
        {
            if (sharedRows is null || sharedRows.Count == 0)
                return;

            map ??= new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal);
            map[sheetName] = sharedRows;
        }

        var fallbackConversion = TextLanguageHelpers.FallbackConversionFor(primaryVariant);

        ActionTableBuildResult? actionsResult = null;
        if (needActions)
        {
            var skipMainCommand = needMenus ? "MainCommand" : null;
            var p = LoadSheets(SurfaceLookupSectionMap.ActionRawSheets, skipMainCommand);
            var f = LoadFallbackSheets(SurfaceLookupSectionMap.ActionRawSheets, skipMainCommand);
            if (needMenus)
            {
                AttachShared(ref p, "MainCommand", sharedPrimaryMainCommand);
                AttachShared(ref f, "MainCommand", sharedFallbackMainCommand);
            }

            var ctx = new RawBuildContext(p, f, fallbackConversion, conversion);
            var actionExtras = new NativeSurfaceExtraSheets(
                PlayerActionIds: snapshot.PlayerActionIds,
                BuddyActions: snapshot.BuddyActions,
                CraftActions: snapshot.CraftActions,
                ExtraCommands: snapshot.ExtraCommands,
                CompanyActions: snapshot.CompanyActions,
                BgcArmyActions: snapshot.BgcArmyActions,
                Performs: snapshot.Performs,
                ActionComboRoutes: snapshot.ActionComboRoutes,
                PvPSelectTraits: snapshot.PvPSelectTraits,
                MkdTraits: snapshot.MkdTraits,
                AozActionToActionId: snapshot.AozActionToActionId,
                AozActionDescriptions: snapshot.AozActionDescriptions,
                ActionDescriptions: snapshot.ActionDescriptions);
            actionsResult = BuildActionTables(
                ctx,
                snapshot.EnglishActions ?? [],
                snapshot.EnglishTraits ?? [],
                snapshot.EnglishCommands ?? [],
                snapshot.LinkedGeneralActions,
                snapshot.LinkedPetActions,
                actionExtras);
        }

        StatusTableBuildResult? statusesResult = null;
        if (needStatuses)
        {
            var p = LoadSheets(SurfaceLookupSectionMap.StatusRawSheets);
            var f = LoadFallbackSheets(SurfaceLookupSectionMap.StatusRawSheets);
            var ctx = new RawBuildContext(p, f, fallbackConversion, conversion);
            statusesResult = BuildStatusTables(
                ctx,
                englishStatuses: [],
                new NativeSurfaceExtraSheets(StatusDetails: snapshot.StatusDetails));
        }

        Dictionary<uint, byte[][]>? sharedPrimaryItem = null;
        Dictionary<uint, byte[][]>? sharedFallbackItem = null;
        if (needItemDesc && needShopItems)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sharedPrimaryItem = primaryRaw?.ReadSheetStrings("Item", cancellationToken);
            sharedFallbackItem = fallbackRaw?.ReadSheetStrings("Item", cancellationToken);
        }

        Dictionary<uint, DescSource> itemDescById = [];
        Dictionary<uint, DescSource> eventItemDescById = [];
        if (needItemDesc)
        {
            var p = LoadSheets(needShopItems ? ["EventItemHelp"] : SurfaceLookupSectionMap.ItemDescRawSheets);
            var f = LoadFallbackSheets(needShopItems ? ["EventItemHelp"] : SurfaceLookupSectionMap.ItemDescRawSheets);
            if (needShopItems)
            {
                AttachShared(ref p, "Item", sharedPrimaryItem);
                AttachShared(ref f, "Item", sharedFallbackItem);
            }

            var ctx = new RawBuildContext(p, f, fallbackConversion, conversion);
            (itemDescById, eventItemDescById) = BuildItemDescriptions(ctx);
        }

        var mapLookup = MapLookup.Empty;
        if (needMaps)
        {
            var p = LoadSheets(SurfaceLookupSectionMap.MapRawSheets);
            var f = LoadFallbackSheets(SurfaceLookupSectionMap.MapRawSheets);
            mapLookup = MapLookup.Build(
                primaryVariant,
                conversion,
                p,
                f,
                snapshot.Places,
                snapshot.Aetherytes,
                snapshot.HousingAethernets,
                snapshot.Weathers,
                snapshot.FishingSpots,
                snapshot.GatheringPoints,
                snapshot.Towns,
                snapshot.ExVersions);
        }

        var shopLookup = ShopLookup.Empty;
        if (needShopItems || needShopText)
        {
            Dictionary<string, Dictionary<uint, byte[][]>>? p = null;
            Dictionary<string, Dictionary<uint, byte[][]>>? f = null;
            if (needShopItems)
            {
                p = LoadSheets(needItemDesc ? ["EventItem"] : SurfaceLookupSectionMap.ShopItemRawSheets);
                f = LoadFallbackSheets(needItemDesc ? ["EventItem"] : SurfaceLookupSectionMap.ShopItemRawSheets);
                if (needItemDesc)
                {
                    AttachShared(ref p, "Item", sharedPrimaryItem);
                    AttachShared(ref f, "Item", sharedFallbackItem);
                }
            }

            if (needShopText)
            {
                var shopTextPrimary = LoadSheets(SurfaceLookupSectionMap.ShopTextRawSheets);
                var shopTextFallback = LoadFallbackSheets(SurfaceLookupSectionMap.ShopTextRawSheets);
                if (shopTextPrimary is not null)
                {
                    p ??= new Dictionary<string, Dictionary<uint, byte[][]>>(shopTextPrimary.Count, StringComparer.Ordinal);
                    foreach (var (k, v) in shopTextPrimary)
                        p[k] = v;
                }

                if (shopTextFallback is not null)
                {
                    f ??= new Dictionary<string, Dictionary<uint, byte[][]>>(shopTextFallback.Count, StringComparer.Ordinal);
                    foreach (var (k, v) in shopTextFallback)
                        f[k] = v;
                }
            }

            shopLookup = ShopLookup.Build(
                primaryVariant,
                conversion,
                p,
                f,
                needShopItems ? snapshot.ShopItems : null,
                needShopItems ? snapshot.ShopEventItems : null,
                needShopText ? snapshot.ShopSheets : null);
        }

        sharedPrimaryItem = null;
        sharedFallbackItem = null;

        var questLookup = QuestLookup.Empty;
        if (needQuests)
        {
            var p = LoadSheets(SurfaceLookupSectionMap.QuestRawSheets);
            var f = LoadFallbackSheets(SurfaceLookupSectionMap.QuestRawSheets);
            Func<bool>? isPrimaryDisposed = primaryRaw is null ? null : () => primaryRaw.IsDisposed;
            Func<bool>? isFallbackDisposed = fallbackRaw is null ? null : () => fallbackRaw.IsDisposed;
            questLookup = QuestLookup.Build(
                primaryVariant,
                conversion,
                snapshot.QuestRows,
                snapshot.LeveRows,
                snapshot.JournalCategories,
                snapshot.JournalGenres,
                snapshot.JournalSections,
                p,
                f,
                primaryRaw is not null ? primaryRaw.ReadSheetStrings : null,
                fallbackRaw is not null ? fallbackRaw.ReadSheetStrings : null,
                snapshot.ReadClientFile,
                snapshot.ClientLanguageSuffix,
                QuestLookup.DefaultMaxCachedQuestScripts,
                isPrimaryDisposed,
                isFallbackDisposed,
                snapshot.InstanceContentTextData,
                snapshot.MassivePcContentTextData,
                snapshot.PublicContentTextData,
                snapshot.WksMissionText);
        }

        var dutyLookup = DutyLookup.Empty;
        if (needDuties)
        {
            var p = LoadSheets(SurfaceLookupSectionMap.DutyRawSheets);
            var f = LoadFallbackSheets(SurfaceLookupSectionMap.DutyRawSheets);
            dutyLookup = DutyLookup.Build(
                primaryVariant,
                conversion,
                p,
                f,
                snapshot.DutyConditions,
                snapshot.DutyConditionDescs,
                snapshot.DutyRoulettes,
                snapshot.DutyContentsNotes,
                snapshot.DutyContentTypes,
                snapshot.DutyContentUICategories,
                snapshot.DutyDeepDungeons);
        }

        var collectibleLookup = CollectibleLookup.Empty;
        if (needCollectibles)
        {
            var p = LoadSheets(SurfaceLookupSectionMap.CollectibleRawSheets);
            var f = LoadFallbackSheets(SurfaceLookupSectionMap.CollectibleRawSheets);
            collectibleLookup = CollectibleLookup.Build(
                primaryVariant,
                conversion,
                p,
                f,
                snapshot.Companions,
                snapshot.CompanionTransients,
                snapshot.CompanionMoves,
                snapshot.Pets,
                snapshot.MinionRaces,
                snapshot.MinionSkillTypes,
                snapshot.Mounts,
                snapshot.MountTransients,
                snapshot.Ornaments,
                snapshot.OrnamentTransients,
                snapshot.Titles,
                snapshot.Races,
                snapshot.Tribes,
                snapshot.GuardianDeities,
                snapshot.OnlineStatuses);
        }

        var codexLookup = CodexLookup.Empty;
        if (needCodex)
        {
            var p = LoadSheets(SurfaceLookupSectionMap.CodexRawSheets);
            var f = LoadFallbackSheets(SurfaceLookupSectionMap.CodexRawSheets);
            codexLookup = CodexLookup.Build(
                primaryVariant,
                conversion,
                p,
                f,
                snapshot.CodexAkatsukiText,
                snapshot.CodexMycNames,
                snapshot.CodexMycDescs,
                snapshot.CodexVvdNames,
                snapshot.CodexVvdDescs,
                snapshot.CodexVvdSeries,
                snapshot.CodexVvdRouteLabels,
                snapshot.CodexMkdNames,
                snapshot.CodexMkdDescs,
                snapshot.CodexWeeklyBingoText,
                snapshot.CodexQuestRedoChapterNames,
                snapshot.CodexQuestRedoChapterParts,
                snapshot.CodexQuestRedoTransients,
                snapshot.CodexQuestRedoCategories,
                snapshot.CodexQuestRedoTabs,
                snapshot.CodexRelicNoteCategories);
        }

        var menuLookup = MenuLookup.Empty;
        if (needMenuAddon || needMenus)
        {
            Dictionary<string, Dictionary<uint, byte[][]>>? p = null;
            Dictionary<string, Dictionary<uint, byte[][]>>? f = null;
            if (needMenuAddon)
            {
                p = LoadSheets(SurfaceLookupSectionMap.MenuAddonRawSheets);
                f = LoadFallbackSheets(SurfaceLookupSectionMap.MenuAddonRawSheets);
            }

            if (needMenus)
            {
                var menuPrimary = LoadSheets(needActions ? ["MainCommandCategory", "ConfigKey", "ClassJob", "BaseParam", "BeastTribe", "LogFilter", "LogKind"] : SurfaceLookupSectionMap.MenuDomainRawSheets);
                var menuFallback = LoadFallbackSheets(needActions ? ["MainCommandCategory", "ConfigKey", "ClassJob", "BaseParam", "BeastTribe", "LogFilter", "LogKind"] : SurfaceLookupSectionMap.MenuDomainRawSheets);
                if (needActions)
                {
                    AttachShared(ref menuPrimary, "MainCommand", sharedPrimaryMainCommand);
                    AttachShared(ref menuFallback, "MainCommand", sharedFallbackMainCommand);
                }

                if (menuPrimary is not null)
                {
                    p ??= new Dictionary<string, Dictionary<uint, byte[][]>>(menuPrimary.Count, StringComparer.Ordinal);
                    foreach (var (k, v) in menuPrimary)
                        p[k] = v;
                }

                if (menuFallback is not null)
                {
                    f ??= new Dictionary<string, Dictionary<uint, byte[][]>>(menuFallback.Count, StringComparer.Ordinal);
                    foreach (var (k, v) in menuFallback)
                        f[k] = v;
                }
            }

            menuLookup = MenuLookup.Build(
                primaryVariant,
                conversion,
                p,
                f,
                needMenuAddon ? snapshot.MenuAddons : null,
                needMenus ? snapshot.EnglishCommands : null,
                needMenus ? snapshot.MenuMainCommandCategories : null,
                needMenus ? snapshot.MenuConfigKeys : null,
                needMenus ? snapshot.MenuClassJobs : null,
                needMenus ? snapshot.MenuBaseParams : null,
                needMenus ? snapshot.MenuBeastTribes : null,
                needMenus ? snapshot.MenuLogFilters : null,
                needMenus ? snapshot.MenuLogKinds : null);
        }

        sharedPrimaryMainCommand = null;
        sharedFallbackMainCommand = null;

        var chatLogLookup = ChatLogLookup.Empty;
        if (needChatLog)
        {
            var p = LoadSheets(SurfaceLookupSectionMap.ChatLogRawSheets);
            var f = LoadFallbackSheets(SurfaceLookupSectionMap.ChatLogRawSheets);
            chatLogLookup = ChatLogLookup.Build(
                primaryVariant,
                conversion,
                p,
                f,
                snapshot.ChatLogMessages);
        }

        var actions = actionsResult;
        var statuses = statusesResult;
        return new NativeSurfaceLookup(
            actions?.ActionById ?? EmptyUintMap,
            EmptyUintMap,
            actions?.TraitById ?? EmptyUintMap,
            actions?.MainCommandById ?? EmptyUintMap,
            EmptyUintMap,
            actions?.ActionNameByText ?? new Dictionary<string, string>(StringComparer.Ordinal),
            statuses?.StatusByName ?? EmptyStatusMap,
            EmptyIgnoreCaseMap,
            actions?.GeneralActionById,
            generalActionDescById: null,
            actions?.PetActionById,
            petActionDescById: null,
            actions?.ExtraNamesByKind,
            actions?.DescSourcesByKind,
            statuses?.StatusByChineseName,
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
            statuses?.StatusCandidatesByEnglish,
            statuses?.StatusCandidatesByChinese,
            actions?.ActionDescByEnglish);
    }

    private static readonly IReadOnlyDictionary<string, StatusLookupEntry> EmptyStatusMap =
        new Dictionary<string, StatusLookupEntry>(StringComparer.OrdinalIgnoreCase);

    private static NativeSurfaceLookup EmptyLookup()
        => new(
            EmptyUintMap,
            EmptyUintMap,
            EmptyUintMap,
            EmptyUintMap,
            EmptyUintMap,
            new Dictionary<string, string>(StringComparer.Ordinal),
            EmptyStatusMap,
            EmptyIgnoreCaseMap);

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
        NativeSurfaceExtraSheets? extras = null,
        SurfaceLookupSections sections = SurfaceLookupSections.All)
    {
        var ctx = new RawBuildContext(
            extras?.PrimaryRawSheets,
            extras?.FallbackRawSheets,
            TextLanguageHelpers.FallbackConversionFor(primaryVariant),
            conversion);

        var actions = (sections & SurfaceLookupSections.Actions) != 0
            ? BuildActionTables(
                ctx,
                englishActions,
                englishTraits,
                englishCommands,
                linkedGeneralActions,
                linkedPetActions,
                extras)
            : (ActionTableBuildResult?)null;
        var statuses = (sections & SurfaceLookupSections.Statuses) != 0
            ? BuildStatusTables(ctx, englishStatuses, extras)
            : (StatusTableBuildResult?)null;
        var mapLookup = (sections & SurfaceLookupSections.Maps) != 0
            ? BuildPlaceTables(ctx, primaryVariant, englishPlaces, extras)
            : MapLookup.Empty;
        var (itemDescById, eventItemDescById) = (sections & SurfaceLookupSections.ItemDescriptions) != 0
            ? BuildItemDescriptions(ctx)
            : (new Dictionary<uint, DescSource>(), new Dictionary<uint, DescSource>());

        var hasRaw = ctx.PrimaryRaw is not null || ctx.FallbackRaw is not null;
        var questLookup = (sections & SurfaceLookupSections.Quests) != 0
            ? extras?.QuestLookup
              ?? (hasRaw ? QuestLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : QuestLookup.Empty)
            : QuestLookup.Empty;
        var dutyLookup = (sections & SurfaceLookupSections.Duties) != 0
            ? extras?.DutyLookup
              ?? (hasRaw ? DutyLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : DutyLookup.Empty)
            : DutyLookup.Empty;
        var shopLookup = (sections & (SurfaceLookupSections.ShopItems | SurfaceLookupSections.ShopText)) != 0
            ? extras?.ShopLookup
              ?? (hasRaw ? ShopLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : ShopLookup.Empty)
            : ShopLookup.Empty;
        var collectibleLookup = (sections & SurfaceLookupSections.Collectibles) != 0
            ? extras?.CollectibleLookup
              ?? (hasRaw ? CollectibleLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : CollectibleLookup.Empty)
            : CollectibleLookup.Empty;
        var codexLookup = (sections & SurfaceLookupSections.Codex) != 0
            ? extras?.CodexLookup
              ?? (hasRaw ? CodexLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : CodexLookup.Empty)
            : CodexLookup.Empty;
        var menuLookup = (sections & (SurfaceLookupSections.MenuAddon | SurfaceLookupSections.Menus)) != 0
            ? extras?.MenuLookup
              ?? (hasRaw ? MenuLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : MenuLookup.Empty)
            : MenuLookup.Empty;
        var chatLogLookup = (sections & SurfaceLookupSections.ChatLog) != 0
            ? extras?.ChatLogLookup
              ?? (hasRaw ? ChatLogLookup.Build(primaryVariant, conversion, primaryRawSheets: ctx.PrimaryRaw, fallbackRawSheets: ctx.FallbackRaw) : ChatLogLookup.Empty)
            : ChatLogLookup.Empty;

        return new NativeSurfaceLookup(
            actions?.ActionById ?? EmptyUintMap,
            EmptyUintMap,
            actions?.TraitById ?? EmptyUintMap,
            actions?.MainCommandById ?? EmptyUintMap,
            EmptyUintMap,
            actions?.ActionNameByText ?? new Dictionary<string, string>(StringComparer.Ordinal),
            statuses?.StatusByName ?? EmptyStatusMap,
            EmptyIgnoreCaseMap,
            actions?.GeneralActionById,
            generalActionDescById: null,
            actions?.PetActionById,
            petActionDescById: null,
            actions?.ExtraNamesByKind,
            actions?.DescSourcesByKind,
            statuses?.StatusByChineseName,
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
            statuses?.StatusCandidatesByEnglish,
            statuses?.StatusCandidatesByChinese,
            actions?.ActionDescByEnglish);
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
        Dictionary<uint, string> TraitById,
        Dictionary<uint, string> MainCommandById,
        Dictionary<string, string> ActionNameByText,
        Dictionary<uint, string> GeneralActionById,
        Dictionary<uint, string> PetActionById,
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
        var actionDescSources = new Dictionary<uint, DescSource>();
        var actionNameByText = new Dictionary<string, string>(StringComparer.Ordinal);
        var playerActionIds = extras?.PlayerActionIds;
        var deferredMonsterActionNames = new List<(string Key, string Chinese)>();

        void AddActionName(string? english, string chinese)
        {
            var key = WrappedTextNormalizer.NormalizeKey(english);
            if (key.Length > 0)
                actionNameByText.TryAdd(key, chinese);
        }

        foreach (var (id, en) in englishActions)
        {
            var cn = ctx.ResolveRawName("Action", id, 0);
            if (cn is not null)
            {
                actionById[id] = cn;
                var key = WrappedTextNormalizer.NormalizeKey(en);
                if (key.Length > 0)
                {
                    if (playerActionIds is null || playerActionIds.Contains(id))
                        actionNameByText.TryAdd(key, cn);
                    else
                        deferredMonsterActionNames.Add((key, cn));
                }
            }

            var rawDesc = ctx.ResolveRawDesc("ActionTransient", id, 0);
            if (rawDesc != default)
                actionDescSources[id] = rawDesc;
        }

        Dictionary<uint, DescSource>? aozDescByAozId = null;
        if (extras?.AozActionToActionId is { } aozMap)
        {
            aozDescByAozId = new Dictionary<uint, DescSource>(aozMap.Count);
            foreach (var (aozId, actionId) in aozMap)
            {
                var aozDesc = ctx.ResolveRawDesc("AozActionTransient", aozId, 1);
                if (aozDesc == default)
                    continue;

                aozDescByAozId[aozId] = aozDesc;
                actionDescSources.TryAdd(actionId, aozDesc);
            }
        }

        // Index static (non-conditional) action descriptions by normalized English text so fixed
        // spellbook panels like AOZNotebook can translate selected descriptions on PreDraw.
        // Reuses already-decoded ActionTransient / AozActionTransient bytes instead of reading twice.
        var actionDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexActionDescriptionsByEnglish(
            IReadOnlyList<(uint Id, string Description)>? rows,
            string sheetName,
            int colIndex,
            Dictionary<uint, DescSource>? cachedSources)
        {
            if (rows is null || rows.Count == 0)
                return;

            foreach (var (id, enDesc) in rows)
            {
                var key = WrappedTextNormalizer.NormalizeKey(enDesc);
                if (key.Length == 0 || actionDescByEnglish.ContainsKey(key))
                    continue;

                ReadOnlySpan<byte> converted;
                if (cachedSources is not null && cachedSources.TryGetValue(id, out var cached))
                {
                    if (cached.PreEncodedNullTerminatedUtf8 is not { Length: > 1 } preEncoded)
                        continue;

                    converted = preEncoded.AsSpan(0, preEncoded.Length - 1);
                }
                else
                {
                    if (!RawLookupHelpers.TryReadRawCellBytes(ctx.PrimaryRaw, ctx.FallbackRaw, sheetName, id, colIndex, ctx.FallbackConversion, ctx.Conversion, out var readBytes))
                        continue;

                    if (SeStringCompact.HasDynamicMacro(readBytes))
                        continue;

                    converted = readBytes;
                }

                var plain = RawLookupHelpers.DecodeSimplePlainText(converted).Trim();
                if (RawLookupHelpers.IsReservedOrEmpty(plain) || NativeTextScript.IsProbablyUntranslated(plain.AsSpan()))
                    continue;

                actionDescByEnglish.TryAdd(key, plain);
            }
        }

        IndexActionDescriptionsByEnglish(extras?.AozActionDescriptions, "AozActionTransient", 1, aozDescByAozId);
        IndexActionDescriptionsByEnglish(extras?.ActionDescriptions, "ActionTransient", 0, actionDescSources);

        var descSourcesByKind = new Dictionary<DetailKind, Dictionary<uint, DescSource>>
        {
            [DetailKind.Action] = actionDescSources,
        };
        var extraNamesByKind = new Dictionary<DetailKind, Dictionary<uint, string>>();

        void PopulateLinkedActionKind(
            DetailKind kind,
            string sheetName,
            IReadOnlyList<(uint Id, uint ActionId, string Name)>? rows,
            Dictionary<uint, string> namesById)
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
                        AddActionName(en, cn);
                    }

                    var rawDesc = ctx.ResolveRawDesc(sheetName, id, 1);
                    if (rawDesc != default)
                        sources[id] = rawDesc;
                    else if (actionId != 0 && actionDescSources.TryGetValue(actionId, out var linkedDesc))
                        sources[id] = linkedDesc;
                }
            }

            descSourcesByKind[kind] = sources;
        }

        var generalActionById = new Dictionary<uint, string>();
        PopulateLinkedActionKind(DetailKind.GeneralAction, "GeneralAction", linkedGeneralActions, generalActionById);

        var petActionById = new Dictionary<uint, string>();
        PopulateLinkedActionKind(DetailKind.PetOrder, "PetAction", linkedPetActions, petActionById);

        var traitById = new Dictionary<uint, string>(englishTraits.Count);
        var traitDescSources = new Dictionary<uint, DescSource>();
        foreach (var (id, en) in englishTraits)
        {
            var cn = ctx.ResolveRawName("Trait", id, 0);
            if (cn is not null)
            {
                traitById[id] = cn;
                AddActionName(en, cn);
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
                    AddActionName(en, cn);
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
                    AddActionName(en, cn);
                }

                var rawDesc = ctx.ResolveRawDesc("PerformTransient", id, 0);
                if (rawDesc != default)
                    descs[id] = rawDesc;
            }

            extraNamesByKind[DetailKind.Perform] = names;
            descSourcesByKind[DetailKind.Perform] = descs;
        }

        // Monster/NPC actions fill any remaining text keys only after all player/UI sheets have registered.
        foreach (var (key, cn) in deferredMonsterActionNames)
            actionNameByText.TryAdd(key, cn);

        // MainCommand names resolve only via DetailKind.MainCommand; keeping them out of ActionNameByText
        // prevents window titles such as "Actions & Traits" from being translated on the Actions surface.
        var mainCommandById = new Dictionary<uint, string>(englishCommands.Count);
        var mainCommandDescSources = new Dictionary<uint, DescSource>();
        foreach (var (id, _) in englishCommands)
        {
            var cn = ctx.ResolveRawName("MainCommand", id, 0);
            if (cn is not null)
                mainCommandById[id] = cn;

            var desc = ctx.ResolveRawDesc("MainCommand", id, 1);
            if (desc != default)
                mainCommandDescSources[id] = desc;
        }
        descSourcesByKind[DetailKind.MainCommand] = mainCommandDescSources;

        return new ActionTableBuildResult(
            actionById,
            traitById,
            mainCommandById,
            actionNameByText,
            generalActionById,
            petActionById,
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

    private static MapLookup BuildPlaceTables(
        RawBuildContext ctx,
        ChineseVariant primaryVariant,
        IReadOnlyList<(uint Id, string Sheet, string Name)> englishPlaces,
        NativeSurfaceExtraSheets? extras)
    {
        if (extras?.MapLookup is { } provided)
            return provided;

        if (ctx.PrimaryRaw is not null || ctx.FallbackRaw is not null)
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

            return MapLookup.Build(
                primaryVariant,
                ctx.Conversion,
                primaryRawSheets: ctx.PrimaryRaw,
                fallbackRawSheets: ctx.FallbackRaw,
                englishPlaces: placeRows,
                englishAetherytes: aetheryteRows,
                englishTowns: townRows);
        }

        if (englishPlaces.Count == 0)
            return MapLookup.Empty;

        var placeNameByText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, sheet, en) in englishPlaces)
        {
            var cn = ctx.ResolveRawName(sheet, id, 0);
            if (cn is not null)
                placeNameByText.TryAdd(en.Trim(), cn);
        }

        return MapLookup.FromPlaceNamesOnly(placeNameByText);
    }

    private static (Dictionary<uint, DescSource> ItemDescById, Dictionary<uint, DescSource> EventItemDescById) BuildItemDescriptions(
        RawBuildContext ctx)
        => (ctx.BuildDynamicDescriptions("Item", 2), ctx.BuildDynamicDescriptions("EventItemHelp", 0));

    internal static Dictionary<string, Dictionary<uint, byte[][]>>? ReadRawActionSheets(NativeRawPageSource? source)
        => ReadRawSheets(source, RawActionSheetNames, CancellationToken.None);

    internal static Dictionary<string, Dictionary<uint, byte[][]>>? ReadRawSheets(
        NativeRawPageSource? source,
        IReadOnlyList<string> sheetNames,
        CancellationToken cancellationToken,
        string? skipSheet = null)
    {
        if (source is null || sheetNames.Count == 0)
            return null;

        var map = new Dictionary<string, Dictionary<uint, byte[][]>>(sheetNames.Count, StringComparer.Ordinal);
        for (var i = 0; i < sheetNames.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sheetName = sheetNames[i];
            if (skipSheet is not null && string.Equals(sheetName, skipSheet, StringComparison.Ordinal))
                continue;

            var rows = source.ReadSheetStrings(sheetName, cancellationToken);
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
