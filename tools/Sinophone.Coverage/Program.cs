using System.Net.Http;
using Sinophone;
using Sinophone.Coverage;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.NativeUi;

var options = Options.Parse(args);

if (options.ShowHelp)
{
    Options.PrintHelp();
    return 0;
}

if (options.ListSheets)
{
    foreach (var sheet in Sources.SheetsForScope(options.ListSheetsScope))
        Console.WriteLine(sheet);

    return 0;
}

if (options.AuditStatic)
{
    var audit = StaticAuditor.Run();
    StaticAuditor.PrintSummary(audit, Console.Out);

    if (options.OutputDirectory is not null)
    {
        StaticAuditor.WriteReport(options.OutputDirectory, audit);
        Console.WriteLine();
        Console.WriteLine($"static audit report written to {options.OutputDirectory}");
    }

    return audit.Errors.Count == 0 ? 0 : 1;
}

var dataDirectory = options.DataDirectory;
var enDirectory = options.EnDirectory ?? Path.Combine(dataDirectory, $"{options.Language}-csv");
var outputDirectory = options.OutputDirectory ?? Path.Combine(dataDirectory, "coverage");
var rawRoot = Path.Combine(dataDirectory, "native", "raw", options.Variant);
var sqpackDirectory = Path.Combine(rawRoot, "sqpack");
if (!Directory.Exists(sqpackDirectory))
{
    rawRoot = dataDirectory;
    sqpackDirectory = Path.Combine(dataDirectory, "sqpack");
}

if (!File.Exists(Path.Combine(sqpackDirectory, "ffxiv", "0a0000.win32.index")))
{
    Console.Error.WriteLine($"No ixion SqPack at {sqpackDirectory}. Pass --data with the plugin config or raw archive folder, or use --audit-static.");
    return 2;
}

var runPage = options.Mode is "both" or "page";
var runInGame = options.Mode is "both" or "in-game";

if (runInGame)
{
    Directory.CreateDirectory(enDirectory);
    var needed = Sources.SheetsForScope("in-game").ToList();
    var missing = needed
        .Select(sheet => Path.Combine(enDirectory, sheet + ".csv"))
        .Where(path => !File.Exists(path))
        .ToList();

    if (missing.Count > 0)
    {
        if (options.DryRun)
        {
            foreach (var path in missing)
                Console.WriteLine($"would download {Path.GetFileName(path)}");

            return 0;
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        foreach (var path in missing)
        {
            var name = Path.GetFileName(path);
            var url = $"{options.DumpBaseUrl}/csv/{options.Language}/{Uri.EscapeDataString(name)}";
            Console.WriteLine($"downloading {name} …");

            var downloaded = false;
            Exception? lastError = null;
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                var tempPath = $"{path}.tmp.{Guid.NewGuid():N}";
                try
                {
                    var bytes = await http.GetByteArrayAsync(url);
                    await File.WriteAllBytesAsync(tempPath, bytes);
                    File.Move(tempPath, path, overwrite: true);
                    downloaded = true;
                    break;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    lastError = ex;
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);

                    if (attempt < 3)
                        await Task.Delay(attempt == 1 ? 500 : 1500);
                }
                catch
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                    throw;
                }
            }

            if (!downloaded)
            {
                Console.Error.WriteLine($"could not download {url}: {lastError?.Message}");
                return 2;
            }
        }
    }
}
else if (options.DryRun)
{
    Console.WriteLine("page-only mode does not require EN CSV downloads.");
    return 0;
}

var log = new ConsoleLog();
var isCn = options.Variant == "cn";
var variant = isCn ? ChineseVariant.Simplified : ChineseVariant.Traditional;
var rawSuffix = isCn ? "chs" : "tc";
var fallbackVariantName = isCn ? "tc" : "cn";
var fallbackSuffix = isCn ? "tc" : "chs";
var versionFile = Path.Combine(rawRoot, "version.txt");
var gameVersion = File.Exists(versionFile) ? File.ReadAllText(versionFile).Trim() : string.Empty;

if (options.GameSqPackDirectory is not null
    && !File.Exists(Path.Combine(options.GameSqPackDirectory, "ffxiv", "0a0000.win32.index")))
{
    Console.Error.WriteLine($"No game SqPack at {options.GameSqPackDirectory}. Pass a folder containing ffxiv/0a0000.win32.index.");
    return 2;
}

using var rawSource = new NativeRawPageSource(sqpackDirectory, rawSuffix);
var primaryReader = new RawPageSourceAdapter(rawSource);

NativeRawPageSource? fallbackSource = null;
var fallbackSqPackDir = options.FallbackDataDirectory is not null
    ? Path.Combine(options.FallbackDataDirectory, "sqpack")
    : Path.Combine(dataDirectory, "native", "raw", fallbackVariantName, "sqpack");
if (File.Exists(Path.Combine(fallbackSqPackDir, "ffxiv", "0a0000.win32.index")))
    fallbackSource = new NativeRawPageSource(fallbackSqPackDir, fallbackSuffix);

