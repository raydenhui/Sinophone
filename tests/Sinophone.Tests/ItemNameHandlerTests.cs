using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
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

public sealed unsafe class ItemNameHandlerCoreTests : IDisposable
{
    private readonly List<nint> _allocations = [];
    private readonly Dictionary<nint, byte[]> _nodeBuffers = [];

    public void Dispose()
    {
        foreach (var ptr in _allocations)
            NativeMemory.Free((void*)ptr);
        _allocations.Clear();
    }

    [Fact]
    public void TryReapplyTrackedTooltipNode_ValidatesLiveAddonBeforeDereferencingStalePointer()
    {
        var addon = Alloc<AddonItemDetail>();
        var liveNameNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Fire Crystal"), width: 160, height: 20);
        addon->ItemNameText = liveNameNode;

        // Pass an invalid dangling pointer (0x1234) that does NOT match liveAddon->ItemNameText.
        // If dereferenced before validation, this would crash; instead it must safely clear trackedNode.
        nint staleNode = 0x1234;
        var reapplied = false;
        var ok = ItemNameHandler.TryReapplyTrackedTooltipNode(
            (AtkUnitBase*)addon,
            ref staleNode,
            Encoding.UTF8.GetBytes("火之碎晶"),
            _ => reapplied = true);

        Assert.False(ok);
        Assert.Equal(0, staleNode);
        Assert.False(reapplied);

        // When trackedNode matches liveAddon->ItemNameText and text was overwritten by the game, reapplies cleanly.
        nint trackedLive = (nint)liveNameNode;
        var liveOk = ItemNameHandler.TryReapplyTrackedTooltipNode(
            (AtkUnitBase*)addon,
            ref trackedLive,
            Encoding.UTF8.GetBytes("火之碎晶"),
            _ => reapplied = true);

        Assert.True(liveOk);
        Assert.True(reapplied);
        Assert.Equal((nint)liveNameNode, trackedLive);
    }

    [Fact]
    public void TranslateMirageItemDetailCore_MatchesSeStringNewLineHyphenNbspAndColorDescriptions()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Item"] = new()
            {
                [4551] =
                [
                    Encoding.UTF8.GetBytes("薩維奈舞裙"),
                    Encoding.UTF8.GetBytes("unused"),
                    Encoding.UTF8.GetBytes("來自拉札罕的精緻舞衣。\n質地輕盈。"),
                ],
            },
        };
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        var itemDescriptor = new FakeSheetDescriptor("Item", "Name", true,
            new Dictionary<uint, string[]> { [4551] = ["Thavnairian Bustier"] });
        var json = JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "TC",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, Dictionary<string, Dictionary<string, string[]>>>
            {
                ["Item"] = new()
                {
                    ["4551"] = new() { ["Name"] = ["薩維奈舞裙"] },
                },
            },
        });
        var store = TranslationStore.Load(
            [itemDescriptor],
            ChineseVariant.Traditional,
            false,
            _ => ToGzipStream(json),
            new FakePluginLog());
        Assert.NotNull(store);

        var addon = Alloc<AtkUnitBase>();
        addon->Scale = 1f;
        var root = Alloc<AtkResNode>();
        root->Height = 200;
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        var titleNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Thavnairian Bustier \uE03C"), width: 200, height: 24);
        titleNode->AtkResNode.ParentNode = root;
        titleNode->AtkResNode.NodeFlags = NodeFlags.Visible;

        var descGroup = Alloc<AtkResNode>();
        descGroup->Y = 60f;
        descGroup->Height = 60;
        descGroup->ParentNode = root;
        descGroup->NodeFlags = NodeFlags.Visible;

        // Description node contains binary SeString ColorType + NewLine (02 10 01 03) + Hyphen (02 1F 01 03) + NBSP (02 1D 01 03).
        byte[] seDescBytes =
        [
            0x02, 0x48, 0x02, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("A finely tailored garment"),
            0x02, 0x10, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("woven"),
            0x02, 0x1D, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("in Radz"),
            0x02, 0x1F, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("at"),
            0x02, 0x1F, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("Han."),
            0x00,
        ];
        var descNode = AllocTextNode(seDescBytes, width: 240, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        descNode->AtkResNode.ParentNode = descGroup;
        descNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        descGroup->ChildNode = (AtkResNode*)descNode;

        root->ChildNode = descGroup;
        descGroup->PrevSiblingNode = (AtkResNode*)titleNode;

        var swapper = CreateSwapper();
        var reflow = new TooltipVerticalReflow();
        var infos = new List<MirageItemDetailNodeInfo>();
        var addrs = new List<nint>();

        var matched = ItemNameHandler.TranslateMirageItemDetailCore(
            swapper,
            reflow,
            infos,
            addrs,
            addon,
            "Item",
            4551,
            englishName: "Thavnairian Bustier",
            englishDesc: "A finely tailored garment\nwoven in Radz-at-Han.",
            store,
            lookup,
            translateName: true,
            translateDesc: true,
            showEnglish: false,
            screenHeight: 1080);

        Assert.True(matched);
        Assert.Equal("薩維奈舞裙 \uE03C", SeStringNodeText.ReadNodePlainText(titleNode));
        Assert.True(SeStringNodeText.HasSeStringMacros(descNode->NodeText.AsSpan()));
        Assert.Equal("來自拉札罕的精緻舞衣。\n質地輕盈。", SeStringNodeText.ReadNodePlainText(descNode));
    }

    private DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            WriteRawNodeText,
            ResizeNode,
            MeasureNode,
            static (_, text) => ((ushort)(text.Length * 8), 20)));

    private void ResizeNode(AtkTextNode* node)
    {
        var buf = _nodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        node->Width = (ushort)Math.Max(node->Width, (buf.Length - 1) * 8);
        node->Height = 40;
    }

    private void MeasureNode(AtkTextNode* node, out ushort width, out ushort height)
    {
        var buf = _nodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        width = (ushort)Math.Max(1, (buf.Length - 1) * 8);
        height = node->Height > 0 ? node->Height : (ushort)20;
    }

    private AtkTextNode* AllocTextNode(byte[] nullTerminatedBytes, ushort width, ushort height, TextFlags flags = TextFlags.None)
    {
        var node = Alloc<AtkTextNode>();
        node->AtkResNode.Type = NodeType.Text;
        node->Width = width;
        node->Height = height;
        node->FontSize = 12;
        node->LineSpacing = 14;
        node->TextFlags = flags;
        WriteRawNodeText(node, nullTerminatedBytes);
        return node;
    }

    private void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
    {
        var copy = new byte[utf8NullTerminated.Length];
        Buffer.BlockCopy(utf8NullTerminated, 0, copy, 0, utf8NullTerminated.Length);
        var ptr = (byte*)NativeMemory.Alloc((nuint)copy.Length);
        _allocations.Add((nint)ptr);
        Marshal.Copy(copy, 0, (nint)ptr, copy.Length);

        node->NodeText.StringPtr = ptr;
        node->NodeText.BufSize = copy.Length;
        node->NodeText.BufUsed = copy.Length;
        node->NodeText.StringLength = copy.Length - 1;
        node->NodeText.IsEmpty = copy.Length <= 1;
        _nodeBuffers[(nint)node] = copy;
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

    private T* Alloc<T>() where T : unmanaged
    {
        var ptr = (T*)NativeMemory.AllocZeroed((nuint)sizeof(T));
        _allocations.Add((nint)ptr);
        return ptr;
    }
}
