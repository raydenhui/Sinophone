using Sinophone.Native;

namespace Sinophone.Tests;

public sealed class NativePagePoolTests : IDisposable
{
    private readonly TempDirectory _temp = new("sinophone-pool-");
    private string _root => _temp.Path;

    public void Dispose() => _temp.Dispose();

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
    public void TryLoadManifest_SkipsFileCheckOnlyWhenVerifyFilesIsFalse_AndRejectsInvalidOrCorruptManifests()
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

        // Wrong format version, wrong key, or empty routes are rejected.
        Assert.False(pool.TryLoadManifest("missing-file", 14, out _, out _, verifyFiles: false));
        Assert.True(pool.SaveManifest("wrong-key", new ActivePageManifest
        {
            Key = "other-key",
            FormatVersion = 13,
            Routes = new() { ["exd/Item_0_en.exd"] = "z/exd/Item_0_en.exd" },
        }));
        Assert.False(pool.TryLoadManifest("wrong-key", 13, out _, out _, verifyFiles: false));

        Assert.True(pool.SaveManifest("empty-routes", new ActivePageManifest
        {
            Key = "empty-routes",
            FormatVersion = 13,
            Routes = [],
        }));
        Assert.False(pool.TryLoadManifest("empty-routes", 13, out _, out _, verifyFiles: false));

        // Path traversal is rejected regardless of verifyFiles.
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
        Assert.False(pool.TryLoadManifest("bad", 13, out _, out _, verifyFiles: true));
        Assert.False(pool.TryLoadManifest("bad", 13, out _, out _, verifyFiles: false));

        // Corrupt JSON in pool index and config manifest fails open cleanly.
        File.WriteAllText(Path.Combine(pool.Root, "pool.json"), "{not-valid-json");
        var corruptIndex = pool.LoadIndex(13);
        Assert.Equal(13, corruptIndex.FormatVersion);
        Assert.Empty(corruptIndex.Sheets);

