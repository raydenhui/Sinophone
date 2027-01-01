using System.Text;
using System.Text.Json;

namespace Sinophone.Coverage;

/// <summary>Writes the per-component coverage report and the JSON the gate compares.</summary>
internal static class Report
{
    private const int DifferenceLimit = 200;

    internal static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    public static void Write(
        string outputDirectory,
        string variant,
        string gameVersion,
        string language,
        Dictionary<string, Tally> results,
        IReadOnlyList<Runner.RuntimeOutcome> runtimeOutcomes)
    {
        Directory.CreateDirectory(outputDirectory);

        var components = results.Keys.OrderBy(name => name, StringComparer.Ordinal).ToList();
        var total = results.Values.Sum(tally => tally.Total);
        var noChinese = results.Values.Sum(tally => tally.NoChinese);
        var translatable = total - noChinese;
        var resolved = results.Values.Sum(tally => tally.Resolved);
        var resolvedById = results.Values.Sum(tally => tally.ResolvedById);
        var exact = results.Values.Sum(tally => tally.Exact);
        var exactCases = results.Values.Sum(tally => tally.ExactTotal);
        var exactById = results.Values.Sum(tally => tally.ExactById);
        var exactByIdCases = results.Values.Sum(tally => tally.ExactByIdTotal);
        var skipped = results.Values.Sum(tally => tally.Skipped);

        var markdown = new StringBuilder();
        markdown.AppendLine("# Translation coverage");
        markdown.AppendLine();
        markdown.AppendLine(
            $"Variant **{variant}**, client language **{language}**, artifact game version **{gameVersion}**, " +
            $"generated {DateTime.Now:yyyy-MM-dd HH:mm}.");
        markdown.AppendLine();
        markdown.AppendLine("Each case is one string a component can show, resolved through that component's own");
        markdown.AppendLine("`Resolve`. Rows with a value the game fills at runtime are counted as cases with game values");
        markdown.AppendLine("substituted. The display half (nodes, overlay, fonts) is not measured.");
        markdown.AppendLine();
        markdown.AppendLine("**Text %** divides by translatable cases (`cases - no Chinese`), so a row the CN/TC data");
        markdown.AppendLine("never localised is a data gap, not a matcher miss. `Text` is the line-only path. `Id %` adds");
        markdown.AppendLine("the row id or cutscene scene the game sometimes passes.");
        markdown.AppendLine();
        markdown.AppendLine("**Exact** is the subset that also matches the Chinese the data holds once runtime values");
        markdown.AppendLine("are ignored, so a wrong line or a dropped clause shows up even when a translation came back.");
        markdown.AppendLine("**Exact by id** repeats that check on the id path.");
        markdown.AppendLine();
        markdown.AppendLine("**Skipped** counts labels the game builds itself (`8:00 a.m.`, `Lv. UNKNOWN`), because no");
        markdown.AppendLine("dictionary can key them.");
        markdown.AppendLine();
        markdown.AppendLine(
            "| Component | Cases | No Chinese | Skipped | Text | Text % | Exact | Exact % | Id % | Exact by id | Exact-by-id % | Top reason for a miss |");
        markdown.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |");

        foreach (var name in components)
        {
            var tally = results[name];
            var topReason = tally.Reasons.OrderByDescending(entry => entry.Value).FirstOrDefault();
            var reason = topReason.Value > 0
                ? $"{topReason.Key} {topReason.Value:N0}"
                : tally.NoChinese > 0 ? $"no Chinese {tally.NoChinese:N0}" : "-";

            markdown.AppendLine(
                $"| {name} | {tally.Total:N0} | {tally.NoChinese:N0} | {tally.Skipped:N0} | " +
                $"{tally.Resolved:N0} | {Percent(tally.Resolved, tally.Translatable)} | " +
                $"{tally.Exact:N0} | {Percent(tally.Exact, tally.ExactTotal)} | " +
                $"{Percent(tally.ResolvedById, tally.Translatable)} | " +
                $"{tally.ExactById:N0} | {Percent(tally.ExactById, tally.ExactByIdTotal)} | {reason} |");
        }

        markdown.AppendLine(
            $"| **all** | **{total:N0}** | **{noChinese:N0}** | **{skipped:N0}** | " +
            $"**{resolved:N0}** | **{Percent(resolved, translatable)}** | " +
            $"**{exact:N0}** | **{Percent(exact, exactCases)}** | **{Percent(resolvedById, translatable)}** | " +
            $"**{exactById:N0}** | **{Percent(exactById, exactByIdCases)}** | |");
        markdown.AppendLine();

        WriteDataGaps(markdown, components, results);
        WriteDifferences(markdown, components, results);
        WriteMisses(markdown, components, results);
        WriteSources(markdown, components, results);
        WriteReasons(markdown, components, results);
        WriteDynamicValues(markdown, components, results);
        WriteNotMeasured(markdown);
        WriteRuntime(markdown, runtimeOutcomes);

        File.WriteAllText(Path.Combine(outputDirectory, "coverage.md"), markdown.ToString());

        var json = JsonSerializer.Serialize(
            new
            {
                Variant = variant,
                Language = language,
                GameVersion = gameVersion,
                GeneratedAt = DateTimeOffset.Now,
                Components = results.ToDictionary(
                    entry => entry.Key,
                    entry => new
                    {
                        entry.Value.Total,
                        entry.Value.NoChinese,
                        entry.Value.Skipped,
                        entry.Value.Translatable,
                        entry.Value.Resolved,
                        entry.Value.ResolvedById,
                        entry.Value.Unresolved,
                        entry.Value.Exact,
                        entry.Value.ExactTotal,
                        entry.Value.ExactById,
                        entry.Value.ExactByIdTotal,
                        ByTag = entry.Value.ByTag,
                        ResolvedByTag = entry.Value.ResolvedByTag,
                        BySource = entry.Value.BySource.ToDictionary(
                            source => source.Key,
                            source => new
                            {
                                source.Value.Total,
                                source.Value.NoChinese,
                                source.Value.Unresolved,
                                source.Value.Resolved,
                                source.Value.Exact,
                                source.Value.ExactTotal,
                                source.Value.ExactById,
                                source.Value.ExactByIdTotal,
                            }),
                        Misses = entry.Value.Misses.Select(miss => new
                        {
                            Miss = miss.Outcome.ToString(),
                            miss.Source,
                            miss.Tags,
                            miss.Reason,
                            miss.English,
                        }),
                        Differences = entry.Value.Differences.Select(diff => new
                        {
                            diff.Expected,
                            diff.Actual,
                            Class = DifferenceClass(diff.Expected, diff.Actual),
                        }),
                        IdDifferences = entry.Value.IdDifferences.Select(diff => new
                        {
                            diff.Expected,
                            diff.Actual,
                            Class = DifferenceClass(diff.Expected, diff.Actual),
                        }),
                    }),
                NotMeasured = Sources.All
                    .Where(source => source.Component.Length == 0)
                    .Select(source => new
                    {
                        Source = source.ToString(),
                        Reason = source.Reason ?? "(no reason recorded)",
                    })
                    .ToArray(),
            },
            IndentedJson);

        File.WriteAllText(Path.Combine(outputDirectory, "coverage.json"), json);
    }

