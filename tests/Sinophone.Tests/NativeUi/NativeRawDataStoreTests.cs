using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativeRawDataStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"sinophone-rawstore-{Guid.NewGuid():N}");

    public void Dispose()
    {
        for (var attempt = 0; attempt < 10 && Directory.Exists(_root); attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // store.Clear() deletes raw.deleting.* in the background; Windows throws
                // UnauthorizedAccessException (STATUS_DELETE_PENDING) as well as IOException while racing.
                Thread.Sleep(25);
            }
        }
    }

    [Theory]
    [InlineData("2026.11.05", "2026.11.03", true)]
    [InlineData("2026.11.03", "2026.11.05", false)]
    [InlineData("2026.11.05", "2026.11.05", false)]
    public void IsNewerUsesNumericVersionParts(string source, string target, bool expected)
        => Assert.Equal(expected, NativeRawDataStore.IsNewer(source, target));

    [Theory]
    [InlineData("2026.11.05.0000.0000", "2026.11.25.0000.0000", true)]
    [InlineData("2026.11.05", "2026.12.05", false)]
    [InlineData("2026", "2026.11", false)]
    [InlineData("", "2026.11", false)]
    public void SameMajorMinor_ComparesFirstTwoSegments(string source, string target, bool expected)
        => Assert.Equal(expected, NativeRawDataStore.SameMajorMinor(source, target));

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

    [Fact]
    public void ParseGitHubReleasesAsset_SelectsLatestOrExactAndFiltersByVariantPrefix()
    {
        const string releasesJson = """
            [
              {
                "assets": [
                  { "name": "notes.txt", "browser_download_url": "https://example.com/notes.txt" },
                  { "name": "sdo-2026.12.01.zip", "browser_download_url": "" },
                  { "name": "sdo-2026.11.25.zip", "browser_download_url": "https://example.com/sdo-2026.11.25.zip" },
                  { "name": "userjoy-2026.11.20.zip", "browser_download_url": "https://example.com/userjoy-2026.11.20.zip" }
                ]
              },
              {
                "assets": [
                  { "name": "sdo-2026.11.05.zip", "browser_download_url": "https://example.com/sdo-2026.11.05.zip" }
                ]
              }
            ]
            """;

        using var s1 = new MemoryStream(Encoding.UTF8.GetBytes(releasesJson));
        var latestCn = NativeRawDataStore.ParseGitHubReleasesAsset(s1, "2026.11.05", latest: true, ChineseVariant.Simplified);
        Assert.NotNull(latestCn);
        Assert.Equal("2026.11.25", latestCn!.Version);

        using var s2 = new MemoryStream(Encoding.UTF8.GetBytes(releasesJson));
        var exactCn = NativeRawDataStore.ParseGitHubReleasesAsset(s2, "2026.11.05", latest: false, ChineseVariant.Simplified);
        Assert.NotNull(exactCn);
        Assert.Equal("2026.11.05", exactCn!.Version);

        using var s3 = new MemoryStream(Encoding.UTF8.GetBytes(releasesJson));
        var latestTc = NativeRawDataStore.ParseGitHubReleasesAsset(s3, "2026.11.01", latest: true, ChineseVariant.Traditional);
        Assert.NotNull(latestTc);
        Assert.Equal("2026.11.20", latestTc!.Version);
    }

    [Fact]
    public void Extract_ExtractsThreeSqPackFilesAndVersion_AndRejectsIncompleteArchives()
    {
        Directory.CreateDirectory(_root);
        var validZip = Path.Combine(_root, "valid.zip");
        CreateIxionZip(validZip, version: "2026.11.25.0000.0000", includeAllThree: true);

        var outDir = Path.Combine(_root, "extracted");
        var version = NativeRawDataStore.Extract(validZip, outDir);

        Assert.Equal("2026.11.25.0000.0000", version);
        Assert.True(File.Exists(Path.Combine(outDir, "sqpack", "ffxiv", "0a0000.win32.dat0")));
        Assert.True(File.Exists(Path.Combine(outDir, "sqpack", "ffxiv", "0a0000.win32.index")));
        Assert.True(File.Exists(Path.Combine(outDir, "sqpack", "ffxiv", "0a0000.win32.index2")));
        Assert.False(File.Exists(Path.Combine(outDir, "unrelated.txt")));

        var missingVerZip = Path.Combine(_root, "nover.zip");
        CreateIxionZip(missingVerZip, version: null, includeAllThree: true);
        Assert.Throws<InvalidDataException>(() => NativeRawDataStore.Extract(missingVerZip, Path.Combine(_root, "out-nover")));

        var incompleteZip = Path.Combine(_root, "incomplete.zip");
        CreateIxionZip(incompleteZip, version: "2026.11.25", includeAllThree: false);
        Assert.Throws<InvalidDataException>(() => NativeRawDataStore.Extract(incompleteZip, Path.Combine(_root, "out-inc")));
    }

    [Fact]
    public void LocalDiskLifecycle_TracksRequiredFilesSourceIdentityOpenSyncAndClear()
    {
        var config = new Configuration
        {
            Variant = ChineseVariant.Traditional,
            UseFallbackVariant = true,
        };

        using var store = new NativeRawDataStore(config, _root, new FakePluginLog());
        Assert.True(store.IsMissingRequiredFile());
        Assert.Equal("missing", store.SourceIdentity(ChineseVariant.Traditional));
        Assert.False(store.IsReadyFor("2026.11.05"));

        // Install primary TC files only -> still missing fallback CN when UseFallbackVariant is true.
        SeedInstalledSqPack(Path.Combine(_root, "native", "raw", "tc"), "2026.11.05.0000.0000");
        Assert.True(store.HasVariant(ChineseVariant.Traditional));
        Assert.True(store.IsMissingRequiredFile());

        var id1 = store.SourceIdentity(ChineseVariant.Traditional);
        Assert.StartsWith("2026.11.05.0000.0000:", id1, StringComparison.Ordinal);

        // Appending bytes to dat0 changes SourceIdentity while keeping valid SqPack headers.
        var tcDat0 = Path.Combine(_root, "native", "raw", "tc", "sqpack", "ffxiv", "0a0000.win32.dat0");
        File.AppendAllBytes(tcDat0, [0, 0, 0, 0]);
        Assert.NotEqual(id1, store.SourceIdentity(ChineseVariant.Traditional));

        // Install fallback CN files -> IsMissingRequiredFile becomes false and OpenInstalledSync opens both.
        SeedInstalledSqPack(Path.Combine(_root, "native", "raw", "cn"), "2026.11.25.0000.0000");
        Assert.False(store.IsMissingRequiredFile());

        store.OpenInstalledSync("2026.11.99.0000.0000");
        Assert.True(store.IsReady);
        Assert.True(store.IsFallbackReady());
        Assert.True(store.IsReadyFor("2026.11.99.0000.0000"));
        Assert.False(store.IsReadyFor("2026.12.01.0000.0000"));

        store.Clear();
        Assert.False(store.IsReady);
        Assert.False(store.IsFallbackReady());
        Assert.Equal(string.Empty, store.Version);
        Assert.Equal(string.Empty, store.FallbackVersion);
    }

    [Fact]
    public async Task Poll_DiscardsDownloadResult_WhenVariantSwitchesMidDownload()
    {
        Directory.CreateDirectory(_root);
        var zipPath = Path.Combine(_root, "payload.zip");
        CreateIxionZip(zipPath, version: "2026.11.05.0000.0000", includeAllThree: true);
        var zipBytes = File.ReadAllBytes(zipPath);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("manifest.json", StringComparison.Ordinal))
            {
                const string manifest = """
                    {
                      "tcVersion": "2026.11.05.0000.0000",
                      "tcUrl": "https://example.com/userjoy-2026.11.05.0000.0000.zip"
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifest, Encoding.UTF8, "application/json"),
                };
            }

            downloadStarted.TrySetResult();
            await gate.Task.WaitAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(zipBytes),
            };
        });

        var config = new Configuration
        {
            Variant = ChineseVariant.Traditional,
            UseFallbackVariant = false,
            DownloadBothVariants = false,
        };

        using var store = new NativeRawDataStore(config, _root, new FakePluginLog(), handler);
        store.StartDownload("2026.11.05.0000.0000");
        await downloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Switch variant while TC download is in flight, then let the TC download complete.
        config.Variant = ChineseVariant.Simplified;
        gate.TrySetResult();

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (store.IsBusy && DateTime.UtcNow < deadline)
        {
            store.Poll("2026.11.05.0000.0000");
            await Task.Delay(10);
        }

        store.Poll("2026.11.05.0000.0000");
        // The completed TC download must NOT be installed as the Simplified source.
        Assert.False(store.IsReady);
        Assert.Equal(string.Empty, store.Version);
    }

    [Fact]
    public async Task UpdateWhileSourceLoaded_SwapsToNewArchiveAndRecoversOnFailure()
    {
        Directory.CreateDirectory(_root);
        SeedInstalledSqPack(Path.Combine(_root, "native", "raw", "tc"), "2026.11.05.0000.0000", "EXLT,2\nItem,0\n");

        var validUpdateZip = Path.Combine(_root, "tc-v2.zip");
        CreateValidSqPackZip(validUpdateZip, "2026.11.25.0000.0000", "EXLT,2\nAddon,0\n");
        var validUpdateBytes = File.ReadAllBytes(validUpdateZip);

        var corruptUpdateZip = Path.Combine(_root, "tc-corrupt.zip");
        CreateIxionZip(corruptUpdateZip, "2026.12.01.0000.0000", includeAllThree: true);
        var corruptUpdateBytes = File.ReadAllBytes(corruptUpdateZip);

        var serveCorrupt = false;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("manifest.json", StringComparison.Ordinal))
            {
                var manifest = serveCorrupt
                    ? """{ "tcVersion": "2026.12.01.0000.0000", "tcUrl": "https://example.com/userjoy-2026.12.01.0000.0000.zip" }"""
                    : """{ "tcVersion": "2026.11.25.0000.0000", "tcUrl": "https://example.com/userjoy-2026.11.25.0000.0000.zip" }""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifest, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(serveCorrupt ? corruptUpdateBytes : validUpdateBytes),
            });
        });

        var config = new Configuration
        {
            Variant = ChineseVariant.Traditional,
            UseFallbackVariant = false,
            DownloadBothVariants = false,
        };

        using var store = new NativeRawDataStore(config, _root, new FakePluginLog(), handler);
        store.OpenInstalledSync("2026.11.05.0000.0000");
        Assert.True(store.IsReady);
        Assert.Equal(["Item"], store.Source!.ListSheets());

        // 1. Update while live SqPack source has open stream handles -> cleanly releases, swaps, and opens v2.
        store.StartDownload("2026.11.25.0000.0000");
        await PollUntilIdleAsync(store, "2026.11.25.0000.0000");

        Assert.True(store.IsReady);
        Assert.Null(store.Error);
        Assert.Equal("2026.11.25.0000.0000", store.Version);
        Assert.Equal(["Addon"], store.Source!.ListSheets());

        // 2. Corrupt update fails validation -> rolls back backup directory and reopens v2 source.
        serveCorrupt = true;
        store.StartDownload("2026.12.01.0000.0000");
        await PollUntilIdleAsync(store, "2026.12.01.0000.0000");

        Assert.NotNull(store.Error);
        Assert.True(store.IsReady);
        Assert.Equal("2026.11.25.0000.0000", store.Version);
        Assert.Equal(["Addon"], store.Source!.ListSheets());
    }

    [Fact]
    public async Task Dispose_CancelsInFlightDownloadCleanly()
    {
        var downloadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observedCancel = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("manifest.json", StringComparison.Ordinal))
            {
                const string manifest = """
                    {
                      "tcVersion": "2026.11.05.0000.0000",
                      "tcUrl": "https://example.com/userjoy-2026.11.05.0000.0000.zip"
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifest, Encoding.UTF8, "application/json"),
                };
            }

            downloadStarted.TrySetResult();
            using var reg = ct.Register(() => observedCancel.TrySetResult());
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var config = new Configuration
        {
            Variant = ChineseVariant.Traditional,
            UseFallbackVariant = false,
            DownloadBothVariants = false,
        };

        var store = new NativeRawDataStore(config, _root, new FakePluginLog(), handler);
        store.StartDownload("2026.11.05.0000.0000");
        await downloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        store.Dispose();
        await observedCancel.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(store.IsBusy);
        Assert.Null(store.Source);
    }

    [Fact]
    public async Task Poll_DisablingAndReenablingFallback_ReloadsFallbackImmediately()
    {
        SeedInstalledSqPack(Path.Combine(_root, "native", "raw", "tc"), "2026.11.05.0000.0000");
        SeedInstalledSqPack(Path.Combine(_root, "native", "raw", "cn"), "2026.11.25.0000.0000");

        var config = new Configuration
        {
            Variant = ChineseVariant.Traditional,
            UseFallbackVariant = true,
        };

        using var store = new NativeRawDataStore(config, _root, new FakePluginLog());
        store.OpenInstalledSync("2026.11.05.0000.0000");
        Assert.True(store.IsFallbackReady());

        // Disable fallback and poll -> disposes fallback and resets the local check cooldown.
        config.UseFallbackVariant = false;
        store.Poll("2026.11.05.0000.0000");
        Assert.False(store.IsFallbackReady());
        Assert.Equal(string.Empty, store.FallbackVersion);

        // Immediately re-enable fallback -> Poll triggers local reload right away instead of waiting 5 seconds.
        config.UseFallbackVariant = true;
        store.Poll("2026.11.05.0000.0000");
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        while (!store.IsFallbackReady() && DateTime.UtcNow < deadline)
        {
            store.Poll("2026.11.05.0000.0000");
            await Task.Delay(10);
        }

        Assert.True(store.IsFallbackReady());
        Assert.Equal("2026.11.25.0000.0000", store.FallbackVersion);
    }

    [Fact]
    public async Task EnsureAutomaticUpdate_WithAutoUpdateOff_SkipsLoadedSourcesAndBootstrapsMissingFallback()
    {
        SeedInstalledSqPack(Path.Combine(_root, "native", "raw", "tc"), "2026.11.05.0000.0000");

        var requests = new List<string>();
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var url = req.RequestUri!.ToString();
            lock (requests)
                requests.Add(url);

            if (url.EndsWith("manifest.json", StringComparison.Ordinal))
            {
                const string manifest = """
                    {
                      "tcVersion": "2026.12.01.0000.0000",
                      "tcUrl": "https://example.com/userjoy-2026.12.01.0000.0000.zip",
                      "cnVersion": "2026.12.01.0000.0000",
                      "cnUrl": "https://example.com/cn-2026.12.01.0000.0000.zip"
                    }
                    """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifest, Encoding.UTF8, "application/json"),
                });
            }

            if (url.Contains("cn-", StringComparison.Ordinal))
            {
                var zipPath = Path.Combine(_root, "cn-bootstrap.zip");
                CreateValidSqPackZip(zipPath, "2026.12.01.0000.0000", "EXLT,2\nAddon,0\n");
                var bytes = File.ReadAllBytes(zipPath);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(bytes),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var config = new Configuration
        {
            Variant = ChineseVariant.Traditional,
            UseFallbackVariant = true,
            DownloadBothVariants = true,
            CheckForDataUpdates = false,
        };

        using var store = new NativeRawDataStore(config, _root, new FakePluginLog(), handler);
        store.OpenInstalledSync("2026.11.05.0000.0000");
        Assert.True(store.IsReady);
        Assert.False(store.IsFallbackReady());

        // Missing fallback still bootstraps even with CheckForDataUpdates = false.
        store.EnsureAutomaticUpdate("2026.11.05.0000.0000");
        await PollUntilIdleAsync(store, "2026.11.05.0000.0000");

        Assert.True(store.IsFallbackReady());
        Assert.Equal("2026.12.01.0000.0000", store.FallbackVersion);
        lock (requests)
        {
            Assert.Contains(requests, static u => u.Contains("cn-", StringComparison.Ordinal));
            Assert.DoesNotContain(requests, static u => u.Contains("userjoy-", StringComparison.Ordinal));
        }

        // Once both sources are loaded, repeated calls do nothing and issue no HTTP requests.
        int countAfterBootstrap;
        lock (requests)
            countAfterBootstrap = requests.Count;
        store.EnsureAutomaticUpdate("2026.11.05.0000.0000");
        store.EnsureAutomaticUpdate("2026.11.05.0000.0000");
        Assert.False(store.IsBusy);
        lock (requests)
            Assert.Equal(countAfterBootstrap, requests.Count);
    }

    private static async Task PollUntilIdleAsync(NativeRawDataStore store, string targetVersion)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (store.IsBusy && DateTime.UtcNow < deadline)
        {
            store.Poll(targetVersion);
            await Task.Delay(10);
        }

        store.Poll(targetVersion);
    }

    private void CreateValidSqPackZip(string zipPath, string version, string rootExlContent)
    {
        var staging = Path.Combine(_root, $"zip-seed-{Guid.NewGuid():N}");
        SeedInstalledSqPack(staging, version, rootExlContent);
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var verEntry = archive.CreateEntry("ffxivgame.ver");
            using (var writer = new StreamWriter(verEntry.Open(), new UTF8Encoding(false)))
                writer.Write(version);

            foreach (var name in new[] { "0a0000.win32.dat0", "0a0000.win32.index", "0a0000.win32.index2" })
            {
                var sourceFile = Path.Combine(staging, "sqpack", "ffxiv", name);
                archive.CreateEntryFromFile(sourceFile, $"sqpack/ffxiv/{name}");
            }
        }

        Directory.Delete(staging, recursive: true);
    }

    private static void CreateIxionZip(string zipPath, string? version, bool includeAllThree)
    {
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        if (version is not null)
        {
            var verEntry = archive.CreateEntry("ffxivgame.ver");
            using var writer = new StreamWriter(verEntry.Open(), new UTF8Encoding(false));
            writer.Write(version);
        }

        string[] files = includeAllThree
            ? ["sqpack/ffxiv/0a0000.win32.dat0", "sqpack/ffxiv/0a0000.win32.index", "sqpack/ffxiv/0a0000.win32.index2"]
            : ["sqpack/ffxiv/0a0000.win32.dat0", "sqpack/ffxiv/0a0000.win32.index"];

        foreach (var entryName in files)
        {
            var entry = archive.CreateEntry(entryName);
            using var s = entry.Open();
            s.Write([1, 2, 3, 4]);
        }

        var extra = archive.CreateEntry("unrelated.txt");
        using var es = extra.Open();
        es.Write([0x41]);
    }

    private static void SeedInstalledSqPack(string variantRoot, string version, string rootExlContent = "EXLT,2\nItem,0\n")
    {
        var ffxiv = Path.Combine(variantRoot, "sqpack", "ffxiv");
        Directory.CreateDirectory(ffxiv);
        File.WriteAllText(Path.Combine(variantRoot, "version.txt"), version);

        // Build minimal valid 0a0000 SqPack files containing exd/root.exl so Lumina.GameData opens them.
        var exl = Encoding.UTF8.GetBytes(rootExlContent);
        var dat = new MemoryStream();
        using (var bw = new BinaryWriter(dat, Encoding.UTF8, leaveOpen: true))
        {
            var hdr = new byte[2048];
            Encoding.ASCII.GetBytes("SqPack").CopyTo(hdr, 0);
            BitConverter.GetBytes(1024u).CopyTo(hdr, 12);
            BitConverter.GetBytes(1u).CopyTo(hdr, 16);
            BitConverter.GetBytes(4u).CopyTo(hdr, 20);
            bw.Write(hdr);

            var blockSize = 16 + exl.Length;
            bw.Write(128u);               // SqPackFileInfo.Size (aligned)
            bw.Write(2u);                 // StandardFileType
            bw.Write((uint)exl.Length);   // RawFileSize
            bw.Write(0u);
            bw.Write(0u);
            bw.Write(1u);                 // NumberOfBlocks
            bw.Write(0u);                 // Block[0].Offset
            bw.Write((ushort)blockSize);  // CompressedSize
            bw.Write((ushort)exl.Length); // UncompressedSize
            bw.Write(new byte[128 - 32]);
            bw.Write((uint)blockSize);    // DatBlockHeader.Size
            bw.Write(0u);
            bw.Write(32000u);             // UncompressedBlock
            bw.Write((uint)exl.Length);
            bw.Write(exl);
        }

        var hash = ((ulong)Lumina.Misc.Crc32.Get("exd") << 32) | Lumina.Misc.Crc32.Get("root.exl");
        var idx = new byte[2048 + 16];
        Encoding.ASCII.GetBytes("SqPack").CopyTo(idx, 0);
        BitConverter.GetBytes(1024u).CopyTo(idx, 12);
        BitConverter.GetBytes(1u).CopyTo(idx, 16);
        BitConverter.GetBytes(2u).CopyTo(idx, 20);
        BitConverter.GetBytes(1024u).CopyTo(idx, 1024);
        BitConverter.GetBytes(1u).CopyTo(idx, 1028);
        BitConverter.GetBytes(2048u).CopyTo(idx, 1032);
        BitConverter.GetBytes(16u).CopyTo(idx, 1036);
        BitConverter.GetBytes(1u).CopyTo(idx, 1024 + 80); // number_of_data_file = 1
        BitConverter.GetBytes(hash).CopyTo(idx, 2048);
        BitConverter.GetBytes(2048u / 8u).CopyTo(idx, 2056);

        var idx2 = new byte[2048];
        Encoding.ASCII.GetBytes("SqPack").CopyTo(idx2, 0);
        BitConverter.GetBytes(1024u).CopyTo(idx2, 12);
        BitConverter.GetBytes(1u).CopyTo(idx2, 16);
        BitConverter.GetBytes(2u).CopyTo(idx2, 20);
        BitConverter.GetBytes(1024u).CopyTo(idx2, 1024);
        BitConverter.GetBytes(1u).CopyTo(idx2, 1028);
        BitConverter.GetBytes(2048u).CopyTo(idx2, 1032);
        BitConverter.GetBytes(1u).CopyTo(idx2, 1024 + 80);

        File.WriteAllBytes(Path.Combine(ffxiv, "0a0000.win32.dat0"), dat.ToArray());
        File.WriteAllBytes(Path.Combine(ffxiv, "0a0000.win32.index"), idx);
        File.WriteAllBytes(Path.Combine(ffxiv, "0a0000.win32.index2"), idx2);
    }

    [Fact]
    public void Extract_RejectsDuplicateSqPackEntries()
    {
        Directory.CreateDirectory(_root);
        var zipPath = Path.Combine(_root, "dup.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var ver = zip.CreateEntry("ffxivgame.ver");
            using (var w = new StreamWriter(ver.Open()))
                w.Write("2026.12.01.0000.0000");

            foreach (var name in new[] { "sqpack/ffxiv/0a0000.win32.index", "sqpack/ffxiv/0a0000.win32.index", "sqpack/ffxiv/0a0000.win32.index2" })
            {
                var entry = zip.CreateEntry(name);
                using var s = entry.Open();
                s.Write([1, 2, 3]);
            }
        }

        var ex = Assert.Throws<InvalidDataException>(() => NativeRawDataStore.Extract(zipPath, Path.Combine(_root, "out-dup")));
        Assert.Contains("duplicate", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StartCheck_ManifestCancelDoesNotFallBackToReleasesApi()
    {
        var apiCalls = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("manifest.json", StringComparison.Ordinal))
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }

            if (url.Contains("api.github.com", StringComparison.Ordinal))
                Interlocked.Increment(ref apiCalls);

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var store = new NativeRawDataStore(
            new Configuration { Variant = ChineseVariant.Traditional },
            _root,
            new FakePluginLog(),
            handler,
            retryDelay: static (_, _) => Task.CompletedTask);

        store.StartCheck("2026.11.05.0000.0000");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        store.Cancel();
        await Task.Delay(50);

        Assert.Equal(0, Volatile.Read(ref apiCalls));
    }

    [Fact]
    public async Task StartCheck_RateLimit403_SurfacesActionableMessageWithoutRetrying()
    {
        var apiCalls = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("manifest.json", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

            Interlocked.Increment(ref apiCalls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
        });

        using var store = new NativeRawDataStore(
            new Configuration { Variant = ChineseVariant.Traditional },
            _root,
            new FakePluginLog(),
            handler,
            retryDelay: static (_, _) => Task.CompletedTask);

        store.StartCheck("2026.11.05.0000.0000");
        await PollUntilIdleAsync(store, "2026.11.05.0000.0000");

        Assert.Equal(1, apiCalls);
        Assert.NotNull(store.Error);
        Assert.Contains("rate limit", store.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("403", store.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartCheck_Transient503_RetriesAndSucceeds()
    {
        var attempts = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("manifest.json", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref attempts) == 1)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

                const string manifest = """
                    {
                      "tcVersion": "2026.12.01.0000.0000",
                      "tcUrl": "https://example.com/userjoy-2026.12.01.0000.0000.zip"
                    }
                    """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifest, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var store = new NativeRawDataStore(
            new Configuration { Variant = ChineseVariant.Traditional },
            _root,
            new FakePluginLog(),
            handler,
            retryDelay: static (_, _) => Task.CompletedTask);

        store.StartCheck("2026.11.05.0000.0000");
        await PollUntilIdleAsync(store, "2026.11.05.0000.0000");

        Assert.Equal(2, attempts);
        Assert.Null(store.Error);
        Assert.True(store.HasUpdate);
    }

    [Fact]
    public async Task StartDownload_TracksPrimaryAndFallbackProgressSeparately()
    {
        var zipPath = Path.Combine(_root, "both.zip");
        CreateValidSqPackZip(zipPath, "2026.12.01.0000.0000", "EXLT,2\nAddon,0\n");
        var zipBytes = File.ReadAllBytes(zipPath);

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("manifest.json", StringComparison.Ordinal))
            {
                const string manifest = """
                    {
                      "tcVersion": "2026.12.01.0000.0000",
                      "tcUrl": "https://example.com/userjoy-2026.12.01.0000.0000.zip",
                      "cnVersion": "2026.12.01.0000.0000",
                      "cnUrl": "https://example.com/sdo-2026.12.01.0000.0000.zip"
                    }
                    """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifest, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(zipBytes),
            });
        });

        using var store = new NativeRawDataStore(
            new Configuration { Variant = ChineseVariant.Traditional, UseFallbackVariant = true },
            _root,
            new FakePluginLog(),
            handler,
            retryDelay: static (_, _) => Task.CompletedTask);

        store.StartDownload("2026.12.01.0000.0000");
        await PollUntilIdleAsync(store, "2026.12.01.0000.0000");

        Assert.Equal(1f, store.PrimaryProgress);
        Assert.Equal(1f, store.FallbackProgress);
        Assert.True(store.IsReady);
        Assert.True(store.IsFallbackReady());
    }
}
