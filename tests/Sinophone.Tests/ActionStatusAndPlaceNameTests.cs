using Dalamud.Game.Gui;
using Sinophone.Data;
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
                        ["149"] = ["猛擊"],
                        ["200"] = ["英文回退技能"],
                    }),
                ["ActionTransient"] = Sheet(
                    [(0, "Description")],
                    new()
                    {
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
            [(149, "Heavy Swing"), (200, "Conditional Action"), (300, "Fallback Action")],
            [(5, "Maim and Mend")],
            [(1, "Character")],
            [(42, "Regen"), (99, "_rsv_99"), (101, "Protect")],
            [(27, "PlaceName", "Limsa Lominsa Upper Decks"), (28, "PlaceName", "Limsa Lominsa Lower Decks"), (8, "Aetheryte", "Limsa Lominsa Aetheryte Plaza")]);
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
}
