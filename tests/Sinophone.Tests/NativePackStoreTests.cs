using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativePackStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"sinophone-native-store-{Guid.NewGuid():N}");

    public NativePackStoreTests()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "native"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void LoadsTheOtherVariantWhenTheFallbackIsOn()
    {
        WritePack(ChineseVariant.Traditional, "Hello");
        WritePack(ChineseVariant.Simplified, "你好");

        using var store = new NativePackStore(
            new Configuration { Variant = ChineseVariant.Traditional, UseFallbackVariant = true },
            _directory,
            new FakePluginLog());

        store.EnsureLoaded();
        Assert.True(SpinWait.SpinUntil(
            () =>
            {
                store.Poll();
                return store.Artifact is not null;
            },
            TimeSpan.FromSeconds(5)));

        Assert.NotNull(store.FallbackArtifact);
        Assert.Equal("你好", store.FallbackArtifact!.Sheets["DefaultTalk"].Rows["1"][0]);
        Assert.NotEmpty(store.FallbackHash);
    }

    [Fact]
    public void DoesNotLoadTheOtherVariantWhenTheFallbackIsOff()
    {
        WritePack(ChineseVariant.Traditional, "Hello");
        WritePack(ChineseVariant.Simplified, "你好");

        using var store = new NativePackStore(
            new Configuration { Variant = ChineseVariant.Traditional },
            _directory,
            new FakePluginLog());

        store.EnsureLoaded();
        Assert.True(SpinWait.SpinUntil(
            () =>
            {
                store.Poll();
                return store.Artifact is not null;
            },
            TimeSpan.FromSeconds(5)));

        Assert.Null(store.FallbackArtifact);
        Assert.Empty(store.FallbackHash);
    }

    [Fact]
    public void ABadFallbackDoesNotStopTheSelectedPack()
    {
        WritePack(ChineseVariant.Traditional, "Hello");
        File.WriteAllText(
            Path.Combine(_directory, "native", NativePackStore.FileName(ChineseVariant.Simplified)),
            "not a pack");

        using var store = new NativePackStore(
            new Configuration { Variant = ChineseVariant.Traditional, UseFallbackVariant = true },
            _directory,
            new FakePluginLog());

        store.EnsureLoaded();
        Assert.True(SpinWait.SpinUntil(
            () =>
            {
                store.Poll();
                return store.Artifact is not null;
            },
            TimeSpan.FromSeconds(5)));

        Assert.Null(store.FallbackArtifact);
    }

    private void WritePack(ChineseVariant variant, string text)
    {
        var artifact = NativeTestData.BuildPack(
            "DefaultTalk",
            [0],
            new Dictionary<uint, string[]> { [1] = [text] });
        NativePack.SaveFile(
            Path.Combine(_directory, "native", NativePackStore.FileName(variant)),
            artifact);
    }
}
