using System.Collections.Concurrent;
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
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
internal sealed unsafe class GameFileRedirectHook : IDisposable
{
    // Penumbra calls this ReadSqPack, but ClientStructs names the dispatcher DoFileJob. It reads
    // FileDescriptor.FileMode and chooses the read path. ReadSqPack is a different function that
    // sees archives only; redirecting here lets the game's own loose-file branch parse the page.
    private const string ReadSqPackSignature = "40 56 41 56 48 83 EC ?? 0F BE 02";

    private readonly IGameInteropProvider _interop;
    private readonly ISigScanner _sigScanner;
    private readonly PluginLog _log;
    private readonly Func<string, string?> _resolve;
    private readonly Action<string>? _onRead;
    private readonly ConcurrentDictionary<string, byte> _loggedMisses = new(StringComparer.OrdinalIgnoreCase);

    private Hook<ReadSqPackDelegate>? _hook;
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

    public void ClearLoggedMisses() => _loggedMisses.Clear();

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
            if (_loggedMisses.TryAdd(gamePath, 0))
                _log.Debug("Native pages: no page for {Path}", gamePath);
            return hook.Original(fileHandler, descriptor, priority, isSync);
        }

        // One owner per descriptor. A descriptor that already asks for a loose file was rewritten
        // by another redirect (this page on an earlier read, the font pack, or another plugin), and
        // its handle state belongs to that owner. Serving on top of it hides what the game's own
        // completion path expects, and a wrong handle state there crashes the file thread.
        if (descriptor->FileMode == FileMode.LoadUnpackedResource)
        {
            if (_loggedMisses.TryAdd("mode:" + gamePath, 0))
            {
                _log.Debug(
                    "Native pages: {Path} already asks for a loose file; the game keeps this read.",
                    gamePath);
            }

            return hook.Original(fileHandler, descriptor, priority, isSync);
        }

        // The game's loose-file branch reads the wide path at FileInterface + 0x21 and writes the
        // loaded size at FileInterface + 8. Both must land in a buffer of ours: at
        // FilePath - 0x21 the second write would land on the resource handle at +0x50 and corrupt
        // its pointer, which crashed the file thread.
        var interfaceChars = stackalloc char[FontReplacementService.InterfaceCharLength];

        Span<char> originalPath = stackalloc char[FontPackFiles.MaxLocalPathLength];
        FontReplacementService.CaptureDescriptor(
            descriptor,
            out var originalMode,
            out var originalInterface,
            originalPath);

        byte result = 0;
        Exception? failure = null;
        try
        {
            FontReplacementService.WriteUnpackedPath(
                descriptor,
                localPath,
                interfaceChars,
                FontReplacementService.InterfaceCharLength);

            // Log before the read: a crash inside the served read would otherwise leave no record
            // of which page the file thread was given.
            _log.Debug("Native pages: serving {Path} from {LocalPath}.", gamePath, localPath);

            result = hook.Original(fileHandler, descriptor, priority, isSync);
            _log.Debug(
                "Native pages: served {Path} (result {Result}, size {Size}).",
                gamePath,
                result,
                descriptor->ResourceHandle is null ? 0u : descriptor->ResourceHandle->FileSize);
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            // The descriptor is game memory. Put it back, so a later read of the same descriptor
            // starts from the game's own mode and path and not from this page's loose-file state.
            FontReplacementService.RestoreDescriptor(descriptor, originalMode, originalInterface, originalPath);
        }

        if (failure is not null)
        {
            // Never throw through the file thread: a managed exception here crashes the game.
            _log.Warning(failure, "Native pages: could not read {Path} from disk; using the game's file.", gamePath);
            return hook.Original(fileHandler, descriptor, priority, isSync);
        }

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
}
