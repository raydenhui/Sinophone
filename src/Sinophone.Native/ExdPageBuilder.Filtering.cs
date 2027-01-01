using System.Text;

namespace Sinophone.Native;

public static partial class ExdPageBuilder
{
    private const ushort ExhColumnKindUInt8 = 3;
    private const int NpcYellOutputTypeColumnIndex = 4;
    private const byte NpcYellOutputShowBalloon = 0x02;
    private const byte NpcYellOutputShowBattleTalk = 0x04;
    private const int FateEventSlotCount = 8;
    private const int FateEventWidgetTypeFirstColumnIndex = 48;
    private const int FateEventTextFirstColumnIndex = 56;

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
                var keyBytes = ExdRowReader.ReadStringCell(fixedPart, pool, keyOffset, row.Key);
                if (keyBytes.IsEmpty && ExdRowReader.ReadStringCell(fixedPart, pool, textOffset, row.Key).IsEmpty)
                    continue;

                if (ScriptRowClassifier.MatchesUtf8(keyBytes, allowedRows))
                    return true;
            }

            return false;
        }
        catch (Exception ex) when (IsFormatFailure(ex))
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
        ExhPage? expectedPage = null,
        IReadOnlySet<int>? allowedStringSlots = null)
    {
        if (allowedRows == ScriptRowFilter.All)
        {
            return allowedStringSlots is not null
                ? MergeSelectedSlots(rawPage, gamePage, schema, allowedStringSlots, expectedPage)
                : FillEmptyCells(rawPage, gamePage, schema, expectedPage);
        }

        var liveOriginal = gamePage.ToArray();
        if (allowedRows == ScriptRowFilter.None || allowedStringSlots is { Count: 0 })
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
            var rawRowsById = IndexRowsById(raw.Rows);

            Dictionary<string, ExdRow>? rawRowsByScriptKey = null;
            var keyOffset = schema.StringColumns[0].Offset;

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

                var gameFixed = gameRow.Payload.AsSpan(0, schema.FixedSize);
                var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
                var gameKeyBytes = ExdRowReader.ReadStringCell(gameFixed, gamePool, keyOffset, gameRow.Key);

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

                var mergedRow = MergeRowSlots(
                    gameRow,
                    rawRow,
                    schema,
                    allowedStringSlots,
                    fixedScratch,
                    targetPool,
                    ref patched,
                    firstPatchedSlot: 1);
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

            return FinalizePage(rows, liveOriginal, expectedPage, game.Rows, "The filtered page", patched, kept, 0, added);
        }
        catch (Exception ex) when (IsFormatFailure(ex))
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
            var rawKeyBytes = ExdRowReader.ReadStringCell(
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

                    var candidateKey = ExdRowReader.ReadStringCell(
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
        catch (Exception ex) when (IsFormatFailure(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Builds a row-filtered page for a sheet whose rows hold dialogue in slot 0 and optional
    /// selection choices in slots 1..N (such as <c>GoldSaucerTalk</c>). Rows with any non-empty
    /// choice column are classified as <see cref="ScriptRowFilter.Selection"/>; rows with text only
    /// in slot 0 are <see cref="ScriptRowFilter.Dialogue"/>.
    /// </summary>
    public static NativePageBuildResult FilterChoiceRows(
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

        var liveOriginal = gamePage.ToArray();
        if (allowedRows == ScriptRowFilter.None || allowedStringSlots is { Count: 0 })
            return new NativePageBuildResult { Data = liveOriginal };

        if (schema.StringColumns.Length < 2)
        {
            return new NativePageBuildResult
            {
                Data = liveOriginal,
                Error = "Choice row filtering requires at least two string columns.",
            };
        }

        return TransformLiveRowsWithRaw(
            rawPage,
            liveOriginal,
            schema,
            expectedPage,
            "The filtered page",
            (ExdRow gameRow, ExdRow rawRow, byte[] fixedScratch, List<byte> targetPool, ref int patched) =>
                MergeRowSlots(gameRow, rawRow, schema, allowedStringSlots, fixedScratch, targetPool, ref patched),
            gameRow =>
            {
                var gameFixed = gameRow.Payload.AsSpan(0, schema.FixedSize);
                var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
                return (ClassifyChoiceRow(gameFixed, gamePool, schema, gameRow.Key) & allowedRows) != 0;
            });
    }

    private static ScriptRowFilter ClassifyChoiceRow(
        ReadOnlySpan<byte> rowFixed,
        ReadOnlySpan<byte> pool,
        ExhSchema schema,
        uint rowKey)
    {
        for (var slot = 1; slot < schema.StringColumns.Length; slot++)
        {
            if (!ExdRowReader.ReadStringCell(rowFixed, pool, schema.StringColumns[slot].Offset, rowKey).IsEmpty)
                return ScriptRowFilter.Selection;
        }

        return ExdRowReader.ReadStringCell(rowFixed, pool, schema.StringColumns[0].Offset, rowKey).IsEmpty
            ? ScriptRowFilter.None
            : ScriptRowFilter.Dialogue;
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
        catch (Exception ex) when (IsFormatFailure(ex))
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

        var liveOriginal = gamePage.ToArray();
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

        return TransformLiveRowsWithRaw(
            rawPage,
            liveOriginal,
            schema,
            expectedPage,
            "The filtered page",
            (ExdRow gameRow, ExdRow rawRow, byte[] fixedScratch, List<byte> targetPool, ref int patched) =>
                MergeRowSlots(gameRow, rawRow, schema, allowedStringSlots, fixedScratch, targetPool, ref patched),
            gameRow => (ClassifyNpcYellOutput(gameRow.Payload[outputOffset]) & allowedRows) != 0);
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

                    if (!ExdRowReader.ReadStringCell(fixedPart, pool, schema.StringColumns[slot].Offset, row.Key).IsEmpty)
                        return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (IsFormatFailure(ex))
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

        var liveOriginal = gamePage.ToArray();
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

        return TransformLiveRowsWithRaw(
            rawPage,
            liveOriginal,
            schema,
            expectedPage,
            "The filtered page",
            (ExdRow gameRow, ExdRow rawRow, byte[] fixedScratch, List<byte> targetPool, ref int patched) =>
                MergeFateEventRow(gameRow, rawRow, schema, widgetOffsets, allowedRows, allowedStringSlots, fixedScratch, targetPool, ref patched));
    }

    private static ExdRow MergeFateEventRow(
        ExdRow gameRow,
        ExdRow rawRow,
        ExhSchema schema,
        int[] widgetOffsets,
        ScriptRowFilter allowedRows,
        IReadOnlySet<int>? allowedStringSlots,
        byte[] fixedScratch,
        List<byte> targetPool,
        ref int patched)
    {
        var gameFixed = gameRow.Payload.AsSpan(0, schema.FixedSize);
        gameFixed.CopyTo(fixedScratch);
        var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
        var rawFixed = rawRow.Payload.AsSpan(0, schema.FixedSize);
        var rawPool = rawRow.Payload.AsSpan(schema.FixedSize);
        targetPool.Clear();
        var rowChanged = false;

        for (var slot = 0; slot < FateEventSlotCount; slot++)
        {
            var column = schema.StringColumns[slot];
            var gameCell = ExdRowReader.ReadStringCell(gameFixed, gamePool, column.Offset, gameRow.Key);
            var chosen = gameCell;

            if ((allowedStringSlots is null || allowedStringSlots.Contains(slot))
                && (ClassifyFateEventWidget(gameFixed[widgetOffsets[slot]]) & allowedRows) != 0)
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

    private readonly struct PageFilterContext
    {
        public bool IsChoiceFilter { get; init; }
        public bool IsNpcYellFilter { get; init; }
        public bool IsFateEventFilter { get; init; }
        public bool UseScriptKey { get; init; }
        public int NpcYellOutputOffset { get; init; }
        public int[]? FateEventWidgetOffsets { get; init; }
        public int KeyColIndex { get; init; }
        public ScriptRowFilter EffectiveFilter { get; init; }
    }

    private static bool TryPrepareFilter(
        ExhSchema schema,
        ScriptRowFilter rowFilter,
        RowFilterMode rowFilterMode,
        bool matchByScriptKey,
        out PageFilterContext context,
        out string? error)
    {
        var effectiveFilter = rowFilter & ScriptRowFilter.All;
        var isChoiceFilter = false;
        var isNpcYellFilter = false;
        var isFateEventFilter = false;
        var npcYellOutputOffset = 0;
        int[]? fateEventWidgetOffsets = null;
        error = null;

        if (effectiveFilter != ScriptRowFilter.All)
        {
            switch (rowFilterMode)
            {
                case RowFilterMode.NpcYellOutput:
                    if (!TryGetNpcYellOutputTypeOffset(schema, out npcYellOutputOffset))
                    {
                        context = default;
                        error = "NpcYell row filtering requires a byte OutputType column at EXH index 4.";
                        return false;
                    }

                    isNpcYellFilter = true;
                    break;

                case RowFilterMode.FateEventWidget:
                    if (!TryGetFateEventWidgetOffsets(schema, out fateEventWidgetOffsets))
                    {
                        context = default;
                        error = "FateEvent cell filtering requires 8 WidgetType byte columns (48..55) and 8 Text string columns (56..63).";
                        return false;
                    }

                    isFateEventFilter = true;
                    break;

                case RowFilterMode.ChoiceColumns:
                    if (schema.StringColumns.Length < 2)
                    {
                        context = default;
                        error = "Choice row filtering requires at least two string columns.";
                        return false;
                    }

                    isChoiceFilter = true;
                    break;

                default:
                    if (schema.StringColumns.Length < 2)
                    {
                        context = default;
                        error = "Script row filtering requires at least two string columns.";
                        return false;
                    }

                    break;
            }
        }

        var useScriptKey = !isChoiceFilter
                           && !isNpcYellFilter
                           && !isFateEventFilter
                           && (matchByScriptKey || effectiveFilter != ScriptRowFilter.All)
                           && schema.StringColumns.Length >= 2;

        context = new PageFilterContext
        {
            IsChoiceFilter = isChoiceFilter,
            IsNpcYellFilter = isNpcYellFilter,
            IsFateEventFilter = isFateEventFilter,
            UseScriptKey = useScriptKey,
            NpcYellOutputOffset = npcYellOutputOffset,
            FateEventWidgetOffsets = fateEventWidgetOffsets,
            KeyColIndex = useScriptKey ? schema.StringColumns[0].Index : -1,
            EffectiveFilter = effectiveFilter,
        };
        return true;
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
}
