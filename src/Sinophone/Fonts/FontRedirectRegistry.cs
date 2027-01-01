using System.Collections.Concurrent;
using System.Runtime.InteropServices;

using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;

namespace Sinophone.Fonts;

/// <summary>
/// Thread-safe session registry for redirected font files.
/// <para/>
/// Active game-path routing is swapped atomically for <c>GetResourceSync</c> and
/// <c>GetResourceAsync</c>. Meanwhile, rooted paths, texture CRC64 keys, and allocated UTF-8
/// path buffers remain append-only for the lifetime of the session so asynchronous
/// <c>FileThread</c> reads from an earlier pack never race a pack switch or hit freed memory.
/// </summary>
internal sealed unsafe class FontRedirectRegistry : IDisposable
{
    private static readonly IReadOnlyDictionary<string, FontReplacementService.FontEntry> EmptyRoutes =
        new Dictionary<string, FontReplacementService.FontEntry>(StringComparer.OrdinalIgnoreCase);

    private readonly object _allocationGate = new();
    private readonly ConcurrentDictionary<string, FontReplacementService.FontEntry> _sessionByRootedPath =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<ulong, byte> _sessionTextureCrc64s = new();
    private readonly ConcurrentDictionary<string, byte> _servedPackIds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _deferredRemovals = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<nint> _allocatedPointers = new();

    private IReadOnlyDictionary<string, FontReplacementService.FontEntry> _activeByGamePath = EmptyRoutes;
    private int _disposed;

    public int ActiveCount => Volatile.Read(ref _activeByGamePath).Count;

    public int SessionRootedPathCount => _sessionByRootedPath.Count;

    public int SessionTextureCrcCount => _sessionTextureCrc64s.Count;

    public int AllocatedPointerCount => _allocatedPointers.Count;

    /// <summary>
    /// Registers every file in <paramref name="localPaths"/> into the append-only session tables,
    /// then atomically swaps the active game-path routing table.
    /// </summary>
    public int Activate(string packId, IReadOnlyDictionary<string, string> localPaths)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return 0;

        var nextActive = new Dictionary<string, FontReplacementService.FontEntry>(
            localPaths.Count,
            StringComparer.OrdinalIgnoreCase);

        lock (_allocationGate)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return 0;

            foreach (var (gamePath, windowsPath) in localPaths)
            {
                // Windows wants backslashes and the game's file key wants forward slashes.
                var rootedPath = windowsPath.Replace('\\', '/');
                if (!FontPackFiles.FitsDescriptor(rootedPath))
                    continue;

                var isTexture = gamePath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase);
                if (!_sessionByRootedPath.TryGetValue(rootedPath, out var entry))
                {
                    var utf8 = Encoding.UTF8.GetBytes(rootedPath);
                    var pointer = Marshal.AllocHGlobal(utf8.Length + 1);
                    Marshal.Copy(utf8, 0, pointer, utf8.Length);
                    Marshal.WriteByte(pointer, utf8.Length, 0);
                    _allocatedPointers.Enqueue(pointer);

                    entry = new FontReplacementService.FontEntry(
                        windowsPath,
                        rootedPath,
                        pointer,
                        FontReplacementService.ComputePathHash(rootedPath),
                        isTexture ? FontReplacementService.ComputeFileCrc64(rootedPath) : 0);

                    _sessionByRootedPath[rootedPath] = entry;
                }

