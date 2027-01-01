using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativeRawPageSourceTests
{
    [Fact]
    public void CompatibleAcceptsTheSameRowAndStringColumns()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 0)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 0)], 5));

        Assert.True(NativeRawPageSource.Compatible(target, source));
    }

    [Fact]
    public void CompatibleRejectsADifferentFixedRow()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 0)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(16, [0, 4], [(100, 0)], 5));

        Assert.False(NativeRawPageSource.Compatible(target, source));
    }

    [Fact]
    public void CompatibleRejectsADifferentStringOffset()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(100, 0)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 8], [(100, 0)], 5));

        Assert.False(NativeRawPageSource.Compatible(target, source));
    }

    [Fact]
    public void CompatibleLayoutAcceptsAnExtraSourcePage()
    {
        // One client can carry a page the other does not. Every page the game asks for still has
        // to exist with the same row count, because the game sizes its row resolver from its EXH.
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 100), (100, 100)], 1));
        var source = ExhSchema.Parse(
            NativeTestData.BuildExh(12, [0, 4], [(0, 100), (100, 100), (200, 100)], 5));

        Assert.False(NativeRawPageSource.Compatible(target, source));
        Assert.True(NativeRawPageSource.CompatibleLayout(target, source));
    }

    [Fact]
    public void CompatibleLayoutRejectsAnotherRowCountForTheSamePage()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 100)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 50)], 5));

        Assert.False(NativeRawPageSource.CompatibleLayout(target, source));
    }

    [Fact]
    public void CompatibleLayoutStillRejectsADifferentRow()
    {
        var target = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 100)], 1));
        var source = ExhSchema.Parse(NativeTestData.BuildExh(20, [0, 4], [(0, 100)], 5));

        Assert.False(NativeRawPageSource.CompatibleLayout(target, source));
    }

    [Fact]
    public void CarriesExpectedRowsAcceptsDenseAndSparsePagesWithinWindow()
    {
        var dense = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(12, [0, 4], "a", "b"), 0),
            (101u, NativeTestData.BuildPayload(12, [0, 4], "c", "d"), 0),
        ]);

        var sparse = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(12, [0, 4], "a", "b"), 0),
            (500u, NativeTestData.BuildPayload(12, [0, 4], "c", "d"), 0),
        ]);

        Assert.True(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(100, 2)));
        Assert.True(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(100, 3)));
        Assert.True(NativeRawPageSource.CarriesExpectedRows(sparse, new ExhPage(0, 1000)));
        // Reject pages whose keys fall outside the EXH window or exceed RowCount.
        Assert.False(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(100, 1)));
        Assert.False(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(101, 2)));
        Assert.False(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(99, 2)));
        Assert.False(NativeRawPageSource.CarriesExpectedRows(dense, new ExhPage(100, 0)));
    }

    [Fact]
    public void InstanceMethods_ReadRootExlSchemasLocalizedAndAgnosticPagesStringsAndHandleDispose()
    {
        // Mixed EXH: col 0 = string@0, col 1 = uint8@8, col 2 = string@4, col 3 = uint32@12.
        var mixedExh = NativeTestData.BuildExhWithColumns(
            fixedSize: 16,
            columns: [(0, 0), (3, 8), (0, 4), (6, 12)],
            pages: [(0, 2), (100, 1)],
            languages: [1]);
        var page0 = NativeTestData.BuildExd(
        [
            (0u, 1, NativeTestData.BuildPayload(16, [0, 4], "名稱", ""), 0),
            (1u, 1, NativeTestData.BuildPayload(16, [0, 4], "", "說明"), 0),
            (2u, 2, new byte[16], 0), // SubRowCount != 1 must be skipped
        ]);
        var corruptPage100 = new byte[] { 0x00, 0x01, 0x02 };

        var agnosticExh = NativeTestData.BuildExh(8, [0], [(0, 1)], 0);
        var agnosticPage = NativeTestData.BuildExd([(0u, NativeTestData.BuildPayload(8, [0], "無語言頁"), 0)]);

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/root.exl"] = System.Text.Encoding.UTF8.GetBytes("EXLT,2\r\nMixedSheet,1\nAgnosticSheet,-1\n\n"),
            ["exd/MixedSheet.exh"] = mixedExh,
            ["exd/MixedSheet_0_tc.exd"] = page0,
            ["exd/MixedSheet_100_tc.exd"] = corruptPage100,
            ["exd/AgnosticSheet.exh"] = agnosticExh,
            ["exd/AgnosticSheet_0.exd"] = agnosticPage,
            ["exd/CorruptExh.exh"] = [1, 2, 3],
        };

        var source = new NativeRawPageSource(path => files.GetValueOrDefault(path), "tc");

        // ListSheets parses root.exl, skips EXLT header, strips ",id", and caches the list.
        var sheets = source.ListSheets();
        Assert.Equal(["MixedSheet", "AgnosticSheet"], sheets);
        Assert.Same(sheets, source.ListSheets());

        // TryGetSchema parses valid EXH and rejects missing/corrupt EXH.
        Assert.True(source.TryGetSchema("MixedSheet", out var schema));
        Assert.Equal(2, schema.StringColumns.Length);
        Assert.False(source.TryGetSchema("MissingSheet", out _));
        Assert.False(source.TryGetSchema("CorruptExh", out _));

        // TryRead reads localized _{suffix}.exd and falls back to language-agnostic .exd.
        Assert.True(source.TryRead("MixedSheet", 0, out var readMixed));
        Assert.Equal(page0, readMixed);
        Assert.True(source.TryRead("AgnosticSheet", 0, out var readAgnostic));
        Assert.Equal(agnosticPage, readAgnostic);
        Assert.False(source.TryRead("MixedSheet", 999, out _));

        // ReadSheetStrings skips SubRowCount != 1 and gracefully skips corrupt page 100.
        var strings = source.ReadSheetStrings("MixedSheet");
        Assert.NotNull(strings);
        Assert.Equal(2, strings!.Count);
        Assert.Equal("名稱", System.Text.Encoding.UTF8.GetString(strings[0][0]));
        Assert.Empty(strings[0][1]);
        Assert.Empty(strings[1][0]);
        Assert.Equal("說明", System.Text.Encoding.UTF8.GetString(strings[1][1]));

        // ReadSheetStringsByColumnIndex preserves EXH column indices (0 and 2, skipping fixed col 1) and omits empty cells.
        var byCol = source.ReadSheetStringsByColumnIndex("MixedSheet");
        Assert.NotNull(byCol);
        Assert.Single(byCol![0]);
        Assert.Equal("名稱", System.Text.Encoding.UTF8.GetString(byCol[0][0]));
        Assert.Single(byCol[1]);
        Assert.Equal("說明", System.Text.Encoding.UTF8.GetString(byCol[1][2]));

        // After Dispose, all instance reads fail closed.
        source.Dispose();
        Assert.Empty(source.ListSheets());
        Assert.False(source.TryGetSchema("MixedSheet", out _));
        Assert.False(source.TryRead("MixedSheet", 0, out _));
        Assert.Null(source.ReadSheetStrings("MixedSheet"));
        Assert.Null(source.ReadSheetStringsByColumnIndex("MixedSheet"));
    }

    [Fact]
    public void ReadSheetStringsByColumnIndex_ReturnsEmptyDictionaryForReadableAllEmptySheet()
    {
        var exh = NativeTestData.BuildExh(4, [0], [(0, 2)], 0);
        var page0 = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(4, [0], ""), 0),
            (1u, NativeTestData.BuildPayload(4, [0], ""), 0),
        ]);

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/CutsceneName.exh"] = exh,
            ["exd/CutsceneName_0.exd"] = page0,
        };

        using var source = new NativeRawPageSource(path => files.GetValueOrDefault(path), "cht");

        var byCol = source.ReadSheetStringsByColumnIndex("CutsceneName");
        Assert.NotNull(byCol);
        Assert.Empty(byCol);

        Assert.Null(source.ReadSheetStringsByColumnIndex("MissingSheet"));

        source.Dispose();
        Assert.Null(source.ReadSheetStringsByColumnIndex("CutsceneName"));
    }

    [Fact]
    public async Task Dispose_WaitsForInFlightReaderBeforeCompletingAndSubsequentReadsFailClosed()
    {
        var page0 = NativeTestData.BuildExd([(0u, NativeTestData.BuildPayload(8, [0], "測試"), 0)]);
        using var enteredRead = new ManualResetEventSlim(false);
        using var allowReadToFinish = new ManualResetEventSlim(false);
        var readCallsAfterDispose = 0;
        var disposeCompleted = 0;

        var source = new NativeRawPageSource(
            path =>
            {
                if (Volatile.Read(ref disposeCompleted) != 0)
                    Interlocked.Increment(ref readCallsAfterDispose);

                enteredRead.Set();
                allowReadToFinish.Wait(TimeSpan.FromSeconds(5));
                return string.Equals(path, "exd/Quest_0_tc.exd", StringComparison.OrdinalIgnoreCase)
                    ? page0
                    : null;
            },
            "tc");

        byte[]? readBytes = null;
        var readTask = Task.Factory.StartNew(
            () => source.TryRead("Quest", 0, out readBytes),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        Assert.True(enteredRead.Wait(TimeSpan.FromSeconds(5)));

        var disposeTask = Task.Factory.StartNew(
            () =>
            {
                source.Dispose();
                Volatile.Write(ref disposeCompleted, 1);
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        // Dispose must wait for the in-flight reader to exit the read lock.
        Assert.NotSame(disposeTask, await Task.WhenAny(disposeTask, Task.Delay(50)));

        allowReadToFinish.Set();

        Assert.True(await readTask.WaitAsync(TimeSpan.FromSeconds(5)));
        await disposeTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(page0, readBytes);

        // Reads after Dispose must never invoke _readFile again.
        Assert.False(source.TryRead("Quest", 0, out _));
        Assert.False(source.TryGetSchema("Quest", out _));
        Assert.Empty(source.ListSheets());
        Assert.Equal(0, Volatile.Read(ref readCallsAfterDispose));
    }

    [Fact]
    public async Task ConcurrentReadsAndListSheets_RacingWithDispose_NeverThrow()
    {
        var exh = NativeTestData.BuildExh(8, [0], [(0, 1)], 1);
        var page = NativeTestData.BuildExd([(0u, NativeTestData.BuildPayload(8, [0], "頁"), 0)]);
        var rootExl = System.Text.Encoding.UTF8.GetBytes("EXLT,2\nQuest,1\nItem,2\n");
        var rootReadCount = 0;
        var disposeFinished = 0;
        var readsObservedAfterDisposeFinished = 0;

        var source = new NativeRawPageSource(
            path =>
            {
                if (Volatile.Read(ref disposeFinished) != 0)
                    Interlocked.Increment(ref readsObservedAfterDisposeFinished);

                if (string.Equals(path, "exd/root.exl", StringComparison.OrdinalIgnoreCase))
                {
                    Interlocked.Increment(ref rootReadCount);
                    Thread.SpinWait(50);
                    return rootExl;
                }

                if (string.Equals(path, "exd/Quest.exh", StringComparison.OrdinalIgnoreCase))
                    return exh;

                if (string.Equals(path, "exd/Quest_0_tc.exd", StringComparison.OrdinalIgnoreCase))
                    return page;

                return null;
            },
            "tc");

        using var startGate = new ManualResetEventSlim(false);
        using var stopCts = new CancellationTokenSource();
        var exceptions = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

        var readers = Enumerable.Range(0, 6).Select(worker => Task.Factory.StartNew(
            () =>
            {
                startGate.Wait();
                try
                {
                    while (!stopCts.IsCancellationRequested)
                    {
                        _ = source.ListSheets();
                        _ = source.TryGetSchema("Quest", out _);
                        _ = source.TryRead("Quest", 0, out _);
                        _ = source.ReadSheetStrings("Quest");
                        Thread.Yield();
                    }
                }
                catch (Exception ex)
                {
                    exceptions.Enqueue(ex);
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)).ToArray();

        startGate.Set();
        await Task.Delay(25);

        // Concurrent double-dispose while readers are active.
        var dispose1 = Task.Factory.StartNew(
            () => source.Dispose(),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        var dispose2 = Task.Factory.StartNew(
            () => source.Dispose(),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        await Task.WhenAll(dispose1, dispose2);
        Volatile.Write(ref disposeFinished, 1);

        await Task.Delay(25);
        stopCts.Cancel();
        await Task.WhenAll(readers);

        Assert.Empty(exceptions);
        Assert.True(Volatile.Read(ref rootReadCount) <= 1);
        Assert.Equal(0, Volatile.Read(ref readsObservedAfterDisposeFinished));
    }

    [Fact]
    public async Task ReadSheetStrings_ReturnsNullInsteadOfPartialData_WhenDisposedBetweenPages()
    {
        var twoPageExh = NativeTestData.BuildExh(8, [0], [(0, 1), (100, 1)], 1);
        var page0 = NativeTestData.BuildExd([(0u, NativeTestData.BuildPayload(8, [0], "第一頁"), 0)]);
        var page100 = NativeTestData.BuildExd([(100u, NativeTestData.BuildPayload(8, [0], "第二頁"), 0)]);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/TwoPage.exh"] = twoPageExh,
            ["exd/TwoPage_0_tc.exd"] = page0,
            ["exd/TwoPage_100_tc.exd"] = page100,
        };

        using var inPage0 = new ManualResetEventSlim(false);
        using var disposeQueued = new ManualResetEventSlim(false);
        var page100ReadAttempted = 0;

        // Queue Dispose on the write lock while page 0 holds the read lock so Dispose acquires the
        // write lock as soon as page 0 finishes, strictly before page 100's TryRead can enter.
        NativeRawPageSource? source = null;
        source = new NativeRawPageSource(
            path =>
            {
                if (string.Equals(path, "exd/TwoPage_0_tc.exd", StringComparison.OrdinalIgnoreCase))
                {
                    inPage0.Set();
                    Assert.True(disposeQueued.Wait(TimeSpan.FromSeconds(5)));
                    Assert.True(SpinWait.SpinUntil(() => source!.WaitingWriteCount > 0, TimeSpan.FromSeconds(5)));
                    return page0;
                }

                if (string.Equals(path, "exd/TwoPage_100_tc.exd", StringComparison.OrdinalIgnoreCase))
                    Interlocked.Increment(ref page100ReadAttempted);

                return files.GetValueOrDefault(path);
            },
            "tc");

        var disposeTask = Task.Factory.StartNew(
            () =>
            {
                inPage0.Wait(TimeSpan.FromSeconds(5));
                disposeQueued.Set();
                source.Dispose();
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        var result = source.ReadSheetStrings("TwoPage");
        await disposeTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Null(result);
        Assert.Equal(0, Volatile.Read(ref page100ReadAttempted));
    }

    [Fact]
    public void CarriesExpectedRows_RejectsOutOfOrderAndOutOfRangeMiddleKeys()
    {
        var expected = new ExhPage(100, 10);

        var valid = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(4, [0], "a"), 0),
            (105u, NativeTestData.BuildPayload(4, [0], "b"), 0),
            (109u, NativeTestData.BuildPayload(4, [0], "c"), 0),
        ]);
        Assert.True(NativeRawPageSource.CarriesExpectedRows(valid, expected));

        var outOfRangeMiddle = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(4, [0], "a"), 0),
            (250u, NativeTestData.BuildPayload(4, [0], "bad"), 0),
            (109u, NativeTestData.BuildPayload(4, [0], "c"), 0),
        ]);
        Assert.False(NativeRawPageSource.CarriesExpectedRows(outOfRangeMiddle, expected));

        var descendingMiddle = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(4, [0], "a"), 0),
            (106u, NativeTestData.BuildPayload(4, [0], "b"), 0),
            (104u, NativeTestData.BuildPayload(4, [0], "c"), 0),
            (109u, NativeTestData.BuildPayload(4, [0], "d"), 0),
        ]);
        Assert.False(NativeRawPageSource.CarriesExpectedRows(descendingMiddle, expected));
    }
}
