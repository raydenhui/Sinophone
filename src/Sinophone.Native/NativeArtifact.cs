namespace Sinophone.Native;

/// <summary>
/// Root of a <c>Sinophone.native.&lt;variant&gt;.json.gz</c> pack.
/// </summary>
/// <remarks>
/// A pack is keyed by sheet, row id, and string-column offset. It does not use the English
/// text as a key, so two rows that show the same English line keep their own translation.
/// </remarks>
public sealed class NativeArtifact
{
    /// <summary>Layout version. Bump when the JSON shape or the page rules change.</summary>
    public const int CurrentFormatVersion = 2;

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    /// <summary>Human readable tag, <c>CN</c> or <c>TC</c>.</summary>
    public string Language { get; set; } = string.Empty;

    public string GeneratedAt { get; set; } = string.Empty;

    /// <summary>The game version the source and target data came from.</summary>
    public string GameVersion { get; set; } = string.Empty;

    /// <summary>The dump the pack was built from, for support and logs.</summary>
    public string Source { get; set; } = string.Empty;

    public Dictionary<string, NativeSheet> Sheets { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>One sheet's columns and translated cells.</summary>
public sealed class NativeSheet
{
    /// <summary>String columns, in the order of <see cref="Rows"/> arrays.</summary>
    public NativeColumn[] Columns { get; set; } = [];

    /// <summary>Row id as text, then one value per column. Empty means "keep the game's text".</summary>
    public Dictionary<string, string[]> Rows { get; set; } = new(StringComparer.Ordinal);

    public NativeSheetStats Stats { get; set; } = new();
}

/// <summary>A string column in the target row.</summary>
public sealed class NativeColumn
{
    /// <summary>
    /// Datamining column index, the number the CSV's <c>key,0,1,...</c> row gives the column.
    /// The page builder matches it to the live EXH, which knows the byte offset.
    /// </summary>
    public int Index { get; set; }

    /// <summary>Datamining column name, for logs and coverage reports.</summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>What the builder saw while reading one sheet.</summary>
public sealed class NativeSheetStats
{
    public int RowsRead { get; set; }

    public int CellsRead { get; set; }

    public int EmptyCells { get; set; }

    /// <summary>Columns left out because they hold script data, not display text.</summary>
    public int ProtectedColumns { get; set; }

    /// <summary>Cells left empty because the text holds a macro this phase cannot encode.</summary>
    public int SkippedMacroCells { get; set; }

    /// <summary>Cells left empty because the text is not a valid SeString.</summary>
    public int SkippedInvalidCells { get; set; }

    public int SkippedRows { get; set; }
}
