using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Sinophone.Native;

/// <summary>Reads and writes the gzipped native pack.</summary>
public static class NativePack
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    /// <summary>Reads a pack file, compressed or not. The caller supplies the expected variant.</summary>
    public static NativeArtifact LoadFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Load(stream);
    }

    public static NativeArtifact Load(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var data = buffer.ToArray();
        return LoadBytes(data);
    }

    public static NativeArtifact LoadBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
            throw new NativeFormatException("The native pack is empty.");

        var payload = data;
        if (data.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B)
        {
            using var compressed = new MemoryStream(data.ToArray(), writable: false);
            using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
            using var plain = new MemoryStream();
            gzip.CopyTo(plain);
            payload = plain.ToArray();
        }

        NativeArtifact? artifact;
        try
        {
            artifact = JsonSerializer.Deserialize<NativeArtifact>(payload, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new NativeFormatException("The native pack is not valid JSON.", ex);
        }

        if (artifact is null)
            throw new NativeFormatException("The native pack has no root object.");

        if (artifact.FormatVersion != NativeArtifact.CurrentFormatVersion)
        {
            throw new NativeFormatException(
                $"Native pack format {artifact.FormatVersion} is not supported; expected {NativeArtifact.CurrentFormatVersion}.");
        }

        artifact.Sheets ??= new Dictionary<string, NativeSheet>(StringComparer.Ordinal);

        foreach (var (name, sheet) in artifact.Sheets)
        {
            if (sheet is null)
                throw new NativeFormatException($"Sheet {name} is null.");
            if (sheet.Columns is null || sheet.Rows is null)
                throw new NativeFormatException($"Sheet {name} is missing its columns or rows.");
        }

        return artifact;
    }

    /// <summary>Writes a gzipped pack. The file is replaced only after the new one is complete.</summary>
    public static void SaveFile(string path, NativeArtifact artifact)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temporary = path + ".tmp";
        try
        {
            using (var file = File.Create(temporary))
            using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
            {
                JsonSerializer.Serialize(gzip, artifact, JsonOptions);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    /// <summary>A stable content hash for a cache key.</summary>
    public static string ComputeHash(ReadOnlySpan<byte> data)
        => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}
