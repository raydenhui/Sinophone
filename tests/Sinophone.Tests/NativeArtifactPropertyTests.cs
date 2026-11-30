using Sinophone.Native;

namespace Sinophone.Tests;

public class NativeArtifactPropertyTests
{
    [Fact]
    public void BuiltSheetsHoldOnlyEncodableValues()
    {
        for (var seed = 1; seed <= 30; seed++)
        {
            var random = new Random(seed);
            var records = new List<string[]>
            {
                new[] { "key", "1" },
                new[] { "#", "Text" },
                new[] { "int32", "str" },
            };

            for (var row = 0; row < 30; row++)
            {
                var value = random.Next(4) switch
                {
                    0 => "",
                    1 => "0",
                    2 => $"文字{random.Next(10000)}",
                    _ => "<If(1)>macro</If>",
                };
                records.Add(new[] { (row + 1).ToString(), value });
            }

            var result = NativeArtifactBuilder.Build("Sheet", records, NativeProtection.Default);

            Assert.NotNull(result.Sheet);
            foreach (var values in result.Sheet.Rows.Values)
            {
                Assert.Single(values);
                if (values[0].Length == 0)
                    continue;

                Assert.True(NativeTextEncoder.CanEncodeAtRuntime(values[0], out _));
            }

            Assert.Equal(
                result.Sheet.Rows.Count,
                result.Sheet.Rows.Keys.Select(uint.Parse).Distinct().Count());
        }
    }

    [Fact]
    public void ProtectedColumnsNeverReachTheSheet()
    {
        var records = new[]
        {
            new[] { "key", "1", "5" },
            new[] { "#", "Text", "Script" },
            new[] { "int32", "str", "str" },
            new[] { "1", "你好", "opcode" },
        };
        var protection = new NativeProtection(
            protectedSheets: [],
            protectedColumns: new Dictionary<string, IEnumerable<int>> { ["Sheet"] = [5] });

        var result = NativeArtifactBuilder.Build("Sheet", records, protection);

        Assert.Equal([1], result.Sheet!.Columns.Select(column => column.Offset));
        Assert.Equal(["你好"], result.Sheet.Rows["1"]);
    }
}
