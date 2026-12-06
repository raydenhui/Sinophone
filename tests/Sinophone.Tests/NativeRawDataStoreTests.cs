using System.Text;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativeRawDataStoreTests
{
    [Theory]
    [InlineData("2026.11.05", "2026.11.03", true)]
    [InlineData("2026.11.03", "2026.11.05", false)]
    [InlineData("2026.11.05", "2026.11.05", false)]
    public void IsNewerUsesNumericVersionParts(string source, string target, bool expected)
        => Assert.Equal(expected, NativeRawDataStore.IsNewer(source, target));

    [Fact]
    public void OppositeVariantSwapsSimplifiedAndTraditional()
    {
        Assert.Equal(ChineseVariant.Simplified, NativeRawDataStore.OppositeVariant(ChineseVariant.Traditional));
        Assert.Equal(ChineseVariant.Traditional, NativeRawDataStore.OppositeVariant(ChineseVariant.Simplified));
    }

    [Fact]
    public void ParseManifestAssetReadsCnAndTcUrlsAndVersions()
    {
        const string json = """
            {
              "formatVersion": 2,
              "cnVersion": "2026.11.25.0000.0000",
              "cnUrl": "https://example.com/sdo-2026.11.25.0000.0000.zip",
              "tcVersion": "2026.11.05.0000.0000",
              "tcUrl": "https://example.com/userjoy-2026.11.05.0000.0000.zip"
            }
            """;

        using var cnStream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var cn = NativeRawDataStore.ParseManifestAsset(cnStream, ChineseVariant.Simplified);
        Assert.NotNull(cn);
        Assert.Equal("2026.11.25.0000.0000", cn.Version);
        Assert.Equal("https://example.com/sdo-2026.11.25.0000.0000.zip", cn.Url);
        Assert.Equal("sdo-2026.11.25.0000.0000.zip", cn.Name);

        using var tcStream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var tc = NativeRawDataStore.ParseManifestAsset(tcStream, ChineseVariant.Traditional);
        Assert.NotNull(tc);
        Assert.Equal("2026.11.05.0000.0000", tc.Version);
        Assert.Equal("https://example.com/userjoy-2026.11.05.0000.0000.zip", tc.Url);
        Assert.Equal("userjoy-2026.11.05.0000.0000.zip", tc.Name);
    }

    [Fact]
    public void ParseManifestAssetReturnsNullWhenVariantFieldsAreMissing()
    {
        const string json = """{ "cnVersion": "2026.11.25" }""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        Assert.Null(NativeRawDataStore.ParseManifestAsset(stream, ChineseVariant.Simplified));
    }
}
