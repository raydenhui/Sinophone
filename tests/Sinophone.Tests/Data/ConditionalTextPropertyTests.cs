using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// The dumps keep conditionals as text. A dropped branch is a miss; a tag left in the
/// result is visible to the player. The examples pin one nesting; this holds the rule
/// over generated nested <c>If</c> and <c>Switch</c> shapes.
/// </summary>
public class ConditionalTextPropertyTests
{
    private static readonly string[] Conditions =
    [
        "PlayerParameter(4)", "GreaterThan(IntegerParameter(1),0)", "SomethingElse",
    ];

    private static readonly string[] Words = ["alpha", "beta", "gamma", "delta"];

    [Fact]
    public void Resolve_LeavesNoConditionalTag_ForEveryGeneratedShape()
    {
        foreach (var text in Generate())
        {
            Assert.True(ConditionalText.HasConditional(text));

            AssertHasNoConditionalTag(ConditionalText.Resolve(text, _ => true));
            AssertHasNoConditionalTag(ConditionalText.Resolve(text, _ => false));
            AssertHasNoConditionalTag(ConditionalText.Resolve(text, _ => null));
            AssertHasNoConditionalTag(ConditionalText.Resolve(text, null));
        }
    }

    private static void AssertHasNoConditionalTag(string text)
    {
        Assert.DoesNotContain("<If(", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<Switch(", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<Else", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<Case(", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("</If>", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("</Switch>", text, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Generate()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 150; run++)
            yield return Build(random, random.Next(1, 4));
    }

    private static string Build(Random random, int depth)
    {
        if (depth == 0)
            return Words[random.Next(Words.Length)];

        if (random.Next(2) == 0)
        {
            var condition = Conditions[random.Next(Conditions.Length)];
            var onTrue = Build(random, depth - 1);
            var onFalse = Build(random, depth - 1);

            return random.Next(4) == 0
                ? $"<If({condition})>{onTrue}</If>"
                : $"<If({condition})>{onTrue}<Else/>{onFalse}</If>";
        }

        var cases = random.Next(1, 4);
        var builder = new System.Text.StringBuilder("<Switch(IntegerParameter(1))>");
        for (var i = 1; i <= cases; i++)
            builder.Append($"<Case({i})>{Build(random, depth - 1)}</Case>");

        builder.Append("</Switch>");
        return builder.ToString();
    }
}
