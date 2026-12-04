namespace Sinophone.Native;

/// <summary>One string column in an EXH sheet: the column index and its pointer offset.</summary>
public readonly record struct ExhColumn(int Index, int Offset);

/// <summary>One EXD page: the first row id, also the number in its file name, and its row count.</summary>
public readonly record struct ExhPage(uint StartId, uint RowCount);

/// <summary>
/// The part of an EXH file the page builder needs.
/// </summary>
/// <remarks>
/// The header is 32 bytes: magic and version, four counts, the sheet variant, then the column,
/// page, and language tables. Only string columns (kind 0) carry a pointer into the row's string
/// pool.
/// </remarks>
public sealed class ExhSchema
{
    private const int HeaderSize = 32;

    private ExhSchema(
        int fixedSize,
        int variant,
        ExhColumn[] stringColumns,
        ExhPage[] pages,
        int[] languages)
    {
        FixedSize = fixedSize;
        Variant = variant;
        StringColumns = stringColumns;
        Pages = pages;
        Languages = languages;
    }

    public int FixedSize { get; }

    public int Variant { get; }

    public ExhColumn[] StringColumns { get; }

    public ExhPage[] Pages { get; }

    public int[] Languages { get; }

    public int[] StringOffsets => StringColumns.Select(static column => column.Offset).ToArray();

    public bool HasColumnIndex(int index)
        => StringColumns.Any(column => column.Index == index);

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
        var variant = BigEndian.UInt16(data, 16);

        var columnStart = HeaderSize;
        var pageStart = columnStart + columnCount * 4;
        var languageStart = pageStart + pageCount * 8;
        var languageEnd = languageStart + languageCount * 2;

        if (languageEnd > data.Length)
            throw new NativeFormatException("The EXH tables are cut off.");

        var columns = new List<ExhColumn>(columnCount);
        for (var i = 0; i < columnCount; i++)
        {
            var at = columnStart + i * 4;
            var kind = BigEndian.UInt16(data, at);
            var offset = BigEndian.UInt16(data, at + 2);
            if (kind != 0)
                continue;

            if (offset + 4 > fixedSize)
                throw new NativeFormatException($"EXH string offset {offset} is outside the fixed row.");

            columns.Add(new ExhColumn(i, offset));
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

        return new ExhSchema(fixedSize, variant, columns.ToArray(), pages, languages);
    }
}
