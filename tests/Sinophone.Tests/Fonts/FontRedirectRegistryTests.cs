using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using Sinophone.Fonts;
using FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode;

namespace Sinophone.Tests;

public class FontRedirectRegistryTests
{
    [Fact]
    public unsafe void Activate_RedirectsGamePathAndPopulatesSessionTables()
    {
        using var registry = new FontRedirectRegistry();
        var count = registry.Activate("pack-a", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["common/font/axis_12.fdt"] = @"C:\packs\a\axis_12.fdt",
            ["common/font/font1.tex"] = @"C:\packs\a\font1.tex",
            ["common/font/font_lobby1.tex"] = @"C:\packs\a\font1.tex",
        });

        Assert.Equal(3, count);
        Assert.Equal(3, registry.ActiveCount);
        Assert.Equal(2, registry.SessionRootedPathCount);
        Assert.Equal(1, registry.SessionTextureCrcCount);
        Assert.Equal(2, registry.AllocatedPointerCount);
        Assert.True(registry.WasPackServed("pack-a"));
        Assert.False(registry.WasPackServed("pack-b"));

        var bytes = Encoding.UTF8.GetBytes("COMMON/FONT/AXIS_12.FDT\0");
        fixed (byte* probe = bytes)
        {
            var ptr = probe;
            Assert.True(registry.TryRedirect(ref ptr, isPartialRead: false, out var hash));
            Assert.Equal("C:/packs/a/axis_12.fdt", Marshal.PtrToStringUTF8((nint)ptr));
            Assert.Equal(FontReplacementService.ComputePathHash("C:/packs/a/axis_12.fdt"), hash);
        }

