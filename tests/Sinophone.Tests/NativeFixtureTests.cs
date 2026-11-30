using Sinophone.Native;

namespace Sinophone.Tests;

/// <summary>
/// Real CN/TC fixture strings through the page builder. The strings carry line breaks and
/// punctuation the synthetic tests do not.
/// </summary>
public class NativeFixtureTests
{
    [Fact]
    public void FixtureDialogueSurvivesAPagePatch()
    {
        var rows = FixtureData.Current.Rows
            .Where(row => row.Sheet == "DefaultTalk" && !row.Cn.Contains('<') && !row.Tc.Contains('<'))
            .ToList();

        Assert.NotEmpty(rows);

        var sheet = NativeTestData.BuildPack(
            "DefaultTalk",
            [0],
            rows.ToDictionary(row => row.RowId, row => new[] { row.Cn })).Sheets["DefaultTalk"];
        var page = NativeTestData.BuildExd(rows.Select(row =>
            (row.RowId, NativeTestData.BuildPayload(4, [0], row.English), 0)));
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(4, [0], [(rows[0].RowId, 0)], 1));

        var result = ExdPageBuilder.Patch(page, schema, sheet);

        Assert.True(result.Changed);
        foreach (var row in rows)
            Assert.Equal(row.Cn, NativeTestData.ReadString(result.Data, row.RowId, 4, 0));
    }
}
