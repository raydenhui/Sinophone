using System.Buffers.Binary;
using Sinophone.Native;

namespace Sinophone.Tests;

public class ExdPageBuilderTests
{
    [Fact]
    public void FillEmptyCellsTakesTheGameTextOnlyWhereTheRawPageIsEmpty()
    {
        // A newer client adds windows the CN/TC client does not have. An empty cell draws nothing,
        // so the live text fills it while every Chinese cell stays byte for byte.
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 1)], 1));
        var gamePage = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "Name", "Text"), 0),
        ]);
        var rawPage = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "名稱", ""), 0),
        ]);

        var result = ExdPageBuilder.FillEmptyCells(rawPage, gamePage, schema);

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(1, result.PatchedCells);
        Assert.Equal("名稱", NativeTestData.ReadString(result.Data, 100, 12, 0));
        Assert.Equal("Text", NativeTestData.ReadString(result.Data, 100, 12, 4));
    }

    [Fact]
    public void FillEmptyCellsKeepsTheRawPageWhenNothingIsEmpty()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 1)], 1));
        var gamePage = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "Name", "Text"), 0),
        ]);
        var rawPage = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "名稱", "文字"), 0),
        ]);

        var result = ExdPageBuilder.FillEmptyCells(rawPage, gamePage, schema);

        Assert.False(result.Changed);
        Assert.Equal(rawPage, result.Data);
    }

    [Fact]
    public void FillEmptyCellsAddsARowTheRawPageLacks()
    {
        // A newer client adds a row the CN/TC page does not have. Keeping only the raw rows
        // makes the game's lookup miss the row, and the window draws nothing.
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 2)], 1));
        var gamePage = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "Name", "Text"), 0),
            (101u, NativeTestData.BuildPayload(12, [0, 4], "Extra", "More"), 0),
        ]);
        var rawPage = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "名稱", ""), 0),
        ]);

        var result = ExdPageBuilder.FillEmptyCells(rawPage, gamePage, schema, new ExhPage(100, 2));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(1, result.PatchedCells);
        Assert.Equal(1, result.AddedRows);
        Assert.Equal([100u, 101u], ExdFile.Parse(result.Data).Rows.Select(row => row.Key));
        Assert.Equal("名稱", NativeTestData.ReadString(result.Data, 100, 12, 0));
        Assert.Equal("Text", NativeTestData.ReadString(result.Data, 100, 12, 4));
        Assert.Equal("Extra", NativeTestData.ReadString(result.Data, 101, 12, 0));
        Assert.Equal("More", NativeTestData.ReadString(result.Data, 101, 12, 4));
    }

    [Fact]
    public void FillEmptyCellsInsertsAMissingRowInKeyOrder()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 3)], 1));
        var gamePage = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "Name", "Text"), 0),
            (101u, NativeTestData.BuildPayload(12, [0, 4], "Middle", "English"), 0),
            (102u, NativeTestData.BuildPayload(12, [0, 4], "Last", "Text"), 0),
        ]);
        var rawPage = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "名稱", "文字"), 0),
            (102u, NativeTestData.BuildPayload(12, [0, 4], "末尾", "文字"), 0),
        ]);

        var result = ExdPageBuilder.FillEmptyCells(rawPage, gamePage, schema, new ExhPage(100, 3));

        Assert.Null(result.Error);
        Assert.Equal(1, result.AddedRows);
        Assert.Equal([100u, 101u, 102u], ExdFile.Parse(result.Data).Rows.Select(row => row.Key));
        Assert.Equal("Middle", NativeTestData.ReadString(result.Data, 101, 12, 0));
        Assert.Equal("末尾", NativeTestData.ReadString(result.Data, 102, 12, 0));
    }

    [Fact]
    public void FillEmptyCellsKeepsTheRawPageWhenTheMergeDoesNotFitThePage()
    {
        // Adding a live row must not make the page carry more rows than the live EXH promises:
        // the game sizes its page row resolver from that count.
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 2)], 1));
        var gamePage = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "Name", "Text"), 0),
            (101u, NativeTestData.BuildPayload(12, [0, 4], "Middle", "English"), 0),
            (102u, NativeTestData.BuildPayload(12, [0, 4], "Last", "Text"), 0),
        ]);
        var rawPage = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "名稱", "文字"), 0),
            (101u, NativeTestData.BuildPayload(12, [0, 4], "中間", "文字"), 0),
        ]);

        var result = ExdPageBuilder.FillEmptyCells(rawPage, gamePage, schema, new ExhPage(100, 2));

        Assert.NotNull(result.Error);
        Assert.False(result.Changed);
        Assert.Equal(rawPage, result.Data);
    }

    private static readonly int[] Offsets = [0, 4];

    private static byte[] OriginalPage()
        => NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(12, Offsets, "hello", "world"), 0),
            (20u, NativeTestData.BuildPayload(12, Offsets, "second", "row"), 2),
        ]);

    private static ExhSchema Schema()
        => ExhSchema.Parse(NativeTestData.BuildExh(12, Offsets, [(10, 0)], 1));

    [Fact]
    public void PatchFromRawStringsReplacesTheCellsAndKeepsThePageReadable()
    {
        var raw = NativeTestData.BuildRawStrings(
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.PatchFromRawStrings(OriginalPage(), Schema(), raw, null);

        Assert.True(result.Changed);
        Assert.Null(result.Error);
        Assert.Equal(2, result.PatchedCells);
        Assert.Equal("你好", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("世界", NativeTestData.ReadString(result.Data, 10, 12, 4));
        Assert.Equal("row", NativeTestData.ReadString(result.Data, 20, 12, 4));
    }

    [Fact]
    public void PatchFromRawStringsBilingualModeKeepsTheEnglishInBrackets()
    {
        var raw = NativeTestData.BuildRawStrings(
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.PatchFromRawStrings(
            OriginalPage(),
            Schema(),
            raw,
            null,
            mode: NativePageTextMode.Bilingual);

        Assert.Equal("你好 (hello)", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("世界 (world)", NativeTestData.ReadString(result.Data, 10, 12, 4));
    }

    [Fact]
    public void PatchFromRawStringsBilingualModeLeavesAMaskAlone()
    {
        var page = NativeTestData.BuildExd(
            [(10u, NativeTestData.BuildPayload(12, Offsets, "???", "world"), 0)]);
        var raw = NativeTestData.BuildRawStrings(
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.PatchFromRawStrings(
            page,
            Schema(),
            raw,
            null,
            mode: NativePageTextMode.Bilingual);

        Assert.Equal("你好", NativeTestData.ReadString(result.Data, 10, 12, 0));
    }

    [Fact]
    public void PatchFromRawStringsKeepsBytesThatAreNotStringPointers()
    {
        var original = OriginalPage();
        var row = ExdFile.Parse(original).Rows.Single(row => row.Key == 10);
        BinaryPrimitives.WriteUInt32BigEndian(row.Payload.AsSpan(8), 0xDEADBEEF);

        var page = NativeTestData.BuildExd([(10u, row.Payload, 0)]);
        var raw = NativeTestData.BuildRawStrings(
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.PatchFromRawStrings(page, Schema(), raw, null);
        var patched = ExdFile.Parse(result.Data).Rows.Single();

        Assert.Equal(0xDEADBEEF, BinaryPrimitives.ReadUInt32BigEndian(patched.Payload.AsSpan(8)));
    }

    [Fact]
    public void PatchFromRawStringsLeavesAColumnMissingFromRawStrings()
    {
        var raw = NativeTestData.BuildRawStrings(
            new Dictionary<uint, string[]> { [10] = ["你好"] });

        var result = ExdPageBuilder.PatchFromRawStrings(OriginalPage(), Schema(), raw, null);

        Assert.Equal("你好", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("world", NativeTestData.ReadString(result.Data, 10, 12, 4));
    }

    [Fact]
    public void PatchFromRawStringsDoesNotRebuildWhenNothingChanged()
    {
        var original = OriginalPage();
        var raw = NativeTestData.BuildRawStrings(
            new Dictionary<uint, string[]> { [10] = ["hello", "world"] });

        var result = ExdPageBuilder.PatchFromRawStrings(original, Schema(), raw, null);

        Assert.False(result.Changed);
        Assert.Equal(original, result.Data);
    }

    [Fact]
    public void PatchFromRawStringsFillsUntranslatedCellsFromFallbackAndConvertsFallback()
    {
        var primary = NativeTestData.BuildRawStrings(
            new Dictionary<uint, string[]> { [10] = ["日本語だけ", "世界"] });
        var fallback = NativeTestData.BuildRawStrings(
            new Dictionary<uint, string[]> { [10] = ["简体补全", "备用"] });

        var result = ExdPageBuilder.PatchFromRawStrings(
            OriginalPage(),
            Schema(),
            primary,
            fallback,
            convertFallback: text => text == "简体补全" ? "繁體補全" : text);

        Assert.True(result.Changed);
        Assert.Equal("繁體補全", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("世界", NativeTestData.ReadString(result.Data, 10, 12, 4));
    }

    [Fact]
    public void PatchFromRawStringsReturnsTheOriginalForABadPage()
    {
        var original = OriginalPage();
        var raw = NativeTestData.BuildRawStrings(
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.PatchFromRawStrings(original[..^4], Schema(), raw, null);

        Assert.False(result.Changed);
        Assert.NotNull(result.Error);
        Assert.Equal(original[..^4], result.Data);
    }

    [Fact]
    public void PatchFromRawStringsAppliesBilingualOnlyToAllowedSlots()
    {
        var raw = NativeTestData.BuildRawStrings(
            new Dictionary<uint, string[]> { [10] = ["亞克特爾天然水", "在亞克特爾樹海採集到的天然水。"] });

        var result = ExdPageBuilder.PatchFromRawStrings(
            OriginalPage(),
            Schema(),
            raw,
            null,
            mode: NativePageTextMode.Bilingual,
            allowedStringSlots: new HashSet<int>([0, 1]),
            bilingualStringSlots: new HashSet<int>([0]));

        Assert.True(result.Changed);
        Assert.Null(result.Error);
        Assert.Equal("亞克特爾天然水 (hello)", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("在亞克特爾樹海採集到的天然水。", NativeTestData.ReadString(result.Data, 10, 12, 4));
    }

    [Fact]
    public void BuildBilingualFromRawCombinesPrimaryWithGameEnglishForSelectedSlots()
    {
        var schema = Schema();
        var chinese = NativeTestData.BuildExd([(10u, NativeTestData.BuildPayload(12, Offsets, "亞克特爾天然水", "說明文字"), 0)]);
        var game = NativeTestData.BuildExd([(10u, NativeTestData.BuildPayload(12, Offsets, "Yak T'el Spring Water", "Clear spring water."), 0)]);

        var result = ExdPageBuilder.BuildBilingualFromRaw(
            chinese,
            game,
            schema,
            bilingualStringSlots: new HashSet<int>([0]));

        Assert.True(result.Changed);
        Assert.Null(result.Error);
        Assert.Equal("亞克特爾天然水 (Yak T'el Spring Water)", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("說明文字", NativeTestData.ReadString(result.Data, 10, 12, 4));
    }

    [Fact]
    public void FillEmptyCells_KeepsLiveOnlyRowsAndDropsExtraRawRows_OnSparsePage()
    {
        var schema = Schema();
        var sparsePage = new ExhPage(0, 1000);

        // Live global page has sparse keys 0, 10, 500 (500 = global-only Configuration Sharing).
        var live = NativeTestData.BuildExd([
            (0u, NativeTestData.BuildPayload(12, [0, 4], "Title", "Sub"), 0),
            (10u, NativeTestData.BuildPayload(12, [0, 4], "English", "Fallback"), 0),
            (500u, NativeTestData.BuildPayload(12, [0, 4], "Configuration Sharing", "Share settings"), 0),
        ]);

        // Raw CN/TC page has keys 0, 10 (second cell empty), and CN-only extra key 250; lacks 500.
        var raw = NativeTestData.BuildExd([
            (0u, NativeTestData.BuildPayload(12, [0, 4], "標題", "副標"), 0),
            (10u, NativeTestData.BuildPayload(12, [0, 4], "中文", ""), 0),
            (250u, NativeTestData.BuildPayload(12, [0, 4], "國服獨有", "ignored"), 0),
        ]);

        var result = ExdPageBuilder.FillEmptyCells(raw, live, schema, sparsePage);

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(1, result.AddedRows);
        Assert.Equal(1, result.PatchedCells);

        var parsed = ExdFile.Parse(result.Data);
        Assert.Equal([0u, 10u, 500u], parsed.Rows.Select(static r => r.Key).ToArray());
        Assert.Equal("標題", NativeTestData.ReadString(result.Data, 0, 12, 0));
        Assert.Equal("中文", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("Fallback", NativeTestData.ReadString(result.Data, 10, 12, 4));
        Assert.Equal("Configuration Sharing", NativeTestData.ReadString(result.Data, 500, 12, 0));
    }

    [Fact]
    public void FillEmptyCells_FailsOpen_WhenRawPageIsCorrupt()
    {
        var corrupt = new byte[] { 1, 2, 3, 4 };
        var result = ExdPageBuilder.FillEmptyCells(corrupt, OriginalPage(), Schema(), new ExhPage(10, 2));

        Assert.False(result.Changed);
        Assert.NotNull(result.Error);
        Assert.Equal(corrupt, result.Data);
    }

    [Fact]
    public void ConvertRawPage_ConvertsAllStringColumns()
    {
        var schema = Schema();
        var raw = NativeTestData.BuildExd([
            (10u, NativeTestData.BuildPayload(12, [0, 4], "简体", "冒险者"), 0),
        ]);

        var result = ExdPageBuilder.ConvertRawPage(
            raw,
            schema,
            static text => text.Replace("简", "簡").Replace("体", "體").Replace("险", "險"));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(2, result.PatchedCells);
        Assert.Equal("簡體", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("冒險者", NativeTestData.ReadString(result.Data, 10, 12, 4));
    }

    [Fact]
    public void MergeFallbackRaw_FillsUntranslatedCellsAndMissingRows_WithConvertedFallback()
    {
        var schema = Schema();
        // Primary (TC) has row 10 with Chinese col0 + English untranslated col1, and lacks row 11.
        var primary = NativeTestData.BuildExd([
            (10u, NativeTestData.BuildPayload(12, [0, 4], "繁體標題", "Untranslated English"), 0),
        ]);
        // Fallback (CN) has row 10 (both Simplified Chinese) and row 11 (new patch content).
        var fallback = NativeTestData.BuildExd([
            (10u, NativeTestData.BuildPayload(12, [0, 4], "简体标题", "简体说明"), 0),
            (11u, NativeTestData.BuildPayload(12, [0, 4], "新版本", "冒险者"), 0),
        ]);

        var result = ExdPageBuilder.MergeFallbackRaw(
            primary,
            fallback,
            schema,
            static text => text.Replace("简", "簡").Replace("体", "體").Replace("说", "說").Replace("险", "險"));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(1, result.PatchedCells);
        Assert.Equal(1, result.AddedRows);
        // Primary Chinese cell stays untouched; untranslated cell and missing row take converted fallback.
        Assert.Equal("繁體標題", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("簡體說明", NativeTestData.ReadString(result.Data, 10, 12, 4));
        Assert.Equal("新版本", NativeTestData.ReadString(result.Data, 11, 12, 0));
        Assert.Equal("冒險者", NativeTestData.ReadString(result.Data, 11, 12, 4));
    }

    [Fact]
    public void MergeFallbackRaw_IgnoresUntranslatedFallback_AndFailsOpenOnCorruptFallback()
    {
        var schema = Schema();
        var primary = NativeTestData.BuildExd([
            (10u, NativeTestData.BuildPayload(12, [0, 4], "EnglishOnly", ""), 0),
        ]);
        var fallback = NativeTestData.BuildExd([
            (10u, NativeTestData.BuildPayload(12, [0, 4], "StillEnglish", "ひらがな"), 0),
        ]);

        var unchanged = ExdPageBuilder.MergeFallbackRaw(primary, fallback, schema, static s => s);
        Assert.Null(unchanged.Error);
        Assert.False(unchanged.Changed);

        var corrupt = ExdPageBuilder.MergeFallbackRaw(primary, [1, 2, 3], schema, static s => s);
        Assert.False(corrupt.Changed);
        Assert.NotNull(corrupt.Error);
        Assert.Equal(primary, corrupt.Data);
    }

    [Fact]
    public void MergeFallbackRaw_WithNullConverter_KeepsFallbackBytesVerbatim()
    {
        var schema = Schema();
        var primary = NativeTestData.BuildExd([
            (10u, NativeTestData.BuildPayload(12, [0, 4], "中文", ""), 0),
        ]);
        var fallback = NativeTestData.BuildExd([
            (10u, NativeTestData.BuildPayload(12, [0, 4], "繁體", "皇后在台前"), 0),
            (11u, NativeTestData.BuildPayload(12, [0, 4], "宣布", "台前"), 0),
        ]);

        var merged = ExdPageBuilder.MergeFallbackRaw(primary, fallback, schema, convertFallback: null);
        Assert.Null(merged.Error);
        Assert.True(merged.Changed);
        Assert.Equal("皇后在台前", NativeTestData.ReadString(merged.Data, 10, 12, 4));
        Assert.Equal("宣布", NativeTestData.ReadString(merged.Data, 11, 12, 0));
        Assert.Equal("台前", NativeTestData.ReadString(merged.Data, 11, 12, 4));
    }

    [Fact]
    public void PatchFromRawStrings_DoesNotRunConvertOutputOnFallbackCells()
    {
        var schema = Schema();
        var page = NativeTestData.BuildExd([
            (10u, NativeTestData.BuildPayload(12, [0, 4], "Primary", "Fallback"), 0),
        ]);
        var primary = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]>
        {
            [10] = ["简体", ""],
        });
        var fallback = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]>
        {
            [10] = ["ignore", "台前"],
        });

        var result = ExdPageBuilder.PatchFromRawStrings(
            page,
            schema,
            primary,
            fallback,
            convertFallback: null,
            convertOutput: static s => s.Replace("简", "簡").Replace("体", "體").Replace("台", "臺"));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal("簡體", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("台前", NativeTestData.ReadString(result.Data, 10, 12, 4));
    }

    // MergeSelectedSlots

    [Fact]
    public void MergeSelectedSlots_PreservesFixedBytesAndProtectedSlots_AndFallsBackWhenRawCellEmpty()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(16, [0, 4, 8], [(100, 3)], 1));

        static byte[] RowPayload(uint tag, string s0, string s1, string s2)
        {
            var payload = NativeTestData.BuildPayload(16, [0, 4, 8], s0, s1, s2);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(12), tag);
            return payload;
        }

        var gamePage = NativeTestData.BuildExd(
        [
            (100u, RowPayload(0x11223344u, "OPCODE_A", "Open Label", "Fallback Text"), 0),
            (101u, RowPayload(0x55667788u, "OPCODE_B", "Only In Live", "Live Note"), 0),
            (102u, RowPayload(0x99AABBCCu, "OPCODE_C", "Already Same", "Already Same"), 0),
        ]);

        var rawPage = NativeTestData.BuildExd(
        [
            // Raw modifies slot 0 (protected), translates slot 1 (allowed), leaves slot 2 empty (allowed).
            (100u, RowPayload(0xDEADBEEFu, "CN_OPCODE_A", "開放標籤", ""), 0),
            (102u, RowPayload(0xCAFEBABEu, "CN_OPCODE_C", "Already Same", "Already Same"), 0),
        ]);

        var result = ExdPageBuilder.MergeSelectedSlots(
            rawPage,
            gamePage,
            schema,
            allowedStringSlots: new HashSet<int>([1, 2]),
            expectedPage: new ExhPage(100, 3));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(1, result.PatchedCells);
        Assert.Equal(1, result.AddedRows);

        // Fixed bytes and protected slot 0 keep live client bytes; allowed slot 1 patches; empty raw slot 2 keeps live.
        var parsedRow100 = ExdFile.Parse(result.Data).Rows.Single(r => r.Key == 100);
        Assert.Equal(0x11223344u, BinaryPrimitives.ReadUInt32BigEndian(parsedRow100.Payload.AsSpan(12)));
        Assert.Equal("OPCODE_A", NativeTestData.ReadString(result.Data, 100, 16, 0));
        Assert.Equal("開放標籤", NativeTestData.ReadString(result.Data, 100, 16, 4));
        Assert.Equal("Fallback Text", NativeTestData.ReadString(result.Data, 100, 16, 8));

        // Missing raw row 101 stays intact from live page.
        Assert.Equal("Only In Live", NativeTestData.ReadString(result.Data, 101, 16, 4));

        // Row 102 had only protected slot 0 differing, so it stays unchanged with live fixed bytes.
        var parsedRow102 = ExdFile.Parse(result.Data).Rows.Single(r => r.Key == 102);
        Assert.Equal(0x99AABBCCu, BinaryPrimitives.ReadUInt32BigEndian(parsedRow102.Payload.AsSpan(12)));
        Assert.Equal("OPCODE_C", NativeTestData.ReadString(result.Data, 102, 16, 0));
    }

    [Fact]
    public void MergeSelectedSlots_HandlesEmptyAllowedSetAndExpectedPageMismatch()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 1)], 1));
        var gamePage = NativeTestData.BuildExd([(100u, NativeTestData.BuildPayload(12, [0, 4], "A", "B"), 0)]);
        var rawPage = NativeTestData.BuildExd([(100u, NativeTestData.BuildPayload(12, [0, 4], "甲", "乙"), 0)]);

        var empty = ExdPageBuilder.MergeSelectedSlots(rawPage, gamePage, schema, new HashSet<int>());
        Assert.Null(empty.Error);
        Assert.False(empty.Changed);
        Assert.Equal(gamePage, empty.Data);

        var badExpected = ExdPageBuilder.MergeSelectedSlots(
            rawPage,
            gamePage,
            schema,
            new HashSet<int>([0]),
            expectedPage: new ExhPage(200, 1));
        Assert.NotNull(badExpected.Error);
        Assert.False(badExpected.Changed);
        Assert.Equal(gamePage, badExpected.Data);
    }

    // NpcYell OutputType row filtering

    private const int NpcYellFixedSize = 12;
    private const int NpcYellOutputOffset = 8;

    private static ExhSchema BuildNpcYellSchema(ushort col4Kind = 3, bool includeCol4 = true)
    {
        (ushort Kind, int Offset)[] cols = includeCol4
            ? [(0, 0), (3, 4), (3, 5), (3, 6), (col4Kind, NpcYellOutputOffset)]
            : [(0, 0), (3, 4), (3, 5), (3, 6)];
        return ExhSchema.Parse(NativeTestData.BuildExhWithColumns(NpcYellFixedSize, cols, [(1, 6)], 1));
    }

    private static byte[] BuildNpcYellPayload(string text, byte outputType)
    {
        var payload = NativeTestData.BuildPayload(NpcYellFixedSize, [0], text);
        payload[NpcYellOutputOffset] = outputType;
        return payload;
    }

    [Fact]
    public void NpcYellRowFiltering_SplitsBalloonBattleTalkAndCombinedFlags_AndFailsClosedOnBadSchema()
    {
        var schema = BuildNpcYellSchema();
        var live = NativeTestData.BuildExd(
        [
            (1u, BuildNpcYellPayload("Log only", 0x01), 0),
            (2u, BuildNpcYellPayload("Balloon 0x02", 0x02), 0),
            (3u, BuildNpcYellPayload("Log+Balloon 0x03", 0x03), 0),
            (4u, BuildNpcYellPayload("BattleTalk 0x04", 0x04), 0),
            (5u, BuildNpcYellPayload("Log+BattleTalk 0x05", 0x05), 0),
            (6u, BuildNpcYellPayload("All flags 0x07", 0x07), 0),
        ]);
        var raw = NativeTestData.BuildExd(
        [
            (1u, BuildNpcYellPayload("僅日誌", 0x01), 0),
            (2u, BuildNpcYellPayload("氣泡2", 0x02), 0),
            (3u, BuildNpcYellPayload("氣泡3", 0x03), 0),
            (4u, BuildNpcYellPayload("戰鬥對話4", 0x04), 0),
            (5u, BuildNpcYellPayload("戰鬥對話5", 0x05), 0),
            (6u, BuildNpcYellPayload("雙標記7", 0x07), 0),
        ]);

        Assert.True(ExdPageBuilder.HasMatchingNpcYellRow(live, schema, ScriptRowFilter.ChatBubbles));
        Assert.True(ExdPageBuilder.HasMatchingNpcYellRow(live, schema, ScriptRowFilter.BattleTalk));
        Assert.False(ExdPageBuilder.HasMatchingNpcYellRow(live, schema, ScriptRowFilter.Dialogue));
        Assert.False(ExdPageBuilder.HasMatchingNpcYellRow(live, schema, ScriptRowFilter.None));
        Assert.True(ExdPageBuilder.HasMatchingNpcYellRow(live, schema, ScriptRowFilter.All));

        var bubblesOnly = ExdPageBuilder.FilterNpcYellRows(
            raw, live, schema, ScriptRowFilter.ChatBubbles, new ExhPage(1, 6));
        Assert.Null(bubblesOnly.Error);
        Assert.True(bubblesOnly.Changed);
        Assert.Equal(3, bubblesOnly.PatchedCells);
        Assert.Equal("Log only", NativeTestData.ReadString(bubblesOnly.Data, 1, NpcYellFixedSize, 0));
        Assert.Equal("氣泡2", NativeTestData.ReadString(bubblesOnly.Data, 2, NpcYellFixedSize, 0));
        Assert.Equal("氣泡3", NativeTestData.ReadString(bubblesOnly.Data, 3, NpcYellFixedSize, 0));
        Assert.Equal("BattleTalk 0x04", NativeTestData.ReadString(bubblesOnly.Data, 4, NpcYellFixedSize, 0));
        Assert.Equal("Log+BattleTalk 0x05", NativeTestData.ReadString(bubblesOnly.Data, 5, NpcYellFixedSize, 0));
        Assert.Equal("雙標記7", NativeTestData.ReadString(bubblesOnly.Data, 6, NpcYellFixedSize, 0));

        var battleOnly = ExdPageBuilder.FilterNpcYellRows(
            raw, live, schema, ScriptRowFilter.BattleTalk, new ExhPage(1, 6));
        Assert.Null(battleOnly.Error);
        Assert.True(battleOnly.Changed);
        Assert.Equal(3, battleOnly.PatchedCells);
        Assert.Equal("Log only", NativeTestData.ReadString(battleOnly.Data, 1, NpcYellFixedSize, 0));
        Assert.Equal("Balloon 0x02", NativeTestData.ReadString(battleOnly.Data, 2, NpcYellFixedSize, 0));
        Assert.Equal("Log+Balloon 0x03", NativeTestData.ReadString(battleOnly.Data, 3, NpcYellFixedSize, 0));
        Assert.Equal("戰鬥對話4", NativeTestData.ReadString(battleOnly.Data, 4, NpcYellFixedSize, 0));
        Assert.Equal("戰鬥對話5", NativeTestData.ReadString(battleOnly.Data, 5, NpcYellFixedSize, 0));
        Assert.Equal("雙標記7", NativeTestData.ReadString(battleOnly.Data, 6, NpcYellFixedSize, 0));

        // Missing or wrong-kind EXH col 4 fails closed.
        var missingCol4 = BuildNpcYellSchema(includeCol4: false);
        var wrongKindCol4 = BuildNpcYellSchema(col4Kind: 6);
        Assert.False(ExdPageBuilder.HasMatchingNpcYellRow(live, missingCol4, ScriptRowFilter.BattleTalk));
        Assert.False(ExdPageBuilder.HasMatchingNpcYellRow(live, wrongKindCol4, ScriptRowFilter.BattleTalk));

        var failedMissing = ExdPageBuilder.FilterNpcYellRows(raw, live, missingCol4, ScriptRowFilter.BattleTalk);
        Assert.NotNull(failedMissing.Error);
        Assert.False(failedMissing.Changed);
        Assert.Equal(live, failedMissing.Data);

        var failedWrongKind = ExdPageBuilder.FilterNpcYellRows(raw, live, wrongKindCol4, ScriptRowFilter.BattleTalk);
        Assert.NotNull(failedWrongKind.Error);
        Assert.False(failedWrongKind.Changed);
        Assert.Equal(live, failedWrongKind.Data);
    }

    // FateEvent per-cell WidgetType filtering

    private const int FateEventFixedSize = 48;
    private static readonly int[] FateEventTextOffsets = [0, 4, 8, 12, 16, 20, 24, 28];
    private static readonly int[] FateEventWidgetOffsets = [32, 33, 34, 35, 36, 37, 38, 39];

    private static ExhSchema BuildFateEventSchema(ushort widgetKind = 3, int textSlotCount = 8)
    {
        var cols = new List<(ushort Kind, int Offset)>(56 + textSlotCount);
        for (var i = 0; i < 48; i++)
            cols.Add((3, 40)); // filler fixed columns 0..47
        for (var i = 0; i < 8; i++)
            cols.Add((widgetKind, FateEventWidgetOffsets[i])); // EXH cols 48..55: WidgetType[0..7]
        for (var i = 0; i < textSlotCount; i++)
            cols.Add((0, FateEventTextOffsets[i])); // EXH cols 56..63: Text[0..7]

        return ExhSchema.Parse(NativeTestData.BuildExhWithColumns(FateEventFixedSize, cols.ToArray(), [(10, 2)], 1));
    }

    private static byte[] BuildFateEventPayload(byte[] widgetTypes, string[] texts)
    {
        var payload = NativeTestData.BuildPayload(FateEventFixedSize, FateEventTextOffsets, texts);
        for (var i = 0; i < 8; i++)
            payload[FateEventWidgetOffsets[i]] = widgetTypes[i];
        return payload;
    }

    [Fact]
    public void FateEventCellFiltering_FiltersPerCellByWidgetType_AndFailsClosedOnSchemaMismatch()
    {
        var schema = BuildFateEventSchema();

        // Row 10 mixes Dialogue widgets (0, 1), Selection widgets (2, 3), and an unknown widget (4) in one row.
        // Row 11 has matching widget 2 but empty text on slot 0 (must not trigger HasMatchingFateEventRow by itself).
        byte[] widgets10 = [0, 1, 2, 3, 4, 0, 2, 0];
        var live = NativeTestData.BuildExd(
        [
            (10u, BuildFateEventPayload(widgets10, ["Talk 0", "Talk 1", "Choice 2", "Choice 3", "Other 4", "", "", ""]), 0),
            (11u, BuildFateEventPayload([2, 0, 0, 0, 0, 0, 0, 0], ["", "", "", "", "", "", "", ""]), 0),
        ]);
        var raw = NativeTestData.BuildExd(
        [
            (10u, BuildFateEventPayload(widgets10, ["對話0", "對話1", "選項2", "選項3", "其他4", "", "", ""]), 0),
            (11u, BuildFateEventPayload([2, 0, 0, 0, 0, 0, 0, 0], ["", "", "", "", "", "", "", ""]), 0),
        ]);

        Assert.True(ExdPageBuilder.HasMatchingFateEventRow(live, schema, ScriptRowFilter.Dialogue));
        Assert.True(ExdPageBuilder.HasMatchingFateEventRow(live, schema, ScriptRowFilter.Selection));
        Assert.False(ExdPageBuilder.HasMatchingFateEventRow(live, schema, ScriptRowFilter.Quest));

        // Empty-only page returns false for HasMatchingFateEventRow even when widgetType matches.
        var emptyOnlyLive = NativeTestData.BuildExd(
        [
            (11u, BuildFateEventPayload([2, 0, 0, 0, 0, 0, 0, 0], ["", "", "", "", "", "", "", ""]), 0),
        ]);
        Assert.False(ExdPageBuilder.HasMatchingFateEventRow(emptyOnlyLive, schema, ScriptRowFilter.Selection));

        // Dialogue only patches slots 0 & 1 (WidgetType 0, 1) while leaving slots 2, 3, 4 English.
        var dialogue = ExdPageBuilder.FilterFateEventCells(
            raw, live, schema, ScriptRowFilter.Dialogue, new ExhPage(10, 2));
        Assert.Null(dialogue.Error);
        Assert.True(dialogue.Changed);
        Assert.Equal(2, dialogue.PatchedCells);
        Assert.Equal("對話0", NativeTestData.ReadString(dialogue.Data, 10, FateEventFixedSize, FateEventTextOffsets[0]));
        Assert.Equal("對話1", NativeTestData.ReadString(dialogue.Data, 10, FateEventFixedSize, FateEventTextOffsets[1]));
        Assert.Equal("Choice 2", NativeTestData.ReadString(dialogue.Data, 10, FateEventFixedSize, FateEventTextOffsets[2]));
        Assert.Equal("Choice 3", NativeTestData.ReadString(dialogue.Data, 10, FateEventFixedSize, FateEventTextOffsets[3]));
        Assert.Equal("Other 4", NativeTestData.ReadString(dialogue.Data, 10, FateEventFixedSize, FateEventTextOffsets[4]));

        // Selection only patches slots 2 & 3 (WidgetType 2, 3), and allowedStringSlots restricts further to slot 2.
        var selectionSlot2 = ExdPageBuilder.FilterFateEventCells(
            raw, live, schema, ScriptRowFilter.Selection, new ExhPage(10, 2), allowedStringSlots: new HashSet<int>([0, 2]));
        Assert.Null(selectionSlot2.Error);
        Assert.True(selectionSlot2.Changed);
        Assert.Equal(1, selectionSlot2.PatchedCells);
        Assert.Equal("Talk 0", NativeTestData.ReadString(selectionSlot2.Data, 10, FateEventFixedSize, FateEventTextOffsets[0]));
        Assert.Equal("選項2", NativeTestData.ReadString(selectionSlot2.Data, 10, FateEventFixedSize, FateEventTextOffsets[2]));
        Assert.Equal("Choice 3", NativeTestData.ReadString(selectionSlot2.Data, 10, FateEventFixedSize, FateEventTextOffsets[3]));

        // Schema mismatches fail closed.
        var wrongWidgetKind = BuildFateEventSchema(widgetKind: 6);
        var wrongTextCount = BuildFateEventSchema(textSlotCount: 7);
        var shiftedTextIndices = ExhSchema.Parse(NativeTestData.BuildExh(FateEventFixedSize, FateEventTextOffsets, [(10, 2)], 1));

        Assert.False(ExdPageBuilder.HasMatchingFateEventRow(live, wrongWidgetKind, ScriptRowFilter.Dialogue));
        Assert.False(ExdPageBuilder.HasMatchingFateEventRow(live, wrongTextCount, ScriptRowFilter.Dialogue));
        Assert.False(ExdPageBuilder.HasMatchingFateEventRow(live, shiftedTextIndices, ScriptRowFilter.Dialogue));

        var failed = ExdPageBuilder.FilterFateEventCells(raw, live, wrongWidgetKind, ScriptRowFilter.Dialogue);
        Assert.NotNull(failed.Error);
        Assert.False(failed.Changed);
        Assert.Equal(live, failed.Data);
    }

    // PatchFromRawStrings with NpcYellOutput, FateEventWidget, and allowedStringSlots

    [Fact]
    public void PatchFromRawStrings_SupportsNpcYellOutput_FateEventWidget_AndAllowedStringSlots()
    {
        // 1. NpcYellOutput works on a 1-string-column schema and filters by col 4 OutputType.
        var yellSchema = BuildNpcYellSchema();
        var yellLive = NativeTestData.BuildExd(
        [
            (1u, BuildNpcYellPayload("Bubble yell", 0x02), 0),
            (2u, BuildNpcYellPayload("Battle yell", 0x04), 0),
            (3u, BuildNpcYellPayload("Both yell", 0x07), 0),
        ]);
        var yellRaw = new Dictionary<uint, Dictionary<int, byte[]>>
        {
            [1] = new() { [0] = System.Text.Encoding.UTF8.GetBytes("氣泡喊話") },
            [2] = new() { [0] = System.Text.Encoding.UTF8.GetBytes("戰鬥喊話") },
            [3] = new() { [0] = System.Text.Encoding.UTF8.GetBytes("雙向喊話") },
        };

        var yellPatched = ExdPageBuilder.PatchFromRawStrings(
            yellLive,
            yellSchema,
            yellRaw,
            null,
            scriptRowFilter: ScriptRowFilter.BattleTalk,
            rowFilterMode: RowFilterMode.NpcYellOutput);
        Assert.Null(yellPatched.Error);
        Assert.True(yellPatched.Changed);
        Assert.Equal("Bubble yell", NativeTestData.ReadString(yellPatched.Data, 1, NpcYellFixedSize, 0));
        Assert.Equal("戰鬥喊話", NativeTestData.ReadString(yellPatched.Data, 2, NpcYellFixedSize, 0));
        Assert.Equal("雙向喊話", NativeTestData.ReadString(yellPatched.Data, 3, NpcYellFixedSize, 0));

        // Missing col 4 fails closed in PatchFromRawStrings too.
        var badYell = ExdPageBuilder.PatchFromRawStrings(
            yellLive,
            BuildNpcYellSchema(includeCol4: false),
            yellRaw,
            null,
            scriptRowFilter: ScriptRowFilter.BattleTalk,
            rowFilterMode: RowFilterMode.NpcYellOutput);
        Assert.NotNull(badYell.Error);
        Assert.False(badYell.Changed);

        // 2. FateEventWidget filters per cell and honors allowedStringSlots.
        var fateSchema = BuildFateEventSchema();
        var fateLive = NativeTestData.BuildExd(
        [
            (10u, BuildFateEventPayload([0, 1, 2, 3, 0, 0, 0, 0], ["Talk 0", "Talk 1", "Choice 2", "Choice 3", "", "", "", ""]), 0),
        ]);
        var fateRaw = new Dictionary<uint, Dictionary<int, byte[]>>
        {
            [10] = new()
            {
                [56] = System.Text.Encoding.UTF8.GetBytes("對話0"),
                [57] = System.Text.Encoding.UTF8.GetBytes("對話1"),
                [58] = System.Text.Encoding.UTF8.GetBytes("選項2"),
                [59] = System.Text.Encoding.UTF8.GetBytes("選項3"),
            },
        };

        var fatePatched = ExdPageBuilder.PatchFromRawStrings(
            fateLive,
            fateSchema,
            fateRaw,
            null,
            allowedStringSlots: new HashSet<int>([0, 2]),
            scriptRowFilter: ScriptRowFilter.Selection,
            rowFilterMode: RowFilterMode.FateEventWidget);
        Assert.Null(fatePatched.Error);
        Assert.True(fatePatched.Changed);
        Assert.Equal(1, fatePatched.PatchedCells);
        Assert.Equal("Talk 0", NativeTestData.ReadString(fatePatched.Data, 10, FateEventFixedSize, FateEventTextOffsets[0]));
        Assert.Equal("選項2", NativeTestData.ReadString(fatePatched.Data, 10, FateEventFixedSize, FateEventTextOffsets[2]));
        Assert.Equal("Choice 3", NativeTestData.ReadString(fatePatched.Data, 10, FateEventFixedSize, FateEventTextOffsets[3]));

        // 3. Empty allowedStringSlots returns unchanged without error.
        var emptyAllowed = ExdPageBuilder.PatchFromRawStrings(
            OriginalPage(),
            Schema(),
            NativeTestData.BuildRawStrings(new Dictionary<uint, string[]> { [10] = ["你好", "世界"] }),
            null,
            allowedStringSlots: new HashSet<int>());
        Assert.Null(emptyAllowed.Error);
        Assert.False(emptyAllowed.Changed);
        Assert.Equal(OriginalPage(), emptyAllowed.Data);
    }

    [Fact]
    public void BuildBilingualFromRaw_HandlesMasksIdenticalEmptyMacrosAndErrors()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, Offsets, [(10, 4)], 1));
        byte[] macro = [0x02, 0x10, 0x01, 0x03];
        var cnWithMacro = System.Text.Encoding.UTF8.GetBytes("中文").Concat(macro).ToArray();
        var enWithMacro = System.Text.Encoding.UTF8.GetBytes("Name").Concat(macro).ToArray();

        var raw = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(12, Offsets, "神秘人", "相同"), 0),
            (11u, NativeTestData.BuildPayload(12, Offsets, "省略", ""), 0),
            (12u, NativeTestData.BuildPayloadBytes(12, Offsets, cnWithMacro, System.Text.Encoding.UTF8.GetBytes("無英文")), 0),
        ]);
        var game = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(12, Offsets, "???", "相同"), 0),
            (11u, NativeTestData.BuildPayload(12, Offsets, "…", "EmptyCn"), 0),
            (12u, NativeTestData.BuildPayloadBytes(12, Offsets, enWithMacro, []), 0),
        ]);

        // Empty bilingual slot set returns raw unchanged.
        var noSlots = ExdPageBuilder.BuildBilingualFromRaw(raw, game, schema, new HashSet<int>());
        Assert.Null(noSlots.Error);
        Assert.False(noSlots.Changed);
        Assert.Equal(raw, noSlots.Data);

        var result = ExdPageBuilder.BuildBilingualFromRaw(raw, game, schema, new HashSet<int>([0, 1]), new ExhPage(10, 4));
        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(1, result.PatchedCells);
        // Masked "???" and "…", identical "相同", empty Chinese, and empty English all stay uncombined.
        Assert.Equal("神秘人", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("相同", NativeTestData.ReadString(result.Data, 10, 12, 4));
        Assert.Equal("省略", NativeTestData.ReadString(result.Data, 11, 12, 0));
        Assert.Equal("", NativeTestData.ReadString(result.Data, 11, 12, 4));
        // Macro-bearing Chinese + macro-bearing English combine validly with macros intact.
        var combinedBytes = NativeTestData.ReadBytes(result.Data, 12, 12, 0);
        Assert.True(NativeSeString.TryValidate(combinedBytes, out var macroCount));
        Assert.Equal(2, macroCount);
        Assert.Equal("無英文", NativeTestData.ReadString(result.Data, 12, 12, 4));

        // Expected page window mismatch and corrupt input fail open cleanly.
        var badWindow = ExdPageBuilder.BuildBilingualFromRaw(raw, game, schema, new HashSet<int>([0]), new ExhPage(500, 1));
        Assert.NotNull(badWindow.Error);
        Assert.False(badWindow.Changed);
        Assert.Equal(raw, badWindow.Data);

        var corrupt = ExdPageBuilder.BuildBilingualFromRaw([1, 2, 3], game, schema, new HashSet<int>([0]));
        Assert.NotNull(corrupt.Error);
        Assert.False(corrupt.Changed);
    }

    [Fact]
    public void ConvertRawPageAndMergeFallbackRaw_PreserveBinaryMacrosWithOpenCcAndSortInsertedRows()
    {
        var schema = Schema();
        byte[] macro = [0x02, 0x10, 0x01, 0x03];
        var cnMacroCell = System.Text.Encoding.UTF8.GetBytes("简体")
            .Concat(macro)
            .Concat(System.Text.Encoding.UTF8.GetBytes("冒险者"))
            .ToArray();
        var expectedTcMacroCell = System.Text.Encoding.UTF8.GetBytes("簡體")
            .Concat(macro)
            .Concat(System.Text.Encoding.UTF8.GetBytes("冒險者"))
            .ToArray();

        static string ToTc(string s) => Sinophone.Data.ChineseConverter.Convert(s, Sinophone.ChineseConversion.SimplifiedToTraditional);

        var cnOnly = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayloadBytes(12, Offsets, cnMacroCell, System.Text.Encoding.UTF8.GetBytes("说明")), 0),
        ]);

        var converted = ExdPageBuilder.ConvertRawPage(cnOnly, schema, ToTc);
        Assert.Null(converted.Error);
        Assert.True(converted.Changed);
        Assert.Equal(expectedTcMacroCell, NativeTestData.ReadBytes(converted.Data, 10, 12, 0));
        Assert.Equal("說明", NativeTestData.ReadString(converted.Data, 10, 12, 4));

        // Primary has rows 10 and 20; fallback adds row 5 (before), row 15 (between), and fills untranslated cell on 10.
        var primary = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(12, Offsets, "繁體", "English"), 0),
            (20u, NativeTestData.BuildPayload(12, Offsets, "結尾", "文字"), 0),
        ]);
        var fallback = NativeTestData.BuildExd(
        [
            (5u, NativeTestData.BuildPayloadBytes(12, Offsets, cnMacroCell, System.Text.Encoding.UTF8.GetBytes("开头")), 0),
            (10u, NativeTestData.BuildPayloadBytes(12, Offsets, System.Text.Encoding.UTF8.GetBytes("简体"), cnMacroCell), 0),
            (15u, NativeTestData.BuildPayload(12, Offsets, "中间", "补全"), 0),
        ]);

        var merged = ExdPageBuilder.MergeFallbackRaw(primary, fallback, schema, ToTc);
        Assert.Null(merged.Error);
        Assert.True(merged.Changed);
        Assert.Equal(2, merged.AddedRows);
        Assert.Equal(1, merged.PatchedCells);
        Assert.Equal([5u, 10u, 15u, 20u], ExdFile.Parse(merged.Data).Rows.Select(static r => r.Key));
        Assert.Equal(expectedTcMacroCell, NativeTestData.ReadBytes(merged.Data, 5, 12, 0));
        Assert.Equal("繁體", NativeTestData.ReadString(merged.Data, 10, 12, 0));
        Assert.Equal(expectedTcMacroCell, NativeTestData.ReadBytes(merged.Data, 10, 12, 4));
        Assert.Equal("中間", NativeTestData.ReadString(merged.Data, 15, 12, 0));

        // Corrupt primary fails open cleanly.
        var corruptPrimary = ExdPageBuilder.MergeFallbackRaw([1, 2, 3], fallback, schema, ToTc);
        Assert.NotNull(corruptPrimary.Error);
        Assert.False(corruptPrimary.Changed);
    }

    [Fact]
    public void PatchFromRawStrings_AppliesConvertOutput_SkipsInvalidSeStrings_AndPreservesMultiSubRows()
    {
        var schema = Schema();
        var subRowPayload = new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88 };
        var page = NativeTestData.BuildExd(
        [
            (10u, 1, NativeTestData.BuildPayload(12, Offsets, "hello", "world"), 0),
            (20u, 3, subRowPayload, 0),
        ]);

        var raw = new Dictionary<uint, Dictionary<int, byte[]>>
        {
            [10] = new()
            {
                [0] = System.Text.Encoding.UTF8.GetBytes("简体中文"),
                [1] = [0x02, 0x10, 0x05, 0x01], // broken SeString macro (missing terminator)
            },
            [20] = new()
            {
                [0] = System.Text.Encoding.UTF8.GetBytes("不應覆蓋"),
            },
        };

        var result = ExdPageBuilder.PatchFromRawStrings(
            page,
            schema,
            raw,
            null,
            convertOutput: static s => Sinophone.Data.ChineseConverter.Convert(s, Sinophone.ChineseConversion.SimplifiedToTraditional));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(1, result.PatchedCells);
        Assert.Equal(2, result.SkippedCells); // 1 invalid SeString cell + 1 SubRowCount != 1 row
        Assert.Equal("簡體中文", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("world", NativeTestData.ReadString(result.Data, 10, 12, 4));
        var preserved = ExdFile.Parse(result.Data).Rows.Single(r => r.Key == 20);
        Assert.Equal((ushort)3, preserved.SubRowCount);
        Assert.Equal(subRowPayload, preserved.Payload);

        // FillEmptyCells preserves matching SubRowCount > 1 and falls back to live row on SubRowCount mismatch.
        var rawMulti = NativeTestData.BuildExd(
        [
            (10u, 1, NativeTestData.BuildPayload(12, Offsets, "名稱", ""), 0),
            (20u, 2, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }, 0),
            (21u, 3, new byte[] { 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9 }, 0),
        ]);
        var liveMulti = NativeTestData.BuildExd(
        [
            (10u, 1, NativeTestData.BuildPayload(12, Offsets, "Name", "Text"), 0),
            (20u, 3, subRowPayload, 0),
            (21u, 3, subRowPayload, 0),
        ]);
        var mismatchFilled = ExdPageBuilder.FillEmptyCells(rawMulti, liveMulti, schema);
        Assert.Null(mismatchFilled.Error);
        Assert.True(mismatchFilled.Changed);
        var filledRows = ExdFile.Parse(mismatchFilled.Data).Rows.ToDictionary(static r => r.Key);
        Assert.Equal((ushort)3, filledRows[20].SubRowCount);
        Assert.Equal(subRowPayload, filledRows[20].Payload);
        Assert.Equal(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9 }, filledRows[21].Payload);

        // MergeSelectedSlots preserves SubRowCount > 1 intact.
        var slotMerged = ExdPageBuilder.MergeSelectedSlots(rawMulti, liveMulti, schema, new HashSet<int>([0]));
        Assert.Null(slotMerged.Error);
        Assert.True(slotMerged.Changed);
        var slotRow20 = ExdFile.Parse(slotMerged.Data).Rows.Single(r => r.Key == 20);
        Assert.Equal((ushort)3, slotRow20.SubRowCount);
        Assert.Equal(subRowPayload, slotRow20.Payload);
    }

    [Fact]
    public void FillEmptyCells_MarksChangedWhenOnlySubRowCountDiffers()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, Offsets, [(10, 2)], 1));
        var rawSubRowPayload = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
        var liveSubRowPayload = new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88 };

        // Same row count, no empty cells, no added/dropped rows — only row 11 has mismatched SubRowCount.
        var raw = NativeTestData.BuildExd(
        [
            (10u, 1, NativeTestData.BuildPayload(12, Offsets, "名稱", "文字"), 0),
            (11u, 2, rawSubRowPayload, 0),
        ]);
        var live = NativeTestData.BuildExd(
        [
            (10u, 1, NativeTestData.BuildPayload(12, Offsets, "Name", "Text"), 0),
            (11u, 3, liveSubRowPayload, 0),
        ]);

        var result = ExdPageBuilder.FillEmptyCells(raw, live, schema, new ExhPage(10, 2));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(0, result.PatchedCells);
        Assert.Equal(0, result.AddedRows);
        var row11 = ExdFile.Parse(result.Data).Rows.Single(r => r.Key == 11);
        Assert.Equal((ushort)3, row11.SubRowCount);
        Assert.Equal(liveSubRowPayload, row11.Payload);
    }

    [Fact]
    public void PatchFromRawStrings_KeepsMacroOnlyChineseCellAndConvertsEmbeddedBranches()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, Offsets, [(10, 1)], 1));
        var macroCell = NativeTestData.MacroBytes("<if(gnum4,简体小姐,简体先生)>");
        var raw = new Dictionary<uint, Dictionary<int, byte[]>>
        {
            [10] = new()
            {
                [0] = macroCell,
                [1] = System.Text.Encoding.UTF8.GetBytes("普通文本"),
            },
        };

        var result = ExdPageBuilder.PatchFromRawStrings(
            OriginalPage(),
            schema,
            raw,
            null,
            convertOutput: static s => s.Replace("简体", "繁體"));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        Assert.Equal(2, result.PatchedCells);

        var patchedCell = ReadCellBytes(result.Data, 10, 12, 0);
        Assert.True(NativeSeString.TryValidate(patchedCell, out _));
        var decoded = Sinophone.Data.SeStringTextConverter.ToStoreText(patchedCell);
        Assert.Contains("繁體小姐", decoded);
        Assert.Contains("繁體先生", decoded);
        Assert.DoesNotContain("简体", decoded);
    }

    [Fact]
    public void FixtureDialogueSurvivesAPagePatch()
    {
        var rows = FixtureData.Current.Rows
            .Where(row => row.Sheet == "DefaultTalk" && !row.Cn.Contains('<') && !row.Tc.Contains('<'))
            .ToList();

        Assert.NotEmpty(rows);

        var rawStrings = NativeTestData.BuildRawStrings(
            rows.ToDictionary(row => row.RowId, row => new[] { row.Cn }));
        var page = NativeTestData.BuildExd(rows.Select(row =>
            (row.RowId, NativeTestData.BuildPayload(4, [0], row.English), 0)));
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(4, [0], [(rows[0].RowId, 0)], 1));

        var result = ExdPageBuilder.PatchFromRawStrings(page, schema, rawStrings, null);

        Assert.True(result.Changed);
        foreach (var row in rows)
            Assert.Equal(row.Cn, NativeTestData.ReadString(result.Data, row.RowId, 4, 0));
    }

    private static byte[] ReadCellBytes(byte[] pageBytes, uint key, int fixedSize, int offset)
    {
        var row = ExdFile.Parse(pageBytes).Rows.Single(r => r.Key == key);
        var relative = (int)BinaryPrimitives.ReadUInt32BigEndian(row.Payload.AsSpan(offset, 4));
        var start = fixedSize + relative;
        var end = Array.IndexOf(row.Payload, (byte)0, start);
        return row.Payload[start..end];
    }

    [Fact]
    public void FillEmptyCells_RejectsOutOfOrderAndOutOfRangeMiddleKeys()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(4, [0], [(100, 10)], 1));
        var raw = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(4, [0], ""), 0),
            (105u, NativeTestData.BuildPayload(4, [0], "中"), 0),
            (109u, NativeTestData.BuildPayload(4, [0], "末"), 0),
        ]);

        var gameOutOfRange = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(4, [0], "a"), 0),
            (250u, NativeTestData.BuildPayload(4, [0], "bad"), 0),
            (109u, NativeTestData.BuildPayload(4, [0], "c"), 0),
        ]);
        var rangeResult = ExdPageBuilder.FillEmptyCells(raw, gameOutOfRange, schema, schema.Pages[0]);
        Assert.NotNull(rangeResult.Error);

        var gameDescending = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(4, [0], "a"), 0),
            (106u, NativeTestData.BuildPayload(4, [0], "b"), 0),
            (104u, NativeTestData.BuildPayload(4, [0], "c"), 0),
            (109u, NativeTestData.BuildPayload(4, [0], "d"), 0),
        ]);
        var orderResult = ExdPageBuilder.FillEmptyCells(raw, gameDescending, schema, schema.Pages[0]);
        Assert.NotNull(orderResult.Error);
    }

    [Fact]
    public void ExdFileParse_HandlesUnsortedPhysicalOffsets()
    {
        var row10 = NativeTestData.BuildPayload(8, [0], "first");
        var row20 = NativeTestData.BuildPayload(8, [0], "second");
        // Write row 20 physically before row 10 in the body, while row table lists key 10 then key 20.
        var tableStart = 32;
        var tableSize = 16;
        var dataStart = tableStart + tableSize;
        var row20Offset = dataStart;
        var row10Offset = row20Offset + 6 + row20.Length + 2;
        var dataEnd = row10Offset + 6 + row10.Length + 1;
        var bytes = new byte[dataEnd];
        bytes[0] = (byte)'E';
        bytes[1] = (byte)'X';
        bytes[2] = (byte)'D';
        bytes[3] = (byte)'F';
        bytes[4] = 0;
        bytes[5] = 2;
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8, 4), (uint)tableSize);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(12, 4), (uint)(dataEnd - dataStart));

        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(tableStart, 4), 10u);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(tableStart + 4, 4), (uint)row10Offset);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(tableStart + 8, 4), 20u);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(tableStart + 12, 4), (uint)row20Offset);

        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(row20Offset, 4), (uint)row20.Length);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(row20Offset + 4, 2), 1);
        row20.CopyTo(bytes, row20Offset + 6);

        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(row10Offset, 4), (uint)row10.Length);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(row10Offset + 4, 2), 1);
        row10.CopyTo(bytes, row10Offset + 6);

        var parsed = ExdFile.Parse(bytes);
        Assert.Equal([10u, 20u], parsed.Rows.Select(static r => r.Key).ToArray());
        Assert.Equal(1, parsed.Rows[0].Padding);
        Assert.Equal(2, parsed.Rows[1].Padding);
        Assert.Equal(row10, parsed.Rows[0].Payload);
        Assert.Equal(row20, parsed.Rows[1].Payload);
    }

    [Fact]
    public void TryConvertLiterals_ReturnsFalseWhenUnchanged_AndTrueWhenChanged()
    {
        var utf8 = System.Text.Encoding.UTF8.GetBytes("無變化文字");
        Assert.False(NativeTextScript.TryConvertLiterals(utf8, static s => s, out var unchanged));
        Assert.Empty(unchanged);

        Assert.True(NativeTextScript.TryConvertLiterals(
            System.Text.Encoding.UTF8.GetBytes("简体中文"),
            static s => s.Replace("简体", "繁體"),
            out var changed));
        Assert.Equal("繁體中文", System.Text.Encoding.UTF8.GetString(changed));
    }

    [Fact]
    public void BuildPage_SinglePass_HandlesFallbackConversionBilingualAndPreservesPrimaryMask()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(16, [0, 4, 8], [(10, 2)], 1));
        var game = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(16, [0, 4, 8], "Potion", "English desc", "???"), 0),
            (11u, NativeTestData.BuildPayload(16, [0, 4, 8], "Protected", "Live", "Keep"), 0),
        ]);
        var primary = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(16, [0, 4, 8], "简体药", "English untranslated", "？？？"), 0),
            (11u, NativeTestData.BuildPayload(16, [0, 4, 8], "覆蓋無效", "已翻譯", "保護"), 0),
        ]);
        var fallback = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(16, [0, 4, 8], "忽略备用", "简体说明", "English fallback"), 0),
            (11u, NativeTestData.BuildPayload(16, [0, 4, 8], "忽略", "忽略", "忽略"), 0),
        ]);

        var result = ExdPageBuilder.BuildPage(
            game,
            primary,
            fallback,
            schema,
            new ExdPageBuildOptions(
                ExpectedPage: new ExhPage(10, 2),
                ConvertOutput: static s => s.Replace("简体药", "繁體藥"),
                ConvertFallback: static s => s.Replace("简体说明", "繁體說明"),
                AllowedStringSlots: new HashSet<int>([1, 2]),
                BilingualStringSlots: new HashSet<int>([1, 0])));

        Assert.Null(result.Error);
        Assert.True(result.Changed);
        // Slot 0 excluded by AllowedStringSlots (even though in BilingualStringSlots).
        Assert.Equal("Potion", NativeTestData.ReadString(result.Data, 10, 16, 0));
        // Slot 1 fell back to converted fallback and applied bilingual suffix.
        Assert.Equal("繁體說明 (English desc)", NativeTestData.ReadString(result.Data, 10, 16, 4));
        // Slot 2 preserved non-empty primary fullwidth mask when fallback lacked Han.
        Assert.Equal("？？？", NativeTestData.ReadString(result.Data, 10, 16, 8));
        Assert.Equal("Protected", NativeTestData.ReadString(result.Data, 11, 16, 0));
        Assert.Equal("已翻譯 (Live)", NativeTestData.ReadString(result.Data, 11, 16, 4));
    }

    [Fact]
    public void BuildPage_AndPatchFromRawStrings_PreserveNonEmptyPrimaryMaskWhenFallbackLacksHan()
    {
        var schema = Schema();
        var game = NativeTestData.BuildExd([(10u, NativeTestData.BuildPayload(12, Offsets, "???", "world"), 0)]);
        var primary = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]> { [10] = ["？？？", "世界"] });
        var fallback = NativeTestData.BuildRawStrings(new Dictionary<uint, string[]> { [10] = ["English", "ignore"] });

        var patched = ExdPageBuilder.PatchFromRawStrings(game, schema, primary, fallback);
        Assert.Null(patched.Error);
        Assert.True(patched.Changed);
        Assert.Equal("？？？", NativeTestData.ReadString(patched.Data, 10, 12, 0));
        Assert.Equal("世界", NativeTestData.ReadString(patched.Data, 10, 12, 4));

        // Macro-only primary without Han stays intact when fallback lacks Han.
        var macroPrimary = new Dictionary<uint, Dictionary<int, byte[]>>
        {
            [10] = new()
            {
                [0] = NativeTestData.MacroBytes("<if(gnum4,A,B)>"),
                [1] = System.Text.Encoding.UTF8.GetBytes("世界"),
            },
        };
        var macroPatched = ExdPageBuilder.PatchFromRawStrings(game, schema, macroPrimary, fallback);
        Assert.Null(macroPatched.Error);
        var cell0 = ReadCellBytes(macroPatched.Data, 10, 12, 0);
        Assert.Equal(macroPrimary[10][0], cell0);
    }

    [Fact]
    public void FilterScriptRows_AndFilterChoiceRows_HonorAllowedStringSlots()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(16, [0, 4, 8], [(10, 2)], 1));
        var liveScript = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(16, [0, 4, 8], "TEXT_Q_001_SEQ_01", "Live Slot1", "Live Slot2"), 0),
        ]);
        var rawScript = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(16, [0, 4, 8], "TEXT_Q_001_SEQ_01", "中文槽1", "中文槽2"), 0),
        ]);

        var scriptResult = ExdPageBuilder.FilterScriptRows(
            rawScript,
            liveScript,
            schema,
            ScriptRowFilter.Quest,
            new ExhPage(10, 2),
            allowedStringSlots: new HashSet<int>([2]));
        Assert.Null(scriptResult.Error);
        Assert.True(scriptResult.Changed);
        Assert.Equal("Live Slot1", NativeTestData.ReadString(scriptResult.Data, 10, 16, 4));
        Assert.Equal("中文槽2", NativeTestData.ReadString(scriptResult.Data, 10, 16, 8));

        var choiceResult = ExdPageBuilder.FilterChoiceRows(
            rawScript,
            liveScript,
            schema,
            ScriptRowFilter.Selection,
            new ExhPage(10, 2),
            allowedStringSlots: new HashSet<int>([2]));
        Assert.Null(choiceResult.Error);
        Assert.True(choiceResult.Changed);
        Assert.Equal("TEXT_Q_001_SEQ_01", NativeTestData.ReadString(choiceResult.Data, 10, 16, 0));
        Assert.Equal("Live Slot1", NativeTestData.ReadString(choiceResult.Data, 10, 16, 4));
        Assert.Equal("中文槽2", NativeTestData.ReadString(choiceResult.Data, 10, 16, 8));

        // BuildPage enforces allowedStringSlots with ScriptKey filter too.
        var unified = ExdPageBuilder.BuildPage(
            liveScript,
            rawScript,
            [],
            schema,
            new ExdPageBuildOptions(
                ExpectedPage: new ExhPage(10, 2),
                AllowedStringSlots: new HashSet<int>([2]),
                RowFilter: ScriptRowFilter.Quest,
                RowFilterMode: RowFilterMode.ScriptKey));
        Assert.Null(unified.Error);
        Assert.True(unified.Changed);
        Assert.Equal("Live Slot1", NativeTestData.ReadString(unified.Data, 10, 16, 4));
        Assert.Equal("中文槽2", NativeTestData.ReadString(unified.Data, 10, 16, 8));
    }
}
