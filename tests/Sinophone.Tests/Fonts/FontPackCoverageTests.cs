using System.Text.Json;

using Sinophone.Fonts;

namespace Sinophone.Tests;

/// <summary>
/// CJK table coverage checks and validation of the FontEditor presets used to build the
/// Sinophone CJK font packs.
/// </summary>
public class FontPackCoverageTests
{
    [Theory]
    [InlineData("common/font/font1.tex", FontFileKind.Texture)]
    [InlineData("common/font/font_lobby3.tex", FontFileKind.Texture)]
    [InlineData("common/font/axis_18.fdt", FontFileKind.TextTable)]
    [InlineData("common/font/jupiter_46.fdt", FontFileKind.TextTable)]
    [InlineData("common/font/miedingermid_36_lobby.fdt", FontFileKind.TextTable)]
    [InlineData("common/font/trumpgothic_68.fdt", FontFileKind.TextTable)]
    [InlineData("common/font/jupiter_45.fdt", FontFileKind.DigitTable)]
    [InlineData("common/font/jupiter_90_lobby.fdt", FontFileKind.DigitTable)]
    [InlineData("common/font/meidinger_16.fdt", FontFileKind.DigitTable)]
    [InlineData("common/font/meidinger_40_lobby.fdt", FontFileKind.DigitTable)]
    public void Classify_SeparatesTexturesTextTablesAndDigitTables(string gamePath, FontFileKind expected)
        => Assert.Equal(expected, FontPackCoverage.Classify(gamePath));

    [Fact]
    public void Analyze_PassesAFullCjkPackWithSmallDigitTables()
    {
        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in FontPackFiles.Required)
        {
            sizes[path] = FontPackCoverage.Classify(path) switch
            {
                FontFileKind.Texture => 67_108_944,
                FontFileKind.DigitTable => 384,
                _ => 420_000,
            };
        }

        var report = FontPackCoverage.Analyze(sizes);

