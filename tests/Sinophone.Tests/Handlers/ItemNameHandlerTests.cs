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
            _ => ArtifactTestBuilder.ToGzipStream(json),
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
            _ => ArtifactTestBuilder.ToGzipStream(json),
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

        // Items superseded by OtherItemNames in NativePage (claimed), ItemDescriptions stays InGameText.
        config.OtherItemNameSettings.Mode = DisplayMode.NativePage;
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.ItemDescriptionSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.OtherItemNames]);
        Assert.Equal(DisplayMode.Off, ItemNameHandler.ResolveItemNameMode(config));
        Assert.True(ItemNameHandler.IsItemDescriptionInGameText(config));

        // Items in Overlay yields when OtherItemNames is served in NativePage, and works when OtherItemNames is Off.
        config.ItemNameSettings.Mode = DisplayMode.Overlay;
        Assert.Equal(DisplayMode.Off, ItemNameHandler.ResolveItemNameMode(config));
        config.OtherItemNameSettings.Mode = DisplayMode.Off;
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
    private readonly AtkNodeFixture _atk = new();

    public void Dispose()
    {
        _atk.Dispose();
    }

    [Fact]
    public void TooltipSwapper_SyncForDraw_ValidatesLiveAddonBeforeDereferencingStalePointer()
    {
        var addon = Alloc<AddonItemDetail>();
        var liveNameNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Fire Crystal"), width: 160, height: 20);
        addon->ItemNameText = liveNameNode;

        var setTextCalls = 0;
        var swapper = new DrawNodeSwapper(new DrawNodeOperations(
            (node, utf8) =>
            {
                setTextCalls++;
                WriteRawNodeText(node, utf8);
            },
            ResizeNode,
            MeasureNode,
            static (_, text) => ((ushort)(text.Length * 8), 20)));

        swapper.BindAddon("ItemDetail#Name", (AtkUnitBase*)addon);
        Assert.True(swapper.SwapText("ItemDetail#Name", liveNameNode, "火之碎晶", NodeFitMode.GrowSingleLine));
        Assert.Equal(1, setTextCalls);

        // Passing a different addon instance invalidates tracked nodes without dereferencing them.
        var rebuiltAddon = Alloc<AddonItemDetail>();
        Assert.True(swapper.SyncForDraw("ItemDetail#Name", (AtkUnitBase*)rebuiltAddon));
        Assert.False(swapper.HasEntries("ItemDetail#Name"));
        Assert.Equal(1, setTextCalls);

        // Re-bind to live addon, let game overwrite text, and verify SyncForDraw reapplies cleanly.
        WriteRawNodeText(liveNameNode, DrawNodeSwapper.ToNullTerminatedUtf8("Fire Crystal"));
        swapper.BindAddon("ItemDetail#Name", (AtkUnitBase*)addon);
        Assert.True(swapper.SwapText("ItemDetail#Name", liveNameNode, "火之碎晶", NodeFitMode.GrowSingleLine));
        WriteRawNodeText(liveNameNode, DrawNodeSwapper.ToNullTerminatedUtf8("Fire Crystal"));
        var callsBeforeSync = setTextCalls;
        Assert.False(swapper.SyncForDraw("ItemDetail#Name", (AtkUnitBase*)addon));
        Assert.Equal(callsBeforeSync + 1, setTextCalls);
        Assert.Equal("火之碎晶", Encoding.UTF8.GetString(liveNameNode->NodeText.AsSpan()));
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
            _ => ArtifactTestBuilder.ToGzipStream(json),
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

        var outcome = ItemNameHandler.TranslateMirageItemDetailCore(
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

        Assert.Equal(ItemNameHandler.MirageDetailScanOutcome.Matched, outcome);
        Assert.Equal("薩維奈舞裙 \uE03C", SeStringNodeText.ReadNodePlainText(titleNode));
        Assert.True(SeStringNodeText.HasSeStringMacros(descNode->NodeText.AsSpan()));
        Assert.Equal("來自拉札罕的精緻舞衣。\n質地輕盈。", SeStringNodeText.ReadNodePlainText(descNode));
    }

    [Fact]
    public void GrowSingleLineSwap_ClearsFlagsBeforeSetText_CapturesPostSetTextBytes_AndSkipsResizeInApply()
    {
        var addon = Alloc<AtkUnitBase>();
        var nameNode = AllocTextNode(
            DrawNodeSwapper.ToNullTerminatedUtf8("Thavnairian Bustier"),
            width: 80,
            height: 20,
            flags: TextFlags.WordWrap | TextFlags.Ellipsis);

        var setTextCalls = 0;
        var resizeCalls = 0;
        var flagsSeenDuringSetText = new List<TextFlags>();
        var widthsSeenDuringSetText = new List<ushort>();

        void SetTextWithMutation(AtkTextNode* node, byte[] utf8)
        {
            setTextCalls++;
            flagsSeenDuringSetText.Add(node->TextFlags);
            widthsSeenDuringSetText.Add(node->Width);

            // Simulate FFXIV truncating overflowing text when Ellipsis is set AND normalizing \n -> \r.
            var text = Encoding.UTF8.GetString(utf8, 0, Math.Max(0, utf8.Length - 1));
            if ((node->TextFlags & TextFlags.Ellipsis) != 0 && text.Length * 4 > node->Width)
                text = text[..Math.Min(3, text.Length)] + "…";
            text = text.Replace('\n', '\r');
            WriteRawNodeText(node, DrawNodeSwapper.ToNullTerminatedUtf8(text));
        }

        void ResizeNodeSpy(AtkTextNode* node)
        {
            resizeCalls++;
            node->Height = 36;
        }

        static void MeasureNodeStub(AtkTextNode* node, out ushort width, out ushort height)
        {
            width = 180;
            height = 36;
        }

        var swapper = new DrawNodeSwapper(new DrawNodeOperations(
            SetTextWithMutation,
            ResizeNodeSpy,
            MeasureNodeStub,
            static (_, text) => ((ushort)(text.Length * 8), 20)));
        swapper.BindAddon("ItemDetail#Name", addon);

        var twoLineText = ItemNameHandler.FormatItemName("薩維奈舞裙", "Thavnairian Bustier", showEnglish: true, twoLines: true);
        Assert.True(swapper.SwapText("ItemDetail#Name", nameNode, twoLineText, NodeFitMode.GrowSingleLine));

        // WordWrap and Ellipsis must have been cleared BEFORE SetText ran (no truncation!).
        Assert.Equal(TextFlags.None, flagsSeenDuringSetText[0] & (TextFlags.WordWrap | TextFlags.Ellipsis));
        Assert.Equal("薩維奈舞裙\r(Thavnairian Bustier)", Encoding.UTF8.GetString(nameNode->NodeText.AsSpan()));
        Assert.Equal((ushort)180, nameNode->Width);
        Assert.Equal((ushort)20, nameNode->Height);
        Assert.Equal(1, setTextCalls);
        Assert.Equal(1, resizeCalls);

        // Steady-state SyncForDraw: node already holds post-SetText bytes (\r) -> 0 SetText, 0 ResizeNode.
        Assert.False(swapper.SyncForDraw("ItemDetail#Name", addon));
        Assert.Equal(1, setTextCalls);
        Assert.Equal(1, resizeCalls);

        // Game overwrites node back to English and resets flags/width: SyncForDraw restores
        // cleared flags and fitted width BEFORE SetText and still does 0 ResizeNode calls.
        WriteRawNodeText(nameNode, DrawNodeSwapper.ToNullTerminatedUtf8("Thavnairian Bustier"));
        nameNode->TextFlags = TextFlags.WordWrap | TextFlags.Ellipsis;
        nameNode->Width = 80;
        Assert.False(swapper.SyncForDraw("ItemDetail#Name", addon));
        Assert.Equal(2, setTextCalls);
        Assert.Equal(1, resizeCalls);
        Assert.Equal(TextFlags.None, flagsSeenDuringSetText[1] & (TextFlags.WordWrap | TextFlags.Ellipsis));
        Assert.Equal((ushort)180, widthsSeenDuringSetText[1]);
        Assert.Equal("薩維奈舞裙\r(Thavnairian Bustier)", Encoding.UTF8.GetString(nameNode->NodeText.AsSpan()));

        // ClearAddon matches post-SetText bytes (\r) and restores original English + flags + size.
        swapper.ClearAddon("ItemDetail#Name", addon);
        Assert.Equal("Thavnairian Bustier", Encoding.UTF8.GetString(nameNode->NodeText.AsSpan()));
        Assert.Equal(TextFlags.WordWrap | TextFlags.Ellipsis, nameNode->TextFlags);
        Assert.Equal((ushort)80, nameNode->Width);
        Assert.Equal((ushort)20, nameNode->Height);
    }

    [Fact]
    public void SelectMirageItemDetailNodes_MatchesIntraWordDashAndSoftHyphenWrappedDescriptions()
    {
        // Intra-word dash wrap ("two-\rhanded" -> "two-handed").
        var dashNodes = new MirageItemDetailNodeInfo[]
        {
            new(IsVisible: true, IsMultiLine: false, TrimmedText: "Greataxe \uE03C"),
            new(IsVisible: true, IsMultiLine: true, TrimmedText: "A heavy two-\rhanded weapon."),
        };

        ItemNameHandler.SelectMirageItemDetailNodes(
            dashNodes,
            englishName: "Greataxe",
            englishDescription: "A heavy two-handed weapon.",
            out var dashTitleIdx,
            out var dashDescIdx);

        Assert.Equal(0, dashTitleIdx);
        Assert.Equal(1, dashDescIdx);

        // Soft-hyphen wrap ("accom-\rmodates" -> "accommodates").
        var softHyphenNodes = new MirageItemDetailNodeInfo[]
        {
            new(IsVisible: true, IsMultiLine: false, TrimmedText: "Bustier"),
            new(IsVisible: true, IsMultiLine: true, TrimmedText: "A finely tailored garment that accom-\rmodates dancing."),
        };

        ItemNameHandler.SelectMirageItemDetailNodes(
            softHyphenNodes,
            englishName: "Bustier",
            englishDescription: "A finely tailored garment that accommodates dancing.",
            out var softTitleIdx,
            out var softDescIdx);

        Assert.Equal(0, softTitleIdx);
        Assert.Equal(1, softDescIdx);
    }

    [Fact]
    public void TranslateMirageItemDetailCore_DistinguishesNoTranslationFromStaleOrPending()
    {
        var addon = Alloc<AtkUnitBase>();
        addon->Scale = 1f;
        var root = Alloc<AtkResNode>();
        root->Height = 200;
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        var titleNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Untranslated Item"), width: 200, height: 24);
        titleNode->AtkResNode.ParentNode = root;
        titleNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        root->ChildNode = (AtkResNode*)titleNode;

        var emptyLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [], [], [], []);
        var swapper = CreateSwapper();
        var reflow = new TooltipVerticalReflow();
        var infos = new List<MirageItemDetailNodeInfo>();
        var addrs = new List<nint>();

        // Target title node IS populated with this item's English name, but store has no translation -> NoTranslation.
        var noTranslation = ItemNameHandler.TranslateMirageItemDetailCore(
            swapper, reflow, infos, addrs, addon, "Item", 99999,
            englishName: "Untranslated Item",
            englishDesc: "Some description.",
            store: null,
            lookup: emptyLookup,
            translateName: true,
            translateDesc: true,
            showEnglish: false);
        Assert.Equal(ItemNameHandler.MirageDetailScanOutcome.NoTranslation, noTranslation);

        // Addon still holds a DIFFERENT item's text -> StaleOrPending so PreDraw retries.
        var stale = ItemNameHandler.TranslateMirageItemDetailCore(
            swapper, reflow, infos, addrs, addon, "Item", 99998,
            englishName: "Newly Hovered Item",
            englishDesc: "Different description.",
            store: null,
            lookup: emptyLookup,
            translateName: true,
            translateDesc: true,
            showEnglish: false);
        Assert.Equal(ItemNameHandler.MirageDetailScanOutcome.StaleOrPending, stale);
    }

    [Fact]
    public void TranslateMirageItemDetailCore_MatchesAndSplicesDescriptionWithTrailingSuffix()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Item"] = new()
            {
                [12545] =
                [
                    Encoding.UTF8.GetBytes("星藍石"),
                    Encoding.UTF8.GetBytes("unused"),
                    Encoding.UTF8.GetBytes("藍色的寶石。"),
                ],
            },
        };
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        var addon = Alloc<AtkUnitBase>();
        addon->Scale = 1f;
        var root = Alloc<AtkResNode>();
        root->Height = 200;
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        var descGroup = Alloc<AtkResNode>();
        descGroup->Y = 60f;
        descGroup->Height = 60;
        descGroup->ParentNode = root;
        descGroup->NodeFlags = NodeFlags.Visible;

        byte[] suffix =
        [
            (byte)'\r',
            0x02, 0x13, 0x03, 0x02, 0x22, 0x03,
            .. Encoding.UTF8.GetBytes("Owned: 48"),
            0x02, 0x13, 0x02, 0x01, 0x03,
        ];
        byte[] seDescBytes =
        [
            .. Encoding.UTF8.GetBytes("A blue jewel."),
            .. suffix,
            0x00,
        ];
        var descNode = AllocTextNode(seDescBytes, width: 240, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        descNode->AtkResNode.ParentNode = descGroup;
        descNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        descGroup->ChildNode = (AtkResNode*)descNode;
        root->ChildNode = descGroup;

        var swapper = CreateSwapper();
        var reflow = new TooltipVerticalReflow();
        var infos = new List<MirageItemDetailNodeInfo>();
        var addrs = new List<nint>();

        var outcome = ItemNameHandler.TranslateMirageItemDetailCore(
            swapper,
            reflow,
            infos,
            addrs,
            addon,
            "Item",
            12545,
            englishName: "Star Sapphire",
            englishDesc: "A blue jewel.",
            store: null,
            lookup: lookup,
            translateName: false,
            translateDesc: true,
            showEnglish: false,
            screenHeight: 1080);

        Assert.Equal(ItemNameHandler.MirageDetailScanOutcome.Matched, outcome);
        byte[] expected = [.. Encoding.UTF8.GetBytes("藍色的寶石。"), .. suffix];
        Assert.Equal(expected, descNode->NodeText.AsSpan().ToArray());
    }

    [Fact]
    public void FormatTooltipItemName_PreservesHqAndCollectibleSuffixesOnOneAndTwoLines()
    {
        Assert.Equal(
            "火之碎晶 \uE03C",
            ItemNameHandler.FormatTooltipItemName("Fire Crystal \uE03C", "火之碎晶", "Fire Crystal", showEnglish: false));
        Assert.Equal(
            "火之碎晶 (Fire Crystal) \uE03C",
            ItemNameHandler.FormatTooltipItemName("Fire Crystal \uE03C", "火之碎晶", "Fire Crystal", showEnglish: true));
        Assert.Equal(
            "火之碎晶\n(Fire Crystal) \uE03C",
            ItemNameHandler.FormatTooltipItemName("Fire Crystal \uE03C", "火之碎晶", "Fire Crystal", showEnglish: true, twoLines: true));
        Assert.Equal(
            "採集品\uE03D",
            ItemNameHandler.FormatTooltipItemName("Rarefied Ore\uE03D", "採集品", "Rarefied Ore", showEnglish: false));
        Assert.Equal(
            "採集品 (Rarefied Ore)\uE03D",
            ItemNameHandler.FormatTooltipItemName("Rarefied Ore\uE03D", "採集品", "Rarefied Ore", showEnglish: true));
    }

    [Fact]
    public void ItemDetailDescription_PluginAppendsSuffixAfterSwap_ResplicesPreservesRestoreAndAvoidsRetryStorm()
    {
        var addon = Alloc<AddonItemDetail>();
        var unitBase = (AtkUnitBase*)addon;
        unitBase->IsVisible = true;
        var root = Alloc<AtkResNode>();
        root->Width = 300;
        root->Height = 180;
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        var descGroup = Alloc<AtkResNode>();
        descGroup->Y = 40f;
        descGroup->Width = 260;
        descGroup->Height = 40;
        descGroup->ParentNode = root;
        descGroup->NodeFlags = NodeFlags.Visible;

        var footer = Alloc<AtkResNode>();
        footer->Y = 100f;
        footer->Height = 20;
        footer->ParentNode = root;
        footer->NodeFlags = NodeFlags.Visible;

        var englishDesc = "A blue jewel.";
        var chineseDesc = Encoding.UTF8.GetBytes("藍色的寶石。\0");
        var descNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8(englishDesc), width: 240, height: 24, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        descNode->AtkResNode.ParentNode = descGroup;
        descNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        descGroup->ChildNode = (AtkResNode*)descNode;
        descGroup->NextSiblingNode = footer;
        footer->PrevSiblingNode = descGroup;
        root->ChildNode = descGroup;
        addon->DescriptionText = descNode;
        addon->DescriptionGroup = descGroup;

        ushort FakeHeight(byte[] buf)
            => (ushort)(24
                        + (buf.AsSpan().IndexOf((byte)'\r') >= 0 ? 24 : 0)
                        + (buf.AsSpan().IndexOf(chineseDesc.AsSpan(0, 3)) >= 0 ? 24 : 0));

        var setTextCalls = 0;
        var swapper = new DrawNodeSwapper(new DrawNodeOperations(
            (node, utf8) =>
            {
                setTextCalls++;
                WriteRawNodeText(node, utf8);
            },
            node =>
            {
                var buf = _atk.NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
                node->Height = FakeHeight(buf);
            },
            (AtkTextNode* node, out ushort w, out ushort h) =>
            {
                var buf = _atk.NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
                w = 240;
                h = FakeHeight(buf);
            },
            static (_, text) => ((ushort)(text.Length * 8), 20)));
        var reflow = new TooltipVerticalReflow();

        // 1. Initial swap + reflow shifts footer downward by +24 px.
        Assert.True(ItemNameHandler.TryRescanItemDetailDescriptionCore(
            swapper, reflow, addon, hoverChanged: true, "Item", 12545, englishDesc, chineseDesc, screenHeight: 1080));
        Assert.Equal("藍色的寶石。", AtkNodeFixture.ReadNodeText(descNode));
        Assert.Equal(124f, footer->Y);
        var callsAfterFirstSwap = setTextCalls;

        // 2. Third-party plugin appends suffix directly onto our swapped Chinese buffer.
        byte[] pluginSuffix =
        [
            (byte)'\r',
            0x02, 0x13, 0x03, 0x02, 0x22, 0x03,
            .. Encoding.UTF8.GetBytes("Price: 1,000 gil"),
            0x02, 0x13, 0x02, 0x01, 0x03,
        ];
        byte[] mutatedBytes = [.. descNode->NodeText.AsSpan().ToArray(), .. pluginSuffix, 0x00];
        WriteRawNodeText(descNode, mutatedBytes);

        // 3. Rescan with hoverChanged == false reconstructs English + suffix, restores footer, then re-splices Chinese + suffix.
        Assert.True(ItemNameHandler.TryRescanItemDetailDescriptionCore(
            swapper, reflow, addon, hoverChanged: false, "Item", 12545, englishDesc, chineseDesc, screenHeight: 1080));
        byte[] expectedChinese = [.. Encoding.UTF8.GetBytes("藍色的寶石。"), .. pluginSuffix];
        Assert.Equal(expectedChinese, descNode->NodeText.AsSpan().ToArray());
        Assert.True(swapper.HasEntries("ItemDetail"));
        Assert.Equal(124f, footer->Y);

        // 4. Subsequent steady frames perform zero SetText calls (no 10 Hz retry storm).
        var callsAfterResplice = setTextCalls;
        Assert.True(callsAfterResplice > callsAfterFirstSwap);
        for (var i = 0; i < 5; i++)
        {
            Assert.False(ItemNameHandler.TryRescanItemDetailDescriptionCore(
                swapper, reflow, addon, hoverChanged: false, "Item", 12545, englishDesc, chineseDesc, screenHeight: 1080));
        }
        Assert.Equal(callsAfterResplice, setTextCalls);

        // 5. Hide/Clear restores English + plugin suffix and restores footer back to original Y (100f).
        reflow.Restore(unitBase, node => swapper.HasIntactSwap("ItemDetail", node));
        swapper.ClearAddon("ItemDetail", unitBase);
        byte[] expectedEnglish = [.. Encoding.UTF8.GetBytes(englishDesc), .. pluginSuffix];
        Assert.Equal(expectedEnglish, descNode->NodeText.AsSpan().ToArray());
        Assert.Equal(100f, footer->Y);
    }

    private DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            WriteRawNodeText,
            ResizeNode,
            MeasureNode,
            static (_, text) => ((ushort)(text.Length * 8), 20)));

    private void ResizeNode(AtkTextNode* node)
    {
        var buf = _atk.NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
        node->Width = (ushort)Math.Max(node->Width, (buf.Length - 1) * 8);
        node->Height = 40;
    }

    private void MeasureNode(AtkTextNode* node, out ushort width, out ushort height)
    {
        var buf = _atk.NodeBuffers.GetValueOrDefault((nint)node) ?? [0];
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
        => _atk.WriteRawNodeText(node, utf8NullTerminated);

    private T* Alloc<T>() where T : unmanaged => _atk.Alloc<T>();
}
