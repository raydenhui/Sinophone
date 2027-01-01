using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// Guards the splitter that turns a conditional SeString into one key per branch.
/// Lumina's ExtractText drops conditional bodies, which is why these rows missed.
/// </summary>
public class SeStringVariantsTests
{
    [Fact]
    public void Extract_ReturnsOneVariantPerBranch()
    {
        var variants = SeStringVariants.Extract(BuildConditional());

        Assert.Equal(new[] { "Sir, hello.", "Madam, hello." }, variants);
    }

    [Fact]
    public void Extract_ReturnsOneVariant_WhenThereIsNoConditional()
    {
        var value = new ReadOnlySeString(Encoding.UTF8.GetBytes("Hello."));

        var variants = SeStringVariants.Extract(value);

        Assert.Single(variants);
        Assert.Equal("Hello.", variants[0]);
    }

    [Fact]
    public void Extract_KeepsThePlayerNamePlaceholder()
    {
        // <PcName>, hello.
        var bytes = new List<byte>
        {
            0x02,                          // payload start
            (byte)MacroCode.PcName,
            0x01,                          // payload length
            0x03,                          // payload end
        };
        bytes.AddRange(Encoding.UTF8.GetBytes(", hello."));

        var variants = SeStringVariants.Extract(new ReadOnlySeString(bytes.ToArray()));

        Assert.Single(variants);
        Assert.Equal("Player, hello.", variants[0]);
    }

    [Fact]
    public void Extract_KeepsThePlayerNameInsideAConditionalBranch()
    {
        var body = new List<byte> { 0x01 };
        AppendStringExpression(body, "Sir");
        AppendStringExpression(body, "Madam");

        var bytes = new List<byte>
        {
            0x02,
            (byte)MacroCode.If,
            (byte)(body.Count + 1),
        };
        bytes.AddRange(body);
        bytes.Add(0x03);
        bytes.AddRange(Encoding.UTF8.GetBytes(" "));

        // A PcName macro after the conditional.
        bytes.AddRange(new byte[] { 0x02, (byte)MacroCode.PcName, 0x01, 0x03 });
        bytes.AddRange(Encoding.UTF8.GetBytes(", hello."));

        var variants = SeStringVariants.Extract(new ReadOnlySeString(bytes.ToArray()));

        Assert.Equal(new[] { "Sir Player, hello.", "Madam Player, hello." }, variants);
    }

    /// <summary>
    /// Builds <c>&lt;If(day)&gt;Sir&lt;Else/&gt;Madam&lt;/If&gt;, hello.</c> by hand.
    /// SeStringBuilder would be shorter, but it needs Microsoft.Extensions.ObjectPool,
    /// which the test host does not copy next to the test assembly.
    /// </summary>
    private static ReadOnlySeString BuildConditional()
    {
        var body = new List<byte> { 0x01 }; // condition: the integer 0. The splitter ignores it.
        AppendStringExpression(body, "Sir");
        AppendStringExpression(body, "Madam");

        var bytes = new List<byte>
        {
            0x02,                              // payload start
            (byte)MacroCode.If,
            (byte)(body.Count + 1),            // payload length, as a SeString integer
        };
        bytes.AddRange(body);
        bytes.Add(0x03);                       // payload end
        bytes.AddRange(Encoding.UTF8.GetBytes(", hello."));

        return new ReadOnlySeString(bytes.ToArray());
    }

    private static void AppendStringExpression(List<byte> target, string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        target.Add(0xFF);                      // marks the expression as a string
        target.Add((byte)(utf8.Length + 1));   // length, as a SeString integer
        target.AddRange(utf8);
    }

    [Fact]
    public void Extract_ReturnsOneVariantPerSwitchCase()
    {
        var body = new List<byte> { 0x01 }; // condition
        AppendStringExpression(body, "One");
        AppendStringExpression(body, "Two");
        AppendStringExpression(body, "Three");

        var bytes = new List<byte>
        {
            0x02,
            (byte)MacroCode.Switch,
            (byte)(body.Count + 1),
        };
        bytes.AddRange(body);
        bytes.Add(0x03);

        var variants = SeStringVariants.Extract(new ReadOnlySeString(bytes.ToArray()));

        Assert.Equal(new[] { "One", "Two", "Three" }, variants);
    }

