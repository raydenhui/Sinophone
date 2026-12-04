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
}
