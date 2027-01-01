using System.Text;

namespace Sinophone.Native;

public static partial class ExdPageBuilder
{
    /// <summary>
    /// Converts every literal UTF-8 text span in a raw fallback page (for example CN raw EXD when
    /// the user selected Traditional Chinese) while keeping every SeString macro untouched.
    /// </summary>
    public static NativePageBuildResult ConvertRawPage(
        ReadOnlySpan<byte> rawPage,
        ExhSchema schema,
        Func<string, string> convert)
    {
        var original = rawPage.ToArray();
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

            return FinalizePage(rows, original, expectedPage: null, gameRows: null, string.Empty, convertedCells, 0, 0, 0);
        }
        catch (Exception ex) when (IsFormatFailure(ex))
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
        Func<string, string>? convertFallback)
    {
        var original = primaryRawPage.ToArray();
        try
        {
            var primary = ExdFile.Parse(original);
            var fallback = ExdFile.Parse(fallbackRawPage);
            var fallbackRows = IndexRowsById(fallback.Rows);

            var primaryKeys = new HashSet<uint>(primary.Rows.Count);
            foreach (var row in primary.Rows)
                primaryKeys.Add(row.Key);

            var additions = new List<ExdRow>();
            var convertedAddedCells = 0;
            foreach (var row in fallback.Rows)
            {
                if (primaryKeys.Contains(row.Key))
                    continue;

                if (convertFallback is not null && row.SubRowCount == 1 && row.Payload.Length >= schema.FixedSize)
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

            return FinalizePage(rows, original, expectedPage: null, gameRows: null, string.Empty, filled, 0, 0, added);
        }
        catch (Exception ex) when (IsFormatFailure(ex))
        {
            return new NativePageBuildResult { Data = original, Error = ex.Message };
        }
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
        var original = rawPage.ToArray();
        if (bilingualStringSlots.Count == 0)
            return new NativePageBuildResult { Data = original };

        try
        {
            var raw = ExdFile.Parse(original);
            var game = ExdFile.Parse(gamePage);
            var gameRows = IndexRowsById(game.Rows);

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
                    var chineseCell = ExdRowReader.ReadStringCell(fixedPart, rawPool, column.Offset, row.Key);
                    var replacement = chineseCell;

                    if (bilingualStringSlots.Contains(slot) && !chineseCell.IsEmpty)
                    {
                        var englishCell = ExdRowReader.ReadStringCell(gameFixed, gamePool, column.Offset, row.Key);
                        if (!englishCell.IsEmpty
                            && !chineseCell.SequenceEqual(englishCell)
                            && TryCombine(chineseCell, englishCell, out var combined))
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

                    WritePoolCell(fixedPart, targetPool, column.Offset, replacement);
                }

                rows.Add(rowChanged ? BuildRow(row, fixedPart, targetPool) : row);
            }

            if (!changed)
                return new NativePageBuildResult { Data = original, KeptCells = kept };

            return FinalizePage(rows, original, expectedPage, game.Rows, "The bilingual page", patched, kept, 0, 0);
        }
        catch (Exception ex) when (IsFormatFailure(ex))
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
        var original = gamePage.ToArray();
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
                    gameKeyBytes = ExdRowReader.ReadStringCell(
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

                var rowChanged = false;
                for (var slot = 0; slot < targetSchema.StringColumns.Length; slot++)
                {
                    var column = targetSchema.StringColumns[slot];
                    var originalText = ExdRowReader.ReadStringCell(fixedPart, sourcePool, column.Offset, row.Key);
                    var replacement = originalText;
                    var slotMatchesFilter = !isFateEventFilter
                                            || (ClassifyFateEventWidget(fixedPart[fateEventWidgetOffsets![slot]]) & scriptRowFilter) != 0;

                    if (!(useScriptKey && slot == 0)
                        && slotMatchesFilter
                        && (allowedStringSlots is null || allowedStringSlots.Contains(slot)))
                    {
                        byte[]? encoded = null;
                        if (primaryRow is not null
                            && primaryRow.TryGetValue(column.Index, out var primaryCandidate)
                            && primaryCandidate.Length > 0
                            && !NativeTextScript.IsProbablyUntranslated(primaryCandidate))
                        {
                            encoded = convertOutput is null
                                ? primaryCandidate
                                : NativeTextScript.ConvertLiterals(primaryCandidate, convertOutput);
                        }
                        else if (fallbackRow is not null
                                 && fallbackRow.TryGetValue(column.Index, out var fallbackCandidate)
                                 && fallbackCandidate.Length > 0
                                 && !NativeTextScript.IsProbablyUntranslated(fallbackCandidate))
                        {
                            encoded = convertFallback is null
                                ? fallbackCandidate
                                : NativeTextScript.ConvertLiterals(fallbackCandidate, convertFallback);
                        }

                        if (encoded is not null && encoded.Length > 0)
                        {

                            if (Array.IndexOf(encoded, (byte)0) < 0 && NativeSeString.TryValidate(encoded, out _))
                            {
                                var useBilingual = mode == NativePageTextMode.Bilingual
                                                   && (bilingualStringSlots is null || bilingualStringSlots.Contains(slot));
                                if (useBilingual
                                    && !originalText.IsEmpty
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
                                    rowChanged = true;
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

                    WritePoolCell(fixedPart, targetPool, column.Offset, replacement);
                }

                rows.Add(rowChanged ? BuildRow(row, fixedPart, targetPool) : row);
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

            return FinalizePage(rows, original, expectedPage: null, gameRows: null, string.Empty, patched, kept, skipped, 0);
        }
        catch (Exception ex) when (IsFormatFailure(ex))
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
            var originalText = ExdRowReader.ReadStringCell(fixedPart, pool, column.Offset, row.Key);
            var replacement = originalText;

            if (!originalText.IsEmpty)
            {
                var converted = NativeTextScript.ConvertLiterals(originalText, convert);
                if (!converted.AsSpan().SequenceEqual(originalText))
                {
                    replacement = converted;
                    changed = true;
                    convertedCells++;
                }
            }

            WritePoolCell(fixedPart, targetPool, column.Offset, replacement);
        }

        return changed ? BuildRow(row, fixedPart, targetPool) : row;
    }

    private static ExdRow FillRowFromFallbackRaw(
        ExdRow row,
        ExdRow fallback,
        ExhSchema schema,
        Func<string, string>? convertFallback,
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
            var primaryText = ExdRowReader.ReadStringCell(fixedPart, pool, column.Offset, row.Key);
            var replacement = primaryText;

            if (NativeTextScript.IsProbablyUntranslated(primaryText)
                && ExdRowReader.TryReadNonEmptyCell(fallbackFixed, fallbackPool, column.Offset, out var fallbackText))
            {
                if (!NativeTextScript.IsProbablyUntranslated(fallbackText))
                {
                    replacement = convertFallback is null
                        ? fallbackText
                        : NativeTextScript.ConvertLiterals(fallbackText, convertFallback);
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
                    replacement = fallbackText;
                    changed = true;
                    filled++;
                }
            }

            WritePoolCell(fixedPart, targetPool, column.Offset, replacement);
        }

        return changed ? BuildRow(row, fixedPart, targetPool) : row;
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
    private static bool TryCombine(ReadOnlySpan<byte> chinese, ReadOnlySpan<byte> english, out byte[] combined)
    {
        combined = [];
        if (english.IsEmpty || IsMask(english))
            return false;

        var result = new byte[chinese.Length + 3 + english.Length];
        var at = 0;
        chinese.CopyTo(result.AsSpan(at));
        at += chinese.Length;
        result[at++] = (byte)' ';
        result[at++] = (byte)'(';
        english.CopyTo(result.AsSpan(at));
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
    private static bool IsMask(ReadOnlySpan<byte> english)
    {
        var text = Encoding.UTF8.GetString(english).Trim();
        if (text.Length == 0)
            return false;

        foreach (var character in text)
        {
            if (character is not ('?' or '？' or '.' or '。' or '…' or ' '))
                return false;
        }

        return true;
    }
}
