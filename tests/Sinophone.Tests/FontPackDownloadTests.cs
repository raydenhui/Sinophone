using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontPackDownloadTests
{
    [Fact]
    public void PackUrl_PointsToUnifiedSinophoneCjkZip() =>
        Assert.EndsWith("/SinophoneCJK.zip", FontPackDownload.PackUrl);

    [Fact]
    public void LicenseUrl_OpensInBrowser()
    {
        Assert.Contains("/blob/main/", FontPackDownload.LicenseUrl);
        Assert.EndsWith("/LICENSE-SourceHanSans.txt", FontPackDownload.LicenseUrl);
    }
}