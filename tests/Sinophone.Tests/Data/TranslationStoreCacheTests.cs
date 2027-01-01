using System.Text;
using Sinophone.Data;

namespace Sinophone.Tests;

public class TranslationStoreCacheTests : IDisposable
{
    private readonly TempDirectory _temp = new("sinophone-cache-");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void TryLoadCache_ReturnsFalseWhenFileDoesNotExist()
    {
        var log = new FakePluginLog();
        var ok = TranslationStore.TryLoadCache(
            _temp.Combine("missing.bin"),
            "key-1",
            [],
            new PluginLog(log, new Configuration(), LogCategory.Data),
            static s => s,
            null,
            out var loaded);

        Assert.False(ok);
        Assert.Null(loaded);
    }

    [Fact]
    public void SaveAndTryLoadCache_RoundTripsAndLeavesNoTemporaryFiles()
    {
        var path = _temp.Combine(TranslationStore.CacheFileName);
        var fakeLog = new FakePluginLog();
        var log = new PluginLog(fakeLog, new Configuration(), LogCategory.Data);
        var store = ArtifactTestBuilder.BuildSingleLineStore(
            "DefaultTalk", 1, "Welcome, adventurer.", "歡迎，冒險者。");

        TranslationStore.SaveCache(path, "key-v1", store, log);

        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(_temp.Path, "*.tmp"));

        var loadedOk = TranslationStore.TryLoadCache(
            path,
            "key-v1",
            [],
            log,
            static s => s,
            null,
            out var reloaded);

