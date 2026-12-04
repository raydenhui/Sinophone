using System.Globalization;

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
                    rows.Add(rawRow.SubRowCount == gameRow.SubRowCount ? rawRow : gameRow);
                    continue;
                }

                rows.Add(FillRow(rawRow, gameRow, schema, ref filled));
            }

            var dropped = raw.Rows.Count > game.Rows.Count - added;
            if (filled == 0 && added == 0 && !dropped)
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

        foreach (var column in schema.StringColumns)
        {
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

    public static NativePageBuildResult Patch(
        ReadOnlySpan<byte> originalPage,
        ExhSchema schema,
        NativeSheet sheet,
        NativePageTextMode mode = NativePageTextMode.Chinese,
        NativeTextEncodeDelegate? encode = null,
        Func<byte[], bool>? shouldReplace = null,
        IReadOnlySet<string>? bilingualColumns = null)
    {
        byte[] original = originalPage.ToArray();
        encode ??= NativeTextEncoder.TryEncode;

        try
        {
            foreach (var column in sheet.Columns)
            {
                if (!schema.HasColumnIndex(column.Index))
                {
                    throw new NativeFormatException(
                        $"Pack column index {column.Index} is not a string column in the target sheet.");
                }
            }

            var page = ExdFile.Parse(original);
            var rows = new List<ExdRow>(page.Rows.Count);
            var changed = false;
            var patched = 0;
            var kept = 0;
            var skipped = 0;

            var columnIndexByExhIndex = new Dictionary<int, int>(sheet.Columns.Length);
            for (var i = 0; i < sheet.Columns.Length; i++)
                columnIndexByExhIndex[sheet.Columns[i].Index] = i;

            foreach (var row in page.Rows)
            {
                if (row.SubRowCount != 1)
                {
                    rows.Add(row);
                    skipped++;
                    continue;
                }

                if (row.Payload.Length < schema.FixedSize)
                    throw new NativeFormatException($"Row {row.Key} is shorter than the EXH fixed size.");

                var fixedPart = row.Payload.AsSpan(0, schema.FixedSize).ToArray();
                var sourcePool = row.Payload.AsSpan(schema.FixedSize);
                var targetPool = new List<byte>(sourcePool.Length);

                sheet.Rows.TryGetValue(row.Key.ToString(CultureInfo.InvariantCulture), out var values);

                foreach (var column in schema.StringColumns)
                {
                    var pointer = BigEndian.UInt32(fixedPart, column.Offset);
                    if (pointer > sourcePool.Length)
                        throw new NativeFormatException($"Row {row.Key} has a string pointer outside its pool.");

                    var terminator = sourcePool[(int)pointer..].IndexOf((byte)0);
                    if (terminator < 0)
                        throw new NativeFormatException($"Row {row.Key} has an unterminated string.");

                    var originalText = sourcePool.Slice((int)pointer, terminator).ToArray();
                    var replacement = originalText;

                    if (columnIndexByExhIndex.TryGetValue(column.Index, out var columnIndex)
                        && values is not null
                        && columnIndex < values.Length
                        && !string.IsNullOrEmpty(values[columnIndex])
                        && (shouldReplace is null || shouldReplace(originalText)))
                    {
                        var csv = values[columnIndex];
                        if (encode(csv, out var encoded, out _))
                        {
                            var useBilingual = mode == NativePageTextMode.Bilingual
                                               && (bilingualColumns is null
                                                   || bilingualColumns.Contains(sheet.Columns[columnIndex].Name));
                            if (useBilingual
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

                    BigEndian.WriteUInt32(fixedPart, column.Offset, (uint)targetPool.Count);
                    targetPool.AddRange(replacement);
                    targetPool.Add(0);
                }

                var payload = new byte[fixedPart.Length + targetPool.Count];
                fixedPart.CopyTo(payload, 0);
                targetPool.CopyTo(payload, fixedPart.Length);

                rows.Add(new ExdRow(
                    row.Key,
                    row.SubRowCount,
                    payload,
                    ExdFile.PaddingFor(payload.Length)));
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

            // Read the result back before it can reach the game. A builder bug becomes English,
            // not a crash or a garbled sheet.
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
            return new NativePageBuildResult
            {
                Data = original,
                Error = ex.Message,
            };
        }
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
