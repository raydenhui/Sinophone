using System.IO.Compression;
using System.Text.Json;
using Sinophone.Data;

namespace Sinophone.IntegrationTests;

/// <summary>
/// End-to-end checks on the real fixture data: the artifact on disk has the shape
/// <see cref="TranslationStore"/> expects, and every fixture row resolves.
/// </summary>
public class FixturePipelineTests
{
    [Theory]
    [InlineData("Sinophone.cn.json.gz", "CN")]
    [InlineData("Sinophone.tc.json.gz", "TC")]
    public void Artifact_HasExpectedShapeValidKeysAndDefaultTalkField(string fileName, string expectedLanguage)
    {
        using var stream = FixtureStore.Open(fileName);
        Assert.NotNull(stream);

        using var gzip = new GZipStream(stream!, CompressionMode.Decompress);
        var artifact = JsonSerializer.Deserialize<TranslationArtifact>(gzip);

        Assert.NotNull(artifact);

        // The checked-in fixture predates the script row-id format; DataPrep writes 2 now.
        // Both are loaded, so the shape test follows the supported range, not one version.
        Assert.InRange(artifact!.FormatVersion, 1, 2);
        Assert.Equal(expectedLanguage, artifact.Language);
        Assert.NotEmpty(artifact.Sheets);
        Assert.NotEmpty(artifact.Scripts);

        foreach (var (sheetName, rows) in artifact.Sheets)
        {
            foreach (var rowKey in rows.Keys)
            {
                Assert.True(uint.TryParse(rowKey, out _),
                    $"Sheet {sheetName} has a non-numeric row key: {rowKey}");
            }
        }

        Assert.All(artifact.Sheets["DefaultTalk"].Values, fields => Assert.True(fields.ContainsKey("Text")));
    }

    [Theory]
    [InlineData(ChineseVariant.Traditional)]
    [InlineData(ChineseVariant.Simplified)]
    public void EveryFixtureRowAndScript_ResolvesInVariant(ChineseVariant variant)
    {
        var store = FixtureStore.Load(variant);
        var isTc = variant == ChineseVariant.Traditional;

        foreach (var sheet in new[] { "DefaultTalk", "WKSText", "GimmickTalk" })
        {
            var rows = FixtureData.Current.Rows.Where(r => r.Sheet == sheet).ToList();
            Assert.NotEmpty(rows);

            foreach (var row in rows)
            {
                Assert.True(store.TryGetDialogue(row.English, out var chinese),
                    $"No {variant} translation for {sheet} row {row.RowId}.");
                Assert.Equal(MacroNormalizer.CleanForDisplay(isTc ? row.Tc : row.Cn), chinese);
            }
        }

        foreach (var row in FixtureData.Current.Rows.Where(r => r.Sheet == "ENpcResident"))
        {
            Assert.True(store.TryGetName(row.English, out var name),
                $"No {variant} name for row {row.RowId}.");
            Assert.Equal(MacroNormalizer.CleanForDisplay(isTc ? row.Tc : row.Cn), name);
        }

        foreach (var script in FixtureData.Current.Scripts)
        {
            Assert.True(store.TryGetDialogue(script.English, out var chinese),
                $"No {variant} translation for script {script.Key}.");
            Assert.Equal(MacroNormalizer.CleanForDisplay(isTc ? script.Tc : script.Cn), chinese);
        }
    }

    [Fact]
    public void Store_IndexesEveryFixtureRow()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);

        var expectedTalk = FixtureData.Current.Rows.Count(
            r => r.Sheet is "DefaultTalk" or "WKSText" or "GimmickTalk" or "NpcYell" or "InstanceContentTextData");
        var expectedNames = FixtureData.Current.Rows.Count(r => r.Sheet is "ENpcResident" or "BNpcName");
        var expectedScripts = FixtureData.Current.Scripts.Count;

        Assert.Equal(expectedTalk + expectedScripts, store.TextEntryCount);
        Assert.Equal(expectedScripts, store.ScriptEntryCount);
        Assert.Equal(expectedNames, store.NameEntryCount);
    }

    [Fact]
    public void Variants_DifferForAtLeastOneRow()
    {
        // Guards against the fixture accidentally shipping the same text twice.
        var tc = FixtureStore.Load(ChineseVariant.Traditional);
        var cn = FixtureStore.Load(ChineseVariant.Simplified);

        var differing = FixtureData.Current.Rows
            .Where(r => r.Sheet == "DefaultTalk")
            .Count(r => tc.TryGetDialogue(r.English, out var t)
                        && cn.TryGetDialogue(r.English, out var c)
                        && t != c);

        Assert.True(differing > 0, "CN and TC fixture text are identical.");
    }
}
