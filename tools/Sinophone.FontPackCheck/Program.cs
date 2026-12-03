global using System.IO.Compression;

using Sinophone.Fonts;

namespace Sinophone.FontPackCheck;

/// <summary>
/// Prints the font tables in a pack and flags the ones too small to hold CJK glyphs.
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: Sinophone.FontPackCheck <pack.ttmp2|folder>");
            return 2;
        }

        var temp = Path.Combine(Path.GetTempPath(), "sinophone-fontcheck-" + Guid.NewGuid().ToString("N"));
        try
        {
            var result = FontPackExtractor.Extract(args[0], temp);
            if (!result.Success)
            {
                Console.Error.WriteLine(result.Message);
                return 1;
            }

            var report = FontPackCoverage.AnalyzePaths(result.LocalPaths);
            foreach (var file in report.Files)
            {
                var tag = file.IsSmall
                    ? "SMALL"
                    : file.Kind == FontFileKind.DigitTable
                        ? "num  "
                        : "ok   ";

                Console.WriteLine($"{tag} {file.Size,10:N0}  {file.FileName}");
            }

            Console.WriteLine();
            Console.WriteLine(
                $"{report.Files.Count} font files, {report.SmallTableCount} text table(s) below {FontPackCoverage.CjkTableFloor:N0} bytes.");

            if (report.SmallInGameFamilies.Count > 0)
            {
                Console.WriteLine(
                    $"Latin-only in-game families: {string.Join(", ", report.SmallInGameFamilies)}.");
            }

            if (report.SmallLobbyFamilies.Count > 0)
            {
                Console.WriteLine(
                    $"Latin-only lobby families: {string.Join(", ", report.SmallLobbyFamilies)}.");
            }

            Console.WriteLine(
                !report.HasSmallTables
                    ? "Every text table is large enough to hold CJK glyphs."
                    : "A small table is Latin-only or empty. Window titles, tabs, or HUD labels may draw the missing-glyph mark.");

            return report.HasSmallTables ? 1 : 0;
        }
        finally
        {
            try
            {
                if (Directory.Exists(temp))
                    Directory.Delete(temp, recursive: true);
            }
            catch
            {
                // The temporary folder is not worth failing the check for.
            }
        }
    }
}