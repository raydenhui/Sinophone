using System.Text;
using Sinophone.Native;

namespace Sinophone.Tests;

public class NativeTextEncoderTests
{
    [Fact]
    public void TryEncode_PlainText()
    {
        Assert.True(NativeTextEncoder.TryEncode("你好", out var bytes, out var error));

        Assert.Equal(NativeTextEncodeError.None, error);
        Assert.Equal(Encoding.UTF8.GetBytes("你好"), bytes);
    }

    [Fact]
    public void TryEncode_EmptyAndZeroBecomeNoBytes()
    {
        Assert.True(NativeTextEncoder.TryEncode("", out var empty, out _));
        Assert.True(NativeTextEncoder.TryEncode("0", out var zero, out _));

        Assert.Empty(empty);
        Assert.Empty(zero);
    }

    [Fact]
    public void TryEncode_HexPayload()
    {
        Assert.True(NativeTextEncoder.TryEncode("a<hex:41>", out var bytes, out _));

        Assert.Equal([(byte)'a', (byte)'A'], bytes);
    }

    [Fact]
    public void TryEncode_RejectsATextualMacro()
    {
        Assert.False(NativeTextEncoder.TryEncode("<If(1)>a</If>", out _, out var error));

        Assert.Equal(NativeTextEncodeError.UnsupportedMacro, error);
    }

    [Fact]
    public void TryEncode_RejectsBadHex()
    {
        Assert.False(NativeTextEncoder.TryEncode("<hex:0>", out _, out var error));
        Assert.Equal(NativeTextEncodeError.InvalidHex, error);
    }

    [Fact]
    public void TryEncode_RejectsAnEmbeddedNul()
    {
        Assert.False(NativeTextEncoder.TryEncode("<hex:00>", out _, out var error));
        Assert.Equal(NativeTextEncodeError.EmbeddedNull, error);
    }

    [Fact]
    public void TryEncode_RejectsABadPayloadLength()
    {
        Assert.False(NativeTextEncoder.TryEncode("<hex:0205>", out _, out var error));
        Assert.Equal(NativeTextEncodeError.InvalidPayload, error);
    }

    [Fact]
    public void TryEncode_AcceptsAWellFormedPayload()
    {
        // 0x02, length 1, one byte, terminator 0x03.
        Assert.True(NativeTextEncoder.TryEncode("<hex:02020103>", out _, out var error));
        Assert.Equal(NativeTextEncodeError.None, error);
    }

    [Fact]
    public void TryEncode_LowerCaseHexTag()
    {
        Assert.True(NativeTextEncoder.TryEncode("<HEX:41>", out var bytes, out _));
        Assert.Equal([(byte)'A'], bytes);
    }
}
