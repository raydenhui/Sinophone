using System.Text.RegularExpressions;
using Sinophone.Display;
using Sinophone.Localization;
using Sinophone.UI;

namespace Sinophone.Tests;

/// <summary>
/// Keeps <c>docs/component-coverage.md</c> mechanically synchronized with
/// <see cref="SurfaceRegistry"/>, <see cref="ComponentPresets"/>, <see cref="InterfaceStrings"/>,
/// and <see cref="SurfaceCoverageCatalog"/> so documentation never drifts from code.
/// </summary>
public partial class ComponentDocsSyncTests
{
    private const string MatrixBegin = "<!-- begin:master-matrix -->";
    private const string MatrixEnd = "<!-- end:master-matrix -->";

    [GeneratedRegex(@"<!--\s*surface:([A-Za-z0-9_]+)\s*-->", RegexOptions.CultureInvariant)]
    private static partial Regex SurfaceAnchorRegex();

    [Fact]
    public void MasterMatrix_MatchesEverySurfaceRegistryEntryPresetsModesAndLabelsInExactOrder()
    {
        var doc = LoadComponentCoverageDoc();
        var beginIdx = doc.IndexOf(MatrixBegin, StringComparison.Ordinal);
        var endIdx = doc.IndexOf(MatrixEnd, StringComparison.Ordinal);
        Assert.True(beginIdx >= 0, $"Missing {MatrixBegin} marker in docs/component-coverage.md.");
        Assert.True(endIdx > beginIdx, $"Missing {MatrixEnd} marker in docs/component-coverage.md.");

        var matrixBlock = doc[(beginIdx + MatrixBegin.Length)..endIdx];
        var dataRows = matrixBlock
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(static line => line.StartsWith('|'))
            .Skip(2) // header + separator
            .ToArray();

        Assert.Equal(SurfaceRegistry.All.Count, dataRows.Length);

        var presetConfigs = Enum.GetValues<ComponentPreset>()
            .ToDictionary(
                static preset => preset,
                static preset =>
                {
                    var cfg = new Configuration();
                    ComponentPresets.Apply(cfg, preset);
                    return cfg;
                });

        var en = InterfaceStrings.For(InterfaceLanguage.English);

        for (var i = 0; i < SurfaceRegistry.All.Count; i++)
        {
            var descriptor = SurfaceRegistry.All[i];
            var cells = ParseTableCells(dataRows[i]);
            Assert.Equal(11, cells.Length);

            var expectedCategory = CategoryLabel(en, descriptor.Category);
            var expectedGroup = descriptor.Group == SurfaceGroup.None ? "—" : GroupLabel(en, descriptor.Group);
            var expectedId = $"`{descriptor.Surface}`";
            var expectedComponent = SurfaceLabel(en, descriptor.Surface);
            var expectedModes = string.Join(", ", descriptor.AvailableModes().Select(ShortModeLabel));
            var expectedFullChinese = PresetModeCell(presetConfigs[ComponentPreset.FullChinese], descriptor.Surface);
            var expectedPluginSafe = PresetModeCell(presetConfigs[ComponentPreset.PluginSafe], descriptor.Surface);
            var expectedStoryOnly = PresetModeCell(presetConfigs[ComponentPreset.StoryOnly], descriptor.Surface);
            var expectedOverlayOnly = PresetModeCell(presetConfigs[ComponentPreset.OverlayOnly], descriptor.Surface);
            var expectedShowEnglish = ExpectedShowEnglishCell(descriptor);
            var expectedTier = descriptor.IsCompatibilitySensitive ? "Tier 1/2 (Sensitive)" : "Tier 3 (Safe)";

            Assert.Equal(expectedCategory, cells[0]);
            Assert.Equal(expectedGroup, cells[1]);
            Assert.Equal(expectedId, cells[2]);
            Assert.Equal(expectedComponent, cells[3]);
            Assert.Equal(expectedModes, cells[4]);
            Assert.Equal(expectedFullChinese, cells[5]);
            Assert.Equal(expectedPluginSafe, cells[6]);
            Assert.Equal(expectedStoryOnly, cells[7]);
            Assert.Equal(expectedOverlayOnly, cells[8]);
            Assert.Equal(expectedShowEnglish, cells[9]);
            Assert.Equal(expectedTier, cells[10]);
        }
    }

