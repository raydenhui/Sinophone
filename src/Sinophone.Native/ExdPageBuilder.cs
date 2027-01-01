namespace Sinophone.Native;

/// <summary>How a translated cell is written.</summary>
public enum NativePageTextMode
{
    /// <summary>Write the Chinese text only.</summary>
    Chinese,

    /// <summary>Write <c>中文 (English)</c>, using the game's original bytes for the English.</summary>
    Bilingual,
}

/// <summary>What one page patch did.</summary>
public sealed class NativePageBuildResult
{
    public required byte[] Data { get; init; }

    public bool Changed { get; init; }

    public int PatchedCells { get; init; }

    public int KeptCells { get; init; }

    public int SkippedCells { get; init; }

    /// <summary>Rows the raw page lacked and the live page supplied.</summary>
    public int AddedRows { get; init; }

    /// <summary>Empty raw cells filled from the live page.</summary>
    public int LiveFilledCells { get; init; }

    /// <summary>Set when the page was returned unchanged because something did not fit.</summary>
    public string? Error { get; init; }
}

/// <summary>Options for <see cref="ExdPageBuilder.BuildPage"/>.</summary>
public sealed record ExdPageBuildOptions(
    ExhPage? ExpectedPage = null,
    Func<string, string>? ConvertOutput = null,
    Func<string, string>? ConvertFallback = null,
    IReadOnlySet<int>? AllowedStringSlots = null,
    IReadOnlySet<int>? BilingualStringSlots = null,
    ScriptRowFilter RowFilter = ScriptRowFilter.All,
    RowFilterMode RowFilterMode = RowFilterMode.ScriptKey,
    bool MatchByScriptKey = false);

/// <summary>
/// Replaces the string cells of one EXD page with localized text.
/// </summary>
/// <remarks>
/// The fixed part of every row is copied byte for byte. Only the string pointers and the pool
/// change. A bad pointer, an unsupported macro, or a malformed page returns the original page,
/// because showing English is better than serving a page the game cannot read.
/// </remarks>
public static partial class ExdPageBuilder
{
    /// <summary>
    /// Merges the raw CN/TC page with the live client's page. A cell the raw page leaves empty
    /// takes the live text. A row the raw page lacks is added from the live page: the game's
    /// lookup would otherwise find nothing, and the window would draw blank. Every row and cell
    /// the raw page fills is kept byte for byte, so macros and inline values survive.
    /// </summary>
    public static NativePageBuildResult FillEmptyCells(
        ReadOnlySpan<byte> rawPage,
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        ExhPage? expectedPage = null)
    {
        var original = rawPage.ToArray();

        try
        {
            var raw = ExdFile.Parse(original);
            var game = ExdFile.Parse(gamePage);
            var rawRows = IndexRowsById(raw.Rows);

            // Follow the live game page's exact row keys and order. A row the raw page lacks
            // (for example a global-only feature like Configuration Sharing) keeps the live
            // English row; a CN/TC-only row the live client does not have is dropped so the
            // merged page always matches the live client's row table.
            var rows = new List<ExdRow>(game.Rows.Count);
            var fixedScratch = new byte[schema.FixedSize];
            var targetPool = new List<byte>(256);
            var filled = 0;
            var added = 0;
            var replaced = 0;

            foreach (var gameRow in game.Rows)
            {
                if (!rawRows.TryGetValue(gameRow.Key, out var rawRow))
                {
                    rows.Add(gameRow);
                    added++;
                    continue;
                }

                if (rawRow.SubRowCount != 1 || gameRow.SubRowCount != 1)
                {
                    if (rawRow.SubRowCount == gameRow.SubRowCount)
                    {
                        rows.Add(rawRow);
                    }
                    else
                    {
                        rows.Add(gameRow);
                        replaced++;
                    }

                    continue;
                }

                rows.Add(FillRow(rawRow, gameRow, schema, fixedScratch, targetPool, ref filled));
            }

            var dropped = raw.Rows.Count > game.Rows.Count - added;
            if (filled == 0 && added == 0 && replaced == 0 && !dropped)
                return new NativePageBuildResult { Data = original, KeptCells = raw.Rows.Count };

            return FinalizePage(
                rows,
                original,
                expectedPage,
                game.Rows,
                "The merged page",
                patched: filled,
                kept: 0,
                skipped: 0,
                added: added,
                liveFilled: filled);
        }
        catch (Exception ex) when (IsFormatFailure(ex))
        {
            return new NativePageBuildResult { Data = original, Error = ex.Message };
        }
    }

