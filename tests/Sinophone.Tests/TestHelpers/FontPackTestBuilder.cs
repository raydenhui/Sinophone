using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Sinophone.Fonts;

namespace Sinophone.Tests;

/// <summary>
/// Builds synthetic TTMP2 font packs and GitHub release zips for font-pack unit tests.
/// </summary>
internal static class FontPackTestBuilder
{
    public static byte[] BuildMinimalTtmp2Bytes(
        string packName,
        IEnumerable<string>? paths = null,
        Func<string, byte[]>? contentFor = null)
    {
        using var zipStream = new MemoryStream();
        WriteTtmp2ToStream(zipStream, packName, paths ?? FontPackFiles.Required, contentFor);
        return zipStream.ToArray();
    }

    public static string WriteValidPack(
        string path,
        string packName = "Sinophone CJK",
        IEnumerable<string>? paths = null,
        Func<string, byte[]>? contentFor = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        WriteTtmp2ToStream(fs, packName, paths ?? FontPackFiles.Required, contentFor);
        return path;
    }

    public static byte[] BuildReleaseZip(
        bool includeTtmp2,
        bool includeLicense,
        string packName = "Sinophone CJK")
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (includeTtmp2)
            {
                var ttmpEntry = archive.CreateEntry("nested/SinophoneCJK.ttmp2");
                using var s = ttmpEntry.Open();
                s.Write(BuildMinimalTtmp2Bytes(packName));
            }

            if (includeLicense)
            {
                var licEntry = archive.CreateEntry("LICENSE-SourceHanSans.txt");
                using var s = licEntry.Open();
                s.Write(Encoding.UTF8.GetBytes("SIL OFL 1.1"));
            }
        }

        return ms.ToArray();
    }

    public static void WriteManifestZip(string path, string manifestContent, bool includeData)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        var mpl = archive.CreateEntry("TTMPL.mpl");
        using (var writer = new StreamWriter(mpl.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            writer.Write(manifestContent);

        if (includeData)
        {
            var mpd = archive.CreateEntry("TTMPD.mpd");
            using var s = mpd.Open();
            s.WriteByte(0);
        }
    }

    private static void WriteTtmp2ToStream(
        Stream target,
        string packName,
        IEnumerable<string> paths,
        Func<string, byte[]>? contentFor)
    {
        using var data = new MemoryStream();
        var entries = new List<object>();

        foreach (var file in paths)
        {
            var payload = contentFor?.Invoke(file) ?? Encoding.UTF8.GetBytes($"content:{file}");
            var (offset, size) = SqPackTestWriter.WriteFile(data, payload);
            entries.Add(new { FullPath = file, ModOffset = offset, ModSize = size });
        }

        var manifest = JsonSerializer.Serialize(new
        {
            Name = packName,
            SimpleModsList = entries,
        });

        using var archive = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
        var mpl = archive.CreateEntry("TTMPL.mpl");
        using (var w = new StreamWriter(mpl.Open(), Encoding.UTF8))
            w.Write(manifest);

        var mpd = archive.CreateEntry("TTMPD.mpd");
        data.Position = 0;
        using var mpdStream = mpd.Open();
        data.CopyTo(mpdStream);
    }
}
