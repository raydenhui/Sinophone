#if SINOPHONE_TESTING
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using Sinophone.Fonts;
using Sinophone.Native;
using Sinophone.NativeUi;

using ClientFileDescriptor = FFXIVClientStructs.FFXIV.Client.System.File.FileDescriptor;
using FileInterface = FFXIVClientStructs.FFXIV.Client.System.File.FileInterface;
using FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode;

namespace Sinophone.Diagnostics;

/// <summary>
/// Development-only probe for the native page path. It builds one sheet's pages from the live
/// target EXH/EXD and the native pack, can log the game's <c>.exd</c> reads, and can serve the
/// built pages. It writes only inside the plugin's own <c>native/probe</c> folder.
/// </summary>
/// <remarks>
/// This is a probe, not the product path. It is compiled only with <c>SINOPHONE_TESTING</c> and
/// is off by default. Serving uses the same file-descriptor redirect as the font service, so it
/// proves that the game's Excel reader can see a prepared page.
/// </remarks>
public sealed unsafe class NativePageProbe : IDisposable
{
    private const string ReadSqPackSignature = "40 56 41 56 48 83 EC ?? 0F BE 02";
    // FFXIVClientStructs names this FileThread.ReadSqPack. It sees archive reads, including pages
    // that never pass the DoFileJob dispatcher, and can redirect none of them.
    private const string ArchiveReadSignature = "44 88 4C 24 ?? 44 89 44 24 ?? 53 56";

    private readonly IDataManager _dataManager;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IGameInteropProvider _interop;
    private readonly ISigScanner _sigScanner;
    private readonly PluginLog _log;
    private readonly NativePageCache _cache;
    private readonly Configuration _configuration;

    private Hook<ReadSqPackDelegate>? _readSqPackHook;
    private Hook<ArchiveReadDelegate>? _archiveReadHook;
    private volatile bool _serve;
    private volatile bool _logReads;
    private volatile bool _logArchiveReads;
    private volatile string _lastResult = "No build yet.";
    private volatile int _builtPages;
    private int _building;
    private readonly ConcurrentDictionary<string, byte> _logged = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _disposed;

    public NativePageProbe(
        IDataManager dataManager,
        IDalamudPluginInterface pluginInterface,
        IGameInteropProvider interop,
        ISigScanner sigScanner,
        Configuration configuration,
        IPluginLog log)
    {
        _dataManager = dataManager;
        _pluginInterface = pluginInterface;
        _interop = interop;
        _sigScanner = sigScanner;
        _log = new PluginLog(log, configuration, LogCategory.Diagnostics);
        _cache = new NativePageCache(Path.Combine(
            pluginInterface.GetPluginConfigDirectory(), "native", "probe"));
        _configuration = configuration;
    }

    /// <summary>Sheet to build. A root sheet name, for example <c>DefaultTalk</c>.</summary>
    public string SheetName { get; set; } = "DefaultTalk";

    /// <summary>What the last build or hook action did.</summary>
    public string LastResult
    {
        get => _lastResult;
        private set => _lastResult = value;
    }

    public int BuiltPages
    {
        get => _builtPages;
        private set => _builtPages = value;
    }

    public bool IsHooked => _readSqPackHook is not null;

    public bool IsServing => _serve;

    public bool IsLogging => _logReads;

    /// <summary>Log every archive read as well as the dispatcher reads.</summary>
    public bool LogArchiveReads
    {
        get => _logArchiveReads;
        set => _logArchiveReads = value;
    }

    /// <summary>Builds every page of <see cref="SheetName"/> on a background thread and writes the probe cache.</summary>
    public bool Build()
    {
        var sheetName = SheetName;
        if (string.IsNullOrWhiteSpace(sheetName)
            || sheetName.Contains("..", StringComparison.Ordinal)
            || sheetName.StartsWith('/')
            || sheetName.Contains('\\', StringComparison.Ordinal))
        {
            LastResult = "Enter a sheet name without a path.";
            return false;
        }

        var variant = _configuration.Variant == ChineseVariant.Traditional ? "tc" : "cn";
        var suffix = _configuration.Variant == ChineseVariant.Traditional ? "tc" : "chs";
        var rawSqPack = Path.Combine(
            _pluginInterface.GetPluginConfigDirectory(),
            "native",
            "raw",
            variant,
            "sqpack");

        if (!Directory.Exists(rawSqPack))
        {
            LastResult = $"Download {variant.ToUpperInvariant()} ixion data first ({rawSqPack}).";
            return false;
        }

        if (Interlocked.CompareExchange(ref _building, 1, 0) != 0)
        {
            LastResult = "A probe build is already running.";
            return false;
        }

        BuiltPages = 0;
        ExhSchema schema;
        List<(string GamePath, byte[] Data)> pages = [];
        var missingPages = 0;
        try
        {
            var exh = _dataManager.GameData.GetFile($"exd/{sheetName}.exh");
            if (exh is null)
            {
                LastResult = $"The game has no exd/{sheetName}.exh.";
                Volatile.Write(ref _building, 0);
                return false;
            }

            schema = ExhSchema.Parse(exh.Data);
            var language = TextLanguageHelpers.ClientLanguageSuffix(_dataManager.Language);
            foreach (var page in schema.Pages)
            {
                var gamePath = $"exd/{sheetName}_{page.StartId}_{language}.exd";
                var gameFile = _dataManager.GameData.GetFile(gamePath);
                if (gameFile is null)
                {
                    missingPages++;
                    continue;
                }

                pages.Add((gamePath, gameFile.Data));
            }
        }
        catch (Exception ex) when (ex is NativeFormatException or IOException or UnauthorizedAccessException)
        {
            LastResult = $"Build failed: {ex.Message}";
            _log.Warning(ex, "Native probe build failed.");
            Volatile.Write(ref _building, 0);
            return false;
        }

        LastResult = $"Building {sheetName}...";
        _ = Task.Run(() => BuildPagesWorker(sheetName, variant, suffix, rawSqPack, schema, pages, missingPages));
        return true;
    }

