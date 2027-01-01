using System.Runtime.InteropServices;

using FFXIVClientStructs.FFXIV.Client.System.Resource;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;

using FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode;
using LuminaCrc32 = Lumina.Misc.Crc32;

namespace Sinophone.Fonts;

public sealed unsafe partial class FontReplacementService
{
    internal static uint ComputePathHash(string path)
        => LuminaCrc32.Get(Encoding.UTF8.GetBytes(AsciiLower(path)), 0);

    /// <summary>
    /// The game's file key for a rooted path: the CRC32 of the folder in the high word and the
    /// CRC32 of the file name in the low word, both lower case. The game checks a texture's state
    /// by this key, so a replaced texture must be known by the key of the file it now points at.
    /// </summary>
    internal static ulong ComputeFileCrc64(string rootedPath)
    {
        var lower = AsciiLower(rootedPath);
        var slash = lower.LastIndexOf('/');
        if (slash < 0)
            return LuminaCrc32.Get(Encoding.UTF8.GetBytes(lower), 0);

        var folder = LuminaCrc32.Get(Encoding.UTF8.GetBytes(lower[..slash]), 0);
        var file = LuminaCrc32.Get(Encoding.UTF8.GetBytes(lower[(slash + 1)..]), 0);
        return ((ulong)folder << 32) | file;
    }

    /// <summary>
    /// Lower-cases ASCII letters only. A Windows path can hold other scripts, and the game's own
    /// case fold does not touch them.
    /// </summary>
    internal static string AsciiLower(string path)
        => string.Create(path.Length, path, static (result, source) =>
        {
            for (var i = 0; i < source.Length; ++i)
            {
                var value = source[i];
                result[i] = value is >= 'A' and <= 'Z' ? (char)(value + ('a' - 'A')) : value;
            }
        });


    private void DisableHooks()
    {
        _getResourceSyncHook?.Disable();
        _getResourceAsyncHook?.Disable();
        _readSqPackHook?.Disable();
        _checkFileStateHook?.Disable();
        _textureOnLoadHook?.Disable();
    }

    private void DisposeHooks()
    {
        _getResourceSyncHook?.Disable();
        _getResourceSyncHook?.Dispose();
        _getResourceSyncHook = null;

        _getResourceAsyncHook?.Disable();
        _getResourceAsyncHook?.Dispose();
        _getResourceAsyncHook = null;

        _readSqPackHook?.Disable();
        _readSqPackHook?.Dispose();
        _readSqPackHook = null;

        _checkFileStateHook?.Disable();
        _checkFileStateHook?.Dispose();
        _checkFileStateHook = null;

        _textureOnLoadHook?.Disable();
        _textureOnLoadHook?.Dispose();
        _textureOnLoadHook = null;

        _readFile = null;
        _loadTexFileLocal = null;
        _updateTexCategory = null;
        _lodConfig = 0;
    }


    private bool InstallHooks(out string error)
    {
        error = string.Empty;
        if (_installHooksOverride is not null)
        {
            if (_installHooksOverride())
                return true;

            error = "The game's file reader could not be hooked.";
            return false;
        }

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

            // A local .tex loads only through the game's own local texture loader, so the pack is
            // refused when that path cannot be installed. A partial font set draws wrong glyphs.
            if (!InstallTextureHooks(out error))
            {
                DisposeHooks();
                return false;
            }

            _getResourceSyncHook.Enable();
            _getResourceAsyncHook.Enable();
            _readSqPackHook.Enable();
            _checkFileStateHook!.Enable();
            _textureOnLoadHook!.Enable();
        }
        catch (Exception ex)
        {
            DisposeHooks();
            error = $"The game's file reader could not be hooked: {ex.Message}";
            return false;
        }

