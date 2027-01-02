using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Game.Gui;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Handlers;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class ActionStatusAndPlaceNameTests
{
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] MacroBytes(string macro) => NativeTestData.MacroBytes(macro);

    private static NativeSurfaceLookup CreateSampleLookup(
        ChineseVariant variant = ChineseVariant.Traditional,
        ChineseConversion conversion = ChineseConversion.None)
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [4] = [Utf8("衝刺")],
                [75] = [Utf8("精準刺")],
                [149] = [Utf8("猛擊")],
                [200] = [Utf8("英文回退技能")],
            },
            ["ActionTransient"] = new()
            {
                [4] = [Utf8("移動速度提高")],
                [75] = [MacroBytes("威力：<if([gnum68==22],<if([gnum72>=76],230,170)>,170)>")],
                [149] = [Utf8("對目標發動物理攻擊")],
                [200] = [MacroBytes("<if([gnum4==1],A,)>conditional")],
            },
            ["Trait"] = new()
            {
                [5] = [Utf8("魔法與修養")],
            },
            ["MainCommand"] = new()
            {
                [1] = [Utf8("角色"), Utf8("查看目前角色的裝備與屬性")],
            },
            ["Status"] = new()
            {
                [42] = [Utf8("再生"), Utf8("持續恢復體力")],
                [99] = [Utf8("_rsv_99_-1_7_0_0_S"), Utf8("_rsv_desc")],
            },
            ["PlaceName"] = new()
            {
                [27] = [Utf8("利姆薩·羅敏薩上層甲板")],
                [28] = [Utf8("利姆薩·羅敏薩下層甲板")],
            },
            ["Aetheryte"] = new()
            {
                [8] = [Utf8("利姆薩·羅敏薩乙太之光廣場")],
            },
        };

        var fallbackRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [300] = [Utf8("简化字技能")],
            },
            ["Status"] = new()
            {
                [101] = [Utf8("防护"), Utf8("减轻受到的伤害")],
            },
        };

        return NativeSurfaceLookup.Build(
            variant,
            conversion,
            [(4, "Sprint"), (75, "True Thrust"), (149, "Heavy Swing"), (200, "Conditional Action"), (300, "Fallback Action")],
            [(5, "Maim and Mend")],
            [(1, "Character")],
            [(42, "Regen"), (99, "_rsv_99"), (101, "Protect")],
            [(27, "PlaceName", "Limsa Lominsa Upper Decks"), (28, "PlaceName", "Limsa Lominsa Lower Decks"), (8, "Aetheryte", "Limsa Lominsa Aetheryte Plaza")],
            [(4, 4, "Sprint")],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: primaryRaw,
                FallbackRawSheets: fallbackRaw));
    }

    [Fact]
    public void TryResolveHoveredAction_ResolvesActionTraitAndMainCommand_AndSkipsIfDescriptions()
    {
        var lookup = CreateSampleLookup();

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Action, 149, 149, "Heavy Swing", true, out var heavy));
        Assert.Equal("猛擊 (Heavy Swing)", heavy.FormattedName);
        Assert.NotNull(heavy.EncodedDescriptionUtf8);
        Assert.Equal(0, heavy.EncodedDescriptionUtf8[^1]);

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Action, 200, 200, "Conditional Action", false, out var conditional));
        Assert.Equal("英文回退技能", conditional.FormattedName);
        Assert.Null(conditional.EncodedDescriptionUtf8);

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Trait, 5, 0, "Maim and Mend", true, out var trait));
        Assert.Equal("魔法與修養 (Maim and Mend)", trait.FormattedName);

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.MainCommand, 1, 0, "Character", false, out var cmd));
        Assert.Equal("角色", cmd.FormattedName);
        Assert.NotNull(cmd.EncodedDescriptionUtf8);
    }

    [Fact]
    public void TryResolveHoveredAction_AndStatus_UseFallbackVariantAndSkipReservedRows()
    {
        var lookup = CreateSampleLookup();

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Action, 300, 0, "Fallback Action", false, out var fb));
        Assert.Equal("簡化字技能", fb.FormattedName);

        Assert.True(lookup.TryResolveStatusTooltip("Regen\nRestores HP over time.", true, out var regen));
        Assert.Equal("再生 (Regen)\n持續恢復體力", regen);

        Assert.True(lookup.TryResolveStatusTooltip("Protect\nReduces damage taken.", false, out var protect));
        Assert.Equal("防護\n減輕受到的傷害", protect);

        Assert.False(lookup.TryResolveStatusTooltip("_rsv_99\nUnknown", true, out _));
    }

    [Fact]
    public void TryResolvePlaceName_MatchesCaseInsensitivelyAndSkipsCoordinates()
    {
        var lookup = CreateSampleLookup();

        Assert.True(lookup.TryResolvePlaceName("limsa lominsa upper decks", true, out var decks));
        Assert.Equal("利姆薩·羅敏薩上層甲板 (limsa lominsa upper decks)", decks);

        Assert.True(lookup.TryResolvePlaceName("Limsa Lominsa Aetheryte Plaza", false, out var plaza));
        Assert.Equal("利姆薩·羅敏薩乙太之光廣場", plaza);

        Assert.False(lookup.TryResolvePlaceName("X: 11.4  Y: 12.8", true, out _));
        Assert.False(lookup.TryResolvePlaceName("", true, out _));
    }

    [Fact]
    public void TryResolveActionName_AndFormatBilingual_RespectShowEnglishFlag()
    {
        var lookup = CreateSampleLookup();

        Assert.True(lookup.TryResolveActionName("Heavy Swing", true, out var withEnglish));
        Assert.Equal("猛擊 (Heavy Swing)", withEnglish);

        Assert.True(lookup.TryResolveActionName("Maim and Mend", false, out var chineseOnly));
        Assert.Equal("魔法與修養", chineseOnly);

        Assert.False(lookup.TryResolveActionName("Nonexistent Action", true, out _));
        Assert.Equal("相同", NativeSurfaceLookup.FormatBilingual("相同", "相同", showEnglish: true));
    }

    [Fact]
    public void ActionDescriptionEvaluator_EvaluatesNestedJobAndLevelBranches_AndFailsOpenOnUnknownParam()
    {
        const string template =
            "威力：<If(Equal(PlayerParameter(68),22))><If(GreaterThanOrEqualTo(PlayerParameter(72),76))>230<Else/>170</If><Else/>170</If>";

        // Dragoon at Lv.96 (unsynced) and synced to Lv.50
        Assert.Equal("威力：230", ActionDescriptionEvaluator.TryEvaluate(template, new PlayerParameterContext(22, 96, 96)));
        Assert.Equal("威力：170", ActionDescriptionEvaluator.TryEvaluate(template, new PlayerParameterContext(22, 96, 50)));

        // Non-dragoon job hits outer <Else/>
        Assert.Equal("威力：170", ActionDescriptionEvaluator.TryEvaluate(template, new PlayerParameterContext(4, 90, 90)));

        // Actual level parameter 69
        Assert.Equal(
            "Level OK",
            ActionDescriptionEvaluator.TryEvaluate(
                "<If(GreaterThanOrEqualTo(PlayerParameter(69),50))>Level OK<Else/>Low</If>",
                new PlayerParameterContext(22, 50, 40)));

        // Unknown parameter fails open to null
        Assert.Null(ActionDescriptionEvaluator.TryEvaluate(
            "<If(GreaterThanOrEqualTo(PlayerParameter(108),3))>A<Else/>B</If>",
            new PlayerParameterContext(22, 90, 90)));
    }

    [Fact]
    public void TryResolveHoveredAction_EvaluatesConditionalDescription_AndResolvesGeneralActionAndSplitStatus()
    {
        var lookup = CreateSampleLookup();

        Assert.True(lookup.TryResolveHoveredAction(
            DetailKind.Action,
            75,
            75,
            "True Thrust",
            showEnglish: false,
            out var trueThrust,
            new PlayerParameterContext(22, 96, 96)));
        Assert.Equal("精準刺", trueThrust.FormattedName);
        Assert.NotNull(trueThrust.EncodedDescriptionUtf8);
        Assert.Contains("230", System.Text.Encoding.UTF8.GetString(trueThrust.EncodedDescriptionUtf8));

        Assert.True(lookup.TryResolveHoveredAction(
            DetailKind.GeneralAction,
            4,
            0,
            "Sprint",
            showEnglish: true,
            out var sprint));
        Assert.Equal("衝刺 (Sprint)", sprint.FormattedName);
        Assert.NotNull(sprint.EncodedDescriptionUtf8);

        Assert.True(lookup.TryResolveStatusTooltip("Regen\nRestores HP over time.", translateName: true, translateDescription: false, showEnglish: false, out var statusNameOnly));
        Assert.Equal("再生\nRestores HP over time.", statusNameOnly);

        Assert.True(lookup.TryResolveStatusTooltip("Regen\nRestores HP over time.", translateName: false, translateDescription: true, showEnglish: false, out var statusDescOnly));
        Assert.Equal("Regen\n持續恢復體力", statusDescOnly);
    }

    [Fact]
    public void TextFitter_TruncatesBilingualAndPlainTextToFitColumnBudget()
    {
        static int MonospaceMeasure(string s) => s.Length * 10;

        // Already fits within budget
        Assert.Equal("沙都", TextFitter.TruncateToFit("沙都", 100, MonospaceMeasure));

        // Bilingual "Chinese (English)": trims English inside parentheses first with ellipsis
        var trimmedBilingual = TextFitter.TruncateToFit(
            "利姆薩·羅敏薩下層甲板 (Limsa Lominsa Lower Decks)",
            220,
            MonospaceMeasure);
        Assert.EndsWith("…)", trimmedBilingual);
        Assert.StartsWith("利姆薩·羅敏薩下層甲板 (", trimmedBilingual);
        Assert.True(MonospaceMeasure(trimmedBilingual) <= 220);

        // When English would have < 3 chars, falls back cleanly to Chinese alone when Chinese fits
        var chineseOnly = TextFitter.TruncateToFit(
            "利姆薩·羅敏薩下層甲板 (Limsa Lominsa Lower Decks)",
            120,
            MonospaceMeasure);
        Assert.Equal("利姆薩·羅敏薩下層甲板", chineseOnly);

        // Plain long string truncates cleanly with ellipsis
        var plainTrimmed = TextFitter.TruncateToFit("Estate Hall (Free Company)", 100, MonospaceMeasure);
        Assert.EndsWith("…", plainTrimmed);
        Assert.True(MonospaceMeasure(plainTrimmed) <= 100);

        // Boundary cases: non-positive maxWidth, empty string, single-char overflow, and bilingual where Chinese itself overflows.
        Assert.Equal("abc", TextFitter.TruncateToFit("abc", 0, MonospaceMeasure));
        Assert.Equal(string.Empty, TextFitter.TruncateToFit(string.Empty, 100, MonospaceMeasure));
        Assert.Equal("A", TextFitter.TruncateToFit("A", 5, MonospaceMeasure));
        var overflowChinese = TextFitter.TruncateToFit("利姆薩·羅敏薩下層甲板 (Limsa)", 60, MonospaceMeasure);
        Assert.EndsWith("…", overflowChinese);
        Assert.True(MonospaceMeasure(overflowChinese) <= 60);
    }

    [Fact]
    public void TryResolvePlaceNameSeString_PreservesTrailingFlyZoneMacroAndPuaGlyphs()
    {
        var lookup = CreateSampleLookup();
        byte[] flyZoneMacro = [0x02, 0x12, 0x02, 0x42, 0x03];
        byte[] prefixColorMacro = [0x02, 0x48, 0x02, 0x01, 0x03];

        // 1. Place name + trailing BitmapFontIcon macro ("Limsa Lominsa Upper Decks <FlyZone>")
        var textBytes = System.Text.Encoding.UTF8.GetBytes("Limsa Lominsa Upper Decks ");
        var withMacro = new byte[textBytes.Length + flyZoneMacro.Length];
        textBytes.CopyTo(withMacro, 0);
        flyZoneMacro.CopyTo(withMacro, textBytes.Length);

        var seenDecor = false;
        Assert.True(lookup.TryResolvePlaceNameSeString(
            withMacro,
            showEnglish: false,
            (plain, hasDecor) =>
            {
                seenDecor = hasDecor;
                return plain;
            },
            out var displayKey,
            out var translatedUtf8));

        Assert.True(seenDecor);
        Assert.Equal("利姆薩·羅敏薩上層甲板", displayKey);
        Assert.Equal(0, translatedUtf8[^1]);
        var expectedBody = System.Text.Encoding.UTF8.GetBytes("利姆薩·羅敏薩上層甲板 ");
        Assert.Equal(expectedBody.Length + flyZoneMacro.Length + 1, translatedUtf8.Length);
        Assert.True(translatedUtf8.AsSpan(0, expectedBody.Length).SequenceEqual(expectedBody));
        Assert.True(translatedUtf8.AsSpan(expectedBody.Length, flyZoneMacro.Length).SequenceEqual(flyZoneMacro));

        // 2. Place name + trailing PUA icon glyph ("Limsa Lominsa Lower Decks \uE03B")
        var withPua = System.Text.Encoding.UTF8.GetBytes("Limsa Lominsa Lower Decks \uE03B");
        var seenPua = false;
        Assert.True(lookup.TryResolvePlaceNameSeString(
            withPua,
            showEnglish: true,
            (plain, hasDecor) =>
            {
                seenPua = hasDecor;
                return plain;
            },
            out _,
            out var translatedPua));
        Assert.True(seenPua);
        var puaText = System.Text.Encoding.UTF8.GetString(translatedPua, 0, translatedPua.Length - 1);
        Assert.Equal("利姆薩·羅敏薩下層甲板 (Limsa Lominsa Lower Decks) \uE03B", puaText);

        // 3. Wrapped in leading color macro + trailing wing macro preserves both verbatim
        var wrapped = new byte[prefixColorMacro.Length + textBytes.Length + flyZoneMacro.Length];
        prefixColorMacro.CopyTo(wrapped, 0);
        textBytes.CopyTo(wrapped, prefixColorMacro.Length);
        flyZoneMacro.CopyTo(wrapped, prefixColorMacro.Length + textBytes.Length);
        Assert.True(lookup.TryResolvePlaceNameSeString(wrapped, showEnglish: false, null, out _, out var translatedWrapped));
        Assert.True(translatedWrapped.AsSpan(0, prefixColorMacro.Length).SequenceEqual(prefixColorMacro));
        Assert.True(translatedWrapped.AsSpan(translatedWrapped.Length - 1 - flyZoneMacro.Length, flyZoneMacro.Length).SequenceEqual(flyZoneMacro));

        // 4. Unmatched text with macro returns false
        var unknown = System.Text.Encoding.UTF8.GetBytes("Unknown Zone ");
        var unknownWithMacro = new byte[unknown.Length + flyZoneMacro.Length];
        unknown.CopyTo(unknownWithMacro, 0);
        flyZoneMacro.CopyTo(unknownWithMacro, unknown.Length);
        Assert.False(lookup.TryResolvePlaceNameSeString(unknownWithMacro, showEnglish: true, null, out _, out _));
    }

    [Fact]
    public void TryResolveHoveredAction_UsesBaseActionIdForGeneralAction_BuddyOrderForBuddyAction_AndRejectsUnknownDetailKind()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [2] = [Utf8("任務指令")],
                [3] = [Utf8("衝刺")],
                [4] = [Utf8("極限技")],
                [900] = [Utf8("吸引")],
            },
            ["ActionTransient"] = new()
            {
                [2] = [Utf8("進行互動。")],
                [3] = [Utf8("提高自身的移動速度")],
            },
            ["MainCommand"] = new()
            {
                [1] = [Utf8("角色"), Utf8("查看目前角色的裝備與屬性")],
                [10] = [Utf8("技能選單"), Utf8("管理技能與共通技能")],
            },
            ["Trait"] = new()
            {
                [5] = [Utf8("魔法與修養")],
            },
            ["GeneralAction"] = new()
            {
                [3] = [Utf8("極限技"), Utf8("發動極限技")],
                [4] = [Utf8("衝刺"), Utf8("大幅提高移動速度")],
            },
            ["BuddyAction"] = new()
            {
                [2] = [Utf8("撤回"), Utf8("讓搭檔返回")],
            },
            ["TraitTransient"] = new()
            {
                [5] = [Utf8("攻擊與恢復魔法的威力提高10%")],
            },
            ["CraftAction"] = new()
            {
                [100001] = [Utf8("製作作業"), Utf8("推進作業進度\n成功率：100%")],
            },
            ["Perform"] = new()
            {
                [1] = [Utf8("047harp"), Utf8("豎琴")],
            },
        };

        var extras = new NativeSurfaceExtraSheets(
            PlayerActionIds: new HashSet<uint>([3]),
            BuddyActions: [(2, "Withdraw")],
            CraftActions: [(100001, "Basic Synthesis")],
            Performs: [(1, "Harp", "047harp")],
            PrimaryRawSheets: rawSheets);

        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [(2, "Interaction"), (3, "Sprint"), (4, "Limit Break"), (900, "Withdraw")],
            [(5, "Maim and Mend")],
            [(1, "Character"), (10, "Actions & Traits")],
            [],
            [],
            [(3, 0, "Limit Break"), (4, 3, "Sprint")],
            null,
            extras);

        // GeneralAction Sprint passes ActionId=3, BaseActionId=4: BaseActionId=4 must win over GeneralAction[3] (Limit Break)
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.GeneralAction, actionId: 3, baseActionId: 4, "Sprint", showEnglish: true, out var sprint));
        Assert.Equal("衝刺 (Sprint)", sprint.FormattedName);
        Assert.Contains("大幅提高移動速度", System.Text.Encoding.UTF8.GetString(sprint.EncodedDescriptionUtf8!));

        // BuddyOrder Withdraw (id=2) must resolve BuddyAction[2], not Action[2] (Interaction)
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.BuddyOrder, actionId: 2, baseActionId: 0, "Withdraw", showEnglish: true, out var withdraw));
        Assert.Equal("撤回 (Withdraw)", withdraw.FormattedName);
        Assert.Contains("讓搭檔返回", System.Text.Encoding.UTF8.GetString(withdraw.EncodedDescriptionUtf8!));

        // BuddyAction text priority beats monster Action[900] ("Withdraw" -> "吸引")
        Assert.True(lookup.TryResolveActionName("Withdraw", showEnglish: true, out var actionListWithdraw));
        Assert.Equal("撤回 (Withdraw)", actionListWithdraw);

        // MainCommand names never appear in ActionNameByText
        Assert.False(lookup.TryResolveActionName("Actions & Traits", showEnglish: true, out _));
        Assert.False(lookup.TryResolveActionName("Character", showEnglish: true, out _));

        // Unknown DetailKind returns false cleanly instead of falling back to ActionById
        Assert.False(lookup.TryResolveHoveredAction(DetailKind.Mount, actionId: 2, baseActionId: 2, "Company Chocobo", showEnglish: true, out _));

        // Raw EXD sheets resolve CraftAction, TraitTransient, and Perform (skipping internal name "047harp")
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.CraftingAction, actionId: 100001, baseActionId: 0, "Basic Synthesis", showEnglish: false, out var craft));
        Assert.Equal("製作作業", craft.FormattedName);
        Assert.Contains("推進作業進度", System.Text.Encoding.UTF8.GetString(craft.EncodedDescriptionUtf8!));

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Trait, actionId: 5, baseActionId: 0, "Maim and Mend", showEnglish: false, out var trait));
        Assert.Equal("魔法與修養", trait.FormattedName);
        Assert.Contains("攻擊與恢復魔法的威力提高10%", System.Text.Encoding.UTF8.GetString(trait.EncodedDescriptionUtf8!));

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Perform, actionId: 1, baseActionId: 0, "Harp", showEnglish: true, out var perform));
        Assert.Equal("豎琴 (Harp)", perform.FormattedName);
    }

    [Fact]
    public void SeStringCompact_AndLuminaIfEvaluator_HandleMacrosAndCollapseNewLines()
    {
        // Color macro (0x48 = UIForeground) + NewLine macro (0x10) + text
        byte[] colorMacro = [0x02, 0x48, 0x02, 0x01, 0x03];
        byte[] newLineMacro = [0x02, 0x10, 0x01, 0x03];
        byte[] ifMacro = [0x02, 0x08, 0x02, 0x01, 0x03];
        var part1 = System.Text.Encoding.UTF8.GetBytes("Line1");
        var part2 = System.Text.Encoding.UTF8.GetBytes("Line2\nLine3");

        var raw = new byte[colorMacro.Length + part1.Length + newLineMacro.Length + part2.Length + 1];
        var cursor = 0;
        colorMacro.CopyTo(raw, cursor); cursor += colorMacro.Length;
        part1.CopyTo(raw, cursor); cursor += part1.Length;
        newLineMacro.CopyTo(raw, cursor); cursor += newLineMacro.Length;
        part2.CopyTo(raw, cursor); cursor += part2.Length;
        raw[cursor] = 0;

        Assert.False(SeStringCompact.HasDynamicMacro(raw));
        Assert.False(SeStringCompact.HasIfMacro(raw));

        var collapsed = SeStringCompact.CollapseNewLines(raw);
        Assert.Equal(0, collapsed[^1]);
        // Color macro stays intact at start
        Assert.True(collapsed.AsSpan(0, colorMacro.Length).SequenceEqual(colorMacro));
        var collapsedText = new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(collapsed.AsSpan(0, collapsed.Length - 1)).ExtractText();
        Assert.Equal("Line1　Line2　Line3", collapsedText);

        // Dynamic macro detection
        var withIf = new byte[ifMacro.Length + part1.Length + 1];
        ifMacro.CopyTo(withIf, 0);
        part1.CopyTo(withIf, ifMacro.Length);
        Assert.True(SeStringCompact.HasIfMacro(withIf));
        Assert.True(SeStringCompact.HasDynamicMacro(withIf));

        // Lumina <if([gnum...])> evaluator
        const string luminaTemplate = "效率：<if([gnum68==8],<if([gnum69>=31],120,100)>,100)>";
        Assert.Equal("效率：120", ActionDescriptionEvaluator.TryEvaluateLumina(luminaTemplate, new PlayerParameterContext(8, 40, 40)));
        Assert.Equal("效率：100", ActionDescriptionEvaluator.TryEvaluateLumina(luminaTemplate, new PlayerParameterContext(8, 20, 20)));
        Assert.Equal("效率：100", ActionDescriptionEvaluator.TryEvaluateLumina(luminaTemplate, new PlayerParameterContext(22, 90, 90)));
        Assert.Null(ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum99==1],A,B)>", new PlayerParameterContext(8, 40, 40)));
    }

    [Fact]
    public void TryResolveStatusTooltip_HandlesMixedModeChineseAndBilingualTitlesSafely()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Status"] = new()
            {
                [42] = [Utf8("再生"), Utf8("持續恢復體力")],
                [102] = [Utf8("傷害提高"), Utf8("傷害輸出提高")],
                [103] = [Utf8("傷害提高 (強)"), Utf8("傷害輸出大幅提高")],
            },
        };

        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [(42, "Regen"), (102, "Damage Up (I)"), (103, "Damage Up (II)")],
            [],
            [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        // 1. Mixed mode (StatusNames = NativePage Chinese-only, StatusDescriptions = InGameText).
        Assert.True(lookup.TryResolveStatusTooltip(
            "再生\nRestores HP over time.",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out var chineseTitleResult));
        Assert.Equal("再生\n持續恢復體力", chineseTitleResult);

        // 2. Mixed mode (StatusNames = NativePage bilingual, StatusDescriptions = InGameText).
        Assert.True(lookup.TryResolveStatusTooltip(
            "再生 (Regen)\nRestores HP over time.",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out var bilingualTitleResult));
        Assert.Equal("再生 (Regen)\n持續恢復體力", bilingualTitleResult);

        // 3. Bilingual status whose English name contains inner parentheses.
        Assert.True(lookup.TryResolveStatusTooltip(
            "傷害提高 (Damage Up (I))\nIncreases damage dealt.",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out var innerParenResult));
        Assert.Equal("傷害提高 (Damage Up (I))\n傷害輸出提高", innerParenResult);

        // 4. Bilingual status whose Chinese name also contains parentheses.
        Assert.True(lookup.TryResolveStatusTooltip(
            "傷害提高 (強) (Damage Up (II))\nGreatly increases damage dealt.",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out var chineseInnerParenResult));
        Assert.Equal("傷害提高 (強) (Damage Up (II))\n傷害輸出大幅提高", chineseInnerParenResult);

        // 5. Already-translated mixed-mode tooltips return false (no redundant swap).
        Assert.False(lookup.TryResolveStatusTooltip(
            "再生 (Regen)\n持續恢復體力",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out _));
        Assert.False(lookup.TryResolveStatusTooltip(
            "再生\n持續恢復體力",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out _));

        // 6. translateName: true, showEnglish: true on already-bilingual title must not double-wrap.
        Assert.True(lookup.TryResolveStatusTooltip(
            "再生 (Regen)\nRestores HP over time.",
            translateName: true,
            translateDescription: true,
            showEnglish: true,
            out var noDoubleWrap));
        Assert.Equal("再生 (Regen)\n持續恢復體力", noDoubleWrap);

        // 7. translateName: true, showEnglish: true on Chinese-only title must not produce "再生 (再生)".
        Assert.True(lookup.TryResolveStatusTooltip(
            "再生\nRestores HP over time.",
            translateName: true,
            translateDescription: true,
            showEnglish: true,
            out var chineseOnlyNoDouble));
        Assert.Equal("再生\n持續恢復體力", chineseOnlyNoDouble);

        // 8. Unrelated tooltip whose trailing parenthetical happens to match a known status name returns false.
        Assert.False(lookup.TryResolveStatusTooltip(
            "Random Tooltip (Regen)\nHint",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out _));
        Assert.False(lookup.TryResolveStatusTooltip(
            "Random Tooltip (Regen)\nHint",
            translateName: true,
            translateDescription: true,
            showEnglish: true,
            out _));
    }

    [Fact]
    public void TryResolveStatusTooltip_DirectConstructorFallbackResolvesChineseAndBilingualTitles()
    {
        var statusByName = new Dictionary<string, StatusLookupEntry>(StringComparer.OrdinalIgnoreCase)
        {
            ["Regen Empty"] = new("再生", string.Empty),
            ["Regen"] = new("再生", "持續恢復體力"),
            ["Damage Up (I)"] = new("傷害提高", "傷害輸出提高"),
        };

        var emptyUint = new Dictionary<uint, string>();
        var emptyText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var directLookup = new NativeSurfaceLookup(
            actionById: emptyUint,
            actionDescById: emptyUint,
            traitById: emptyUint,
            mainCommandById: emptyUint,
            mainCommandDescById: emptyUint,
            actionNameByText: emptyText,
            statusByName: statusByName,
            placeNameByText: emptyText);

        // Chinese-only title resolves via _statusByChineseName and prefers the non-empty description.
        Assert.True(directLookup.TryResolveStatusTooltip(
            "再生\nRestores HP over time.",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out var chineseResult));
        Assert.Equal("再生\n持續恢復體力", chineseResult);

        // Bilingual title with inner parentheses resolves cleanly.
        Assert.True(directLookup.TryResolveStatusTooltip(
            "傷害提高 (Damage Up (I))\nIncreases damage dealt.",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out var bilingualResult));
        Assert.Equal("傷害提高 (Damage Up (I))\n傷害輸出提高", bilingualResult);

        // Unrelated parenthetical still rejected on direct constructor path.
        Assert.False(directLookup.TryResolveStatusTooltip(
            "Random Tooltip (Regen)\nHint",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out _));
    }

    [Fact]
    public void TryResolveStatusTooltip_IgnoresSingleLineHoverLabels()
    {
        var emptyUint = new Dictionary<uint, string>();
        var emptyText = new Dictionary<string, string>(StringComparer.Ordinal);
        var statusByName = new Dictionary<string, StatusLookupEntry>(StringComparer.OrdinalIgnoreCase)
        {
            ["Return"] = new("回返", "與以太軌跡產生了纏繞……"),
            ["Sprint"] = new("衝刺", "移動速度提高。"),
            ["Regen"] = new("再生", "持續恢復體力"),
        };

        var lookup = new NativeSurfaceLookup(
            emptyUint, emptyUint, emptyUint, emptyUint, emptyUint,
            emptyText, statusByName, emptyText);

        foreach (var label in new[] { "Return", "Sprint", "Regen", "Return\n   ", "\nRegen" })
        {
            Assert.False(lookup.TryResolveStatusTooltip(label, showEnglish: true, out _));
            Assert.False(lookup.TryResolveStatusTooltip(label, showEnglish: false, out _));
        }

        Assert.True(lookup.TryResolveStatusTooltip(
            "Return\nAetherially entwined with the temporal manifold.",
            showEnglish: true,
            out var statusTooltip));
        Assert.Equal("回返 (Return)\n與以太軌跡產生了纏繞……", statusTooltip);

        // Both translate flags off returns false cleanly.
        Assert.False(lookup.TryResolveStatusTooltip(
            "Return\nAetherially entwined with the temporal manifold.",
            translateName: false,
            translateDescription: false,
            showEnglish: true,
            out _));

        // Status with empty CleanDescription keeps the original English description line.
        var emptyDescLookup = new NativeSurfaceLookup(
            emptyUint, emptyUint, emptyUint, emptyUint, emptyUint,
            emptyText,
            new Dictionary<string, StatusLookupEntry>(StringComparer.OrdinalIgnoreCase)
            {
                ["Regen"] = new("再生", string.Empty),
            },
            emptyText);
        Assert.True(emptyDescLookup.TryResolveStatusTooltip(
            "Regen\nRestores HP over time.",
            translateName: true,
            translateDescription: true,
            showEnglish: false,
            out var emptyDescResult));
        Assert.Equal("再生\nRestores HP over time.", emptyDescResult);
    }

    [Fact]
    public void ActionDescriptionEvaluator_SupportsAllComparisonOpsSequentialBlocksAndFailsOpenWhenMalformed()
    {
        var ctx = new PlayerParameterContext(ClassJobId: 22, ActualLevel: 80, EffectiveLevel: 70);

        Assert.Equal("yes", ActionDescriptionEvaluator.TryEvaluate("<If(NotEqual(PlayerParameter(68),1))>yes<Else/>no</If>", ctx));
        Assert.Equal("yes", ActionDescriptionEvaluator.TryEvaluate("<If(GreaterThan(PlayerParameter(69),79))>yes<Else/>no</If>", ctx));
        Assert.Equal("yes", ActionDescriptionEvaluator.TryEvaluate("<If(LessThanOrEqualTo(PlayerParameter(72),70))>yes<Else/>no</If>", ctx));
        Assert.Equal("yes", ActionDescriptionEvaluator.TryEvaluate("<If(LessThan(PlayerParameter(72),71))>yes<Else/>no</If>", ctx));

        // No <Else/> branch returns trueBranch when matched and empty when unmatched.
        Assert.Equal("bonus", ActionDescriptionEvaluator.TryEvaluate("<If(Equal(PlayerParameter(68),22))>bonus</If>", ctx));
        Assert.Equal(string.Empty, ActionDescriptionEvaluator.TryEvaluate("<If(Equal(PlayerParameter(68),1))>bonus</If>", ctx));

        // Multiple sequential <If> blocks.
        Assert.Equal("A+B", ActionDescriptionEvaluator.TryEvaluate(
            "<If(Equal(PlayerParameter(68),22))>A<Else/>X</If>+<If(GreaterThan(PlayerParameter(69),50))>B<Else/>Y</If>",
            ctx));

        // Malformed / unclosed tags fail open to null.
        Assert.Null(ActionDescriptionEvaluator.TryEvaluate("<If(Equal(PlayerParameter(68),22))>unclosed", ctx));
        Assert.Null(ActionDescriptionEvaluator.TryEvaluate("<If(UnknownOp(PlayerParameter(68),22))>A<Else/>B</If>", ctx));

        // Lumina operators (<=, <, >=, >, ==, !=) + nested angle-bracket color tag inside args + malformed fail-open.
        Assert.Equal("<color(1)>Hi</color>", ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum68!=1],<color(1)>Hi</color>,Lo)>", ctx));
        Assert.Equal("A", ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum69>70],A,B)>", ctx));
        Assert.Equal("A", ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum72>=70],A,B)>", ctx));
        Assert.Equal("B", ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum72>=71],A,B)>", ctx));
        Assert.Equal("A", ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum72<=70],A,B)>", ctx));
        Assert.Equal("B", ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum72<=69],A,B)>", ctx));
        Assert.Equal("A", ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum72<71],A,B)>", ctx));
        Assert.Equal("B", ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum72<70],A,B)>", ctx));
        Assert.Null(ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum68==22],unclosed", ctx));
    }

    [Theory]
    [InlineData("<if([gnum72<=70],A,B)>", 70, "A")]
    [InlineData("<if([gnum72<=70],A,B)>", 71, "B")]
    [InlineData("<if([gnum72<70],A,B)>", 69, "A")]
    [InlineData("<if([gnum72<70],A,B)>", 70, "B")]
    [InlineData("<if([gnum72>=70],A,B)>", 70, "A")]
    [InlineData("<if([gnum72>=70],A,B)>", 69, "B")]
    [InlineData("<if([gnum72>70],A,B)>", 71, "A")]
    [InlineData("<if([gnum72>70],A,B)>", 70, "B")]
    [InlineData("<if([gnum72==70],A,B)>", 70, "A")]
    [InlineData("<if([gnum72==70],A,B)>", 71, "B")]
    [InlineData("<if([gnum72!=70],A,B)>", 71, "A")]
    [InlineData("<if([gnum72!=70],A,B)>", 70, "B")]
    public void ActionDescriptionEvaluator_TryEvaluateLumina_HandlesAllComparisonOperators(
        string template,
        int effectiveLevel,
        string expected)
    {
        var ctx = new PlayerParameterContext(ClassJobId: 22, ActualLevel: 90, EffectiveLevel: effectiveLevel);
        Assert.Equal(expected, ActionDescriptionEvaluator.TryEvaluateLumina(template, ctx));
    }

    [Fact]
    public void ActionDescriptionEvaluator_TryEvaluateLumina_HandlesNestedComparisonsNewLinesAndMalformedBrackets()
    {
        const string nested =
            "威力：<if([gnum68==22],<if([gnum72<=70],100<NewLine/>低等,<if([gnum72<80],150,200)>)>,<if([gnum72>=70],其他高<NewLine/>效,<if([gnum72>50],其他中,其他低)>)>)>";

        Assert.Equal("威力：100<NewLine/>低等", ActionDescriptionEvaluator.TryEvaluateLumina(nested, new PlayerParameterContext(22, 90, 70)));
        Assert.Equal("威力：150", ActionDescriptionEvaluator.TryEvaluateLumina(nested, new PlayerParameterContext(22, 90, 75)));
        Assert.Equal("威力：200", ActionDescriptionEvaluator.TryEvaluateLumina(nested, new PlayerParameterContext(22, 90, 80)));
        Assert.Equal("威力：其他高<NewLine/>效", ActionDescriptionEvaluator.TryEvaluateLumina(nested, new PlayerParameterContext(4, 90, 70)));
        Assert.Equal("威力：其他中", ActionDescriptionEvaluator.TryEvaluateLumina(nested, new PlayerParameterContext(4, 90, 60)));
        Assert.Equal("威力：其他低", ActionDescriptionEvaluator.TryEvaluateLumina(nested, new PlayerParameterContext(4, 90, 50)));

        // Malformed / unclosed brackets and angle tags fail open cleanly to null.
        var ctx = new PlayerParameterContext(22, 90, 70);
        Assert.Null(ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum72<=70,A,B)>", ctx));
        Assert.Null(ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum72<=70]],A,B)>", ctx));
        Assert.Null(ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum72<=70],A,[B)>", ctx));
        Assert.Null(ActionDescriptionEvaluator.TryEvaluateLumina("<if([gnum72<=70],A,<NewLine/)>", ctx));
    }

    [Fact]
    public void SeStringCompact_DetectsOtherDynamicMacrosAndHandlesLeadingConsecutiveAndInvalidNewLines()
    {
        // Sheet macro is dynamic (even without If).
        var sheetMacro = MacroBytes("<sheet(Item,1,0)>");
        Assert.True(SeStringCompact.HasDynamicMacro(sheetMacro));
        Assert.False(SeStringCompact.HasIfMacro(sheetMacro));

        // Invalid SeString returns false for macro checks and uses plain UTF-8 fallback in CollapseNewLines.
        byte[] invalidSe = [0x02, 0x10, 0x05, 0x41, (byte)'\n', 0x42];
        Assert.False(SeStringCompact.HasDynamicMacro(invalidSe));
        Assert.False(SeStringCompact.HasIfMacro(invalidSe));
        var invalidCollapsed = SeStringCompact.CollapseNewLines(invalidSe);
        Assert.Equal(0, invalidCollapsed[^1]);
        Assert.Contains("　", Encoding.UTF8.GetString(invalidCollapsed, 0, invalidCollapsed.Length - 1));

        // Empty input returns single NUL byte.
        Assert.Equal(new byte[] { 0 }, SeStringCompact.CollapseNewLines([]));

        // Leading <NewLine/> is dropped and consecutive <NewLine/> collapse into one full-width space.
        byte[] nl = [0x02, 0x10, 0x01, 0x03];
        var seq = nl.Concat(Utf8("A")).Concat(nl).Concat(nl).Concat(Utf8("B")).Append((byte)0).ToArray();
        var collapsed = SeStringCompact.CollapseNewLines(seq);
        var text = new ReadOnlySeStringSpan(collapsed.AsSpan(0, collapsed.Length - 1)).ExtractText();
        Assert.Equal("A　B", text);
    }

    [Fact]
    public void NativeSurfaceLookup_ResolvesExtraDetailKindsAozFallbackTextFallbackAndOpenCcMacros()
    {
        byte[] colorMacro = [0x02, 0x48, 0x02, 0x01, 0x03];
        var cnDescWithMacro = colorMacro.Concat(Utf8("简化技能说明")).ToArray();

        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [10] = [Utf8("青魔法")],
                [20] = [Utf8("召唤技能")],
                [30] = [Utf8("幻影技能")],
            },
            ["AozActionTransient"] = new()
            {
                [1] = [Utf8("Ignored"), Utf8("青魔专属说明")],
            },
            ["PetAction"] = new()
            {
                [5] = [Utf8("宠物指令"), Utf8("宠物说明")],
            },
            ["ExtraCommand"] = new() { [7] = [Utf8("额外指令"), Utf8("额外说明")] },
            ["CompanyAction"] = new() { [8] = [Utf8("部队特效"), Utf8("部队说明")] },
            ["BgcArmyAction"] = new() { [9] = [Utf8("小队指令")] },
            ["BgcArmyActionTransient"] = new() { [9] = [Utf8("小队说明")] },
            ["ActionComboRoute"] = new() { [11] = [Utf8("连击路线")] },
            ["ActionComboRouteTransient"] = new() { [11] = [Utf8("连击说明")] },
            ["PvPSelectTrait"] = new() { [12] = [Utf8("对战特性")] },
            ["PvPSelectTraitTransient"] = new() { [12] = [Utf8("对战说明")] },
            ["MKDTrait"] = new() { [13] = [Utf8("辅助特性"), cnDescWithMacro] },
        };

        var extras = new NativeSurfaceExtraSheets(
            ExtraCommands: [(7, "Extra Cmd")],
            CompanyActions: [(8, "Company Act")],
            BgcArmyActions: [(9, "Squadron Order")],
            ActionComboRoutes: [(11, "Combo Route")],
            PvPSelectTraits: [(12, "PvP Trait")],
            MkdTraits: [(13, "MKD Trait")],
            AozActionToActionId: new Dictionary<uint, uint> { [1] = 10 },
            PrimaryRawSheets: rawSheets);

        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Simplified,
            ChineseConversion.SimplifiedToTraditional,
            [(10, "Blue Spell"), (20, "Pet Linked"), (30, "Phantom Skill")],
            [],
            [],
            [],
            [],
            linkedPetActions: [(5, 20, "Pet Order"), (6, 20, "Linked Only Pet")],
            extras: extras);

        // AozActionTransient supplies description when ActionTransient is absent, converted to TC.
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Action, 10, 0, "Blue Spell", false, out var aoz));
        Assert.Equal("青魔法", aoz.FormattedName);
        Assert.Equal("青魔專屬說明", Encoding.UTF8.GetString(aoz.EncodedDescriptionUtf8!, 0, aoz.EncodedDescriptionUtf8!.Length - 1));

        // PhantomAction resolves via ActionById.
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.PhantomAction, 30, 0, "Phantom Skill", false, out var phantom));
        Assert.Equal("幻影技能", phantom.FormattedName);

        // PetOrder resolves direct PetAction and falls back to linked Action name.
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.PetOrder, 5, 0, "Pet Order", false, out var pet));
        Assert.Equal("寵物指令", pet.FormattedName);
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.PetOrder, 6, 0, "Linked Only Pet", false, out var petLinked));
        Assert.Equal("召喚技能", petLinked.FormattedName);

        // Extra kinds all resolve with output conversion and preserved binary macros.
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.ExtraCommand, 7, 0, "Extra Cmd", false, out var extra));
        Assert.Equal("額外指令", extra.FormattedName);
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.CompanyAction, 8, 0, "Company Act", false, out var company));
        Assert.Equal("部隊特效", company.FormattedName);
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.BgcArmyAction, 9, 0, "Squadron Order", false, out var bgc));
        Assert.Equal("小隊指令", bgc.FormattedName);
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.ActionComboRoute, 11, 0, "Combo Route", false, out var combo));
        Assert.Equal("連擊路線", combo.FormattedName);
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.PvPSelectTrait, 12, 0, "PvP Trait", false, out var pvp));
        Assert.Equal("對戰特性", pvp.FormattedName);

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.MKDTrait, 13, 0, "MKD Trait", false, out var mkd));
        Assert.Equal("輔助特性", mkd.FormattedName);
        Assert.NotNull(mkd.EncodedDescriptionUtf8);
        Assert.True(mkd.EncodedDescriptionUtf8!.AsSpan(0, colorMacro.Length).SequenceEqual(colorMacro));
        Assert.Contains("簡化技能說明", new ReadOnlySeStringSpan(mkd.EncodedDescriptionUtf8.AsSpan(0, mkd.EncodedDescriptionUtf8.Length - 1)).ExtractText());

        // ActionNameByText fallback when ID misses for Action, but NOT for MainCommand.
        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Action, 9999, 0, "Blue Spell", false, out var byText));
        Assert.Equal("青魔法", byText.FormattedName);
        Assert.False(lookup.TryResolveHoveredAction(DetailKind.MainCommand, 9999, 0, "Blue Spell", false, out _));
    }

    [Fact]
    public void TryResolveStatusTooltip_DisambiguatesDuplicatesUpgradesEmptyDescriptionsAndRejectsUnrelatedTooltips()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Status"] = new()
            {
                // Lower-ID row with empty description must be upgraded by row 210 in statusByName.
                [10] = [Utf8("宣告死亡"), []],
                [210] = [Utf8("宣告死亡"), Utf8("倒計時結束時陷入無法戰鬥狀態。")],
                [910] = [Utf8("宣告死亡"), Utf8("倒計時結束時陷入無法戰鬥狀態。體力完全恢復時可解除。")],
                [500] = [Utf8("再生"), Utf8("持續恢復體力。")],
                [600] = [Utf8("雙手強化"), Utf8("雙手武器傷害提高。")],
            },
        };

        // 1. Even without StatusDetails, lower-ID empty description is upgraded by later row.
        var noDetailsLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [],
            [(10, "Doom"), (210, "Doom")],
            [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));
        Assert.Equal("倒計時結束時陷入無法戰鬥狀態。", noDetailsLookup.StatusByName["Doom"].CleanDescription);

        // 2. With StatusDetails, duplicate-name statuses pick the exact matching row by description.
        var detailsLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [],
            [(10, "Doom"), (210, "Doom"), (910, "Doom"), (500, "Regen"), (600, "Two-Handed Focus")],
            [], [],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: rawSheets,
                StatusDetails:
                [
                    (10, "Doom", ""),
                    (210, "Doom", "Certain death when counter reaches zero."),
                    (910, "Doom", "Certain death when counter reaches zero. Can be removed by fully restoring HP."),
                    (500, "Regen", "Restores HP over time."),
                    (600, "Two-Handed Focus", "Increases two-handed weapon damage that accommodates parrying."),
                ]));

        Assert.True(detailsLookup.TryResolveStatusTooltip(
            "Doom\nCertain death when counter reaches zero.",
            showEnglish: false,
            out var doom1));
        Assert.Equal("宣告死亡\n倒計時結束時陷入無法戰鬥狀態。", doom1);

        Assert.True(detailsLookup.TryResolveStatusTooltip(
            "Doom\nCertain death when counter reaches zero. Can be removed by fully restoring HP.",
            showEnglish: false,
            out var doom2));
        Assert.Equal("宣告死亡\n倒計時結束時陷入無法戰鬥狀態。體力完全恢復時可解除。", doom2);

        // Wrapped English description with intra-word dash ("two-\rhanded") matches cleanly.
        Assert.True(detailsLookup.TryResolveStatusTooltip(
            "Two-Handed Focus\rIncreases two-\rhanded weapon damage that accommodates parrying.",
            showEnglish: false,
            out var dashWrapped));
        Assert.Equal("雙手強化\n雙手武器傷害提高。", dashWrapped);

        // Wrapped English description with soft-hyphen ("accom-\rmodates") matches cleanly.
        Assert.True(detailsLookup.TryResolveStatusTooltip(
            "Two-Handed Focus\nIncreases two-handed weapon damage that accom-\rmodates parrying.",
            showEnglish: false,
            out var softHyphenWrapped));
        Assert.Equal("雙手強化\n雙手武器傷害提高。", softHyphenWrapped);

        // Unrelated multi-line tooltip whose first line matches a status name is REJECTED.
        Assert.False(detailsLookup.TryResolveStatusTooltip(
            "Doom\nClick to open party finder.",
            showEnglish: true,
            out _));

        // Mixed mode: StatusNames = InGameText, StatusDescriptions = NativePage (body already Chinese).
        Assert.True(detailsLookup.TryResolveStatusTooltip(
            "Regen\n持續恢復體力。",
            translateName: true,
            translateDescription: false,
            showEnglish: true,
            out var mixedBodyChinese));
        Assert.Equal("再生 (Regen)\n持續恢復體力。", mixedBodyChinese);

        // Mixed mode: StatusNames = NativePage bilingual, StatusDescriptions = InGameText (body English) picks right Doom!
        Assert.True(detailsLookup.TryResolveStatusTooltip(
            "宣告死亡 (Doom)\nCertain death when counter reaches zero. Can be removed by fully restoring HP.",
            translateName: false,
            translateDescription: true,
            showEnglish: false,
            out var mixedBilingualDoom2));
        Assert.Equal("宣告死亡 (Doom)\n倒計時結束時陷入無法戰鬥狀態。體力完全恢復時可解除。", mixedBilingualDoom2);
    }

    [Fact]
    public void ActionDescriptionEvaluator_DispatchesXmlIf_HandlesLuminaEscapes_AndRejectsRemainingDynamicMacros()
    {
        var drg80 = new PlayerParameterContext(ClassJobId: 22, ActualLevel: 80, EffectiveLevel: 80);
        var pld50 = new PlayerParameterContext(ClassJobId: 19, ActualLevel: 50, EffectiveLevel: 50);

        // 1. XML <If(...)>...<Else/>...</If> is reachable end-to-end through NativeSurfaceLookup.
        var emptyUint = new Dictionary<uint, string>();
        var emptyText = new Dictionary<string, string>(StringComparer.Ordinal);
        var xmlLookup = new NativeSurfaceLookup(
            actionById: new Dictionary<uint, string> { [75] = "精準刺" },
            actionDescById: new Dictionary<uint, string>
            {
                [75] = "<If(Equal(PlayerParameter(68),22))>龍騎士強化威力<Else/>一般威力</If>",
            },
            traitById: emptyUint,
            mainCommandById: emptyUint,
            mainCommandDescById: emptyUint,
            actionNameByText: emptyText,
            statusByName: new Dictionary<string, StatusLookupEntry>(StringComparer.OrdinalIgnoreCase),
            placeNameByText: emptyText);

        Assert.True(xmlLookup.TryResolveHoveredAction(DetailKind.Action, 75, 0, "True Thrust", false, out var xmlDrg, drg80));
        Assert.NotNull(xmlDrg.EncodedDescriptionUtf8);
        Assert.Equal("龍騎士強化威力", Encoding.UTF8.GetString(xmlDrg.EncodedDescriptionUtf8!, 0, xmlDrg.EncodedDescriptionUtf8!.Length - 1));

        Assert.True(xmlLookup.TryResolveHoveredAction(DetailKind.Action, 75, 0, "True Thrust", false, out var xmlPld, pld50));
        Assert.NotNull(xmlPld.EncodedDescriptionUtf8);
        Assert.Equal("一般威力", Encoding.UTF8.GetString(xmlPld.EncodedDescriptionUtf8!, 0, xmlPld.EncodedDescriptionUtf8!.Length - 1));

        // 2. Lumina <if([gnum...],...,...)> with escaped comma/parens/backslash inside branches.
        const string escapedLumina = @"<if([gnum69>=70],威力200\, 效果 \(強化\) \\測試,威力100)>";
        Assert.Equal(@"威力200\, 效果 \(強化\) \\測試", ActionDescriptionEvaluator.TryEvaluateLumina(escapedLumina, drg80));
        Assert.Equal("威力100", ActionDescriptionEvaluator.TryEvaluateLumina(escapedLumina, pld50));

        // Round-trip through real Lumina SeString -> ToMacroString -> NativeSurfaceLookup evaluation.
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [100] = [Utf8("測試技")],
                [101] = [Utf8("動態技")],
            },
            ["ActionTransient"] = new()
            {
                [100] = [MacroBytes("對目標發動攻擊。" + escapedLumina)],
                // Selected branch at lv80 contains another dynamic macro (<ifpcgender>), while lv50 branch is static.
                [101] = [MacroBytes("對目標發動攻擊。<if([gnum69>=70],<ifpcgender(男,女)>威力200,純靜態威力100)>")],
            },
        };
        var luminaLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [(100, "Test Skill"), (101, "Dynamic Skill")],
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        Assert.True(luminaLookup.TryResolveHoveredAction(DetailKind.Action, 100, 0, "Test Skill", false, out var escapedRes, drg80));
        Assert.NotNull(escapedRes.EncodedDescriptionUtf8);
        var escapedPlain = new ReadOnlySeStringSpan(escapedRes.EncodedDescriptionUtf8.AsSpan(0, escapedRes.EncodedDescriptionUtf8.Length - 1)).ExtractText();
        Assert.Equal(@"對目標發動攻擊。威力200, 效果 (強化) \測試", escapedPlain);

        // Selected branch with residual <ifpcgender> macro MUST be rejected by TryEncodeLuminaMacro.
        Assert.True(luminaLookup.TryResolveHoveredAction(DetailKind.Action, 101, 0, "Dynamic Skill", false, out var dynamicRejected, drg80));
        Assert.Null(dynamicRejected.EncodedDescriptionUtf8);

        // Unselected branch had <ifpcgender>, but selected lv50 branch is purely static -> succeeds!
        Assert.True(luminaLookup.TryResolveHoveredAction(DetailKind.Action, 101, 0, "Dynamic Skill", false, out var staticBranch, pld50));
        Assert.NotNull(staticBranch.EncodedDescriptionUtf8);
        Assert.Equal("對目標發動攻擊。純靜態威力100", Encoding.UTF8.GetString(staticBranch.EncodedDescriptionUtf8!, 0, staticBranch.EncodedDescriptionUtf8!.Length - 1));

        // Cached evaluation returns the exact same byte[] instance; ChineseName and includeDescription work.
        Assert.True(luminaLookup.TryResolveHoveredAction(DetailKind.Action, 100, 0, "Test Skill", true, out var cachedRes, drg80));
        Assert.Same(escapedRes.EncodedDescriptionUtf8, cachedRes.EncodedDescriptionUtf8);
        Assert.Equal("測試技", cachedRes.ChineseName);
        Assert.Equal("測試技 (Test Skill)", cachedRes.FormattedName);

        Assert.True(luminaLookup.TryResolveHoveredAction(DetailKind.Action, 100, 0, "Test Skill", true, out var nameOnly, drg80, includeDescription: false));
        Assert.Null(nameOnly.EncodedDescriptionUtf8);
        Assert.Equal("測試技", nameOnly.ChineseName);
    }

    [Fact]
    public void ActionDescriptionEvaluator_AndResolveRawDesc_SupportPureSwitchTwoArgIfAndSymmetricOperands()
    {
        var drg90 = new PlayerParameterContext(ClassJobId: 22, ActualLevel: 90, EffectiveLevel: 90);
        var pld50 = new PlayerParameterContext(ClassJobId: 19, ActualLevel: 50, EffectiveLevel: 45);

        // Symmetric XML operands + param-vs-param.
        Assert.Equal("滿級", ActionDescriptionEvaluator.TryEvaluate("<If(LessThanOrEqualTo(90,PlayerParameter(72)))>滿級<Else/>未滿</If>", drg90));
        Assert.Equal("未滿", ActionDescriptionEvaluator.TryEvaluate("<If(LessThanOrEqualTo(90,PlayerParameter(72)))>滿級<Else/>未滿</If>", pld50));
        Assert.Equal("同級", ActionDescriptionEvaluator.TryEvaluate("<If(Equal(PlayerParameter(69),PlayerParameter(72)))>同級<Else/>同步</If>", drg90));
        Assert.Equal("同步", ActionDescriptionEvaluator.TryEvaluate("<If(Equal(PlayerParameter(69),PlayerParameter(72)))>同級<Else/>同步</If>", pld50));

        // Symmetric Lumina operands + 2-arg <if> + 1-based <switch>.
        Assert.Equal("滿級", ActionDescriptionEvaluator.TryEvaluateAuto("<if([90<=gnum72],滿級,未滿)>", drg90));
        Assert.Equal("未滿", ActionDescriptionEvaluator.TryEvaluateAuto("<if([90<=gnum72],滿級,未滿)>", pld50));
        Assert.Equal("同級", ActionDescriptionEvaluator.TryEvaluateAuto("<if([gnum69==gnum72],同級,同步)>", drg90));
        Assert.Equal("同步", ActionDescriptionEvaluator.TryEvaluateAuto("<if([gnum69==gnum72],同級,同步)>", pld50));
        Assert.Equal("附加效果", ActionDescriptionEvaluator.TryEvaluateAuto("<if([gnum72>=80],附加效果)>", drg90));
        Assert.Equal("", ActionDescriptionEvaluator.TryEvaluateAuto("<if([gnum72>=80],附加效果)>", pld50));
        Assert.Equal("第一項", ActionDescriptionEvaluator.TryEvaluateAuto("<switch(1,第一項,第二項)>", drg90));
        Assert.Equal("第二項", ActionDescriptionEvaluator.TryEvaluateAuto("<switch(2,第一項,第二項)>", drg90));
        Assert.Null(ActionDescriptionEvaluator.TryEvaluateAuto("<switch(3,第一項,第二項)>", drg90));

        // Pure top-level <if> and <switch> SeStrings (ExtractText() == "") survive ResolveRawDesc.
        // Also verify Perform prefers slot 1 (Instrument) over slot 0.
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [200] = [Utf8("純條件技")],
                [201] = [Utf8("純切換技")],
            },
            ["ActionTransient"] = new()
            {
                [200] = [MacroBytes("<if([90<=gnum72],威力300,威力200)>")],
                [201] = [MacroBytes("<switch(gnum69,一,二)>")],
            },
            ["Perform"] = new()
            {
                [10] = [Utf8("舊欄位名稱"), Utf8("大提琴")],
                [11] = [Utf8("備援口琴"), Utf8("011harmonica")],
            },
        };

        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [(200, "Pure If"), (201, "Pure Switch")],
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(
                Performs: [(10, "Cello", "010cello"), (11, "Harmonica", "011harmonica")],
                PrimaryRawSheets: rawSheets));

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Action, 200, 0, "Pure If", false, out var pureIfRes, drg90));
        Assert.NotNull(pureIfRes.EncodedDescriptionUtf8);
        Assert.Equal("威力300", Encoding.UTF8.GetString(pureIfRes.EncodedDescriptionUtf8!, 0, pureIfRes.EncodedDescriptionUtf8!.Length - 1));

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Action, 201, 0, "Pure Switch", false, out var pureSwitchRes, new PlayerParameterContext(22, 2, 2)));
        Assert.NotNull(pureSwitchRes.EncodedDescriptionUtf8);
        Assert.Equal("二", Encoding.UTF8.GetString(pureSwitchRes.EncodedDescriptionUtf8!, 0, pureSwitchRes.EncodedDescriptionUtf8!.Length - 1));

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Perform, 10, 0, "Cello", false, out var cello));
        Assert.Equal("大提琴", cello.FormattedName);

        Assert.True(lookup.TryResolveHoveredAction(DetailKind.Perform, 11, 0, "Harmonica", false, out var harmonica));
        Assert.Equal("備援口琴", harmonica.FormattedName);
    }

    [Fact]
    public void TryResolvePlaceNameSeString_OnlySetsHasDecorIconForIconMacrosAndPuaGlyphs()
    {
        var emptyUint = new Dictionary<uint, string>();
        var emptyText = new Dictionary<string, string>(StringComparer.Ordinal);
        var lookup = new NativeSurfaceLookup(
            emptyUint, emptyUint, emptyUint, emptyUint, emptyUint,
            emptyText,
            new Dictionary<string, StatusLookupEntry>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Limsa Lominsa"] = "利姆薩・羅敏薩" });

        // Color-only macro (MacroCode.ColorType = 0x48): hasDecorIcon MUST be false.
        byte[] colorWrapped =
        [
            0x02, 0x48, 0x02, 0x01, 0x03,
            .. Utf8("Limsa Lominsa"),
            0x02, 0x48, 0x01, 0x03,
        ];
        var seenColorDecor = true;
        Assert.True(lookup.TryResolvePlaceNameSeString(
            colorWrapped,
            showEnglish: false,
            (text, hasDecor) =>
            {
                seenColorDecor = hasDecor;
                return text;
            },
            out _,
            out _));
        Assert.False(seenColorDecor);

        // MacroCode.Icon: hasDecorIcon MUST be true.
        byte[] iconWrapped =
        [
            0x02, (byte)MacroCode.Icon, 0x02, 0x39, 0x03,
            .. Utf8("Limsa Lominsa"),
        ];
        var seenIconDecor = false;
        Assert.True(lookup.TryResolvePlaceNameSeString(
            iconWrapped,
            showEnglish: false,
            (text, hasDecor) =>
            {
                seenIconDecor = hasDecor;
                return text;
            },
            out _,
            out _));
        Assert.True(seenIconDecor);

        // MacroCode.Icon2: hasDecorIcon MUST be true.
        byte[] icon2Wrapped =
        [
            0x02, (byte)MacroCode.Icon2, 0x02, 0x39, 0x03,
            .. Utf8("Limsa Lominsa"),
        ];
        var seenIcon2Decor = false;
        Assert.True(lookup.TryResolvePlaceNameSeString(
            icon2Wrapped,
            showEnglish: false,
            (text, hasDecor) =>
            {
                seenIcon2Decor = hasDecor;
                return text;
            },
            out _,
            out _));
        Assert.True(seenIcon2Decor);

        // PUA glyph prefix (\uE03D): hasDecorIcon MUST be true.
        var seenPuaDecor = false;
        Assert.True(lookup.TryResolvePlaceNameSeString(
            Utf8("\uE03D Limsa Lominsa"),
            showEnglish: false,
            (text, hasDecor) =>
            {
                seenPuaDecor = hasDecor;
                return text;
            },
            out _,
            out _));
        Assert.True(seenPuaDecor);
    }
}

