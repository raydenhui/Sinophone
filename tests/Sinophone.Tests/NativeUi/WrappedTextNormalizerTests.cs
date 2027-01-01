using Sinophone.NativeUi;

namespace Sinophone.Tests;

public sealed class WrappedTextNormalizerTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   \r\n\t  ", "")]
    [InlineData("  Hello\u00A0\u00A0world  ", "Hello world")]
    [InlineData("Speak to\rAlphinaud\nin\r\nGridania.", "Speak to Alphinaud in Gridania.")]
    [InlineData("cross-\rworld travel", "cross-world travel")]
    [InlineData("well─\nknown", "well─known")]
    [InlineData("end—\r\npoint", "end—point")]
    [InlineData("en–\rdash", "en–dash")]
    [InlineData("option -\rnext", "option - next")]
    [InlineData("-\rleading", "- leading")]
    public void NormalizeKey_HandlesWrapsIntraWordDashesAndNonBreakingSpaces(string? input, string expected)
    {
        Assert.Equal(expected, WrappedTextNormalizer.NormalizeKey(input));
    }

    [Fact]
    public void TryNormalizeWithoutSoftHyphenWraps_CollapsesSoftHyphenBreaks()
    {
        Assert.True(WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(
            "Witness the manifes-\rtations of the\r\npri-\nmal.",
            out var normalized));
        Assert.Equal("Witness the manifestations of the primal.", normalized);
    }

    [Fact]
    public void TryNormalizeWithoutSoftHyphenWraps_PreservesStandaloneDashAfterSpace()
    {
        Assert.False(WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(
            "One -\rtwo",
            out var normalized));
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public void TryNormalizeWithoutSoftHyphenWraps_ReturnsFalseWhenNoSoftHyphenPresent()
    {
        Assert.False(WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(
            "Plain wrapped\rtext without hyphen",
            out var normalized));
        Assert.Equal(string.Empty, normalized);

        Assert.False(WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(
            null,
            out normalized));
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public void TryNormalizeWithoutSoftHyphenWraps_WithPrimaryKey_SkipsIdenticalResult()
    {
        var raw = "cross-\rworld";
        var primary = WrappedTextNormalizer.NormalizeKey(raw);
        Assert.Equal("cross-world", primary);

        Assert.True(WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(raw, primary, out var fallback));
        Assert.Equal("crossworld", fallback);

        Assert.False(WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(raw, "crossworld", out var same));
        Assert.Equal(string.Empty, same);
    }

    [Fact]
    public void NormalizeKey_ReturnsSameInstanceWhenAlreadyNormalized()
    {
        var input = new string("Already clean text.".ToCharArray());
        Assert.Same(input, WrappedTextNormalizer.NormalizeKey(input));
    }
}
