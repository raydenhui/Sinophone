using Sinophone.Diagnostics;
using Sinophone.Display;
using Sinophone.NativeUi;
using Sinophone.UI;

namespace Sinophone.Tests;

public class PluginUiFixesTests
{
    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, false)]
    public void OverlayWindow_ShouldBeClickthrough_YieldsWhenTalkOverlayUnlocked(
        bool clickthrough,
        bool isSubtitle,
        bool lockOverlay,
        bool expected)
        => Assert.Equal(expected, OverlayWindow.ShouldBeClickthrough(clickthrough, isSubtitle, lockOverlay));

    [Theory]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", @"C:\Windows\Fonts\msjh.ttc", false)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", @"c:\windows\fonts\MSJH.TTC", false)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", @"C:\Windows\Fonts\msyh.ttc", true)]
    [InlineData(false, @"C:\Windows\Fonts\msjh.ttc", @"C:\Windows\Fonts\msjh.ttc", true)]
    [InlineData(false, null, @"C:\Windows\Fonts\msjh.ttc", true)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", null, true)]
    [InlineData(true, @"C:\Windows\Fonts\msjh.ttc", "", true)]
    [InlineData(false, null, null, false)]
    [InlineData(false, "", "", false)]
    public void FontManager_ShouldReplaceUiFont_SkipsRebuildWhenResolvedPathMatches(
        bool hasHandle,
        string? activePath,
        string? resolvedPath,
        bool expected)
        => Assert.Equal(expected, FontManager.ShouldReplaceUiFont(hasHandle, activePath, resolvedPath));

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

    [Fact]
    public void FirstRunWindow_ComputeFooterLayout_AvoidsStep1SameLineAndOverlap()
    {
        // Step 1: no Back button -> action is placed on its own row at the right edge.
        var step1 = FirstRunWindow.ComputeFooterLayout(
            contentMinX: 8f,
            contentMaxX: 508f,
            backButtonRightX: 8f,
            hasBackButton: false,
            showBlockedHint: false);
        Assert.False(step1.ActionOnSameLine);
        Assert.False(step1.ShowBlockedHintRow);
        Assert.Equal(508f - 148f, step1.ActionX);

        // Step 2 with blocked hint and ample width -> hint sits on its own row above buttons,
        // and Back + Next sit cleanly on the same row without colliding.
        var step2Wide = FirstRunWindow.ComputeFooterLayout(
            contentMinX: 8f,
            contentMaxX: 508f,
            backButtonRightX: 108f,
            hasBackButton: true,
            showBlockedHint: true);
        Assert.True(step2Wide.ActionOnSameLine);
        Assert.True(step2Wide.ShowBlockedHintRow);
        Assert.Equal(508f - 148f, step2Wide.ActionX);

        // Narrow window where Back + gap + Next would collide -> Next wraps onto the next row.
        var step2Narrow = FirstRunWindow.ComputeFooterLayout(
            contentMinX: 8f,
            contentMaxX: 240f,
            backButtonRightX: 108f,
            hasBackButton: true,
            showBlockedHint: true);
        Assert.False(step2Narrow.ActionOnSameLine);
        Assert.True(step2Narrow.ShowBlockedHintRow);
        Assert.Equal(240f - 148f, step2Narrow.ActionX);
    }

#if DEBUG
    [Fact]
    public unsafe void NativePageProbe_CaptureAndRestoreDescriptor_RestoresAllFields()
    {
        var descriptor = new NativePageProbe.SeFileDescriptor();
        var originalInterface = (void*)0x123456;
        descriptor.FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode.LoadSqPackResource;
        descriptor.FileInterface = originalInterface;
        var initialPath = "exd/item_0_en.exd".AsSpan();
        initialPath.CopyTo(new Span<char>(descriptor.FilePath, 260));

        Span<char> savedPath = stackalloc char[260];
        NativePageProbe.CaptureDescriptor(&descriptor, out var savedMode, out var savedInterface, savedPath);

        // Mutate descriptor as WriteUnpackedPath would with a stack pointer.
        var stackBuf = stackalloc byte[32];
        descriptor.FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode.LoadUnpackedResource;
        descriptor.FileInterface = stackBuf;
        "C:/temp/page.exd".AsSpan().CopyTo(new Span<char>(descriptor.FilePath, 260));

        NativePageProbe.RestoreDescriptor(&descriptor, savedMode, savedInterface, savedPath);

        Assert.Equal(FFXIVClientStructs.FFXIV.Client.System.File.FileMode.LoadSqPackResource, descriptor.FileMode);
        Assert.Equal((nint)originalInterface, (nint)descriptor.FileInterface);
        Assert.Equal("exd/item_0_en.exd", new string(descriptor.FilePath));
    }
#endif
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

            // NativePage without PageAllSheets still needs BattleTalk hooks for scripted talk lines.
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

            // PageAllSheets replaces script sheets too, so hooks are not needed.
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