Lumina.GameData? gameData = null;
try
{
    if (options.GameSqPackDirectory is not null)
        gameData = new Lumina.GameData(options.GameSqPackDirectory, new Lumina.LuminaOptions { CacheFileResources = false });

    var fallbackReader = fallbackSource is not null ? new RawPageSourceAdapter(fallbackSource) : null;
    var staticAudit = StaticAuditor.Run();

    NativePageEvaluationResult? nativePageResult = null;
    if (runPage)
    {
        var pageEvaluator = new NativePageEvaluator(primaryReader, fallbackReader);
        nativePageResult = pageEvaluator.Run();
    }

    Dictionary<TranslationSurface, Tally>? inGameResult = null;
    Dictionary<string, Tally>? legacyResults = null;
    IReadOnlyList<Runner.RuntimeOutcome>? runtimeOutcomes = null;

    if (runInGame)
    {
        Func<string, byte[]?> readClientFile = gameData is not null
            ? path => gameData.GetFile(path)?.Data
            : static _ => null;
        var artifact = RawExdTranslationLoader.BuildArtifact(
            rawSource,
            readClientFile,
            options.Language,
            isCn ? "CN" : "TC",
            gameVersion,
            new PluginLog(log));

        var descriptors = new List<ISheetDescriptor>();
        foreach (var (sheet, field, enColumn, isName) in Sources.Descriptors())
        {
            var path = Path.Combine(enDirectory, sheet + ".csv");
            if (!File.Exists(path))
                continue;

            try
            {
                descriptors.Add(new EnCsvSheetDescriptor(sheet, field, isName, EnCsv.Load(path, enColumn)));
            }
            catch (InvalidDataException ex)
            {
                Console.Error.WriteLine($"!! {ex.Message}");
            }
        }

        var store = TranslationStore.Build(
            new ParsedArtifacts(variant, artifact, null),
            descriptors,
            variant,
            log,
            displayResolver: null,
            playerName: () => RuntimeCases.PlayerName);

        if (store is null)
        {
            Console.Error.WriteLine("The ixion raw EXD source could not be indexed.");
            return 2;
        }

        var probes = new Probes(store, Probes.Configuration);
        var runner = new Runner(artifact, probes, enDirectory, options.Language);

        Console.WriteLine($"ixion {options.Variant.ToUpperInvariant()}, game version {artifact.GameVersion}, {store.TextEntryCount:N0} text entries");
        Console.WriteLine();

        legacyResults = runner.Run();
        runtimeOutcomes = runner.Runtime;

        if (options.GapsOnly)
        {
            Report.WriteGaps(
                outputDirectory,
                options.Variant.ToUpperInvariant(),
                artifact.GameVersion,
                options.Language,
                legacyResults);
            Console.WriteLine($"gap report written to {outputDirectory}");
            return 0;
        }

        var inGameEvaluator = new InGameTextEvaluator(variant, enDirectory);
        inGameResult = inGameEvaluator.Run(primaryReader, fallbackReader, legacyResults);
    }

    Report.WriteTwoMode(
        outputDirectory,
        options.Variant.ToUpperInvariant(),
        gameVersion,
        options.Language,
        options.Mode,
        staticAudit,
        nativePageResult,
        inGameResult,
        legacyResults,
        runtimeOutcomes);

    Console.WriteLine($"{"Surface",-24} {"PageCells",10} {"Page %",8} {"InGame",9} {"InGame %",9} {"Warnings",8}");
    foreach (var surfaceAudit in staticAudit.Surfaces)
    {
        var s = surfaceAudit.Surface;
        var page = nativePageResult?.BySurface.GetValueOrDefault(s);
        var inGame = inGameResult?.GetValueOrDefault(s);

        var pageCells = page is null ? "-" : $"{page.TotalCells:N0}";
        var pagePct = page is null || page.TotalCells == 0 ? "-" : $"{(double)page.TranslatedCells / page.TotalCells:P1}";
        var inGameCases = inGame is null ? "-" : $"{inGame.Total:N0}";
        var inGamePct = inGame is null || inGame.Translatable == 0 ? "-" : $"{(double)inGame.Resolved / inGame.Translatable:P1}";
        var warns = page is null ? "-" : $"{page.Warnings.Count:N0}";

        Console.WriteLine($"{s,-24} {pageCells,10} {pagePct,8} {inGameCases,9} {inGamePct,9} {warns,8}");
    }

    Console.WriteLine();
    Console.WriteLine($"report written to {outputDirectory}");

    if (options.BaselinePath is not null)
    {
        Report.WriteBaselineV2(
            options.BaselinePath,
            options.Variant.ToUpperInvariant(),
            staticAudit,
            nativePageResult,
            inGameResult,
            legacyResults);
        Console.WriteLine($"baseline written to {options.BaselinePath}");
    }

    if (options.GatePath is not null)
        return Report.GateV2(options.GatePath, staticAudit, nativePageResult, inGameResult, legacyResults);

    return staticAudit.Errors.Count == 0 ? 0 : 1;
}
finally
{
    gameData?.Dispose();
    fallbackSource?.Dispose();
}

internal sealed class Options
{
    public string DataDirectory { get; private set; } = DefaultDataDirectory();

