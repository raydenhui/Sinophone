using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Copies one sheet with only the named string columns. A rule that names no column keeps the
/// whole sheet.
/// </summary>
/// <remarks>
/// This is how a bilingual item name leaves its description alone: the page patcher only sees
/// the <c>Name</c> column, and every other cell stays the game's text.
/// </remarks>
public static class NativeSheetFilter
{
    public static NativeSheet? Filter(NativeSheet sheet, IReadOnlyList<string> columns)
    {
        if (columns.Count == 0)
            return sheet;

        var wanted = new HashSet<string>(columns, StringComparer.Ordinal);
        var indices = new List<int>();
        for (var i = 0; i < sheet.Columns.Length; i++)
        {
            if (wanted.Contains(sheet.Columns[i].Name))
                indices.Add(i);
        }

        if (indices.Count == 0)
            return null;

        var selected = new NativeSheet
        {
            Columns = indices.Select(index => sheet.Columns[index]).ToArray(),
            Stats = sheet.Stats,
        };

        foreach (var (rowKey, values) in sheet.Rows)
        {
            var projected = new string[indices.Count];
            for (var i = 0; i < indices.Count; i++)
                projected[i] = indices[i] < values.Length ? values[indices[i]] : string.Empty;

            selected.Rows[rowKey] = projected;
        }

        return selected;
    }

    /// <summary>Stable text for the cache key: sheet, mode, and the columns it keeps.</summary>
    public static string CachePart(NativeSheetRule rule, NativePageTextMode mode)
        => $"{rule.Sheet}:{mode}:{string.Join(",", rule.Columns)}";
}