    private static void WriteDataGaps(
        StringBuilder markdown,
        IReadOnlyList<string> components,
        Dictionary<string, Tally> results)
    {
        markdown.AppendLine("## Data gaps (English with no CN/TC text)");
        markdown.AppendLine();
        markdown.AppendLine("These rows are not matcher misses. The official CN/TC data has no text for them.");
        markdown.AppendLine();

        var any = false;
        foreach (var name in components)
        {
            var misses = results[name].Misses
                .Where(miss => miss.Outcome == Outcome.NoEnglish)
                .ToList();
            if (misses.Count == 0)
                continue;

            any = true;
            markdown.AppendLine($"### {name}: {results[name].NoChinese:N0} case(s)");
            markdown.AppendLine();
            foreach (var miss in misses.Take(10))
                markdown.AppendLine($"- {miss.Source}: {OneLine(miss.English)}");

            if (results[name].NoChinese > 10)
                markdown.AppendLine($"- … and {results[name].NoChinese - 10} more (the JSON holds up to 200 per component)");

            markdown.AppendLine();
        }

        if (!any)
        {
            markdown.AppendLine("None.");
            markdown.AppendLine();
        }
    }

    private static void WriteDifferences(
        StringBuilder markdown,
        IReadOnlyList<string> components,
        Dictionary<string, Tally> results)
    {
        foreach (var name in components)
        {
            var tally = results[name];
            WriteDifferenceList(markdown, name, "text path", tally.Differences, tally.ExactTotal - tally.Exact);
            WriteDifferenceList(markdown, name, "id path", tally.IdDifferences, tally.ExactByIdTotal - tally.ExactById);
        }
    }

