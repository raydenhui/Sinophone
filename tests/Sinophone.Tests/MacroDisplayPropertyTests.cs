using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// The normalizer runs on every lookup and every display. The example tests pin one
/// macro per rule; these hold the rule over generated combinations of macros, aliases,
/// emphasis, whitespace, and player placeholders.
/// </summary>
public class MacroDisplayPropertyTests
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
    public void NormalizeKey_LeavesNoKnownMacro_ForEveryGeneratedLine()
    {
        foreach (var text in Generate())
        {
            var key = MacroNormalizer.NormalizeKey(text);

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
            Assert.DoesNotContain("\n", key);
            Assert.DoesNotContain("\t", key);
        }
    }

    [Fact]
    public void NormalizeKey_KeepsASoundMarker_ForEveryGeneratedLineWithOne()
    {
        foreach (var text in Generate().Where(text => text.Contains("<squeal>", StringComparison.Ordinal)))
            Assert.Contains("<squeal>", MacroNormalizer.NormalizeKey(text), StringComparison.Ordinal);
    }

    [Fact]
    public void CleanForDisplay_LeavesNoKnownMacro_ForEveryGeneratedLine()
    {
        foreach (var text in Generate())
        {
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

    [Fact]
    public void CleanForDisplay_FillsThePlayerObjectParameter_WhenANameIsGiven()
    {
        const string text = "Hello, <Highlight>ObjectParameter(1)</Highlight>.";

        var display = MacroNormalizer.CleanForDisplay(text, _ => true, PlayerName);

        Assert.Contains(PlayerName, display, StringComparison.Ordinal);
        Assert.DoesNotContain("ObjectParameter(", display, StringComparison.Ordinal);
    }

    [Fact]
    public void RestorePlayerNamePlaceholder_PutsThePlaceholderBack()
    {
        var key = $"Ah, {PlayerName}, you came.";

        var restored = MacroNormalizer.RestorePlayerNamePlaceholder(key, PlayerName);

        Assert.Contains("Player Player", restored, StringComparison.Ordinal);
        Assert.DoesNotContain(PlayerName, restored, StringComparison.Ordinal);
        Assert.Equal(restored, MacroNormalizer.RestorePlayerNamePlaceholder(restored, PlayerName));
        Assert.Same(key, MacroNormalizer.RestorePlayerNamePlaceholder(key, null));
        Assert.Same(key, MacroNormalizer.RestorePlayerNamePlaceholder(key, " "));
    }

    [Fact]
    public void ResolveIntegerParameters_RemovesEveryParameter_ForEveryGeneratedList()
    {
        for (var run = 0; run < 500; run++)
        {
            var first = 1_000 + run;
            var second = 2_000 + run;
            var text = $"Value IntegerParameter(1) and IntegerParameter(3).";

            var resolved = MacroNormalizer.ResolveIntegerParameters(text, [first, second]);

            Assert.DoesNotContain("IntegerParameter(", resolved, StringComparison.Ordinal);
            Assert.Equal($"Value {first} and .", resolved);
        }

        Assert.Equal(
            "Value .",
            MacroNormalizer.ResolveIntegerParameters("Value IntegerParameter(1).", null));
    }

    private static IEnumerable<string> Generate()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 3_000; run++)
        {
            var pieces = random.Next(1, 10);
            var builder = new System.Text.StringBuilder();
            builder.Append(SpeakerPrefixes[random.Next(SpeakerPrefixes.Length)]);

            for (var i = 0; i < pieces; i++)
                builder.Append(Fragments[random.Next(Fragments.Length)]);

            yield return builder.ToString();
        }
    }
}
