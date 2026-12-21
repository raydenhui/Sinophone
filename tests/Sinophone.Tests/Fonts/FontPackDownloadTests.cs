using System.Net;
using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontPackDownloadTests : IDisposable
{
    private readonly TempDirectory _temp = new("sinophone-dl-");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task DownloadAndImportAsync_ExtractsTtmp2CopiesLicenseReportsProgressAndCleansTemp()
    {
        var store = new FontPackStore(_temp.Path);
        var zipBytes = FontPackTestBuilder.BuildReleaseZip(includeTtmp2: true, includeLicense: true);
        var progressValues = new List<float>();

        using var client = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(zipBytes),
        }));

        var result = await FontPackDownload.DownloadAndImportAsync(store, client, progressValues.Add);

        Assert.True(result.Success, result.Message);
        Assert.NotNull(result.Pack);
        Assert.Equal("Sinophone CJK", result.Pack!.Name);
        Assert.NotEmpty(progressValues);
        Assert.Equal(1f, progressValues[^1]);

        var packFolder = store.GetFolder(result.Pack.Id);
        Assert.NotNull(packFolder);
        Assert.True(File.Exists(Path.Combine(packFolder!, "LICENSE-SourceHanSans.txt")));
        Assert.Equal("SIL OFL 1.1", File.ReadAllText(Path.Combine(packFolder!, "LICENSE-SourceHanSans.txt")));
        Assert.Empty(Directory.GetDirectories(store.Root, ".download-*"));
    }

    [Fact]
    public async Task DownloadAndImportAsync_FailsWhenZipHasNoTtmp2_AndCleansTemp()
    {
        var store = new FontPackStore(_temp.Path);
        var zipBytes = FontPackTestBuilder.BuildReleaseZip(includeTtmp2: false, includeLicense: true);

        using var client = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(zipBytes),
        }));

        var result = await FontPackDownload.DownloadAndImportAsync(store, client);

        Assert.False(result.Success);
        Assert.Contains(".ttmp2", result.Message);
        Assert.Empty(store.List());
        Assert.Empty(Directory.GetDirectories(store.Root, ".download-*"));
    }

    [Fact]
    public async Task DownloadAndImportAsync_FailsOnHttpError_AndCleansTemp()
    {
        var store = new FontPackStore(_temp.Path);
        using var client = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));

        var result = await FontPackDownload.DownloadAndImportAsync(store, client);

        Assert.False(result.Success);
        Assert.Contains("Could not download", result.Message);
        Assert.Empty(Directory.GetDirectories(store.Root, ".download-*"));
    }

    [Fact]
    public async Task DownloadAndImportAsync_FailsOnCorruptZip_AndCleansTemp()
    {
        var store = new FontPackStore(_temp.Path);
        using var client = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent("not a zip archive"u8.ToArray()),
        }));

        var result = await FontPackDownload.DownloadAndImportAsync(store, client);

        Assert.False(result.Success);
        Assert.Contains("Could not download", result.Message);
        Assert.Empty(Directory.GetDirectories(store.Root, ".download-*"));
    }
}
