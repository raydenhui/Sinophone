using Sinophone.Diagnostics;

namespace Sinophone.Tests;

public class NativePageProbeTests
{
#if DEBUG
    [Fact]
    public unsafe void NativePageProbe_CaptureAndRestoreDescriptor_RestoresAllFields()
    {
        var descriptor = new NativePageProbe.SeFileDescriptor();
        var originalInterface = (void*)0x123456;
        descriptor.FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode.LoadSqPackResource;
        descriptor.FileInterface = originalInterface;
        var initialPath = "exd/item_0_en.exd".AsSpan();
        initialPath.CopyTo(new Span<char>(descriptor.FilePath, 260));

        Span<char> savedPath = stackalloc char[260];
        NativePageProbe.CaptureDescriptor(&descriptor, out var savedMode, out var savedInterface, savedPath);

        var stackBuf = stackalloc byte[32];
        descriptor.FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode.LoadUnpackedResource;
        descriptor.FileInterface = stackBuf;
        "C:/temp/page.exd".AsSpan().CopyTo(new Span<char>(descriptor.FilePath, 260));

        NativePageProbe.RestoreDescriptor(&descriptor, savedMode, savedInterface, savedPath);

        Assert.Equal(FFXIVClientStructs.FFXIV.Client.System.File.FileMode.LoadSqPackResource, descriptor.FileMode);
        Assert.Equal((nint)originalInterface, (nint)descriptor.FileInterface);
        Assert.Equal("exd/item_0_en.exd", new string(descriptor.FilePath));
    }
#endif
}
