using System.Text;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public class SeStringTextConverterTests
{
    private static byte[] BytesFromMacro(string macro) => NativeTestData.MacroBytes(macro);

    [Fact]
    public void ToStoreText_ConvertsPlainUtf8WithoutCopyPath()
    {
        var raw = Encoding.UTF8.GetBytes("歡迎來到艾歐澤亞。");
        Assert.Equal("歡迎來到艾歐澤亞。", SeStringTextConverter.ToStoreText(raw));
        Assert.Equal(string.Empty, SeStringTextConverter.ToStoreText([]));
    }

    [Fact]
    public void ToStoreText_ConvertsColorsAndRoundTripsWithUiTextStyleAndMacroNormalizer()
    {
        var bytes = BytesFromMacro("<colortype(547)><edgecolortype(508)>測試<edgecolortype(Reset)><colortype(Reset)>");
        var storeText = SeStringTextConverter.ToStoreText(bytes);

        Assert.Equal(
            "<UIForeground>0223</UIForeground><UIGlow>01FC</UIGlow>測試<UIGlow>01</UIGlow><UIForeground>01</UIForeground>",
            storeText);

        Assert.True(UiTextStyle.TryParse(storeText, out var style));
        Assert.Equal((ushort)0x0223, style.ForegroundKey);
        Assert.Equal((ushort)0x01FC, style.GlowKey);
        Assert.Equal("測試", MacroNormalizer.CleanForDisplay(storeText));
    }

    [Fact]
    public void ToStoreText_ConvertsPlayerNameAndConditionals()
    {
        var bytes = BytesFromMacro("<if(gnum4,大姐,小哥)>，<pcname(gstr1)>！");
        var storeText = SeStringTextConverter.ToStoreText(bytes);

        Assert.Equal("<If(PlayerParameter(4))>大姐<Else/>小哥</If>，<Highlight>ObjectParameter(1)</Highlight>！", storeText);
        Assert.Equal(
            "大姐，Test Player！",
            MacroNormalizer.CleanForDisplay(
                storeText,
                cond => PlayerConditionEvaluator.Evaluate(cond, isFemale: true, 0, 0),
                "Test Player"));
        Assert.Equal(
            "小哥，Test Player！",
            MacroNormalizer.CleanForDisplay(
                storeText,
                cond => PlayerConditionEvaluator.Evaluate(cond, isFemale: false, 0, 0),
                "Test Player"));
    }

    [Fact]
    public void ToStoreText_ConvertsBinaryComparisonsForGrandCompany()
    {
        var bytes = BytesFromMacro("<if([gnum52>0],黑渦團,其他)>");
        var storeText = SeStringTextConverter.ToStoreText(bytes);

        Assert.Equal("<If(GreaterThan(PlayerParameter(52),0))>黑渦團<Else/>其他</If>", storeText);
        Assert.Equal(
            "黑渦團",
            ConditionalText.Resolve(storeText, cond => PlayerConditionEvaluator.Evaluate(cond, false, 1, 5)));
        Assert.Equal(
            "其他",
            ConditionalText.Resolve(storeText, cond => PlayerConditionEvaluator.Evaluate(cond, false, 2, 5)));
    }

    [Fact]
    public void ToStoreText_ConvertsAddonTimeFormatDigitAndSheetMacros()
    {
        var timeBytes = BytesFromMacro("<settime(lnum1)><num(t_year)>/<num(t_mon)>/<num(t_day)> <num(t_hour)>:<sec(t_min)>");
        var timeStore = SeStringTextConverter.ToStoreText(timeBytes);
        Assert.Equal(
            "<Time(IntegerParameter(1))/><Value>TopLevelParameter(222)</Value>/<Value>TopLevelParameter(221)</Value>/<Value>TopLevelParameter(219)</Value> <Value>TopLevelParameter(218)</Value>:<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>",
            timeStore);

        var exchangeBytes = BytesFromMacro("確定要用<sheet(Item,lnum1,0)>×<kilo(lnum2,\\,)>換取嗎？");
        var exchangeStore = SeStringTextConverter.ToStoreText(exchangeBytes);
        Assert.Equal("確定要用<Sheet(Item,IntegerParameter(1),0)/>×<Format(IntegerParameter(2),FF022C)/>換取嗎？", exchangeStore);

        var resolved = SelectionPromptText.ResolveAddonText(exchangeStore, "Exchange 20 Potion?");
        Assert.DoesNotContain("Format(", resolved);
    }

    [Fact]
    public void ToStoreText_StripsRubyAndDropsFormattingTags()
    {
        var bytes = BytesFromMacro("<bold(1)><ruby(漢語,かんご)><br>").Concat(new byte[] { 0x02, 0x1F, 0x01, 0x03 }).Concat("結束"u8.ToArray()).ToArray();
        var storeText = SeStringTextConverter.ToStoreText(bytes);
        Assert.Equal("漢語\n-結束", storeText);
    }

    [Fact]
    public void ToAddonMacroTemplate_ReturnsNullForPlainTextAndMacroStringForMacros()
    {
        Assert.Null(SeStringTextConverter.ToAddonMacroTemplate("純文字"u8));

        var bytes = BytesFromMacro("<kilo(lnum1,\\,)>枚");
        var macro = SeStringTextConverter.ToAddonMacroTemplate(bytes);
        Assert.NotNull(macro);
        _ = ReadOnlySeString.FromMacroString(macro);
    }
}
