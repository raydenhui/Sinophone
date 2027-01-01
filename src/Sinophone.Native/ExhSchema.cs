namespace Sinophone.Native;

/// <summary>One column in an EXH sheet: the column index, its row offset, and its EXH type kind.</summary>
public readonly record struct ExhColumn(int Index, int Offset, ushort Kind = 0);

/// <summary>One EXD page: the first row id, also the number in its file name, and its row count.</summary>
public readonly record struct ExhPage(uint StartId, uint RowCount);

/// <summary>
/// The part of an EXH file the page builder needs.
/// </summary>
/// <remarks>
/// The header is 32 bytes: magic and version, four counts, the sheet variant, then the column,
/// page, and language tables. Only string columns (kind 0) carry a pointer into the row's string
/// pool, while fixed columns (such as byte flags) are retained so row/cell filters can read their
/// offsets dynamically across patches.
/// </remarks>
public sealed class ExhSchema
{
    private const int HeaderSize = 32;
    private readonly int[] _stringOffsets;

    private ExhSchema(
        int fixedSize,
        int variant,
        ExhColumn[] columns,
        ExhColumn[] stringColumns,
        ExhPage[] pages,
        int[] languages)
    {
        FixedSize = fixedSize;
        Variant = variant;
        Columns = columns;
        StringColumns = stringColumns;
        Pages = pages;
        Languages = languages;

        _stringOffsets = new int[stringColumns.Length];
        for (var i = 0; i < stringColumns.Length; i++)
            _stringOffsets[i] = stringColumns[i].Offset;
    }

    public int FixedSize { get; }

    public int Variant { get; }

    /// <summary>Every column defined in the EXH header, indexed by EXH column index.</summary>
    public ExhColumn[] Columns { get; }

    public ExhColumn[] StringColumns { get; }

    public ExhPage[] Pages { get; }

    public int[] Languages { get; }

    public int[] StringOffsets => _stringOffsets;

    public bool HasColumnIndex(int index)
    {
        for (var i = 0; i < StringColumns.Length; i++)
        {
            if (StringColumns[i].Index == index)
                return true;
        }

        return false;
    }

    /// <summary>Looks up any EXH column definition (string or fixed) by its EXH column index.</summary>
    public bool TryGetColumn(int columnIndex, out ExhColumn column)
    {
        if ((uint)columnIndex < (uint)Columns.Length)
        {
            column = Columns[columnIndex];
            return true;
        }

        column = default;
        return false;
    }

    /// <summary>Looks up a column's EXH type kind and row byte offset by its EXH column index.</summary>
    public bool TryGetColumnOffset(int columnIndex, out ushort kind, out int offset)
    {
        if (TryGetColumn(columnIndex, out var column))
        {
            kind = column.Kind;
            offset = column.Offset;
            return true;
        }

        kind = 0;
        offset = 0;
        return false;
    }

    /// <summary>
    /// The page with this first row id, when the sheet has one. A page the game asks for is named
    /// by that id, so a schema without it cannot name the file.
    /// </summary>
    public bool TryGetPage(uint startId, out ExhPage page)
    {
        foreach (var candidate in Pages)
        {
            if (candidate.StartId != startId)
                continue;

            page = candidate;
            return true;
        }

        page = default;
        return false;
    }

    /// <summary>
    /// True when the sheet has no language variants: its language table holds only the
    /// <c>none</c> language. The game names such a page without a language suffix,
    /// <c>exd/&lt;sheet&gt;_&lt;start id&gt;.exd</c>.
    /// </summary>
    public bool IsLanguageAgnostic => Languages.Length == 1 && Languages[0] == 0;

    /// <summary>
    /// True when the sheet carries localized language variants rather than only <c>none</c>.
    /// Non-localized sheets contain binary data or internal identifiers and are skipped by
    /// every-sheet raw preparation.
    /// </summary>
    public bool HasLanguages => Languages.Length > 0 && !IsLanguageAgnostic;

    /// <summary>
    /// The suffix the game puts after the page's first row id: empty for a language-agnostic
    /// sheet, otherwise <c>_&lt;language&gt;</c>.
    /// </summary>
    public string PageSuffix(string language)
        => IsLanguageAgnostic ? string.Empty : $"_{language}";

    public static ExhSchema Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize
            || data[0] != (byte)'E'
            || data[1] != (byte)'X'
            || data[2] != (byte)'H'
            || data[3] != (byte)'F'
            || data[4] != 0
            || data[5] != 3)
        {
            throw new NativeFormatException("The EXH header is not EXHF version 3.");
        }

        var fixedSize = BigEndian.UInt16(data, 6);
        var columnCount = BigEndian.UInt16(data, 8);
        var pageCount = BigEndian.UInt16(data, 10);
        var languageCount = BigEndian.UInt16(data, 12);
        var variant = data[17];

        var columnStartLong = (long)HeaderSize;
        var pageStartLong = columnStartLong + (long)columnCount * 4L;
        var languageStartLong = pageStartLong + (long)pageCount * 8L;
        var languageEndLong = languageStartLong + (long)languageCount * 2L;

        if (languageEndLong > data.Length)
            throw new NativeFormatException("The EXH tables are cut off.");

        var columnStart = (int)columnStartLong;
        var pageStart = (int)pageStartLong;
        var languageStart = (int)languageStartLong;

        var allColumns = new ExhColumn[columnCount];
        var stringColumns = new List<ExhColumn>(columnCount);
        for (var i = 0; i < columnCount; i++)
        {
            var at = columnStart + i * 4;
            var kind = BigEndian.UInt16(data, at);
            var offset = BigEndian.UInt16(data, at + 2);
            var column = new ExhColumn(i, offset, kind);
            allColumns[i] = column;

            if (kind != 0)
                continue;

            if (offset > fixedSize - 4)
                throw new NativeFormatException($"EXH string offset {offset} is outside the fixed row.");

            stringColumns.Add(column);
        }

        var pages = new ExhPage[pageCount];
        for (var i = 0; i < pageCount; i++)
        {
            var at = pageStart + i * 8;
            pages[i] = new ExhPage(BigEndian.UInt32(data, at), BigEndian.UInt32(data, at + 4));
        }

        var languages = new int[languageCount];
        for (var i = 0; i < languageCount; i++)
            languages[i] = BigEndian.UInt16(data, languageStart + i * 2);

        return new ExhSchema(fixedSize, variant, allColumns, stringColumns.ToArray(), pages, languages);
    }
}
