using Dalamud.Game.Gui;
using Sinophone.Data;
using Sinophone.Handlers;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class ActionStatusAndPlaceNameTests
{
    private static NativeSurfaceLookup CreateSampleLookup(
        ChineseVariant variant = ChineseVariant.Traditional,
        ChineseConversion conversion = ChineseConversion.None)
    {
        var primary = NativeSheetIndex.Build(new NativeArtifact
        {
            Sheets = new Dictionary<string, NativeSheet>(StringComparer.Ordinal)
            {
                ["Action"] = Sheet(
                    [(0, "Name")],
                    new()
                    {
                        ["4"] = ["衝刺"],
                        ["75"] = ["精準刺"],
                        ["149"] = ["猛擊"],
                        ["200"] = ["英文回退技能"],
                    }),
                ["ActionTransient"] = Sheet(
                    [(0, "Description")],
                    new()
                    {
                        ["4"] = ["移動速度提高"],
                        ["75"] = ["威力：<If(Equal(PlayerParameter(68),22))><If(GreaterThanOrEqualTo(PlayerParameter(72),76))>230<Else/>170</If><Else/>170</If>"],
                        ["149"] = ["對目標發動物理攻擊"],
                        ["200"] = ["<If(Equal(PlayerParameter(4),1))>A</If>conditional"],
                    }),
                ["Trait"] = Sheet(
                    [(0, "Name")],
                    new() { ["5"] = ["魔法與修養"] }),
                ["MainCommand"] = Sheet(
                    [(0, "Name"), (1, "Description")],
                    new() { ["1"] = ["角色", "查看目前角色的裝備與屬性"] }),
                ["Status"] = Sheet(
                    [(0, "Name"), (1, "Description")],
                    new()
                    {
                        ["42"] = ["再生", "持續恢復體力"],
                        ["99"] = ["_rsv_99_-1_7_0_0_S", "_rsv_desc"],
                    }),
                ["PlaceName"] = Sheet(
                    [(0, "Name")],
                    new()
                    {
                        ["27"] = ["利姆薩·羅敏薩上層甲板"],
                        ["28"] = ["利姆薩·羅敏薩下層甲板"],
                    }),
                ["Aetheryte"] = Sheet(
                    [(0, "Singular")],
                    new() { ["8"] = ["利姆薩·羅敏薩乙太之光廣場"] }),
            },
        });

        var fallback = NativeSheetIndex.Build(new NativeArtifact
        {
            Sheets = new Dictionary<string, NativeSheet>(StringComparer.Ordinal)
            {
                ["Action"] = Sheet(
                    [(0, "Name")],
                    new() { ["300"] = ["简化字技能"] }),
                ["Status"] = Sheet(
                    [(0, "Name"), (1, "Description")],
                    new() { ["101"] = ["防护", "减轻受到的伤害"] }),
            },
        });

        return NativeSurfaceLookup.Build(
            primary,
            fallback,
            variant,
            conversion,
            [(4, "Sprint"), (75, "True Thrust"), (149, "Heavy Swing"), (200, "Conditional Action"), (300, "Fallback Action")],
            [(5, "Maim and Mend")],
            [(1, "Character")],
            [(42, "Regen"), (99, "_rsv_99"), (101, "Protect")],
            [(27, "PlaceName", "Limsa Lominsa Upper Decks"), (28, "PlaceName", "Limsa Lominsa Lower Decks"), (8, "Aetheryte", "Limsa Lominsa Aetheryte Plaza")],
            [(4, 4, "Sprint")]);
    }

    private static NativeSheet Sheet((int Index, string Name)[] columns, Dictionary<string, string[]> rows)
        => new()
        {
            Columns = columns.Select(c => new NativeColumn { Index = c.Index, Name = c.Name }).ToArray(),
            Rows = rows,
        };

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
}
