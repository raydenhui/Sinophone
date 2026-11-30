using Sinophone.Native;

namespace Sinophone.Tests;

public class NativePageSetBuilderTests
{
    private static ExhSchema Schema()
        => ExhSchema.Parse(NativeTestData.BuildExh(8, [0], [(1, 0), (2, 1)], 1));

    private static NativeSheet Sheet()
        => NativeTestData.BuildPack(
            "Sheet",
            [0],
            new Dictionary<uint, string[]>
            {
                [10] = ["你好"],
                [20] = ["世界"],
            }).Sheets["Sheet"];

    private static byte[] Page(uint key)
        => NativeTestData.BuildExd([(key, NativeTestData.BuildPayload(8, [0], "hello"), 0)]);

    [Fact]
    public void BuildNamesEachPageAfterTheGameFile()
    {
        var result = NativePageSetBuilder.Build(
            "DefaultTalk",
            "en",
            Schema(),
            Sheet(),
            page => page == 1 ? Page(10) : Page(20));

        Assert.Equal(2, result.Pages.Count);
        Assert.Equal("exd/DefaultTalk_1_en.exd", result.Pages[0].GamePath);
        Assert.Equal("exd/DefaultTalk_2_en.exd", result.Pages[1].GamePath);
        Assert.Equal(2, result.ChangedPages);
    }

    [Fact]
    public void BuildDropsTheLanguageForALanguageAgnosticSheet()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, [0], [(0, 1)], 0));

        var result = NativePageSetBuilder.Build(
            "Map",
            "en",
            schema,
            Sheet(),
            page => page == 0 ? Page(10) : null);

        Assert.Single(result.Pages);
        Assert.Equal("exd/Map_0.exd", result.Pages[0].GamePath);
    }

    [Fact]
    public void BuildCountsMissingPages()
    {
        var result = NativePageSetBuilder.Build(
            "DefaultTalk",
            "en",
            Schema(),
            Sheet(),
            page => page == 1 ? Page(10) : null);

        Assert.Single(result.Pages);
        Assert.Equal(1, result.MissingPages);
    }

    [Fact]
    public void BuildKeepsTheOriginalWhenPatchFails()
    {
        var original = Page(10);
        var result = NativePageSetBuilder.Build(
            "DefaultTalk",
            "en",
            Schema(),
            Sheet(),
            page => page == 1 ? original[..^2] : null);

        Assert.Single(result.Pages);
        Assert.NotNull(result.Pages[0].Result.Error);
        Assert.Equal(original[..^2], result.Pages[0].Data);
    }
}
