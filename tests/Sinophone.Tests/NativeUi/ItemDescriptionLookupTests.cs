using System.Text;
using Sinophone.Data;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// End-to-end synthetic-SqPack and unit tests for dynamic <c>Item</c> col 2 and
/// <c>EventItemHelp</c> col 0 description lookup in <see cref="NativeSurfaceLookup"/>.
/// </summary>
public class ItemDescriptionLookupTests
{
    [Fact]
    public void BuildFromSyntheticRawPageSources_ResolvesNormalHqCollectibleEventItemFallbackAndOpenCc()
    {
        // Synthetic Item.exh: 4 string columns (0=Singular, 1=Plural, 2=Description, 3=Name).
        var itemExh = NativeTestData.BuildExh(
            fixedSize: 16,
            stringOffsets: [0, 4, 8, 12],
            pages: [(0, 1_000_000)],
            languages: [1]);

        // Synthetic EventItemHelp.exh: 1 string column (0=Description).
        var eventHelpExh = NativeTestData.BuildExh(
            fixedSize: 4,
            stringOffsets: [0],
            pages: [(2_000_000, 1_000)],
            languages: [1]);

        // Color envelope + NewLine SeString payload for item 4551 in TC.
        byte[] coloredDesc =
        [
            0x02, 0x13, 0x02, 0xEC, 0x03, // UIForeground start
            .. Encoding.UTF8.GetBytes("蘊含火屬性的碎晶。"),
            0x02, 0x10, 0x01, 0x03,       // NewLine
            .. Encoding.UTF8.GetBytes("用於製作。"),
            0x02, 0x13, 0x02, 0xEC, 0x03, // UIForeground end
        ];

        // Primary TC archive:
        // - 4551: valid TC description with SeString macros
        // - 999123: arbitrary future-patch item ID (proves zero hardcoded IDs!)
        // - 5000: empty in primary -> falls back to CN fallback archive
        // - 5001: untranslated English in primary -> falls back to CN fallback archive
        // - 5002: reserved _rsv_ placeholder -> rejected cleanly
        // - 5003: dynamic IfPcGender macro -> rejected cleanly
        var primaryItemPage = NativeTestData.BuildExd(
        [
            (4551u, NativeTestData.BuildPayloadBytes(16, [0, 4, 8, 12], "火之碎晶"u8.ToArray(), "火之碎晶"u8.ToArray(), coloredDesc, "火之碎晶"u8.ToArray()), 0),
            (5000u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "缺字道具", "缺字道具", "", "缺字道具"), 0),
            (5001u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "未譯道具", "未譯道具", "Untranslated English text", "未譯道具"), 0),
            (5002u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "保留", "保留", "_rsv_5002_-1_1_C0_0", "保留"), 0),
            (5003u, NativeTestData.BuildPayloadBytes(16, [0, 4, 8, 12], "動態"u8.ToArray(), "動態"u8.ToArray(), [0x02, 0x08, 0x05, 0x01, 0x01, 0x01, 0x01, 0x03], "動態"u8.ToArray()), 0),
            (999_123u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "未來道具", "未來道具", "來自未來版本的新道具說明。", "未來道具"), 0),
        ]);

        var primaryEventHelpPage = NativeTestData.BuildExd(
        [
            (2_000_042u, NativeTestData.BuildPayload(4, [0], "委託人交託的密函。"), 0),
        ]);

        // Fallback CN (Simplified) archive fills rows 5000, 5001, and 7000 (missing from primary),
        // and EventItemHelp 2_000_099 (missing from primary).
        var fallbackItemPage = NativeTestData.BuildExd(
        [
            (5000u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "补充道具", "补充道具", "简体说明文本。", "补充道具"), 0),
            (5001u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "未译道具", "未译道具", "后备简体说明。", "未译道具"), 0),
            (7000u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "仅简体", "仅简体", "仅存在于后备档案的道具说明。", "仅简体"), 0),
        ]);

        var fallbackEventHelpPage = NativeTestData.BuildExd(
        [
            (2_000_099u, NativeTestData.BuildPayload(4, [0], "来自后备档案的任务道具说明。"), 0),
        ]);

        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Item.exh"] = itemExh,
            ["exd/Item_0_tc.exd"] = primaryItemPage,
            ["exd/EventItemHelp.exh"] = eventHelpExh,
            ["exd/EventItemHelp_2000000_tc.exd"] = primaryEventHelpPage,
        };
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Item.exh"] = itemExh,
            ["exd/Item_0_chs.exd"] = fallbackItemPage,
            ["exd/EventItemHelp.exh"] = eventHelpExh,
            ["exd/EventItemHelp_2000000_chs.exd"] = fallbackEventHelpPage,
        };

        using var primarySource = new NativeRawPageSource(path => primaryFiles.GetValueOrDefault(path), "tc");
        using var fallbackSource = new NativeRawPageSource(path => fallbackFiles.GetValueOrDefault(path), "chs");

        var lookup = NativeSurfaceLookup.Build(
            primaryVariant: ChineseVariant.Traditional,
            conversion: ChineseConversion.None,
            englishActions: [],
            englishTraits: [],
            englishCommands: [],
            englishStatuses: [],
            englishPlaces: [],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(primarySource),
                FallbackRawSheets: NativeSurfaceLookup.ReadRawActionSheets(fallbackSource)));

        Assert.Equal(5, lookup.ItemDescriptionCount);
        Assert.Equal(2, lookup.EventItemDescriptionCount);

        // Normal, HQ (+1,000,000), and Collectible (+500,000) all resolve item 4551 with SeString macros intact.
        Assert.True(lookup.TryResolveItemDescription(4551ul, out var normalBytes));
        Assert.True(lookup.TryResolveItemDescription(1_004_551ul, out var hqBytes));
        Assert.True(lookup.TryResolveItemDescription(504_551ul, out var collectibleBytes));
        Assert.Equal(normalBytes, hqBytes);
        Assert.Equal(normalBytes, collectibleBytes);
        Assert.Equal(0, normalBytes[^1]);
        Assert.Contains((byte)0x02, normalBytes);
        var plain4551 = Encoding.UTF8.GetString(normalBytes, 0, normalBytes.Length - 1);
        Assert.Contains("蘊含火屬性的碎晶。", plain4551);
        Assert.Contains("用於製作。", plain4551);

        // Arbitrary future-patch item ID resolves dynamically.
        Assert.True(lookup.TryResolveItemDescription("Item", 999_123u, out var futureBytes));
        Assert.Equal("來自未來版本的新道具說明。", DecodeNullTerminated(futureBytes));

        // Event items >= 2,000,000 route to EventItemHelp.
        Assert.True(lookup.TryResolveItemDescription(2_000_042ul, out var eventBytes));
        Assert.Equal("委託人交託的密函。", DecodeNullTerminated(eventBytes));
        Assert.True(lookup.TryResolveItemDescription("EventItemHelp", 2_000_042u, out var eventBySheet));
        Assert.Equal(eventBytes, eventBySheet);

        // Fallback archive fills empty, untranslated, and missing rows, converting Simplified -> Traditional via OpenCC.
        Assert.True(lookup.TryResolveItemDescription(5000ul, out var fbEmptyBytes));
        Assert.Equal(ChineseConverter.Convert("简体说明文本。", ChineseConversion.SimplifiedToTraditional), DecodeNullTerminated(fbEmptyBytes));

        Assert.True(lookup.TryResolveItemDescription(5001ul, out var fbUntranslatedBytes));
        Assert.Equal(ChineseConverter.Convert("后备简体说明。", ChineseConversion.SimplifiedToTraditional), DecodeNullTerminated(fbUntranslatedBytes));

        Assert.True(lookup.TryResolveItemDescription(7000ul, out var fbMissingBytes));
        Assert.Equal(ChineseConverter.Convert("仅存在于后备档案的道具说明。", ChineseConversion.SimplifiedToTraditional), DecodeNullTerminated(fbMissingBytes));

        Assert.True(lookup.TryResolveItemDescription(2_000_099ul, out var fbEventBytes));
        Assert.Equal(ChineseConverter.Convert("来自后备档案的任务道具说明。", ChineseConversion.SimplifiedToTraditional), DecodeNullTerminated(fbEventBytes));

        // Reserved, dynamic-macro, zero, and unknown IDs fail cleanly.
        Assert.False(lookup.TryResolveItemDescription(5002ul, out _));
        Assert.False(lookup.TryResolveItemDescription(5003ul, out _));
        Assert.False(lookup.TryResolveItemDescription(0ul, out _));
        Assert.False(lookup.TryResolveItemDescription(888_888ul, out _));
        Assert.False(lookup.TryResolveItemDescription("UnknownSheet", 4551u, out _));
    }

    [Fact]
    public void Build_AppliesOutputOpenCcConversionToItemDescriptionsWhilePreservingSeStringMacros()
    {
        var itemExh = NativeTestData.BuildExh(16, [0, 4, 8, 12], [(0, 100)], 1);
        byte[] macroPayload =
        [
            0x02, 0x13, 0x02, 0xEC, 0x03,
            .. Encoding.UTF8.GetBytes("強化裝備用的藥水。"),
            0x02, 0x13, 0x02, 0xEC, 0x03,
        ];
        var page = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayloadBytes(16, [0, 4, 8, 12], "藥水"u8.ToArray(), "藥水"u8.ToArray(), macroPayload, "藥水"u8.ToArray()), 0),
        ]);

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Item.exh"] = itemExh,
            ["exd/Item_0_tc.exd"] = page,
        };
        using var source = new NativeRawPageSource(path => files.GetValueOrDefault(path), "tc");

        var lookup = NativeSurfaceLookup.Build(
            primaryVariant: ChineseVariant.Traditional,
            conversion: ChineseConversion.TraditionalToSimplified,
            englishActions: [],
            englishTraits: [],
            englishCommands: [],
            englishStatuses: [],
            englishPlaces: [],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(source)));

        Assert.True(lookup.TryResolveItemDescription(10ul, out var converted));
        Assert.Contains((byte)0x02, converted);
        var text = Encoding.UTF8.GetString(converted, 0, converted.Length - 1);
        Assert.Contains(ChineseConverter.Convert("強化裝備用的藥水。", ChineseConversion.TraditionalToSimplified), text);
    }

    [Fact]
    public void Build_PreservesTraditionalFallbackWithoutLossyRoundTrip_WhenPrimaryIsSimplifiedWithS2T()
    {
        var itemExh = NativeTestData.BuildExh(16, [0, 4, 8, 12], [(0, 100)], 1);
        var cnPage = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "简体", "简体", "", "简体"), 0),
        ]);
        var tcFallbackPage = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "繁體", "繁體", "皇后在台前宣布。", "繁體"), 0),
        ]);

        var cnFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Item.exh"] = itemExh,
            ["exd/Item_0_chs.exd"] = cnPage,
        };
        var tcFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/Item.exh"] = itemExh,
            ["exd/Item_0_tc.exd"] = tcFallbackPage,
        };
        using var cnSource = new NativeRawPageSource(path => cnFiles.GetValueOrDefault(path), "chs");
        using var tcSource = new NativeRawPageSource(path => tcFiles.GetValueOrDefault(path), "tc");

        var lookup = NativeSurfaceLookup.Build(
            primaryVariant: ChineseVariant.Simplified,
            conversion: ChineseConversion.SimplifiedToTraditional,
            englishActions: [],
            englishTraits: [],
            englishCommands: [],
            englishStatuses: [],
            englishPlaces: [],
            extras: new NativeSurfaceExtraSheets(
                PrimaryRawSheets: NativeSurfaceLookup.ReadRawActionSheets(cnSource),
                FallbackRawSheets: NativeSurfaceLookup.ReadRawActionSheets(tcSource)));

        Assert.True(lookup.TryResolveItemDescription(10ul, out var bytes));
        Assert.Equal("皇后在台前宣布。", DecodeNullTerminated(bytes));
    }

    private static string DecodeNullTerminated(byte[] bytes)
    {
        Assert.True(bytes.Length > 1 && bytes[^1] == 0);
        return Encoding.UTF8.GetString(bytes, 0, bytes.Length - 1);
    }
}
