using System.Text;
using Sinophone.Data;

namespace Sinophone.Tests;

public class AddonIndexTests
{
    private static readonly char Wildcard = ScriptTextTemplate.Wildcard;

    [Fact]
    public void TryGetText_ReturnsCapturesIndicesAndMacro()
    {
        var index = new AddonIndex();
        index.AddParameterized(
            new AddonParameterTemplate($"Give me {Wildcard} now.", [1]),
            "現在給我。",
            "在<Format(IntegerParameter(1),4)/>前。");

        Assert.True(index.TryResolveText(
            "Give me the sword now.",
            null,
            (ch, cap, idx, m) =>
            {
                Assert.Equal("現在給我。", ch);
                Assert.Equal(["the sword"], cap);
                Assert.NotNull(idx);
                Assert.Equal([1], idx);
                Assert.Equal("在<Format(IntegerParameter(1),4)/>前。", m);
                return ch;
            },
            out var chinese));

        Assert.Equal("現在給我。", chinese);
    }

    [Fact]
    public void TryResolveText_MissesWhenNoTemplateMatches()
    {
        var index = new AddonIndex();
        index.AddParameterized(new AddonParameterTemplate($"Give me {Wildcard} now.", [1]), "現在給我。", null);

        Assert.False(index.TryResolveText("Sell me the sword later.", null, (ch, _, _, _) => ch, out _));
    }

    [Fact]
    public void TryResolveText_MissesOnAnEmptyKey()
    {
        var index = new AddonIndex();
        index.AddParameterized(new AddonParameterTemplate($"Give me {Wildcard} now.", [1]), "現在給我。", null);

        Assert.False(index.TryResolveText(string.Empty, null, (ch, _, _, _) => ch, out _));
    }

    [Fact]
    public void AddParameterized_DropsShortTemplates()
    {
        var index = new AddonIndex();

        // "Enter ?" would match unrelated prompts such as "Enter the estate hall?".
        index.AddParameterized(new AddonParameterTemplate($"Enter {Wildcard}", [1]), "進入。", null);

        Assert.Equal(0, index.TemplateCount);
        Assert.False(index.TryResolveText("Enter the estate hall", null, (ch, _, _, _) => ch, out _));
    }

    [Fact]
    public void SortTemplates_PutsTheMostLiteralTemplateFirst()
    {
        var index = new AddonIndex();

        // Neither template is literal enough to be dropped, and both match the line.
        index.AddParameterized(
            new AddonParameterTemplate($"Enter the {Wildcard} hall.", [1]),
            "寬鬆",
            null);
        index.AddParameterized(
            new AddonParameterTemplate("Enter the estate hall.", [1]),
            "精確",
            null);

        index.SortTemplates();

        Assert.True(index.TryResolveText("Enter the estate hall.", null, (ch, _, _, _) => ch, out var chinese));
        Assert.Equal("精確", chinese);
    }

    [Fact]
    public void AddPromptVariants_MatchesTheValueTheGameFills()
    {
        var index = new AddonIndex();
        index.AddPromptVariants(
            "Duty calls. Commence battle for\n“UNKNOWN”?",
            "開始戰鬥。",
            null);

        var live = MacroNormalizer.NormalizeKey(
            "Duty calls. Commence battle for\n“Inform the Cold?”");

        Assert.True(index.TryResolveText(live, null, (ch, _, _, _) => ch, out var chinese));
        Assert.Equal("開始戰鬥。", chinese);
    }

    [Fact]
    public void AddPromptVariants_MatchesFirstLineOfAMultiLinePrompt()
    {
        var index = new AddonIndex();
        index.AddPromptVariants(
            "Duty calls.\nCommence battle for\n“UNKNOWN”?",
            "開始戰鬥。",
            null);

        var live = MacroNormalizer.NormalizeKey(
            "Duty calls.\nCommence battle for\n“Inform the Cold?”\n\nLevel: 90");

        Assert.True(index.TryResolveText(live, null, (ch, _, _, _) => ch, out var chinese));
        Assert.Equal("開始戰鬥。", chinese);
    }

