using System.Collections.Concurrent;
using System.Runtime.InteropServices;

using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.Resource;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;

using FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode;
using LuminaCrc32 = Lumina.Misc.Crc32;

namespace Sinophone.Fonts;

/// <summary>
/// Replaces the game's own font files with a pack the user supplies, so native mode can draw
/// Chinese without Penumbra or TexTools.
/// </summary>
/// <remarks>
/// The game asks its resource manager for each file, then reads it through <c>ReadSqPack</c>. For a
/// font file the pack replaces, this service first rewrites the request path and hash in
/// <c>GetResourceSync</c> / <c>GetResourceAsync</c>, so the handle is keyed to the extracted file,
/// and then points the descriptor at that file and lets the game's own <c>ReadFile</c> read it.
/// Every other file is left alone.
/// <para/>
/// The file redirection follows the approach of the MIT-licensed VFXEditor code at commit
/// <c>8be61a5</c> (<c>VFXEditor/Interop/ResourceLoader.Replace.cs</c>) and Penumbra's resource
/// loader, which several Dalamud plugins also use. The signatures, the descriptor layout and the
/// stack file interface are theirs. See THIRD-PARTY-NOTICES.md.
/// </remarks>
public sealed unsafe class FontReplacementService : IDisposable
{
    // Signatures used by the MIT-licensed VFXEditor code at commit 8be61a5, and by Penumbra's
    // GameData. ReadSqPack is a file thread entry; ReadFile is the game's own unpacked-file read.
    private const string ReadSqPackSignature = "40 56 41 56 48 83 EC ?? 0F BE 02";
    private const string ReadFileSignature =
        "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 41 54 41 55 41 56 41 57 48 81 EC ?? ?? ?? ?? " +
        "48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 ?? ?? ?? ?? 48 63 42";

    private const int FileInterfaceOffset = 0x30;
    private const int ResourceHandleOffset = 0x50;
    private const int FilePathOffset = 0x70;
    private const int FilePathLength = FontPackFiles.MaxLocalPathLength;
    private const int FileInterfaceCharOffset = 0x11;

    private const string FontDirectoryName = "fonts";

    private static readonly string[] PenumbraResolveLabels =
    [
        "Penumbra.ResolvePlayerPath",
        "Penumbra.ResolveDefaultPath",
    ];

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IGameInteropProvider _interop;
    private readonly ISigScanner _sigScanner;
    private readonly PluginLog _log;
    private readonly string _fontDirectory;

    private Hook<GetResourceSyncDelegate>? _getResourceSyncHook;
    private Hook<GetResourceAsyncDelegate>? _getResourceAsyncHook;
    private Hook<ReadSqPackDelegate>? _readSqPackHook;
    private ReadFileDelegate? _readFile;
    private FontRedirectMap _redirectMap = FontRedirectMap.Empty;
    private readonly ConcurrentDictionary<string, byte> _loggedRedirects = new(StringComparer.OrdinalIgnoreCase);
    private bool _requested;
    private string _packPath = string.Empty;
    private bool _disposed;

    public FontReplacementService(
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        IGameInteropProvider interop,
        ISigScanner sigScanner,
        IPluginLog log)
    {
        _pluginInterface = pluginInterface;
        _interop = interop;
        _sigScanner = sigScanner;
        _log = new PluginLog(log, configuration, LogCategory.NativeText);
        _fontDirectory = Path.Combine(pluginInterface.GetPluginConfigDirectory(), FontDirectoryName);
    }

    /// <summary>What the settings show. Kept short so it fits beside the path field.</summary>
    public string Status { get; private set; } = "The built-in font replacement is off.";

    /// <summary>True while the file reader is redirected to a pack.</summary>
    public bool IsActive => _readSqPackHook is not null;

    /// <summary>
    /// Installs the file redirection at plugin startup when enabled. Running before the player
    /// enters the world avoids the in-world font-rebuild crashes seen during hot-reloads.
    /// </summary>
    public void ApplyAtStartup(bool enabled, string? packPath)
    {
        _requested = enabled;
        _packPath = packPath ?? string.Empty;
        ApplyCurrent();
    }

