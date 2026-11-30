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
    private const string ReadFileSignature =
        "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 41 54 41 55 41 56 41 57 48 81 EC ?? ?? ?? ?? " +
        "48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 ?? ?? ?? ?? 48 63 42";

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
    private ReadFileDelegate? _readFile;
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
        var packPath = Path.Combine(
            _pluginInterface.GetPluginConfigDirectory(),
            "native",
            $"Sinophone.native.{variant}.json.gz");

        if (!File.Exists(packPath))
        {
            LastResult = $"Put the {variant.ToUpperInvariant()} pack at {packPath} first.";
            return false;
        }

        try
        {
            var pack = NativePack.LoadFile(packPath);
            if (!pack.Sheets.TryGetValue(SheetName, out var sheet))
            {
                LastResult = $"The pack has no sheet named {SheetName}.";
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
            var pages = NativePageSetBuilder.Build(
                SheetName,
                language,
                schema,
                sheet,
                page => _dataManager.GameData.GetFile($"exd/{SheetName}_{page}_{language}.exd")?.Data,
                encode: LuminaMacroEncoder.TryEncode);

            _cache.Clear();

            var failed = pages.MissingPages;
            foreach (var page in pages.Pages)
            {
                if (page.Result.Error is not null)
                {
                    failed++;
                    _log.Warning("Native probe: {Path}: {Error}", page.GamePath, page.Result.Error);
                }

                if (!_cache.Write(page.GamePath, page.Data))
                {
                    failed++;
                    continue;
                }

                BuiltPages++;
            }

            LastResult = BuiltPages == 0
                ? $"No page was written for {SheetName} ({failed} missing or failed)."
                : $"Built {BuiltPages} page(s) for {SheetName}: {pages.ChangedPages} changed, " +
                  $"{pages.SkippedCells} cell(s) skipped, {failed} failed. " +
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

        if (!serve && !logReads)
        {
            DisposeHook();
            LastResult = "Native page probe hooks are off.";
            return true;
        }

        if (_readSqPackHook is not null)
            return true;

        try
        {
            var readSqPack = _sigScanner.ScanText(ReadSqPackSignature);
            var readFile = _sigScanner.ScanText(ReadFileSignature);
            _readFile = Marshal.GetDelegateForFunctionPointer<ReadFileDelegate>(readFile);
            _readSqPackHook = _interop.HookFromAddress<ReadSqPackDelegate>(readSqPack, OnReadSqPack);
            _readSqPackHook.Enable();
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

            if (_serve
                && _readFile is not null
                && _cache.TryGetPath(gamePath, out var localPath)
                && localPath.Length < FilePathLength)
            {
                WriteUnpackedPath(descriptor, localPath);
                return _readFile(fileHandler, descriptor, priority, isSync);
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
    private static void WriteUnpackedPath(SeFileDescriptor* descriptor, string localPath)
    {
        descriptor->FileMode = FileMode.LoadUnpackedResource;

        var pathBuffer = new Span<char>(descriptor->FilePath, FilePathLength);
        pathBuffer.Clear();
        localPath.AsSpan().CopyTo(pathBuffer);

        var utf16 = Encoding.Unicode.GetBytes(localPath);
        var interfaceSize = 0x20 + utf16.Length + 0x16;
        var interfaceBuffer = stackalloc byte[interfaceSize];
        var interfaceSpan = new Span<byte>(interfaceBuffer, interfaceSize);
        interfaceSpan.Clear();
        utf16.AsSpan().CopyTo(interfaceSpan[FileInterfacePathOffset..]);
        descriptor->FileInterface = interfaceBuffer;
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
        _readFile = null;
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

    private delegate byte ReadFileDelegate(
        nint fileHandler,
        SeFileDescriptor* descriptor,
        int priority,
        bool isSync);

    [StructLayout(LayoutKind.Explicit, Size = 0x278)]
    private struct SeFileDescriptor
    {
        [FieldOffset(0x00)] public FileMode FileMode;

        [FieldOffset(FileInterfaceOffset)] public void* FileInterface;

        [FieldOffset(ResourceHandleOffset)] public ResourceHandle* ResourceHandle;

        [FieldOffset(FilePathOffset)] public fixed char FilePath[FilePathLength];
    }
}

#endif
