using Sinophone.Handlers;

namespace Sinophone.Tests;

public class NativePageFallbackTextTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   \t\n", false)]
    [InlineData("12345", false)]
    [InlineData("... !? — ()", false)]
    [InlineData("歡迎來到艾歐澤亞。", false)]
    [InlineData("獲得了 1,500 MGP！", false)]
    [InlineData("裝備 iLv 730 的 PvP 武器。", false)]
    [InlineData("已獲得 500 Gil 與 1000 EXP。", false)]
    [InlineData("前往利姆薩·羅敏薩 (Limsa Lominsa) 報到。", false)]
    [InlineData("「利姆薩·羅敏薩」（Limsa Lominsa）", false)]
    [InlineData("在艾歐澤亞，Alphinaud 正在等待。", false)]
    [InlineData("Welcome to Eorzea.", true)]
    [InlineData("Accept", true)]
    [InlineData("さてと……。", true)]
    [InlineData("エーテライト", true)]
    [InlineData("中文與カタカナ混排", true)]
    [InlineData("You obtained 藥水.", true)]
    [InlineData("Exit 樂園?", true)]
    [InlineData("Travel to 利姆薩·羅敏薩", true)]
    [InlineData("利姆薩·羅敏薩 received a letter.", true)]
    public void NeedsFallback_DistinguishesChineseBilingualAcronymsFromUntranslatedProse(string? text, bool expected)
        => Assert.Equal(expected, NativePageFallbackText.NeedsFallback(text));

    [Theory]
    [InlineData("", false)]
    [InlineData("Hello 123", false)]
    [InlineData("カタカナひらがな", false)]
    [InlineData("藥水", true)]
    [InlineData("ABC 漢字 XYZ", true)]
    [InlineData("\U00020000", true)] // CJK Extension B surrogate pair
    public void ContainsHan_DetectsBmpAndExtensionBHanRunes(string text, bool expected)
        => Assert.Equal(expected, NativePageFallbackText.ContainsHan(text));
}
