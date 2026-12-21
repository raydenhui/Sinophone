using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using Sinophone.Fonts;
using ClientFileDescriptor = FFXIVClientStructs.FFXIV.Client.System.File.FileDescriptor;
using FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode;

namespace Sinophone.Tests;

public class FontReplacementTests
{
    [Theory]
    [InlineData("common/font/axis_12.fdt", "C:/mods/axis_12.fdt", true)]
    [InlineData("common/font/axis_12.fdt", "COMMON/FONT/AXIS_12.FDT", false)]
    [InlineData("common/font/axis_12.fdt", "", false)]
    [InlineData("common/font/axis_12.fdt", null, false)]
    public void IsReplacedPath_OnlyCountsADifferentFile(
        string gamePath, string? resolved, bool expected)
        => Assert.Equal(expected, FontReplacementService.IsReplacedPath(gamePath, resolved));

    [Fact]
    public unsafe void SeFileDescriptor_LayoutMatchesClientStructsFileDescriptor()
    {
        Assert.Equal(sizeof(ClientFileDescriptor), sizeof(FontReplacementService.SeFileDescriptor));

        FontReplacementService.SeFileDescriptor descriptor = default;
        var baseAddress = (byte*)&descriptor;

        Assert.Equal(
            Marshal.OffsetOf<ClientFileDescriptor>(nameof(ClientFileDescriptor.FileMode)).ToInt32(),
            (int)((byte*)&descriptor.FileMode - baseAddress));
        Assert.Equal(
            Marshal.OffsetOf<ClientFileDescriptor>(nameof(ClientFileDescriptor.FileInterface)).ToInt32(),
            (int)((byte*)&descriptor.FileInterface - baseAddress));
        Assert.Equal(
            Marshal.OffsetOf<ClientFileDescriptor>(nameof(ClientFileDescriptor.ResourceHandle)).ToInt32(),
            (int)((byte*)&descriptor.ResourceHandle - baseAddress));
        Assert.Equal(
            Marshal.OffsetOf<ClientFileDescriptor>(nameof(ClientFileDescriptor.Next)).ToInt32() + IntPtr.Size,
            (int)((byte*)descriptor.FilePath - baseAddress));
    }

    [Fact]
    public void ComputePathHash_MatchesGameCaseInsensitiveCrc32()
    {
        Assert.Equal(0x05A36F0Du, FontReplacementService.ComputePathHash("common/font/font1.tex"));
        Assert.Equal(
            FontReplacementService.ComputePathHash("common/font/font1.tex"),
            FontReplacementService.ComputePathHash("COMMON/FONT/FONT1.TEX"));
        Assert.Equal(
            FontReplacementService.ComputePathHash(@"c:\users\test\fonts\axis_12.fdt"),
            FontReplacementService.ComputePathHash(@"C:\Users\Test\Fonts\Axis_12.fdt"));
    }

    [Fact]
    public void ComputeFileCrc64_PutsTheFolderInTheHighWordAndTheNameInTheLowWord()
    {
        const string rooted = "C:/Users/Test/Sinophone/fonts/AXIS_12.FDT";
        var folder = FontReplacementService.ComputePathHash("c:/users/test/sinophone/fonts");
        var file = FontReplacementService.ComputePathHash("axis_12.fdt");

        Assert.Equal(((ulong)folder << 32) | file, FontReplacementService.ComputeFileCrc64(rooted));
        Assert.Equal(
            FontReplacementService.ComputeFileCrc64(rooted),
            FontReplacementService.ComputeFileCrc64("C:/Users/Test/Sinophone/fonts/axis_12.fdt"));
    }

    [Fact]
    public void AsciiLower_LeavesNonAsciiCharactersAlone()
    {
        Assert.Equal("c:/users/rayde/字型/a.fdt", FontReplacementService.AsciiLower("C:/Users/Rayde/字型/A.FDT"));
        Assert.Equal(@"c:\fonts\a.fdt", FontReplacementService.AsciiLower(@"C:\Fonts\A.fdt"));
    }

