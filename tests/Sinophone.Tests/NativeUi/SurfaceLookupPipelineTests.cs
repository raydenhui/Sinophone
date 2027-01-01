using System.Text;
using Lumina.Text.Payloads;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

[Collection("NativeUiRuntime")]
public sealed class SurfaceLookupPipelineTests
{
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void SurfaceLookupSectionMap_AllRawSheets_MatchesNativeSurfaceLookupRawActionSheetNames()
    {
        var expected = new HashSet<string>(NativeSurfaceLookup.RawActionSheetNames, StringComparer.Ordinal);
        var actual = SurfaceLookupSectionMap.RawSheetsFor(SurfaceLookupSections.All);
        var actualSet = new HashSet<string>(actual, StringComparer.Ordinal);

        Assert.Equal(expected.Count, actual.Count);
        Assert.True(expected.SetEquals(actualSet));
        Assert.Empty(SurfaceLookupSectionMap.RawSheetsFor(SurfaceLookupSections.None));
    }

    [Fact]
    public void SurfaceLookupSectionMap_PreservesCrossSurfaceDependenciesAndPresets()
    {
        static Configuration Only(params TranslationSurface[] surfaces)
        {
            var config = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var descriptor in SurfaceRegistry.All)
                config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;
            foreach (var surface in surfaces)
                config.SurfaceSettingsFor(surface).Mode = DisplayMode.InGameText;
            return config;
        }

