using System.Text;
using System.Text.Json;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Coverage;

/// <summary>Static metadata summary for a single <see cref="TranslationSurface"/>.</summary>
internal sealed record StaticSurfaceAudit(
    TranslationSurface Surface,
    SurfaceCategory Category,
    SurfaceGroup Group,
    NativeComponent? PageComponent,
    TranslationSurface? SupersededByPageSurface,
    bool SupportsPage,
    bool SupportsInGameText,
    bool SupportsOverlay,
    bool IsStoryPage,
    bool IsCompatibilitySensitive,
    bool SupportsShowEnglish,
    bool SupportsBilingualPage,
    DisplayMode FullChineseMode,
    DisplayMode PluginSafeMode,
    DisplayMode StoryOnlyMode,
    DisplayMode OverlayOnlyMode,
    string[] NativePageSheets,
    string[] SlotSplitSheets,
    string[] RowFilteredSheets,
    string[] BilingualSheets,
    string[] ScriptRoots,
    string[] InGameTextHandlers,
    string[] InGameTextAddons,
    string[] InGameTextSheets,
    bool RequiresPostDrawRestore,
    int EffectivePageSheetCount);

/// <summary>Result of the offline, zero-data static coverage and contract audit.</summary>
internal sealed record StaticAuditReport(
    IReadOnlyList<StaticSurfaceAudit> Surfaces,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    int TotalPageComponents,
    int TotalInGameTextSurfaces,
    int TotalOverlaySurfaces,
    int TotalSupersededSurfaces,
    int TotalStaticSheetRules);

/// <summary>
/// Offline, zero-data auditor that validates every <see cref="TranslationSurface"/> across
/// <see cref="SurfaceRegistry"/>, <see cref="NativeUiPolicy"/>, <see cref="NativeProtection"/>,
/// <see cref="ComponentPresets"/>, <see cref="RawExdTranslationLoader"/>, and
/// <see cref="SurfaceCoverageCatalog"/>.
/// </summary>
internal static class StaticAuditor
{
    /// <summary>
    /// Cross-component sheets legitimately read in Compatible Native mode by another surface's
    /// handler (for example <c>QuestLookup</c> reads <c>Leve</c> titles/descriptions for Journal
    /// and <c>MenuLookup</c> reads <c>ClassJob</c>/<c>BaseParam</c>/<c>BeastTribe</c> on Character).
    /// </summary>
    private static readonly Dictionary<TranslationSurface, HashSet<string>> AllowedCrossComponentInGameSheets =
        new()
        {
            [TranslationSurface.Quests] = new(["Leve", "PlaceName", "Addon"], StringComparer.Ordinal),
            [TranslationSurface.QuestDetails] = new(
                ["Leve", "InstanceContentTextData", "MassivePcContentTextData", "PublicContentTextData", "WKSMissionText", "Addon"],
                StringComparer.Ordinal),
            [TranslationSurface.Interactables] = new(["GatheringPointName"], StringComparer.Ordinal),
            [TranslationSurface.Menus] = new(
                ["ClassJob", "BaseParam", "BeastTribe", "LogFilter", "LogKind"],
                StringComparer.Ordinal),
            [TranslationSurface.Talk] = new(["GoldSaucerTalk", "FateEvent", "ContentTalk"], StringComparer.Ordinal),
            [TranslationSurface.Selection] = new(
                ["Addon", "Error", "Lobby", "InclusionShopCategory", "TopicSelect", "SpecialShop", "GilShop", "CollectablesShop", "FccShop", "DisposalShop", "ChocoboTaxiStand"],
                StringComparer.Ordinal),
            [TranslationSurface.CodexAndNotes] = new(["Addon"], StringComparer.Ordinal),
        };

    public static StaticAuditReport Run()
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var surfaces = new List<StaticSurfaceAudit>(SurfaceRegistry.All.Count);

        var allSurfaceEnums = Enum.GetValues<TranslationSurface>();
        var allPageComponents = Enum.GetValues<NativeComponent>();
        var rulesByComponent = BuildRulesByComponent();
        var scriptRootsByComponent = BuildScriptRootsByComponent();

        ValidateRegistryBijection(allSurfaceEnums, errors);

        var mappedComponents = new HashSet<NativeComponent>();
        var presetFullChinese = BuildPresetConfig(ComponentPreset.FullChinese);
        var presetPluginSafe = BuildPresetConfig(ComponentPreset.PluginSafe);
        var presetStoryOnly = BuildPresetConfig(ComponentPreset.StoryOnly);
        var presetOverlayOnly = BuildPresetConfig(ComponentPreset.OverlayOnly);

        ValidatePolicyRules(errors);

        foreach (var descriptor in SurfaceRegistry.All)
        {
            var audit = AuditSurface(
                descriptor,
                mappedComponents,
                rulesByComponent,
                scriptRootsByComponent,
                presetFullChinese,
                presetPluginSafe,
                presetStoryOnly,
                presetOverlayOnly,
                errors,
                warnings);
            if (audit is not null)
                surfaces.Add(audit);
        }

        foreach (var comp in allPageComponents)
        {
            if (!mappedComponents.Contains(comp))
                errors.Add($"NativeComponent.{comp} is not referenced by any SupportsPage surface in SurfaceRegistry.");
        }

