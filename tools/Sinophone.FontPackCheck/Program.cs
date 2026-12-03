global using System.IO.Compression;

using Sinophone.Fonts;

namespace Sinophone.FontPackCheck;

/// <summary>
/// Prints the font tables in a pack and flags the ones too small to hold CJK glyphs.
/// </summary>
internal static class Program
{
    private const long CjkTableFloor = 100_000;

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

            var small = 0;
            foreach (var (gamePath, localPath) in result.LocalPaths.OrderBy(
                         pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            {
                var size = new FileInfo(localPath).Length;
                var isSmallTable = gamePath.EndsWith(".fdt", StringComparison.OrdinalIgnoreCase)
                                   && size < CjkTableFloor;
                if (isSmallTable)
                    small++;

                Console.WriteLine(
                    $"{(isSmallTable ? "SMALL" : "ok   ")} {size,10:N0}  {FontPackFiles.NameOf(gamePath)}");
            }

            Console.WriteLine();
            Console.WriteLine(
                $"{result.LocalPaths.Count} font files, {small} table(s) below {CjkTableFloor:N0} bytes.");
            Console.WriteLine(
                small == 0
                    ? "Every table is large enough to hold CJK glyphs."
                    : "A small table is Latin-only or empty. Window titles, tabs, or numbers may draw the missing-glyph mark.");

            return small == 0 ? 0 : 1;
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