    [Fact]
    public void LodFor_MatchesPenumbra()
    {
        Assert.Equal(0, FontReplacementService.LodFor(changeLod: false, lodConfig: 241));
        Assert.Equal(2, FontReplacementService.LodFor(changeLod: true, lodConfig: 241));
        Assert.Equal(0, FontReplacementService.LodFor(changeLod: true, lodConfig: 0));
    }

    [Fact]
    public unsafe void ReadGamePath_ReadsShortAndLongStdStringsAndTrimsNulls()
    {
        Assert.Null(FontReplacementService.ReadGamePath(null));

        ResourceHandle handle = default;
        Assert.Null(FontReplacementService.ReadGamePath(&handle));

        var heapToFree = SetStdString(&handle.FileName, "a.fdt\0");
        try
        {
            Assert.Equal("a.fdt", FontReplacementService.ReadGamePath(&handle));
        }
        finally
        {
            if (heapToFree != 0)
                Marshal.FreeHGlobal(heapToFree);
        }

        const string longPath = @"C:\Users\rayde\AppData\Roaming\XIVLauncher\pluginConfigs\Sinophone\fonts\trumpgothic_184.fdt";
        heapToFree = SetStdString(&handle.FileName, longPath);
        try
        {
            Assert.Equal(longPath, FontReplacementService.ReadGamePath(&handle));
        }
        finally
        {
            if (heapToFree != 0)
                Marshal.FreeHGlobal(heapToFree);
        }
    }

    [Fact]
    public unsafe void WriteUnpackedPath_WritesDescriptorAndCallerInterfaceBuffer()
    {
        const string localPath = @"C:\fonts\axis_12.fdt";
        var descriptor = new FontReplacementService.SeFileDescriptor
        {
            FileMode = FileMode.LoadSqPackResource,
        };
        var interfaceCharLength = 0x11 + FontPackFiles.MaxLocalPathLength + 1;
        var interfaceChars = stackalloc char[interfaceCharLength];

        FontReplacementService.WriteUnpackedPath(&descriptor, localPath, interfaceChars, interfaceCharLength);

        Assert.Equal(FileMode.LoadUnpackedResource, descriptor.FileMode);
        Assert.Equal((nint)((byte*)interfaceChars + 1), (nint)descriptor.FileInterface);
        Assert.Equal(localPath, new string(descriptor.FilePath, 0, localPath.Length));
        Assert.Equal('\0', descriptor.FilePath[localPath.Length]);

        var writtenInterfacePath = new string((char*)((byte*)descriptor.FileInterface + 0x21), 0, localPath.Length);
        Assert.Equal(localPath, writtenInterfacePath);
        Assert.Equal('\0', *((char*)((byte*)descriptor.FileInterface + 0x21) + localPath.Length));
    }

    [Fact]
    public unsafe void WriteUnpackedPath_KeepsTheInterfaceAndItsSizeWriteOutsideTheDescriptor()
    {
        // The game's loose-file branch writes the loaded size at FileInterface + 8 and reads the
        // path at FileInterface + 0x21. An interface placed inside the descriptor, at FilePath -
        // 0x21, put that write on the resource handle at +0x50 and corrupted its pointer.
        const string localPath = @"C:\fonts\axis_12.fdt";
        var descriptor = new FontReplacementService.SeFileDescriptor
        {
            FileMode = FileMode.LoadSqPackResource,
            ResourceHandle = (ResourceHandle*)0x1122334455667788,
        };
        var interfaceChars = stackalloc char[FontReplacementService.InterfaceCharLength];

        FontReplacementService.WriteUnpackedPath(
            &descriptor, localPath, interfaceChars, FontReplacementService.InterfaceCharLength);

        var descriptorStart = (byte*)&descriptor;
        var descriptorEnd = descriptorStart + sizeof(FontReplacementService.SeFileDescriptor);
        var interfacePointer = (byte*)descriptor.FileInterface;

        Assert.True(interfacePointer >= (byte*)interfaceChars);
        Assert.True(interfacePointer + 8 < (byte*)interfaceChars + sizeof(char) * FontReplacementService.InterfaceCharLength);
        Assert.True(interfacePointer < descriptorStart || interfacePointer >= descriptorEnd);

        // The size write the game does must not reach the handle.
        *(ulong*)(interfacePointer + 8) = 0xDEADBEEF;
        Assert.Equal(unchecked((nint)0x1122334455667788), (nint)descriptor.ResourceHandle);
    }