    /// <summary>
    /// Extracts and validates the pack in-game without touching the live game fonts. The new
    /// font is loaded on the next game start.
    /// </summary>
    public void Stage(bool enabled, string? packPath)
    {
        if (_disposed)
            return;

        _requested = enabled;
        _packPath = packPath ?? string.Empty;

        if (!_requested)
        {
            SetStatus(IsActive
                ? "Restart the game to restore the original font."
                : "The built-in font replacement is off.");
            return;
        }

        var source = _packPath.Trim().Trim('"');
        if (source.Length == 0)
        {
            SetStatus("Choose a .ttmp2 font pack or a folder that holds the font files.");
            return;
        }

        if (PenumbraSuppliesFonts())
        {
            SetStatus("Penumbra already replaces the game font. The built-in font is off.");
            return;
        }

        var result = FontPackExtractor.Extract(source, _fontDirectory);
        if (!result.Success)
        {
            SetStatus(result.Message);
            _log.Warning("Font pack refused: {Reason}", result.Message);
            return;
        }

        SetStatus($"Ready: {result.LocalPaths.Count} files from {DescribeSource(source)}. Restart the game to apply the font.");
        _log.Info("Font pack staged: {Status}", Status);
    }

    private void ApplyCurrent()
    {
        if (_disposed)
            return;

        if (!_requested)
        {
            Disable("The built-in font replacement is off.");
            return;
        }

        var source = _packPath.Trim().Trim('"');
        if (source.Length == 0)
        {
            Disable("Choose a .ttmp2 font pack or a folder that holds the font files.");
            return;
        }

        // Penumbra and this service both replace the same files. Let the mod manager win when it
        // already provides a font, so two redirects never fight over one descriptor.
        if (PenumbraSuppliesFonts())
        {
            Disable("Penumbra already replaces the game font. The built-in font is off.");
            return;
        }

        var result = FontPackExtractor.Extract(source, _fontDirectory);
        if (!result.Success)
        {
            Disable(result.Message);
            _log.Warning("Font pack refused: {Reason}", result.Message);
            return;
        }

        if (!InstallHooks(out var error))
        {
            Disable(error);
            _log.Warning("Font pack could not be installed: {Reason}", error);
            return;
        }

        SetEntries(result.LocalPaths);
        Status = $"Active: {result.LocalPaths.Count} files from {DescribeSource(source)}.";
        _log.Info("Font pack active at startup: {Status}", Status);
    }

    internal static uint ComputePathHash(string path)
        => LuminaCrc32.Get(Encoding.UTF8.GetBytes(path.ToLowerInvariant()), 0);

    private void SetEntries(IReadOnlyDictionary<string, string> localPaths)
    {
        var next = FontRedirectMap.Create(localPaths);
        var previous = Interlocked.Exchange(ref _redirectMap, next);
        previous.Dispose();
    }

    private void Disable(string status)
    {
        var previous = Interlocked.Exchange(ref _redirectMap, FontRedirectMap.Empty);

        _getResourceSyncHook?.Disable();
        _getResourceSyncHook?.Dispose();
        _getResourceSyncHook = null;

        _getResourceAsyncHook?.Disable();
        _getResourceAsyncHook?.Dispose();
        _getResourceAsyncHook = null;

        _readSqPackHook?.Disable();
        _readSqPackHook?.Dispose();
        _readSqPackHook = null;
        _readFile = null;

        previous.Dispose();
        SetStatus(status);
    }

    private void SetStatus(string status)
    {
        if (!string.Equals(Status, status, StringComparison.Ordinal))
            _log.Debug("Font: {Status}", status);

        Status = status;
    }

