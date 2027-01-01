using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using Sinophone.Data;

namespace Sinophone.NativeUi;

/// <summary>
/// One sliceable live Lumina sheet read used by <see cref="SurfaceLookupExtraction"/>.
/// </summary>
internal interface ISurfaceSheetSlice
{
    bool IsComplete { get; }

    /// <summary>
    /// Reads rows until the slice completes or the shared frame budget expires, returning the
    /// number of rows inspected during this call.
    /// </summary>
    int Advance(long startTimestamp, TimeSpan budget);
}

/// <summary>
/// Pure managed snapshot of live client sheet rows extracted on the game thread (zero Lumina
/// sheet or RSV references), safe to hand off to a background worker for
/// <see cref="NativeSurfaceLookup.BuildFromSnapshot"/>.
/// </summary>
internal sealed class SurfaceLookupSnapshot
{
    public SurfaceLookupSections Sections { get; init; }
    public string ClientLanguageSuffix { get; init; } = "en";
    public Func<string, byte[]?>? ReadClientFile { get; init; }

    // Shared across Actions and Menus (read once).
    public List<(uint Id, string Name)>? EnglishCommands { get; set; }

    // Actions
    public List<(uint Id, string Name)>? EnglishActions { get; set; }
    public HashSet<uint>? PlayerActionIds { get; set; }
    public List<(uint Id, string Name)>? EnglishTraits { get; set; }
    public List<(uint Id, uint ActionId, string Name)>? LinkedGeneralActions { get; set; }
    public List<(uint Id, uint ActionId, string Name)>? LinkedPetActions { get; set; }
    public List<(uint Id, string Name)>? BuddyActions { get; set; }
    public List<(uint Id, string Name)>? CraftActions { get; set; }
    public List<(uint Id, string Name)>? ExtraCommands { get; set; }
    public List<(uint Id, string Name)>? CompanyActions { get; set; }
    public List<(uint Id, string Name)>? BgcArmyActions { get; set; }
    public List<(uint Id, string Name, string InternalName)>? Performs { get; set; }
    public List<(uint Id, string Name)>? ActionComboRoutes { get; set; }
    public List<(uint Id, string Name)>? PvPSelectTraits { get; set; }
    public List<(uint Id, string Name)>? MkdTraits { get; set; }
    public Dictionary<uint, uint>? AozActionToActionId { get; set; }
    public List<(uint Id, string Description)>? AozActionDescriptions { get; set; }
    public List<(uint Id, string Description)>? ActionDescriptions { get; set; }

    // Statuses
    public List<(uint Id, string Name, string Description)>? StatusDetails { get; set; }

    // Maps
    public List<(uint Id, string Name, string NameNoArticle)>? Places { get; set; }
    public List<(uint Id, uint PlaceNameId, uint AethernetNameId, string Singular, string Plural)>? Aetherytes { get; set; }
    public List<(uint Id, uint PlaceNameId, string Name)>? HousingAethernets { get; set; }
    public List<(uint Id, string Name, string Description)>? Weathers { get; set; }
    public List<(uint Id, uint PlaceNameId, string Name)>? FishingSpots { get; set; }
    public List<(uint Id, string Singular, string Plural)>? GatheringPoints { get; set; }
    public List<(uint Id, string Name)>? Towns { get; set; }
    public List<(uint Id, string Name)>? ExVersions { get; set; }

    // ShopItems
    public List<(uint Id, string Name, string Singular)>? ShopItems { get; set; }
    public List<(uint Id, string Name)>? ShopEventItems { get; set; }

    // ShopText
    public Dictionary<string, IReadOnlyList<(uint Id, string Text)>>? ShopSheets { get; set; }

    // Quests
    public List<(uint Id, string Name, string ScriptId)>? QuestRows { get; set; }
    public List<(uint Id, string Name, string Description)>? LeveRows { get; set; }
    public List<(uint Id, string Name)>? JournalCategories { get; set; }
    public List<(uint Id, string Name)>? JournalGenres { get; set; }
    public List<(uint Id, string Name)>? JournalSections { get; set; }
    public List<(uint Id, string Text)>? InstanceContentTextData { get; set; }
    public List<(uint Id, string Text)>? MassivePcContentTextData { get; set; }
    public List<(uint Id, string Text)>? PublicContentTextData { get; set; }
    public List<(uint Id, string Text)>? WksMissionText { get; set; }

    // Duties
    public List<(uint Id, string Name, string NameShort)>? DutyConditions { get; set; }
    public List<(uint Id, string Description)>? DutyConditionDescs { get; set; }
    public List<(uint Id, string Name, string Category, string Description, string DutyType)>? DutyRoulettes { get; set; }
    public List<(uint Id, string Name, string Description)>? DutyContentsNotes { get; set; }
    public List<(uint Id, string Name)>? DutyContentTypes { get; set; }
    public List<(uint Id, string Name)>? DutyContentUICategories { get; set; }
    public List<(uint Id, string Name)>? DutyDeepDungeons { get; set; }

    // Collectibles
    public List<(uint Id, string Singular, string Plural)>? Companions { get; set; }
    public List<(uint Id, string Description, string DescriptionEnhanced, string Tooltip, string SpecialActionName, string SpecialActionDescription)>? CompanionTransients { get; set; }
    public List<(uint Id, string Name)>? CompanionMoves { get; set; }
    public List<(uint Id, string Name)>? Pets { get; set; }
    public List<(uint Id, string Name)>? MinionRaces { get; set; }
    public List<(uint Id, string Name)>? MinionSkillTypes { get; set; }
    public List<(uint Id, string Singular, string Plural)>? Mounts { get; set; }
    public List<(uint Id, string Description, string DescriptionEnhanced, string Tooltip)>? MountTransients { get; set; }
    public List<(uint Id, string Singular, string Plural)>? Ornaments { get; set; }
    public List<(uint Id, string Text)>? OrnamentTransients { get; set; }
    public List<(uint Id, string Masculine, string Feminine)>? Titles { get; set; }
    public List<(uint Id, string Masculine, string Feminine)>? Races { get; set; }
    public List<(uint Id, string Masculine, string Feminine)>? Tribes { get; set; }
    public List<(uint Id, string Name, string Description)>? GuardianDeities { get; set; }
    public List<(uint Id, string Name)>? OnlineStatuses { get; set; }

