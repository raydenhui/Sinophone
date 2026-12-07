using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using Sinophone.Fonts;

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

        var writer = Task.Run(() =>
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
        });

        var reader = Task.Run(() =>
        {
            while (!writer.IsCompleted)
            {
                AssertPackRedirect(registry);

                // Pack A's CRC stays in session tables through every swap.
                Assert.True(registry.ContainsTexture(crcA));
                _ = registry.ContainsTexture(crcB);
            }
        });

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
}