    private bool InstallHooks(out string error)
    {
        error = string.Empty;
        if (_readSqPackHook is not null)
            return true;

        var readSqPackAddress = FindSignature(ReadSqPackSignature, out error);
        if (readSqPackAddress == 0)
            return false;

        var readFileAddress = FindSignature(ReadFileSignature, out error);
        if (readFileAddress == 0)
            return false;

        var getSyncAddress = (nint)ResourceManager.MemberFunctionPointers.GetResourceSync;
        var getAsyncAddress = (nint)ResourceManager.MemberFunctionPointers.GetResourceAsync;
        if (getSyncAddress == 0 || getAsyncAddress == 0)
        {
            error = "The game's resource manager entry points were not found. The font pack is off.";
            return false;
        }

        try
        {
            _readFile = Marshal.GetDelegateForFunctionPointer<ReadFileDelegate>(readFileAddress);
            _getResourceSyncHook = _interop.HookFromAddress<GetResourceSyncDelegate>(getSyncAddress, OnGetResourceSync);
            _getResourceAsyncHook = _interop.HookFromAddress<GetResourceAsyncDelegate>(getAsyncAddress, OnGetResourceAsync);
            _readSqPackHook = _interop.HookFromAddress<ReadSqPackDelegate>(readSqPackAddress, OnReadSqPack);

            _getResourceSyncHook.Enable();
            _getResourceAsyncHook.Enable();
            _readSqPackHook.Enable();
        }
        catch (Exception ex)
        {
            _getResourceSyncHook?.Dispose();
            _getResourceAsyncHook?.Dispose();
            _readSqPackHook?.Dispose();
            _getResourceSyncHook = null;
            _getResourceAsyncHook = null;
            _readSqPackHook = null;
            _readFile = null;
            error = $"The game's file reader could not be hooked: {ex.Message}";
            return false;
        }

        _log.Debug(
            "Font: hooked GetResourceSync at {Sync:X}, GetResourceAsync at {Async:X}, ReadSqPack at {ReadSqPack:X}, ReadFile at {ReadFile:X}.",
            getSyncAddress, getAsyncAddress, readSqPackAddress, readFileAddress);
        return true;
    }

    private nint FindSignature(string signature, out string error)
    {
        try
        {
            error = string.Empty;
            return _sigScanner.ScanText(signature);
        }
        catch (Exception ex)
        {
            error = $"This game version's font file reader was not found ({ex.Message}). The font pack is off.";
            return 0;
        }
    }

    private ResourceHandle* OnGetResourceSync(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        void* unknown,
        void* unkDebugPtr,
        uint unkDebugInt)
    {
        var hook = _getResourceSyncHook;
        if (hook is null)
            return null;

        if (TryRedirectResourcePath(ref path, out var redirectedHash, out var localPath))
        {
            var handle = hook.Original(resourceManager, category, type, &redirectedHash, path, unknown, unkDebugPtr, unkDebugInt);
            _log.Debug(
                "Font: GetResourceSync -> {LocalPath} (handle={Handle:X}, loadState={LoadState}, refCount={RefCount}, fileSize={FileSize}).",
                localPath,
                (nint)handle,
                handle is not null ? (int)handle->LoadState : -1,
                handle is not null ? handle->RefCount : 0u,
                handle is not null ? handle->FileSize : 0u);
            return handle;
        }

        return hook.Original(resourceManager, category, type, hash, path, unknown, unkDebugPtr, unkDebugInt);
    }

    private ResourceHandle* OnGetResourceAsync(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        void* unknown,
        [MarshalAs(UnmanagedType.U1)] bool hasHandleLock,
        void* unkDebugPtr,
        uint unkDebugInt)
    {
        var hook = _getResourceAsyncHook;
        if (hook is null)
            return null;

        if (TryRedirectResourcePath(ref path, out var redirectedHash, out var localPath))
        {
            var handle = hook.Original(resourceManager, category, type, &redirectedHash, path, unknown, hasHandleLock, unkDebugPtr, unkDebugInt);
            _log.Debug(
                "Font: GetResourceAsync -> {LocalPath} (lock={HasLock}, handle={Handle:X}, loadState={LoadState}, refCount={RefCount}, fileSize={FileSize}).",
                localPath,
                hasHandleLock,
                (nint)handle,
                handle is not null ? (int)handle->LoadState : -1,
                handle is not null ? handle->RefCount : 0u,
                handle is not null ? handle->FileSize : 0u);
            return handle;
        }

        return hook.Original(resourceManager, category, type, hash, path, unknown, hasHandleLock, unkDebugPtr, unkDebugInt);
    }

    private bool TryRedirectResourcePath(ref byte* path, out uint redirectedHash, out string localPath)
    {
        redirectedHash = 0;
        localPath = string.Empty;
        try
        {
            if (!Volatile.Read(ref _redirectMap).TryRedirect(ref path, out redirectedHash))
                return false;

            localPath = Marshal.PtrToStringUTF8((nint)path) ?? string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Font: could not redirect resource request; using the game's file.");
            return false;
        }
    }

