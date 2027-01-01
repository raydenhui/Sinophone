using FFXIVClientStructs.FFXIV.Client.Game.Event;

using Sinophone.Data;
using Sinophone.Handlers;

namespace Sinophone.Tests;

/// <summary>
/// Covers the mapping from the game's event content id to the sheet row the Talk
/// window is showing. The unsafe reader itself is checked in game; this is the pure
/// decision it uses.
/// </summary>
public class TalkEventReaderTests
{
    [Theory]
    [InlineData(9, 590415, 591, "DefaultTalk", 590415u, "Text")]
    [InlineData(6, 393339, 123, "GuildleveAssignmentTalk", 123u, "Talk")]
    [InlineData(14, 917627, 123, "CraftLeveTalk", 123u, "Talk")]
    [InlineData(15, 983163, 123, "GimmickTalk", 123u, "Message")]
    [InlineData(16, 1048699, 123, "GimmickBill", 123u, "Text")]
    [InlineData(17, 1114235, 123, "GimmickTalk", 123u, "Message")]
    [InlineData(41, 2687099, 123, "GoldSaucerTalk", 123u, "Message")]
    public void TryGetRow_MapsTalkContentToSheet_WhenContentIsKnown(
        int contentId,
        uint eventId,
        ushort entryId,
        string sheet,
        uint rowId,
        string field)
    {
        var found = TalkEventSurfaces.TryGetRow(eventId, contentId, entryId, out var row);

        Assert.True(found);
        Assert.Equal(sheet, row.Sheet);
        Assert.Equal(rowId, row.RowId);
        Assert.Equal(field, row.Field);
        Assert.Equal(-1, row.Slot);
    }

    [Theory]
    [InlineData("cut_scene/060/VoiceMan_06005", 6005u)]
    [InlineData("cut_scene/060/VoiceMan_06005.cutscene", 6005u)]
    [InlineData("VoiceMan_06005", 6005u)]
    [InlineData("cut_scene/002/CS_00200", 200u)]
    [InlineData("", 0u)]
    [InlineData("cut_scene/060/NoNumberHere", 0u)]
    public void SceneNumberFromPath_ReadsTheSceneTheKeyCarries(string path, uint expected)
        => Assert.Equal(expected, TalkEventReader.SceneNumberFromPath(path));

    [Fact]
    public void CollectScriptTemplates_KeepsOneTemplatePerKey()
    {
        var lines = new[]
        {
            new LuaTextLine("TEXT_A_000_1", "live", 1, "first"),
            new LuaTextLine("text_a_000_1", "live", 1, "second"),
            new LuaTextLine(string.Empty, "live", 1, "no key"),
            new LuaTextLine("TEXT_B_000_1", "live", 1, string.Empty),
        };

        var templates = TalkEventReader.CollectScriptTemplates(lines, null);

        Assert.NotNull(templates);
        Assert.Single(templates!);
        Assert.Equal("first", templates!["TEXT_A_000_1"]);
    }

    [Theory]
    [InlineData(1)]   // Quest: dialogue comes from script text keys, not a sheet row.
    [InlineData(11)]  // CustomTalk: dialogue comes from script text keys.
    [InlineData(25)]  // ContentNpc: the row holds ContentTalk links, not the line.
    [InlineData(999)]
    public void TryGetRow_ReturnsFalse_WhenContentHasNoDirectRow(int contentId)
    {
        Assert.False(TalkEventSurfaces.TryGetRow((uint)(contentId << 16) | 123u, contentId, 123, out _));
    }

    [Fact]
    public void MapSelectionOptionRow_ReturnsNullForUnmappedContentWithoutThrowing()
    {
        Assert.Null(TalkEventReader.MapSelectionOptionRow(0x00010001u, (int)EventHandlerContent.Aetheryte, 1));
        Assert.Null(TalkEventReader.MapSelectionOptionRow(0x00010001u, 999, 1));
        var warp = TalkEventReader.MapSelectionOptionRow(0x00010001u, (int)EventHandlerContent.Warp, 1);
        Assert.NotNull(warp);
        Assert.Equal("Warp", warp!.Value.Sheet);
        var customTalk = TalkEventReader.MapSelectionOptionRow(0x000B0001u, (int)EventHandlerContent.CustomTalk, 1);
        Assert.NotNull(customTalk);
        Assert.Equal("CustomTalk", customTalk!.Value.Sheet);
    }

    [Fact]
    public void SelectChocoboTaxiStandId_IgnoresALineWithNoStand()
        => Assert.Null(TalkEventReader.SelectChocoboTaxiStandId(
            [Handler(EventHandlerContent.DefaultTalk, 590415)]));

    [Fact]
    public void SelectChocoboTaxiStandId_ReturnsTheOneStandRow()
    {
        var handlers = new[]
        {
            Handler(EventHandlerContent.DefaultTalk, 590415),
            Handler(EventHandlerContent.ChocoboTaxiStand, 0x120005),
        };

        Assert.Equal(0x120005u, TalkEventReader.SelectChocoboTaxiStandId(handlers));
    }

