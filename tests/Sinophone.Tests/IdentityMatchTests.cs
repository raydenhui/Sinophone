using Sinophone.Diagnostics;

namespace Sinophone.Tests;

public class IdentityMatchTests
{
    [Fact]
    public void MatchesAddonRow_MatchesTheUnknownShape()
    {
        Assert.True(IdentityMatch.MatchesAddonRow("Discard UNKNOWN?", "Discard Copper Ore?"));
    }

    [Fact]
    public void MatchesAddonRow_MatchesTheBlankGapShape()
    {
        Assert.True(IdentityMatch.MatchesAddonRow(
            "Placing  in the armoire",
            "Placing Copper Ore in the armoire"));
    }

    [Fact]
    public void MatchesAddonRow_RejectsAnotherPrompt()
    {
        Assert.False(IdentityMatch.MatchesAddonRow("Trade", "Request Trade"));
    }

    [Fact]
    public void MatchesAddonRow_RejectsAnEmptyPrompt()
    {
        Assert.False(IdentityMatch.MatchesAddonRow("Trade", " "));
    }
}
