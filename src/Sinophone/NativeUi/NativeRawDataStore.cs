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
    private const string ManifestUrl = "https://github.com/raydenhui/Sinophone/releases/download/data/manifest.json";
    private const string ReleaseApi = "https://api.github.com/repos/thewakingsands/ixion/releases?per_page=20";
    private const string SqPackPrefix = "sqpack/ffxiv/0a0000.win32.";
    private const string VersionEntry = "ffxivgame.ver";

    private static readonly TimeSpan MetadataRequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan[] TransientRetryDelays = [TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1500)];

    private readonly Configuration _configuration;
    private readonly string _directory;
    private readonly PluginLog _log;
    private readonly HttpClient _http;
    private readonly Func<TimeSpan, CancellationToken, Task> _retryDelay;
    private readonly TimeSpan _metadataTimeout;
    private readonly object _gate = new();
    private readonly object _swapGate = new();

    private Task<RawLoad>? _download;
    private Task<RawLoad>? _fallbackDownload;
    private Task<CheckResult>? _checkTask;
    private CancellationTokenSource? _cts;
    private string _version = string.Empty;
    private string _fallbackVersion = string.Empty;
    private NativeRawPageSource? _source;
    private NativeRawPageSource? _fallbackSource;
    private string _status = "Translation data (ixion) is not installed.";
    private string? _error;
    private float _primaryProgress;
    private float _fallbackProgress;
    private bool _hasUpdate;
    private int _reloadRequested;
    private DateTime _nextLocalCheck;
    private DateTime _nextFallbackLocalCheck;
    private DateTime _nextMissingFileCheck;
    private string _autoAttemptedForTarget = string.Empty;
    private string _autoCheckedVersion = string.Empty;
    private string _autoCheckedTarget = string.Empty;
    private string _fallbackAutoAttemptedForTarget = string.Empty;
    private string _fallbackAutoCheckedVersion = string.Empty;
    private string _fallbackAutoCheckedTarget = string.Empty;
    private bool _autoSuppressed;
    private int _variant;
    private volatile bool _disposed;

    public NativeRawDataStore(Configuration configuration, string pluginConfigDirectory, IPluginLog log)
        : this(configuration, pluginConfigDirectory, log, httpHandler: null, retryDelay: null, metadataTimeout: null)
    {
    }

    internal NativeRawDataStore(
        Configuration configuration,
        string pluginConfigDirectory,
        IPluginLog log,
        HttpMessageHandler? httpHandler,
        Func<TimeSpan, CancellationToken, Task>? retryDelay = null,
        TimeSpan? metadataTimeout = null)
    {
        _configuration = configuration;
        _directory = Path.Combine(pluginConfigDirectory, "native", "raw");
        _log = new PluginLog(log, configuration, LogCategory.Data);
        _retryDelay = retryDelay ?? Task.Delay;
        _metadataTimeout = metadataTimeout ?? MetadataRequestTimeout;
        _http = httpHandler is null
            ? new HttpClient { Timeout = TimeSpan.FromMinutes(5) }
            : new HttpClient(httpHandler, disposeHandler: true) { Timeout = TimeSpan.FromMinutes(5) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Sinophone/native (+https://github.com/raydenhui/Sinophone)");
        var initialVariant = configuration.Variant;
        Volatile.Write(ref _variant, (int)initialVariant);
        _version = ReadInstalledVersion(initialVariant);
        _fallbackVersion = ReadInstalledVersion(OppositeVariant(initialVariant));
    }

    private ChineseVariant CurrentVariant
    {
        get => (ChineseVariant)Volatile.Read(ref _variant);
        set => Volatile.Write(ref _variant, (int)value);
    }

    public NativeRawPageSource? Source => Volatile.Read(ref _source);

    public NativeRawPageSource? FallbackSource => Volatile.Read(ref _fallbackSource);

    public string Version => Volatile.Read(ref _version);

    public string FallbackVersion => Volatile.Read(ref _fallbackVersion);

    public string Status => Volatile.Read(ref _status);

    public string? Error => Volatile.Read(ref _error);

    public float Progress
    {
        get
        {
            var primary = Volatile.Read(ref _primaryProgress);
            if (primary > 0f)
                return primary;

            lock (_gate)
            {
                if (_download is not null)
                    return primary;
                if (_fallbackDownload is not null)
                    return Volatile.Read(ref _fallbackProgress);
            }

            var fallback = Volatile.Read(ref _fallbackProgress);
            return fallback > 0f ? fallback : primary;
        }
    }

    internal float PrimaryProgress => Volatile.Read(ref _primaryProgress);

    internal float FallbackProgress => Volatile.Read(ref _fallbackProgress);

    public bool HasUpdate => Volatile.Read(ref _hasUpdate);

    public bool IsReady => Source is not null;

    public bool IsBusy
    {
        get
        {
            lock (_gate)
                return _download is not null || _fallbackDownload is not null || _checkTask is not null;
        }
    }

    public string Root => VariantRoot(CurrentVariant);

    public string DirectoryPath => _directory;

    public bool HasVariant(ChineseVariant variant) => RequiredFilesExist(variant);

    public string? SqPackDirectory(ChineseVariant variant)
    {
        if (!RequiredFilesExist(variant))
            return null;

        var sqpack = Path.Combine(VariantRoot(variant), "sqpack");
        return Directory.Exists(sqpack) ? sqpack : null;
    }

    public string VersionFor(ChineseVariant variant) => ReadInstalledVersion(variant);

    public bool IsMissingRequiredFile()
    {
        var variant = CurrentVariant;
        return !RequiredFilesExist(variant)
               || ((_configuration.UseFallbackVariant || _configuration.DownloadBothVariants)
                   && !RequiredFilesExist(OppositeVariant(variant)));
    }

    /// <summary>
    /// Synchronously opens raw EXD SqPack handles already present on disk so startup index loading
    /// does not have to wait for the periodic timer tick.
    /// </summary>
    public void OpenInstalledSync(string targetVersion)
    {
        if (_disposed)
            return;

        var variant = CurrentVariant;
        if (Source is null && RequiredFilesExist(variant))
        {
            var ver = ReadInstalledVersion(variant);
            if (ver.Length > 0)
            {
                try
                {
                    var source = new NativeRawPageSource(
                        Path.Combine(VariantRoot(variant), "sqpack"),
                        LanguageSuffix(variant));
                    Volatile.Write(ref _source, source);
                    Volatile.Write(ref _version, ver);
                }
                catch (Exception ex)
                {
                    _log.Warning(ex, "Failed to open installed {Variant} raw EXDs.", variant);
                }
            }
        }

        var fallbackVariant = OppositeVariant(variant);
        if (_configuration.UseFallbackVariant && FallbackSource is null && RequiredFilesExist(fallbackVariant))
        {
            var fbVer = ReadInstalledVersion(fallbackVariant);
            if (fbVer.Length > 0)
            {
                try
                {
                    var fbSource = new NativeRawPageSource(
                        Path.Combine(VariantRoot(fallbackVariant), "sqpack"),
                        LanguageSuffix(fallbackVariant));
                    Volatile.Write(ref _fallbackSource, fbSource);
                    Volatile.Write(ref _fallbackVersion, fbVer);
                }
                catch (Exception ex)
                {
                    _log.Warning(ex, "Failed to open installed fallback {Variant} raw EXDs.", fallbackVariant);
                }
            }
        }

        if (Source is not null || FallbackSource is not null)
            RefreshReadyStatus(targetVersion);
    }

    public bool ConsumeReloadRequest()
        => Interlocked.Exchange(ref _reloadRequested, 0) != 0;

    /// <summary>
    /// Identifies the installed ixion archive on disk for cache invalidation.
    /// </summary>
    public string SourceIdentity(ChineseVariant variant)
    {
        if (!RequiredFilesExist(variant))
            return "missing";

        var dat0 = Path.Combine(VariantRoot(variant), "sqpack", "ffxiv", "0a0000.win32.dat0");
        try
        {
            var info = new FileInfo(dat0);
            if (!info.Exists)
                return "missing";

            var version = ReadInstalledVersion(variant);
            return $"{version}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        }
        catch (Exception)
        {
            return "missing";
        }
    }

    /// <summary>True when the installed raw pages are for this target game version.</summary>
    public bool IsReadyFor(string targetVersion)
        => Source is not null
           && (string.Equals(Version, targetVersion, StringComparison.OrdinalIgnoreCase)
               || SameMajorMinor(Version, targetVersion));

    /// <summary>True when a compatible raw archive is present on disk, even before async load finishes.</summary>
    public bool IsInstalledReadyFor(string targetVersion)
        => IsInstalledFor(targetVersion, CurrentVariant);

    /// <summary>
    /// True when the fallback variant's raw pages are loaded. Every sheet is still checked for
    /// EXH layout compatibility before use, so minor date differences between CN and TC are safe.
    /// </summary>
    public bool IsFallbackReady() => _configuration.UseFallbackVariant && FallbackSource is not null;

    /// <summary>True when a fallback raw archive is present on disk, even before async load finishes.</summary>
    public bool IsFallbackInstalledReady()
    {
        var fallbackVariant = OppositeVariant(CurrentVariant);
        return _configuration.UseFallbackVariant
               && RequiredFilesExist(fallbackVariant)
               && ReadInstalledVersion(fallbackVariant).Length > 0;
    }

    /// <summary>Starts the ixion download. Downloads both variants when fallback or DownloadBothVariants is enabled.</summary>
    public void StartDownload(string targetVersion)
    {
        if (_disposed)
            return;

        var effectiveTarget = string.IsNullOrWhiteSpace(targetVersion) ? "latest" : targetVersion;
        _autoSuppressed = false;
        var primaryVariant = CurrentVariant;
        var fallbackVariant = OppositeVariant(primaryVariant);
        var wantFallback = _configuration.UseFallbackVariant || _configuration.DownloadBothVariants;

        lock (_gate)
        {
            var token = EnsureCts().Token;
            if (_download is null)
            {
                _error = null;
                Volatile.Write(ref _primaryProgress, 0f);
                _status = "Downloading ixion translation data...";
                var installed = Version;
                _download = Task.Run(() => DownloadAsync(effectiveTarget, latest: true, auto: false, primaryVariant, installed, isFallback: false, token), token);
            }

            if (wantFallback && _fallbackDownload is null)
            {
                _error = null;
                Volatile.Write(ref _fallbackProgress, 0f);
                var fallbackInstalled = FallbackVersion;
                _fallbackDownload = Task.Run(() => DownloadAsync(effectiveTarget, latest: true, auto: false, fallbackVariant, fallbackInstalled, isFallback: true, token), token);
            }
        }
    }

    public void StartCheck(string targetVersion)
    {
        if (_disposed)
            return;

        var variant = CurrentVariant;
        var installed = Version;
        lock (_gate)
        {
            if (IsBusy)
                return;

            var token = EnsureCts().Token;
            _error = null;
            _status = "Checking for ixion data updates...";
            _checkTask = Task.Run(() => CheckLatestAsync(targetVersion, variant, installed, token), token);
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            _download = null;
            _fallbackDownload = null;
            _checkTask = null;
        }

        Volatile.Write(ref _primaryProgress, 0f);
        Volatile.Write(ref _fallbackProgress, 0f);
        Volatile.Write(ref _status, "Download cancelled.");
    }

    /// <summary>
    /// Checks the latest ixion asset for the selected variant (and the fallback variant when
    /// fallback or download-both is enabled) and downloads it when newer than the installed source.
    /// </summary>
    public void EnsureAutomaticUpdate(string targetVersion)
    {
        if (_disposed || _autoSuppressed || string.IsNullOrWhiteSpace(targetVersion)
            || string.Equals(targetVersion, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var variant = CurrentVariant;
        if (!_configuration.CheckForDataUpdates)
        {
            var primaryLoaded = Source is not null;
            var wantFallback = _configuration.UseFallbackVariant || _configuration.DownloadBothVariants;
            var fallbackLoaded = !wantFallback || FallbackSource is not null;
            if (primaryLoaded && fallbackLoaded)
                return;

            if (DateTime.UtcNow < _nextMissingFileCheck)
                return;

            _nextMissingFileCheck = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            if (!primaryLoaded && !RequiredFilesExist(variant))
                EnsureVariantAutomaticUpdate(targetVersion, isFallback: false);
            if (wantFallback && !fallbackLoaded && !RequiredFilesExist(OppositeVariant(variant)))
                EnsureVariantAutomaticUpdate(targetVersion, isFallback: true);
            return;
        }

        EnsureVariantAutomaticUpdate(targetVersion, isFallback: false);
        if (_configuration.UseFallbackVariant || _configuration.DownloadBothVariants)
            EnsureVariantAutomaticUpdate(targetVersion, isFallback: true);
    }

    private void EnsureVariantAutomaticUpdate(string targetVersion, bool isFallback)
    {
        var current = CurrentVariant;
        var variant = isFallback ? OppositeVariant(current) : current;
        var installed = isFallback ? FallbackVersion : Version;
        var checkedVersion = isFallback ? _fallbackAutoCheckedVersion : _autoCheckedVersion;
        var checkedTarget = isFallback ? _fallbackAutoCheckedTarget : _autoCheckedTarget;

        if (string.Equals(installed, checkedVersion, StringComparison.OrdinalIgnoreCase)
            && string.Equals(targetVersion, checkedTarget, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (isFallback)
        {
            _fallbackAutoCheckedVersion = installed;
            _fallbackAutoCheckedTarget = targetVersion;
        }
        else
        {
            _autoCheckedVersion = installed;
            _autoCheckedTarget = targetVersion;
        }

        lock (_gate)
        {
            if (isFallback ? _fallbackDownload is not null : _download is not null)
                return;

            var attempt = targetVersion + "|" + installed;
            var lastAttempt = isFallback ? _fallbackAutoAttemptedForTarget : _autoAttemptedForTarget;
            if (string.Equals(lastAttempt, attempt, StringComparison.Ordinal))
                return;

            if (isFallback)
                _fallbackAutoAttemptedForTarget = attempt;
            else
                _autoAttemptedForTarget = attempt;

            _error = null;
            if (isFallback)
                Volatile.Write(ref _fallbackProgress, 0f);
            else
                Volatile.Write(ref _primaryProgress, 0f);

            if (!isFallback || _download is null)
            {
                _status = isFallback
                    ? $"Checking the latest fallback raw EXD ({variant})..."
                    : $"Checking the latest raw EXD for target {targetVersion}...";
            }

            _log.Info(
                "Raw EXD ({Role}): installed {Variant} source {Installed}; checking latest for game {Target}.",
                isFallback ? "fallback" : "primary",
                variant,
                installed.Length == 0 ? "(none)" : installed,
                targetVersion);

            var token = EnsureCts().Token;
            var task = Task.Run(() => DownloadAsync(targetVersion, latest: true, auto: true, variant, installed, isFallback, token), token);
            if (isFallback)
                _fallbackDownload = task;
            else
                _download = task;
        }
    }

    private CancellationTokenSource EnsureCts()
    {
        _cts ??= new CancellationTokenSource();
        return _cts;
    }

    /// <summary>Applies finished downloads and loads locally placed archives.</summary>
    public void Poll(string targetVersion)
    {
        if (_disposed)
            return;

        var variant = CurrentVariant;
        if (variant != _configuration.Variant)
        {
            variant = _configuration.Variant;
            CurrentVariant = variant;
            DisposeSourceAsync();
            DisposeFallbackSourceAsync();
            _version = ReadInstalledVersion(variant);
            _fallbackVersion = ReadInstalledVersion(OppositeVariant(variant));
            _autoAttemptedForTarget = string.Empty;
            _autoCheckedVersion = string.Empty;
            _autoCheckedTarget = string.Empty;
            _fallbackAutoAttemptedForTarget = string.Empty;
            _fallbackAutoCheckedVersion = string.Empty;
            _fallbackAutoCheckedTarget = string.Empty;
            _nextLocalCheck = DateTime.MinValue;
            _nextFallbackLocalCheck = DateTime.MinValue;
            _nextMissingFileCheck = DateTime.MinValue;
            _status = "Raw EXD source variant changed.";
        }

        if (!_configuration.UseFallbackVariant && FallbackSource is not null)
        {
            DisposeFallbackSourceAsync();
            Volatile.Write(ref _fallbackVersion, string.Empty);
            _nextFallbackLocalCheck = DateTime.MinValue;
            _nextMissingFileCheck = DateTime.MinValue;
            RefreshReadyStatus(targetVersion);
        }

        RawLoad? result = null;
        RawLoad? fallbackResult = null;
        CheckResult? checkResult = null;
        lock (_gate)
        {
            if (_checkTask is { IsCompleted: true })
            {
                checkResult = _checkTask.IsCompletedSuccessfully
                    ? _checkTask.Result
                    : new CheckResult(false, string.Empty, _checkTask.Exception?.GetBaseException().Message ?? "check failed");
                _checkTask = null;
            }

            if (_download is { IsCompleted: true })
            {
                result = _download.IsCompletedSuccessfully
                    ? _download.Result
                    : new RawLoad(null, string.Empty, _download.Exception?.GetBaseException().Message ?? "download failed") { Variant = variant };
                _download = null;
            }

            if (_fallbackDownload is { IsCompleted: true })
            {
                var fbVariant = OppositeVariant(variant);
                fallbackResult = _fallbackDownload.IsCompletedSuccessfully
                    ? _fallbackDownload.Result
                    : new RawLoad(null, string.Empty, _fallbackDownload.Exception?.GetBaseException().Message ?? "download failed") { Variant = fbVariant };
                _fallbackDownload = null;
            }
        }

        if (checkResult is not null)
        {
            if (checkResult.Error is not null)
            {
                Volatile.Write(ref _error, checkResult.Error);
                Volatile.Write(ref _status, $"Update check failed: {checkResult.Error}");
            }
            else
            {
                Volatile.Write(ref _hasUpdate, checkResult.HasUpdate);
                Volatile.Write(ref _error, null);
                Volatile.Write(ref _status, checkResult.HasUpdate
                    ? $"New ixion data available ({checkResult.RemoteVersion})."
                    : Version.Length > 0
                        ? $"ixion data {Version} is up to date."
                        : "Up to date check complete.");
            }
        }

        // A variant switch during the download must not install the old variant's pages.
        if (result is not null && result.Variant != variant)
        {
            DisposeAsync(result.Source);
            result = null;
        }

        if (fallbackResult is not null && (fallbackResult.Variant != OppositeVariant(variant) || !_configuration.UseFallbackVariant))
        {
            DisposeAsync(fallbackResult.Source);
            fallbackResult = null;
        }

        if (result is not null)
            ApplyPrimaryResult(result, targetVersion);

        if (fallbackResult is not null)
            ApplyFallbackResult(fallbackResult, targetVersion);

        // A user may have placed an extracted archive in the config folder. Check at most every
        // five seconds and load the Lumina SqPack archive on a worker task instead of the game thread.
        if (Source is null && DateTime.UtcNow >= _nextLocalCheck)
        {
            _nextLocalCheck = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            if (RequiredFilesExist(variant) && ReadInstalledVersion(variant).Length > 0)
                StartLocalLoad(variant, isFallback: false);
        }

        if (_configuration.UseFallbackVariant && FallbackSource is null && DateTime.UtcNow >= _nextFallbackLocalCheck)
        {
            _nextFallbackLocalCheck = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            var fallbackVariant = OppositeVariant(variant);
            if (RequiredFilesExist(fallbackVariant) && ReadInstalledVersion(fallbackVariant).Length > 0)
                StartLocalLoad(fallbackVariant, isFallback: true);
        }
    }

    private void ApplyPrimaryResult(RawLoad result, string targetVersion)
    {
        Volatile.Write(ref _primaryProgress, 1f);
        if (result.NoChange)
        {
            _error = null;
            _autoAttemptedForTarget = targetVersion + "|" + result.Version;
            _autoCheckedVersion = result.Version;
            _autoCheckedTarget = targetVersion;
            if (Source is null)
                _nextLocalCheck = DateTime.MinValue;
            RefreshReadyStatus(targetVersion, $"Raw EXD {result.Version} is already the latest available.");
            return;
        }

        if (result.Source is null)
        {
            if (result.Auto && Source is not null)
            {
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

            return;
        }

        DisposeSourceAsync();
        Volatile.Write(ref _source, result.Source);
        Volatile.Write(ref _version, result.Version);
        Volatile.Write(ref _error, null);
        Volatile.Write(ref _hasUpdate, false);
        if (!result.LocalOnly)
        {
            _autoAttemptedForTarget = targetVersion + "|" + result.Version;
            _autoCheckedVersion = result.Version;
            _autoCheckedTarget = targetVersion;
            Interlocked.Exchange(ref _reloadRequested, 1);
        }
        RefreshReadyStatus(targetVersion);
        _log.Info("Raw EXD: {Status}", _status);
    }

    private void ApplyFallbackResult(RawLoad result, string targetVersion)
    {
        Volatile.Write(ref _fallbackProgress, 1f);
        if (result.NoChange)
        {
            _fallbackAutoAttemptedForTarget = targetVersion + "|" + result.Version;
            _fallbackAutoCheckedVersion = result.Version;
            _fallbackAutoCheckedTarget = targetVersion;
            if (FallbackSource is null)
                _nextFallbackLocalCheck = DateTime.MinValue;
            RefreshReadyStatus(targetVersion);
            return;
        }

        if (result.Source is null)
        {
            _log.Warning("Raw EXD (fallback): {Error}", result.Error);
            if (Source is null)
                _status = $"Fallback raw EXD download failed: {result.Error}";
            return;
        }

        DisposeFallbackSourceAsync();
        Volatile.Write(ref _fallbackSource, result.Source);
        Volatile.Write(ref _fallbackVersion, result.Version);
        if (!result.LocalOnly)
        {
            _fallbackAutoAttemptedForTarget = targetVersion + "|" + result.Version;
            _fallbackAutoCheckedVersion = result.Version;
            _fallbackAutoCheckedTarget = targetVersion;
            Interlocked.Exchange(ref _reloadRequested, 1);
        }
        RefreshReadyStatus(targetVersion);
        _log.Info("Raw EXD (fallback): {Version} is ready.", result.Version);
    }

    private void RefreshReadyStatus(string targetVersion, string? fallbackMessage = null)
    {
        var primary = Version;
        var fallback = _configuration.UseFallbackVariant && FallbackSource is not null
            ? FallbackVersion
            : string.Empty;

        if (Source is not null)
        {
            var baseStatus = string.Equals(primary, targetVersion, StringComparison.OrdinalIgnoreCase)
                ? $"Raw EXD {primary} is ready."
                : $"Raw EXD {primary} is installed for target {targetVersion}; each sheet is checked before use.";
            _status = fallback.Length > 0
                ? $"{baseStatus} Fallback raw EXD {fallback} is ready."
                : baseStatus;
            return;
        }

        if (fallback.Length > 0)
        {
            _status = $"Fallback raw EXD {fallback} is ready.";
            return;
        }

        if (fallbackMessage is not null)
            _status = fallbackMessage;
    }

    /// <summary>Removes the installed raw archives. The text pack is left alone.</summary>
    public void Clear()
    {
        _autoSuppressed = true;
        Cancel();
        DisposeSourceAsync();
        DisposeFallbackSourceAsync();
        if (!NativePagePool.MoveAsideAndDeleteAsync(_directory))
        {
            _error = "Raw EXD files are in use and could not be removed.";
            return;
        }

        _version = string.Empty;
        _fallbackVersion = string.Empty;
        _nextMissingFileCheck = DateTime.MinValue;
        _error = null;
        _status = "Raw EXD source removed.";
    }

    private void StartLocalLoad(ChineseVariant variant, bool isFallback)
    {
        lock (_gate)
        {
            if (isFallback ? _fallbackDownload is not null : _download is not null)
                return;

            var task = Task.Run(() => LoadLocalWorker(variant));
            if (isFallback)
                _fallbackDownload = task;
            else
                _download = task;
        }
    }

    private RawLoad LoadLocalWorker(ChineseVariant variant)
    {
        try
        {
            var root = VariantRoot(variant);
            var installedVersion = ReadInstalledVersion(variant);
            var source = new NativeRawPageSource(
                Path.Combine(root, "sqpack"),
                LanguageSuffix(variant));
            if (_disposed)
            {
                source.Dispose();
                return new RawLoad(null, string.Empty, "Store disposed.") { Variant = variant, LocalOnly = true };
            }

            return new RawLoad(source, installedVersion, string.Empty)
            {
                Variant = variant,
                LocalOnly = true,
            };
        }
        catch (Exception ex)
        {
            return new RawLoad(null, string.Empty, ex.Message)
            {
                Variant = variant,
                LocalOnly = true,
            };
        }
    }

    private async Task<RawLoad> DownloadAsync(
        string targetVersion,
        bool latest,
        bool auto,
        ChineseVariant variant,
        string installedVersion,
        bool isFallback,
        CancellationToken cancellationToken)
    {
        var tokenId = Guid.NewGuid().ToString("N");
        var temporaryZip = Path.Combine(_directory, $"{variant}.{tokenId}.zip");
        var temporaryRoot = Path.Combine(_directory, $"{variant}.{tokenId}.tmp");

        try
        {
            Directory.CreateDirectory(_directory);
            var asset = await FindAssetAsync(targetVersion, latest, variant, cancellationToken).ConfigureAwait(false);
            if (asset is null)
                return new RawLoad(null, string.Empty, $"ixion has no raw archive for {targetVersion}.") { Auto = auto, Variant = variant };

            if (latest
                && installedVersion.Length > 0
                && !IsNewer(asset.Version, installedVersion)
                && RequiredFilesExist(variant))
            {
                return new RawLoad(null, installedVersion, string.Empty) { NoChange = true, Variant = variant };
            }

            Volatile.Write(ref _status, $"Downloading {asset.Name}...");
            using (var response = await _http.GetAsync(
                       asset.Url,
                       HttpCompletionOption.ResponseHeadersRead,
                       cancellationToken).ConfigureAwait(false))
            {
                EnsureSuccessOrRateLimitMessage(response);
                var totalBytes = response.Content.Headers.ContentLength ?? -1L;
                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var output = File.Create(temporaryZip);
                var buffer = new byte[81920];
                long readTotal = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    readTotal += read;
                    if (totalBytes > 0)
                    {
                        var fraction = Math.Clamp((float)readTotal / totalBytes, 0f, 0.95f);
                        if (isFallback)
                            Volatile.Write(ref _fallbackProgress, fraction);
                        else
                            Volatile.Write(ref _primaryProgress, fraction);
                    }
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed)
                return new RawLoad(null, string.Empty, "Download cancelled.") { Auto = auto, Variant = variant };

            Volatile.Write(ref _status, "Extracting raw EXD files...");
            var sourceVersion = Extract(temporaryZip, temporaryRoot);

            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed)
                return new RawLoad(null, string.Empty, "Download cancelled.") { Auto = auto, Variant = variant };

            var root = VariantRoot(variant);
            var backup = $"{root}.{tokenId}.old";

            lock (_swapGate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_disposed)
                    return new RawLoad(null, string.Empty, "Download cancelled.") { Auto = auto, Variant = variant };

                TryDeleteDirectory(backup);

                // Release any live NativeRawPageSource for this variant before moving root so
                // Lumina's SqPackStreamPool closes open FileStreams (preventing Windows IOException).
                var releasedRole = ReleaseLiveSourceFor(variant);

                var movedExisting = false;
                var swapSucceeded = false;
                var rollbackSucceeded = false;
                if (Directory.Exists(root))
                {
                    Directory.Move(root, backup);
                    movedExisting = true;
                }

                try
                {
                    Directory.Move(temporaryRoot, root);
                    File.WriteAllText(Path.Combine(root, "version.txt"), sourceVersion);

                    var source = new NativeRawPageSource(
                        Path.Combine(root, "sqpack"),
                        LanguageSuffix(variant));

                    if (source.ListSheets().Count == 0)
                    {
                        source.Dispose();
                        throw new InvalidDataException("ixion archive has no readable exd/root.exl.");
                    }

                    if (cancellationToken.IsCancellationRequested || _disposed)
                    {
                        source.Dispose();
                        throw new OperationCanceledException("Download cancelled.", cancellationToken);
                    }

                    swapSucceeded = true;
                    return new RawLoad(source, sourceVersion, string.Empty) { Variant = variant };
                }
                catch
                {
                    if (Directory.Exists(root))
                        TryDeleteDirectory(root);
                    if (movedExisting && Directory.Exists(backup))
                    {
                        try
                        {
                            Directory.Move(backup, root);
                            rollbackSucceeded = true;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            _log.Warning(
                                ex,
                                "Raw EXD: swap and rollback failed; backup directory preserved at {BackupPath}.",
                                backup);
                        }
                    }

                    if (releasedRole != ReleasedSourceRole.None && !_disposed && (!movedExisting || rollbackSucceeded))
                        TryReopenReleasedSource(variant, releasedRole);

                    throw;
                }
                finally
                {
                    if (movedExisting)
                    {
                        if (swapSucceeded || rollbackSucceeded)
                        {
                            TryDeleteDirectory(backup);
                        }
                        else if (Directory.Exists(backup))
                        {
                            _log.Warning(
                                "Raw EXD: keeping backup directory at {BackupPath} because swap did not complete safely.",
                                backup);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            return new RawLoad(null, string.Empty, ex.Message) { Auto = auto, Variant = variant };
        }
        finally
        {
            TryDelete(temporaryZip);
            TryDeleteDirectory(temporaryRoot);
        }
    }

    private async Task<CheckResult> CheckLatestAsync(
        string targetVersion,
        ChineseVariant variant,
        string installedVersion,
        CancellationToken cancellationToken)
    {
        try
        {
            var asset = await FindAssetAsync(targetVersion, latest: true, variant, cancellationToken).ConfigureAwait(false);
            if (asset is null)
                return new CheckResult(false, string.Empty, "Could not resolve an ixion asset.");

            var hasUpdate = installedVersion.Length == 0
                            || !RequiredFilesExist(variant)
                            || IsNewer(asset.Version, installedVersion);
            return new CheckResult(hasUpdate, asset.Version, null);
        }
        catch (Exception ex)
        {
            return new CheckResult(false, string.Empty, ex.Message);
        }
    }

    private async Task<RawAsset?> FindAssetAsync(
        string targetVersion,
        bool latest,
        ChineseVariant variant,
        CancellationToken cancellationToken)
    {
        var manifestAsset = await TryFindFromManifestAsync(variant, cancellationToken).ConfigureAwait(false);
        if (manifestAsset is not null)
        {
            if (latest || string.Equals(manifestAsset.Version, targetVersion, StringComparison.OrdinalIgnoreCase))
                return manifestAsset;
        }

        try
        {
            using var response = await GetMetadataWithRetriesAsync(ReleaseApi, cancellationToken).ConfigureAwait(false);
            EnsureSuccessOrRateLimitMessage(response);
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var parsed = ParseGitHubReleasesAsset(stream, targetVersion, latest, variant);
            return parsed ?? manifestAsset;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception) when (manifestAsset is not null)
        {
            return manifestAsset;
        }
    }

    private async Task<RawAsset?> TryFindFromManifestAsync(ChineseVariant variant, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await GetMetadataWithRetriesAsync(ManifestUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return ParseManifestAsset(stream, variant);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Raw EXD: manifest lookup failed; falling back to GitHub releases API.");
            return null;
        }
    }

    private async Task<HttpResponseMessage> GetMetadataWithRetriesAsync(string url, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_metadataTimeout);

            try
            {
                var response = await _http.GetAsync(url, timeoutCts.Token).ConfigureAwait(false);
                if ((int)response.StatusCode >= 500 && attempt < TransientRetryDelays.Length)
                {
                    response.Dispose();
                    await _retryDelay(TransientRetryDelays[attempt], cancellationToken).ConfigureAwait(false);
                    continue;
                }

                return response;
            }
            catch (HttpRequestException) when (attempt < TransientRetryDelays.Length)
            {
                await _retryDelay(TransientRetryDelays[attempt], cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && attempt < TransientRetryDelays.Length)
            {
                await _retryDelay(TransientRetryDelays[attempt], cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static void EnsureSuccessOrRateLimitMessage(HttpResponseMessage response)
    {
        if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests)
        {
            throw new HttpRequestException(
                $"GitHub rate limit reached (HTTP {(int)response.StatusCode}). Please wait and try again later.",
                inner: null,
                statusCode: response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
    }

    internal static RawAsset? ParseGitHubReleasesAsset(
        Stream stream,
        string targetVersion,
        bool latest,
        ChineseVariant variant)
    {
        var prefix = variant == ChineseVariant.Traditional ? "userjoy-" : "sdo-";
        var wanted = prefix + targetVersion + ".zip";

        using var document = JsonDocument.Parse(stream);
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

        return latest ? latestAsset : (exact ?? latestAsset);
    }

    internal static RawAsset? ParseManifestAsset(Stream stream, ChineseVariant variant)
    {
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var versionProp = variant == ChineseVariant.Traditional ? "tcVersion" : "cnVersion";
        var urlProp = variant == ChineseVariant.Traditional ? "tcUrl" : "cnUrl";

        if (!root.TryGetProperty(versionProp, out var verElem)
            || !root.TryGetProperty(urlProp, out var urlElem))
        {
            return null;
        }

        var version = verElem.GetString();
        var url = urlElem.GetString();
        if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(url))
            return null;

        var prefix = variant == ChineseVariant.Traditional ? "userjoy-" : "sdo-";
        return new RawAsset($"{prefix}{version}.zip", url, version);
    }

    internal static string Extract(string zipPath, string directory)
    {
        Directory.CreateDirectory(directory);
        using var archive = ZipFile.OpenRead(zipPath);
        var extractedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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

            if (!extractedNames.Add(fileName))
                throw new InvalidDataException($"ixion archive contains duplicate SqPack entry: {fileName}.");

            var target = Path.Combine(directory, "sqpack", "ffxiv", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }

        if (string.IsNullOrWhiteSpace(version))
            throw new InvalidDataException("ixion archive has no ffxivgame.ver.");

        if (extractedNames.Count != 3)
            throw new InvalidDataException($"ixion archive is missing the Excel SqPack files ({extractedNames.Count}/3).");

        return version;
    }

    private bool IsInstalledFor(string targetVersion, ChineseVariant variant)
    {
        var installed = ReadInstalledVersion(variant);
        return RequiredFilesExist(variant)
               && (string.Equals(installed, targetVersion, StringComparison.OrdinalIgnoreCase)
                   || SameMajorMinor(installed, targetVersion));
    }

    private bool RequiredFilesExist(ChineseVariant? variant = null)
    {
        var directory = Path.Combine(VariantRoot(variant ?? CurrentVariant), "sqpack", "ffxiv");
        return File.Exists(Path.Combine(directory, "0a0000.win32.dat0"))
               && File.Exists(Path.Combine(directory, "0a0000.win32.index"))
               && File.Exists(Path.Combine(directory, "0a0000.win32.index2"));
    }

    private string ReadInstalledVersion(ChineseVariant variant)
    {
        var path = Path.Combine(VariantRoot(variant), "version.txt");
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

    internal static ChineseVariant OppositeVariant(ChineseVariant variant)
        => Data.TextLanguageHelpers.OppositeVariant(variant);

    private static string LanguageSuffix(ChineseVariant variant)
        => Data.TextLanguageHelpers.RawLanguageSuffix(variant);

    private void DisposeSource()
    {
        var source = Interlocked.Exchange(ref _source, null);
        source?.Dispose();
    }

    private void DisposeFallbackSource()
    {
        var source = Interlocked.Exchange(ref _fallbackSource, null);
        source?.Dispose();
    }

    private void DisposeSourceAsync()
        => DisposeAsync(Interlocked.Exchange(ref _source, null));

    private void DisposeFallbackSourceAsync()
        => DisposeAsync(Interlocked.Exchange(ref _fallbackSource, null));

    private static void DisposeAsync(NativeRawPageSource? source)
    {
        if (source is null)
            return;

        _ = Task.Run(() =>
        {
            try
            {
                source.Dispose();
            }
            catch
            {
            }
        });
    }

    private ReleasedSourceRole ReleaseLiveSourceFor(ChineseVariant variant)
    {
        var current = CurrentVariant;
        if (variant == current)
        {
            var previous = Interlocked.Exchange(ref _source, null);
            if (previous is null)
                return ReleasedSourceRole.None;

            previous.Dispose();
            return ReleasedSourceRole.Primary;
        }

        if (variant == OppositeVariant(current))
        {
            var previous = Interlocked.Exchange(ref _fallbackSource, null);
            if (previous is null)
                return ReleasedSourceRole.None;

            previous.Dispose();
            return ReleasedSourceRole.Fallback;
        }

        return ReleasedSourceRole.None;
    }

    private void TryReopenReleasedSource(ChineseVariant variant, ReleasedSourceRole role)
    {
        try
        {
            var sqpack = Path.Combine(VariantRoot(variant), "sqpack");
            if (!Directory.Exists(sqpack))
                return;

            var reopened = new NativeRawPageSource(sqpack, LanguageSuffix(variant));
            if (_disposed)
            {
                reopened.Dispose();
                return;
            }

            var current = CurrentVariant;
            if (role == ReleasedSourceRole.Primary)
            {
                if (variant != current || Interlocked.CompareExchange(ref _source, reopened, null) is not null)
                    reopened.Dispose();
                else if (_disposed)
                    DisposeSource();
            }
            else if (role == ReleasedSourceRole.Fallback)
            {
                if (variant != OppositeVariant(current) || Interlocked.CompareExchange(ref _fallbackSource, reopened, null) is not null)
                    reopened.Dispose();
                else if (_disposed)
                    DisposeFallbackSource();
            }
            else
            {
                reopened.Dispose();
            }
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Raw EXD: could not reopen {Variant} archive after a failed swap.", variant);
        }
    }

    private enum ReleasedSourceRole
    {
        None,
        Primary,
        Fallback,
    }

    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Debug(ex, "Raw EXD: could not delete temporary file {Path}.", path);
        }
    }

    private void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Debug(ex, "Raw EXD: could not delete directory {Path}.", path);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        lock (_gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            _download = null;
            _fallbackDownload = null;
            _checkTask = null;
        }

        DisposeSource();
        DisposeFallbackSource();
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

    internal static bool SameMajorMinor(string source, string target)
    {
        var sourceParts = source.Split('.');
        var targetParts = target.Split('.');
        return sourceParts.Length >= 2
               && targetParts.Length >= 2
               && string.Equals(sourceParts[0], targetParts[0], StringComparison.OrdinalIgnoreCase)
               && string.Equals(sourceParts[1], targetParts[1], StringComparison.OrdinalIgnoreCase);
    }

    internal sealed record RawAsset(string Name, string Url, string Version);

    private sealed record CheckResult(bool HasUpdate, string RemoteVersion, string? Error);

    private sealed record RawLoad(NativeRawPageSource? Source, string Version, string Error)
    {
        public bool NoChange { get; init; }

        public bool Auto { get; init; }

        public ChineseVariant Variant { get; init; }

        public bool LocalOnly { get; init; }
    }
}