    [Theory]
    [InlineData(0x120000u, true)]  // First row of the stand sheet.
    [InlineData(0x12005Cu, true)]  // Last row of the stand sheet.
    [InlineData(0x12005Du, false)] // One past the table.
    [InlineData(590415u, false)]   // A DefaultTalk row, not a stand.
    public void SelectChocoboTaxiStandId_KeepsOnlyRowsInsideTheUnlockTable(uint eventId, bool found)
    {
        var handlers = new[] { Handler(EventHandlerContent.ChocoboTaxiStand, eventId) };

        Assert.Equal(found ? eventId : null, TalkEventReader.SelectChocoboTaxiStandId(handlers));
    }

    [Fact]
    public void SelectChocoboTaxiStandId_IgnoresTwoStands()
    {
        var handlers = new[]
        {
            Handler(EventHandlerContent.ChocoboTaxiStand, 0x120005),
            Handler(EventHandlerContent.ChocoboTaxiStand, 0x120006),
        };

        Assert.Null(TalkEventReader.SelectChocoboTaxiStandId(handlers));
    }

    [Fact]
    public void BuildCutsceneRowIndex_MapsTheJapaneseSubtitleToItsRow()
    {
        var index = TalkEventReader.BuildCutsceneRowIndex(
        [
            (0, "さてと……。"),
            (1, "俺だ、サンクレッドだ。\n伝えておきたいことがあってね。"),
            (2, "……ええ、わかりました。\n何か動きがあれば連絡しましょう。"),
        ]);

        Assert.Equal(0u, index[MacroNormalizer.NormalizeKey("さてと……。")]);
        Assert.Equal(1u, index[MacroNormalizer.NormalizeKey("俺だ、サンクレッドだ。\n伝えておきたいことがあってね。")]);
        Assert.Equal(2u, index[MacroNormalizer.NormalizeKey("……ええ、わかりました。\n何か動きがあれば連絡しましょう。")]);
    }

    [Fact]
    public void BuildCutsceneRowIndex_MarksADuplicateTextAsAmbiguous()
    {
        var index = TalkEventReader.BuildCutsceneRowIndex(
        [
            (0, "Same line."),
            (1, "Same line."),
        ]);

        Assert.Equal(uint.MaxValue, index["Same line."]);
    }

    [Fact]
    public void BuildCutsceneRowIndex_SkipsEmptyRows()
    {
        var index = TalkEventReader.BuildCutsceneRowIndex(
        [
            (0, string.Empty),
            (1, "  "),
        ]);

        Assert.Empty(index);
    }

    [Fact]
    public void TryMatchLuaText_RejectsEmptyAndNonIdentifiableAndMatchesExactLine()
    {
        Assert.False(TalkEventReader.TryMatchLuaText([], "hello", out var emptyTemplate));
        Assert.Equal(string.Empty, emptyTemplate);

        var matchingBytes = System.Text.Encoding.UTF8.GetBytes("Speak with Alphinaud.");
        Assert.False(TalkEventReader.TryMatchLuaText(matchingBytes, string.Empty, out _));
        Assert.True(TalkEventReader.TryMatchLuaText(matchingBytes, "Speak with Alphinaud.", out var matchedTemplate));
        Assert.NotEmpty(matchedTemplate);
        Assert.False(TalkEventReader.TryMatchLuaText(matchingBytes, "Speak with Alisaie.", out _));

        // A single conditional payload produces a lone wildcard that cannot identify a line.
        var conditionalOnly = new Lumina.Text.SeStringBuilder()
            .BeginMacro(Lumina.Text.Payloads.MacroCode.If)
            .AppendUIntExpression(1)
            .AppendStringExpression("Yes")
            .AppendStringExpression("No")
            .EndMacro()
            .ToArray();
        Assert.False(TalkEventReader.TryMatchLuaText(conditionalOnly, "Yes", out _));
    }

    [Fact]
    public void SelectCutsceneTask_PrefersFirstPathWithSceneNumberAndFallsBackToFirstNonEmptyPath()
    {
        Assert.Equal((string.Empty, 0u), TalkEventReader.SelectCutsceneTask([]));
        Assert.Equal(
            ("cut_scene/060/VoiceMan_06005", 6005u),
            TalkEventReader.SelectCutsceneTask(["", "cut_scene/060/NoNumber", "cut_scene/060/VoiceMan_06005", "cut_scene/060/VoiceMan_06006"]));
        Assert.Equal(
            ("cut_scene/060/NoNumber", 0u),
            TalkEventReader.SelectCutsceneTask(["", "cut_scene/060/NoNumber", "cut_scene/060/Other"]));
    }

    private static TalkHandlerSnapshot Handler(EventHandlerContent content, uint eventId)
        => new(eventId, (int)content, (ushort)(eventId & 0xFFFF), 0, string.Empty, null);
}
