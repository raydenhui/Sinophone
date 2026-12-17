using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontPackDownloadTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "sinophone-dl-" + Guid.NewGuid().ToString("N"));

    public FontPackDownloadTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task DownloadAndImportAsync_ExtractsTtmp2CopiesLicenseReportsProgressAndCleansTemp()
    {
        var store = new FontPackStore(_root);
        var zipBytes = BuildReleaseZip(includeTtmp2: true, includeLicense: true);
        var progressValues = new List<float>();

        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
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
        var store = new FontPackStore(_root);
        var zipBytes = BuildReleaseZip(includeTtmp2: false, includeLicense: true);

        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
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
        var store = new FontPackStore(_root);
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));

        var result = await FontPackDownload.DownloadAndImportAsync(store, client);

        Assert.False(result.Success);
        Assert.Contains("Could not download", result.Message);
        Assert.Empty(Directory.GetDirectories(store.Root, ".download-*"));
    }

    [Fact]
    public async Task DownloadAndImportAsync_FailsOnCorruptZip_AndCleansTemp()
    {
        var store = new FontPackStore(_root);
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent("not a zip archive"u8.ToArray()),
        }));

        var result = await FontPackDownload.DownloadAndImportAsync(store, client);

        Assert.False(result.Success);
        Assert.Contains("Could not download", result.Message);
        Assert.Empty(Directory.GetDirectories(store.Root, ".download-*"));
    }

    private static byte[] BuildReleaseZip(bool includeTtmp2, bool includeLicense)
    {
        using var releaseStream = new MemoryStream();
        using (var releaseZip = new ZipArchive(releaseStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (includeTtmp2)
            {
                using var ttmpEntry = releaseZip.CreateEntry("nested/SinophoneCJK.ttmp2").Open();
                var ttmpBytes = BuildMinimalTtmp2Bytes("Sinophone CJK");
                ttmpEntry.Write(ttmpBytes);
            }

            if (includeLicense)
            {
                using var licenseEntry = releaseZip.CreateEntry("nested/LICENSE-SourceHanSans.txt").Open();
                licenseEntry.Write("SIL OFL 1.1"u8);
            }
        }

        return releaseStream.ToArray();
    }

    private static byte[] BuildMinimalTtmp2Bytes(string packName)
    {
        using var data = new MemoryStream();
        var entries = new List<object>();
        foreach (var gamePath in FontPackFiles.Required)
        {
            var (offset, size) = SqPackTestWriter.WriteFile(data, Encoding.UTF8.GetBytes("data:" + gamePath));
            entries.Add(new
            {
                FullPath = gamePath,
                ModOffset = offset,
                ModSize = size,
                DatFile = "000000",
            });
        }

        using var ttmpStream = new MemoryStream();
        using (var archive = new ZipArchive(ttmpStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var manifest = archive.CreateEntry("TTMPL.mpl").Open())
            using (var writer = new StreamWriter(manifest, Encoding.UTF8))
                writer.Write(JsonSerializer.Serialize(new { Name = packName, SimpleModsList = entries }));

            using (var mpd = archive.CreateEntry("TTMPD.mpd").Open())
            {
                data.Position = 0;
                data.CopyTo(mpd);
            }
        }

        return ttmpStream.ToArray();
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