        File.WriteAllText(Path.Combine(pool.Root, "configs", NativePagePool.ConfigFileName("corrupt")), "{broken");
        Assert.False(pool.TryLoadManifest("corrupt", 13, out _, out _, verifyFiles: false));
    }

    [Fact]
    public void HasAllPages_CacheFor_AndBucketFor_HandleEdgeCases()
    {
        var pool = new NativePagePool(Path.Combine(_root, "p_edge"));

        Assert.False(pool.HasAllPages(NativePagePool.BucketChinese, []));
        Assert.Same(pool.ChineseCache, pool.CacheFor(string.Empty));
        Assert.Same(pool.ChineseCache, pool.CacheFor(NativePagePool.BucketChinese));
        Assert.Same(pool.BilingualCache, pool.CacheFor(NativePagePool.BucketBilingual));
        Assert.Throws<ArgumentException>(() => pool.CacheFor("../evil"));
        Assert.Throws<ArgumentException>(() => pool.CacheFor("a/b"));
        Assert.Throws<ArgumentException>(() => pool.CacheFor("UPPER"));
        Assert.Throws<ArgumentException>(() => pool.CacheFor("bad name"));
        Assert.Throws<ArgumentException>(() => pool.CacheFor(new string('a', 33)));

        // BucketFor filters negative and >= totalStringColumns slots and handles totalStringColumns > 64.
        Assert.Equal(
            "m_z_r3f_s5",
            NativePagePool.BucketFor(
                NativePageTextMode.Chinese,
                ScriptRowFilter.All,
                new HashSet<int>([-1, 0, 2, 10]),
                totalStringColumns: 4));

        var wideBucket = NativePagePool.BucketFor(
            NativePageTextMode.Chinese,
            ScriptRowFilter.All,
            new HashSet<int>([0, 65]),
            totalStringColumns: 70);
        Assert.True(NativePagePool.IsValidBucketName(wideBucket));
        Assert.Contains("_sh", wideBucket, StringComparison.Ordinal);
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

    [Fact]
    public void BucketFor_ReusesStandardBucketsAndBuildsValidCompositeBuckets()
    {
        // Chinese + All + all slots (null or full slot set) -> "z"
        Assert.Equal("z", NativePagePool.BucketFor(NativePageTextMode.Chinese, ScriptRowFilter.All, null, 4));
        Assert.Equal("z", NativePagePool.BucketFor(NativePageTextMode.Chinese, ScriptRowFilter.All, new HashSet<int>([0, 1, 2, 3]), 4));

        // Bilingual + All + all slots + default or full bilingual slots -> "b"
        Assert.Equal("b", NativePagePool.BucketFor(NativePageTextMode.Bilingual, ScriptRowFilter.All, null, 4));
        Assert.Equal(
            "b",
            NativePagePool.BucketFor(
                NativePageTextMode.Bilingual,
                ScriptRowFilter.All,
                new HashSet<int>([0, 1, 2, 3]),
                4,
                new HashSet<int>([0, 1, 2, 3])));

        // Chinese + partial row filter + all slots -> "f_<hex>"
        Assert.Equal(
            "f_1",
            NativePagePool.BucketFor(NativePageTextMode.Chinese, ScriptRowFilter.Dialogue, null, 2));
        Assert.Equal(
            "f_22",
            NativePagePool.BucketFor(NativePageTextMode.Chinese, ScriptRowFilter.Quest | ScriptRowFilter.Ui, null, 2));

        // Chinese + slot subset -> "m_z_r<hex>_s<mask>"
        Assert.Equal(
            "m_z_r3f_s5",
            NativePagePool.BucketFor(NativePageTextMode.Chinese, ScriptRowFilter.All, new HashSet<int>([0, 2]), 4));
        Assert.Equal(
            "m_z_r1_s2",
            NativePagePool.BucketFor(NativePageTextMode.Chinese, ScriptRowFilter.Dialogue, new HashSet<int>([1]), 4));

        // Bilingual + partial row filter -> "m_b_r<hex>_sall"
        Assert.Equal(
            "m_b_r4_sall",
            NativePagePool.BucketFor(NativePageTextMode.Bilingual, ScriptRowFilter.Selection, null, 4));

        // Bilingual + slot subset + custom bilingual slots -> "m_b_r<hex>_s<mask>_b<biMask>"
        Assert.Equal(
            "m_b_r3f_s5_b1",
            NativePagePool.BucketFor(
                NativePageTextMode.Bilingual,
                ScriptRowFilter.All,
                new HashSet<int>([0, 2]),
                4,
                new HashSet<int>([0])));

        // Empty allowed/bilingual slot sets encode as 0.
        Assert.Equal(
            "m_z_r3f_s0",
            NativePagePool.BucketFor(NativePageTextMode.Chinese, ScriptRowFilter.All, new HashSet<int>(), 4));
        Assert.Equal(
            "m_b_r3f_s5_b0",
            NativePagePool.BucketFor(
                NativePageTextMode.Bilingual,
                ScriptRowFilter.All,
                new HashSet<int>([0, 2]),
                4,
                new HashSet<int>()));
    }

    [Fact]
    public void BucketFor_IsCollisionFreeAndAlwaysProducesValidShortBucketNames()
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        NativePageTextMode[] modes = [NativePageTextMode.Chinese, NativePageTextMode.Bilingual];
        ScriptRowFilter[] filters =
        [
            ScriptRowFilter.All,
            ScriptRowFilter.Dialogue,
            ScriptRowFilter.Selection,
            ScriptRowFilter.BattleTalk,
            ScriptRowFilter.ChatBubbles,
            ScriptRowFilter.Quest | ScriptRowFilter.Ui,
        ];
        IReadOnlySet<int>?[] slotSets =
        [
            null,
            new HashSet<int>(),
            new HashSet<int>([0]),
            new HashSet<int>([1]),
            new HashSet<int>([0, 2]),
            new HashSet<int>([0, 70]),
            new HashSet<int>([0, 71]),
        ];

        foreach (var mode in modes)
        {
            foreach (var filter in filters)
            {
                foreach (var allowed in slotSets)
                {
                    IReadOnlySet<int>?[] biOptions = mode == NativePageTextMode.Bilingual
                        ? [null, new HashSet<int>(), new HashSet<int>([0]), new HashSet<int>([0, 70])]
                        : [null];

                    foreach (var bi in biOptions)
                    {
                        var bucket = NativePagePool.BucketFor(mode, filter, allowed, totalStringColumns: 0, bi);
                        Assert.True(NativePagePool.IsValidBucketName(bucket), $"Invalid bucket '{bucket}'");
                        Assert.InRange(bucket.Length, 1, 32);

                        var desc = $"{mode}|{(int)filter}|{FormatSet(allowed)}|{FormatSet(bi)}";
                        if (seen.TryGetValue(bucket, out var prev))
                            Assert.Fail($"Bucket collision '{bucket}' between [{prev}] and [{desc}]");
                        seen[bucket] = desc;
                    }
                }
            }
        }

        // Long composite key (> 32 chars) hashes cleanly to m_b_h<20hex> (25 chars).
        var hashed = NativePagePool.BucketFor(
            NativePageTextMode.Bilingual,
            ScriptRowFilter.Dialogue | ScriptRowFilter.Ui,
            new HashSet<int>([0, 70]),
            totalStringColumns: 0,
            new HashSet<int>([0, 70]));
        Assert.StartsWith("m_b_h", hashed, StringComparison.Ordinal);
        Assert.Equal(25, hashed.Length);
        Assert.True(NativePagePool.IsValidBucketName(hashed));

        static string FormatSet(IReadOnlySet<int>? set)
            => set is null ? "null" : string.Join(",", set.OrderBy(static x => x));
    }

    [Fact]
    public void PruneOtherEnvironments_PreservesActiveAndProtectedStartupDirectories()
    {
        var active = Path.Combine(_root, "p_active");
        var startup = Path.Combine(_root, "p_startup");
        var stale = Path.Combine(_root, "p_stale");
        Directory.CreateDirectory(active);
        Directory.CreateDirectory(startup);
        Directory.CreateDirectory(stale);

        NativePagePool.PruneOtherEnvironments(_root, "p_active", "p_startup");

        Assert.True(Directory.Exists(active));
        Assert.True(Directory.Exists(startup));
        Assert.False(Directory.Exists(stale));
    }

    [Fact]
    public void InvalidatePoolMetadata_RemovesConfigsAndIndexWhileKeepingBucketPages()
    {
        var envDir = Path.Combine(_root, "p_startup");
        var pool = new NativePagePool(envDir);
        Assert.True(pool.ChineseCache.Write("exd/DefaultTalk_0_en.exd", [1, 2, 3]));
        Assert.True(pool.BilingualCache.Write("exd/Addon_0_en.exd", [4, 5, 6]));

        var index = new PoolIndex { FormatVersion = 1 };
        index.Sheets[NativePagePool.EntryKey(NativePagePool.BucketChinese, "DefaultTalk")] = new PoolSheetEntry
        {
            Pages = ["exd/DefaultTalk_0_en.exd"],
            Changed = true,
        };
        pool.SaveIndex(index);

        var manifest = new ActivePageManifest
        {
            Key = "k1",
            FormatVersion = 1,
            Sheets = 1,
            Pages = 1,
            Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["exd/DefaultTalk_0_en.exd"] = Path.Combine(pool.ChineseCache.Root, "exd", "DefaultTalk_0_en.exd"),
            },
        };
        pool.SaveManifest("k1", manifest);

        NativePagePool.InvalidatePoolMetadata(envDir);

        Assert.True(File.Exists(Path.Combine(pool.ChineseCache.Root, "exd", "DefaultTalk_0_en.exd")));
        Assert.True(File.Exists(Path.Combine(pool.BilingualCache.Root, "exd", "Addon_0_en.exd")));
        Assert.False(pool.TryLoadManifest("k1", 1, out _, out _, verifyFiles: false));
        Assert.Empty(pool.LoadIndex(1).Sheets);
    }

    [Fact]
    public void TryLoadManifest_NormalizesManifestRoutesToOrdinalIgnoreCase()
    {
        var envDir = Path.Combine(_root, "env-ci");
        var pool = new NativePagePool(envDir);
        var rel = NativePagePool.RelativePoolPath(NativePagePool.BucketChinese, "exd/Item_0_en.exd");
        Assert.True(pool.ChineseCache.Write("exd/Item_0_en.exd", [1, 2]));

        var manifest = new ActivePageManifest
        {
            Key = "k-ci",
            FormatVersion = 1,
            Sheets = 1,
            Pages = 1,
            Routes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["exd/Item_0_en.exd"] = rel,
            },
        };
        Assert.True(pool.SaveManifest("k-ci", manifest));

        Assert.True(pool.TryLoadManifest("k-ci", 1, out var loaded, out var resolved, verifyFiles: true));
        Assert.True(loaded.Routes.ContainsKey("EXD/ITEM_0_EN.EXD"));
        Assert.True(resolved.ContainsKey("EXD/ITEM_0_EN.EXD"));
    }
}
