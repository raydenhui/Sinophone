using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;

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

    private const int FileInterfaceOffset = 0x30;
    private const int ResourceHandleOffset = 0x50;
    private const int FilePathOffset = 0x70;
    private const int FilePathLength = 260;
    private const int FileInterfacePathOffset = 0x21;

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

    private byte OnReadSqPack(nint fileHandler, SeFileDescriptor* descriptor, int priority, bool isSync)
    {
        var hook = _hook;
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
            _log.Debug(ex, "Native pages: could not read a game path.");
        }

        if (gamePath is not null && gamePath.EndsWith(".exd", StringComparison.OrdinalIgnoreCase))
        {
            _onRead?.Invoke(gamePath);

            if (_readFile is not null)
            {
                var localPath = _resolve(gamePath);
                if (localPath is not null && localPath.Length < FilePathLength)
                {
                    _log.Debug("Native pages: served {Path}", gamePath);
                    WriteUnpackedPath(descriptor, localPath);
                    return _readFile(fileHandler, descriptor, priority, isSync);
                }

                if (_loggedMisses.Add(gamePath))
                    _log.Debug("Native pages: no page for {Path}", gamePath);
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
