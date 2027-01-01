using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class GameFileRedirectResolverTests
{
    [Fact]
    public void Resolve_NormalizesSlashesAndCaseAndSupportsClear()
    {
        var resolver = new GameFileRedirectResolver();
        Assert.Equal(0, resolver.Count);
        Assert.Null(resolver.Resolve("exd/DefaultTalk_0_en.exd"));
        Assert.Null(resolver.Resolve(string.Empty));

        resolver.Update(new Dictionary<string, string>
        {
            [@"EXD\DefaultTalk_0_en.exd"] = @"C:\pages\DefaultTalk_0_en.exd",
            ["exd/quest/000/Cls_00001_0_en.exd"] = @"C:\pages\Cls_00001_0_en.exd",
        });

        Assert.Equal(2, resolver.Count);
        Assert.Equal(@"C:\pages\DefaultTalk_0_en.exd", resolver.Resolve("exd/defaulttalk_0_en.exd"));
        Assert.Equal(@"C:\pages\Cls_00001_0_en.exd", resolver.Resolve(@"EXD\QUEST\000\CLS_00001_0_EN.EXD"));
        Assert.Null(resolver.Resolve("exd/Item_0_en.exd"));

        resolver.Clear();
        Assert.Equal(0, resolver.Count);
        Assert.Null(resolver.Resolve("exd/defaulttalk_0_en.exd"));
    }

    [Fact]
    public async Task Update_ReplacesPreviousRoutesAtomicallyUnderConcurrentReads()
    {
        var resolver = new GameFileRedirectResolver();
        var setA = new Dictionary<string, string> { ["exd/Item_0_en.exd"] = @"C:\envA\Item_0_en.exd" };
        var setB = new Dictionary<string, string> { ["exd/Addon_0_en.exd"] = @"C:\envB\Addon_0_en.exd" };
        resolver.Update(setA);

        var writer = Task.Factory.StartNew(
            () =>
            {
                for (var i = 0; i < 500; i++)
                {
                    if (i % 5 == 0)
                        resolver.Clear();
                    else if (i % 2 == 0)
                        resolver.Update(setA);
                    else
                        resolver.Update(setB);
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        var reader = Task.Factory.StartNew(
            () =>
            {
                while (!writer.IsCompleted)
                {
                    var item = resolver.Resolve("exd/item_0_en.exd");
                    if (item is not null)
                        Assert.Equal(@"C:\envA\Item_0_en.exd", item);

                    var addon = resolver.Resolve("exd/addon_0_en.exd");
                    if (addon is not null)
                        Assert.Equal(@"C:\envB\Addon_0_en.exd", addon);

                    Thread.Yield();
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        await Task.WhenAll(writer, reader);
    }

    [Fact]
    public void Snapshot_IsIsolatedFromSubsequentUpdatesAndClear()
    {
        var resolver = new GameFileRedirectResolver();
        resolver.Update(new Dictionary<string, string>
        {
            [@"EXD\Item_0_en.exd"] = @"C:\pages\item_v1.exd",
        });

        var firstSnapshot = resolver.Snapshot();
        Assert.Single(firstSnapshot);
        Assert.Equal(@"C:\pages\item_v1.exd", firstSnapshot["exd/item_0_en.exd"]);

        resolver.Update(new Dictionary<string, string>
        {
            ["exd/Item_0_en.exd"] = @"C:\pages\item_v2.exd",
            ["exd/Addon_0_en.exd"] = @"C:\pages\addon_v2.exd",
        });

        Assert.Single(firstSnapshot);
        Assert.Equal(@"C:\pages\item_v1.exd", firstSnapshot["exd/item_0_en.exd"]);
        Assert.Equal(2, resolver.Snapshot().Count);

        resolver.Clear();
        Assert.Single(firstSnapshot);
        Assert.Empty(resolver.Snapshot());
    }

    [Fact]
    public void Update_IgnoresMixedSeparatorsAndResolveHandlesNullEmptyAndLeadingBackslash()
    {
        var resolver = new GameFileRedirectResolver();
        resolver.Update(new Dictionary<string, string>
        {
            [@"exd\quest/000\Cls_00001_0_en.exd"] = @"C:\pages\cls.exd",
        });

        Assert.Null(resolver.Resolve(string.Empty));
        Assert.Null(resolver.Resolve("   "));
        Assert.Equal(@"C:\pages\cls.exd", resolver.Resolve("EXD/QUEST/000/CLS_00001_0_EN.EXD"));
        Assert.Equal(@"C:\pages\cls.exd", resolver.Resolve(@"exd\quest\000\cls_00001_0_en.exd"));
    }

    [Fact]
    public async Task ConcurrentMultipleReadersAndWriters_NeverObserveCorruptState()
    {
        var resolver = new GameFileRedirectResolver();
        var routeSets = Enumerable.Range(0, 6)
            .Select(i => new Dictionary<string, string>
            {
                [$"exd/Sheet{i}_0_en.exd"] = $@"C:\set{i}\sheet.exd",
                ["exd/Common_0_en.exd"] = $@"C:\set{i}\common.exd",
            })
            .ToArray();

        using var cts = new CancellationTokenSource();
        var writers = Enumerable.Range(0, 2).Select(w => Task.Run(() =>
        {
            for (var i = 0; i < 400; i++)
            {
                if (i % 7 == 0)
                    resolver.Clear();
                else
                    resolver.Update(routeSets[(i + w) % routeSets.Length]);
            }
        })).ToArray();

        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                var snap = resolver.Snapshot();
                if (snap.Count > 0)
                    Assert.Equal(2, snap.Count);

                var resolved = resolver.Resolve(@"EXD\COMMON_0_EN.EXD");
                if (resolved is not null)
                    Assert.EndsWith(@"\common.exd", resolved, StringComparison.Ordinal);
            }
        })).ToArray();

        await Task.WhenAll(writers);
        cts.Cancel();
        await Task.WhenAll(readers);
    }

    [Theory]
    [InlineData("exd/Item_0_en.exd", true)]
    [InlineData("EXD/ADDON_0_EN.EXD", true)]
    [InlineData("common/font/font1.tex", false)]
    [InlineData("foo.tex\0bar.exd", false)]
    [InlineData("exd/a.exd\0ignored.tex", true)]
    [InlineData("", false)]
    public unsafe void LooksLikeExd_SlicesAtFirstNullTerminator(string rawBytes, bool expected)
    {
        FFXIVClientStructs.FFXIV.Client.System.Resource.Handle.ResourceHandle handle = default;
        var utf8 = System.Text.Encoding.UTF8.GetBytes(rawBytes);
        nint heap = 0;
        try
        {
            handle.FileName.Length = (ulong)utf8.Length;
            if (utf8.Length < 16)
            {
                handle.FileName.Capacity = 15;
                for (var i = 0; i < utf8.Length; i++)
                    handle.FileName.Buffer[i] = utf8[i];
                handle.FileName.Buffer[utf8.Length] = 0;
            }
            else
            {
                heap = System.Runtime.InteropServices.Marshal.AllocHGlobal(utf8.Length + 1);
                System.Runtime.InteropServices.Marshal.Copy(utf8, 0, heap, utf8.Length);
                System.Runtime.InteropServices.Marshal.WriteByte(heap, utf8.Length, 0);
                handle.FileName.BufferPtr = (byte*)heap;
                handle.FileName.Capacity = (ulong)utf8.Length;
            }

            Assert.Equal(expected, GameFileRedirectHook.LooksLikeExd(&handle));
        }
        finally
        {
            if (heap != 0)
                System.Runtime.InteropServices.Marshal.FreeHGlobal(heap);
        }
    }

    [Fact]
    public void TryRecordBounded_DeduplicatesAndCapsAtMaxEntries()
    {
        Assert.Equal(2048, GameFileRedirectHook.MaxLoggedMisses);

        var map = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        Assert.True(GameFileRedirectHook.TryRecordBounded(map, "exd/Item_0_en.exd", 3));
        Assert.False(GameFileRedirectHook.TryRecordBounded(map, "EXD/ITEM_0_EN.EXD", 3));
        Assert.True(GameFileRedirectHook.TryRecordBounded(map, "exd/Action_0_en.exd", 3));
        Assert.True(GameFileRedirectHook.TryRecordBounded(map, "exd/Status_0_en.exd", 3));
        Assert.False(GameFileRedirectHook.TryRecordBounded(map, "exd/Quest_0_en.exd", 3));
        Assert.Equal(3, map.Count);
    }
}