    [Fact]
    public void DetailedSections_CoverEverySurfaceInExactOrderWithRequiredFields()
    {
        var doc = LoadComponentCoverageDoc();
        Assert.Contains("## Display Modes & Presets", doc, StringComparison.Ordinal);
        Assert.Contains("## Show English Behavior", doc, StringComparison.Ordinal);
        Assert.Contains("## Master Component Matrix", doc, StringComparison.Ordinal);
        Assert.Contains("## Detailed Coverage by Category", doc, StringComparison.Ordinal);
        Assert.Contains("### Story & Dialogue", doc, StringComparison.Ordinal);
        Assert.Contains("### Names & World", doc, StringComparison.Ordinal);
        Assert.Contains("### UI & Systems", doc, StringComparison.Ordinal);
        Assert.Contains("## Sheet Ownership & Verification", doc, StringComparison.Ordinal);

        var matches = SurfaceAnchorRegex().Matches(doc);
        var foundNames = matches.Select(static m => m.Groups[1].Value).ToArray();
        var expectedNames = SurfaceRegistry.All.Select(static d => d.Surface.ToString()).ToArray();
        Assert.Equal(expectedNames, foundNames);

        var en = InterfaceStrings.For(InterfaceLanguage.English);
        var verificationIdx = doc.IndexOf("## Sheet Ownership & Verification", StringComparison.Ordinal);

        for (var i = 0; i < matches.Count; i++)
        {
            var descriptor = SurfaceRegistry.All[i];
            var start = matches[i].Index;
            var end = i + 1 < matches.Count ? matches[i + 1].Index : verificationIdx;
            var section = doc[start..end];

            var label = SurfaceLabel(en, descriptor.Surface);
            Assert.Contains($"#### {label} (`{descriptor.Surface}`)", section, StringComparison.Ordinal);
            Assert.Contains("- **Description:**", section, StringComparison.Ordinal);
            Assert.Contains("- **Game UI covered:**", section, StringComparison.Ordinal);
            Assert.Contains("- **What changes when enabled:**", section, StringComparison.Ordinal);
            Assert.Contains("- **Show English:**", section, StringComparison.Ordinal);

            // Catalog entry must also exist for every documented surface.
            Assert.True(SurfaceCoverageCatalog.TryGet(descriptor.Surface, out var catalogEntry));
            Assert.NotNull(catalogEntry);

            // BattleTalk's Show English section must explicitly note that it follows Talk.
            if (descriptor.Surface == TranslationSurface.BattleTalk)
                Assert.Contains("Talk", section, StringComparison.Ordinal);
        }
    }

    private static string LoadComponentCoverageDoc()
    {
        var repoRoot = RepoPaths.FindRepoRoot();
        var docPath = Path.Combine(repoRoot, "docs", "component-coverage.md");
        Assert.True(File.Exists(docPath), $"Expected docs/component-coverage.md at {docPath}.");
        return File.ReadAllText(docPath).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static string[] ParseTableCells(string row)
    {
        var trimmed = row.Trim().Trim('|');
        return trimmed.Split('|').Select(static cell => cell.Trim()).ToArray();
    }

    private static string ShortModeLabel(DisplayMode mode)
        => mode switch
        {
            DisplayMode.Off => "Off",
            DisplayMode.NativePage => "Full native",
            DisplayMode.InGameText => "Compatible native",
            DisplayMode.Overlay => "Overlay",
            _ => mode.ToString(),
        };

    private static string PresetModeCell(Configuration config, TranslationSurface surface)
        => ComponentPresets.IsSupersededInUi(config, surface)
            ? "Covered by full native"
            : ShortModeLabel(ComponentPresets.EffectiveUiMode(config, surface));

    private static string ExpectedShowEnglishCell(SurfaceDescriptor descriptor)
        => descriptor.Surface switch
        {
            TranslationSurface.Talk => "Yes (speaker name)",
            TranslationSurface.BattleTalk => "Follows Talk",
            _ => descriptor.SupportsShowEnglish ? "Yes" : "No",
        };

    private static string CategoryLabel(InterfaceStrings text, SurfaceCategory category)
        => SurfaceLabels.CategoryLabel(text, category);

    private static string GroupLabel(InterfaceStrings text, SurfaceGroup group)
        => SurfaceLabels.GroupLabel(text, group);

    private static string SurfaceLabel(InterfaceStrings text, TranslationSurface surface)
        => SurfaceLabels.SurfaceLabel(text, surface);
}