public sealed unsafe class ActionStatusHandlerCoreTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();

    public void Dispose()
    {
        _atk.Dispose();
    }

    [Fact]
    public void TranslateStatusTooltipCore_DecodesSeStringNewLineAndReencodesBinaryNewLine()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Status"] = new()
            {
                [42] = [Encoding.UTF8.GetBytes("再生"), Encoding.UTF8.GetBytes("持續恢復體力。")],
            },
        };
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [],
            [(42, "Regen")],
            [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        // Status tooltip text encoded with binary SeString NewLine (02 10 01 03) instead of ASCII '\n'.
        byte[] statusBytes =
        [
            .. Encoding.UTF8.GetBytes("Regen"),
            0x02, 0x10, 0x01, 0x03,
            .. Encoding.UTF8.GetBytes("Restores HP over time."),
            0x00,
        ];
        var node = AllocTextNode(statusBytes, width: 220, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        node->AtkResNode.ParentNode = root;
        node->AtkResNode.NodeFlags = NodeFlags.Visible;
        root->ChildNode = (AtkResNode*)node;

        var swapper = CreateSwapper();
        var count = ActionStatusHandler.TranslateStatusTooltipCore(
            swapper, addon, lookup, translateNames: true, translateDescriptions: true, showEnglish: false);

        Assert.Equal(1, count);
        var written = node->NodeText.AsSpan();
        Assert.True(SeStringNodeText.HasSeStringMacros(written));
        Assert.Equal("再生\n持續恢復體力。", SeStringNodeText.DecodeSeStringPlainText(written));
    }

    [Fact]
    public void TranslateActionMenuCore_DiscoversPrevSiblingAndListRowsWithoutEllipsisAndPrunesStale()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [149] = [Encoding.UTF8.GetBytes("猛擊")],
                [75] = [Encoding.UTF8.GetBytes("精準刺")],
            },
        };
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [(149, "Heavy Swing"), (75, "True Thrust")],
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        // Use a plain AtkUnitBase (zero high-offset AddonActionMenu fields!).
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        var rowPrev = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Heavy Swing"), width: 140, height: 20, flags: TextFlags.AutoAdjustNodeSize);
        rowPrev->AtkResNode.ParentNode = root;
        rowPrev->AtkResNode.NodeFlags = NodeFlags.Visible;
        var rowHead = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Unmatched Label"), width: 140, height: 20);
        rowHead->AtkResNode.ParentNode = root;
        rowHead->AtkResNode.NodeFlags = NodeFlags.Visible;
        rowHead->AtkResNode.PrevSiblingNode = (AtkResNode*)rowPrev;
        root->ChildNode = (AtkResNode*)rowHead;

        // Also add a ComponentType.List in UldManager.NodeList + an unallocated list (must not crash!).
        var listComp = Alloc<AtkComponentList>();
        var listInfo = Alloc<AtkUldComponentInfo>();
        listInfo->ComponentType = ComponentType.List;
        listComp->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)listInfo;
        listComp->AtkComponentBase.UldManager.ObjectCount = 1;
        var listRowText = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("True Thrust"), width: 140, height: 20, flags: TextFlags.AutoAdjustNodeSize);
        listRowText->AtkResNode.NodeFlags = NodeFlags.Visible;
        var renderer = Alloc<AtkComponentListItemRenderer>();
        renderer->ButtonTextNode = listRowText;
        var items = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed((nuint)sizeof(AtkComponentList.ListItem));
        _atk.Track((nint)items);
        items[0].AtkComponentListItemRenderer = renderer;
        listComp->ItemRendererList = items;
        listComp->ListLength = 1;
        listComp->AllocatedItemRendererListLength = 1;
        var listNode = Alloc<AtkComponentNode>();
        listNode->AtkResNode.Type = (NodeType)1001;
        listNode->Component = &listComp->AtkComponentBase;

        var unallocComp = Alloc<AtkComponentList>();
        var unallocInfo = Alloc<AtkUldComponentInfo>();
        unallocInfo->ComponentType = ComponentType.List;
        unallocComp->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)unallocInfo;
        unallocComp->AtkComponentBase.UldManager.ObjectCount = 1;
        unallocComp->ListLength = 8;
        unallocComp->AllocatedItemRendererListLength = 0;
        unallocComp->ItemRendererList = (AtkComponentList.ListItem*)0x1234;
        var unallocNode = Alloc<AtkComponentNode>();
        unallocNode->AtkResNode.Type = (NodeType)1002;
        unallocNode->Component = &unallocComp->AtkComponentBase;

        var nodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(2 * sizeof(AtkResNode*)));
        _atk.Track((nint)nodeList);
        nodeList[0] = (AtkResNode*)listNode;
        nodeList[1] = (AtkResNode*)unallocNode;
        addon->UldManager.NodeList = nodeList;
        addon->UldManager.NodeListCount = 2;

        var swapper = CreateSwapper();
        var count = ActionStatusHandler.TranslateActionMenuCore(swapper, addon, lookup, showEnglish: false);
        Assert.Equal(3, count);
        Assert.Equal("猛擊", SeStringNodeText.ReadNodePlainText(rowPrev));
        Assert.Equal("精準刺", SeStringNodeText.ReadNodePlainText(listRowText));
        // Persistent ActionMenu rows must NOT receive TextFlags.Ellipsis or OverflowHidden.
        Assert.Equal(TextFlags.AutoAdjustNodeSize, rowPrev->TextFlags);
        Assert.Equal(TextFlags.AutoAdjustNodeSize, listRowText->TextFlags);

        // Removing rowPrev from the live tree and re-scanning must prune it from swapper.
        rowHead->AtkResNode.PrevSiblingNode = null;
        ActionStatusHandler.TranslateActionMenuCore(swapper, addon, lookup, showEnglish: false);
        Assert.False(swapper.HasIntactSwap("ActionMenu", rowPrev));
        Assert.True(swapper.HasIntactSwap("ActionMenu", listRowText));
    }

    [Fact]
    public void TranslateActionDetailCore_RejectsStaleHoveredWhenNode5Mismatches_AndAllowsMixedNativePageMode()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [149] = [Encoding.UTF8.GetBytes("猛擊")],
                [200] = [Encoding.UTF8.GetBytes("連擊-斬")],
            },
            ["ActionTransient"] = new()
            {
                [149] = [Encoding.UTF8.GetBytes("對目標發動物理攻擊。")],
                [200] = [Encoding.UTF8.GetBytes("對目標發動連續斬擊。")],
            },
        };
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [(149, "Heavy Swing"), (200, "Combo-Slash")],
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        var addon = Alloc<AtkUnitBase>();
        addon->Scale = 1f;
        var root = Alloc<AtkResNode>();
        root->NodeId = 1;
        root->Height = 200;
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        var descGroup = Alloc<AtkResNode>();
        descGroup->NodeId = 17;
        descGroup->Y = 100f;
        descGroup->Height = 60;
        descGroup->ParentNode = root;
        descGroup->NodeFlags = NodeFlags.Visible;

        var titleNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Fire"), width: 300, height: 30);
        titleNode->AtkResNode.NodeId = DrawNodeWrapPolicy.ActionDetailTitleNodeId;
        titleNode->AtkResNode.ParentNode = root;
        titleNode->AtkResNode.NodeFlags = NodeFlags.Visible;

        var descNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Deals fire damage."), width: 300, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        descNode->AtkResNode.NodeId = DrawNodeWrapPolicy.ActionDetailDescriptionNodeId;
        descNode->AtkResNode.ParentNode = descGroup;
        descNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        descGroup->ChildNode = (AtkResNode*)descNode;

        var nodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(3 * sizeof(AtkResNode*)));
        _atk.Track((nint)nodeList);
        nodeList[0] = (AtkResNode*)titleNode;
        nodeList[1] = descGroup;
        nodeList[2] = (AtkResNode*)descNode;
        addon->UldManager.NodeList = nodeList;
        addon->UldManager.NodeListCount = 3;

        var swapper = CreateSwapper();
        var reflow = new TooltipVerticalReflow();
        var infos = new List<ActionDetailNodeInfo>();
        var addrs = new List<nint>();

        // 1. Stale _lastHovered (Heavy Swing) while node 5 displays "Fire": must NOT overwrite node 19!
        var staleOutcome = ActionStatusHandler.TranslateActionDetailCore(
            swapper, reflow, infos, addrs, addon, DetailKind.Action, 149, 149,
            "Heavy Swing", null, lookup, default,
            translateNames: true, translateDescriptions: true, showEnglish: false,
            out _, out _, out _, screenHeight: 1080);

        Assert.Equal(ActionStatusHandler.ActionDetailScanOutcome.StaleOrPending, staleOutcome);
        Assert.Equal("Deals fire damage.", SeStringNodeText.ReadNodePlainText(descNode));

        // 2. Mixed mode (Actions = NativePage so node 5 already displays "猛擊", ActionDescriptions = InGameText):
        // must still recognize the matching Chinese title and translate node 19!
        WriteRawNodeText(titleNode, DrawNodeSwapper.ToNullTerminatedUtf8("猛擊"));
        var mixedOutcome = ActionStatusHandler.TranslateActionDetailCore(
            swapper, reflow, infos, addrs, addon, DetailKind.Action, 149, 149,
            "Heavy Swing", null, lookup, default,
            translateNames: false, translateDescriptions: true, showEnglish: false,
            out _, out _, out _, screenHeight: 1080);

        Assert.Equal(ActionStatusHandler.ActionDetailScanOutcome.Matched, mixedOutcome);
        Assert.Equal("對目標發動物理攻擊。", SeStringNodeText.ReadNodePlainText(descNode));

        // 3. SeString Hyphen (02 1F 01 03) in title node matches "Combo-Slash".
        swapper.ClearAddon("ActionDetail", addon);
        WriteRawNodeText(titleNode, [.. Encoding.UTF8.GetBytes("Combo"), 0x02, 0x1F, 0x01, 0x03, .. Encoding.UTF8.GetBytes("Slash"), 0x00]);
        WriteRawNodeText(descNode, DrawNodeSwapper.ToNullTerminatedUtf8("Slashes repeatedly."));
        var hyphenOutcome = ActionStatusHandler.TranslateActionDetailCore(
            swapper, reflow, infos, addrs, addon, DetailKind.Action, 200, 200,
            "Combo-Slash", null, lookup, default,
            translateNames: true, translateDescriptions: true, showEnglish: false,
            out _, out _, out _, screenHeight: 1080);

        Assert.Equal(ActionStatusHandler.ActionDetailScanOutcome.Matched, hyphenOutcome);
        Assert.Equal("連擊-斬", SeStringNodeText.ReadNodePlainText(titleNode));
        Assert.Equal("對目標發動連續斬擊。", SeStringNodeText.ReadNodePlainText(descNode));
    }

    [Fact]
    public void TranslateCastBarCore_TranslatesSpellNameSkipsTimerRespectsShowEnglishAndAvoidsEllipsis()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [141] = [Encoding.UTF8.GetBytes("爆炎")],
            },
        };
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [(141, "Fire")],
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 260;
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        var spellNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Fire"), width: 160, height: 20, flags: TextFlags.Edge);
        spellNode->AtkResNode.ParentNode = root;
        spellNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        var timerNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("1.45"), width: 50, height: 20, flags: TextFlags.Edge);
        timerNode->AtkResNode.ParentNode = root;
        timerNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        root->ChildNode = (AtkResNode*)spellNode;
        spellNode->AtkResNode.NextSiblingNode = (AtkResNode*)timerNode;

        var swapper = CreateSwapper();
        var count = ActionStatusHandler.TranslateCastBarCore(swapper, addon, lookup, showEnglish: true);

        Assert.Equal(2, count);
        Assert.Equal("爆炎 (Fire)", SeStringNodeText.ReadNodePlainText(spellNode));
        Assert.Equal("1.45", SeStringNodeText.ReadNodePlainText(timerNode));
        Assert.Equal(TextFlags.None, spellNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));

        // ClearAddon returns original English.
        swapper.ClearAddon("_CastBar", addon);
        Assert.Equal("Fire", SeStringNodeText.ReadNodePlainText(spellNode));
    }

    [Fact]
    public void TranslateAozNotebookCore_AndPvpProfileCore_TranslateSpellNamesAndDescriptionsRespectingFlags()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [11385] = [Encoding.UTF8.GetBytes("水炮")],
                [29050] = [Encoding.UTF8.GetBytes("標準化連擊")],
            },
            ["AozActionTransient"] = new()
            {
                [1] = [Encoding.UTF8.GetBytes("水炮"), Encoding.UTF8.GetBytes("對目標發動水屬性魔法攻擊。")],
            },
        };
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [(11385, "Water Cannon"), (29050, "Fast Blade")],
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(
                AozActionToActionId: new Dictionary<uint, uint> { [1] = 11385 },
                AozActionDescriptions: [(1, "Deals water damage with a potency of 200.")],
                PrimaryRawSheets: rawSheets));

        Assert.True(lookup.TryResolveActionDescriptionByEnglish(
            "Deals water damage with a\rpotency of 200.",
            out var descMatch));
        Assert.Equal("對目標發動水屬性魔法攻擊。", descMatch);

        // 1. AOZNotebook: translates spell name (respecting ShowEnglish) + description (when ActionDescriptions on).
        var aozAddon = Alloc<AtkUnitBase>();
        var aozRoot = Alloc<AtkResNode>();
        aozRoot->Width = 420;
        aozRoot->NodeFlags = NodeFlags.Visible;
        aozAddon->RootNode = aozRoot;

        var spellNameNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Water Cannon"), width: 220, height: 22);
        spellNameNode->AtkResNode.ParentNode = aozRoot;
        spellNameNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        var spellDescNode = AllocTextNode(
            DrawNodeSwapper.ToNullTerminatedUtf8("Deals water damage with a potency of 200."),
            width: 300,
            height: 60,
            flags: TextFlags.MultiLine | TextFlags.WordWrap);
        spellDescNode->AtkResNode.ParentNode = aozRoot;
        spellDescNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        aozRoot->ChildNode = (AtkResNode*)spellNameNode;
        spellNameNode->AtkResNode.NextSiblingNode = (AtkResNode*)spellDescNode;

        var swapper = CreateSwapper();
        ActionStatusHandler.TranslateAozNotebookCore(
            swapper, aozAddon, lookup, translateNames: true, translateDescriptions: true, showEnglish: true);
        Assert.Equal("水炮 (Water Cannon)", SeStringNodeText.ReadNodePlainText(spellNameNode));
        Assert.Equal("對目標發動水屬性魔法攻擊。", SeStringNodeText.ReadNodePlainText(spellDescNode));
        Assert.Equal(TextFlags.None, spellNameNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));

        // ActionDescriptions OFF leaves description English while still translating spell name.
        swapper.ClearAddon(ActionStatusHandler.AozNotebookAddon, aozAddon);
        ActionStatusHandler.TranslateAozNotebookCore(
            swapper, aozAddon, lookup, translateNames: true, translateDescriptions: false, showEnglish: false);
        Assert.Equal("水炮", SeStringNodeText.ReadNodePlainText(spellNameNode));
        Assert.Equal("Deals water damage with a potency of 200.", SeStringNodeText.ReadNodePlainText(spellDescNode));

        // 2. PvPCharacter / PvpProfile translates PvP action labels and skips numeric nodes.
        var pvpAddon = Alloc<AtkUnitBase>();
        var pvpRoot = Alloc<AtkResNode>();
        pvpRoot->Width = 360;
        pvpRoot->NodeFlags = NodeFlags.Visible;
        pvpAddon->RootNode = pvpRoot;

        var pvpActionNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Fast Blade"), width: 180, height: 22);
        pvpActionNode->AtkResNode.ParentNode = pvpRoot;
        pvpActionNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        var pvpRankNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("50"), width: 40, height: 22);
        pvpRankNode->AtkResNode.ParentNode = pvpRoot;
        pvpRankNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        pvpRoot->ChildNode = (AtkResNode*)pvpActionNode;
        pvpActionNode->AtkResNode.NextSiblingNode = (AtkResNode*)pvpRankNode;

        ActionStatusHandler.TranslatePvpProfileCore(
            swapper, ActionStatusHandler.PvpCharacterAddon, pvpAddon, lookup, showEnglish: false);
        Assert.Equal("標準化連擊", SeStringNodeText.ReadNodePlainText(pvpActionNode));
        Assert.Equal("50", SeStringNodeText.ReadNodePlainText(pvpRankNode));
        Assert.Equal(TextFlags.None, pvpActionNode->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));
    }

    [Fact]
    public void HotbarCollectibleTooltips_ResolveCompanionMountOrnamentAndGateIndependently()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Companion"] = new()
            {
                [305] = [Encoding.UTF8.GetBytes("迷你巴哈姆特"), []],
            },
            ["CompanionTransient"] = new()
            {
                [305] = [Encoding.UTF8.GetBytes("召喚出寵物迷你巴哈姆特。"), [], Encoding.UTF8.GetBytes("龍王的化身")],
            },
            ["Mount"] = new()
            {
                [1] = [Encoding.UTF8.GetBytes("專用陸行鳥"), []],
            },
            ["MountTransient"] = new()
            {
                [1] = [Encoding.UTF8.GetBytes("召喚出坐騎專用陸行鳥。"), [], Encoding.UTF8.GetBytes("忠誠的夥伴")],
            },
            ["Ornament"] = new()
            {
                [7] = [Encoding.UTF8.GetBytes("紅蓮遮陽傘"), []],
            },
            ["OrnamentTransient"] = new()
            {
                [7] = [Encoding.UTF8.GetBytes("撐開紅蓮遮陽傘。")],
            },
        };

        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        // Companion hotbar tooltip resolves name + CompanionTransient.Description.
        Assert.True(lookup.TryResolveHoveredAction(
            DetailKind.Companion, 305, 0, "Wind-up Bahamut", showEnglish: false, out var comp));
        Assert.Equal("迷你巴哈姆特", comp.FormattedName);
        Assert.NotNull(comp.EncodedDescriptionUtf8);
        Assert.Equal("召喚出寵物迷你巴哈姆特。", SeStringNodeText.DecodeSeStringPlainText(comp.EncodedDescriptionUtf8.AsSpan(0, comp.EncodedDescriptionUtf8.Length - 1)));

        // Mount hotbar tooltip resolves name + MountTransient.Description.
        Assert.True(lookup.TryResolveHoveredAction(
            DetailKind.Mount, 1, 0, "Company Chocobo", showEnglish: false, out var mount));
        Assert.Equal("專用陸行鳥", mount.FormattedName);
        Assert.NotNull(mount.EncodedDescriptionUtf8);
        Assert.Equal("召喚出坐騎專用陸行鳥。", SeStringNodeText.DecodeSeStringPlainText(mount.EncodedDescriptionUtf8.AsSpan(0, mount.EncodedDescriptionUtf8.Length - 1)));

        // Ornament hotbar tooltip resolves name + OrnamentTransient.Text.
        Assert.True(lookup.TryResolveHoveredAction(
            DetailKind.Ornament, 7, 0, "Crimson Parasol", showEnglish: false, out var ornament));
        Assert.Equal("紅蓮遮陽傘", ornament.FormattedName);
        Assert.NotNull(ornament.EncodedDescriptionUtf8);
        Assert.Equal("撐開紅蓮遮陽傘。", SeStringNodeText.DecodeSeStringPlainText(ornament.EncodedDescriptionUtf8.AsSpan(0, ornament.EncodedDescriptionUtf8.Length - 1)));

        // Gating matrix: Companion -> MinionsAndPets, Mount/Ornament -> CollectibleNames, independent of Actions.
        Assert.False(ActionStatusHandler.TryGetActionDetailGating(
            DetailKind.Companion, actionNameEnabled: true, actionDescriptionEnabled: true, actionShowEnglish: true,
            minionsEnabled: false, collectibleNamesEnabled: true, out _, out _, out _));
        Assert.True(ActionStatusHandler.TryGetActionDetailGating(
            DetailKind.Companion, actionNameEnabled: false, actionDescriptionEnabled: false, actionShowEnglish: true,
            minionsEnabled: true, collectibleNamesEnabled: false, out var cNames, out var cDesc, out var cEn));
        Assert.True(cNames);
        Assert.True(cDesc);
        Assert.False(cEn);

        Assert.False(ActionStatusHandler.TryGetActionDetailGating(
            DetailKind.Mount, actionNameEnabled: true, actionDescriptionEnabled: true, actionShowEnglish: true,
            minionsEnabled: true, collectibleNamesEnabled: false, out _, out _, out _));
        Assert.True(ActionStatusHandler.TryGetActionDetailGating(
            DetailKind.Ornament, actionNameEnabled: false, actionDescriptionEnabled: false, actionShowEnglish: true,
            minionsEnabled: false, collectibleNamesEnabled: true, out var oNames, out var oDesc, out var oEn));
        Assert.True(oNames);
        Assert.True(oDesc);
        Assert.False(oEn);
    }

    [Fact]
    public void ReadRawActionSheets_PreloadsAllSevenNewStage2Sheets()
    {
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100)], 1);
        var page = NativeTestData.BuildExd([(1u, NativeTestData.BuildPayload(4, [0], "測試文字"), 0)]);
        string[] expectedSheets =
        [
            "LogFilter",
            "LogKind",
            "InstanceContentTextData",
            "MassivePcContentTextData",
            "PublicContentTextData",
            "WKSMissionText",
            "ExVersion",
        ];

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in expectedSheets)
        {
            files[$"exd/{sheet}.exh"] = singleColExh;
            files[$"exd/{sheet}_0_tc.exd"] = page;
        }

        using var source = new NativeRawPageSource(p => files.GetValueOrDefault(p), "tc");
        var raw = NativeSurfaceLookup.ReadRawActionSheets(source);

        Assert.NotNull(raw);
        foreach (var sheet in expectedSheets)
            Assert.Contains(sheet, raw.Keys);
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

    [Fact]
    public void SeStringCompact_HasDynamicMacro_UsesBenignAllowlist_AndCollapseNewLinesKeepsText()
    {
        // Dynamic macros must return true even outside the old 6-item denylist.
        Assert.True(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.Switch, 0x02, 0x01, 0x03]));
        Assert.True(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.Link, 0x02, 0x01, 0x03]));
        Assert.True(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.Kilo, 0x02, 0x01, 0x03]));
        Assert.True(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.SetTime, 0x02, 0x01, 0x03]));
        Assert.True(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.Num, 0x02, 0x01, 0x03]));

        // Benign formatting and static display macros return false.
        Assert.False(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.NewLine, 0x01, 0x03]));
        Assert.False(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.Icon, 0x02, 0x01, 0x03]));
        Assert.False(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.Icon2, 0x02, 0x01, 0x03]));
        Assert.False(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.Color, 0x02, 0x01, 0x03]));
        Assert.False(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.EdgeColor, 0x02, 0x01, 0x03]));
        Assert.False(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.Ruby, 0x02, 0x01, 0x03]));
        Assert.False(SeStringCompact.HasDynamicMacro([0x02, (byte)Lumina.Text.Payloads.MacroCode.Scale, 0x02, 0x01, 0x03]));

        // CollapseNewLines fast path leaves text without CR/LF unchanged (null-terminated).
        byte[] plain = [.. System.Text.Encoding.UTF8.GetBytes("無換行說明文字"), 0];
        Assert.Equal(plain, SeStringCompact.CollapseNewLines(plain));
    }

    [Fact]
    public void TranslateStatusTooltipCore_PlainTextMultiline_EncodesBinarySeStringNewLine()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Status"] = new()
            {
                [42] = [Encoding.UTF8.GetBytes("再生"), Encoding.UTF8.GetBytes("持續恢復體力。")],
            },
        };
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [],
            [(42, "Regen")],
            [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->NodeFlags = NodeFlags.Visible;
        addon->RootNode = root;

        byte[] plainStatusBytes = [.. Encoding.UTF8.GetBytes("Regen\nRestores HP over time."), 0x00];
        var node = AllocTextNode(plainStatusBytes, width: 220, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
        node->AtkResNode.ParentNode = root;
        node->AtkResNode.NodeFlags = NodeFlags.Visible;
        root->ChildNode = (AtkResNode*)node;

        var swapper = CreateSwapper();
        var count = ActionStatusHandler.TranslateStatusTooltipCore(
            swapper, addon, lookup, translateNames: true, translateDescriptions: true, showEnglish: false);

        Assert.Equal(1, count);
        var written = node->NodeText.AsSpan();
        Assert.True(SeStringNodeText.HasSeStringMacros(written));
        Assert.Equal("再生\n持續恢復體力。", SeStringNodeText.DecodeSeStringPlainText(written));
    }

    [Fact]
    public void Tooltip_CollidingWeatherAndStatus_NoPingPongAcrossHandlers()
    {
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Status"] = new()
            {
                [10] = [Encoding.UTF8.GetBytes("陰鬱狀態"), Encoding.UTF8.GetBytes("造成的傷害降低。")],
                [11] = [Encoding.UTF8.GetBytes("寒霜狀態"), Encoding.UTF8.GetBytes("受到冰屬性持續傷害。")],
            },
            ["Weather"] = new()
            {
                [10] = [Encoding.UTF8.GetBytes("陰鬱天氣"), Encoding.UTF8.GetBytes("厚重雲霧籠罩四周。")],
                [11] = [Encoding.UTF8.GetBytes("寒霜天氣"), Encoding.UTF8.GetBytes("寒風刺骨。")],
            },
            ["PlaceName"] = new()
            {
                [50] = [Encoding.UTF8.GetBytes("黑衣森林中央林區")],
            },
        };
        var mapLookup = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            rawSheets,
            englishPlaces: [(50, "Central Shroud", "Central Shroud")],
            englishWeathers:
            [
                (10, "Gloom", "Thick mist blankets the area."),
                (11, "Frost", "Bitter winds blow."),
            ]);
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [],
            [(10, "Gloom"), (11, "Frost")],
            [], [],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: rawSheets,
                MapLookup: mapLookup,
                StatusDetails:
                [
                    (10, "Gloom", "Damage dealt is reduced."),
                    (11, "Frost", "Sustaining ice damage over time."),
                ]));

        void RunCase(string initialText, bool anyMapVisible, bool naviMapVisible, bool weatherOnly, string expectedText)
        {
            var addon = Alloc<AtkUnitBase>();
            addon->IsVisible = true;
            var root = Alloc<AtkResNode>();
            root->NodeFlags = NodeFlags.Visible;
            addon->RootNode = root;

            var node = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8(initialText), width: 240, height: 40, flags: TextFlags.MultiLine | TextFlags.WordWrap);
            node->AtkResNode.ParentNode = root;
            node->AtkResNode.NodeFlags = NodeFlags.Visible;
            root->ChildNode = (AtkResNode*)node;

            var setTextCalls = 0;
            var ops = new DrawNodeOperations(
                (n, utf8) =>
                {
                    setTextCalls++;
                    WriteRawNodeText(n, utf8);
                },
                ResizeNode,
                MeasureNode,
                static (_, text) => ((ushort)(text.Length * 8), 20));
            var statusSwapper = new DrawNodeSwapper(ops);
            var mapSwapper = new DrawNodeSwapper(ops);

            for (var frame = 0; frame < 5; frame++)
            {
                if (statusSwapper.NeedsRescan("Tooltip", addon, retryEmptyMs: -1))
                {
                    statusSwapper.ClearSwapsForRescan("Tooltip", addon);
                    ActionStatusHandler.TranslateStatusTooltipCore(
                        statusSwapper,
                        addon,
                        lookup,
                        translateNames: true,
                        translateDescriptions: true,
                        showEnglish: false,
                        anyMapVisible,
                        naviMapVisible);
                    statusSwapper.MarkScanned("Tooltip", clearDirty: true, settledEmpty: true);
                }

                if (mapSwapper.NeedsRescan("Tooltip", addon, retryEmptyMs: -1))
                {
                    mapSwapper.ClearSwapsForRescan("Tooltip", addon);
                    PlaceNameHandler.TranslateAddonCore(
                        mapSwapper,
                        "Tooltip",
                        addon,
                        lookup,
                        showEnglish: false,
                        weatherOnlyTooltip: weatherOnly);
                }
            }

            Assert.Equal(expectedText, SeStringNodeText.ReadNodePlainText(node));
            Assert.Equal(1, setTextCalls);
        }

        // Weather tooltip with colliding Status name -> owned solely by PlaceNameHandler.
        RunCase("Gloom\nThick mist blankets the area.", anyMapVisible: false, naviMapVisible: true, weatherOnly: true, "陰鬱天氣\n厚重雲霧籠罩四周。");
        // Single-line colliding label while AreaMap or NaviMap is visible -> owned solely by PlaceNameHandler.
        RunCase("Gloom", anyMapVisible: true, naviMapVisible: false, weatherOnly: false, "陰鬱天氣");
        // Colliding title with coordinates or place name -> owned solely by PlaceNameHandler.
        RunCase("Frost\n(X: 11.4, Y: 12.8)", anyMapVisible: true, naviMapVisible: false, weatherOnly: false, "寒霜天氣\n(X: 11.4, Y: 12.8)");
        RunCase("Frost\nCentral Shroud", anyMapVisible: true, naviMapVisible: false, weatherOnly: false, "寒霜天氣\n黑衣森林中央林區");
        // Real status tooltip with status description -> owned solely by ActionStatusHandler even while map is open!
        RunCase("Gloom\nDamage dealt is reduced.", anyMapVisible: true, naviMapVisible: true, weatherOnly: false, "陰鬱狀態\n造成的傷害降低。");
    }

    [Fact]
    public unsafe void TranslateActionMenuCore_SkipsHiddenNode()
    {
        var swapper = CreateSwapper();
        var rawSheets = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Action"] = new()
            {
                [1] = [Encoding.UTF8.GetBytes("閃光")],
            },
        };
        var lookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [(1, "Flash")],
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(PrimaryRawSheets: rawSheets));

        var addon = Alloc<AtkUnitBase>();
        var childNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8("Flash"), width: 120, height: 20);
        childNode->AtkResNode.NodeFlags = 0;

        var nodeList = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(sizeof(AtkResNode*) * 1));
        _atk.Track((nint)nodeList);
        nodeList[0] = (AtkResNode*)childNode;
        addon->UldManager.NodeList = nodeList;
        addon->UldManager.NodeListCount = 1;

        ActionStatusHandler.TranslateActionMenuCore(swapper, addon, lookup, showEnglish: false);
        Assert.Equal("Flash", SeStringNodeText.ReadNodePlainText(childNode));

        childNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        ActionStatusHandler.TranslateActionMenuCore(swapper, addon, lookup, showEnglish: false);
        Assert.Equal("閃光", SeStringNodeText.ReadNodePlainText(childNode));
    }

    [Fact]
    public unsafe void ComputeTeleportAndTelepotTownSignatures_HashRowsUpTo32()
    {
        var addon = Alloc<AtkUnitBase>();
        var listNode = Alloc<AtkComponentNode>();
        listNode->AtkResNode.Type = (NodeType)1001;
        var list = Alloc<AtkComponentList>();
        var objInfo = Alloc<AtkUldComponentInfo>();
        objInfo->Id = 1;
        objInfo->ComponentType = ComponentType.List;
        list->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)objInfo;
        list->AtkComponentBase.UldManager.ObjectCount = 1;

        const int rowCount = 24;
        var rows = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed((nuint)(sizeof(AtkComponentList.ListItem) * rowCount));
        _atk.Track((nint)rows);
        var rowTextNodes = new AtkTextNode*[rowCount];
        for (var i = 0; i < rowCount; i++)
        {
            var renderer = Alloc<AtkComponentListItemRenderer>();
            var textNode = AllocTextNode(DrawNodeSwapper.ToNullTerminatedUtf8($"Aetheryte {i}"), width: 120, height: 20);
            renderer->ButtonTextNode = textNode;
            rows[i].AtkComponentListItemRenderer = renderer;
            rowTextNodes[i] = textNode;
        }

        list->ItemRendererList = rows;
        list->ListLength = rowCount;
        list->AllocatedItemRendererListLength = rowCount;
        listNode->Component = &list->AtkComponentBase;

        var uld = (AtkResNode**)NativeMemory.AllocZeroed((nuint)sizeof(AtkResNode*));
        _atk.Track((nint)uld);
        uld[0] = (AtkResNode*)listNode;
        addon->UldManager.NodeList = uld;
        addon->UldManager.NodeListCount = 1;

        var tpBefore = PlaceNameHandler.ComputeTeleportSignature(addon);
        var townBefore = PlaceNameHandler.ComputeTelepotTownAddonSignature(addon);
        WriteRawNodeText(rowTextNodes[20], DrawNodeSwapper.ToNullTerminatedUtf8("New Aetheryte 20"));
        var tpAfter = PlaceNameHandler.ComputeTeleportSignature(addon);
        var townAfter = PlaceNameHandler.ComputeTelepotTownAddonSignature(addon);

        Assert.NotEqual(tpBefore, tpAfter);
        Assert.NotEqual(townBefore, townAfter);
    }
}
