using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontPackOperationCoordinatorTests
{
    private static FontPackInfo MakePack(string id, string name = "Sinophone CJK")
        => new(id, name, 0);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return;

            await Task.Delay(5);
        }

        Assert.Fail("Condition was not met before timeout.");
    }

    [Fact]
    public async Task StartDownload_EnforcesSingleFlight_TracksProgress_AndRemovesDuplicatePack()
    {
        var release = new TaskCompletionSource<FontPackImport>(TaskCreationOptions.RunContinuationsAsynchronously);
        var activeId = "old-id";
        var names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["old-id"] = "Sinophone CJK",
            ["new-id"] = "Sinophone CJK",
        };
        var removed = new List<string>();
        var selected = new List<string>();

        using var coordinator = new FontPackOperationCoordinator(
            (progress, _) =>
            {
                progress(0.42f);
                return release.Task;
            },
            _ => throw new InvalidOperationException("unexpected import"),
            () => activeId,
            id => names.GetValueOrDefault(id),
            id => removed.Add(id),
            id =>
            {
                activeId = id;
                selected.Add(id);
            });

        Assert.True(coordinator.StartDownload(initiatedBySetup: true));
        Assert.True(coordinator.IsBusy);
        Assert.True(coordinator.IsDownloading);
        Assert.False(coordinator.StartDownload());
        Assert.False(coordinator.StartImport("/tmp/pack.ttmp2"));

        await WaitUntilAsync(() => MathF.Abs(coordinator.DownloadProgress - 0.42f) < 0.001f);
        Assert.False(coordinator.Poll());

        release.SetResult(FontPackImport.Ok(MakePack("new-id"), "ok"));
        await WaitUntilAsync(() => coordinator.Poll());

        Assert.False(coordinator.IsBusy);
        Assert.Equal(0f, coordinator.DownloadProgress);
        Assert.Equal(["new-id"], selected);
        Assert.Equal(["old-id"], removed);
        Assert.Equal(1, coordinator.CompletedInstallVersion);
        Assert.True(coordinator.ConsumeSetupPackInstalled());
        Assert.False(coordinator.ConsumeSetupPackInstalled());
        Assert.Null(coordinator.LastError);
    }

    [Fact]
    public async Task StartImport_RespectsActiveSelectionRule_AndSurfacesErrors()
    {
        var activeId = string.Empty;
        var selected = new List<string>();
        var nextResult = FontPackImport.Ok(MakePack("first-id", "Custom Font"), "ok");

        using var coordinator = new FontPackOperationCoordinator(
            (_, _) => throw new InvalidOperationException("unexpected download"),
            path => path == "throw"
                ? throw new IOException("disk full")
                : nextResult,
            () => activeId,
            _ => null,
            _ => { },
            id =>
            {
                activeId = id;
                selected.Add(id);
            });

        // First import auto-selects when nothing is active.
        Assert.True(coordinator.StartImport("pack1.ttmp2", alwaysSelect: false));
        await WaitUntilAsync(() => coordinator.Poll());
        Assert.Equal(["first-id"], selected);

        // Subsequent import with alwaysSelect=false leaves active selection intact.
        nextResult = FontPackImport.Ok(MakePack("second-id", "Other Font"), "ok");
        Assert.True(coordinator.StartImport("pack2.ttmp2", alwaysSelect: false));
        await WaitUntilAsync(() => coordinator.Poll());
        Assert.Equal(["first-id"], selected);

        // Subsequent import with alwaysSelect=true switches selection.
        Assert.True(coordinator.StartImport("pack2.ttmp2", alwaysSelect: true));
        await WaitUntilAsync(() => coordinator.Poll());
        Assert.Equal(["first-id", "second-id"], selected);

        // Non-success import result surfaces LastError.
        nextResult = FontPackImport.Failure("invalid archive");
        Assert.True(coordinator.StartImport("bad.ttmp2"));
        await WaitUntilAsync(() => coordinator.Poll());
        Assert.Equal("invalid archive", coordinator.LastError);

        // Faulted import task surfaces base exception message.
        Assert.True(coordinator.StartImport("throw"));
        await WaitUntilAsync(() => coordinator.Poll());
        Assert.Equal("disk full", coordinator.LastError);
    }

    [Fact]
    public async Task Dispose_CancelsInFlightDownloadAndBlocksNewWork()
    {
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new FontPackOperationCoordinator(
            async (_, token) =>
            {
                using var registration = token.Register(() => canceled.TrySetResult(true));
                started.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, token);
                return FontPackImport.Failure("unreachable");
            },
            _ => FontPackImport.Failure("unreachable"),
            () => string.Empty,
            _ => null,
            _ => { },
            _ => { });

        Assert.True(coordinator.StartDownload());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        coordinator.Dispose();

        Assert.True(canceled.Task.IsCompletedSuccessfully);
        Assert.False(coordinator.StartDownload());
        Assert.False(coordinator.StartImport("pack.ttmp2"));
    }
}
