using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.NativeUi;

using GameNpcYell = FFXIVClientStructs.FFXIV.Client.Game.UI.NpcYell;

namespace Sinophone.IntegrationTests;

/// <summary>
/// Tests the decision ChatBubbleHandler makes for one bubble line, wired to the real
/// fixture store. The hook and the live nodes need a live game and the in-game checklist;
/// the background fit is pure geometry and is covered by <c>BubbleGeometryTests</c> and
/// <c>BubbleLayoutTests</c>.
/// </summary>
[Collection("NativeUiRuntime")]
public class ChatBubbleHandlerTests
{
    private static readonly Configuration Enabled = Legacy(new Configuration { ShowInChatBubbles = true });

    private static Configuration Legacy(Configuration configuration)
    {
        ConfigurationMigration.SyncLegacySurfaceSettings(configuration);
        return configuration;
    }

    private static (string English, string Chinese) FirstDialogue()
    {
        var row = FixtureData.Current.Rows.First(r => r.Sheet == "DefaultTalk");
        var chinese = row.Tc;
        return (row.English, MacroNormalizer.CleanForDisplay(chinese));
    }

    [Fact]
    public void Resolve_ReturnsTranslation_ForAKnownBubbleLine()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);
        var (english, chinese) = FirstDialogue();

        var content = ChatBubbleHandler.Resolve(store, Enabled, english);

        Assert.Equal(chinese, content);
    }

    [Fact]
    public void Resolve_ReturnsNull_WhenTheSettingIsOff()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);
        var (english, _) = FirstDialogue();

        Assert.Null(ChatBubbleHandler.Resolve(store, Legacy(new Configuration()), english));
    }

    [Fact]
    public void Resolve_ReturnsNull_WhenAPageOwnsBubbles()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);
        var (english, _) = FirstDialogue();
        var configuration = Legacy(new Configuration
        {
            NativeUiEnabled = true,
            NativeChatBubbles = true,
            ShowInChatBubbles = true,
        });

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.ChatBubbles]);
        try
        {
            Assert.Null(ChatBubbleHandler.Resolve(store, configuration, english));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }

    [Fact]
    public void Resolve_ReturnsNull_WhenThePluginIsDisabled()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);
        var (english, _) = FirstDialogue();
        var configuration = Legacy(new Configuration { ShowInChatBubbles = true, Enabled = false });

        Assert.Null(ChatBubbleHandler.Resolve(store, configuration, english));
    }

    [Fact]
    public void Resolve_ReturnsNull_ForAnUnknownLine()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);

        Assert.Null(ChatBubbleHandler.Resolve(store, Enabled, "This bubble is not in the sheets."));
    }

    [Fact]
    public void Resolve_ReturnsNull_ForBlankText()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);

        Assert.Null(ChatBubbleHandler.Resolve(store, Enabled, null));
        Assert.Null(ChatBubbleHandler.Resolve(store, Enabled, "   "));
    }

    [Fact]
    public void Resolve_UsesTheRowId_WhenTheGameExposesIt()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);
        var row = FixtureData.Current.Rows.First(r => r.Sheet == "DefaultTalk");
        var expected = MacroNormalizer.CleanForDisplay(row.Tc);

        // The row says one line, the text says another. The id wins, which is what the
        // NpcYell row does for a yell whose English text is shared.
        var context = new DialogueContext(new DialogueRowId("DefaultTalk", row.RowId, "Text", 0));
        var content = ChatBubbleHandler.Resolve(store, Enabled, "A different line entirely.", context);

        Assert.Equal(expected, content);
    }

    [Theory]
    [InlineData(2u, true)]
    [InlineData(4u, false)]
    [InlineData(6u, true)]
    [InlineData(0u, false)]
    [InlineData(1u, false)]
    public void ShowsAsBubble_UsesTheShowBalloonFlag(uint outputType, bool expected)
        => Assert.Equal(expected, ChatBubbleHandler.ShowsAsBubble((GameNpcYell.NpcYellOutputFlags)outputType));
}
