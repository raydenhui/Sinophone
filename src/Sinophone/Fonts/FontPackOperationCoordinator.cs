using Action = System.Action;
using System.Threading;

namespace Sinophone.Fonts;

/// <summary>
/// Owns background font pack download and import operations so switching tabs or closing
/// windows never drops completion, errors, or duplicate-pack cleanup.
/// </summary>
public sealed class FontPackOperationCoordinator : IDisposable
{
    private readonly Func<Action<float>, CancellationToken, Task<FontPackImport>> _downloadAsync;
    private readonly Func<string, FontPackImport> _importPack;
    private readonly Func<string> _getActivePackId;
    private readonly Func<string, string?> _getPackName;
    private readonly Action<string> _removePack;
    private readonly Action<string> _selectPack;

    private readonly object _gate = new();
    private readonly CancellationTokenSource _disposeCts = new();

    private Task<FontPackImport>? _activeTask;
    private bool _activeIsDownload;
    private bool _activeAlwaysSelect;
    private bool _activeInitiatedBySetup;
    private bool _setupPackInstalled;
    private float _downloadProgress;
    private int _completedInstallVersion;
    private int _disposed;

    public FontPackOperationCoordinator(
        FontReplacementService fontReplacement,
        Configuration configuration,
        Action applySettings)
        : this(
            (progress, token) => FontPackDownload.DownloadAndImportAsync(fontReplacement.Packs, progress, token),
            fontReplacement.Import,
            () => fontReplacement.ActivePackId,
            id => fontReplacement.Packs.GetName(id),
            id => fontReplacement.Remove(id),
            id =>
            {
                if (string.Equals(configuration.ActiveFontPack, id, StringComparison.Ordinal))
                    return;

                configuration.ActiveFontPack = id;
                applySettings();
            })
    {
    }

    internal FontPackOperationCoordinator(
        Func<Action<float>, CancellationToken, Task<FontPackImport>> downloadAsync,
        Func<string, FontPackImport> importPack,
        Func<string> getActivePackId,
        Func<string, string?> getPackName,
        Action<string> removePack,
        Action<string> selectPack)
    {
        _downloadAsync = downloadAsync;
        _importPack = importPack;
        _getActivePackId = getActivePackId;
        _getPackName = getPackName;
        _removePack = removePack;
        _selectPack = selectPack;
    }

    public bool IsBusy
    {
        get
        {
            lock (_gate)
                return _activeTask is not null;
        }
    }

    public bool IsDownloading
    {
        get
        {
            lock (_gate)
                return _activeTask is not null && _activeIsDownload;
        }
    }

    public bool IsImporting
    {
        get
        {
            lock (_gate)
                return _activeTask is not null && !_activeIsDownload;
        }
    }

    public float DownloadProgress => Volatile.Read(ref _downloadProgress);

    public string? LastError { get; private set; }

    public int CompletedInstallVersion => Volatile.Read(ref _completedInstallVersion);

    public bool StartDownload(bool initiatedBySetup = false)
    {
        CancellationToken token;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || _activeTask is not null)
                return false;

            LastError = null;
            Volatile.Write(ref _downloadProgress, 0f);
            _activeIsDownload = true;
            _activeAlwaysSelect = true;
            _activeInitiatedBySetup = initiatedBySetup;
            token = _disposeCts.Token;
            _activeTask = Task.Run(
                () => _downloadAsync(p => Volatile.Write(ref _downloadProgress, Math.Clamp(p, 0f, 1f)), token),
                token);
        }

        return true;
    }

    public bool StartImport(string path, bool alwaysSelect = false, bool initiatedBySetup = false)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        CancellationToken token;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || _activeTask is not null)
                return false;

            LastError = null;
            Volatile.Write(ref _downloadProgress, 0f);
            _activeIsDownload = false;
            _activeAlwaysSelect = alwaysSelect;
            _activeInitiatedBySetup = initiatedBySetup;
            token = _disposeCts.Token;
            _activeTask = Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                return _importPack(path);
            }, token);
        }

        return true;
    }

    /// <summary>
    /// Consumes a completed download or import task on the game thread.
    /// Returns true when an operation finished during this call.
    /// </summary>
    public bool Poll()
    {
        Task<FontPackImport>? task;
        bool wasDownload;
        bool alwaysSelect;
        bool initiatedBySetup;

        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || _activeTask is not { IsCompleted: true } completed)
                return false;

            task = completed;
            wasDownload = _activeIsDownload;
            alwaysSelect = _activeAlwaysSelect;
            initiatedBySetup = _activeInitiatedBySetup;
            _activeTask = null;
            _activeIsDownload = false;
            _activeAlwaysSelect = false;
            _activeInitiatedBySetup = false;
            Volatile.Write(ref _downloadProgress, 0f);
        }

        if (task.IsCanceled)
            return true;

        if (task.IsFaulted)
        {
            LastError = task.Exception?.GetBaseException().Message
                        ?? (wasDownload ? "Font pack download failed." : "Font pack import failed.");
            return true;
        }

        var result = task.Result;
        if (result is { Success: true, Pack: not null })
        {
            if (wasDownload)
            {
                var previousId = _getActivePackId();
                var previousName = previousId.Length > 0 ? _getPackName(previousId) : null;

                _selectPack(result.Pack.Id);

                // Remove an older download of the same pack so duplicate entries do not accumulate.
                if (previousId.Length > 0
                    && !string.Equals(previousId, result.Pack.Id, StringComparison.Ordinal)
                    && string.Equals(previousName, result.Pack.Name, StringComparison.OrdinalIgnoreCase))
                {
                    _removePack(previousId);
                }
            }
            else if (alwaysSelect || _getActivePackId().Length == 0)
            {
                _selectPack(result.Pack.Id);
            }

            Interlocked.Increment(ref _completedInstallVersion);
            if (initiatedBySetup)
            {
                lock (_gate)
                    _setupPackInstalled = true;
            }
        }
        else
        {
            LastError = result.Message;
        }

        return true;
    }

    public bool ConsumeSetupPackInstalled()
    {
        lock (_gate)
        {
            if (!_setupPackInstalled)
                return false;

            _setupPackInstalled = false;
            return true;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        Task<FontPackImport>? active;
        lock (_gate)
        {
            active = _activeTask;
            _activeTask = null;
        }

        _disposeCts.Cancel();
        if (active is not null)
        {
            try
            {
                active.Wait(TimeSpan.FromSeconds(5));
            }
            catch
            {
            }
        }

        _disposeCts.Dispose();
    }
}
