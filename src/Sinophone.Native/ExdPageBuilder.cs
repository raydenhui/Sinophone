using System.Globalization;

namespace Sinophone.Native;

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
    public static NativePageBuildResult Patch(
        ReadOnlySpan<byte> originalPage,
        ExhSchema schema,
        NativeSheet sheet)
    {
        byte[] original = originalPage.ToArray();

        try
        {
            foreach (var column in sheet.Columns)
            {
                if (!schema.HasOffset(column.Offset))
                {
                    throw new NativeFormatException(
                        $"Pack column offset {column.Offset} is not a string column in the target sheet.");
                }
            }

            var page = ExdFile.Parse(original);
            var rows = new List<ExdRow>(page.Rows.Count);
            var changed = false;
            var patched = 0;
            var kept = 0;
            var skipped = 0;

            var columnIndexByOffset = new Dictionary<int, int>(sheet.Columns.Length);
            for (var i = 0; i < sheet.Columns.Length; i++)
                columnIndexByOffset[sheet.Columns[i].Offset] = i;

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

                    if (columnIndexByOffset.TryGetValue(column.Offset, out var columnIndex)
                        && values is not null
                        && columnIndex < values.Length
                        && !string.IsNullOrEmpty(values[columnIndex]))
                    {
                        var csv = values[columnIndex];
                        if (NativeTextEncoder.TryEncode(csv, out var encoded, out _))
                        {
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
}
