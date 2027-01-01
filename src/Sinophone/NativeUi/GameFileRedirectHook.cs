using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using ClientFileDescriptor = FFXIVClientStructs.FFXIV.Client.System.File.FileDescriptor;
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

    internal const int MaxLoggedMisses = 2048;

    private readonly IGameInteropProvider _interop;
    private readonly ISigScanner _sigScanner;
    private readonly PluginLog _log;
    private readonly Func<string, string?> _resolve;
    private readonly Action<string>? _onRead;
    private readonly ConcurrentDictionary<string, byte> _loggedMisses = new(StringComparer.OrdinalIgnoreCase);

    private Hook<ReadSqPackDelegate>? _hook;
    private int _inFlightCalls;
    private int _disposed;

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    internal static bool TryRecordBounded(ConcurrentDictionary<string, byte> map, string key, int maxEntries)
        => map.Count < maxEntries && map.TryAdd(key, 0);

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
        if (IsDisposed)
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

    private byte OnReadSqPack(nint fileHandler, ClientFileDescriptor* descriptor, int priority, bool isSync)
    {
        var hook = _hook;
        if (hook is null)
            return 0;

        Interlocked.Increment(ref _inFlightCalls);
        try
        {
            if (IsDisposed)
                return hook.Original(fileHandler, descriptor, priority, isSync);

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
                try { _log.Debug(ex, "Native pages: could not read a game path."); }
                catch { }
            }

            if (gamePath is null)
                return hook.Original(fileHandler, descriptor, priority, isSync);

            try
            {
                _onRead?.Invoke(gamePath);
            }
            catch (Exception ex)
            {
                try { _log.Debug(ex, "Native pages: read callback failed for {Path}.", gamePath); }
                catch { }
            }

            string? localPath = null;
            try
            {
                localPath = _resolve(gamePath);
            }
            catch (Exception ex)
            {
                try { _log.Debug(ex, "Native pages: could not resolve {Path}.", gamePath); }
                catch { }
            }

            if (localPath is null)
            {
                try
                {
                    if (TryRecordBounded(_loggedMisses, gamePath, MaxLoggedMisses))
                        _log.Debug("Native pages: no page for {Path}", gamePath);
                }
                catch { }

                return hook.Original(fileHandler, descriptor, priority, isSync);
            }

            if (!FileDescriptorRedirect.FitsDescriptor(localPath))
            {
                try
                {
                    if (TryRecordBounded(_loggedMisses, "len:" + gamePath, MaxLoggedMisses))
                    {
                        _log.Warning(
                            "Native pages: local path for {Path} is {Length} characters (limit {Limit}); keeping the game's file.",
                            gamePath,
                            localPath.Length,
                            FileDescriptorRedirect.FilePathLength - 1);
                    }
                }
                catch { }

                return hook.Original(fileHandler, descriptor, priority, isSync);
            }

            // One owner per descriptor. A descriptor that already asks for a loose file was rewritten
            // by another redirect (this page on an earlier read, the font pack, or another plugin), and
            // its handle state belongs to that owner. Serving on top of it hides what the game's own
            // completion path expects, and a wrong handle state there crashes the file thread.
            if (descriptor->FileMode == FileMode.LoadUnpackedResource)
            {
                try
                {
                    if (TryRecordBounded(_loggedMisses, "mode:" + gamePath, MaxLoggedMisses))
                    {
                        _log.Debug(
                            "Native pages: {Path} already asks for a loose file; the game keeps this read.",
                            gamePath);
                    }
                }
                catch { }

                return hook.Original(fileHandler, descriptor, priority, isSync);
            }

            // The game's loose-file branch reads the wide path at FileInterface + 0x21 and writes the
            // loaded size at FileInterface + 8. Both must land in a buffer of ours: at
            // FilePath - 0x21 the second write would land on the resource handle at +0x50 and corrupt
            // its pointer, which crashed the file thread.
            var interfaceChars = stackalloc char[FileDescriptorRedirect.InterfaceCharLength];

            Span<char> originalPath = stackalloc char[FileDescriptorRedirect.FilePathLength];
            FileDescriptorRedirect.CaptureDescriptor(
                descriptor,
                out var originalMode,
                out var originalInterface,
                originalPath);

            byte result = 0;
            var calledOriginal = false;
            Exception? failure = null;
            try
            {
                FileDescriptorRedirect.WriteUnpackedPath(
                    descriptor,
                    localPath,
                    interfaceChars,
                    FileDescriptorRedirect.InterfaceCharLength);

                // Log before the read: a crash inside the served read would otherwise leave no record
                // of which page the file thread was given.
                try { _log.Debug("Native pages: serving {Path} from {LocalPath}.", gamePath, localPath); }
                catch { }

                result = hook.Original(fileHandler, descriptor, priority, isSync);
                calledOriginal = true;
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                // The descriptor is game memory. Put it back, so a later read of the same descriptor
                // starts from the game's own mode and path and not from this page's loose-file state.
                FileDescriptorRedirect.RestoreDescriptor(descriptor, originalMode, originalInterface, originalPath);
            }

            if (failure is not null && !calledOriginal)
            {
                // Never throw through the file thread: a managed exception here crashes the game.
                try { _log.Warning(failure, "Native pages: could not read {Path} from disk; using the game's file.", gamePath); }
                catch { }

                return hook.Original(fileHandler, descriptor, priority, isSync);
            }

            try
            {
                _log.Debug(
                    "Native pages: served {Path} (result {Result}, size {Size}).",
                    gamePath,
                    result,
                    descriptor->ResourceHandle is null ? 0u : descriptor->ResourceHandle->FileSize);
            }
            catch { }

            return result;
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightCalls);
        }
    }

    /// <summary>
    /// A cheap suffix check so a texture or model read does not pay for a UTF-8 string. The name
    /// is a null-terminated UTF-8 path.
    /// </summary>
    internal static bool LooksLikeExd(ResourceHandle* handle)
    {
        if (handle is null)
            return false;

        var bytes = handle->FileName.AsSpan();
        var nul = bytes.IndexOf((byte)0);
        if (nul >= 0)
            bytes = bytes[..nul];

        return bytes.Length >= 4
            && bytes[^4] == (byte)'.'
            && (bytes[^3] | 0x20) == (byte)'e'
            && (bytes[^2] | 0x20) == (byte)'x'
            && (bytes[^1] | 0x20) == (byte)'d';
    }

    private static string? ReadGamePath(ResourceHandle* handle)
    {
        var bytes = handle->FileName.AsSpan();
        var nul = bytes.IndexOf((byte)0);
        if (nul >= 0)
            bytes = bytes[..nul];

        return bytes.IsEmpty ? null : Encoding.UTF8.GetString(bytes);
    }

    private void DisposeHook()
    {
        _hook?.Disable();
        var drained = FileDescriptorRedirect.WaitForZero(ref _inFlightCalls, TimeSpan.FromMilliseconds(350));
        if (!drained)
            _log.Warning("Native pages: timed out waiting for in-flight file read calls during dispose.");

        _hook?.Dispose();
        _hook = null;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        DisposeHook();
    }

    private delegate byte ReadSqPackDelegate(
        nint fileHandler,
        ClientFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync);
}
