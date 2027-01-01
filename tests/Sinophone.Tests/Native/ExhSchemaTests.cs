using Sinophone.Native;

namespace Sinophone.Tests;

public class ExhSchemaTests
{
    [Fact]
    public void ParseReadsFixedSizeColumnsPagesAndLanguages()
    {
        var data = NativeTestData.BuildExh(12, [0, 4], [(100, 0), (200, 1)], 1, 5);

        var schema = ExhSchema.Parse(data);

        Assert.Equal(12, schema.FixedSize);
        Assert.Equal(1, schema.Variant);
        Assert.Equal([0, 4], schema.StringOffsets);
        Assert.Equal(2, schema.Pages.Length);
        Assert.Equal((100u, 0u), (schema.Pages[0].StartId, schema.Pages[0].RowCount));
        Assert.Equal((200u, 1u), (schema.Pages[1].StartId, schema.Pages[1].RowCount));
        Assert.Equal([1, 5], schema.Languages);
    }

    [Fact]
    public void PageSuffixAndHasLanguages_DistinguishLocalizedAgnosticAndEmpty()
    {
        var agnostic = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(10, 0)], 0));
        Assert.True(agnostic.IsLanguageAgnostic);
        Assert.False(agnostic.HasLanguages);
        Assert.Equal(string.Empty, agnostic.PageSuffix("en"));

        var localized = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(10, 0)], 1, 2));
        Assert.False(localized.IsLanguageAgnostic);
        Assert.True(localized.HasLanguages);
        Assert.Equal("_en", localized.PageSuffix("en"));

        var noLanguages = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(10, 0)]));
        Assert.False(noLanguages.IsLanguageAgnostic);
        Assert.False(noLanguages.HasLanguages);
    }

    [Fact]
    public void TryGetPage_ReturnsMatchingPageOrFalse()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 50), (200, 25)], 1));

        Assert.True(schema.TryGetPage(200, out var page));
        Assert.Equal(new ExhPage(200, 25), page);

        Assert.False(schema.TryGetPage(150, out var missing));
        Assert.Equal(default, missing);
    }

    [Fact]
    public void ParseRejectsAnotherMagicOrVersion()
    {
        var badMagic = NativeTestData.BuildExh(8, [0], [(1, 0)], 1);
        badMagic[0] = (byte)'X';
        Assert.Throws<NativeFormatException>(() => ExhSchema.Parse(badMagic));

        var badVersion = NativeTestData.BuildExh(8, [0], [(1, 0)], 1);
        badVersion[5] = 2;
        Assert.Throws<NativeFormatException>(() => ExhSchema.Parse(badVersion));
    }

    [Fact]
    public void ParseRejectsACutOffTable()
    {
        var data = NativeTestData.BuildExh(8, [0], [(1, 0)], 1);

        Assert.Throws<NativeFormatException>(() => ExhSchema.Parse(data[..20]));
    }

    [Fact]
    public void ParseRejectsAStringOffsetOutsideTheFixedRow()
    {
        var data = NativeTestData.BuildExh(4, [8], [(1, 0)], 1);

        Assert.Throws<NativeFormatException>(() => ExhSchema.Parse(data));
    }

    [Fact]
    public void HasColumnIndex_ChecksTheStringColumnsOnly()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, [0, 4], [(1, 0)], 1));

        Assert.Equal([0, 1], schema.StringColumns.Select(column => column.Index));
        Assert.True(schema.HasColumnIndex(1));
        Assert.False(schema.HasColumnIndex(8));
    }

    [Fact]
    public void ColumnsAndTryGetLookupsPreserveStringAndNonStringColumns()
    {
        var data = NativeTestData.BuildExhWithColumns(
            fixedSize: 20,
            columns:
            [
                (0, 0),   // col 0: string at offset 0
                (3, 8),   // col 1: uint8 at offset 8
                (6, 12),  // col 2: uint32 at offset 12
                (0, 4),   // col 3: string at offset 4
                (3, 9),   // col 4: uint8 at offset 9 (e.g. NpcYell.OutputType)
            ],
            pages: [(0, 10)],
            1);

        var schema = ExhSchema.Parse(data);

        Assert.Equal(5, schema.Columns.Length);
        Assert.Equal(new ExhColumn(0, 0, 0), schema.Columns[0]);
        Assert.Equal(new ExhColumn(1, 8, 3), schema.Columns[1]);
        Assert.Equal(new ExhColumn(2, 12, 6), schema.Columns[2]);
        Assert.Equal(new ExhColumn(3, 4, 0), schema.Columns[3]);
        Assert.Equal(new ExhColumn(4, 9, 3), schema.Columns[4]);

        // StringColumns holds only kind == 0 columns with their original EXH indices.
        Assert.Equal([new ExhColumn(0, 0, 0), new ExhColumn(3, 4, 0)], schema.StringColumns);
        Assert.True(schema.HasColumnIndex(0));
        Assert.True(schema.HasColumnIndex(3));
        Assert.False(schema.HasColumnIndex(1));
        Assert.False(schema.HasColumnIndex(4));

        Assert.True(schema.TryGetColumn(0, out var col0));
        Assert.Equal(new ExhColumn(0, 0, 0), col0);
        Assert.True(schema.TryGetColumn(4, out var col4));
        Assert.Equal(new ExhColumn(4, 9, 3), col4);

        Assert.True(schema.TryGetColumnOffset(2, out var kind2, out var offset2));
        Assert.Equal((ushort)6, kind2);
        Assert.Equal(12, offset2);

        Assert.True(schema.TryGetColumnOffset(4, out var kind4, out var offset4));
        Assert.Equal((ushort)3, kind4);
        Assert.Equal(9, offset4);

        Assert.False(schema.TryGetColumn(-1, out var negCol));
        Assert.Equal(default, negCol);
        Assert.False(schema.TryGetColumn(5, out var oobCol));
        Assert.Equal(default, oobCol);

        Assert.False(schema.TryGetColumnOffset(-1, out var negKind, out var negOffset));
        Assert.Equal((ushort)0, negKind);
        Assert.Equal(0, negOffset);
        Assert.False(schema.TryGetColumnOffset(5, out var oobKind, out var oobOffset));
        Assert.Equal((ushort)0, oobKind);
        Assert.Equal(0, oobOffset);
    }

    [Fact]
    public void ParseReadsVariantFromByte17IgnoringUnknownByte16()
    {
        var data = NativeTestData.BuildExh(8, [0], [(1, 1)], 1);
        data[16] = 0x5A; // Unknown1 byte
        data[17] = 0x02; // Variant byte (SubRow)

        var schema = ExhSchema.Parse(data);
        Assert.Equal(2, schema.Variant);
    }

    [Fact]
    public void ParseRejectsHugeTableCountsWithoutOverflow()
    {
        var data = new byte[32];
        data[0] = (byte)'E';
        data[1] = (byte)'X';
        data[2] = (byte)'H';
        data[3] = (byte)'F';
        data[4] = 0;
        data[5] = 3;
        data[8] = 0xFF;
        data[9] = 0xFF;
        data[10] = 0xFF;
        data[11] = 0xFF;
        data[12] = 0xFF;
        data[13] = 0xFF;

        Assert.Throws<NativeFormatException>(() => ExhSchema.Parse(data));
    }
}
