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
}
