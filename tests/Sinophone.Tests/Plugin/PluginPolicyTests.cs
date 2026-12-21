using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class PluginPolicyTests
{
    [Theory]
    [InlineData(3, 3, true, true)]
    [InlineData(2, 3, true, false)]
    [InlineData(3, 3, false, false)]
    [InlineData(0, 1, false, false)]
    public void Plugin_ShouldAcceptSurfaceLookupResult_RejectsStaleAndFaultedBuilds(
        int buildGeneration,
        int currentGeneration,
        bool completedSuccessfully,
        bool expected)
        => Assert.Equal(
            expected,
            Plugin.ShouldAcceptSurfaceLookupResult(buildGeneration, currentGeneration, completedSuccessfully));

    [Fact]
    public void Plugin_ShouldStartSurfaceLookup_EnforcesBackoffAndPreconditions()
    {
        var now = new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);
        var futureRetry = now.AddSeconds(5);
        var pastRetry = now.AddSeconds(-1);

        Assert.True(Plugin.ShouldStartSurfaceLookup(
            needsLookup: true, hasPrimarySource: true, hasPending: false, now, DateTime.MinValue, isUpToDate: false));
        Assert.True(Plugin.ShouldStartSurfaceLookup(
            needsLookup: true, hasPrimarySource: true, hasPending: false, now, pastRetry, isUpToDate: false));
        Assert.True(Plugin.ShouldStartSurfaceLookup(
            needsLookup: true, hasPrimarySource: true, hasPending: false, now, now, isUpToDate: false));

        // Fault backoff prevents a 60 Hz retry storm.
        Assert.False(Plugin.ShouldStartSurfaceLookup(
            needsLookup: true, hasPrimarySource: true, hasPending: false, now, futureRetry, isUpToDate: false));

        Assert.False(Plugin.ShouldStartSurfaceLookup(
            needsLookup: true, hasPrimarySource: true, hasPending: true, now, DateTime.MinValue, isUpToDate: false));
        Assert.False(Plugin.ShouldStartSurfaceLookup(
            needsLookup: false, hasPrimarySource: true, hasPending: false, now, DateTime.MinValue, isUpToDate: false));
        Assert.False(Plugin.ShouldStartSurfaceLookup(
            needsLookup: true, hasPrimarySource: true, hasPending: false, now, DateTime.MinValue, isUpToDate: true));
        Assert.False(Plugin.ShouldStartSurfaceLookup(
            needsLookup: true, hasPrimarySource: false, hasPending: false, now, DateTime.MinValue, isUpToDate: false));
    }
}

[Collection("NativeUiRuntime")]
public class PluginBattleTalkHookPolicyTests
{
    [Fact]
    public void NeedsBattleTalkHooks_CoversInGameTextAndNonAllSheetsNativePage()
    {
        try
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);

            var disabled = new Configuration { Enabled = false };
            disabled.BattleTalkSettings.Mode = DisplayMode.InGameText;
            Assert.False(Plugin.NeedsBattleTalkHooks(disabled));

            var inGame = new Configuration { Enabled = true };
            inGame.BattleTalkSettings.Mode = DisplayMode.InGameText;
            Assert.True(Plugin.NeedsBattleTalkHooks(inGame));

            var off = new Configuration { Enabled = true };
            off.BattleTalkSettings.Mode = DisplayMode.Off;
            Assert.False(Plugin.NeedsBattleTalkHooks(off));

            var nativePage = new Configuration
            {
                Enabled = true,
                NativeUiEnabled = true,
                PageAllSheets = false,
            };
            nativePage.BattleTalkSettings.Mode = DisplayMode.NativePage;
            NativeUiRuntime.Serving = true;
            NativeUiRuntime.SetServed([NativeComponent.BattleTalk]);
            Assert.True(Plugin.NeedsBattleTalkHooks(nativePage));

            nativePage.PageAllSheets = true;
            Assert.False(Plugin.NeedsBattleTalkHooks(nativePage));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }
}
