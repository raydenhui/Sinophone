using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Sinophone.Fonts;

namespace Sinophone.Tests;

public class FontPackExtractorTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "sinophone-ext-" + Guid.NewGuid().ToString("N"));

    public FontPackExtractorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void TryReadPackName_ReadsUtf8BomAndTrimsWhitespace()
    {
        var path = Path.Combine(_root, "bom.ttmp2");
        WriteManifestZip(path, "\uFEFF{\"Name\": \"  Sinophone CJK  \"}", includeData: false);

        Assert.Equal("Sinophone CJK", FontPackExtractor.TryReadPackName(path));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Name\": \"   \"}")]
    [InlineData("{\"Name\": 123}")]
    [InlineData("[]")]
    public void TryReadPackName_ReturnsNullForMissingBlankOrNonStringName(string manifestJson)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".ttmp2");
        WriteManifestZip(path, manifestJson, includeData: false);

        Assert.Null(FontPackExtractor.TryReadPackName(path));
    }

    [Fact]
    public void TryReadPackName_ReturnsNullForInvalidZipOrMissingManifest()
    {
        var corrupt = Path.Combine(_root, "corrupt.ttmp2");
        File.WriteAllText(corrupt, "not a zip");
        Assert.Null(FontPackExtractor.TryReadPackName(corrupt));

        var noManifest = Path.Combine(_root, "nomanifest.ttmp2");
        using (var archive = ZipFile.Open(noManifest, ZipArchiveMode.Create))
        {
            using var entry = archive.CreateEntry("other.txt").Open();
            entry.Write("hi"u8);
        }

        Assert.Null(FontPackExtractor.TryReadPackName(noManifest));
    }

    [Fact]
    public void Extract_FailsWhenTtmp2HasNoDataFile()
    {
        var path = Path.Combine(_root, "nompd.ttmp2");
        var entries = FontPackFiles.Required
            .Select(p => new { FullPath = p, ModOffset = 0L, ModSize = 64L, DatFile = "000000" })
            .ToArray();
        WriteManifestZip(path, JsonSerializer.Serialize(new { SimpleModsList = entries }), includeData: false);

        var result = FontPackExtractor.Extract(path, Path.Combine(_root, "out"));

        Assert.False(result.Success);
        Assert.Contains(FontPackExtractor.DataEntryName, result.Message);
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
        var path = Path.Combine(_root, $"badhdr-{fileType}-{rawFileSize}-{numberOfBlocks}-{headerSize}.ttmp2");
        using var data = new MemoryStream();
        var entries = new List<object>();

        // First required file gets a crafted corrupt header; remaining files are valid.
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

        var result = FontPackExtractor.Extract(path, Path.Combine(_root, "out-" + Guid.NewGuid().ToString("N")));

        Assert.False(result.Success);
        Assert.Contains("readable SqPack block", result.Message);
    }

    [Fact]
    public void ExtractFolder_RefusesMissingRequiredFiles_AndAtlasLimitsExceeded()
    {
        // Missing non-CN required files lists missing count.
        var missingDir = Path.Combine(_root, "missing-folder");
        Directory.CreateDirectory(missingDir);
        File.WriteAllBytes(Path.Combine(missingDir, "axis_12.fdt"), [1, 2, 3]);

        var missingResult = FontPackExtractor.Extract(missingDir, Path.Combine(_root, "out-missing"));
        Assert.False(missingResult.Success);
        Assert.Contains("missing", missingResult.Message, StringComparison.OrdinalIgnoreCase);

        // Exceeding in-game 7 atlas limit (font8.tex).
        var overInGame = Path.Combine(_root, "over-ingame");
        Directory.CreateDirectory(overInGame);
        foreach (var path in FontPackFiles.Required)
            File.WriteAllBytes(Path.Combine(overInGame, FontPackFiles.NameOf(path)), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(overInGame, "font8.tex"), [1, 2, 3]);

        var overInGameResult = FontPackExtractor.Extract(overInGame, Path.Combine(_root, "out-ingame"));
        Assert.False(overInGameResult.Success);
        Assert.Contains("7", overInGameResult.Message);

        // Exceeding lobby 6 atlas limit (font_lobby7.tex).
        var overLobby = Path.Combine(_root, "over-lobby");
        Directory.CreateDirectory(overLobby);
        foreach (var path in FontPackFiles.Required)
            File.WriteAllBytes(Path.Combine(overLobby, FontPackFiles.NameOf(path)), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(overLobby, "font_lobby7.tex"), [1, 2, 3]);

        var overLobbyResult = FontPackExtractor.Extract(overLobby, Path.Combine(_root, "out-lobby"));
        Assert.False(overLobbyResult.Success);
        Assert.Contains("lobby", overLobbyResult.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("6", overLobbyResult.Message);
    }

    private static void WriteManifestZip(string path, string manifestContent, bool includeData)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var entry = archive.CreateEntry("TTMPL.mpl").Open())
        {
            var bytes = Encoding.UTF8.GetBytes(manifestContent);
            entry.Write(bytes);
        }

        if (includeData)
        {
            using var data = archive.CreateEntry("TTMPD.mpd").Open();
            data.Write([1, 2, 3]);
        }
    }
}
