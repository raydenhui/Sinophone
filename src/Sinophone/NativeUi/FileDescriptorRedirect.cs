using System.Diagnostics;
using ClientFileDescriptor = FFXIVClientStructs.FFXIV.Client.System.File.FileDescriptor;
using FileInterface = FFXIVClientStructs.FFXIV.Client.System.File.FileInterface;
using FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode;

namespace Sinophone.NativeUi;

/// <summary>
/// Shared ClientStructs <see cref="ClientFileDescriptor"/> redirection and teardown-wait helpers
/// used by both <c>FontReplacementService</c> and <c>GameFileRedirectHook</c>.
/// </summary>
internal static unsafe class FileDescriptorRedirect
{
    public const int FilePathLength = 260;
    public const int FileInterfaceCharOffset = 0x11;

    /// <summary>Characters a caller's interface buffer needs for <see cref="WriteUnpackedPath"/>.</summary>
    public const int InterfaceCharLength = FileInterfaceCharOffset + FilePathLength + 1;

    public static bool FitsDescriptor(string? path)
        => !string.IsNullOrEmpty(path) && path.Length < FilePathLength;

    /// <summary>
    /// Points the descriptor at a file on disk instead of the SqPack. The game reads the wide
    /// path from <c>FilePath</c> and from <c>FileInterface + 0x21</c>, and writes the loaded size
    /// at <c>FileInterface + 8</c>. Shifting <c>FileInterface</c> by one byte puts that path on an
    /// aligned <c>char</c> boundary, and the size lands in the caller's buffer.
    /// </summary>
    /// <remarks>
    /// The interface buffer must be the caller's, not a pointer into the descriptor: the game's
    /// loose-file branch writes eight bytes at <c>FileInterface + 8</c>, and placing it inside the
    /// descriptor at <c>FilePath - 0x21</c> overwrites <c>ResourceHandle</c> at <c>+0x50</c>.
    /// </remarks>
    public static void WriteUnpackedPath(
        ClientFileDescriptor* descriptor,
        string localPath,
        char* interfaceChars,
        int interfaceCharLength)
    {
        descriptor->FileMode = FileMode.LoadUnpackedResource;

        // Never let a path that slipped through the length checks throw on the file thread.
        var path = localPath.AsSpan();
        var pathBuffer = descriptor->FilePath;
        pathBuffer.Clear();
        path[..Math.Min(path.Length, pathBuffer.Length - 1)].CopyTo(pathBuffer);

        var interfaceSpan = new Span<char>(interfaceChars, interfaceCharLength);
        interfaceSpan.Clear();
        var interfacePath = interfaceSpan[FileInterfaceCharOffset..];
        path[..Math.Min(path.Length, interfacePath.Length - 1)].CopyTo(interfacePath);
        descriptor->FileInterface = (FileInterface*)((byte*)interfaceChars + 1);
    }

    /// <summary>Remembers the descriptor fields <see cref="WriteUnpackedPath"/> changes.</summary>
    public static void CaptureDescriptor(
        ClientFileDescriptor* descriptor,
        out FileMode fileMode,
        out FileInterface* fileInterface,
        Span<char> path)
    {
        fileMode = descriptor->FileMode;
        fileInterface = descriptor->FileInterface;
        descriptor->FilePath.CopyTo(path);
    }

    /// <summary>Puts back what <see cref="CaptureDescriptor"/> saved.</summary>
    public static void RestoreDescriptor(
        ClientFileDescriptor* descriptor,
        FileMode fileMode,
        FileInterface* fileInterface,
        ReadOnlySpan<char> path)
    {
        descriptor->FileMode = fileMode;
        descriptor->FileInterface = fileInterface;
        var dest = descriptor->FilePath;
        path[..dest.Length].CopyTo(dest);
    }

    public static bool WaitForZero(ref int counter, TimeSpan timeout)
    {
        var start = Stopwatch.GetTimestamp();
        while (Volatile.Read(ref counter) > 0)
        {
            if (Stopwatch.GetElapsedTime(start) >= timeout)
                return false;

            Thread.Sleep(1);
        }

        return true;
    }
}
