extern alias Coverage;

using Coverage::Sinophone.Coverage;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Zero-drift contract tests binding <see cref="SurfaceRegistry"/>, <see cref="NativeComponent"/>,
/// <see cref="SurfaceCoverageCatalog"/>, <see cref="ComponentPresets"/>,
/// <see cref="DisplayModeResolver"/>, runtime handler constants, and <see cref="StaticAuditor"/>.
/// </summary>
public class ComponentCoverageContractTests
{
    [Fact]
    public void SurfaceRegistry_And_SurfaceCoverageCatalog_HaveExactOneToOneBijectionInOrder()
    {
        var allEnumValues = Enum.GetValues<TranslationSurface>();

        Assert.Equal(41, allEnumValues.Length);
        Assert.Equal(allEnumValues.Length, SurfaceRegistry.All.Count);
        Assert.Equal(SurfaceRegistry.All.Count, SurfaceCoverageCatalog.All.Count);

        for (var i = 0; i < SurfaceRegistry.All.Count; i++)
        {
            var descriptor = SurfaceRegistry.All[i];
            var entry = SurfaceCoverageCatalog.All[i];
            Assert.Equal(descriptor.Surface, entry.Surface);
            Assert.Same(entry, SurfaceCoverageCatalog.For(descriptor.Surface));
            Assert.False(string.IsNullOrWhiteSpace(entry.BriefDescription), descriptor.Surface.ToString());
            Assert.False(string.IsNullOrWhiteSpace(entry.InGameTextSummary), descriptor.Surface.ToString());
            Assert.False(string.IsNullOrWhiteSpace(entry.NativePageSummary), descriptor.Surface.ToString());
            Assert.False(string.IsNullOrWhiteSpace(entry.OverlaySummary), descriptor.Surface.ToString());
            Assert.False(string.IsNullOrWhiteSpace(entry.ShowEnglishOffBehavior), descriptor.Surface.ToString());
            Assert.False(string.IsNullOrWhiteSpace(entry.ShowEnglishOnBehavior), descriptor.Surface.ToString());
        }
    }

    [Fact]
    public void NativeComponent_HasExactBijectionWithSupportsPageSurfaces()
    {
        var allComponents = Enum.GetValues<NativeComponent>();
        var pageSurfaces = SurfaceRegistry.All.Where(static d => d.SupportsPage).ToArray();
        var nonPageSurfaces = SurfaceRegistry.All.Where(static d => !d.SupportsPage).ToArray();

        Assert.Equal(38, allComponents.Length);
        Assert.Equal(allComponents.Length, pageSurfaces.Length);
        Assert.All(pageSurfaces, static d => Assert.NotNull(d.PageComponent));
        Assert.All(nonPageSurfaces, static d => Assert.Null(d.PageComponent));

        var mapped = pageSurfaces.Select(static d => d.PageComponent!.Value).ToHashSet();
        Assert.Equal(allComponents.Length, mapped.Count);

        foreach (var component in allComponents)
        {
            var surface = NativeUiPolicy.SurfaceFor(component);
            Assert.NotNull(surface);
            Assert.Equal(component, SurfaceRegistry.For(surface.Value).PageComponent);
        }
    }