    [Fact]
    public void AddPromptVariants_TreatsBlankGapsAsDynamic()
    {
        var index = new AddonIndex();
        index.AddPromptVariants("Give me  the sword.", "給我劍。", null);

        Assert.True(index.TryResolveText("Give me the bright sword.", null, (ch, _, _, _) => ch, out var chinese));
        Assert.Equal("給我劍。", chinese);
    }

    [Fact]
    public void HasPromptLike_AnswersWhetherTheDumpsCouldHoldThePrompt()
    {
        var index = new AddonIndex();
        index.AddParameterized(
            new AddonParameterTemplate("Commence battle for the estate.", [1]),
            "開始戰鬥。",
            null);

        Assert.True(index.HasPromptLike("Commence battle for something else", 8));
        Assert.False(index.HasPromptLike("Commen", 8));
        Assert.False(index.HasPromptLike("Return to the estate", 8));
        Assert.False(index.HasPromptLike(string.Empty, 0));
        Assert.False(index.HasPromptLike("Commence battle", 0));
        Assert.False(index.HasPromptLike("Commence battle", -1));
    }

    [Fact]
    public void AddLabel_StoresTheShortLabel()
    {
        var index = new AddonIndex();
        index.AddLabel("Yes.", "是。");

        Assert.True(index.TryGetLabel("Yes.", out var chinese));
        Assert.Equal("是。", chinese);
        Assert.False(index.TryGetLabel("No.", out _));
    }

    [Fact]
    public void AddLabel_PrefersChineseOverJapanese()
    {
        var index = new AddonIndex();
        index.AddLabel("Yes.", "はい。");
        index.AddLabel("Yes.", "是。");

        Assert.True(index.TryGetLabel("Yes.", out var chinese));
        Assert.Equal("是。", chinese);
    }

    [Fact]
    public void CacheRoundTrip_RestoresLabelsAndTemplates()
    {
        var index = new AddonIndex();
        index.AddLabel("Yes.", "是。");
        index.AddParameterized(
            new AddonParameterTemplate($"Give me {Wildcard} now.", [1]),
            "現在給我。",
            "在<Format(IntegerParameter(1),4)/>前。");
        index.SortTemplates();

        var copy = RoundTrip(index);

        Assert.Equal(index.TemplateCount, copy.TemplateCount);
        Assert.True(copy.TryGetLabel("Yes.", out var label));
        Assert.Equal("是。", label);

        Assert.True(copy.TryResolveText(
            "Give me the sword now.",
            null,
            (ch, _, idx, m) =>
            {
                Assert.NotNull(idx);
                Assert.Equal([1], idx);
                Assert.Equal("在<Format(IntegerParameter(1),4)/>前。", m);
                return ch;
            },
            out var chinese));
        Assert.Equal("現在給我。", chinese);
    }

    [Fact]
    public void AddParameterizedExact_ResolvesDeduplicatesRoundTripsAndFallsThroughToTemplates()
    {
        var index = new AddonIndex();
        index.AddParameterizedExact("Pay 0 gil?", "支付IntegerParameter(1)金幣？", [1], "<num(lnum1)>");
        // Duplicate rawChinese is ignored.
        index.AddParameterizedExact("Pay 0 gil?", "支付IntegerParameter(1)金幣？", [1], "<num(lnum1)>");
        // Second distinct rawChinese for same exact key is kept.
        index.AddParameterizedExact("Pay 0 gil?", "花費IntegerParameter(1)金幣？", [1], null);
        // Template fallback if exact entries fail to resolve.
        index.AddParameterized(
            new AddonParameterTemplate($"Pay {Wildcard} gil?", [1]),
            "範本IntegerParameter(1)金幣？",
            null);

        // Exact hit takes priority over template; if first exact candidate returns null, second is tried.
        var seen = new List<string>();
        Assert.True(index.TryResolveText(
            "Pay 0 gil?",
            null,
            (ch, _, _, _) =>
            {
                seen.Add(ch);
                return ch.StartsWith("花費", StringComparison.Ordinal) ? "花費500金幣？" : null;
            },
            out var exactResolved));
        Assert.Equal("花費500金幣？", exactResolved);
        Assert.Equal(["支付IntegerParameter(1)金幣？", "花費IntegerParameter(1)金幣？"], seen);

        // If all exact entries return null/empty, resolution falls through to matching templates.
        Assert.True(index.TryResolveText(
            "Pay 0 gil?",
            null,
            (ch, cap, _, _) => ch.StartsWith("範本", StringComparison.Ordinal) ? $"範本{cap[0]}金幣？" : null,
            out var templateResolved));
        Assert.Equal("範本0金幣？", templateResolved);

        // Parameterized exact entries survive binary cache round-trip.
        var copy = RoundTrip(index);
        Assert.True(copy.TryResolveText(
            "Pay 0 gil?",
            null,
            (ch, _, idx, macro) =>
                macro == "<num(lnum1)>" && idx is [1] ? ch : null,
            out var cached));
        Assert.Equal("支付IntegerParameter(1)金幣？", cached);
    }

