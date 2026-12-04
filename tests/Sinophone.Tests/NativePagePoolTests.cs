using Sinophone.Native;

namespace Sinophone.Tests;

public sealed class NativePagePoolTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "sinophone-pool-tests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void EnvironmentDirectoryName_IsShortDeterministicAndUnique()
    {
        var first = NativePagePool.EnvironmentDirectoryName("7.5|CN|hash1|13");
        var second = NativePagePool.EnvironmentDirectoryName("7.5|CN|hash1|13");
        var different = NativePagePool.EnvironmentDirectoryName("7.5|TC|hash1|13");

        Assert.Equal(first, second);
        Assert.NotEqual(first, different);
        Assert.StartsWith("p_", first, StringComparison.Ordinal);
        Assert.Equal(18, first.Length);
    }

    [Fact]
    public void Index_RoundTripsAndInvalidatesOnFormatVersionChange()
    {
        var pool = new NativePagePool(Path.Combine(_root, "p_env"));
        Assert.True(pool.ChineseCache.Write("exd/DefaultTalk_0_en.exd", [1, 2, 3]));

        var index = new PoolIndex { FormatVersion = 13 };
        index.Sheets[NativePagePool.EntryKey(NativePagePool.BucketChinese, "DefaultTalk")] = new PoolSheetEntry
        {
            Pages = ["exd/DefaultTalk_0_en.exd"],
            Changed = true,
        };
        index.Skipped[NativePagePool.EntryKey(NativePagePool.BucketChinese, "Missing")] = "Missing: not in pack";

        Assert.True(pool.SaveIndex(index));

        var loaded = pool.LoadIndex(13);
        Assert.True(loaded.Sheets.ContainsKey("z:DefaultTalk"));
        Assert.True(loaded.Skipped.ContainsKey("z:Missing"));
        Assert.True(pool.HasAllPages(NativePagePool.BucketChinese, loaded.Sheets["z:DefaultTalk"].Pages));

        // Removing one prepared page invalidates HasAllPages without touching unrelated entries.
        Assert.True(pool.ChineseCache.Delete("exd/DefaultTalk_0_en.exd"));
        Assert.False(pool.HasAllPages(NativePagePool.BucketChinese, loaded.Sheets["z:DefaultTalk"].Pages));

        // Bumping the format version discards the stale index cleanly.
        var stale = pool.LoadIndex(14);
        Assert.Empty(stale.Sheets);
        Assert.Empty(stale.Skipped);
    }

    [Fact]
    public void Manifest_KeepsChineseAndBilingualBucketsSeparateAndResolvesRoutes()
    {
        var pool = new NativePagePool(Path.Combine(_root, "p_env"));
        Assert.True(pool.ChineseCache.Write("exd/Item_0_en.exd", [10, 20]));
        Assert.True(pool.BilingualCache.Write("exd/Item_0_en.exd", [30, 40]));

        var bilingualManifest = new ActivePageManifest
        {
            Key = "config-bi",
            FormatVersion = 13,
            Sheets = 1,
            Pages = 1,
            Components = ["Items"],
            Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["exd/Item_0_en.exd"] = NativePagePool.RelativePoolPath(NativePagePool.BucketBilingual, "exd/Item_0_en.exd"),
            },
        };
        Assert.True(pool.SaveManifest("config-bi", bilingualManifest));

        Assert.True(pool.TryLoadManifest("config-bi", 13, out var loaded, out var routes));
        Assert.Single(routes);
        Assert.Equal([30, 40], File.ReadAllBytes(routes["exd/Item_0_en.exd"]));

        // Both buckets retain their independent bytes on disk.
        Assert.True(pool.ChineseCache.TryRead("exd/Item_0_en.exd", out var zhBytes));
        Assert.Equal([10, 20], zhBytes);
    }

    [Fact]
    public void TryLoadManifest_RejectsMissingTargetFilesAndPathTraversal()
    {
        var pool = new NativePagePool(Path.Combine(_root, "p_env"));
        var manifest = new ActivePageManifest
        {
            Key = "bad-route",
            FormatVersion = 13,
            Sheets = 1,
            Pages = 1,
            Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["exd/Item_0_en.exd"] = "../outside.exd",
            },
        };

        Assert.True(pool.SaveManifest("bad-route", manifest));
        Assert.False(pool.TryLoadManifest("bad-route", 13, out _, out _));
    }

    [Fact]
    public void PruneOtherEnvironments_RemovesStaleDirectoriesAndKeepsActive()
    {
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(Path.Combine(_root, "p_active"));
        Directory.CreateDirectory(Path.Combine(_root, "p_stale"));
        Directory.CreateDirectory(Path.Combine(_root, "legacyfullhashdirectory"));

        NativePagePool.PruneOtherEnvironments(_root, "p_active");

        Assert.True(Directory.Exists(Path.Combine(_root, "p_active")));
        Assert.False(Directory.Exists(Path.Combine(_root, "p_stale")));
        Assert.False(Directory.Exists(Path.Combine(_root, "legacyfullhashdirectory")));
    }

    [Fact]
    public void TryLoadManifest_SkipsFileCheckOnlyWhenVerifyFilesIsFalse_StillRejectsTraversal()
    {
        var pool = new NativePagePool(Path.Combine(_root, "p_env"));
        var manifest = new ActivePageManifest
        {
            Key = "missing-file",
            FormatVersion = 13,
            Sheets = 1,
            Pages = 1,
            Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["exd/Item_0_en.exd"] = NativePagePool.RelativePoolPath(NativePagePool.BucketChinese, "exd/Item_0_en.exd"),
            },
        };
        Assert.True(pool.SaveManifest("missing-file", manifest));

        Assert.False(pool.TryLoadManifest("missing-file", 13, out _, out _, verifyFiles: true));
        Assert.True(pool.TryLoadManifest("missing-file", 13, out _, out var routes, verifyFiles: false));
        Assert.Single(routes);

        var traversal = new ActivePageManifest
        {
            Key = "bad",
            FormatVersion = 13,
            Sheets = 1,
            Pages = 1,
            Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["exd/Item_0_en.exd"] = "../outside.exd",
            },
        };
        Assert.True(pool.SaveManifest("bad", traversal));
        Assert.False(pool.TryLoadManifest("bad", 13, out _, out _, verifyFiles: false));
    }

    [Fact]
    public async Task MoveAsideAndDeleteAsync_HidesDirectoryImmediatelyAndDeletesInBackground()
    {
        var target = Path.Combine(_root, "p_clear");
        var pool = new NativePagePool(target);
        Assert.True(pool.ChineseCache.Write("exd/DefaultTalk_0_en.exd", [1, 2, 3]));

        Assert.True(NativePagePool.MoveAsideAndDeleteAsync(target));
        Assert.False(Directory.Exists(target));

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && Directory.Exists(_root) && Directory.EnumerateDirectories(_root).Any())
            await Task.Delay(25);

        Assert.Empty(Directory.EnumerateDirectories(_root));
    }
}
