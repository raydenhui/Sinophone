using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Sinophone.Data;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public class NamePlateNameWriterTests
{
    [Fact]
    public void FormatNamePlateText_UsesChineseOnly_WhenEnglishIsOff()
    {
        Assert.Equal("雅·修特拉", NamePlateNameWriter.FormatNamePlateText("雅·修特拉", "Y'shtola", false));
    }

    [Fact]
    public void FormatNamePlateText_PutsEnglishInBracketsOnTheSameLine()
    {
        Assert.Equal("雅·修特拉 (Y'shtola)", NamePlateNameWriter.FormatNamePlateText(
            "雅·修特拉", "Y'shtola", true));
    }

    [Fact]
    public void FormatNamePlateText_UsesChineseOnly_WhenEnglishNameIsEmpty()
    {
        Assert.Equal("雅·修特拉", NamePlateNameWriter.FormatNamePlateText("雅·修特拉", string.Empty, true));
    }

    [Fact]
    public void ResolveName_PrefersSheetAndRowId_OverSharedEnglishText()
    {
        var item = new FakeSheetDescriptor("Item", "Name", true,
            new Dictionary<uint, string[]> { [1] = ["Shield"] });
        var bnpc = new FakeSheetDescriptor("BNpcName", "Singular", true,
            new Dictionary<uint, string[]> { [42] = ["Shield"] });
        var enpc = new FakeSheetDescriptor("ENpcResident", "Singular", true,
            new Dictionary<uint, string[]> { [7] = ["Generic Merchant"] });

        var json = JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "TC",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, Dictionary<string, Dictionary<string, string[]>>>
            {
                ["BNpcName"] = new() { ["42"] = new() { ["Singular"] = ["盾衛魔像"] } },
                ["ENpcResident"] = new() { ["7"] = new() { ["Singular"] = ["雜貨商人"] } },
            },
        });

        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
            writer.Write(json);
        stream.Position = 0;

        var store = TranslationStore.Load(
            [item, bnpc, enpc],
            ChineseVariant.Traditional,
            false,
            _ => stream,
            new FakePluginLog());
        Assert.NotNull(store);

        Assert.Equal("盾衛魔像", NamePlateNameWriter.ResolveName(store, "BNpcName", 42, "Wrong English"));
        Assert.Equal("雜貨商人", NamePlateNameWriter.ResolveName(store, null, 0, "Generic Merchant"));
        Assert.Null(NamePlateNameWriter.ResolveName(store, "BNpcName", 999, "Unknown"));
    }
}
