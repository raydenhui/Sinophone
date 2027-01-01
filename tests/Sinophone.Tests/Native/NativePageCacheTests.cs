using Sinophone.Native;

namespace Sinophone.Tests;

public class NativePageCacheTests : IDisposable
{
    private readonly TempDirectory _temp = new("sinophone-cache-");
    private string _root => _temp.Path;

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void WriteAndReadAPage()
    {
        var cache = new NativePageCache(_root);

        Assert.True(cache.Write("exd/DefaultTalk_0_en.exd", [1, 2, 3]));
        Assert.True(cache.TryRead("exd/DefaultTalk_0_en.exd", out var data));
        Assert.Equal([1, 2, 3], data);
        Assert.True(cache.TryGetPath("exd/DefaultTalk_0_en.exd", out var path));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void RejectsTraversalEmptyAndDotPathsAndNormalizesSlashes()
    {
        var cache = new NativePageCache(_root);

        Assert.False(cache.Write("../outside.exd", [1]));
        Assert.False(cache.TryRead("..\\outside.exd", out _));
        Assert.False(cache.Write("", [1]));
        Assert.False(cache.Write("   ", [1]));
        Assert.False(cache.Write("exd/./DefaultTalk_0_en.exd", [1]));
        Assert.False(cache.Delete("../outside.exd"));

        Assert.True(cache.Write(@"\exd\DefaultTalk_0_en.exd", [4, 5]));
        Assert.True(cache.TryRead("/exd/DefaultTalk_0_en.exd", out var data));
        Assert.Equal([4, 5], data);

        Assert.True(cache.Delete("exd/DefaultTalk_0_en.exd"));
        Assert.False(cache.TryRead("exd/DefaultTalk_0_en.exd", out _));
        // Deleting a non-existent valid path is idempotent and succeeds.
        Assert.True(cache.Delete("exd/DefaultTalk_0_en.exd"));
    }

    [Fact]
    public void ClearRemovesPreparedPages()
    {
        var cache = new NativePageCache(_root);
        cache.Write("exd/Sheet_0_en.exd", [1]);
        Assert.Equal(1, cache.CountFiles());

        Assert.True(cache.Clear());
        Assert.Equal(0, cache.CountFiles());
    }

    [Fact]
    public void CacheKeyChangesWithEveryInput()
    {
        var baseline = NativePageCacheKey.Build("7.5", "CN", "hash", 1, ["DefaultTalk"]);

        Assert.NotEqual(baseline, NativePageCacheKey.Build("7.6", "CN", "hash", 1, ["DefaultTalk"]));
        Assert.NotEqual(baseline, NativePageCacheKey.Build("7.5", "TC", "hash", 1, ["DefaultTalk"]));
        Assert.NotEqual(baseline, NativePageCacheKey.Build("7.5", "CN", "other", 1, ["DefaultTalk"]));
        Assert.NotEqual(baseline, NativePageCacheKey.Build("7.5", "CN", "hash", 2, ["DefaultTalk"]));
        Assert.NotEqual(baseline, NativePageCacheKey.Build("7.5", "CN", "hash", 1, ["Item"]));
    }

    [Fact]
    public void CacheKeyDoesNotJoinTwoParts()
    {
        Assert.NotEqual(
            NativePageCacheKey.Build("a|bc", "CN", "hash", 1, []),
            NativePageCacheKey.Build("ab|c", "CN", "hash", 1, []));
    }

    [Fact]
    public void WriteAtomic_DeletesTempFileWhenMoveFails_AndCountFilesIgnoresTmp()
    {
        var cache = new NativePageCache(_root);
        var blockingDir = Path.Combine(_root, "exd", "Blocked");
        Directory.CreateDirectory(blockingDir);

        Assert.False(NativePageCache.WriteAtomicBytes(blockingDir, [1, 2, 3]));
        Assert.False(NativePageCache.WriteAtomicText(blockingDir, "hello"));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_root, "exd"), "*.tmp", SearchOption.AllDirectories));

        Assert.True(cache.Write("exd/Real_0_en.exd", [1]));
        File.WriteAllBytes(Path.Combine(_root, "exd", "Real_0_en.exd.stale.tmp"), [9]);
        Assert.Equal(1, cache.CountFiles());
    }
}
