using Dalamud.Game.Text;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public class ChatLogRestorerTests
{
    [Theory]
    [InlineData(XivChatType.NPCDialogue, true)]
    [InlineData(XivChatType.NPCDialogueAnnouncements, true)]
    [InlineData(XivChatType.SystemMessage, true)]
    [InlineData(XivChatType.Say, false)]
    [InlineData(XivChatType.Shout, false)]
    [InlineData(XivChatType.Yell, false)]
    [InlineData(XivChatType.Party, false)]
    [InlineData(XivChatType.FreeCompany, false)]
    [InlineData(XivChatType.TellIncoming, false)]
    [InlineData(XivChatType.Echo, false)]
    [InlineData(XivChatType.Notice, false)]
    public void IsStoryMessage_OnlyMatchesNpcDialogueAndSystemChannels(XivChatType kind, bool expected)
        => Assert.Equal(expected, ChatLogRestorer.IsStoryMessage(kind));

    [Fact]
    public void FindReplacements_ResolvesMessageAndSenderIndependently()
    {
        var history = new ChatLogHistory();
        history.Remember("歡迎來到艾歐澤亞。", "Welcome to Eorzea.", limit: 16);
        history.Remember("阿爾菲諾", "Alphinaud", limit: 16);

        history.FindReplacements("歡迎來到艾歐澤亞。", "阿爾菲諾", out var bothMsg, out var bothSender);
        Assert.Equal("Welcome to Eorzea.", bothMsg);
        Assert.Equal("Alphinaud", bothSender);

        history.FindReplacements("歡迎來到艾歐澤亞。", "Unknown", out var msgOnly, out var noSender);
        Assert.Equal("Welcome to Eorzea.", msgOnly);
        Assert.Null(noSender);

        history.FindReplacements("Unmatched line", "阿爾菲諾", out var noMsg, out var senderOnly);
        Assert.Null(noMsg);
        Assert.Equal("Alphinaud", senderOnly);

        history.FindReplacements(null, "   ", out var nullMsg, out var blankSender);
        Assert.Null(nullMsg);
        Assert.Null(blankSender);
    }

    [Fact]
    public void FindReplacements_RespectsEvictionAndRecencyPromotion()
    {
        var history = new ChatLogHistory();
        history.Remember("台詞一", "Line one", limit: 3);
        history.Remember("台詞二", "Line two", limit: 3);
        history.Remember("台詞三", "Line three", limit: 3);

        // Re-remembering Line one promotes it to most-recent so Line two is evicted next.
        history.Remember("台詞一", "Line one", limit: 3);
        history.Remember("台詞四", "Line four", limit: 3);

        Assert.Equal(3, history.Count);
        history.FindReplacements("台詞一", "台詞二", out var kept, out var evicted);
        Assert.Equal("Line one", kept);
        Assert.Null(evicted);

        history.Clear();
        Assert.Equal(0, history.Count);
        history.FindReplacements("台詞一", "台詞四", out var afterClearMsg, out var afterClearSender);
        Assert.Null(afterClearMsg);
        Assert.Null(afterClearSender);
    }

    [Theory]
    [InlineData(0, false, XivChatType.Say, true)]
    [InlineData(0, false, XivChatType.NPCDialogue, true)]
    [InlineData(0, true, XivChatType.Say, true)]
    [InlineData(0, true, XivChatType.NPCDialogue, false)]
    [InlineData(0, true, XivChatType.SystemMessage, false)]
    [InlineData(1, false, XivChatType.Say, false)]
    [InlineData(1, false, XivChatType.NPCDialogue, false)]
    public void ShouldSkipEmptyHistory_SkipsWhenHistoryEmptyUnlessLoggingStoryMessage(
        int historyCount,
        bool debugLogEnabled,
        XivChatType kind,
        bool expected)
        => Assert.Equal(expected, ChatLogRestorer.ShouldSkipEmptyHistory(historyCount, debugLogEnabled, kind));
}
