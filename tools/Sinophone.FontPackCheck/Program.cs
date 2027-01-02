global using System.IO.Compression;

using Sinophone.Fonts;

namespace Sinophone.FontPackCheck;

/// <summary>
/// Prints the font tables in a pack, reports lobby coverage, and verifies CJK glyphs inside
/// every text <c>.fdt</c> table.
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

            var hasExplicitLobby = FontPackFiles.HasLobbyFiles(result.LocalPaths.Keys);
            _ = FontPackFiles.WithLobbyFallback(result.LocalPaths, out var aliasedLobby);

            var report = FontPackCoverage.AnalyzePaths(result.LocalPaths);
            var glyphFailures = 0;
            foreach (var file in report.Files)
            {
                var tag = file.IsSmall
                    ? "SMALL"
                    : file.Kind == FontFileKind.DigitTable
                        ? "num  "
                        : "ok   ";

                var detail = string.Empty;
                if (file.Kind == FontFileKind.TextTable
                    && result.LocalPaths.TryGetValue(file.GamePath, out var localPath)
                    && File.Exists(localPath))
                {
                    if (!FontPackCoverage.TryReadFdtGlyphs(File.ReadAllBytes(localPath), out var glyphs))
                    {
                        tag = "BAD  ";
                        detail = "  [unreadable .fdt]";
                        glyphFailures++;
                    }
                    else
                    {
                        var missing = FontPackCoverage.FindMissingSampleGlyphs(glyphs);
                        if (missing.Count > 0)
                        {
                            tag = "MISS ";
                            detail = $"  ({glyphs.Count:N0} glyphs; missing sample: {string.Concat(missing)})";
                            glyphFailures++;
                        }
                        else
                        {
                            detail = $"  ({glyphs.Count:N0} glyphs)";
                        }
                    }
                }

                Console.WriteLine($"{tag} {file.Size,10:N0}  {file.FileName}{detail}");
            }

            Console.WriteLine();
            Console.WriteLine(
                $"{report.Files.Count} font files, {report.SmallTableCount} text table(s) below {FontPackCoverage.CjkTableFloor:N0} bytes, {glyphFailures} table(s) failing .fdt glyph checks.");
            Console.WriteLine(
                hasExplicitLobby
                    ? "Lobby tables: explicit (*_lobby files present)."
                    : aliasedLobby
                        ? "Lobby tables: aliased from in-game files (within 6-texture lobby limit)."
                        : "Lobby tables: missing (in-game set exceeds 6-texture lobby limit or lacks mappings).");

            if (report.SmallInGameFamilies.Count > 0)
                Console.WriteLine($"Latin-only in-game families: {string.Join(", ", report.SmallInGameFamilies)}.");

            if (report.SmallLobbyFamilies.Count > 0)
                Console.WriteLine($"Latin-only lobby families: {string.Join(", ", report.SmallLobbyFamilies)}.");

            var failed = report.HasSmallTables || glyphFailures > 0;
            Console.WriteLine(
                !failed
                    ? "Every text table is large enough and contains all sample CJK glyphs."
                    : "One or more text tables are small, unreadable, or missing sample CJK glyphs.");

            return failed ? 1 : 0;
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