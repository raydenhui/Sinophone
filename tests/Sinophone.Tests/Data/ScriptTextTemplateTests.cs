using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// Covers the limited wildcard used for script values that contain a player name
/// or rank. Only the marked dynamic span may differ from the live line.
/// </summary>
public class ScriptTextTemplateTests
{
    [Fact]
    public void Matches_AcceptsTextFilledIntoAnIfSpan()
    {
        var template = ScriptTextTemplate.Build(BuildGreeting().AsSpan());

        Assert.True(ScriptTextTemplate.Matches(
            template,
            "Greetings, Serpent Captain Sol. If you wish to know aught of the current situation, you've come to the right person."));
    }

    [Fact]
    public void Matches_AcceptsAnEmptyIfSpan()
    {
        var template = ScriptTextTemplate.Build(BuildGreeting().AsSpan());

        Assert.True(ScriptTextTemplate.Matches(
            template,
            "Greetings, . If you wish to know aught of the current situation, you've come to the right person."));
    }

    [Fact]
    public void Matches_RejectsTextThatDiffersOutsideTheWildcard()
    {
        var template = ScriptTextTemplate.Build(BuildGreeting().AsSpan());

        Assert.False(ScriptTextTemplate.Matches(
            template,
            "Greetings, Serpent Captain Sol. If you wish to know aught of the current weather, you've come to the right person."));
    }

    [Fact]
    public void Matches_RequiresAnchoredPrefixAndSuffix()
    {
        var template = ScriptTextTemplate.Build(BuildGreeting().AsSpan());

        Assert.False(ScriptTextTemplate.Matches(
            template,
            "Well met. Greetings, Serpent Captain Sol. If you wish to know aught of the current situation, you've come to the right person."));
    }

    [Fact]
    public void Build_StripsLeadingSpeakerPrefix()
    {
        var value = new ReadOnlySeString(Encoding.UTF8.GetBytes(
            "(-Voidsent Children-)Hide-and-seek? What's that?"));
        var template = ScriptTextTemplate.Build(value.AsSpan());

        Assert.Equal("Hide-and-seek? What's that?", template);
        Assert.True(ScriptTextTemplate.Matches(template, "Hide-and-seek? What's that?"));
    }

    [Theory]
    [InlineData("There you are, Player!", "There you are, Alice!")]
    [InlineData("Hello, Player Player.", "Hello, Alice Rivers.")]
    public void Build_TreatsPlayerPlaceholderAsOneWildcard(string dump, string live)
    {
        var value = new ReadOnlySeString(Encoding.UTF8.GetBytes(dump));
        var template = ScriptTextTemplate.Build(value.AsSpan());

        Assert.True(ScriptTextTemplate.Matches(template, live));
    }

    [Fact]
    public void CanIdentify_RejectsATemplateThatIsOnlyAWildcard()
    {
        // A value that sits entirely in one conditional becomes a single wildcard. It
        // matches every line, so it cannot say which script key the line came from.
        Assert.False(ScriptTextTemplate.CanIdentify(ScriptTextTemplate.Wildcard.ToString()));
        Assert.False(ScriptTextTemplate.CanIdentify($"{ScriptTextTemplate.Wildcard} {ScriptTextTemplate.Wildcard}"));
        Assert.False(ScriptTextTemplate.CanIdentify("Hi " + ScriptTextTemplate.Wildcard));

        // Short unanchored connectives (such as "<Sheet(Item)> and <Sheet(Item)>." -> "強化和")
        // must never match arbitrary English sentences that merely contain " and " and end with ".".
        Assert.False(ScriptTextTemplate.CanIdentify($"{ScriptTextTemplate.Wildcard} and {ScriptTextTemplate.Wildcard}."));
        Assert.False(ScriptTextTemplate.CanIdentify($"{ScriptTextTemplate.Wildcard} with {ScriptTextTemplate.Wildcard}."));
        Assert.False(ScriptTextTemplate.CanIdentify($"{ScriptTextTemplate.Wildcard} of the {ScriptTextTemplate.Wildcard}."));
    }

