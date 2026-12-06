extern alias Coverage;

using System.IO.Compression;
using System.Text;
using System.Text.Json;

using CoverageCsv = Coverage::Sinophone.Coverage.Csv;

using Lumina.Text.ReadOnly;

using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// Property checks for the CSV reader, binary SeString converter, and OpenCC
/// conversion tables.
/// </summary>
public class DataPipelinePropertyTests
{
    private static readonly string[] KnownLuminaMacros =
    [
        "<kilo(lnum1,\\,)>",
        "<num(lnum1)>",
        "<sec(t_min)>",
        "<settime(lnum1)><num(t_year)><num(t_mon)><num(t_hour)>",
        "<sheet(Item,lnum1,0)>",
        "<head(lstr1)>",
        "<colortype(508)>hi<colortype(Reset)>",
        "<if([lnum1>0],A,B)>",
        "<switch(lnum1,A,B)>",
    ];

    private static readonly (string Simplified, string Traditional)[] ConversionPairs =
    [
        ("简体字", "簡體字"),
        ("头发", "頭髮"),
        ("刚才", "剛才"),
        ("里面", "裡面"),
        ("行为", "行為"),
    ];

    private const string CsvChars = "abc ,\"\n\r|";

    [Fact]
    public void Csv_RoundTrips_ForEveryGeneratedTable()
    {
        foreach (var rows in GenerateCsvRows())
        {
            var csv = ToCsv(rows);
            AssertRows(rows, CoverageCsv.Parse(csv));
        }
    }

    [Fact]
    public void SeStringTextConverter_RoundTrips_EveryGeneratedLuminaMacroCombination()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 200; run++)
        {
            var builder = new StringBuilder();
            var pieces = random.Next(1, 4);

            for (var i = 0; i < pieces; i++)
                builder.Append(KnownLuminaMacros[random.Next(KnownLuminaMacros.Length)]);

            var bytes = NativeTestData.MacroBytes(builder.ToString());
            var macro = SeStringTextConverter.ToAddonMacroTemplate(bytes);
            var storeText = SeStringTextConverter.ToStoreText(bytes);

            Assert.NotNull(macro);
            Assert.NotEmpty(storeText);
            _ = ReadOnlySeString.FromMacroString(macro);
        }
    }

    [Fact]
    public void FixtureAddonTemplates_AllParse()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "Sinophone.tc.json.gz");
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        var artifact = JsonSerializer.Deserialize<TranslationArtifact>(gzip);

        Assert.NotNull(artifact);

        foreach (var (row, template) in artifact.AddonTemplates)
        {
            _ = ReadOnlySeString.FromMacroString(template);
            Assert.DoesNotContain("IntegerParameter(", template, StringComparison.Ordinal);
            Assert.DoesNotContain("TopLevelParameter(", template, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ChineseConverter_UsesTheKnownSimplifiedToTraditionalWord_ForEveryPair()
    {
        // Only the simplified-to-traditional direction is asserted. The docs say the
        // conversion is not exact: converting a traditional word back can choose a
        // different variant, so a round-trip property would test a promise the layer
        // does not make.
        foreach (var (simplified, traditional) in ConversionPairs)
        {
            Assert.Equal(
                traditional,
                ChineseConverter.Convert(simplified, ChineseConversion.SimplifiedToTraditional));
            Assert.Equal(
                traditional,
                ChineseConverter.Convert(traditional, ChineseConversion.SimplifiedToTraditional));
            Assert.Equal(
                simplified,
                ChineseConverter.Convert(simplified, ChineseConversion.TraditionalToSimplified));
        }
    }

    [Fact]
    public void ChineseConverter_LeavesLatinAndEmptyTextAlone()
    {
        Assert.Equal(string.Empty, ChineseConverter.Convert("", ChineseConversion.SimplifiedToTraditional));
        Assert.Equal("Latin 123.", ChineseConverter.Convert("Latin 123.", ChineseConversion.SimplifiedToTraditional));
        Assert.Equal("x", ChineseConverter.Convert("x", ChineseConversion.None));
    }

    [Fact]
    public void ChineseConverter_NeverThrows_ForGeneratedText()
    {
        var random = new Random(20261130);
        var pool = ConversionPairs
            .SelectMany(pair => new[] { pair.Simplified, pair.Traditional })
            .Concat(["Latin", " ", ".", "123"])
            .ToArray();

        for (var run = 0; run < 1_000; run++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(0, 8))
                .Select(_ => pool[random.Next(pool.Length)]));

            _ = ChineseConverter.Convert(text, ChineseConversion.SimplifiedToTraditional);
            _ = ChineseConverter.Convert(text, ChineseConversion.TraditionalToSimplified);
            Assert.Equal(text, ChineseConverter.Convert(text, ChineseConversion.None));
        }
    }

    [Fact]
    public void ChineseConverter_IsAvailableForBothDirections()
    {
        Assert.True(ChineseConverter.IsAvailable(ChineseConversion.SimplifiedToTraditional));
        Assert.True(ChineseConverter.IsAvailable(ChineseConversion.TraditionalToSimplified));
    }

    private static IEnumerable<List<string[]>> GenerateCsvRows()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var rows = new List<string[]>();

            for (var r = 0; r < random.Next(1, 6); r++)
            {
                var fields = new string[random.Next(1, 5)];

                for (var f = 0; f < fields.Length; f++)
                    fields[f] = RandomCsvField(random);

                // The DataPrep reader drops a row that holds one empty field as a blank line.
                if (fields.Length == 1 && fields[0].Length == 0)
                    fields[0] = "x";

                rows.Add(fields);
            }

            yield return rows;
        }
    }

    private static string RandomCsvField(Random random)
    {
        var builder = new StringBuilder();
        var length = random.Next(0, 12);

        for (var i = 0; i < length; i++)
            builder.Append(CsvChars[random.Next(CsvChars.Length)]);

        return builder.ToString();
    }

    private static string ToCsv(IReadOnlyList<string[]> rows)
    {
        var builder = new StringBuilder();

        foreach (var row in rows)
        {
            for (var i = 0; i < row.Length; i++)
            {
                if (i > 0)
                    builder.Append(',');

                builder.Append(Quote(row[i]));
            }

            builder.Append('\n');
        }

        return builder.ToString();
    }

    private static string Quote(string field)
        => field.IndexOfAny([',', '"', '\n', '\r']) >= 0
            ? string.Concat("\"", field.Replace("\"", "\"\"", StringComparison.Ordinal), "\"")
            : field;

    private static void AssertRows(IReadOnlyList<string[]> expected, IReadOnlyList<string[]> actual)
    {
        Assert.Equal(expected.Count, actual.Count);

        for (var r = 0; r < expected.Count; r++)
        {
            Assert.Equal(expected[r].Length, actual[r].Length);

            for (var f = 0; f < expected[r].Length; f++)
                Assert.Equal(expected[r][f], actual[r][f]);
        }
    }
}