    [Fact]
    public void Extract_HandlesIfPcGenderBranchesAndRubyBaseText()
    {
        var genderBody = new List<byte>();
        AppendStringExpression(genderBody, "Lady");
        AppendStringExpression(genderBody, "Lord");
        var genderBytes = new List<byte>
        {
            0x02,
            (byte)MacroCode.IfPcGender,
            (byte)(genderBody.Count + 1),
        };
        genderBytes.AddRange(genderBody);
        genderBytes.Add(0x03);
        genderBytes.AddRange(Encoding.UTF8.GetBytes(", hello."));

        Assert.Equal(
            new[] { "Lady, hello.", "Lord, hello." },
            SeStringVariants.Extract(new ReadOnlySeString(genderBytes.ToArray())));

        var rubyBody = new List<byte>();
        AppendStringExpression(rubyBody, "Hydaelyn");
        AppendStringExpression(rubyBody, "ハイデリン");
        var rubyBytes = new List<byte>
        {
            0x02,
            (byte)MacroCode.Ruby,
            (byte)(rubyBody.Count + 1),
        };
        rubyBytes.AddRange(rubyBody);
        rubyBytes.Add(0x03);
        rubyBytes.AddRange(Encoding.UTF8.GetBytes(" awaits."));

        Assert.Equal(
            new[] { "Hydaelyn awaits." },
            SeStringVariants.Extract(new ReadOnlySeString(rubyBytes.ToArray())));
    }

    [Fact]
    public void Extract_MapsPlayerGlobalStringAndSplitMacrosToPlaceholder_AndDropsLocalStrings()
    {
        var firstName = new ReadOnlySeString(
            NativeTestData.MacroBytes("Oh, <split(<string(gstr1)>, ,1)>! Welcome."));
        Assert.Equal(new[] { "Oh, Player! Welcome." }, SeStringVariants.Extract(firstName));

        var lastName = new ReadOnlySeString(
            NativeTestData.MacroBytes("Greetings, <split(<string(gstr1)>, ,2)>!"));
        Assert.Equal(new[] { "Greetings, Player!" }, SeStringVariants.Extract(lastName));

        var fullName = new ReadOnlySeString(
            NativeTestData.MacroBytes("Thank you, <string(gstr1)>."));
        Assert.Equal(new[] { "Thank you, Player." }, SeStringVariants.Extract(fullName));

        var insideConditional = new ReadOnlySeString(
            NativeTestData.MacroBytes("<if(gnum4,Mistress,Master)> <split(<string(gstr1)>, ,2)>!"));
        Assert.Equal(
            new[] { "Mistress Player!", "Master Player!" },
            SeStringVariants.Extract(insideConditional));

        var capsSplit = new ReadOnlySeString(
            NativeTestData.MacroBytes("HEY, <caps(<split(<string(gstr1)>, ,1)>)>!"));
        Assert.Equal(new[] { "HEY, Player!" }, SeStringVariants.Extract(capsSplit));

        var headPcName = new ReadOnlySeString(
            NativeTestData.MacroBytes("Hail, <head(<pcname>)>."));
        Assert.Equal(new[] { "Hail, Player." }, SeStringVariants.Extract(headPcName));

        // Local string parameters (retainers, items) are not the player name.
        var localString = new ReadOnlySeString(
            NativeTestData.MacroBytes("Hire <string(lstr1)>?"));
        Assert.Equal(new[] { "Hire ?" }, SeStringVariants.Extract(localString));
    }

    [Fact]
    public void Extract_PlainFastPathAndMixedBuilderPathMatchExpectedOutput()
    {
        Assert.Equal([string.Empty], SeStringVariants.Extract(new ReadOnlySeString(Array.Empty<byte>())));
        Assert.Equal(["Plain ASCII."], SeStringVariants.Extract(new ReadOnlySeString(Encoding.UTF8.GetBytes("Plain ASCII."))));
        Assert.Equal(["純文字範例。"], SeStringVariants.Extract(new ReadOnlySeString(Encoding.UTF8.GetBytes("純文字範例。"))));

        var builder = new Lumina.Text.SeStringBuilder();
        builder.Append("Hello ");
        builder.BeginMacro(MacroCode.Ruby);
        builder.AppendStringExpression("光");
        builder.AppendStringExpression("ひかり");
        builder.EndMacro();
        builder.Append(" ");
        builder.BeginMacro(MacroCode.If);
        builder.AppendIntExpression(1);
        builder.AppendStringExpression("friend");
        builder.AppendStringExpression("foe");
        builder.EndMacro();
        builder.Append("!");

        Assert.Equal(["Hello 光 friend!", "Hello 光 foe!"], SeStringVariants.Extract(builder.ToReadOnlySeString()));
    }
}
