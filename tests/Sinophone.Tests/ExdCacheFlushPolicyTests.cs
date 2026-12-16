using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class ExdCacheFlushPolicyTests
{
    [Fact]
    public void EvaluateSheet_RespectsPriorityAndSafetyGuards()
    {
        Assert.Equal(
            ExdSheetFlushDecision.SkipNotLoaded,
            ExdCacheFlushPolicy.EvaluateSheet(new ExdSheetFlushCandidate("Item", false, 600, 10, 0, 0)));

        // RowCapacity == 0 means HashTableExcelPageRowResolver; GetRowById never lazy-loads it.
        Assert.Equal(
            ExdSheetFlushDecision.SkipHashTable,
            ExdCacheFlushPolicy.EvaluateSheet(new ExdSheetFlushCandidate("Addon", true, 0, 19592, 0, 0)));

        Assert.Equal(
            ExdSheetFlushDecision.SkipActiveWaiters,
            ExdCacheFlushPolicy.EvaluateSheet(new ExdSheetFlushCandidate("Item", true, 600, 100, 1, 1)));

        Assert.Equal(
            ExdSheetFlushDecision.SkipPinnedRows,
            ExdCacheFlushPolicy.EvaluateSheet(new ExdSheetFlushCandidate("Item", true, 600, 100, 0, 2)));

        Assert.Equal(
            ExdSheetFlushDecision.SkipEmpty,
            ExdCacheFlushPolicy.EvaluateSheet(new ExdSheetFlushCandidate("Item", true, 600, 0, 0, 0)));

        Assert.Equal(
            ExdSheetFlushDecision.Flush,
            ExdCacheFlushPolicy.EvaluateSheet(new ExdSheetFlushCandidate("Item", true, 600, 12, 0, 0)));
    }

    [Theory]
    [InlineData("exd/Item_0_en.exd", "Item")]
    [InlineData("EXD\\Item_500_ja.exd", "Item")]
    [InlineData("/exd/DefaultTalk_0_en.exd", "DefaultTalk")]
    [InlineData("exd/ActionTransient_0.exd", "ActionTransient")]
    [InlineData("exd/quest/000/ClsArc001_00001_0_en.exd", "quest/000/ClsArc001_00001")]
    [InlineData("exd/cut_scene/060/VoiceMan_06005_0_fr.exd", "cut_scene/060/VoiceMan_06005")]
    [InlineData("exd/Addon_0_chs.exd", "Addon")]
    public void ExtractSheetName_ExtractsSheetNameFromLocalizedAndNestedPaths(string path, string expected)
    {
        Assert.Equal(expected, ExdCacheFlushPolicy.ExtractSheetName(path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("common/font/AXIS_12.fdt")]
    [InlineData("exd/Item.exh")]
    [InlineData("exd/root.exl")]
    [InlineData("exd/_0_en.exd")]
    [InlineData("exd/Item_en.exd")]
    public void ExtractSheetName_RejectsInvalidOrNonPagePaths(string path)
    {
        Assert.Null(ExdCacheFlushPolicy.ExtractSheetName(path));
    }

    [Fact]
    public void ComputeChangedSheets_CollectsAddedRemovedAndChangedTargetsDeduplicated()
    {
        var previous = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Item_0_en.exd"] = "z/exd/Item_0_en.exd",
            ["exd/Item_500_en.exd"] = "z/exd/Item_500_en.exd",
            ["exd/Action_0_en.exd"] = "z/exd/Action_0_en.exd",
            ["exd/PlaceName_0_en.exd"] = "z/exd/PlaceName_0_en.exd",
        };

        var next = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Item_0_en.exd"] = "b/exd/Item_0_en.exd",
            ["exd/Item_500_en.exd"] = "b/exd/Item_500_en.exd",
            ["exd/Action_0_en.exd"] = "z/exd/Action_0_en.exd",
            ["exd/DefaultTalk_0_en.exd"] = "z/exd/DefaultTalk_0_en.exd",
        };

        var changed = ExdCacheFlushPolicy.ComputeChangedSheets(previous, next);

        Assert.Equal(["DefaultTalk", "Item", "PlaceName"], changed);
    }

    [Fact]
    public void FormatFlushSummary_FormatsCountsAndErrorsCleanly()
    {
        var summary = new ExdCacheFlushSummary(
            Inspected: 8,
            Flushed: 2,
            RowsCleared: 610,
            SkippedHashTable: 3,
            SkippedWaiters: 0,
            SkippedPinned: 1,
            SkippedEmpty: 1,
            SkippedNotLoaded: 1,
            FlushedSheets: ["Item", "DefaultTalk"]);

        var text = ExdCacheFlushPolicy.FormatFlushSummary(summary);
        Assert.Contains("cleared 2/8 sheet(s) (610 row(s))", text);
        Assert.Contains("HashTable=3", text);
        Assert.Contains("Pinned=1", text);

        var failed = new ExdCacheFlushSummary(0, 0, 0, 0, 0, 0, 0, 0, [], Error: "ExdModule unavailable");
        Assert.Equal("RingBuffer flush failed: ExdModule unavailable", ExdCacheFlushPolicy.FormatFlushSummary(failed));
    }

    [Fact]
    public void RequiresRestart_ReturnsTrueOnlyForHashTablePinnedWaitersOrErrors()
    {
        Assert.False(ExdCacheFlushPolicy.RequiresRestart(
            new ExdCacheFlushSummary(10, 4, 200, SkippedHashTable: 0, SkippedWaiters: 0, SkippedPinned: 0, SkippedEmpty: 3, SkippedNotLoaded: 3, FlushedSheets: ["Item"])));

        Assert.True(ExdCacheFlushPolicy.RequiresRestart(
            new ExdCacheFlushSummary(10, 4, 200, SkippedHashTable: 1, SkippedWaiters: 0, SkippedPinned: 0, SkippedEmpty: 0, SkippedNotLoaded: 5, FlushedSheets: ["Item"])));

        Assert.True(ExdCacheFlushPolicy.RequiresRestart(
            new ExdCacheFlushSummary(10, 4, 200, SkippedHashTable: 0, SkippedWaiters: 0, SkippedPinned: 1, SkippedEmpty: 0, SkippedNotLoaded: 5, FlushedSheets: ["Item"])));

        Assert.True(ExdCacheFlushPolicy.RequiresRestart(
            new ExdCacheFlushSummary(10, 4, 200, SkippedHashTable: 0, SkippedWaiters: 1, SkippedPinned: 0, SkippedEmpty: 0, SkippedNotLoaded: 5, FlushedSheets: ["Item"])));

        Assert.True(ExdCacheFlushPolicy.RequiresRestart(
            new ExdCacheFlushSummary(0, 0, 0, 0, 0, 0, 0, 0, [], Error: "ExdModule unavailable")));
    }
}
