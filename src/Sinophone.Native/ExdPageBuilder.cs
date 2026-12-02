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
    /// Fills a cell the raw CN/TC page leaves empty with the bytes the live client's page holds for
    /// the same row and column. A newer client adds rows and windows the CN/TC client does not have
    /// yet; an empty cell makes those windows draw nothing, where English would still be readable.
    /// Every cell the raw page fills is kept byte for byte, so macros and inline values survive.
    /// </summary>
    public static NativePageBuildResult FillEmptyCells(
        ReadOnlySpan<byte> rawPage,
        ReadOnlySpan<byte> gamePage,
        ExhSchema schema)
    {
        byte[] original = rawPage.ToArray();

        try
        {
            var raw = ExdFile.Parse(original);
            var game = new Dictionary<uint, ExdRow>(ExdFile.Parse(gamePage).Rows.Count);
            foreach (var row in ExdFile.Parse(gamePage).Rows)
                game[row.Key] = row;

            var rows = new List<ExdRow>(raw.Rows.Count);
            var filled = 0;

            foreach (var row in raw.Rows)
            {
                if (row.Payload.Length < schema.FixedSize || !game.TryGetValue(row.Key, out var source))
                {
                    rows.Add(row);
                    continue;
                }

                if (source.Payload.Length < schema.FixedSize)
                {
                    rows.Add(row);
                    continue;
                }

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
                {
                    rows.Add(row);
                    continue;
                }

                var payload = new byte[fixedPart.Length + targetPool.Count];
                fixedPart.CopyTo(payload, 0);
                targetPool.CopyTo(payload, fixedPart.Length);
                rows.Add(new ExdRow(row.Key, row.SubRowCount, payload, ExdFile.PaddingFor(payload.Length)));
            }

            if (filled == 0)
                return new NativePageBuildResult { Data = original, KeptCells = raw.Rows.Count };

            var built = new ExdFile(rows).Build();
            ExdFile.Parse(built);

            return new NativePageBuildResult
            {
                Data = built,
                Changed = true,
                PatchedCells = filled,
            };
        }
        catch (Exception ex) when (ex is NativeFormatException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return new NativePageBuildResult { Data = original, Error = ex.Message };
        }
    }

    public static NativePageBuildResult Patch(
        ReadOnlySpan<byte> originalPage,
        ExhSchema schema,
        NativeSheet sheet,
        NativePageTextMode mode = NativePageTextMode.Chinese,
        NativeTextEncodeDelegate? encode = null,
        Func<byte[], bool>? shouldReplace = null)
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
                            if (mode == NativePageTextMode.Bilingual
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
