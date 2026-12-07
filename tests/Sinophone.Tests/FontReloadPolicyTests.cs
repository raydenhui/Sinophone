using Sinophone.Display;
using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontReloadPolicyTests
{
    [Fact]
    public void EvaluateGuard_AllowsReloadOnlyWhenAllPreconditionsHold()
    {
        Assert.Equal(
            FontReloadGuardResult.Allowed,
            FontReloadPolicy.EvaluateGuard(
                disposed: false,
                frameworkUnloading: false,
                penumbraSuppliesFonts: false,
                reloadInProgress: false,
                hasAtkModule: true,
                isUiReady: true));
    }

    [Theory]
    [InlineData(true, false, false, false, true, true, FontReloadGuardResult.Disposed)]
    [InlineData(false, true, false, false, true, true, FontReloadGuardResult.FrameworkUnloading)]
    [InlineData(false, false, true, false, true, true, FontReloadGuardResult.PenumbraActive)]
    [InlineData(false, false, false, true, true, true, FontReloadGuardResult.ReloadInProgress)]
    [InlineData(false, false, false, false, false, true, FontReloadGuardResult.UiUnavailable)]
    [InlineData(false, false, false, false, true, false, FontReloadGuardResult.UiNotReady)]
    public void EvaluateGuard_EnforcesPriorityAndRejectsUnsafeStates(
        bool disposed,
        bool frameworkUnloading,
        bool penumbraSuppliesFonts,
        bool reloadInProgress,
        bool hasAtkModule,
        bool isUiReady,
        FontReloadGuardResult expected)
    {
        Assert.Equal(
            expected,
            FontReloadPolicy.EvaluateGuard(
                disposed,
                frameworkUnloading,
                penumbraSuppliesFonts,
                reloadInProgress,
                hasAtkModule,
                isUiReady));
    }

    [Theory]
    [InlineData(true, false, "pack-a", "", true, true)]
    [InlineData(true, false, "pack-a", "pack-a", true, false)]
    [InlineData(true, false, "pack-b", "pack-a", true, true)]
    [InlineData(true, false, "", "pack-a", false, true)]
    [InlineData(true, false, "", "", false, false)]
    [InlineData(false, false, "pack-a", "pack-a", true, true)]
    [InlineData(false, false, "pack-a", "", true, false)]
    [InlineData(true, false, "missing", "", false, false)]
    [InlineData(true, true, "pack-a", "", true, false)]
    [InlineData(true, true, "pack-a", "pack-a", true, true)]
    public void HasPendingChange_CoversSelectionAppliedDisabledMissingAndPenumbraCases(
        bool enabled,
        bool penumbra,
        string selectedPackId,
        string appliedPackId,
        bool packExists,
        bool expectedPending)
    {
        Assert.Equal(
            expectedPending,
            FontReloadPolicy.HasPendingChange(
                enabled,
                penumbra,
                selectedPackId,
                appliedPackId,
                packExists));
    }

    [Fact]
    public void CanRemoveImmediately_DefersPacksServedInCurrentSession()
    {
        Assert.True(FontReloadPolicy.CanRemoveImmediately("pack-a", wasServedInSession: false));
        Assert.False(FontReloadPolicy.CanRemoveImmediately("pack-a", wasServedInSession: true));
        Assert.True(FontReloadPolicy.CanRemoveImmediately(string.Empty, wasServedInSession: true));
    }

    [Fact]
    public void SetupWizard_DoesNotRequireRestartAfterFontHotReloadInPluginSafeMode()
    {
        var state = new SetupWizardState
        {
            SelectedPreset = ComponentPreset.PluginSafe,
            FontInstalledDuringSetup = true,
        };

        Assert.True(state.NeedsGameRestart(isBuiltInFontAlreadyActive: false));
        Assert.False(state.NeedsGameRestart(isBuiltInFontAlreadyActive: true));
    }

    [Fact]
    public void HasPendingChange_ClearsWhenRevertingSelectionBackToAppliedFont()
    {
        // Original -> Pack A -> Original
        Assert.False(FontReloadPolicy.HasPendingChange(true, false, "", "", false));
        Assert.True(FontReloadPolicy.HasPendingChange(true, false, "pack-a", "", true));
        Assert.False(FontReloadPolicy.HasPendingChange(true, false, "", "", false));

        // Pack A -> Original -> Pack A
        Assert.True(FontReloadPolicy.HasPendingChange(true, false, "", "pack-a", false));
        Assert.False(FontReloadPolicy.HasPendingChange(true, false, "pack-a", "pack-a", true));

        // Pack A -> Pack B -> Pack A
        Assert.True(FontReloadPolicy.HasPendingChange(true, false, "pack-b", "pack-a", true));
        Assert.False(FontReloadPolicy.HasPendingChange(true, false, "pack-a", "pack-a", true));
    }
}
