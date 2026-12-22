using System.Text;
using Sinophone.Data;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class CodexLookupTests
{
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void TryResolveCodexText_ResolvesTitleSubtitleLoreBodyWrappedAndSoftHyphenLines()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["AkatsukiNoteString"] = new()
            {
                [1] = [Utf8("塔塔露")],
                [2] = [Utf8("塔塔露・塔露")],
                [3] = [NativeTestData.MacroBytes("拂曉血盟<br>資金管理人")],
                [4] = [NativeTestData.MacroBytes("　　擔任拂曉血盟接待員。<br><br>　　之後成為了資金管理人。")],
                [5] = [Utf8("拂曉血盟")],
                [77] = [Utf8("第一世界遭受了光之氾濫。")],
            },
        };

        var lookup = CodexLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRawSheets: null,
            akatsukiText:
            [
                (1u, "Tataru"),
                (2u, "Tataru Taru"),
                (3u, "Scion of the Seventh Dawn\nCoinkeeper"),
                (4u, "Though publicly known as the organization's receptionist.\n\nBorn to Ul'dahn merchants, the young Tataru worked hard."),
                (5u, "The Scions of the Seventh Dawn"),
                (77u, "The Warrior of Light and her companions journeyed to the First."),
                (77u, "The Warrior of Light and his companions journeyed to the First."),
            ]);

        Assert.Equal(7, lookup.EntryCount);

        Assert.True(lookup.TryResolveCodexText("Tataru", out var shortTitle));
        Assert.Equal("塔塔露", shortTitle);

        Assert.True(lookup.TryResolveCodexText("Tataru Taru", out var fullTitle));
        Assert.Equal("塔塔露・塔露", fullTitle);

        Assert.True(lookup.TryResolveCodexText("Scion of the Seventh Dawn\rCoinkeeper", out var subtitle));
        Assert.Equal("拂曉血盟\n資金管理人", subtitle);

        Assert.True(lookup.TryResolveCodexText(
            "Though publicly known as the organi-\rzation's receptionist.\r\rBorn to Ul'dahn merchants, the young Tataru worked hard.",
            out var body));
        Assert.Equal("擔任拂曉血盟接待員。\n\n　　之後成為了資金管理人。", body);

        Assert.True(lookup.TryResolveCodexText("The Warrior of Light and her companions journeyed to the First.", out var femaleBranch));
        Assert.Equal("第一世界遭受了光之氾濫。", femaleBranch);

        Assert.True(lookup.TryResolveCodexText("The Warrior of Light and his companions journeyed to the First.", out var maleBranch));
        Assert.Equal("第一世界遭受了光之氾濫。", maleBranch);
    }

    [Fact]
    public void TryResolveCodexText_HandlesUniqueEllipsisPrefixAndRejectsAmbiguousOrShortPrefixes()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["AkatsukiNoteString"] = new()
            {
                [5] = [Utf8("拂曉血盟")],
                [10] = [Utf8("薩雷安魔法大學")],
                [11] = [Utf8("薩雷安議會")],
            },
        };

        var lookup = CodexLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRawSheets: null,
            akatsukiText:
            [
                (5u, "The Scions of the Seventh Dawn"),
                (10u, "Sharlayan Studium"),
                (11u, "Sharlayan Forum"),
            ]);

        Assert.True(lookup.TryResolveCodexText("The Scions of the Seventh...", out var asciiEllipsis));
        Assert.Equal("拂曉血盟", asciiEllipsis);

        Assert.True(lookup.TryResolveCodexText("The Scions of the Seventh…", out var unicodeEllipsis));
        Assert.Equal("拂曉血盟", unicodeEllipsis);

        // Ambiguous prefix matches two distinct Chinese titles -> must fail open.
        Assert.False(lookup.TryResolveCodexText("Sharlayan ...", out _));

        // Short prefix (< 8 chars) -> must fail open.
        Assert.False(lookup.TryResolveCodexText("The Sc...", out _));
    }

    [Fact]
    public void Build_UsesNonProtectedMycSlotsAndFallbackOpenCcConversionAcrossSheets()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["MYCWarResultNotebook"] = new()
            {
                // Slot 0 (col 8) is protected NameJP; slot 1 (col 9) is Name; slot 2 (col 10) is Description.
                [1] = [Utf8("バイシャーエン・ウルガッシュ"), Utf8("拜沙延・烏爾加修"), Utf8("博茲雅反抗軍領袖。")],
            },
            ["VVDNotebookContents"] = new()
            {
                [1] = [Utf8("希爾基侍奉的對象"), Utf8("令人驚訝的發現。")],
            },
            ["WeeklyBingoText"] = new()
            {
                [1] = [Utf8("迷宮（1～49級）")],
            },
        };

        var fallbackRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["VVDNotebookSeries"] = new()
            {
                [1] = [Utf8("希拉狄哈水道勘查记录")],
            },
            ["MKDLore"] = new()
            {
                [1] = [Utf8("凯滕拉姆"), Utf8("第六星历的冒险者。")],
            },
            ["QuestRedoChapterUI"] = new()
            {
                [1] = [Utf8("重生之境 第一部"), Utf8("第一部"), Utf8("艾欧泽亚的故事。")],
            },
            ["QuestRedoChapterUICategory"] = new()
            {
                [1] = [Utf8("苍穹之禁城")],
            },
            ["QuestRedoChapterUITab"] = new()
            {
                [1] = [Utf8("主线任务")],
            },
            ["RelicNoteCategory"] = new()
            {
                [1] = [Utf8("讨伐")],
            },
        };

        var lookup = CodexLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRaw,
            mycNames: [(1u, "Bajsaljen Ulgasch")],
            mycDescs: [(1u, "A native of Bozja.")],
            vvdNames: [(1u, "Whom the Silkie Serves")],
            vvdDescs: [(1u, "What a surprise.")],
            vvdSeries: [(1u, "Sil'dih Survey Record")],
            mkdNames: [(1u, "Ketenramm Blaufystsyn")],
            mkdDescs: [(1u, "In the year 1497.")],
            weeklyBingoText: [(1u, "Dungeons (Lv. 1-49)")],
            questRedoChapterNames: [(1u, "A Realm Reborn - Part 1")],
            questRedoChapterParts: [(1u, "Part 1")],
            questRedoTransients: [(1u, "Eorzea—a realm embraced by gods.")],
            questRedoCategories: [(1u, "Heavensward")],
            questRedoTabs: [(1u, "Main Scenario")],
            relicNoteCategories: [(1u, "Enemies")]);

        Assert.True(lookup.TryResolveCodexText("Bajsaljen Ulgasch", out var mycName));
        Assert.Equal("拜沙延・烏爾加修", mycName);
        Assert.DoesNotContain("バイシャーエン", mycName);

        Assert.True(lookup.TryResolveCodexText("A native of Bozja.", out var mycDesc));
        Assert.Equal("博茲雅反抗軍領袖。", mycDesc);

        Assert.True(lookup.TryResolveCodexText("Whom the Silkie Serves", out var vvdName));
        Assert.Equal("希爾基侍奉的對象", vvdName);

        Assert.True(lookup.TryResolveCodexText("Dungeons (Lv. 1-49)", out var bingo));
        Assert.Equal("迷宮（1～49級）", bingo);

        // Fallback simplified rows converted to traditional.
        Assert.True(lookup.TryResolveCodexText("Sil'dih Survey Record", out var series));
        Assert.Contains("記錄", series);

        Assert.True(lookup.TryResolveCodexText("Ketenramm Blaufystsyn", out var mkdName));
        Assert.Equal("凱滕拉姆", mkdName);

        Assert.True(lookup.TryResolveCodexText("Main Scenario", out var tab));
        Assert.Equal("主線任務", tab);

        Assert.True(lookup.TryResolveCodexText("Heavensward", out var category));
        Assert.Equal("蒼穹之禁城", category);

        Assert.True(lookup.TryResolveCodexText("Enemies", out var relic));
        Assert.Equal("討伐", relic);
    }

    [Fact]
    public void Build_PairsChineseConditionalBranchesWithEnglishBranchesAndFallsBackOnMismatch()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["AkatsukiNoteString"] = new()
            {
                // 2 Chinese branches match 2 English branches (female / male).
                [10] = [NativeTestData.MacroBytes("光之戰士與<ifpcgender(她,他)>的同伴一同前往第一世界。")],
                // 3 Chinese branches vs 2 English branches -> fall back to default display text.
                [11] = [NativeTestData.MacroBytes("前往<ifpcgender(她,他)>所守護的<ifpcgender(大地,天空)>。")],
            },
        };

        var lookup = CodexLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRawSheets: null,
            akatsukiText:
            [
                (10u, "The Warrior of Light and her companions journeyed to the First."),
                (10u, "The Warrior of Light and his companions journeyed to the First."),
                (11u, "She walked the path ahead."),
                (11u, "He walked the path ahead."),
            ]);

        Assert.True(lookup.TryResolveCodexText("The Warrior of Light and her companions journeyed to the First.", out var female));
        Assert.Equal("光之戰士與她的同伴一同前往第一世界。", female);

        Assert.True(lookup.TryResolveCodexText("The Warrior of Light and his companions journeyed to the First.", out var male));
        Assert.Equal("光之戰士與他的同伴一同前往第一世界。", male);

        Assert.True(lookup.TryResolveCodexText("She walked the path ahead.", out var mismatchedFemale));
        Assert.True(lookup.TryResolveCodexText("He walked the path ahead.", out var mismatchedMale));
        Assert.Equal(mismatchedFemale, mismatchedMale);
    }
}