    [Fact]
    public void CanIdentify_AcceptsATemplateWithFixedText()
    {
        Assert.True(ScriptTextTemplate.CanIdentify($"The {ScriptTextTemplate.Wildcard} is here."));
        Assert.True(ScriptTextTemplate.CanIdentify($"Pay {ScriptTextTemplate.Wildcard} gil?"));
        Assert.True(ScriptTextTemplate.CanIdentify($"{ScriptTextTemplate.Wildcard}, thank you for {ScriptTextTemplate.Wildcard}."));

        // A template without a wildcard is an exact comparison, so any length counts.
        Assert.True(ScriptTextTemplate.CanIdentify("No."));
    }

    [Fact]
    public void Build_KeepsPlainTextAsAnExactTemplate()
    {
        var value = new ReadOnlySeString(Encoding.UTF8.GetBytes("Plain line."));
        var template = ScriptTextTemplate.Build(value.AsSpan());

        Assert.Equal("Plain line.", template);
        Assert.True(ScriptTextTemplate.Matches(template, "Plain line."));
        Assert.False(ScriptTextTemplate.Matches(template, "Plain other line."));
    }

    /// <summary>
    /// Builds <c>Greetings, &lt;If(rank)&gt;Serpent Captain Sol&lt;/If&gt;. If...</c>.
    /// The If body is irrelevant to the template, but it must be a valid payload.
    /// </summary>
    private static ReadOnlySeString BuildGreeting()
    {
        var body = new List<byte> { 0x01 };
        AppendStringExpression(body, "Serpent Captain Sol");

        var bytes = new List<byte>();
        bytes.AddRange(Encoding.UTF8.GetBytes("Greetings, "));
        bytes.Add(0x02);
        bytes.Add((byte)MacroCode.If);
        bytes.Add((byte)(body.Count + 1));
        bytes.AddRange(body);
        bytes.Add(0x03);
        bytes.AddRange(Encoding.UTF8.GetBytes(
            " . If you wish to know aught of the current situation, you've come to the right person."));

        return new ReadOnlySeString(bytes.ToArray());
    }

    private static void AppendStringExpression(List<byte> target, string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        target.Add(0xFF);
        target.Add((byte)(utf8.Length + 1));
        target.AddRange(utf8);
    }

    [Fact]
    public void BuildFromPlainText_TreatsUnknownAsWildcard()
    {
        var template = ScriptTextTemplate.BuildFromPlainText("Duty calls. Commence battle for\n“UNKNOWN”?\n\nLevel: 90");
        var live = "Duty calls. Commence battle for\n“Inform the Cold?”?\n\nLevel: 90";

        Assert.True(ScriptTextTemplate.Matches(template, MacroNormalizer.NormalizeKey(live)));
    }

    [Fact]
    public void BuildWordGapTemplate_MatchesFilledAddonPrompt()
    {
        var template = ScriptTextTemplate.BuildWordGapTemplate("Prepare the bed with  and ?");
        var live = MacroNormalizer.NormalizeKey(
            "Prepare the bed with a bag of grade 3 Thanalan topsoil and a bag of voidrake seeds?");

        Assert.True(ScriptTextTemplate.TryMatch(template, live, out var captures), template + " | " + live);
        Assert.NotEmpty(captures);
    }

