using Sinophone.Native;

namespace Sinophone.Tests;

public class NativePackTests
{
    [Fact]
    public void SaveAndLoadRoundTrip()
    {
        var artifact = NativeTestData.BuildPack(
            "DefaultTalk",
            [1, 5],
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });
        var path = Path.Combine(Path.GetTempPath(), $"sinophone-pack-{Guid.NewGuid():N}.json.gz");

        try
        {
            NativePack.SaveFile(path, artifact);
            var loaded = NativePack.LoadFile(path);

            Assert.Equal("CN", loaded.Language);
            Assert.Equal("test", loaded.GameVersion);
            Assert.Equal(["你好", "世界"], loaded.Sheets["DefaultTalk"].Rows["10"]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadRejectsAnotherFormatVersion()
    {
        var artifact = NativeTestData.BuildPack("Sheet", [0], new Dictionary<uint, string[]>());
        artifact.FormatVersion = NativeArtifact.CurrentFormatVersion + 1;
        var path = Path.Combine(Path.GetTempPath(), $"sinophone-pack-{Guid.NewGuid():N}.json.gz");

        try
        {
            NativePack.SaveFile(path, artifact);

            Assert.Throws<NativeFormatException>(() => NativePack.LoadFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadRejectsAnEmptyFile()
        => Assert.Throws<NativeFormatException>(() => NativePack.LoadBytes([]));

    [Fact]
    public void LoadAcceptsUncompressedJson()
    {
        var artifact = NativeTestData.BuildPack("Sheet", [0], new Dictionary<uint, string[]>());
        var path = Path.Combine(Path.GetTempPath(), $"sinophone-pack-{Guid.NewGuid():N}.json");

        try
        {
            File.WriteAllBytes(path, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(artifact));
            var loaded = NativePack.LoadFile(path);

            Assert.True(loaded.Sheets.ContainsKey("Sheet"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void HashChangesWithTheBytes()
    {
        Assert.NotEqual(
            NativePack.ComputeHash([1, 2, 3]),
            NativePack.ComputeHash([1, 2, 4]));
    }

    [Fact]
    public void IndexReadsByOffsetAndName()
    {
        var artifact = NativeTestData.BuildPack(
            "DefaultTalk",
            [1, 5],
            new Dictionary<uint, string[]> { [10] = ["你好", "世界"] });

        var index = NativeSheetIndex.Build(artifact);

        Assert.True(index.TryGet("DefaultTalk", 10, 5, out var byOffset));
        Assert.Equal("世界", byOffset);
        Assert.True(index.TryGet("DefaultTalk", 10, "Column0", out var byName));
        Assert.Equal("你好", byName);
        Assert.False(index.TryGet("DefaultTalk", 11, 1, out _));
    }

    [Fact]
    public void IndexDoesNotReturnAnEmptyCell()
    {
        var artifact = NativeTestData.BuildPack(
            "DefaultTalk",
            [1],
            new Dictionary<uint, string[]> { [10] = [""] });

        var index = NativeSheetIndex.Build(artifact);

        Assert.False(index.TryGet("DefaultTalk", 10, 1, out _));
    }
}
