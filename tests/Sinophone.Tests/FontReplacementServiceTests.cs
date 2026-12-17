using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontReplacementServiceTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "sinophone-svc-" + Guid.NewGuid().ToString("N"));

    public FontReplacementServiceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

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

    private static string WriteValidPack(string path, string name)
    {
        using var data = new MemoryStream();
        var entries = new List<object>();
        foreach (var gamePath in FontPackFiles.Required)
        {
            var (offset, size) = SqPackTestWriter.WriteFile(data, Encoding.UTF8.GetBytes("font:" + gamePath));
            entries.Add(new { FullPath = gamePath, ModOffset = offset, ModSize = size, DatFile = "000000" });
        }

        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var ms = archive.CreateEntry("TTMPL.mpl").Open())
        using (var sw = new StreamWriter(ms, Encoding.UTF8))
            sw.Write(JsonSerializer.Serialize(new { Name = name, SimpleModsList = entries }));

        using (var ds = archive.CreateEntry("TTMPD.mpd").Open())
        {
            data.Position = 0;
            data.CopyTo(ds);
        }

        return path;
    }
}