    // Codex
    public List<(uint Id, string Text)>? CodexAkatsukiText { get; set; }
    public List<(uint Id, string Text)>? CodexMycNames { get; set; }
    public List<(uint Id, string Text)>? CodexMycDescs { get; set; }
    public List<(uint Id, string Text)>? CodexVvdNames { get; set; }
    public List<(uint Id, string Text)>? CodexVvdDescs { get; set; }
    public List<(uint Id, string Text)>? CodexVvdSeries { get; set; }
    public List<(uint Id, string Text)>? CodexVvdRouteLabels { get; set; }
    public List<(uint Id, string Text)>? CodexMkdNames { get; set; }
    public List<(uint Id, string Text)>? CodexMkdDescs { get; set; }
    public List<(uint Id, string Text)>? CodexWeeklyBingoText { get; set; }
    public List<(uint Id, string Text)>? CodexQuestRedoChapterNames { get; set; }
    public List<(uint Id, string Text)>? CodexQuestRedoChapterParts { get; set; }
    public List<(uint Id, string Text)>? CodexQuestRedoTransients { get; set; }
    public List<(uint Id, string Text)>? CodexQuestRedoCategories { get; set; }
    public List<(uint Id, string Text)>? CodexQuestRedoTabs { get; set; }
    public List<(uint Id, string Text)>? CodexRelicNoteCategories { get; set; }

    // MenuAddon & Menus
    public List<(uint Id, string Text, bool HasRuntimeMacro)>? MenuAddons { get; set; }
    public List<(uint Id, string Name)>? MenuMainCommandCategories { get; set; }
    public List<(uint Id, string Text)>? MenuConfigKeys { get; set; }
    public List<(uint Id, string Name, string NameFemale)>? MenuClassJobs { get; set; }
    public List<(uint Id, string Name)>? MenuBaseParams { get; set; }
    public List<(uint Id, string Name, string Plural, string NameRelation)>? MenuBeastTribes { get; set; }
    public List<(uint Id, string Name)>? MenuLogFilters { get; set; }
    public List<(uint Id, string Format)>? MenuLogKinds { get; set; }

    // ChatLog
    public List<(uint Id, byte[] RawBytes)>? ChatLogMessages { get; set; }
}

/// <summary>
/// Pre-warms Lumina sheets off-thread (safe per IL verification of Dalamud 15.0.5 / Lumina 7.0),
/// then slices live row/RSV reads across frames on the game thread under the caller's remaining
/// frame budget so <c>Dalamud.Data.RsvResolver.Lookup</c> is never read off-thread.
/// </summary>
internal sealed class SurfaceLookupExtraction
{
    private const int BudgetCheckInterval = 16;

    private readonly SurfaceLookupSnapshot _snapshot;
    private readonly IReadOnlyList<ISurfaceSheetSlice> _slices;
    private int _sliceIndex;

    internal SurfaceLookupExtraction(SurfaceLookupSnapshot snapshot, IReadOnlyList<ISurfaceSheetSlice> slices)
    {
        _snapshot = snapshot;
        _slices = slices;
    }

    public bool IsComplete => _sliceIndex >= _slices.Count;

    public int RowCount { get; private set; }

    public void Extract(TimeSpan budget)
    {
        if (IsComplete || budget <= TimeSpan.Zero)
            return;

        var start = Stopwatch.GetTimestamp();
        while (_sliceIndex < _slices.Count)
        {
            var slice = _slices[_sliceIndex];
            RowCount += slice.Advance(start, budget);
            if (slice.IsComplete)
                _sliceIndex++;

            if (Stopwatch.GetElapsedTime(start) >= budget)
                return;
        }
    }

    public SurfaceLookupSnapshot CompleteSnapshot()
    {
        if (!IsComplete)
            throw new InvalidOperationException("Surface lookup extraction is not complete.");

        return _snapshot;
    }