    [Fact]
    public void Build_TreatsSplitStringAndRuntimeValueMacrosAsWildcards()
    {
        const string khloeEn =
            "Oh, <split(<string(gstr1)>, ,1)>! You're always helping Khloe so much. " +
            "Khloe just loves you to death! Oh, not really to death, of course! " +
            "Khloe would never kill one of her bestest storytelling friends!";

        var khloeTemplate = ScriptTextTemplate.Build(
            new ReadOnlySeString(NativeTestData.MacroBytes(khloeEn)).AsSpan());

        Assert.Contains(ScriptTextTemplate.Wildcard, khloeTemplate);
        Assert.True(ScriptTextTemplate.CanIdentify(khloeTemplate));
        Assert.True(ScriptTextTemplate.Matches(
            khloeTemplate,
            "Oh, Nedyar! You're always helping Khloe so much. " +
            "Khloe just loves you to death! Oh, not really to death, of course! " +
            "Khloe would never kill one of her bestest storytelling friends!"));

        string[] macroSamples =
        [
            "Greetings, <split(<string(gstr1)>, ,2)>!",
            "Welcome, <string(gstr1)>!",
            "Hire <string(lstr1)>?",
            "Rate is <num(lnum2)>%.",
            "Duration is <fixed(lnum1,2)>s.",
            "Give <kilo(lnum1,\\,)> cowries.",
            "Behold <ennoun(Item,2,lnum1,1,1)>!",
            "Released <head(<string(lstr1)>)>.",
        ];

        foreach (var sample in macroSamples)
        {
            var template = ScriptTextTemplate.Build(
                new ReadOnlySeString(NativeTestData.MacroBytes(sample)).AsSpan());
            Assert.Contains(ScriptTextTemplate.Wildcard, template);
        }
    }

    [Fact]
    public void Build_DoesNotEmitWildcardForSetTimeRegisterMacro()
    {
        var template = ScriptTextTemplate.Build(
            new ReadOnlySeString(NativeTestData.MacroBytes("Until <settime(lnum3)><num(t_year)>")).AsSpan());

        Assert.Equal($"Until {ScriptTextTemplate.Wildcard}", template);
    }

    [Fact]
    public void Build_KeepsBaseTextForRubyMacro()
    {
        var builder = new Lumina.Text.SeStringBuilder();
        builder.Append("Hello ");
        builder.BeginMacro(Lumina.Text.Payloads.MacroCode.Ruby);
        builder.AppendStringExpression("漢字");
        builder.AppendStringExpression("かんじ");
        builder.EndMacro();
        builder.Append("!");

        var template = ScriptTextTemplate.Build(builder.ToReadOnlySeString().AsSpan());

        Assert.Equal("Hello 漢字!", template);
    }

    [Fact]
    public void TryMatchParts_HandlesMultiWildcardMissesAndMoreThanSixteenWildcards()
    {
        var threeParts = $"Start {ScriptTextTemplate.Wildcard} mid {ScriptTextTemplate.Wildcard} end {ScriptTextTemplate.Wildcard}.".Split(ScriptTextTemplate.Wildcard);
        Assert.False(ScriptTextTemplate.TryMatchParts(threeParts, "Start A wrong B end C.", out var missCaptures));
        Assert.Empty(missCaptures);
        Assert.False(ScriptTextTemplate.TryMatchParts(threeParts, "Start A mid B end C!", out _));
        Assert.True(ScriptTextTemplate.TryMatchParts(threeParts, "Start alpha mid beta end gamma.", out var hitCaptures));
        Assert.Equal(["alpha", "beta", "gamma"], hitCaptures);

        // 18 wildcards exercises the heap fallback path (> 16 stackalloc threshold).
        const int wildcards = 18;
        var template = string.Join(ScriptTextTemplate.WildcardString, Enumerable.Range(0, wildcards + 1).Select(i => $"T{i}:"));
        var expected = Enumerable.Range(0, wildcards).Select(i => $"v{i}").ToArray();
        var live = string.Concat(Enumerable.Range(0, wildcards).Select(i => $"T{i}:{expected[i]}")) + $"T{wildcards}:";
        var parts = template.Split(ScriptTextTemplate.Wildcard);

        Assert.True(ScriptTextTemplate.TryMatchParts(parts, live, out var manyCaptures));
        Assert.Equal(expected, manyCaptures);
        Assert.False(ScriptTextTemplate.TryMatchParts(parts, live.Replace("T10:", "X10:"), out _));
    }
}
