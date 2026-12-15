using System.Text;
using Dalamud.Game.Gui;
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
    }
}
