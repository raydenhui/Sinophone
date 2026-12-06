using System.Text;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.Tests;

public class RawExdTranslationLoaderTests
{
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] MacroBytes(string macro) => NativeTestData.MacroBytes(macro);

    [Fact]
    public void BuildArtifact_MapsWarpSlot1AndItemSlot3AndAddonTemplates()
    {
        var sheetsData = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Warp"] = new()
            {
                [10] = [Utf8("前往花蜜棧橋"), Utf8("要乘船前往花蜜棧橋嗎？")],
            },
            ["Item"] = new()
            {
                [1] = [Utf8("金幣"), Utf8("幣"), Utf8("艾歐澤亞通用貨幣。"), Utf8("Gil")],
                [2] = [Utf8("高級治療藥"), Utf8(""), Utf8("立即恢復一定體力。"), Utf8("高級治療藥")],
            },
            ["Addon"] = new()
            {
                [17] = [MacroBytes("<kilo(lnum1,\\,)>\uE049")],
            },
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["Warp", "Item", "Addon"],
            sheet => sheetsData.GetValueOrDefault(sheet),
            _ => null,
            "en",
            "TC",
            "2026.11.05");

        Assert.Equal("TC", artifact.Language);
        Assert.Equal("2026.11.05", artifact.GameVersion);
        Assert.Equal("要乘船前往花蜜棧橋嗎？", artifact.Sheets["Warp"]["10"]["Question"][0]);
        Assert.Equal("高級治療藥", artifact.Sheets["Item"]["2"]["Name"][0]);
        Assert.Equal("<Format(IntegerParameter(1),FF022C)/>\uE049", artifact.Sheets["Addon"]["17"]["Text"][0]);
        Assert.True(artifact.AddonTemplates.TryGetValue("17", out var macro));
        Assert.Contains("kilo(", macro, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArtifact_PairsScriptRowsByKeyAndFiltersQuestJournalEntries()
    {
        var exh = NativeTestData.BuildExh(8, [0, 4], [(1, 3)], 1);
        var exd = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_SEQ_10", "Journal objective"), 0),
            (2u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_TODO_20", "Todo line"), 0),
            (3u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_QIB_30", "Unused QIB"), 0),
            (4u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_SYSTEM_40", "Examine the console."), 0),
            (5u, NativeTestData.BuildPayload(8, [0, 4], "TEXT_Q_001_NPC_50", "Welcome back!"), 0),
        ]);

        // Reorder localized rows slightly and include all five keys.
        var questRows = new Dictionary<uint, byte[][]>
        {
            [1] = [Utf8("TEXT_Q_001_SEQ_10"), Utf8("任務步驟")],
            [2] = [Utf8("TEXT_Q_001_TODO_20"), Utf8("任務目標")],
            [3] = [Utf8("TEXT_Q_001_QIB_30"), Utf8("廢棄文字")],
            [4] = [Utf8("TEXT_Q_001_SYSTEM_40"), Utf8("調查了操作台。")],
            [10] = [Utf8("TEXT_Q_001_NPC_50"), MacroBytes("歡迎回來，<pcname(gstr1)>！")],
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["quest/000/Example_00001"],
            sheet => sheet == "quest/000/Example_00001" ? questRows : null,
            path => path switch
            {
                "exd/quest/000/Example_00001.exh" => exh,
                "exd/quest/000/Example_00001_1_en.exd" => exd,
                _ => null,
            },
            "en",
            "TC",
            "2026.11.05");

        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_001_SEQ_10"));
        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_001_TODO_20"));
        Assert.False(artifact.Scripts.ContainsKey("TEXT_Q_001_QIB_30"));
        Assert.True(artifact.Scripts.TryGetValue("TEXT_Q_001_SYSTEM_40", out var sys));
        Assert.Equal("Examine the console.", sys.English);
        Assert.Equal("調查了操作台。", sys.Text);

        Assert.True(artifact.Scripts.TryGetValue("TEXT_Q_001_NPC_50", out var npc));
        Assert.Equal("Welcome back!", npc.English);
        Assert.Equal("歡迎回來，<Highlight>ObjectParameter(1)</Highlight>！", npc.Text);
    }

    [Fact]
    public void BuildArtifact_ExtractsMultiBranchEnglishAndTemplateFromScriptSeStrings()
    {
        var exh = NativeTestData.BuildExh(8, [0, 4], [(1, 1)], 1);
        var maleFemaleBytes = MacroBytes("Hello, <if(gnum4,madam,sir)>!");
        var keyBytes = Utf8("TEXT_CUTSCENE_01");

        // Build custom row payload manually because BuildPayload expects UTF-8 string.
        var fixedPayload = new byte[8 + keyBytes.Length + 1 + maleFemaleBytes.Length + 1];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(fixedPayload.AsSpan(0), 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(fixedPayload.AsSpan(4), (uint)(keyBytes.Length + 1));
        keyBytes.CopyTo(fixedPayload, 8);
        maleFemaleBytes.CopyTo(fixedPayload, 8 + keyBytes.Length + 1);

        var exd = NativeTestData.BuildExd([(1u, fixedPayload, 0)]);
        var rows = new Dictionary<uint, byte[][]>
        {
            [1] = [keyBytes, Utf8("你好！")],
        };

        var artifact = RawExdTranslationLoader.BuildArtifact(
            ["cut_scene/060/VoiceMan_06000"],
            _ => rows,
            path => path switch
            {
                "exd/cut_scene/060/VoiceMan_06000.exh" => exh,
                "exd/cut_scene/060/VoiceMan_06000_1_en.exd" => exd,
                _ => null,
            },
            "en",
            "TC",
            "2026.11.05");

        var entry = Assert.Contains("TEXT_CUTSCENE_01", artifact.Scripts);
        Assert.NotNull(entry.EnglishVariants);
        Assert.Contains("Hello, madam!", entry.EnglishVariants);
        Assert.Contains("Hello, sir!", entry.EnglishVariants);
        Assert.NotNull(entry.Template);
        Assert.Contains("Hello,", entry.Template);
    }
}
