using System.Buffers.Binary;
using Dalamud.Game;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativePageServiceHelpersTests
{
    [Fact]
    public void FormatRealErrors_ReturnsNullWhenAllSkippedEntriesAreExpected()
    {
        var skipped = new[]
        {
            "custom/002/CmnDefMasterpieceSupplyDuty_00262: no EXH",
            "ENpcBase: not in pack",
            "TerritoryType: raw row layout differs",
            "Addon: raw page 0 missing",
            "Talk: carries other rows",
        };

        Assert.Null(NativePageService.FormatRealErrors(skipped));
        Assert.Null(NativePageService.FormatRealErrors([]));
        Assert.Null(NativePageService.FormatRealErrors(null));
    }

    [Fact]
    public void FormatRealErrors_KeepsGenuineErrorsAndCapsAtSix()
    {
        var skipped = new[]
        {
            "custom/002/CmnDefMasterpieceSupplyDuty_00262: no EXH",
            "err1: write failed",
            "err2: live rows kept: bad count",
            "err3: failed",
            "err4: failed",
            "err5: failed",
            "err6: failed",
            "err7: should be truncated",
        };

        var formatted = NativePageService.FormatRealErrors(skipped);

        Assert.NotNull(formatted);
        Assert.Contains("err1: write failed", formatted);
        Assert.Contains("err6: failed", formatted);
        Assert.DoesNotContain("CmnDefMasterpieceSupplyDuty", formatted);
        Assert.DoesNotContain("err7: should be truncated", formatted);
    }

    [Fact]
    public void ShouldReportIncompletePageSet_AvoidsRedundantErrorWhenZeroPageSkipAlreadyLogged()
    {
        Assert.True(NativePageService.ShouldReportIncompletePageSet(builtPages: 1, skippedBeforeRule: 0, skippedAfterRule: 1));
        Assert.True(NativePageService.ShouldReportIncompletePageSet(builtPages: 0, skippedBeforeRule: 2, skippedAfterRule: 2));
        Assert.False(NativePageService.ShouldReportIncompletePageSet(builtPages: 0, skippedBeforeRule: 2, skippedAfterRule: 3));

        var skipped = new List<string> { "CutsceneName: raw row layout differs" };
        if (NativePageService.ShouldReportIncompletePageSet(builtPages: 0, skippedBeforeRule: 0, skippedAfterRule: skipped.Count))
            skipped.Add("CutsceneName: incomplete page set");

        Assert.Single(skipped);
        Assert.Null(NativePageService.FormatRealErrors(skipped));
    }

    [Fact]
    public void BuildRawPage_DispatchesNpcYellOutputAndFateEventWidgetFilters()
    {
        // 1. NpcYellOutput
        const int yellFixed = 12;
        const int yellOutputOffset = 8;
        var yellSchema = ExhSchema.Parse(NativeTestData.BuildExhWithColumns(
            yellFixed,
            [(0, 0), (3, 4), (3, 5), (3, 6), (3, yellOutputOffset)],
            [(1, 3)],
            1));

        static byte[] YellPayload(string text, byte flags)
        {
            var payload = NativeTestData.BuildPayload(yellFixed, [0], text);
            payload[yellOutputOffset] = flags;
            return payload;
        }

        var yellLive = NativeTestData.BuildExd(
        [
            (1u, YellPayload("Bubble only", 0x02), 0),
            (2u, YellPayload("Battle only", 0x04), 0),
            (3u, YellPayload("Both flags", 0x07), 0),
        ]);
        var yellRaw = NativeTestData.BuildExd(
        [
            (1u, YellPayload("僅氣泡", 0x02), 0),
            (2u, YellPayload("僅戰鬥", 0x04), 0),
            (3u, YellPayload("雙標記", 0x07), 0),
        ]);

        var skipped = new List<string>();
        var yellOutcome = NativePageService.BuildRawPage(
            "exd/NpcYell_1_en.exd",
            yellSchema,
            yellSchema.Pages[0],
            yellRaw,
            fallbackRawBytes: null,
            yellLive,
            static s => s,
            convertOutput: null,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.ChatBubbles,
            skipped,
            rowFilterMode: RowFilterMode.NpcYellOutput);

        Assert.False(yellOutcome.Failed);
        Assert.True(yellOutcome.Changed);
        Assert.Empty(skipped);
        Assert.Equal("僅氣泡", NativeTestData.ReadString(yellOutcome.Data, 1, yellFixed, 0));
        Assert.Equal("Battle only", NativeTestData.ReadString(yellOutcome.Data, 2, yellFixed, 0));
        Assert.Equal("雙標記", NativeTestData.ReadString(yellOutcome.Data, 3, yellFixed, 0));

        // 2. FateEventWidget
        const int fateFixed = 48;
        int[] textOffsets = [0, 4, 8, 12, 16, 20, 24, 28];
        int[] widgetOffsets = [32, 33, 34, 35, 36, 37, 38, 39];
        var cols = new List<(ushort Kind, int Offset)>(64);
        for (var i = 0; i < 48; i++)
            cols.Add((3, 40));
        for (var i = 0; i < 8; i++)
            cols.Add((3, widgetOffsets[i]));
        for (var i = 0; i < 8; i++)
            cols.Add((0, textOffsets[i]));
        var fateSchema = ExhSchema.Parse(NativeTestData.BuildExhWithColumns(fateFixed, cols.ToArray(), [(10, 1)], 1));

        byte[] FatePayload(byte[] widgets, string[] texts)
        {
            var p = NativeTestData.BuildPayload(fateFixed, textOffsets, texts);
            for (var i = 0; i < 8; i++)
                p[widgetOffsets[i]] = widgets[i];
            return p;
        }

        byte[] rowWidgets = [0, 2, 1, 3, 0, 0, 0, 0];
        var fateLive = NativeTestData.BuildExd(
        [
            (10u, FatePayload(rowWidgets, ["Talk A", "Choice B", "Talk C", "Choice D", "", "", "", ""]), 0),
        ]);
        var fateRaw = NativeTestData.BuildExd(
        [
            (10u, FatePayload(rowWidgets, ["對話A", "選項B", "對話C", "選項D", "", "", "", ""]), 0),
        ]);

        var fateOutcome = NativePageService.BuildRawPage(
            "exd/FateEvent_10_en.exd",
            fateSchema,
            fateSchema.Pages[0],
            fateRaw,
            fallbackRawBytes: null,
            fateLive,
            static s => s,
            convertOutput: null,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.Selection,
            skipped,
            rowFilterMode: RowFilterMode.FateEventWidget);

        Assert.False(fateOutcome.Failed);
        Assert.True(fateOutcome.Changed);
        Assert.Empty(skipped);
        Assert.Equal("Talk A", NativeTestData.ReadString(fateOutcome.Data, 10, fateFixed, textOffsets[0]));
        Assert.Equal("選項B", NativeTestData.ReadString(fateOutcome.Data, 10, fateFixed, textOffsets[1]));
        Assert.Equal("Talk C", NativeTestData.ReadString(fateOutcome.Data, 10, fateFixed, textOffsets[2]));
        Assert.Equal("選項D", NativeTestData.ReadString(fateOutcome.Data, 10, fateFixed, textOffsets[3]));
    }

    [Fact]
    public void BuildRawPage_UsesMergeSelectedSlots_IntersectsBilingualSlots_AndFailsClosedOnMissingLivePage()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(16, [0, 4, 8], [(100, 1)], 1));

        static byte[] Payload(uint tag, string s0, string s1, string s2)
        {
            var payload = NativeTestData.BuildPayload(16, [0, 4, 8], s0, s1, s2);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(12), tag);
            return payload;
        }

        var live = NativeTestData.BuildExd([(100u, Payload(0x12345678u, "INTERNAL_CMD", "Potion", "Restores HP."), 0)]);
        var raw = NativeTestData.BuildExd([(100u, Payload(0x87654321u, "CN_CMD", "治療藥", "恢復體力。"), 0)]);

        var skipped = new List<string>();
        var outcome = NativePageService.BuildRawPage(
            "exd/Protected_100_en.exd",
            schema,
            schema.Pages[0],
            raw,
            fallbackRawBytes: null,
            live,
            static s => s,
            convertOutput: null,
            bilingualSlots: new HashSet<int>([0, 1]),
            rowFilter: ScriptRowFilter.All,
            skipped,
            allowedStringSlots: new HashSet<int>([1, 2]));

        Assert.False(outcome.Failed);
        Assert.True(outcome.Changed);
        Assert.Empty(skipped);

        // Slot 0 is protected: stays live English without bilingual appending; fixed bytes stay live.
        // Slot 1 is allowed AND bilingual: gets "中文 (English)".
        // Slot 2 is allowed AND not bilingual: gets Chinese only.
        var row = ExdFile.Parse(outcome.Data).Rows.Single();
        Assert.Equal(0x12345678u, BinaryPrimitives.ReadUInt32BigEndian(row.Payload.AsSpan(12)));
        Assert.Equal("INTERNAL_CMD", NativeTestData.ReadString(outcome.Data, 100, 16, 0));
        Assert.Equal("治療藥 (Potion)", NativeTestData.ReadString(outcome.Data, 100, 16, 4));
        Assert.Equal("恢復體力。", NativeTestData.ReadString(outcome.Data, 100, 16, 8));

        // Empty allowedStringSlots returns live bytes unchanged when gameBytes is present.
        var emptyOutcome = NativePageService.BuildRawPage(
            "exd/Protected_100_en.exd",
            schema,
            schema.Pages[0],
            raw,
            null,
            live,
            static s => s,
            null,
            null,
            ScriptRowFilter.All,
            skipped,
            allowedStringSlots: new HashSet<int>());
        Assert.False(emptyOutcome.Failed);
        Assert.False(emptyOutcome.Changed);
        Assert.Equal(live, emptyOutcome.Data);

        // Missing gameBytes fails closed for non-null allowedStringSlots, empty allowedStringSlots, and partial rowFilter.
        var missingForSlots = NativePageService.BuildRawPage(
            "exd/Protected_100_en.exd",
            schema,
            schema.Pages[0],
            raw,
            null,
            gameBytes: null,
            static s => s,
            null,
            null,
            ScriptRowFilter.All,
            skipped,
            allowedStringSlots: new HashSet<int>([1]));
        Assert.True(missingForSlots.Failed);
        Assert.Contains("exd/Protected_100_en.exd: live page missing", skipped);

        skipped.Clear();
        var missingForEmptySlots = NativePageService.BuildRawPage(
            "exd/Protected_100_en.exd",
            schema,
            schema.Pages[0],
            raw,
            null,
            gameBytes: null,
            static s => s,
            null,
            null,
            ScriptRowFilter.All,
            skipped,
            allowedStringSlots: new HashSet<int>());
        Assert.True(missingForEmptySlots.Failed);
        Assert.Contains("exd/Protected_100_en.exd: live page missing", skipped);

        skipped.Clear();
        var missingForRowFilter = NativePageService.BuildRawPage(
            "exd/NpcYell_100_en.exd",
            schema,
            schema.Pages[0],
            raw,
            null,
            gameBytes: null,
            static s => s,
            null,
            null,
            ScriptRowFilter.BattleTalk,
            skipped,
            rowFilterMode: RowFilterMode.NpcYellOutput);
        Assert.True(missingForRowFilter.Failed);
        Assert.Contains("exd/NpcYell_100_en.exd: live page missing", skipped);
    }

    [Fact]
    public void ResolveRuleBucketAndBuildRuleKeyPart_EncodeModeFilterAndSlotsConsistently()
    {
        var bilingualConfig = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            OtherItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };
        var pageAllConfig = new Configuration
        {
            Enabled = true,
            PageAllSheets = true,
            OtherItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
        };

        var plainTalk = new NativeSheetRule("DefaultTalk", [NativeComponent.Talk], false);
        Assert.Equal("z", NativePageService.ResolveRuleBucket(plainTalk, bilingualConfig));
        Assert.Equal("DefaultTalk:0", NativePageService.BuildRuleKeyPart(plainTalk, bilingualConfig));

        var bilingualItem = new NativeSheetRule("Item", [NativeComponent.OtherItemNames], true, BilingualStringSlots: [0, 3]);
        Assert.Equal("b", NativePageService.ResolveRuleBucket(bilingualItem, bilingualConfig));
        Assert.Equal("Item:1", NativePageService.BuildRuleKeyPart(bilingualItem, bilingualConfig));

        var filteredTalk = new NativeSheetRule(
            "FateEvent",
            [NativeComponent.Talk, NativeComponent.Selection],
            false,
            RowFilter: ScriptRowFilter.Dialogue,
            FilterMode: RowFilterMode.FateEventWidget);
        Assert.Equal("f_1", NativePageService.ResolveRuleBucket(filteredTalk, bilingualConfig));
        Assert.Equal("FateEvent:0:f1", NativePageService.BuildRuleKeyPart(filteredTalk, bilingualConfig));

        // Slot-restricted bilingual rule intersects bilingual slots with allowed slots for its bucket.
        var slotItem = new NativeSheetRule(
            "CustomItem",
            [NativeComponent.OtherItemNames],
            true,
            BilingualStringSlots: [0, 3],
            AllowedStringSlots: [3, 1, 3]);
        Assert.Equal("m_b_r3f_sa_b8", NativePageService.ResolveRuleBucket(slotItem, bilingualConfig));
        Assert.Equal("CustomItem:1:sa", NativePageService.BuildRuleKeyPart(slotItem, bilingualConfig));

        // High slot indices (>= 64) use list format ":sl..." in BuildRuleKeyPart and stay valid in ResolveRuleBucket.
        var highSlotRule = new NativeSheetRule(
            "WideSheet",
            [NativeComponent.Talk],
            false,
            AllowedStringSlots: [70, 2]);
        var highBucket = NativePageService.ResolveRuleBucket(highSlotRule, bilingualConfig);
        Assert.True(NativePagePool.IsValidBucketName(highBucket));
        Assert.Equal("WideSheet:0:sl2,70", NativePageService.BuildRuleKeyPart(highSlotRule, bilingualConfig));

        // PageAllSheets collapses mode, filter, and allowed slots to Chinese full bucket "z" and plain key.
        Assert.Equal("z", NativePageService.ResolveRuleBucket(slotItem, pageAllConfig));
        Assert.Equal("CustomItem:0", NativePageService.BuildRuleKeyPart(slotItem, pageAllConfig));
        Assert.Equal("z", NativePageService.ResolveRuleBucket(filteredTalk, pageAllConfig));
        Assert.Equal("FateEvent:0", NativePageService.BuildRuleKeyPart(filteredTalk, pageAllConfig));
    }

    [Fact]
    public void IsComponentServed_RecognizesSelectionViaWarpStaticFallbacksAndScriptSheets()
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
        };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            config.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
        config.SelectionSettings.Mode = DisplayMode.NativePage;
        config.SubtitleSettings.Mode = DisplayMode.NativePage;
        config.SurfaceSettingsFor(TranslationSurface.Others).Mode = DisplayMode.NativePage;

        static bool Served(Configuration cfg, NativeComponent component, string sheet, bool complete = true, bool changed = true)
            => NativePageService.IsComponentServed(
                component,
                cfg,
                servedSheets: [sheet],
                completeSheets: complete ? [sheet] : [],
                changedSheets: changed ? [sheet] : [],
                otherSheetsWritten: 0);

        // Selection served by its PrimarySheet ("Warp") or secondary static sheets.
        Assert.True(Served(config, NativeComponent.Selection, "Warp"));
        Assert.True(Served(config, NativeComponent.Selection, "GimmickYesNo"));
        Assert.True(Served(config, NativeComponent.Selection, "CustomTalk"));
        Assert.True(Served(config, NativeComponent.Selection, "GoldSaucerTalk"));

        // Selection served by a complete+changed Selection-owned script sheet.
        Assert.True(Served(config, NativeComponent.Selection, "system/000/Example_00001"));
        Assert.True(Served(config, NativeComponent.Selection, "quest/000/Example_00001"));

        // Not served when incomplete, unchanged, owned only by non-Selection components, or disabled.
        Assert.False(Served(config, NativeComponent.Selection, "Warp", complete: false));
        Assert.False(Served(config, NativeComponent.Selection, "Warp", changed: false));
        Assert.False(Served(config, NativeComponent.Selection, "system/000/Example_00001", changed: false));
        Assert.False(Served(config, NativeComponent.Selection, "dungeon/000/Example_00001"));
        Assert.False(Served(config, NativeComponent.Selection, "Addon"));

        // Subtitles fallback via cut_scene/ script sheet and Others via otherSheetsWritten > 0.
        Assert.True(Served(config, NativeComponent.Subtitles, "cut_scene/060/VoiceMan_06000", complete: false, changed: false));
        Assert.True(NativePageService.IsComponentServed(
            NativeComponent.Others, config, [], [], [], otherSheetsWritten: 1));
        Assert.False(NativePageService.IsComponentServed(
            NativeComponent.Others, config, [], [], [], otherSheetsWritten: 0));
    }

    [Fact]
    public void ResolveRuleBucketAndBuildRuleKeyPart_HandleSlotSplitItemAndStatusRulesWithoutCollisions()
    {
        static Configuration Only(params (TranslationSurface Surface, DisplayMode Mode, bool ShowEnglish)[] entries)
        {
            var cfg = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var surface in Enum.GetValues<TranslationSurface>())
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
            foreach (var (surface, mode, showEnglish) in entries)
            {
                var pref = cfg.SurfaceSettingsFor(surface);
                pref.Mode = mode;
                pref.ShowEnglish = showEnglish;
            }

            return cfg;
        }

        static NativeSheetRule EffectiveRule(Configuration cfg, string sheet)
            => Assert.Single(NativeUiPolicy.EnabledRules(cfg), r => string.Equals(r.Sheet, sheet, StringComparison.Ordinal));

        // 1. Item: OtherItemNames=Page (bilingual) only -> slots [0,1,3] (mask 0xb), bilingual slots [0,3] (mask 0x9).
        var itemsOnlyBilingual = Only((TranslationSurface.OtherItemNames, DisplayMode.NativePage, true));
        var itemRuleNamesOnlyBi = EffectiveRule(itemsOnlyBilingual, "Item");
        Assert.Equal("m_b_r3f_sb_b9", NativePageService.ResolveRuleBucket(itemRuleNamesOnlyBi, itemsOnlyBilingual));
        Assert.Equal("Item:1:sb", NativePageService.BuildRuleKeyPart(itemRuleNamesOnlyBi, itemsOnlyBilingual));

        // 2. Item: OtherItemNames=Page (Chinese) only -> slots [0,1,3] (mask 0xb), Chinese mode.
        var itemsOnlyChinese = Only((TranslationSurface.OtherItemNames, DisplayMode.NativePage, false));
        var itemRuleNamesOnlyZh = EffectiveRule(itemsOnlyChinese, "Item");
        Assert.Equal("m_z_r3f_sb", NativePageService.ResolveRuleBucket(itemRuleNamesOnlyZh, itemsOnlyChinese));
        Assert.Equal("Item:0:sb", NativePageService.BuildRuleKeyPart(itemRuleNamesOnlyZh, itemsOnlyChinese));

        // 3. Item: OtherItemNames=Off (even with ShowEnglish=true) + ItemDescriptions=Page -> slot [2] (mask 0x4), Chinese mode!
        var itemDescOnly = Only(
            (TranslationSurface.OtherItemNames, DisplayMode.Off, true),
            (TranslationSurface.ItemDescriptions, DisplayMode.NativePage, false));
        var itemRuleDescOnly = EffectiveRule(itemDescOnly, "Item");
        Assert.Equal(NativePageTextMode.Chinese, itemRuleDescOnly.Mode(itemDescOnly));
        Assert.Equal("m_z_r3f_s4", NativePageService.ResolveRuleBucket(itemRuleDescOnly, itemDescOnly));
        Assert.Equal("Item:0:s4", NativePageService.BuildRuleKeyPart(itemRuleDescOnly, itemDescOnly));

        // 4. Item: both owners enabled -> AllowedStringSlots cleared -> reuses canonical "b" / "z" buckets.
        var itemBothBi = Only(
            (TranslationSurface.OtherItemNames, DisplayMode.NativePage, true),
            (TranslationSurface.ItemDescriptions, DisplayMode.NativePage, false));
        var itemRuleBothBi = EffectiveRule(itemBothBi, "Item");
        Assert.Equal("b", NativePageService.ResolveRuleBucket(itemRuleBothBi, itemBothBi));
        Assert.Equal("Item:1", NativePageService.BuildRuleKeyPart(itemRuleBothBi, itemBothBi));

        var itemBothZh = Only(
            (TranslationSurface.OtherItemNames, DisplayMode.NativePage, false),
            (TranslationSurface.ItemDescriptions, DisplayMode.NativePage, false));
        var itemRuleBothZh = EffectiveRule(itemBothZh, "Item");
        Assert.Equal("z", NativePageService.ResolveRuleBucket(itemRuleBothZh, itemBothZh));
        Assert.Equal("Item:0", NativePageService.BuildRuleKeyPart(itemRuleBothZh, itemBothZh));

        // 5. Status: StatusNames=Page (bilingual) only -> slot [0] (mask 0x1), bilingual slot [0] (mask 0x1).
        var statusNamesOnlyBi = Only((TranslationSurface.StatusNames, DisplayMode.NativePage, true));
        var statusRuleNamesOnlyBi = EffectiveRule(statusNamesOnlyBi, "Status");
        Assert.Equal("m_b_r3f_s1_b1", NativePageService.ResolveRuleBucket(statusRuleNamesOnlyBi, statusNamesOnlyBi));
        Assert.Equal("Status:1:s1", NativePageService.BuildRuleKeyPart(statusRuleNamesOnlyBi, statusNamesOnlyBi));

        // 6. Status: StatusNames=Off (ShowEnglish=true) + StatusDescriptions=Page -> slot [1] (mask 0x2), Chinese mode.
        var statusDescOnly = Only(
            (TranslationSurface.StatusNames, DisplayMode.Off, true),
            (TranslationSurface.StatusDescriptions, DisplayMode.NativePage, false));
        var statusRuleDescOnly = EffectiveRule(statusDescOnly, "Status");
        Assert.Equal(NativePageTextMode.Chinese, statusRuleDescOnly.Mode(statusDescOnly));
        Assert.Equal("m_z_r3f_s2", NativePageService.ResolveRuleBucket(statusRuleDescOnly, statusDescOnly));
        Assert.Equal("Status:0:s2", NativePageService.BuildRuleKeyPart(statusRuleDescOnly, statusDescOnly));

        // 7. Status: both owners enabled -> reuses canonical "b" / "z".
        var statusBothBi = Only(
            (TranslationSurface.StatusNames, DisplayMode.NativePage, true),
            (TranslationSurface.StatusDescriptions, DisplayMode.NativePage, false));
        var statusRuleBothBi = EffectiveRule(statusBothBi, "Status");
        Assert.Equal("b", NativePageService.ResolveRuleBucket(statusRuleBothBi, statusBothBi));
        Assert.Equal("Status:1", NativePageService.BuildRuleKeyPart(statusRuleBothBi, statusBothBi));

        // 8. All Item bucket variants are mutually distinct valid bucket names.
        string[] itemBuckets =
        [
            NativePageService.ResolveRuleBucket(itemRuleNamesOnlyBi, itemsOnlyBilingual),
            NativePageService.ResolveRuleBucket(itemRuleNamesOnlyZh, itemsOnlyChinese),
            NativePageService.ResolveRuleBucket(itemRuleDescOnly, itemDescOnly),
            NativePageService.ResolveRuleBucket(itemRuleBothBi, itemBothBi),
            NativePageService.ResolveRuleBucket(itemRuleBothZh, itemBothZh),
        ];
        Assert.Equal(itemBuckets.Length, itemBuckets.Distinct(StringComparer.Ordinal).Count());
        Assert.All(itemBuckets, bucket => Assert.True(NativePagePool.IsValidBucketName(bucket)));
    }

    [Fact]
    public void IsComponentServed_HandlesAllSixNewComponentsAndSharedSlotGroupGating()
    {
        static Configuration Only(params TranslationSurface[] surfaces)
        {
            var cfg = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var surface in Enum.GetValues<TranslationSurface>())
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
            foreach (var surface in surfaces)
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
            return cfg;
        }

        static bool Served(
            Configuration cfg,
            NativeComponent component,
            string sheet,
            IReadOnlyList<NativeSheetRule>? rules = null,
            bool complete = true,
            bool changed = true)
            => NativePageService.IsComponentServed(
                component,
                cfg,
                servedSheets: [sheet],
                completeSheets: complete ? [sheet] : [],
                changedSheets: changed ? [sheet] : [],
                otherSheetsWritten: 0,
                rules: rules ?? NativeUiPolicy.EnabledRules(cfg));

        // 1. QuestDetails: ContentTodo (primary), QuestCustomTodo, or complete+changed quest/ script.
        var questDetailsCfg = Only(TranslationSurface.QuestDetails);
        Assert.True(Served(questDetailsCfg, NativeComponent.QuestDetails, "ContentTodo"));
        Assert.True(Served(questDetailsCfg, NativeComponent.QuestDetails, "QuestCustomTodo"));
        Assert.True(Served(questDetailsCfg, NativeComponent.QuestDetails, "quest/000/ClsAcn001_00001"));
        Assert.False(Served(questDetailsCfg, NativeComponent.QuestDetails, "ContentTodo", complete: false));
        Assert.False(Served(questDetailsCfg, NativeComponent.QuestDetails, "ContentTodo", changed: false));
        Assert.False(Served(questDetailsCfg, NativeComponent.QuestDetails, "quest/000/ClsAcn001_00001", changed: false));
        Assert.False(Served(questDetailsCfg, NativeComponent.QuestDetails, "Quest"));
        Assert.False(Served(questDetailsCfg, NativeComponent.QuestDetails, "Fate"));
        Assert.False(Served(questDetailsCfg, NativeComponent.QuestDetails, "custom/000/Example_00001"));

        // 2. CollectibleNames: Mount (primary) or Title.
        var collectibleCfg = Only(TranslationSurface.CollectibleNames);
        Assert.True(Served(collectibleCfg, NativeComponent.CollectibleNames, "Mount"));
        Assert.True(Served(collectibleCfg, NativeComponent.CollectibleNames, "Title"));
        Assert.False(Served(collectibleCfg, NativeComponent.CollectibleNames, "Mount", changed: false));
        Assert.False(Served(collectibleCfg, NativeComponent.CollectibleNames, "ENpcResident"));

        // 3. ItemDescriptions: EventItemHelp (primary) or Item when ItemDescriptions slots are active in rules.
        var itemDescCfg = Only(TranslationSurface.ItemDescriptions);
        Assert.True(Served(itemDescCfg, NativeComponent.ItemDescriptions, "EventItemHelp"));
        Assert.True(Served(itemDescCfg, NativeComponent.ItemDescriptions, "Item"));

        var itemsOnlyCfg = Only(TranslationSurface.OtherItemNames);
        var itemsOnlyRules = NativeUiPolicy.EnabledRules(itemsOnlyCfg);
        Assert.True(Served(itemsOnlyCfg, NativeComponent.OtherItemNames, "Item", itemsOnlyRules));
        Assert.False(Served(itemsOnlyCfg, NativeComponent.ItemDescriptions, "Item", itemsOnlyRules));

        // Even if ItemDescriptions is enabled in config, an Item rule restricted to OtherItemNames slots [0,1,3] does not mark ItemDescriptions served.
        var bothItemsCfg = Only(TranslationSurface.OtherItemNames, TranslationSurface.ItemDescriptions);
        Assert.False(Served(bothItemsCfg, NativeComponent.ItemDescriptions, "Item", itemsOnlyRules));
        Assert.True(Served(bothItemsCfg, NativeComponent.ItemDescriptions, "Item", NativeUiPolicy.EnabledRules(bothItemsCfg)));

        // 4. StatusNames vs StatusDescriptions (shared primary sheet "Status"):
        //    StatusNames-only MUST NOT mark StatusDescriptions served, and vice versa.
        var statusNamesOnlyCfg = Only(TranslationSurface.StatusNames);
        var statusNamesOnlyRules = NativeUiPolicy.EnabledRules(statusNamesOnlyCfg);
        Assert.True(Served(statusNamesOnlyCfg, NativeComponent.StatusNames, "Status", statusNamesOnlyRules));
        Assert.False(Served(statusNamesOnlyCfg, NativeComponent.StatusDescriptions, "Status", statusNamesOnlyRules));

        var statusDescOnlyCfg = Only(TranslationSurface.StatusDescriptions);
        var statusDescOnlyRules = NativeUiPolicy.EnabledRules(statusDescOnlyCfg);
        Assert.False(Served(statusDescOnlyCfg, NativeComponent.StatusNames, "Status", statusDescOnlyRules));
        Assert.True(Served(statusDescOnlyCfg, NativeComponent.StatusDescriptions, "Status", statusDescOnlyRules));

        // Even with both enabled in config, a rule containing only StatusNames slot [0] must NOT mark StatusDescriptions served.
        var bothStatusCfg = Only(TranslationSurface.StatusNames, TranslationSurface.StatusDescriptions);
        Assert.True(Served(bothStatusCfg, NativeComponent.StatusNames, "Status", statusNamesOnlyRules));
        Assert.False(Served(bothStatusCfg, NativeComponent.StatusDescriptions, "Status", statusNamesOnlyRules));
        Assert.True(Served(bothStatusCfg, NativeComponent.StatusNames, "Status", NativeUiPolicy.EnabledRules(bothStatusCfg)));
        Assert.True(Served(bothStatusCfg, NativeComponent.StatusDescriptions, "Status", NativeUiPolicy.EnabledRules(bothStatusCfg)));
        Assert.False(Served(bothStatusCfg, NativeComponent.StatusNames, "Status", complete: false));
        Assert.False(Served(bothStatusCfg, NativeComponent.StatusDescriptions, "Status", changed: false));

        // 5. DutyDescriptions: ContentFinderConditionTransient (primary) or ContentsNote when active in rules.
        var dutyDescCfg = Only(TranslationSurface.DutyDescriptions);
        Assert.True(Served(dutyDescCfg, NativeComponent.DutyDescriptions, "ContentFinderConditionTransient"));
        Assert.True(Served(dutyDescCfg, NativeComponent.DutyDescriptions, "ContentsNote"));
        Assert.False(Served(dutyDescCfg, NativeComponent.DutyDescriptions, "ContentFinderCondition"));
        Assert.False(Served(dutyDescCfg, NativeComponent.DutyDescriptions, "Achievement"));

        var dutiesOnlyCfg = Only(TranslationSurface.Duties);
        var dutiesOnlyRules = NativeUiPolicy.EnabledRules(dutiesOnlyCfg);
        var bothDutiesCfg = Only(TranslationSurface.Duties, TranslationSurface.DutyDescriptions);
        Assert.False(Served(dutiesOnlyCfg, NativeComponent.DutyDescriptions, "ContentsNote", dutiesOnlyRules));
        Assert.False(Served(bothDutiesCfg, NativeComponent.DutyDescriptions, "ContentsNote", dutiesOnlyRules));
        Assert.True(Served(bothDutiesCfg, NativeComponent.DutyDescriptions, "ContentsNote", NativeUiPolicy.EnabledRules(bothDutiesCfg)));

        // 6. All v8 and v9 split components recognize primary and fallback sheets.
        (NativeComponent Component, TranslationSurface Surface, string Primary, string? Fallback)[] splitComponents =
        [
            (NativeComponent.CodexAndNotes, TranslationSurface.CodexAndNotes, "AkatsukiNoteString", "ScenarioTreeTips"),
            (NativeComponent.OverworldActivities, TranslationSurface.OverworldActivities, "Fate", "Leve"),
            (NativeComponent.Interactables, TranslationSurface.Interactables, "EObjName", null),
            (NativeComponent.MinionsAndPets, TranslationSurface.MinionsAndPets, "Companion", "Pet"),
            (NativeComponent.OtherItemNames, TranslationSurface.OtherItemNames, "Item", "EventItem"),
            (NativeComponent.ItemCategories, TranslationSurface.ItemCategories, "ItemUICategory", "Stain"),
            (NativeComponent.Shops, TranslationSurface.Shops, "GilShop", "SpecialShop"),
            (NativeComponent.CraftingLogs, TranslationSurface.CraftingLogs, "RecipeSubCategory", "NotebookDivision"),
            (NativeComponent.ActionExtraSystems, TranslationSurface.ActionExtraSystems, "BaseParam", "ClassJobCategory"),
            (NativeComponent.MapExtras, TranslationSurface.MapExtras, "ChocoboTaxiStand", "FieldMarker"),
            (NativeComponent.Voyages, TranslationSurface.Voyages, "SubmarineMap", "AirshipExplorationPoint"),
            (NativeComponent.OtherMenus, TranslationSurface.OtherMenus, "Addon", "MainCommand"),
            (NativeComponent.Guides, TranslationSurface.Guides, "HowTo", "Description"),
            (NativeComponent.DutyExtraDetails, TranslationSurface.DutyExtraDetails, "WKSMissionText", "ContentGauge"),
            (NativeComponent.Achievements, TranslationSurface.Achievements, "Achievement", null),
            (NativeComponent.CombatAndLinkedChatLog, TranslationSurface.CombatAndLinkedChatLog, "LogMessage", "LogFilter"),
            (NativeComponent.Housing, TranslationSurface.Housing, "HousingAppeal", "MJIText"),
            (NativeComponent.Portraits, TranslationSurface.Portraits, "BannerBg", "CharaCardBase"),
            (NativeComponent.GoldSaucer, TranslationSurface.GoldSaucer, "GoldSaucerArcadeMachine", "ChocoboRaceAbility"),
        ];

        foreach (var (component, surface, primary, fallback) in splitComponents)
        {
            var cfg = Only(surface);
            Assert.True(Served(cfg, component, primary));
            Assert.False(Served(cfg, component, primary, complete: false));
            Assert.False(Served(cfg, component, primary, changed: false));
            if (fallback is not null)
                Assert.True(Served(cfg, component, fallback));
        }
    }

    [Fact]
    public void ComputeEarlyInstallState_KeepsKeyDirtyOnCacheMissOrHookFailureAndCommitsOnSuccess()
    {
        var missState = NativePageService.ComputeEarlyInstallState(
            "cache-key",
            "2026.11.05.0000.0000",
            "2026.11.25.0000.0000",
            manifestLoaded: false,
            hookEnabled: false);

        Assert.True(missState.KeyDirty);
        Assert.Equal(string.Empty, missState.LastKey);
        Assert.Equal(string.Empty, missState.AttemptedKey);
        Assert.Equal(string.Empty, missState.LastRawVersion);
        Assert.Equal(string.Empty, missState.LastFallbackRawVersion);

        var hookFailedState = NativePageService.ComputeEarlyInstallState(
            "cache-key",
            "2026.11.05.0000.0000",
            "2026.11.25.0000.0000",
            manifestLoaded: true,
            hookEnabled: false);

        Assert.True(hookFailedState.KeyDirty);
        Assert.Equal(string.Empty, hookFailedState.LastKey);
        Assert.Equal(string.Empty, hookFailedState.AttemptedKey);
        Assert.Equal(string.Empty, hookFailedState.LastRawVersion);
        Assert.Equal(string.Empty, hookFailedState.LastFallbackRawVersion);

        var successState = NativePageService.ComputeEarlyInstallState(
            "cache-key",
            "2026.11.05.0000.0000",
            "2026.11.25.0000.0000",
            manifestLoaded: true,
            hookEnabled: true);

        Assert.False(successState.KeyDirty);
        Assert.Equal("cache-key", successState.LastKey);
        Assert.Equal("cache-key", successState.AttemptedKey);
        Assert.Equal("2026.11.05.0000.0000", successState.LastRawVersion);
        Assert.Equal("2026.11.25.0000.0000", successState.LastFallbackRawVersion);
    }

    [Fact]
    public void ShouldTranslateSchema_SkipsLanguageAgnosticAndStringlessSchemas()
    {
        var localizedWithString = ExhSchema.Parse(
            NativeTestData.BuildExh(8, [0], [(0, 10)], 1));
        Assert.True(NativePageService.ShouldTranslateSchema(localizedWithString));

        var agnosticBytes = NativeTestData.BuildExh(8, [0], [(0, 10)], 1);
        var langOffset = 32 + 1 * 4 + 1 * 8;
        agnosticBytes[langOffset] = 0;
        agnosticBytes[langOffset + 1] = 0;
        Assert.False(NativePageService.ShouldTranslateSchema(ExhSchema.Parse(agnosticBytes)));

        var localizedStringless = ExhSchema.Parse(
            NativeTestData.BuildExhWithColumns(8, [(3, 0), (5, 4)], [(0, 10)], 1));
        Assert.False(NativePageService.ShouldTranslateSchema(localizedStringless));

        var agnosticStringless = ExhSchema.Parse(NativeTestData.BuildExh(8, [], [(0, 10)], 0));
        Assert.False(NativePageService.ShouldTranslateSchema(agnosticStringless));
    }

    [Fact]
    public void BuildRawPage_HandlesFallbackOnly_ConvertOutput_BothNull_AndErrorRecording()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 1)], 1));
        var fallbackCn = NativeTestData.BuildExd([(100u, NativeTestData.BuildPayload(12, [0, 4], "简体", "冒险者"), 0)]);
        var live = NativeTestData.BuildExd([(100u, NativeTestData.BuildPayload(12, [0, 4], "Simple", "Adventurer"), 0)]);
        var skipped = new List<string>();

        static string ToTc(string s) => ChineseConverter.Convert(s, ChineseConversion.SimplifiedToTraditional);
        static string ToCn(string s) => ChineseConverter.Convert(s, ChineseConversion.TraditionalToSimplified);

        // 1. Both primary and fallback null -> Failed.
        var bothNull = NativePageService.BuildRawPage(
            "exd/Item_100_en.exd", schema, schema.Pages[0],
            primaryRawBytes: null, fallbackRawBytes: null, live, ToTc, null, null, ScriptRowFilter.All, skipped);
        Assert.True(bothNull.Failed);

        // 2. Fallback-only (primary null) converts fallback via ConvertRawPage.
        var fbOnly = NativePageService.BuildRawPage(
            "exd/Item_100_en.exd", schema, schema.Pages[0],
            primaryRawBytes: null, fallbackRawBytes: fallbackCn, live, ToTc, null, null, ScriptRowFilter.All, skipped);
        Assert.False(fbOnly.Failed);
        Assert.Equal("簡體", NativeTestData.ReadString(fbOnly.Data, 100, 12, 0));
        Assert.Equal("冒險者", NativeTestData.ReadString(fbOnly.Data, 100, 12, 4));

        // 3. Primary + convertOutput applies user output conversion.
        var primaryTc = NativeTestData.BuildExd([(100u, NativeTestData.BuildPayload(12, [0, 4], "繁體", "冒險者"), 0)]);
        var outConverted = NativePageService.BuildRawPage(
            "exd/Item_100_en.exd", schema, schema.Pages[0],
            primaryTc, null, live, ToTc, convertOutput: ToCn, bilingualSlots: null, ScriptRowFilter.All, skipped);
        Assert.False(outConverted.Failed);
        Assert.Equal("繁体", NativeTestData.ReadString(outConverted.Data, 100, 12, 0));
        Assert.Equal("冒险者", NativeTestData.ReadString(outConverted.Data, 100, 12, 4));

        // 4. FillEmptyCells and BuildBilingualFromRaw errors are recorded in skipped (failing open with data).
        skipped.Clear();
        var liveTooManyRows = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "Simple", "Adventurer"), 0),
            (101u, NativeTestData.BuildPayload(12, [0, 4], "Extra", "Row"), 0),
        ]);
        var errorLogged = NativePageService.BuildRawPage(
            "exd/Item_100_en.exd", schema, new ExhPage(100, 1),
            primaryTc, null, liveTooManyRows, ToTc, null, new HashSet<int>([0]), ScriptRowFilter.All, skipped);
        Assert.False(errorLogged.Failed);
        Assert.Contains(skipped, static s => s.Contains("live rows kept:", StringComparison.Ordinal));
        Assert.Contains(skipped, static s => s.Contains("bilingual skipped:", StringComparison.Ordinal));

        // 5. CN primary + S2T output conversion + TC fallback (convertFallback: null) keeps TC fallback verbatim.
        var cnPrimary = NativeTestData.BuildExd([(100u, NativeTestData.BuildPayload(12, [0, 4], "简体", ""), 0)]);
        var tcFallback = NativeTestData.BuildExd([(100u, NativeTestData.BuildPayload(12, [0, 4], "繁體", "皇后在台前宣布"), 0)]);
        var merged = NativePageService.BuildRawPage(
            "exd/Item_100_en.exd", schema, schema.Pages[0],
            cnPrimary, tcFallback, live, convertFallback: null, convertOutput: ToTc, bilingualSlots: null, ScriptRowFilter.All, skipped);
        Assert.False(merged.Failed);
        Assert.Equal("簡體", NativeTestData.ReadString(merged.Data, 100, 12, 0));
        Assert.Equal("皇后在台前宣布", NativeTestData.ReadString(merged.Data, 100, 12, 4));

        var fbOnlyNullConv = NativePageService.BuildRawPage(
            "exd/Item_100_en.exd", schema, schema.Pages[0],
            primaryRawBytes: null, fallbackRawBytes: tcFallback, live, convertFallback: null, convertOutput: ToTc, bilingualSlots: null, ScriptRowFilter.All, skipped);
        Assert.False(fbOnlyNullConv.Failed);
        Assert.Equal("皇后在台前宣布", NativeTestData.ReadString(fbOnlyNullConv.Data, 100, 12, 4));
    }

    [Fact]
    public void BuildEnvironmentKeyAndBuildKey_ChangeWithEveryInputDimension()
    {
        static Configuration BaseConfig()
        {
            var cfg = new Configuration
            {
                Enabled = true,
                NativeUiEnabled = true,
                Variant = ChineseVariant.Traditional,
                Conversion = ChineseConversion.None,
                UseFallbackVariant = false,
            };
            foreach (var surface in Enum.GetValues<TranslationSurface>())
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
            cfg.TalkSettings.Mode = DisplayMode.NativePage;
            return cfg;
        }

        var cfg = BaseConfig();
        var baseEnv = NativePageService.BuildEnvironmentKey("7.4", cfg, "2026.11.05", "", ClientLanguage.English);

        Assert.NotEqual(baseEnv, NativePageService.BuildEnvironmentKey("7.5", cfg, "2026.11.05", "", ClientLanguage.English));
        Assert.NotEqual(baseEnv, NativePageService.BuildEnvironmentKey("7.4", cfg, "2026.11.12", "", ClientLanguage.English));
        Assert.NotEqual(baseEnv, NativePageService.BuildEnvironmentKey("7.4", cfg, "2026.11.05", "2026.11.25", ClientLanguage.English));
        Assert.NotEqual(baseEnv, NativePageService.BuildEnvironmentKey("7.4", cfg, "2026.11.05", "", ClientLanguage.Japanese));

        var cnCfg = BaseConfig();
        cnCfg.Variant = ChineseVariant.Simplified;
        Assert.NotEqual(baseEnv, NativePageService.BuildEnvironmentKey("7.4", cnCfg, "2026.11.05", "", ClientLanguage.English));

        var convCfg = BaseConfig();
        convCfg.Conversion = ChineseConversion.TraditionalToSimplified;
        Assert.NotEqual(baseEnv, NativePageService.BuildEnvironmentKey("7.4", convCfg, "2026.11.05", "", ClientLanguage.English));

        var baseRules = NativeUiPolicy.EnabledRules(cfg);
        var baseKey = NativePageService.BuildKey(cfg, baseRules, baseEnv);

        var withOthers = BaseConfig();
        withOthers.SurfaceSettingsFor(TranslationSurface.Others).Mode = DisplayMode.NativePage;
        Assert.NotEqual(baseKey, NativePageService.BuildKey(withOthers, NativeUiPolicy.EnabledRules(withOthers), baseEnv));

        var withSelection = BaseConfig();
        withSelection.SelectionSettings.Mode = DisplayMode.NativePage;
        Assert.NotEqual(baseKey, NativePageService.BuildKey(withSelection, NativeUiPolicy.EnabledRules(withSelection), baseEnv));

        var pageAll = BaseConfig();
        pageAll.PageAllSheets = true;
        Assert.NotEqual(baseKey, NativePageService.BuildKey(pageAll, NativeUiPolicy.EnabledRules(pageAll), baseEnv));
    }

    [Fact]
    public void IsComponentServed_CoversRemainingDedicatedComponentsAndPageAllSheets()
    {
        (NativeComponent Component, TranslationSurface Surface, string PrimarySheet)[] dedicated =
        [
            (NativeComponent.Talk, TranslationSurface.Talk, "DefaultTalk"),
            (NativeComponent.BattleTalk, TranslationSurface.BattleTalk, "NpcYell"),
            (NativeComponent.ChatBubbles, TranslationSurface.ChatBubbles, "Balloon"),
            (NativeComponent.Quests, TranslationSurface.Quests, "Quest"),
            (NativeComponent.Names, TranslationSurface.Nameplates, "ENpcResident"),
            (NativeComponent.Actions, TranslationSurface.Actions, "Action"),
            (NativeComponent.ActionDescriptions, TranslationSurface.ActionDescriptions, "ActionTransient"),
            (NativeComponent.Map, TranslationSurface.Map, "PlaceName"),
            (NativeComponent.OtherMenus, TranslationSurface.OtherMenus, "Addon"),
            (NativeComponent.CombatAndLinkedChatLog, TranslationSurface.CombatAndLinkedChatLog, "LogMessage"),
            (NativeComponent.Social, TranslationSurface.Social, "Emote"),
        ];

        foreach (var (component, surface, primarySheet) in dedicated)
        {
            var cfg = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var s in Enum.GetValues<TranslationSurface>())
                cfg.SurfaceSettingsFor(s).Mode = DisplayMode.Off;
            cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
            var rules = NativeUiPolicy.EnabledRules(cfg);

            Assert.True(NativePageService.IsComponentServed(
                component, cfg, [primarySheet], [primarySheet], [primarySheet], 0, rules));
            Assert.False(NativePageService.IsComponentServed(
                component, cfg, [primarySheet], [], [primarySheet], 0, rules));
            Assert.False(NativePageService.IsComponentServed(
                component, cfg, [primarySheet], [primarySheet], [], 0, rules));
        }

        // Under PageAllSheets, a shared slot-group sheet serves both owners even with narrow rules.
        var pageAll = new Configuration { Enabled = true, NativeUiEnabled = false, PageAllSheets = true };
        var pageAllRules = NativeUiPolicy.EnabledRules(pageAll);
        Assert.True(NativePageService.IsComponentServed(
            NativeComponent.StatusDescriptions, pageAll, ["Status"], ["Status"], ["Status"], 0, pageAllRules));
    }

    [Fact]
    public void ResolveActiveRawVersions_ExcludesUnloadedPrimaryAndUnavailableFallback()
    {
        var neither = NativePageService.ResolveActiveRawVersions(
            hasPrimarySource: false,
            primaryVersion: "2026.11.05",
            isFallbackReady: false,
            fallbackVersion: "2026.11.25");
        Assert.Equal(string.Empty, neither.PrimaryVersion);
        Assert.Equal(string.Empty, neither.FallbackVersion);

        var primaryOnly = NativePageService.ResolveActiveRawVersions(
            hasPrimarySource: true,
            primaryVersion: "2026.11.05",
            isFallbackReady: false,
            fallbackVersion: "2026.11.25");
        Assert.Equal("2026.11.05", primaryOnly.PrimaryVersion);
        Assert.Equal(string.Empty, primaryOnly.FallbackVersion);

        var both = NativePageService.ResolveActiveRawVersions(
            hasPrimarySource: true,
            primaryVersion: "2026.11.05",
            isFallbackReady: true,
            fallbackVersion: "2026.11.25");
        Assert.Equal("2026.11.05", both.PrimaryVersion);
        Assert.Equal("2026.11.25", both.FallbackVersion);

        // Cache key changes once fallback actually becomes ready instead of colliding with fallback-less pages.
        var cfg = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            Variant = ChineseVariant.Traditional,
            UseFallbackVariant = true,
        };
        var envWithoutFallback = NativePageService.BuildEnvironmentKey(
            "7.4", cfg, primaryOnly.PrimaryVersion, primaryOnly.FallbackVersion, ClientLanguage.English);
        var envWithFallback = NativePageService.BuildEnvironmentKey(
            "7.4", cfg, both.PrimaryVersion, both.FallbackVersion, ClientLanguage.English);
        Assert.NotEqual(envWithoutFallback, envWithFallback);
    }

    [Fact]
    public void SnapshotPrepareConfiguration_IsolatesBackgroundPrepareFromLiveConfigMutations()
    {
        var live = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            Variant = ChineseVariant.Traditional,
            Conversion = ChineseConversion.None,
            UseFallbackVariant = true,
            StoryPages = StoryPagePolicy.All,
            PageSensitiveSheets = true,
            PageAllSheets = false,
        };
        live.ItemNameSettings.Mode = DisplayMode.NativePage;
        live.ItemNameSettings.ShowEnglish = true;
        live.TalkSettings.Mode = DisplayMode.NativePage;

        var snapshot = NativePageService.SnapshotPrepareConfiguration(live);

        // Mutate every relevant live field after snapshotting.
        live.Enabled = false;
        live.NativeUiEnabled = false;
        live.Variant = ChineseVariant.Simplified;
        live.Conversion = ChineseConversion.TraditionalToSimplified;
        live.UseFallbackVariant = false;
        live.StoryPages = StoryPagePolicy.None;
        live.PageSensitiveSheets = false;
        live.PageAllSheets = true;
        live.ItemNameSettings.Mode = DisplayMode.Off;
        live.ItemNameSettings.ShowEnglish = false;
        live.TalkSettings.Mode = DisplayMode.Overlay;

        Assert.True(snapshot.Enabled);
        Assert.True(snapshot.NativeUiEnabled);
        Assert.Equal(ChineseVariant.Traditional, snapshot.Variant);
        Assert.Equal(ChineseConversion.None, snapshot.Conversion);
        Assert.True(snapshot.UseFallbackVariant);
        Assert.Equal(StoryPagePolicy.All, snapshot.StoryPages);
        Assert.True(snapshot.PageSensitiveSheets);
        Assert.False(snapshot.PageAllSheets);
        Assert.Equal(DisplayMode.NativePage, snapshot.ItemNameSettings.Mode);
        Assert.True(snapshot.ItemNameSettings.ShowEnglish);
        Assert.Equal(DisplayMode.NativePage, snapshot.TalkSettings.Mode);
    }

    [Fact]
    public void TrySaveAndVerifyManifest_RejectsEmptyRoutesAndSaveFailures()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"sinophone-manifest-{Guid.NewGuid():N}");
        try
        {
            var pool = new NativePagePool(tempRoot);
            Assert.True(pool.ChineseCache.Write("exd/Item_0_en.exd", [1, 2, 3, 4]));
            Assert.True(pool.ChineseCache.TryGetPath("exd/Item_0_en.exd", out var pageFile));

            // 1. Valid manifest with a real route succeeds and resolves the route path.
            var validManifest = new ActivePageManifest
            {
                Key = "full-key",
                FormatVersion = 1,
                Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["exd/Item_0_en.exd"] = NativePagePool.RelativePoolPath(NativePagePool.BucketChinese, "exd/Item_0_en.exd"),
                },
            };
            Assert.True(NativePageService.TrySaveAndVerifyManifest(
                pool, "full-key", 1, validManifest, out var resolved));
            Assert.Single(resolved);
            Assert.Equal(pageFile, resolved["exd/Item_0_en.exd"]);

            // 2. Manifest with zero routes fails verification.
            var emptyManifest = new ActivePageManifest
            {
                Key = "empty-key",
                FormatVersion = 1,
                Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            };
            Assert.False(NativePageService.TrySaveAndVerifyManifest(
                pool, "empty-key", 1, emptyManifest, out var emptyResolved));
            Assert.Empty(emptyResolved);

            // 3. Save failure (blocking file at configs directory path) returns false.
            var blockedRoot = Path.Combine(tempRoot, "blocked");
            Directory.CreateDirectory(blockedRoot);
            File.WriteAllText(Path.Combine(blockedRoot, "configs"), "blocker");
            var blockedPool = new NativePagePool(blockedRoot);
            Assert.False(NativePageService.TrySaveAndVerifyManifest(
                blockedPool, "full-key", 1, validManifest, out var blockedResolved));
            Assert.Empty(blockedResolved);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ShouldPreferCrossPatchForPrimary_CoversNonScriptSheetsWithMatchingStringColumns()
    {
        // Global Item schema has 200 rows; trailing TC Item schema has 180 rows but identical string column indices.
        var targetItem = ExhSchema.Parse(NativeTestData.BuildExhWithColumns(
            fixedSize: 16,
            columns: [(0, 0), (3, 12), (0, 4), (0, 8)],
            pages: [(0, 200)],
            1));
        var trailingTcItem = ExhSchema.Parse(NativeTestData.BuildExhWithColumns(
            fixedSize: 16,
            columns: [(0, 0), (3, 12), (0, 4), (0, 8)],
            pages: [(0, 180)],
            1));
        var shiftedTcItem = ExhSchema.Parse(NativeTestData.BuildExhWithColumns(
            fixedSize: 16,
            columns: [(3, 12), (0, 0), (0, 4), (0, 8)],
            pages: [(0, 180)],
            1));

        Assert.True(NativePageService.HasMatchingStringColumnIndices(targetItem, trailingTcItem));
        Assert.False(NativePageService.HasMatchingStringColumnIndices(targetItem, shiftedTcItem));

        // Non-script sheet: prefers cross-patch when primary raw is incompatible, string column indices match, and fallback is compatible.
        Assert.True(NativePageService.ShouldPreferCrossPatchForPrimary(
            "Item", targetItem, trailingTcItem, primaryRawCompatible: false, fallbackRawCompatible: true));

        // Does NOT prefer cross-patch when primary string columns shifted, fallback is incompatible, or primary is already compatible.
        Assert.False(NativePageService.ShouldPreferCrossPatchForPrimary(
            "Item", targetItem, shiftedTcItem, primaryRawCompatible: false, fallbackRawCompatible: true));
        Assert.False(NativePageService.ShouldPreferCrossPatchForPrimary(
            "Item", targetItem, trailingTcItem, primaryRawCompatible: false, fallbackRawCompatible: false));
        Assert.False(NativePageService.ShouldPreferCrossPatchForPrimary(
            "Item", targetItem, trailingTcItem, primaryRawCompatible: true, fallbackRawCompatible: true));
        Assert.False(NativePageService.ShouldPreferCrossPatchForPrimary(
            "Item", targetItem, primarySchema: null, primaryRawCompatible: false, fallbackRawCompatible: true));

        // Script sheet still prefers cross-patch whenever primary is incompatible and has a schema (even without fallback).
        Assert.True(NativePageService.ShouldPreferCrossPatchForPrimary(
            "quest/000/Example_00001", targetItem, trailingTcItem, primaryRawCompatible: false, fallbackRawCompatible: false));
    }

    [Fact]
    public void ComputeRequiresRestart_PreservesStickyRebuildFlagAndDetectsKeyMismatch()
    {
        Assert.False(NativePageService.ComputeRequiresRestart(rebuiltSinceStartup: false, "same", "same"));
        Assert.True(NativePageService.ComputeRequiresRestart(rebuiltSinceStartup: false, "changed", "same"));
        Assert.True(NativePageService.ComputeRequiresRestart(rebuiltSinceStartup: true, "same", "same"));
        Assert.True(NativePageService.ComputeRequiresRestart(rebuiltSinceStartup: true, "changed", "same"));
    }

    [Fact]
    public async Task NativePagePoolQueue_EnforcesStrictFifoOrderAcrossFaultsAndCancellation()
    {
        var queue = new NativePagePoolQueue();
        var events = new List<string>();
        var releaseA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enteredA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Task A simulates a cancelled Prepare whose finally writes pool.SaveIndex before yielding.
        var taskA = queue.EnqueueAsync(async () =>
        {
            enteredA.SetResult();
            await releaseA.Task.ConfigureAwait(false);
            try
            {
                events.Add("A-body");
                throw new InvalidOperationException("simulated fault");
            }
            finally
            {
                events.Add("A-finally");
            }
        });

        await enteredA.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Task C simulates RequestPreparation()/Clear() queued while A is still running.
        var taskC = queue.Enqueue(() => events.Add("C-clear"));
        // Task B simulates StartPreparation() queued immediately after Clear().
        var taskB = queue.Enqueue(() => events.Add("B-prepare"));

        releaseA.SetResult();
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await taskA);
        await Task.WhenAll(taskC, taskB).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["A-body", "A-finally", "C-clear", "B-prepare"], events);
    }

    [Fact]
    public void NativeRawPageSource_ReadSheetStrings_HonorsCancellationToken()
    {
        var exh = NativeTestData.BuildExh(8, [0, 4], [(0, 10)], 1);
        var exd = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "a", "b"), 0),
        ]);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Test.exh"] = exh,
            ["exd/Test_0_chs.exd"] = exd,
        };
        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "chs");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => source.ReadSheetStrings("Test", cts.Token));
        Assert.Throws<OperationCanceledException>(() => source.ReadSheetStringsByColumnIndex("Test", cts.Token));
    }

    [Fact]
    public void PathDescriptorValidation_RejectsPathsAtOrAbove260Chars_AndReportsRealError()
    {
        var shortRoot = Path.Combine(Path.GetTempPath(), "s");
        var shortCache = new NativePageCache(shortRoot);
        Assert.True(NativePageService.ValidateCachePathsFitDescriptor(shortCache, ["exd/Item_0_en.exd"], out var shortOffender));
        Assert.Null(shortOffender);

        var longRoot = Path.Combine(Path.GetTempPath(), new string('a', 120), new string('b', 120));
        var longCache = new NativePageCache(longRoot);
        Assert.False(NativePageService.ValidateCachePathsFitDescriptor(longCache, ["exd/Item_0_en.exd"], out var longOffender));
        Assert.Equal("exd/Item_0_en.exd", longOffender);

        Assert.True(NativePageService.AllRoutesFitDescriptor(new Dictionary<string, string>
        {
            ["exd/Item_0_en.exd"] = new string('x', 259),
        }));
        Assert.False(NativePageService.AllRoutesFitDescriptor(new Dictionary<string, string>
        {
            ["exd/Item_0_en.exd"] = new string('x', 260),
        }));

        var skipped = new[] { $"Item: local cache path exceeds {Sinophone.Fonts.FontPackFiles.MaxLocalPathLength - 1} characters" };
        Assert.NotNull(NativePageService.FormatRealErrors(skipped));
    }
}
