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
    public void Analyze_FlagsLatinOnlyInGameDecorativeFamiliesLikeAtmoOmenPacks()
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
    [InlineData("SinophoneCJK-SC.json", "Source Han Sans SC")]
    [InlineData("SinophoneCJK-TC.json", "Source Han Sans TC")]
    public void Presets_UseDirectWriteForEveryRequiredFaceAndCoverCjkTextSlots(
        string fileName,
        string expectedFontName)
    {
        var presetPath = Path.Combine(FindRepoRoot(), "tools", "fontpack", fileName);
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
            var isAxis = table.StartsWith("axis_", StringComparison.OrdinalIgnoreCase);
            var hasDirectWrite = false;
            var hasGamePua = false;

            foreach (var element in elements.EnumerateArray())
            {
                var renderer = element.GetProperty("renderer").GetInt32();
                var ranges = element.GetProperty("wrapModifiers").GetProperty("codepoints")
                    .EnumerateArray()
                    .Select(static pair => (Start: pair[0].GetInt32(), End: pair[1].GetInt32()))
                    .ToArray();

                // ElementSourceEnum: 0=Empty, 1=Game, 2=DirectWrite, 3=FreeType, 4=GlyphImages.
                // AXIS_* faces include a Game-renderer element solely for FFXIV's 0xE000-0xE0FF
                // Private Use Area UI icons (HQ, Gil, party numbers, etc.) so they do not render
                // as the missing-glyph mark '='. Every other element must use DirectWrite.
                if (renderer == 1)
                {
                    Assert.True(isAxis, $"{fileName} face {table} must not use Game renderer.");
                    Assert.All(ranges, static r => Assert.True(r.Start >= 0xE000 && r.End <= 0xE0FF));
                    hasGamePua = true;
                    continue;
                }

                Assert.Equal(2, renderer);
                Assert.Equal(expectedFontName, element.GetProperty("lookup").GetProperty("name").GetString());
                hasDirectWrite = true;

                if (kind == FontFileKind.TextTable)
                {
                    Assert.Contains(ranges, static r => r.Start <= 0x4E00 && r.End >= 0x9FFF);
                }
                else
                {
                    // Digit-only tables (including 90px Jupiter_90) must stay restricted to ASCII
                    // so they do not bloat the atlas past the game's texture limit.
                    Assert.Contains(ranges, static r => r.Start <= '0' && r.End >= '9');
                    Assert.DoesNotContain(ranges, static r => r.End >= 0x4E00);
                }
            }

            Assert.True(hasDirectWrite, $"{fileName} face {table} has no DirectWrite element.");
            if (isAxis)
                Assert.True(hasGamePua, $"{fileName} face {table} is missing the 0xE000-0xE0FF game icon element.");
        }
    }

    [Fact]
    public void Presets_MatchMetricsBetweenSimplifiedAndTraditional()
    {
        var root = FindRepoRoot();
        var sc = File.ReadAllText(Path.Combine(root, "tools", "fontpack", "SinophoneCJK-SC.json"));
        var tc = File.ReadAllText(Path.Combine(root, "tools", "fontpack", "SinophoneCJK-TC.json"));

        Assert.Equal(sc.Replace("Source Han Sans SC", "Source Han Sans TC", StringComparison.Ordinal), tc);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Sinophone.sln")))
                return dir.FullName;

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Sinophone.sln from test output directory.");
    }
}
