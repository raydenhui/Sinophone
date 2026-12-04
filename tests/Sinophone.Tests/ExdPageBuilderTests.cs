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
    private static readonly int[] Columns = [0, 1];

    private static byte[] OriginalPage()
        => NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(12, Offsets, "hello", "world"), 0),
            (20u, NativeTestData.BuildPayload(12, Offsets, "second", "row"), 2),
        ]);

    private static ExhSchema Schema()
        => ExhSchema.Parse(NativeTestData.BuildExh(12, Offsets, [(10, 0)], 1));

    [Fact]
    public void PatchReplacesTheCellsAndKeepsThePageReadable()
    {
        var pack = NativeTestData.BuildPack(
            "Sheet",
            Columns,
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.Patch(OriginalPage(), Schema(), pack.Sheets["Sheet"]);

        Assert.True(result.Changed);
        Assert.Null(result.Error);
        Assert.Equal(2, result.PatchedCells);
        Assert.Equal("你好", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("世界", NativeTestData.ReadString(result.Data, 10, 12, 4));
        Assert.Equal("row", NativeTestData.ReadString(result.Data, 20, 12, 4));
    }

    [Fact]
    public void BilingualModeKeepsTheEnglishInBrackets()
    {
        var pack = NativeTestData.BuildPack(
            "Sheet",
            Columns,
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.Patch(
            OriginalPage(),
            Schema(),
            pack.Sheets["Sheet"],
            NativePageTextMode.Bilingual);

        Assert.Equal("你好 (hello)", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("世界 (world)", NativeTestData.ReadString(result.Data, 10, 12, 4));
    }

    [Fact]
    public void BilingualModeLeavesAMaskAlone()
    {
        var page = NativeTestData.BuildExd(
            [(10u, NativeTestData.BuildPayload(12, Offsets, "???", "world"), 0)]);
        var pack = NativeTestData.BuildPack(
            "Sheet",
            Columns,
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.Patch(
            page,
            Schema(),
            pack.Sheets["Sheet"],
            NativePageTextMode.Bilingual);

        Assert.Equal("你好", NativeTestData.ReadString(result.Data, 10, 12, 0));
    }

    [Fact]
    public void PatchKeepsBytesThatAreNotStringPointers()
    {
        var original = OriginalPage();
        var row = ExdFile.Parse(original).Rows.Single(row => row.Key == 10);
        BinaryPrimitives.WriteUInt32BigEndian(row.Payload.AsSpan(8), 0xDEADBEEF);

        var page = NativeTestData.BuildExd([(10u, row.Payload, 0)]);
        var pack = NativeTestData.BuildPack(
            "Sheet",
            Columns,
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.Patch(page, Schema(), pack.Sheets["Sheet"]);
        var patched = ExdFile.Parse(result.Data).Rows.Single();

        Assert.Equal(0xDEADBEEF, BinaryPrimitives.ReadUInt32BigEndian(patched.Payload.AsSpan(8)));
    }

    [Fact]
    public void PatchLeavesAColumnThatIsNotInThePack()
    {
        var pack = NativeTestData.BuildPack(
            "Sheet",
            [0],
            new Dictionary<uint, string[]> { [10] = ["你好"] });

        var result = ExdPageBuilder.Patch(OriginalPage(), Schema(), pack.Sheets["Sheet"]);

        Assert.Equal("你好", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("world", NativeTestData.ReadString(result.Data, 10, 12, 4));
    }

    [Fact]
    public void PatchDoesNotRebuildWhenNothingChanged()
    {
        var original = OriginalPage();
        var pack = NativeTestData.BuildPack(
            "Sheet",
            Columns,
            new Dictionary<uint, string[]> { [10] = ["hello", "world"] });

        var result = ExdPageBuilder.Patch(original, Schema(), pack.Sheets["Sheet"]);

        Assert.False(result.Changed);
        Assert.Equal(original, result.Data);
    }

    [Fact]
    public void PatchSkipsAMacroCellAndKeepsTheOriginal()
    {
        var pack = NativeTestData.BuildPack(
            "Sheet",
            Columns,
            new Dictionary<uint, string[]> { [10] = ["<If(1)>x</If>", "世界"] });

        var result = ExdPageBuilder.Patch(OriginalPage(), Schema(), pack.Sheets["Sheet"]);

        Assert.Equal("hello", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("世界", NativeTestData.ReadString(result.Data, 10, 12, 4));
        Assert.Equal(1, result.SkippedCells);
    }

    [Fact]
    public void PatchCanFillOnlyCellsWithoutHanText()
    {
        var page = NativeTestData.BuildExd(
            [(10u, NativeTestData.BuildPayload(12, Offsets, "你好", "world"), 0)]);
        var pack = NativeTestData.BuildPack(
            "Sheet",
            Columns,
            new Dictionary<uint, string[]> { [10] = ["翻译", "世界"] });

        var result = ExdPageBuilder.Patch(
            page,
            Schema(),
            pack.Sheets["Sheet"],
            shouldReplace: bytes => NativeTextScript.IsProbablyUntranslated(bytes));

        Assert.True(result.Changed);
        Assert.Equal(1, result.PatchedCells);
        Assert.Equal("你好", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("世界", NativeTestData.ReadString(result.Data, 10, 12, 4));
    }

    [Fact]
    public void PatchReturnsTheOriginalForABadPage()
    {
        var original = OriginalPage();
        var pack = NativeTestData.BuildPack(
            "Sheet",
            Columns,
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.Patch(original[..^4], Schema(), pack.Sheets["Sheet"]);

        Assert.False(result.Changed);
        Assert.NotNull(result.Error);
        Assert.Equal(original[..^4], result.Data);
    }

    [Fact]
    public void PatchReturnsTheOriginalForABadPointer()
    {
        var page = OriginalPage();
        var parsed = ExdFile.Parse(page);
        var row = parsed.Rows.Single(row => row.Key == 10);
        BinaryPrimitives.WriteUInt32BigEndian(row.Payload.AsSpan(0), 9999);
        page = NativeTestData.BuildExd([(10u, row.Payload, 0)]);

        var pack = NativeTestData.BuildPack(
            "Sheet",
            Columns,
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.Patch(page, Schema(), pack.Sheets["Sheet"]);

        Assert.False(result.Changed);
        Assert.NotNull(result.Error);
        Assert.Equal(page, result.Data);
    }

    [Fact]
    public void PatchReturnsTheOriginalWhenAPackColumnIsNotInTheTarget()
    {
        var pack = NativeTestData.BuildPack(
            "Sheet",
            [0, 99],
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var result = ExdPageBuilder.Patch(OriginalPage(), Schema(), pack.Sheets["Sheet"]);

        Assert.False(result.Changed);
        Assert.NotNull(result.Error);
        Assert.Equal(OriginalPage(), result.Data);
    }

    [Fact]
    public void PatchKeepsARowMissingFromThePack()
    {
        var pack = NativeTestData.BuildPack("Sheet", Columns, new Dictionary<uint, string[]>());

        var result = ExdPageBuilder.Patch(OriginalPage(), Schema(), pack.Sheets["Sheet"]);

        Assert.False(result.Changed);
        Assert.Equal("hello", NativeTestData.ReadString(result.Data, 10, 12, 0));
    }

    [Fact]
    public void Patch_AppliesBilingualOnlyToListedColumns_KeepingDescriptionChineseOnly()
    {
        var pack = NativeTestData.BuildPack(
            "Item",
            Columns,
            new Dictionary<uint, string[]> { [10] = ["亞克特爾天然水", "在亞克特爾樹海採集到的天然水。"] });

        var bilingualColumns = new HashSet<string>(StringComparer.Ordinal) { "Column0" };
        var result = ExdPageBuilder.Patch(
            OriginalPage(),
            Schema(),
            pack.Sheets["Item"],
            NativePageTextMode.Bilingual,
            bilingualColumns: bilingualColumns);

        Assert.True(result.Changed);
        Assert.Null(result.Error);
        Assert.Equal("亞克特爾天然水 (hello)", NativeTestData.ReadString(result.Data, 10, 12, 0));
        Assert.Equal("在亞克特爾樹海採集到的天然水。", NativeTestData.ReadString(result.Data, 10, 12, 4));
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
}
