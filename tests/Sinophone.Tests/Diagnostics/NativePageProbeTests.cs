using Sinophone.Diagnostics;

namespace Sinophone.Tests;

public class NativePageProbeTests
{
#if DEBUG
    [Fact]
    public unsafe void NativePageProbe_CaptureAndRestoreDescriptor_RestoresAllFields()
    {
        var descriptor = new FFXIVClientStructs.FFXIV.Client.System.File.FileDescriptor();
        var originalInterface = (FFXIVClientStructs.FFXIV.Client.System.File.FileInterface*)0x123456;
        descriptor.FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode.LoadSqPackResource;
        descriptor.FileInterface = originalInterface;
        "exd/item_0_en.exd".AsSpan().CopyTo(descriptor.FilePath);

        Span<char> savedPath = stackalloc char[Sinophone.NativeUi.FileDescriptorRedirect.FilePathLength];
        NativePageProbe.CaptureDescriptor(&descriptor, out var savedMode, out var savedInterface, savedPath);

        var stackBuf = stackalloc byte[32];
        descriptor.FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode.LoadUnpackedResource;
        descriptor.FileInterface = (FFXIVClientStructs.FFXIV.Client.System.File.FileInterface*)stackBuf;
        descriptor.FilePath.Clear();
        "C:/temp/page.exd".AsSpan().CopyTo(descriptor.FilePath);

        NativePageProbe.RestoreDescriptor(&descriptor, savedMode, savedInterface, savedPath);

        Assert.Equal(FFXIVClientStructs.FFXIV.Client.System.File.FileMode.LoadSqPackResource, descriptor.FileMode);
        Assert.Equal((nint)originalInterface, (nint)descriptor.FileInterface);
        Assert.Equal("exd/item_0_en.exd", descriptor.FilePathString);
    }
#endif
}
