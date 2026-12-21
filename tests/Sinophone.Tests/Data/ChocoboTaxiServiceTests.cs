using Sinophone.Data;

namespace Sinophone.Tests;

public class ChocoboTaxiServiceTests
{
    [Theory]
    [InlineData("Chocobokeep", 0u)]
    [InlineData("chocobo porter", 0u)]
    [InlineData("Falcon Porter", 100u)]
    [InlineData("Kojin Porter", 100u)]
    [InlineData("Amarokeep", 200u)]
    [InlineData("alpaca handler", 300u)]
    public void FamilyOfSpeaker_MapsKnownServicesCaseInsensitively(string speaker, uint expected)
        => Assert.Equal(expected, ChocoboTaxiService.FamilyOfSpeaker(speaker));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Skywatcher")]
    public void FamilyOfSpeaker_ReturnsNull_ForUnknownOrBlankSpeaker(string? speaker)
        => Assert.Null(ChocoboTaxiService.FamilyOfSpeaker(speaker));

    [Theory]
    [InlineData("TEXT_CHOCOBOTAXISTAND_00000_HELP5", 0u)]
    [InlineData("TEXT_CHOCOBOTAXISTAND_00100_HELP5", 100u)]
    [InlineData("TEXT_CHOCOBOTAXISTAND_00200_HELP5", 200u)]
    [InlineData("TEXT_CHOCOBOTAXISTAND_00300_HELP5", 300u)]
    public void FamilyOfScriptKey_ParsesFiveDigitFamily(string scriptKey, uint expected)
        => Assert.Equal(expected, ChocoboTaxiService.FamilyOfScriptKey(scriptKey));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("TEXT_VOICEMAN_06005_000910_JULLUS")]
    [InlineData("TEXT_CHOCOBOTAXISTAND_000")]
    [InlineData("TEXT_CHOCOBOTAXISTAND_ABCDE_HELP5")]
    public void FamilyOfScriptKey_ReturnsNull_ForInvalidOrNonStandKeys(string? scriptKey)
        => Assert.Null(ChocoboTaxiService.FamilyOfScriptKey(scriptKey));

    [Fact]
    public void HoldsFamily_MatchesOnlyKeysWithZeroPaddedFamilyPrefix()
    {
        string[] keys = ["TEXT_CHOCOBOTAXISTAND_00100_HELP5"];

        Assert.True(ChocoboTaxiService.HoldsFamily(keys, 100));
        Assert.False(ChocoboTaxiService.HoldsFamily(keys, 0));
        Assert.False(ChocoboTaxiService.HoldsFamily(keys, 200));
    }
}