        Assert.Equal(
            SurfaceLookupSections.Quests | SurfaceLookupSections.Maps | SurfaceLookupSections.MenuAddon,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.Quests)));
        Assert.Equal(
            SurfaceLookupSections.Quests | SurfaceLookupSections.Maps | SurfaceLookupSections.MenuAddon,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.QuestDetails)));
        Assert.Equal(
            SurfaceLookupSections.Codex
            | SurfaceLookupSections.Duties
            | SurfaceLookupSections.Maps
            | SurfaceLookupSections.Quests
            | SurfaceLookupSections.MenuAddon
            | SurfaceLookupSections.Menus,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.CodexAndNotes)));
        Assert.Equal(
            SurfaceLookupSections.Duties | SurfaceLookupSections.Maps,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.Duties)));
        Assert.Equal(
            SurfaceLookupSections.Duties | SurfaceLookupSections.Maps,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.DutyDescriptions)));
        Assert.Equal(
            SurfaceLookupSections.Actions | SurfaceLookupSections.Collectibles,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.Actions)));
        Assert.Equal(
            SurfaceLookupSections.Actions | SurfaceLookupSections.Collectibles,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.ActionDescriptions)));
        Assert.Equal(
            SurfaceLookupSections.Maps,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.Interactables)));
        Assert.Equal(
            SurfaceLookupSections.Maps | SurfaceLookupSections.Statuses,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.Map)));
        Assert.Equal(
            SurfaceLookupSections.ShopItems,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.Items)));
        Assert.Equal(
            SurfaceLookupSections.ShopItems | SurfaceLookupSections.ShopText,
            SurfaceLookupSectionMap.RequiredFor(Only(TranslationSurface.Shops)));

        var overlayOnly = new Configuration();
        ComponentPresets.Apply(overlayOnly, ComponentPreset.OverlayOnly);
        Assert.Equal(SurfaceLookupSections.None, SurfaceLookupSectionMap.RequiredFor(overlayOnly));

        var fullChinese = new Configuration();
        ComponentPresets.Apply(fullChinese, ComponentPreset.FullChinese);
        try
        {
            NativeUiRuntime.BeginSession(fullChinese);
            Assert.Equal(SurfaceLookupSections.None, SurfaceLookupSectionMap.RequiredFor(fullChinese));
        }
        finally
        {
            NativeUiRuntime.Reset();
        }

        var storyOnly = new Configuration();
        ComponentPresets.Apply(storyOnly, ComponentPreset.StoryOnly);
        try
        {
            NativeUiRuntime.BeginSession(storyOnly);
            var storySections = SurfaceLookupSectionMap.RequiredFor(storyOnly);
            Assert.True((storySections & SurfaceLookupSections.Quests) != 0);
            Assert.True((storySections & SurfaceLookupSections.Maps) != 0);
            Assert.True((storySections & SurfaceLookupSections.ShopItems) != 0);
            Assert.Equal(SurfaceLookupSections.None, storySections & SurfaceLookupSections.ShopText);
            Assert.Equal(SurfaceLookupSections.None, storySections & SurfaceLookupSections.Codex);
            Assert.Equal(SurfaceLookupSections.None, storySections & SurfaceLookupSections.Menus);
            Assert.Equal(SurfaceLookupSections.None, storySections & SurfaceLookupSections.ChatLog);
        }
        finally
        {
            NativeUiRuntime.Reset();
        }
    }

    [Fact]
    public void SurfaceLookupExtraction_SlicesAcrossFrames_AndRespectsZeroBudget()
    {
        var snapshot = new SurfaceLookupSnapshot { Sections = SurfaceLookupSections.Maps };
        var slice1 = new FakeSlice(totalRows: 3, rowsPerCall: 1);
        var slice2 = new FakeSlice(totalRows: 2, rowsPerCall: 1);
        var extraction = new SurfaceLookupExtraction(snapshot, [slice1, slice2]);

        Assert.False(extraction.IsComplete);
        Assert.Throws<InvalidOperationException>(() => extraction.CompleteSnapshot());

        extraction.Extract(TimeSpan.Zero);
        Assert.Equal(0, extraction.RowCount);
        extraction.Extract(TimeSpan.FromMilliseconds(-1));
        Assert.Equal(0, extraction.RowCount);

        while (!extraction.IsComplete)
            extraction.Extract(TimeSpan.FromMilliseconds(50));

        Assert.True(extraction.IsComplete);
        Assert.Equal(5, extraction.RowCount);
        Assert.Same(snapshot, extraction.CompleteSnapshot());
    }

    [Fact]
    public void Plugin_ShouldSliceSurfaceLookup_PausesOnlyWhileLoadExtractionIncomplete()
    {
        Assert.False(Plugin.ShouldSliceSurfaceLookup(loadExtractionActive: true, TimeSpan.FromMilliseconds(4)));
        Assert.True(Plugin.ShouldSliceSurfaceLookup(loadExtractionActive: false, TimeSpan.FromMilliseconds(2)));
        Assert.False(Plugin.ShouldSliceSurfaceLookup(loadExtractionActive: false, TimeSpan.Zero));
        Assert.False(Plugin.ShouldSliceSurfaceLookup(loadExtractionActive: false, TimeSpan.FromMilliseconds(-0.5)));
    }

    [Fact]
    public void Build_And_BuildFromSnapshot_SupportPartialSectionsAndSharedRawSheets()
    {
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 2_200_000)], 1);
        var fourColExh = NativeTestData.BuildExh(16, [0, 4, 8, 12], [(0, 2_200_000)], 1);
        var twoColExh = NativeTestData.BuildExh(8, [0, 4], [(0, 2_200_000)], 1);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Item.exh"] = fourColExh,
            ["exd/Item_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (4552u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "高級恢復藥", "", "恢復大量體力。", "高級恢復藥"), 0),
            ]),
            ["exd/EventItem.exh"] = singleColExh,
            ["exd/EventItem_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (2_000_001u, NativeTestData.BuildPayload(4, [0], "活動道具"), 0),
            ]),
            ["exd/EventItemHelp.exh"] = singleColExh,
            ["exd/EventItemHelp_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (2_000_001u, NativeTestData.BuildPayload(4, [0], "活動道具說明。"), 0),
            ]),
            ["exd/MainCommand.exh"] = twoColExh,
            ["exd/MainCommand_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (1u, NativeTestData.BuildPayload(8, [0, 4], "角色", "查看角色資訊。"), 0),
            ]),
            ["exd/PlaceName.exh"] = singleColExh,
            ["exd/PlaceName_0_tc.exd"] = NativeTestData.BuildExd(
            [
                (27u, NativeTestData.BuildPayload(4, [0], "利姆薩·羅敏薩"), 0),
            ]),
        };

        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");

        var snapshotAll = new SurfaceLookupSnapshot
        {
            Sections = SurfaceLookupSections.ItemDescriptions
                       | SurfaceLookupSections.ShopItems
                       | SurfaceLookupSections.Actions
                       | SurfaceLookupSections.Menus,
            EnglishCommands = [(1u, "Character")],
            ShopItems = [(4552u, "Hi-Potion", "Hi-Potion")],
            ShopEventItems = [(2_000_001u, "Event Token")],
        };

        using var sharedBuilt = NativeSurfaceLookup.BuildFromSnapshot(
            snapshotAll,
            source,
            fallbackRaw: null,
            ChineseVariant.Traditional,
            ChineseConversion.None);

        Assert.True(sharedBuilt.TryResolveItemDescription("Item", 4552u, out _));
        Assert.True(sharedBuilt.TryResolveItemDescription("EventItem", 2_000_001u, out _));
        Assert.True(sharedBuilt.Shops.TryResolveItemById(4552u, out var itemCn, out _));
        Assert.Equal("高級恢復藥", itemCn);
        Assert.True(sharedBuilt.TryResolveHoveredAction(Dalamud.Game.Gui.DetailKind.MainCommand, 1u, 0u, "Character", false, out var cmd));
        Assert.Equal("角色", cmd.FormattedName);
        Assert.True(sharedBuilt.Menus.TryResolveMenuLabel("Character", out var menuCn));
        Assert.Equal("角色", menuCn);
        Assert.Equal(0, sharedBuilt.Maps.PlaceNameCount);
        Assert.Same(QuestLookup.Empty, sharedBuilt.Quests);

        // Partial Build(...) skips disabled domains.
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new() { [4u] = [Utf8("衝刺")] },
            ["PlaceName"] = new() { [27u] = [Utf8("利姆薩·羅敏薩")] },
        };
        using var mapsOnly = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [(4u, "Sprint")],
            [],
            [],
            [],
            [(27u, "PlaceName", "Limsa Lominsa")],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets),
            sections: SurfaceLookupSections.Maps);

        Assert.Empty(mapsOnly.ActionById);
        Assert.True(mapsOnly.TryResolvePlaceName("Limsa Lominsa", false, out var placeCn));
        Assert.Equal("利姆薩·羅敏薩", placeCn);
    }

    [Fact]
    public void TryResolveCollectibleHoveredAction_EncodesNewLines_AndActionPlaceNormalizeWrappedText()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new() { [149u] = [Utf8("猛擊")] },
            ["PlaceName"] = new() { [27u] = [Utf8("利姆薩·羅敏薩上層甲板")] },
            ["Companion"] = new() { [5u] = [Utf8("迷你小魔精"), Utf8("迷你小魔精")] },
            ["CompanionTransient"] = new() { [5u] = [Utf8("第一行說明\n第二行說明"), Utf8(""), Utf8(""), Utf8(""), Utf8("")] },
        };

        using var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [(149u, "Heavy Swing")],
            [],
            [],
            [],
            [(27u, "PlaceName", "Limsa Lominsa Upper Decks")],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        Assert.True(lookup.TryResolveHoveredAction(
            Dalamud.Game.Gui.DetailKind.Companion, 5u, 0u, "Wind-up Imp", false, out var companion, includeDescription: true));
        Assert.NotNull(companion.EncodedDescriptionUtf8);
        var descSpan = companion.EncodedDescriptionUtf8.AsSpan(0, companion.EncodedDescriptionUtf8.Length - 1);
        Assert.DoesNotContain((byte)'\n', descSpan.ToArray());
        Assert.True(descSpan.IndexOf(new byte[] { 0x02, (byte)MacroCode.NewLine, 0x01, 0x03 }) >= 0);

        Assert.True(lookup.TryResolveActionName("Heavy\u00A0Swing", true, out var wrappedAction));
        Assert.Equal("猛擊 (Heavy Swing)", wrappedAction);
        Assert.True(lookup.TryResolveActionName("Heav-\ny Swing", false, out var softHyphenAction));
        Assert.Equal("猛擊", softHyphenAction);

        Assert.True(lookup.TryResolvePlaceName("Limsa\nLominsa\u00A0Upper Decks", true, out var wrappedPlace));
        Assert.Equal("利姆薩·羅敏薩上層甲板 (Limsa Lominsa Upper Decks)", wrappedPlace);
        Assert.True(lookup.TryResolvePlaceName("Lim-\nsa Lominsa Upper Decks", false, out var softHyphenPlace));
        Assert.Equal("利姆薩·羅敏薩上層甲板", softHyphenPlace);
    }

    [Fact]
    public void StageADedup_CodexMultiBranch_QuestDuplicateChinese_DutyCol2Fallback_MapEnglishFallback()
    {
        // Codex multi-branch variant row reuses single cnBytes read.
        var genderMacro = NativeTestData.MacroBytes("甲<if([gnum4==1],女,男)>乙");
        var codexRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["AkatsukiNoteString"] = new() { [1u] = [genderMacro] },
        };
        var codex = CodexLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            codexRaw,
            fallbackRawSheets: null,
            akatsukiText: [(1u, "Branch Female"), (1u, "Branch Male")]);
        Assert.True(codex.TryResolveCodexText("Branch Female", out var femaleCn));
        Assert.True(codex.TryResolveCodexText("Branch Male", out var maleCn));
        Assert.Equal("甲女乙", femaleCn);
        Assert.Equal("甲男乙", maleCn);

        // Quest single-pass Chinese title indexing stays deterministic on duplicate titles.
        var questRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Quest"] = new()
            {
                [20u] = [Utf8("同名任務")],
                [10u] = [Utf8("同名任務")],
            },
        };
        using var quests = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [(20u, "Quest B", ""), (10u, "Quest A", "")],
            primaryRawSheets: questRaw);
        Span<uint> matchedIds = stackalloc uint[4];
        Assert.Equal(2, quests.GetQuestIdsByTitle("同名任務", matchedIds));
        Assert.Equal(10u, matchedIds[0]);
        Assert.Equal(20u, matchedIds[1]);

        // Duty resolves ContentFinderCondition col 1 fallback to col 2 once.
        var dutyRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["ContentFinderCondition"] = new() { [1u] = [Utf8(""), Utf8(""), Utf8("短名稱副本")] },
        };
        var duties = DutyLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            dutyRaw,
            englishConditions: [(1u, "Short Duty", "Short Duty")]);
        Assert.True(duties.TryResolveDutyNameById(1u, out var dutyName));
        Assert.Equal("短名稱副本", dutyName);
        Assert.True(duties.TryResolveDutyNameByEnglish("Short Duty", out var dutyByEn, out _));
        Assert.Equal("短名稱副本", dutyByEn);

        // Map falls back to placeNameEnglishById when HousingAethernet/FishingSpot enName is empty.
        var mapRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["PlaceName"] = new()
            {
                [50u] = [Utf8("海霧村碼頭")],
                [60u] = [Utf8("西拉諾西亞釣場")],
            },
        };
        var maps = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            mapRaw,
            englishPlaces: [(50u, "Mist Pier", "Mist Pier"), (60u, "Western La Noscea Spot", "")],
            englishHousingAethernets: [(1u, 50u, "")],
            englishFishingSpots: [(2u, 60u, "")]);
        Assert.True(maps.TryResolvePlaceNameByEnglish("Mist Pier", out var housingCn));
        Assert.Equal("海霧村碼頭", housingCn);
        Assert.True(maps.TryResolvePlaceNameByEnglish("Western La Noscea Spot", out var fishingCn));
        Assert.Equal("西拉諾西亞釣場", fishingCn);
    }

    private sealed class FakeSlice(int totalRows, int rowsPerCall) : ISurfaceSheetSlice
    {
        private int _done;

        public bool IsComplete => _done >= totalRows;

        public int Advance(long startTimestamp, TimeSpan budget)
        {
            var take = Math.Min(rowsPerCall, totalRows - _done);
            _done += take;
            return take;
        }
    }
}
