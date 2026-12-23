using System.Text;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.Text.Evaluator;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// Deep coverage tests for Selection compatible native mode: parameterized Addon preservation,
/// nested Sheet / multi-Time / parameter-aware conditional resolution, prefix-bucketed template
/// matching, event-handler identity surfaces, layout bounds, and steady-state performance.
/// </summary>
public class SelectionCoverageTests
{
    private static readonly char Wildcard = ScriptTextTemplate.Wildcard;

    [Theory]
    [InlineData("確定要捨棄<Sheet(Item,IntegerParameter(1),0)/>嗎？", true)]
    [InlineData("所持Gil：<Format(IntegerParameter(1),FF022C)/>", true)]
    [InlineData("確定要中止「<Highlight>StringParameter(1)</Highlight>」嗎？", true)]
    [InlineData("<Time(IntegerParameter(1))/><Value>TopLevelParameter(222)</Value>年", true)]
    [InlineData("<If(GreaterThan(IntegerParameter(1),0))>有<Else/>無</If>", true)]
    [InlineData("<Switch(IntegerParameter(1))><Case(1)>甲</Case><Case(2)>乙</Case></Switch>", true)]
    [InlineData("確定要退出嗎？", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void HasRuntimeParameters_DetectsParameterizedAddonRows(string? text, bool expected)
        => Assert.Equal(expected, AddonIndex.HasRuntimeParameters(text));

    [Fact]
    public void TranslationStore_DoesNotPreStripParameterizedAddonRows()
    {
        var store = BuildStore(
            sheets: new()
            {
                ["Addon"] = new()
                {
                    ["100"] = new()
                    {
                        ["Text"] = ["請選擇傳送目的地。\n所持Gil：<Format(IntegerParameter(1),FF022C)/>"],
                    },
                },
            },
            descriptors:
            [
                new FakeSheetDescriptor("Addon", "Text", false, new Dictionary<uint, string[]>
                {
                    [100] = ["Please select a destination.\nGil: 0"],
                }),
            ]);

        // Must NOT exist as a pre-stripped broken label ("請選擇傳送目的地。\n所持Gil：").
        Assert.False(store.TryGetAddonLabel("Please select a destination.\nGil: 0", out _));

        // Exact parameterized entry resolves cleanly with the live gil amount.
        Assert.True(SelectionPromptText.TryTranslate(
            store,
            "Please select a destination.\nGil: 12,345",
            out var chinese));
        Assert.Equal("請選擇傳送目的地。\n所持Gil：12,345", chinese);
    }

    [Fact]
    public void AddonIndex_TryResolveText_FallsThroughToSecondMatchingTemplate()
    {
        var index = new AddonIndex();
        index.AddParameterized(
            new AddonParameterTemplate($"Return to {Wildcard}?", [-1]),
            "返回<Sheet(PlaceName,IntegerParameter(1),0)/>（<Value>IntegerParameter(2)</Value>）？",
            null);
        index.AddParameterized(
            new AddonParameterTemplate($"Return to {Wildcard}?", [-1]),
            "要返回<Sheet(PlaceName,IntegerParameter(1),0)/>嗎？",
            null);
        index.SortTemplates();

        var store = BuildStore(
            sheets: new()
            {
                ["PlaceName"] = new()
                {
                    ["22"] = new() { ["Name"] = ["利姆薩・羅敏薩"] },
                },
            },
            descriptors:
            [
                new FakeSheetDescriptor("PlaceName", "Name", true, new Dictionary<uint, string[]>
                {
                    [22] = ["Limsa Lominsa"],
                }),
            ]);

        var resolved = index.TryResolveText(
            "Return to Limsa Lominsa?",
            null,
            (chinese, captures, indices, _) =>
            {
                var text = SelectionPromptText.ResolveAddonText(
                    chinese, "Return to Limsa Lominsa?", captures, store, indices);
                return text.Length > 0 ? text : null;
            },
            out var output);

        Assert.True(resolved);
        Assert.Equal("要返回利姆薩・羅敏薩嗎？", output);
    }

    [Fact]
    public void AddonIndex_AnchoredShortTemplateKept_UnanchoredShortTemplateDropped()
    {
        var index = new AddonIndex();

        // Anchored on both ends ("Discard " + "?" = 9 literal chars >= 6): kept.
        index.AddParameterized(new AddonParameterTemplate($"Discard {Wildcard}?", [-1]), "確定要丟棄嗎？", null);
        // Unanchored on right ("Enter " = 6 literal chars < 10): still dropped.
        index.AddParameterized(new AddonParameterTemplate($"Enter {Wildcard}", [-1]), "進入。", null);

        Assert.Equal(1, index.TemplateCount);
        string[]? captures = null;
        Assert.True(index.TryResolveText(
            "Discard Copper Ore?",
            null,
            (ch, cap, _, _) =>
            {
                captures = cap;
                return ch;
            },
            out var chinese));
        Assert.Equal("確定要丟棄嗎？", chinese);
        Assert.NotNull(captures);
        Assert.Equal(["Copper Ore"], captures);
    }

    [Fact]
    public void AddonIndex_PrefixBucketsPreserveGlobalSpecificityOrderWithWildcardLeadingTemplates()
    {
        var index = new AddonIndex();

        // Wildcard-leading template has MORE literal chars (25) than literal-leading template (18).
        index.AddParameterized(
            new AddonParameterTemplate($"Use {Wildcard} right now please.", [-1]),
            "通用",
            null);
        index.AddParameterized(
            new AddonParameterTemplate($"{Wildcard} copper ore right now please.", [-1]),
            "更具體",
            null);

        // Verify both before SortTemplates() and after SortTemplates().
        Assert.True(index.TryResolveText("Use copper ore right now please.", null, (ch, _, _, _) => ch, out var beforeSort));
        Assert.Equal("更具體", beforeSort);

        index.SortTemplates();

        Assert.True(index.TryResolveText("Use copper ore right now please.", null, (ch, _, _, _) => ch, out var chinese));
        Assert.Equal("更具體", chinese);
    }

    [Fact]
    public void AddonIndex_CacheRoundTrip_PreservesParameterizedExactAndPrefixBuckets()
    {
        var index = new AddonIndex();
        index.AddParameterizedExact("One materia affixed", "鑲有<Value>IntegerParameter(1)</Value>顆魔晶石", null, null);
        index.AddParameterized(
            new AddonParameterTemplate($"Teleport to {Wildcard}?", [-1]),
            "確定要傳送到<Sheet(PlaceName,IntegerParameter(1),0)/>嗎？",
            null);
        index.SortTemplates();

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            index.WriteTo(writer);

        stream.Position = 0;

        var restored = new AddonIndex();
        using (var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
            restored.ReadFrom(reader);

        Assert.True(restored.TryResolveText(
            "One materia affixed",
            null,
            (ch, _, _, _) => SelectionPromptText.ResolveAddonText(ch, "One materia affixed"),
            out var exactResolved));
        Assert.Equal("鑲有1顆魔晶石", exactResolved);

        string[]? captures = null;
        Assert.True(restored.TryResolveText(
            "Teleport to Gridania?",
            null,
            (ch, cap, _, _) =>
            {
                captures = cap;
                return ch;
            },
            out var tpl));
        Assert.Contains("PlaceName", tpl);
        Assert.NotNull(captures);
        Assert.Equal(["Gridania"], captures);
    }

    [Fact]
    public void ResolveAddonText_ResolvesNestedTwoAndThreeLevelSheetTags()
    {
        var store = BuildStore(
            sheets: new()
            {
                ["PlaceName"] = new()
                {
                    ["22"] = new() { ["Name"] = ["利姆薩・羅敏薩"] },
                },
            },
            descriptors:
            [
                new FakeSheetDescriptor("PlaceName", "Name", true, new Dictionary<uint, string[]>
                {
                    [22] = ["Limsa Lominsa"],
                }),
            ]);

        var twoLevel = SelectionPromptText.ResolveAddonText(
            "確定要傳送到「<Sheet(PlaceName,<Sheet(Aetheryte,IntegerParameter(1),8)/>,0)/>」嗎？\n※花費<Format(IntegerParameter(2),FF022C)/>。",
            "Teleport to Limsa Lominsa for 250 gil?",
            captures: ["Limsa Lominsa", "250"],
            store: store,
            parameterIndices: [-1, -1]);

        Assert.Equal("確定要傳送到「利姆薩・羅敏薩」嗎？\n※花費250。", twoLevel);

        var threeLevel = SelectionPromptText.ResolveAddonText(
            "返回點：<Sheet(PlaceName,<Sheet(TerritoryType,<Sheet(Aetheryte,IntegerParameter(1),10)/>,5)/>,0)/>（<Sheet(PlaceName,<Sheet(TerritoryType,<Sheet(Aetheryte,IntegerParameter(1),10)/>,5)/>,0)/>）",
            "Return to Limsa Lominsa?",
            captures: ["Limsa Lominsa"],
            store: store,
            parameterIndices: [-1]);

        Assert.Equal("返回點：利姆薩・羅敏薩（利姆薩・羅敏薩）", threeLevel);
    }

    [Fact]
    public void ResolveAddonText_StripsArticlesIconsAndSimplePluralsForSheetLookup()
    {
        var store = BuildStore(
            sheets: new()
            {
                ["Item"] = new()
                {
                    ["1"] = new() { ["Name"] = ["治療藥水"] },
                },
            },
            descriptors:
            [
                new FakeSheetDescriptor("Item", "Name", true, new Dictionary<uint, string[]>
                {
                    [1] = ["Potion"],
                }),
            ]);

        var withArticleAndHq = SelectionPromptText.ResolveAddonText(
            "要使用<Sheet(Item,IntegerParameter(1),0)/>嗎？",
            "Use a Potion\uE03C?",
            captures: ["a Potion\uE03C"],
            store: store);

        Assert.Equal("要使用治療藥水嗎？", withArticleAndHq);

        var plural = SelectionPromptText.ResolveAddonText(
            "要交換<Sheet(Item,IntegerParameter(1),0)/>嗎？",
            "Exchange Potions?",
            captures: ["Potions"],
            store: store);

        Assert.Equal("要交換治療藥水嗎？", plural);
    }

    [Fact]
    public void ResolveAddonText_MapsRemainingIntegerParametersAfterSheetConsumption()
    {
        var store = BuildStore(
            sheets: new()
            {
                ["Item"] = new()
                {
                    ["5111"] = new() { ["Name"] = ["銅礦"] },
                },
            },
            descriptors:
            [
                new FakeSheetDescriptor("Item", "Name", true, new Dictionary<uint, string[]>
                {
                    [5111] = ["Copper Ore"],
                }),
            ]);

        // IntegerParameter(1) is consumed by <Sheet(Item,IntegerParameter(1),0)/>;
        // remaining IntegerParameter(3) and IntegerParameter(4) map cleanly to 500 and 25.
        var withFee = SelectionPromptText.ResolveAddonText(
            "以<Format(IntegerParameter(3),FF022C)/><If(GreaterThan(IntegerParameter(4),0))>(含手續費<Format(IntegerParameter(4),FF022C)/>)<Else/></If>的價格購買「<Sheet(Item,IntegerParameter(1),0)/>」。",
            "Purchase Copper Ore for 500 gil (25 fee included)?",
            captures: ["Copper Ore", "500", "25"],
            store: store,
            parameterIndices: [-1, -1, -1]);

        Assert.Equal("以500(含手續費25)的價格購買「銅礦」。", withFee);

        // When no fee is shown (only 1 digit: 500), <If> takes <Else/> and IntegerParameter(3) gets 500.
        var withoutFee = SelectionPromptText.ResolveAddonText(
            "以<Format(IntegerParameter(3),FF022C)/><If(GreaterThan(IntegerParameter(4),0))>(含手續費<Format(IntegerParameter(4),FF022C)/>)<Else/></If>的價格購買「<Sheet(Item,IntegerParameter(1),0)/>」。",
            "Purchase Copper Ore for 500 gil?",
            captures: ["Copper Ore", "500"],
            store: store,
            parameterIndices: [-1, -1]);

        Assert.Equal("以500的價格購買「銅礦」。", withoutFee);
    }

    [Fact]
    public void ResolveAddonText_ResolvesMultiTimeTrailingPeriodMinuteLessPmAndWeekday()
    {
        // Multi-<Time> range with start and end timestamps.
        var range = SelectionPromptText.ResolveAddonText(
            "期間：<Time(IntegerParameter(1))/><Value>TopLevelParameter(222)</Value>/<Value>TopLevelParameter(221)</Value>/<Value>TopLevelParameter(219)</Value> <Value>TopLevelParameter(218)</Value>:<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>～<Time(IntegerParameter(2))/><Value>TopLevelParameter(222)</Value>/<Value>TopLevelParameter(221)</Value>/<Value>TopLevelParameter(219)</Value> <Value>TopLevelParameter(218)</Value>:<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>",
            "Open from 8:00 a.m. 27/8/2026 to 11:30 p.m. 30/8/2026.",
            now: new DateTime(2026, 8, 1));

        Assert.Equal("期間：2026/8/27 8:00～2026/8/30 23:30", range);

        // Trailing sentence period after date ("27/8/2013.") and midnight 12:00 a.m. -> 0:00.
        var trailingPeriod = SelectionPromptText.ResolveAddonText(
            "※獲得期限：<Time(IntegerParameter(1))/><Value>TopLevelParameter(222)</Value>/<Value>TopLevelParameter(221)</Value>/<Value>TopLevelParameter(219)</Value> <Value>TopLevelParameter(218)</Value>:<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>截止",
            "Plot available until 12:00 a.m. 27/8/2013.",
            now: new DateTime(2026, 8, 1));

        Assert.Equal("※獲得期限：2013/8/27 0:00截止", trailingPeriod);

        // Weekly recurring schedule: weekday name ("Saturday" -> 7) and minute-less PM ("9 p.m." -> 21).
        var weekly = SelectionPromptText.ResolveAddonText(
            "每週<Switch(TopLevelParameter(220))><Case(1)>週日</Case><Case(2)>週一</Case><Case(3)>週二</Case><Case(4)>週三</Case><Case(5)>週四</Case><Case(6)>週五</Case><Case(7)>週六</Case></Switch>的<If(TopLevelParameter(218))><Switch(TopLevelParameter(218))><Case(1)>1</Case><Case(2)>2</Case><Case(3)>3</Case><Case(4)>4</Case><Case(5)>5</Case><Case(6)>6</Case><Case(7)>7</Case><Case(8)>8</Case><Case(9)>9</Case><Case(10)>10</Case><Case(11)>11</Case><Case(12)>12</Case><Case(13)>13</Case><Case(14)>14</Case><Case(15)>15</Case><Case(16)>16</Case><Case(17)>17</Case><Case(18)>18</Case><Case(19)>19</Case><Case(20)>20</Case><Case(21)>21</Case><Case(22)>22</Case><Case(23)>23</Case></Switch><Else/>0</If>點進行抽選。",
            "The winning number is selected every Saturday at 9 p.m. (Earth time).",
            now: new DateTime(2026, 8, 1));

        Assert.Equal("每週週六的21點進行抽選。", weekly);
    }

    [Fact]
    public void ResolveAddonText_ResolvesSpelledOutNumberWordsAndPreConditionalSwitch()
    {
        var oneMateria = SelectionPromptText.ResolveAddonText(
            "鑲有<Value>IntegerParameter(1)</Value>顆魔晶石",
            "One materia affixed.");
        Assert.Equal("鑲有1顆魔晶石", oneMateria);

        var astralDate = SelectionPromptText.ResolveAddonText(
            "<Switch(IntegerParameter(2))><Case(1)>星1月</Case><Case(2)>靈1月</Case></Switch>　<Value>IntegerParameter(3)</Value>日",
            "15th Sun of the 2nd Astral Moon",
            captures: ["15", "2"],
            parameterIndices: [3, 2]);
        Assert.Equal("靈1月　15日", astralDate);
    }

    [Fact]
    public void ResolveAddonText_DoesNotSilentlyEmptyMissingStringParameter_AndKeepsPlayerParameterIf()
    {
        // Missing StringParameter(1) must fail open (return empty -> stay English).
        var missingString = SelectionPromptText.ResolveAddonText(
            "確定要中止「<Highlight>StringParameter(1)</Highlight>」的委託嗎？",
            "Cancel venture and recall this retainer?");
        Assert.Equal(string.Empty, missingString);

        // PlayerParameter inside <If> is NOT a missing runtime parameter: keep true branch.
        var playerCond = SelectionPromptText.ResolveAddonText(
            "※可以透過<If(PlayerParameter(4))>[Space]鍵<Else/></If>進行切換。",
            "Press Space to switch.");
        Assert.Equal("※可以透過[Space]鍵進行切換。", playerCond);
    }

    [Fact]
    public void TryTranslate_PrefersRuntimeIdOverCollidingAddonLabel_AndFallsBackToEntityNames()
    {
        var store = BuildStore(
            sheets: new()
            {
                ["Addon"] = new()
                {
                    ["1"] = new() { ["Text"] = ["通用標籤"] },
                },
                ["CustomTalk"] = new()
                {
                    ["720896"] = new() { ["MainOption"] = ["進行談話"] },
                },
                ["PlaceName"] = new()
                {
                    ["28"] = new() { ["Name"] = ["利姆薩・羅敏薩下層甲板"] },
                },
            },
            descriptors:
            [
                new FakeSheetDescriptor("Addon", "Text", false, new Dictionary<uint, string[]>
                {
                    [1] = ["Small Talk"],
                }),
                new FakeSheetDescriptor("CustomTalk", "MainOption", false, new Dictionary<uint, string[]>
                {
                    [720896] = ["Small Talk"],
                }),
                new FakeSheetDescriptor("PlaceName", "Name", true, new Dictionary<uint, string[]>
                {
                    [28] = ["Limsa Lominsa Lower Decks"],
                }),
            ]);

        // Without ID: Addon label wins.
        Assert.True(SelectionPromptText.TryTranslate(store, "Small Talk", out var withoutId));
        Assert.Equal("通用標籤", withoutId);

        // With runtime EventHandlerSelector row ID: CustomTalk row wins over colliding Addon label.
        var context = new DialogueContext(new DialogueRowId("CustomTalk", 720896, "MainOption", 0));
        Assert.True(SelectionPromptText.TryTranslate(store, "Small Talk", context, out var withId));
        Assert.Equal("進行談話", withId);

        // Entity name fallback resolves Aethernet destinations without shadowing labels.
        Assert.True(SelectionPromptText.TryTranslate(store, "Limsa Lominsa Lower Decks", out var place));
        Assert.Equal("利姆薩・羅敏薩下層甲板", place);
    }

    [Fact]
    public void TryTranslate_TrimmedRetryResolvesParameterizedAddon()
    {
        var store = BuildStore(
            sheets: new()
            {
                ["Addon"] = new()
                {
                    ["1991"] = new() { ["Text"] = ["鑲有<Value>IntegerParameter(1)</Value>顆魔晶石"] },
                },
            },
            descriptors:
            [
                new FakeSheetDescriptor("Addon", "Text", false, new Dictionary<uint, string[]>
                {
                    [1991] = ["One materia affixed"],
                }),
            ]);

        Assert.True(SelectionPromptText.TryTranslate(store, "One materia affixed.", out var chinese));
        Assert.Equal("鑲有1顆魔晶石", chinese);
    }

    [Fact]
    public void ConditionalText_SwitchSelectsEvaluatedCaseAndPreferTrueOnUnknownChoosesElse()
    {
        const string sw = "<Switch(IntegerParameter(1))><Case(1)>甲</Case><Case(2)>乙</Case><Case(3)>丙</Case></Switch>";
        Assert.Equal("乙", ConditionalText.Resolve(sw, _ => null, _ => 2));
        Assert.Equal("甲", ConditionalText.Resolve(sw, _ => null, _ => 99));
        Assert.Equal("甲", ConditionalText.Resolve(sw, _ => null, _ => null));

        const string nested = "費用<If(IntegerParameter(2))>（含<Value>IntegerParameter(2)</Value>）<Else/>（免費）</If>";
        Assert.Equal(
            "費用（免費）",
            ConditionalText.Resolve(nested, _ => null, null, (t, f) => !t.Contains("IntegerParameter(2)")));
    }

    [Fact]
    public void SelectionLayoutPolicy_ComputeFittedBounds_RespectsRoleAndMinimumBounds()
    {
        // Buttons and list items keep at least original width/height so centered labels stay aligned.
        Assert.Equal(((ushort)120, (ushort)24),
            SelectionLayoutPolicy.ComputeFittedBounds(SelectionNodeRole.Button, 120, 24, 80, 18));
        Assert.Equal(((ushort)180, (ushort)30),
            SelectionLayoutPolicy.ComputeFittedBounds(SelectionNodeRole.Button, 120, 24, 180, 30));
        Assert.Equal(((ushort)200, (ushort)26),
            SelectionLayoutPolicy.ComputeFittedBounds(SelectionNodeRole.ListItem, 200, 26, 110, 20));
        Assert.Equal(((ushort)260, (ushort)32),
            SelectionLayoutPolicy.ComputeFittedBounds(SelectionNodeRole.ListItem, 200, 26, 260, 32));

        // Prompts keep at least original width and adopt measured height when non-zero.
        Assert.Equal(((ushort)300, (ushort)36),
            SelectionLayoutPolicy.ComputeFittedBounds(SelectionNodeRole.Prompt, 300, 40, 280, 36));
        Assert.Equal(((ushort)340, (ushort)60),
            SelectionLayoutPolicy.ComputeFittedBounds(SelectionNodeRole.Prompt, 300, 40, 340, 60));
        Assert.Equal(((ushort)300, (ushort)40),
            SelectionLayoutPolicy.ComputeFittedBounds(SelectionNodeRole.Prompt, 300, 40, 200, 0));

        // Other nodes use measured dimensions when non-zero, else original.
        Assert.Equal(((ushort)140, (ushort)24),
            SelectionLayoutPolicy.ComputeFittedBounds(SelectionNodeRole.Other, 100, 20, 140, 24));
        Assert.Equal(((ushort)100, (ushort)20),
            SelectionLayoutPolicy.ComputeFittedBounds(SelectionNodeRole.Other, 100, 20, 0, 0));
    }

    [Fact]
    public void SelectionLayoutPolicy_HashBytes_IsDeterministicAndDistinguishesInputs()
    {
        var a = Encoding.UTF8.GetBytes("Teleport to Limsa Lominsa?");
        var b = Encoding.UTF8.GetBytes("Teleport to Gridania?");

        Assert.Equal(SelectionLayoutPolicy.HashBytes(a), SelectionLayoutPolicy.HashBytes(a));
        Assert.NotEqual(SelectionLayoutPolicy.HashBytes(a), SelectionLayoutPolicy.HashBytes(b));
        Assert.NotEqual(0UL, SelectionLayoutPolicy.HashBytes(ReadOnlySpan<byte>.Empty));
    }

    [Theory]
    [InlineData(EventHandlerContent.Warp, 131074u, "Warp", 131074u, "Name")]
    [InlineData(EventHandlerContent.CustomTalk, 720896u, "CustomTalk", 720896u, "MainOption")]
    [InlineData(EventHandlerContent.TopicSelect, 3276802u, "TopicSelect", 3276802u, "Name")]
    [InlineData(EventHandlerContent.SpecialShop, 1769473u, "SpecialShop", 1769473u, "Name")]
    [InlineData(EventHandlerContent.Shop, 262151u, "GilShop", 262151u, "Name")]
    [InlineData(EventHandlerContent.CollectablesShop, 3866625u, "CollectablesShop", 3866625u, "Name")]
    [InlineData(EventHandlerContent.FreeCompanyCreditShop, 2752513u, "FccShop", 2752513u, "Name")]
    [InlineData(EventHandlerContent.DisposalShop, 3473409u, "DisposalShop", 3473409u, "ShopName")]
    [InlineData(EventHandlerContent.ChocoboTaxiStand, 1179650u, "ChocoboTaxiStand", 1179650u, "PlaceName")]
    [InlineData(EventHandlerContent.Quest, 65537u, "Quest", 65537u, "Name")]
    public void SelectionEventSurfaces_TryGetRow_MapsKnownEventHandlers(
        EventHandlerContent content,
        uint eventId,
        string expectedSheet,
        uint expectedRowId,
        string expectedField)
    {
        Assert.True(SelectionEventSurfaces.TryGetRow(eventId, (int)content, (ushort)(eventId & 0xFFFF), out var row));
        Assert.Equal(expectedSheet, row.Sheet);
        Assert.Equal(expectedRowId, row.RowId);
        Assert.Equal(expectedField, row.Field);
        Assert.Equal(-1, row.Slot);
    }

    [Fact]
    public void SelectionEventSurfaces_TryGetRow_ReturnsFalseForUnknownContent()
        => Assert.False(SelectionEventSurfaces.TryGetRow(1u, (int)EventHandlerContent.DefaultTalk, 1, out _));

    [Theory]
    [InlineData(EventHandlerContent.Quest, true)]
    [InlineData(EventHandlerContent.CustomTalk, true)]
    [InlineData(EventHandlerContent.GuildLeveAssignment, true)]
    [InlineData(EventHandlerContent.Aetheryte, true)]
    [InlineData(EventHandlerContent.Warp, true)]
    [InlineData(EventHandlerContent.CraftLeveClient, true)]
    [InlineData(EventHandlerContent.ExitRange, true)]
    [InlineData(EventHandlerContent.DefaultTalk, false)]
    [InlineData(EventHandlerContent.Shop, false)]
    [InlineData(EventHandlerContent.SpecialShop, false)]
    [InlineData(EventHandlerContent.TopicSelect, false)]
    [InlineData(EventHandlerContent.ChocoboTaxiStand, false)]
    public void TalkEventReader_IsLuaEventHandler_MatchesVerifiedSubclasses(
        EventHandlerContent content,
        bool expected)
        => Assert.Equal(expected, TalkEventReader.IsLuaEventHandler(content));

    [Fact]
    public void AddonParameterTemplateFactory_HandlesPcNameAndLanguageNounMacros()
    {
        var raw = new Lumina.Text.ReadOnly.ReadOnlySeString(
            NativeTestData.MacroBytes("Invite <pcname(gstr1)> to join?"));

        Assert.True(AddonParameterTemplateFactory.TryBuild(raw.AsSpan(), out var template));
        Assert.Equal($"Invite {Wildcard} to join?", template.Template);
        Assert.Equal([-1], template.ParameterIndices);
    }

    [Fact]
    public void AddonIndex_PrefixBuckets_RouteLiteralAndWildcardTemplatesDeterministically()
    {
        var index = new AddonIndex();
        for (var i = 0; i < 60; i++)
        {
            var prefix = (char)('A' + (i % 26));
            index.AddParameterized(
                new AddonParameterTemplate($"{prefix}ction prompt number {i}: {Wildcard}?", [-1]),
                $"動作提示{i}",
                null);
        }

        // Also add wildcard-leading templates so the merged wildcard+prefix path is exercised.
        for (var i = 0; i < 6; i++)
        {
            index.AddParameterized(
                new AddonParameterTemplate($"{Wildcard} suffix variant number {i}?", [-1]),
                $"後綴提示{i}",
                null);
        }

        index.SortTemplates();

        // Non-matching prefix misses cleanly.
        Assert.False(index.TryResolveText("Zebra unrelated option line", null, (ch, _, _, _) => ch, out _));

        // Literal-prefix templates across multiple buckets resolve with exact captures.
        foreach (var target in new[] { 0, 13, 25, 42, 59 })
        {
            var prefix = (char)('A' + (target % 26));
            string[]? captures = null;
            Assert.True(index.TryResolveText(
                $"{prefix}ction prompt number {target}: Copper Ore?",
                null,
                (ch, cap, _, _) =>
                {
                    captures = cap;
                    return ch;
                },
                out var zh));
            Assert.Equal($"動作提示{target}", zh);
            Assert.NotNull(captures);
            Assert.Equal(["Copper Ore"], captures!);
        }

        // Wildcard-leading templates resolve regardless of leading letter.
        string[]? wildcardCaptures = null;
        Assert.True(index.TryResolveText(
            "CustomItem suffix variant number 4?",
            null,
            (ch, cap, _, _) =>
            {
                wildcardCaptures = cap;
                return ch;
            },
            out var wildcardZh));
        Assert.Equal("後綴提示4", wildcardZh);
        Assert.NotNull(wildcardCaptures);
        Assert.Equal(["CustomItem"], wildcardCaptures!);
    }

    [Fact]
    public void NameIndex_SheetScopedLookupAndIsolation_PreventsCrossSheetCollisionsAndPollution()
    {
        var store = BuildStore(
            sheets: new()
            {
                ["Addon"] = new()
                {
                    ["1"] = new() { ["Text"] = ["0"] },
                },
                ["BNpcName"] = new()
                {
                    ["7674"] = new() { ["Singular"] = ["霧牢"] },
                    ["8132"] = new() { ["Singular"] = ["大漩渦"] },
                },
                ["Item"] = new()
                {
                    ["7687"] = new() { ["Name"] = ["鱗腳螺"] },
                },
                ["PlaceName"] = new()
                {
                    ["425"] = new() { ["Name"] = ["海霧村"] },
                },
                ["GrandCompany"] = new()
                {
                    ["1"] = new() { ["Name"] = ["黑渦團"] },
                },
                ["ClassJob"] = new()
                {
                    ["10"] = new() { ["Name"] = ["甲冑師"] },
                },
                ["Quest"] = new()
                {
                    ["65537"] = new() { ["Name"] = ["招募冒險者"] },
                },
            },
            descriptors:
            [
                new FakeSheetDescriptor("Addon", "Text", false, new Dictionary<uint, string[]> { [1] = ["0"] }),
                new FakeSheetDescriptor("BNpcName", "Singular", true, new Dictionary<uint, string[]>
                {
                    [7674] = ["Mist"],
                    [8132] = ["Maelstrom"],
                }),
                new FakeSheetDescriptor("Item", "Name", true, new Dictionary<uint, string[]> { [7687] = ["Armorer"] }),
                new FakeSheetDescriptor("PlaceName", "Name", true, new Dictionary<uint, string[]> { [425] = ["Mist"] }),
                new FakeSheetDescriptor("GrandCompany", "Name", true, new Dictionary<uint, string[]> { [1] = ["Maelstrom"] }),
                new FakeSheetDescriptor("ClassJob", "Name", true, new Dictionary<uint, string[]> { [10] = ["Armorer"] }),
                new FakeSheetDescriptor("Quest", "Name", true, new Dictionary<uint, string[]> { [65537] = ["A Good Adventurer"] }),
            ]);

        // General TryGetName stays scoped to NPC/item names: Quest never pollutes nameplates,
        // and BNpcName "Mist" still resolves to "霧牢" for nameplates/battle talk.
        Assert.False(store.TryGetName("A Good Adventurer", out _));
        Assert.True(store.TryGetName("Mist", out var bnpcMist));
        Assert.Equal("霧牢", bnpcMist);

        // Selection entity lookups prefer PlaceName/GrandCompany over BNpcName collisions.
        Assert.True(SelectionPromptText.TryTranslate(store, "Mist", out var placeMist));
        Assert.Equal("海霧村", placeMist);
        Assert.True(SelectionPromptText.TryTranslate(store, "Maelstrom", out var gcMaelstrom));
        Assert.Equal("黑渦團", gcMaelstrom);

        // <Sheet(SheetName, ...)> respects the outer sheet name and never leaks Addon label "0".
        Assert.Equal(
            "要返回到海霧村嗎？",
            SelectionPromptText.ResolveAddonText(
                "要返回到<Sheet(PlaceName,<Sheet(Aetheryte,IntegerParameter(1),8)/>,0)/>嗎？",
                "Return to Mist?",
                captures: ["Mist"],
                store: store));
        Assert.Equal(
            "確定要重置甲冑師的分解技能嗎？",
            SelectionPromptText.ResolveAddonText(
                "確定要重置<Sheet(ClassJob,IntegerParameter(1),0)/>的分解技能嗎？",
                "Reset your desynthesis skill for Armorer?",
                captures: ["Armorer"],
                store: store));
        Assert.Equal(
            string.Empty,
            SelectionPromptText.ResolveAddonText(
                "要修理下列裝備嗎？\n<Sheet(Item,IntegerParameter(1),0)/>\n費用：<Value>IntegerParameter(2)</Value>",
                "Repair  for 0 gil?",
                captures: ["0", "0"],
                store: store));

        // NameIndex binary cache round-trip preserves sheet-scoped entries.
        var nameIndex = new NameIndex();
        nameIndex.AddText("Mist", "霧牢");
        nameIndex.AddSheetText("PlaceName", "Mist", "海霧村");
        nameIndex.AddRow("PlaceName", 425, "海霧村");

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            nameIndex.WriteTo(writer);
        stream.Position = 0;

        var restored = new NameIndex();
        using (var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
            restored.ReadFrom(reader);

        Assert.True(restored.HasSheetText("PlaceName"));
        Assert.True(restored.TryGetSheetText("PlaceName", "mist", out var restoredPlace));
        Assert.Equal("海霧村", restoredPlace);
    }

    [Fact]
    public void TryTranslate_VerifiesRowTextBeforeNameById_AndDoesNotLeakRawAddonMacrosOnRetries()
    {
        var store = BuildStore(
            sheets: new()
            {
                ["Addon"] = new()
                {
                    ["1"] = new() { ["Text"] = ["取消"] },
                    ["1800"] = new() { ["Text"] = ["要接受前往「<Sheet(PlaceName,<Sheet(Aetheryte,IntegerParameter(1),8)/>,0)/>」的傳送邀請嗎？"] },
                },
                ["Quest"] = new()
                {
                    ["65537"] = new() { ["Name"] = ["招募冒險者"] },
                },
            },
            descriptors:
            [
                new FakeSheetDescriptor("Addon", "Text", false, new Dictionary<uint, string[]>
                {
                    [1] = ["Cancel"],
                    [1800] = ["Accept Teleport to ?"],
                }),
                new FakeSheetDescriptor("Quest", "Name", true, new Dictionary<uint, string[]>
                {
                    [65537] = ["A Good Adventurer"],
                }),
            ]);

        // Misaligned Quest row ID on a "Cancel" button must fail verification and translate as "取消".
        var questContext = new DialogueContext(new DialogueRowId("Quest", 65537, "Name"));
        Assert.True(SelectionPromptText.TryTranslate(store, "Cancel", questContext, out var cancel));
        Assert.Equal("取消", cancel);

        // Matching Quest row ID translates cleanly.
        Assert.True(SelectionPromptText.TryTranslate(store, "A Good Adventurer", questContext, out var quest));
        Assert.Equal("招募冒險者", quest);

        // Unresolved parameterized Addon row with trailing '?' must fail open instead of leaking
        // raw "<Sheet(...)/>" macros through the trimmed retry path.
        var addonContext = new DialogueContext(new DialogueRowId("Addon", 1800, "Text", 0));
        Assert.False(SelectionPromptText.TryTranslate(store, "Accept Teleport to UnknownPlace?", addonContext, out var leaked));
        Assert.Equal(string.Empty, leaked);
    }

    [Fact]
    public void SelectionLayoutPolicy_BuildSelectorRowMap_HandlesAlignedShiftedSubOptionAndConflicts()
    {
        var store = BuildStore(
            sheets: new()
            {
                ["Quest"] = new() { ["65537"] = new() { ["Name"] = ["招募冒險者"] } },
                ["CustomTalk"] = new()
                {
                    ["720896"] = new()
                    {
                        ["MainOption"] = ["進行談話"],
                        ["SubOption"] = ["查看說明"],
                    },
                },
                ["GilShop"] = new()
                {
                    ["262151"] = new() { ["Name"] = ["購買道具"] },
                    ["262152"] = new() { ["Name"] = ["武器商店"] },
                },
            },
            descriptors:
            [
                new FakeSheetDescriptor("Quest", "Name", true, new Dictionary<uint, string[]> { [65537] = ["A Good Adventurer"] }),
                new FakeSheetDescriptor("CustomTalk", "MainOption", false, new Dictionary<uint, string[]> { [720896] = ["Small Talk"] }),
                new FakeSheetDescriptor("CustomTalk", "SubOption", false, new Dictionary<uint, string[]> { [720896] = ["View Details"] }),
                new FakeSheetDescriptor("GilShop", "Name", false, new Dictionary<uint, string[]>
                {
                    [262151] = ["Purchase Items"],
                    [262152] = ["Purchase Items"],
                }),
            ]);

        // Shifted/filtered popup menu: index 0 is "View Details" (CustomTalk.SubOption),
        // index 1 is "A Good Adventurer" (Quest, originally selector index 0), index 2 is "Cancel".
        var options = new List<SelectionSelectorOption>
        {
            new(0, new DialogueRowId("Quest", 65537, "Name"), "QUEST_001"),
            new(1, new DialogueRowId("CustomTalk", 720896, "MainOption"), "CT_001"),
            new(2, new DialogueRowId("GilShop", 262151, "Name"), string.Empty),
            new(3, new DialogueRowId("GilShop", 262152, "Name"), string.Empty),
        };
        var popupEntries = new[] { "View Details", "A Good Adventurer", "Purchase Items", "Cancel" };

        var map = SelectionLayoutPolicy.BuildSelectorRowMap(options, popupEntries, store.VerifyRowText);
        Assert.NotNull(map);
        Assert.Equal(new DialogueRowId("Quest", 65537, "Name"), map!["A Good Adventurer"]);
        Assert.Equal(new DialogueRowId("CustomTalk", 720896, "SubOption"), map["View Details"]);
        // "Purchase Items" collides across two different GilShop row IDs -> omitted to fail open.
        Assert.False(map.ContainsKey("Purchase Items"));
        // "Cancel" matches no selector row -> never assigned a neighbor's row ID.
        Assert.False(map.ContainsKey("Cancel"));
    }

    [Fact]
    public void SelectionLayoutPolicy_BuildSelectorRowMap_HandlesUnavailableDuplicatesEmptyAndSecondaryRows()
    {
        var rowA = new DialogueRowId("Quest", 100, "Name");
        var rowB = new DialogueRowId("Quest", 200, "Name");

        // Empty inputs return null.
        Assert.Null(SelectionLayoutPolicy.BuildSelectorRowMap([], ["A"], (_, _) => RowTextMatch.Matched));
        Assert.Null(SelectionLayoutPolicy.BuildSelectorRowMap([new(0, rowA, "")], [], (_, _) => RowTextMatch.Matched));

        // Aligned option accepts RowTextMatch.Unavailable, while shifted option ignores Unavailable.
        var unavailableMap = SelectionLayoutPolicy.BuildSelectorRowMap(
            [
                new(0, rowA, ""),
                new(5, rowB, ""), // out-of-range index -> shifted scan only -> Unavailable ignored
            ],
            ["Aligned Entry", "Other Entry"],
            (_, _) => RowTextMatch.Unavailable);
        Assert.NotNull(unavailableMap);
        Assert.Single(unavailableMap!);
        Assert.Equal(rowA, unavailableMap["Aligned Entry"]);

        // Duplicate identical DialogueRowId for the same text does not conflict.
        var dupMap = SelectionLayoutPolicy.BuildSelectorRowMap(
            [
                new(0, rowA, ""),
                new(1, rowA, ""),
            ],
            ["Same Option", "Same Option"],
            (row, text) => row == rowA && text == "Same Option" ? RowTextMatch.Matched : RowTextMatch.Mismatch);
        Assert.NotNull(dupMap);
        Assert.Equal(rowA, dupMap!["Same Option"]);

        // SelectionEventSurfaces.TryGetSecondaryRow maps only CustomTalk.MainOption -> SubOption.
        Assert.True(SelectionEventSurfaces.TryGetSecondaryRow(
            new DialogueRowId("CustomTalk", 720896, "MainOption"),
            out var secondary));
        Assert.Equal(new DialogueRowId("CustomTalk", 720896, "SubOption"), secondary);
        Assert.False(SelectionEventSurfaces.TryGetSecondaryRow(
            new DialogueRowId("CustomTalk", 720896, "SubOption"),
            out _));
        Assert.False(SelectionEventSurfaces.TryGetSecondaryRow(
            new DialogueRowId("Quest", 65537, "Name"),
            out _));
    }

    [Fact]
    public void ResolveAddonText_DoesNotDuplicateDigitsWhenNumberWordAppearsBeforeDigit()
    {
        // "one" precedes digit "500". IntegerParameter(2) is absent from English and must fail open
        // rather than reusing "500" from numbersAndWords[1].
        var unresolved = SelectionPromptText.ResolveAddonText(
            "花費<Format(IntegerParameter(1),FF022C)/>Gil，剩餘<Format(IntegerParameter(2),FF022C)/>次",
            "Only one player may enter. Cost: 500 gil.");
        Assert.Equal(string.Empty, unresolved);

        var unresolvedValue = SelectionPromptText.ResolveAddonText(
            "花費<Value>IntegerParameter(1)</Value>Gil，剩餘<Value>IntegerParameter(2)</Value>次",
            "Only one player may enter. Cost: 500 gil.");
        Assert.Equal(string.Empty, unresolvedValue);
    }

    [Fact]
    public void ResolveAddonText_ClockRegexRejectsAmWords_AndMultiTimeHandlesMissingClockAndTwoWeekdays()
    {
        // "5 amber" must NOT be parsed as 5:00 a.m.
        const string clockOnly =
            "<Time(IntegerParameter(1))/><Value>TopLevelParameter(218)</Value>:<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>";
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(clockOnly, "Collect 5 amber crystals."));
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(clockOnly, "Select 2 among these options."));

        // Two <Time> segments with only 1 clock must fail open rather than copying start clock to end clock.
        const string range =
            "<Time(IntegerParameter(1))/><Value>TopLevelParameter(221)</Value>/<Value>TopLevelParameter(219)</Value> <Value>TopLevelParameter(218)</Value>:<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>" +
            "～<Time(IntegerParameter(2))/><Value>TopLevelParameter(221)</Value>/<Value>TopLevelParameter(219)</Value> <Value>TopLevelParameter(218)</Value>:<TwoDigitValue>TopLevelParameter(217)</TwoDigitValue>";
        Assert.Equal(
            string.Empty,
            SelectionPromptText.ResolveAddonText(range, "From 8/27 10:00 to 8/29.", now: new DateTime(2026, 8, 1)));

        // Same-day range with 1 date and 2 clocks reuses the single date cleanly.
        Assert.Equal(
            "8/27 10:00～8/27 12:30",
            SelectionPromptText.ResolveAddonText(range, "On 8/27 from 10:00 to 12:30.", now: new DateTime(2026, 8, 1)));

        // Two <Time> segments with two weekdays map each weekday in order.
        const string twoWeekdays =
            "<Time(IntegerParameter(1))/><Switch(TopLevelParameter(220))><Case(1)>週日</Case><Case(7)>週六</Case></Switch> <Value>TopLevelParameter(218)</Value>點" +
            "～<Time(IntegerParameter(2))/><Switch(TopLevelParameter(220))><Case(1)>週日</Case><Case(7)>週六</Case></Switch> <Value>TopLevelParameter(218)</Value>點";
        Assert.Equal(
            "週六 21點～週日 9點",
            SelectionPromptText.ResolveAddonText(twoWeekdays, "From Saturday 9 p.m. to Sunday 9 a.m."));
    }

    [Fact]
    public void ResolveAddonText_UnknownRuntimeSwitchFailsOpen_AndDollarInStringParamIsLiteral()
    {
        const string teleportInvite =
            "<Highlight>StringParameter(1)</Highlight>發來了傳送到<Switch(IntegerParameter(2))><Case(1)>格里達尼亞新街</Case><Case(2)>彎枝牧場</Case></Switch>的邀請。";

        // Unknown IntegerParameter(2) must fail open instead of guessing Case(1) ("格里達尼亞新街").
        Assert.Equal(
            string.Empty,
            SelectionPromptText.ResolveAddonText(
                teleportInvite,
                "Y'shtola sent you a teleport offer to Quarrymill.",
                captures: ["Y'shtola"],
                parameterIndices: [1]));

        // Known IntegerParameter(2) resolves to the exact case.
        Assert.Equal(
            "Y'shtola發來了傳送到彎枝牧場的邀請。",
            SelectionPromptText.ResolveAddonText(
                teleportInvite,
                "Y'shtola sent you a teleport offer to Bentbranch Meadows.",
                captures: ["Y'shtola", "2"],
                parameterIndices: [1, 2]));

        // Literal '$' in quoted StringParameter(1) must not trigger Regex.Replace group syntax.
        Assert.Equal(
            "任務「$100」",
            SelectionPromptText.ResolveAddonText(
                "任務「StringParameter(1)」",
                "Quest \"$100\""));
    }

    [Fact]
    public void SelectionLayoutPolicy_RoleForComponentType_ClassifiesRadioButtonsAndControls()
    {
        Assert.Equal(SelectionNodeRole.Button, SelectionLayoutPolicy.RoleForComponentType(ComponentType.Button));
        Assert.Equal(SelectionNodeRole.Button, SelectionLayoutPolicy.RoleForComponentType(ComponentType.CheckBox));
        Assert.Equal(SelectionNodeRole.Button, SelectionLayoutPolicy.RoleForComponentType(ComponentType.RadioButton));
        Assert.Equal(SelectionNodeRole.Button, SelectionLayoutPolicy.RoleForComponentType(ComponentType.HoldButton));
        Assert.Equal(SelectionNodeRole.ListItem, SelectionLayoutPolicy.RoleForComponentType(ComponentType.ListItemRenderer));
        Assert.Equal(SelectionNodeRole.Other, SelectionLayoutPolicy.RoleForComponentType(ComponentType.Base));
        Assert.Equal(SelectionNodeRole.Other, SelectionLayoutPolicy.RoleForComponentType(ComponentType.Window));
        Assert.Equal(SelectionNodeRole.Other, SelectionLayoutPolicy.RoleForComponentType(ComponentType.TextNineGrid));
    }

    [Fact]
    public void EvaluateAddonTemplate_RejectsUnfilledLocalsUnsafeMacrosAndOutOfRangeSwitch()
    {
        var evaluator = new FakeSeStringEvaluator();

        // Missing lnum1 (e.g. AddParameterizedExact with empty captures/null indices) must return null
        // instead of letting default(SeStringParameter) render 0.
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(evaluator, "鑲有<num(lnum1)>顆魔晶石", [], null));
        Assert.Equal(0, evaluator.CallCount);

        // Missing lnum2 when only lnum1 is captured must return null (including inside <if> and <switch>).
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator,
            "花費<kilo(lnum1,\\,)><if([lnum2>0],含<num(lnum2)>手續費,免費)>",
            ["500"],
            [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator,
            "<string(lstr1)>發來了傳送到<switch(lnum2,格里達尼亞新街,彎枝牧場)>的邀請。",
            ["Y'shtola"],
            [1]));
        Assert.Equal(0, evaluator.CallCount);

        // Out-of-range <switch(lnum1, ...)> (0 or > case count) must return null.
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<switch(lnum1,甲,乙)>", ["0"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<switch(lnum1,甲,乙)>", ["3"], [1]));
        Assert.Equal(0, evaluator.CallCount);

        // Empty/whitespace lstr or non-numeric lnum must return null.
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "任務「<string(lstr1)>」", ["   "], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "鑲有<num(lnum1)>顆魔晶石", ["one"], [1]));
        Assert.Equal(0, evaluator.CallCount);

        // Unsafe macros (settime, setresettime, standalone time placeholders, sheet, sheetsub, nested sheet,
        // chnoun, fixed, levelpos, ordinal, float, 0-case switch) must return null.
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<settime(lnum1)><num(t_year)>", ["123"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<setresettime(17)>", [], null));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<num(t_hour)>:<sec(t_min)>", [], null));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<sheet(Item,lnum1,0)>", ["1"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<sheetsub(Item,lnum1,0)>", ["1"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<head(<sheet(ClassJob,lnum1,0)>)>", ["1"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<chnoun(Item,1,lnum1,1,1)>", ["1"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<fixed(6,618)>", [], null));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<levelpos(lnum1)>", ["1"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<ordinal(lnum1)>", ["1"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<float(lnum1,10,.)>", ["12"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<switch(gnum4)>", [], null));
        // Oversized local parameter index must return null without allocating a giant array.
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<num(lnum2000000000)>", ["5"], [1]));
        // Dual-typed same index (both lnum1 and lstr1) cannot fit into one Span<SeStringParameter> slot.
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "<num(lnum1)>:<string(lstr1)>", ["5"], [1]));
        // Malformed comma-separated tokens must not be coerced into integers.
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "花費<num(lnum1)>", ["1,2"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "花費<num(lnum1)>", [",5,"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "花費<num(lnum1)>", ["1,,000"], [1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "花費<num(lnum1)>", ["1234,567"], [1]));
        // Conflicting or invalid duplicate captures for a required index must fail open.
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "花費<num(lnum1)>", ["500", "999"], [1, 1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "花費<num(lnum1)>", ["500", "abc"], [1, 1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "花費<num(lnum1)>", ["500", ""], [1, 1]));
        Assert.Null(SelectionPromptText.EvaluateAddonTemplate(
            evaluator, "任務「<string(lstr1)>」", ["Alpha", "Beta"], [1, 1]));
        Assert.Equal(0, evaluator.CallCount);

        // Valid numeric (including thousands separators, zero-padded digits, and matching duplicates)
        // + string + in-range switch + explicit 0 + numeric-looking lstr + global-only succeed.
        Assert.Equal(
            "EVAL:500",
            SelectionPromptText.EvaluateAddonTemplate(evaluator, "花費<kilo(lnum1,\\,)>", ["500"], [1]));
        Assert.Single(evaluator.LastLocals);
        Assert.False(evaluator.LastLocals[0].IsString);
        Assert.Equal(500u, evaluator.LastLocals[0].UIntValue);

        Assert.Equal(
            "EVAL:1234567",
            SelectionPromptText.EvaluateAddonTemplate(evaluator, "花費<kilo(lnum1,\\,)>", ["1,234,567"], [1]));
        Assert.Equal(1234567u, evaluator.LastLocals[0].UIntValue);

        Assert.Equal(
            "EVAL:5",
            SelectionPromptText.EvaluateAddonTemplate(evaluator, "<sec(lnum1)>", ["05"], [1]));
        Assert.Equal(5u, evaluator.LastLocals[0].UIntValue);

        Assert.Equal(
            "EVAL:500",
            SelectionPromptText.EvaluateAddonTemplate(evaluator, "花費<num(lnum1)>", ["500", "500"], [1, 1]));
        Assert.Single(evaluator.LastLocals);

        // Unreferenced extra capture indices do not enlarge the locals span.
        Assert.Equal(
            "EVAL:5",
            SelectionPromptText.EvaluateAddonTemplate(evaluator, "<num(lnum1)>", ["5", "unused"], [1, 10]));
        Assert.Single(evaluator.LastLocals);

        Assert.Equal(
            "EVAL:0",
            SelectionPromptText.EvaluateAddonTemplate(evaluator, "<if([lnum1>0],有,無)>", ["0"], [1]));
        Assert.Equal(0u, evaluator.LastLocals[0].UIntValue);

        Assert.Equal(
            "EVAL:Y'shtola,2",
            SelectionPromptText.EvaluateAddonTemplate(
                evaluator,
                "<string(lstr1)>發來了傳送到<switch(lnum2,格里達尼亞新街,彎枝牧場)>的邀請。",
                ["Y'shtola", "2"],
                [1, 2]));
        Assert.Equal(2, evaluator.LastLocals.Length);
        Assert.True(evaluator.LastLocals[0].IsString);
        Assert.Equal("Y'shtola", evaluator.LastLocals[0].StringValue.ExtractText());
        Assert.False(evaluator.LastLocals[1].IsString);
        Assert.Equal(2u, evaluator.LastLocals[1].UIntValue);

        // Numeric text captured for lstr1 must stay a string parameter rather than being coerced to uint.
        Assert.Equal(
            "EVAL:777",
            SelectionPromptText.EvaluateAddonTemplate(evaluator, "任務「<string(lstr1)>」", ["777"], [1]));
        Assert.True(evaluator.LastLocals[0].IsString);
        Assert.Equal("777", evaluator.LastLocals[0].StringValue.ExtractText());

        // Global-only macro (<if(gnum4,...)>) has no required locals and evaluates cleanly.
        Assert.Equal(
            "EVAL:",
            SelectionPromptText.EvaluateAddonTemplate(evaluator, "<if(gnum4,大姐,小哥)>", [], null));
    }

    [Fact]
    public void TryTranslate_FallsBackToResolveAddonText_WhenMacroTemplateHasUnfilledLocals()
    {
        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "7.4",
            Sheets = new()
            {
                ["Addon"] = new()
                {
                    ["1991"] = new() { ["Text"] = ["鑲有<Value>IntegerParameter(1)</Value>顆魔晶石"] },
                },
            },
            AddonTemplates = new()
            {
                ["1991"] = "鑲有<num(lnum1)>顆魔晶石",
            },
        };

        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            [
                new FakeSheetDescriptor("Addon", "Text", false, new Dictionary<uint, string[]>
                {
                    [1991] = ["One materia affixed"],
                }),
            ],
            ChineseVariant.Traditional,
            new FakePluginLog());
        Assert.NotNull(store);

        var evaluator = new FakeSeStringEvaluator();
        Assert.True(SelectionPromptText.TryTranslate(
            store!,
            "One materia affixed",
            default,
            evaluator,
            out var chinese));
        Assert.Equal("鑲有1顆魔晶石", chinese);
        Assert.Equal(0, evaluator.CallCount);
    }

    [Fact]
    public void ResolveAddonText_NumericDateRejectsVersionsAndRanges_AndParsesRealDates()
    {
        const string dateOnly =
            "<Time(IntegerParameter(1))/><Value>TopLevelParameter(222)</Value>/<Value>TopLevelParameter(221)</Value>/<Value>TopLevelParameter(219)</Value>";
        var now = new DateTime(2026, 8, 1);

        // Version numbers, decimals, semver, plain hyphen ranges, mixed separators, and bogus years must NOT match.
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(dateOnly, "Available in Patch 7.2.", now: now));
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(dateOnly, "Updated for version 7.2.1.", now: now));
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(dateOnly, "Requires 1.5 hours.", now: now));
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(dateOnly, "Open for 10-12 players.", now: now));
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(dateOnly, "Ranks 1-5 receive rewards.", now: now));
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(dateOnly, "Code 10-12-14 is invalid.", now: now));
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(dateOnly, "Mixed 8/27-2026 date.", now: now));
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(dateOnly, "Mixed 27.08-2026 date.", now: now));
        Assert.Equal(string.Empty, SelectionPromptText.ResolveAddonText(dateOnly, "Bogus 0000-01-01 date.", now: now));

        // When a version number and a hyphen range precede a real date, only the real date is read.
        Assert.Equal(
            "2026/8/27",
            SelectionPromptText.ResolveAddonText(
                dateOnly,
                "Patch 7.2 rewards for 10-12 players end on 8/27.",
                now: now));

        // Valid 3-part ISO, German dot, hyphen, and 2-digit slash dates all parse cleanly.
        Assert.Equal("2026/8/27", SelectionPromptText.ResolveAddonText(dateOnly, "Ends 2026-08-27.", now: now));
        Assert.Equal("2026/8/27", SelectionPromptText.ResolveAddonText(dateOnly, "Ends 27.08.2026.", now: now));
        Assert.Equal("2026/8/27", SelectionPromptText.ResolveAddonText(dateOnly, "Ends 08-27-2026.", now: now));
        Assert.Equal("2026/8/27", SelectionPromptText.ResolveAddonText(dateOnly, "Ends 2026/8/27.", now: now));
        Assert.Equal("2026/8/27", SelectionPromptText.ResolveAddonText(dateOnly, "Ends 8/27/26.", now: now));
    }

    [Fact]
    public void ResolveAddonText_PlainTextFastPath_CleansPuaWithoutParameterLookup()
    {
        Assert.Equal(
            "確定要繼續嗎？",
            SelectionPromptText.ResolveAddonText("確定\uE03C要繼續嗎？", "Proceed?"));
    }

    [Fact]
    public void ConditionalText_NestedSwitchFallback_SelectsOuterCaseSafely()
    {
        const string text =
            "<Switch(PlayerParameter(1))><Case(1)><Switch(PlayerParameter(2))><Case(1)>內層一</Case><Case(2)>內層二</Case></Switch></Case><Case(2)>外層二</Case></Switch>";

        Assert.Equal("內層一", ConditionalText.Resolve(text, _ => null, _ => null));
    }

    private sealed class FakeSeStringEvaluator : ISeStringEvaluator
    {
        public int CallCount { get; private set; }
        public SeStringParameter[] LastLocals { get; private set; } = [];

        public ReadOnlySeString Evaluate(
            ReadOnlySeString seString,
            Span<SeStringParameter> localParameters = default,
            ClientLanguage? language = null)
        {
            CallCount++;
            LastLocals = localParameters.ToArray();
            var parts = new string[LastLocals.Length];
            for (var i = 0; i < LastLocals.Length; i++)
            {
                parts[i] = LastLocals[i].IsString
                    ? LastLocals[i].StringValue.ExtractText()
                    : LastLocals[i].UIntValue.ToString();
            }

            return new ReadOnlySeString(Encoding.UTF8.GetBytes("EVAL:" + string.Join(',', parts)));
        }

        public ReadOnlySeString Evaluate(ReadOnlySeStringSpan seString, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();

        public ReadOnlySeString EvaluateMacroString(string macroString, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();

        public ReadOnlySeString EvaluateMacroString(ReadOnlySpan<byte> macroString, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();

        public ReadOnlySeString EvaluateFromAddon(uint rowId, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();

        public ReadOnlySeString EvaluateFromLobby(uint rowId, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();

        public ReadOnlySeString EvaluateFromLogMessage(uint rowId, Span<SeStringParameter> localParameters = default, ClientLanguage? language = null)
            => throw new NotImplementedException();

        public string EvaluateActStr(ActionKind actionKind, uint actionId, ClientLanguage? language = null)
            => throw new NotImplementedException();

        public string EvaluateObjStr(ObjectKind objectKind, uint objectId, ClientLanguage? language = null)
            => throw new NotImplementedException();
    }

    [Fact]
    public void TranslationStore_ResolvesErrorAndLobbyTitleScreenPromptsWithoutAddonCollision()
    {
        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "2026.11.25",
            Sheets = new()
            {
                ["Addon"] = new()
                {
                    ["25"] = new() { ["Text"] = ["Addon取消"] },
                },
                ["Error"] = new()
                {
                    ["13206"] = new()
                    {
                        ["Unknown0"] = ["當前伺服器忙碌中，需要排隊進行登錄，請耐心等待。\n（當前排隊人數：<Format(IntegerParameter(1),FF022C)/>人）"],
                    },
                },
                ["Lobby"] = new()
                {
                    ["25"] = new() { ["Text"] = ["要以<Highlight>StringParameter(1)</Highlight>登入嗎？"] },
                    ["1800"] = new() { ["Text"] = ["確定要取消登入嗎？"] },
                    ["9999"] = new() { ["Text"] = ["Lobby覆蓋測試"] },
                },
            },
            AddonTemplates = new()
            {
                ["25"] = "Addon取消",
                ["Error:13206"] = "當前伺服器忙碌中，需要排隊進行登錄，請耐心等待。<br>（當前排隊人數：<kilo(lnum1,\\,)>人）",
                ["Lobby:25"] = "要以<string(lstr1)>登入嗎？",
            },
        };

        ISheetDescriptor[] descriptors =
        [
            new FakeParameterizedSheetDescriptor("Addon", "Text", false,
                new Dictionary<uint, string[]> { [25] = ["Cancel"] },
                new()),
            new FakeParameterizedSheetDescriptor("Error", "Unknown0", false,
                new Dictionary<uint, string[]> { [13206] = ["The server is currently congested.\nPlayers in queue: 0."] },
                new() { [13206] = new AddonParameterTemplate($"The server is currently congested. Players in queue: {Wildcard}.", [1]) }),
            new FakeParameterizedSheetDescriptor("Lobby", "Text", false,
                new Dictionary<uint, string[]>
                {
                    [25] = ["Log in with ?"],
                    [1800] = ["Are you certain you wish to leave the queue?"],
                    [9999] = ["Cancel"],
                },
                new() { [25] = new AddonParameterTemplate($"Log in with {Wildcard}?", [1]) }),
        ];

        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            descriptors,
            ChineseVariant.Traditional,
            new FakePluginLog());
        Assert.NotNull(store);

        Assert.True(SelectionPromptText.TryTranslate(
            store!, "The server is currently congested.\nPlayers in queue: 11.", out var queue11));
        Assert.Equal("當前伺服器忙碌中，需要排隊進行登錄，請耐心等待。\n（當前排隊人數：11人）", queue11);

        Assert.True(SelectionPromptText.TryTranslate(
            store!, "The server is currently congested.\nPlayers in queue: 1,234.", out var queue1234));
        Assert.Equal("當前伺服器忙碌中，需要排隊進行登錄，請耐心等待。\n（當前排隊人數：1,234人）", queue1234);

        Assert.True(SelectionPromptText.TryTranslate(
            store!, "Log in with Nedyar Sol?", out var loginPrompt));
        Assert.Equal("要以Nedyar Sol登入嗎？", loginPrompt);

        Assert.True(SelectionPromptText.TryTranslate(
            store!, "Are you certain you wish to leave the queue?", out var leaveQueue));
        Assert.Equal("確定要取消登入嗎？", leaveQueue);

        // Addon keeps priority over Lobby on shared short labels.
        Assert.True(SelectionPromptText.TryTranslate(store!, "Cancel", out var cancel));
        Assert.Equal("Addon取消", cancel);
    }

    private sealed class FakeParameterizedSheetDescriptor(
        string name,
        string fieldName,
        bool isNameSheet,
        Dictionary<uint, string[]> rows,
        Dictionary<uint, AddonParameterTemplate> templates)
        : ISheetDescriptor, IParameterizedTemplateDescriptor
    {
        public string Name { get; } = name;
        public string FieldName { get; } = fieldName;
        public bool IsNameSheet { get; } = isNameSheet;

        public bool TryExtract(uint rowId, out IReadOnlyList<IReadOnlyList<string>> texts)
        {
            if (rows.TryGetValue(rowId, out var slots) && slots.Length > 0)
            {
                texts = slots.Select(static s => (IReadOnlyList<string>)[s]).ToArray();
                return true;
            }

            texts = [];
            return false;
        }

        public bool TryBuildTemplate(uint rowId, out AddonParameterTemplate template)
            => templates.TryGetValue(rowId, out template!);
    }

    private static TranslationStore BuildStore(
        Dictionary<string, Dictionary<string, Dictionary<string, string[]>>> sheets,
        IReadOnlyList<ISheetDescriptor> descriptors)
    {
        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "7.4",
            Sheets = sheets,
        };

        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            descriptors,
            ChineseVariant.Traditional,
            new FakePluginLog());

        Assert.NotNull(store);
        return store!;
    }
}
