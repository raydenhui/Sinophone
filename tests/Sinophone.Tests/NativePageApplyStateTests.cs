using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativePageApplyStateTests
{
    [Fact]
    public void InitialStartup_AutoPreparesBeforeManualStagingBegins()
    {
        var state = new NativePageApplyState();

        Assert.True(state.ShouldPrepare("key-1", enabled: true));
        Assert.False(state.HasPendingChanges("key-1", enabled: true));

        state.MarkServing("key-1");
        Assert.False(state.ShouldPrepare("key-1", enabled: true));
        Assert.False(state.HasPendingChanges("key-1", enabled: true));
    }

    [Fact]
    public void EditingAfterServing_StagesPendingChangeUntilApplyNowOrRevert()
    {
        var state = new NativePageApplyState();
        state.SetDesiredKey("key-1");
        state.MarkServing("key-1");

        // User flips several component modes in Settings.
        state.SetDesiredKey("key-2");
        state.MarkSettingsChanged(pageSettingsChanged: true, enabled: true);

        Assert.True(state.AwaitingManualApply);
        Assert.True(state.HasPendingChanges("key-2", enabled: true));
        Assert.False(state.ShouldPrepare("key-2", enabled: true));

        // Reverting back to the active key clears the pending warning automatically.
        state.SetDesiredKey("key-1");
        Assert.False(state.HasPendingChanges("key-1", enabled: true));

        // Changing again keeps awaiting apply until ApplyNow().
        state.SetDesiredKey("key-3");
        Assert.True(state.HasPendingChanges("key-3", enabled: true));

        state.ApplyNow();
        Assert.False(state.HasPendingChanges("key-3", enabled: true));
        Assert.True(state.ShouldPrepare("key-3", enabled: true));

        state.MarkServing("key-3");
        Assert.False(state.ShouldPrepare("key-3", enabled: true));
    }

    [Fact]
    public void DisablingNativePages_ClearsManualHoldImmediately()
    {
        var state = new NativePageApplyState();
        state.MarkServing("key-1");
        state.SetDesiredKey("key-2");
        state.MarkSettingsChanged(pageSettingsChanged: true, enabled: true);
        Assert.True(state.HasPendingChanges("key-2", enabled: true));

        state.MarkSettingsChanged(pageSettingsChanged: true, enabled: false);
        Assert.False(state.AwaitingManualApply);
        Assert.False(state.HasPendingChanges("key-2", enabled: false));
    }

    [Fact]
    public void RequestRebuildAndPauseAndClear_ManagePreparationLifecycle()
    {
        var state = new NativePageApplyState();
        state.MarkServing("key-1");

        state.PauseServing();
        Assert.Equal(string.Empty, state.ServingKey);
        Assert.True(state.ShouldPrepare("key-1", enabled: true));

        state.DisableAutoPrepare();
        Assert.False(state.AutoPrepare);
        Assert.False(state.ShouldPrepare("key-1", enabled: true));

        state.RequestRebuild();
        Assert.True(state.AutoPrepare);
        Assert.False(state.AwaitingManualApply);
        Assert.True(state.ShouldPrepare("key-1", enabled: true));
    }
}
