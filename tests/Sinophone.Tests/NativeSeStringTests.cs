using System.Text;
using Lumina.Text;
using Lumina.Text.Parse;
using Lumina.Text.ReadOnly;
using Sinophone.Native;

namespace Sinophone.Tests;

public class NativeSeStringTests
{
    [Fact]
    public void PlainTextIsValid()
    {
        Assert.True(NativeSeString.TryValidate(Encoding.UTF8.GetBytes("plain"), out var count));
        Assert.Equal(0, count);
    }

    [Fact]
    public void OnePayloadIsCounted()
    {
        // Marker, payload type, length, body, terminator.
        byte[] data = [0x41, 0x02, 0x00, 0x02, 0x41, 0x03, 0x42];

        Assert.True(NativeSeString.TryValidate(data, out var count));
        Assert.Equal(1, count);
    }

    [Fact]
    public void MissingTerminatorIsInvalid()
    {
        byte[] data = [0x02, 0x00, 0x02, 0x41];

        Assert.False(NativeSeString.TryValidate(data, out _));
    }

    [Fact]
    public void TruncatedLengthIsInvalid()
    {
        byte[] data = [0x02, 0x00];

        Assert.False(NativeSeString.TryValidate(data, out _));
    }

    [Fact]
    public void ZeroLengthPayloadIsValid()
    {
        byte[] data = [0x02, 0x00, 0x01, 0x03];

        Assert.True(NativeSeString.TryValidate(data, out _));
    }

    [Theory]
    [InlineData("嗯……是<head(gstr1)>啊。\n你请回吧。")]
    [InlineData("<if(gnum4,大姐,小哥)>，你好。")]
    [InlineData("<switch(gnum70,甲,乙)>你好。")]
    public void RealDefaultTalkMacrosValidateAndConvert(string luminaMacro)
    {
        var bytes = NativeTestData.MacroBytes(luminaMacro);
        Assert.True(NativeSeString.TryValidate(bytes, out var count));
        Assert.True(count >= 1);

        var storeText = Sinophone.Data.SeStringTextConverter.ToStoreText(bytes);
        Assert.NotEmpty(storeText);
    }

    [Fact]
    public void ALuminaMacroPayloadPassesTheCheck()
    {
        var builder = new SeStringBuilder();
        builder.AppendMacroString("<if(1)>a"u8, default(MacroStringParseOptions));

        Assert.True(NativeSeString.TryValidate(builder.ToArray(), out var count));
        Assert.True(count >= 1);
    }

    [Fact]
    public void PlayerParameterRoundTripsThroughToStoreText()
    {
        var bytes = NativeTestData.MacroBytes("嗯……是<pcname(gstr1)>啊。");
        Assert.True(NativeSeString.TryValidate(bytes, out var count));
        Assert.True(count >= 1);
        Assert.Equal("嗯……是<Highlight>ObjectParameter(1)</Highlight>啊。", Sinophone.Data.SeStringTextConverter.ToStoreText(bytes));
    }

    [Fact]
    public void PackedLengthAboveOneByteIsRead()
    {
        var body = new byte[300];
        var data = new byte[2 + 1 + 2 + body.Length + 1];
        data[0] = 0x02;
        data[1] = 0x00;
        data[2] = 0xF2; // mask for the low two bytes: 300 = 0x012C
        data[3] = 0x01;
        data[4] = 0x2C;
        body.CopyTo(data, 5);
        data[^1] = 0x03;

        Assert.True(NativeSeString.TryValidate(data, out var count));
        Assert.Equal(1, count);
    }
}