    [Fact]
    public unsafe void CaptureAndRestoreDescriptor_PutsEveryFieldBackWithoutThrowing()
    {
        const string original = "common/font/axis_12.fdt";
        var descriptor = new FontReplacementService.SeFileDescriptor
        {
            FileMode = FileMode.LoadSqPackResource,
            FileInterface = (void*)0x1234,
        };
        original.AsSpan().CopyTo(new Span<char>(descriptor.FilePath, FontPackFiles.MaxLocalPathLength));

        // One char more than the buffer, like the bug that crashed the file thread: the restore
        // must copy only the buffer's length and never throw.
        Span<char> saved = stackalloc char[FontPackFiles.MaxLocalPathLength + 1];
        FontReplacementService.CaptureDescriptor(&descriptor, out var mode, out var iface, saved);

        var interfaceCharLength = 0x11 + FontPackFiles.MaxLocalPathLength + 1;
        var interfaceChars = stackalloc char[interfaceCharLength];
        FontReplacementService.WriteUnpackedPath(&descriptor, @"C:\fonts\axis_12.fdt", interfaceChars, interfaceCharLength);
        Assert.Equal(@"C:\fonts\axis_12.fdt", new string(descriptor.FilePath));

        FontReplacementService.RestoreDescriptor(&descriptor, mode, iface, saved);

        Assert.Equal(FileMode.LoadSqPackResource, descriptor.FileMode);
        Assert.Equal((nint)0x1234, (nint)descriptor.FileInterface);
        Assert.Equal(original, new string(descriptor.FilePath));
        Assert.Equal('\0', descriptor.FilePath[original.Length]);
    }

    [Fact]
    public unsafe void WriteUnpackedPath_ClearsTrailingCharactersFromPreviousPath()
    {
        const string longPath = @"C:\fonts\very_long_previous_font_path_name_trumpgothic_184.fdt";
        const string shortPath = @"C:\f\a.fdt";
        FontReplacementService.SeFileDescriptor descriptor = default;
        var interfaceCharLength = 0x11 + FontPackFiles.MaxLocalPathLength + 1;
        var interfaceChars = stackalloc char[interfaceCharLength];

        FontReplacementService.WriteUnpackedPath(&descriptor, longPath, interfaceChars, interfaceCharLength);
        FontReplacementService.WriteUnpackedPath(&descriptor, shortPath, interfaceChars, interfaceCharLength);

        Assert.Equal(shortPath, new string(descriptor.FilePath));
        for (var i = shortPath.Length; i < FontPackFiles.MaxLocalPathLength; i++)
            Assert.Equal('\0', descriptor.FilePath[i]);

        var interfacePathPtr = (char*)((byte*)descriptor.FileInterface + 0x21);
        Assert.Equal(shortPath, new string(interfacePathPtr));
        for (var i = shortPath.Length; i < FontPackFiles.MaxLocalPathLength; i++)
            Assert.Equal('\0', interfacePathPtr[i]);
    }

    private static unsafe nint SetStdString(FFXIVClientStructs.STD.StdString* stdString, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        stdString->Length = (ulong)bytes.Length;
        if (bytes.Length < 16)
        {
            stdString->Capacity = 15;
            for (var i = 0; i < bytes.Length; i++)
                stdString->Buffer[i] = bytes[i];
            stdString->Buffer[bytes.Length] = 0;
            return 0;
        }

        var ptr = Marshal.AllocHGlobal(bytes.Length + 1);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        Marshal.WriteByte(ptr, bytes.Length, 0);
        stdString->BufferPtr = (byte*)ptr;
        stdString->Capacity = (ulong)bytes.Length;
        return ptr;
    }
}