        _log.Debug(
            "Font: hooked GetResourceSync at {Sync:X}, GetResourceAsync at {Async:X}, ReadSqPack at {ReadSqPack:X}, ReadFile at {ReadFile:X}.",
            getSyncAddress, getAsyncAddress, readSqPackAddress, readFileAddress);
        return true;
    }

    /// <summary>
    /// Installs the texture path a local <c>.tex</c> needs. A game texture from the SqPack is
    /// looked up in the resource state file before it is read. A file from disk has no entry there,
    /// so the normal load fails. This reports our textures as absent from that file, which fails
    /// the normal load on purpose, and then loads the file with the game's own local texture
    /// loader. Penumbra does the same since Dawntrail.
    /// </summary>
    private bool InstallTextureHooks(out string error)
    {
        var checkFileStateAddress = FindTextureSignature("CheckFileState", CheckFileStateSignature, out error);
        if (checkFileStateAddress == 0)
            return false;

        var textureOnLoadAddress = FindTextureSignature("the texture loader", TextureOnLoadSignature, out error);
        if (textureOnLoadAddress == 0)
            return false;

        var loadTexFileLocalAddress = FindTextureSignature("the local texture loader", LoadTexFileLocalSignature, out error);
        if (loadTexFileLocalAddress == 0)
            return false;

        var updateCategoryAddress = FindTextureSignature("the texture category update", UpdateTexCategorySignature, out error);
        if (updateCategoryAddress == 0)
            return false;

        try
        {
            _lodConfig = _sigScanner.GetStaticAddressFromSig(LodConfigSignature);
        }
        catch (Exception ex)
        {
            error = $"This game version's level of detail setting was not found ({ex.Message}). The font pack is off.";
            return false;
        }

        if (_lodConfig == 0)
        {
            error = "This game version's level of detail setting was not found. The font pack is off.";
            return false;
        }

        _loadTexFileLocal = Marshal.GetDelegateForFunctionPointer<LoadTexFileLocalDelegate>(loadTexFileLocalAddress);
        _updateTexCategory = Marshal.GetDelegateForFunctionPointer<UpdateTexCategoryDelegate>(updateCategoryAddress);
        _checkFileStateHook = _interop.HookFromAddress<CheckFileStateDelegate>(checkFileStateAddress, OnCheckFileState);
        _textureOnLoadHook = _interop.HookFromAddress<TextureOnLoadDelegate>(textureOnLoadAddress, OnTextureOnLoad);

        _log.Debug(
            "Font: hooked CheckFileState at {CheckFileState:X} and the texture loader at {OnLoad:X} (LoadTexFileLocal {LoadLocal:X}).",
            checkFileStateAddress, textureOnLoadAddress, loadTexFileLocalAddress);
        return true;
    }

    private nint FindTextureSignature(string what, string signature, out string error)
    {
        try
        {
            error = string.Empty;
            var address = _sigScanner.ScanText(signature);
            if (address == 0)
                error = $"This game version's {what} was not found. The font pack is off.";

            return address;
        }
        catch (Exception ex)
        {
            error = $"This game version's {what} was not found ({ex.Message}). The font pack is off.";
            return 0;
        }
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
        GetResourceParameters* parameters,
        void* unkDebugPtr,
        uint unkDebugInt)
    {
        var hook = _getResourceSyncHook;
        if (hook is null)
            return null;

        Interlocked.Increment(ref _inFlightHookCalls);
        try
        {
            if (IsDisposed)
                return hook.Original(resourceManager, category, type, hash, path, parameters, unkDebugPtr, unkDebugInt);

            if (TryRedirectResourcePath(ref path, parameters, out var redirectedHash, out var gamePath, out var localPath))
            {
                var handle = hook.Original(resourceManager, category, type, &redirectedHash, path, parameters, unkDebugPtr, unkDebugInt);
                try
                {
                    if (_loggedRedirects.TryAdd("res:" + gamePath, 0))
                    {
                        _log.Debug(
                            "Font: GetResourceSync {GamePath} -> {LocalPath} (handle {Handle:X}, loadState {LoadState}, fileSize {FileSize}).",
                            gamePath,
                            localPath,
                            (nint)handle,
                            handle is not null ? (int)handle->LoadState : -1,
                            handle is not null ? handle->FileSize : 0u);
                    }
                }
                catch { }

                return handle;
            }

            return hook.Original(resourceManager, category, type, hash, path, parameters, unkDebugPtr, unkDebugInt);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightHookCalls);
        }
    }

    private ResourceHandle* OnGetResourceAsync(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        GetResourceParameters* parameters,
        [MarshalAs(UnmanagedType.U1)] bool hasHandleLock,
        void* unkDebugPtr,
        uint unkDebugInt)
    {
        var hook = _getResourceAsyncHook;
        if (hook is null)
            return null;

        Interlocked.Increment(ref _inFlightHookCalls);
        try
        {
            if (IsDisposed)
                return hook.Original(resourceManager, category, type, hash, path, parameters, hasHandleLock, unkDebugPtr, unkDebugInt);

            if (TryRedirectResourcePath(ref path, parameters, out var redirectedHash, out var gamePath, out var localPath))
            {
                var handle = hook.Original(resourceManager, category, type, &redirectedHash, path, parameters, hasHandleLock, unkDebugPtr, unkDebugInt);
                try
                {
                    if (_loggedRedirects.TryAdd("res:" + gamePath, 0))
                    {
                        _log.Debug(
                            "Font: GetResourceAsync {GamePath} -> {LocalPath} (handle {Handle:X}, loadState {LoadState}, fileSize {FileSize}, lock {Lock}).",
                            gamePath,
                            localPath,
                            (nint)handle,
                            handle is not null ? (int)handle->LoadState : -1,
                            handle is not null ? handle->FileSize : 0u,
                            hasHandleLock);
                    }
                }
                catch { }

                return handle;
            }

            return hook.Original(resourceManager, category, type, hash, path, parameters, hasHandleLock, unkDebugPtr, unkDebugInt);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightHookCalls);
        }
    }

    private bool TryRedirectResourcePath(
        ref byte* path,
        GetResourceParameters* parameters,
        out uint redirectedHash,
        out string gamePath,
        out string localPath)
    {
        redirectedHash = 0;
        gamePath = string.Empty;
        localPath = string.Empty;
        try
        {
            // A partial read keys the resource by segment as well as path. A font is never read in
            // parts, so a partial font request keeps the game's file instead of a wrong key.
            var isPartialRead = parameters is not null && parameters->SegmentLength != 0;
            var originalPath = path;
            if (!_registry.TryRedirect(ref path, isPartialRead, out redirectedHash))
                return false;

            gamePath = Marshal.PtrToStringUTF8((nint)originalPath) ?? string.Empty;
            localPath = Marshal.PtrToStringUTF8((nint)path) ?? string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            try { _log.Warning(ex, "Font: could not redirect resource request; using the game's file."); }
            catch { }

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

        Interlocked.Increment(ref _inFlightHookCalls);
        try
        {
            if (IsDisposed)
                return hook.Original(fileHandler, descriptor, priority, isSync);

            var readFile = _readFile;
            FontEntry? entry = null;
            string? localPath = null;
            try
            {
                if (descriptor is not null
                    && descriptor->ResourceHandle is not null
                    && readFile is not null
                    && _registry.TryResolveLocalPath(descriptor->ResourceHandle, out entry)
                    && entry is not null)
                {
                    localPath = entry.Value.WindowsPath;
                    if (!FontPackFiles.FitsDescriptor(entry.Value.RootedPath) || !File.Exists(localPath))
                        entry = null;
                }
                else
                {
                    entry = null;
                }
            }
            catch (Exception ex)
            {
                try { _log.Warning(ex, "Font: could not read a game path; using the game's file."); }
                catch { }

                entry = null;
            }

            if (entry is null || readFile is null || localPath is null)
                return hook.Original(fileHandler, descriptor, priority, isSync);

            // Keep the stack interface buffer in this frame so it stays valid until ReadFile returns.
            // Shift FileInterface by +1 byte so +0x21 lands on an even char boundary (Penumbra's layout).
            var bufferCharLength = InterfaceCharLength;
            var interfaceChars = stackalloc char[bufferCharLength];

            // The descriptor must not keep a pointer to this frame or the local path, so put the
            // caller's values back before returning, the same way the text writers do.
            Span<char> originalPath = stackalloc char[FilePathLength];
            CaptureDescriptor(descriptor, out var originalMode, out var originalInterface, originalPath);

            byte result = 0;
            var calledReadFile = false;
            Exception? failure = null;
            try
            {
                WriteUnpackedPath(descriptor, localPath, interfaceChars, bufferCharLength);
                result = readFile(fileHandler, descriptor, priority, isSync);
                calledReadFile = true;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                RestoreDescriptor(descriptor, originalMode, originalInterface, originalPath);
            }

            if (failure is not null && !calledReadFile)
            {
                // Never throw through the file thread: a managed exception here crashes the game.
                try { _log.Warning(failure, "Font: could not read a font from disk; using the game's file."); }
                catch { }

                return hook.Original(fileHandler, descriptor, priority, isSync);
            }

            Volatile.Write(ref _servedAnyFont, true);

            try
            {
                if (_loggedRedirects.TryAdd("read:" + localPath, 0))
                {
                    _log.Debug(
                        "Font: read {LocalPath} from disk (sync {IsSync}, result {Result}, fileSize {FileSize}).",
                        localPath,
                        isSync,
                        result,
                        descriptor->ResourceHandle is null ? 0u : descriptor->ResourceHandle->FileSize);
                }
            }
            catch { }

            return result;
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightHookCalls);
        }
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
    /// path from <c>FilePath</c> and from <c>FileInterface + 0x21</c>, and writes the loaded size
    /// at <c>FileInterface + 8</c>. Shifting <c>FileInterface</c> by one byte puts that path on an
    /// aligned <c>char</c> boundary, and the size lands in the caller's buffer.
    /// </summary>
    /// <remarks>
    /// The interface buffer must be the caller's, not a pointer into the descriptor: the game's
    /// loose-file branch writes eight bytes at <c>FileInterface + 8</c>, and the descriptor at
    /// <c>FilePath - 0x21</c> puts that write on the resource handle at <c>+0x50</c>.
    /// </remarks>
    internal static void WriteUnpackedPath(
        SeFileDescriptor* descriptor,
        string localPath,
        char* interfaceChars,
        int interfaceCharLength)
    {
        descriptor->FileMode = FileMode.LoadUnpackedResource;

        // Never let a path that slipped through the length checks throw on the file thread.
        var path = localPath.AsSpan();
        var pathBuffer = new Span<char>(descriptor->FilePath, FilePathLength);
        pathBuffer.Clear();
        path[..Math.Min(path.Length, FilePathLength - 1)].CopyTo(pathBuffer);

        var interfaceSpan = new Span<char>(interfaceChars, interfaceCharLength);
        interfaceSpan.Clear();
        var interfacePath = interfaceSpan[FileInterfaceCharOffset..];
        path[..Math.Min(path.Length, interfacePath.Length - 1)].CopyTo(interfacePath);
        descriptor->FileInterface = (byte*)interfaceChars + 1;
    }

    /// <summary>Remembers the descriptor fields <see cref="WriteUnpackedPath"/> changes.</summary>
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

    /// <summary>Puts back what <see cref="CaptureDescriptor"/> saved.</summary>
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

    /// <summary>
    /// The game asks whether a texture's file has a state in its resource state file. A file on
    /// disk has none, so this answers "no" for our textures and remembers it on this thread. The
    /// normal load then fails on purpose, and <see cref="OnTextureOnLoad"/> loads the file locally.
    /// </summary>
    private nint OnCheckFileState(nint service, ulong crc64)
    {
        var hook = _checkFileStateHook;
        if (hook is null)
            return 0;

        Interlocked.Increment(ref _inFlightHookCalls);
        try
        {
            if (IsDisposed)
                return hook.Original(service, crc64);

            var matched = false;
            try
            {
                matched = _registry.ContainsTexture(crc64);
            }
            catch (Exception ex)
            {
                try { _log.Warning(ex, "Font: could not check a texture state; using the game's answer."); }
                catch { }
            }

            if (matched)
            {
                _textureFailedOnPurpose = true;
                try
                {
                    if (_loggedRedirects.TryAdd($"crc:{crc64:X16}", 0))
                        _log.Debug("Font: texture state asked for {Crc64:X16}; answering absent.", crc64);
                }
                catch { }

                return 0;
            }

            return hook.Original(service, crc64);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightHookCalls);
        }
    }

    /// <summary>
    /// After a texture load that failed on purpose, loads the replaced file with the game's own
    /// local texture loader, so the handle ends up with a real texture instead of a failed state.
    /// </summary>
    private byte OnTextureOnLoad(TextureResourceHandle* handle, SeFileDescriptor* descriptor, byte unknown)
    {
        var hook = _textureOnLoadHook;
        var loadLocal = _loadTexFileLocal;
        var updateCategory = _updateTexCategory;
        if (hook is null || loadLocal is null || updateCategory is null)
            return 0;

        Interlocked.Increment(ref _inFlightHookCalls);
        try
        {
            if (IsDisposed)
                return hook.Original(handle, descriptor, unknown);

            _textureFailedOnPurpose = false;
            var result = hook.Original(handle, descriptor, unknown);
            var failedOnPurpose = _textureFailedOnPurpose;
            _textureFailedOnPurpose = false;

            if (!failedOnPurpose || handle is null || descriptor is null)
                return result;

            try
            {
                // A flag left over from another texture must never send a game texture to the local loader.
                if (!_registry.TryResolveLocalPath((ResourceHandle*)handle, out var entry) || entry is null)
                {
                    try
                    {
                        if (_loggedRedirects.TryAdd("texmiss:" + (nint)handle, 0))
                        {
                            _log.Debug(
                                "Font: texture load {Path} failed but it is not one of our files; the game keeps its result.",
                                ReadGamePath((ResourceHandle*)handle) ?? "(no path)");
                        }
                    }
                    catch { }

                    return result;
                }

                var localPath = entry.Value.WindowsPath;
                var lod = LevelOfDetail(handle);
                result = loadLocal(handle, lod, descriptor, unknown);
                updateCategory(handle);

                try
                {
                    if (_loggedRedirects.TryAdd("tex:" + localPath, 0))
                    {
                        _log.Debug(
                            "Font: texture {LocalPath} loaded locally (result {Result}, lod {Lod}, mode {Mode}, loadState {LoadState}, texture {HasTexture}).",
                            localPath,
                            result,
                            lod,
                            (int)descriptor->FileMode,
                            (int)handle->LoadState,
                            handle->Texture is not null);
                    }
                }
                catch { }
            }
            catch (Exception ex)
            {
                try { _log.Warning(ex, "Font: the local texture load failed; the game keeps its result."); }
                catch { }
            }

            return result;
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightHookCalls);
        }
    }

    private int LevelOfDetail(TextureResourceHandle* handle)
        => LodFor(handle->ChangeLod, _lodConfig == 0 ? (byte)0 : *(byte*)_lodConfig);

    /// <summary>
    /// The level of detail the game's own texture load would pick. Copied from Penumbra: the
    /// setting byte plus the game's own offset, and only a value of <c>0xFF</c> asks for level 2.
    /// </summary>
    internal static int LodFor(bool changeLod, byte lodConfig)
        => changeLod && (byte)(lodConfig + 0x0E) == byte.MaxValue ? 2 : 0;


    private delegate ResourceHandle* GetResourceSyncDelegate(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        GetResourceParameters* parameters,
        void* unkDebugPtr,
        uint unkDebugInt);

    private delegate ResourceHandle* GetResourceAsyncDelegate(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        GetResourceParameters* parameters,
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

    private delegate nint CheckFileStateDelegate(nint service, ulong crc64);

    private delegate byte TextureOnLoadDelegate(
        TextureResourceHandle* handle,
        SeFileDescriptor* descriptor,
        byte unknown);

    private delegate byte LoadTexFileLocalDelegate(
        TextureResourceHandle* handle,
        int levelOfDetail,
        SeFileDescriptor* descriptor,
        byte unknown);

    private delegate void UpdateTexCategoryDelegate(TextureResourceHandle* handle);

    /// <summary>
    /// The parameters a resource request may carry. A read of one segment of a file keys the
    /// resource by that segment as well as its path, so such a request is not redirected.
    /// </summary>
    [StructLayout(LayoutKind.Explicit)]
    internal struct GetResourceParameters
    {
        [FieldOffset(0x14)] public uint SegmentLength;
    }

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
