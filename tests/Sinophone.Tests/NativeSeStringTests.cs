using System.Text;
using Lumina.Text;
using Lumina.Text.Parse;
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
    [InlineData("嗯……是<Highlight>ObjectParameter(1)</Highlight>啊。\r\n你请回吧。")]
    [InlineData("<If(PlayerParameter(4))>大姐<Else/>小哥</If>，你好。")]
    [InlineData("<Switch(PlayerParameter(70))><Case(1)>甲</Case><Case(2)>乙</Case></Switch>你好。")]
    [InlineData("<Emphasis>本大爷</Emphasis>")]
    public void RealDefaultTalkMacrosEncode(string raw)
    {
        Assert.True(Sinophone.Data.LuminaMacroEncoder.TryEncode(raw, out var bytes, out var error));
        Assert.Equal(NativeTextEncodeError.None, error);
        Assert.True(NativeSeString.TryValidate(bytes, out _));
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
    public void TheMacroEncoderWritesAValidPayload()
    {
        const string raw = "嗯……是<Highlight>ObjectParameter(1)</Highlight>啊。";

        Assert.True(Sinophone.Data.LuminaMacroEncoder.TryEncode(raw, out var bytes, out var error));
        Assert.Equal(NativeTextEncodeError.None, error);
        Assert.True(NativeSeString.TryValidate(bytes, out var count));
        Assert.True(count >= 1);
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
