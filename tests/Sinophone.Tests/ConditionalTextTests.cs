using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// The CN and TC dumps keep conditionals as text such as
/// <c>&lt;If(PlayerParameter(4))&gt;大姐&lt;Else/&gt;小哥&lt;/If&gt;</c>.
/// </summary>
public class ConditionalTextTests
{
    [Fact]
    public void HasConditional_FindsIfAndSwitch()
    {
        Assert.True(ConditionalText.HasConditional("a<If(X)>b<Else/>c</If>"));
        Assert.True(ConditionalText.HasConditional("a<Switch(X)><Case(1)>b</Case></Switch>"));
        Assert.False(ConditionalText.HasConditional("plain text<br>"));
    }

    [Fact]
    public void Resolve_PicksTrueBranch_WhenConditionIsTrue()
    {
        var text = "<If(PlayerParameter(4))>大姐<Else/>小哥</If>，你好。";

        Assert.Equal("大姐，你好。", ConditionalText.Resolve(text, _ => true));
    }

    [Fact]
    public void Resolve_PicksFalseBranch_WhenConditionIsFalse()
    {
        var text = "<If(PlayerParameter(4))>大姐<Else/>小哥</If>，你好。";

        Assert.Equal("小哥，你好。", ConditionalText.Resolve(text, _ => false));
    }

    [Fact]
    public void Resolve_PicksTrueBranch_WhenConditionIsUnknown()
    {
        Assert.Equal("A", ConditionalText.Resolve("<If(SomethingElse)>A<Else/>B</If>", _ => null));
    }

    [Fact]
    public void Resolve_HandlesNestedConditionals()
    {
        var text = "<If(A)>a<If(B)>b<Else/>B</If><Else/>x</If>";

        Assert.Equal("aB", ConditionalText.Resolve(text, condition => condition == "A"));
        Assert.Equal("x", ConditionalText.Resolve(text, _ => false));
    }

    [Fact]
    public void Resolve_PassesConditionWithoutTagSyntax()
    {
        // The evaluator compares against "PlayerParameter(4)", so the closing
        // parenthesis of <If(...)> must not end up in the condition.
        string? seen = null;

        ConditionalText.Resolve("<If(PlayerParameter(4))>大姐<Else/>小哥</If>", condition =>
        {
            seen = condition;
            return true;
        });

        Assert.Equal("PlayerParameter(4)", seen);
    }

    [Fact]
    public void Resolve_PicksFirstCase_ForSwitch()
    {
        var text = "<Switch(X)><Case(1)>一</Case><Case(2)>二</Case></Switch>";

        Assert.Equal("一", ConditionalText.Resolve(text, _ => null));
    }

    [Fact]
    public void Resolve_KeepsOtherTags_ForTheNormalizerToStrip()
    {
        var text = "<If(A)><Highlight>你好</Highlight><Else/>再见</If>";

        Assert.Equal("<Highlight>你好</Highlight>", ConditionalText.Resolve(text, _ => true));
    }

    [Fact]
    public void Resolve_SelectsMatchingSwitchCaseIncludingNestedSwitches()
    {
        const string text =
            "<Switch(Outer)><Case(1)>一</Case><Case(2)>前<Switch(Inner)><Case(1)>甲</Case><Case(2)>乙</Case><Case(3)>丙</Case></Switch>後</Case><Case(3)>三</Case></Switch>";

        var resolved = ConditionalText.Resolve(
            text,
            evaluate: null,
            evaluateSwitch: expr => expr switch
            {
                "Outer" => 2,
                "Inner" => 3,
                _ => null,
            });

        Assert.Equal("前丙後", resolved);
    }

    [Fact]
    public void Resolve_UsesPreferTrueOnUnknown_WhenEvaluateReturnsNull()
    {
        const string text = "<If(Unknown)>長分支<Else/>短</If>";

        var resolved = ConditionalText.Resolve(
            text,
            evaluate: _ => null,
            evaluateSwitch: null,
            preferTrueOnUnknown: (onTrue, onFalse) => onTrue.Length < onFalse.Length);

        Assert.Equal("短", resolved);
    }

    [Fact]
    public void Resolve_KeepsUnmatchedSwitchIntact_WhenRequestedByCaller()
    {
        const string text = "前往<Switch(IntegerParameter(1))><Case(1)>利姆薩</Case><Case(2)>格里達尼亞</Case></Switch>嗎？";

        var kept = ConditionalText.Resolve(
            text,
            evaluate: null,
            evaluateSwitch: _ => null,
            keepSwitchOnUnmatched: expr => expr == "IntegerParameter(1)");

        Assert.Equal(text, kept);

        var dropped = ConditionalText.Resolve(
            text,
            evaluate: null,
            evaluateSwitch: _ => null,
            keepSwitchOnUnmatched: _ => false);

        Assert.Equal("前往利姆薩嗎？", dropped);
    }

    [Fact]
    public void Resolve_HandlesMalformedAndUnclosedTagsSafely()
    {
        Assert.Equal("<If(A)>unclosed", ConditionalText.Resolve("<If(A)>unclosed", _ => true));
        Assert.Equal("<Switch(X)><Case(1)>unclosed", ConditionalText.Resolve("<Switch(X)><Case(1)>unclosed", _ => true));
        Assert.Equal(string.Empty, ConditionalText.Resolve("<Switch(X)><Case(1)>unclosedCase</Switch>", _ => true));
        Assert.Equal("<If(A)", ConditionalText.Resolve("<If(A)", _ => true));
    }

    [Fact]
    public void Resolve_BailsOutSafely_BeyondMaxNestingDepth()
    {
        const int depth = 40;
        var text = string.Concat(Enumerable.Repeat("<If(A)>", depth))
                   + "leaf"
                   + string.Concat(Enumerable.Repeat("</If>", depth));

        var resolved = ConditionalText.Resolve(text, _ => true);

        Assert.Contains("leaf", resolved, StringComparison.Ordinal);
        // Inner conditionals beyond MaxDepth (32) are copied verbatim rather than overflowing the stack.
        Assert.Contains("<If(A)>", resolved, StringComparison.Ordinal);
    }
}
