using System.Text;
using Sinophone.Native;

namespace Sinophone.Tests;

public class NativeTextScriptTests
{
    [Theory]
    [InlineData("", true)]
    [InlineData("Hello", true)]
    [InlineData("こんにちは", true)]
    [InlineData("你好", false)]
    [InlineData("你好，世界。", false)]
    public void IsProbablyUntranslatedUsesTheVisibleScript(string text, bool expected)
        => Assert.Equal(expected, NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void IsProbablyUntranslatedSkipsMacroPayloads()
    {
        var bytes = Encoding.UTF8.GetBytes("Hi你好").ToList();
        bytes.InsertRange(2, [0x02, 0x12, 0x01, 0x03]);

        Assert.False(NativeTextScript.IsProbablyUntranslated(bytes.ToArray()));
    }

    [Fact]
    public void IsProbablyUntranslatedTreatsAMacroOnlyCellAsEmpty()
        => Assert.True(NativeTextScript.IsProbablyUntranslated([0x02, 0x12, 0x01, 0x03]));

    [Fact]
    public void IsProbablyUntranslatedLeavesInvalidUtf8Alone()
        => Assert.False(NativeTextScript.IsProbablyUntranslated([0xFF, 0xFE]));

    [Fact]
    public void ConvertLiterals_ConvertsTextAroundBinaryMacros_WithoutTouchingMacroBytes()
    {
        var macro = new byte[] { 0x02, 0x10, 0x01, 0x03 };
        var input = Encoding.UTF8.GetBytes("简体")
            .Concat(macro)
            .Concat(Encoding.UTF8.GetBytes("文本"))
            .ToArray();

        var converted = NativeTextScript.ConvertLiterals(
            input,
            static text => text.Replace("简", "簡").Replace("体", "體"));

        var expected = Encoding.UTF8.GetBytes("簡體")
            .Concat(macro)
            .Concat(Encoding.UTF8.GetBytes("文本"))
            .ToArray();

        Assert.Equal(expected, converted);
        Assert.True(NativeSeString.TryValidate(converted, out _));
    }

    [Fact]
    public void ConvertLiterals_FailsOpen_OnInvalidSeStringOrNullConverterOutput()
    {
        var invalidUtf8 = new byte[] { 0xFF, 0xFE };
        Assert.Equal(invalidUtf8, NativeTextScript.ConvertLiterals(invalidUtf8, static _ => "ok"));

        var brokenMacro = new byte[] { 0x02, 0x10, 0x05, 0x01 };
        Assert.Equal(brokenMacro, NativeTextScript.ConvertLiterals(brokenMacro, static _ => "ok"));

        var valid = Encoding.UTF8.GetBytes("你好");
        Assert.Equal(valid, NativeTextScript.ConvertLiterals(valid, static _ => "bad\0text"));
    }

    [Fact]
    public void IsProbablyUntranslated_InspectsEmbeddedStringsInTextBearingMacros()
    {
        // Macro-only Chinese conditionals/switches/ruby are recognized as translated (not empty).
        Assert.False(NativeTextScript.IsProbablyUntranslated(NativeTestData.MacroBytes("<if(gnum4,小姐,先生)>")));
        Assert.False(NativeTextScript.IsProbablyUntranslated(NativeTestData.MacroBytes("<switch(gnum70,黑渦團,雙蛇黨)>")));

        // Macro-only English or Japanese kana inside branches is recognized as untranslated.
        Assert.True(NativeTextScript.IsProbablyUntranslated(NativeTestData.MacroBytes("<if(gnum4,madam,sir)>")));
        Assert.True(NativeTextScript.IsProbablyUntranslated(NativeTestData.MacroBytes("<if(gnum4,お姉さん,お兄さん)>")));

        // IfPcGender (opcode 0x0B) with Han vs kana.
        Assert.False(NativeTextScript.IsProbablyUntranslated(BuildMacroPayload(0x0B, "小姐", "先生")));
        Assert.True(NativeTextScript.IsProbablyUntranslated(BuildMacroPayload(0x0B, "彼女", "かのじょ")));

        // Ruby (opcode 0x4A) with Han base text.
        Assert.False(NativeTextScript.IsProbablyUntranslated(BuildMacroPayload(0x4A, "文字", "注音")));
    }

    [Fact]
    public void ConvertLiterals_ConvertsEmbeddedBranchStringsAndReframesPackedLengths()
    {
        // 1. If and Switch embedded branches convert cleanly even when UTF-8 byte length changes.
        var ifBytes = NativeTestData.MacroBytes("<if(gnum4,简体小姐,简体先生)>");
        var ifConverted = NativeTextScript.ConvertLiterals(ifBytes, static s => s.Replace("简体", "繁體長詞"));
        Assert.True(NativeSeString.TryValidate(ifConverted, out _));
        var ifStore = Sinophone.Data.SeStringTextConverter.ToStoreText(ifConverted);
        Assert.Contains("繁體長詞小姐", ifStore);
        Assert.Contains("繁體長詞先生", ifStore);

        var switchBytes = NativeTestData.MacroBytes("<switch(gnum70,简体甲,简体乙)>");
        var switchConverted = NativeTextScript.ConvertLiterals(switchBytes, static s => s.Replace("简体", "繁體"));
        Assert.True(NativeSeString.TryValidate(switchConverted, out _));
        var switchStore = Sinophone.Data.SeStringTextConverter.ToStoreText(switchConverted);
        Assert.Contains("繁體甲", switchStore);
        Assert.Contains("繁體乙", switchStore);

        // 2. IfPcGender and Ruby convert embedded strings and stay valid SeStrings.
        var genderBytes = BuildMacroPayload(0x0B, "简体女", "简体男");
        var genderConverted = NativeTextScript.ConvertLiterals(genderBytes, static s => s.Replace("简体", "繁體"));
        Assert.True(NativeSeString.TryValidate(genderConverted, out _));
        var genderText = Encoding.UTF8.GetString(genderConverted);
        Assert.Contains("繁體女", genderText);
        Assert.Contains("繁體男", genderText);

        var rubyBytes = BuildMacroPayload(0x4A, "简体字", "简体音");
        var rubyConverted = NativeTextScript.ConvertLiterals(rubyBytes, static s => s.Replace("简体", "繁體"));
        Assert.True(NativeSeString.TryValidate(rubyConverted, out _));
        var rubyText = Encoding.UTF8.GetString(rubyConverted);
        Assert.Contains("繁體字", rubyText);
        Assert.Contains("繁體音", rubyText);

        // 3. Embedded string expanding past 206 bytes switches from 1-byte to multi-byte packed uint cleanly.
        var expanded = NativeTextScript.ConvertLiterals(
            BuildMacroPayload(0x0B, "简", "体"),
            static s => s == "简" ? new string('繁', 80) : "體");
        Assert.True(NativeSeString.TryValidate(expanded, out var count));
        Assert.Equal(1, count);
        Assert.Contains(new string('繁', 80), Encoding.UTF8.GetString(expanded));
    }

    [Fact]
    public void MalformedMaxIntPackedLength_DoesNotOverflow()
    {
        // Macro with packed length = int.MaxValue (0xFE 0x7F 0xFF 0xFF 0xFF) after bodyStart > 0.
        byte[] malformed = [0x02, 0x08, 0xFE, 0x7F, 0xFF, 0xFF, 0xFF, 0x03];

        Assert.False(NativeTextScript.IsProbablyUntranslated(malformed));
        Assert.Equal(malformed, NativeTextScript.ConvertLiterals(malformed, static s => s));
    }

    [Fact]
    public void ConvertLiterals_IfPcNameSkipsFirstTwoExpressionsAndConvertsBranches()
    {
        var body = new List<byte>();
        // expr 0: string parameter token (not converted)
        var arg0 = Encoding.UTF8.GetBytes("简体零");
        body.Add(0xFF);
        Assert.True(NativeSeString.TryWritePackedUInt(body, arg0.Length));
        body.AddRange(arg0);
        // expr 1: second leading parameter token (not converted)
        var arg1 = Encoding.UTF8.GetBytes("简体一");
        body.Add(0xFF);
        Assert.True(NativeSeString.TryWritePackedUInt(body, arg1.Length));
        body.AddRange(arg1);
        // expr 2 & 3: true/false branch strings (converted)
        foreach (var branch in new[] { "简体真", "简体假" })
        {
            var utf8 = Encoding.UTF8.GetBytes(branch);
            body.Add(0xFF);
            Assert.True(NativeSeString.TryWritePackedUInt(body, utf8.Length));
            body.AddRange(utf8);
        }

        var packet = new List<byte> { 0x02, 0x0C };
        Assert.True(NativeSeString.TryWritePackedUInt(packet, body.Count));
        packet.AddRange(body);
        packet.Add(0x03);

        var converted = NativeTextScript.ConvertLiterals(packet.ToArray(), static s => s.Replace("简体", "繁體"));
        var text = Encoding.UTF8.GetString(converted);
        Assert.Contains("简体零", text);
        Assert.Contains("简体一", text);
        Assert.Contains("繁體真", text);
        Assert.Contains("繁體假", text);
    }

    [Fact]
    public void ConvertLiterals_RejectsReservedExpressionMarkerD0()
    {
        // Macro 0x08 (If) with expr 0 = 0xD0 (reserved/invalid), expr 1 = "简体".
        var branch = Encoding.UTF8.GetBytes("简体");
        var body = new List<byte> { 0xD0, 0xFF };
        Assert.True(NativeSeString.TryWritePackedUInt(body, branch.Length));
        body.AddRange(branch);

        var packet = new List<byte> { 0x02, 0x08 };
        Assert.True(NativeSeString.TryWritePackedUInt(packet, body.Count));
        packet.AddRange(body);
        packet.Add(0x03);

        var bytes = packet.ToArray();
        var converted = NativeTextScript.ConvertLiterals(bytes, static s => s.Replace("简体", "繁體"));
        Assert.Equal(bytes, converted);
    }

    private static byte[] BuildMacroPayload(byte opcode, params string[] embeddedStrings)
    {
        var body = new List<byte>();
        foreach (var text in embeddedStrings)
        {
            var utf8 = Encoding.UTF8.GetBytes(text);
            body.Add(0xFF);
            Assert.True(NativeSeString.TryWritePackedUInt(body, utf8.Length));
            body.AddRange(utf8);
        }

        var packet = new List<byte> { 0x02, opcode };
        Assert.True(NativeSeString.TryWritePackedUInt(packet, body.Count));
        packet.AddRange(body);
        packet.Add(0x03);
        return packet.ToArray();
    }
}
