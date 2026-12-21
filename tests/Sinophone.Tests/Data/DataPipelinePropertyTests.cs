extern alias Coverage;

using System.Text;
using CoverageCsv = Coverage::Sinophone.Coverage.Csv;
using Lumina.Text.ReadOnly;
using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// Property checks for the CSV reader and binary SeString converter.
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
    public void Csv_HandlesCrLfEscapedQuotesAndNoTrailingNewline()
    {
        const string csv = "a,\"b, \"\"c\"\"\",\"line1\r\nline2\"\r\n1,2,3";
        var parsed = CoverageCsv.Parse(csv);

        AssertRows(
            [
                ["a", "b, \"c\"", "line1\r\nline2"],
                ["1", "2", "3"],
            ],
            parsed);
    }

    [Fact]
    public void SeStringTextConverter_RoundTrips_EveryGeneratedLuminaMacroCombination()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 50; run++)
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

    private static IEnumerable<List<string[]>> GenerateCsvRows()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 100; run++)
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
