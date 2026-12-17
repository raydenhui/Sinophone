using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class ItemNameHandlerTests
{
    private const string SheetName = "Item";
    private const string FieldName = "Name";

    [Theory]
    [InlineData(4551ul, 4551u)]
    [InlineData(1_004_551ul, 4551u)]
    [InlineData(500_123ul, 123u)]
    [InlineData(0ul, 0u)]
    [InlineData(2_000_001ul, 0u)]
    public void GetBaseItemId_StripsTheOffsetTheGameAdds(ulong hoveredItem, uint expected)
        => Assert.Equal(expected, ItemNameHandler.GetBaseItemId(hoveredItem));

    [Fact]
    public void Resolve_ReturnsChineseName_ForItem()
    {
        var content = ItemNameHandler.Resolve(CreateStore(), 4551, "Fire Crystal");

        Assert.NotNull(content);
        Assert.Equal("火之碎晶", content!.Value.ChineseName);
        Assert.Equal("Fire Crystal", content.Value.EnglishName);
    }

    [Fact]
    public void Resolve_ReturnsNull_WhenStoreIsMissing()
        => Assert.Null(ItemNameHandler.Resolve(null, 4551, "Fire Crystal"));

    [Fact]
    public void Resolve_ReturnsNull_ForZeroItemId()
        => Assert.Null(ItemNameHandler.Resolve(CreateStore(), 0, "Fire Crystal"));

    [Fact]
    public void Resolve_UsesTheRowId_WhenTheLiveNameIsEmpty()
    {
        var content = ItemNameHandler.Resolve(CreateStore(), 4551, "  ");

        Assert.NotNull(content);
        Assert.Equal("火之碎晶", content!.Value.ChineseName);
        Assert.Equal(string.Empty, content.Value.EnglishName);
    }

    [Fact]
    public void Resolve_UsesTheRowId_WhenTheLiveNameDiffers()
    {
        var content = ItemNameHandler.Resolve(CreateStore(), 4551, "Something Else");

        Assert.NotNull(content);
        Assert.Equal("火之碎晶", content!.Value.ChineseName);
    }

    [Fact]
    public void Resolve_FallsBackToTheLiveName_WhenTheRowIsMissing()
    {
        var content = ItemNameHandler.Resolve(CreateStore(), 9999, "Fire Crystal");

        Assert.NotNull(content);
        Assert.Equal("火之碎晶", content!.Value.ChineseName);
    }

    [Fact]
    public void Resolve_ReturnsNull_WhenNameHasNoTranslation()
        => Assert.Null(ItemNameHandler.Resolve(CreateStore(), 9999, "Unknown Item"));

    [Theory]
    [InlineData("火之碎晶", "Fire Crystal", false, false, "火之碎晶")]
    [InlineData("火之碎晶", "Fire Crystal", true, false, "火之碎晶 (Fire Crystal)")]
    [InlineData("火之碎晶", "", true, false, "火之碎晶")]
    [InlineData("火之碎晶", "Fire Crystal", true, true, "火之碎晶\n(Fire Crystal)")]
    [InlineData("火之碎晶", "Fire Crystal", false, true, "火之碎晶")]
    public void FormatItemName_FormatsChineseAndOptionalEnglishLine(
        string chinese,
        string english,
        bool showEnglish,
        bool twoLines,
        string expected)
        => Assert.Equal(expected, ItemNameHandler.FormatItemName(chinese, english, showEnglish, twoLines));

    [Fact]
    public void ParseHoveredItem_IdentifiesEventItemsSeparatelyFromRegularItems()
    {
        Assert.Null(ItemNameHandler.ParseHoveredItem(0));
        Assert.Equal(("Item", 4551u), ItemNameHandler.ParseHoveredItem(4551));
        Assert.Equal(("Item", 4551u), ItemNameHandler.ParseHoveredItem(1_004_551));
        Assert.Equal(("Item", 4551u), ItemNameHandler.ParseHoveredItem(504_551));
        Assert.Equal(("EventItem", 2_000_123u), ItemNameHandler.ParseHoveredItem(2_000_123));
    }

    [Fact]
    public void Resolve_FindsEventItemBySheetAndRowId()
    {
        var itemDescriptor = new FakeSheetDescriptor(SheetName, FieldName, true,
            new Dictionary<uint, string[]> { [4551] = ["Fire Crystal"] });
        var eventDescriptor = new FakeSheetDescriptor("EventItem", "Singular", true,
            new Dictionary<uint, string[]> { [2_000_123] = ["Secret Note"] });

        var json = Artifact(
            (SheetName, FieldName, 4551, "火之碎晶"),
            ("EventItem", "Singular", 2_000_123, "密函"));

        var store = TranslationStore.Load(
            [itemDescriptor, eventDescriptor],
            ChineseVariant.Traditional,
            false,
            _ => ToGzipStream(json),
            new FakePluginLog());

        Assert.NotNull(store);
        var content = ItemNameHandler.Resolve(store, "EventItem", 2_000_123, "Secret Note");
        Assert.Equal(new ItemNameHandler.ItemNameContent("密函", "Secret Note"), content);
    }

    [Fact]
    public void SelectMirageItemDetailNodes_MatchesTitleAndDescriptionDynamicallyAndIgnoresMetadataOrPluginText()
    {
        MirageItemDetailNodeInfo[] nodes =
        [
            new(IsVisible: true, IsMultiLine: false, TrimmedText: "Body"),
            new(IsVisible: false, IsMultiLine: false, TrimmedText: "Thavnairian Bustier"),
            new(IsVisible: true, IsMultiLine: false, TrimmedText: "Thavnairian Bustier \uE03C"),
            new(IsVisible: true, IsMultiLine: false, TrimmedText: "All Classes"),
            new(IsVisible: true, IsMultiLine: true, TrimmedText: "Market Board: 250,000 gil (Price Insight)"),
            new(IsVisible: true, IsMultiLine: true, TrimmedText: "A finely tailored garment\nwoven in Radz-at-Han."),
        ];

        ItemNameHandler.SelectMirageItemDetailNodes(
            nodes,
            englishName: "Thavnairian Bustier",
            englishDescription: "A finely tailored garment woven in Radz-at-Han.",
            out var titleIndex,
            out var descIndex);

        Assert.Equal(2, titleIndex);
        Assert.Equal(5, descIndex);
    }

    [Fact]
    public void FormatMirageItemTitle_PreservesQualityAndCollectibleGlyphSuffixes()
    {
        Assert.Equal(
            "薩維奈舞裙 \uE03C",
            ItemNameHandler.FormatMirageItemTitle("Thavnairian Bustier \uE03C", "薩維奈舞裙", "Thavnairian Bustier", showEnglish: false));

        Assert.Equal(
            "薩維奈舞裙 (Thavnairian Bustier) \uE03C",
            ItemNameHandler.FormatMirageItemTitle("Thavnairian Bustier \uE03C", "薩維奈舞裙", "Thavnairian Bustier", showEnglish: true));

        Assert.Equal(
            "採集品\uE03D",
            ItemNameHandler.FormatMirageItemTitle("Rarefied Ore\uE03D", "採集品", "Rarefied Ore", showEnglish: false));

        Assert.Equal(
            "火之碎晶 (Fire Crystal)",
            ItemNameHandler.FormatMirageItemTitle("Fire Crystal", "火之碎晶", "Fire Crystal", showEnglish: true));
    }

    private static TranslationStore CreateStore()
    {
        var descriptor = new FakeSheetDescriptor(SheetName, FieldName, true,
            new Dictionary<uint, string[]>
            {
                [4551] = ["Fire Crystal"],
            });

        var json = Artifact((SheetName, FieldName, 4551, "火之碎晶"));

        var store = TranslationStore.Load(
            [descriptor],
            ChineseVariant.Traditional,
            false,
            _ => ToGzipStream(json),
            new FakePluginLog());

        Assert.NotNull(store);
        return store;
    }

    private static string Artifact(params (string Sheet, string Field, uint RowId, string Value)[] rows)
    {
        var sheets = rows
            .GroupBy(r => r.Sheet)
            .ToDictionary(
                g => g.Key,
                g => g.ToDictionary(
                    r => r.RowId.ToString(),
                    r => new Dictionary<string, string[]> { [r.Field] = [r.Value] }));

        return JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "TC",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = sheets,
        });
    }

    private static MemoryStream ToGzipStream(string json)
    {
        var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
        {
            writer.Write(json);
        }

        output.Position = 0;
        return output;
    }
}

