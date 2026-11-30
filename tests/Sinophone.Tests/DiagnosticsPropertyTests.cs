using Sinophone.Data;
using Sinophone.Diagnostics;
using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// The yield history and the yield identity rule are the base of the next matcher fix.
/// A false positive would show another line, so the rule is held over generated records.
/// </summary>
public class DiagnosticsPropertyTests
{
    [Fact]
    public void YieldHistory_Snapshot_IsTheLastRecords_NewestFirst()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var capacity = random.Next(1, 11);
            var history = new YieldHistory(capacity);
            var records = new List<YieldRecord>();

            for (var i = 0; i < random.Next(0, 30); i++)
            {
                var record = new YieldRecord(
                    (uint)i,
                    (short)random.Next(-1, 10),
                    (byte)i,
                    [i, i + 1],
                    i);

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

    [Fact]
    public void YieldHistory_Add_CopiesTheParameters()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var parameters = Enumerable.Range(0, random.Next(0, 5)).ToArray();
            var expected = parameters.ToArray();
            var history = new YieldHistory(2);
            history.Add(new YieldRecord(1, 0, (byte)run, parameters, run));

            if (parameters.Length > 0)
                parameters[0] = 999;

            Assert.Equal(expected, history.Snapshot()[0].Parameters);
        }
    }

    [Fact]
    public void YieldHistory_Clear_RemovesEveryRecord()
    {
        var history = new YieldHistory(4);
        history.Add(new YieldRecord(1, 0, 1, [], 0));
        history.Add(new YieldRecord(2, 0, 2, [], 0));

        history.Clear();

        Assert.Equal(0, history.Count);
        Assert.Empty(history.Snapshot());
    }

    [Fact]
    public void YieldIdentity_ResolvesOnlyTheYieldRowAndMatchingText()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var rowId = (uint)random.Next(1, 200);
            var value = "Line " + run + ".";
            var line = new LuaTextLine(
                $"TEXT_TEST_{rowId}",
                value,
                rowId,
                ScriptTextTemplate.BuildFromPlainText(value));
            var yield = new YieldRecord(1, 0, (byte)rowId, [], run);

            Assert.True(YieldIdentity.TryResolve(yield, [line], value, out var found));
            Assert.Equal(line, found);

            Assert.False(YieldIdentity.TryResolve(yield with { YieldId = (byte)(rowId + 1) }, [line], value, out _));
            Assert.False(YieldIdentity.TryResolve(yield, [line], value + "x", out _));
            Assert.False(YieldIdentity.TryResolve(yield, null, value, out _));
            Assert.Null(YieldIdentity.Find(yield, null));
        }
    }
}