    private static void WriteDifferenceList(
        StringBuilder markdown,
        string name,
        string path,
        IReadOnlyList<(string Expected, string Actual)> differences,
        int total)
    {
        if (total <= 0)
            return;

        markdown.AppendLine($"## {name}: translated but different ({path})");
        markdown.AppendLine();
        markdown.AppendLine($"{total:N0} resolved case(s) differ from the row's own Chinese.");

        if (differences.Count == 0)
        {
            markdown.AppendLine();
            return;
        }

        foreach (var group in differences
                     .GroupBy(diff => DifferenceClass(diff.Expected, diff.Actual))
                     .OrderByDescending(group => group.Count()))
        {
            markdown.AppendLine();
            markdown.AppendLine($"**{group.Key}** ({group.Count():N0} sampled):");
            markdown.AppendLine();
            foreach (var (expected, actual) in group.Take(10))
            {
                markdown.AppendLine($"- data: {OneLine(expected)}");
                markdown.AppendLine($"  got:  {OneLine(actual)}");
            }
        }

        if (total > differences.Count)
            markdown.AppendLine($"\n… and {total - differences.Count:N0} more (the JSON holds up to {DifferenceLimit} per path).");

        markdown.AppendLine();
    }

    private static void WriteMisses(
        StringBuilder markdown,
        IReadOnlyList<string> components,
        Dictionary<string, Tally> results)
    {
        foreach (var name in components)
        {
            var misses = results[name].Misses
                .Where(miss => miss.Outcome == Outcome.Unresolved)
                .ToList();
            if (misses.Count == 0)
                continue;

            markdown.AppendLine($"## {name}: unresolved misses");
            markdown.AppendLine();

            foreach (var miss in misses.Take(20))
                markdown.AppendLine($"- `{miss.Tags}` {miss.Source}: {OneLine(miss.English)}");

            if (results[name].Unresolved > 20)
                markdown.AppendLine($"- … and {results[name].Unresolved - 20} more (the JSON holds up to 200 per component)");

            markdown.AppendLine();
        }
    }

    private static void WriteSources(
        StringBuilder markdown,
        IReadOnlyList<string> components,
        Dictionary<string, Tally> results)
    {
        markdown.AppendLine("## By source");
        markdown.AppendLine();
        markdown.AppendLine("| Component | Source | Cases | No Chinese | Resolved | Exact | Exact by id |");
        markdown.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: |");

        foreach (var name in components)
        {
            foreach (var (source, tally) in results[name].BySource
                         .OrderByDescending(entry => entry.Value.Total)
                         .ThenBy(entry => entry.Key, StringComparer.Ordinal))
            {
                markdown.AppendLine(
                    $"| {name} | {source} | {tally.Total:N0} | {tally.NoChinese:N0} | " +
                    $"{tally.Resolved:N0} | {tally.Exact:N0} | {tally.ExactById:N0} |");
            }
        }

        markdown.AppendLine();
    }

    private static void WriteReasons(
        StringBuilder markdown,
        IReadOnlyList<string> components,
        Dictionary<string, Tally> results)
    {
        if (!results.Values.Any(tally => tally.Reasons.Count > 0))
            return;

        markdown.AppendLine("## Why a shared line was not answered");
        markdown.AppendLine();
        markdown.AppendLine("A script line that several dump entries share is answered only when the game names the");
        markdown.AppendLine("speaker or the cutscene. This is what the misses are made of.");
        markdown.AppendLine();
        markdown.AppendLine("| Component | Reason | Cases |");
        markdown.AppendLine("| --- | --- | ---: |");

        foreach (var name in components)
        {
            foreach (var (reason, count) in results[name].Reasons.OrderByDescending(entry => entry.Value))
                markdown.AppendLine($"| {name} | {reason} | {count:N0} |");
        }

        markdown.AppendLine();
    }