                nextActive[gamePath] = entry;
                if (isTexture && entry.TextureCrc64 != 0)
                    _sessionTextureCrc64s.TryAdd(entry.TextureCrc64, 0);
            }

            if (!string.IsNullOrEmpty(packId))
                _servedPackIds.TryAdd(packId, 0);

            // Publish active routes only after the session maps contain every entry that
            // FileThread could possibly see once GetResourceSync/Async rewrites a request.
            Interlocked.Exchange(ref _activeByGamePath, nextActive);
        }

        return nextActive.Count;
    }

    /// <summary>Stops redirecting new resource requests while keeping session tables valid for in-flight reads.</summary>
    public void ClearActiveRoutes()
        => Interlocked.Exchange(ref _activeByGamePath, EmptyRoutes);

    internal static bool HasFontExtensionBytes(ReadOnlySpan<byte> raw)
    {
        var nul = raw.IndexOf((byte)0);
        if (nul >= 0)
            raw = raw[..nul];

        if (raw.Length < 4)
            return false;

        var b0 = raw[^4];
        var b1 = (byte)(raw[^3] | 0x20);
        var b2 = (byte)(raw[^2] | 0x20);
        var b3 = (byte)(raw[^1] | 0x20);
        return b0 == (byte)'.'
               && ((b1 == (byte)'f' && b2 == (byte)'d' && b3 == (byte)'t')
                   || (b1 == (byte)'t' && b2 == (byte)'e' && b3 == (byte)'x'));
    }

    internal static bool IsFontGamePathBytes(ReadOnlySpan<byte> raw)
    {
        var nul = raw.IndexOf((byte)0);
        if (nul >= 0)
            raw = raw[..nul];

        ReadOnlySpan<byte> prefix = "common/font/"u8;
        if (raw.Length < prefix.Length + 4)
            return false;

        for (var i = 0; i < prefix.Length; i++)
        {
            var b = raw[i];
            if (b == (byte)'\\')
                b = (byte)'/';
            else if (b is >= (byte)'A' and <= (byte)'Z')
                b = (byte)(b | 0x20);

            if (b != prefix[i])
                return false;
        }

        return HasFontExtensionBytes(raw);
    }

    public bool TryRedirect(ref byte* path, bool isPartialRead, out uint redirectedHash)
    {
        redirectedHash = 0;
        if (path is null || isPartialRead || Volatile.Read(ref _disposed) != 0)
            return false;

        var active = Volatile.Read(ref _activeByGamePath);
        if (active.Count == 0)
            return false;

        var span = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(path);
        if (!IsFontGamePathBytes(span))
            return false;

        var gamePath = Encoding.UTF8.GetString(span);
        if (!active.TryGetValue(gamePath, out var entry))
            return false;

        path = (byte*)entry.RootedPathUtf8;
        redirectedHash = entry.RootedPathHash;
        return true;
    }

    public bool TryResolveLocalPath(ResourceHandle* handle, out FontReplacementService.FontEntry? entry)
    {
        entry = null;
        if (handle is null || Volatile.Read(ref _disposed) != 0)
            return false;

        var rawBytes = handle->FileName.AsSpan();
        if (!HasFontExtensionBytes(rawBytes))
            return false;

        var handlePath = FontReplacementService.ReadGamePath(handle);
        if (handlePath is null || !_sessionByRootedPath.TryGetValue(handlePath, out var found))
            return false;

        entry = found;
        return true;
    }

    public bool ContainsTexture(ulong crc64)
        => crc64 != 0
           && Volatile.Read(ref _disposed) == 0
           && _sessionTextureCrc64s.ContainsKey(crc64);

    public bool WasPackServed(string packId)
        => !string.IsNullOrEmpty(packId) && _servedPackIds.ContainsKey(packId);

    public void DeferPackRemoval(string packId)
    {
        if (!string.IsNullOrEmpty(packId))
            _deferredRemovals.TryAdd(packId, 0);
    }

    public bool IsPendingRemoval(string packId)
        => !string.IsNullOrEmpty(packId) && _deferredRemovals.ContainsKey(packId);

    public IReadOnlyList<string> DrainDeferredRemovals()
    {
        var drained = _deferredRemovals.Keys.ToArray();
        foreach (var id in drained)
            _deferredRemovals.TryRemove(id, out _);

        return drained;
    }

    public void Dispose() => Dispose(freeUnmanagedMemory: true);

    internal void Dispose(bool freeUnmanagedMemory)
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        ClearActiveRoutes();
        lock (_allocationGate)
        {
            if (freeUnmanagedMemory)
            {
                while (_allocatedPointers.TryDequeue(out var ptr))
                    Marshal.FreeHGlobal(ptr);
            }

            _sessionByRootedPath.Clear();
            _sessionTextureCrc64s.Clear();
        }
    }
}
