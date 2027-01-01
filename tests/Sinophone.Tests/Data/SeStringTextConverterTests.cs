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

    [Fact]
    public void ToStoreText_ConvertsIfPcGenderTwoArgIfSwitchAndConditionalFallbacks()
    {
        var genderBytes = BytesFromMacro("<ifpcgender(小姐,先生)>");
        Assert.Equal("<If(PlayerParameter(4))>小姐<Else/>先生</If>", SeStringTextConverter.ToStoreText(genderBytes));

        var twoArgIf = BytesFromMacro("<if(gnum4,僅真分支)>");
        Assert.Equal("<If(PlayerParameter(4))>僅真分支</If>", SeStringTextConverter.ToStoreText(twoArgIf));

        var switchBytes = BytesFromMacro("<switch(lnum1,甲,乙,丙)>");
        Assert.Equal(
            "<Switch(IntegerParameter(1))><Case(1)>甲</Case><Case(2)>乙</Case><Case(3)>丙</Case></Switch>",
            SeStringTextConverter.ToStoreText(switchBytes));

        var ifSelfBytes = BytesFromMacro("<ifself(自己,別人)>");
        Assert.Equal("<If(1)>自己<Else/>別人</If>", SeStringTextConverter.ToStoreText(ifSelfBytes));

        var ifPcNameBytes = BytesFromMacro("<ifpcname(gstr1,同人,他人)>");
        Assert.Equal("<If(1)>同人<Else/>他人</If>", SeStringTextConverter.ToStoreText(ifPcNameBytes));
    }

    [Fact]
    public void ToStoreText_ConvertsNumericStringWhitespaceAndSheetDefaults()
    {
        Assert.Equal("<Digit(IntegerParameter(1),4)/>", SeStringTextConverter.ToStoreText(BytesFromMacro("<digit(lnum1,4)>")));
        Assert.Equal("<Digit(IntegerParameter(1),2)/>", SeStringTextConverter.ToStoreText(BytesFromMacro("<digit(lnum1)>")));
        Assert.Equal("<Format(IntegerParameter(2),FF022C)/>", SeStringTextConverter.ToStoreText(BytesFromMacro("<kilo(lnum2)>")));

        Assert.Equal("<Highlight>StringParameter(1)</Highlight>", SeStringTextConverter.ToStoreText(BytesFromMacro("<string(lstr1)>")));
        Assert.Equal("<Highlight>StringParameter(2)</Highlight>", SeStringTextConverter.ToStoreText(BytesFromMacro("<head(lstr2)>")));
        Assert.Equal("<Highlight>ObjectParameter(1)</Highlight>", SeStringTextConverter.ToStoreText(BytesFromMacro("<caps(gstr1)>")));
        Assert.Equal("<Highlight>StringParameter(3)</Highlight>", SeStringTextConverter.ToStoreText(BytesFromMacro("<lower(lstr3)>")));

        Assert.Equal("A\u00A0B", SeStringTextConverter.ToStoreText(BytesFromMacro("A<nbsp>B")));
        Assert.Equal("AB", SeStringTextConverter.ToStoreText(BytesFromMacro("A<->B")));

        // Sheet with only 2 arguments defaults the column index to 0.
        Assert.Equal("<Sheet(Item,10,0)/>", SeStringTextConverter.ToStoreText(BytesFromMacro("<sheet(Item,10)>")));

        // SheetSub preserves all four arguments distinctly from Sheet.
        Assert.Equal("<SheetSub(Quest,10,2,3)/>", SeStringTextConverter.ToStoreText(BytesFromMacro("<sheetsub(Quest,10,2,3)>")));
    }

    [Theory]
    [InlineData("<if([lnum1>=2],A,B)>", "<If(GreaterThanOrEqual(IntegerParameter(1),2))>A<Else/>B</If>")]
    [InlineData("<if([lnum1<=2],A,B)>", "<If(LessThanOrEqual(IntegerParameter(1),2))>A<Else/>B</If>")]
    [InlineData("<if([lnum1<2],A,B)>", "<If(LessThan(IntegerParameter(1),2))>A<Else/>B</If>")]
    [InlineData("<if([lnum1==2],A,B)>", "<If(Equal(IntegerParameter(1),2))>A<Else/>B</If>")]
    [InlineData("<if([lnum1!=2],A,B)>", "<If(NotEqual(IntegerParameter(1),2))>A<Else/>B</If>")]
    public void ToStoreText_ConvertsAllBinaryComparisonOperators(string macro, string expected)
    {
        Assert.Equal(expected, SeStringTextConverter.ToStoreText(BytesFromMacro(macro)));
    }

    [Fact]
    public void ToStoreText_HandlesNestedStringExpressionsInsideConditional()
    {
        var nested = BytesFromMacro("<if(gnum4,<colortype(547)>真<colortype(Reset)>,假)>");
        Assert.Equal(
            "<If(PlayerParameter(4))><UIForeground>0223</UIForeground>真<UIForeground>01</UIForeground><Else/>假</If>",
            SeStringTextConverter.ToStoreText(nested));
    }

    [Fact]
    public void ToAddonMacroTemplate_HandlesEmptyPlainAndMalformedBinaryPayloadsSafely()
    {
        Assert.Null(SeStringTextConverter.ToAddonMacroTemplate([]));
        Assert.Null(SeStringTextConverter.ToAddonMacroTemplate("plain text"u8));

        // Truncated or corrupt macro payloads must never throw.
        _ = SeStringTextConverter.ToAddonMacroTemplate([0x02]);
        _ = SeStringTextConverter.ToAddonMacroTemplate([0x02, 0x20, 0xFF, 0x01]);
    }

    [Fact]
    public void ToStoreText_ConvertsSplitGlobalStringWithoutDoubleWrappingHighlight()
    {
        var firstBytes = BytesFromMacro("<split(<string(gstr1)>, ,1)>，你好！");
        var firstStoreText = SeStringTextConverter.ToStoreText(firstBytes);

        Assert.Equal("<Highlight>ObjectParameter(1,1)</Highlight>，你好！", firstStoreText);
        Assert.Equal("Nedyar，你好！", MacroNormalizer.CleanForDisplay(firstStoreText, playerName: "Nedyar Sol"));
        Assert.Equal("Nedyar，你好！", MacroNormalizer.CleanForDisplay(firstStoreText, playerName: "Nedyar"));

        var lastBytes = BytesFromMacro("<split(<string(gstr1)>, ,2)>閣下！");
        var lastStoreText = SeStringTextConverter.ToStoreText(lastBytes);

        Assert.Equal("<Highlight>ObjectParameter(1,2)</Highlight>閣下！", lastStoreText);
        Assert.Equal("Sol閣下！", MacroNormalizer.CleanForDisplay(lastStoreText, playerName: "Nedyar Sol"));
        Assert.Equal("Nedyar閣下！", MacroNormalizer.CleanForDisplay(lastStoreText, playerName: "Nedyar"));

        var fullBytes = BytesFromMacro("<string(gstr1)>，請進。");
        var fullStoreText = SeStringTextConverter.ToStoreText(fullBytes);

        Assert.Equal("<Highlight>ObjectParameter(1)</Highlight>，請進。", fullStoreText);
        Assert.Equal("Nedyar Sol，請進。", MacroNormalizer.CleanForDisplay(fullStoreText, playerName: "Nedyar Sol"));

        var capsSplitBytes = BytesFromMacro("<caps(<split(<string(gstr1)>, ,1)>)>！");
        Assert.Equal("<Highlight>ObjectParameter(1,1)</Highlight>！", SeStringTextConverter.ToStoreText(capsSplitBytes));

        var fixedBytes = BytesFromMacro("耗時 <fixed(lnum1,2)> 秒");
        Assert.Equal("耗時 <Value>IntegerParameter(1)</Value> 秒", SeStringTextConverter.ToStoreText(fixedBytes));
    }
}
