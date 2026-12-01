using Sinophone.Native;

namespace Sinophone.Tests;

public class NativeSheetFallbackTests
{
    private static readonly NativeColumn[] Columns =
    [
        new() { Index = 0, Name = "Text" },
        new() { Index = 1, Name = "Other" },
    ];

    [Fact]
    public void MergeKeepsTheSelectedTextAndFillsEmptyCells()
    {
        var primary = Sheet(("1", ["主", ""]), ("2", ["", ""]));
        var fallback = Sheet(("1", ["备", "补"]), ("2", ["只有", ""]), ("3", ["仅", ""]));

        var merged = NativeSheetFallback.Merge(primary, fallback, text => "转" + text)!;

        Assert.Equal(Columns, merged.Columns);
        Assert.Equal(["主", "转补"], merged.Rows["1"]);
        Assert.Equal(["转只有", ""], merged.Rows["2"]);
        Assert.Equal(["转仅", ""], merged.Rows["3"]);
    }

    [Fact]
    public void MergeConvertsOnlyTheFallbackCells()
    {
        var converted = new List<string>();
        var primary = Sheet(("1", ["主", ""]));
        var fallback = Sheet(("1", ["备", "补"]));

        var merged = NativeSheetFallback.Merge(
            primary,
            fallback,
            text =>
            {
                converted.Add(text);
                return "转" + text;
            })!;

        Assert.Equal(["主", "转补"], merged.Rows["1"]);
        Assert.Equal(["补"], converted);
    }

    [Fact]
    public void MergeWithoutFallbackReturnsThePrimarySheet()
    {
        var primary = Sheet(("1", ["主", ""]));

        Assert.Same(primary, NativeSheetFallback.Merge(primary, null, text => text));
    }

    [Fact]
    public void MergeWithoutPrimaryConvertsEveryFallbackCell()
    {
        var fallback = Sheet(("1", ["备", ""]));

        var merged = NativeSheetFallback.Merge(null, fallback, text => "转" + text)!;

        Assert.Equal(["转备", ""], merged.Rows["1"]);
    }

    [Fact]
    public void MergeMatchesColumnsByIndex()
    {
        var primary = Sheet(("1", ["主", ""]));
        var fallback = new NativeSheet
        {
            Columns =
            [
                new NativeColumn { Index = 1, Name = "Other" },
                new NativeColumn { Index = 0, Name = "Text" },
            ],
            Rows = new Dictionary<string, string[]>
            {
                ["1"] = ["补", "备"],
            },
        };

        var merged = NativeSheetFallback.Merge(primary, fallback, text => "转" + text)!;

        Assert.Equal(["主", "转补"], merged.Rows["1"]);
    }

    private static NativeSheet Sheet(params (string Key, string[] Values)[] rows)
        => new()
        {
            Columns = Columns,
            Rows = rows.ToDictionary(row => row.Key, row => row.Values, StringComparer.Ordinal),
        };
}
