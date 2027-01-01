using System.Text;
using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontReplacementServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new("sinophone-svc-");
    private string _root => _temp.Path;

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void MigrateLegacySelection_ImportsLegacyPackClearsFieldsAndRemovesLegacyStaging()
    {
        var packPath = WriteValidPack(Path.Combine(_root, "Legacy.ttmp2"), "Legacy Font");
        var legacyStaging = Path.Combine(_root, "fonts");
        Directory.CreateDirectory(legacyStaging);
        File.WriteAllBytes(Path.Combine(legacyStaging, "axis_12.fdt"), [1, 2, 3]);

        var config = new Configuration
        {
            BuiltInFontEnabled = true,
            BuiltInFontPackPath = packPath,
            ActiveFontPack = string.Empty,
        };

        using var service = new FontReplacementService(config, _root, new FakePluginLog());
        Assert.True(service.MigrateLegacySelection());
        Assert.False(config.BuiltInFontEnabled);
        Assert.Equal(string.Empty, config.BuiltInFontPackPath);
        Assert.NotEmpty(config.ActiveFontPack);
        Assert.Equal("Legacy Font", service.Packs.GetName(config.ActiveFontPack));
        Assert.False(Directory.Exists(legacyStaging));

        // Second call is a no-op once legacy fields are cleared.
        Assert.False(service.MigrateLegacySelection());
    }

    [Fact]
    public void MigrateLegacySelection_FallsBackToAdoptingLegacyStaging_WhenPackFileIsMissing()
    {
        var legacyStaging = Path.Combine(_root, "fonts");
        Directory.CreateDirectory(legacyStaging);
        foreach (var path in FontPackFiles.Required)
            File.WriteAllBytes(Path.Combine(legacyStaging, FontPackFiles.NameOf(path)), Encoding.UTF8.GetBytes("data"));

        var config = new Configuration
        {
            BuiltInFontEnabled = true,
            BuiltInFontPackPath = Path.Combine(_root, "DeletedPack.ttmp2"),
            ActiveFontPack = string.Empty,
        };

        using var service = new FontReplacementService(config, _root, new FakePluginLog());
        Assert.True(service.MigrateLegacySelection());
        Assert.False(config.BuiltInFontEnabled);
        Assert.Equal(string.Empty, config.BuiltInFontPackPath);
        Assert.Equal("DeletedPack", service.Packs.GetName(config.ActiveFontPack));
        Assert.False(Directory.Exists(legacyStaging));
    }

    [Fact]
    public void MigrateLegacySelection_PreservesLegacyStagingFolder_WhenMigrationFails()
    {
        var legacyStaging = Path.Combine(_root, "fonts");
        Directory.CreateDirectory(legacyStaging);
        File.WriteAllBytes(Path.Combine(legacyStaging, "axis_12.fdt"), [1, 2, 3]); // incomplete

        var config = new Configuration
        {
            BuiltInFontEnabled = true,
            BuiltInFontPackPath = Path.Combine(_root, "Missing.ttmp2"),
            ActiveFontPack = string.Empty,
        };

        using var service = new FontReplacementService(config, _root, new FakePluginLog());
        Assert.True(service.MigrateLegacySelection());
        Assert.Equal(string.Empty, config.ActiveFontPack);
        Assert.False(config.BuiltInFontEnabled);
        Assert.Equal(string.Empty, config.BuiltInFontPackPath);
        // Must not delete user's staging directory on failed migration.
        Assert.True(Directory.Exists(legacyStaging));
    }

    [Fact]
    public void RefreshSelection_TracksPendingDisabledMissingActiveAndReadyStates()
    {
        var config = new Configuration { Enabled = true };
        using var service = new FontReplacementService(config, _root, new FakePluginLog());

        var imported = service.Import(WriteValidPack(Path.Combine(_root, "PackA.ttmp2"), "Pack A"));
        Assert.True(imported.Success, imported.Message);
        var packId = imported.Pack!.Id;

        // Original selected, nothing applied
        config.ActiveFontPack = string.Empty;
        service.RefreshSelection(enabled: true);
        Assert.Contains("original font is selected", service.Status);
        Assert.False(service.HasPendingSelection);

        // Ready (selected but not yet applied)
        config.ActiveFontPack = packId;
        service.RefreshSelection(enabled: true);
        Assert.Contains("Ready: Pack A", service.Status);
        Assert.True(service.HasPendingSelection);

        // Applied matches selected
        var folder = service.Packs.GetFolder(packId)!;
        service.MarkPackAppliedForTests(packId, FontPackFiles.LocalPathsForFolder(folder));
        service.RefreshSelection(enabled: true);
        Assert.Equal("Active: Pack A.", service.Status);
        Assert.True(service.IsAppliedPack(packId));
        Assert.False(service.HasPendingSelection);

        // Switching to original while Pack A is applied
        config.ActiveFontPack = string.Empty;
        service.RefreshSelection(enabled: true);
        Assert.Contains("restore", service.Status);
        Assert.True(service.HasPendingSelection);

        // Plugin disabled while Pack A is applied
        config.Enabled = false;
        service.RefreshSelection(enabled: false);
        Assert.Contains("Plugin disabled", service.Status);
        Assert.True(service.HasPendingSelection);

        // Missing pack id
        config.Enabled = true;
        config.ActiveFontPack = "missing-pack";
        service.RefreshSelection(enabled: true);
        Assert.Contains("missing", service.Status);
    }

    [Fact]
    public void Remove_DeletesUnservedPackImmediately_AndDefersServedPackUntilDispose()
    {
        var config = new Configuration { Enabled = true };
        var service = new FontReplacementService(config, _root, new FakePluginLog());

        var packA = service.Import(WriteValidPack(Path.Combine(_root, "PackA.ttmp2"), "Pack A")).Pack!;
        var packB = service.Import(WriteValidPack(Path.Combine(_root, "PackB.ttmp2"), "Pack B")).Pack!;
        var folderA = service.Packs.GetFolder(packA.Id)!;
        var folderB = service.Packs.GetFolder(packB.Id)!;

        // Mark Pack A as served in this session; Pack B is unserved.
        service.MarkPackAppliedForTests(packA.Id, FontPackFiles.LocalPathsForFolder(folderA));
        config.ActiveFontPack = packB.Id;
        service.RefreshSelection(enabled: true);

        // Removing unserved active pack deletes it immediately and clears ActiveFontPack.
        service.Remove(packB.Id);
        Assert.False(Directory.Exists(folderB));
        Assert.Equal(string.Empty, config.ActiveFontPack);
        Assert.Single(service.ListVisiblePacks());

        // Removing a served pack hides it from ListVisiblePacks but keeps files until Dispose.
        config.ActiveFontPack = packA.Id;
        service.Remove(packA.Id);
        Assert.True(Directory.Exists(folderA));
        Assert.Empty(service.ListVisiblePacks());
        Assert.Equal(string.Empty, config.ActiveFontPack);

        // Disposing drains deferred removals and deletes Pack A from disk.
        service.Dispose();
        Assert.False(Directory.Exists(folderA));
    }

    [Fact]
    public void ApplyAndReload_DoesNotCommitAppliedPack_WhenReloadGuardRejects_AndCommitsOnRetry()
    {
        var config = new Configuration { Enabled = true };
        var guardResult = FontReloadGuardResult.UiNotReady;
        var reloadCalls = 0;
        var postReloadCalls = 0;
        using var service = new FontReplacementService(
            config,
            _root,
            new FakePluginLog(),
            onFontReloaded: () => postReloadCalls++,
            penumbraSuppliesFonts: () => false,
            installHooks: () => true,
            runOnFrameworkThread: action =>
            {
                action();
                return true;
            },
            evaluateReloadGuard: () => guardResult,
            performFontReload: () => reloadCalls++);

        var pack = service.Import(WriteValidPack(Path.Combine(_root, "PackA.ttmp2"), "Pack A")).Pack!;
        config.ActiveFontPack = pack.Id;

        Assert.True(service.ApplyAndReload(enabled: true));
        Assert.Equal(0, reloadCalls);
        Assert.Equal(0, postReloadCalls);
        Assert.False(service.IsAppliedPack(pack.Id));
        Assert.True(service.HasPendingSelection);
        Assert.Equal(0, service.GetSessionStats().ActiveRoutes);
        Assert.False(service.IsReloading);

        // Retry once UI is ready: routing activates, reload runs, and applied pack commits.
        guardResult = FontReloadGuardResult.Allowed;
        Assert.True(service.ApplyAndReload(enabled: true));
        Assert.Equal(1, reloadCalls);
        Assert.Equal(1, postReloadCalls);
        Assert.True(service.IsAppliedPack(pack.Id));
        Assert.False(service.HasPendingSelection);
        Assert.True(service.GetSessionStats().ActiveRoutes > 0);
        Assert.False(service.IsReloading);
    }

    [Fact]
    public void ApplyAndReload_DoesNotCommitAppliedPack_WhenReloadThrowsOrSchedulingFails()
    {
        var config = new Configuration { Enabled = true };
        var allowSchedule = false;
        var postReloadCalls = 0;
        using var service = new FontReplacementService(
            config,
            _root,
            new FakePluginLog(),
            onFontReloaded: () => postReloadCalls++,
            penumbraSuppliesFonts: () => false,
            installHooks: () => true,
            runOnFrameworkThread: action =>
            {
                if (!allowSchedule)
                    return false;
                action();
                return true;
            },
            evaluateReloadGuard: () => FontReloadGuardResult.Allowed,
            performFontReload: () => throw new InvalidOperationException("boom"));

        var pack = service.Import(WriteValidPack(Path.Combine(_root, "PackA.ttmp2"), "Pack A")).Pack!;
        config.ActiveFontPack = pack.Id;

        // Failed scheduling leaves applied state, routes, and reload lock untouched.
        Assert.False(service.ApplyAndReload(enabled: true));
        Assert.False(service.IsAppliedPack(pack.Id));
        Assert.True(service.HasPendingSelection);
        Assert.Equal(0, service.GetSessionStats().ActiveRoutes);
        Assert.False(service.IsReloading);
        Assert.Equal(0, postReloadCalls);

        // Exception inside AtkModule reload leaves applied pack uncommitted and releases lock.
        allowSchedule = true;
        Assert.True(service.ApplyAndReload(enabled: true));
        Assert.False(service.IsAppliedPack(pack.Id));
        Assert.True(service.HasPendingSelection);
        Assert.False(service.IsReloading);
        Assert.Equal(0, postReloadCalls);
        Assert.Contains("Font reload failed", service.Status);
    }

    [Fact]
    public void ApplyAndReload_RestoringOriginal_PreservesAppliedStateWhenGuardRejects()
    {
        var config = new Configuration { Enabled = true };
        var guardResult = FontReloadGuardResult.UiNotReady;
        var postReloadCalls = 0;
        using var service = new FontReplacementService(
            config,
            _root,
            new FakePluginLog(),
            onFontReloaded: () => postReloadCalls++,
            penumbraSuppliesFonts: () => false,
            installHooks: () => true,
            runOnFrameworkThread: action =>
            {
                action();
                return true;
            },
            evaluateReloadGuard: () => guardResult,
            performFontReload: () => { });

        var pack = service.Import(WriteValidPack(Path.Combine(_root, "PackA.ttmp2"), "Pack A")).Pack!;
        var folder = service.Packs.GetFolder(pack.Id)!;
        service.MarkPackAppliedForTests(pack.Id, FontPackFiles.LocalPathsForFolder(folder));

        config.ActiveFontPack = string.Empty;
        Assert.True(service.HasPendingSelection);

        // Guard rejection keeps Pack A marked applied and routes intact so user can retry.
        Assert.True(service.ApplyAndReload(enabled: true));
        Assert.True(service.IsAppliedPack(pack.Id));
        Assert.True(service.HasPendingSelection);
        Assert.True(service.GetSessionStats().ActiveRoutes > 0);
        Assert.Equal(0, postReloadCalls);

        // Once guard passes, Original is committed and routes are cleared.
        guardResult = FontReloadGuardResult.Allowed;
        Assert.True(service.ApplyAndReload(enabled: true));
        Assert.False(service.IsAppliedPack(pack.Id));
        Assert.False(service.HasPendingSelection);
        Assert.Equal(0, service.GetSessionStats().ActiveRoutes);
        Assert.Equal(1, postReloadCalls);
    }

    [Fact]
    public void WatchPenumbra_PersistsConfigOnBothTransitions_AndRefreshesStatusWhenCleared()
    {
        var config = new Configuration { Enabled = true, PenumbraSuppliesFonts = false };
        var penumbraSupplies = true;
        var saveCount = 0;
        using var service = new FontReplacementService(
            config,
            _root,
            new FakePluginLog(),
            saveConfiguration: () => saveCount++,
            penumbraRegistered: () => true,
            penumbraSuppliesFonts: () => penumbraSupplies);

        var pack = service.Import(WriteValidPack(Path.Combine(_root, "PackA.ttmp2"), "Pack A")).Pack!;
        config.ActiveFontPack = pack.Id;

        // Transition false -> true saves config and marks Penumbra as active.
        service.StartWatchingPenumbraForTests(requested: true);
        service.WatchPenumbra();
        Assert.True(config.PenumbraSuppliesFonts);
        Assert.Equal(1, saveCount);
        Assert.Contains("Penumbra", service.Status);
        Assert.False(service.HasPendingSelection);

        // Transition true -> false saves config again and refreshes status away from Penumbra.
        penumbraSupplies = false;
        service.StartWatchingPenumbraForTests(requested: true);
        service.WatchPenumbra();
        Assert.False(config.PenumbraSuppliesFonts);
        Assert.Equal(2, saveCount);
        Assert.Contains("Ready: Pack A", service.Status);
        Assert.True(service.HasPendingSelection);
    }

    [Fact]
    public void ApplyAndReload_PersistsConfig_WhenPenumbraIsDetectedImmediatelyOrInGuard()
    {
        var config = new Configuration { Enabled = true, PenumbraSuppliesFonts = false };
        var penumbraImmediate = true;
        var saveCount = 0;
        using var service = new FontReplacementService(
            config,
            _root,
            new FakePluginLog(),
            saveConfiguration: () => saveCount++,
            penumbraSuppliesFonts: () => penumbraImmediate,
            installHooks: () => true,
            runOnFrameworkThread: action =>
            {
                action();
                return true;
            },
            evaluateReloadGuard: () => FontReloadGuardResult.PenumbraActive,
            performFontReload: () => { });

        var pack = service.Import(WriteValidPack(Path.Combine(_root, "PackA.ttmp2"), "Pack A")).Pack!;
        config.ActiveFontPack = pack.Id;

        Assert.False(service.ApplyAndReload(enabled: true));
        Assert.True(config.PenumbraSuppliesFonts);
        Assert.Equal(1, saveCount);

        // Reset flag and verify the framework-thread guard also persists PenumbraActive.
        config.PenumbraSuppliesFonts = false;
        penumbraImmediate = false;
        Assert.True(service.ApplyAndReload(enabled: true));
        Assert.True(config.PenumbraSuppliesFonts);
        Assert.Equal(2, saveCount);
        Assert.False(service.IsAppliedPack(pack.Id));
    }

    [Fact]
    public void PackListVersion_IncrementsOnMutations_AndInvalidatesHasPendingSelectionCache()
    {
        var config = new Configuration { Enabled = true };
        using var service = new FontReplacementService(config, _root, new FakePluginLog());

        var v0 = service.PackListVersion;
        var packA = service.Import(WriteValidPack(Path.Combine(_root, "PackA.ttmp2"), "Pack A")).Pack!;
        var v1 = service.PackListVersion;
        Assert.True(v1 > v0);

        config.ActiveFontPack = packA.Id;
        Assert.True(service.HasPendingSelection);

        // Adopting a staged folder also bumps PackListVersion.
        var staging = Path.Combine(_root, "adopt-me");
        Directory.CreateDirectory(staging);
        foreach (var path in FontPackFiles.Required)
            File.WriteAllBytes(Path.Combine(staging, FontPackFiles.NameOf(path)), Encoding.UTF8.GetBytes("data"));
        var adopted = service.Packs.Adopt(staging, "Adopted Pack");
        Assert.True(adopted.Success);
        var v2 = service.PackListVersion;
        Assert.True(v2 > v1);

        // Immediate removal bumps PackListVersion and clears pending status for the removed pack.
        service.Remove(adopted.Pack!.Id);
        var v3 = service.PackListVersion;
        Assert.True(v3 > v2);

        // Deferred removal of a served pack also bumps PackListVersion and updates HasPendingSelection.
        var folderA = service.Packs.GetFolder(packA.Id)!;
        service.MarkPackAppliedForTests(packA.Id, FontPackFiles.LocalPathsForFolder(folderA));
        Assert.False(service.HasPendingSelection);

        service.Remove(packA.Id);
        var v4 = service.PackListVersion;
        Assert.True(v4 > v3);
        Assert.Equal(string.Empty, config.ActiveFontPack);
        Assert.True(service.HasPendingSelection); // Original selected while Pack A is still loaded.
    }

    private static string WriteValidPack(string path, string name)
        => FontPackTestBuilder.WriteValidPack(path, name);

    [Fact]
    public void ApplyAndReload_YieldsAndRestoresOriginalEvenWhenPenumbraIsActive()
    {
        var config = new Configuration { Enabled = true, PenumbraSuppliesFonts = false };
        var reloadCalls = 0;
        using var service = new FontReplacementService(
            config,
            _root,
            new FakePluginLog(),
            penumbraSuppliesFonts: () => true,
            runOnFrameworkThread: action =>
            {
                action();
                return true;
            },
            evaluateReloadGuard: () => FontReloadGuardResult.PenumbraActive,
            performFontReload: () => reloadCalls++);

        var pack = service.Import(WriteValidPack(Path.Combine(_root, "PackA.ttmp2"), "Pack A")).Pack!;
        var folder = service.Packs.GetFolder(pack.Id)!;
        service.MarkPackAppliedForTests(pack.Id, FontPackFiles.LocalPathsForFolder(folder));
        service.MarkFontServedForTests();

        Assert.False(service.ApplyAndReload(enabled: true));
        Assert.Equal(1, reloadCalls);
        Assert.True(config.PenumbraSuppliesFonts);
        Assert.Equal(0, service.GetSessionStats().ActiveRoutes);
        Assert.Contains("Penumbra", service.Status);
    }

    [Fact]
    public void WatchPenumbra_ThrottlesProbesTo500Ms_AndSetsRestartStatusWhenFontWasServed()
    {
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var probes = 0;
        var registered = false;
        var config = new Configuration { Enabled = true, PenumbraSuppliesFonts = false };
        using var service = new FontReplacementService(
            config,
            _root,
            new FakePluginLog(),
            penumbraRegistered: () =>
            {
                probes++;
                return registered;
            },
            penumbraSuppliesFonts: () => true,
            utcNow: () => now);

        service.MarkFontServedForTests();
        service.StartWatchingPenumbraForTests(requested: true);

        service.WatchPenumbra();
        Assert.Equal(1, probes);

        // Within 500ms throttle window -> must not probe again.
        now = now.AddMilliseconds(250);
        service.WatchPenumbra();
        Assert.Equal(1, probes);

        // Past 500ms with Penumbra registered -> sets restart-needed status since fonts were already served.
        registered = true;
        now = now.AddMilliseconds(300);
        service.WatchPenumbra();
        Assert.Equal(2, probes);
        Assert.True(config.PenumbraSuppliesFonts);
        Assert.Contains("Restart", service.Status, StringComparison.OrdinalIgnoreCase);
    }
}
