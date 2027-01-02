using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

[Collection("NativeUiRuntime")]
public sealed unsafe class CodexHandlerTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();

    public void Dispose()
    {
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        _atk.Dispose();
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static NativeSurfaceLookup CreateLookup()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["AkatsukiNoteString"] = new()
            {
                [2] = [Utf8("塔塔露・塔露")],
                [3] = [NativeTestData.MacroBytes("第一行說明文字。<br>第二行說明文字。")],
                [4] = [Utf8("拂曉血盟")],
                [5] = [Utf8("可編輯輸入測試")],
                [6] = [Utf8("數值輸入測試")],
            },
            ["ContentFinderCondition"] = new()
            {
                [4] = [Utf8("s1d1_re"), Utf8("天然要害沙斯塔夏溶洞")],
            },
            ["PlaceName"] = new()
            {
                [10] = [Utf8("西薩納蘭"), Utf8("西薩納蘭")],
            },
            ["Leve"] = new()
            {
                [20] = [Utf8("討伐任務：沙丘強盜"), Utf8("討伐盤據在沙丘的強盜。")],
            },
            ["Addon"] = new()
            {
                [14851] = [Utf8("無盡百科")],
            },
        };

        var codex = CodexLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRawSheets: null,
            akatsukiText:
            [
                (2u, "Tataru Taru"),
                (3u, "First line of notes.\nSecond line of notes."),
                (4u, "The Scions of the Seventh Dawn"),
                (5u, "Editable query"),
                (6u, "Numeric label"),
            ]);

        var duties = DutyLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: primaryRaw,
            fallbackRawSheets: null,
            englishConditions: [(4u, "Sastasha", "Sastasha")]);

        var maps = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: primaryRaw,
            fallbackRawSheets: null,
            englishPlaces: [(10u, "Western Thanalan", "Western Thanalan")]);

        var quests = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [],
            englishLeves: [(20u, "Necrologos: Pale Moonlight", "Slay the brigands.")],
            primaryRawSheets: primaryRaw);

        var menus = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: primaryRaw,
            fallbackRawSheets: null,
            englishAddons: [(14851u, "The Unending Codex", false)]);

        return NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [],
            [],
            extras: new NativeSurfaceExtraSheets(
                CodexLookup: codex,
                DutyLookup: duties,
                MapLookup: maps,
                QuestLookup: quests,
                MenuLookup: menus));
    }

    private AtkUnitBase* AllocAddonWithNodes(params AtkResNode*[] nodes)
    {
        var addon = _atk.Alloc<AtkUnitBase>();
        addon->IsVisible = true;
        if (nodes.Length > 0)
        {
            var list = _atk.AllocArray<nint>(nodes.Length);
            for (var i = 0; i < nodes.Length; i++)
                list[i] = (nint)nodes[i];
            addon->UldManager.NodeList = (AtkResNode**)list;
            addon->UldManager.NodeListCount = (ushort)nodes.Length;
        }

        return addon;
    }

    [Theory]
    [InlineData("AkatsukiNote")]
    [InlineData("WeeklyBingo")]
    [InlineData("MYCWarResultNotebook")]
    [InlineData("VVDNotebook")]
    [InlineData("MKDLoreBook")]
    [InlineData("QuestRedo")]
    [InlineData("RelicNoteBook")]
    public void TranslateAddonCore_TranslatesEverySupportedCodexAddon(string addonName)
    {
        var lookup = CreateLookup();
        var swapper = _atk.CreateSwapper();
        var node = _atk.AllocTextNode("Tataru Taru", width: 200, height: 20);
        var addon = AllocAddonWithNodes((AtkResNode*)node);

        Assert.True(CodexHandler.TranslateAddonCore(swapper, addonName, addon, lookup));
        Assert.Equal("塔塔露・塔露", AtkNodeFixture.ReadNodeText(node));
    }

    [Fact]
    public void TranslateAddonCore_WalksNestedListRenderers_AndSkipsEditableInputs()
    {
        var lookup = CreateLookup();
        var swapper = _atk.CreateSwapper();

        var listRow = _atk.AllocTextNode("The Scions of the Seventh Dawn", width: 240, height: 20);
        var listComp = _atk.AllocListComponentNode(listRow, allocatedLength: 1, listLength: 1);

        var textInputChild = _atk.AllocTextNode("Editable query", width: 160, height: 20);
        var textInput = _atk.AllocComponentNode(ComponentType.TextInput, textInputChild);

        var numericInputChild = _atk.AllocTextNode("Numeric label", width: 160, height: 20);
        var numericInput = _atk.AllocComponentNode(ComponentType.NumericInput, numericInputChild);

        var outerContainer = _atk.AllocComponentNode(ComponentType.Window);
        outerContainer->AtkResNode.ChildNode = (AtkResNode*)listComp;
        listComp->AtkResNode.NextSiblingNode = (AtkResNode*)textInput;
        textInput->AtkResNode.NextSiblingNode = (AtkResNode*)numericInput;

        var addon = AllocAddonWithNodes((AtkResNode*)outerContainer);

        Assert.True(CodexHandler.TranslateAddonCore(swapper, CodexTextPolicy.AkatsukiNoteAddon, addon, lookup));
        Assert.Equal("拂曉血盟", AtkNodeFixture.ReadNodeText(listRow));
        Assert.Equal("Editable query", AtkNodeFixture.ReadNodeText(textInputChild));
        Assert.Equal("Numeric label", AtkNodeFixture.ReadNodeText(numericInputChild));
    }

    [Fact]
    public void TranslateAddonCore_UsesWeeklyBingoAndRelicNoteBookFallbacks_OnlyForThoseAddons()
    {
        var lookup = CreateLookup();
        var swapper = _atk.CreateSwapper();

        var bingoDuty = _atk.AllocTextNode("Sastasha", width: 220, height: 20);
        var bingoPlace = _atk.AllocTextNode("Western Thanalan", width: 220, height: 20);
        var bingoAddon = AllocAddonWithNodes((AtkResNode*)bingoDuty, (AtkResNode*)bingoPlace);

        Assert.True(CodexHandler.TranslateAddonCore(swapper, CodexTextPolicy.WeeklyBingoAddon, bingoAddon, lookup));
        Assert.Equal("天然要害沙斯塔夏溶洞", AtkNodeFixture.ReadNodeText(bingoDuty));
        Assert.Equal("Western Thanalan", AtkNodeFixture.ReadNodeText(bingoPlace));

        var relicDuty = _atk.AllocTextNode("Sastasha", width: 220, height: 20);
        var relicPlace = _atk.AllocTextNode("Western Thanalan", width: 220, height: 20);
        var relicLeve = _atk.AllocTextNode("Necrologos: Pale Moonlight", width: 240, height: 20);
        var relicAddon = AllocAddonWithNodes((AtkResNode*)relicDuty, (AtkResNode*)relicPlace, (AtkResNode*)relicLeve);

        Assert.True(CodexHandler.TranslateAddonCore(swapper, CodexTextPolicy.RelicNoteBookAddon, relicAddon, lookup));
        Assert.Equal("天然要害沙斯塔夏溶洞", AtkNodeFixture.ReadNodeText(relicDuty));
        Assert.Equal("西薩納蘭", AtkNodeFixture.ReadNodeText(relicPlace));
        Assert.Equal("討伐任務：沙丘強盜", AtkNodeFixture.ReadNodeText(relicLeve));
    }

    [Fact]
    public void TranslateAddonCore_EnforcesZeroExtraWrapHeight_AndRestoresOriginalWithoutRewrap()
    {
        var lookup = CreateLookup();
        var swapper = _atk.CreateSwapper();

        var wrappedOriginal = "First line of notes.\rSecond line of notes.";
        var overflowingNode = _atk.AllocTextNode(
            wrappedOriginal,
            width: 240,
            height: 20,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        // Force wrapped measurement to exceed original height (20 + maxWrapExtraHeight 0).
        _atk.ResizeOverrides[(nint)overflowingNode] = (240, 80);

        var addon = AllocAddonWithNodes((AtkResNode*)overflowingNode);
        Assert.False(CodexHandler.TranslateAddonCore(swapper, CodexTextPolicy.AkatsukiNoteAddon, addon, lookup));
        Assert.Equal(wrappedOriginal, AtkNodeFixture.ReadNodeText(overflowingNode));
        Assert.Equal(TextFlags.MultiLine | TextFlags.WordWrap, overflowingNode->TextFlags);

        // Now verify RefreshAddonCore clears translated nodes and restores exact original bytes.
        var titleNode = _atk.AllocTextNode("Tataru Taru", width: 200, height: 20, flags: TextFlags.WordWrap);
        var titleAddon = AllocAddonWithNodes((AtkResNode*)titleNode);
        Assert.True(CodexHandler.TranslateAddonCore(swapper, CodexTextPolicy.AkatsukiNoteAddon, titleAddon, lookup));
        Assert.Equal("塔塔露・塔露", AtkNodeFixture.ReadNodeText(titleNode));

        Assert.False(CodexHandler.RefreshAddonCore(swapper, CodexTextPolicy.AkatsukiNoteAddon, titleAddon, enabled: false));
        Assert.Equal("Tataru Taru", AtkNodeFixture.ReadNodeText(titleNode));
        Assert.Equal(TextFlags.WordWrap, titleNode->TextFlags);
        Assert.True(swapper.IsDirty(CodexTextPolicy.AkatsukiNoteAddon));

        // Null addon returns false cleanly.
        Assert.False(CodexHandler.TranslateAddonCore(swapper, CodexTextPolicy.AkatsukiNoteAddon, null, lookup));
    }

    [Fact]
    public void RefreshAddonCore_EnabledMarksDirty_AfterClearingExistingSwaps()
    {
        var lookup = CreateLookup();
        var swapper = _atk.CreateSwapper();
        var node = _atk.AllocTextNode("The Unending Codex", width: 200, height: 20);
        var addon = AllocAddonWithNodes((AtkResNode*)node);

        Assert.True(CodexHandler.TranslateAddonCore(swapper, CodexTextPolicy.AkatsukiNoteAddon, addon, lookup));
        Assert.False(swapper.IsDirty(CodexTextPolicy.AkatsukiNoteAddon));

        Assert.False(CodexHandler.RefreshAddonCore(swapper, CodexTextPolicy.AkatsukiNoteAddon, addon, enabled: true));
        Assert.Equal("The Unending Codex", AtkNodeFixture.ReadNodeText(node));
        Assert.True(swapper.IsDirty(CodexTextPolicy.AkatsukiNoteAddon));
    }
}
