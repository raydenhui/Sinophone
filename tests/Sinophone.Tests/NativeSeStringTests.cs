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

    [Fact]
    public void TryReadPackedUInt_HandlesMultiByteLengthsAndRejectsInvalidMarkersOrOverflow()
    {
        // Invalid marker bytes: 0x00, gap 0xD0..0xEF, and 0xFF.
        foreach (byte badMarker in new byte[] { 0x00, 0xD0, 0xEF, 0xFF })
            Assert.False(NativeSeString.TryReadPackedUInt([badMarker, 0x01, 0x02, 0x03, 0x04], 0, out _, out _));

        // Truncated multi-byte packed integer (0xF2 expects 2 bytes, only 1 provided).
        Assert.False(NativeSeString.TryReadPackedUInt([0xF2, 0x01], 0, out _, out _));

        // 3-byte length (marker 0xF6 => mask 0x07 => bytes 2,1,0): 0x010203.
        Assert.True(NativeSeString.TryReadPackedUInt([0xF6, 0x01, 0x02, 0x03], 0, out var len3, out var next3));
        Assert.Equal(0x010203, len3);
        Assert.Equal(4, next3);

        // 4-byte length (marker 0xFE => mask 0x0F => bytes 3,2,1,0): 0x01020304.
        Assert.True(NativeSeString.TryReadPackedUInt([0xFE, 0x01, 0x02, 0x03, 0x04], 0, out var len4, out var next4));
        Assert.Equal(0x01020304, len4);
        Assert.Equal(5, next4);

        // Negative int overflow (bit 31 set via 0xFE with top byte 0x80) must be rejected.
        Assert.False(NativeSeString.TryReadPackedUInt([0xFE, 0x80, 0x00, 0x00, 0x01], 0, out _, out _));
    }

    [Fact]
    public void TryValidate_RejectsMaxIntLengthWithoutSignedOverflow()
    {
        // bodyStart = 7, length = int.MaxValue -> unchecked bodyStart + length would overflow negative.
        byte[] data = [0x02, 0x00, 0xFE, 0x7F, 0xFF, 0xFF, 0xFF, 0x03];

        Assert.False(NativeSeString.TryValidate(data, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(206)]
    [InlineData(207)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(65535)]
    [InlineData(65536)]
    [InlineData(0x01020304)]
    public void TryWritePackedUInt_RoundTripsAcrossEncodingBoundaries(int value)
    {
        var buffer = new List<byte>();
        Assert.True(NativeSeString.TryWritePackedUInt(buffer, value));
        Assert.DoesNotContain((byte)0, buffer);
        Assert.True(NativeSeString.TryReadPackedUInt(buffer.ToArray(), 0, out var decoded, out var next));
        Assert.Equal(value, decoded);
        Assert.Equal(buffer.Count, next);
    }

    [Fact]
    public void TryWritePackedUInt_RejectsNegativeValues()
    {
        var buffer = new List<byte>();
        Assert.False(NativeSeString.TryWritePackedUInt(buffer, -1));
        Assert.Empty(buffer);
    }
}
