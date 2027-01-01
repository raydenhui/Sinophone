using Sinophone.Data;
using Sinophone.Diagnostics;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public class YieldIdentityTests
{
    private static LuaTextLine Line(uint rowId, string value)
        => new($"TEXT_TEST_{rowId}", value, rowId, ScriptTextTemplate.BuildFromPlainText(value));

    [Fact]
    public void Find_ReturnsTheLineWhoseRowIdIsTheYieldId()
    {
        var yield = new YieldRecord(1, 0, 12, [], 0);
        var line = Line(12, "Hello, Player.");

        Assert.Equal(line, YieldIdentity.Find(yield, [line]));
    }

    [Fact]
    public void Find_ReturnsNull_WhenTheYieldIdIsMissing()
    {
        var yield = new YieldRecord(1, 0, 99, [], 0);

        Assert.Null(YieldIdentity.Find(yield, [Line(12, "Hello, Player.")]));
    }

    [Fact]
    public void Find_ReturnsNull_ForNoTexts()
    {
        var yield = new YieldRecord(1, 0, 12, [], 0);

        Assert.Null(YieldIdentity.Find(yield, null));
    }

    [Fact]
    public void TryResolve_ReturnsTheLineWhoseTemplateMatches()
    {
        var yield = new YieldRecord(1, 0, 12, [], 0);
        var line = Line(12, "Hello, Player.");

        Assert.True(YieldIdentity.TryResolve(yield, [line], "Hello, Player.", out var found));
        Assert.Equal(line, found);
    }

    [Fact]
    public void TryResolve_RejectsAReusedKey()
    {
        var yield = new YieldRecord(1, 0, 12, [], 0);
        var line = Line(12, "Hello, Player.");

        Assert.False(YieldIdentity.TryResolve(yield, [line], "Goodbye, Player.", out _));
    }

    [Fact]
    public void TryResolve_RejectsAnEmptyDisplayedLine()
    {
        var yield = new YieldRecord(1, 0, 12, [], 0);
        var line = Line(12, "Hello, Player.");

        Assert.False(YieldIdentity.TryResolve(yield, [line], " ", out _));
    }

    [Fact]
    public void TryResolve_ReturnsFalse_WhenTheYieldDoesNotNameALine()
    {
        var yield = new YieldRecord(1, 0, 99, [], 0);

        Assert.False(YieldIdentity.TryResolve(yield, [Line(12, "Hello, Player.")], "Hello, Player.", out _));
    }

    [Fact]
    public void TryResolve_RejectsAPureWildcardTemplate()
    {
        var yield = new YieldRecord(1, 0, 12, [], 1_000);
        var line = new LuaTextLine("TEXT_WILDCARD_12", "<If(...)/>", 12, ScriptTextTemplate.WildcardString);

        Assert.False(YieldIdentity.TryResolve(yield, [line], "Anything at all.", out _));
    }

    [Fact]
    public void TryResolveFromHistory_PrefersNewestFreshMatchingYield()
    {
        var history = new YieldHistory(8);
        history.Add(new YieldRecord(100, 1, 10, [], 1_000));
        history.Add(new YieldRecord(100, 1, 20, [], 2_000));

        var lines = new[]
        {
            Line(10, "Floor one."),
            Line(20, "Floor one."),
        };

        var ok = YieldIdentity.TryResolveFromHistory(
            history.Snapshot(),
            eventId: 100,
            handlerScene: 1,
            lines,
            "Floor one.",
            nowMs: 2_500,
            out var resolved,
            out var matchedYield);

        Assert.True(ok);
        Assert.Equal(20u, resolved.RowId);
        Assert.Equal(20, matchedYield.YieldId);
    }

    [Fact]
    public void TryResolveFromHistory_SkipsStaleWrongEventAndMismatchingScene()
    {
        var lines = new[] { Line(12, "Floor one.") };
        YieldRecord[] yields =
        [
            new(EventId: 100, Scene: 2, YieldId: 12, Parameters: [], Timestamp: 9_000),
            new(EventId: 200, Scene: 1, YieldId: 12, Parameters: [], Timestamp: 9_000),
            new(EventId: 100, Scene: 1, YieldId: 12, Parameters: [], Timestamp: 1_000),
        ];

        Assert.False(YieldIdentity.TryResolveFromHistory(
            yields, 100, handlerScene: 1, lines, "Floor one.", nowMs: 10_000, out _, out _));

        // Handler scene -1 (unset) matches a yield with a specific scene when fresh.
        Assert.True(YieldIdentity.TryResolveFromHistory(
            [new(EventId: 100, Scene: 2, YieldId: 12, Parameters: [], Timestamp: 9_000)],
            100,
            handlerScene: -1,
            lines,
            "Floor one.",
            nowMs: 10_000,
            out var resolved,
            out _));
        Assert.Equal(12u, resolved.RowId);

        // Yield scene -1 matches a handler with a specific scene when fresh.
        Assert.True(YieldIdentity.TryResolveFromHistory(
            [new(EventId: 100, Scene: -1, YieldId: 12, Parameters: [], Timestamp: 9_000)],
            100,
            handlerScene: 3,
            lines,
            "Floor one.",
            nowMs: 10_000,
            out resolved,
            out _));
        Assert.Equal(12u, resolved.RowId);
    }

    [Fact]
    public void HasFreshYieldForEvent_RespectsTtlAndEventId()
    {
        YieldRecord[] yields =
        [
            new(100, 0, 1, [], 1_000),
            new(200, 0, 2, [], 9_000),
        ];

        Assert.False(YieldIdentity.HasFreshYieldForEvent(yields, 100, nowMs: 10_000));
        Assert.True(YieldIdentity.HasFreshYieldForEvent(yields, 200, nowMs: 10_000));
    }
}