    [Fact]
    public void AddPromptVariants_ParameterizedPath_ReplacesPlaceholdersDatesZerosAndAdjacentWildcards()
    {
        var index = new AddonIndex();

        // " ?", " .", "“”", and standalone "0" with IntegerParameter / <Format(.
        index.AddPromptVariants(
            "Discard “” for 0 ?",
            "確定要以<Format(IntegerParameter(1),FF022C)/>丟棄StringParameter(2)嗎？",
            null);
        index.AddPromptVariants(
            "Returned to .",
            "已返回StringParameter(1)。",
            null);
        // Adjacent wildcards (double space + standalone zero) collapse into a single wildcard.
        index.AddPromptVariants(
            "Pay  0 gil now.",
            "立即支付IntegerParameter(1)金幣。",
            null);
        // <Time(...)> sample date and clock patterns.
        index.AddPromptVariants(
            "Maintenance ends 2013/08/27 8:00 a.m. in your area.",
            "<Time(IntegerParameter(1))/>維護將於TopLevelParameter(222)結束。",
            null);

        Assert.True(index.TryResolveText(
            "Discard “Potion” for 250 gil?",
            null,
            (ch, cap, _, _) => $"{ch}|{string.Join(",", cap)}",
            out var discard));
        Assert.EndsWith("|Potion,250,gil", discard);

        Assert.True(index.TryResolveText(
            "Returned to Limsa Lominsa.",
            null,
            (ch, cap, _, _) => $"{ch}|{string.Join(",", cap)}",
            out var returned));
        Assert.EndsWith("|Limsa Lominsa", returned);

        Assert.True(index.TryResolveText(
            "Pay 500 gil now.",
            null,
            (ch, cap, _, _) => $"{ch}|{string.Join(",", cap)}",
            out var collapsed));
        Assert.EndsWith("| 500", collapsed);

        Assert.True(index.TryResolveText(
            "Maintenance ends 2026/12/17 9:30 p.m. in your area.",
            null,
            (ch, cap, _, _) => $"{ch}|{string.Join(",", cap)}",
            out var maintenance));
        Assert.EndsWith("|2026/12/17,9:30 p.m.", maintenance);
    }

    [Fact]
    public void TryResolveText_MergesWildcardLeadingTemplatesWithPrefixBucketInSpecificityOrder()
    {
        var index = new AddonIndex();
        // Wildcard-leading template with MORE literal text (30 chars) than the prefix-bucket one (17 chars).
        index.AddParameterized(
            new AddonParameterTemplate($"{Wildcard} has been added to your armory.", [1]),
            "更具體的萬用開頭",
            null);
        index.AddParameterized(
            new AddonParameterTemplate($"Iron {Wildcard} to your armory.", [1]),
            "較短的前綴桶",
            null);
        // Wildcard-leading template with LESS literal text (14 chars) than the prefix-bucket one.
        index.AddParameterized(
            new AddonParameterTemplate($"{Wildcard} your armory.", [1]),
            "最寬鬆的萬用開頭",
            null);
        index.SortTemplates();

        Assert.True(index.TryResolveText(
            "Iron Sword has been added to your armory.",
            null,
            (ch, _, _, _) => ch,
            out var winner));
        Assert.Equal("更具體的萬用開頭", winner);

        // When the most-specific template's callback returns null, the next-most-specific candidate wins.
        var tried = new List<string>();
        Assert.True(index.TryResolveText(
            "Iron Sword has been added to your armory.",
            null,
            (ch, _, _, _) =>
            {
                tried.Add(ch);
                return ch == "較短的前綴桶" ? ch : null;
            },
            out var fallbackWinner));
        Assert.Equal("較短的前綴桶", fallbackWinner);
        Assert.Equal(["更具體的萬用開頭", "較短的前綴桶"], tried);
    }

