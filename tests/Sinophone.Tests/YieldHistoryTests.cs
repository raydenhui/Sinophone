using Sinophone.Diagnostics;

namespace Sinophone.Tests;

public class YieldHistoryTests
{
    private static YieldRecord Record(uint eventId, byte yieldId, params int[] parameters)
        => new(eventId, 0, yieldId, parameters, 0);

    [Fact]
    public void Snapshot_ReturnsNewestFirst()
    {
        var history = new YieldHistory(8);
        history.Add(Record(1, 10));
        history.Add(Record(2, 20));
        history.Add(Record(3, 30));

        var yields = history.Snapshot();

        Assert.Equal(3, yields.Count);
        Assert.Equal(3u, yields[0].EventId);
        Assert.Equal(2u, yields[1].EventId);
        Assert.Equal(1u, yields[2].EventId);
    }

    [Fact]
    public void Add_DropsTheOldest_WhenTheHistoryIsFull()
    {
        var history = new YieldHistory(2);
        history.Add(Record(1, 10));
        history.Add(Record(2, 20));
        history.Add(Record(3, 30));

        var yields = history.Snapshot();

        Assert.Equal(2, yields.Count);
        Assert.Equal(3u, yields[0].EventId);
        Assert.Equal(2u, yields[1].EventId);
    }

    [Fact]
    public void Add_CopiesTheParameters()
    {
        var parameters = new[] { 1, 2 };
        var history = new YieldHistory(2);
        history.Add(new YieldRecord(1, 0, 3, parameters, 0));

        parameters[0] = 99;

        Assert.Equal(new[] { 1, 2 }, history.Snapshot()[0].Parameters);
    }

    [Fact]
    public void Add_KeepsTheSceneAndId()
    {
        var history = new YieldHistory(2);
        history.Add(new YieldRecord(12, 7, 33, [4], 0));

        var yield = Assert.Single(history.Snapshot());
        Assert.Equal(12u, yield.EventId);
        Assert.Equal(7, yield.Scene);
        Assert.Equal(33, yield.YieldId);
    }

    [Fact]
    public void Clear_RemovesEveryRecord()
    {
        var history = new YieldHistory(2);
        history.Add(Record(1, 10));
        history.Add(Record(2, 20));

        history.Clear();

        Assert.Equal(0, history.Count);
        Assert.Empty(history.Snapshot());
    }

    [Fact]
    public void Constructor_RejectsANonPositiveCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new YieldHistory(0));
    }

    [Fact]
    public void Snapshot_MatchesLastRecordsNewestFirst_AcrossWrapArounds()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 50; run++)
        {
            var capacity = random.Next(1, 11);
            var history = new YieldHistory(capacity);
            var records = new List<YieldRecord>();

            for (var i = 0; i < random.Next(0, 30); i++)
            {
                var record = new YieldRecord((uint)i, (short)random.Next(-1, 10), (byte)i, [i, i + 1], i);
                records.Add(record);
                history.Add(record);
            }

            var snapshot = history.Snapshot();
            var expected = records.TakeLast(capacity).Reverse().ToList();

            Assert.Equal(expected.Count, snapshot.Count);
            for (var i = 0; i < expected.Count; i++)
            {
                Assert.Equal(expected[i].EventId, snapshot[i].EventId);
                Assert.Equal(expected[i].Scene, snapshot[i].Scene);
                Assert.Equal(expected[i].YieldId, snapshot[i].YieldId);
                Assert.Equal(expected[i].Parameters, snapshot[i].Parameters);
                Assert.Equal(expected[i].Timestamp, snapshot[i].Timestamp);
            }
        }
    }
}
