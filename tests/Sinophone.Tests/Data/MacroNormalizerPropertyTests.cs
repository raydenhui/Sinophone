using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// <see cref="MacroNormalizerTests"/> checks one hand-picked line per rule. These tests hold
/// the normalization and display-cleaning invariants over generated combinations of macros,
/// aliases, emphasis, whitespace, and player placeholders.
/// </summary>
public class MacroNormalizerPropertyTests
{
    private static readonly string[] Fragments =
    [
        "Hello", "there.", "the", " ", "  ", "\t", "\n", "World",
        "<br>", "<Sheet(ENpcResident,1,1)/>", "<Highlight>", "</Highlight>",
        "<UIForeground>F20223</UIForeground>", "<UIGlow>F20223</UIGlow>",
        "<Unknown60>0262</Unknown60>", "<squeal>", "*", "**",
        "Player Player", "78th", "a.m.", "（", "）", "……",
        "<If(PlayerParameter(4))>Sir<Else/>Madam</If>", "ObjectParameter(1)",
    ];

    private static readonly string[] SpeakerPrefixes =
    [
        "", "", "", "(-Retainer-)", "(-???-)", "(-Voice from the Past-)",
    ];

    private const string PlayerName = "Y'shtola Rhul";

    [Fact]
    public void NormalizeKey_And_CleanForDisplay_HoldAllInvariants_ForEveryGeneratedLine()
    {
        var random = new Random(20261127);

        for (var run = 0; run < 300; run++)
        {
            var pieces = random.Next(1, 10);
            var builder = new System.Text.StringBuilder();
            builder.Append(SpeakerPrefixes[random.Next(SpeakerPrefixes.Length)]);

            for (var i = 0; i < pieces; i++)
                builder.Append(Fragments[random.Next(Fragments.Length)]);

            var text = builder.ToString();

            var key = MacroNormalizer.NormalizeKey(text);
            Assert.Equal(key, MacroNormalizer.NormalizeKey(key));
            Assert.DoesNotContain("  ", key);
            Assert.DoesNotContain("\n", key);
            Assert.DoesNotContain("\t", key);
            Assert.DoesNotContain("<Sheet(", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<Highlight>", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<UIForeground>", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<UIGlow>", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<Unknown", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<If(", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<Switch(", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("*", key);
            Assert.DoesNotContain("-Retainer-", key);
            Assert.DoesNotContain("Voice from the Past", key);

            if (key.Length > 0)
            {
                Assert.False(char.IsWhiteSpace(key[0]), $"leading space in '{key}' from '{text}'");
                Assert.False(char.IsWhiteSpace(key[^1]), $"trailing space in '{key}' from '{text}'");
            }

            if (text.Contains("<squeal>", StringComparison.Ordinal))
                Assert.Contains("<squeal>", key, StringComparison.Ordinal);

            var display = MacroNormalizer.CleanForDisplay(text, _ => true, PlayerName);
            Assert.DoesNotContain("ObjectParameter(", display, StringComparison.Ordinal);
            Assert.DoesNotContain("<UIForeground>", display, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<UIGlow>", display, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<Unknown", display, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<If(", display, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<Switch(", display, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<Sheet(", display, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<Highlight>", display, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\r", display);
            Assert.DoesNotContain("-Retainer-", display);
        }
    }
}
