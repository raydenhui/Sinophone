#if SINOPHONE_TESTING
using FFXIVClientStructs.FFXIV.Component.GUI;
using Sinophone.Diagnostics;

namespace Sinophone.Tests;

public class GlyphProbeTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void CountMissingSkipsEmptyText(string? text)
        => Assert.Equal(0, GlyphProbe.CountMissing(text, FontType.Axis));
}
#endif
