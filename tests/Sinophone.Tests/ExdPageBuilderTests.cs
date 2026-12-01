using System.Buffers.Binary;
using Sinophone.Native;

namespace Sinophone.Tests;

public class ExdPageBuilderTests
{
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
}