    /// <summary>
    /// Opens only the Lumina <see cref="ExcelSheet{T}"/> handles required for
    /// <paramref name="sections"/> so SqPack decompression runs off the draw thread. Performs zero
    /// row reads, zero <c>ReadString</c> / <c>ExtractText</c> calls, and zero <c>RowRef</c>
    /// dereferences.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public static void PreWarmSheets(
        IDataManager dataManager,
        SurfaceLookupSections sections,
        CancellationToken cancellationToken)
    {
        if (sections == SurfaceLookupSections.None)
            return;

        void Warm<T>() where T : struct, IExcelRow<T>
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ = dataManager.GetExcelSheet<T>();
        }

        if ((sections & (SurfaceLookupSections.Actions | SurfaceLookupSections.Menus)) != 0)
            Warm<MainCommand>();

        if ((sections & SurfaceLookupSections.Actions) != 0)
        {
            Warm<Lumina.Excel.Sheets.Action>();
            Warm<Trait>();
            Warm<GeneralAction>();
            Warm<PetAction>();
            Warm<BuddyAction>();
            Warm<CraftAction>();
            Warm<ExtraCommand>();
            Warm<CompanyAction>();
            Warm<BgcArmyAction>();
            Warm<Perform>();
            Warm<ActionComboRoute>();
            Warm<PvPSelectTrait>();
            Warm<MKDTrait>();
            Warm<AozAction>();
            Warm<AozActionTransient>();
            Warm<ActionTransient>();
        }

        if ((sections & SurfaceLookupSections.Statuses) != 0)
            Warm<Status>();

        if ((sections & SurfaceLookupSections.Maps) != 0)
        {
            Warm<PlaceName>();
            Warm<Aetheryte>();
            Warm<HousingAethernet>();
            Warm<Weather>();
            Warm<FishingSpot>();
            Warm<GatheringPointName>();
            Warm<Town>();
            Warm<ExVersion>();
        }

        if ((sections & SurfaceLookupSections.ShopItems) != 0)
        {
            Warm<Item>();
            Warm<EventItem>();
        }

        if ((sections & SurfaceLookupSections.ShopText) != 0)
        {
            Warm<GilShop>();
            Warm<SpecialShop>();
            Warm<SpecialShopItemCategory>();
            Warm<TopicSelect>();
            Warm<InclusionShop>();
            Warm<InclusionShopCategory>();
            Warm<InclusionShopWelcomText>();
            Warm<CollectablesShop>();
            Warm<CollectablesShopItemGroup>();
            Warm<DisposalShop>();
            Warm<DisposalShopFilterType>();
            Warm<FccShop>();
            Warm<GCShopItemCategory>();
            Warm<LotteryExchangeShop>();
            Warm<FittingShopCategory>();
            Warm<FittingShopItemSet>();
            Warm<TomestoneConvert>();
        }

        if ((sections & SurfaceLookupSections.Quests) != 0)
        {
            Warm<Quest>();
            Warm<Leve>();
            Warm<JournalCategory>();
            Warm<JournalGenre>();
            Warm<JournalSection>();
            Warm<InstanceContentTextData>();
            Warm<MassivePcContentTextData>();
            Warm<PublicContentTextData>();
            Warm<WKSMissionText>();
        }

        if ((sections & SurfaceLookupSections.Duties) != 0)
        {
            Warm<ContentFinderCondition>();
            Warm<ContentFinderConditionTransient>();
            Warm<ContentRoulette>();
            Warm<ContentsNote>();
            Warm<ContentType>();
            Warm<ContentUICategory>();
            Warm<DeepDungeon>();
        }

        if ((sections & SurfaceLookupSections.Collectibles) != 0)
        {
            Warm<Companion>();
            Warm<CompanionTransient>();
            Warm<CompanionMove>();
            Warm<Pet>();
            Warm<MinionRace>();
            Warm<MinionSkillType>();
            Warm<Mount>();
            Warm<MountTransient>();
            Warm<Ornament>();
            Warm<OrnamentTransient>();
            Warm<Title>();
            Warm<Race>();
            Warm<Tribe>();
            Warm<GuardianDeity>();
            Warm<OnlineStatus>();
        }

        if ((sections & SurfaceLookupSections.Codex) != 0)
        {
            Warm<AkatsukiNoteString>();
            Warm<MYCWarResultNotebook>();
            Warm<VVDNotebookContents>();
            Warm<VVDNotebookSeries>();
            Warm<VVDVoteRouteLabel>();
            Warm<MKDLore>();
            Warm<WeeklyBingoText>();
            Warm<QuestRedoChapterUI>();
            Warm<QuestRedoChapterUICategory>();
            Warm<QuestRedoChapterUITab>();
            Warm<RelicNoteCategory>();
        }

        if ((sections & SurfaceLookupSections.MenuAddon) != 0)
            Warm<Addon>();

        if ((sections & SurfaceLookupSections.Menus) != 0)
        {
            Warm<MainCommandCategory>();
            Warm<ConfigKey>();
            Warm<ClassJob>();
            Warm<BaseParam>();
            Warm<BeastTribe>();
            Warm<LogFilter>();
            Warm<LogKind>();
        }

        if ((sections & SurfaceLookupSections.ChatLog) != 0)
            Warm<LogMessage>();
    }

    [ExcludeFromCodeCoverage]
    public static SurfaceLookupSnapshot ReadAllSync(IDataManager dataManager, SurfaceLookupSections sections)
    {
        var extraction = Create(dataManager, sections);
        extraction.Extract(TimeSpan.MaxValue);
        return extraction.CompleteSnapshot();
    }

    [ExcludeFromCodeCoverage]
    public static SurfaceLookupExtraction Create(IDataManager dataManager, SurfaceLookupSections sections)
    {
        var snapshot = new SurfaceLookupSnapshot
        {
            Sections = sections,
            ClientLanguageSuffix = (sections & SurfaceLookupSections.Quests) != 0
                ? TextLanguageHelpers.ClientLanguageSuffix(dataManager.Language)
                : "en",
            ReadClientFile = (sections & SurfaceLookupSections.Quests) != 0
                ? path => dataManager.GameData.GetFile(path)?.Data
                : null,
        };

        if (sections == SurfaceLookupSections.None)
            return new SurfaceLookupExtraction(snapshot, []);

        var slices = new List<ISurfaceSheetSlice>(80);

        void AddSlice<T>(Action<T> readRow) where T : struct, IExcelRow<T>
        {
            var sheet = dataManager.GetExcelSheet<T>();
            if (sheet is not null && sheet.Count > 0)
                slices.Add(new ExcelSheetSlice<T>(sheet, readRow));
        }

        void AddSingleCol<T>(List<(uint Id, string Text)> target, Func<T, string> selector) where T : struct, IExcelRow<T>
            => AddSlice<T>(row =>
            {
                var text = selector(row);
                if (!string.IsNullOrWhiteSpace(text))
                    target.Add((row.RowId, text));
            });

        void AddTwoCol<T>(List<(uint Id, string Col0, string Col1)> target, Func<T, (string Col0, string Col1)> selector)
            where T : struct, IExcelRow<T>
            => AddSlice<T>(row =>
            {
                var (c0, c1) = selector(row);
                if (!string.IsNullOrWhiteSpace(c0) || !string.IsNullOrWhiteSpace(c1))
                    target.Add((row.RowId, c0, c1));
            });

        void AddVariants<T>(List<(uint Id, string Text)> target, Func<T, ReadOnlySeString> selector)
            where T : struct, IExcelRow<T>
            => AddSlice<T>(row => AppendVariants(target, row.RowId, selector(row)));

        if ((sections & (SurfaceLookupSections.Actions | SurfaceLookupSections.Menus)) != 0)
        {
            var commands = new List<(uint Id, string Name)>();
            snapshot.EnglishCommands = commands;
            AddSingleCol<MainCommand>(commands, static r => r.Name.ExtractText());
        }

        if ((sections & SurfaceLookupSections.Actions) != 0)
        {
            var actions = new List<(uint Id, string Name)>();
            var playerActionIds = new HashSet<uint>();
            var traits = new List<(uint Id, string Name)>();
            var generalActions = new List<(uint Id, uint ActionId, string Name)>();
            var petActions = new List<(uint Id, uint ActionId, string Name)>();
            var buddyActions = new List<(uint Id, string Name)>();
            var craftActions = new List<(uint Id, string Name)>();
            var extraCommands = new List<(uint Id, string Name)>();
            var companyActions = new List<(uint Id, string Name)>();
            var bgcArmyActions = new List<(uint Id, string Name)>();
            var performs = new List<(uint Id, string Name, string InternalName)>();
            var actionComboRoutes = new List<(uint Id, string Name)>();
            var pvpSelectTraits = new List<(uint Id, string Name)>();
            var mkdTraits = new List<(uint Id, string Name)>();
            var aozMap = new Dictionary<uint, uint>();
            var aozDescs = new List<(uint Id, string Description)>();
            var actionDescs = new List<(uint Id, string Description)>();

            snapshot.EnglishActions = actions;
            snapshot.PlayerActionIds = playerActionIds;
            snapshot.EnglishTraits = traits;
            snapshot.LinkedGeneralActions = generalActions;
            snapshot.LinkedPetActions = petActions;
            snapshot.BuddyActions = buddyActions;
            snapshot.CraftActions = craftActions;
            snapshot.ExtraCommands = extraCommands;
            snapshot.CompanyActions = companyActions;
            snapshot.BgcArmyActions = bgcArmyActions;
            snapshot.Performs = performs;
            snapshot.ActionComboRoutes = actionComboRoutes;
            snapshot.PvPSelectTraits = pvpSelectTraits;
            snapshot.MkdTraits = mkdTraits;
            snapshot.AozActionToActionId = aozMap;
            snapshot.AozActionDescriptions = aozDescs;
            snapshot.ActionDescriptions = actionDescs;

            AddSlice<Lumina.Excel.Sheets.Action>(row =>
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    actions.Add((row.RowId, name));
                if (row.IsPlayerAction || row.IsPvP)
                    playerActionIds.Add(row.RowId);
            });
            AddSingleCol<Trait>(traits, static r => r.Name.ExtractText());
            AddSlice<GeneralAction>(row =>
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    generalActions.Add((row.RowId, row.Action.RowId, name));
            });
            AddSlice<PetAction>(row =>
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    petActions.Add((row.RowId, row.Action.RowId, name));
            });
            AddSingleCol<BuddyAction>(buddyActions, static r => r.Name.ExtractText());
            AddSingleCol<CraftAction>(craftActions, static r => r.Name.ExtractText());
            AddSingleCol<ExtraCommand>(extraCommands, static r => r.Name.ExtractText());
            AddSingleCol<CompanyAction>(companyActions, static r => r.Name.ExtractText());
            AddSingleCol<BgcArmyAction>(bgcArmyActions, static r => r.Name.ExtractText());
            AddSlice<Perform>(row =>
            {
                var name = row.Instrument.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    performs.Add((row.RowId, name, row.Name.ExtractText()));
            });
            AddSingleCol<ActionComboRoute>(actionComboRoutes, static r => r.Name.ExtractText());
            AddSingleCol<PvPSelectTrait>(pvpSelectTraits, static r => r.Effect.ExtractText());
            AddSingleCol<MKDTrait>(mkdTraits, static r => r.Name.ExtractText());
            AddSlice<AozAction>(row =>
            {
                if (row.Action.RowId != 0)
                    aozMap[row.RowId] = row.Action.RowId;
            });
            AddSingleCol<AozActionTransient>(aozDescs, static r => r.Description.ExtractText());
            AddSingleCol<ActionTransient>(actionDescs, static r => r.Description.ExtractText());
        }

        if ((sections & SurfaceLookupSections.Statuses) != 0)
        {
            var statusDetails = new List<(uint Id, string Name, string Description)>();
            snapshot.StatusDetails = statusDetails;
            AddSlice<Status>(row =>
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    statusDetails.Add((row.RowId, name, row.Description.ExtractText()));
            });
        }

        if ((sections & SurfaceLookupSections.Maps) != 0)
        {
            var places = new List<(uint Id, string Name, string NameNoArticle)>();
            var placeNameById = new Dictionary<uint, string>();
            var aetherytes = new List<(uint Id, uint PlaceNameId, uint AethernetNameId, string Singular, string Plural)>();
            var housingAethernets = new List<(uint Id, uint PlaceNameId, string Name)>();
            var weathers = new List<(uint Id, string Name, string Description)>();
            var fishingSpots = new List<(uint Id, uint PlaceNameId, string Name)>();
            var gatheringPoints = new List<(uint Id, string Singular, string Plural)>();
            var towns = new List<(uint Id, string Name)>();
            var exVersions = new List<(uint Id, string Name)>();

            snapshot.Places = places;
            snapshot.Aetherytes = aetherytes;
            snapshot.HousingAethernets = housingAethernets;
            snapshot.Weathers = weathers;
            snapshot.FishingSpots = fishingSpots;
            snapshot.GatheringPoints = gatheringPoints;
            snapshot.Towns = towns;
            snapshot.ExVersions = exVersions;

            // PlaceName runs before HousingAethernet and FishingSpot so they reuse placeNameById
            // instead of lazy RowRef<PlaceName>.ValueNullable lookups.
            AddSlice<PlaceName>(row =>
            {
                var name = row.Name.ExtractText();
                var noArticle = row.NameNoArticle.ExtractText();
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(noArticle))
                    places.Add((row.RowId, name, noArticle));
                if (!string.IsNullOrWhiteSpace(name))
                    placeNameById[row.RowId] = name;
            });
            AddSlice<Aetheryte>(row =>
            {
                var singular = row.Singular.ExtractText();
                var plural = row.Plural.ExtractText();
                var placeId = row.PlaceName.RowId;
                var aethernetId = row.AethernetName.RowId;
                if (!string.IsNullOrWhiteSpace(singular)
                    || !string.IsNullOrWhiteSpace(plural)
                    || placeId != 0
                    || aethernetId != 0)
                {
                    aetherytes.Add((row.RowId, placeId, aethernetId, singular, plural));
                }
            });
            AddSlice<HousingAethernet>(row =>
            {
                var placeId = row.PlaceName.RowId;
                var placeName = placeId != 0 ? placeNameById.GetValueOrDefault(placeId, string.Empty) : string.Empty;
                if (placeId != 0 || !string.IsNullOrWhiteSpace(placeName))
                    housingAethernets.Add((row.RowId, placeId, placeName));
            });
            AddTwoCol<Weather>(weathers, static r => (r.Name.ExtractText(), r.Description.ExtractText()));
            AddSlice<FishingSpot>(row =>
            {
                var primaryId = row.PlaceName.RowId;
                var subId = row.PlaceNameSub.RowId;
                var mainId = row.PlaceNameMain.RowId;
                var placeId = primaryId != 0 ? primaryId : subId != 0 ? subId : mainId;
                var spotName = primaryId != 0 ? placeNameById.GetValueOrDefault(primaryId) : null;
                if (string.IsNullOrWhiteSpace(spotName) && subId != 0)
                    spotName = placeNameById.GetValueOrDefault(subId);
                if (string.IsNullOrWhiteSpace(spotName) && mainId != 0)
                    spotName = placeNameById.GetValueOrDefault(mainId);

                if (placeId != 0 || !string.IsNullOrWhiteSpace(spotName))
                    fishingSpots.Add((row.RowId, placeId, spotName ?? string.Empty));
            });
            AddTwoCol<GatheringPointName>(gatheringPoints, static r => (r.Singular.ExtractText(), r.Plural.ExtractText()));
            AddSingleCol<Town>(towns, static r => r.Name.ExtractText());
            AddSingleCol<ExVersion>(exVersions, static r => r.Name.ExtractText());
        }

        if ((sections & SurfaceLookupSections.ShopItems) != 0)
        {
            var items = new List<(uint Id, string Name, string Singular)>();
            var eventItems = new List<(uint Id, string Name)>();
            snapshot.ShopItems = items;
            snapshot.ShopEventItems = eventItems;

            AddSlice<Item>(row =>
            {
                var name = row.Name.ExtractText();
                var singular = row.Singular.ExtractText();
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(singular))
                    items.Add((row.RowId, name, singular));
            });
            AddSlice<EventItem>(row =>
            {
                var name = row.Name.ExtractText();
                if (string.IsNullOrWhiteSpace(name))
                    name = row.Singular.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    eventItems.Add((row.RowId, name));
            });
        }

        if ((sections & SurfaceLookupSections.ShopText) != 0)
        {
            var shopSheets = new Dictionary<string, IReadOnlyList<(uint Id, string Text)>>(ShopLookup.ShopSheetNames.Count, StringComparer.Ordinal);
            snapshot.ShopSheets = shopSheets;

            void AddShopSheet<T>(string sheetName, Func<T, string> selector) where T : struct, IExcelRow<T>
            {
                var list = new List<(uint Id, string Text)>();
                shopSheets[sheetName] = list;
                AddSingleCol<T>(list, selector);
            }

            AddShopSheet<GilShop>("GilShop", static r => r.Name.ExtractText());
            AddShopSheet<SpecialShop>("SpecialShop", static r => r.Name.ExtractText());
            AddShopSheet<SpecialShopItemCategory>("SpecialShopItemCategory", static r => r.Name.ExtractText());
            AddShopSheet<TopicSelect>("TopicSelect", static r => r.Name.ExtractText());
            AddShopSheet<InclusionShop>("InclusionShop", static r => r.ShopName.ExtractText());
            AddShopSheet<InclusionShopCategory>("InclusionShopCategory", static r => r.Name.ExtractText());
            AddShopSheet<InclusionShopWelcomText>("InclusionShopWelcomText", static r => r.Unknown0.ExtractText());
            AddShopSheet<CollectablesShop>("CollectablesShop", static r => r.Name.ExtractText());
            AddShopSheet<CollectablesShopItemGroup>("CollectablesShopItemGroup", static r => r.Name.ExtractText());
            AddShopSheet<DisposalShop>("DisposalShop", static r => r.ShopName.ExtractText());
            AddShopSheet<DisposalShopFilterType>("DisposalShopFilterType", static r => r.Category.ExtractText());
            AddShopSheet<FccShop>("FccShop", static r => r.Name.ExtractText());
            AddShopSheet<GCShopItemCategory>("GCShopItemCategory", static r => r.Name.ExtractText());
            AddShopSheet<LotteryExchangeShop>("LotteryExchangeShop", static r => r.Name.ExtractText());
            AddShopSheet<FittingShopCategory>("FittingShopCategory", static r => r.Name.ExtractText());
            AddShopSheet<FittingShopItemSet>("FittingShopItemSet", static r => r.Name.ExtractText());
            AddShopSheet<TomestoneConvert>("TomestoneConvert", static r => r.Unknown0.ExtractText());
        }

        if ((sections & SurfaceLookupSections.Quests) != 0)
        {
            var questRows = new List<(uint Id, string Name, string ScriptId)>();
            var leveRows = new List<(uint Id, string Name, string Description)>();
            var journalCategories = new List<(uint Id, string Name)>();
            var journalGenres = new List<(uint Id, string Name)>();
            var journalSections = new List<(uint Id, string Name)>();
            var instanceContentTextData = new List<(uint Id, string Text)>();
            var massivePcContentTextData = new List<(uint Id, string Text)>();
            var publicContentTextData = new List<(uint Id, string Text)>();
            var wksMissionText = new List<(uint Id, string Text)>();

            snapshot.QuestRows = questRows;
            snapshot.LeveRows = leveRows;
            snapshot.JournalCategories = journalCategories;
            snapshot.JournalGenres = journalGenres;
            snapshot.JournalSections = journalSections;
            snapshot.InstanceContentTextData = instanceContentTextData;
            snapshot.MassivePcContentTextData = massivePcContentTextData;
            snapshot.PublicContentTextData = publicContentTextData;
            snapshot.WksMissionText = wksMissionText;

            AddTwoCol<Quest>(questRows, static r => (r.Name.ExtractText(), r.Id.ExtractText()));
            AddTwoCol<Leve>(leveRows, static r => (r.Name.ExtractText(), r.Description.ExtractText()));
            AddSingleCol<JournalCategory>(journalCategories, static r => r.Name.ExtractText());
            AddSingleCol<JournalGenre>(journalGenres, static r => r.Name.ExtractText());
            AddSingleCol<JournalSection>(journalSections, static r => r.Name.ExtractText());
            AddVariants<InstanceContentTextData>(instanceContentTextData, static r => r.Text);
            AddVariants<MassivePcContentTextData>(massivePcContentTextData, static r => r.Text);
            AddVariants<PublicContentTextData>(publicContentTextData, static r => r.TextData);
            AddVariants<WKSMissionText>(wksMissionText, static r => r.Text);
        }

        if ((sections & SurfaceLookupSections.Duties) != 0)
        {
            var conditions = new List<(uint Id, string Name, string NameShort)>();
            var conditionDescs = new List<(uint Id, string Description)>();
            var roulettes = new List<(uint Id, string Name, string Category, string Description, string DutyType)>();
            var contentsNotes = new List<(uint Id, string Name, string Description)>();
            var contentTypes = new List<(uint Id, string Name)>();
            var contentUICategories = new List<(uint Id, string Name)>();
            var deepDungeons = new List<(uint Id, string Name)>();

            snapshot.DutyConditions = conditions;
            snapshot.DutyConditionDescs = conditionDescs;
            snapshot.DutyRoulettes = roulettes;
            snapshot.DutyContentsNotes = contentsNotes;
            snapshot.DutyContentTypes = contentTypes;
            snapshot.DutyContentUICategories = contentUICategories;
            snapshot.DutyDeepDungeons = deepDungeons;

            AddTwoCol<ContentFinderCondition>(conditions, static r => (r.Name.ExtractText(), r.NameShort.ExtractText()));
            AddVariants<ContentFinderConditionTransient>(conditionDescs, static r => r.Description);
            AddSlice<ContentRoulette>(row =>
            {
                var name = row.Name.ExtractText();
                var category = row.Category.ExtractText();
                var desc = row.Description.ExtractText();
                var dutyType = row.DutyType.ExtractText();
                if (!string.IsNullOrWhiteSpace(name)
                    || !string.IsNullOrWhiteSpace(category)
                    || !string.IsNullOrWhiteSpace(desc)
                    || !string.IsNullOrWhiteSpace(dutyType))
                {
                    roulettes.Add((row.RowId, name, category, desc, dutyType));
                }
            });
            AddTwoCol<ContentsNote>(contentsNotes, static r => (r.Name.ExtractText(), r.Description.ExtractText()));
            AddSingleCol<ContentType>(contentTypes, static r => r.Name.ExtractText());
            AddSingleCol<ContentUICategory>(contentUICategories, static r => r.Name.ExtractText());
            AddSingleCol<DeepDungeon>(deepDungeons, static r => r.Name.ExtractText());
        }

        if ((sections & SurfaceLookupSections.Collectibles) != 0)
        {
            var companions = new List<(uint Id, string Singular, string Plural)>();
            var companionTransients = new List<(uint Id, string Description, string DescriptionEnhanced, string Tooltip, string SpecialActionName, string SpecialActionDescription)>();
            var companionMoves = new List<(uint Id, string Name)>();
            var pets = new List<(uint Id, string Name)>();
            var minionRaces = new List<(uint Id, string Name)>();
            var minionSkillTypes = new List<(uint Id, string Name)>();
            var mounts = new List<(uint Id, string Singular, string Plural)>();
            var mountTransients = new List<(uint Id, string Description, string DescriptionEnhanced, string Tooltip)>();
            var ornaments = new List<(uint Id, string Singular, string Plural)>();
            var ornamentTransients = new List<(uint Id, string Text)>();
            var titles = new List<(uint Id, string Masculine, string Feminine)>();
            var races = new List<(uint Id, string Masculine, string Feminine)>();
            var tribes = new List<(uint Id, string Masculine, string Feminine)>();
            var deities = new List<(uint Id, string Name, string Description)>();
            var onlineStatuses = new List<(uint Id, string Name)>();

            snapshot.Companions = companions;
            snapshot.CompanionTransients = companionTransients;
            snapshot.CompanionMoves = companionMoves;
            snapshot.Pets = pets;
            snapshot.MinionRaces = minionRaces;
            snapshot.MinionSkillTypes = minionSkillTypes;
            snapshot.Mounts = mounts;
            snapshot.MountTransients = mountTransients;
            snapshot.Ornaments = ornaments;
            snapshot.OrnamentTransients = ornamentTransients;
            snapshot.Titles = titles;
            snapshot.Races = races;
            snapshot.Tribes = tribes;
            snapshot.GuardianDeities = deities;
            snapshot.OnlineStatuses = onlineStatuses;

            AddTwoCol<Companion>(companions, static r => (r.Singular.ExtractText(), r.Plural.ExtractText()));
            AddSlice<CompanionTransient>(row =>
            {
                var desc = row.Description.ExtractText();
                var descEnh = row.DescriptionEnhanced.ExtractText();
                var tooltip = row.Tooltip.ExtractText();
                var spName = row.SpecialActionName.ExtractText();
                var spDesc = row.SpecialActionDescription.ExtractText();
                if (!string.IsNullOrWhiteSpace(desc)
                    || !string.IsNullOrWhiteSpace(descEnh)
                    || !string.IsNullOrWhiteSpace(tooltip)
                    || !string.IsNullOrWhiteSpace(spName)
                    || !string.IsNullOrWhiteSpace(spDesc))
                {
                    companionTransients.Add((row.RowId, desc, descEnh, tooltip, spName, spDesc));
                }
            });
            AddSingleCol<CompanionMove>(companionMoves, static r => r.Name.ExtractText());
            AddSingleCol<Pet>(pets, static r => r.Name.ExtractText());
            AddSingleCol<MinionRace>(minionRaces, static r => r.Name.ExtractText());
            AddSingleCol<MinionSkillType>(minionSkillTypes, static r => r.Name.ExtractText());
            AddTwoCol<Mount>(mounts, static r => (r.Singular.ExtractText(), r.Plural.ExtractText()));
            AddSlice<MountTransient>(row =>
            {
                var desc = row.Description.ExtractText();
                var descEnh = row.DescriptionEnhanced.ExtractText();
                var tooltip = row.Tooltip.ExtractText();
                if (!string.IsNullOrWhiteSpace(desc)
                    || !string.IsNullOrWhiteSpace(descEnh)
                    || !string.IsNullOrWhiteSpace(tooltip))
                {
                    mountTransients.Add((row.RowId, desc, descEnh, tooltip));
                }
            });
            AddTwoCol<Ornament>(ornaments, static r => (r.Singular.ExtractText(), r.Plural.ExtractText()));
            AddSingleCol<OrnamentTransient>(ornamentTransients, static r => r.Text.ExtractText());
            AddTwoCol<Title>(titles, static r => (r.Masculine.ExtractText(), r.Feminine.ExtractText()));
            AddTwoCol<Race>(races, static r => (r.Masculine.ExtractText(), r.Feminine.ExtractText()));
            AddTwoCol<Tribe>(tribes, static r => (r.Masculine.ExtractText(), r.Feminine.ExtractText()));
            AddTwoCol<GuardianDeity>(deities, static r => (r.Name.ExtractText(), r.Description.ExtractText()));
            AddSingleCol<OnlineStatus>(onlineStatuses, static r => r.Name.ExtractText());
        }

        if ((sections & SurfaceLookupSections.Codex) != 0)
        {
            var akatsukiText = new List<(uint Id, string Text)>();
            var mycNames = new List<(uint Id, string Text)>();
            var mycDescs = new List<(uint Id, string Text)>();
            var vvdNames = new List<(uint Id, string Text)>();
            var vvdDescs = new List<(uint Id, string Text)>();
            var vvdSeries = new List<(uint Id, string Text)>();
            var vvdRouteLabels = new List<(uint Id, string Text)>();
            var mkdNames = new List<(uint Id, string Text)>();
            var mkdDescs = new List<(uint Id, string Text)>();
            var weeklyBingoText = new List<(uint Id, string Text)>();
            var questRedoChapterNames = new List<(uint Id, string Text)>();
            var questRedoChapterParts = new List<(uint Id, string Text)>();
            var questRedoTransients = new List<(uint Id, string Text)>();
            var questRedoCategories = new List<(uint Id, string Text)>();
            var questRedoTabs = new List<(uint Id, string Text)>();
            var relicNoteCategories = new List<(uint Id, string Text)>();

            snapshot.CodexAkatsukiText = akatsukiText;
            snapshot.CodexMycNames = mycNames;
            snapshot.CodexMycDescs = mycDescs;
            snapshot.CodexVvdNames = vvdNames;
            snapshot.CodexVvdDescs = vvdDescs;
            snapshot.CodexVvdSeries = vvdSeries;
            snapshot.CodexVvdRouteLabels = vvdRouteLabels;
            snapshot.CodexMkdNames = mkdNames;
            snapshot.CodexMkdDescs = mkdDescs;
            snapshot.CodexWeeklyBingoText = weeklyBingoText;
            snapshot.CodexQuestRedoChapterNames = questRedoChapterNames;
            snapshot.CodexQuestRedoChapterParts = questRedoChapterParts;
            snapshot.CodexQuestRedoTransients = questRedoTransients;
            snapshot.CodexQuestRedoCategories = questRedoCategories;
            snapshot.CodexQuestRedoTabs = questRedoTabs;
            snapshot.CodexRelicNoteCategories = relicNoteCategories;

            AddVariants<AkatsukiNoteString>(akatsukiText, static r => r.Text);
            AddSlice<MYCWarResultNotebook>(row =>
            {
                AppendVariants(mycNames, row.RowId, row.Name);
                AppendVariants(mycDescs, row.RowId, row.Description);
            });
            AddSlice<VVDNotebookContents>(row =>
            {
                AppendVariants(vvdNames, row.RowId, row.Name);
                AppendVariants(vvdDescs, row.RowId, row.Description);
            });
            AddVariants<VVDNotebookSeries>(vvdSeries, static r => r.Name);
            AddVariants<VVDVoteRouteLabel>(vvdRouteLabels, static r => r.Text);
            AddSlice<MKDLore>(row =>
            {
                AppendVariants(mkdNames, row.RowId, row.Name);
                AppendVariants(mkdDescs, row.RowId, row.Description);
            });
            AddVariants<WeeklyBingoText>(weeklyBingoText, static r => r.Description);
            AddSlice<QuestRedoChapterUI>(row =>
            {
                AppendVariants(questRedoChapterNames, row.RowId, row.ChapterName);
                AppendVariants(questRedoChapterParts, row.RowId, row.ChapterPart);
                AppendVariants(questRedoTransients, row.RowId, row.Transient);
            });
            AddVariants<QuestRedoChapterUICategory>(questRedoCategories, static r => r.Expac);
            AddVariants<QuestRedoChapterUITab>(questRedoTabs, static r => r.Text);
            AddVariants<RelicNoteCategory>(relicNoteCategories, static r => r.Text);
        }

        if ((sections & SurfaceLookupSections.MenuAddon) != 0)
        {
            var addons = new List<(uint Id, string Text, bool HasRuntimeMacro)>();
            snapshot.MenuAddons = addons;
            AddSlice<Addon>(row =>
            {
                var rawSpan = row.Text.AsSpan();
                if (rawSpan.IsEmpty || MenuLookup.ContainsRuntimeMacro(rawSpan))
                    return;

                var plain = row.Text.ExtractText();
                if (!string.IsNullOrWhiteSpace(plain))
                    addons.Add((row.RowId, plain, false));
            });
        }

        if ((sections & SurfaceLookupSections.Menus) != 0)
        {
            var mainCommandCategories = new List<(uint Id, string Name)>();
            var configKeys = new List<(uint Id, string Text)>();
            var classJobs = new List<(uint Id, string Name, string NameFemale)>();
            var baseParams = new List<(uint Id, string Name)>();
            var beastTribes = new List<(uint Id, string Name, string Plural, string NameRelation)>();
            var logFilters = new List<(uint Id, string Name)>();
            var logKinds = new List<(uint Id, string Format)>();

            snapshot.MenuMainCommandCategories = mainCommandCategories;
            snapshot.MenuConfigKeys = configKeys;
            snapshot.MenuClassJobs = classJobs;
            snapshot.MenuBaseParams = baseParams;
            snapshot.MenuBeastTribes = beastTribes;
            snapshot.MenuLogFilters = logFilters;
            snapshot.MenuLogKinds = logKinds;

            AddSingleCol<MainCommandCategory>(mainCommandCategories, static r => r.Name.ExtractText());
            AddSingleCol<ConfigKey>(configKeys, static r => r.Text.ExtractText());
            AddTwoCol<ClassJob>(classJobs, static r => (r.Name.ExtractText(), r.NameFemale.ExtractText()));
            AddSingleCol<BaseParam>(baseParams, static r => r.Name.ExtractText());
            AddSlice<BeastTribe>(row =>
            {
                var name = row.Name.ExtractText();
                var plural = row.Plural.ExtractText();
                var relation = row.NameRelation.ExtractText();
                if (!string.IsNullOrWhiteSpace(name)
                    || !string.IsNullOrWhiteSpace(plural)
                    || !string.IsNullOrWhiteSpace(relation))
                {
                    beastTribes.Add((row.RowId, name, plural, relation));
                }
            });
            AddSingleCol<LogFilter>(logFilters, static r => r.Name.ExtractText());
            AddSlice<LogKind>(row =>
            {
                var rawSpan = row.Format.AsSpan();
                if (rawSpan.IsEmpty || MenuLookup.ContainsRuntimeMacro(rawSpan))
                    return;

                var plain = row.Format.ExtractText();
                if (!string.IsNullOrWhiteSpace(plain))
                    logKinds.Add((row.RowId, plain));
            });
        }

        if ((sections & SurfaceLookupSections.ChatLog) != 0)
        {
            var logMessages = new List<(uint Id, byte[] RawBytes)>();
            snapshot.ChatLogMessages = logMessages;
            AddSlice<LogMessage>(row =>
            {
                var span = row.Text.Data.Span;
                if (!span.IsEmpty)
                    logMessages.Add((row.RowId, span.ToArray()));
            });
        }

        return new SurfaceLookupExtraction(snapshot, slices);
    }

    private static void AppendVariants(List<(uint Id, string Text)> target, uint rowId, ReadOnlySeString value)
    {
        var variants = SeStringVariants.Extract(value);
        for (var i = 0; i < variants.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(variants[i]))
                target.Add((rowId, variants[i]));
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class ExcelSheetSlice<T>(ExcelSheet<T> sheet, Action<T> readRow) : ISurfaceSheetSlice
        where T : struct, IExcelRow<T>
    {
        private readonly int _count = sheet.Count;
        private int _index;

        public bool IsComplete => _index >= _count;

        public int Advance(long startTimestamp, TimeSpan budget)
        {
            var read = 0;
            while (_index < _count)
            {
                readRow(sheet.GetRowAt(_index));
                _index++;
                read++;

                if ((read & (BudgetCheckInterval - 1)) == 0 && Stopwatch.GetElapsedTime(startTimestamp) >= budget)
                    break;
            }

            return read;
        }
    }
}
