using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// Holds the template rules over generated dump-shaped prompts. The example tests pin one
/// prompt per rule; this checks all invariants together in one pass: matching, rejecting a
/// fixed-character edit, anchored prefix/suffix, capture count, and CanIdentify.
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
    public void Template_HoldsMatchingAnchoringCaptureAndIdentifyInvariants_ForEveryGeneratedShape()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 200; run++)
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
            var normalized = MacroNormalizer.NormalizeKey(filled);

            Assert.True(ScriptTextTemplate.CanIdentify(template));
            Assert.True(ScriptTextTemplate.Matches(template, normalized));
            Assert.False(ScriptTextTemplate.Matches(template, MacroNormalizer.NormalizeKey(changed)));
            Assert.False(ScriptTextTemplate.Matches(template, "prefix " + normalized));
            Assert.False(ScriptTextTemplate.Matches(template, normalized + " extra"));
            Assert.True(ScriptTextTemplate.TryMatch(template, normalized, out var captures));
            Assert.Equal(gapCount, captures.Length);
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
