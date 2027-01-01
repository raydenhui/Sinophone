using System.Text;

namespace Sinophone.Native;

public static partial class ExdPageBuilder
{
    /// <summary>
    /// Builds one EXD page in a single parse and serialization pass from the live game page and
    /// optional primary/fallback raw pages. Handles OpenCC conversion, slot/row/cell filtering,
    /// non-Han primary preservation, and bilingual formatting together.
    /// </summary>
    public static NativePageBuildResult BuildPage(
        ReadOnlySpan<byte> gamePage,
        ReadOnlySpan<byte> primaryRawPage,
        ReadOnlySpan<byte> fallbackRawPage,
        ExhSchema schema,
        ExdPageBuildOptions? options = null)
    {
        var opt = options ?? new ExdPageBuildOptions();
        var rowFilter = opt.RowFilter & ScriptRowFilter.All;
        var isRowFiltered = rowFilter != ScriptRowFilter.All;
        var isSlotRestricted = opt.AllowedStringSlots is not null;

        if (rowFilter == ScriptRowFilter.None || opt.AllowedStringSlots is { Count: 0 })
        {
            return gamePage.IsEmpty
                ? new NativePageBuildResult { Data = [], Error = "live page missing" }
                : new NativePageBuildResult { Data = gamePage.ToArray() };
        }

        if (primaryRawPage.IsEmpty && fallbackRawPage.IsEmpty)
        {
            return new NativePageBuildResult
            {
                Data = gamePage.ToArray(),
                Error = "No raw page data provided.",
            };
        }

        if ((isRowFiltered || isSlotRestricted) && gamePage.IsEmpty)
            return new NativePageBuildResult { Data = [], Error = "live page missing" };

        if (!TryPrepareFilter(schema, rowFilter, opt.RowFilterMode, opt.MatchByScriptKey, out var filterCtx, out var filterError))
        {
            return new NativePageBuildResult
            {
                Data = gamePage.ToArray(),
                Error = filterError,
            };
        }

        ExdFile? primary = null;
        if (!primaryRawPage.IsEmpty)
        {
            try
            {
                primary = ExdFile.Parse(primaryRawPage);
            }
            catch (Exception ex) when (IsFormatFailure(ex))
            {
                return new NativePageBuildResult
                {
                    Data = !gamePage.IsEmpty ? gamePage.ToArray() : primaryRawPage.ToArray(),
                    Error = ex.Message,
                };
            }
        }

        ExdFile? fallback = null;
        if (!fallbackRawPage.IsEmpty)
        {
            try
            {
                fallback = ExdFile.Parse(fallbackRawPage);
            }
            catch (Exception ex) when (IsFormatFailure(ex))
            {
                if (primary is null)
                {
                    return new NativePageBuildResult
                    {
                        Data = !gamePage.IsEmpty ? gamePage.ToArray() : fallbackRawPage.ToArray(),
                        Error = ex.Message,
                    };
                }
            }
        }

        var fixedScratch = new byte[schema.FixedSize];
        var targetPool = new List<byte>(256);

        if (gamePage.IsEmpty)
            return BuildRawOnlyPage(primary, primaryRawPage, fallback, fallbackRawPage, schema, opt.ConvertOutput, opt.ConvertFallback, fixedScratch, targetPool);

        var liveOriginal = gamePage.ToArray();
        ExdFile game;
        try
        {
            game = ExdFile.Parse(liveOriginal);
        }
        catch (Exception ex) when (IsFormatFailure(ex))
        {
            return new NativePageBuildResult { Data = liveOriginal, Error = ex.Message };
        }

        if (opt.ExpectedPage is { } expected && !CarriesExpectedPage(game.Rows, expected, game.Rows))
        {
            var label = isRowFiltered ? "The filtered page" : isSlotRestricted ? "The slot-filtered page" : "The merged page";
            var mismatchError = $"{label} does not hold the {expected.RowCount} row(s) expected at {expected.StartId}.";
            if (isRowFiltered || isSlotRestricted)
                return new NativePageBuildResult { Data = liveOriginal, Error = mismatchError };

            var rawOnly = BuildRawOnlyPage(primary, primaryRawPage, fallback, fallbackRawPage, schema, opt.ConvertOutput, opt.ConvertFallback, fixedScratch, targetPool);
            return new NativePageBuildResult
            {
                Data = rawOnly.Data,
                Changed = false,
                Error = mismatchError,
            };
        }

        var effectiveBilingualSlots = opt.BilingualStringSlots is { Count: > 0 }
            ? (opt.AllowedStringSlots is null ? opt.BilingualStringSlots : IntersectSlotSets(opt.BilingualStringSlots, opt.AllowedStringSlots))
            : null;
        var hasPrimarySource = primary is not null;
        var primaryRowsById = primary is not null ? IndexRowsById(primary.Rows) : null;
        var fallbackRowsById = fallback is not null ? IndexRowsById(fallback.Rows) : null;
        Dictionary<string, ExdRow>? primaryByScriptKey = null;
        Dictionary<string, ExdRow>? fallbackByScriptKey = null;
        var keyOffset = filterCtx.UseScriptKey ? schema.StringColumns[0].Offset : -1;

        try
        {
            var rows = new List<ExdRow>(game.Rows.Count);
            var changed = false;
            var patched = 0;
            var kept = 0;
            var skipped = 0;
            var added = 0;
            var liveFilled = 0;

            foreach (var gameRow in game.Rows)
            {
                if (gameRow.SubRowCount != 1)
                {
                    if (!isRowFiltered && !isSlotRestricted)
                    {
                        ExdRow? rawMulti = null;
                        if (primaryRowsById is not null && primaryRowsById.TryGetValue(gameRow.Key, out var pm))
                            rawMulti = pm;
                        else if (fallbackRowsById is not null && fallbackRowsById.TryGetValue(gameRow.Key, out var fm))
                            rawMulti = fm;

                        if (rawMulti is not null && rawMulti.SubRowCount == gameRow.SubRowCount)
                        {
                            rows.Add(rawMulti);
                            if (!rawMulti.Payload.AsSpan().SequenceEqual(gameRow.Payload))
                                changed = true;
                        }
                        else
                        {
                            rows.Add(gameRow);
                            if (rawMulti is not null)
                                changed = true;
                        }
                    }
                    else
                    {
                        rows.Add(gameRow);
                        skipped++;
                    }

                    continue;
                }

                if (gameRow.Payload.Length < schema.FixedSize)
                    throw new NativeFormatException($"Row {gameRow.Key} is shorter than the EXH fixed size.");

                var gameFixed = gameRow.Payload.AsSpan(0, schema.FixedSize);
                var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);

                ReadOnlySpan<byte> gameKeyBytes = default;
                if (filterCtx.IsChoiceFilter)
                {
                    if ((ClassifyChoiceRow(gameFixed, gamePool, schema, gameRow.Key) & rowFilter) == 0)
                    {
                        rows.Add(gameRow);
                        kept++;
                        continue;
                    }
                }
                else if (filterCtx.IsNpcYellFilter)
                {
                    if ((ClassifyNpcYellOutput(gameFixed[filterCtx.NpcYellOutputOffset]) & rowFilter) == 0)
                    {
                        rows.Add(gameRow);
                        kept++;
                        continue;
                    }
                }
                else if (filterCtx.UseScriptKey)
                {
                    gameKeyBytes = ExdRowReader.ReadStringCell(gameFixed, gamePool, keyOffset, gameRow.Key);
                    if (rowFilter != ScriptRowFilter.All && !ScriptRowClassifier.MatchesUtf8(gameKeyBytes, rowFilter))
                    {
                        rows.Add(gameRow);
                        kept++;
                        continue;
                    }
                }

                ExdRow? primaryRow = null;
                ExdRow? fallbackRow = null;
                if (filterCtx.UseScriptKey)
                {
                    if (primary is not null && primaryRowsById is not null)
                    {
                        TryFindMatchingRawScriptRow(
                            primaryRowsById,
                            primary.Rows,
                            ref primaryByScriptKey,
                            gameRow.Key,
                            gameKeyBytes,
                            schema,
                            rowFilter,
                            out primaryRow);
                    }

                    if (fallback is not null && fallbackRowsById is not null)
                    {
                        TryFindMatchingRawScriptRow(
                            fallbackRowsById,
                            fallback.Rows,
                            ref fallbackByScriptKey,
                            gameRow.Key,
                            gameKeyBytes,
                            schema,
                            rowFilter,
                            out fallbackRow);
                    }
                }
                else
                {
                    primaryRowsById?.TryGetValue(gameRow.Key, out primaryRow);
                    fallbackRowsById?.TryGetValue(gameRow.Key, out fallbackRow);
                }

                if (primaryRow is not null && (primaryRow.SubRowCount != 1 || primaryRow.Payload.Length < schema.FixedSize))
                    primaryRow = null;
                if (fallbackRow is not null && (fallbackRow.SubRowCount != 1 || fallbackRow.Payload.Length < schema.FixedSize))
                    fallbackRow = null;

                if (primaryRow is null && fallbackRow is null)
                {
                    rows.Add(gameRow);
                    added++;
                    continue;
                }

                var primaryFixed = primaryRow is not null ? primaryRow.Payload.AsSpan(0, schema.FixedSize) : ReadOnlySpan<byte>.Empty;
                var primaryPool = primaryRow is not null ? primaryRow.Payload.AsSpan(schema.FixedSize) : ReadOnlySpan<byte>.Empty;
                var fallbackFixed = fallbackRow is not null ? fallbackRow.Payload.AsSpan(0, schema.FixedSize) : ReadOnlySpan<byte>.Empty;
                var fallbackPool = fallbackRow is not null ? fallbackRow.Payload.AsSpan(schema.FixedSize) : ReadOnlySpan<byte>.Empty;

                gameFixed.CopyTo(fixedScratch);
                targetPool.Clear();
                var rowChanged = false;

                for (var slot = 0; slot < schema.StringColumns.Length; slot++)
                {
                    var column = schema.StringColumns[slot];
                    var gameCell = ExdRowReader.ReadStringCell(gameFixed, gamePool, column.Offset, gameRow.Key);
                    var replacement = gameCell;
                    var slotMatchesFilter = !filterCtx.IsFateEventFilter
                                            || (ClassifyFateEventWidget(gameFixed[filterCtx.FateEventWidgetOffsets![slot]]) & rowFilter) != 0;

                    if (!(filterCtx.UseScriptKey && slot == 0)
                        && slotMatchesFilter
                        && (opt.AllowedStringSlots is null || opt.AllowedStringSlots.Contains(slot)))
                    {
                        var primaryCell = primaryRow is not null
                            ? ExdRowReader.ReadStringCell(primaryFixed, primaryPool, column.Offset, primaryRow.Key)
                            : ReadOnlySpan<byte>.Empty;
                        var fallbackCell = fallbackRow is not null
                            ? ExdRowReader.ReadStringCell(fallbackFixed, fallbackPool, column.Offset, fallbackRow.Key)
                            : ReadOnlySpan<byte>.Empty;

                        if (SelectLocalizedCell(
                                primaryCell,
                                fallbackCell,
                                hasPrimarySource,
                                opt.ConvertOutput,
                                opt.ConvertFallback,
                                out var selected,
                                out var converter))
                        {
                            var chosen = selected;
                            if (converter is not null && NativeTextScript.TryConvertLiterals(selected, converter, out var converted))
                                chosen = converted;

                            if (chosen.IndexOf((byte)0) < 0 && NativeSeString.TryValidate(chosen, out _))
                            {
                                if (effectiveBilingualSlots is { Count: > 0 }
                                    && effectiveBilingualSlots.Contains(slot)
                                    && !gameCell.IsEmpty
                                    && !chosen.SequenceEqual(gameCell)
                                    && TryCombine(chosen, gameCell, out var combined))
                                {
                                    chosen = combined;
                                }

                                if (!chosen.SequenceEqual(gameCell))
                                {
                                    replacement = chosen;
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
                            if (!isRowFiltered && !isSlotRestricted && !gameCell.IsEmpty)
                                liveFilled++;
                            kept++;
                        }
                    }
                    else
                    {
                        kept++;
                    }

                    WritePoolCell(fixedScratch, targetPool, column.Offset, replacement);
                }

                rows.Add(rowChanged ? BuildRow(gameRow, fixedScratch, targetPool) : gameRow);
            }

            if (!changed)
            {
                return new NativePageBuildResult
                {
                    Data = liveOriginal,
                    Changed = false,
                    PatchedCells = patched,
                    KeptCells = kept,
                    SkippedCells = skipped,
                    AddedRows = added,
                    LiveFilledCells = liveFilled,
                };
            }

            return FinalizePage(rows, liveOriginal, expectedPage: null, game.Rows, "The built page", patched, kept, skipped, added, liveFilled);
        }
        catch (Exception ex) when (IsFormatFailure(ex))
        {
            return new NativePageBuildResult { Data = liveOriginal, Error = ex.Message };
        }
    }

    private static NativePageBuildResult BuildRawOnlyPage(
        ExdFile? primary,
        ReadOnlySpan<byte> primaryRawPage,
        ExdFile? fallback,
        ReadOnlySpan<byte> fallbackRawPage,
        ExhSchema schema,
        Func<string, string>? convertOutput,
        Func<string, string>? convertFallback,
        byte[] fixedScratch,
        List<byte> targetPool)
    {
        try
        {
            if (primary is null && fallback is not null)
            {
                var fbOriginal = fallbackRawPage.ToArray();
                var fbRows = new List<ExdRow>(fallback.Rows.Count);
                var convertedCells = 0;

                foreach (var row in fallback.Rows)
                {
                    if (convertFallback is not null && row.SubRowCount == 1 && row.Payload.Length >= schema.FixedSize)
                        fbRows.Add(ConvertRow(row, schema, convertFallback, fixedScratch, targetPool, ref convertedCells));
                    else
                        fbRows.Add(row);
                }

                if (convertedCells == 0)
                    return new NativePageBuildResult { Data = fbOriginal, KeptCells = fallback.Rows.Count };

                return FinalizePage(fbRows, fbOriginal, expectedPage: null, gameRows: null, string.Empty, convertedCells, 0, 0, 0);
            }

            var original = primaryRawPage.ToArray();
            if (primary is null)
                return new NativePageBuildResult { Data = original, Error = "No raw page data provided." };

            if (fallback is null)
            {
                var pRows = new List<ExdRow>(primary.Rows.Count);
                var convertedCells = 0;

                foreach (var row in primary.Rows)
                {
                    if (convertOutput is not null && row.SubRowCount == 1 && row.Payload.Length >= schema.FixedSize)
                        pRows.Add(ConvertRow(row, schema, convertOutput, fixedScratch, targetPool, ref convertedCells));
                    else
                        pRows.Add(row);
                }

                if (convertedCells == 0)
                    return new NativePageBuildResult { Data = original, KeptCells = primary.Rows.Count };

                return FinalizePage(pRows, original, expectedPage: null, gameRows: null, string.Empty, convertedCells, 0, 0, 0);
            }

            var fallbackRows = IndexRowsById(fallback.Rows);
            var primaryKeys = new HashSet<uint>(primary.Rows.Count);
            foreach (var row in primary.Rows)
                primaryKeys.Add(row.Key);

            var additions = new List<ExdRow>();
            var patched = 0;
            foreach (var row in fallback.Rows)
            {
                if (primaryKeys.Contains(row.Key))
                    continue;

                if (convertFallback is not null && row.SubRowCount == 1 && row.Payload.Length >= schema.FixedSize)
                    additions.Add(ConvertRow(row, schema, convertFallback, fixedScratch, targetPool, ref patched));
                else
                    additions.Add(row);
            }

            additions.Sort(static (left, right) => left.Key.CompareTo(right.Key));

            var rows = new List<ExdRow>(primary.Rows.Count + additions.Count);
            var nextAddition = 0;
            var anyChanged = additions.Count > 0;

            foreach (var primaryRow in primary.Rows)
            {
                while (nextAddition < additions.Count && additions[nextAddition].Key < primaryRow.Key)
                    rows.Add(additions[nextAddition++]);

                if (primaryRow.SubRowCount != 1 || primaryRow.Payload.Length < schema.FixedSize)
                {
                    rows.Add(primaryRow);
                    continue;
                }

                fallbackRows.TryGetValue(primaryRow.Key, out var fallbackRow);
                if (fallbackRow is not null && (fallbackRow.SubRowCount != 1 || fallbackRow.Payload.Length < schema.FixedSize))
                    fallbackRow = null;

                var primaryFixed = primaryRow.Payload.AsSpan(0, schema.FixedSize);
                var primaryPool = primaryRow.Payload.AsSpan(schema.FixedSize);
                var fallbackFixed = fallbackRow is not null ? fallbackRow.Payload.AsSpan(0, schema.FixedSize) : ReadOnlySpan<byte>.Empty;
                var fallbackPool = fallbackRow is not null ? fallbackRow.Payload.AsSpan(schema.FixedSize) : ReadOnlySpan<byte>.Empty;

                primaryFixed.CopyTo(fixedScratch);
                targetPool.Clear();
                var rowChanged = false;

                for (var slot = 0; slot < schema.StringColumns.Length; slot++)
                {
                    var column = schema.StringColumns[slot];
                    var primaryCell = ExdRowReader.ReadStringCell(primaryFixed, primaryPool, column.Offset, primaryRow.Key);
                    var fallbackCell = fallbackRow is not null
                        ? ExdRowReader.ReadStringCell(fallbackFixed, fallbackPool, column.Offset, fallbackRow.Key)
                        : ReadOnlySpan<byte>.Empty;
                    var replacement = primaryCell;

                    if (SelectLocalizedCell(
                            primaryCell,
                            fallbackCell,
                            hasPrimarySource: true,
                            convertOutput,
                            convertFallback,
                            out var selected,
                            out var converter))
                    {
                        var chosen = selected;
                        if (converter is not null && NativeTextScript.TryConvertLiterals(selected, converter, out var converted))
                            chosen = converted;

                        if (!chosen.SequenceEqual(primaryCell))
                        {
                            replacement = chosen;
                            patched++;
                            anyChanged = true;
                            rowChanged = true;
                        }
                    }
                    else if (slot == 0
                             && primaryCell.IsEmpty
                             && schema.StringColumns.Length >= 2
                             && IsScriptKeyBytes(fallbackCell))
                    {
                        replacement = fallbackCell;
                        patched++;
                        anyChanged = true;
                        rowChanged = true;
                    }

                    WritePoolCell(fixedScratch, targetPool, column.Offset, replacement);
                }

                rows.Add(rowChanged ? BuildRow(primaryRow, fixedScratch, targetPool) : primaryRow);
            }

            while (nextAddition < additions.Count)
                rows.Add(additions[nextAddition++]);

            if (!anyChanged)
                return new NativePageBuildResult { Data = original, KeptCells = primary.Rows.Count };

            return FinalizePage(rows, original, expectedPage: null, gameRows: null, string.Empty, patched, 0, 0, additions.Count);
        }
        catch (Exception ex) when (IsFormatFailure(ex))
        {
            var fallbackData = !primaryRawPage.IsEmpty ? primaryRawPage.ToArray() : fallbackRawPage.ToArray();
            return new NativePageBuildResult { Data = fallbackData, Error = ex.Message };
        }
    }

    private static bool SelectLocalizedCell(
        ReadOnlySpan<byte> primaryCell,
        ReadOnlySpan<byte> fallbackCell,
        bool hasPrimarySource,
        Func<string, string>? convertOutput,
        Func<string, string>? convertFallback,
        out ReadOnlySpan<byte> selected,
        out Func<string, string>? converter)
    {
        if (!primaryCell.IsEmpty && !NativeTextScript.IsProbablyUntranslated(primaryCell))
        {
            selected = primaryCell;
            converter = convertOutput;
            return true;
        }

        if (!fallbackCell.IsEmpty && !NativeTextScript.IsProbablyUntranslated(fallbackCell))
        {
            selected = fallbackCell;
            converter = convertFallback;
            return true;
        }

        if (!primaryCell.IsEmpty)
        {
            selected = primaryCell;
            converter = convertOutput;
            return true;
        }

        if (!hasPrimarySource && !fallbackCell.IsEmpty)
        {
            selected = fallbackCell;
            converter = convertFallback;
            return true;
        }

        selected = default;
        converter = null;
        return false;
    }

    private static HashSet<int> IntersectSlotSets(IReadOnlySet<int> left, IReadOnlySet<int> right)
    {
        var result = new HashSet<int>();
        foreach (var slot in left)
        {
            if (right.Contains(slot))
                result.Add(slot);
        }

        return result;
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
        var original = rawPage.ToArray();
        try
        {
            var parsed = ExdFile.Parse(original);
            var rows = new List<ExdRow>(parsed.Rows.Count);
            var fixedScratch = new byte[schema.FixedSize];
            var targetPool = new List<byte>(256);
            var convertedCells = 0;

            foreach (var row in parsed.Rows)
            {
                if (row.SubRowCount != 1 || row.Payload.Length < schema.FixedSize)
                {
                    rows.Add(row);
                    continue;
                }

                rows.Add(ConvertRow(row, schema, convert, fixedScratch, targetPool, ref convertedCells));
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

            var fixedScratch = new byte[schema.FixedSize];
            var targetPool = new List<byte>(256);
            var additions = new List<ExdRow>();
            var convertedAddedCells = 0;
            foreach (var row in fallback.Rows)
            {
                if (primaryKeys.Contains(row.Key))
                    continue;

                if (convertFallback is not null && row.SubRowCount == 1 && row.Payload.Length >= schema.FixedSize)
                    additions.Add(ConvertRow(row, schema, convertFallback, fixedScratch, targetPool, ref convertedAddedCells));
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
                    rows.Add(FillRowFromFallbackRaw(row, fallbackRow, schema, convertFallback, fixedScratch, targetPool, ref filled));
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
            var fixedScratch = new byte[schema.FixedSize];
            var targetPool = new List<byte>(256);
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

                var rawFixed = row.Payload.AsSpan(0, schema.FixedSize);
                rawFixed.CopyTo(fixedScratch);
                var rawPool = row.Payload.AsSpan(schema.FixedSize);
                var gameFixed = gameRow.Payload.AsSpan(0, schema.FixedSize);
                var gamePool = gameRow.Payload.AsSpan(schema.FixedSize);
                targetPool.Clear();
                var rowChanged = false;

                for (var slot = 0; slot < schema.StringColumns.Length; slot++)
                {
                    var column = schema.StringColumns[slot];
                    var chineseCell = ExdRowReader.ReadStringCell(rawFixed, rawPool, column.Offset, row.Key);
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

                    WritePoolCell(fixedScratch, targetPool, column.Offset, replacement);
                }

                rows.Add(rowChanged ? BuildRow(row, fixedScratch, targetPool) : row);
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

        if (!TryPrepareFilter(targetSchema, scriptRowFilter, rowFilterMode, matchByScriptKey, out var filterCtx, out var filterError))
            return new NativePageBuildResult { Data = original, Error = filterError };

        var effectiveFilter = filterCtx.EffectiveFilter;
        var hasPrimarySource = primaryByColIdx is not null;
        Dictionary<string, Dictionary<int, byte[]>>? primaryByScriptKey = null;
        Dictionary<string, Dictionary<int, byte[]>>? fallbackByScriptKey = null;

        try
        {
            var page = ExdFile.Parse(original);
            var rows = new List<ExdRow>(page.Rows.Count);
            var fixedScratch = new byte[targetSchema.FixedSize];
            var targetPool = new List<byte>(256);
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

                var gameFixed = row.Payload.AsSpan(0, targetSchema.FixedSize);
                var sourcePool = row.Payload.AsSpan(targetSchema.FixedSize);

                ReadOnlySpan<byte> gameKeyBytes = default;
                if (filterCtx.IsChoiceFilter)
                {
                    var category = ClassifyChoiceRow(gameFixed, sourcePool, targetSchema, row.Key);
                    if ((category & effectiveFilter) == 0)
                    {
                        rows.Add(row);
                        kept++;
                        continue;
                    }
                }
                else if (filterCtx.IsNpcYellFilter)
                {
                    var category = ClassifyNpcYellOutput(gameFixed[filterCtx.NpcYellOutputOffset]);
                    if ((category & effectiveFilter) == 0)
                    {
                        rows.Add(row);
                        kept++;
                        continue;
                    }
                }
                else if (filterCtx.UseScriptKey)
                {
                    gameKeyBytes = ExdRowReader.ReadStringCell(
                        gameFixed,
                        sourcePool,
                        targetSchema.StringColumns[0].Offset,
                        row.Key);

                    if (effectiveFilter != ScriptRowFilter.All
                        && !ScriptRowClassifier.MatchesUtf8(gameKeyBytes, effectiveFilter))
                    {
                        rows.Add(row);
                        kept++;
                        continue;
                    }
                }

                gameFixed.CopyTo(fixedScratch);
                targetPool.Clear();

                Dictionary<int, byte[]>? primaryRow = null;
                Dictionary<int, byte[]>? fallbackRow = null;
                if (filterCtx.UseScriptKey)
                {
                    TryFindRawRowByScriptKey(
                        primaryByColIdx,
                        ref primaryByScriptKey,
                        row.Key,
                        gameKeyBytes,
                        filterCtx.KeyColIndex,
                        effectiveFilter,
                        out primaryRow);
                    TryFindRawRowByScriptKey(
                        fallbackByColIdx,
                        ref fallbackByScriptKey,
                        row.Key,
                        gameKeyBytes,
                        filterCtx.KeyColIndex,
                        effectiveFilter,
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
                    var originalText = ExdRowReader.ReadStringCell(gameFixed, sourcePool, column.Offset, row.Key);
                    var replacement = originalText;
                    var slotMatchesFilter = !filterCtx.IsFateEventFilter
                                            || (ClassifyFateEventWidget(gameFixed[filterCtx.FateEventWidgetOffsets![slot]]) & effectiveFilter) != 0;

                    if (!(filterCtx.UseScriptKey && slot == 0)
                        && slotMatchesFilter
                        && (allowedStringSlots is null || allowedStringSlots.Contains(slot)))
                    {
                        ReadOnlySpan<byte> primaryCell = primaryRow is not null && primaryRow.TryGetValue(column.Index, out var pBytes)
                            ? pBytes
                            : default;
                        ReadOnlySpan<byte> fallbackCell = fallbackRow is not null && fallbackRow.TryGetValue(column.Index, out var fBytes)
                            ? fBytes
                            : default;

                        if (SelectLocalizedCell(
                                primaryCell,
                                fallbackCell,
                                hasPrimarySource,
                                convertOutput,
                                convertFallback,
                                out var selected,
                                out var converter))
                        {
                            var chosen = selected;
                            if (converter is not null && NativeTextScript.TryConvertLiterals(selected, converter, out var converted))
                                chosen = converted;

                            if (chosen.IndexOf((byte)0) < 0 && NativeSeString.TryValidate(chosen, out _))
                            {
                                var useBilingual = mode == NativePageTextMode.Bilingual
                                                   && (bilingualStringSlots is null || bilingualStringSlots.Contains(slot));
                                if (useBilingual
                                    && !originalText.IsEmpty
                                    && !chosen.SequenceEqual(originalText)
                                    && TryCombine(chosen, originalText, out var combined))
                                {
                                    chosen = combined;
                                }

                                if (!chosen.SequenceEqual(originalText))
                                {
                                    replacement = chosen;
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

                    WritePoolCell(fixedScratch, targetPool, column.Offset, replacement);
                }

                rows.Add(rowChanged ? BuildRow(row, fixedScratch, targetPool) : row);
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
        byte[] fixedScratch,
        List<byte> targetPool,
        ref int convertedCells)
    {
        var rowFixed = row.Payload.AsSpan(0, schema.FixedSize);
        rowFixed.CopyTo(fixedScratch);
        var pool = row.Payload.AsSpan(schema.FixedSize);
        targetPool.Clear();
        var changed = false;

        foreach (var column in schema.StringColumns)
        {
            var originalText = ExdRowReader.ReadStringCell(rowFixed, pool, column.Offset, row.Key);
            var replacement = originalText;

            if (!originalText.IsEmpty && NativeTextScript.TryConvertLiterals(originalText, convert, out var converted))
            {
                if (!converted.AsSpan().SequenceEqual(originalText))
                {
                    replacement = converted;
                    changed = true;
                    convertedCells++;
                }
            }

            WritePoolCell(fixedScratch, targetPool, column.Offset, replacement);
        }

        return changed ? BuildRow(row, fixedScratch, targetPool) : row;
    }

    private static ExdRow FillRowFromFallbackRaw(
        ExdRow row,
        ExdRow fallback,
        ExhSchema schema,
        Func<string, string>? convertFallback,
        byte[] fixedScratch,
        List<byte> targetPool,
        ref int filled)
    {
        if (row.Payload.Length < schema.FixedSize || fallback.Payload.Length < schema.FixedSize)
            return row;

        var rowFixed = row.Payload.AsSpan(0, schema.FixedSize);
        rowFixed.CopyTo(fixedScratch);
        var fallbackFixed = fallback.Payload.AsSpan(0, schema.FixedSize);
        var pool = row.Payload.AsSpan(schema.FixedSize);
        var fallbackPool = fallback.Payload.AsSpan(schema.FixedSize);
        targetPool.Clear();
        var changed = false;

        for (var slot = 0; slot < schema.StringColumns.Length; slot++)
        {
            var column = schema.StringColumns[slot];
            var primaryText = ExdRowReader.ReadStringCell(rowFixed, pool, column.Offset, row.Key);
            var replacement = primaryText;

            if (NativeTextScript.IsProbablyUntranslated(primaryText)
                && ExdRowReader.TryReadNonEmptyCell(fallbackFixed, fallbackPool, column.Offset, out var fallbackText))
            {
                if (!NativeTextScript.IsProbablyUntranslated(fallbackText))
                {
                    replacement = convertFallback is not null
                                  && NativeTextScript.TryConvertLiterals(fallbackText, convertFallback, out var converted)
                        ? converted
                        : fallbackText;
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

            WritePoolCell(fixedScratch, targetPool, column.Offset, replacement);
        }

        return changed ? BuildRow(row, fixedScratch, targetPool) : row;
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
