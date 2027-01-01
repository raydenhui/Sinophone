using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// Guards the Grand Company conditions that repeat the player's name in some
/// localized lines. Only the player's current company may render.
/// </summary>
public class PlayerConditionEvaluatorTests
{
    [Theory]
    [InlineData("GreaterThan(PlayerParameter(52),0)", 1u, 5, true)]
    [InlineData("GreaterThan(PlayerParameter(52),0)", 2u, 5, false)]
    [InlineData("LessThan(PlayerParameter(53),127)", 2u, 5, true)]
    [InlineData("LessThan(PlayerParameter(53),127)", 1u, 5, false)]
    [InlineData("PlayerParameter(54)", 3u, 0, true)]
    public void Evaluate_UsesOnlyTheCurrentGrandCompany(
        string condition,
        uint companyRow,
        int rank,
        bool expected)
    {
        Assert.Equal(expected, PlayerConditionEvaluator.Evaluate(condition, false, companyRow, rank));
    }

    [Theory]
    [InlineData("GreaterThan(PlayerParameter(52),0)", 1u, 0, false)]
    [InlineData("LessThan(PlayerParameter(52),127)", 1u, 127, false)]
    [InlineData("LessThan(PlayerParameter(52),127)", 1u, 126, true)]
    public void Evaluate_ComparesTheCurrentCompanyRank(
        string condition,
        uint companyRow,
        int rank,
        bool expected)
    {
        Assert.Equal(expected, PlayerConditionEvaluator.Evaluate(condition, false, companyRow, rank));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Evaluate_AnswersPlayerGender(bool isFemale)
    {
        Assert.Equal(isFemale,
            PlayerConditionEvaluator.Evaluate("PlayerParameter(4)", isFemale, 0, 0));
    }

    [Fact]
    public void Evaluate_ReturnsNull_ForUnknownCondition()
    {
        Assert.Null(PlayerConditionEvaluator.Evaluate("Weather(1)", false, 0, 0));
    }

    [Theory]
    [InlineData("Equal(PlayerParameter(4),0)", true, false)]
    [InlineData("Equal(PlayerParameter(4),0)", false, true)]
    [InlineData("Equal(0,PlayerParameter(4))", true, false)]
    [InlineData("Equal(0,PlayerParameter(4))", false, true)]
    [InlineData("NotEqual(PlayerParameter(4),1)", true, false)]
    [InlineData("NotEqual(PlayerParameter(4),1)", false, true)]
    [InlineData("NotEqual(1,PlayerParameter(4))", true, false)]
    [InlineData("NotEqual(1,PlayerParameter(4))", false, true)]
    [InlineData("Equal(PlayerParameter(4),1)", true, true)]
    [InlineData("Equal(PlayerParameter(4),1)", false, false)]
    [InlineData("NotEqual(PlayerParameter(4),0)", true, true)]
    [InlineData("NotEqual(PlayerParameter(4),0)", false, false)]
    public void Evaluate_HandlesNegatedAndInvertedPlayerGenderComparisons(
        string condition,
        bool isFemale,
        bool expected)
    {
        Assert.Equal(expected, PlayerConditionEvaluator.Evaluate(condition, isFemale, 0, 0));
    }

    [Theory]
    [InlineData("Equal(PlayerParameter(52),0)", 1u, 0, true)]
    [InlineData("Equal(PlayerParameter(52),0)", 1u, 3, false)]
    [InlineData("Equal(PlayerParameter(52),0)", 2u, 5, true)]
    [InlineData("Equal(0,PlayerParameter(52))", 2u, 5, true)]
    [InlineData("NotEqual(PlayerParameter(52),0)", 1u, 0, false)]
    [InlineData("NotEqual(PlayerParameter(52),0)", 1u, 3, true)]
    [InlineData("NotEqual(PlayerParameter(52),0)", 2u, 5, false)]
    [InlineData("GreaterThan(PlayerParameter(52),5)", 1u, 5, false)]
    [InlineData("GreaterThan(PlayerParameter(52),5)", 1u, 6, true)]
    [InlineData("GreaterThan(5,PlayerParameter(52))", 1u, 4, true)]
    [InlineData("GreaterThanOrEqual(PlayerParameter(52),9)", 1u, 1, false)]
    [InlineData("GreaterThanOrEqual(PlayerParameter(52),9)", 1u, 9, true)]
    [InlineData("GreaterThanOrEqual(9,PlayerParameter(52))", 1u, 8, true)]
    [InlineData("LessThan(PlayerParameter(52),9)", 1u, 8, true)]
    [InlineData("LessThan(PlayerParameter(52),9)", 1u, 9, false)]
    [InlineData("LessThan(9,PlayerParameter(52))", 1u, 10, true)]
    [InlineData("LessThanOrEqual(PlayerParameter(52),9)", 1u, 9, true)]
    [InlineData("LessThanOrEqual(PlayerParameter(52),9)", 1u, 10, false)]
    [InlineData("LessThanOrEqual(9,PlayerParameter(52))", 1u, 10, true)]
    public void Evaluate_HandlesAllSixGrandCompanyOperatorsAndSymmetry(
        string condition,
        uint companyRow,
        int rank,
        bool expected)
        => Assert.Equal(expected, PlayerConditionEvaluator.Evaluate(condition, false, companyRow, rank));

    [Fact]
    public void Evaluate_ReturnsNull_ForUnrecognizedGrandCompanyExpression()
    {
        Assert.Null(PlayerConditionEvaluator.Evaluate("UnknownOp(PlayerParameter(52),1)", false, 1u, 5));
        Assert.Null(PlayerConditionEvaluator.Evaluate("GreaterThan(PlayerParameter(52),abc)", false, 1u, 5));
    }

    [Fact]
    public void CreateConditionEvaluator_ReturnsNullWhenPlayerStateNotLoaded()
    {
        var unloaded = Plugin.CreateConditionEvaluator(loaded: false, isFemale: false, grandCompanyRowId: 1u, grandCompanyRank: 9);
        Assert.Null(unloaded("PlayerParameter(4)"));
        Assert.Null(unloaded("GreaterThan(PlayerParameter(52),0)"));

        var loaded = Plugin.CreateConditionEvaluator(loaded: true, isFemale: true, grandCompanyRowId: 1u, grandCompanyRank: 9);
        Assert.True(loaded("PlayerParameter(4)"));
        Assert.True(loaded("GreaterThan(PlayerParameter(52),5)"));
    }
}
