using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontPackDownloadTests
{
    [Theory]
    [InlineData(ChineseVariant.Simplified, "SC")]
    [InlineData(ChineseVariant.Traditional, "TC")]
    public void UrlFor_UsesTheSelectedVariant(ChineseVariant variant, string suffix)
    {
        Assert.EndsWith($"SinophoneCJK-{suffix}.zip", FontPackDownload.UrlFor(variant));
    }

    [Fact]
    public void LicenseUrl_IsBesideThePacks() =>
        Assert.EndsWith("/LICENSE-SourceHanSans.txt", FontPackDownload.LicenseUrl);
}