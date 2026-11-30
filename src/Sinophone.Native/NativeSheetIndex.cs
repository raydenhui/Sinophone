using System.Globalization;

namespace Sinophone.Native;

/// <summary>
/// A row-id lookup over a native pack. Handlers use it instead of matching English text, so a
/// shared line cannot pick another row's Chinese.
/// </summary>
public sealed class NativeSheetIndex
{
    private readonly Dictionary<string, SheetEntry> _sheets;

    private NativeSheetIndex(Dictionary<string, SheetEntry> sheets)
    {
        _sheets = sheets;
    }

    public static NativeSheetIndex Build(NativeArtifact artifact)
    {
        var sheets = new Dictionary<string, SheetEntry>(StringComparer.Ordinal);

        foreach (var (name, sheet) in artifact.Sheets)
        {
            var columns = sheet.Columns ?? [];
            var byColumn = new Dictionary<int, int>(columns.Length);
            for (var i = 0; i < columns.Length; i++)
                byColumn.TryAdd(columns[i].Index, i);

            var byName = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < columns.Length; i++)
                byName.TryAdd(columns[i].Name, i);

            var rows = new Dictionary<uint, string[]>();
            foreach (var (rowKey, values) in sheet.Rows)
            {
                if (uint.TryParse(rowKey, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rowId))
                    rows[rowId] = values;
            }

            sheets[name] = new SheetEntry(columns, byColumn, byName, rows);
        }

        return new NativeSheetIndex(sheets);
    }

    public IEnumerable<string> SheetNames => _sheets.Keys;

    public int SheetCount => _sheets.Count;

    public int RowCount
        => _sheets.Values.Sum(static sheet => sheet.Rows.Count);

    public IReadOnlyList<NativeColumn> Columns(string sheet)
        => _sheets.TryGetValue(sheet, out var entry) ? entry.Columns : [];

    public bool TryGet(string sheet, uint rowId, int columnIndex, out string text)
    {
        text = string.Empty;
        if (!_sheets.TryGetValue(sheet, out var entry)
            || !entry.ByColumn.TryGetValue(columnIndex, out var index)
            || !entry.Rows.TryGetValue(rowId, out var values)
            || index < 0
            || index >= values.Length)
        {
            return false;
        }

        return TryValue(values[index], out text);
    }

    public bool TryGet(string sheet, uint rowId, string columnName, out string text)
    {
        text = string.Empty;
        if (!_sheets.TryGetValue(sheet, out var entry)
            || !entry.ByName.TryGetValue(columnName, out var index)
            || !entry.Rows.TryGetValue(rowId, out var values)
            || index < 0
            || index >= values.Length)
        {
            return false;
        }

        return TryValue(values[index], out text);
    }

    private static bool TryValue(string? value, out string text)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() == "0")
        {
            text = string.Empty;
            return false;
        }

        text = value;
        return true;
    }

    private sealed record SheetEntry(
        NativeColumn[] Columns,
        Dictionary<int, int> ByColumn,
        Dictionary<string, int> ByName,
        Dictionary<uint, string[]> Rows);
}
