namespace Sinophone.Native;

/// <summary>
/// Fills empty cells and missing rows in the selected variant's sheet from the other variant.
/// </summary>
/// <remarks>
/// A native pack stores one string per column and row. A row the selected dump does not have yet
/// leaves the game's text in place. The fallback sheet supplies that cell, and the caller converts
/// it to the selected script before the page builder writes it.
/// </remarks>
public static class NativeSheetFallback
{
    /// <summary>
    /// Merges <paramref name="fallback"/> into <paramref name="primary"/>. A non-empty primary
    /// cell wins. A fallback cell is passed through <paramref name="convertFallback"/> only when it
    /// is used, so the selected variant's own text is never converted.
    /// </summary>
    public static NativeSheet? Merge(
        NativeSheet? primary,
        NativeSheet? fallback,
        Func<string, string> convertFallback)
    {
        if (primary is null && fallback is null)
            return null;

        if (fallback is null)
            return primary;

        if (primary is null || primary.Columns.Length == 0)
            return Converted(fallback, convertFallback);

        var fallbackColumnByIndex = new Dictionary<int, int>(fallback.Columns.Length);
        for (var i = 0; i < fallback.Columns.Length; i++)
            fallbackColumnByIndex[fallback.Columns[i].Index] = i;

        var rows = new Dictionary<string, string[]>(primary.Rows.Count, StringComparer.Ordinal);
        foreach (var (key, values) in primary.Rows)
        {
            fallback.Rows.TryGetValue(key, out var fallbackValues);
            rows[key] = MergeRow(values, fallbackValues, primary.Columns, fallbackColumnByIndex, convertFallback);
        }

        // A row the selected pack does not have yet can still come from the other variant.
        foreach (var (key, fallbackValues) in fallback.Rows)
        {
            if (rows.ContainsKey(key))
                continue;

            rows[key] = ConvertRow(fallbackValues, primary.Columns, fallbackColumnByIndex, convertFallback);
        }

        return new NativeSheet
        {
            Columns = primary.Columns,
            Rows = rows,
            Stats = primary.Stats,
        };
    }

    private static NativeSheet Converted(NativeSheet fallback, Func<string, string> convertFallback)
    {
        var rows = new Dictionary<string, string[]>(fallback.Rows.Count, StringComparer.Ordinal);
        foreach (var (key, values) in fallback.Rows)
        {
            var converted = new string[values.Length];
            for (var i = 0; i < values.Length; i++)
                converted[i] = ConvertValue(values[i], convertFallback);

            rows[key] = converted;
        }

        return new NativeSheet
        {
            Columns = fallback.Columns,
            Rows = rows,
            Stats = fallback.Stats,
        };
    }

    private static string[] MergeRow(
        string[] primaryValues,
        string[]? fallbackValues,
        NativeColumn[] columns,
        Dictionary<int, int> fallbackColumnByIndex,
        Func<string, string> convertFallback)
    {
        var merged = new string[columns.Length];
        for (var i = 0; i < columns.Length; i++)
        {
            var primaryValue = i < primaryValues.Length ? primaryValues[i] : string.Empty;
            if (!string.IsNullOrEmpty(primaryValue))
            {
                merged[i] = primaryValue;
                continue;
            }

            merged[i] = fallbackValues is not null
                        && fallbackColumnByIndex.TryGetValue(columns[i].Index, out var fallbackIndex)
                        && fallbackIndex < fallbackValues.Length
                ? ConvertValue(fallbackValues[fallbackIndex], convertFallback)
                : string.Empty;
        }

        return merged;
    }

    private static string[] ConvertRow(
        string[] fallbackValues,
        NativeColumn[] columns,
        Dictionary<int, int> fallbackColumnByIndex,
        Func<string, string> convertFallback)
    {
        var converted = new string[columns.Length];
        for (var i = 0; i < columns.Length; i++)
        {
            converted[i] = fallbackColumnByIndex.TryGetValue(columns[i].Index, out var fallbackIndex)
                           && fallbackIndex < fallbackValues.Length
                ? ConvertValue(fallbackValues[fallbackIndex], convertFallback)
                : string.Empty;
        }

        return converted;
    }

    private static string ConvertValue(string value, Func<string, string> convertFallback)
        => string.IsNullOrEmpty(value) ? value : convertFallback(value);
}