    /// <summary>
    /// Starts from the live client's rows and fixed bytes, replacing only the string slots in
    /// <paramref name="allowedStringSlots"/> with non-empty raw cells from <paramref name="rawPage"/>
    /// (keeping the live cell when a raw cell is empty or a row is missing). Protects non-display
    /// string columns and supports column-split sub-components on the fast raw-page path.
    /// </summary>
    public static NativePageBuildResult MergeSelectedSlots(
        ReadOnlySpan<byte> rawPage,
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        IReadOnlySet<int> allowedStringSlots,
        ExhPage? expectedPage = null)
    {
        var liveOriginal = gamePage.ToArray();
        if (allowedStringSlots.Count == 0 || schema.StringColumns.Length == 0)
            return new NativePageBuildResult { Data = liveOriginal };

        return TransformLiveRowsWithRaw(
            rawPage,
            liveOriginal,
            schema,
            expectedPage,
            "The slot-filtered page",
            (ExdRow gameRow, ExdRow rawRow, byte[] fixedScratch, List<byte> targetPool, ref int patched) =>
                MergeRowSlots(gameRow, rawRow, schema, allowedStringSlots, fixedScratch, targetPool, ref patched));
    }

    private delegate ExdRow RowMergeFunc(ExdRow gameRow, ExdRow rawRow, byte[] fixedScratch, List<byte> targetPool, ref int patched);

    private static NativePageBuildResult TransformLiveRowsWithRaw(
        ReadOnlySpan<byte> rawPage,
        byte[] liveOriginal,
        ExhSchema schema,
        ExhPage? expectedPage,
        string pageLabel,
        RowMergeFunc mergeRow,
        Func<ExdRow, bool>? shouldTransformRow = null)
    {
        try
        {
            var raw = ExdFile.Parse(rawPage);
            var game = ExdFile.Parse(liveOriginal);
            var rawRowsById = IndexRowsById(raw.Rows);

            var rows = new List<ExdRow>(game.Rows.Count);
            var fixedScratch = new byte[schema.FixedSize];
            var targetPool = new List<byte>(256);
            var patched = 0;
            var kept = 0;
            var added = 0;

            foreach (var gameRow in game.Rows)
            {
                if (gameRow.SubRowCount != 1 || gameRow.Payload.Length < schema.FixedSize)
                {
                    rows.Add(gameRow);
                    kept++;
                    continue;
                }

                if (shouldTransformRow is not null && !shouldTransformRow(gameRow))
                {
                    rows.Add(gameRow);
                    kept++;
                    continue;
                }

                if (!rawRowsById.TryGetValue(gameRow.Key, out var rawRow)
                    || rawRow.SubRowCount != 1
                    || rawRow.Payload.Length < schema.FixedSize)
                {
                    rows.Add(gameRow);
                    added++;
                    continue;
                }

                var mergedRow = mergeRow(gameRow, rawRow, fixedScratch, targetPool, ref patched);
                if (ReferenceEquals(mergedRow, gameRow))
                    kept++;

                rows.Add(mergedRow);
            }

            if (patched == 0)
            {
                return new NativePageBuildResult
                {
                    Data = liveOriginal,
                    Changed = false,
                    KeptCells = kept,
                    AddedRows = added,
                };
            }

            return FinalizePage(rows, liveOriginal, expectedPage, game.Rows, pageLabel, patched, kept, 0, added);
        }
        catch (Exception ex) when (IsFormatFailure(ex))
        {
            return new NativePageBuildResult { Data = liveOriginal, Error = ex.Message };
        }
    }

    /// <summary>Fills the empty cells of one raw row from the same row in the live page.</summary>
    private static ExdRow FillRow(
        ExdRow row,
        ExdRow source,
        ExhSchema schema,
        byte[] fixedScratch,
        List<byte> targetPool,
        ref int filled)
    {
        if (row.Payload.Length < schema.FixedSize || source.Payload.Length < schema.FixedSize)
            return row;

        var rowFixed = row.Payload.AsSpan(0, schema.FixedSize);
        rowFixed.CopyTo(fixedScratch);
        var sourceFixed = source.Payload.AsSpan(0, schema.FixedSize);
        var pool = row.Payload.AsSpan(schema.FixedSize);
        var sourcePool = source.Payload.AsSpan(schema.FixedSize);
        targetPool.Clear();
        var changed = false;

        foreach (var column in schema.StringColumns)
        {
            var text = ExdRowReader.ReadStringCell(rowFixed, pool, column.Offset, row.Key);
            if (text.IsEmpty
                && ExdRowReader.TryReadNonEmptyCell(sourceFixed, sourcePool, column.Offset, out var sourceText))
            {
                text = sourceText;
                changed = true;
                filled++;
            }

            WritePoolCell(fixedScratch, targetPool, column.Offset, text);
        }

        return changed ? BuildRow(row, fixedScratch, targetPool) : row;
    }

