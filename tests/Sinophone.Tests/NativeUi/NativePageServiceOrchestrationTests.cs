using System.Text;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public sealed class NativePageServiceOrchestrationTests : IDisposable
{
    private readonly TempDirectory _temp = new("sinophone-page-orch-");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void ApplyState_AndServicePureHelpers_TrackStagingEarlyInstallAndRestartRules()
    {
        var state = new NativePageApplyState();
        state.SetDesiredKey(null!);
        Assert.Equal(string.Empty, state.DesiredKey);

        state.SetDesiredKey("desired-2");
        state.MarkServing("serving-1");
        Assert.False(state.AwaitingManualApply);

        state.MarkSettingsChanged(pageSettingsChanged: true, enabled: true);
        Assert.True(state.AwaitingManualApply);
        Assert.True(state.HasPendingChanges("desired-2", enabled: true));

        // Marking a different key serving keeps AwaitingManualApply latched until DesiredKey matches.
        state.MarkServing("serving-other");
        Assert.True(state.AwaitingManualApply);

        state.MarkServing("desired-2");
        Assert.False(state.AwaitingManualApply);

        // Early install state & restart calculation.
        var earlyOk = NativePageService.ComputeEarlyInstallState("k1", "v1", "v2", manifestLoaded: true, hookEnabled: true);
        Assert.False(earlyOk.KeyDirty);
        Assert.Equal("k1", earlyOk.LastKey);
        Assert.Equal("v2", earlyOk.LastFallbackRawVersion);

        var earlyMiss = NativePageService.ComputeEarlyInstallState("k1", "v1", "v2", manifestLoaded: true, hookEnabled: false);
        Assert.True(earlyMiss.KeyDirty);
        Assert.Equal(string.Empty, earlyMiss.LastKey);

        Assert.False(NativePageService.ComputeRequiresRestart(rebuiltSinceStartup: false, "k1", "k1"));
        Assert.True(NativePageService.ComputeRequiresRestart(rebuiltSinceStartup: false, "k2", "k1"));
        Assert.True(NativePageService.ComputeRequiresRestart(rebuiltSinceStartup: true, "k1", "k1"));

        // Snapshot isolates surface modes from subsequent caller edits.
        var original = new Configuration { Enabled = true, Variant = ChineseVariant.Traditional, UseFallbackVariant = true };
        original.TalkSettings.Mode = DisplayMode.NativePage;
        var snapshot = NativePageService.SnapshotPrepareConfiguration(original);
        original.TalkSettings.Mode = DisplayMode.Overlay;
        original.UseFallbackVariant = false;
        Assert.Equal(DisplayMode.NativePage, snapshot.TalkSettings.Mode);
        Assert.True(snapshot.UseFallbackVariant);
    }

    [Fact]
    public async Task PoolQueue_RunsStrictlyFifo_AndIsolatesPredecessorFaultsAndCancellations()
    {
        var queue = new NativePagePoolQueue();
        var order = new List<int>();
        var gate = new object();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var t1 = queue.EnqueueAsync(async () =>
        {
            firstStarted.SetResult();
            await releaseFirst.Task;
            lock (gate) order.Add(1);
        });

        await firstStarted.Task;

        var t2 = queue.Enqueue(() =>
        {
            lock (gate) order.Add(2);
            throw new InvalidOperationException("simulated pool failure");
        });

        var t3 = queue.EnqueueAsync(async () =>
        {
            await Task.Delay(10);
            lock (gate) order.Add(3);
            throw new OperationCanceledException();
        });

        var t4 = queue.Enqueue(() =>
        {
            lock (gate) order.Add(4);
            return 42;
        });

        releaseFirst.SetResult();
        await t1;
        await Assert.ThrowsAsync<InvalidOperationException>(() => t2);
        await Assert.ThrowsAsync<OperationCanceledException>(() => t3);
        Assert.Equal(42, await t4);
        Assert.Equal([1, 2, 3, 4], order);
    }

    [Fact]
    public void Pool_SupportsIncrementalReuse_MetadataInvalidationPreservesExdFiles_AndClearRemovesPool()
    {
        var poolRoot = _temp.Combine("env");
        var pool = new NativePagePool(poolRoot);
        var pagePath = "exd/PlaceName_0_en.exd";
        var samplePage = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(4, [0], "森都"), 0),
        ]);

        Assert.True(pool.ChineseCache.Write(pagePath, samplePage));
        Assert.True(pool.HasAllPages(NativePagePool.BucketChinese, [pagePath]));

        var index = pool.LoadIndex(expectedFormatVersion: 22);
        index.Sheets[NativePagePool.EntryKey(NativePagePool.BucketChinese, "PlaceName")] = new PoolSheetEntry
        {
            Pages = [pagePath],
            Changed = true,
        };
        Assert.True(pool.SaveIndex(index));
        Assert.Single(pool.LoadIndex(expectedFormatVersion: 22).Sheets);
        Assert.Empty(pool.LoadIndex(expectedFormatVersion: 99).Sheets);

        var manifest = new ActivePageManifest
        {
            Key = "cfg-1",
            FormatVersion = 22,
            Sheets = 1,
            Pages = 1,
            Components = [nameof(NativeComponent.Map)],
            Routes = new(StringComparer.OrdinalIgnoreCase)
            {
                [pagePath] = NativePagePool.RelativePoolPath(NativePagePool.BucketChinese, pagePath),
            },
        };
        Assert.True(NativePageService.TrySaveAndVerifyManifest(pool, "cfg-1", 22, manifest, out var resolvedRoutes));
        Assert.True(File.Exists(resolvedRoutes[pagePath]));

        // Invalidating metadata removes configs/ and pool.json while leaving served .exd files intact.
        NativePagePool.InvalidatePoolMetadata(pool.Root);
        Assert.False(File.Exists(Path.Combine(pool.Root, "pool.json")));
        Assert.False(pool.TryLoadManifest("cfg-1", 22, out _, out _));
        Assert.True(File.Exists(resolvedRoutes[pagePath]));

        Assert.True(pool.Clear());
        Assert.False(Directory.Exists(pool.Root));
    }

    [Fact]
    public void BuildRawPage_FillsEmptyAndNonHanFromFallbackWithOpenCc_AndPreservesMacros()
    {
        var exhBytes = NativeTestData.BuildExh(8, [0, 4], [(0, 3)], 1);
        var schema = ExhSchema.Parse(exhBytes);
        var page = schema.Pages[0];

        var macroBytes = NativeTestData.MacroBytes("<colortype(547)>繁體<colortype(Reset)>");
        var primaryPage = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "繁體名稱", ""), 0),
            (1u, NativeTestData.BuildPayloadBytes(8, [0, 4], Encoding.UTF8.GetBytes("English"), macroBytes), 0),
            (2u, NativeTestData.BuildPayload(8, [0, 4], "保留中文", "保留副標"), 0),
        ]);
        var fallbackPage = NativeTestData.BuildExd(
        [
            (0u, NativeTestData.BuildPayload(8, [0, 4], "简体名称", "补充说明"), 0),
            (1u, NativeTestData.BuildPayload(8, [0, 4], "简体补全", "不应覆盖"), 0),
            (2u, NativeTestData.BuildPayload(8, [0, 4], "简体旧值", "简体旧副标"), 0),
        ]);

        var skipped = new List<string>();
        var outcome = NativePageService.BuildRawPage(
            "exd/TestSheet_0_en.exd",
            schema,
            page,
            primaryRawBytes: primaryPage,
            fallbackRawBytes: fallbackPage,
            gameBytes: null,
            convertFallback: static text => ChineseConverter.Convert(text, ChineseConversion.SimplifiedToTraditional),
            convertOutput: null,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.All,
            skipped: skipped);

        Assert.False(outcome.Failed);
        Assert.True(outcome.Changed);
        Assert.Empty(skipped);
        Assert.Equal("繁體名稱", NativeTestData.ReadString(outcome.Data, 0, 8, 0));
        Assert.Equal("補充說明", NativeTestData.ReadString(outcome.Data, 0, 8, 4));
        Assert.Equal("簡體補全", NativeTestData.ReadString(outcome.Data, 1, 8, 0));
        Assert.Equal(macroBytes, NativeTestData.ReadBytes(outcome.Data, 1, 8, 4));
        Assert.Equal("保留中文", NativeTestData.ReadString(outcome.Data, 2, 8, 0));

        // Slot-restricted and row-filtered builds fail cleanly when live game bytes are missing.
        var slotSkipped = new List<string>();
        var missingGame = NativePageService.BuildRawPage(
            "exd/TestSheet_0_en.exd",
            schema,
            page,
            primaryPage,
            fallbackPage,
            gameBytes: null,
            convertFallback: null,
            convertOutput: null,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.All,
            skipped: slotSkipped,
            allowedStringSlots: new HashSet<int> { 0 });
        Assert.True(missingGame.Failed);
        Assert.Contains("exd/TestSheet_0_en.exd: live page missing", slotSkipped);

        // Cross-patch preference & error formatting helpers.
        var diffFixed = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4], [(0, 3)], 1));
        Assert.True(NativePageService.HasMatchingStringColumnIndices(schema, diffFixed));
        Assert.True(NativePageService.ShouldPreferCrossPatchForPrimary(
            "TestSheet", schema, diffFixed, primaryRawCompatible: false, fallbackRawCompatible: true));
        Assert.False(NativePageService.ShouldPreferCrossPatchForPrimary(
            "TestSheet", schema, diffFixed, primaryRawCompatible: true, fallbackRawCompatible: true));
        Assert.Null(NativePageService.FormatRealErrors(["Foo: no EXH", "Bar: raw row layout differs"]));
        Assert.Equal("Foo: corrupt header", NativePageService.FormatRealErrors(["Foo: no EXH", "Foo: corrupt header"]));
    }
}
