using System.Text;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public class ItemDescriptionSplicerTests
{
    private static readonly byte[] SeNewLine = [0x02, 0x10, 0x01, 0x03];
    private static readonly byte[] SeHyphen = [0x02, 0x1F, 0x01, 0x03];
    private static readonly byte[] SeNbsp = [0x02, 0x1D, 0x01, 0x03];
    private static readonly byte[] ColorTypeOpen = [0x02, 0x48, 0x03, 0x02, 0xF8, 0x03];
    private static readonly byte[] ColorTypeReset = [0x02, 0x48, 0x02, 0x01, 0x03];
    private static readonly byte[] UiForegroundOpen = [0x02, 0x13, 0x03, 0x02, 0x22, 0x03];
    private static readonly byte[] UiForegroundReset = [0x02, 0x13, 0x02, 0x01, 0x03];

    [Fact]
    public void Splice_PreservesColoredPluginSuffixAfterEnglishSeStringNewLines()
    {
        byte[] pluginSuffix =
        [
            (byte)'\r',
            .. UiForegroundOpen,
            .. Encoding.UTF8.GetBytes("Owned: 53\rLocations:\r  Submarine Exploration"),
            .. UiForegroundReset,
        ];
        byte[] live =
        [
            .. Encoding.UTF8.GetBytes("Treasure retrieved from a sunken derelict."),
            .. SeNewLine,
            .. SeNewLine,
            .. Encoding.UTF8.GetBytes("Exchangeable for gil."),
            .. pluginSuffix,
        ];
        var chinese = Encoding.UTF8.GetBytes("從沉船中打撈上來的陳舊的首飾。\n[變賣用道具]\0");

        var result = ItemDescriptionSplicer.Splice(
            live,
            "Treasure retrieved from a sunken derelict.\n\nExchangeable for gil.",
            chinese,
            out var payload,
            out var compact);

        Assert.Equal(ItemDescriptionSpliceResult.Spliced, result);

        byte[] expectedPayload =
        [
            .. Encoding.UTF8.GetBytes("從沉船中打撈上來的陳舊的首飾。"),
            .. SeNewLine,
            .. Encoding.UTF8.GetBytes("[變賣用道具]"),
            .. pluginSuffix,
            0x00,
        ];
        Assert.Equal(expectedPayload, payload);

        // Compact fallback collapses only the Chinese description break, preserving plugin lines verbatim.
        byte[] expectedCompact =
        [
            .. Encoding.UTF8.GetBytes("從沉船中打撈上來的陳舊的首飾。　[變賣用道具]"),
            .. pluginSuffix,
            0x00,
        ];
        Assert.Equal(expectedCompact, compact);
    }

    [Fact]
    public void Splice_PreservesGameAppendedCategoryLineAndPluginSuffixWithHqGlyph()
    {
        byte[] suffix =
        [
            (byte)'\r', (byte)'\r',
            .. Encoding.UTF8.GetBytes("Crafting Material\r"),
            .. UiForegroundOpen,
            .. Encoding.UTF8.GetBytes("Owned: 48 (\uE03C 30)"),
            .. UiForegroundReset,
        ];
        byte[] live =
        [
            .. Encoding.UTF8.GetBytes("A blue jewel that has been shaped\rand polished instead of faceted,\rcreating the illusion of a six-pointed\rstar within the stone."),
            .. suffix,
        ];
        var chinese = Encoding.UTF8.GetBytes("藍色的寶石。\0");

        var result = ItemDescriptionSplicer.Splice(
            live,
            "A blue jewel that has been shaped and polished instead of faceted, creating the illusion of a six-pointed star within the stone.",
            chinese,
            out var payload,
            out var compact);

        Assert.Equal(ItemDescriptionSpliceResult.Spliced, result);
        byte[] expected =
        [
            .. Encoding.UTF8.GetBytes("藍色的寶石。"),
            .. suffix,
            0x00,
        ];
        Assert.Equal(expected, payload);
        Assert.Equal(expected, compact);
    }

    [Fact]
    public void Splice_MatchesSoftHyphenSeHyphenAndNbspWithTrailingSuffix()
    {
        byte[] suffix = [(byte)'\r', .. Encoding.UTF8.GetBytes("Uses: Craft Ingredient")];
        byte[] live =
        [
            .. Encoding.UTF8.GetBytes("A finely tailored garment that accom-\rmodates dancing"),
            .. SeNbsp,
            .. Encoding.UTF8.GetBytes("in Radz"),
            .. SeHyphen,
            .. Encoding.UTF8.GetBytes("at"),
            .. SeHyphen,
            .. Encoding.UTF8.GetBytes("Han."),
            .. suffix,
        ];
        var chinese = Encoding.UTF8.GetBytes("精緻舞衣。\0");

        var result = ItemDescriptionSplicer.Splice(
            live,
            "A finely tailored garment that accommodates dancing in Radz-at-Han.",
            chinese,
            out var payload,
            out _);

        Assert.Equal(ItemDescriptionSpliceResult.Spliced, result);
        byte[] expected = [.. Encoding.UTF8.GetBytes("精緻舞衣。"), .. suffix, 0x00];
        Assert.Equal(expected, payload);
    }

    [Fact]
    public void Splice_ReplacesEnglishLeadingMacroAndConsumesResetWithoutEatingPluginOpenColor()
    {
        byte[] pluginSuffix =
        [
            (byte)'\r',
            .. UiForegroundOpen,
            .. Encoding.UTF8.GetBytes("Owned: 1"),
            .. UiForegroundReset,
        ];
        byte[] live =
        [
            .. ColorTypeOpen,
            .. Encoding.UTF8.GetBytes("Rare relic."),
            .. ColorTypeReset,
            .. pluginSuffix,
        ];
        var chinese = Encoding.UTF8.GetBytes("稀有遺物。\0");

        var result = ItemDescriptionSplicer.Splice(
            live,
            "Rare relic.",
            chinese,
            out var payload,
            out _);

        Assert.Equal(ItemDescriptionSpliceResult.Spliced, result);
        byte[] expected = [.. Encoding.UTF8.GetBytes("稀有遺物。"), .. pluginSuffix, 0x00];
        Assert.Equal(expected, payload);
    }

    [Fact]
    public void Splice_PreservesPluginPrependedPrefixAndSuffixAroundTranslation()
    {
        byte[] prefix =
        [
            .. UiForegroundOpen,
            .. Encoding.UTF8.GetBytes("[Wishlist]"),
            .. UiForegroundReset,
            (byte)'\r',
        ];
        byte[] suffix = [(byte)'\r', .. Encoding.UTF8.GetBytes("Owned: 2")];
        byte[] live =
        [
            .. prefix,
            .. Encoding.UTF8.GetBytes("A small stone."),
            .. suffix,
        ];
        var chinese = Encoding.UTF8.GetBytes("一小塊石頭。\0");

        var result = ItemDescriptionSplicer.Splice(
            live,
            "A small stone.",
            chinese,
            out var payload,
            out _);

        Assert.Equal(ItemDescriptionSpliceResult.Spliced, result);
        byte[] expected =
        [
            .. prefix,
            .. Encoding.UTF8.GetBytes("一小塊石頭。"),
            .. suffix,
            0x00,
        ];
        Assert.Equal(expected, payload);
    }

    [Fact]
    public void Splice_ReturnsReplacedWhenNoPrefixOrSuffixExists()
    {
        var live = Encoding.UTF8.GetBytes("A small stone.");
        var chinese = Encoding.UTF8.GetBytes("一小塊石頭。\0");

        var result = ItemDescriptionSplicer.Splice(
            live,
            "A small stone.",
            chinese,
            out var payload,
            out var compact);

        Assert.Equal(ItemDescriptionSpliceResult.Replaced, result);
        Assert.Equal(chinese, payload);
        Assert.Equal(chinese, compact);
    }

    [Fact]
    public void Splice_ReturnsAlreadyTranslatedWhenPluginAppendsAfterTranslation()
    {
        byte[] live =
        [
            .. Encoding.UTF8.GetBytes("藍色的寶石。"),
            (byte)'\r',
            .. UiForegroundOpen,
            .. Encoding.UTF8.GetBytes("Owned: 4"),
            .. UiForegroundReset,
        ];
        var chinese = Encoding.UTF8.GetBytes("藍色的寶石。\0");

        var result = ItemDescriptionSplicer.Splice(
            live,
            "A blue jewel.",
            chinese,
            out var payload,
            out var compact);

        Assert.Equal(ItemDescriptionSpliceResult.AlreadyTranslated, result);
        Assert.Empty(payload);
        Assert.Empty(compact);
    }

    [Fact]
    public void Splice_EnforcesWordBoundaryAndFallsBackWhenUnmatched()
    {
        var live = Encoding.UTF8.GetBytes("Stoneware vessel.");
        var chinese = Encoding.UTF8.GetBytes("石頭。\0");

        var result = ItemDescriptionSplicer.Splice(
            live,
            "Stone",
            chinese,
            out var payload,
            out var compact);

        Assert.Equal(ItemDescriptionSpliceResult.FallbackReplace, result);
        Assert.Equal(chinese, payload);
        Assert.Equal(chinese, compact);
    }

    [Fact]
    public void Splice_PreservesColorResetWhenVisiblePrefixPrecedesColoredDescription()
    {
        byte[] prefix = [.. Encoding.UTF8.GetBytes("[Prefix]\r"), .. ColorTypeOpen];
        byte[] suffix = [.. ColorTypeReset, .. Encoding.UTF8.GetBytes("\r[Suffix]")];
        byte[] live =
        [
            .. prefix,
            .. Encoding.UTF8.GetBytes("A rare stone."),
            .. suffix,
        ];
        var chinese = Encoding.UTF8.GetBytes("稀有石頭。\0");

        var result = ItemDescriptionSplicer.Splice(
            live,
            "A rare stone.",
            chinese,
            out var payload,
            out _);

        Assert.Equal(ItemDescriptionSpliceResult.Spliced, result);
        byte[] expected = [.. prefix, .. Encoding.UTF8.GetBytes("稀有石頭。"), .. suffix, 0x00];
        Assert.Equal(expected, payload);
    }

    [Fact]
    public void Splice_PlainUtf8LiveText_EncodesBinarySeStringNewLineInAllModes()
    {
        var chinese = Encoding.UTF8.GetBytes("第一行。\n第二行。\0");

        // Replaced
        var replacedResult = ItemDescriptionSplicer.Splice(
            Encoding.UTF8.GetBytes("A small stone."),
            "A small stone.",
            chinese,
            out var replacedPayload,
            out _);
        Assert.Equal(ItemDescriptionSpliceResult.Replaced, replacedResult);
        Assert.True(SeStringNodeText.HasSeStringMacros(replacedPayload));
        Assert.Equal("第一行。\n第二行。", SeStringNodeText.DecodeSeStringPlainText(replacedPayload));

        // Spliced (plain prefix + suffix, zero live macros)
        var splicedResult = ItemDescriptionSplicer.Splice(
            Encoding.UTF8.GetBytes("A small stone.\rUses: Material"),
            "A small stone.",
            chinese,
            out var splicedPayload,
            out _);
        Assert.Equal(ItemDescriptionSpliceResult.Spliced, splicedResult);
        Assert.True(SeStringNodeText.HasSeStringMacros(splicedPayload));
        Assert.Equal("第一行。\n第二行。\rUses: Material", SeStringNodeText.DecodeSeStringPlainText(splicedPayload));

        // FallbackReplace
        var fallbackResult = ItemDescriptionSplicer.Splice(
            Encoding.UTF8.GetBytes("Unmatched live text."),
            "Different sheet text.",
            chinese,
            out var fallbackPayload,
            out _);
        Assert.Equal(ItemDescriptionSpliceResult.FallbackReplace, fallbackResult);
        Assert.True(SeStringNodeText.HasSeStringMacros(fallbackPayload));
        Assert.Equal("第一行。\n第二行。", SeStringNodeText.DecodeSeStringPlainText(fallbackPayload));
    }
}