    public string? FallbackDataDirectory { get; private set; }

    public string? GameSqPackDirectory { get; private set; }

    public string? EnDirectory { get; private set; }

    public string? OutputDirectory { get; private set; }

    public string Variant { get; private set; } = "tc";

    /// <summary>The client language whose text is measured. Script coverage stays English-only.</summary>
    public string Language { get; private set; } = "en";

    /// <summary>Evaluation mode: <c>both</c>, <c>page</c>, or <c>in-game</c>.</summary>
    public string Mode { get; private set; } = "both";

    public string? GatePath { get; private set; }

    public string? BaselinePath { get; private set; }

    public string DumpBaseUrl { get; private set; } = "https://raw.githubusercontent.com/xivapi/ffxiv-datamining/master";

    public bool AuditStatic { get; private set; }

    public bool ListSheets { get; private set; }

    public string ListSheetsScope { get; private set; } = "all";

    /// <summary>Writes the data-gap report instead of the full coverage report.</summary>
    public bool GapsOnly { get; private set; }

    public bool DryRun { get; private set; }

    public bool ShowHelp { get; private set; }

    private static string DefaultDataDirectory()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrEmpty(appData)
            ? string.Empty
            : Path.Combine(appData, "XIVLauncher", "pluginConfigs", "Sinophone");
    }

    public static Options Parse(string[] args)
    {
        var options = new Options();

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--audit-static":
                    options.AuditStatic = true;
                    break;
                case "--mode":
                    options.Mode = Next(args, ref i).ToLowerInvariant();
                    break;
                case "--data":
                    options.DataDirectory = Next(args, ref i);
                    break;
                case "--fallback-data":
                    options.FallbackDataDirectory = Next(args, ref i);
                    break;
                case "--game-sqpack":
                    options.GameSqPackDirectory = Next(args, ref i);
                    break;
                case "--en":
                    options.EnDirectory = Next(args, ref i);
                    break;
                case "--out":
                    options.OutputDirectory = Next(args, ref i);
                    break;
                case "--variant":
                    options.Variant = Next(args, ref i).ToLowerInvariant();
                    break;
                case "--language":
                    options.Language = Next(args, ref i).ToLowerInvariant();
                    break;
                case "--gate":
                    options.GatePath = Next(args, ref i);
                    break;
                case "--baseline":
                    options.BaselinePath = Next(args, ref i);
                    break;
                case "--dump":
                    options.DumpBaseUrl = Next(args, ref i);
                    break;
                case "--list-sheets":
                    options.ListSheets = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                        options.ListSheetsScope = args[++i].ToLowerInvariant();
                    break;
                case "--gaps":
                    options.GapsOnly = true;
                    break;
                case "--dry-run":
                    options.DryRun = true;
                    break;
                case "--help":
                case "-h":
                    options.ShowHelp = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown argument: {args[i]}. Use --help.");
            }
        }

        if (options.Variant is not ("tc" or "cn"))
            throw new ArgumentException($"--variant must be tc or cn, not {options.Variant}.");

        if (options.Language is not ("en" or "ja" or "de" or "fr"))
            throw new ArgumentException($"--language must be en, ja, de, or fr, not {options.Language}.");

        if (options.Mode is not ("both" or "page" or "in-game"))
            throw new ArgumentException($"--mode must be both, page, or in-game, not {options.Mode}.");

        if (options.ListSheetsScope is not ("all" or "store" or "in-game" or "page"))
            throw new ArgumentException($"--list-sheets scope must be all, store, in-game, or page, not {options.ListSheetsScope}.");

        return options;
    }

    private static string Next(string[] args, ref int index)
    {
        if (index + 1 >= args.Length)
            throw new ArgumentException($"{args[index]} needs a value.");

        return args[++index];
    }

    public static void PrintHelp()
    {
        Console.WriteLine("""
            Sinophone two-mode component translation coverage and contract auditor.

            Runs either an offline static contract audit (--audit-static) or full two-mode
            evaluation against ixion raw EXD data (Full native NativePage + Compatible native
            InGameText across all components in SurfaceRegistry).

            --audit-static             offline, zero-data invariant audit of all 41 components
            --mode <both|page|in-game> evaluation mode when --data is provided (default: both)
            --data <dir>               folder with native/raw/<variant>/sqpack
            --fallback-data <dir>      optional fallback variant raw folder
            --game-sqpack <dir>        optional live game sqpack folder for script pairing
            --language <code>          client language: en, ja, de, or fr (default: en)
            --en <dir>                 folder with the dump CSVs (default: <data>/<language>-csv)
            --out <dir>                report folder (default: <data>/coverage)
            --variant <tc|cn>          variant to measure (default: tc)
            --gate <file>              compare against a baseline and exit 1 on a drop
            --baseline <file>          write per-component totals for a later --gate
            --dump <url>               base URL of the datamining dump (default: xivapi master)
            --list-sheets [scope]      print sheets (all|store|in-game|page; default: all)
            --gaps                     write gaps.md and gaps.json for English with no CN/TC text
            --dry-run                  print the downloads that are missing, then stop
            --help                     this text
            """);
    }
}
