using System.Globalization;
using System.Text;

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

    /// <summary>Set when the page was returned unchanged because something did not fit.</summary>
    public string? Error { get; init; }
}

/// <summary>
/// Replaces the string cells of one EXD page with the pack's text.
/// </summary>
/// <remarks>
/// The fixed part of every row is copied byte for byte. Only the string pointers and the pool
/// change. A bad pointer, an unsupported macro, or a malformed page returns the original page,
/// because showing English is better than serving a page the game cannot read.
/// </remarks>
public static class ExdPageBuilder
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
        byte[] original = rawPage.ToArray();

        try
        {
            var raw = ExdFile.Parse(original);
            var game = ExdFile.Parse(gamePage);

            var rawRows = new Dictionary<uint, ExdRow>(raw.Rows.Count);
            foreach (var row in raw.Rows)
                rawRows[row.Key] = row;

            // Follow the live game page's exact row keys and order. A row the raw page lacks
            // (for example a global-only feature like Configuration Sharing) keeps the live
            // English row; a CN/TC-only row the live client does not have is dropped so the
            // merged page always matches the live client's row table.
            var rows = new List<ExdRow>(game.Rows.Count);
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

                rows.Add(FillRow(rawRow, gameRow, schema, ref filled));
            }

            var dropped = raw.Rows.Count > game.Rows.Count - added;
            if (filled == 0 && added == 0 && replaced == 0 && !dropped)
                return new NativePageBuildResult { Data = original, KeptCells = raw.Rows.Count };

            if (expectedPage is { } expected && !CarriesExpectedPage(rows, expected, game.Rows))
            {
                return new NativePageBuildResult
                {
                    Data = original,
                    Error =
                        $"The merged page does not hold the {expected.RowCount} row(s) expected at {expected.StartId}.",
                };
            }

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);

            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = filled,
                AddedRows = added,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = original, Error = ex.Message };
        }
    }

    /// <summary>
    /// Fast check for whether any single-row entry in a live script EXD page belongs to a row
    /// category enabled by <paramref name="allowedRows"/>. Lets callers skip raw reading and disk
    /// writes for script sheets with zero matching rows.
    /// </summary>
    public static bool HasMatchingScriptRow(
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        ScriptRowFilter allowedRows)
    {
        if (allowedRows == ScriptRowFilter.None)
            return false;

        if (allowedRows == ScriptRowFilter.All)
            return true;

        if (schema.StringColumns.Length < 2)
            return false;

        try
        {
            var game = ExdFile.Parse(gamePage);
            var keyOffset = schema.StringColumns[0].Offset;
            var textOffset = schema.StringColumns[1].Offset;

            foreach (var row in game.Rows)
            {
                if (row.SubRowCount != 1 || row.Payload.Length < schema.FixedSize)
                    continue;

                var fixedPart = row.Payload.AsSpan(0, schema.FixedSize);
                var pool = row.Payload.AsSpan(schema.FixedSize);
                var keyBytes = ReadPoolCell(fixedPart, pool, keyOffset, row.Key);
                if (keyBytes.IsEmpty && ReadPoolCell(fixedPart, pool, textOffset, row.Key).IsEmpty)
                    continue;

                if (ScriptRowClassifier.MatchesUtf8(keyBytes, allowedRows))
                    return true;
            }

            return false;
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>
    /// Builds a row-filtered script EXD page from a raw CN/TC page and the live client's page.
    /// Rows whose column-0 script key belongs to <paramref name="allowedRows"/> take Chinese
    /// display text from the raw page (keeping column 0 and non-string bytes from the live page,
    /// and falling back to live text when a raw cell is empty). Every other row keeps the live
    /// client's row byte for byte.
    /// </summary>
    public static NativePageBuildResult FilterScriptRows(
        ReadOnlySpan<byte> rawPage,
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        ScriptRowFilter allowedRows,
        ExhPage? expectedPage = null)
    {
        if (allowedRows == ScriptRowFilter.All)
            return FillEmptyCells(rawPage, gamePage, schema, expectedPage);

        byte[] liveOriginal = gamePage.ToArray();
        if (allowedRows == ScriptRowFilter.None)
            return new NativePageBuildResult { Data = liveOriginal };

        if (schema.StringColumns.Length < 2)
        {
            return new NativePageBuildResult
            {
                Data = liveOriginal,
                Error = "Script row filtering requires at least two string columns.",
            };
        }

        try
        {
            var raw = ExdFile.Parse(rawPage);
            var game = ExdFile.Parse(liveOriginal);

            var rawRowsById = new Dictionary<uint, ExdRow>(raw.Rows.Count);
            foreach (var row in raw.Rows)
                rawRowsById[row.Key] = row;

            Dictionary<string, ExdRow>? rawRowsByScriptKey = null;
            var keyOffset = schema.StringColumns[0].Offset;

            var rows = new List<ExdRow>(game.Rows.Count);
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

                var gameFixed = gameRow.Payload.AsSpan(0, schema.FixedSize);
                var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
                var gameKeyBytes = ReadPoolCell(gameFixed, gamePool, keyOffset, gameRow.Key);

                if (!ScriptRowClassifier.MatchesUtf8(gameKeyBytes, allowedRows))
                {
                    rows.Add(gameRow);
                    kept++;
                    continue;
                }

                if (!TryFindMatchingRawScriptRow(
                        rawRowsById,
                        raw.Rows,
                        ref rawRowsByScriptKey,
                        gameRow.Key,
                        gameKeyBytes,
                        schema,
                        allowedRows,
                        out var rawRow))
                {
                    rows.Add(gameRow);
                    added++;
                    continue;
                }

                var mergedRow = MergeScriptRow(gameRow, rawRow, schema, ref patched);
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

            if (expectedPage is { } expected && !CarriesExpectedPage(rows, expected, game.Rows))
            {
                return new NativePageBuildResult
                {
                    Data = liveOriginal,
                    Error =
                        $"The filtered page does not hold the {expected.RowCount} row(s) expected at {expected.StartId}.",
                };
            }

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);

            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = patched,
                KeptCells = kept,
                AddedRows = added,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = liveOriginal, Error = ex.Message };
        }
    }

    private static bool TryFindMatchingRawScriptRow(
        Dictionary<uint, ExdRow> rawRowsById,
        IReadOnlyList<ExdRow> allRawRows,
        ref Dictionary<string, ExdRow>? rawRowsByScriptKey,
        uint rowId,
        ReadOnlySpan<byte> gameKeyBytes,
        ExhSchema schema,
        ScriptRowFilter allowedRows,
        out ExdRow rawRow)
    {
        var keyOffset = schema.StringColumns[0].Offset;

        if (rawRowsById.TryGetValue(rowId, out var byId)
            && byId.SubRowCount == 1
            && byId.Payload.Length >= schema.FixedSize)
        {
            var rawKeyBytes = ReadPoolCell(
                byId.Payload.AsSpan(0, schema.FixedSize),
                byId.Payload.AsSpan(schema.FixedSize),
                keyOffset,
                byId.Key);

            if (gameKeyBytes.IsEmpty)
            {
                if (rawKeyBytes.IsEmpty || ScriptRowClassifier.MatchesUtf8(rawKeyBytes, allowedRows))
                {
                    rawRow = byId;
                    return true;
                }

                rawRow = null!;
                return false;
            }

            if (rawKeyBytes.SequenceEqual(gameKeyBytes))
            {
                rawRow = byId;
                return true;
            }
        }

        if (!gameKeyBytes.IsEmpty)
        {
            if (rawRowsByScriptKey is null)
            {
                rawRowsByScriptKey = new Dictionary<string, ExdRow>(allRawRows.Count, StringComparer.Ordinal);
                foreach (var candidate in allRawRows)
                {
                    if (candidate.SubRowCount != 1 || candidate.Payload.Length < schema.FixedSize)
                        continue;

                    var candidateKey = ReadPoolCell(
                        candidate.Payload.AsSpan(0, schema.FixedSize),
                        candidate.Payload.AsSpan(schema.FixedSize),
                        keyOffset,
                        candidate.Key);
                    if (!candidateKey.IsEmpty)
                        rawRowsByScriptKey.TryAdd(Encoding.UTF8.GetString(candidateKey), candidate);
                }
            }

            if (rawRowsByScriptKey.TryGetValue(Encoding.UTF8.GetString(gameKeyBytes), out var byKey))
            {
                rawRow = byKey;
                return true;
            }
        }

        rawRow = null!;
        return false;
    }

    private static ExdRow MergeScriptRow(
        ExdRow gameRow,
        ExdRow rawRow,
        ExhSchema schema,
        ref int patched)
    {
        var fixedPart = gameRow.Payload.AsSpan(0, schema.FixedSize).ToArray();
        var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
        var rawFixed = rawRow.Payload.AsSpan(0, schema.FixedSize);
        var rawPool = rawRow.Payload.AsSpan(schema.FixedSize);
        var targetPool = new List<byte>(rawPool.Length);
        var rowChanged = false;

        for (var slot = 0; slot < schema.StringColumns.Length; slot++)
        {
            var column = schema.StringColumns[slot];
            var gameCell = ReadPoolCell(fixedPart, gamePool, column.Offset, gameRow.Key);
            var chosen = gameCell;

            if (slot > 0)
            {
                var rawCell = ReadPoolCell(rawFixed, rawPool, column.Offset, rawRow.Key);
                if (!rawCell.IsEmpty && !rawCell.SequenceEqual(gameCell))
                {
                    chosen = rawCell;
                    rowChanged = true;
                    patched++;
                }
            }

            BigEndian.WriteUInt32(fixedPart, column.Offset, (uint)targetPool.Count);
            targetPool.AddRange(chosen.ToArray());
            targetPool.Add(0);
        }

        if (!rowChanged)
            return gameRow;

        var payload = new byte[fixedPart.Length + targetPool.Count];
        fixedPart.CopyTo(payload, 0);
        targetPool.CopyTo(payload, fixedPart.Length);
        return new ExdRow(gameRow.Key, gameRow.SubRowCount, payload, ExdFile.PaddingFor(payload.Length));
    }

    /// <summary>
    /// Fast check for whether any single-row entry in a choice-capable sheet (such as
    /// <c>GoldSaucerTalk</c>) belongs to a category enabled by <paramref name="allowedRows"/>.
    /// </summary>
    public static bool HasMatchingChoiceRow(
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        ScriptRowFilter allowedRows)
    {
        if (allowedRows == ScriptRowFilter.None)
            return false;

        if (allowedRows == ScriptRowFilter.All)
            return true;

        if (schema.StringColumns.Length < 2)
            return false;

        try
        {
            var game = ExdFile.Parse(gamePage);
            foreach (var row in game.Rows)
            {
                if (row.SubRowCount != 1 || row.Payload.Length < schema.FixedSize)
                    continue;

                var fixedPart = row.Payload.AsSpan(0, schema.FixedSize);
                var pool = row.Payload.AsSpan(schema.FixedSize);
                if ((ClassifyChoiceRow(fixedPart, pool, schema, row.Key) & allowedRows) != 0)
                    return true;
            }

            return false;
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>
    /// Builds a row-filtered page for a sheet whose rows hold dialogue in slot 0 and optional
    /// selection choices in slots 1..N (such as <c>GoldSaucerTalk</c>). Rows with any non-empty
    /// choice column are classified as <see cref="ScriptRowFilter.Selection"/>; rows with text only
    /// in slot 0 are <see cref="ScriptRowFilter.Dialogue"/>. Matching rows take all string slots
    /// (including slot 0) from <paramref name="rawPage"/> by row ID; non-matching rows keep the
    /// live client bytes.
    /// </summary>
    public static NativePageBuildResult FilterChoiceRows(
        ReadOnlySpan<byte> rawPage,
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        ScriptRowFilter allowedRows,
        ExhPage? expectedPage = null)
    {
        if (allowedRows == ScriptRowFilter.All)
            return FillEmptyCells(rawPage, gamePage, schema, expectedPage);

        byte[] liveOriginal = gamePage.ToArray();
        if (allowedRows == ScriptRowFilter.None)
            return new NativePageBuildResult { Data = liveOriginal };

        if (schema.StringColumns.Length < 2)
        {
            return new NativePageBuildResult
            {
                Data = liveOriginal,
                Error = "Choice row filtering requires at least two string columns.",
            };
        }

        try
        {
            var raw = ExdFile.Parse(rawPage);
            var game = ExdFile.Parse(liveOriginal);

            var rawRowsById = new Dictionary<uint, ExdRow>(raw.Rows.Count);
            foreach (var row in raw.Rows)
                rawRowsById[row.Key] = row;

            var rows = new List<ExdRow>(game.Rows.Count);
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

                var gameFixed = gameRow.Payload.AsSpan(0, schema.FixedSize);
                var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
                var category = ClassifyChoiceRow(gameFixed, gamePool, schema, gameRow.Key);

                if ((category & allowedRows) == 0)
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

                var mergedRow = MergeChoiceRow(gameRow, rawRow, schema, ref patched);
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

            if (expectedPage is { } expected && !CarriesExpectedPage(rows, expected, game.Rows))
            {
                return new NativePageBuildResult
                {
                    Data = liveOriginal,
                    Error =
                        $"The filtered page does not hold the {expected.RowCount} row(s) expected at {expected.StartId}.",
                };
            }

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);

            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = patched,
                KeptCells = kept,
                AddedRows = added,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = liveOriginal, Error = ex.Message };
        }
    }

    private static ScriptRowFilter ClassifyChoiceRow(
        ReadOnlySpan<byte> rowFixed,
        ReadOnlySpan<byte> pool,
        ExhSchema schema,
        uint rowKey)
    {
        for (var slot = 1; slot < schema.StringColumns.Length; slot++)
        {
            if (!ReadPoolCell(rowFixed, pool, schema.StringColumns[slot].Offset, rowKey).IsEmpty)
                return ScriptRowFilter.Selection;
        }

        return ReadPoolCell(rowFixed, pool, schema.StringColumns[0].Offset, rowKey).IsEmpty
            ? ScriptRowFilter.None
            : ScriptRowFilter.Dialogue;
    }

    private const ushort ExhColumnKindUInt8 = 3;
    private const int NpcYellOutputTypeColumnIndex = 4;
    private const byte NpcYellOutputShowBalloon = 0x02;
    private const byte NpcYellOutputShowBattleTalk = 0x04;
    private const int FateEventSlotCount = 8;
    private const int FateEventWidgetTypeFirstColumnIndex = 48;
    private const int FateEventTextFirstColumnIndex = 56;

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
        byte[] liveOriginal = gamePage.ToArray();
        if (allowedStringSlots.Count == 0 || schema.StringColumns.Length == 0)
            return new NativePageBuildResult { Data = liveOriginal };

        try
        {
            var raw = ExdFile.Parse(rawPage);
            var game = ExdFile.Parse(liveOriginal);

            var rawRowsById = new Dictionary<uint, ExdRow>(raw.Rows.Count);
            foreach (var row in raw.Rows)
                rawRowsById[row.Key] = row;

            var rows = new List<ExdRow>(game.Rows.Count);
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

                if (!rawRowsById.TryGetValue(gameRow.Key, out var rawRow)
                    || rawRow.SubRowCount != 1
                    || rawRow.Payload.Length < schema.FixedSize)
                {
                    rows.Add(gameRow);
                    added++;
                    continue;
                }

                var mergedRow = MergeRowSlots(gameRow, rawRow, schema, allowedStringSlots, ref patched);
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

            if (expectedPage is { } expected && !CarriesExpectedPage(rows, expected, game.Rows))
            {
                return new NativePageBuildResult
                {
                    Data = liveOriginal,
                    Error =
                        $"The slot-filtered page does not hold the {expected.RowCount} row(s) expected at {expected.StartId}.",
                };
            }

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);

            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = patched,
                KeptCells = kept,
                AddedRows = added,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = liveOriginal, Error = ex.Message };
        }
    }

    /// <summary>
    /// Fast check for whether any single-row entry in a live <c>NpcYell</c> EXD page has an
    /// <c>OutputType</c> (EXH column 4, <c>byte</c>) matching <paramref name="allowedRows"/>.
    /// Fails closed when the schema does not carry a byte column at EXH index 4.
    /// </summary>
    public static bool HasMatchingNpcYellRow(
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        ScriptRowFilter allowedRows)
    {
        if (allowedRows == ScriptRowFilter.None)
            return false;

        if (allowedRows == ScriptRowFilter.All)
            return true;

        if (!TryGetNpcYellOutputTypeOffset(schema, out var outputOffset))
            return false;

        try
        {
            var game = ExdFile.Parse(gamePage);
            foreach (var row in game.Rows)
            {
                if (row.SubRowCount != 1 || row.Payload.Length < schema.FixedSize)
                    continue;

                if ((ClassifyNpcYellOutput(row.Payload[outputOffset]) & allowedRows) != 0)
                    return true;
            }

            return false;
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>
    /// Builds a row-filtered <c>NpcYell</c> EXD page using the live <c>OutputType</c> byte column
    /// (EXH index 4): bit <c>0x02</c> maps to <see cref="ScriptRowFilter.ChatBubbles"/> and bit
    /// <c>0x04</c> maps to <see cref="ScriptRowFilter.BattleTalk"/>. Rows carrying both flags
    /// (<c>0x07</c>) match when either category is enabled.
    /// </summary>
    public static NativePageBuildResult FilterNpcYellRows(
        ReadOnlySpan<byte> rawPage,
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        ScriptRowFilter allowedRows,
        ExhPage? expectedPage = null,
        IReadOnlySet<int>? allowedStringSlots = null)
    {
        if (allowedRows == ScriptRowFilter.All)
        {
            return allowedStringSlots is not null
                ? MergeSelectedSlots(rawPage, gamePage, schema, allowedStringSlots, expectedPage)
                : FillEmptyCells(rawPage, gamePage, schema, expectedPage);
        }

        byte[] liveOriginal = gamePage.ToArray();
        if (allowedRows == ScriptRowFilter.None || allowedStringSlots is { Count: 0 })
            return new NativePageBuildResult { Data = liveOriginal };

        if (!TryGetNpcYellOutputTypeOffset(schema, out var outputOffset))
        {
            return new NativePageBuildResult
            {
                Data = liveOriginal,
                Error = "NpcYell row filtering requires a byte OutputType column at EXH index 4.",
            };
        }

        try
        {
            var raw = ExdFile.Parse(rawPage);
            var game = ExdFile.Parse(liveOriginal);

            var rawRowsById = new Dictionary<uint, ExdRow>(raw.Rows.Count);
            foreach (var row in raw.Rows)
                rawRowsById[row.Key] = row;

            var rows = new List<ExdRow>(game.Rows.Count);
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

                var category = ClassifyNpcYellOutput(gameRow.Payload[outputOffset]);
                if ((category & allowedRows) == 0)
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

                var mergedRow = MergeRowSlots(gameRow, rawRow, schema, allowedStringSlots, ref patched);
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

            if (expectedPage is { } expected && !CarriesExpectedPage(rows, expected, game.Rows))
            {
                return new NativePageBuildResult
                {
                    Data = liveOriginal,
                    Error =
                        $"The filtered page does not hold the {expected.RowCount} row(s) expected at {expected.StartId}.",
                };
            }

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);

            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = patched,
                KeptCells = kept,
                AddedRows = added,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = liveOriginal, Error = ex.Message };
        }
    }

    /// <summary>
    /// Fast check for whether any non-empty <c>Text[0..7]</c> cell in a live <c>FateEvent</c>
    /// page has a paired <c>EventParameters[0..7].WidgetType</c> byte (EXH columns 48..55)
    /// matching <paramref name="allowedRows"/>. Fails closed if the schema does not match.
    /// </summary>
    public static bool HasMatchingFateEventRow(
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        ScriptRowFilter allowedRows)
    {
        if (allowedRows == ScriptRowFilter.None)
            return false;

        if (allowedRows == ScriptRowFilter.All)
            return true;

        if (!TryGetFateEventWidgetOffsets(schema, out var widgetOffsets))
            return false;

        try
        {
            var game = ExdFile.Parse(gamePage);
            foreach (var row in game.Rows)
            {
                if (row.SubRowCount != 1 || row.Payload.Length < schema.FixedSize)
                    continue;

                var fixedPart = row.Payload.AsSpan(0, schema.FixedSize);
                var pool = row.Payload.AsSpan(schema.FixedSize);
                for (var slot = 0; slot < FateEventSlotCount; slot++)
                {
                    if ((ClassifyFateEventWidget(fixedPart[widgetOffsets[slot]]) & allowedRows) == 0)
                        continue;

                    if (!ReadPoolCell(fixedPart, pool, schema.StringColumns[slot].Offset, row.Key).IsEmpty)
                        return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>
    /// Builds a per-cell filtered <c>FateEvent</c> EXD page using <c>WidgetType[0..7]</c>
    /// (EXH byte columns 48..55) paired with <c>Text[0..7]</c> (EXH string columns 56..63).
    /// <c>WidgetType</c> 0 and 1 map to <see cref="ScriptRowFilter.Dialogue"/>; 2 and 3 map to
    /// <see cref="ScriptRowFilter.Selection"/>. Only matching cells are replaced per row.
    /// </summary>
    public static NativePageBuildResult FilterFateEventCells(
        ReadOnlySpan<byte> rawPage,
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        ScriptRowFilter allowedRows,
        ExhPage? expectedPage = null,
        IReadOnlySet<int>? allowedStringSlots = null)
    {
        if (allowedRows == ScriptRowFilter.All)
        {
            return allowedStringSlots is not null
                ? MergeSelectedSlots(rawPage, gamePage, schema, allowedStringSlots, expectedPage)
                : FillEmptyCells(rawPage, gamePage, schema, expectedPage);
        }

        byte[] liveOriginal = gamePage.ToArray();
        if (allowedRows == ScriptRowFilter.None || allowedStringSlots is { Count: 0 })
            return new NativePageBuildResult { Data = liveOriginal };

        if (!TryGetFateEventWidgetOffsets(schema, out var widgetOffsets))
        {
            return new NativePageBuildResult
            {
                Data = liveOriginal,
                Error = "FateEvent cell filtering requires 8 WidgetType byte columns (48..55) and 8 Text string columns (56..63).",
            };
        }

        try
        {
            var raw = ExdFile.Parse(rawPage);
            var game = ExdFile.Parse(liveOriginal);

            var rawRowsById = new Dictionary<uint, ExdRow>(raw.Rows.Count);
            foreach (var row in raw.Rows)
                rawRowsById[row.Key] = row;

            var rows = new List<ExdRow>(game.Rows.Count);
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

                if (!rawRowsById.TryGetValue(gameRow.Key, out var rawRow)
                    || rawRow.SubRowCount != 1
                    || rawRow.Payload.Length < schema.FixedSize)
                {
                    rows.Add(gameRow);
                    added++;
                    continue;
                }

                var mergedRow = MergeFateEventRow(
                    gameRow,
                    rawRow,
                    schema,
                    widgetOffsets,
                    allowedRows,
                    allowedStringSlots,
                    ref patched);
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

            if (expectedPage is { } expected && !CarriesExpectedPage(rows, expected, game.Rows))
            {
                return new NativePageBuildResult
                {
                    Data = liveOriginal,
                    Error =
                        $"The filtered page does not hold the {expected.RowCount} row(s) expected at {expected.StartId}.",
                };
            }

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);

            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = patched,
                KeptCells = kept,
                AddedRows = added,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = liveOriginal, Error = ex.Message };
        }
    }

    private static bool TryGetNpcYellOutputTypeOffset(ExhSchema schema, out int outputOffset)
    {
        outputOffset = 0;
        if (schema.StringColumns.Length == 0)
            return false;

        if (!schema.TryGetColumnOffset(NpcYellOutputTypeColumnIndex, out var kind, out var offset))
            return false;

        if (kind != ExhColumnKindUInt8 || offset < 0 || offset >= schema.FixedSize)
            return false;

        outputOffset = offset;
        return true;
    }

    private static ScriptRowFilter ClassifyNpcYellOutput(byte outputType)
    {
        var category = ScriptRowFilter.None;
        if ((outputType & NpcYellOutputShowBalloon) != 0)
            category |= ScriptRowFilter.ChatBubbles;
        if ((outputType & NpcYellOutputShowBattleTalk) != 0)
            category |= ScriptRowFilter.BattleTalk;
        return category;
    }

    private static bool TryGetFateEventWidgetOffsets(ExhSchema schema, out int[] widgetOffsets)
    {
        widgetOffsets = [];
        if (schema.StringColumns.Length != FateEventSlotCount)
            return false;

        var offsets = new int[FateEventSlotCount];
        for (var slot = 0; slot < FateEventSlotCount; slot++)
        {
            if (schema.StringColumns[slot].Index != FateEventTextFirstColumnIndex + slot)
                return false;

            if (!schema.TryGetColumnOffset(FateEventWidgetTypeFirstColumnIndex + slot, out var kind, out var offset)
                || kind != ExhColumnKindUInt8
                || offset < 0
                || offset >= schema.FixedSize)
            {
                return false;
            }

            offsets[slot] = offset;
        }

        widgetOffsets = offsets;
        return true;
    }

    private static ScriptRowFilter ClassifyFateEventWidget(byte widgetType)
        => widgetType switch
        {
            0 or 1 => ScriptRowFilter.Dialogue,
            2 or 3 => ScriptRowFilter.Selection,
            _ => ScriptRowFilter.None,
        };

    private static ExdRow MergeChoiceRow(
        ExdRow gameRow,
        ExdRow rawRow,
        ExhSchema schema,
        ref int patched)
        => MergeRowSlots(gameRow, rawRow, schema, allowedStringSlots: null, ref patched);

    private static ExdRow MergeRowSlots(
        ExdRow gameRow,
        ExdRow rawRow,
        ExhSchema schema,
        IReadOnlySet<int>? allowedStringSlots,
        ref int patched)
    {
        var fixedPart = gameRow.Payload.AsSpan(0, schema.FixedSize).ToArray();
        var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
        var rawFixed = rawRow.Payload.AsSpan(0, schema.FixedSize);
        var rawPool = rawRow.Payload.AsSpan(schema.FixedSize);
        var targetPool = new List<byte>(Math.Max(gamePool.Length, rawPool.Length));
        var rowChanged = false;

        for (var slot = 0; slot < schema.StringColumns.Length; slot++)
        {
            var column = schema.StringColumns[slot];
            var gameCell = ReadPoolCell(fixedPart, gamePool, column.Offset, gameRow.Key);
            var chosen = gameCell;

            if (allowedStringSlots is null || allowedStringSlots.Contains(slot))
            {
                var rawCell = ReadPoolCell(rawFixed, rawPool, column.Offset, rawRow.Key);
                if (!rawCell.IsEmpty && !rawCell.SequenceEqual(gameCell))
                {
                    chosen = rawCell;
                    rowChanged = true;
                    patched++;
                }
            }

            BigEndian.WriteUInt32(fixedPart, column.Offset, (uint)targetPool.Count);
            targetPool.AddRange(chosen.ToArray());
            targetPool.Add(0);
        }

        if (!rowChanged)
            return gameRow;

        var payload = new byte[fixedPart.Length + targetPool.Count];
        fixedPart.CopyTo(payload, 0);
        targetPool.CopyTo(payload, fixedPart.Length);
        return new ExdRow(gameRow.Key, gameRow.SubRowCount, payload, ExdFile.PaddingFor(payload.Length));
    }

    private static ExdRow MergeFateEventRow(
        ExdRow gameRow,
        ExdRow rawRow,
        ExhSchema schema,
        int[] widgetOffsets,
        ScriptRowFilter allowedRows,
        IReadOnlySet<int>? allowedStringSlots,
        ref int patched)
    {
        var fixedPart = gameRow.Payload.AsSpan(0, schema.FixedSize).ToArray();
        var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
        var rawFixed = rawRow.Payload.AsSpan(0, schema.FixedSize);
        var rawPool = rawRow.Payload.AsSpan(schema.FixedSize);
        var targetPool = new List<byte>(Math.Max(gamePool.Length, rawPool.Length));
        var rowChanged = false;

        for (var slot = 0; slot < FateEventSlotCount; slot++)
        {
            var column = schema.StringColumns[slot];
            var gameCell = ReadPoolCell(fixedPart, gamePool, column.Offset, gameRow.Key);
            var chosen = gameCell;

            if ((allowedStringSlots is null || allowedStringSlots.Contains(slot))
                && (ClassifyFateEventWidget(fixedPart[widgetOffsets[slot]]) & allowedRows) != 0)
            {
                var rawCell = ReadPoolCell(rawFixed, rawPool, column.Offset, rawRow.Key);
                if (!rawCell.IsEmpty && !rawCell.SequenceEqual(gameCell))
                {
                    chosen = rawCell;
                    rowChanged = true;
                    patched++;
                }
            }

            BigEndian.WriteUInt32(fixedPart, column.Offset, (uint)targetPool.Count);
            targetPool.AddRange(chosen.ToArray());
            targetPool.Add(0);
        }

        if (!rowChanged)
            return gameRow;

        var payload = new byte[fixedPart.Length + targetPool.Count];
        fixedPart.CopyTo(payload, 0);
        targetPool.CopyTo(payload, fixedPart.Length);
        return new ExdRow(gameRow.Key, gameRow.SubRowCount, payload, ExdFile.PaddingFor(payload.Length));
    }

    /// <summary>
    /// Converts every literal UTF-8 text span in a raw fallback page (for example CN raw EXD when
    /// the user selected Traditional Chinese) while keeping every SeString macro untouched.
    /// </summary>
    public static NativePageBuildResult ConvertRawPage(
        ReadOnlySpan<byte> rawPage,
        ExhSchema schema,
        Func<string, string> convert)
    {
        byte[] original = rawPage.ToArray();
        try
        {
            var parsed = ExdFile.Parse(original);
            var rows = new List<ExdRow>(parsed.Rows.Count);
            var convertedCells = 0;

            foreach (var row in parsed.Rows)
            {
                if (row.SubRowCount != 1 || row.Payload.Length < schema.FixedSize)
                {
                    rows.Add(row);
                    continue;
                }

                rows.Add(ConvertRow(row, schema, convert, ref convertedCells));
            }

            if (convertedCells == 0)
                return new NativePageBuildResult { Data = original, KeptCells = parsed.Rows.Count };

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);
            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = convertedCells,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = original, Error = ex.Message };
        }
    }

    /// <summary>
    /// Fills untranslated or empty cells (and missing rows) in a primary raw page from the other
    /// Chinese variant's raw page, converting the fallback's literal text with
    /// <paramref name="convertFallback"/> while preserving SeString macros byte for byte.
    /// </summary>
    public static NativePageBuildResult MergeFallbackRaw(
        ReadOnlySpan<byte> primaryRawPage,
        ReadOnlySpan<byte> fallbackRawPage,
        ExhSchema schema,
        Func<string, string> convertFallback)
    {
        byte[] original = primaryRawPage.ToArray();
        try
        {
            var primary = ExdFile.Parse(original);
            var fallback = ExdFile.Parse(fallbackRawPage);

            var fallbackRows = new Dictionary<uint, ExdRow>(fallback.Rows.Count);
            foreach (var row in fallback.Rows)
                fallbackRows[row.Key] = row;

            var primaryKeys = new HashSet<uint>(primary.Rows.Count);
            foreach (var row in primary.Rows)
                primaryKeys.Add(row.Key);

            var additions = new List<ExdRow>();
            var convertedAddedCells = 0;
            foreach (var row in fallback.Rows)
            {
                if (primaryKeys.Contains(row.Key))
                    continue;

                if (row.SubRowCount == 1 && row.Payload.Length >= schema.FixedSize)
                    additions.Add(ConvertRow(row, schema, convertFallback, ref convertedAddedCells));
                else
                    additions.Add(row);
            }

            additions.Sort(static (left, right) => left.Key.CompareTo(right.Key));

            var rows = new List<ExdRow>(primary.Rows.Count + additions.Count);
            var nextAddition = 0;
            var filled = 0;

            foreach (var row in primary.Rows)
            {
                while (nextAddition < additions.Count && additions[nextAddition].Key < row.Key)
                    rows.Add(additions[nextAddition++]);

                if (row.SubRowCount == 1
                    && fallbackRows.TryGetValue(row.Key, out var fallbackRow)
                    && fallbackRow.SubRowCount == 1)
                {
                    rows.Add(FillRowFromFallbackRaw(row, fallbackRow, schema, convertFallback, ref filled));
                }
                else
                {
                    rows.Add(row);
                }
            }

            while (nextAddition < additions.Count)
                rows.Add(additions[nextAddition++]);

            var added = additions.Count;
            if (filled == 0 && added == 0)
                return new NativePageBuildResult { Data = original, KeptCells = primary.Rows.Count };

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);
            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = filled,
                AddedRows = added,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = original, Error = ex.Message };
        }
    }

    private static ExdRow ConvertRow(
        ExdRow row,
        ExhSchema schema,
        Func<string, string> convert,
        ref int convertedCells)
    {
        var fixedPart = row.Payload.AsSpan(0, schema.FixedSize).ToArray();
        var pool = row.Payload.AsSpan(schema.FixedSize);
        var targetPool = new List<byte>(pool.Length);
        var changed = false;

        foreach (var column in schema.StringColumns)
        {
            var pointer = BigEndian.UInt32(fixedPart, column.Offset);
            if (pointer > pool.Length)
                throw new NativeFormatException($"Row {row.Key} has a string pointer outside its pool.");

            var terminator = pool[(int)pointer..].IndexOf((byte)0);
            if (terminator < 0)
                throw new NativeFormatException($"Row {row.Key} has an unterminated string.");

            var originalText = pool.Slice((int)pointer, terminator);
            byte[] replacement;
            if (originalText.Length > 0)
            {
                replacement = NativeTextScript.ConvertLiterals(originalText, convert);
                if (!replacement.AsSpan().SequenceEqual(originalText))
                {
                    changed = true;
                    convertedCells++;
                }
            }
            else
            {
                replacement = [];
            }

            BigEndian.WriteUInt32(fixedPart, column.Offset, (uint)targetPool.Count);
            targetPool.AddRange(replacement);
            targetPool.Add(0);
        }

        if (!changed)
            return row;

        var payload = new byte[fixedPart.Length + targetPool.Count];
        fixedPart.CopyTo(payload, 0);
        targetPool.CopyTo(payload, fixedPart.Length);
        return new ExdRow(row.Key, row.SubRowCount, payload, ExdFile.PaddingFor(payload.Length));
    }

    private static ExdRow FillRowFromFallbackRaw(
        ExdRow row,
        ExdRow fallback,
        ExhSchema schema,
        Func<string, string> convertFallback,
        ref int filled)
    {
        if (row.Payload.Length < schema.FixedSize || fallback.Payload.Length < schema.FixedSize)
            return row;

        var fixedPart = row.Payload.AsSpan(0, schema.FixedSize).ToArray();
        var fallbackFixed = fallback.Payload.AsSpan(0, schema.FixedSize);
        var pool = row.Payload.AsSpan(schema.FixedSize);
        var fallbackPool = fallback.Payload.AsSpan(schema.FixedSize);
        var targetPool = new List<byte>(pool.Length);
        var changed = false;

        for (var slot = 0; slot < schema.StringColumns.Length; slot++)
        {
            var column = schema.StringColumns[slot];
            var pointer = BigEndian.UInt32(fixedPart, column.Offset);
            if (pointer > pool.Length)
                throw new NativeFormatException($"Row {row.Key} has a string pointer outside its pool.");

            var terminator = pool[(int)pointer..].IndexOf((byte)0);
            if (terminator < 0)
                throw new NativeFormatException($"Row {row.Key} has an unterminated string.");

            var primaryText = pool.Slice((int)pointer, terminator);
            byte[] replacement = primaryText.ToArray();

            if (NativeTextScript.IsProbablyUntranslated(primaryText))
            {
                var fallbackPointer = BigEndian.UInt32(fallbackFixed, column.Offset);
                if (fallbackPointer < fallbackPool.Length)
                {
                    var fallbackEnd = fallbackPool[(int)fallbackPointer..].IndexOf((byte)0);
                    if (fallbackEnd > 0)
                    {
                        var fallbackText = fallbackPool.Slice((int)fallbackPointer, fallbackEnd);
                        if (!NativeTextScript.IsProbablyUntranslated(fallbackText))
                        {
                            replacement = NativeTextScript.ConvertLiterals(fallbackText, convertFallback);
                            changed = true;
                            filled++;
                        }
                        else if (slot == 0
                                 && primaryText.IsEmpty
                                 && schema.StringColumns.Length >= 2
                                 && IsScriptKeyBytes(fallbackText))
                        {
                            // Preserve fallback script keys when primary holds empty stub rows so
                            // downstream script row filtering can match and verify by column 0.
                            replacement = fallbackText.ToArray();
                            changed = true;
                            filled++;
                        }
                    }
                }
            }

            BigEndian.WriteUInt32(fixedPart, column.Offset, (uint)targetPool.Count);
            targetPool.AddRange(replacement);
            targetPool.Add(0);
        }

        if (!changed)
            return row;

        var payload = new byte[fixedPart.Length + targetPool.Count];
        fixedPart.CopyTo(payload, 0);
        targetPool.CopyTo(payload, fixedPart.Length);
        return new ExdRow(row.Key, row.SubRowCount, payload, ExdFile.PaddingFor(payload.Length));
    }

    /// <summary>Fills the empty cells of one raw row from the same row in the live page.</summary>
    private static ExdRow FillRow(
        ExdRow row,
        ExdRow source,
        ExhSchema schema,
        ref int filled)
    {
        if (row.Payload.Length < schema.FixedSize || source.Payload.Length < schema.FixedSize)
            return row;

        var fixedPart = row.Payload.AsSpan(0, schema.FixedSize).ToArray();
        var sourceFixed = source.Payload.AsSpan(0, schema.FixedSize);
        var pool = row.Payload.AsSpan(schema.FixedSize);
        var sourcePool = source.Payload.AsSpan(schema.FixedSize);
        var targetPool = new List<byte>(pool.Length);
        var changed = false;

        foreach (var column in schema.StringColumns)
        {
            var pointer = BigEndian.UInt32(fixedPart, column.Offset);
            if (pointer > pool.Length)
                throw new NativeFormatException($"Row {row.Key} has a string pointer outside its pool.");

            var terminator = pool[(int)pointer..].IndexOf((byte)0);
            if (terminator < 0)
                throw new NativeFormatException($"Row {row.Key} has an unterminated string.");

            var text = pool.Slice((int)pointer, terminator);
            if (text.Length == 0)
            {
                var sourcePointer = BigEndian.UInt32(sourceFixed, column.Offset);
                if (sourcePointer < sourcePool.Length)
                {
                    var sourceEnd = sourcePool[(int)sourcePointer..].IndexOf((byte)0);
                    if (sourceEnd > 0)
                    {
                        text = sourcePool.Slice((int)sourcePointer, sourceEnd);
                        changed = true;
                        filled++;
                    }
                }
            }

            BigEndian.WriteUInt32(fixedPart, column.Offset, (uint)targetPool.Count);
            targetPool.AddRange(text.ToArray());
            targetPool.Add(0);
        }

        if (!changed)
            return row;

        var payload = new byte[fixedPart.Length + targetPool.Count];
        fixedPart.CopyTo(payload, 0);
        targetPool.CopyTo(payload, fixedPart.Length);
        return new ExdRow(row.Key, row.SubRowCount, payload, ExdFile.PaddingFor(payload.Length));
    }

    private static ReadOnlySpan<byte> ReadPoolCell(
        ReadOnlySpan<byte> rowFixed,
        ReadOnlySpan<byte> pool,
        int columnOffset,
        uint rowKey)
    {
        var pointer = BigEndian.UInt32(rowFixed, columnOffset);
        if (pointer > pool.Length)
            throw new NativeFormatException($"Row {rowKey} has a string pointer outside its pool.");

        var slice = pool[(int)pointer..];
        var terminator = slice.IndexOf((byte)0);
        if (terminator < 0)
            throw new NativeFormatException($"Row {rowKey} has an unterminated string.");

        return slice[..terminator];
    }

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
        // page window and match the live game page's row count.
        var maxKey = (ulong)page.StartId + page.RowCount - 1;
        return rows[0].Key >= page.StartId && rows[^1].Key <= maxKey;
    }

    /// <summary>
    /// Combines translated raw SeString cells with the live game's English bytes (<c>中文 (English)</c>)
    /// for the specified string-column slots while keeping all macros intact.
    /// </summary>
    public static NativePageBuildResult BuildBilingualFromRaw(
        ReadOnlySpan<byte> rawPage,
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema,
        IReadOnlySet<int> bilingualStringSlots,
        ExhPage? expectedPage = null)
    {
        byte[] original = rawPage.ToArray();
        if (bilingualStringSlots.Count == 0)
            return new NativePageBuildResult { Data = original };

        try
        {
            var raw = ExdFile.Parse(original);
            var game = ExdFile.Parse(gamePage);

            var gameRows = new Dictionary<uint, ExdRow>(game.Rows.Count);
            foreach (var gameRow in game.Rows)
                gameRows[gameRow.Key] = gameRow;

            var rows = new List<ExdRow>(raw.Rows.Count);
            var changed = false;
            var patched = 0;
            var kept = 0;

            foreach (var row in raw.Rows)
            {
                if (row.SubRowCount != 1
                    || row.Payload.Length < schema.FixedSize
                    || !gameRows.TryGetValue(row.Key, out var gameRow)
                    || gameRow.SubRowCount != 1
                    || gameRow.Payload.Length < schema.FixedSize)
                {
                    rows.Add(row);
                    kept++;
                    continue;
                }

                var fixedPart = row.Payload.AsSpan(0, schema.FixedSize).ToArray();
                var rawPool = row.Payload.AsSpan(schema.FixedSize);
                var gameFixed = gameRow.Payload.AsSpan(0, schema.FixedSize);
                var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
                var targetPool = new List<byte>(rawPool.Length + gamePool.Length);
                var rowChanged = false;

                for (var slot = 0; slot < schema.StringColumns.Length; slot++)
                {
                    var column = schema.StringColumns[slot];
                    var chineseCell = ReadPoolCell(fixedPart, rawPool, column.Offset, row.Key).ToArray();
                    var replacement = chineseCell;

                    if (bilingualStringSlots.Contains(slot) && chineseCell.Length > 0)
                    {
                        var englishCell = ReadPoolCell(gameFixed, gamePool, column.Offset, row.Key);
                        if (!englishCell.IsEmpty
                            && !chineseCell.AsSpan().SequenceEqual(englishCell)
                            && TryCombine(chineseCell, englishCell.ToArray(), out var combined))
                        {
                            replacement = combined;
                            patched++;
                            changed = true;
                            rowChanged = true;
                        }
                        else
                        {
                            kept++;
                        }
                    }
                    else
                    {
                        kept++;
                    }

                    BigEndian.WriteUInt32(fixedPart, column.Offset, (uint)targetPool.Count);
                    targetPool.AddRange(replacement);
                    targetPool.Add(0);
                }

                if (!rowChanged)
                {
                    rows.Add(row);
                    continue;
                }

                var payload = new byte[fixedPart.Length + targetPool.Count];
                fixedPart.CopyTo(payload, 0);
                targetPool.CopyTo(payload, fixedPart.Length);
                rows.Add(new ExdRow(row.Key, row.SubRowCount, payload, ExdFile.PaddingFor(payload.Length)));
            }

            if (!changed)
                return new NativePageBuildResult { Data = original, KeptCells = kept };

            if (expectedPage is { } expected && !CarriesExpectedPage(rows, expected, game.Rows))
            {
                return new NativePageBuildResult
                {
                    Data = original,
                    Error = $"The bilingual page does not hold the {expected.RowCount} row(s) expected at {expected.StartId}.",
                };
            }

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);
            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = patched,
                KeptCells = kept,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = original, Error = ex.Message };
        }
    }

    /// <summary>
    /// Patches one live game EXD page row-by-row using pre-extracted raw SeString cells keyed by
    /// EXH column index. Used when cross-patch EXH differences prevent whole-page replacement.
    /// </summary>
    public static NativePageBuildResult PatchFromRawStrings(
        ReadOnlySpan<byte> gamePage,
        ExhSchema targetSchema,
        IReadOnlyDictionary<uint, Dictionary<int, byte[]>>? primaryByColIdx,
        IReadOnlyDictionary<uint, Dictionary<int, byte[]>>? fallbackByColIdx,
        Func<string, string>? convertFallback = null,
        Func<string, string>? convertOutput = null,
        NativePageTextMode mode = NativePageTextMode.Chinese,
        IReadOnlySet<int>? allowedStringSlots = null,
        IReadOnlySet<int>? bilingualStringSlots = null,
        ScriptRowFilter scriptRowFilter = ScriptRowFilter.All,
        bool matchByScriptKey = false,
        RowFilterMode rowFilterMode = RowFilterMode.ScriptKey)
    {
        byte[] original = gamePage.ToArray();
        if (scriptRowFilter == ScriptRowFilter.None || allowedStringSlots is { Count: 0 })
            return new NativePageBuildResult { Data = original };

        var isChoiceFilter = false;
        var isNpcYellFilter = false;
        var isFateEventFilter = false;
        var npcYellOutputOffset = 0;
        int[]? fateEventWidgetOffsets = null;

        if (scriptRowFilter != ScriptRowFilter.All)
        {
            switch (rowFilterMode)
            {
                case RowFilterMode.NpcYellOutput:
                    if (!TryGetNpcYellOutputTypeOffset(targetSchema, out npcYellOutputOffset))
                    {
                        return new NativePageBuildResult
                        {
                            Data = original,
                            Error = "NpcYell row filtering requires a byte OutputType column at EXH index 4.",
                        };
                    }

                    isNpcYellFilter = true;
                    break;

                case RowFilterMode.FateEventWidget:
                    if (!TryGetFateEventWidgetOffsets(targetSchema, out fateEventWidgetOffsets))
                    {
                        return new NativePageBuildResult
                        {
                            Data = original,
                            Error = "FateEvent cell filtering requires 8 WidgetType byte columns (48..55) and 8 Text string columns (56..63).",
                        };
                    }

                    isFateEventFilter = true;
                    break;

                case RowFilterMode.ChoiceColumns:
                    if (targetSchema.StringColumns.Length < 2)
                    {
                        return new NativePageBuildResult
                        {
                            Data = original,
                            Error = "Choice row filtering requires at least two string columns.",
                        };
                    }

                    isChoiceFilter = true;
                    break;

                default:
                    if (targetSchema.StringColumns.Length < 2)
                    {
                        return new NativePageBuildResult
                        {
                            Data = original,
                            Error = "Script row filtering requires at least two string columns.",
                        };
                    }

                    break;
            }
        }

        var useScriptKey = !isChoiceFilter
                           && !isNpcYellFilter
                           && !isFateEventFilter
                           && (matchByScriptKey || scriptRowFilter != ScriptRowFilter.All)
                           && targetSchema.StringColumns.Length >= 2;
        var keyColIndex = useScriptKey ? targetSchema.StringColumns[0].Index : -1;
        Dictionary<string, Dictionary<int, byte[]>>? primaryByScriptKey = null;
        Dictionary<string, Dictionary<int, byte[]>>? fallbackByScriptKey = null;

        try
        {
            var page = ExdFile.Parse(original);
            var rows = new List<ExdRow>(page.Rows.Count);
            var changed = false;
            var patched = 0;
            var kept = 0;
            var skipped = 0;

            foreach (var row in page.Rows)
            {
                if (row.SubRowCount != 1)
                {
                    rows.Add(row);
                    skipped++;
                    continue;
                }

                if (row.Payload.Length < targetSchema.FixedSize)
                    throw new NativeFormatException($"Row {row.Key} is shorter than the EXH fixed size.");

                var fixedPart = row.Payload.AsSpan(0, targetSchema.FixedSize).ToArray();
                var sourcePool = row.Payload.AsSpan(targetSchema.FixedSize);

                ReadOnlySpan<byte> gameKeyBytes = default;
                if (isChoiceFilter)
                {
                    var category = ClassifyChoiceRow(fixedPart, sourcePool, targetSchema, row.Key);
                    if ((category & scriptRowFilter) == 0)
                    {
                        rows.Add(row);
                        kept++;
                        continue;
                    }
                }
                else if (isNpcYellFilter)
                {
                    var category = ClassifyNpcYellOutput(fixedPart[npcYellOutputOffset]);
                    if ((category & scriptRowFilter) == 0)
                    {
                        rows.Add(row);
                        kept++;
                        continue;
                    }
                }
                else if (useScriptKey)
                {
                    gameKeyBytes = ReadPoolCell(
                        fixedPart,
                        sourcePool,
                        targetSchema.StringColumns[0].Offset,
                        row.Key);

                    if (scriptRowFilter != ScriptRowFilter.All
                        && !ScriptRowClassifier.MatchesUtf8(gameKeyBytes, scriptRowFilter))
                    {
                        rows.Add(row);
                        kept++;
                        continue;
                    }
                }

                var targetPool = new List<byte>(sourcePool.Length);

                Dictionary<int, byte[]>? primaryRow = null;
                Dictionary<int, byte[]>? fallbackRow = null;
                if (useScriptKey)
                {
                    TryFindRawRowByScriptKey(
                        primaryByColIdx,
                        ref primaryByScriptKey,
                        row.Key,
                        gameKeyBytes,
                        keyColIndex,
                        scriptRowFilter,
                        out primaryRow);
                    TryFindRawRowByScriptKey(
                        fallbackByColIdx,
                        ref fallbackByScriptKey,
                        row.Key,
                        gameKeyBytes,
                        keyColIndex,
                        scriptRowFilter,
                        out fallbackRow);
                }
                else
                {
                    primaryByColIdx?.TryGetValue(row.Key, out primaryRow);
                    fallbackByColIdx?.TryGetValue(row.Key, out fallbackRow);
                }

                for (var slot = 0; slot < targetSchema.StringColumns.Length; slot++)
                {
                    var column = targetSchema.StringColumns[slot];
                    var originalText = ReadPoolCell(fixedPart, sourcePool, column.Offset, row.Key).ToArray();
                    var replacement = originalText;
                    var slotMatchesFilter = !isFateEventFilter
                                            || (ClassifyFateEventWidget(fixedPart[fateEventWidgetOffsets![slot]]) & scriptRowFilter) != 0;

                    if (!(useScriptKey && slot == 0)
                        && slotMatchesFilter
                        && (allowedStringSlots is null || allowedStringSlots.Contains(slot)))
                    {
                        byte[]? rawCell = null;
                        if (primaryRow is not null
                            && primaryRow.TryGetValue(column.Index, out var primaryCandidate)
                            && primaryCandidate.Length > 0
                            && !NativeTextScript.IsProbablyUntranslated(primaryCandidate))
                        {
                            rawCell = primaryCandidate;
                        }
                        else if (fallbackRow is not null
                                 && fallbackRow.TryGetValue(column.Index, out var fallbackCandidate)
                                 && fallbackCandidate.Length > 0
                                 && !NativeTextScript.IsProbablyUntranslated(fallbackCandidate))
                        {
                            rawCell = convertFallback is null
                                ? fallbackCandidate
                                : NativeTextScript.ConvertLiterals(fallbackCandidate, convertFallback);
                        }

                        if (rawCell is not null && rawCell.Length > 0)
                        {
                            var encoded = convertOutput is null
                                ? rawCell
                                : NativeTextScript.ConvertLiterals(rawCell, convertOutput);

                            if (Array.IndexOf(encoded, (byte)0) < 0 && NativeSeString.TryValidate(encoded, out _))
                            {
                                var useBilingual = mode == NativePageTextMode.Bilingual
                                                   && (bilingualStringSlots is null || bilingualStringSlots.Contains(slot));
                                if (useBilingual
                                    && originalText.Length > 0
                                    && !encoded.AsSpan().SequenceEqual(originalText)
                                    && TryCombine(encoded, originalText, out var combined))
                                {
                                    encoded = combined;
                                }

                                if (!encoded.AsSpan().SequenceEqual(originalText))
                                {
                                    replacement = encoded;
                                    patched++;
                                    changed = true;
                                }
                                else
                                {
                                    kept++;
                                }
                            }
                            else
                            {
                                skipped++;
                            }
                        }
                        else
                        {
                            kept++;
                        }
                    }
                    else
                    {
                        kept++;
                    }

                    BigEndian.WriteUInt32(fixedPart, column.Offset, (uint)targetPool.Count);
                    targetPool.AddRange(replacement);
                    targetPool.Add(0);
                }

                var payload = new byte[fixedPart.Length + targetPool.Count];
                fixedPart.CopyTo(payload, 0);
                targetPool.CopyTo(payload, fixedPart.Length);
                rows.Add(new ExdRow(row.Key, row.SubRowCount, payload, ExdFile.PaddingFor(payload.Length)));
            }

            if (!changed)
            {
                return new NativePageBuildResult
                {
                    Data = original,
                    PatchedCells = patched,
                    KeptCells = kept,
                    SkippedCells = skipped,
                };
            }

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);
            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = patched,
                KeptCells = kept,
                SkippedCells = skipped,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = original, Error = ex.Message };
        }
    }

    private static bool IsScriptKeyBytes(ReadOnlySpan<byte> value)
        => value.Length > 5
           && (value[0] is (byte)'T' or (byte)'t')
           && (value[1] is (byte)'E' or (byte)'e')
           && (value[2] is (byte)'X' or (byte)'x')
           && (value[3] is (byte)'T' or (byte)'t')
           && value[4] == (byte)'_';

    private static bool TryFindRawRowByScriptKey(
        IReadOnlyDictionary<uint, Dictionary<int, byte[]>>? sourceByColIdx,
        ref Dictionary<string, Dictionary<int, byte[]>>? sourceByScriptKey,
        uint rowId,
        ReadOnlySpan<byte> gameKeyBytes,
        int keyColIndex,
        ScriptRowFilter scriptRowFilter,
        out Dictionary<int, byte[]>? matchedRow)
    {
        matchedRow = null;
        if (sourceByColIdx is null)
            return false;

        if (sourceByColIdx.TryGetValue(rowId, out var byId))
        {
            byId.TryGetValue(keyColIndex, out var rawKey);
            if (gameKeyBytes.IsEmpty)
            {
                if (rawKey is null
                    || rawKey.Length == 0
                    || ScriptRowClassifier.MatchesUtf8(rawKey, scriptRowFilter))
                {
                    matchedRow = byId;
                    return true;
                }

                return false;
            }

            if (rawKey is not null && rawKey.AsSpan().SequenceEqual(gameKeyBytes))
            {
                matchedRow = byId;
                return true;
            }
        }

        if (!gameKeyBytes.IsEmpty)
        {
            if (sourceByScriptKey is null)
            {
                sourceByScriptKey = new Dictionary<string, Dictionary<int, byte[]>>(
                    sourceByColIdx.Count,
                    StringComparer.Ordinal);
                foreach (var candidate in sourceByColIdx.Values)
                {
                    if (candidate.TryGetValue(keyColIndex, out var candidateKey) && candidateKey.Length > 0)
                        sourceByScriptKey.TryAdd(Encoding.UTF8.GetString(candidateKey), candidate);
                }
            }

            if (sourceByScriptKey.TryGetValue(Encoding.UTF8.GetString(gameKeyBytes), out var byKey))
            {
                matchedRow = byKey;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Appends <c> (English)</c> to the Chinese payload. The English side keeps the game's own
    /// macros, so a name that carries a colour still carries it. If the two sides do not form a
    /// valid string, the caller keeps the Chinese-only result.
    /// </summary>
    private static bool TryCombine(byte[] chinese, byte[] english, out byte[] combined)
    {
        combined = [];
        if (english.Length == 0 || IsMask(english))
            return false;

        var result = new byte[chinese.Length + 3 + english.Length];
        var at = 0;
        chinese.CopyTo(result, at);
        at += chinese.Length;
        result[at++] = (byte)' ';
        result[at++] = (byte)'(';
        english.CopyTo(result, at);
        at += english.Length;
        result[at] = (byte)')';

        if (Array.IndexOf(result, (byte)0) >= 0
            || !NativeSeString.TryValidate(result, out _))
        {
            return false;
        }

        combined = result;
        return true;
    }

    /// <summary>
    /// A masked name such as <c>???</c> or <c>…</c> stays masked; it is not a name to bracket.
    /// </summary>
    private static bool IsMask(byte[] english)
    {
        var text = System.Text.Encoding.UTF8.GetString(english).Trim();
        return text.Length > 0
               && text.All(character => character is '?' or '？' or '.' or '。' or '…' or ' ');
    }
}
