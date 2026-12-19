using System.Text;

using InteropGenerator.Runtime;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public class RecentBubbleTextsTests
{
    [Fact]
    public void Contains_TrueForARememberedLine()
    {
        var recent = new RecentBubbleTexts();
        recent.Remember("你好");

        Assert.True(recent.Contains(Encoding.UTF8.GetBytes("你好")));
    }

    [Fact]
    public void Contains_FalseForAnotherLine()
    {
        var recent = new RecentBubbleTexts();
        recent.Remember("你好");

        Assert.False(recent.Contains(Encoding.UTF8.GetBytes("您好")));
    }

    [Fact]
    public void Contains_IsExact()
    {
        var recent = new RecentBubbleTexts();
        recent.Remember("你好");

        Assert.False(recent.Contains(Encoding.UTF8.GetBytes("你好 ")));
        Assert.False(recent.Contains(Encoding.UTF8.GetBytes("你")));
    }

    [Fact]
    public void Contains_FalseForAnEmptyLine()
    {
        var recent = new RecentBubbleTexts();
        recent.Remember(string.Empty);

        Assert.False(recent.Contains(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void Remember_KeepsTheLastEightLines()
    {
        var recent = new RecentBubbleTexts();
        for (var i = 0; i < 8; i++)
            recent.Remember($"第{i}行");

        // A ninth line pushes the first one out.
        recent.Remember("第九行");

        Assert.False(recent.Contains(Encoding.UTF8.GetBytes("第0行")));
        for (var i = 1; i < 8; i++)
            Assert.True(recent.Contains(Encoding.UTF8.GetBytes($"第{i}行")));

        Assert.True(recent.Contains(Encoding.UTF8.GetBytes("第九行")));
    }

    [Fact]
    public void Remember_KeepsWorkingAfterTheRingWraps()
    {
        var recent = new RecentBubbleTexts();
        for (var i = 0; i < 20; i++)
            recent.Remember($"第{i}行");

        for (var i = 12; i < 20; i++)
            Assert.True(recent.Contains(Encoding.UTF8.GetBytes($"第{i}行")));

        Assert.False(recent.Contains(Encoding.UTF8.GetBytes("第11行")));
    }

    [Fact]
    public void Contains_IgnoresWordWrapAndSeStringNewLines()
    {
        var recent = new RecentBubbleTexts();
        recent.Remember("第一行\n第二行");

        Assert.True(recent.Contains(Encoding.UTF8.GetBytes("第一行\n第二行")));
        Assert.True(recent.Contains(Encoding.UTF8.GetBytes("第一行\r第二行")));
        Assert.True(recent.Contains(Encoding.UTF8.GetBytes("第一行\r\n第二行")));
        // WordWrap can insert \r inside a long line.
        Assert.True(recent.Contains(Encoding.UTF8.GetBytes("第一行\r第\r二行")));

        // Binary SeString NewLine payload (02 10 01 03) between lines.
        byte[] seStringBytes =
        [
            .. Encoding.UTF8.GetBytes("第一行"),
            0x02, 0x10, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("第二行"),
        ];
        Assert.True(recent.Contains(seStringBytes));

        // Exactness is still preserved for non-line-break differences.
        Assert.False(recent.Contains(Encoding.UTF8.GetBytes("第一行 第二行")));
        Assert.False(recent.Contains(Encoding.UTF8.GetBytes("第一行\r第二行 ")));
    }

    [Fact]
    public unsafe void EncodeOpenBalloonUtf8_IsNullTerminated_AndReadCStringPlainText_DecodesSeStringMacros()
    {
        var encoded = ChatBubbleHandler.EncodeOpenBalloonUtf8("你好，冒險者！");
        Assert.True(encoded.Length > 1);
        Assert.Equal((byte)0, encoded[^1]);
        Assert.Equal("你好，冒險者！", Encoding.UTF8.GetString(encoded, 0, encoded.Length - 1));

        var emptyEncoded = ChatBubbleHandler.EncodeOpenBalloonUtf8(string.Empty);
        Assert.Equal([0], emptyEncoded);

        // Raw SeString payload with ColorType + Hyphen (02 1F 01 03) + NewLine (02 10 01 03) + NBSP (02 1D 01 03) + SoftHyphen (02 16 01 03).
        byte[] rawSeString =
        [
            0x02, 0x48, 0x02, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("Radz"),
            0x02, 0x1F, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("at"),
            0x02, 0x1F, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("Han"),
            0x02, 0x10, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("Hold"),
            0x02, 0x1D, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("the"),
            0x02, 0x16, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("line!"),
            0x00,
        ];
        fixed (byte* ptr = rawSeString)
        {
            var decoded = BattleTalkHandler.ReadCStringPlainText(new CStringPointer(ptr));
            Assert.Equal("Radz-at-Han\nHold theline!", decoded);
        }

        Assert.Equal(string.Empty, BattleTalkHandler.ReadCStringPlainText(new CStringPointer(null)));
    }
}
