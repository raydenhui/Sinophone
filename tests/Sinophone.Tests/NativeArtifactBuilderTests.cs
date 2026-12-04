using Sinophone.Native;

namespace Sinophone.Tests;

public class NativeArtifactBuilderTests
{
    private static readonly string[][] Records =
    [
        ["key", "1", "5", "9"],
        ["#", "Text", "Other", "Number"],
        ["int32", "str", "str", "int32"],
        ["589840", "你好", "世界", "7"],
        ["589841", "0", "0", "8"],
        ["589842", "<If(1)>a</If>", "ok", "9"],
        ["589842.1", "sub", "row", "10"],
    ];

    [Fact]
    public void Build_ReadsStringColumnsAndIndices()
    {
        var result = NativeArtifactBuilder.Build("DefaultTalk", Records, NativeProtection.Default);

        Assert.False(result.Blocked);
        var sheet = Assert.IsType<NativeSheet>(result.Sheet);
        Assert.Equal([1, 5], sheet.Columns.Select(column => column.Index));
        Assert.Equal(["Text", "Other"], sheet.Columns.Select(column => column.Name));
        Assert.Equal(2, sheet.Rows.Count);
        Assert.Equal(["你好", "世界"], sheet.Rows["589840"]);
    }

    [Fact]
    public void Build_SkipsEmptyCellsAndRowsWithNoText()
    {
        var result = NativeArtifactBuilder.Build("DefaultTalk", Records, NativeProtection.Default);

        Assert.DoesNotContain("589841", result.Sheet!.Rows.Keys);
        Assert.Equal(0, result.Stats.SkippedMacroCells);
    }

    [Fact]
    public void Build_SkipsSubrows()
    {
        var result = NativeArtifactBuilder.Build("DefaultTalk", Records, NativeProtection.Default);

        Assert.DoesNotContain("589842.1", result.Sheet!.Rows.Keys);
        Assert.Equal(1, result.Stats.SkippedRows);
    }

    [Fact]
    public void Build_KeepsTheOtherCellWhenOneIsAMacro()
    {
        var result = NativeArtifactBuilder.Build("DefaultTalk", Records, NativeProtection.Default);

        Assert.Equal(["<If(1)>a</If>", "ok"], result.Sheet!.Rows["589842"]);
    }

    [Fact]
    public void Build_SkipsAMacroItCannotConvert()
    {
        var records = new[]
        {
            new[] { "key", "1" },
            new[] { "#", "Text" },
            new[] { "int32", "str" },
            new[] { "1", "<Bogus/>" },
            new[] { "2", "ok" },
        };

        var result = NativeArtifactBuilder.Build("DefaultTalk", records, NativeProtection.Default);

        Assert.DoesNotContain("1", result.Sheet!.Rows.Keys);
        Assert.Equal(1, result.Stats.SkippedMacroCells);
    }

    [Fact]
    public void Build_AllowsTheCustomTalkNameAndProtectsItsScriptColumns()
    {
        var records = new[]
        {
            new[] { "key", "0", "1", "2", "3" },
            new[] { "#", "Icon{Actor}", "Icon{Map}", "Name", "Script{Instruction}[0]" },
            new[] { "int32", "Image", "Image", "str", "str" },
            new[] { "1", "0", "0", "Talk name", "opcode" },
        };

        var result = NativeArtifactBuilder.Build("CustomTalk", records, NativeProtection.Default);

        Assert.False(result.Blocked);
        Assert.Equal(["Name"], result.Sheet!.Columns.Select(column => column.Name));
        Assert.Equal(["Talk name"], result.Sheet.Rows["1"]);
        Assert.Equal(1, result.Stats.ProtectedColumns);
    }

    [Fact]
    public void Build_BlocksAProtectedSheet()
    {
        var protection = new NativeProtection(protectedSheets: ["Quest"]);
        var result = NativeArtifactBuilder.Build("Quest", Records, protection);

        Assert.True(result.Blocked);
        Assert.Null(result.Sheet);
    }

    [Fact]
    public void Build_LeavesOutAProtectedColumn()
    {
        var protection = new NativeProtection(
            protectedSheets: [],
            protectedColumns: new Dictionary<string, IEnumerable<int>> { ["DefaultTalk"] = [5] });

        var result = NativeArtifactBuilder.Build("DefaultTalk", Records, protection);

        Assert.Equal([1], result.Sheet!.Columns.Select(column => column.Index));
        Assert.Equal(1, result.Stats.ProtectedColumns);
        Assert.Equal(["你好"], result.Sheet.Rows["589840"]);
    }

    [Fact]
    public void Build_RejectsAFileWithoutTheHeaderRows()
    {
        Assert.Throws<NativeFormatException>(
            () => NativeArtifactBuilder.Build("DefaultTalk", [["#", "Text"], ["int32", "str"]], NativeProtection.Default));
    }

    [Fact]
    public void Build_HandlesAQuotedZeroAsEmpty()
    {
        var records = new[]
        {
            new[] { "key", "1" },
            new[] { "#", "Text" },
            new[] { "int32", "str" },
            new[] { "1", "0" },
            new[] { "2", "text" },
        };

        var result = NativeArtifactBuilder.Build("DefaultTalk", records, NativeProtection.Default);

        Assert.Single(result.Sheet!.Rows);
        Assert.Equal(["text"], result.Sheet.Rows["2"]);
    }
}
