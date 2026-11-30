using System.Buffers.Binary;
using Sinophone.Native;

namespace Sinophone.Tests;

/// <summary>
/// Shapes the page builder will see in the real game: many rows, mixed text lengths, and fixed
/// bytes that are not string pointers.
/// </summary>
public class NativePagePropertyTests
{
    private static readonly int[] Offsets = [0, 4];
    private static readonly int[] Columns = [0, 1];

    [Fact]
    public void PatchedPagesRoundTripEveryCell()
    {
        for (var seed = 1; seed <= 40; seed++)
        {
            var random = new Random(seed);
            var rows = new List<(uint Key, byte[] Payload, int Padding)>();
            var values = new Dictionary<uint, string[]>();

            for (var row = 0; row < 20; row++)
            {
                var key = (uint)(100 + row);
                var payload = NativeTestData.BuildPayload(
                    12,
                    Offsets,
                    "english-" + random.Next(1000),
                    "more-" + random.Next(1000));

                // A byte no builder may touch.
                BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(8), (uint)random.Next());

                rows.Add((key, payload, random.Next(0, 5)));
                values[key] =
                [
                    "中文" + random.Next(1000),
                    "文字" + random.Next(1000),
                ];
            }

            var page = NativeTestData.BuildExd(rows);
            var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, Offsets, [(100, 0)], 1));
            var pack = NativeTestData.BuildPack("Sheet", Columns, values);

            var result = ExdPageBuilder.Patch(page, schema, pack.Sheets["Sheet"]);

            Assert.True(result.Changed);
            var parsed = ExdFile.Parse(result.Data);
            foreach (var (key, payload, _) in rows)
            {
                var originalFixed = BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(8));
                var patched = parsed.Rows.Single(row => row.Key == key);
                Assert.Equal(originalFixed, BinaryPrimitives.ReadUInt32BigEndian(patched.Payload.AsSpan(8)));
                Assert.Equal(values[key][0], NativeTestData.ReadString(result.Data, key, 12, 0));
                Assert.Equal(values[key][1], NativeTestData.ReadString(result.Data, key, 12, 4));
            }
        }
    }

    [Fact]
    public void PatchingTheSamePageTwiceIsStable()
    {
        var page = NativeTestData.BuildExd(
            [(1u, NativeTestData.BuildPayload(8, [0], "hello"), 0)]);
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, [0], [(1, 0)], 1));
        var pack = NativeTestData.BuildPack(
            "Sheet",
            [0],
            new Dictionary<uint, string[]> { [1] = ["你好"] });

        var once = ExdPageBuilder.Patch(page, schema, pack.Sheets["Sheet"]);
        var twice = ExdPageBuilder.Patch(once.Data, schema, pack.Sheets["Sheet"]);

        Assert.False(twice.Changed);
        Assert.Equal(once.Data, twice.Data);
    }

    [Fact]
    public void ExdRoundTripKeepsRandomRowsAndPadding()
    {
        for (var seed = 1; seed <= 40; seed++)
        {
            var random = new Random(seed);
            var rows = new List<(uint Key, byte[] Payload, int Padding)>();
            for (var i = 0; i < 10; i++)
            {
                var payload = new byte[random.Next(0, 64)];
                random.NextBytes(payload);
                rows.Add(((uint)i, payload, random.Next(0, 5)));
            }

            var data = NativeTestData.BuildExd(rows);
            Assert.Equal(data, ExdFile.Parse(data).Build());
        }
    }
}
