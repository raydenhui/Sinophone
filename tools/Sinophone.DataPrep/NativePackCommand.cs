using System.Globalization;
using System.Text;
using Sinophone.Native;

namespace Sinophone.DataPrep;

/// <summary>
/// Builds a native page pack from a CN or TC datamining CSV folder.
/// </summary>
/// <remarks>
/// The sheet list is explicit. Phase A has only checked a few sheets, so the command does not
/// quietly include a sheet whose string columns might hold script data.
/// </remarks>
internal static class NativePackCommand
{
    public static int Run(
        string sourceDirectory,
        string outputPath,
        string language,
        string gameVersion,
        IReadOnlyList<string> sheetNames,
        bool allowMissing = false)
    {
        if (!Directory.Exists(sourceDirectory))
        {
            Console.Error.WriteLine($"Source directory not found: {sourceDirectory}");
            return 2;
        }

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(sourceDirectory, "*.csv", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceDirectory, path);
            var sheet = relative[..^4].Replace('\\', '/');
            if (sheet.StartsWith("exd/", StringComparison.OrdinalIgnoreCase))
                sheet = sheet[4..];
            files.TryAdd(sheet, path);
        }

        var artifact = new NativeArtifact
        {
            FormatVersion = NativeArtifact.CurrentFormatVersion,
            Language = language,
            GeneratedAt = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            GameVersion = gameVersion,
            Source = new DirectoryInfo(sourceDirectory).Name,
        };

        var missing = new List<string>();
        foreach (var requested in sheetNames)
        {
            if (!files.TryGetValue(requested, out var path))
            {
                missing.Add(requested);
                continue;
            }

            var sheetName = Path.GetRelativePath(sourceDirectory, path)[..^4].Replace('\\', '/');
            if (sheetName.StartsWith("exd/", StringComparison.OrdinalIgnoreCase))
                sheetName = sheetName[4..];
            var records = ReadRecords(path);
            var result = NativeArtifactBuilder.Build(sheetName, records, NativeProtection.Default);
            if (result.Blocked)
            {
                Console.WriteLine($"{sheetName,-26} protected sheet, skipped");
                continue;
            }

            if (result.Sheet is null || result.Sheet.Columns.Length == 0)
            {
                Console.WriteLine($"{sheetName,-26} no string columns, skipped");
                continue;
            }

            artifact.Sheets[sheetName] = result.Sheet;
            var stats = result.Stats;
            Console.WriteLine(
                $"{sheetName,-26} {stats.RowsRead,7:N0} rows  {stats.CellsRead,8:N0} cells  " +
                $"{stats.EmptyCells,7:N0} empty  {stats.SkippedMacroCells,6:N0} macro  " +
                $"{stats.SkippedInvalidCells,4:N0} invalid  {stats.ProtectedColumns,3:N0} protected");
        }

        if (missing.Count > 0 && !allowMissing)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine($"CSV not found for: {string.Join(", ", missing)}");
            Console.Error.WriteLine($"Sheets in {sourceDirectory}: {string.Join(", ", files.Keys.Order(StringComparer.Ordinal).Take(20))}");
            return 2;
        }

        if (missing.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"Skipped sheets not in this dump: {string.Join(", ", missing)}");
        }

        if (artifact.Sheets.Count == 0)
        {
            Console.Error.WriteLine("No sheet was written; the pack is empty.");
            return 2;
        }

        NativePack.SaveFile(outputPath, artifact);

        var size = new FileInfo(outputPath).Length;
        var rows = artifact.Sheets.Values.Sum(static sheet => sheet.Stats.RowsRead);
        var cells = artifact.Sheets.Values.Sum(static sheet => sheet.Stats.CellsRead);
        var empty = artifact.Sheets.Values.Sum(static sheet => sheet.Stats.EmptyCells);

        Console.WriteLine();
        Console.WriteLine($"Language          : {language}");
        Console.WriteLine($"Sheets            : {artifact.Sheets.Count:N0}");
        Console.WriteLine($"Rows              : {rows:N0}");
        Console.WriteLine($"Translated cells  : {cells:N0}");
        Console.WriteLine($"Empty cells       : {empty:N0}");
        Console.WriteLine($"Output            : {outputPath} ({size / 1024.0 / 1024.0:F2} MiB)");
        return 0;
    }

    private static List<string[]> ReadRecords(string path)
    {
        var text = File.ReadAllText(path, Encoding.UTF8);
        if (text.Length > 0 && text[0] == '﻿')
            text = text[1..];

        return Csv.Parse(text);
    }
}
