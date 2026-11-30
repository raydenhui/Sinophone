using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using Sinophone.Fonts;

using FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode;

namespace Sinophone.NativeUi;

/// <summary>
/// Points the game's file reader at a prepared <c>.exd</c> page.
/// </summary>
/// <remarks>
/// The signatures and descriptor layout are the same ones the font service uses. Only a path
/// the caller resolves is redirected; every other read, and every failure, goes to the game's
/// original reader.
/// </remarks>
internal sealed unsafe class GameFileRedirectHook : IDisposable
{
    private const string ReadSqPackSignature = "40 56 41 56 48 83 EC ?? 0F BE 02";
    private const string ReadFileSignature =
        "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 41 54 41 55 41 56 41 57 48 81 EC ?? ?? ?? ?? " +
        "48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 ?? ?? ?? ?? 48 63 42";

    // The path lives at FileInterface + 0x21. The buffer is shifted by one byte so that offset
    // lands on an even char boundary, the same layout Penumbra uses.
    private const int FileInterfaceCharOffset = 0x11;

    private readonly IGameInteropProvider _interop;
    private readonly ISigScanner _sigScanner;
    private readonly PluginLog _log;
    private readonly Func<string, string?> _resolve;
    private readonly Action<string>? _onRead;
    private readonly HashSet<string> _loggedMisses = new(StringComparer.OrdinalIgnoreCase);

    private Hook<ReadSqPackDelegate>? _hook;
    private ReadFileDelegate? _readFile;
    private bool _disposed;

    public GameFileRedirectHook(
        IGameInteropProvider interop,
        ISigScanner sigScanner,
        PluginLog log,
        Func<string, string?> resolve,
        Action<string>? onRead = null)
    {
        _interop = interop;
        _sigScanner = sigScanner;
        _log = log;
        _resolve = resolve;
        _onRead = onRead;
    }

    public bool IsHooked => _hook is not null;

    public bool Install(out string error)
    {
        error = string.Empty;
        if (_disposed)
        {
            error = "The file redirect is disposed.";
            return false;
        }

        if (_hook is not null)
            return true;

        try
        {
            var readSqPack = _sigScanner.ScanText(ReadSqPackSignature);
            var readFile = _sigScanner.ScanText(ReadFileSignature);
            _readFile = Marshal.GetDelegateForFunctionPointer<ReadFileDelegate>(readFile);
            _hook = _interop.HookFromAddress<ReadSqPackDelegate>(readSqPack, OnReadSqPack);
            _hook.Enable();
            _log.Debug("Native pages: the game file reader is redirected.");
            return true;
        }
        catch (Exception ex)
        {
            DisposeHook();
            error = $"The game file reader could not be hooked: {ex.Message}";
            _log.Warning(ex, "Native pages: file reader hook failed.");
            return false;
        }
    }

    private byte OnReadSqPack(nint fileHandler, FontReplacementService.SeFileDescriptor* descriptor, int priority, bool isSync)
    {
        var hook = _hook;
        if (hook is null)
            return 0;

        string? gamePath = null;
        try
        {
            if (descriptor is not null
                && descriptor->ResourceHandle is not null
                && descriptor->FileMode == FileMode.LoadSqPackResource
                && LooksLikeExd(descriptor->ResourceHandle))
            {
                gamePath = ReadGamePath(descriptor->ResourceHandle);
            }
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Native pages: could not read a game path.");
        }

        if (gamePath is null || !gamePath.EndsWith(".exd", StringComparison.OrdinalIgnoreCase))
            return hook.Original(fileHandler, descriptor, priority, isSync);

        _onRead?.Invoke(gamePath);

        var readFile = _readFile;
        if (readFile is null)
            return hook.Original(fileHandler, descriptor, priority, isSync);

        string? localPath = null;
        try
        {
            localPath = _resolve(gamePath);
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Native pages: could not resolve {Path}.", gamePath);
        }

        if (localPath is null || localPath.Length >= FontPackFiles.MaxLocalPathLength)
        {
            if (_loggedMisses.Add(gamePath))
                _log.Debug("Native pages: no page for {Path}", gamePath);
            return hook.Original(fileHandler, descriptor, priority, isSync);
        }

        // Keep the interface buffer alive until ReadFile returns, and put the caller's descriptor
        // back before returning. A pointer to this frame must not survive the read.
        var interfaceCharLength = FileInterfaceCharOffset + FontPackFiles.MaxLocalPathLength + 1;
        var interfaceChars = stackalloc char[interfaceCharLength];
        Span<char> originalPath = stackalloc char[FontPackFiles.MaxLocalPathLength];
        FontReplacementService.CaptureDescriptor(descriptor, out var originalMode, out var originalInterface, originalPath);

        byte result;
        try
        {
            FontReplacementService.WriteUnpackedPath(descriptor, localPath, interfaceChars, interfaceCharLength);
            result = readFile(fileHandler, descriptor, priority, isSync);
            _log.Debug(
                "Native pages: served {Path} (result {Result}, size {Size}).",
                gamePath,
                result,
                descriptor->ResourceHandle->FileSize);
        }
        catch (Exception ex)
        {
            // Never throw through the file thread: a managed exception here crashes the game.
            _log.Warning(ex, "Native pages: could not read {Path} from disk; using the game's file.", gamePath);
            FontReplacementService.RestoreDescriptor(descriptor, originalMode, originalInterface, originalPath);
            return hook.Original(fileHandler, descriptor, priority, isSync);
        }

        FontReplacementService.RestoreDescriptor(descriptor, originalMode, originalInterface, originalPath);
        return result;
    }

    /// <summary>
    /// A cheap suffix check so a texture or model read does not pay for a UTF-8 string. The name
    /// is a null-terminated UTF-8 path.
    /// </summary>
    private static bool LooksLikeExd(ResourceHandle* handle)
    {
        var bytes = handle->FileName.AsSpan();
        var end = bytes.Length;
        while (end > 0 && bytes[end - 1] == 0)
            end--;

        return end >= 4
            && bytes[end - 4] == (byte)'.'
            && (bytes[end - 3] | 0x20) == (byte)'e'
            && (bytes[end - 2] | 0x20) == (byte)'x'
            && (bytes[end - 1] | 0x20) == (byte)'d';
    }

    private static string? ReadGamePath(ResourceHandle* handle)
    {
        var bytes = handle->FileName.AsSpan();
        if (bytes.IsEmpty)
            return null;

        var path = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
        return path.Length == 0 ? null : path;
    }

    private void DisposeHook()
    {
        _hook?.Dispose();
        _hook = null;
        _readFile = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        DisposeHook();
    }

    private delegate byte ReadSqPackDelegate(
        nint fileHandler,
        FontReplacementService.SeFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync);

    private delegate byte ReadFileDelegate(
        nint fileHandler,
        FontReplacementService.SeFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync);
}