    private static ExdRow MergeRowSlots(
        ExdRow gameRow,
        ExdRow rawRow,
        ExhSchema schema,
        IReadOnlySet<int>? allowedStringSlots,
        byte[] fixedScratch,
        List<byte> targetPool,
        ref int patched,
        int firstPatchedSlot = 0)
    {
        var gameFixed = gameRow.Payload.AsSpan(0, schema.FixedSize);
        gameFixed.CopyTo(fixedScratch);
        var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
        var rawFixed = rawRow.Payload.AsSpan(0, schema.FixedSize);
        var rawPool = rawRow.Payload.AsSpan(schema.FixedSize);
        targetPool.Clear();
        var rowChanged = false;

        for (var slot = 0; slot < schema.StringColumns.Length; slot++)
        {
            var column = schema.StringColumns[slot];
            var gameCell = ExdRowReader.ReadStringCell(gameFixed, gamePool, column.Offset, gameRow.Key);
            var chosen = gameCell;

            if (slot >= firstPatchedSlot && (allowedStringSlots is null || allowedStringSlots.Contains(slot)))
            {
                var rawCell = ExdRowReader.ReadStringCell(rawFixed, rawPool, column.Offset, rawRow.Key);
                if (!rawCell.IsEmpty && !rawCell.SequenceEqual(gameCell))
                {
                    chosen = rawCell;
                    rowChanged = true;
                    patched++;
                }
            }

            WritePoolCell(fixedScratch, targetPool, column.Offset, chosen);
        }

        return rowChanged ? BuildRow(gameRow, fixedScratch, targetPool) : gameRow;
    }

    private static void WritePoolCell(
        byte[] fixedPart,
        List<byte> targetPool,
        int columnOffset,
        ReadOnlySpan<byte> cellBytes)
    {
        BigEndian.WriteUInt32(fixedPart, columnOffset, (uint)targetPool.Count);
        ExdRowReader.AppendSpan(targetPool, cellBytes);
        targetPool.Add(0);
    }

    private static ExdRow BuildRow(ExdRow template, byte[] fixedPart, List<byte> targetPool)
    {
        var payload = new byte[fixedPart.Length + targetPool.Count];
        fixedPart.CopyTo(payload, 0);
        targetPool.CopyTo(payload, fixedPart.Length);
        return new ExdRow(template.Key, template.SubRowCount, payload, ExdFile.PaddingFor(payload.Length));
    }

    private static Dictionary<uint, ExdRow> IndexRowsById(IReadOnlyList<ExdRow> rows)
    {
        var map = new Dictionary<uint, ExdRow>(rows.Count);
        foreach (var row in rows)
            map[row.Key] = row;
        return map;
    }

    private static NativePageBuildResult FinalizePage(
        List<ExdRow> rows,
        byte[] fallbackOriginal,
        ExhPage? expectedPage,
        IReadOnlyList<ExdRow>? gameRows,
        string pageLabel,
        int patched,
        int kept,
        int skipped,
        int added,
        int liveFilled = 0)
    {
        if (expectedPage is { } expected
            && gameRows is not null
            && !CarriesExpectedPage(rows, expected, gameRows))
        {
            return new NativePageBuildResult
            {
                Data = fallbackOriginal,
                Error = $"{pageLabel} does not hold the {expected.RowCount} row(s) expected at {expected.StartId}.",
            };
        }

        var built = new ExdFile(rows).Build();
        ValidateBuiltPage(built);

        return new NativePageBuildResult
        {
            Data = built,
            Changed = true,
            PatchedCells = patched,
            KeptCells = kept,
            SkippedCells = skipped,
            AddedRows = added,
            LiveFilledCells = liveFilled,
        };
    }

    [System.Diagnostics.Conditional("DEBUG")]
    private static void ValidateBuiltPage(byte[] built)
        => ExdFile.Parse(built);

    /// <summary>True when the merged rows fit the live page and EXH range.</summary>
    private static bool CarriesExpectedPage(
        IReadOnlyList<ExdRow> rows,
        ExhPage page,
        IReadOnlyList<ExdRow> gameRows)
    {
        if (page.RowCount == 0 || rows.Count == 0 || rows.Count != gameRows.Count)
            return false;

        // Dense pages have rows.Count == page.RowCount; sparse pages (such as Addon) carry fewer
        // rows within [StartId, StartId + RowCount). Require every key to stay within the EXH
        // page window in strictly ascending order and match the live game page's row count.
        var maxKey = (ulong)page.StartId + page.RowCount - 1;
        for (var i = 0; i < rows.Count; i++)
        {
            var key = rows[i].Key;
            if (key < page.StartId || key > maxKey)
                return false;
            if (i > 0 && key <= rows[i - 1].Key)
                return false;
        }

        return true;
    }

    private static bool IsFormatFailure(Exception ex)
        => ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException;
}