    /// <summary>
    /// The game's file thread calls this for every resource. When <c>GetResourceSync</c> or
    /// <c>GetResourceAsync</c> rewrote a font request to its extracted local path, the descriptor
    /// arrives here with that rooted path so this hook switches it to <c>LoadUnpackedResource</c>
    /// and calls <c>ReadFile</c>.
    /// </summary>
    private byte OnReadSqPack(
        nint fileHandler,
        SeFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync)
    {
        var hook = _readSqPackHook;
        if (hook is null)
            return 0;

        var readFile = _readFile;
        string? localPath = null;
        if (descriptor is not null
            && descriptor->ResourceHandle is not null
            && readFile is not null)
        {
            try
            {
                Volatile.Read(ref _redirectMap).TryResolveLocalPath(descriptor->ResourceHandle, out localPath);
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "Font: could not read a game path; using the game's file.");
            }
        }

        if (localPath is null || readFile is null || !FontPackFiles.FitsDescriptor(localPath) || !File.Exists(localPath))
            return hook.Original(fileHandler, descriptor, priority, isSync);

        // Keep the stack interface buffer in this frame so it stays valid until ReadFile returns.
        // Shift FileInterface by +1 byte so +0x21 lands on an even char boundary (Penumbra's layout).
        var bufferCharLength = FileInterfaceCharOffset + FilePathLength + 1;
        var interfaceChars = stackalloc char[bufferCharLength];
        WriteUnpackedPath(descriptor, localPath, interfaceChars, bufferCharLength);
        var result = readFile(fileHandler, descriptor, priority, isSync);

        if (_loggedRedirects.TryAdd(localPath, 0))
        {
            _log.Debug(
                "Font: read {LocalPath} from disk (sync={IsSync}, result={Result}, fileSize={FileSize}).",
                localPath,
                isSync,
                result,
                descriptor->ResourceHandle->FileSize);
        }

