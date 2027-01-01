using Sinophone.Native;

namespace Sinophone.Tests;

public class NativeProtectionTests
{
    [Fact]
    public void DefaultBlocksWebUrlAndTextCommandParamCaseInsensitively()
    {
        Assert.Contains("WebURL", NativeProtection.DefaultSheets);
        Assert.Contains("TextCommandParam", NativeProtection.DefaultSheets);
        Assert.Contains("World", NativeProtection.DefaultSheets);

        Assert.True(NativeProtection.Default.IsBlockedSheet("WebURL"));
        Assert.True(NativeProtection.Default.IsBlockedSheet("weburl"));
        Assert.True(NativeProtection.Default.BlocksSheet("TextCommandParam"));
        Assert.True(NativeProtection.Default.IsBlockedSheet("textcommandparam"));
        Assert.True(NativeProtection.Default.IsBlockedSheet("World"));
        Assert.True(NativeProtection.Default.IsBlockedSheet("world"));
        Assert.True(NativeProtection.Default.IsProtected("WebURL", 0));
        Assert.True(NativeProtection.Default.IsProtected("TextCommandParam", 5));
        Assert.True(NativeProtection.Default.IsProtected("World", 0));
        Assert.True(NativeProtection.Default.HasProtectedColumns("WebURL"));
        Assert.True(NativeProtection.Default.HasProtectedColumns("TextCommandParam"));
        Assert.True(NativeProtection.Default.HasProtectedColumns("World"));

        Assert.False(NativeProtection.Default.IsBlockedSheet("DefaultTalk"));
        Assert.False(NativeProtection.Default.IsBlockedSheet("CustomTalk"));
        Assert.False(NativeProtection.Default.IsBlockedSheet(string.Empty));
        Assert.False(NativeProtection.Default.HasProtectedColumns("DefaultTalk"));
        Assert.False(NativeProtection.Default.HasProtectedColumns(string.Empty));
    }

    [Fact]
    public void CustomTalkProtectsScriptColumnsWhileKeepingMainAndSubOptionsOpen()
    {
        Assert.True(NativeProtection.Default.HasProtectedColumns("CustomTalk"));
        Assert.False(NativeProtection.Default.IsBlockedSheet("CustomTalk"));

        Assert.False(NativeProtection.Default.IsProtected("CustomTalk", 0));
        Assert.False(NativeProtection.Default.IsProtected("CustomTalk", 1));
        for (var col = 2; col <= 32; col++)
            Assert.True(NativeProtection.Default.IsProtected("CustomTalk", col), $"CustomTalk col {col} should be protected.");

        Assert.False(NativeProtection.Default.IsProtected("CustomTalk", 33));
        Assert.False(NativeProtection.Default.IsProtected("CustomTalk", 64));
        Assert.False(NativeProtection.Default.IsProtected("CustomTalk", 65));
    }

    [Fact]
    public void QuestProtectsInternalIdAndScriptInstructionsWhileKeepingNameOpen()
    {
        Assert.True(NativeProtection.Default.HasProtectedColumns("Quest"));
        Assert.False(NativeProtection.Default.IsProtected("Quest", 0));
        Assert.True(NativeProtection.Default.IsProtected("Quest", 1));
        Assert.False(NativeProtection.Default.IsProtected("Quest", 2));
        Assert.False(NativeProtection.Default.IsProtected("Quest", 49));
        for (var col = 50; col <= 149; col++)
            Assert.True(NativeProtection.Default.IsProtected("Quest", col), $"Quest col {col} should be protected.");

        Assert.False(NativeProtection.Default.IsProtected("Quest", 150));
    }

    [Fact]
    public void TextCommandProtectsSlashCommandsWhileKeepingDescriptionOpen()
    {
        Assert.True(NativeProtection.Default.HasProtectedColumns("TextCommand"));
        Assert.True(NativeProtection.Default.IsProtected("TextCommand", 5));
        Assert.True(NativeProtection.Default.IsProtected("TextCommand", 6));
        Assert.False(NativeProtection.Default.IsProtected("TextCommand", 7));
        Assert.True(NativeProtection.Default.IsProtected("TextCommand", 8));
        Assert.True(NativeProtection.Default.IsProtected("TextCommand", 9));
    }

