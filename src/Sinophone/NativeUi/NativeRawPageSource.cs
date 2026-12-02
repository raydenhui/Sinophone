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
    /// True when a source page can stand in for a target page without the page table match that
    /// <see cref="Compatible"/> demands. The two clients split some sheets into different pages, so
    /// the table is not a layout: the row's fixed part and its string cells decide whether the
    /// bytes are readable. A page the source does not have is not served, because
    /// <see cref="TryRead"/> looks it up by the target's own start id.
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

        return true;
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