        return result;
    }

    internal static string? ReadGamePath(ResourceHandle* handle)
    {
        if (handle is null)
            return null;

        var bytes = handle->FileName.AsSpan();
        if (bytes.IsEmpty)
            return null;

        var path = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
        return path.Length == 0 ? null : path;
    }

    /// <summary>
    /// Points the descriptor at a file on disk instead of the SqPack. The game reads the wide
    /// path from <c>FilePath</c> and from <c>FileInterface + 0x21</c>; shifting
    /// <c>FileInterface</c> by one byte puts that path on an aligned <c>char</c> boundary.
    /// </summary>
    internal static void WriteUnpackedPath(
        SeFileDescriptor* descriptor,
        string localPath,
        char* interfaceChars,
        int interfaceCharLength)
    {
        descriptor->FileMode = FileMode.LoadUnpackedResource;

        var pathBuffer = new Span<char>(descriptor->FilePath, FilePathLength);
        pathBuffer.Clear();
        localPath.AsSpan().CopyTo(pathBuffer);

        var interfaceSpan = new Span<char>(interfaceChars, interfaceCharLength);
        interfaceSpan.Clear();
        localPath.AsSpan().CopyTo(interfaceSpan[FileInterfaceCharOffset..]);
        descriptor->FileInterface = (byte*)interfaceChars + 1;
    }

    /// <summary>
    /// True when Penumbra resolves one of the font files to a file of its own. The result is
    /// asked once per apply, on the framework thread; the file thread only reads the outcome.
    /// </summary>
    private bool PenumbraSuppliesFonts()
    {
        foreach (var label in PenumbraResolveLabels)
        {
            try
            {
                var subscriber = _pluginInterface.GetIpcSubscriber<string, string>(label);
                if (!subscriber.HasFunction)
                    continue;

                foreach (var gamePath in FontPackFiles.Required)
                {
                    var resolved = subscriber.InvokeFunc(gamePath);
                    if (IsReplacedPath(gamePath, resolved))
                    {
                        _log.Debug(
                            "Font: Penumbra resolves {GamePath} to {Resolved}; leaving the font to Penumbra.",
                            gamePath, resolved);
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Debug(ex, "Font: the Penumbra {Label} check failed.", label);
            }
        }

        return false;
    }

    /// <summary>True when Penumbra answered with a different file than the game path asked for.</summary>
    internal static bool IsReplacedPath(string gamePath, string? resolved)
        => !string.IsNullOrWhiteSpace(resolved)
           && !string.Equals(resolved, gamePath, StringComparison.OrdinalIgnoreCase);

    private static string DescribeSource(string source)
        => Directory.Exists(source) ? new DirectoryInfo(source).Name : Path.GetFileName(source);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Disable("The built-in font replacement is off.");
    }

    internal readonly record struct FontEntry(string LocalPath, nint LocalPathUtf8, uint LocalPathHash);

    internal sealed class FontRedirectMap : IDisposable
    {
        public static readonly FontRedirectMap Empty = new(
            new Dictionary<string, FontEntry>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            []);

        private readonly Dictionary<string, FontEntry> _entriesByGamePath;
        private readonly HashSet<string> _localFileSet;
        private readonly List<nint> _allocatedPaths;
        private int _disposed;

        private FontRedirectMap(
            Dictionary<string, FontEntry> entriesByGamePath,
            HashSet<string> localFileSet,
            List<nint> allocatedPaths)
        {
            _entriesByGamePath = entriesByGamePath;
            _localFileSet = localFileSet;
            _allocatedPaths = allocatedPaths;
        }

        public int Count => _entriesByGamePath.Count;

        public static FontRedirectMap Create(IReadOnlyDictionary<string, string> localPaths)
        {
            var entries = new Dictionary<string, FontEntry>(localPaths.Count, StringComparer.OrdinalIgnoreCase);
            var localSet = new HashSet<string>(localPaths.Count, StringComparer.OrdinalIgnoreCase);
            var allocated = new List<nint>(localPaths.Count);

            foreach (var (gamePath, localPath) in localPaths)
            {
                if (!FontPackFiles.FitsDescriptor(localPath))
                    continue;

                var utf8 = Encoding.UTF8.GetBytes(localPath);
                var pointer = Marshal.AllocHGlobal(utf8.Length + 1);
                Marshal.Copy(utf8, 0, pointer, utf8.Length);
                Marshal.WriteByte(pointer, utf8.Length, 0);
                allocated.Add(pointer);

                entries[gamePath] = new FontEntry(localPath, pointer, ComputePathHash(localPath));
                localSet.Add(localPath);
            }

            return new FontRedirectMap(entries, localSet, allocated);
        }

        public bool TryRedirect(ref byte* path, out uint redirectedHash)
        {
            redirectedHash = 0;
            if (path is null)
                return false;

            var span = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(path);
            if (span.IsEmpty)
                return false;

            var gamePath = Encoding.UTF8.GetString(span);
            if (!_entriesByGamePath.TryGetValue(gamePath, out var entry))
                return false;

            path = (byte*)entry.LocalPathUtf8;
            redirectedHash = entry.LocalPathHash;
            return true;
        }

        public bool TryResolveLocalPath(ResourceHandle* handle, out string? localPath)
        {
            localPath = null;
            var handlePath = ReadGamePath(handle);
            if (handlePath is null || !_localFileSet.Contains(handlePath))
                return false;

            localPath = handlePath;
            return true;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            foreach (var ptr in _allocatedPaths)
                Marshal.FreeHGlobal(ptr);

            _allocatedPaths.Clear();
        }
    }

    private delegate ResourceHandle* GetResourceSyncDelegate(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        void* unknown,
        void* unkDebugPtr,
        uint unkDebugInt);

    private delegate ResourceHandle* GetResourceAsyncDelegate(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        void* unknown,
        [MarshalAs(UnmanagedType.U1)] bool hasHandleLock,
        void* unkDebugPtr,
        uint unkDebugInt);

    private delegate byte ReadSqPackDelegate(
        nint fileHandler,
        SeFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync);

    private delegate byte ReadFileDelegate(
        nint fileHandler,
        SeFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync);

    /// <summary>
    /// The file descriptor the game's file thread reads. Only the fields this service touches are
    /// named; the offsets match ClientStructs' <c>FileDescriptor</c>.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x278)]
    internal struct SeFileDescriptor
    {
        [FieldOffset(0x00)] public FileMode FileMode;

        /// <summary>A pointer to the file interface the game reads the wide path from.</summary>
        [FieldOffset(FileInterfaceOffset)] public void* FileInterface;

        [FieldOffset(ResourceHandleOffset)] public ResourceHandle* ResourceHandle;

        [FieldOffset(FilePathOffset)] public fixed char FilePath[FilePathLength];
    }
}