    [Theory]
    [InlineData("WarpLogic", 1, true)]
    [InlineData("WarpLogic", 3, true)]
    [InlineData("WarpLogic", 12, true)]
    [InlineData("WarpLogic", 23, false)]
    [InlineData("WarpLogic", 25, false)]
    [InlineData("Mount", 18, true)]
    [InlineData("Mount", 20, true)]
    [InlineData("Mount", 0, false)]
    [InlineData("QTE", 6, true)]
    [InlineData("QTE", 8, true)]
    [InlineData("ChatBubbleType", 2, true)]
    [InlineData("ChatBubbleType", 4, true)]
    [InlineData("LotteryExchangeShop", 129, true)]
    [InlineData("Perform", 0, true)]
    [InlineData("PerformGuideScore", 0, true)]
    [InlineData("Aetheryte", 17, true)]
    [InlineData("Hud", 1, true)]
    [InlineData("Hud", 2, true)]
    [InlineData("ConfigKey", 0, true)]
    [InlineData("ContentFinderCondition", 0, true)]
    [InlineData("ContentFinderCondition", 1, false)]
    [InlineData("ContentGauge", 4, true)]
    [InlineData("GroupPoseFrame", 2, true)]
    [InlineData("Snipe", 11, true)]
    [InlineData("Snipe", 14, true)]
    [InlineData("EventVfx", 2, true)]
    [InlineData("ClassJob", 1, true)]
    [InlineData("ClassJob", 30, true)]
    [InlineData("ClassJob", 0, false)]
    [InlineData("MKDSupportJob", 4, true)]
    [InlineData("MYCWarResultNotebook", 8, true)]
    [InlineData("FishParameter", 0, false)]
    [InlineData("FishParameter", 1, true)]
    [InlineData("FishParameter", 2, true)]
    [InlineData("FishParameter", 3, true)]
    public void VerifiedNonDisplayColumnsAreProtected(string sheet, int columnIndex, bool expectedProtected)
        => Assert.Equal(expectedProtected, NativeProtection.Default.IsProtected(sheet, columnIndex));

