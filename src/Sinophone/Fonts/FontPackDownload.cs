using System.IO.Compression;

namespace Sinophone.Fonts;

/// <summary>
/// Downloads the Sinophone CJK font pack from the plugin's own release and imports it.
/// </summary>
/// <remarks>
/// The pack is built from Source Han Sans under the SIL Open Font License. The release zip carries
/// the license next to the .ttmp2, and the import copies it into the pack folder. The plugin still
/// ships no font data in its DLL.
/// </remarks>
public static class FontPackDownload
{
    private const string ReleaseBase = "https://github.com/raydenhui/Sinophone/releases/download/font";

    private static readonly HttpClient Http = CreateClient();

    /// <summary>The SIL Open Font License text shown in the browser.</summary>
    public const string LicenseUrl = "https://github.com/raydenhui/Sinophone/blob/main/tools/fontpack/LICENSE-SourceHanSans.txt";

    /// <summary>The unified Source Han Sans TC font pack covering Traditional and Simplified Chinese.</summary>
    public const string PackUrl = ReleaseBase + "/SinophoneCJK.zip";

    private static readonly TimeSpan[] TransientRetryDelays = [TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1500)];

    public static Task<FontPackImport> DownloadAndImportAsync(
        FontPackStore packs,
        Action<float>? progress = null,
        CancellationToken cancellationToken = default)
        => DownloadAndImportAsync(packs, Http, progress, cancellationToken, retryDelay: null);

    internal static async Task<FontPackImport> DownloadAndImportAsync(
        FontPackStore packs,
        HttpClient client,
        Action<float>? progress = null,
        CancellationToken cancellationToken = default,
        Func<TimeSpan, CancellationToken, Task>? retryDelay = null)
    {
        var work = Path.Combine(packs.Root, ".download-" + Guid.NewGuid().ToString("N"));
        packs.PruneStaleTempDirectories(keepDirectory: work);

        try
        {
            Directory.CreateDirectory(work);
            var zipPath = Path.Combine(work, "pack.zip");
            await DownloadAsync(
                client,
                PackUrl,
                zipPath,
                progress,
                retryDelay ?? Task.Delay,
                cancellationToken).ConfigureAwait(false);

            string? ttmpPath = null;
            string? licensePath = null;

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(entry.FullName);
                    if (name.EndsWith(".ttmp2", StringComparison.OrdinalIgnoreCase))
                    {
                        ttmpPath = Path.Combine(work, name);
                        entry.ExtractToFile(ttmpPath, overwrite: true);
                    }
                    else if (string.Equals(name, "LICENSE-SourceHanSans.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        licensePath = Path.Combine(work, name);
                        entry.ExtractToFile(licensePath, overwrite: true);
                    }
                }
            }

            if (ttmpPath is null)
                return FontPackImport.Failure("The downloaded font pack has no .ttmp2 file.");

            cancellationToken.ThrowIfCancellationRequested();
            var result = packs.Import(ttmpPath);
            if (result is { Success: true, Pack: not null } && licensePath is not null)
            {
                var folder = packs.GetFolder(result.Pack.Id);
                if (folder is not null)
                {
                    File.Copy(
                        licensePath,
                        Path.Combine(folder, "LICENSE-SourceHanSans.txt"),
                        overwrite: true);
                }
            }

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return FontPackImport.Failure("Font pack download cancelled.");
        }
        catch (Exception ex)
        {
            return FontPackImport.Failure($"Could not download the font pack ({ex.Message}).");
        }
        finally
        {
            try
            {
                if (Directory.Exists(work))
                    Directory.Delete(work, recursive: true);
            }
            catch
            {
                // A file still in use is cleaned up on the next download.
            }
        }
    }

    private static async Task DownloadAsync(
        HttpClient client,
        string url,
        string destination,
        Action<float>? progress,
        Func<TimeSpan, CancellationToken, Task> retryDelay,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
                if ((int)response.StatusCode >= 500 && attempt < TransientRetryDelays.Length)
                {
                    await retryDelay(TransientRetryDelays[attempt], cancellationToken).ConfigureAwait(false);
                    continue;
                }

                response.EnsureSuccessStatusCode();

                var total = response.Content.Headers.ContentLength ?? -1;
                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var output = File.Create(destination);

                var buffer = new byte[1 << 20];
                long read = 0;
                int count;
                while ((count = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    read += count;
                    if (total > 0)
                        progress?.Invoke(Math.Clamp((float)read / total, 0f, 1f));
                }

                return;
            }
            catch (HttpRequestException) when (attempt < TransientRetryDelays.Length)
            {
                await retryDelay(TransientRetryDelays[attempt], cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Sinophone/1.0");
        return client;
    }
}