using System.Text;
using Lumina;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Reads exact CN/TC page bytes out of an extracted ixion raw Excel archive.
/// </summary>
/// <remarks>
/// The page bytes already hold the official SeStrings, including every macro the datamining CSV
/// converter does not understand. Nothing here rebuilds text; the pages are served as they are.
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class NativeRawPageSource : IDisposable
{
    private readonly GameData? _game;
    private readonly Func<string, byte[]?> _readFile;
    private readonly string _languageSuffix;
    private readonly ReaderWriterLockSlim _lock = new();
    private readonly object _sheetListGate = new();
    private IReadOnlyList<string>? _sheetList;
    private volatile bool _disposed;

    public NativeRawPageSource(string sqpackDirectory, string languageSuffix)
    {
        var game = new GameData(sqpackDirectory, new LuminaOptions { CacheFileResources = false });
        _game = game;
        _readFile = path => game.GetFile(path)?.Data;
        _languageSuffix = languageSuffix;
    }

    internal NativeRawPageSource(Func<string, byte[]?> readFile, string languageSuffix)
    {
        _readFile = readFile;
        _languageSuffix = languageSuffix;
    }

    internal int WaitingWriteCount => _lock.WaitingWriteCount;

    internal bool IsDisposed => _disposed;

    /// <summary>Reads a page by sheet and first row id. Language-agnostic pages are tried too.</summary>
    public bool TryRead(string sheet, uint startId, out byte[] bytes)
    {
        bytes = [];
        _lock.EnterReadLock();
        try
        {
            if (_disposed)
                return false;

            foreach (var path in CandidatePaths(sheet, startId))
            {
                try
                {
                    var data = _readFile(path);
                    if (data is null || data.Length == 0)
                        continue;

                    // Lumina has CacheFileResources = false, so GetFile().Data is already unshared.
                    bytes = data;
                    return true;
                }
                catch (Exception)
                {
                    // A missing page is normal for a language-agnostic sheet; try the next form.
                }
            }

            return false;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Lists every sheet declared in the archive's <c>exd/root.exl</c> catalog.
    /// </summary>
    public IReadOnlyList<string> ListSheets()
    {
        _lock.EnterReadLock();
        try
        {
            if (_disposed)
                return [];

            var cached = Volatile.Read(ref _sheetList);
            if (cached is not null)
                return cached;

            lock (_sheetListGate)
            {
                cached = Volatile.Read(ref _sheetList);
                if (cached is not null)
                    return cached;

                try
                {
                    var data = _readFile("exd/root.exl");
                    if (data is null || data.Length == 0)
                        return [];

                    var sheets = new List<string>();
                    var text = Encoding.UTF8.GetString(data);
                    foreach (var rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (rawLine.StartsWith("EXLT", StringComparison.Ordinal))
                            continue;

                        var comma = rawLine.IndexOf(',');
                        var name = (comma > 0 ? rawLine[..comma] : rawLine).Trim();
                        if (name.Length > 0)
                            sheets.Add(name);
                    }

                    Volatile.Write(ref _sheetList, sheets);
                    return sheets;
                }
                catch (Exception)
                {
                    return [];
                }
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Reads every single-row entry's raw string-column payloads from the installed raw archive,
    /// indexed by row id and ordered to match <see cref="ExhSchema.StringColumns"/>.
    /// </summary>
    public Dictionary<uint, byte[][]>? ReadSheetStrings(string sheet)
        => ReadSheetStrings(sheet, CancellationToken.None);

    public Dictionary<uint, byte[][]>? ReadSheetStrings(string sheet, CancellationToken cancellationToken)
    {
        if (!TryReadSheetRows(sheet, cancellationToken, out _, out var rawRows))
            return null;

        var result = new Dictionary<uint, byte[][]>(rawRows.Count);
        foreach (var (rowId, cells) in rawRows)
            result[rowId] = cells;

        return result.Count > 0 ? result : null;
    }

    /// <summary>
    /// Reads every single-row entry's non-empty string cells keyed by EXH column index so
    /// cross-patch cell patching stays aligned even when other columns shift.
    /// Returns an empty dictionary when the sheet is readable but all string cells are empty,
    /// and <see langword="null"/> when the sheet cannot be read.
    /// </summary>
    public Dictionary<uint, Dictionary<int, byte[]>>? ReadSheetStringsByColumnIndex(string sheet)
        => ReadSheetStringsByColumnIndex(sheet, CancellationToken.None);

    public Dictionary<uint, Dictionary<int, byte[]>>? ReadSheetStringsByColumnIndex(
        string sheet,
        CancellationToken cancellationToken)
    {
        if (!TryReadSheetRows(sheet, cancellationToken, out var schema, out var rawRows))
            return null;

        var result = new Dictionary<uint, Dictionary<int, byte[]>>(rawRows.Count);
        foreach (var (rowId, cells) in rawRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Dictionary<int, byte[]>? byCol = null;
            for (var col = 0; col < cells.Length && col < schema.StringColumns.Length; col++)
            {
                if (cells[col].Length == 0)
                    continue;

                byCol ??= new Dictionary<int, byte[]>(schema.StringColumns.Length);
                byCol[schema.StringColumns[col].Index] = cells[col];
            }

            if (byCol is not null)
                result[rowId] = byCol;
        }

        return result;
    }

    private bool TryReadSheetRows(
        string sheet,
        CancellationToken cancellationToken,
        out ExhSchema schema,
        out List<(uint RowId, byte[][] Cells)> rows)
    {
        schema = null!;
        rows = [];
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed || string.IsNullOrWhiteSpace(sheet))
            return false;

        if (!TryGetSchema(sheet, out schema) || schema.StringColumns.Length == 0)
            return false;

        foreach (var page in schema.Pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryRead(sheet, page.StartId, out var pageBytes))
            {
                if (_disposed)
                {
                    rows.Clear();
                    return false;
                }

                continue;
            }

            try
            {
                var exd = ExdFile.Parse(pageBytes);
                foreach (var row in exd.Rows)
                {
                    if (row.SubRowCount != 1 || row.Payload.Length < schema.FixedSize)
                        continue;

                    var cells = new byte[schema.StringColumns.Length][];
                    for (var col = 0; col < schema.StringColumns.Length; col++)
                    {
                        cells[col] = ExdRowReader.TryReadStringCell(
                                row.Payload,
                                schema.FixedSize,
                                schema.StringColumns[col].Offset,
                                out var cellSpan)
                            ? cellSpan.ToArray()
                            : [];
                    }

                    rows.Add((row.Key, cells));
                }
            }
            catch (NativeFormatException)
            {
                // Skip unreadable pages so partial raw archives degrade cleanly to other sources.
            }
        }

        if (_disposed)
        {
            rows.Clear();
            return false;
        }

        return rows.Count > 0;
    }

    /// <summary>Reads the source EXH so the target and source row layouts can be compared.</summary>
    public bool TryGetSchema(string sheet, out ExhSchema schema)
    {
        schema = null!;
        _lock.EnterReadLock();
        try
        {
            if (_disposed)
                return false;

            try
            {
                var data = _readFile($"exd/{sheet}.exh");
                if (data is null || data.Length == 0)
                    return false;

                schema = ExhSchema.Parse(data);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// The target and source pages must have the same fixed row and string-column layout. The
    /// data version gate is separate; this catches a column shift even when both files exist.
    /// </summary>
    public static bool Compatible(ExhSchema target, ExhSchema source)
    {
        if (!HasCompatibleColumns(target, source))
            return false;

        // A page is named by its first row id. If the page table differs, a source page can
        // hold a different row set even when the fixed layout matches.
        if (target.Pages.Length != source.Pages.Length)
            return false;

        for (var i = 0; i < target.Pages.Length; i++)
        {
            if (target.Pages[i].StartId != source.Pages[i].StartId
                || target.Pages[i].RowCount != source.Pages[i].RowCount)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// True when a source page can stand in for a target page without the whole page table match
    /// that <see cref="Compatible"/> demands. The two clients split some sheets into different
    /// pages, so a source may hold extra pages. Every page the game asks for still has to exist in
    /// the source with the same row count: the game sizes its page row resolver from its own EXH,
    /// and a page that carries another row range corrupts that resolver. That crashed the client
    /// during setup once.
    /// </summary>
    public static bool CompatibleLayout(ExhSchema target, ExhSchema source)
    {
        if (!HasCompatibleColumns(target, source))
            return false;

        foreach (var page in target.Pages)
        {
            if (!source.TryGetPage(page.StartId, out var sourcePage)
                || sourcePage.RowCount != page.RowCount)
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasCompatibleColumns(ExhSchema target, ExhSchema source)
    {
        if (target.FixedSize != source.FixedSize
            || target.StringColumns.Length != source.StringColumns.Length)
        {
            return false;
        }

        for (var i = 0; i < target.StringColumns.Length; i++)
        {
            if (target.StringColumns[i].Index != source.StringColumns[i].Index
                || target.StringColumns[i].Offset != source.StringColumns[i].Offset)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// True when the page's rows stay within the target EXH page window. Dense sheets have
    /// <c>Rows.Count == RowCount</c>; sparse sheets (such as <c>Addon</c> and <c>ContentTalk</c>)
    /// have fewer rows within <c>[StartId, StartId + RowCount)</c>.
    /// </summary>
    public static bool CarriesExpectedRows(ReadOnlySpan<byte> page, ExhPage expected)
    {
        if (expected.RowCount == 0)
            return false;

        try
        {
            var parsed = ExdFile.Parse(page);
            if (parsed.Rows.Count == 0 || parsed.Rows.Count > expected.RowCount)
                return false;

            var maxKey = (ulong)expected.StartId + expected.RowCount - 1;
            for (var i = 0; i < parsed.Rows.Count; i++)
            {
                var key = parsed.Rows[i].Key;
                if (key < expected.StartId || key > maxKey)
                    return false;
                if (i > 0 && key <= parsed.Rows[i - 1].Key)
                    return false;
            }

            return true;
        }
        catch (NativeFormatException)
        {
            return false;
        }
    }

    private IEnumerable<string> CandidatePaths(string sheet, uint startId)
    {
        yield return $"exd/{sheet}_{startId}_{_languageSuffix}.exd";
        yield return $"exd/{sheet}_{startId}.exd";
    }

    public void Dispose()
    {
        // Hold the write lock so every in-flight background reader finishes before Lumina's
        // GameData is disposed. Leave _lock alive because disposing a ReaderWriterLockSlim while
        // a concurrent reader enters or exits can throw SynchronizationLockException.
        _lock.EnterWriteLock();
        try
        {
            if (_disposed)
                return;

            _disposed = true;
            _game?.Dispose();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }
}
