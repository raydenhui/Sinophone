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

    [Fact]
    public void PatchedPagesRoundTripEveryCell()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, Offsets, [(100, 0)], 1));

        for (var seed = 1; seed <= 12; seed++)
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
            var rawStrings = NativeTestData.BuildRawStrings(values);

            var result = ExdPageBuilder.PatchFromRawStrings(page, schema, rawStrings, null);

            Assert.True(result.Changed);
            var parsed = ExdFile.Parse(result.Data);
            var parsedByKey = parsed.Rows.ToDictionary(static row => row.Key);
            foreach (var (key, payload, _) in rows)
            {
                var originalFixed = BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(8));
                var patched = parsedByKey[key];
                Assert.Equal(originalFixed, BinaryPrimitives.ReadUInt32BigEndian(patched.Payload.AsSpan(8)));
                Assert.Equal(values[key][0], NativeTestData.ReadString(patched, 12, 0));
                Assert.Equal(values[key][1], NativeTestData.ReadString(patched, 12, 4));
            }

            // Patching the already-patched page a second time is idempotent.
            if (seed == 1)
            {
                var twice = ExdPageBuilder.PatchFromRawStrings(result.Data, schema, rawStrings, null);
                Assert.False(twice.Changed);
                Assert.Equal(result.Data, twice.Data);
            }
        }
    }

    [Fact]
    public void ExdRoundTripKeepsRandomRowsAndPadding()
    {
        for (var seed = 1; seed <= 15; seed++)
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
