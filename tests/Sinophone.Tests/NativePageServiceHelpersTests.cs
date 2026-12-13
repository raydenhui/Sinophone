using System.Buffers.Binary;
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
    public void ExhSchema_HasLanguages_DistinguishesLocalizedFromAgnostic()
    {
        var localizedExh = BuildExh(languages: [1, 2, 3, 4]);
        var agnosticExh = BuildExh(languages: [0]);
        var emptyLanguagesExh = BuildExh(languages: []);

        Assert.True(ExhSchema.Parse(localizedExh).HasLanguages);
        Assert.False(ExhSchema.Parse(agnosticExh).HasLanguages);
        Assert.False(ExhSchema.Parse(emptyLanguagesExh).HasLanguages);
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
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };
        var pageAllConfig = new Configuration
        {
            Enabled = true,
            PageAllSheets = true,
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
        };

        var plainTalk = new NativeSheetRule("DefaultTalk", [NativeComponent.Talk], false);
        Assert.Equal("z", NativePageService.ResolveRuleBucket(plainTalk, bilingualConfig));
        Assert.Equal("DefaultTalk:0", NativePageService.BuildRuleKeyPart(plainTalk, bilingualConfig));

        var bilingualItem = new NativeSheetRule("Item", [NativeComponent.Items], true, BilingualStringSlots: [0, 3]);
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
            [NativeComponent.Items],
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

    private static byte[] BuildExh(int[] languages)
    {
        var bytes = new byte[32 + languages.Length * 2];
        bytes[0] = (byte)'E';
        bytes[1] = (byte)'X';
        bytes[2] = (byte)'H';
        bytes[3] = (byte)'F';
        bytes[4] = 0;
        bytes[5] = 3;
        bytes[13] = (byte)languages.Length;
        for (var i = 0; i < languages.Length; i++)
        {
            bytes[32 + i * 2] = (byte)(languages[i] >> 8);
            bytes[32 + i * 2 + 1] = (byte)languages[i];
        }

        return bytes;
    }
}
