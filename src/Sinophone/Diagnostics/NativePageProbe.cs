#if SINOPHONE_TESTING
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using Sinophone.Native;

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

    private const int FileInterfaceOffset = 0x30;
    private const int ResourceHandleOffset = 0x50;
    private const int FilePathOffset = 0x70;
    private const int FilePathLength = 260;
    private const int FileInterfacePathOffset = 0x21;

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
    private readonly ConcurrentDictionary<string, byte> _logged = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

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
    public string LastResult { get; private set; } = "No build yet.";

    public int BuiltPages { get; private set; }

    public bool IsHooked => _readSqPackHook is not null;

    public bool IsServing => _serve;

    public bool IsLogging => _logReads;

    /// <summary>Log every archive read as well as the dispatcher reads.</summary>
    public bool LogArchiveReads { get; set; }

    /// <summary>Builds every page of <see cref="SheetName"/> and writes the probe cache.</summary>
    public bool Build()
    {
        BuiltPages = 0;

        if (string.IsNullOrWhiteSpace(SheetName)
            || SheetName.Contains("..", StringComparison.Ordinal)
            || SheetName.StartsWith('/')
            || SheetName.Contains('\\', StringComparison.Ordinal))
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

        try
        {
            using var rawSource = new NativeRawPageSource(rawSqPack, suffix);
            var rawRows = rawSource.ReadSheetStringsByColumnIndex(SheetName);
            if (rawRows is null || rawRows.Count == 0)
            {
                LastResult = $"The {variant.ToUpperInvariant()} ixion archive has no sheet named {SheetName}.";
                return false;
            }

            var exh = _dataManager.GameData.GetFile($"exd/{SheetName}.exh");
            if (exh is null)
            {
                LastResult = $"The game has no exd/{SheetName}.exh.";
                return false;
            }

            var schema = ExhSchema.Parse(exh.Data);
            var language = LanguageSuffix(_dataManager.Language);

            _cache.Clear();

            var changed = 0;
            var skipped = 0;
            var failed = 0;
            foreach (var page in schema.Pages)
            {
                var gamePath = $"exd/{SheetName}_{page.StartId}_{language}.exd";
                var gameFile = _dataManager.GameData.GetFile(gamePath);
                if (gameFile is null)
                {
                    failed++;
                    continue;
                }

                var result = ExdPageBuilder.PatchFromRawStrings(gameFile.Data, schema, rawRows, null);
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

                BuiltPages++;
            }

            LastResult = BuiltPages == 0
                ? $"No page was written for {SheetName} ({failed} missing or failed)."
                : $"Built {BuiltPages} page(s) for {SheetName}: {changed} changed, " +
                  $"{skipped} cell(s) skipped, {failed} failed. " +
                  "Turn on serving, then restart the game.";
            _log.Info("Native probe: {Result}", LastResult);
            return BuiltPages > 0;
        }
        catch (Exception ex) when (ex is NativeFormatException or IOException or UnauthorizedAccessException)
        {
            LastResult = $"Build failed: {ex.Message}";
            _log.Warning(ex, "Native probe build failed.");
            return false;
        }
    }

    /// <summary>Removes the probe's prepared pages.</summary>
    public void Clear()
    {
        _cache.Clear();
        BuiltPages = 0;
        LastResult = "Cleared the probe page cache.";
    }

    /// <summary>Turns the read log and page serving on or off. The hook follows the flags.</summary>
    public bool ApplyHooks(bool serve, bool logReads)
    {
        _serve = serve;
        _logReads = logReads;
        _logged.Clear();

        if (!serve && !logReads && !LogArchiveReads)
        {
            DisposeHook();
            LastResult = "Native page probe hooks are off.";
            return true;
        }

        if (_readSqPackHook is not null)
        {
            ApplyArchiveHook();
            return true;
        }

        try
        {
            var readSqPack = _sigScanner.ScanText(ReadSqPackSignature);
            _readSqPackHook = _interop.HookFromAddress<ReadSqPackDelegate>(readSqPack, OnReadSqPack);
            _readSqPackHook.Enable();
            ApplyArchiveHook();
            LastResult = serve
                ? $"Serving prepared pages from {_cache.Root}."
                : "Logging the game's .exd reads.";
            _log.Info("Native probe: {Result}", LastResult);
            return true;
        }
        catch (Exception ex)
        {
            _serve = false;
            _logReads = false;
            DisposeHook();
            LastResult = $"The game file reader could not be hooked: {ex.Message}";
            _log.Warning(ex, "Native probe hook failed.");
            return false;
        }
    }

    private byte OnReadSqPack(nint fileHandler, SeFileDescriptor* descriptor, int priority, bool isSync)
    {
        var hook = _readSqPackHook;
        if (hook is null)
            return 0;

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
                    && candidate.Length < FilePathLength)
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
                var interfaceCharLength = (FileInterfacePathOffset + 1) / 2 + FilePathLength + 1;
                var interfaceChars = stackalloc char[interfaceCharLength];
                Span<char> originalPath = stackalloc char[FilePathLength];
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
    {
        var bytes = handle->FileName.AsSpan();
        if (bytes.IsEmpty)
            return null;

        var path = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
        return path.Length == 0 ? null : path;
    }

    /// <summary>
    /// Points the descriptor at a prepared file. The same redirect the font service uses; the
    /// stack buffer lives for the read that follows.
    /// </summary>
    private static void WriteUnpackedPath(
        SeFileDescriptor* descriptor,
        string localPath,
        char* interfaceChars,
        int interfaceCharLength)
    {
        descriptor->FileMode = FileMode.LoadUnpackedResource;

        var path = localPath.AsSpan();
        var pathBuffer = new Span<char>(descriptor->FilePath, FilePathLength);
        pathBuffer.Clear();
        path[..Math.Min(path.Length, FilePathLength - 1)].CopyTo(pathBuffer);

        var interfaceSpan = new Span<char>(interfaceChars, interfaceCharLength);
        interfaceSpan.Clear();
        var at = (FileInterfacePathOffset + 1) / 2; // 0x21 bytes is char index 0x11 from the +1 pointer
        var target = interfaceSpan[at..];
        path[..Math.Min(path.Length, target.Length - 1)].CopyTo(target);
        descriptor->FileInterface = (byte*)interfaceChars + 1;
    }

    internal static void CaptureDescriptor(
        SeFileDescriptor* descriptor,
        out FileMode fileMode,
        out void* fileInterface,
        Span<char> path)
    {
        fileMode = descriptor->FileMode;
        fileInterface = descriptor->FileInterface;
        new ReadOnlySpan<char>(descriptor->FilePath, FilePathLength).CopyTo(path);
    }

    internal static void RestoreDescriptor(
        SeFileDescriptor* descriptor,
        FileMode fileMode,
        void* fileInterface,
        ReadOnlySpan<char> path)
    {
        descriptor->FileMode = fileMode;
        descriptor->FileInterface = fileInterface;
        path[..FilePathLength].CopyTo(new Span<char>(descriptor->FilePath, FilePathLength));
    }

    private static string LanguageSuffix(ClientLanguage language)
        => language switch
        {
            ClientLanguage.Japanese => "ja",
            ClientLanguage.German => "de",
            ClientLanguage.French => "fr",
            _ => "en",
        };

    private void DisposeHook()
    {
        _readSqPackHook?.Dispose();
        _readSqPackHook = null;
        _archiveReadHook?.Dispose();
        _archiveReadHook = null;
    }

    private void ApplyArchiveHook()
    {
        if (!LogArchiveReads)
        {
            _archiveReadHook?.Dispose();
            _archiveReadHook = null;
            return;
        }

        if (_archiveReadHook is not null)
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

    private byte OnArchiveRead(nint thread, SeFileDescriptor* descriptor, int priority, bool isSync)
    {
        var hook = _archiveReadHook;
        if (hook is null)
            return 0;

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
        DisposeHook();
    }

    private delegate byte ReadSqPackDelegate(
        nint fileHandler,
        SeFileDescriptor* descriptor,
        int priority,
        bool isSync);

    private delegate byte ArchiveReadDelegate(
        nint thread,
        SeFileDescriptor* descriptor,
        int priority,
        bool isSync);

    [StructLayout(LayoutKind.Explicit, Size = 0x278)]
    internal struct SeFileDescriptor
    {
        [FieldOffset(0x00)] public FileMode FileMode;

        [FieldOffset(FileInterfaceOffset)] public void* FileInterface;

        [FieldOffset(ResourceHandleOffset)] public ResourceHandle* ResourceHandle;

        [FieldOffset(FilePathOffset)] public fixed char FilePath[FilePathLength];
    }
}

#endif
