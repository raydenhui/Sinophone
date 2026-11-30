using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// Holds the template rules over many dump-shaped prompts. The example tests pin one
/// prompt per rule; these check the rule a lookup depends on: a template matches the
/// line it was built from and rejects a line that changed a fixed character.
/// </summary>
public class ScriptTextTemplatePropertyTests
{
    private static readonly string[] Words =
    [
        "Accept", "Teleport", "Discard", "Repair", "Proceed", "reduced", "rewards",
        "quality", "armoire", "please",
    ];

    private static readonly string[] Values = ["Copper Ore", "7", "the item", "42", "a sack"];

    [Fact]
    public void Template_MatchesTheFilledLine_ForEveryGeneratedShape()
    {
        foreach (var (template, filled, _, _) in Generate())
            Assert.True(ScriptTextTemplate.Matches(template, MacroNormalizer.NormalizeKey(filled)));
    }

    [Fact]
    public void Template_RejectsATextThatDiffersInAFixedCharacter()
    {
        foreach (var (template, _, changed, _) in Generate())
            Assert.False(ScriptTextTemplate.Matches(template, MacroNormalizer.NormalizeKey(changed)));
    }

    [Fact]
    public void Template_RequiresAnchoredPrefixAndSuffix()
    {
        foreach (var (template, filled, _, _) in Generate())
        {
            var normalized = MacroNormalizer.NormalizeKey(filled);

            Assert.True(ScriptTextTemplate.Matches(template, normalized));
            Assert.False(ScriptTextTemplate.Matches(template, "prefix " + normalized));
            Assert.False(ScriptTextTemplate.Matches(template, normalized + " extra"));
        }
    }

    [Fact]
    public void TryMatch_ReturnsOneCaptureForEveryGap()
    {
        foreach (var (template, filled, _, gaps) in Generate())
        {
            Assert.True(
                ScriptTextTemplate.TryMatch(
                    template,
                    MacroNormalizer.NormalizeKey(filled),
                    out var captures));
            Assert.Equal(gaps, captures.Length);
        }
    }

    [Fact]
    public void CanIdentify_IsTrueForEveryGeneratedTemplate()
    {
        foreach (var (template, _, _, _) in Generate())
            Assert.True(ScriptTextTemplate.CanIdentify(template));
    }

    [Fact]
    public void CanIdentify_IsFalseOnlyForATemplateWithTooLittleFixedText()
    {
        // The #233 rule: a value that is one whole conditional becomes a single wildcard,
        // and a wildcard alone matches every line.
        Assert.False(ScriptTextTemplate.CanIdentify(ScriptTextTemplate.BuildFromPlainText("UNKNOWN")));
        Assert.False(ScriptTextTemplate.CanIdentify(ScriptTextTemplate.BuildFromPlainText("A UNKNOWN")));
        Assert.True(ScriptTextTemplate.CanIdentify(ScriptTextTemplate.BuildFromPlainText("Abcd UNKNOWN")));
    }

    /// <summary>
    /// A prompt with one or two gaps, always ending in a fixed word. The gap is either
    /// the literal <c>UNKNOWN</c> or a double space, the two shapes the dumps use.
    /// </summary>
    private static IEnumerable<(string Template, string Filled, string Changed, int Gaps)> Generate()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 2_000; run++)
        {
            var gap = random.Next(2) == 0 ? "UNKNOWN" : "  ";
            var gapCount = random.Next(1, 3);
            var builder = new System.Text.StringBuilder();
            builder.Append(Words[random.Next(Words.Length)]);

            for (var i = 0; i < gapCount; i++)
            {
                builder.Append(' ').Append(gap).Append(' ');
                builder.Append(Words[random.Next(Words.Length)]);
            }

            // A fixed tail lets the changed character stay outside every wildcard.
            builder.Append(" please");
            var text = builder.ToString();

            var template = gap == "UNKNOWN"
                ? ScriptTextTemplate.BuildFromPlainText(text)
                : ScriptTextTemplate.BuildBlankGapTemplate(text);

            var filled = text;
            for (var i = 0; i < gapCount; i++)
            {
                var value = Values[random.Next(Values.Length)];
                filled = ReplaceFirst(filled, gap, gap == "UNKNOWN" ? value : $" {value} ");
            }

            var changed = filled[..^1] + (filled[^1] == 'e' ? "x" : "e");
            yield return (template, filled, changed, gapCount);
        }
    }

    private static string ReplaceFirst(string text, string old, string replacement)
    {
        var index = text.IndexOf(old, StringComparison.Ordinal);
        return index < 0
            ? text
            : string.Concat(text.AsSpan(0, index), replacement, text.AsSpan(index + old.Length));
    }
}
