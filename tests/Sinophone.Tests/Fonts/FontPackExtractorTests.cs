using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontPackExtractorTests : IDisposable
{
    private readonly TempDirectory _temp = new("sinophone-ext-");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void TryReadPackName_ReadsUtf8BomAndTrimsWhitespace()
    {
        var path = _temp.Combine("bom.ttmp2");
        FontPackTestBuilder.WriteManifestZip(path, "\uFEFF{\"Name\": \"  Sinophone CJK  \"}", includeData: false);

        Assert.Equal("Sinophone CJK", FontPackExtractor.TryReadPackName(path));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Name\": \"   \"}")]
    [InlineData("{\"Name\": 123}")]
    [InlineData("[]")]
    public void TryReadPackName_ReturnsNullForMissingBlankOrNonStringName(string manifestJson)
    {
        var path = _temp.Combine(Guid.NewGuid().ToString("N") + ".ttmp2");
        FontPackTestBuilder.WriteManifestZip(path, manifestJson, includeData: false);

        Assert.Null(FontPackExtractor.TryReadPackName(path));
    }

    [Fact]
    public void TryReadPackName_ReturnsNullForInvalidZipOrMissingManifest()
    {
        var corrupt = _temp.Combine("corrupt.ttmp2");
        File.WriteAllText(corrupt, "not a zip");
        Assert.Null(FontPackExtractor.TryReadPackName(corrupt));

        var noManifest = _temp.Combine("nomanifest.ttmp2");
        using (var archive = ZipFile.Open(noManifest, ZipArchiveMode.Create))
        {
            using var entry = archive.CreateEntry("other.txt").Open();
            entry.Write("hi"u8);
        }

        Assert.Null(FontPackExtractor.TryReadPackName(noManifest));
    }

    [Fact]
    public void TryParseManifest_KeepsTheFontEntries()
    {
        var json = Manifest([
            ("common/font/axis_12.fdt", 10, 20),
            ("common/font/font_lobby1.tex", 30, 40),
            ("common/font/unrelated.tex", 50, 60),
        ]);

        Assert.True(FontPackExtractor.TryParseManifest(ToStream(json), out var entries, out var error));
        Assert.Empty(error);
        Assert.Equal(2, entries.Count);
        Assert.Equal(new Ttmp2Entry(10, 20), entries["common/font/axis_12.fdt"]);
        Assert.Equal(new Ttmp2Entry(30, 40), entries["common/font/font_lobby1.tex"]);
    }

    [Fact]
    public void TryParseManifest_IgnoresCaseAndBackslashes()
    {
        var json = Manifest([(@"Common\Font\AXIS_14.FDT", 1, 2)]);

        Assert.True(FontPackExtractor.TryParseManifest(ToStream(json), out var entries, out _));
        Assert.Equal(new Ttmp2Entry(1, 2), entries["common/font/axis_14.fdt"]);
    }

    [Fact]
    public void TryParseManifest_ReadsAUtf8Bom()
    {
        var bytes = Encoding.UTF8.GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(Manifest([("common/font/font1.tex", 0, 5)])))
            .ToArray();

        Assert.True(FontPackExtractor.TryParseManifest(new MemoryStream(bytes), out var entries, out _));
        Assert.Single(entries);
    }

    [Fact]
    public void TryParseManifest_FailsWithoutAList()
    {
        Assert.False(FontPackExtractor.TryParseManifest(ToStream("{}"), out _, out var error));
        Assert.Contains("lists no files", error);
    }

    [Fact]
    public void TryParseManifest_FailsOnBrokenJson()
    {
        Assert.False(FontPackExtractor.TryParseManifest(ToStream("{"), out _, out var error));
        Assert.Contains("not valid JSON", error);
    }

    [Fact]
    public void TryParseManifest_FailsOnAnEntryWithoutASize()
    {
        var json = """{"SimpleModsList":[{"FullPath":"common/font/font1.tex","ModOffset":0}]}""";

        Assert.False(FontPackExtractor.TryParseManifest(ToStream(json), out _, out var error));
        Assert.Contains("without a path, offset or size", error);
    }

    [Fact]
    public void Extract_ReadsEveryFileOutOfATtmp2()
    {
        var files = ToyFiles();
        var pack = _temp.Combine("read-all.ttmp2");
        WritePack(pack, files);

        var result = FontPackExtractor.Extract(pack, _temp.CreateSubdirectory("out-read-all"));

        Assert.True(result.Success, result.Message);
        Assert.Equal(FontPackFiles.Required.Count, result.LocalPaths.Count);
        foreach (var (gamePath, bytes) in files)
        {
            var local = result.LocalPaths[gamePath];
            Assert.Equal(FontPackFiles.NameOf(gamePath), Path.GetFileName(local));
            Assert.Equal(bytes, File.ReadAllBytes(local));
        }
    }

    [Fact]
    public void Extract_RefusesAPackWithMoreThanSixLobbyAtlasTextures()
    {
        var files = ToyFiles().Append(("common/font/font_lobby7.tex", [1, 2, 3])).ToArray();
        var pack = _temp.Combine("lobby7.ttmp2");
        WritePack(pack, files);

        var result = FontPackExtractor.Extract(pack, _temp.CreateSubdirectory("out-lobby7"));

        Assert.False(result.Success);
        Assert.Contains("7 lobby atlas textures", result.Message);
        Assert.Contains("6", result.Message);
    }

    [Fact]
    public void Extract_RefusesAPackWithMoreThanSevenAtlasTextures()
    {
        var files = ToyFiles().Append(("common/font/font8.tex", [1, 2, 3])).ToArray();
        var pack = _temp.Combine("atlas8.ttmp2");
        WritePack(pack, files);

        var result = FontPackExtractor.Extract(pack, _temp.CreateSubdirectory("out-atlas8"));

        Assert.False(result.Success);
        Assert.Contains("8 atlas textures", result.Message);
        Assert.Contains("7", result.Message);
    }

    [Fact]
    public void Extract_NamesTheFilesAPackIsMissing()
    {
        var files = ToyFiles().Where(pair => pair.Path != "common/font/axis_18.fdt").ToArray();
        var pack = _temp.Combine("missing.ttmp2");
        WritePack(pack, files);

        var result = FontPackExtractor.Extract(pack, _temp.CreateSubdirectory("out-missing-ttmp"));

        Assert.False(result.Success);
        Assert.Contains("axis_18.fdt", result.Message);
        Assert.Contains("missing 1", result.Message);
        Assert.DoesNotContain("Chinese client", result.Message);
    }

    [Fact]
    public void Extract_ExplainsAChineseClientPack()
    {
        var pack = _temp.Combine("cn.ttmp2");
        WritePack(
            pack,
            [],
            Manifest([
                ("common/font/chnaxis_120.fdt", 0, 10),
                ("common/font/font_chn_1.tex", 10, 10),
            ]));

        var result = FontPackExtractor.Extract(pack, _temp.CreateSubdirectory("out-cn"));

        Assert.False(result.Success);
        Assert.Contains("Chinese client", result.Message);
        Assert.Contains("global-client", result.Message);
    }

    [Fact]
    public void Extract_ExplainsAChineseClientFontFolder()
    {
        var source = _temp.CreateSubdirectory("cn-folder");
        File.WriteAllBytes(Path.Combine(source, "chnaxis_120.fdt"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(source, "font_chn_1.tex"), [4, 5, 6]);

        var result = FontPackExtractor.Extract(source, _temp.CreateSubdirectory("out-cn-folder"));

        Assert.False(result.Success);
        Assert.Contains("Chinese client", result.Message);
        Assert.Contains("global-client", result.Message);
    }

    [Fact]
    public void Extract_FailsWhenAnEntryPointsPastTheData()
    {
        var pack = _temp.Combine("past-eof.ttmp2");
        WritePack(
            pack,
            [],
            Manifest(FontPackFiles.Required.Select(static path => (path, 1000L, 10L))));

        var result = FontPackExtractor.Extract(pack, _temp.CreateSubdirectory("out-past-eof"));

        Assert.False(result.Success);
        Assert.Contains("outside its data file", result.Message);
    }

    [Fact]
    public void Extract_FailsWithoutAManifest()
    {
        var pack = _temp.Combine("no-manifest.ttmp2");
        WritePack(pack, ToyFiles(), writeManifest: false);

        var result = FontPackExtractor.Extract(pack, _temp.CreateSubdirectory("out-no-manifest"));

        Assert.False(result.Success);
        Assert.Contains("manifest", result.Message);
    }

    [Fact]
    public void Extract_FailsWhenTtmp2HasNoDataFile()
    {
        var path = _temp.Combine("nompd.ttmp2");
        var entries = FontPackFiles.Required
            .Select(p => new { FullPath = p, ModOffset = 0L, ModSize = 64L, DatFile = "000000" })
            .ToArray();
        FontPackTestBuilder.WriteManifestZip(path, JsonSerializer.Serialize(new { SimpleModsList = entries }), includeData: false);

        var result = FontPackExtractor.Extract(path, _temp.Combine("out-nompd"));

        Assert.False(result.Success);
        Assert.Contains(FontPackExtractor.DataEntryName, result.Message);
    }

    [Fact]
    public void Extract_ReadsAFolderOfFontFiles()
    {
        var source = _temp.CreateSubdirectory("src-folder");
        var files = ToyFiles();
        foreach (var (gamePath, bytes) in files)
        {
            var path = Path.Combine(source, gamePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }

        var result = FontPackExtractor.Extract(source, _temp.CreateSubdirectory("out-folder"));

        Assert.True(result.Success, result.Message);
        Assert.Equal(files.Length, result.LocalPaths.Count);
        foreach (var (gamePath, bytes) in files)
            Assert.Equal(bytes, File.ReadAllBytes(result.LocalPaths[gamePath]));
    }

    [Fact]
    public void Extract_FailsForAMissingPath()
    {
        var result = FontPackExtractor.Extract(
            Path.Combine(Path.GetTempPath(), "sinophone-font-does-not-exist"),
            _temp.CreateSubdirectory("out-missing-path"));

        Assert.False(result.Success);
        Assert.Contains("does not exist", result.Message);
    }

    [Fact]
    public void Extract_ReadsAll50FilesFromGlobalPackAndIsIdempotent()
    {
        var lobbyPaths = new[]
        {
            "common/font/font_lobby1.tex",
            "common/font/font_lobby2.tex",
            "common/font/font_lobby3.tex",
        }.Concat(FontPackFiles.Required
            .Where(static path => path.EndsWith(".fdt", StringComparison.Ordinal)
                && !path.EndsWith("axis_96.fdt", StringComparison.Ordinal))
            .Select(static path => path.Replace(".fdt", "_lobby.fdt", StringComparison.Ordinal)));

        var files = FontPackFiles.Required
            .Concat(lobbyPaths)
            .Select((path, index) => (path, Encoding.UTF8.GetBytes($"data-{index}-{path}")))
            .ToArray();

        var pack = _temp.Combine("global.ttmp2");
        WritePack(pack, files);
        var destination = _temp.CreateSubdirectory("out-global");

        var first = FontPackExtractor.Extract(pack, destination);
        var second = FontPackExtractor.Extract(pack, destination);

        Assert.True(first.Success, first.Message);
        Assert.True(second.Success, second.Message);
        Assert.Equal(files.Length, first.LocalPaths.Count);
        Assert.Equal(files.Length, second.LocalPaths.Count);
        foreach (var (gamePath, bytes) in files)
        {
            Assert.True(FontPackFiles.IsSupported(gamePath));
            Assert.True(FontPackFiles.FitsDescriptor(second.LocalPaths[gamePath]));
            Assert.Equal(bytes, File.ReadAllBytes(second.LocalPaths[gamePath]));
        }
    }

    [Fact]
    public void Extract_FolderIncludesOptionalLobbyFilesAndIgnoresUnrelated()
    {
        var source = _temp.CreateSubdirectory("src-opt-lobby");
        foreach (var gamePath in FontPackFiles.Required)
            File.WriteAllBytes(Path.Combine(source, FontPackFiles.NameOf(gamePath).ToUpperInvariant()), [1, 2]);
        File.WriteAllBytes(Path.Combine(source, "font_lobby1.tex"), [3, 4]);
        File.WriteAllBytes(Path.Combine(source, "axis_12_lobby.fdt"), [5, 6]);
        File.WriteAllBytes(Path.Combine(source, "unrelated.tex"), [7, 8]);

        var result = FontPackExtractor.Extract(source, _temp.CreateSubdirectory("out-opt-lobby"));

        Assert.True(result.Success, result.Message);
        Assert.Equal(FontPackFiles.Required.Count + 2, result.LocalPaths.Count);
        Assert.True(result.LocalPaths.ContainsKey("common/font/font_lobby1.tex"));
        Assert.True(result.LocalPaths.ContainsKey("common/font/axis_12_lobby.fdt"));
        Assert.False(result.LocalPaths.ContainsKey("common/font/unrelated.tex"));
    }

    [Fact]
    public void Extract_FailsWhenTheDataBlobIsNotSqPackBlocks()
    {
        // A flat blob is what the extractor used to copy out: the entries then hold a chunk of
        // packed data instead of a font file, and every glyph disappears in game.
        var data = new MemoryStream();
        var entries = new List<(string Path, long Offset, long Size)>();
        foreach (var (gamePath, bytes) in ToyFiles())
        {
            entries.Add((gamePath, data.Position, bytes.Length));
            data.Write(bytes);
        }

        var pack = _temp.Combine("flat.ttmp2");
        using (var archive = ZipFile.Open(pack, ZipArchiveMode.Create))
        {
            using (var manifestStream = archive.CreateEntry("TTMPL.mpl").Open())
            using (var writer = new StreamWriter(manifestStream, Encoding.UTF8))
                writer.Write(Manifest(entries));
            using var dataStream = archive.CreateEntry("TTMPD.mpd").Open();
            data.Position = 0;
            data.CopyTo(dataStream);
        }

        var result = FontPackExtractor.Extract(pack, _temp.CreateSubdirectory("out-flat"));

        Assert.False(result.Success);
        Assert.Contains("is not a readable SqPack block", result.Message);
    }

    [Theory]
    [InlineData(0x20u, 99u, 100u, 1u)]               // invalid FileType
    [InlineData(0x20u, 2u, 0u, 1u)]                  // RawFileSize == 0
    [InlineData(0x20u, 2u, 600u * 1024 * 1024, 1u)]  // RawFileSize > 512MB
    [InlineData(0x20u, 2u, 100u, 0u)]                // NumberOfBlocks == 0
    [InlineData(0x10u, 2u, 100u, 1u)]                // header size < 0x18
    [InlineData(0x100000u, 2u, 100u, 1u)]            // header size past EOF
    public void Extract_RejectsCorruptSqPackFileHeaders(
        uint headerSize,
        uint fileType,
        uint rawFileSize,
        uint numberOfBlocks)
    {
        var path = _temp.Combine($"badhdr-{fileType}-{rawFileSize}-{numberOfBlocks}-{headerSize}.ttmp2");
        using var data = new MemoryStream();
        var entries = new List<object>();

        var badHeader = new byte[0x28];
        using (var bw = new BinaryWriter(new MemoryStream(badHeader), Encoding.UTF8))
        {
            bw.Write(headerSize);
            bw.Write(fileType);
            bw.Write(rawFileSize);
            bw.Write(0u);
            bw.Write(0u);
            bw.Write(numberOfBlocks);
        }

        var badOffset = data.Position;
        data.Write(badHeader);
        entries.Add(new
        {
            FullPath = FontPackFiles.Required[0],
            ModOffset = badOffset,
            ModSize = (long)badHeader.Length,
            DatFile = "000000",
        });

        for (var i = 1; i < FontPackFiles.Required.Count; i++)
        {
            var gamePath = FontPackFiles.Required[i];
            var (offset, size) = SqPackTestWriter.WriteFile(data, Encoding.UTF8.GetBytes("ok-" + i));
            entries.Add(new { FullPath = gamePath, ModOffset = offset, ModSize = size, DatFile = "000000" });
        }

        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var ms = archive.CreateEntry("TTMPL.mpl").Open())
            using (var sw = new StreamWriter(ms, Encoding.UTF8))
                sw.Write(JsonSerializer.Serialize(new { SimpleModsList = entries }));

            using var ds = archive.CreateEntry("TTMPD.mpd").Open();
            data.Position = 0;
            data.CopyTo(ds);
        }

        var result = FontPackExtractor.Extract(path, _temp.Combine("out-" + Guid.NewGuid().ToString("N")));

        Assert.False(result.Success);
        Assert.Contains("readable SqPack block", result.Message);
    }

    [Fact]
    public void ExtractFolder_RefusesMissingRequiredFiles_AndAtlasLimitsExceeded()
    {
        var missingDir = _temp.CreateSubdirectory("missing-folder");
        File.WriteAllBytes(Path.Combine(missingDir, "axis_12.fdt"), [1, 2, 3]);

        var missingResult = FontPackExtractor.Extract(missingDir, _temp.Combine("out-missing"));
        Assert.False(missingResult.Success);
        Assert.Contains("missing", missingResult.Message, StringComparison.OrdinalIgnoreCase);

        var overInGame = _temp.CreateSubdirectory("over-ingame");
        foreach (var path in FontPackFiles.Required)
            File.WriteAllBytes(Path.Combine(overInGame, FontPackFiles.NameOf(path)), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(overInGame, "font8.tex"), [1, 2, 3]);

        var overInGameResult = FontPackExtractor.Extract(overInGame, _temp.Combine("out-ingame"));
        Assert.False(overInGameResult.Success);
        Assert.Contains("7", overInGameResult.Message);

        var overLobby = _temp.CreateSubdirectory("over-lobby");
        foreach (var path in FontPackFiles.Required)
            File.WriteAllBytes(Path.Combine(overLobby, FontPackFiles.NameOf(path)), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(overLobby, "font_lobby7.tex"), [1, 2, 3]);

        var overLobbyResult = FontPackExtractor.Extract(overLobby, _temp.Combine("out-lobby"));
        Assert.False(overLobbyResult.Success);
        Assert.Contains("lobby", overLobbyResult.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("6", overLobbyResult.Message);
    }

    private static (string Path, byte[] Bytes)[] ToyFiles()
    {
        var files = new (string, byte[])[FontPackFiles.Required.Count];
        for (var index = 0; index < files.Length; index++)
        {
            files[index] = (
                FontPackFiles.Required[index],
                [(byte)index, 0x5A, (byte)(index * 3), 0xC3]);
        }

        return files;
    }

    private static string Manifest(IEnumerable<(string Path, long Offset, long Size)> entries)
        => JsonSerializer.Serialize(new
        {
            SimpleModsList = entries.Select(static entry => new
            {
                Category = "Raw File Imports",
                FullPath = entry.Path,
                ModOffset = entry.Offset,
                ModSize = entry.Size,
                DatFile = "000000",
            }).ToArray(),
        });

    private static void WritePack(
        string path,
        IReadOnlyList<(string Path, byte[] Bytes)> files,
        string? manifest = null,
        bool writeManifest = true)
    {
        using var data = new MemoryStream();
        var entries = new List<(string Path, long Offset, long Size)>();
        foreach (var (filePath, bytes) in files)
        {
            var (offset, size) = SqPackTestWriter.WriteFile(data, bytes);
            entries.Add((filePath, offset, size));
        }

        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        if (writeManifest)
        {
            manifest ??= Manifest(entries);
            using var manifestStream = archive.CreateEntry("TTMPL.mpl").Open();
            using var writer = new StreamWriter(manifestStream, Encoding.UTF8);
            writer.Write(manifest);
        }

        using var dataStream = archive.CreateEntry("TTMPD.mpd").Open();
        data.Position = 0;
        data.CopyTo(dataStream);
    }

    private static Stream ToStream(string text) => new MemoryStream(Encoding.UTF8.GetBytes(text));

    [Fact]
    public void IsWithinDataBounds_RejectsOverflowingOffsetPlusSize()
    {
        Assert.True(FontPackExtractor.IsWithinDataBounds(10, 20, 30));
        Assert.False(FontPackExtractor.IsWithinDataBounds(long.MaxValue - 5, 10, 100));
        Assert.False(FontPackExtractor.IsWithinDataBounds(10, long.MaxValue, 100));
        Assert.False(FontPackExtractor.IsWithinDataBounds(-1, 10, 100));
        Assert.False(FontPackExtractor.IsWithinDataBounds(10, 0, 100));
    }

    [Fact]
    public void CopyToMemory_ThrowsWhenEntryExceedsMaxBytesCap()
    {
        using var input = new MemoryStream(new byte[32]);
        Assert.Throws<InvalidDataException>(() => FontPackExtractor.CopyToMemory(input, maxBytes: 16));
    }
}
