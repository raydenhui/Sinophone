using System.Text;
using Sinophone.Data;
using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// Covers reading the Talk text node. The node holds a SeString, and a line with
/// bold or italics carries a formatting macro inside it.
/// </summary>
public class TalkHandlerTests
{
    [Fact]
    public void ExtractPlainText_DropsFormattingMacros_WhenTextNodeHasEmphasis()
    {
        // What the game puts in the node for "You may use your workshop's
        // **fabrication station** to begin...", read as raw UTF-8.
        var text = TalkHandler.ExtractPlainText(BuildEmphasizedText());

        Assert.Equal(
            "You may use your workshop's fabrication station to begin.",
            text);
    }

    [Fact]
    public void ExtractPlainText_ReturnsText_WhenThereAreNoMacros()
    {
        var text = TalkHandler.ExtractPlainText(Encoding.UTF8.GetBytes("Plain line."));

        Assert.Equal("Plain line.", text);
    }

    [Theory]
    [InlineData("阿莉塞", "Alisaie", true, "阿莉塞 (Alisaie)")]
    [InlineData("阿莉塞", "Alisaie", false, "阿莉塞")]
    [InlineData("", "Alisaie", true, "Alisaie")]
    [InlineData("", "Alisaie", false, "Alisaie")]
    [InlineData("阿莉塞", "", true, "阿莉塞")]
    [InlineData("阿莉塞", null, true, "阿莉塞")]
    [InlineData(null, "Alisaie", true, "Alisaie")]
    [InlineData("阿莉塞", "阿莉塞", true, "阿莉塞")]
    [InlineData("???", "Mysterious Voice", true, "???")]
    [InlineData("???", "Mysterious Voice", false, "???")]
    [InlineData("？？？", "Mysterious Voice", true, "？？？")]
    public void FormatSpeakerName_RespectsShowEnglishAndMasks(
        string? chinese,
        string? english,
        bool showEnglish,
        string expected)
        => Assert.Equal(expected, TalkHandler.FormatSpeakerName(chinese, english, showEnglish));

    [Theory]
    [InlineData("阿莉塞 (Alisaie)", true, "阿莉塞", "Alisaie")]
    [InlineData("某人 (Someone (Echo))", true, "某人", "Someone (Echo)")]
    [InlineData("Alisaie (Twin)", false, "", "")]
    [InlineData("阿莉塞 (備註)", false, "", "")]
    [InlineData("???", false, "", "")]
    [InlineData("阿莉塞", false, "", "")]
    public void TrySplitBilingualName_SplitsOnlyValidBilingualNames(
        string? raw,
        bool expectedMatched,
        string expectedChinese,
        string expectedEnglish)
    {
        var matched = TalkHandler.TrySplitBilingualName(raw, out var chinese, out var english);

        Assert.Equal(expectedMatched, matched);
        Assert.Equal(expectedChinese, chinese);
        Assert.Equal(expectedEnglish, english);
    }

    [Fact]
    public void ResolveSpeakerName_HandlesAllModesAndSettings()
    {
        var enpc = new FakeSheetDescriptor("ENpcResident", "Singular", true,
            new Dictionary<uint, string[]>
            {
                [1] = ["Alisaie"],
                [2] = ["Guard A"],
                [3] = ["Guard B"],
            });
        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "test",
            GeneratedAt = "2026-12-09T00:00:00Z",
            Sheets = new(StringComparer.Ordinal)
            {
                ["ENpcResident"] = new(StringComparer.Ordinal)
                {
                    ["1"] = new(StringComparer.Ordinal) { ["Singular"] = ["阿莉塞"] },
                    ["2"] = new(StringComparer.Ordinal) { ["Singular"] = ["衛兵"] },
                    ["3"] = new(StringComparer.Ordinal) { ["Singular"] = ["衛兵"] },
                },
            },
        };
        var artifacts = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(artifacts, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
        {
            System.Text.Json.JsonSerializer.Serialize(gzip, artifact);
        }
        artifacts.Position = 0;

        var store = TranslationStore.Load(
            [enpc],
            ChineseVariant.Traditional,
            false,
            _ =>
            {
                artifacts.Position = 0;
                return new MemoryStream(artifacts.ToArray());
            },
            new FakePluginLog());
        Assert.NotNull(store);

        var bilingualConfig = new Configuration { ShowSpeakerName = true };
        bilingualConfig.TalkSettings.ShowEnglish = true;

        var chineseOnlyConfig = new Configuration { ShowSpeakerName = true };
        chineseOnlyConfig.TalkSettings.ShowEnglish = false;

        var hiddenConfig = new Configuration { ShowSpeakerName = false };

        // English input
        Assert.Equal("阿莉塞 (Alisaie)", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "Alisaie"));
        Assert.Equal("阿莉塞", TalkHandler.ResolveSpeakerName(store, chineseOnlyConfig, "Alisaie"));
        Assert.Equal(string.Empty, TalkHandler.ResolveSpeakerName(store, hiddenConfig, "Alisaie"));

        // Bilingual paged input
        Assert.Equal("阿莉塞 (Alisaie)", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "阿莉塞 (Alisaie)"));
        Assert.Equal("阿莉塞", TalkHandler.ResolveSpeakerName(store, chineseOnlyConfig, "阿莉塞 (Alisaie)"));

        // Chinese-only paged input (reverse lookup)
        Assert.Equal("阿莉塞 (Alisaie)", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "阿莉塞"));
        Assert.Equal("阿莉塞", TalkHandler.ResolveSpeakerName(store, chineseOnlyConfig, "阿莉塞"));

        // Ambiguous Chinese speaker fails open without guessing an English name
        Assert.Equal("衛兵", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "衛兵"));

        // Unknown English name stays English; masked name stays masked
        Assert.Equal("Stranger", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "Stranger"));
        Assert.Equal("???", TalkHandler.ResolveSpeakerName(store, bilingualConfig, "???"));
    }

    [Theory]
    [InlineData("我們按照你的要求進行了調查。", "我們按照你的要求進行了調查。")]
    [InlineData("第一行\n第二行", "第一行")]
    [InlineData("\n第二行", "(blank line first)")]
    [InlineData("", "(empty)")]
    [InlineData(null, "(empty)")]
    public void FirstLineOf_ReturnsTheFirstLine_ForLogs(string? text, string expected)
        => Assert.Equal(expected, TalkHandler.FirstLineOf(text));

    [Fact]
    public void FirstLineOf_ShortensALongFirstLine()
    {
        var line = new string('あ', 40);

        var first = TalkHandler.FirstLineOf($"{line}\nsecond");

        Assert.EndsWith("...", first);
        Assert.Equal(27, first.Length);
    }

    private static byte[] BuildEmphasizedText()
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.UTF8.GetBytes("You may use your workshop's "));
        AppendFormattingMacro(bytes, 0x48);
        bytes.AddRange(Encoding.UTF8.GetBytes("fabrication station"));
        AppendFormattingMacro(bytes, 0x49);
        bytes.AddRange(Encoding.UTF8.GetBytes(" to begin."));
        return bytes.ToArray();
    }

    private static void AppendFormattingMacro(List<byte> target, byte code)
    {
        target.Add(0x02); // payload start
        target.Add(code);
        target.Add(3);    // payload length 2, as a SeString integer
        target.Add(0x01);
        target.Add(0x01);
        target.Add(0x03); // payload end
    }
}