[Collection("NativeUiRuntime")]
public sealed class ItemNameHandlerGatingTests : IDisposable
{
    private readonly bool _wasServing = NativeUiRuntime.Serving;

    public void Dispose()
    {
        NativeUiRuntime.Serving = _wasServing;
        NativeUiRuntime.SetServed(null);
    }

    [Fact]
    public void ResolveItemNameModeAndIsItemDescriptionInGameText_GateIndependentlyAndRespectClaims()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.ItemDescriptionSettings.Mode = DisplayMode.InGameText;

        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.Equal(DisplayMode.InGameText, ItemNameHandler.ResolveItemNameMode(config));
        Assert.True(ItemNameHandler.IsItemDescriptionInGameText(config));

        // Items owned by NativePage (claimed), ItemDescriptions stays InGameText.
        config.ItemNameSettings.Mode = DisplayMode.NativePage;
        config.ItemDescriptionSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Items]);
        Assert.Equal(DisplayMode.Off, ItemNameHandler.ResolveItemNameMode(config));
        Assert.True(ItemNameHandler.IsItemDescriptionInGameText(config));

        // Items in Overlay, ItemDescriptions in InGameText.
        config.ItemNameSettings.Mode = DisplayMode.Overlay;
        config.ItemDescriptionSettings.Mode = DisplayMode.InGameText;
        Assert.Equal(DisplayMode.Overlay, ItemNameHandler.ResolveItemNameMode(config));
        Assert.True(ItemNameHandler.IsItemDescriptionInGameText(config));

        // Items in InGameText, ItemDescriptions owned by NativePage (claimed).
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.ItemDescriptionSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.SetServed([NativeComponent.ItemDescriptions]);
        Assert.Equal(DisplayMode.InGameText, ItemNameHandler.ResolveItemNameMode(config));
        Assert.False(ItemNameHandler.IsItemDescriptionInGameText(config));

        // Items in InGameText, ItemDescriptions explicitly Off.
        config.ItemDescriptionSettings.Mode = DisplayMode.Off;
        Assert.Equal(DisplayMode.InGameText, ItemNameHandler.ResolveItemNameMode(config));
        Assert.False(ItemNameHandler.IsItemDescriptionInGameText(config));

        // Plugin disabled turns both off.
        config.Enabled = false;
        config.ItemDescriptionSettings.Mode = DisplayMode.InGameText;
        Assert.Equal(DisplayMode.Off, ItemNameHandler.ResolveItemNameMode(config));
        Assert.False(ItemNameHandler.IsItemDescriptionInGameText(config));
    }
}
