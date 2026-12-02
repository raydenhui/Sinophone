using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Downloads and extracts the raw CN/TC Excel archive from ixion's latest release.
/// </summary>
/// <remarks>
/// This is the page-exact source. It is not GP's <c>rawexd</c> and does not use <c>export.py</c>;
/// ixion publishes the per-server SqPack files directly, weekly. On start the plugin checks the
/// latest asset for the selected variant and downloads it when it is newer than the installed
/// source. The download runs in the background; the text pack serves until it is ready.
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class NativeRawDataStore : IDisposable
{
    private const string ReleaseApi = "https://api.github.com/repos/thewakingsands/ixion/releases?per_page=100";
    private const string SqPackPrefix = "sqpack/ffxiv/0a0000.win32.";
    private const string VersionEntry = "ffxivgame.ver";

    private readonly Configuration _configuration;
    private readonly string _directory;
    private readonly PluginLog _log;
    private readonly HttpClient _http;
    private readonly object _gate = new();

    private Task<RawLoad>? _download;
    private string _version = string.Empty;
    private NativeRawPageSource? _source;
    private string _status = "Raw EXD source is not installed.";
    private string? _error;
    private float _progress;
    private DateTime _nextLocalCheck;
    private string _autoAttemptedForTarget = string.Empty;
    private string _autoCheckedVersion = string.Empty;
    private string _autoCheckedTarget = string.Empty;
    private bool _autoSuppressed;
    private ChineseVariant _variant;
    private bool _disposed;

    public NativeRawDataStore(Configuration configuration, string pluginConfigDirectory, IPluginLog log)
    {
        _configuration = configuration;
        _directory = Path.Combine(pluginConfigDirectory, "native", "raw");
        _log = new PluginLog(log, configuration, LogCategory.Data);
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Sinophone/native (+https://github.com/raydenhui/Sinophone)");
        _variant = configuration.Variant;
        _version = ReadInstalledVersion();
    }

    public NativeRawPageSource? Source => Volatile.Read(ref _source);

    public string Version => Volatile.Read(ref _version);

    public string Status => Volatile.Read(ref _status);

    public string? Error => Volatile.Read(ref _error);

    public float Progress => Volatile.Read(ref _progress);

    public bool IsBusy
    {
        get
        {
            lock (_gate)
                return _download is not null;
        }
    }

    public string Root => VariantRoot(_variant);

    /// <summary>True when the installed raw pages are for this target game version.</summary>
    public bool IsReadyFor(string targetVersion)
        => Source is not null
           && (string.Equals(Version, targetVersion, StringComparison.OrdinalIgnoreCase)
               || SameMajorMinor(Version, targetVersion));

    /// <summary>Starts the ixion download. The target version selects the exact release asset.</summary>
    public void StartDownload(string targetVersion)
    {
        if (_disposed || string.IsNullOrWhiteSpace(targetVersion))
            return;

        _autoSuppressed = false;
        lock (_gate)
        {
            if (_download is not null || IsReadyFor(targetVersion))
                return;

            _error = null;
            _progress = 0f;
            _status = $"Downloading raw EXD for {targetVersion}...";
            _download = Task.Run(() => Download(targetVersion, latest: false, _variant));
        }
    }

    /// <summary>
    /// Checks the latest ixion asset for the selected variant and downloads it when it is newer
    /// than the installed source. The target patch is not a ceiling: a source ahead of the game
    /// still supplies pages while their layouts match.
    /// </summary>
    public void EnsureAutomaticUpdate(string targetVersion)
    {
        if (_disposed || _autoSuppressed || string.IsNullOrWhiteSpace(targetVersion)
            || string.Equals(targetVersion, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var installed = Version;
        if (string.Equals(installed, _autoCheckedVersion, StringComparison.OrdinalIgnoreCase)
            && string.Equals(targetVersion, _autoCheckedTarget, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _autoCheckedVersion = installed;
        _autoCheckedTarget = targetVersion;

        lock (_gate)
        {
            if (_download is not null)
                return;

            var attempt = targetVersion + "|" + installed;
            if (string.Equals(_autoAttemptedForTarget, attempt, StringComparison.Ordinal))
                return;

            _autoAttemptedForTarget = attempt;
            _error = null;
            _progress = 0f;
            _status = $"Checking the latest raw EXD for target {targetVersion}...";
            _log.Info(
                "Raw EXD: installed source {Installed} is older than game {Target}; updating.",
                installed.Length == 0 ? "(none)" : installed,
                targetVersion);
            _download = Task.Run(() => Download(targetVersion, latest: true, _variant));
        }
    }

    /// <summary>Applies a finished download and loads a locally placed archive.</summary>
    public void Poll(string targetVersion)
    {
        if (_disposed)
            return;

        if (_variant != _configuration.Variant)
        {
            _variant = _configuration.Variant;
            DisposeSource();
            _version = ReadInstalledVersion();
            _autoAttemptedForTarget = string.Empty;
            _autoCheckedVersion = string.Empty;
            _autoCheckedTarget = string.Empty;
            _status = "Raw EXD source variant changed.";
        }

        RawLoad? result = null;
        lock (_gate)
        {
            if (_download is { IsCompleted: true })
            {
                result = _download.IsCompletedSuccessfully
                    ? _download.Result
                    : new RawLoad(null, string.Empty, _download.Exception?.GetBaseException().Message ?? "download failed");
                _download = null;
            }
        }

        // A variant switch during the download must not install the old variant's pages.
        if (result is not null && result.Variant != _variant)
            result = null;

        if (result is not null)
        {
            _progress = 1f;
            if (result.NoChange)
            {
                _error = null;
                _status = $"Raw EXD {result.Version} is already the latest available.";
                _autoAttemptedForTarget = targetVersion + "|" + result.Version;
                _autoCheckedVersion = result.Version;
                _autoCheckedTarget = targetVersion;
                if (Source is null)
                    _nextLocalCheck = DateTime.MinValue;
            }
            else if (result.Source is null)
            {
                if (result.Auto && Source is not null)
                {
                    // A failed update check must not hide a source that is already loaded.
                    _error = null;
                    _status = $"Raw EXD {Version} is ready. Latest check failed: {result.Error}";
                    _log.Warning("Raw EXD: latest check failed: {Error}", result.Error);
                }
                else
                {
                    _error = result.Error;
                    _status = $"Raw EXD download failed: {result.Error}";
                    _log.Warning("Raw EXD: {Error}", result.Error);
                }
            }
            else
            {
                DisposeSource();
                Volatile.Write(ref _source, result.Source);
                Volatile.Write(ref _version, result.Version);
                _error = null;
                _autoAttemptedForTarget = targetVersion + "|" + result.Version;
                _autoCheckedVersion = result.Version;
                _autoCheckedTarget = targetVersion;
                _status = string.Equals(result.Version, targetVersion, StringComparison.OrdinalIgnoreCase)
                    ? $"Raw EXD {result.Version} is ready."
                    : $"Raw EXD {result.Version} is installed for target {targetVersion}; each sheet is checked before use.";
                _log.Info("Raw EXD: {Status}", _status);
            }
        }

        // A user may have placed an extracted archive in the config folder. Check at most every
        // five seconds so a missing raw source does not touch version.txt every frame.
        if (Source is null && DateTime.UtcNow >= _nextLocalCheck)
        {
            _nextLocalCheck = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            if (IsInstalledFor(targetVersion))
                LoadLocal();
        }
    }

    /// <summary>Removes the installed raw archive. The text pack is left alone.</summary>
    public void Clear()
    {
        _autoSuppressed = true;
        DisposeSource();
        try
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex)
        {
            _error = ex.Message;
            return;
        }

        _version = string.Empty;
        _error = null;
        _status = "Raw EXD source removed.";
    }

    private void LoadLocal()
    {
        try
        {
            var root = VariantRoot(_variant);
            var installedVersion = ReadInstalledVersion();
            var source = new NativeRawPageSource(
                Path.Combine(root, "sqpack"),
                LanguageSuffix(_variant));
            DisposeSource();
            Volatile.Write(ref _source, source);
            Volatile.Write(ref _version, installedVersion);
            _error = null;
            _status = $"Raw EXD {installedVersion} is ready.";
            _log.Info("Raw EXD: loaded the local archive at {Root}.", root);
        }
        catch (Exception ex)
        {
            _error = ex.Message;
            _status = $"Raw EXD could not be loaded: {ex.Message}";
        }
    }

    private RawLoad Download(string targetVersion, bool latest, ChineseVariant variant)
    {
        var temporaryZip = Path.Combine(_directory, $"{variant}.zip");
        var temporaryRoot = Path.Combine(_directory, $"{variant}.tmp");

        try
        {
            Directory.CreateDirectory(_directory);
            var installedVersion = Version;
            var asset = FindAssetAsync(targetVersion, latest, variant).GetAwaiter().GetResult();
            if (asset is null)
                return new RawLoad(null, string.Empty, $"ixion has no raw archive for {targetVersion}.") { Auto = latest, Variant = variant };

            if (latest
                && installedVersion.Length > 0
                && !IsNewer(asset.Version, installedVersion)
                && RequiredFilesExist(variant))
            {
                return new RawLoad(null, installedVersion, string.Empty) { NoChange = true, Variant = variant };
            }

            _status = $"Downloading {asset.Name}...";
            using (var response = _http.GetAsync(
                       asset.Url,
                       HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
            {
                response.EnsureSuccessStatusCode();
                using var input = response.Content.ReadAsStream();
                using var output = File.Create(temporaryZip);
                input.CopyTo(output);
            }

            _status = "Extracting raw EXD files...";
            var sourceVersion = Extract(temporaryZip, temporaryRoot);

            var root = VariantRoot(variant);
            var backup = root + ".old";
            TryDeleteDirectory(backup);

            // Swap the new archive in only after it is complete. If the move fails, put the
            // old source back instead of leaving a loaded source with its files gone.
            if (Directory.Exists(root))
                Directory.Move(root, backup);

            try
            {
                Directory.Move(temporaryRoot, root);
                File.WriteAllText(Path.Combine(root, "version.txt"), sourceVersion);

                var source = new NativeRawPageSource(
                    Path.Combine(root, "sqpack"),
                    LanguageSuffix(variant));
                return new RawLoad(source, sourceVersion, string.Empty) { Variant = variant };
            }
            catch
            {
                if (Directory.Exists(root))
                    TryDeleteDirectory(root);
                if (Directory.Exists(backup))
                    Directory.Move(backup, root);
                throw;
            }
            finally
            {
                TryDeleteDirectory(backup);
            }
        }
        catch (Exception ex)
        {
            return new RawLoad(null, string.Empty, ex.Message) { Auto = latest, Variant = variant };
        }
        finally
        {
            TryDelete(temporaryZip);
            TryDeleteDirectory(temporaryRoot);
        }
    }

    private async Task<RawAsset?> FindAssetAsync(string targetVersion, bool latest, ChineseVariant variant)
    {
        using var response = await _http.GetAsync(ReleaseApi).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);

        var prefix = variant == ChineseVariant.Traditional ? "userjoy-" : "sdo-";
        var wanted = prefix + targetVersion + ".zip";
        RawAsset? latestAsset = null;
        RawAsset? exact = null;

        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (!release.TryGetProperty("assets", out var assets))
                continue;

            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? string.Empty;
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var version = name[prefix.Length..^4];
                var url = asset.GetProperty("browser_download_url").GetString();
                if (string.IsNullOrWhiteSpace(url))
                    continue;

                var candidate = new RawAsset(name, url, version);
                latestAsset ??= candidate;
                if (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase))
                    exact = candidate;
            }
        }

        // The releases API returns the newest release first, so the first matching asset is the
        // latest source. Manual download prefers the exact target asset when one exists.
        return latest ? latestAsset : exact ?? latestAsset;
    }

    private static string Extract(string zipPath, string directory)
    {
        Directory.CreateDirectory(directory);
        using var archive = ZipFile.OpenRead(zipPath);
        var found = 0;
        string? version = null;

        foreach (var entry in archive.Entries)
        {
            if (string.Equals(entry.FullName, VersionEntry, StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new StreamReader(entry.Open());
                version = reader.ReadToEnd().Trim();
                continue;
            }

            if (!entry.FullName.StartsWith(SqPackPrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var fileName = Path.GetFileName(entry.FullName);
            if (fileName is not ("0a0000.win32.dat0" or "0a0000.win32.index" or "0a0000.win32.index2"))
                continue;

            var target = Path.Combine(directory, "sqpack", "ffxiv", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
            found++;
        }

        if (string.IsNullOrWhiteSpace(version))
            throw new InvalidDataException("ixion archive has no ffxivgame.ver.");

        if (found != 3)
            throw new InvalidDataException($"ixion archive is missing the Excel SqPack files ({found}/3).");

        return version;
    }

    private bool IsInstalledFor(string targetVersion)
    {
        var installed = ReadInstalledVersion();
        return RequiredFilesExist()
               && (string.Equals(installed, targetVersion, StringComparison.OrdinalIgnoreCase)
                   || SameMajorMinor(installed, targetVersion));
    }

    private bool RequiredFilesExist(ChineseVariant? variant = null)
    {
        var directory = Path.Combine(VariantRoot(variant ?? _variant), "sqpack", "ffxiv");
        return File.Exists(Path.Combine(directory, "0a0000.win32.dat0"))
               && File.Exists(Path.Combine(directory, "0a0000.win32.index"))
               && File.Exists(Path.Combine(directory, "0a0000.win32.index2"));
    }

    private string ReadInstalledVersion()
    {
        var path = Path.Combine(VariantRoot(_variant), "version.txt");
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private string VariantRoot(ChineseVariant variant)
        => Path.Combine(_directory, variant == ChineseVariant.Traditional ? "tc" : "cn");

    private static string LanguageSuffix(ChineseVariant variant)
        => variant == ChineseVariant.Traditional ? "tc" : "chs";

    private void DisposeSource()
    {
        var source = Interlocked.Exchange(ref _source, null);
        source?.Dispose();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        lock (_gate)
        {
            _download = null;
        }

        DisposeSource();
        _http.Dispose();
    }

    internal static bool IsNewer(string source, string target)
    {
        var sourceParts = source.Split('.');
        var targetParts = target.Split('.');
        var count = Math.Max(sourceParts.Length, targetParts.Length);

        for (var i = 0; i < count; i++)
        {
            var sourcePart = i < sourceParts.Length && int.TryParse(sourceParts[i], out var parsed) ? parsed : 0;
            var targetPart = i < targetParts.Length && int.TryParse(targetParts[i], out parsed) ? parsed : 0;
            if (sourcePart != targetPart)
                return sourcePart > targetPart;
        }

        return false;
    }

    private static bool SameMajorMinor(string source, string target)
    {
        var sourceParts = source.Split('.');
        var targetParts = target.Split('.');
        return sourceParts.Length >= 2
               && targetParts.Length >= 2
               && string.Equals(sourceParts[0], targetParts[0], StringComparison.OrdinalIgnoreCase)
               && string.Equals(sourceParts[1], targetParts[1], StringComparison.OrdinalIgnoreCase);
    }

    private sealed record RawAsset(string Name, string Url, string Version);

    private sealed record RawLoad(NativeRawPageSource? Source, string Version, string Error)
    {
        public bool NoChange { get; init; }

        public bool Auto { get; init; }

        public ChineseVariant Variant { get; init; }
    }
}
