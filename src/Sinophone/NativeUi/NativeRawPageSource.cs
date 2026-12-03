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
    private readonly GameData _game;
    private readonly string _languageSuffix;
    private bool _disposed;

    public NativeRawPageSource(string sqpackDirectory, string languageSuffix)
    {
        _game = new GameData(sqpackDirectory, new LuminaOptions());
        _languageSuffix = languageSuffix;
    }

    /// <summary>Reads a page by sheet and first row id. Language-agnostic pages are tried too.</summary>
    public bool TryRead(string sheet, uint startId, out byte[] bytes)
    {
        bytes = [];
        if (_disposed)
            return false;

        foreach (var path in CandidatePaths(sheet, startId))
        {
            try
            {
                var file = _game.GetFile(path);
                if (file is null || file.Data.Length == 0)
                    continue;

                bytes = file.Data.ToArray();
                return true;
            }
            catch (Exception)
            {
                // A missing page is normal for a language-agnostic sheet; try the next form.
            }
        }

        return false;
    }

    /// <summary>Reads the source EXH so the target and source row layouts can be compared.</summary>
    public bool TryGetSchema(string sheet, out ExhSchema schema)
    {
        schema = null!;
        if (_disposed)
            return false;

        try
        {
            var file = _game.GetFile($"exd/{sheet}.exh");
            if (file is null || file.Data.Length == 0)
                return false;

            schema = ExhSchema.Parse(file.Data);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The target and source pages must have the same fixed row and string-column layout. The
    /// data version gate is separate; this catches a column shift even when both files exist.
    /// </summary>
    public static bool Compatible(ExhSchema target, ExhSchema source)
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
            return parsed.Rows[0].Key >= expected.StartId
                   && parsed.Rows[^1].Key <= maxKey;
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
        if (_disposed)
            return;

        _disposed = true;
        _game.Dispose();
    }
}