        ValidatePresetRoundTrip(ComponentPreset.FullChinese, presetFullChinese, errors);
        ValidatePresetRoundTrip(ComponentPreset.PluginSafe, presetPluginSafe, errors);
        ValidatePresetRoundTrip(ComponentPreset.StoryOnly, presetStoryOnly, errors);
        ValidatePresetRoundTrip(ComponentPreset.OverlayOnly, presetOverlayOnly, errors);
        ValidateRuntimeConstantsAgainstCatalog(errors);
        ValidateRawSheetSpecs(errors);

        return new StaticAuditReport(
            Surfaces: surfaces,
            Errors: errors,
            Warnings: warnings,
            TotalPageComponents: allPageComponents.Length,
            TotalInGameTextSurfaces: surfaces.Count(static s => s.SupportsInGameText),
            TotalOverlaySurfaces: surfaces.Count(static s => s.SupportsOverlay),
            TotalSupersededSurfaces: surfaces.Count(static s => s.SupersededByPageSurface is not null),
            TotalStaticSheetRules: NativeUiPolicy.Rules.Count);
    }

    private static void ValidateRegistryBijection(TranslationSurface[] allSurfaceEnums, List<string> errors)
    {
        if (SurfaceRegistry.All.Count != allSurfaceEnums.Length)
        {
            errors.Add(
                $"SurfaceRegistry.All count ({SurfaceRegistry.All.Count}) != TranslationSurface enum count ({allSurfaceEnums.Length}).");
        }

        if (SurfaceCoverageCatalog.All.Count != SurfaceRegistry.All.Count)
        {
            errors.Add(
                $"SurfaceCoverageCatalog.All count ({SurfaceCoverageCatalog.All.Count}) != SurfaceRegistry.All count ({SurfaceRegistry.All.Count}).");
            return;
        }

        for (var i = 0; i < SurfaceRegistry.All.Count; i++)
        {
            if (SurfaceCoverageCatalog.All[i].Surface != SurfaceRegistry.All[i].Surface)
            {
                errors.Add(
                    $"SurfaceCoverageCatalog order mismatch at index {i}: expected {SurfaceRegistry.All[i].Surface}, got {SurfaceCoverageCatalog.All[i].Surface}.");
            }
        }
    }

    private static void ValidatePolicyRules(List<string> errors)
    {
        var seenRuleSheets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in NativeUiPolicy.Rules)
        {
            if (!seenRuleSheets.Add(rule.Sheet))
                errors.Add($"Duplicate NativeUiPolicy rule for sheet '{rule.Sheet}'.");

            if (NativeProtection.Default.IsBlockedSheet(rule.Sheet))
                errors.Add($"Dead NativeUiPolicy rule: sheet '{rule.Sheet}' is blocked by NativeProtection.Default.");

            if (rule.Components.Length == 0)
                errors.Add($"NativeUiPolicy rule '{rule.Sheet}' has zero owner components.");

            ValidateSlotGroups(rule, errors);
            ValidateBilingualRule(rule, errors);
        }
    }

    private static StaticSurfaceAudit? AuditSurface(
        SurfaceDescriptor descriptor,
        HashSet<NativeComponent> mappedComponents,
        Dictionary<NativeComponent, List<NativeSheetRule>> rulesByComponent,
        Dictionary<NativeComponent, List<string>> scriptRootsByComponent,
        Configuration presetFullChinese,
        Configuration presetPluginSafe,
        Configuration presetStoryOnly,
        Configuration presetOverlayOnly,
        List<string> errors,
        List<string> warnings)
    {
        var surface = descriptor.Surface;

        if (descriptor.SupportsPage)
        {
            if (descriptor.PageComponent is null)
            {
                errors.Add($"{surface}: SupportsPage=true but PageComponent is null.");
            }
            else
            {
                var comp = descriptor.PageComponent.Value;
                if (!mappedComponents.Add(comp))
                    errors.Add($"{surface}: duplicate PageComponent {comp}.");

                if (NativeUiPolicy.SurfaceFor(comp) != surface)
                    errors.Add($"{surface}: NativeUiPolicy.SurfaceFor({comp}) returned {NativeUiPolicy.SurfaceFor(comp)}.");

                if (comp != NativeComponent.Others)
                {
                    var primary = NativeUiPolicy.PrimarySheet(comp);
                    if (string.IsNullOrEmpty(primary))
                    {
                        errors.Add($"{surface} ({comp}): PrimarySheet is empty.");
                    }
                    else
                    {
                        var primaryRule = NativeUiPolicy.RuleFor(primary);
                        if (primaryRule is null || !primaryRule.Components.Contains(comp))
                            errors.Add($"{surface} ({comp}): PrimarySheet '{primary}' is not owned by {comp} in NativeUiPolicy.Rules.");
                    }

                    var ownedRules = rulesByComponent.GetValueOrDefault(comp) ?? [];
                    if (ownedRules.Count == 0)
                        errors.Add($"{surface} ({comp}): SupportsPage=true but owns 0 static rules in NativeUiPolicy.Rules.");
                }
            }
        }
        else if (descriptor.PageComponent is not null)
        {
            errors.Add($"{surface}: SupportsPage=false but PageComponent is {descriptor.PageComponent}.");
        }

        if (descriptor.SupersededByPageSurface is { } siblingSurface)
        {
            if (descriptor.SupportsPage)
                errors.Add($"{surface}: SupersededByPageSurface={siblingSurface} requires SupportsPage=false.");
            if (!descriptor.SupportsInGameText)
                errors.Add($"{surface}: SupersededByPageSurface={siblingSurface} requires SupportsInGameText=true.");

            var sibling = SurfaceRegistry.For(siblingSurface);
            if (!sibling.SupportsPage || sibling.SupportsInGameText || sibling.SupersededByPageSurface is not null)
            {
                errors.Add(
                    $"{surface}: SupersededByPageSurface={siblingSurface} must target a page-only non-superseded sibling.");
            }

            if (sibling.Group != descriptor.Group || sibling.Group == SurfaceGroup.None)
            {
                errors.Add(
                    $"{surface}: SupersededByPageSurface={siblingSurface} must be in the same non-None SurfaceGroup.");
            }

            var decision = DisplayModeResolver.Resolve(
                presetFullChinese,
                surface,
                pageServed: true,
                fontAvailable: true,
                automationPluginInstalled: false,
                supersededByPage: true);
            if (decision.Mode != DisplayMode.Off)
                errors.Add($"{surface}: DisplayModeResolver did not yield Off when supersededByPage=true (got {decision.Mode}).");
        }

        if (descriptor.SupportsBilingualPage)
        {
            if (!descriptor.SupportsPage)
                errors.Add($"{surface}: SupportsBilingualPage=true requires SupportsPage=true.");
            if (!descriptor.SupportsShowEnglish)
                errors.Add($"{surface}: SupportsBilingualPage=true requires SupportsShowEnglish=true.");

            if (descriptor.PageComponent is { } comp)
            {
                var ownedBilingual = (rulesByComponent.GetValueOrDefault(comp) ?? [])
                    .Any(static r => r.Bilingual);
                if (!ownedBilingual)
                    errors.Add($"{surface} ({comp}): SupportsBilingualPage=true but owns zero Bilingual rules.");
            }
        }

        if (!SurfaceCoverageCatalog.TryGet(surface, out var entry) || entry is null)
        {
            errors.Add($"{surface}: missing from SurfaceCoverageCatalog.");
            return null;
        }

        ValidateCatalogEntry(descriptor, entry, rulesByComponent, errors, warnings);

        var fullChineseMode = presetFullChinese.SurfaceSettingsFor(surface).Mode;
        var pluginSafeMode = presetPluginSafe.SurfaceSettingsFor(surface).Mode;
        var storyOnlyMode = presetStoryOnly.SurfaceSettingsFor(surface).Mode;
        var overlayOnlyMode = presetOverlayOnly.SurfaceSettingsFor(surface).Mode;

        if (pluginSafeMode == DisplayMode.NativePage && descriptor.IsCompatibilitySensitive)
            errors.Add($"{surface}: PluginSafe preset assigned NativePage to compatibility-sensitive surface.");

        var compRules = descriptor.PageComponent is { } pc
            ? rulesByComponent.GetValueOrDefault(pc) ?? []
            : [];
        var siblingRules = descriptor.SupersededByPageSurface is { } ss
                           && SurfaceRegistry.For(ss).PageComponent is { } spc
            ? rulesByComponent.GetValueOrDefault(spc) ?? []
            : [];
        var effectivePageSheets = compRules.Count > 0 ? compRules : siblingRules;

        var slotSplitSheets = compRules
            .Where(static r => r.SlotGroups is { Length: > 0 })
            .Select(r => FormatSlotSplit(r, descriptor.PageComponent!.Value))
            .ToArray();
        var rowFilteredSheets = compRules
            .Where(static r => r.FilterMode != RowFilterMode.None)
            .Select(static r => $"{r.Sheet} ({r.FilterMode})")
            .ToArray();
        var bilingualSheets = compRules
            .Where(static r => r.Bilingual)
            .Select(static r => $"{r.Sheet}[{string.Join(',', r.BilingualStringSlots ?? [])}]")
            .ToArray();
        var scriptRoots = descriptor.PageComponent is { } compForScripts
            ? scriptRootsByComponent.GetValueOrDefault(compForScripts)?.ToArray() ?? []
            : [];

        return new StaticSurfaceAudit(
            Surface: surface,
            Category: descriptor.Category,
            Group: descriptor.Group,
            PageComponent: descriptor.PageComponent,
            SupersededByPageSurface: descriptor.SupersededByPageSurface,
            SupportsPage: descriptor.SupportsPage,
            SupportsInGameText: descriptor.SupportsInGameText,
            SupportsOverlay: descriptor.SupportsOverlay,
            IsStoryPage: descriptor.IsStoryPage,
            IsCompatibilitySensitive: descriptor.IsCompatibilitySensitive,
            SupportsShowEnglish: descriptor.SupportsShowEnglish,
            SupportsBilingualPage: descriptor.SupportsBilingualPage,
            FullChineseMode: fullChineseMode,
            PluginSafeMode: pluginSafeMode,
            StoryOnlyMode: storyOnlyMode,
            OverlayOnlyMode: overlayOnlyMode,
            NativePageSheets: compRules.Select(static r => r.Sheet).ToArray(),
            SlotSplitSheets: slotSplitSheets,
            RowFilteredSheets: rowFilteredSheets,
            BilingualSheets: bilingualSheets,
            ScriptRoots: scriptRoots,
            InGameTextHandlers: entry.InGameTextHandlers,
            InGameTextAddons: entry.InGameTextAddons,
            InGameTextSheets: entry.InGameTextSheets,
            RequiresPostDrawRestore: entry.RequiresPostDrawRestore,
            EffectivePageSheetCount: effectivePageSheets.Count);
    }

    public static void PrintSummary(StaticAuditReport report, TextWriter writer)
    {
        writer.WriteLine(
            $"Static coverage audit: {report.Surfaces.Count} surfaces | " +
            $"{report.TotalPageComponents} NativePage components ({report.TotalStaticSheetRules} static rules) | " +
            $"{report.TotalInGameTextSurfaces} InGameText | " +
            $"{report.TotalOverlaySurfaces} Overlay | " +
            $"{report.TotalSupersededSurfaces} Superseded");
        writer.WriteLine();
        writer.WriteLine(
            $"{"Surface",-24} {"Category",-14} {"Modes",-9} {"PS",-10} {"Page",5} {"InGame",6} {"Addons",6} {"ShowEn",6} {"SupersededBy"}");
        writer.WriteLine(new string('-', 105));

        foreach (var s in report.Surfaces)
        {
            var modes = Report.BuildModeTag(s.SupportsPage, s.SupportsInGameText, s.SupportsOverlay);
            var superseded = s.SupersededByPageSurface?.ToString() ?? "-";
            var showEn = s.SupportsShowEnglish ? (s.SupportsBilingualPage ? "Yes*" : "Yes") : "-";
            writer.WriteLine(
                $"{s.Surface,-24} {s.Category,-14} {modes,-9} {s.PluginSafeMode,-10} {s.NativePageSheets.Length,5} {s.InGameTextSheets.Length,6} {s.InGameTextAddons.Length,6} {showEn,6} {superseded}");
        }

        writer.WriteLine();
        writer.WriteLine($"Errors: {report.Errors.Count} | Warnings: {report.Warnings.Count}");
        foreach (var warning in report.Warnings)
            writer.WriteLine($"  WARN  {warning}");
        foreach (var error in report.Errors)
            writer.WriteLine($"  ERROR {error}");
    }

    public static void WriteReport(string outputDirectory, StaticAuditReport report)
    {
        Directory.CreateDirectory(outputDirectory);

        var md = new StringBuilder();
        md.AppendLine("# Static Component Coverage Audit");
        md.AppendLine();
        md.AppendLine(
            $"Surfaces: **{report.Surfaces.Count}** | " +
            $"NativePage components: **{report.TotalPageComponents}** ({report.TotalStaticSheetRules} static rules) | " +
            $"InGameText surfaces: **{report.TotalInGameTextSurfaces}** | " +
            $"Overlay surfaces: **{report.TotalOverlaySurfaces}** | " +
            $"Superseded pairs: **{report.TotalSupersededSurfaces}** | " +
            $"Errors: **{report.Errors.Count}** | Warnings: **{report.Warnings.Count}**.");
        md.AppendLine();
        md.AppendLine("| Surface | Category | Group | Modes | Full Chinese | Plugin-safe | Page Sheets | InGame Sheets | InGame Addons | PostDraw Restore | Show English | Superseded By |");
        md.AppendLine("| --- | --- | --- | --- | --- | --- | ---: | ---: | ---: | --- | --- | --- |");

        foreach (var s in report.Surfaces)
        {
            var modes = Report.BuildModeTag(s.SupportsPage, s.SupportsInGameText, s.SupportsOverlay);
            var group = s.Group == SurfaceGroup.None ? "-" : s.Group.ToString();
            var postDraw = s.SupportsInGameText ? (s.RequiresPostDrawRestore ? "Yes" : "No") : "-";
            var showEn = s.SupportsShowEnglish ? (s.SupportsBilingualPage ? "Yes (bilingual page)" : "Yes") : "No";
            var superseded = s.SupersededByPageSurface?.ToString() ?? "-";
            md.AppendLine(
                $"| `{s.Surface}` | {s.Category} | {group} | {modes} | {s.FullChineseMode} | {s.PluginSafeMode} | " +
                $"{s.NativePageSheets.Length} | {s.InGameTextSheets.Length} | {s.InGameTextAddons.Length} | " +
                $"{postDraw} | {showEn} | {superseded} |");
        }

        if (report.Warnings.Count > 0)
        {
            md.AppendLine();
            md.AppendLine("## Warnings");
            md.AppendLine();
            foreach (var warning in report.Warnings)
                md.AppendLine($"- {warning}");
        }

        if (report.Errors.Count > 0)
        {
            md.AppendLine();
            md.AppendLine("## Errors");
            md.AppendLine();
            foreach (var error in report.Errors)
                md.AppendLine($"- {error}");
        }

        File.WriteAllText(Path.Combine(outputDirectory, "static-audit.md"), md.ToString());

        var json = JsonSerializer.Serialize(
            new
            {
                FormatVersion = 2,
                GeneratedAt = DateTimeOffset.UtcNow,
                Summary = new
                {
                    TotalSurfaces = report.Surfaces.Count,
                    report.TotalPageComponents,
                    report.TotalInGameTextSurfaces,
                    report.TotalOverlaySurfaces,
                    report.TotalSupersededSurfaces,
                    report.TotalStaticSheetRules,
                    ErrorCount = report.Errors.Count,
                    WarningCount = report.Warnings.Count,
                },
                report.Errors,
                report.Warnings,
                Surfaces = report.Surfaces.Select(static s => new
                {
                    Surface = s.Surface.ToString(),
                    Category = s.Category.ToString(),
                    Group = s.Group.ToString(),
                    PageComponent = s.PageComponent?.ToString(),
                    SupersededByPageSurface = s.SupersededByPageSurface?.ToString(),
                    s.SupportsPage,
                    s.SupportsInGameText,
                    s.SupportsOverlay,
                    s.IsStoryPage,
                    s.IsCompatibilitySensitive,
                    s.SupportsShowEnglish,
                    s.SupportsBilingualPage,
                    Presets = new
                    {
                        FullChinese = s.FullChineseMode.ToString(),
                        PluginSafe = s.PluginSafeMode.ToString(),
                        StoryOnly = s.StoryOnlyMode.ToString(),
                        OverlayOnly = s.OverlayOnlyMode.ToString(),
                    },
                    NativePage = new
                    {
                        SheetCount = s.NativePageSheets.Length,
                        Sheets = s.NativePageSheets,
                        SlotSplits = s.SlotSplitSheets,
                        RowFilters = s.RowFilteredSheets,
                        BilingualSheets = s.BilingualSheets,
                        ScriptRoots = s.ScriptRoots,
                    },
                    InGameText = new
                    {
                        Handlers = s.InGameTextHandlers,
                        Addons = s.InGameTextAddons,
                        SheetCount = s.InGameTextSheets.Length,
                        Sheets = s.InGameTextSheets,
                        s.RequiresPostDrawRestore,
                        EffectivePageSheetCount = s.EffectivePageSheetCount,
                    },
                }),
            },
            Report.IndentedJson);

        File.WriteAllText(Path.Combine(outputDirectory, "static-audit.json"), json);
    }

    private static Configuration BuildPresetConfig(ComponentPreset preset)
    {
        var config = new Configuration();
        ComponentPresets.Apply(config, preset);
        return config;
    }

    private static Dictionary<NativeComponent, List<NativeSheetRule>> BuildRulesByComponent()
    {
        var map = new Dictionary<NativeComponent, List<NativeSheetRule>>();
        foreach (var rule in NativeUiPolicy.Rules)
        {
            foreach (var comp in rule.Components)
            {
                if (!map.TryGetValue(comp, out var list))
                {
                    list = [];
                    map[comp] = list;
                }

                list.Add(rule);
            }
        }

        return map;
    }

    private static Dictionary<NativeComponent, List<string>> BuildScriptRootsByComponent()
    {
        var map = new Dictionary<NativeComponent, List<string>>();
        foreach (var root in NativeSheetCatalog.ScriptRoots)
        {
            foreach (var owner in NativeUiPolicy.ScriptOwnersFor(root + "/000/Sample"))
            {
                if (!map.TryGetValue(owner, out var list))
                {
                    list = [];
                    map[owner] = list;
                }

                if (!list.Contains(root, StringComparer.Ordinal))
                    list.Add(root);
            }
        }

        return map;
    }

    private static string FormatSlotSplit(NativeSheetRule rule, NativeComponent owner)
    {
        var group = rule.SlotGroups!.FirstOrDefault(g => g.Component == owner);
        return $"{rule.Sheet}[{string.Join(',', group.Slots ?? [])}]";
    }

    private static void ValidateSlotGroups(NativeSheetRule rule, List<string> errors)
    {
        if (rule.SlotGroups is not { Length: > 0 } groups)
            return;

        var seenSlots = new HashSet<int>();
        var groupComponents = new HashSet<NativeComponent>();
        foreach (var group in groups)
        {
            if (!rule.Components.Contains(group.Component))
                errors.Add($"Rule '{rule.Sheet}': SlotGroup component {group.Component} is not in Components.");

            if (!groupComponents.Add(group.Component))
                errors.Add($"Rule '{rule.Sheet}': duplicate SlotGroup for {group.Component}.");

            if (group.Slots.Length == 0)
                errors.Add($"Rule '{rule.Sheet}': SlotGroup for {group.Component} has empty Slots.");

            foreach (var slot in group.Slots)
            {
                if (slot < 0)
                    errors.Add($"Rule '{rule.Sheet}': negative slot {slot} in SlotGroup for {group.Component}.");
                if (!seenSlots.Add(slot))
                    errors.Add($"Rule '{rule.Sheet}': overlapping slot {slot} across SlotGroups.");
            }
        }

        foreach (var comp in rule.Components)
        {
            if (!groupComponents.Contains(comp))
                errors.Add($"Rule '{rule.Sheet}': owner {comp} missing from SlotGroups.");
        }
    }

    private static void ValidateBilingualRule(NativeSheetRule rule, List<string> errors)
    {
        if (!rule.Bilingual)
            return;

        if (rule.BilingualStringSlots is not { Length: > 0 })
            errors.Add($"Rule '{rule.Sheet}': Bilingual=true requires non-empty BilingualStringSlots.");

        var hasBilingualOwner = rule.Components.Any(static comp =>
        {
            var surface = NativeUiPolicy.SurfaceFor(comp);
            return surface is not null && SurfaceRegistry.For(surface.Value).SupportsBilingualPage;
        });

        if (!hasBilingualOwner)
            errors.Add($"Rule '{rule.Sheet}': Bilingual=true has no owner with SupportsBilingualPage=true.");
    }

    private static void ValidateCatalogEntry(
        SurfaceDescriptor descriptor,
        SurfaceCoverageEntry entry,
        Dictionary<NativeComponent, List<NativeSheetRule>> rulesByComponent,
        List<string> errors,
        List<string> warnings)
    {
        var surface = descriptor.Surface;

        if (string.IsNullOrWhiteSpace(entry.BriefDescription))
            errors.Add($"{surface}: SurfaceCoverageCatalog.BriefDescription is empty.");

        if (string.IsNullOrWhiteSpace(entry.InGameTextSummary))
            errors.Add($"{surface}: SurfaceCoverageCatalog.InGameTextSummary is empty.");

        if (string.IsNullOrWhiteSpace(entry.NativePageSummary))
            errors.Add($"{surface}: SurfaceCoverageCatalog.NativePageSummary is empty.");

        if (string.IsNullOrWhiteSpace(entry.OverlaySummary))
            errors.Add($"{surface}: SurfaceCoverageCatalog.OverlaySummary is empty.");

        if (descriptor.SupportsShowEnglish)
        {
            if (string.IsNullOrWhiteSpace(entry.ShowEnglishOnBehavior)
                || entry.ShowEnglishOnBehavior.StartsWith("Not applicable", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"{surface}: SupportsShowEnglish=true but ShowEnglishOnBehavior is missing or 'Not applicable'.");
            }
        }

        if (descriptor.SupportsInGameText)
        {
            if (entry.InGameTextHandlers.Length == 0)
                errors.Add($"{surface}: SupportsInGameText=true but InGameTextHandlers is empty.");
            if (entry.InGameTextAddons.Length == 0)
                errors.Add($"{surface}: SupportsInGameText=true but InGameTextAddons is empty.");
            if (entry.InGameTextSheets.Length == 0)
                errors.Add($"{surface}: SupportsInGameText=true but InGameTextSheets is empty.");

            var ownerComponent = descriptor.PageComponent
                ?? (descriptor.SupersededByPageSurface is { } ss ? SurfaceRegistry.For(ss).PageComponent : null);
            var ownedSheets = ownerComponent is { } oc
                ? new HashSet<string>((rulesByComponent.GetValueOrDefault(oc) ?? []).Select(static r => r.Sheet), StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            var crossAllowed = AllowedCrossComponentInGameSheets.GetValueOrDefault(surface);

            var loadedInGameSheets = new HashSet<string>(
                RawExdTranslationLoader.SheetSpecs.Select(static s => s.SheetName)
                    .Concat(NativeSurfaceLookup.RawActionSheetNames),
                StringComparer.Ordinal);

            foreach (var sheet in entry.InGameTextSheets)
            {
                if (NativeSheetCatalog.ScriptRoots.Contains(sheet.TrimEnd('/'), StringComparer.Ordinal))
                    continue;

                if (!loadedInGameSheets.Contains(sheet))
                {
                    errors.Add(
                        $"{surface}: InGameTextSheet '{sheet}' is not loaded by RawExdTranslationLoader.SheetSpecs or NativeSurfaceLookup.RawActionSheetNames.");
                }

                if (NativeUiPolicy.RuleFor(sheet) is null)
                {
                    errors.Add($"{surface}: InGameTextSheet '{sheet}' does not exist in NativeUiPolicy.Rules.");
                }
                else if (!ownedSheets.Contains(sheet) && (crossAllowed is null || !crossAllowed.Contains(sheet)))
                {
                    warnings.Add($"{surface}: InGameTextSheet '{sheet}' is owned by another component in NativeUiPolicy.Rules.");
                }
            }
        }
        else
        {
            if (entry.InGameTextHandlers.Length > 0)
                errors.Add($"{surface}: SupportsInGameText=false must have empty InGameTextHandlers.");
            if (entry.InGameTextAddons.Length > 0)
                errors.Add($"{surface}: SupportsInGameText=false must have empty InGameTextAddons.");
            if (entry.InGameTextSheets.Length > 0)
                errors.Add($"{surface}: SupportsInGameText=false must have empty InGameTextSheets.");
            if (entry.RequiresPostDrawRestore)
                errors.Add($"{surface}: SupportsInGameText=false must have RequiresPostDrawRestore=false.");
        }
    }

    private static void ValidatePresetRoundTrip(ComponentPreset preset, Configuration config, List<string> errors)
    {
        var detected = ComponentPresets.DetectActivePreset(config);
        if (detected != preset)
            errors.Add($"ComponentPresets.DetectActivePreset failed round-trip for {preset} (got {detected}).");
    }

    private static void ValidateRuntimeConstantsAgainstCatalog(List<string> errors)
    {
        var menuAddons = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.Menus).InGameTextAddons,
            StringComparer.Ordinal);
        foreach (var addon in MenuChromeTextPolicy.AllowedAddons)
        {
            if (!menuAddons.Contains(addon))
                errors.Add($"MenuChromeTextPolicy.AllowedAddons contains '{addon}' missing from SurfaceCoverageCatalog(Menus).InGameTextAddons.");
        }

        var menuSheets = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.Menus).InGameTextSheets,
            StringComparer.Ordinal);
        foreach (var sheet in MenuLookup.MenuSheetNames)
        {
            if (!menuSheets.Contains(sheet))
                errors.Add($"MenuLookup.MenuSheetNames contains '{sheet}' missing from SurfaceCoverageCatalog(Menus).InGameTextSheets.");
        }

        var chatAddons = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.ChatLog).InGameTextAddons,
            StringComparer.Ordinal);
        foreach (var addon in ChatLogTextPolicy.PanelAddonNames)
        {
            if (!chatAddons.Contains(addon))
                errors.Add($"ChatLogTextPolicy.PanelAddonNames contains '{addon}' missing from SurfaceCoverageCatalog(ChatLog).InGameTextAddons.");
        }

        string[] vendorShopAddons =
        [
            ShopTextPolicy.ShopAddon,
            ShopTextPolicy.InclusionShopAddon,
            ShopTextPolicy.ShopExchangeCurrencyAddon,
            ShopTextPolicy.ShopExchangeItemAddon,
            ShopTextPolicy.CollectablesShopAddon,
            ShopTextPolicy.GrandCompanyExchangeAddon,
            ShopTextPolicy.FreeCompanyCreditShopAddon,
            ShopTextPolicy.DisposalShopAddon,
            ShopTextPolicy.LotteryExchangeShopAddon,
            ShopTextPolicy.FittingShopAddon,
        ];
        string[] itemOnlyShopAddons =
        [
            ShopTextPolicy.MiragePrismPrismBoxCrystallizeAddon,
            ShopTextPolicy.NeedGreedAddon,
        ];
        var shopAddons = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.Shops).InGameTextAddons,
            StringComparer.Ordinal);
        var itemAddons = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.Items).InGameTextAddons,
            StringComparer.Ordinal);
        foreach (var addon in vendorShopAddons)
        {
            if (!shopAddons.Contains(addon))
                errors.Add($"ShopTextPolicy vendor addon '{addon}' missing from SurfaceCoverageCatalog(Shops).InGameTextAddons.");
            if (!itemAddons.Contains(addon))
                errors.Add($"ShopTextPolicy vendor addon '{addon}' missing from SurfaceCoverageCatalog(Items).InGameTextAddons.");
        }

        foreach (var addon in itemOnlyShopAddons)
        {
            if (!itemAddons.Contains(addon))
                errors.Add($"ShopTextPolicy item-only addon '{addon}' missing from SurfaceCoverageCatalog(Items).InGameTextAddons.");
        }

        var shopSheets = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.Shops).InGameTextSheets,
            StringComparer.Ordinal);
        foreach (var sheet in ShopLookup.ShopSheetNames)
        {
            if (!shopSheets.Contains(sheet))
                errors.Add($"ShopLookup.ShopSheetNames contains '{sheet}' missing from SurfaceCoverageCatalog(Shops).InGameTextSheets.");
        }

        var collectibleSheets = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.MinionsAndPets).InGameTextSheets
                .Concat(SurfaceCoverageCatalog.For(TranslationSurface.CollectibleNames).InGameTextSheets),
            StringComparer.Ordinal);
        foreach (var sheet in CollectibleLookup.CollectibleSheetNames)
        {
            if (!collectibleSheets.Contains(sheet))
                errors.Add($"CollectibleLookup.CollectibleSheetNames contains '{sheet}' missing from MinionsAndPets/CollectibleNames InGameTextSheets.");
        }

        var codexAddons = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.CodexAndNotes).InGameTextAddons,
            StringComparer.Ordinal);
        foreach (var addon in CodexTextPolicy.SupportedAddons)
        {
            if (!codexAddons.Contains(addon))
                errors.Add($"CodexTextPolicy.SupportedAddons contains '{addon}' missing from SurfaceCoverageCatalog(CodexAndNotes).InGameTextAddons.");
        }

        var codexSheets = new HashSet<string>(
            SurfaceCoverageCatalog.For(TranslationSurface.CodexAndNotes).InGameTextSheets,
            StringComparer.Ordinal);
        foreach (var sheet in CodexLookup.CodexSheetNames)
        {
            if (!codexSheets.Contains(sheet))
                errors.Add($"CodexLookup.CodexSheetNames contains '{sheet}' missing from SurfaceCoverageCatalog(CodexAndNotes).InGameTextSheets.");
        }

        ValidateSurfaceAddons(
            TranslationSurface.Map,
            "MapTextPolicy",
            [
                MapTextPolicy.AreaMapAddon,
                MapTextPolicy.NaviMapAddon,
                MapTextPolicy.LocationTitleAddon,
                MapTextPolicy.LocationTitleShortAddon,
                MapTextPolicy.DtrAddon,
                MapTextPolicy.TeleportAddon,
                MapTextPolicy.TelepotTownAddon,
                MapTextPolicy.TooltipAddon,
            ],
            errors);

        string[] targetHudAddons =
        [
            TargetHudTextPolicy.TargetInfoAddon,
            TargetHudTextPolicy.TargetInfoMainTargetAddon,
            TargetHudTextPolicy.TargetInfoTargetOfTargetAddon,
            TargetHudTextPolicy.FocusTargetInfoAddon,
            TargetHudTextPolicy.EnemyListAddon,
        ];
        ValidateSurfaceAddons(TranslationSurface.Nameplates, "TargetHudTextPolicy", targetHudAddons, errors);
        ValidateSurfaceAddons(TranslationSurface.Interactables, "TargetHudTextPolicy", targetHudAddons, errors);
        ValidateSurfaceAddons(TranslationSurface.MinionsAndPets, "TargetHudTextPolicy", targetHudAddons, errors);

        ValidateSurfaceAddons(
            TranslationSurface.Quests,
            "QuestTextPolicy",
            [
                QuestTextPolicy.ToDoListAddon,
                QuestTextPolicy.JournalAddon,
                QuestTextPolicy.JournalDetailAddon,
                QuestTextPolicy.JournalAcceptAddon,
                QuestTextPolicy.JournalResultAddon,
                QuestTextPolicy.ScenarioTreeAddon,
                QuestTextPolicy.RecommendListAddon,
            ],
            errors);

        ValidateSurfaceAddons(
            TranslationSurface.Duties,
            "DutyTextPolicy",
            [
                DutyTextPolicy.ContentsFinderAddon,
                DutyTextPolicy.RaidFinderAddon,
                DutyTextPolicy.JournalDetailAddon,
                DutyTextPolicy.ContentsFinderConfirmAddon,
                DutyTextPolicy.ContentsFinderStatusAddon,
                DutyTextPolicy.ContentsInfoAddon,
                DutyTextPolicy.ContentsNoteAddon,
                DutyTextPolicy.LookingForGroupAddon,
                DutyTextPolicy.LookingForGroupDetailAddon,
            ],
            errors);

        ValidateSurfaceAddons(
            TranslationSurface.MinionsAndPets,
            "CollectibleTextPolicy",
            [CollectibleTextPolicy.MinionNoteBookAddon],
            errors);
        ValidateSurfaceAddons(
            TranslationSurface.CollectibleNames,
            "CollectibleTextPolicy",
            CollectibleTextPolicy.SupportedAddons
                .Where(static addon => !string.Equals(addon, CollectibleTextPolicy.MinionNoteBookAddon, StringComparison.Ordinal))
                .ToArray(),
            errors);

        var actionStatusAddons = ReadPrivateAddonNames(typeof(ActionStatusHandler), errors);
        if (actionStatusAddons.Length > 0)
        {
            ValidateSurfaceAddons(
                TranslationSurface.Actions,
                "ActionStatusHandler.AddonNames",
                actionStatusAddons.Where(static a => !string.Equals(a, "Tooltip", StringComparison.Ordinal)).ToArray(),
                errors);
            if (actionStatusAddons.Contains("Tooltip", StringComparer.Ordinal))
            {
                ValidateSurfaceAddons(TranslationSurface.StatusNames, "ActionStatusHandler.AddonNames", ["Tooltip"], errors);
                ValidateSurfaceAddons(TranslationSurface.StatusDescriptions, "ActionStatusHandler.AddonNames", ["Tooltip"], errors);
            }
        }

        var selectionAddons = ReadPrivateAddonNames(typeof(SelectionDialogHandler), errors);
        if (selectionAddons.Length > 0)
        {
            ValidateSurfaceAddons(
                TranslationSurface.Selection,
                "SelectionDialogHandler.AddonNames",
                selectionAddons,
                errors);
        }
    }

    private static void ValidateSurfaceAddons(
        TranslationSurface surface,
        string sourceName,
        IReadOnlyList<string> expectedAddons,
        List<string> errors)
    {
        var catalogAddons = new HashSet<string>(
            SurfaceCoverageCatalog.For(surface).InGameTextAddons,
            StringComparer.Ordinal);
        foreach (var addon in expectedAddons)
        {
            if (!catalogAddons.Contains(addon))
                errors.Add($"{sourceName} contains '{addon}' missing from SurfaceCoverageCatalog({surface}).InGameTextAddons.");
        }
    }

    private static string[] ReadPrivateAddonNames(Type handlerType, List<string> errors)
    {
        var field = handlerType.GetField(
            "AddonNames",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        if (field?.GetValue(null) is string[] addons && addons.Length > 0)
            return addons;

        errors.Add($"{handlerType.Name}.AddonNames static field could not be read or is empty.");
        return [];
    }

    private static void ValidateRawSheetSpecs(List<string> errors)
    {
        var seen = new HashSet<(string Sheet, string Field)>();
        foreach (var spec in RawExdTranslationLoader.SheetSpecs)
        {
            if (spec.Fields.Length == 0)
                errors.Add($"RawExdTranslationLoader.SheetSpecs entry '{spec.SheetName}' has zero fields.");

            foreach (var field in spec.Fields)
            {
                if (!seen.Add((spec.SheetName, field.FieldName)))
                    errors.Add($"Duplicate RawExdTranslationLoader.SheetSpecs entry '{spec.SheetName}.{field.FieldName}'.");

                if (field.StringSlots.Length == 0)
                    errors.Add($"RawExdTranslationLoader.SheetSpecs '{spec.SheetName}.{field.FieldName}' has empty StringSlots.");
            }
        }
    }
}