    [Fact]
    public void AddParameterized_EnforcesSixCharAnchoredVsTenCharUnanchoredThreshold()
    {
        var index = new AddonIndex();

        // Anchored on both ends: 6 literal chars ("Take ?") passes; 5 literal chars ("Use ?") is dropped.
        index.AddParameterized(new AddonParameterTemplate($"Use {Wildcard}?", [1]), "使用？", null);
        Assert.Equal(0, index.TemplateCount);

        index.AddParameterized(new AddonParameterTemplate($"Take {Wildcard}?", [1]), "拿取？", null);
        Assert.Equal(1, index.TemplateCount);

        // Unanchored (ends with wildcard): 9 literal chars ("Enter to ") is dropped; 10 chars ("Enter the ") passes.
        index.AddParameterized(new AddonParameterTemplate($"Enter to {Wildcard}", [1]), "進入九字", null);
        Assert.Equal(1, index.TemplateCount);

        index.AddParameterized(new AddonParameterTemplate($"Enter the {Wildcard}", [1]), "進入十字", null);
        Assert.Equal(2, index.TemplateCount);
    }

    [Fact]
    public void AddParameterizedAndAddPromptVariants_RejectWeakPunctuationAndShortConnectiveTemplates()
    {
        var index = new AddonIndex();

        // Punctuation-only and short unanchored connective templates must never be indexed.
        index.AddParameterized(new AddonParameterTemplate($"{Wildcard} and {Wildcard}.", [1, 2]), "與。", null);
        index.AddParameterized(new AddonParameterTemplate($"{Wildcard} - {Wildcard}.", [1, 2]), "減。", null);
        index.AddParameterized(new AddonParameterTemplate($"“{Wildcard}” ({Wildcard})?", [1, 2]), "括號？", null);
        index.AddParameterized(new AddonParameterTemplate($"{Wildcard}, {Wildcard}, {Wildcard}, {Wildcard}.", [1, 2, 3, 4]), "逗號。", null);
        index.AddParameterized(new AddonParameterTemplate($"{Wildcard} to the {Wildcard}.", [1, 2]), "短連接。", null);

        index.AddPromptVariants("UNKNOWN and UNKNOWN.", "未知與未知。", null);
        index.AddPromptVariants("UNKNOWN - UNKNOWN.", "未知減未知。", null);
        index.AddPromptVariants("  -  .", "空白減。", null);

        Assert.Equal(0, index.TemplateCount);
        Assert.False(index.TryResolveText("Alpha and Beta.", null, (ch, _, _, _) => ch, out _));
        Assert.False(index.TryResolveText("“Item” (HQ)?", null, (ch, _, _, _) => ch, out _));
    }

    [Fact]
    public void TryResolveText_RejectsWeakTemplateEvenWhenReadFromStaleCache()
    {
        // Craft a binary cache stream containing a legacy weak template directly.
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0); // _labels count
            writer.Write(1); // _templates count
            writer.Write($"{Wildcard} and {Wildcard}.");
            writer.Write("不應匹配。");
            writer.Write(false); // no macro
            writer.Write(-1);    // null indices
            writer.Write(0); // _parameterizedExact count
        }

        stream.Position = 0;
        var index = new AddonIndex();
        using (var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
            index.ReadFrom(reader);

        Assert.False(index.TryResolveText("Alpha and Beta.", null, (ch, _, _, _) => ch, out _));
    }

    private static AddonIndex RoundTrip(AddonIndex index)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            index.WriteTo(writer);

        stream.Position = 0;

        var copy = new AddonIndex();
        using (var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
            copy.ReadFrom(reader);

        return copy;
    }
}