    [Fact]
    public void AllowedStringSlotsFor_ReturnsNullWhenAllSlotsOpenAndEmptyWhenBlocked()
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(12, [0, 4, 8], [(0, 1)], 1));

        // Unprotected sheet without requestedSlots -> null (all slots allowed).
        Assert.Null(NativeProtection.Default.AllowedStringSlotsFor("DefaultTalk", schema));

        // Unprotected sheet with requestedSlots covering every slot -> null.
        Assert.Null(NativeProtection.Default.AllowedStringSlotsFor("DefaultTalk", schema, new HashSet<int>([0, 1, 2])));

        // Blocked sheets -> empty set even when requestedSlots is passed.
        var webUrlSlots = NativeProtection.Default.AllowedStringSlotsFor("WebURL", schema);
        Assert.NotNull(webUrlSlots);
        Assert.Empty(webUrlSlots);

        var paramSlots = NativeProtection.Default.AllowedStringSlotsFor("TextCommandParam", schema, new HashSet<int>([0, 1]));
        Assert.NotNull(paramSlots);
        Assert.Empty(paramSlots);

        // Schema with zero string columns returns null for unprotected sheets and empty for blocked sheets.
        var noStrings = ExhSchema.Parse(NativeTestData.BuildExhWithColumns(8, [(6, 0), (3, 4)], [(0, 1)], 1));
        Assert.Null(NativeProtection.Default.AllowedStringSlotsFor("DefaultTalk", noStrings));
        var blockedNoStrings = NativeProtection.Default.AllowedStringSlotsFor("WebURL", noStrings);
        Assert.NotNull(blockedNoStrings);
        Assert.Empty(blockedNoStrings);
    }

    [Fact]
    public void AllowedStringSlotsFor_MapsProtectedExhColumnsToSlotIndicesAndIntersectsRequestedSlots()
    {
        // Build a CustomTalk-shaped schema where EXH cols 2..32 and 64..65 are strings, others are fixed uint8.
        var columns = new (ushort Kind, int Offset)[66];
        var nextStringOffset = 0;
        var nextByteOffset = 200;
        for (var i = 0; i < columns.Length; i++)
        {
            if ((i >= 2 && i <= 32) || i is 64 or 65)
            {
                columns[i] = (0, nextStringOffset);
                nextStringOffset += 4;
            }
            else
            {
                columns[i] = (3, nextByteOffset++);
            }
        }

        var customTalkSchema = ExhSchema.Parse(NativeTestData.BuildExhWithColumns(256, columns, [(0, 1)], 1));
        Assert.Equal(33, customTalkSchema.StringColumns.Length);
        Assert.Equal(64, customTalkSchema.StringColumns[31].Index);
        Assert.Equal(65, customTalkSchema.StringColumns[32].Index);

        var allowed = NativeProtection.Default.AllowedStringSlotsFor("CustomTalk", customTalkSchema);
        Assert.NotNull(allowed);
        Assert.Equal([31, 32], allowed.OrderBy(static slot => slot).ToArray());

        // Intersecting with requestedSlots keeps only open requested slots.
        var intersected = NativeProtection.Default.AllowedStringSlotsFor(
            "CustomTalk",
            customTalkSchema,
            new HashSet<int>([0, 15, 31]));
        Assert.NotNull(intersected);
        Assert.Equal([31], intersected.ToArray());

        // Requesting only protected slots produces an empty set.
        var onlyProtected = NativeProtection.Default.AllowedStringSlotsFor(
            "CustomTalk",
            customTalkSchema,
            new HashSet<int>([0, 1, 10]));
        Assert.NotNull(onlyProtected);
        Assert.Empty(onlyProtected);
    }

    [Fact]
    public void AllowedStringSlotsFor_LeavesTextCommandDescriptionSlotOpenAndBlocksAllPerformSlots()
    {
        // TextCommand: cols 0..4 fixed, cols 5..9 strings (slots 0..4); only col 7 (slot 2) is open.
        var textCmdSchema = ExhSchema.Parse(NativeTestData.BuildExhWithColumns(
            fixedSize: 32,
            columns:
            [
                (3, 20), (3, 21), (3, 22), (3, 23), (3, 24),
                (0, 0),  // col 5 (slot 0) protected
                (0, 4),  // col 6 (slot 1) protected
                (0, 8),  // col 7 (slot 2) open Description
                (0, 12), // col 8 (slot 3) protected
                (0, 16), // col 9 (slot 4) protected
            ],
            pages: [(0, 1)],
            1));

        var allowed = NativeProtection.Default.AllowedStringSlotsFor("TextCommand", textCmdSchema);
        Assert.NotNull(allowed);
        Assert.Equal([2], allowed.ToArray());

        // Perform has only string col 0, which is protected -> empty allowed set.
        var performSchema = ExhSchema.Parse(NativeTestData.BuildExh(8, [0], [(0, 1)], 1));
        var performAllowed = NativeProtection.Default.AllowedStringSlotsFor("Perform", performSchema);
        Assert.NotNull(performAllowed);
        Assert.Empty(performAllowed);
    }

    [Theory]
    [InlineData("TextCommandAlias")]
    [InlineData("textcommandextra")]
    [InlineData("TextCommandParam")]
    public void DefaultBlocksUnlistedTextCommandSheetsWhileKeepingAuditedTextCommandOpen(string sheet)
    {
        var schema = ExhSchema.Parse(NativeTestData.BuildExh(8, [0], [(0, 1)], 1));

        Assert.True(NativeProtection.Default.BlocksSheet(sheet));
        Assert.True(NativeProtection.Default.IsBlockedSheet(sheet));
        Assert.True(NativeProtection.Default.HasProtectedColumns(sheet));
        Assert.True(NativeProtection.Default.IsProtected(sheet, 0));

        var allowed = NativeProtection.Default.AllowedStringSlotsFor(sheet, schema);
        Assert.NotNull(allowed);
        Assert.Empty(allowed);

        // Audited TextCommand itself stays open on its description column.
        Assert.False(NativeProtection.Default.BlocksSheet("TextCommand"));
        Assert.False(NativeProtection.Default.IsProtected("TextCommand", 7));
    }

    [Fact]
    public void AllowedStringSlotsFor_FishParameterProtectsLureColumnsAndLeavesTextOpen()
    {
        // FishParameter: cols 0..3 are strings (Text, Unknown_70_1, Unknown_70_2, Unknown_70_3).
        var fishSchema = ExhSchema.Parse(NativeTestData.BuildExh(16, [0, 4, 8, 12], [(0, 1)], 1));

        var allowed = NativeProtection.Default.AllowedStringSlotsFor("FishParameter", fishSchema);
        Assert.NotNull(allowed);
        Assert.Equal([0], allowed.ToArray());
    }

    [Fact]
    public void CustomInstance_DoesNotBlockUnlistedTextCommandSheetsUnlessOptedIn()
    {
        var unblocked = new NativeProtection(protectedSheets: []);
        Assert.False(unblocked.IsBlockedSheet("TextCommandAlias"));
        Assert.False(unblocked.IsBlockedSheet("TextCommandParam"));

        var blocked = new NativeProtection(protectedSheets: [], blockUnlistedTextCommandSheets: true);
        Assert.True(blocked.IsBlockedSheet("TextCommandAlias"));
        Assert.True(blocked.IsBlockedSheet("TextCommandParam"));
        Assert.False(blocked.IsBlockedSheet("TextCommand"));
    }
}
