using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// Shared helpers for gzipped translation artifacts and minimal in-memory
/// <see cref="TranslationStore"/> instances.
/// </summary>
internal static class ArtifactTestBuilder
{
    public static MemoryStream ToGzipStream(string json)
    {
        var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionMode.Compress, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            gzip.Write(bytes, 0, bytes.Length);
        }

        compressed.Position = 0;
        return compressed;
    }

    public static TranslationStore BuildStore(
        string json,
        IReadOnlyList<ISheetDescriptor>? sheets = null,
        FakePluginLog? log = null,
        ChineseVariant variant = ChineseVariant.Traditional,
        bool fallback = false)
    {
        var fakeLog = log ?? new FakePluginLog();
        var store = TranslationStore.Load(
            sheets ?? [],
            variant,
            fallback,
            _ => ToGzipStream(json),
            fakeLog);
        Assert.NotNull(store);
        return store!;
    }

    public static TranslationStore BuildSingleLineStore(
        string sheet,
        uint rowId,
        string english,
        string chinese,
        string field = "Text",
        bool isName = false,
        FakePluginLog? log = null)
    {
        var payload = JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "TC",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, Dictionary<string, Dictionary<string, string[]>>>
            {
                [sheet] = new()
                {
                    [rowId.ToString()] = new() { [field] = [chinese] },
                },
            },
        });
        var descriptor = new FakeSheetDescriptor(sheet, field, isName, new Dictionary<uint, string[]>
        {
            [rowId] = [english],
        });
        return BuildStore(payload, [descriptor], log);
    }
}