    private static void WriteDynamicValues(
        StringBuilder markdown,
        IReadOnlyList<string> components,
        Dictionary<string, Tally> results)
    {
        if (!results.Values.Any(tally => tally.ByTag.Count > 0))
            return;

        markdown.AppendLine("## By dynamic value");
        markdown.AppendLine();
        markdown.AppendLine("| Component | Value | Cases | Translated | Coverage |");
        markdown.AppendLine("| --- | --- | ---: | ---: | ---: |");

        foreach (var name in components)
        {
            var tally = results[name];
            foreach (var (tag, count) in tally.ByTag.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            {
                var hit = tally.ResolvedByTag.GetValueOrDefault(tag);
                markdown.AppendLine($"| {name} | {tag} | {count:N0} | {hit:N0} | {Percent(hit, count)} |");
            }
        }

        markdown.AppendLine();
    }

    private static void WriteNotMeasured(StringBuilder markdown)
    {
        var sources = Sources.All
            .Where(source => source.Component.Length == 0)
            .GroupBy(source => source.ToString())
            .Select(group => group.First())
            .OrderBy(source => source.ToString(), StringComparer.Ordinal)
            .ToList();

        if (sources.Count == 0)
            return;

        markdown.AppendLine("## Indexed but not measured");
        markdown.AppendLine();
        markdown.AppendLine("Each entry gives the reason it stays English. A surface without a reason is a gap, not a");
        markdown.AppendLine("decision.");
        markdown.AppendLine();
        markdown.AppendLine("| Source | Reason |");
        markdown.AppendLine("| --- | --- |");

        foreach (var source in sources)
            markdown.AppendLine($"| {source} | {source.Reason ?? "(no reason recorded)"} |");

        markdown.AppendLine();
    }

    private static void WriteRuntime(
        StringBuilder markdown,
        IReadOnlyList<Runner.RuntimeOutcome> runtimeOutcomes)
    {
        markdown.AppendLine("## Runtime-built text");
        markdown.AppendLine();
        markdown.AppendLine("Text the game assembles, with values chosen in `RuntimeCases.cs`. A line marked `must`");
        markdown.AppendLine("counts as a miss when it stays English; `client label` is a label the Chinese client builds");
        markdown.AppendLine("in its own UI, so English is the expected answer.");
        markdown.AppendLine();
        var must = runtimeOutcomes.Where(entry => entry.Case.MustTranslate).ToList();
        var labels = runtimeOutcomes.Where(entry => !entry.Case.MustTranslate).ToList();
        var translated = must.Count(entry => entry.Translated);

        markdown.AppendLine(
            $"{translated:N0} of {must.Count:N0} runtime-built lines translate " +
            $"({Percent(translated, must.Count)}). " +
            $"{labels.Count:N0} client labels checked, expected to stay English.");

        markdown.AppendLine();

        var missed = must.Where(entry => !entry.Translated).ToList();
        if (missed.Count > 0)
        {
            markdown.AppendLine("Lines that stay English:");
            markdown.AppendLine();

            foreach (var (runtimeCase, _) in missed.Take(30))
            {
                markdown.AppendLine(
                    $"- `{runtimeCase.Category}` {runtimeCase.Component}: {OneLine(runtimeCase.English)}");
            }

            if (missed.Count > 30)
                markdown.AppendLine($"- … and {missed.Count - 30} more");

            markdown.AppendLine();
        }

        markdown.AppendLine("Client labels, expected to stay English:");
        markdown.AppendLine();

        foreach (var (runtimeCase, isTranslated) in labels)
        {
            markdown.AppendLine(
                $"- `{runtimeCase.Category}` {OneLine(runtimeCase.English)} " +
                $"— {(isTranslated ? "translated" : "English")} ({runtimeCase.Note})");
        }

        markdown.AppendLine();
    }

    /// <summary>
    /// Writes the English rows that have no CN/TC text. This is the report for issue #253: it names
    /// the sheet, row, and slot so a data gap can be triaged without the game.
    /// </summary>
    public static void WriteGaps(
        string outputDirectory,
        string variant,
        string gameVersion,
        string language,
        Dictionary<string, Tally> results)
    {
        Directory.CreateDirectory(outputDirectory);

        var gaps = results.Values
            .SelectMany(tally => tally.Gaps)
            .OrderBy(gap => gap.Sheet, StringComparer.Ordinal)
            .ThenBy(gap => gap.RowId)
            .ThenBy(gap => gap.Slot)
            .ToList();

        var markdown = new StringBuilder();
        markdown.AppendLine("# Dialogue data gaps");
        markdown.AppendLine();
        markdown.AppendLine(
            $"Variant **{variant}**, client language **{language}**, artifact game version " +
            $"**{gameVersion}**, generated {DateTime.Now:yyyy-MM-dd HH:mm}.");
        markdown.AppendLine();
        markdown.AppendLine("Each row has English text but no CN/TC text. These are not matcher misses.");
        markdown.AppendLine();
        markdown.AppendLine("| Component | Sheet | Field | Row | Slot | English |");
        markdown.AppendLine("| --- | --- | --- | ---: | ---: | --- |");

        foreach (var gap in gaps)
        {
            markdown.AppendLine(
                $"| {gap.Component} | {gap.Sheet} | {gap.Field} | {gap.RowId} | {gap.Slot} | " +
                $"{OneLine(gap.English)} |");
        }

        if (gaps.Count == 0)
            markdown.AppendLine("| — | — | — | — | — | None. |");

        File.WriteAllText(Path.Combine(outputDirectory, "gaps.md"), markdown.ToString());

        var json = JsonSerializer.Serialize(
            new
            {
                Variant = variant,
                Language = language,
                GameVersion = gameVersion,
                GeneratedAt = DateTimeOffset.Now,
                Gaps = gaps,
            },
            IndentedJson);

        File.WriteAllText(Path.Combine(outputDirectory, "gaps.json"), json);
    }

    /// <summary>
    /// How a resolved line differs from the row's own Chinese. A macro in the expected text and a
    /// filled value in the result is the harness, not a wrong line.
    /// </summary>
    internal static string DifferenceClass(string expected, string actual)
    {
        if (expected.Contains('<') != actual.Contains('<'))
            return "runtime value or macro";

        return "different line";
    }

    private static string Percent(int value, int total)
        => total <= 0 ? "-" : $"{(double)value / total:P1}";

    /// <summary>
    /// Writes the totals only, which is small enough to keep in the repository and is what the gate
    /// compares. Refresh it with the same command plus <c>--baseline</c>.
    /// </summary>
    public static void WriteBaseline(string path, string variant, Dictionary<string, Tally> results)
    {
        var json = JsonSerializer.Serialize(
            new
            {
                Variant = variant,
                GeneratedAt = DateTimeOffset.Now,
                Components = results.ToDictionary(
                    entry => entry.Key,
                    entry => new
                    {
                        entry.Value.Total,
                        entry.Value.NoChinese,
                        entry.Value.Skipped,
                        entry.Value.Translatable,
                        entry.Value.Resolved,
                        entry.Value.ResolvedById,
                        entry.Value.Exact,
                        entry.Value.ExactTotal,
                        entry.Value.ExactById,
                        entry.Value.ExactByIdTotal,
                    }),
            },
            IndentedJson);

        File.WriteAllText(path, json);
    }

    /// <summary>
    /// Fails when a component translates fewer cases, or picks more wrong lines, than the baseline.
    /// The exact counters are optional so an older baseline still gates the text and id counts.
    /// </summary>
    public static int Gate(string baselinePath, Dictionary<string, Tally> results)
    {
        using var baseline = JsonDocument.Parse(File.ReadAllText(baselinePath));
        if (!baseline.RootElement.TryGetProperty("Components", out var components))
            throw new InvalidDataException($"{baselinePath} has no Components.");

        var failures = 0;

        foreach (var entry in components.EnumerateObject())
        {
            if (!results.TryGetValue(entry.Name, out var tally))
            {
                Console.Error.WriteLine($"GATE {entry.Name}: component is missing from the run.");
                failures++;
                continue;
            }

            var before = entry.Value.GetProperty("Resolved").GetInt32();
            var beforeById = entry.Value.TryGetProperty("ResolvedById", out var byId) ? byId.GetInt32() : before;

            if (tally.Resolved < before)
            {
                Console.Error.WriteLine($"GATE {entry.Name}: text {tally.Resolved:N0}, baseline {before:N0}.");
                failures++;
            }

            if (tally.ResolvedById < beforeById)
            {
                Console.Error.WriteLine($"GATE {entry.Name}: id {tally.ResolvedById:N0}, baseline {beforeById:N0}.");
                failures++;
            }

            if (entry.Value.TryGetProperty("Exact", out var exact) && tally.Exact < exact.GetInt32())
            {
                Console.Error.WriteLine($"GATE {entry.Name}: exact {tally.Exact:N0}, baseline {exact.GetInt32():N0}.");
                failures++;
            }

            if (entry.Value.TryGetProperty("ExactById", out var exactById) && tally.ExactById < exactById.GetInt32())
            {
                Console.Error.WriteLine(
                    $"GATE {entry.Name}: exact by id {tally.ExactById:N0}, baseline {exactById.GetInt32():N0}.");
                failures++;
            }
        }

        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// Writes the unified two-mode (Full Native + Compatible Native) coverage report covering all
    /// surfaces in <see cref="Sinophone.Display.SurfaceRegistry.All"/> order.
    /// </summary>
    public static void WriteTwoMode(
        string outputDirectory,
        string variant,
        string gameVersion,
        string language,
        string mode,
        StaticAuditReport staticAudit,
        NativePageEvaluationResult? nativePage,
        Dictionary<Sinophone.Display.TranslationSurface, Tally>? inGameText,
        Dictionary<string, Tally>? legacyStoreResults,
        IReadOnlyList<Runner.RuntimeOutcome>? runtimeOutcomes)
    {
        Directory.CreateDirectory(outputDirectory);

        var markdown = new StringBuilder();
        markdown.AppendLine("# Two-Mode Component Translation Coverage");
        markdown.AppendLine();
        markdown.AppendLine(
            $"Variant **{variant}**, client language **{language}**, mode **{mode}**, " +
            $"artifact game version **{gameVersion}**, generated {DateTime.Now:yyyy-MM-dd HH:mm}.");
        markdown.AppendLine();
        markdown.AppendLine(
            "| Surface | Category | Modes | NativePage Sheets | NativePage Cells | NativePage % | InGameText Cases | InGameText % | InGame Id % | Schema Warnings |");
        markdown.AppendLine("| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");

        foreach (var surfaceAudit in staticAudit.Surfaces)
        {
            var surface = surfaceAudit.Surface;
            var modes = BuildModeTag(surfaceAudit.SupportsPage, surfaceAudit.SupportsInGameText, surfaceAudit.SupportsOverlay);

            var pageTally = nativePage?.BySurface.GetValueOrDefault(surface);
            var pageSheets = pageTally is null
                ? "-"
                : $"{pageTally.StaticSheets + pageTally.DynamicSheets:N0}";
            var pageCells = pageTally is null ? "-" : $"{pageTally.TotalCells:N0}";
            var pagePct = pageTally is null ? "-" : Percent(pageTally.TranslatedCells, pageTally.TotalCells);
            var warnings = pageTally is null ? "-" : $"{pageTally.Warnings.Count:N0}";

            var inGameTally = inGameText?.GetValueOrDefault(surface);
            var inGameCases = inGameTally is null ? "-" : $"{inGameTally.Total:N0}";
            var inGamePct = inGameTally is null ? "-" : Percent(inGameTally.Resolved, inGameTally.Translatable);
            var inGameIdPct = inGameTally is null ? "-" : Percent(inGameTally.ResolvedById, inGameTally.Translatable);

            markdown.AppendLine(
                $"| `{surface}` | {surfaceAudit.Category} | {modes} | {pageSheets} | {pageCells} | {pagePct} | " +
                $"{inGameCases} | {inGamePct} | {inGameIdPct} | {warnings} |");
        }

        if (nativePage is not null && nativePage.AllWarnings.Count > 0)
        {
            markdown.AppendLine();
            markdown.AppendLine("## Schema and slot warnings");
            markdown.AppendLine();
            markdown.AppendLine("| Component | Sheet | Kind | Detail |");
            markdown.AppendLine("| --- | --- | --- | --- |");
            foreach (var warning in nativePage.AllWarnings)
                markdown.AppendLine($"| {warning.Component} | `{warning.Sheet}` | `{warning.Kind}` | {OneLine(warning.Detail)} |");
        }

        if (legacyStoreResults is not null && legacyStoreResults.Count > 0 && runtimeOutcomes is not null)
        {
            var legacyComponents = legacyStoreResults.Keys.OrderBy(static k => k, StringComparer.Ordinal).ToList();
            markdown.AppendLine();
            WriteDataGaps(markdown, legacyComponents, legacyStoreResults);
            WriteRuntime(markdown, runtimeOutcomes);
        }

        File.WriteAllText(Path.Combine(outputDirectory, "coverage.md"), markdown.ToString());

        var json = JsonSerializer.Serialize(
            new
            {
                FormatVersion = 2,
                Variant = variant,
                Language = language,
                Mode = mode,
                GameVersion = gameVersion,
                GeneratedAt = DateTimeOffset.Now,
                StaticAudit = new
                {
                    TotalSurfaces = staticAudit.Surfaces.Count,
                    staticAudit.TotalPageComponents,
                    staticAudit.TotalInGameTextSurfaces,
                    staticAudit.TotalOverlaySurfaces,
                    staticAudit.TotalSupersededSurfaces,
                    staticAudit.TotalStaticSheetRules,
                    ErrorCount = staticAudit.Errors.Count,
                    WarningCount = staticAudit.Warnings.Count,
                },
                SchemaWarnings = nativePage?.AllWarnings ?? [],
                Surfaces = staticAudit.Surfaces.ToDictionary(
                    static s => s.Surface.ToString(),
                    s =>
                    {
                        var page = nativePage?.BySurface.GetValueOrDefault(s.Surface);
                        var inGame = inGameText?.GetValueOrDefault(s.Surface);
                        return new
                        {
                            Category = s.Category.ToString(),
                            Group = s.Group.ToString(),
                            s.SupportsPage,
                            s.SupportsInGameText,
                            s.SupportsOverlay,
                            SupersededBy = s.SupersededByPageSurface?.ToString(),
                            NativePage = page is null ? null : new
                            {
                                page.StaticSheets,
                                page.DynamicSheets,
                                page.ScriptSheets,
                                page.MissingSheets,
                                page.TotalRows,
                                page.TotalCells,
                                page.TranslatedCells,
                                page.FallbackFilledCells,
                                page.NoChineseCells,
                                page.BilingualCells,
                                WarningCount = page.Warnings.Count,
                            },
                            InGameText = inGame is null ? null : new
                            {
                                inGame.Total,
                                inGame.NoChinese,
                                inGame.Skipped,
                                inGame.Translatable,
                                inGame.Resolved,
                                inGame.ResolvedById,
                                inGame.ResolvedShowEnglish,
                                inGame.Unresolved,
                                inGame.Exact,
                                inGame.ExactTotal,
                                inGame.ExactById,
                                inGame.ExactByIdTotal,
                            },
                        };
                    }),
                Components = legacyStoreResults?.ToDictionary(
                    static entry => entry.Key,
                    static entry => new
                    {
                        entry.Value.Total,
                        entry.Value.NoChinese,
                        entry.Value.Skipped,
                        entry.Value.Translatable,
                        entry.Value.Resolved,
                        entry.Value.ResolvedById,
                        entry.Value.Exact,
                        entry.Value.ExactTotal,
                        entry.Value.ExactById,
                        entry.Value.ExactByIdTotal,
                    }),
            },
            IndentedJson);

        File.WriteAllText(Path.Combine(outputDirectory, "coverage.json"), json);
    }

    /// <summary>Writes a FormatVersion 2 two-mode baseline covering static audit + both modes.</summary>
    public static void WriteBaselineV2(
        string path,
        string variant,
        StaticAuditReport staticAudit,
        NativePageEvaluationResult? nativePage,
        Dictionary<Sinophone.Display.TranslationSurface, Tally>? inGameText,
        Dictionary<string, Tally>? legacyStoreResults)
    {
        var json = JsonSerializer.Serialize(
            new
            {
                FormatVersion = 2,
                Variant = variant,
                GeneratedAt = DateTimeOffset.Now,
                StaticAudit = new
                {
                    TotalSurfaces = staticAudit.Surfaces.Count,
                    staticAudit.TotalPageComponents,
                    staticAudit.TotalInGameTextSurfaces,
                    staticAudit.TotalOverlaySurfaces,
                    staticAudit.TotalSupersededSurfaces,
                    staticAudit.TotalStaticSheetRules,
                    ErrorCount = staticAudit.Errors.Count,
                },
                SchemaWarningCount = nativePage?.AllWarnings.Count ?? 0,
                NativePage = nativePage?.BySurface.ToDictionary(
                    static kv => kv.Key.ToString(),
                    static kv => new
                    {
                        kv.Value.TotalCells,
                        kv.Value.TranslatedCells,
                        kv.Value.NoChineseCells,
                    }),
                InGameText = inGameText?.ToDictionary(
                    static kv => kv.Key.ToString(),
                    static kv => new
                    {
                        kv.Value.Total,
                        kv.Value.Translatable,
                        kv.Value.Resolved,
                        kv.Value.ResolvedById,
                        kv.Value.ResolvedShowEnglish,
                        kv.Value.Exact,
                        kv.Value.ExactById,
                    }),
                Components = legacyStoreResults?.ToDictionary(
                    static entry => entry.Key,
                    static entry => new
                    {
                        entry.Value.Total,
                        entry.Value.NoChinese,
                        entry.Value.Skipped,
                        entry.Value.Translatable,
                        entry.Value.Resolved,
                        entry.Value.ResolvedById,
                        entry.Value.Exact,
                        entry.Value.ExactTotal,
                        entry.Value.ExactById,
                        entry.Value.ExactByIdTotal,
                    }),
            },
            IndentedJson);

        File.WriteAllText(path, json);
    }

    /// <summary>
    /// Compares a two-mode run against a v1 or v2 baseline. Fails on static audit errors,
    /// StaticAudit drops, SchemaWarningCount increases, NativePage cell regressions,
    /// InGameText regressions, or legacy component regressions.
    /// </summary>
    public static int GateV2(
        string baselinePath,
        StaticAuditReport staticAudit,
        NativePageEvaluationResult? nativePage,
        Dictionary<Sinophone.Display.TranslationSurface, Tally>? inGameText,
        Dictionary<string, Tally>? legacyStoreResults)
    {
        using var baseline = JsonDocument.Parse(File.ReadAllText(baselinePath));
        var root = baseline.RootElement;
        var failures = 0;

        if (staticAudit.Errors.Count > 0)
        {
            Console.Error.WriteLine($"GATE static-audit: {staticAudit.Errors.Count} static invariant error(s).");
            failures += staticAudit.Errors.Count;
        }

        if (root.TryGetProperty("StaticAudit", out var auditElem)
            && auditElem.ValueKind == JsonValueKind.Object)
        {
            CheckAuditMinimum(auditElem, "TotalSurfaces", staticAudit.Surfaces.Count, ref failures);
            CheckAuditMinimum(auditElem, "TotalPageComponents", staticAudit.TotalPageComponents, ref failures);
            CheckAuditMinimum(auditElem, "TotalInGameTextSurfaces", staticAudit.TotalInGameTextSurfaces, ref failures);
            CheckAuditMinimum(auditElem, "TotalOverlaySurfaces", staticAudit.TotalOverlaySurfaces, ref failures);
            CheckAuditMinimum(auditElem, "TotalSupersededSurfaces", staticAudit.TotalSupersededSurfaces, ref failures);
            CheckAuditMinimum(auditElem, "TotalStaticSheetRules", staticAudit.TotalStaticSheetRules, ref failures);
        }

        if (nativePage is not null
            && root.TryGetProperty("SchemaWarningCount", out var warnElem)
            && nativePage.AllWarnings.Count > warnElem.GetInt32())
        {
            Console.Error.WriteLine($"GATE SchemaWarningCount: {nativePage.AllWarnings.Count:N0}, baseline {warnElem.GetInt32():N0}.");
            failures++;
        }

        if (root.TryGetProperty("NativePage", out var nativePageElem)
            && nativePageElem.ValueKind == JsonValueKind.Object
            && nativePage is not null)
        {
            foreach (var entry in nativePageElem.EnumerateObject())
            {
                if (!Enum.TryParse<Sinophone.Display.TranslationSurface>(entry.Name, out var surface)
                    || !nativePage.BySurface.TryGetValue(surface, out var tally))
                {
                    Console.Error.WriteLine($"GATE NativePage.{entry.Name}: missing from run.");
                    failures++;
                    continue;
                }

                var before = entry.Value.GetProperty("TranslatedCells").GetInt32();
                if (tally.TranslatedCells < before)
                {
                    Console.Error.WriteLine($"GATE NativePage.{entry.Name}: translated cells {tally.TranslatedCells:N0}, baseline {before:N0}.");
                    failures++;
                }
            }
        }

        if (root.TryGetProperty("InGameText", out var inGameElem)
            && inGameElem.ValueKind == JsonValueKind.Object
            && inGameText is not null)
        {
            foreach (var entry in inGameElem.EnumerateObject())
            {
                if (!Enum.TryParse<Sinophone.Display.TranslationSurface>(entry.Name, out var surface)
                    || !inGameText.TryGetValue(surface, out var tally))
                {
                    Console.Error.WriteLine($"GATE InGameText.{entry.Name}: missing from run.");
                    failures++;
                    continue;
                }

                var before = entry.Value.GetProperty("Resolved").GetInt32();
                if (tally.Resolved < before)
                {
                    Console.Error.WriteLine($"GATE InGameText.{entry.Name}: resolved {tally.Resolved:N0}, baseline {before:N0}.");
                    failures++;
                }

                CheckOptionalMinimum(entry.Value, "ResolvedById", tally.ResolvedById, $"InGameText.{entry.Name}", ref failures);
                CheckOptionalMinimum(entry.Value, "ResolvedShowEnglish", tally.ResolvedShowEnglish, $"InGameText.{entry.Name}", ref failures);
                CheckOptionalMinimum(entry.Value, "Exact", tally.Exact, $"InGameText.{entry.Name}", ref failures);
                CheckOptionalMinimum(entry.Value, "ExactById", tally.ExactById, $"InGameText.{entry.Name}", ref failures);
            }
        }

        if (root.TryGetProperty("Components", out var componentsElem)
            && componentsElem.ValueKind == JsonValueKind.Object
            && legacyStoreResults is not null)
        {
            if (Gate(baselinePath, legacyStoreResults) != 0)
                failures++;
        }

        return failures == 0 ? 0 : 1;
    }

    private static void CheckAuditMinimum(JsonElement auditElem, string property, int actual, ref int failures)
    {
        if (auditElem.TryGetProperty(property, out var expectedElem) && actual < expectedElem.GetInt32())
        {
            Console.Error.WriteLine($"GATE StaticAudit.{property}: {actual:N0}, baseline {expectedElem.GetInt32():N0}.");
            failures++;
        }
    }

    private static void CheckOptionalMinimum(JsonElement entry, string property, int actual, string scope, ref int failures)
    {
        if (entry.TryGetProperty(property, out var expectedElem) && actual < expectedElem.GetInt32())
        {
            Console.Error.WriteLine($"GATE {scope}.{property}: {actual:N0}, baseline {expectedElem.GetInt32():N0}.");
            failures++;
        }
    }

    internal static string BuildModeTag(bool page, bool inGame, bool overlay)
    {
        var parts = new List<string>(3);
        if (page) parts.Add("P");
        if (inGame) parts.Add("T");
        if (overlay) parts.Add("O");
        return parts.Count == 0 ? "Off" : string.Join('/', parts);
    }

    private static string OneLine(string text)
        => text.Replace("\r", " ").Replace("\n", " ").Trim();
}
