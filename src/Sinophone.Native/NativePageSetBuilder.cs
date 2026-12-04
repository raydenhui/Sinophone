namespace Sinophone.Native;

/// <summary>One page prepared from the target data.</summary>
public sealed record NativePreparedPage(
    string GamePath,
    byte[] Data,
    NativePageBuildResult Result);

/// <summary>Every page of a sheet, or the ones that could be read.</summary>
public sealed class NativePageSetResult
{
    public IReadOnlyList<NativePreparedPage> Pages { get; init; } = [];

    public int MissingPages { get; init; }

    public int ChangedPages { get; init; }

    public int SkippedCells { get; init; }
}

/// <summary>
/// Builds every page of one sheet and gives each one the game path it replaces. An EXD file is
/// named after the page's first row id, <c>exd/&lt;sheet&gt;_&lt;start id&gt;_&lt;lang&gt;.exd</c>.
/// A sheet with no language variants drops the language part, <c>exd/&lt;sheet&gt;_&lt;start id&gt;.exd</c>.
/// </summary>
/// <remarks>
/// The caller supplies the original page bytes. This keeps the file reader out of the rule:
/// the probe can read from the game, while a test can read from a fixture.
/// </remarks>
public static class NativePageSetBuilder
{
    public static NativePageSetResult Build(
        string sheetName,
        string language,
        ExhSchema schema,
        NativeSheet sheet,
        Func<uint, byte[]?> readPage,
        NativePageTextMode mode = NativePageTextMode.Chinese,
        NativeTextEncodeDelegate? encode = null,
        IReadOnlySet<string>? bilingualColumns = null)
    {
        var pages = new List<NativePreparedPage>();
        var missing = 0;
        var changed = 0;
        var skipped = 0;
        var suffix = schema.PageSuffix(language);

        foreach (var page in schema.Pages)
        {
            var original = readPage(page.StartId);
            if (original is null)
            {
                missing++;
                continue;
            }

            var result = ExdPageBuilder.Patch(original, schema, sheet, mode, encode, bilingualColumns: bilingualColumns);
            if (result.Changed)
                changed++;

            skipped += result.SkippedCells;

            pages.Add(new NativePreparedPage(
                $"exd/{sheetName}_{page.StartId}{suffix}.exd",
                result.Data,
                result));
        }

        return new NativePageSetResult
        {
            Pages = pages,
            MissingPages = missing,
            ChangedPages = changed,
            SkippedCells = skipped,
        };
    }
}
