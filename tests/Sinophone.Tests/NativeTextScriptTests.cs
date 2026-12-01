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
}