    private void BuildPagesWorker(
        string sheetName,
        string variant,
        string suffix,
        string rawSqPack,
        ExhSchema schema,
        List<(string GamePath, byte[] Data)> pages,
        int missingPages)
    {
        try
        {
            using var rawSource = new NativeRawPageSource(rawSqPack, suffix);
            if (_disposed)
                return;

            var rawRows = rawSource.ReadSheetStringsByColumnIndex(sheetName);
            if (rawRows is null || rawRows.Count == 0)
            {
                LastResult = $"The {variant.ToUpperInvariant()} ixion archive has no sheet named {sheetName}.";
                return;
            }

            _cache.Clear();

            var built = 0;
            var changed = 0;
            var skipped = 0;
            var failed = missingPages;
            foreach (var (gamePath, gameData) in pages)
            {
                if (_disposed)
                    return;

                var result = ExdPageBuilder.PatchFromRawStrings(gameData, schema, rawRows, null);
                changed += result.PatchedCells;
                skipped += result.SkippedCells;
                if (result.Error is not null)
                {
                    failed++;
                    _log.Warning("Native probe: {Path}: {Error}", gamePath, result.Error);
                }

                if (!_cache.Write(gamePath, result.Data))
                {
                    failed++;
                    continue;
                }

                built++;
            }

            BuiltPages = built;
            LastResult = built == 0
                ? $"No page was written for {sheetName} ({failed} missing or failed)."
                : $"Built {built} page(s) for {sheetName}: {changed} changed, " +
                  $"{skipped} cell(s) skipped, {failed} failed. " +
                  "Turn on serving, then restart the game.";
            _log.Info("Native probe: {Result}", LastResult);
        }
        catch (Exception ex) when (ex is NativeFormatException or IOException or UnauthorizedAccessException)
        {
            LastResult = $"Build failed: {ex.Message}";
            _log.Warning(ex, "Native probe build failed.");
        }
        finally
        {
            Volatile.Write(ref _building, 0);
        }
    }

    /// <summary>Removes the probe's prepared pages.</summary>
    public void Clear()
    {
        if (Volatile.Read(ref _building) != 0)
        {
            LastResult = "Wait for the probe build to finish before clearing.";
            return;
        }

        _cache.Clear();
        BuiltPages = 0;
        LastResult = "Cleared the probe page cache.";
    }

    /// <summary>Turns the read log and page serving on or off. Installed hooks stay loaded until dispose.</summary>
    public bool ApplyHooks(bool serve, bool logReads)
    {
        _serve = serve;
        _logReads = logReads;
        _logged.Clear();

        if (!serve && !logReads && !_logArchiveReads)
        {
            LastResult = "Native page probe hooks are idle (pass-through).";
            return true;
        }

        try
        {
            if ((serve || logReads) && _readSqPackHook is null)
            {
                var readSqPack = _sigScanner.ScanText(ReadSqPackSignature);
                _readSqPackHook = _interop.HookFromAddress<ReadSqPackDelegate>(readSqPack, OnReadSqPack);
                _readSqPackHook.Enable();
            }

            ApplyArchiveHook();
            LastResult = serve
                ? $"Serving prepared pages from {_cache.Root}."
                : _logReads
                    ? "Logging the game's .exd reads."
                    : "Logging archive .exd reads.";
            _log.Info("Native probe: {Result}", LastResult);
            return true;
        }
        catch (Exception ex)
        {
            _serve = false;
            _logReads = false;
            LastResult = $"The game file reader could not be hooked: {ex.Message}";
            _log.Warning(ex, "Native probe hook failed.");
            return false;
        }
    }

    internal static bool ShouldBypassReadSqPack(bool serve, bool logReads)
        => !serve && !logReads;

    internal static bool ShouldBypassArchiveRead(bool logArchiveReads)
        => !logArchiveReads;

