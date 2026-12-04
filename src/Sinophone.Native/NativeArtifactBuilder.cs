using System.Globalization;

namespace Sinophone.Native;

/// <summary>The result of turning one CSV file into a sheet.</summary>
public sealed record NativeSheetBuildResult(
    NativeSheet? Sheet,
    NativeSheetStats Stats,
    bool Blocked);

/// <summary>
/// Turns the three header rows and the records of a datamining CSV into a native sheet.
/// </summary>
/// <remarks>
/// The first header row is the column index of each column, the second is the name, and the
/// third is the type. Data starts on the fourth row. The tool reads only <c>str</c> columns.
/// A string cell that the Phase A encoder cannot turn into page bytes stays empty, so the
/// page keeps the game's own text.
/// </remarks>
public static class NativeArtifactBuilder
{
    public static NativeSheetBuildResult Build(
        string sheetName,
        IReadOnlyList<string[]> records,
        NativeProtection protection)
    {
        var stats = new NativeSheetStats();
        if (protection.BlocksSheet(sheetName))
        {
            return new NativeSheetBuildResult(null, stats, Blocked: true);
        }

        var headerIndex = FindHeader(records);
        if (headerIndex < 1 || headerIndex + 1 >= records.Count)
            throw new NativeFormatException($"{sheetName}: the CSV does not have the three datamining header rows.");

        var indices = records[headerIndex - 1];
        var names = records[headerIndex];
        var types = records[headerIndex + 1];

        var columns = new List<NativeColumn>();
        var columnIndices = new List<int>();
        var seenIndices = new HashSet<int>();

        for (var index = 1; index < types.Length; index++)
        {
            var type = types[index].Trim();
            if (!string.Equals(type, "str", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(type, "string", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (index >= indices.Length
                || !int.TryParse(indices[index].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var columnIndex)
                || columnIndex < 0)
            {
                continue;
            }

            if (protection.IsProtected(sheetName, columnIndex))
            {
                stats.ProtectedColumns++;
                continue;
            }

            if (!seenIndices.Add(columnIndex))
                continue;

            var name = index < names.Length ? names[index].Trim() : string.Empty;
            if (name.Length == 0)
                name = $"Column{columnIndex}";

            columns.Add(new NativeColumn { Index = columnIndex, Name = name });
            columnIndices.Add(index);
        }

        var sheet = new NativeSheet
        {
            Columns = columns.ToArray(),
            Stats = stats,
        };

        if (columns.Count == 0)
            return new NativeSheetBuildResult(sheet, stats, Blocked: false);

        for (var rowIndex = headerIndex + 2; rowIndex < records.Count; rowIndex++)
        {
            var record = records[rowIndex];
            if (record.Length == 0)
                continue;

            var keyText = record[0].Trim();
            if (!uint.TryParse(keyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rowId))
            {
                // A dotted key is a subrow. It needs a different row model, so Phase A leaves it
                // for a later pass instead of writing it into the wrong row.
                stats.SkippedRows++;
                continue;
            }

            var values = new string[columns.Count];
            Array.Fill(values, string.Empty);
            var any = false;

            for (var i = 0; i < columns.Count; i++)
            {
                var index = columnIndices[i];
                var raw = index < record.Length ? record[index] : string.Empty;
                if (string.IsNullOrWhiteSpace(raw) || raw.Trim() == "0")
                {
                    stats.EmptyCells++;
                    continue;
                }

                if (!NativeTextEncoder.CanEncodeAtRuntime(raw, out var error))
                {
                    if (error == NativeTextEncodeError.UnsupportedMacro)
                        stats.SkippedMacroCells++;
                    else
                        stats.SkippedInvalidCells++;

                    stats.EmptyCells++;
                    continue;
                }

                values[i] = raw;
                stats.CellsRead++;
                any = true;
            }

            if (!any)
                continue;

            sheet.Rows[rowId.ToString(CultureInfo.InvariantCulture)] = values;
            stats.RowsRead++;
        }

        sheet.Stats = stats;
        return new NativeSheetBuildResult(sheet, stats, Blocked: false);
    }

    private static int FindHeader(IReadOnlyList<string[]> records)
    {
        for (var i = 0; i < records.Count; i++)
        {
            if (records[i].Length > 0 && records[i][0].Trim() == "#")
                return i;
        }

        return -1;
    }
}