        Assert.True(loadedOk);
        Assert.NotNull(reloaded);
        Assert.True(reloaded!.TryGetDialogue("Welcome, adventurer.", out var translated));
        Assert.Equal("歡迎，冒險者。", translated);
    }

    [Fact]
    public void TryLoadCache_RejectsBadMagicVersionMismatchAndKeyMismatch()
    {
        var fakeLog = new FakePluginLog();
        var log = new PluginLog(fakeLog, new Configuration(), LogCategory.Data);

        var badMagicPath = _temp.Combine("bad-magic.bin");
        File.WriteAllBytes(badMagicPath, "BADMAGIC\x0A\x00\x00\x00"u8.ToArray());
        Assert.False(TranslationStore.TryLoadCache(badMagicPath, "k", [], log, static s => s, null, out var s1));
        Assert.Null(s1);

        var badVersionPath = _temp.Combine("bad-version.bin");
        using (var bw = new BinaryWriter(File.Create(badVersionPath), Encoding.UTF8))
        {
            bw.Write("SNPHIDX1"u8);
            bw.Write(9999);
            bw.Write("k");
        }

        Assert.False(TranslationStore.TryLoadCache(badVersionPath, "k", [], log, static s => s, null, out var s2));
        Assert.Null(s2);

        var validPath = _temp.Combine("valid.bin");
        var store = ArtifactTestBuilder.BuildSingleLineStore("DefaultTalk", 1, "Hi", "你好");
        TranslationStore.SaveCache(validPath, "key-A", store, log);

        Assert.False(TranslationStore.TryLoadCache(validPath, "key-B", [], log, static s => s, null, out var s3));
        Assert.Null(s3);
    }

    [Fact]
    public void TryLoadCache_FailsCleanlyAndLogsWarningOnTruncatedOrCorruptPayload()
    {
        var path = _temp.Combine("truncated.bin");
        var fakeLog = new FakePluginLog();
        var log = new PluginLog(fakeLog, new Configuration(), LogCategory.Data);
        var store = ArtifactTestBuilder.BuildSingleLineStore("DefaultTalk", 1, "Hello there.", "你好呀。");
        TranslationStore.SaveCache(path, "k", store, log);

        // Truncate midway through the serialized index body.
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);

        var ok = TranslationStore.TryLoadCache(path, "k", [], log, static s => s, null, out var loaded);

        Assert.False(ok);
        Assert.Null(loaded);
        Assert.Contains(fakeLog.Entries, static e => e.Level == Serilog.Events.LogEventLevel.Warning);
    }

    [Fact]
    public void TryLoadCache_FailsCleanlyOnNegativeCollectionLength()
    {
        var path = _temp.Combine("negative-len.bin");
        var fakeLog = new FakePluginLog();
        var log = new PluginLog(fakeLog, new Configuration(), LogCategory.Data);

        using (var bw = new BinaryWriter(File.Create(path), Encoding.UTF8))
        {
            bw.Write("SNPHIDX1"u8);
            bw.Write(TranslationStore.CacheFormatVersion);
            bw.Write("k");
            bw.Write((int)ChineseVariant.Traditional);
            bw.Write(false);
            bw.Write(-42);
        }

        var ok = TranslationStore.TryLoadCache(path, "k", [], log, static s => s, null, out var loaded);

        Assert.False(ok);
        Assert.Null(loaded);
        Assert.Contains(fakeLog.Entries, static e => e.Level == Serilog.Events.LogEventLevel.Warning);
    }

    [Fact]
    public void IndexCacheFormat_RoundTripsStringsSetsAndNullableUshorts()
    {
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            IndexCacheFormat.WriteStrings(writer, new Dictionary<string, string>
            {
                ["alpha"] = "甲",
                ["beta"] = "乙",
            });
            IndexCacheFormat.WriteStringSet(writer, ["one", "two"]);
            IndexCacheFormat.WriteNullableUshort(writer, null);
            IndexCacheFormat.WriteNullableUshort(writer, 0x0223);
        }

        ms.Position = 0;
        using var reader = new BinaryReader(ms, Encoding.UTF8);

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var set = new HashSet<string>(StringComparer.Ordinal);
        IndexCacheFormat.ReadStrings(reader, map);
        IndexCacheFormat.ReadStringSet(reader, set);
        var missing = IndexCacheFormat.ReadNullableUshort(reader);
        var present = IndexCacheFormat.ReadNullableUshort(reader);

        Assert.Equal(2, map.Count);
        Assert.Equal("甲", map["alpha"]);
        Assert.Equal("乙", map["beta"]);
        Assert.Equal(["one", "two"], set.OrderBy(static s => s).ToArray());
        Assert.Null(missing);
        Assert.Equal((ushort)0x0223, present);
    }

    [Theory]
    [InlineData(int.MaxValue, (int)ChineseVariant.Traditional, false)]
    [InlineData(0, 999, false)]
    public void TryLoadCache_RejectsHugeCountAndInvalidVariantWithoutOom(int firstCount, int rawVariant, bool appendTrailing)
    {
        var path = _temp.Combine($"corrupt-{firstCount}-{rawVariant}-{appendTrailing}.bin");
        var fakeLog = new FakePluginLog();
        var log = new PluginLog(fakeLog, new Configuration(), LogCategory.Data);

        using (var bw = new BinaryWriter(File.Create(path), Encoding.UTF8))
        {
            bw.Write("SNPHIDX1"u8);
            bw.Write(TranslationStore.CacheFormatVersion);
            bw.Write("k");
            bw.Write(rawVariant);
            bw.Write(false);
            bw.Write(firstCount);
        }

        var ok = TranslationStore.TryLoadCache(path, "k", [], log, static s => s, null, out var loaded);

        Assert.False(ok);
        Assert.Null(loaded);
        Assert.Contains(fakeLog.Entries, static e => e.Level == Serilog.Events.LogEventLevel.Warning);
    }

    [Fact]
    public void TryLoadCache_RejectsTrailingBytesAfterEof()
    {
        var path = _temp.Combine("trailing.bin");
        var fakeLog = new FakePluginLog();
        var log = new PluginLog(fakeLog, new Configuration(), LogCategory.Data);
        var store = ArtifactTestBuilder.BuildSingleLineStore("DefaultTalk", 1, "Hi", "你好");
        TranslationStore.SaveCache(path, "k", store, log);

        using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write))
            stream.WriteByte(0x7F);

        var ok = TranslationStore.TryLoadCache(path, "k", [], log, static s => s, null, out var loaded);

        Assert.False(ok);
        Assert.Null(loaded);
        Assert.Contains(fakeLog.Entries, static e => e.Level == Serilog.Events.LogEventLevel.Warning);
    }

    [Fact]
    public void PruneStaleTemporaryFiles_DeletesOnlyOldTmpFiles()
    {
        var cachePath = _temp.Combine(TranslationStore.CacheFileName);
        var stalePath = cachePath + ".stale.tmp";
        var freshPath = cachePath + ".fresh.tmp";
        File.WriteAllBytes(stalePath, [1]);
        File.WriteAllBytes(freshPath, [2]);
        File.SetLastWriteTimeUtc(stalePath, DateTime.UtcNow - TimeSpan.FromMinutes(10));
        File.SetLastWriteTimeUtc(freshPath, DateTime.UtcNow);

        TranslationStore.PruneStaleTemporaryFiles(cachePath, TimeSpan.FromMinutes(5));

        Assert.False(File.Exists(stalePath));
        Assert.True(File.Exists(freshPath));
    }

    [Fact]
    public void ReadInternedString_ReturnsSameReferenceForRepeatedStrings()
    {
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("ENpcResident");
            writer.Write("ENpcResident");
            writer.Write("Item");
        }

        ms.Position = 0;
        using var reader = new BinaryReader(ms, Encoding.UTF8);
        var pool = new Dictionary<string, string>(StringComparer.Ordinal);

        var first = IndexCacheFormat.ReadInternedString(reader, pool);
        var second = IndexCacheFormat.ReadInternedString(reader, pool);
        var third = IndexCacheFormat.ReadInternedString(reader, pool);

        Assert.True(ReferenceEquals(first, second));
        Assert.Equal("Item", third);
    }
}