    private byte OnReadSqPack(nint fileHandler, ClientFileDescriptor* descriptor, int priority, bool isSync)
    {
        var hook = _readSqPackHook;
        if (hook is null)
            return 0;

        if (ShouldBypassReadSqPack(_serve, _logReads))
            return hook.Original(fileHandler, descriptor, priority, isSync);

        string? gamePath = null;
        try
        {
            if (descriptor is not null
                && descriptor->ResourceHandle is not null
                && descriptor->FileMode == FileMode.LoadSqPackResource)
            {
                gamePath = ReadGamePath(descriptor->ResourceHandle);
            }
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Native probe: could not read a game path.");
        }

        if (gamePath is not null && gamePath.EndsWith(".exd", StringComparison.OrdinalIgnoreCase))
        {
            if (_logReads && _logged.TryAdd(gamePath, 0))
                _log.Info("Native probe: the game read {Path}.", gamePath);

            string? localPath = null;
            try
            {
                if (_serve
                    && _cache.TryGetPath(gamePath, out var candidate)
                    && FileDescriptorRedirect.FitsDescriptor(candidate))
                {
                    localPath = candidate;
                }
            }
            catch (Exception ex)
            {
                _log.Debug(ex, "Native probe: could not resolve cached path for {Path}.", gamePath);
            }

            if (localPath is not null && descriptor is not null)
            {
                var interfaceCharLength = FileDescriptorRedirect.InterfaceCharLength;
                var interfaceChars = stackalloc char[interfaceCharLength];
                Span<char> originalPath = stackalloc char[FileDescriptorRedirect.FilePathLength];
                CaptureDescriptor(descriptor, out var originalMode, out var originalInterface, originalPath);

                byte result = 0;
                Exception? failure = null;
                try
                {
                    WriteUnpackedPath(descriptor, localPath, interfaceChars, interfaceCharLength);
                    result = hook.Original(fileHandler, descriptor, priority, isSync);
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
                finally
                {
                    // Never leave FileInterface pointing into this popped stack frame.
                    RestoreDescriptor(descriptor, originalMode, originalInterface, originalPath);
                }

                if (failure is null)
                    return result;

                _log.Warning(failure, "Native probe: redirected read failed for {Path}; falling back.", gamePath);
                return hook.Original(fileHandler, descriptor, priority, isSync);
            }
        }

        return hook.Original(fileHandler, descriptor, priority, isSync);
    }

    private static string? ReadGamePath(ResourceHandle* handle)
        => FontReplacementService.ReadGamePath(handle);

    /// <summary>
    /// Points the descriptor at a prepared file. The same redirect the font service uses; the
    /// stack buffer lives for the read that follows.
    /// </summary>
    private static void WriteUnpackedPath(
        ClientFileDescriptor* descriptor,
        string localPath,
        char* interfaceChars,
        int interfaceCharLength)
        => FileDescriptorRedirect.WriteUnpackedPath(descriptor, localPath, interfaceChars, interfaceCharLength);

    internal static void CaptureDescriptor(
        ClientFileDescriptor* descriptor,
        out FileMode fileMode,
        out FileInterface* fileInterface,
        Span<char> path)
        => FileDescriptorRedirect.CaptureDescriptor(descriptor, out fileMode, out fileInterface, path);

    internal static void RestoreDescriptor(
        ClientFileDescriptor* descriptor,
        FileMode fileMode,
        FileInterface* fileInterface,
        ReadOnlySpan<char> path)
        => FileDescriptorRedirect.RestoreDescriptor(descriptor, fileMode, fileInterface, path);

    private void DisposeHook()
    {
        _readSqPackHook?.Dispose();
        _readSqPackHook = null;
        _archiveReadHook?.Dispose();
        _archiveReadHook = null;
    }

    private void ApplyArchiveHook()
    {
        if (!_logArchiveReads || _archiveReadHook is not null)
            return;

        try
        {
            var address = _sigScanner.ScanText(ArchiveReadSignature);
            _archiveReadHook = _interop.HookFromAddress<ArchiveReadDelegate>(address, OnArchiveRead);
            _archiveReadHook.Enable();
            _log.Info("Native probe: archive read logging is on.");
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Native probe: archive read hook failed.");
        }
    }

    private byte OnArchiveRead(nint thread, ClientFileDescriptor* descriptor, int priority, bool isSync)
    {
        var hook = _archiveReadHook;
        if (hook is null)
            return 0;

        if (ShouldBypassArchiveRead(_logArchiveReads))
            return hook.Original(thread, descriptor, priority, isSync);

        try
        {
            if (descriptor is not null && descriptor->ResourceHandle is not null)
            {
                var path = ReadGamePath(descriptor->ResourceHandle);
                if (path is not null
                    && path.EndsWith(".exd", StringComparison.OrdinalIgnoreCase)
                    && _logged.TryAdd("archive:" + path, 0))
                {
                    _log.Info("Native probe: archive read {Path}.", path);
                }
            }
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Native probe: archive read path failed.");
        }

        return hook.Original(thread, descriptor, priority, isSync);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _serve = false;
        _logReads = false;
        _logArchiveReads = false;
        DisposeHook();
    }

    private delegate byte ReadSqPackDelegate(
        nint fileHandler,
        ClientFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync);

    private delegate byte ArchiveReadDelegate(
        nint thread,
        ClientFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync);
}

#endif
