using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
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
    public unsafe void FontRedirectMap_RedirectsAllSupportedFontPaths()
    {
        var entries = FontPackFiles.Required
            .Concat(["common/font/font_lobby1.tex", "common/font/axis_12_lobby.fdt"])
            .ToDictionary(
                static gamePath => gamePath,
                static gamePath => Path.Combine(@"C:\Users\Test\Sinophone\fonts", FontPackFiles.NameOf(gamePath)),
                StringComparer.OrdinalIgnoreCase);

        using var map = FontReplacementService.FontRedirectMap.Create(entries);
        Assert.Equal(entries.Count, map.Count);

        foreach (var (gamePath, windowsPath) in entries)
        {
            var rootedPath = windowsPath.Replace('\\', '/');
            foreach (var probePath in new[] { gamePath, gamePath.ToUpperInvariant() })
            {
                var probeBytes = Encoding.UTF8.GetBytes(probePath + "\0");
                fixed (byte* probePtr = probeBytes)
                {
                    var pathPtr = probePtr;
                    var redirected = map.TryRedirect(ref pathPtr, isPartialRead: false, out var hash);

                    Assert.True(redirected, $"Expected redirect for {probePath}");
                    Assert.NotEqual((nint)probePtr, (nint)pathPtr);
                    Assert.Equal(rootedPath, Marshal.PtrToStringUTF8((nint)pathPtr));
                    Assert.Equal(FontReplacementService.ComputePathHash(rootedPath), hash);
                }
            }
        }
    }

    [Fact]
    public unsafe void FontRedirectMap_LeavesUnknownNullEmptyAndPartialPathsUntouched()
    {
        using var map = FontReplacementService.FontRedirectMap.Create(new Dictionary<string, string>
        {
            ["common/font/font1.tex"] = @"C:\fonts\font1.tex",
        });

        byte* nullPtr = null;
        Assert.False(map.TryRedirect(ref nullPtr, isPartialRead: false, out var nullHash));
        Assert.Equal(0u, nullHash);

        var emptyBytes = new byte[] { 0 };
        fixed (byte* emptyPtr = emptyBytes)
        {
            var ptr = emptyPtr;
            Assert.False(map.TryRedirect(ref ptr, isPartialRead: false, out var emptyHash));
            Assert.Equal((nint)emptyPtr, (nint)ptr);
            Assert.Equal(0u, emptyHash);
        }

        var otherBytes = Encoding.UTF8.GetBytes("chara/human/c0101/obj/body/b0001/model/c0101b0001_top.mdl\0");
        fixed (byte* otherPtr = otherBytes)
        {
            var ptr = otherPtr;
            Assert.False(map.TryRedirect(ref ptr, isPartialRead: false, out var otherHash));
            Assert.Equal((nint)otherPtr, (nint)ptr);
            Assert.Equal(0u, otherHash);
        }

        // A partial read keys the resource by its segment too, so the font is not replaced.
        var fontBytes = Encoding.UTF8.GetBytes("common/font/font1.tex\0");
        fixed (byte* fontPtr = fontBytes)
        {
            var ptr = fontPtr;
            Assert.False(map.TryRedirect(ref ptr, isPartialRead: true, out var partialHash));
            Assert.Equal((nint)fontPtr, (nint)ptr);
            Assert.Equal(0u, partialHash);
        }
    }

    [Fact]
    public void FontRedirectMap_KnowsOnlyTexFilesAsTextures()
    {
        using var map = FontReplacementService.FontRedirectMap.Create(new Dictionary<string, string>
        {
            ["common/font/font1.tex"] = @"C:\fonts\font1.tex",
            ["common/font/axis_12.fdt"] = @"C:\fonts\axis_12.fdt",
        });

        Assert.True(map.ContainsTexture(FontReplacementService.ComputeFileCrc64("C:/fonts/font1.tex")));
        Assert.False(map.ContainsTexture(FontReplacementService.ComputeFileCrc64("C:/fonts/axis_12.fdt")));
        Assert.False(map.ContainsTexture(0));
    }

    [Fact]
    public unsafe void FontRedirectMap_SharesRootedEntryAcrossAliasedLobbyAndInGamePaths()
    {
        var aliased = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["common/font/font1.tex"] = @"C:\fonts\font1.tex",
            ["common/font/font_lobby1.tex"] = @"C:\fonts\font1.tex",
            ["common/font/axis_12.fdt"] = @"C:\fonts\axis_12.fdt",
            ["common/font/axis_12_lobby.fdt"] = @"C:\fonts\axis_12.fdt",
        };

        using var map = FontReplacementService.FontRedirectMap.Create(aliased);
        Assert.Equal(4, map.Count);
        Assert.True(map.ContainsTexture(FontReplacementService.ComputeFileCrc64("C:/fonts/font1.tex")));

        var inGameTex = Encoding.UTF8.GetBytes("common/font/font1.tex\0");
        var lobbyTex = Encoding.UTF8.GetBytes("common/font/font_lobby1.tex\0");
        fixed (byte* inGamePtr = inGameTex)
        fixed (byte* lobbyPtr = lobbyTex)
        {
            var p1 = inGamePtr;
            var p2 = lobbyPtr;
            Assert.True(map.TryRedirect(ref p1, isPartialRead: false, out var hash1));
            Assert.True(map.TryRedirect(ref p2, isPartialRead: false, out var hash2));
            Assert.Equal((nint)p1, (nint)p2);
            Assert.Equal(hash1, hash2);
            Assert.Equal("C:/fonts/font1.tex", Marshal.PtrToStringUTF8((nint)p1));
        }
    }

    [Fact]
    public void FontRedirectMap_SkipsPathsThatExceedDescriptorBuffer()
    {
        var tooLong = @"C:\" + new string('a', FontPackFiles.MaxLocalPathLength - 3);
        Assert.False(FontPackFiles.FitsDescriptor(tooLong));

        using var map = FontReplacementService.FontRedirectMap.Create(new Dictionary<string, string>
        {
            ["common/font/font1.tex"] = tooLong,
            ["common/font/font2.tex"] = @"C:\fonts\font2.tex",
        });

        Assert.Equal(1, map.Count);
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
    public unsafe void FontRedirectMap_TryResolveLocalPath_MatchesRedirectedHandleCaseInsensitively()
    {
        const string localPath = @"C:\fonts\axis_12.fdt";
        using var map = FontReplacementService.FontRedirectMap.Create(new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = localPath,
        });

        ResourceHandle redirectedHandle = default;
        var heapA = SetStdString(&redirectedHandle.FileName, "C:/FONTS/AXIS_12.FDT");
        ResourceHandle unrelatedHandle = default;
        var heapB = SetStdString(&unrelatedHandle.FileName, "common/font/axis_12.fdt");
        try
        {
            Assert.True(map.TryResolveLocalPath(&redirectedHandle, out var resolved));
            Assert.Equal(localPath, resolved!.Value.WindowsPath);
            Assert.Equal("C:/fonts/axis_12.fdt", resolved.Value.RootedPath);

            Assert.False(map.TryResolveLocalPath(&unrelatedHandle, out var missing));
            Assert.Null(missing);
        }
        finally
        {
            if (heapA != 0) Marshal.FreeHGlobal(heapA);
            if (heapB != 0) Marshal.FreeHGlobal(heapB);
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
        Assert.Equal((nint)0x1122334455667788, (nint)descriptor.ResourceHandle);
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

    [Fact]
    public unsafe void EndToEnd_ExtractRedirectAndWriteDescriptor_WorksForRequiredAndLobbyFiles()
    {
        var source = Path.Combine(Path.GetTempPath(), "sinophone-e2e-src-" + Guid.NewGuid().ToString("N"));
        var destination = Path.Combine(Path.GetTempPath(), "sinophone-e2e-dst-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(destination);
        try
        {
            var pack = Path.Combine(source, "pack.ttmp2");
            var gamePaths = FontPackFiles.Required.Concat(["common/font/font_lobby1.tex"]).ToArray();
            using (var data = new MemoryStream())
            {
                var manifestEntries = new List<object>();
                foreach (var gamePath in gamePaths)
                {
                    var payload = Encoding.UTF8.GetBytes("payload:" + gamePath);
                    var (offset, size) = SqPackTestWriter.WriteFile(data, payload);
                    manifestEntries.Add(new
                    {
                        FullPath = gamePath,
                        ModOffset = offset,
                        ModSize = size,
                        DatFile = "000000",
                    });
                }

                using var archive = ZipFile.Open(pack, ZipArchiveMode.Create);
                using (var manifestStream = archive.CreateEntry("TTMPL.mpl").Open())
                using (var writer = new StreamWriter(manifestStream, Encoding.UTF8))
                    writer.Write(JsonSerializer.Serialize(new { SimpleModsList = manifestEntries }));
                using (var dataStream = archive.CreateEntry("TTMPD.mpd").Open())
                {
                    data.Position = 0;
                    data.CopyTo(dataStream);
                }
            }

            var extracted = FontPackExtractor.Extract(pack, destination);
            Assert.True(extracted.Success, extracted.Message);

            var interfaceCharLength = 0x11 + FontPackFiles.MaxLocalPathLength + 1;
            var interfaceChars = stackalloc char[interfaceCharLength];
            using var map = FontReplacementService.FontRedirectMap.Create(extracted.LocalPaths);
            foreach (var targetGamePath in new[] { "common/font/axis_12.fdt", "common/font/font1.tex", "common/font/font_lobby1.tex" })
            {
                var inputBytes = Encoding.UTF8.GetBytes(targetGamePath + "\0");
                string redirectedLocal;
                fixed (byte* inputPtr = inputBytes)
                {
                    var pathPtr = inputPtr;
                    Assert.True(map.TryRedirect(ref pathPtr, isPartialRead: false, out var hash));
                    redirectedLocal = Marshal.PtrToStringUTF8((nint)pathPtr)!;
                    Assert.Equal(FontReplacementService.ComputePathHash(redirectedLocal), hash);
                    Assert.True(File.Exists(redirectedLocal));
                    Assert.DoesNotContain('\\', redirectedLocal);
                }

                ResourceHandle handle = default;
                var heapToFree = SetStdString(&handle.FileName, redirectedLocal);
                try
                {
                    Assert.True(map.TryResolveLocalPath(&handle, out var resolvedLocal));
                    Assert.Equal(redirectedLocal, resolvedLocal!.Value.RootedPath);

                    var descriptor = new FontReplacementService.SeFileDescriptor
                    {
                        FileMode = FileMode.LoadSqPackResource,
                        ResourceHandle = &handle,
                    };
                    FontReplacementService.WriteUnpackedPath(&descriptor, resolvedLocal.Value.WindowsPath, interfaceChars, interfaceCharLength);

                    Assert.Equal(FileMode.LoadUnpackedResource, descriptor.FileMode);
                    Assert.Equal(resolvedLocal.Value.WindowsPath, new string(descriptor.FilePath));
                    Assert.Equal(resolvedLocal.Value.WindowsPath, new string((char*)((byte*)descriptor.FileInterface + 0x21)));
                }
                finally
                {
                    if (heapToFree != 0)
                        Marshal.FreeHGlobal(heapToFree);
                }
            }
        }
        finally
        {
            if (Directory.Exists(source)) Directory.Delete(source, recursive: true);
            if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
        }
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