    [Fact]
    public void SurfaceCoverageCatalog_InGameTextMetadataMatchesSupportsInGameTextFlag()
    {
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var entry = SurfaceCoverageCatalog.For(descriptor.Surface);
            if (descriptor.SupportsInGameText)
            {
                Assert.NotEmpty(entry.InGameTextHandlers);
                Assert.NotEmpty(entry.InGameTextAddons);
                Assert.NotEmpty(entry.InGameTextSheets);
            }
            else
            {
                Assert.Empty(entry.InGameTextHandlers);
                Assert.Empty(entry.InGameTextAddons);
                Assert.Empty(entry.InGameTextSheets);
                Assert.False(entry.RequiresPostDrawRestore, $"{descriptor.Surface} does not support InGameText.");
            }
        }
    }

    [Fact]
    public void SupersededByPageSurface_LinksYieldCleanlyInResolverPresetsAndDevEnableAll()
    {
        var superseded = SurfaceRegistry.All
            .Where(static d => d.SupersededByPageSurface is not null)
            .ToArray();

        Assert.Equal(
            [TranslationSurface.Items, TranslationSurface.Menus, TranslationSurface.ChatLog],
            superseded.Select(static d => d.Surface).ToArray());

        foreach (var descriptor in superseded)
        {
            var siblingSurface = descriptor.SupersededByPageSurface!.Value;
            var sibling = SurfaceRegistry.For(siblingSurface);

            Assert.False(descriptor.SupportsPage);
            Assert.True(descriptor.SupportsInGameText);
            Assert.True(sibling.SupportsPage);
            Assert.False(sibling.SupportsInGameText);
            Assert.Null(sibling.SupersededByPageSurface);
            Assert.Equal(descriptor.Group, sibling.Group);
            Assert.NotEqual(SurfaceGroup.None, descriptor.Group);

            var config = new Configuration { Enabled = true, NativeUiEnabled = true };
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.InGameText;
            config.SurfaceSettingsFor(siblingSurface).Mode = DisplayMode.NativePage;

            Assert.True(ComponentPresets.IsSupersededInUi(config, descriptor.Surface));
            Assert.False(ComponentPresets.CanShowEnglish(config, descriptor.Surface));

            var decision = DisplayModeResolver.Resolve(
                config,
                descriptor.Surface,
                pageServed: true,
                fontAvailable: true,
                automationPluginInstalled: false,
                supersededByPage: true);
            Assert.Equal(DisplayMode.Off, decision.Mode);
        }

        // FullChinese sets superseded surfaces to Off and their siblings to NativePage, and round-trips.
        var fullChinese = new Configuration();
        ComponentPresets.Apply(fullChinese, ComponentPreset.FullChinese);
        Assert.Equal(ComponentPreset.FullChinese, ComponentPresets.DetectActivePreset(fullChinese));
        foreach (var descriptor in superseded)
        {
            Assert.Equal(DisplayMode.Off, fullChinese.SurfaceSettingsFor(descriptor.Surface).Mode);
            Assert.Equal(DisplayMode.NativePage, fullChinese.SurfaceSettingsFor(descriptor.SupersededByPageSurface!.Value).Mode);
        }

        // Dev EnableEveryComponent must never assign NativePage to a SupportsPage=false surface.
        var devConfig = new Configuration();
        devConfig.EnableEveryComponent();
        foreach (var descriptor in SurfaceRegistry.All)
        {
            if (!descriptor.SupportsPage)
                Assert.NotEqual(DisplayMode.NativePage, devConfig.SurfaceSettingsFor(descriptor.Surface).Mode);
        }
    }

    [Fact]
    public void RuntimeHandlerConstants_StaySyncedWithSurfaceCoverageCatalog()
    {
        var menuAddons = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.Menus).InGameTextAddons,
            StringComparer.Ordinal);
        foreach (var addon in MenuChromeTextPolicy.AllowedAddons)
            Assert.Contains(addon, menuAddons);

        var shopSheets = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.Shops).InGameTextSheets,
            StringComparer.Ordinal);
        foreach (var sheet in ShopLookup.ShopSheetNames)
            Assert.Contains(sheet, shopSheets);

        var collectibleSheets = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.MinionsAndPets).InGameTextSheets
                .Concat(SurfaceCoverageCatalog.For(TranslationSurface.CollectibleNames).InGameTextSheets),
            StringComparer.Ordinal);
        foreach (var sheet in CollectibleLookup.CollectibleSheetNames)
            Assert.Contains(sheet, collectibleSheets);

        var codexAddons = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.CodexAndNotes).InGameTextAddons,
            StringComparer.Ordinal);
        foreach (var addon in CodexTextPolicy.SupportedAddons)
            Assert.Contains(addon, codexAddons);

        var codexSheets = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.CodexAndNotes).InGameTextSheets,
            StringComparer.Ordinal);
        foreach (var sheet in CodexLookup.CodexSheetNames)
            Assert.Contains(sheet, codexSheets);
    }

    [Fact]
    public void ShowEnglish_FullMatrix_All41SurfacesAcrossAll4ModesAndOverrides()
    {
        DisplayMode[] modes = [DisplayMode.Off, DisplayMode.Overlay, DisplayMode.InGameText, DisplayMode.NativePage];

        foreach (var descriptor in SurfaceRegistry.All)
        {
            var entry = SurfaceCoverageCatalog.For(descriptor.Surface);
            if (descriptor.SupportsShowEnglish)
            {
                Assert.False(string.IsNullOrWhiteSpace(entry.ShowEnglishOnBehavior));
                Assert.DoesNotContain("Not applicable", entry.ShowEnglishOnBehavior, StringComparison.OrdinalIgnoreCase);
            }

            foreach (var mode in modes)
            {
                foreach (var nativeUiEnabled in new[] { false, true })
                {
                    var config = new Configuration
                    {
                        Enabled = true,
                        NativeUiEnabled = nativeUiEnabled,
                        PageAllSheets = false,
                        ShowSpeakerName = true,
                    };
                    foreach (var other in SurfaceRegistry.All)
                        config.SurfaceSettingsFor(other.Surface).Mode = DisplayMode.Off;

                    config.SurfaceSettingsFor(descriptor.Surface).Mode = mode;

                    var expected = descriptor.SupportsShowEnglish
                                   && mode != DisplayMode.Off
                                   && (mode != DisplayMode.NativePage
                                       || nativeUiEnabled
                                       || descriptor.SupportsInGameText
                                       || descriptor.SupportsOverlay);

                    Assert.Equal(expected, ComponentPresets.CanShowEnglish(config, descriptor.Surface));

                    // PageAllSheets=true always disables the ShowEnglish checkbox.
                    config.PageAllSheets = true;
                    Assert.False(ComponentPresets.CanShowEnglish(config, descriptor.Surface));

                    // Enabled=false always disables the ShowEnglish checkbox.
                    config.PageAllSheets = false;
                    config.Enabled = false;
                    Assert.False(ComponentPresets.CanShowEnglish(config, descriptor.Surface));
                }
            }
        }
    }

    [Fact]
    public void StaticAuditor_PassesWithZeroErrorsAcrossAll41Surfaces()
    {
        var report = StaticAuditor.Run();

        Assert.Empty(report.Errors);
        Assert.Empty(report.Warnings);
        Assert.Equal(41, report.Surfaces.Count);
        Assert.Equal(38, report.TotalPageComponents);
        Assert.Equal(24, report.TotalInGameTextSurfaces);
        Assert.Equal(3, report.TotalOverlaySurfaces);
        Assert.Equal(3, report.TotalSupersededSurfaces);
    }

    [Fact]
    public void StaticAuditor_MatchesCoverageBaselineStaticAuditCounts()
    {
        var baselinePath = Path.Combine(
            RepoPaths.FindRepoRoot(),
            "tools",
            "Sinophone.Coverage",
            "coverage-baseline.json");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(baselinePath));
        var audit = doc.RootElement.GetProperty("StaticAudit");

        var report = StaticAuditor.Run();
        Assert.Equal(audit.GetProperty("TotalSurfaces").GetInt32(), report.Surfaces.Count);
        Assert.Equal(audit.GetProperty("TotalPageComponents").GetInt32(), report.TotalPageComponents);
        Assert.Equal(audit.GetProperty("TotalInGameTextSurfaces").GetInt32(), report.TotalInGameTextSurfaces);
        Assert.Equal(audit.GetProperty("TotalOverlaySurfaces").GetInt32(), report.TotalOverlaySurfaces);
        Assert.Equal(audit.GetProperty("TotalSupersededSurfaces").GetInt32(), report.TotalSupersededSurfaces);
        Assert.Equal(audit.GetProperty("TotalStaticSheetRules").GetInt32(), report.TotalStaticSheetRules);
        Assert.Equal(audit.GetProperty("ErrorCount").GetInt32(), report.Errors.Count);
    }

    [Fact]
    public void Plugin_NeedsSurfaceLookup_MatchesEverySurfaceLookupBackedInGameTextSurface()
    {
        HashSet<TranslationSurface> storeOnlyInGameSurfaces =
        [
            TranslationSurface.Talk,
            TranslationSurface.Subtitle,
            TranslationSurface.ChatBubbles,
            TranslationSurface.BattleTalk,
            TranslationSurface.Selection,
            TranslationSurface.Nameplates,
        ];

        foreach (var descriptor in SurfaceRegistry.All.Where(static d => d.SupportsInGameText))
        {
            var config = new Configuration
            {
                Enabled = true,
                NativeUiEnabled = false,
                PageAllSheets = false,
            };
            foreach (var other in SurfaceRegistry.All)
                config.SurfaceSettingsFor(other.Surface).Mode = DisplayMode.Off;

            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.InGameText;

            var expected = !storeOnlyInGameSurfaces.Contains(descriptor.Surface);
            Assert.Equal(expected, Plugin.NeedsSurfaceLookup(config));
        }
    }
}