        Assert.True(registry.ContainsTexture(FontReplacementService.ComputeFileCrc64("C:/packs/a/font1.tex")));
        Assert.False(registry.ContainsTexture(FontReplacementService.ComputeFileCrc64("C:/packs/a/axis_12.fdt")));
    }

    [Fact]
    public unsafe void SwitchingPacks_KeepsPriorPackSessionEntriesAndPointersValidForInFlightReads()
    {
        using var registry = new FontRedirectRegistry();
        registry.Activate("pack-a", new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = @"C:\packs\a\axis_12.fdt",
            ["common/font/font1.tex"] = @"C:\packs\a\font1.tex",
        });

        var reqA = Encoding.UTF8.GetBytes("common/font/axis_12.fdt\0");
        nint ptrFromA;
        fixed (byte* p = reqA)
        {
            var ptr = p;
            Assert.True(registry.TryRedirect(ref ptr, isPartialRead: false, out _));
            ptrFromA = (nint)ptr;
        }

        // Switch to Pack B while an async FileThread read from Pack A is still in flight.
        registry.Activate("pack-b", new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = @"C:\packs\b\axis_12.fdt",
            ["common/font/font1.tex"] = @"C:\packs\b\font1.tex",
        });

        Assert.Equal(2, registry.ActiveCount);
        Assert.Equal(4, registry.SessionRootedPathCount);
        Assert.Equal(2, registry.SessionTextureCrcCount);
        Assert.True(registry.WasPackServed("pack-a"));
        Assert.True(registry.WasPackServed("pack-b"));

        // Pointer returned to GetResourceAsync before the switch must still hold Pack A's string.
        Assert.Equal("C:/packs/a/axis_12.fdt", Marshal.PtrToStringUTF8(ptrFromA));

        // Pack A's texture CRC64 and handle path resolution must still succeed.
        Assert.True(registry.ContainsTexture(FontReplacementService.ComputeFileCrc64("C:/packs/a/font1.tex")));
        Assert.True(registry.ContainsTexture(FontReplacementService.ComputeFileCrc64("C:/packs/b/font1.tex")));

        ResourceHandle handleA = default;
        var heapA = SetStdString(&handleA.FileName, "C:/packs/a/axis_12.fdt");
        try
        {
            Assert.True(registry.TryResolveLocalPath(&handleA, out var resolvedA));
            Assert.Equal(@"C:\packs\a\axis_12.fdt", resolvedA!.Value.WindowsPath);
        }
        finally
        {
            if (heapA != 0)
                Marshal.FreeHGlobal(heapA);
        }

        // Clearing active routes (reverting to Original) must also keep Pack A & B session entries alive.
        registry.ClearActiveRoutes();
        Assert.Equal(0, registry.ActiveCount);
        Assert.Equal(4, registry.SessionRootedPathCount);
        fixed (byte* p = reqA)
        {
            var ptr = p;
            Assert.False(registry.TryRedirect(ref ptr, isPartialRead: false, out _));
        }

        Assert.True(registry.ContainsTexture(FontReplacementService.ComputeFileCrc64("C:/packs/b/font1.tex")));
        Assert.Equal("C:/packs/a/axis_12.fdt", Marshal.PtrToStringUTF8(ptrFromA));
    }

    [Fact]
    public unsafe void ReactivatingSamePack_ReusesAllocatedPointersWithoutLeaking()
    {
        using var registry = new FontRedirectRegistry();
        var packA = new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = @"C:\packs\a\axis_12.fdt",
            ["common/font/font1.tex"] = @"C:\packs\a\font1.tex",
        };

        registry.Activate("pack-a", packA);
        Assert.Equal(2, registry.AllocatedPointerCount);

        registry.ClearActiveRoutes();
        registry.Activate("pack-a", packA);
        Assert.Equal(2, registry.AllocatedPointerCount);
        Assert.Equal(2, registry.SessionRootedPathCount);
    }

    [Fact]
    public void DeferredRemovals_TrackDrainAndClearCleanly()
    {
        using var registry = new FontRedirectRegistry();
        registry.DeferPackRemoval("pack-a");
        registry.DeferPackRemoval("pack-b");
        registry.DeferPackRemoval("pack-a");

        Assert.True(registry.IsPendingRemoval("pack-a"));
        Assert.True(registry.IsPendingRemoval("pack-b"));
        Assert.False(registry.IsPendingRemoval("pack-c"));

        var drained = registry.DrainDeferredRemovals();
        Assert.Equal(2, drained.Count);
        Assert.Contains("pack-a", drained);
        Assert.Contains("pack-b", drained);
        Assert.False(registry.IsPendingRemoval("pack-a"));
    }

    [Fact]
    public async Task ConcurrentSwapsAndLookups_DoNotRaceOrCrash()
    {
        using var registry = new FontRedirectRegistry();
        var packA = new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = @"C:\packs\a\axis_12.fdt",
            ["common/font/font1.tex"] = @"C:\packs\a\font1.tex",
        };
        var packB = new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = @"C:\packs\b\axis_12.fdt",
            ["common/font/font1.tex"] = @"C:\packs\b\font1.tex",
        };
        registry.Activate("pack-a", packA);

        var crcA = FontReplacementService.ComputeFileCrc64("C:/packs/a/font1.tex");
        var crcB = FontReplacementService.ComputeFileCrc64("C:/packs/b/font1.tex");

        var writer = Task.Factory.StartNew(
            () =>
            {
                for (var i = 0; i < 400; i++)
                {
                    if (i % 3 == 0)
                        registry.ClearActiveRoutes();
                    else if (i % 2 == 0)
                        registry.Activate("pack-a", packA);
                    else
                        registry.Activate("pack-b", packB);
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        var reader = Task.Factory.StartNew(
            () =>
            {
                while (!writer.IsCompleted)
                {
                    AssertPackRedirect(registry);

                    // Pack A's CRC stays in session tables through every swap.
                    Assert.True(registry.ContainsTexture(crcA));
                    _ = registry.ContainsTexture(crcB);
                    Thread.Yield();
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        await Task.WhenAll(writer, reader);

        static unsafe void AssertPackRedirect(FontRedirectRegistry reg)
        {
            var pathBytes = Encoding.UTF8.GetBytes("common/font/axis_12.fdt\0");
            fixed (byte* p = pathBytes)
            {
                var ptr = p;
                if (reg.TryRedirect(ref ptr, isPartialRead: false, out _))
                {
                    var text = Marshal.PtrToStringUTF8((nint)ptr);
                    Assert.True(text is "C:/packs/a/axis_12.fdt" or "C:/packs/b/axis_12.fdt");
                }
            }
        }
    }

    [Fact]
    public unsafe void Dispose_IsIdempotentAndClearsActiveState()
    {
        var registry = new FontRedirectRegistry();
        registry.Activate("pack-a", new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = @"C:\packs\a\axis_12.fdt",
        });

        registry.Dispose();
        registry.Dispose();

        Assert.Equal(0, registry.ActiveCount);
        Assert.Equal(0, registry.SessionRootedPathCount);
        Assert.Equal(0, registry.SessionTextureCrcCount);

        var req = Encoding.UTF8.GetBytes("common/font/axis_12.fdt\0");
        fixed (byte* p = req)
        {
            var ptr = p;
            Assert.False(registry.TryRedirect(ref ptr, isPartialRead: false, out _));
        }

        Assert.Equal(0, registry.Activate("pack-b", new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = @"C:\packs\b\axis_12.fdt",
        }));
    }

    [Fact]
    public void Dispose_WithoutFreeingUnmanagedMemory_ClearsTablesButKeepsPointers()
    {
        var registry = new FontRedirectRegistry();
        registry.Activate("pack-a", new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = @"C:\packs\a\axis_12.fdt",
        });
        Assert.Equal(1, registry.AllocatedPointerCount);

        registry.Dispose(freeUnmanagedMemory: false);

        Assert.Equal(0, registry.ActiveCount);
        Assert.Equal(0, registry.SessionRootedPathCount);
        Assert.Equal(0, registry.SessionTextureCrcCount);
        Assert.Equal(1, registry.AllocatedPointerCount);
    }

    [Fact]
    public async Task ConcurrentTryRedirectAndDispose_DoesNotThrow()
    {
        var registry = new FontRedirectRegistry();
        registry.Activate("pack-a", new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = @"C:\packs\a\axis_12.fdt",
        });

        using var start = new ManualResetEventSlim(false);
        var reader = Task.Run(() =>
        {
            start.Wait();
            for (var i = 0; i < 500; i++)
                TryProbeRedirect(registry);
        });
        var disposer = Task.Run(() =>
        {
            start.Wait();
            registry.Dispose();
        });

        start.Set();
        await Task.WhenAll(reader, disposer);

        static unsafe void TryProbeRedirect(FontRedirectRegistry reg)
        {
            var req = Encoding.UTF8.GetBytes("common/font/axis_12.fdt\0");
            fixed (byte* p = req)
            {
                var ptr = p;
                _ = reg.TryRedirect(ref ptr, isPartialRead: false, out _);
            }
        }
    }

    [Fact]
    public unsafe void TryRedirect_LeavesUnknownNullEmptyAndPartialPathsUntouched()
    {
        using var registry = new FontRedirectRegistry();
        registry.Activate("pack-a", new Dictionary<string, string>
        {
            ["common/font/font1.tex"] = @"C:\fonts\font1.tex",
        });

        byte* nullPtr = null;
        Assert.False(registry.TryRedirect(ref nullPtr, isPartialRead: false, out var nullHash));
        Assert.Equal(0u, nullHash);

        var emptyBytes = new byte[] { 0 };
        fixed (byte* emptyPtr = emptyBytes)
        {
            var ptr = emptyPtr;
            Assert.False(registry.TryRedirect(ref ptr, isPartialRead: false, out var emptyHash));
            Assert.Equal((nint)emptyPtr, (nint)ptr);
            Assert.Equal(0u, emptyHash);
        }

        var otherBytes = Encoding.UTF8.GetBytes("chara/human/c0101/obj/body/b0001/model/c0101b0001_top.mdl\0");
        fixed (byte* otherPtr = otherBytes)
        {
            var ptr = otherPtr;
            Assert.False(registry.TryRedirect(ref ptr, isPartialRead: false, out var otherHash));
            Assert.Equal((nint)otherPtr, (nint)ptr);
            Assert.Equal(0u, otherHash);
        }

        var fontBytes = Encoding.UTF8.GetBytes("common/font/font1.tex\0");
        fixed (byte* fontPtr = fontBytes)
        {
            var ptr = fontPtr;
            Assert.False(registry.TryRedirect(ref ptr, isPartialRead: true, out var partialHash));
            Assert.Equal((nint)fontPtr, (nint)ptr);
            Assert.Equal(0u, partialHash);
        }
    }

    [Fact]
    public unsafe void Activate_SharesRootedPointerAcrossAliasedLobbyPaths_AndSkipsOverlongPaths()
    {
        var tooLong = @"C:\" + new string('a', FontPackFiles.MaxLocalPathLength - 3);
        Assert.False(FontPackFiles.FitsDescriptor(tooLong));

        using var registry = new FontRedirectRegistry();
        var count = registry.Activate("pack-a", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["common/font/font1.tex"] = @"C:\fonts\font1.tex",
            ["common/font/font_lobby1.tex"] = @"C:\fonts\font1.tex",
            ["common/font/font2.tex"] = tooLong,
        });

        Assert.Equal(2, count);
        Assert.Equal(1, registry.AllocatedPointerCount);

        var inGameTex = Encoding.UTF8.GetBytes("common/font/font1.tex\0");
        var lobbyTex = Encoding.UTF8.GetBytes("common/font/font_lobby1.tex\0");
        fixed (byte* inGamePtr = inGameTex)
        fixed (byte* lobbyPtr = lobbyTex)
        {
            var p1 = inGamePtr;
            var p2 = lobbyPtr;
            Assert.True(registry.TryRedirect(ref p1, isPartialRead: false, out var hash1));
            Assert.True(registry.TryRedirect(ref p2, isPartialRead: false, out var hash2));
            Assert.Equal((nint)p1, (nint)p2);
            Assert.Equal(hash1, hash2);
            Assert.Equal("C:/fonts/font1.tex", Marshal.PtrToStringUTF8((nint)p1));
        }
    }

    [Fact]
    public unsafe void TryResolveLocalPath_MatchesRedirectedHandleCaseInsensitively_AndMissesUnredirected()
    {
        const string localPath = @"C:\fonts\axis_12.fdt";
        using var registry = new FontRedirectRegistry();
        registry.Activate("pack-a", new Dictionary<string, string>
        {
            ["common/font/axis_12.fdt"] = localPath,
        });

        ResourceHandle redirectedHandle = default;
        var heapA = SetStdString(&redirectedHandle.FileName, "C:/FONTS/AXIS_12.FDT");
        ResourceHandle unrelatedHandle = default;
        var heapB = SetStdString(&unrelatedHandle.FileName, "common/font/axis_12.fdt");
        try
        {
            Assert.True(registry.TryResolveLocalPath(&redirectedHandle, out var resolved));
            Assert.Equal(localPath, resolved!.Value.WindowsPath);
            Assert.Equal("C:/fonts/axis_12.fdt", resolved.Value.RootedPath);

            Assert.False(registry.TryResolveLocalPath(&unrelatedHandle, out var missing));
            Assert.Null(missing);
        }
        finally
        {
            if (heapA != 0) Marshal.FreeHGlobal(heapA);
            if (heapB != 0) Marshal.FreeHGlobal(heapB);
        }
    }

    [Fact]
    public unsafe void EndToEnd_ExtractActivateRedirectAndWriteDescriptor_WorksForRequiredAndLobbyFiles()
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

            var interfaceCharLength = FontReplacementService.InterfaceCharLength;
            var interfaceChars = stackalloc char[interfaceCharLength];
            using var registry = new FontRedirectRegistry();
            registry.Activate("pack-e2e", extracted.LocalPaths);

            foreach (var targetGamePath in new[] { "common/font/axis_12.fdt", "common/font/font1.tex", "common/font/font_lobby1.tex" })
            {
                var inputBytes = Encoding.UTF8.GetBytes(targetGamePath + "\0");
                string redirectedLocal;
                fixed (byte* inputPtr = inputBytes)
                {
                    var pathPtr = inputPtr;
                    Assert.True(registry.TryRedirect(ref pathPtr, isPartialRead: false, out var hash));
                    redirectedLocal = Marshal.PtrToStringUTF8((nint)pathPtr)!;
                    Assert.Equal(FontReplacementService.ComputePathHash(redirectedLocal), hash);
                    Assert.True(File.Exists(redirectedLocal));
                    Assert.DoesNotContain('\\', redirectedLocal);
                }

                ResourceHandle handle = default;
                var heapToFree = SetStdString(&handle.FileName, redirectedLocal);
                try
                {
                    Assert.True(registry.TryResolveLocalPath(&handle, out var resolvedLocal));
                    Assert.Equal(redirectedLocal, resolvedLocal!.Value.RootedPath);

                    var descriptor = new FFXIVClientStructs.FFXIV.Client.System.File.FileDescriptor
                    {
                        FileMode = FileMode.LoadSqPackResource,
                        ResourceHandle = &handle,
                    };
                    Sinophone.NativeUi.FileDescriptorRedirect.WriteUnpackedPath(
                        &descriptor, resolvedLocal.Value.WindowsPath, interfaceChars, interfaceCharLength);

                    Assert.Equal(FileMode.LoadUnpackedResource, descriptor.FileMode);
                    Assert.Equal(resolvedLocal.Value.WindowsPath, descriptor.FilePathString);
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

        var capacity = bytes.Length + 1;
        var ptr = Marshal.AllocHGlobal(capacity);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        Marshal.WriteByte(ptr, bytes.Length, 0);
        stdString->BufferPtr = (byte*)ptr;
        stdString->Capacity = (ulong)(capacity - 1);
        return ptr;
    }

    [Fact]
    public void ByteLevelFastReject_MatchesFontPathsAndExtensionsWithoutAllocations()
    {
        Assert.True(FontRedirectRegistry.IsFontGamePathBytes("common/font/axis_12.fdt"u8));
        Assert.True(FontRedirectRegistry.IsFontGamePathBytes("COMMON\\FONT\\FONT1.TEX\0garbage"u8));
        Assert.False(FontRedirectRegistry.IsFontGamePathBytes("chara/human/c0101/obj/body/b0001.tex"u8));
        Assert.False(FontRedirectRegistry.IsFontGamePathBytes("common/font/readme.txt"u8));
        Assert.False(FontRedirectRegistry.IsFontGamePathBytes("\0common/font/axis_12.fdt"u8));

        Assert.True(FontRedirectRegistry.HasFontExtensionBytes("C:/packs/font1.TEX\0extra"u8));
        Assert.True(FontRedirectRegistry.HasFontExtensionBytes("C:/packs/axis_12.fdt"u8));
        Assert.False(FontRedirectRegistry.HasFontExtensionBytes("C:/packs/texture.dds"u8));
        Assert.False(FontRedirectRegistry.HasFontExtensionBytes(".fd"u8));
    }
}