        Assert.False(report.HasSmallTables);
        Assert.False(report.HasSmallInGameTables);
        Assert.Equal(0, report.SmallTableCount);
        Assert.Empty(report.SmallInGameFamilies);
        Assert.Empty(report.SmallLobbyFamilies);
    }

    [Fact]
    public void Analyze_FlagsLatinOnlyInGameDecorativeFamilies()
    {
        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            ["common/font/axis_12.fdt"] = 461_456,
            ["common/font/axis_18.fdt"] = 461_776,
            ["common/font/jupiter_16.fdt"] = 19_712,
            ["common/font/jupiter_16_lobby.fdt"] = 354_208,
            ["common/font/jupiter_45.fdt"] = 256,
            ["common/font/jupiter_45_lobby.fdt"] = 256,
            ["common/font/jupiter_46.fdt"] = 31_200,
            ["common/font/jupiter_46_lobby.fdt"] = 365_696,
            ["common/font/meidinger_40.fdt"] = 384,
            ["common/font/meidinger_40_lobby.fdt"] = 384,
            ["common/font/miedingermid_36.fdt"] = 36_320,
            ["common/font/miedingermid_36_lobby.fdt"] = 370_800,
            ["common/font/trumpgothic_68.fdt"] = 10_304,
            ["common/font/trumpgothic_68_lobby.fdt"] = 344_800,
            ["common/font/font1.tex"] = 67_108_944,
        };

        var report = FontPackCoverage.Analyze(sizes);

        Assert.True(report.HasSmallTables);
        Assert.True(report.HasSmallInGameTables);
        Assert.Equal(4, report.SmallTableCount);
        Assert.Equal(["jupiter", "miedingermid", "trumpgothic"], report.SmallInGameFamilies);
        Assert.Empty(report.SmallLobbyFamilies);
    }

    [Fact]
    public void Analyze_FlagsEmptyDigitTableAndSmallLobbyTablesSeparately()
    {
        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            ["common/font/meidinger_40.fdt"] = 0,
            ["common/font/trumpgothic_68_lobby.fdt"] = 8_000,
        };

        var report = FontPackCoverage.Analyze(sizes);

        Assert.Equal(2, report.SmallTableCount);
        Assert.Equal(["meidinger"], report.SmallInGameFamilies);
        Assert.Equal(["trumpgothic"], report.SmallLobbyFamilies);
    }

    [Theory]
    [InlineData("common/font/axis_18.fdt", "axis")]
    [InlineData("common/font/font1.tex", "font1")]
    [InlineData("common/font/font_lobby2.tex", "font")]
    public void FamilyOf_ExtractsPrefixBeforeUnderscoreOrStemWithoutUnderscore(string gamePath, string expected)
        => Assert.Equal(expected, FontPackCoverage.FamilyOf(gamePath));

    [Fact]
    public void AnalyzePaths_TreatsMissingFilesAsZeroSize_AndAnalyzeFolderReadsDiskSizes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sinophone-cov-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var bigFile = Path.Combine(dir, "axis_12.fdt");
            var smallFile = Path.Combine(dir, "jupiter_16.fdt");
            File.WriteAllBytes(bigFile, new byte[FontPackCoverage.CjkTableFloor]);
            File.WriteAllBytes(smallFile, new byte[1024]);

            var fromPaths = FontPackCoverage.AnalyzePaths(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["common/font/axis_12.fdt"] = bigFile,
                ["common/font/jupiter_16.fdt"] = Path.Combine(dir, "missing.fdt"),
            });
            Assert.Equal(1, fromPaths.SmallTableCount);
            Assert.Equal(0, fromPaths.Files.Single(f => f.FileName == "jupiter_16.fdt").Size);
            Assert.Equal(["jupiter"], fromPaths.SmallInGameFamilies);

            var fromFolder = FontPackCoverage.AnalyzeFolder(dir);
            Assert.Equal(2, fromFolder.Files.Count);
            Assert.Equal(1, fromFolder.SmallTableCount);
            Assert.Equal(["jupiter"], fromFolder.SmallInGameFamilies);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("SinophoneCJK.json", "Source Han Sans TC")]
    public void Presets_UseDirectWriteForEveryRequiredFaceAndCoverCjkTextSlots(
        string fileName,
        string expectedFontName)
    {
        var presetPath = Path.Combine(RepoPaths.FindRepoRoot(), "tools", "fontpack", fileName);
        using var document = JsonDocument.Parse(File.ReadAllText(presetPath));
        var faces = document.RootElement.GetProperty("faces");

        var byName = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var face in faces.EnumerateArray())
            byName[face.GetProperty("name").GetString()!] = face;

        var requiredTables = FontPackFiles.Required
            .Where(static path => path.EndsWith(".fdt", StringComparison.Ordinal))
            .Select(static path => Path.GetFileNameWithoutExtension(FontPackFiles.NameOf(path)))
            .ToArray();

        foreach (var table in requiredTables)
        {
            Assert.True(byName.ContainsKey(table), $"{fileName} is missing face {table}.");
            var elements = byName[table].GetProperty("elements");
            Assert.True(elements.GetArrayLength() > 0, $"{fileName} face {table} has no elements.");

            var kind = FontPackCoverage.Classify($"common/font/{table}.fdt");
            var hasGameBase = false;
            var hasDirectWriteCjk = false;

            foreach (var element in elements.EnumerateArray())
            {
                var renderer = element.GetProperty("renderer").GetInt32();
                var ranges = element.GetProperty("wrapModifiers").GetProperty("codepoints")
                    .EnumerateArray()
                    .Select(static pair => (Start: pair[0].GetInt32(), End: pair[1].GetInt32()))
                    .ToArray();

                // ElementSourceEnum: 0=Empty, 1=Game, 2=DirectWrite, 3=FreeType, 4=GlyphImages.
                // Each face uses the official Game font as its base for English, numbers, metrics,
                // and PUA UI icons; text faces layer Source Han Sans (DirectWrite) for CJK glyphs.
                if (renderer == 1)
                {
                    hasGameBase = true;
                    continue;
                }

                Assert.Equal(2, renderer);
                Assert.Equal(expectedFontName, element.GetProperty("lookup").GetProperty("name").GetString());
                Assert.Equal(FontFileKind.TextTable, kind);
                Assert.Contains(ranges, static r => r.Start <= 0x3400 && r.End >= 0x4DBF);
                Assert.Contains(ranges, static r => r.Start <= 0x4E00 && r.End >= 0x9FFF);
                Assert.Contains(ranges, static r => r.Start <= 0xF900 && r.End >= 0xFAFF);
                Assert.Contains(ranges, static r => r.Start <= 0xFFE0 && r.End >= 0xFFE6);
                Assert.DoesNotContain(ranges, static r => r.Start <= '9' && r.End >= '0');
                Assert.DoesNotContain(ranges, static r => r.Start <= 0xE0FF && r.End >= 0xE000);
                hasDirectWriteCjk = true;
            }

            Assert.True(hasGameBase, $"{fileName} face {table} is missing its official Game font base element.");
            if (kind == FontFileKind.TextTable)
                Assert.True(hasDirectWriteCjk, $"{fileName} face {table} is missing its Source Han Sans CJK element.");
            else
                Assert.False(hasDirectWriteCjk, $"{fileName} digit face {table} must not include CJK DirectWrite glyphs.");
        }
    }

    [Theory]
    [InlineData('A', 0x41u)]
    [InlineData(0x00E9, 0xC3A9u)]       // 2-byte UTF-8: é
    [InlineData('這', 0xE98099u)]       // 3-byte UTF-8: 這
    [InlineData(0x20000, 0xF0A08080u)]  // 4-byte UTF-8: CJK Ext B
    public void EncodeFdtUtf8Value_PacksUtf8BytesBigEndian(int codePoint, uint expected)
        => Assert.Equal(expected, FontPackCoverage.EncodeFdtUtf8Value(codePoint));

    [Fact]
    public void TryReadFdtGlyphs_And_FindMissingSampleGlyphs_ParseSyntheticFdtAndRejectCorruptInput()
    {
        var sample = "這是中文。";
        var encoded = sample.EnumerateRunes()
            .Select(static r => FontPackCoverage.EncodeFdtUtf8Value(r.Value))
            .ToArray();
        var fdt = BuildSyntheticFdt(encoded);

        Assert.True(FontPackCoverage.TryReadFdtGlyphs(fdt, out var glyphs));
        Assert.Equal(encoded.Length, glyphs.Count);
        Assert.Empty(FontPackCoverage.FindMissingSampleGlyphs(glyphs, sample));

        var missing = FontPackCoverage.FindMissingSampleGlyphs(glyphs, sample + "龍龍");
        Assert.Equal(["龍"], missing);

        // Bad magic
        var badMagic = (byte[])fdt.Clone();
        badMagic[0] = (byte)'X';
        Assert.False(FontPackCoverage.TryReadFdtGlyphs(badMagic, out _));

        // Bad table magic
        var badTable = (byte[])fdt.Clone();
        badTable[0x20] = (byte)'X';
        Assert.False(FontPackCoverage.TryReadFdtGlyphs(badTable, out _));

        // Truncated entry data
        Assert.False(FontPackCoverage.TryReadFdtGlyphs(fdt.AsSpan(0, fdt.Length - 1), out _));
        Assert.False(FontPackCoverage.TryReadFdtGlyphs([], out _));
    }

    private static byte[] BuildSyntheticFdt(IReadOnlyList<uint> utf8Values)
    {
        const int fileHeaderSize = 0x20;
        const int tableHeaderSize = 0x20;
        const int entrySize = 0x10;
        var buffer = new byte[fileHeaderSize + tableHeaderSize + utf8Values.Count * entrySize];
        "fcsv0100"u8.CopyTo(buffer.AsSpan(0, 8));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8, 4), fileHeaderSize);
        "fthd"u8.CopyTo(buffer.AsSpan(fileHeaderSize, 4));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(fileHeaderSize + 4, 4), (uint)utf8Values.Count);
        for (var i = 0; i < utf8Values.Count; i++)
        {
            var offset = fileHeaderSize + tableHeaderSize + i * entrySize;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset, 4), utf8Values[i]);
        }

        return buffer;
    }
}
