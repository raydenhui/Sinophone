using Sinophone.UI;

namespace Sinophone.Tests;

public class FontManagerPolicyTests
{
    [Theory]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", 20f, @"C:\Windows\Fonts\msjh.ttc", 20f, true)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", 20f, @"c:\windows\fonts\MSJH.TTC", 20.005f, true)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", 20f, @"C:\Windows\Fonts\msjh.ttc", 21f, false)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", 20f, @"C:\Windows\Fonts\msyh.ttc", 20f, false)]
    [InlineData(false, @"C:\Windows\Fonts\msjh.ttc", 20f, @"C:\Windows\Fonts\msjh.ttc", 20f, false)]
    public void ShouldSkipOverlayRebuild_ComparesPathCaseInsensitivelyAndChecksSize(
        bool hasHandle,
        string? activePath,
        float activeSize,
        string? resolvedPath,
        float resolvedSize,
        bool expected)
        => Assert.Equal(
            expected,
            FontManager.ShouldSkipOverlayRebuild(hasHandle, activePath, activeSize, resolvedPath, resolvedSize));

    [Theory]
    [InlineData(true, 3, 3, true)]
    [InlineData(true, 2, 3, false)]
    [InlineData(false, 3, 3, false)]
    [InlineData(false, 1, 2, false)]
    public void ShouldMarkOverlayBuildFailed_IgnoresStaleAndNonOverlaySlots(
        bool isOverlaySlot,
        int buildGeneration,
        int currentGeneration,
        bool expected)
        => Assert.Equal(
            expected,
            FontManager.ShouldMarkOverlayBuildFailed(isOverlaySlot, buildGeneration, currentGeneration));
}
