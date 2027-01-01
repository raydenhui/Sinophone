using System.Text;
using System.Text.Json;
using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontPackStoreTests
{
    [Fact]
    public void Import_StoresThePackUnderItsManifestName()
    {
        using var fixture = new StoreFixture();
        var pack = fixture.WritePack("Custom CJK Font", ToyFiles());

        var result = fixture.Store.Import(pack);

        Assert.True(result.Success, result.Message);
        Assert.NotNull(result.Pack);
        Assert.Equal("Custom CJK Font", result.Pack!.Name);
        Assert.Equal(FontPackFiles.Required.Count, result.Pack.FileCount);

        var listed = Assert.Single(fixture.Store.List());
        Assert.Equal(result.Pack.Id, listed.Id);
        Assert.Equal(result.Pack.Name, listed.Name);

        var folder = fixture.Store.GetFolder(result.Pack.Id);
        Assert.NotNull(folder);
        Assert.True(File.Exists(Path.Combine(folder!, FontPackFiles.NameOf(FontPackFiles.Required[0]))));
        Assert.True(File.Exists(Path.Combine(folder!, FontPackStore.InfoFileName)));
    }

    [Fact]
    public void Import_KeepsTheFontsAfterTheDownloadedPackIsDeleted()
    {
        using var fixture = new StoreFixture();
        var pack = fixture.WritePack("Portable", ToyFiles());

        var result = fixture.Store.Import(pack);
        File.Delete(pack);

        Assert.True(result.Success, result.Message);
        var folder = fixture.Store.GetFolder(result.Pack!.Id);
        Assert.NotNull(folder);
        Assert.Empty(FontPackFiles.MissingRequired(FontPackFiles.LocalPathsForFolder(folder!)));
    }

    [Fact]
    public void Import_TwiceKeepsBothPacks()
    {
        using var fixture = new StoreFixture();
        var pack = fixture.WritePack("Same name", ToyFiles());

        var first = fixture.Store.Import(pack);
        var second = fixture.Store.Import(pack);

        Assert.True(first.Success, first.Message);
        Assert.True(second.Success, second.Message);
        Assert.NotEqual(first.Pack!.Id, second.Pack!.Id);
        Assert.Equal(2, fixture.Store.List().Count);
    }

    [Fact]
    public void Import_RefusesAFolder()
    {
        using var fixture = new StoreFixture();
        var directory = Path.Combine(fixture.Root, "unpacked");
        Directory.CreateDirectory(directory);

        var result = fixture.Store.Import(directory);

        Assert.False(result.Success);
        Assert.Contains(".ttmp2", result.Message);
        Assert.Empty(fixture.Store.List());
    }

    [Fact]
    public void Import_RefusesAMissingFile()
    {
        using var fixture = new StoreFixture();

        var result = fixture.Store.Import(Path.Combine(fixture.Root, "missing.ttmp2"));

        Assert.False(result.Success);
        Assert.Contains("does not exist", result.Message);
    }

    [Fact]
    public void Import_LeavesNothingBehindWhenThePackIsRefused()
    {
        using var fixture = new StoreFixture();
        var pack = Path.Combine(fixture.Root, "empty.ttmp2");
        using (var archive = System.IO.Compression.ZipFile.Open(pack, System.IO.Compression.ZipArchiveMode.Create))
        {
            using var entry = archive.CreateEntry("readme.txt").Open();
            entry.Write("no manifest"u8);
        }

        var result = fixture.Store.Import(pack);

        Assert.False(result.Success);
        Assert.Contains("manifest", result.Message);
        Assert.Empty(fixture.Store.List());
    }

    [Fact]
    public void Import_LeavesNoHiddenStagingFolderBehind()
    {
        using var fixture = new StoreFixture();
        fixture.Store.Import(fixture.WritePack("Clean", ToyFiles()));

        Assert.True(Directory.Exists(fixture.Store.Root));
        Assert.Empty(Directory.GetDirectories(fixture.Store.Root, ".import-*"));
    }

    [Fact]
    public void Remove_DeletesThePackFolder()
    {
        using var fixture = new StoreFixture();
        var result = fixture.Store.Import(fixture.WritePack("Removable", ToyFiles()));
        var folder = fixture.Store.GetFolder(result.Pack!.Id)!;

        Assert.True(fixture.Store.Remove(result.Pack.Id));
        Assert.False(Directory.Exists(folder));
        Assert.Empty(fixture.Store.List());
        Assert.False(fixture.Store.Remove(result.Pack.Id));
    }

    [Fact]
    public void Adopt_MovesTheOldStagingFolder()
    {
        using var fixture = new StoreFixture();
        var staging = Path.Combine(fixture.Root, "fonts");
        Directory.CreateDirectory(staging);
        foreach (var (gamePath, bytes) in ToyFiles())
            File.WriteAllBytes(Path.Combine(staging, FontPackFiles.NameOf(gamePath)), bytes);

        var result = fixture.Store.Adopt(staging, "Old font");

        Assert.True(result.Success, result.Message);
        Assert.False(Directory.Exists(staging));
        var folder = fixture.Store.GetFolder(result.Pack!.Id);
        Assert.NotNull(folder);
        Assert.Empty(FontPackFiles.MissingRequired(FontPackFiles.LocalPathsForFolder(folder!)));
    }

    [Fact]
    public void Adopt_RefusesAnIncompleteFolder()
    {
        using var fixture = new StoreFixture();
        var staging = Path.Combine(fixture.Root, "fonts");
        Directory.CreateDirectory(staging);
        File.WriteAllBytes(Path.Combine(staging, "axis_12.fdt"), [1, 2, 3]);

        var result = fixture.Store.Adopt(staging, "Broken");

        Assert.False(result.Success);
        Assert.Contains("missing", result.Message);
        Assert.True(Directory.Exists(staging));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../outside")]
    [InlineData("a/b")]
    [InlineData(@"a\b")]
    [InlineData(@"C:\Windows")]
    public void GetFolder_RefusesAnIdThatWouldLeaveTheStore(string id)
        => Assert.Null(new FontPackStore(Path.GetTempPath()).GetFolder(id));

    [Fact]
    public void List_IsSortedByName()
    {
        using var fixture = new StoreFixture();
        fixture.Store.Import(fixture.WritePack("Zeta", ToyFiles()));
        fixture.Store.Import(fixture.WritePack("Alpha", ToyFiles()));

        Assert.Equal(["Alpha", "Zeta"], fixture.Store.List().Select(pack => pack.Name));
    }

    [Theory]
    [InlineData("Source Han: Sans/TC*", "Source Han_ Sans_TC_")]
    [InlineData("  Multi   Space   Pack  ", "Multi Space Pack")]
    [InlineData("...trimmed...", "___trimmed___")]
    [InlineData("      ", "font-pack")]
    [InlineData("!!!", "___")]
    public void Slug_SanitizesCollapsesAndFallsBackSafely(string input, string expected)
        => Assert.Equal(expected, FontPackStore.Slug(input));

    [Fact]
    public void Slug_TruncatesNamesLongerThanSixtyCharacters()
    {
        var longName = new string('a', 59) + "   extra characters";
        var slug = FontPackStore.Slug(longName);

        Assert.True(slug.Length <= 60);
        Assert.False(char.IsWhiteSpace(slug[^1]));
        Assert.Equal(new string('a', 59), slug);
    }

    [Fact]
    public void List_AndGetName_SkipHiddenDirectoriesAndFallbackToFolderIdOnMissingOrCorruptInfo()
    {
        using var fixture = new StoreFixture();
        Directory.CreateDirectory(fixture.Store.Root);
        Directory.CreateDirectory(Path.Combine(fixture.Store.Root, ".import-stale"));
        Directory.CreateDirectory(Path.Combine(fixture.Store.Root, ".download-stale"));

        var noInfoDir = Path.Combine(fixture.Store.Root, "no-info-pack");
        Directory.CreateDirectory(noInfoDir);
        File.WriteAllBytes(Path.Combine(noInfoDir, "axis_12.fdt"), [1, 2, 3]);

        var corruptInfoDir = Path.Combine(fixture.Store.Root, "corrupt-info-pack");
        Directory.CreateDirectory(corruptInfoDir);
        File.WriteAllText(Path.Combine(corruptInfoDir, FontPackStore.InfoFileName), "{not valid json");

        var listed = fixture.Store.List();

        Assert.Equal(["corrupt-info-pack", "no-info-pack"], listed.Select(p => p.Id));
        Assert.Equal(["corrupt-info-pack", "no-info-pack"], listed.Select(p => p.Name));
        Assert.Equal("no-info-pack", fixture.Store.GetName("no-info-pack"));
        Assert.Equal("corrupt-info-pack", fixture.Store.GetName("corrupt-info-pack"));
        Assert.Null(fixture.Store.GetName("does-not-exist"));
    }

    [Fact]
    public void Import_AcceptsQuotedPath_AndFallsBackToFileNameWhenManifestHasNoName()
    {
        using var fixture = new StoreFixture();
        var pack = fixture.WritePackWithoutName("FallbackFileName", ToyFiles());

        var result = fixture.Store.Import($"  \"{pack}\"  ");

        Assert.True(result.Success, result.Message);
        Assert.NotNull(result.Pack);
        Assert.Equal("FallbackFileName", result.Pack!.Name);
    }

    [Fact]
    public void Adopt_FailsWhenFolderDoesNotExist()
    {
        using var fixture = new StoreFixture();
        var missing = Path.Combine(fixture.Root, "no-such-folder");

        var result = fixture.Store.Adopt(missing, "Missing");

        Assert.False(result.Success);
        Assert.Contains("does not exist", result.Message);
    }

    [Fact]
    public void Import_ValidatesFinalTargetPathRatherThanStagingPath()
    {
        // Build a config dir whose store root length makes staging (.import-<8> + miedingermid_10.fdt = +37)
        // exceed 259 chars while short pack "A" (+22) fits under 260.
        using var shortFixture = new StoreFixture();
        var shortBase = ExtendDirectoryToLength(shortFixture.Root, 230 - FontPackStore.PacksDirectoryName.Length - 1);
        var shortStore = new FontPackStore(shortBase);
        var shortPack = shortFixture.WritePack("A", ToyFiles());
        var shortResult = shortStore.Import(shortPack);
        Assert.True(shortResult.Success, shortResult.Message);
        Assert.Empty(Directory.GetDirectories(shortStore.Root, ".import-*"));

        // Build a config dir where staging (<260) fits, but a long pack name (+71) exceeds 259 chars.
        using var longFixture = new StoreFixture();
        var longBase = ExtendDirectoryToLength(longFixture.Root, 200 - FontPackStore.PacksDirectoryName.Length - 1);
        var longStore = new FontPackStore(longBase);
        var longPack = longFixture.WritePack(new string('n', 50), ToyFiles());
        var longResult = longStore.Import(longPack);
        Assert.False(longResult.Success);
        Assert.Contains("too long", longResult.Message);
        Assert.Empty(longStore.List());
        Assert.Empty(Directory.GetDirectories(longStore.Root, ".import-*"));
    }

    [Theory]
    [InlineData("font8.tex")]
    [InlineData("font_lobby7.tex")]
    public void Adopt_RejectsAtlasLimitOverflowAndLeavesFolderIntact(string offendingFile)
    {
        using var fixture = new StoreFixture();
        var staging = Path.Combine(fixture.Root, "fonts");
        Directory.CreateDirectory(staging);
        foreach (var (gamePath, bytes) in ToyFiles())
            File.WriteAllBytes(Path.Combine(staging, FontPackFiles.NameOf(gamePath)), bytes);
        File.WriteAllBytes(Path.Combine(staging, offendingFile), [1, 2, 3]);

        var result = fixture.Store.Adopt(staging, "Overflow");

        Assert.False(result.Success);
        Assert.Contains("only loads", result.Message);
        Assert.True(Directory.Exists(staging));
        Assert.Empty(fixture.Store.List());
    }

    [Fact]
    public void Adopt_RejectsFinalTargetPathExceeding259CharsAndLeavesFolderIntact()
    {
        using var fixture = new StoreFixture();
        var staging = Path.Combine(fixture.Root, "fonts");
        Directory.CreateDirectory(staging);
        foreach (var (gamePath, bytes) in ToyFiles())
            File.WriteAllBytes(Path.Combine(staging, FontPackFiles.NameOf(gamePath)), bytes);

        var longBase = ExtendDirectoryToLength(fixture.Root, 200 - FontPackStore.PacksDirectoryName.Length - 1);
        var longStore = new FontPackStore(longBase);

        var result = longStore.Adopt(staging, new string('n', 50));

        Assert.False(result.Success);
        Assert.Contains("too long", result.Message);
        Assert.True(Directory.Exists(staging));
        Assert.Empty(longStore.List());
    }

    private static string ExtendDirectoryToLength(string baseDir, int targetLength)
    {
        var current = baseDir;
        while (current.Length < targetLength)
        {
            var remaining = targetLength - current.Length - 1;
            var segment = Math.Min(remaining, 40);
            if (segment <= 0)
                break;

            current = Path.Combine(current, new string('d', segment));
        }

        Directory.CreateDirectory(current);
        return current;
    }

    private static (string Path, byte[] Bytes)[] ToyFiles()
        => FontPackFiles.Required
            .Select((path, index) => (path, Encoding.UTF8.GetBytes($"font-{index}-{path}")))
            .ToArray();

    /// <summary>A temp store plus the ttmp2 writer the pack tests share.</summary>
    private sealed class StoreFixture : IDisposable
    {
        private readonly string _directory =
            Path.Combine(Path.GetTempPath(), "sinophone-pack-store-" + Guid.NewGuid().ToString("N"));

        public StoreFixture()
        {
            Directory.CreateDirectory(_directory);
            Store = new FontPackStore(_directory);
        }

        public FontPackStore Store { get; }

        public string Root => _directory;

        public string WritePack(string name, IReadOnlyList<(string Path, byte[] Bytes)> files)
        {
            var path = Path.Combine(_directory, name + ".ttmp2");
            using var data = new MemoryStream();
            var entries = new List<object>();
            foreach (var (filePath, bytes) in files)
            {
                var (offset, size) = SqPackTestWriter.WriteFile(data, bytes);
                entries.Add(new
                {
                    FullPath = filePath,
                    ModOffset = offset,
                    ModSize = size,
                    DatFile = "000000",
                });
            }

            using var archive = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
            using (var manifestStream = archive.CreateEntry("TTMPL.mpl").Open())
            using (var writer = new StreamWriter(manifestStream, Encoding.UTF8))
            {
                writer.Write(JsonSerializer.Serialize(new
                {
                    Name = name,
                    SimpleModsList = entries,
                }));
            }

            using (var dataStream = archive.CreateEntry("TTMPD.mpd").Open())
            {
                data.Position = 0;
                data.CopyTo(dataStream);
            }

            return path;
        }

        public string WritePackWithoutName(string fileStem, IReadOnlyList<(string Path, byte[] Bytes)> files)
        {
            var path = Path.Combine(_directory, fileStem + ".ttmp2");
            using var data = new MemoryStream();
            var entries = new List<object>();
            foreach (var (filePath, bytes) in files)
            {
                var (offset, size) = SqPackTestWriter.WriteFile(data, bytes);
                entries.Add(new
                {
                    FullPath = filePath,
                    ModOffset = offset,
                    ModSize = size,
                    DatFile = "000000",
                });
            }

            using var archive = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
            using (var manifestStream = archive.CreateEntry("TTMPL.mpl").Open())
            using (var writer = new StreamWriter(manifestStream, Encoding.UTF8))
                writer.Write(JsonSerializer.Serialize(new { SimpleModsList = entries }));

            using (var dataStream = archive.CreateEntry("TTMPD.mpd").Open())
            {
                data.Position = 0;
                data.CopyTo(dataStream);
            }

            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
    }
}
