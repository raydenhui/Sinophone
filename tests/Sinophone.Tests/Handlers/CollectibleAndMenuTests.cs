using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Unit, synthetic-SqPack, gating, safety-guard, and allocated unmanaged ATK-node tests for
/// Milestone 8 (<see cref="CollectibleLookup"/>, <see cref="MenuLookup"/>,
/// <see cref="CollectibleTextPolicy"/>, <see cref="CollectibleHandler"/>,
/// <see cref="MenuChromeTextPolicy"/>, and <see cref="MenuChromeHandler"/>).
/// </summary>
[Collection("NativeUiRuntime")]
public sealed unsafe class CollectibleAndMenuTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();
    private int _setTextCalls;
    private int _resizeCalls;

    public void Dispose()
    {
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        _atk.Dispose();
    }

    [Fact]
    public void CollectibleLookup_SyntheticSqPack_IndexesAllCollectibleSheetsWithFallbackOpenCcAndFutureIds()
    {
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100_000)], 1);
        var twoColExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100_000)], 1);
        var threeColExh = NativeTestData.BuildExh(12, [0, 4, 8], [(0, 100_000)], 1);
        var fiveColExh = NativeTestData.BuildExh(20, [0, 4, 8, 12, 16], [(0, 100_000)], 1);

        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        // Companion (0=Singular, 1=Plural)
        primaryFiles["exd/Companion.exh"] = twoColExh;
        primaryFiles["exd/Companion_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (305u, NativeTestData.BuildPayload(8, [0, 4], "迷你巴哈姆特", "迷你巴哈姆特們"), 0),
            (306u, NativeTestData.BuildPayload(8, [0, 4], "", ""), 0),
            (307u, NativeTestData.BuildPayload(8, [0, 4], "_rsv_307_-1_7_0_0_S", ""), 0),
            (95_001u, NativeTestData.BuildPayload(8, [0, 4], "未來版本寵物", ""), 0),
        ]);
        fallbackFiles["exd/Companion.exh"] = twoColExh;
        fallbackFiles["exd/Companion_0_chs.exd"] = NativeTestData.BuildExd(
        [
            (306u, NativeTestData.BuildPayload(8, [0, 4], "后备发条宠", ""), 0),
            (95_002u, NativeTestData.BuildPayload(8, [0, 4], "仅简体新宠物", ""), 0),
        ]);

        // CompanionTransient (0=Desc, 1=DescEnh, 2=Tooltip, 3=SpName, 4=SpDesc)
        primaryFiles["exd/CompanionTransient.exh"] = fiveColExh;
        primaryFiles["exd/CompanionTransient_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (305u, NativeTestData.BuildPayload(20, [0, 4, 8, 12, 16],
                "以蠻神為原型打造的發條人偶。",
                "召喚迷你巴哈姆特。\n據說連翅膀都能拍動。",
                "小小蠻神，大大威嚴。",
                "迷你億萬核爆",
                "對範圍內敵人造成傷害。"), 0),
        ]);

        // CompanionMove, Pet, MinionRace, MinionSkillType (all slot 0)
        primaryFiles["exd/CompanionMove.exh"] = singleColExh;
        primaryFiles["exd/CompanionMove_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(4, [0], "跟隨"), 0),
        ]);
        primaryFiles["exd/Pet.exh"] = singleColExh;
        primaryFiles["exd/Pet_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(4, [0], "綠寶石獸"), 0),
        ]);
        primaryFiles["exd/MinionRace.exh"] = singleColExh;
        primaryFiles["exd/MinionRace_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (2u, NativeTestData.BuildPayload(4, [0], "人偶"), 0),
        ]);
        primaryFiles["exd/MinionSkillType.exh"] = singleColExh;
        primaryFiles["exd/MinionSkillType_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (3u, NativeTestData.BuildPayload(4, [0], "強化"), 0),
        ]);

        // Mount & MountTransient
        primaryFiles["exd/Mount.exh"] = twoColExh;
        primaryFiles["exd/Mount_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "專屬陸行鳥", "專屬陸行鳥們"), 0),
            (96_001u, NativeTestData.BuildPayload(8, [0, 4], "未來版本坐騎", ""), 0),
        ]);
        primaryFiles["exd/MountTransient.exh"] = threeColExh;
        primaryFiles["exd/MountTransient_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(12, [0, 4, 8],
                "召喚你的專屬陸行鳥。",
                "大國防聯軍配發的可靠夥伴。",
                "可靠的旅伴！"), 0),
        ]);

        // Ornament & OrnamentTransient
        primaryFiles["exd/Ornament.exh"] = twoColExh;
        primaryFiles["exd/Ornament_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(8, [0, 4], "陽傘", "陽傘"), 0),
        ]);
        primaryFiles["exd/OrnamentTransient.exh"] = singleColExh;
        primaryFiles["exd/OrnamentTransient_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (10u, NativeTestData.BuildPayload(4, [0], "撐起一把雅緻的陽傘。"), 0),
        ]);

        // Title (0=Masculine, 1=Feminine)
        primaryFiles["exd/Title.exh"] = twoColExh;
        primaryFiles["exd/Title_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (50u, NativeTestData.BuildPayload(8, [0, 4], "傳說之人", "傳說之人"), 0),
            (51u, NativeTestData.BuildPayload(8, [0, 4], "拾荒男爵", "拾荒女爵"), 0),
        ]);

        // Race, Tribe, GuardianDeity, OnlineStatus
        primaryFiles["exd/Race.exh"] = twoColExh;
        primaryFiles["exd/Race_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "人族", "人族"), 0),
        ]);
        primaryFiles["exd/Tribe.exh"] = twoColExh;
        primaryFiles["exd/Tribe_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "中原之民", "中原之民"), 0),
        ]);
        primaryFiles["exd/GuardianDeity.exh"] = twoColExh;
        primaryFiles["exd/GuardianDeity_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "戰神哈羅妮", "掌管冰河與戰爭的女神。"), 0),
        ]);
        primaryFiles["exd/OnlineStatus.exh"] = singleColExh;
        primaryFiles["exd/OnlineStatus_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (17u, NativeTestData.BuildPayload(4, [0], "離開"), 0),
        ]);

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var fallbackSource = new NativeRawPageSource(p => fallbackFiles.GetValueOrDefault(p), "chs");
        var primaryRaw = NativeSurfaceLookup.ReadRawActionSheets(primarySource);
        var fallbackRaw = NativeSurfaceLookup.ReadRawActionSheets(fallbackSource);

        Assert.NotNull(primaryRaw);
        Assert.NotNull(fallbackRaw);
        foreach (var sheet in CollectibleLookup.CollectibleSheetNames)
            Assert.Contains(sheet, primaryRaw.Keys);

        var lookup = CollectibleLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRaw,
            englishCompanions:
            [
                (305u, "Wind-up Bahamut", "wind-up Bahamuts"),
                (306u, "Fallback Wind-up", ""),
                (307u, "Reserved Minion", ""),
                (95_001u, "Future Minion", ""),
                (95_002u, "Chs Only Minion", ""),
            ],
            englishCompanionTransients:
            [
                (305u, "A clockwork primal.", "Summon your Wind-up Bahamut.", "Tiny primal, big energy.", "Mini Megaflare", "Deals area damage."),
            ],
            englishCompanionMoves: [(1u, "Obedient")],
            englishPets: [(1u, "Emerald Carbuncle")],
            englishMinionRaces: [(2u, "Poppet")],
            englishMinionSkillTypes: [(3u, "Enhancement")],
            englishMounts: [(1u, "Company Chocobo", "company chocobos"), (96_001u, "Future Mount", "")],
            englishMountTransients: [(1u, "Summon your company chocobo.", "Issued by your Grand Company.", "A trusty steed!")],
            englishOrnaments: [(10u, "Parasol", "parasols")],
            englishOrnamentTransients: [(10u, "Hold an elegant parasol.")],
            englishTitles: [(50u, "The Legend", "The Legend"), (51u, "Lord of the Fetch", "Lady of the Fetch")],
            englishRaces: [(1u, "Hyur", "Hyur")],
            englishTribes: [(1u, "Midlander", "Midlander")],
            englishGuardianDeities: [(1u, "Halone, the Fury", "Goddess of glaciers and war.")],
            englishOnlineStatuses: [(17u, "Away from Keyboard")]);

        // Companions: ID, fallback S->T, reserved skip, future-patch IDs, transient detail & minion labels.
        Assert.True(lookup.TryResolveCompanionById(305u, out var bahamut, out var bahamutEn));
        Assert.Equal("迷你巴哈姆特", bahamut);
        Assert.Equal("Wind-up Bahamut", bahamutEn);

        Assert.True(lookup.TryResolveCompanionById(306u, out var fallbackMinion, out _));
        Assert.Equal("後備發條寵", fallbackMinion);

        Assert.False(lookup.TryResolveCompanionById(307u, out _, out _));

        Assert.True(lookup.TryResolveCompanionById(95_001u, out var futureMinion, out _));
        Assert.Equal("未來版本寵物", futureMinion);
        Assert.True(lookup.TryResolveCompanionById(95_002u, out var chsOnlyMinion, out _));
        Assert.Equal("僅簡體新寵物", chsOnlyMinion);

        Assert.True(lookup.TryResolveCompanionDetailById(305u, out var detail));
        Assert.Equal("小小蠻神，大大威嚴。", detail.Tooltip);
        Assert.Equal("迷你億萬核爆", detail.SpecialActionName);

        Assert.True(lookup.TryResolveMinionTextByEnglish("Obedient", out var behaviorCn));
        Assert.Equal("跟隨", behaviorCn);
        Assert.True(lookup.TryResolveMinionTextByEnglish("Poppet", out var raceCn));
        Assert.Equal("人偶", raceCn);
        Assert.True(lookup.TryResolveMinionTextByEnglish("Emerald Carbuncle", out var petCn));
        Assert.Equal("綠寶石獸", petCn);
        Assert.True(lookup.TryResolveMinionTextByEnglish("Enhancement", out var skillCn));
        Assert.Equal("強化", skillCn);

        // Mounts, Ornaments, Titles (masculine + feminine), Race/Tribe/Deity/OnlineStatus.
        Assert.True(lookup.TryResolveMountById(1u, out var chocobo, out _));
        Assert.Equal("專屬陸行鳥", chocobo);
        Assert.True(lookup.TryResolveMountById(96_001u, out var futureMount, out _));
        Assert.Equal("未來版本坐騎", futureMount);
        Assert.True(lookup.TryResolveMountDetailById(1u, out var mountDetail));
        Assert.Equal("可靠的旅伴！", mountDetail.Tooltip);

        Assert.True(lookup.TryResolveOrnamentById(10u, out var parasol, out var parasolDesc));
        Assert.Equal("陽傘", parasol);
        Assert.Equal("撐起一把雅緻的陽傘。", parasolDesc);

        Assert.True(lookup.TryResolveTitleByEnglish("Lord of the Fetch", out var mascTitle));
        Assert.Equal("拾荒男爵", mascTitle);
        Assert.True(lookup.TryResolveTitleByEnglish("Lady of the Fetch", out var femTitle));
        Assert.Equal("拾荒女爵", femTitle);

        Assert.True(lookup.TryResolveCharacterCollectibleByEnglish("Hyur", out var hyurCn));
        Assert.Equal("人族", hyurCn);
        Assert.True(lookup.TryResolveCharacterCollectibleByEnglish("Midlander", out var midlanderCn));
        Assert.Equal("中原之民", midlanderCn);
        Assert.True(lookup.TryResolveCharacterCollectibleByEnglish("Halone, the Fury", out var deityCn));
        Assert.Equal("戰神哈羅妮", deityCn);
        Assert.True(lookup.TryResolveCharacterCollectibleByEnglish("Away from Keyboard", out var afkCn));
        Assert.Equal("離開", afkCn);

        // Output conversion (T -> S) works across all collectible sheets.
        var simplified = CollectibleLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.TraditionalToSimplified,
            primaryRaw,
            fallbackRaw,
            englishCompanions: [(305u, "Wind-up Bahamut", "")],
            englishMounts: [(1u, "Company Chocobo", "")]);
        Assert.True(simplified.TryResolveCompanionById(305u, out var simpMinion, out _));
        Assert.Equal("迷你巴哈姆特", simpMinion);
        Assert.True(simplified.TryResolveMountById(1u, out var simpMount, out _));
        Assert.Equal("专属陆行鸟", simpMount);
    }

    [Fact]
    public void MenuLookup_SyntheticSqPack_IndexesStaticLabelsAndFiltersDynamicMacroAddonRows()
    {
        var singleColExh = NativeTestData.BuildExh(4, [0], [(0, 100_000)], 1);
        var twoColExh = NativeTestData.BuildExh(8, [0, 4], [(0, 100_000)], 1);
        var threeColExh = NativeTestData.BuildExh(12, [0, 4, 8], [(0, 100_000)], 1);
        var fourColExh = NativeTestData.BuildExh(16, [0, 4, 8, 12], [(0, 100_000)], 1);

        var primaryFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var fallbackFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        // Binary SeString containing MacroCode.If (0x08) to verify binary runtime macro rejection.
        byte[] binaryMacroBytes = [0x02, 0x08, 0x01, 0x03, .. Encoding.UTF8.GetBytes("動態標籤")];

        primaryFiles["exd/Addon.exh"] = singleColExh;
        primaryFiles["exd/Addon_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (100u, NativeTestData.BuildPayload(4, [0], "角色屬性"), 0),
            (101u, NativeTestData.BuildPayload(4, [0], "等級 <IntegerParameter(1)/>"), 0),
            (102u, NativeTestData.BuildPayload(4, [0], "<Format(IntegerParameter(1),0)/> 經驗值"), 0),
            (103u, NativeTestData.BuildPayload(4, [0], "<If(Equal(IntegerParameter(1),0))>開<Else/>關</If>"), 0),
            (104u, NativeTestData.BuildPayload(4, [0], "單"), 0),
            (105u, NativeTestData.BuildPayload(4, [0], "純數字"), 0),
            (106u, NativeTestData.BuildPayloadBytes(4, [0], binaryMacroBytes), 0),
            (99_001u, NativeTestData.BuildPayload(4, [0], ""), 0),
        ]);
        fallbackFiles["exd/Addon.exh"] = singleColExh;
        fallbackFiles["exd/Addon_0_chs.exd"] = NativeTestData.BuildExd(
        [
            (99_001u, NativeTestData.BuildPayload(4, [0], "未来设置标签"), 0),
        ]);

        primaryFiles["exd/MainCommand.exh"] = twoColExh;
        primaryFiles["exd/MainCommand_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "角色", "開啟角色視窗。"), 0),
        ]);
        primaryFiles["exd/MainCommandCategory.exh"] = singleColExh;
        primaryFiles["exd/MainCommandCategory_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(4, [0], "系統"), 0),
        ]);
        primaryFiles["exd/ConfigKey.exh"] = twoColExh;
        primaryFiles["exd/ConfigKey_0_tc.exd"] = NativeTestData.BuildExd(
        [
            // Real ConfigKey.exh layout: slot 0 = internal ASCII Label, slot 1 = display Text.
            (10u, NativeTestData.BuildPayload(8, [0, 4], "MOVE_FORE", "顯示設定"), 0),
            (11u, NativeTestData.BuildPayload(8, [0, 4], "SCREEN_RES", "畫面解析度"), 0),
        ]);
        primaryFiles["exd/ClassJob.exh"] = fourColExh;
        primaryFiles["exd/ClassJob_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (19u, NativeTestData.BuildPayload(16, [0, 4, 8, 12], "騎士", "PLD", "騎士", "Paladin"), 0),
        ]);
        primaryFiles["exd/BaseParam.exh"] = twoColExh;
        primaryFiles["exd/BaseParam_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(8, [0, 4], "力量", "影響物理攻擊威力。"), 0),
            (27u, NativeTestData.BuildPayload(8, [0, 4], "暴擊", "影響暴擊率。"), 0),
        ]);
        primaryFiles["exd/BeastTribe.exh"] = threeColExh;
        primaryFiles["exd/BeastTribe_0_tc.exd"] = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(12, [0, 4, 8], "蜥蜴人族", "蜥蜴人族", "信任"), 0),
        ]);

        using var primarySource = new NativeRawPageSource(p => primaryFiles.GetValueOrDefault(p), "tc");
        using var fallbackSource = new NativeRawPageSource(p => fallbackFiles.GetValueOrDefault(p), "chs");
        var primaryRaw = NativeSurfaceLookup.ReadRawActionSheets(primarySource);
        var fallbackRaw = NativeSurfaceLookup.ReadRawActionSheets(fallbackSource);

        Assert.NotNull(primaryRaw);
        Assert.NotNull(fallbackRaw);
        string[] coreMenuSheets =
        [
            "Addon",
            "MainCommand",
            "MainCommandCategory",
            "ConfigKey",
            "ClassJob",
            "BaseParam",
            "BeastTribe",
        ];
        foreach (var sheet in coreMenuSheets)
            Assert.Contains(sheet, primaryRaw.Keys);
        Assert.Contains("LogFilter", MenuLookup.MenuSheetNames);
        Assert.Contains("LogKind", MenuLookup.MenuSheetNames);

        var lookup = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRaw,
            englishAddons:
            [
                (100u, "Attributes", false),
                (101u, "Level <IntegerParameter(1)/>", false),
                (102u, "<Format(IntegerParameter(1),0)/> EXP", true),
                (103u, "<If(Equal(IntegerParameter(1),0))>On<Else/>Off</If>", false),
                (104u, "X", false),
                (105u, "1234", false),
                (106u, "Dynamic Binary Row", false),
                (99_001u, "Future Config Label", false),
            ],
            englishMainCommands: [(1u, "Character")],
            englishMainCommandCategories: [(1u, "System")],
            englishConfigKeys: [(10u, "Display Settings"), (11u, "Screen Resolution")],
            englishClassJobs: [(19u, "paladin", "paladin")],
            englishBaseParams: [(1u, "Strength"), (27u, "Critical Hit")],
            englishBeastTribes: [(1u, "Amalj'aa", "Amalj'aa", "Trusted")]);

        // Static Addon & fallback S->T rows resolve.
        Assert.True(lookup.TryResolveMenuLabel("Attributes", out var attrCn));
        Assert.Equal("角色屬性", attrCn);
        Assert.True(lookup.TryResolveMenuLabel("Future Config Label", out var futureLabel));
        Assert.Equal("未來設置標籤", futureLabel);

        // Runtime macro Addon rows (text or binary), single-char rows, and pure-numeric rows are EXCLUDED.
        Assert.False(lookup.TryResolveMenuLabel("Level <IntegerParameter(1)/>", out _));
        Assert.False(lookup.TryResolveMenuLabel("<Format(IntegerParameter(1),0)/> EXP", out _));
        Assert.False(lookup.TryResolveMenuLabel("<If(Equal(IntegerParameter(1),0))>On<Else/>Off</If>", out _));
        Assert.False(lookup.TryResolveMenuLabel("X", out _));
        Assert.False(lookup.TryResolveMenuLabel("1234", out _));
        Assert.False(lookup.TryResolveMenuLabel("Dynamic Binary Row", out _));
        Assert.Equal(2, lookup.AddonLabelCount);

        // BaseParam, ClassJob (case-insensitive for capitalized UI display, skipping 3-letter Abbreviation),
        // MainCommand, MainCommandCategory, ConfigKey (slot 1 Text only, never slot 0 ASCII Label), BeastTribe.
        Assert.True(lookup.TryResolveMenuLabel("Strength", out var strCn));
        Assert.Equal("力量", strCn);
        Assert.True(lookup.TryResolveMenuLabel("Critical Hit", out var critCn));
        Assert.Equal("暴擊", critCn);
        Assert.True(lookup.TryResolveMenuLabel("Paladin", out var pldCn));
        Assert.Equal("騎士", pldCn);
        Assert.False(lookup.TryResolveMenuLabel("PLD", out _));
        Assert.True(lookup.TryResolveMenuLabel("Character", out var charCn));
        Assert.Equal("角色", charCn);
        Assert.True(lookup.TryResolveMenuLabel("System", out var sysCn));
        Assert.Equal("系統", sysCn);
        Assert.True(lookup.TryResolveMenuLabel("Display Settings", out var dispCn));
        Assert.Equal("顯示設定", dispCn);
        Assert.True(lookup.TryResolveMenuLabel("Screen Resolution", out var resCn));
        Assert.Equal("畫面解析度", resCn);
        Assert.False(lookup.TryResolveMenuLabel("MOVE_FORE", out _));
        Assert.False(lookup.TryResolveMenuLabel("SCREEN_RES", out _));
        Assert.True(lookup.TryResolveMenuLabel("Amalj'aa", out var tribeCn));
        Assert.Equal("蜥蜴人族", tribeCn);
        Assert.True(lookup.TryResolveMenuLabel("Trusted", out var relCn));
        Assert.Equal("信任", relCn);

        // Output conversion (T -> S) works dynamically.
        var simplified = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.TraditionalToSimplified,
            primaryRaw,
            fallbackRaw,
            englishConfigKeys: [(10u, "Display Settings")]);
        Assert.True(simplified.TryResolveMenuLabel("Display Settings", out var simpDisp));
        Assert.Equal("显示设定", simpDisp);
    }

    [Fact]
    public void MenuLookup_BeastTribe_MatchesCapitalizedUiNamesForLowercaseExdRows()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["BeastTribe"] = new()
            {
                [2] = [Encoding.UTF8.GetBytes("風精靈族：暫留地風精靈"), [], Encoding.UTF8.GetBytes("風精靈族友好度")],
                [3] = [Encoding.UTF8.GetBytes("地靈族：第789洞穴團"), [], Encoding.UTF8.GetBytes("地靈族友好度")],
                [8] = [Encoding.UTF8.GetBytes("莫古利族：莫古利修復團"), [], Encoding.UTF8.GetBytes("莫古利族友好度")],
                [12] = [Encoding.UTF8.GetBytes("仙子族：夢園仙子"), [], Encoding.UTF8.GetBytes("仙子族友好度")],
                [14] = [Encoding.UTF8.GetBytes("矮人族：沃茨之錘"), [], Encoding.UTF8.GetBytes("矮人族友好度")],
            },
        };

        var lookup = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishBeastTribes:
            [
                (2u, "sylphs", "", "Sylphic Relations"),
                (3u, "kobolds", "", "Kobold Relations"),
                (8u, "moogles", "", "Moogle Relations"),
                (12u, "pixies", "", "Pixie Relations"),
                (14u, "dwarves", "", "Dwarf Relations"),
            ]);

        Assert.True(lookup.TryResolveMenuLabel("Sylphs", out var sylphs));
        Assert.Equal("風精靈族：暫留地風精靈", sylphs);
        Assert.True(lookup.TryResolveMenuLabel("sylphs", out var sylphsLower));
        Assert.Equal("風精靈族：暫留地風精靈", sylphsLower);

        Assert.True(lookup.TryResolveMenuLabel("Kobolds", out var kobolds));
        Assert.Equal("地靈族：第789洞穴團", kobolds);
        Assert.True(lookup.TryResolveMenuLabel("Moogles", out var moogles));
        Assert.Equal("莫古利族：莫古利修復團", moogles);
        Assert.True(lookup.TryResolveMenuLabel("Pixies", out var pixies));
        Assert.Equal("仙子族：夢園仙子", pixies);
        Assert.True(lookup.TryResolveMenuLabel("Dwarves", out var dwarves));
        Assert.Equal("矮人族：沃茨之錘", dwarves);
        Assert.True(lookup.TryResolveMenuLabel("sylphic relations", out var relation));
        Assert.Equal("風精靈族友好度", relation);
    }

    [Fact]
    public void MenuLookup_BeastTribeAndClassJob_TakePriorityOverMatchingAddonLabels()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["BeastTribe"] = new()
            {
                [1] = [Encoding.UTF8.GetBytes("蜥蜴人族"), Encoding.UTF8.GetBytes("蜥蜴人族"), Encoding.UTF8.GetBytes("蜥蜴人族友好度")],
                [2] = [Encoding.UTF8.GetBytes("風精靈族：暫留地風精靈"), [], Encoding.UTF8.GetBytes("風精靈族友好度")],
            },
            ["ClassJob"] = new()
            {
                [19] = [Encoding.UTF8.GetBytes("騎士"), Encoding.UTF8.GetBytes("PLD"), Encoding.UTF8.GetBytes("騎士")],
            },
            ["Addon"] = new()
            {
                [10] = [Encoding.UTF8.GetBytes("通用蜥蜴人")],
                [11] = [Encoding.UTF8.GetBytes("通用風精靈")],
                [12] = [Encoding.UTF8.GetBytes("通用騎士")],
                [13] = [Encoding.UTF8.GetBytes("一般設定")],
            },
        };

        var lookup = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishAddons:
            [
                (10u, "Amalj'aa", false),
                (11u, "Sylphs", false),
                (12u, "Paladin", false),
                (13u, "General Settings", false),
            ],
            englishClassJobs: [(19u, "paladin", "paladin")],
            englishBeastTribes:
            [
                (1u, "Amalj'aa", "Amalj'aa", "Amalj'aa Relations"),
                (2u, "sylphs", "", "Sylphic Relations"),
            ]);

        Assert.True(lookup.TryResolveMenuLabel("Amalj'aa", out var amaljaa));
        Assert.Equal("蜥蜴人族", amaljaa);
        Assert.True(lookup.TryResolveMenuLabel("Sylphs", out var sylphs));
        Assert.Equal("風精靈族：暫留地風精靈", sylphs);
        Assert.True(lookup.TryResolveMenuLabel("Paladin", out var paladin));
        Assert.Equal("騎士", paladin);
        Assert.True(lookup.TryResolveMenuLabel("General Settings", out var general));
        Assert.Equal("一般設定", general);
        Assert.Equal(4, lookup.AddonLabelCount);
        Assert.True(lookup.TryResolveAddonLabel("Paladin", out var addonPaladin));
        Assert.Equal("通用騎士", addonPaladin);
    }

    [Fact]
    public void MenuLookup_MainCommandCollisions_StayAccessibleViaTryResolveAddonLabel()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["MainCommand"] = new()
            {
                [10u] = [Encoding.UTF8.GetBytes("任務日誌")],
                [11u] = [Encoding.UTF8.GetBytes("大地圖")],
            },
            ["Addon"] = new()
            {
                [450u] = [Encoding.UTF8.GetBytes("日誌")],
                [451u] = [Encoding.UTF8.GetBytes("地圖")],
            },
        };

        var lookup = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            englishMainCommands: [(10u, "Journal"), (11u, "Map")],
            englishAddons: [(450u, "Journal", false), (451u, "Map", false)]);

        Assert.True(lookup.TryResolveMenuLabel("Journal", out var menuJournal));
        Assert.Equal("任務日誌", menuJournal);
        Assert.True(lookup.TryResolveMenuLabel("Map", out var menuMap));
        Assert.Equal("大地圖", menuMap);
        Assert.True(lookup.TryResolveAddonLabel("Journal", out var addonJournal));
        Assert.Equal("日誌", addonJournal);
        Assert.True(lookup.TryResolveAddonLabel("Map", out var addonMap));
        Assert.Equal("地圖", addonMap);
    }

    [Fact]
    public void GatingAndNeedsSurfaceLookup_RespectIndependentModesAndNativeUiPolicyClaims()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = false };
        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;

        Assert.False(Plugin.NeedsSurfaceLookup(config));
        Assert.False(CollectibleTextPolicy.IsAnyCollectibleInGameText(config));
        Assert.False(MenuChromeTextPolicy.IsAnyMenuChromeInGameText(config));

        // 1. MinionsAndPets only -> enables MinionNoteBook + NeedsSurfaceLookup, NOT MountNoteBook or Menus.
        config.MinionAndPetSettings.Mode = DisplayMode.InGameText;
        Assert.True(Plugin.NeedsSurfaceLookup(config));
        Assert.True(CollectibleTextPolicy.IsAddonEnabled(config, CollectibleTextPolicy.MinionNoteBookAddon));
        Assert.False(CollectibleTextPolicy.IsAddonEnabled(config, CollectibleTextPolicy.MountNoteBookAddon));
        Assert.False(CollectibleTextPolicy.IsAddonEnabled(config, CollectibleTextPolicy.TitleListAddon));
        Assert.False(MenuChromeTextPolicy.IsAddonEnabled(config, MenuChromeTextPolicy.CharacterStatusAddon));

        // 2. CollectibleNames only -> enables MountNoteBook, OrnamentNoteBook, TitleList, Character/CharacterStatus (NOT ConfigSystem).
        config.MinionAndPetSettings.Mode = DisplayMode.Off;
        config.CollectibleNameSettings.Mode = DisplayMode.InGameText;
        Assert.True(Plugin.NeedsSurfaceLookup(config));
        Assert.False(CollectibleTextPolicy.IsAddonEnabled(config, CollectibleTextPolicy.MinionNoteBookAddon));
        Assert.True(CollectibleTextPolicy.IsAddonEnabled(config, CollectibleTextPolicy.MountNoteBookAddon));
        Assert.True(CollectibleTextPolicy.IsAddonEnabled(config, CollectibleTextPolicy.OrnamentNoteBookAddon));
        Assert.True(CollectibleTextPolicy.IsAddonEnabled(config, CollectibleTextPolicy.TitleListAddon));
        Assert.True(MenuChromeTextPolicy.IsAddonEnabled(config, MenuChromeTextPolicy.CharacterAddon));
        Assert.True(MenuChromeTextPolicy.IsAddonEnabled(config, MenuChromeTextPolicy.CharacterStatusAddon));
        Assert.False(MenuChromeTextPolicy.IsAddonEnabled(config, MenuChromeTextPolicy.ConfigSystemAddon));

        // 3. Menus only -> enables all 6 allowlisted menu addons + NeedsSurfaceLookup.
        config.CollectibleNameSettings.Mode = DisplayMode.Off;
        config.MenuSettings.Mode = DisplayMode.InGameText;
        Assert.True(Plugin.NeedsSurfaceLookup(config));
        foreach (var allowed in MenuChromeTextPolicy.AllowedAddons)
            Assert.True(MenuChromeTextPolicy.IsAddonEnabled(config, allowed));

        // 4. NativeUiPolicy.Claims yields cleanly when NativePage owns the component (or PageAllSheets is on).
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed(
        [
            NativeComponent.MinionsAndPets,
            NativeComponent.CollectibleNames,
            NativeComponent.OtherMenus,
        ]);
        config.NativeUiEnabled = true;
        config.MinionAndPetSettings.Mode = DisplayMode.NativePage;
        config.CollectibleNameSettings.Mode = DisplayMode.NativePage;
        config.MenuSettings.Mode = DisplayMode.InGameText;
        config.OtherMenuSettings.Mode = DisplayMode.NativePage;
        Assert.True(NativeUiPolicy.Claims(config, NativeComponent.MinionsAndPets));
        Assert.True(NativeUiPolicy.Claims(config, NativeComponent.CollectibleNames));
        Assert.True(NativeUiPolicy.Claims(config, NativeComponent.OtherMenus));
        Assert.False(CollectibleTextPolicy.IsMinionsAndPetsInGameText(config));
        Assert.False(CollectibleTextPolicy.IsCollectibleNamesInGameText(config));
        Assert.False(MenuChromeTextPolicy.IsMenusInGameText(config));

        config.MinionAndPetSettings.Mode = DisplayMode.InGameText;
        config.CollectibleNameSettings.Mode = DisplayMode.InGameText;
        config.MenuSettings.Mode = DisplayMode.InGameText;
        config.OtherMenuSettings.Mode = DisplayMode.Off;
        config.PageAllSheets = true;
        Assert.False(CollectibleTextPolicy.IsMinionsAndPetsInGameText(config));
        Assert.False(CollectibleTextPolicy.IsCollectibleNamesInGameText(config));
        Assert.False(MenuChromeTextPolicy.IsMenusInGameText(config));
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
    }

    [Fact]
    public void MenuChromeTextPolicy_SafetyGuards_EnforceStrictAllowlistAndExcludePlayerFcWorldAndStats()
    {
        // Curated allowlist only.
        foreach (var allowed in MenuChromeTextPolicy.AllowedAddons)
            Assert.True(MenuChromeTextPolicy.IsAllowedAddon(allowed));

        string[] forbiddenAddons =
        [
            "ChatLog",
            "ChatLogPanel_0",
            "ChatLogPanel_1",
            "LookingForGroup",
            "LookingForGroupDetail",
            "FriendList",
            "PartyMemberList",
            "FreeCompany",
            "FreeCompanyMember",
            "SelectString",
            "SelectYesno",
            "Shop",
            "ItemSearch",
            "Inventory",
            "",
        ];
        foreach (var forbidden in forbiddenAddons)
            Assert.False(MenuChromeTextPolicy.IsAllowedAddon(forbidden));

        var exclusions = new MenuExclusionContext(
            PlayerName: "Cloud Strife",
            FreeCompanyName: "Avalanche",
            FreeCompanyTag: "AVAL",
            WorldName: "Gilgamesh",
            HomeWorldName: "Balmung");

        // Excluded identities, numeric/CharacterPanelRefined stats, CJK, and ultra-short strings MUST be skipped.
        string[] mustSkip =
        [
            "",
            " ",
            "A",
            "1",
            "4,210",
            "99.5%",
            "+12.4%",
            "2.47s",
            "12,345 / 20,000",
            "Lv. 100",
            "IL 730",
            "EXP 1,200 / 5,000",
            "Cloud Strife",
            "cloud strife",
            "Cloud Strife (Gilgamesh)",
            "Avalanche",
            "«AVAL»",
            "<AVAL>",
            "Gilgamesh",
            "Balmung",
            "力量",
        ];
        foreach (var text in mustSkip)
            Assert.True(MenuChromeTextPolicy.ShouldSkipNodeText(text, in exclusions), $"Expected skip for: {text}");

        // Valid static UI labels & character collectibles MUST NOT be skipped.
        string[] mustAllow =
        [
            "Attributes",
            "Strength",
            "Critical Hit",
            "Paladin",
            "Display Settings",
            "«The Legend»",
            "Hyur",
            "Halone, the Fury",
        ];
        foreach (var text in mustAllow)
            Assert.False(MenuChromeTextPolicy.ShouldSkipNodeText(text, in exclusions), $"Should NOT skip: {text}");
    }

    [Fact]
    public void MinionAndMountNoteBooksAndTitleList_AllocatedAtkNodes_SwapCleanlyAndRestoreOnHide()
    {
        var surfaceLookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();

        // --- 1. MinionNoteBook ---
        var minionAddon = Alloc<AtkUnitBase>();
        var minionRoot = Alloc<AtkResNode>();
        minionRoot->Width = 420;
        minionAddon->RootNode = minionRoot;
        minionAddon->IsVisible = true;

        var minionName = AllocTextNode("Wind-up Bahamut", width: 200, height: 22, parent: minionRoot);
        var minionDesc = AllocTextNode("A clockwork primal.", width: 280, height: 48, parent: minionRoot);
        var minionBehavior = AllocTextNode("Obedient", width: 120, height: 20, parent: minionRoot);
        var minionCounter = AllocTextNode("142 / 510", width: 90, height: 20, parent: minionRoot);
        minionRoot->ChildNode = (AtkResNode*)minionName;
        minionName->AtkResNode.NextSiblingNode = (AtkResNode*)minionDesc;
        minionDesc->AtkResNode.NextSiblingNode = (AtkResNode*)minionBehavior;
        minionBehavior->AtkResNode.NextSiblingNode = (AtkResNode*)minionCounter;

        var selectedMinionOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Wind-up Bahamut"] = "迷你巴哈姆特",
            ["A clockwork primal."] = "以蠻神為原型打造的發條人偶。",
        };

        Assert.True(CollectibleHandler.TranslateAddonCore(
            swapper,
            CollectibleTextPolicy.MinionNoteBookAddon,
            minionAddon,
            surfaceLookup.Collectibles,
            selectedMinionOverrides));
        Assert.Equal("迷你巴哈姆特", ReadNodeText(minionName));
        Assert.Equal("以蠻神為原型打造的發條人偶。", ReadNodeText(minionDesc));
        Assert.Equal("跟隨", ReadNodeText(minionBehavior));
        Assert.Equal("142 / 510", ReadNodeText(minionCounter));

        // Steady PreDraw SyncForDraw does ZERO SetText / ResizeNode calls.
        var setBefore = _setTextCalls;
        var resizeBefore = _resizeCalls;
        Assert.False(swapper.SyncForDraw(CollectibleTextPolicy.MinionNoteBookAddon, minionAddon));
        Assert.Equal(setBefore, _setTextCalls);
        Assert.Equal(resizeBefore, _resizeCalls);

        // Hide / Disable restores exact English.
        swapper.ClearAddon(CollectibleTextPolicy.MinionNoteBookAddon, minionAddon);
        Assert.Equal("Wind-up Bahamut", ReadNodeText(minionName));
        Assert.Equal("A clockwork primal.", ReadNodeText(minionDesc));
        Assert.Equal("Obedient", ReadNodeText(minionBehavior));

        // --- 2. MountNoteBook (with SeString color macro envelope preservation) ---
        var mountAddon = Alloc<AtkUnitBase>();
        var mountRoot = Alloc<AtkResNode>();
        mountRoot->Width = 420;
        mountAddon->RootNode = mountRoot;
        mountAddon->IsVisible = true;

        byte[] colorMacro = [0x02, 0x13, 0x02, 0xEC, 0x03];
        var coloredMountRaw = colorMacro.Concat(Encoding.UTF8.GetBytes("Company Chocobo")).Append((byte)0).ToArray();
        var mountName = AllocTextNodeRaw(coloredMountRaw, width: 220, height: 22, parent: mountRoot);
        var mountTooltip = AllocTextNode("A trusty steed!", width: 260, height: 32, parent: mountRoot);
        mountRoot->ChildNode = (AtkResNode*)mountName;
        mountName->AtkResNode.NextSiblingNode = (AtkResNode*)mountTooltip;

        Assert.True(CollectibleHandler.TranslateAddonCore(
            swapper,
            CollectibleTextPolicy.MountNoteBookAddon,
            mountAddon,
            surfaceLookup.Collectibles));
        Assert.True(mountName->NodeText.AsSpan()[..colorMacro.Length].SequenceEqual(colorMacro));
        Assert.Equal("專屬陸行鳥", new ReadOnlySeStringSpan(mountName->NodeText.AsSpan()).ExtractText());
        Assert.Equal("可靠的旅伴！", ReadNodeText(mountTooltip));

        swapper.ClearAddon(CollectibleTextPolicy.MountNoteBookAddon, mountAddon);
        Assert.Equal("Company Chocobo", new ReadOnlySeStringSpan(mountName->NodeText.AsSpan()).ExtractText());
        Assert.Equal("A trusty steed!", ReadNodeText(mountTooltip));

        // --- 3. TitleList ---
        var titleAddon = Alloc<AtkUnitBase>();
        var titleRoot = Alloc<AtkResNode>();
        titleRoot->Width = 360;
        titleAddon->RootNode = titleRoot;
        titleAddon->IsVisible = true;

        var titlePlain = AllocTextNode("Lady of the Fetch", width: 200, height: 22, parent: titleRoot);
        var titleBracketed = AllocTextNode("«The Legend»", width: 200, height: 22, parent: titleRoot);
        titleRoot->ChildNode = (AtkResNode*)titlePlain;
        titlePlain->AtkResNode.NextSiblingNode = (AtkResNode*)titleBracketed;

        Assert.True(CollectibleHandler.TranslateAddonCore(
            swapper,
            CollectibleTextPolicy.TitleListAddon,
            titleAddon,
            surfaceLookup.Collectibles));
        Assert.Equal("拾荒女爵", ReadNodeText(titlePlain));
        Assert.Equal("«傳說之人»", ReadNodeText(titleBracketed));

        swapper.ClearAddon(CollectibleTextPolicy.TitleListAddon, titleAddon);
        Assert.Equal("Lady of the Fetch", ReadNodeText(titlePlain));
        Assert.Equal("«The Legend»", ReadNodeText(titleBracketed));
    }

    [Fact]
    public void CharacterStatusAndConfigSystem_AllocatedAtkNodes_TranslateSafeChromeSkipPlayerStatsAndEditableInputsAndRestore()
    {
        var surfaceLookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();
        var exclusions = new MenuExclusionContext(
            PlayerName: "Cloud Strife",
            FreeCompanyName: "Avalanche",
            FreeCompanyTag: "AVAL",
            WorldName: "Gilgamesh",
            HomeWorldName: "Balmung");

        // --- 1. CharacterStatus ---
        var statusAddon = Alloc<AtkUnitBase>();
        var statusRoot = Alloc<AtkResNode>();
        statusRoot->Width = 460;
        statusAddon->RootNode = statusRoot;
        statusAddon->IsVisible = true;

        var playerNode = AllocTextNode("Cloud Strife", width: 200, height: 22, parent: statusRoot);
        var fcNode = AllocTextNode("Avalanche", width: 180, height: 20, parent: statusRoot);
        var worldNode = AllocTextNode("Gilgamesh", width: 140, height: 20, parent: statusRoot);
        var titleNode = AllocTextNode("«The Legend»", width: 180, height: 20, parent: statusRoot);
        var raceNode = AllocTextNode("Hyur", width: 120, height: 20, parent: statusRoot);
        var jobNode = AllocTextNode("Paladin", width: 140, height: 20, parent: statusRoot);
        var statLabelNode = AllocTextNode("Critical Hit", width: 160, height: 20, parent: statusRoot);
        var statValueNode = AllocTextNode("4,210", width: 80, height: 20, parent: statusRoot);
        var cprGcdNode = AllocTextNode("2.47s", width: 80, height: 20, parent: statusRoot);
        var cprCritPctNode = AllocTextNode("25.4%", width: 80, height: 20, parent: statusRoot);
        var shortAmbiguousNode = AllocTextNode("A", width: 40, height: 20, parent: statusRoot);

        ChainSiblings(
            statusRoot,
            playerNode,
            fcNode,
            worldNode,
            titleNode,
            raceNode,
            jobNode,
            statLabelNode,
            statValueNode,
            cprGcdNode,
            cprCritPctNode,
            shortAmbiguousNode);

        // Both Menus + CollectibleNames active.
        Assert.True(MenuChromeHandler.TranslateAddonCore(
            swapper,
            MenuChromeTextPolicy.CharacterStatusAddon,
            statusAddon,
            surfaceLookup,
            translateMenus: true,
            translateCollectibles: true,
            in exclusions));

        // Safe labels & collectibles translated!
        Assert.Equal("«傳說之人»", ReadNodeText(titleNode));
        Assert.Equal("人族", ReadNodeText(raceNode));
        Assert.Equal("騎士", ReadNodeText(jobNode));
        Assert.Equal("暴擊", ReadNodeText(statLabelNode));

        // Player, FC, World, numeric & CharacterPanelRefined stats, and short strings UNTOUCHED!
        Assert.Equal("Cloud Strife", ReadNodeText(playerNode));
        Assert.Equal("Avalanche", ReadNodeText(fcNode));
        Assert.Equal("Gilgamesh", ReadNodeText(worldNode));
        Assert.Equal("4,210", ReadNodeText(statValueNode));
        Assert.Equal("2.47s", ReadNodeText(cprGcdNode));
        Assert.Equal("25.4%", ReadNodeText(cprCritPctNode));
        Assert.Equal("A", ReadNodeText(shortAmbiguousNode));

        // Clear restores exact English.
        swapper.ClearAddon(MenuChromeTextPolicy.CharacterStatusAddon, statusAddon);
        Assert.Equal("«The Legend»", ReadNodeText(titleNode));
        Assert.Equal("Hyur", ReadNodeText(raceNode));
        Assert.Equal("Paladin", ReadNodeText(jobNode));
        Assert.Equal("Critical Hit", ReadNodeText(statLabelNode));

        // Independent gating: CollectibleNames ONLY translates Title/Race and leaves Menus (Paladin/Critical Hit) English!
        Assert.True(MenuChromeHandler.TranslateAddonCore(
            swapper,
            MenuChromeTextPolicy.CharacterStatusAddon,
            statusAddon,
            surfaceLookup,
            translateMenus: false,
            translateCollectibles: true,
            in exclusions));
        Assert.Equal("«傳說之人»", ReadNodeText(titleNode));
        Assert.Equal("人族", ReadNodeText(raceNode));
        Assert.Equal("Paladin", ReadNodeText(jobNode));
        Assert.Equal("Critical Hit", ReadNodeText(statLabelNode));
        swapper.ClearAddon(MenuChromeTextPolicy.CharacterStatusAddon, statusAddon);

        // --- 2. ConfigSystem (with an editable TextInput component that MUST be skipped!) ---
        var configAddon = Alloc<AtkUnitBase>();
        var configRoot = Alloc<AtkResNode>();
        configRoot->Width = 520;
        configAddon->RootNode = configRoot;
        configAddon->IsVisible = true;

        var headerNode = AllocTextNode("Display Settings", width: 220, height: 22, parent: configRoot);
        var optionNode = AllocTextNode("Screen Resolution", width: 220, height: 22, parent: configRoot);
        var sliderValNode = AllocTextNode("100%", width: 60, height: 20, parent: configRoot);

        // Editable TextInput component whose inner text happens to match a known Menu label!
        var textInputText = AllocTextNode("Display Settings", width: 200, height: 20, parent: configRoot);
        var textInputCompNode = AllocComponentNode(ComponentType.TextInput, [textInputText]);

        configRoot->ChildNode = (AtkResNode*)headerNode;
        headerNode->AtkResNode.NextSiblingNode = (AtkResNode*)optionNode;
        optionNode->AtkResNode.NextSiblingNode = (AtkResNode*)sliderValNode;
        sliderValNode->AtkResNode.NextSiblingNode = (AtkResNode*)textInputCompNode;

        Assert.True(MenuChromeHandler.TranslateAddonCore(
            swapper,
            MenuChromeTextPolicy.ConfigSystemAddon,
            configAddon,
            surfaceLookup,
            translateMenus: true,
            translateCollectibles: false,
            in exclusions));

        Assert.Equal("顯示設定", ReadNodeText(headerNode));
        Assert.Equal("畫面解析度", ReadNodeText(optionNode));
        Assert.Equal("100%", ReadNodeText(sliderValNode));
        // Text inside editable TextInput component MUST remain untouched!
        Assert.Equal("Display Settings", ReadNodeText(textInputText));

        // Disable / hide restores exact English.
        swapper.ClearAddon(MenuChromeTextPolicy.ConfigSystemAddon, configAddon);
        Assert.Equal("Display Settings", ReadNodeText(headerNode));
        Assert.Equal("Screen Resolution", ReadNodeText(optionNode));
    }

    [Fact]
    public void PersistentFitModes_NeverForceEllipsis_TrimNarrowRowsAndHonorMultiLineAndAutoAdjustFlags()
    {
        // Neither policy ever returns FitColumnEllipsis for persistent PreDraw nodes.
        Assert.Equal(NodeFitMode.PreserveLayout, CollectibleTextPolicy.FitModeFor(isMultiLine: false, isAutoAdjustSingleLine: false));
        Assert.Equal(NodeFitMode.GrowSingleLine, CollectibleTextPolicy.FitModeFor(isMultiLine: false, isAutoAdjustSingleLine: true));
        Assert.Equal(NodeFitMode.WrapMultiLine, CollectibleTextPolicy.FitModeFor(isMultiLine: true, isAutoAdjustSingleLine: false));
        Assert.Equal(NodeFitMode.WrapMultiLine, CollectibleTextPolicy.FitModeFor(isMultiLine: true, isAutoAdjustSingleLine: true));

        Assert.Equal(NodeFitMode.PreserveLayout, MenuChromeTextPolicy.FitModeFor(isMultiLine: false, isAutoAdjustSingleLine: false));
        Assert.Equal(NodeFitMode.GrowSingleLine, MenuChromeTextPolicy.FitModeFor(isMultiLine: false, isAutoAdjustSingleLine: true));
        Assert.Equal(NodeFitMode.WrapMultiLine, MenuChromeTextPolicy.FitModeFor(isMultiLine: true, isAutoAdjustSingleLine: false));

        var raw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Companion"] = new()
            {
                [1u] = [Encoding.UTF8.GetBytes("超長名稱的發條玩具人偶展示項目測試"), []],
                [2u] = [Encoding.UTF8.GetBytes("迷你陸行鳥"), []],
            },
            ["CompanionTransient"] = new()
            {
                [1u] = [Encoding.UTF8.GetBytes("簡短的多行說明文字。"), [], [], [], []],
            },
            ["Title"] = new()
            {
                [1u] = [Encoding.UTF8.GetBytes("超越三十六字元的超長單行稱號範例"), Encoding.UTF8.GetBytes("超越三十六字元的超長單行稱號範例")],
            },
            ["ConfigKey"] = new()
            {
                [1u] = [Encoding.UTF8.GetBytes("LONG_CFG_LABEL"), Encoding.UTF8.GetBytes("超長系統設定選項標題範例測試文字")],
                [2u] = [Encoding.UTF8.GetBytes("AUTO_HEADER"), Encoding.UTF8.GetBytes("自動調整寬度標題")],
            },
        };
        var collectibles = CollectibleLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishCompanions:
            [
                (1u, "Long Minion Name", ""),
                (2u, "Mini Chocobo", ""),
            ],
            englishCompanionTransients:
            [
                (1u, "Short multi-line desc.", "", "", "", ""),
            ],
            englishTitles:
            [
                (1u, "A Very Long Single Line Title Exceeding Thirty Six Chars", "A Very Long Single Line Title Exceeding Thirty Six Chars"),
            ]);
        var menus = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishConfigKeys: [(1u, "Long Config Label"), (2u, "Auto Header")]);
        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(CollectibleLookup: collectibles, MenuLookup: menus));

        var swapper = CreateSwapper();

        // 1. MinionNoteBook: narrow row trimmed via TextFitter with PreserveLayout (NO Ellipsis flag!);
        //    AutoAdjust header uses GrowSingleLine (NO Ellipsis flag!);
        //    Short <36-char MultiLine description keeps MultiLine and maxWrapExtraHeight = 0!
        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 420;
        addon->RootNode = root;
        addon->IsVisible = true;

        var narrowRow = AllocTextNode("Long Minion Name", width: 90, height: 20, parent: root);
        var autoHeader = AllocTextNode("Mini Chocobo", width: 30, height: 20, parent: root);
        autoHeader->TextFlags = TextFlags.AutoAdjustNodeSize;
        var shortMultiLineDesc = AllocTextNode("Short multi-line desc.", width: 200, height: 44, parent: root);
        shortMultiLineDesc->TextFlags = TextFlags.MultiLine | TextFlags.WordWrap;
        ChainSiblings(root, narrowRow, autoHeader, shortMultiLineDesc);

        Assert.True(CollectibleHandler.TranslateAddonCore(
            swapper,
            CollectibleTextPolicy.MinionNoteBookAddon,
            addon,
            collectibles));

        // Narrow row trimmed with "…" by TextFitter while TextFlags stays free of Ellipsis/OverflowHidden!
        Assert.EndsWith("…", ReadNodeText(narrowRow));
        Assert.Equal(TextFlags.None, narrowRow->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));

        // AutoAdjust header grows width cleanly without Ellipsis.
        Assert.Equal("迷你陸行鳥", ReadNodeText(autoHeader));
        Assert.True(autoHeader->Width >= 50);
        Assert.Equal(TextFlags.None, autoHeader->TextFlags & TextFlags.Ellipsis);

        // Short <36-char MultiLine description keeps MultiLine & WordWrap and does NOT grow past height 44.
        Assert.Equal("簡短的多行說明文字。", ReadNodeText(shortMultiLineDesc));
        Assert.NotEqual(TextFlags.None, shortMultiLineDesc->TextFlags & TextFlags.MultiLine);
        Assert.Equal((ushort)44, shortMultiLineDesc->Height);

        // 2. Long >=36-char single-line title MUST stay single-line (PreserveLayout, NOT WrapMultiLine!).
        var titleAddon = Alloc<AtkUnitBase>();
        var titleRoot = Alloc<AtkResNode>();
        titleRoot->Width = 420;
        titleAddon->RootNode = titleRoot;
        titleAddon->IsVisible = true;
        var longSingleTitle = AllocTextNode("A Very Long Single Line Title Exceeding Thirty Six Chars", width: 300, height: 20, parent: titleRoot);
        titleRoot->ChildNode = (AtkResNode*)longSingleTitle;

        Assert.True(CollectibleHandler.TranslateAddonCore(
            swapper,
            CollectibleTextPolicy.TitleListAddon,
            titleAddon,
            collectibles));
        Assert.Equal(TextFlags.None, longSingleTitle->TextFlags & (TextFlags.Ellipsis | TextFlags.MultiLine));
        Assert.Equal((ushort)20, longSingleTitle->Height);

        // 3. ConfigSystem: narrow option trimmed via TextFitter on PreserveLayout (NO Ellipsis!),
        //    AutoAdjust header uses GrowSingleLine (NO Ellipsis!).
        var cfgAddon = Alloc<AtkUnitBase>();
        var cfgRoot = Alloc<AtkResNode>();
        cfgRoot->Width = 420;
        cfgAddon->RootNode = cfgRoot;
        cfgAddon->IsVisible = true;
        var narrowCfg = AllocTextNode("Long Config Label", width: 90, height: 20, parent: cfgRoot);
        var autoCfgHeader = AllocTextNode("Auto Header", width: 40, height: 20, parent: cfgRoot);
        autoCfgHeader->TextFlags = TextFlags.AutoAdjustNodeSize;
        ChainSiblings(cfgRoot, narrowCfg, autoCfgHeader);

        var exclusions = new MenuExclusionContext();
        Assert.True(MenuChromeHandler.TranslateAddonCore(
            swapper,
            MenuChromeTextPolicy.ConfigSystemAddon,
            cfgAddon,
            surfaceLookup,
            translateMenus: true,
            translateCollectibles: false,
            in exclusions));
        Assert.EndsWith("…", ReadNodeText(narrowCfg));
        Assert.Equal(TextFlags.None, narrowCfg->TextFlags & (TextFlags.Ellipsis | TextFlags.OverflowHidden));
        Assert.Equal("自動調整寬度標題", ReadNodeText(autoCfgHeader));
        Assert.Equal(TextFlags.None, autoCfgHeader->TextFlags & TextFlags.Ellipsis);
    }

    [Fact]
    public void MenuChromeHandler_WalksPrevSiblingComponentRootNodeAndListRenderers_AndFingerprintsTabSwitches()
    {
        var surfaceLookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();
        var exclusions = new MenuExclusionContext();

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 520;
        addon->RootNode = root;
        addon->IsVisible = true;

        // Siblings linked via PrevSiblingNode (live ATK ChildNode points to highest-ID sibling!).
        var firstNode = AllocTextNode("Display Settings", width: 200, height: 22, parent: root);
        var secondNode = AllocTextNode("Screen Resolution", width: 200, height: 22, parent: root);
        root->ChildNode = (AtkResNode*)secondNode;
        secondNode->AtkResNode.PrevSiblingNode = (AtkResNode*)firstNode;

        // Non-editable component whose text node lives ONLY under component->UldManager.RootNode (NOT NodeList!).
        var compRootText = AllocTextNode("Attributes", width: 200, height: 22, parent: root);
        var buttonCompNode = Alloc<AtkComponentNode>();
        buttonCompNode->AtkResNode.Type = (NodeType)1001;
        buttonCompNode->AtkResNode.NodeFlags = NodeFlags.Visible;
        var buttonComp = Alloc<AtkComponentBase>();
        var buttonObjInfo = Alloc<AtkUldComponentInfo>();
        buttonObjInfo->ComponentType = ComponentType.Button;
        buttonComp->UldManager.Objects = (AtkUldObjectInfo*)buttonObjInfo;
        buttonComp->UldManager.ObjectCount = 1;
        buttonComp->UldManager.RootNode = (AtkResNode*)compRootText;
        buttonCompNode->Component = buttonComp;
        firstNode->AtkResNode.PrevSiblingNode = (AtkResNode*)buttonCompNode;

        // Safe List component with 1 allocated item renderer AND an unallocated List (AllocatedItemRendererListLength == 0).
        var listRowText = AllocTextNode("Critical Hit", width: 180, height: 20, parent: root);
        var listCompNode = AllocListComponentNode(listRowText, allocatedLength: 1, listLength: 1);
        var emptyAllocListNode = AllocListComponentNode(AllocTextNode("Paladin", width: 140, height: 20, parent: root), allocatedLength: 0, listLength: 4);
        buttonCompNode->AtkResNode.PrevSiblingNode = (AtkResNode*)listCompNode;
        listCompNode->AtkResNode.PrevSiblingNode = (AtkResNode*)emptyAllocListNode;

        // Editable TextInput component whose text MUST remain untouched AND MUST NOT perturb the safe fingerprint!
        var textInputText = AllocTextNode("Display Settings", width: 200, height: 20, parent: root);
        var textInputCompNode = AllocComponentNode(ComponentType.TextInput, [textInputText]);
        emptyAllocListNode->AtkResNode.PrevSiblingNode = (AtkResNode*)textInputCompNode;

        // Hidden tab node (initially invisible -> becomes visible on tab switch!).
        var tab2Container = Alloc<AtkResNode>();
        tab2Container->NodeFlags = default; // hidden initially
        var tab2Label = AllocTextNode("Paladin", width: 160, height: 20, parent: tab2Container);
        tab2Container->ChildNode = (AtkResNode*)tab2Label;
        textInputCompNode->AtkResNode.PrevSiblingNode = tab2Container;

        Assert.True(MenuChromeHandler.TranslateAddonCore(
            swapper,
            MenuChromeTextPolicy.ConfigSystemAddon,
            addon,
            surfaceLookup,
            translateMenus: true,
            translateCollectibles: false,
            in exclusions));

        // PrevSiblingNode, component->UldManager.RootNode, and allocated List renderer MUST all translate!
        Assert.Equal("顯示設定", ReadNodeText(firstNode));
        Assert.Equal("畫面解析度", ReadNodeText(secondNode));
        Assert.Equal("角色屬性", ReadNodeText(compRootText));
        Assert.Equal("暴擊", ReadNodeText(listRowText));
        // Editable TextInput MUST remain untouched!
        Assert.Equal("Display Settings", ReadNodeText(textInputText));

        var fpBefore = MenuChromeHandler.ComputeSafeVisibleTextFingerprint(addon);

        // Typing into editable TextInput MUST NOT change the safe visible-text fingerprint.
        WriteRawNodeText(textInputText, DrawNodeSwapper.ToNullTerminatedUtf8("User typed text"));
        Assert.Equal(fpBefore, MenuChromeHandler.ComputeSafeVisibleTextFingerprint(addon));

        // Switching tabs (toggling ancestor visibility on tab2Container) MUST change the fingerprint!
        tab2Container->NodeFlags = NodeFlags.Visible;
        var fpAfterTabSwitch = MenuChromeHandler.ComputeSafeVisibleTextFingerprint(addon);
        Assert.NotEqual(fpBefore, fpAfterTabSwitch);

        // Sibling cycle (both NextSiblingNode and PrevSiblingNode cycles) MUST terminate cleanly in WalkSafeTree!
        var cycleAddon = Alloc<AtkUnitBase>();
        var cycleRoot = Alloc<AtkResNode>();
        cycleRoot->Width = 300;
        cycleAddon->RootNode = cycleRoot;
        cycleAddon->IsVisible = true;
        var cycleA = AllocTextNode("Display Settings", width: 200, height: 22, parent: cycleRoot);
        var cycleB = AllocTextNode("Screen Resolution", width: 200, height: 22, parent: cycleRoot);
        cycleRoot->ChildNode = (AtkResNode*)cycleA;
        cycleA->AtkResNode.NextSiblingNode = (AtkResNode*)cycleB;
        cycleB->AtkResNode.NextSiblingNode = (AtkResNode*)cycleA;
        cycleA->AtkResNode.PrevSiblingNode = (AtkResNode*)cycleB;
        cycleB->AtkResNode.PrevSiblingNode = (AtkResNode*)cycleA;

        var cycleFp = MenuChromeHandler.ComputeSafeVisibleTextFingerprint(cycleAddon);
        Assert.NotEqual(14695981039346656037UL, cycleFp);
    }

    [Fact]
    public void CollectiblesAndMenus_BinarySeStringHyphenNbspItalicAndNewLine_TranslateCleanly()
    {
        var cnMinionHyphen = new SeStringBuilder()
            .Append("迷你")
            .BeginMacro(MacroCode.Hyphen).EndMacro()
            .Append("巴哈姆特")
            .ToArray();
        var cnDescMultiLine = new SeStringBuilder()
            .Append("發條")
            .BeginMacro(MacroCode.NonBreakingSpace).EndMacro()
            .Append("蠻神。")
            .BeginMacro(MacroCode.NewLine).EndMacro()
            .Append("——西德")
            .ToArray();
        var cnConfigHyphen = new SeStringBuilder()
            .Append("自動")
            .BeginMacro(MacroCode.Hyphen).EndMacro()
            .Append("鎖定目標")
            .ToArray();

        var raw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Companion"] = new() { [305u] = [cnMinionHyphen, []] },
            ["CompanionTransient"] = new() { [305u] = [cnDescMultiLine, [], [], [], []] },
            ["ConfigKey"] = new()
            {
                [10u] = [Encoding.UTF8.GetBytes("AUTO_TARGET_MODE"), cnConfigHyphen],
                [11u] = [Encoding.UTF8.GetBytes("SCREEN_RES"), Encoding.UTF8.GetBytes("畫面解析度")],
            },
        };

        // English rows simulate Lumina ExtractText() emitting '\u00A0' for NonBreakingSpace.
        var collectibles = CollectibleLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishCompanions: [(305u, "Wind-up\u00A0Bahamut", "")],
            englishCompanionTransients: [(305u, "A clockwork primal.\n—Cid", "", "", "", "")]);
        var menus = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishConfigKeys: [(10u, "Auto-target\u00A0Mode"), (11u, "Screen\u00A0Resolution")]);
        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [], [], [], [], [],
            extras: new NativeSurfaceExtraSheets(CollectibleLookup: collectibles, MenuLookup: menus));

        // 1. Binary Hyphen + NonBreakingSpace + SoftHyphen + outer ColorType in CollectibleTextPolicy!
        var minionNodeBytes = new SeStringBuilder()
            .BeginMacro(MacroCode.ColorType).AppendUIntExpression(0xEC).EndMacro()
            .Append("Wind")
            .BeginMacro(MacroCode.Hyphen).EndMacro()
            .Append("up")
            .BeginMacro(MacroCode.NonBreakingSpace).EndMacro()
            .Append("Baha")
            .BeginMacro(MacroCode.SoftHyphen).EndMacro()
            .Append("mut")
            .ToArray();
        Assert.True(CollectibleTextPolicy.TryTranslateSeString(
            CollectibleTextPolicy.MinionNoteBookAddon,
            minionNodeBytes,
            collectibles,
            selectedOverrides: null,
            out var minionKey,
            out var minionUtf8,
            out var minionMulti));
        Assert.False(minionMulti);
        Assert.Equal("迷你-巴哈姆特", minionKey);
        Assert.Equal("迷你-巴哈姆特", SeStringNodeText.DecodeSeStringPlainText(minionUtf8.AsSpan(0, minionUtf8.Length - 1)));

        // 2. Leading + interior balanced Italic pair + NewLine in CompanionTransient description!
        var italicQuoteBytes = new SeStringBuilder()
            .BeginMacro(MacroCode.Italic).AppendUIntExpression(1).EndMacro()
            .Append("A clockwork primal.")
            .BeginMacro(MacroCode.Italic).AppendUIntExpression(0).EndMacro()
            .BeginMacro(MacroCode.NewLine).EndMacro()
            .Append("—Cid")
            .ToArray();
        Assert.True(CollectibleTextPolicy.TryTranslateSeString(
            CollectibleTextPolicy.MinionNoteBookAddon,
            italicQuoteBytes,
            collectibles,
            selectedOverrides: null,
            out var descKey,
            out var descUtf8,
            out var descMulti));
        Assert.True(descMulti);
        Assert.Equal("發條 蠻神。\n——西德", descKey);
        var descSpan = descUtf8.AsSpan(0, descUtf8.Length - 1);
        Assert.True(NativeSeString.TryValidate(descSpan, out _));
        Assert.DoesNotContain((byte)'\n', descSpan.ToArray());
        Assert.Equal("發條 蠻神。\n——西德", SeStringNodeText.DecodeSeStringPlainText(descSpan));

        // 3. Plain-text node whose Chinese translation has '\n' encodes binary 02 10 01 03 NewLine!
        var plainMultiBytes = Encoding.UTF8.GetBytes("A clockwork primal.\n—Cid");
        Assert.True(CollectibleTextPolicy.TryTranslateSeString(
            CollectibleTextPolicy.MinionNoteBookAddon,
            plainMultiBytes,
            collectibles,
            selectedOverrides: null,
            out _,
            out var plainDescUtf8,
            out var plainMulti));
        Assert.True(plainMulti);
        Assert.DoesNotContain((byte)'\n', plainDescUtf8);
        Assert.True(NativeSeString.TryValidate(plainDescUtf8.AsSpan(0, plainDescUtf8.Length - 1), out _));

        // 4. MenuChromeTextPolicy with binary Hyphen + NonBreakingSpace + balanced interior Italic!
        var cfgBytes = new SeStringBuilder()
            .Append("Auto")
            .BeginMacro(MacroCode.Hyphen).EndMacro()
            .BeginMacro(MacroCode.Italic).AppendUIntExpression(1).EndMacro()
            .Append("target")
            .BeginMacro(MacroCode.Italic).AppendUIntExpression(0).EndMacro()
            .BeginMacro(MacroCode.NonBreakingSpace).EndMacro()
            .Append("Mode")
            .ToArray();
        var exclusions = new MenuExclusionContext();
        Assert.True(MenuChromeTextPolicy.TryTranslateSeString(
            MenuChromeTextPolicy.ConfigSystemAddon,
            cfgBytes,
            surfaceLookup,
            translateMenus: true,
            translateCollectibles: false,
            in exclusions,
            out var cfgKey,
            out var cfgUtf8,
            out var cfgMulti));
        Assert.False(cfgMulti);
        Assert.Equal("自動-鎖定目標", cfgKey);
        Assert.Equal("自動-鎖定目標", SeStringNodeText.DecodeSeStringPlainText(cfgUtf8.AsSpan(0, cfgUtf8.Length - 1)));
    }

    [Fact]
    public void CollectibleAndMenu_RefreshAddonCore_RestoreEnglishAndMarkDirtyWithoutSynchronousTranslation()
    {
        var surfaceLookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();

        // 1. CollectibleHandler.RefreshAddonCore restores MinionNoteBook and marks dirty without translating.
        var minionAddon = Alloc<AtkUnitBase>();
        var minionRoot = Alloc<AtkResNode>();
        minionRoot->Width = 420;
        minionAddon->RootNode = minionRoot;
        minionAddon->IsVisible = true;
        var minionName = AllocTextNode("Wind-up Bahamut", width: 220, height: 22, parent: minionRoot);
        minionRoot->ChildNode = (AtkResNode*)minionName;

        Assert.True(CollectibleHandler.TranslateAddonCore(
            swapper,
            CollectibleTextPolicy.MinionNoteBookAddon,
            minionAddon,
            surfaceLookup.Collectibles));
        Assert.Equal("迷你巴哈姆特", ReadNodeText(minionName));
        Assert.False(swapper.IsDirty(CollectibleTextPolicy.MinionNoteBookAddon));

        Assert.False(CollectibleHandler.RefreshAddonCore(
            swapper,
            CollectibleTextPolicy.MinionNoteBookAddon,
            minionAddon,
            enabled: true));
        Assert.Equal("Wind-up Bahamut", ReadNodeText(minionName));
        Assert.True(swapper.IsDirty(CollectibleTextPolicy.MinionNoteBookAddon));
        Assert.False(swapper.HasEntries(CollectibleTextPolicy.MinionNoteBookAddon));

        // 2. MenuChromeHandler.RefreshAddonCore restores ConfigSystem and marks dirty without translating.
        var configAddon = Alloc<AtkUnitBase>();
        var configRoot = Alloc<AtkResNode>();
        configRoot->Width = 500;
        configAddon->RootNode = configRoot;
        configAddon->IsVisible = true;
        var configLabel = AllocTextNode("Display Settings", width: 220, height: 22, parent: configRoot);
        configRoot->ChildNode = (AtkResNode*)configLabel;
        var exclusions = new MenuExclusionContext();

        Assert.True(MenuChromeHandler.TranslateAddonCore(
            swapper,
            MenuChromeTextPolicy.ConfigSystemAddon,
            configAddon,
            surfaceLookup,
            translateMenus: true,
            translateCollectibles: false,
            in exclusions));
        Assert.Equal("顯示設定", ReadNodeText(configLabel));
        Assert.False(swapper.IsDirty(MenuChromeTextPolicy.ConfigSystemAddon));

        Assert.False(MenuChromeHandler.RefreshAddonCore(
            swapper,
            MenuChromeTextPolicy.ConfigSystemAddon,
            configAddon,
            enabled: true));
        Assert.Equal("Display Settings", ReadNodeText(configLabel));
        Assert.True(swapper.IsDirty(MenuChromeTextPolicy.ConfigSystemAddon));
        Assert.False(swapper.HasEntries(MenuChromeTextPolicy.ConfigSystemAddon));
    }

    [Fact]
    public void CollectibleHandler_SkipsEditableTextAndNumericInputSearchBoxes_InTranslateAndFingerprint()
    {
        var surfaceLookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();

        var addon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 420;
        addon->RootNode = root;
        addon->IsVisible = true;

        var displayName = AllocTextNode("Wind-up Bahamut", width: 220, height: 22, parent: root);
        var searchInputText = AllocTextNode("Wind-up Bahamut", width: 180, height: 22, parent: null);
        var numericInputText = AllocTextNode("Company Chocobo", width: 180, height: 22, parent: null);
        var searchComp = AllocComponentNode(ComponentType.TextInput, [searchInputText]);
        var numericComp = AllocComponentNode(ComponentType.NumericInput, [numericInputText]);

        root->ChildNode = (AtkResNode*)displayName;
        displayName->AtkResNode.NextSiblingNode = (AtkResNode*)searchComp;
        searchComp->AtkResNode.NextSiblingNode = (AtkResNode*)numericComp;

        Assert.True(CollectibleHandler.TranslateAddonCore(
            swapper,
            CollectibleTextPolicy.MinionNoteBookAddon,
            addon,
            surfaceLookup.Collectibles));

        Assert.Equal("迷你巴哈姆特", ReadNodeText(displayName));
        Assert.Equal("Wind-up Bahamut", ReadNodeText(searchInputText));
        Assert.Equal("Company Chocobo", ReadNodeText(numericInputText));

        var fpBefore = swapper.ComputeVisibleTextFingerprint(
            addon,
            includeListRenderers: true,
            skipEditableInputs: true);
        WriteRawNodeText(searchInputText, DrawNodeSwapper.ToNullTerminatedUtf8("Chocobo"));
        var fpAfter = swapper.ComputeVisibleTextFingerprint(
            addon,
            includeListRenderers: true,
            skipEditableInputs: true);
        Assert.Equal(fpBefore, fpAfter);
    }

    [Fact]
    public void CollectibleAndMenuLookups_MatchIntraWordDashSoftHyphenWrapsAndOffFrameDetailOverrides()
    {
        var raw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Companion"] = new()
            {
                [10u] = [Encoding.UTF8.GetBytes("迷你巴哈姆特"), []],
                [11u] = [Encoding.UTF8.GetBytes("發條人偶甲"), []],
                [12u] = [Encoding.UTF8.GetBytes("發條人偶乙"), []],
            },
            ["CompanionTransient"] = new()
            {
                [10u] =
                [
                    Encoding.UTF8.GetBytes("以發條驅動的小型人偶。"),
                    Encoding.UTF8.GetBytes("由加雷馬帝國機械化部隊打造。"),
                    Encoding.UTF8.GetBytes("「完美無瑕。」——席德"),
                    Encoding.UTF8.GetBytes("全自動突擊"),
                    Encoding.UTF8.GetBytes("以高速衝向目標。"),
                ],
                [11u] = [Encoding.UTF8.GetBytes("甲的專屬說明。"), [], [], [], []],
                [12u] = [Encoding.UTF8.GetBytes("乙的專屬說明。"), [], [], [], []],
            },
            ["Mount"] = new()
            {
                [20u] = [Encoding.UTF8.GetBytes("魔導裝甲"), []],
            },
            ["MountTransient"] = new()
            {
                [20u] =
                [
                    Encoding.UTF8.GetBytes("以魔導技術驅動的坐騎。"),
                    Encoding.UTF8.GetBytes("經過全天候改造的強化機體。"),
                    Encoding.UTF8.GetBytes("可靠的鋼鐵夥伴！"),
                ],
            },
            ["Ornament"] = new() { [30u] = [Encoding.UTF8.GetBytes("優雅陽傘"), []] },
            ["OrnamentTransient"] = new() { [30u] = [Encoding.UTF8.GetBytes("撐起一把精緻的手工陽傘。")] },
            ["ConfigKey"] = new()
            {
                [1u] = [Encoding.UTF8.GetBytes("AUTO_SHEATHE"), Encoding.UTF8.GetBytes("非戰鬥時自動收起武器")],
                [2u] = [Encoding.UTF8.GetBytes("REALTIME_REFL"), Encoding.UTF8.GetBytes("即時反射品質")],
            },
            ["Addon"] = new()
            {
                [2u] = [Encoding.UTF8.GetBytes("反鋸齒與螢幕解析度設定")],
            },
        };

        var collectibles = CollectibleLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishCompanions:
            [
                (10u, "Wind-up Bahamut", ""),
                (11u, "Duplicate Doll", ""),
                (12u, "Duplicate Doll", ""),
            ],
            englishCompanionTransients:
            [
                (
                    10u,
                    "A clockwork-driven miniature puppet.",
                    "Forged by the Garlean mechanization division.",
                    "Flawless—Cid",
                    "Auto-Assault",
                    "Charges the target at high-speed."
                ),
                (11u, "Shared description.", "", "", "", ""),
                (12u, "Shared description.", "", "", "", ""),
            ],
            englishMounts: [(20u, "Magitek-Armored Walker", "")],
            englishMountTransients:
            [
                (
                    20u,
                    "A magitek-powered steed.",
                    "Refitted for all-weather mechanization.",
                    "A trusty steel-clad partner!"
                ),
            ],
            englishOrnaments: [(30u, "Hand-Crafted Parasol", "")],
            englishOrnamentTransients: [(30u, "Hold an elegant hand-crafted parasol.")]);

        // Intra-word dash wraps preserve '-'/'—' without inserting a space.
        Assert.True(collectibles.TryResolveCompanionByEnglish("Wind-\rup Bahamut", out var cnMinion));
        Assert.Equal("迷你巴哈姆特", cnMinion);
        Assert.True(collectibles.TryResolveMinionTextByEnglish("A clockwork-\rdriven miniature puppet.", out var cnDesc));
        Assert.Equal("以發條驅動的小型人偶。", cnDesc);
        Assert.True(collectibles.TryResolveMinionTextByEnglish("Flawless—\rCid", out var cnQuote));
        Assert.Equal("「完美無瑕。」——席德", cnQuote);
        Assert.True(collectibles.TryResolveCollectibleTextByEnglish("Refitted for all-\rweather mechanization.", out var cnDashMount));
        Assert.Equal("經過全天候改造的強化機體。", cnDashMount);

        // Soft-hyphen wraps (-\r / -\n) retry without the soft-hyphen dash.
        Assert.True(collectibles.TryResolveMinionTextByEnglish("Forged by the Garlean mecha-\rnization division.", out var cnSoftMinion));
        Assert.Equal("由加雷馬帝國機械化部隊打造。", cnSoftMinion);
        Assert.True(collectibles.TryResolveCollectibleTextByEnglish("Refitted for all-weather mecha-\rnization.", out var cnSoftMount));
        Assert.Equal("經過全天候改造的強化機體。", cnSoftMount);
        Assert.True(collectibles.TryResolveOrnamentByEnglish("Hand-\rCrafted Parasol", out var cnOrn));
        Assert.Equal("優雅陽傘", cnOrn);
        Assert.True(collectibles.TryResolveCollectibleTextByEnglish("Hold an ele-\rgant hand-crafted parasol.", out var cnOrnDesc));
        Assert.Equal("撐起一把精緻的手工陽傘。", cnOrnDesc);

        // Off-frame English transient details populate _selectedOverrides without IDataManager.
        Assert.True(collectibles.TryResolveCompanionDetailById(10u, out var compDetail));
        Assert.Equal("A clockwork-driven miniature puppet.", compDetail.EnglishDescription);
        Assert.Equal("Forged by the Garlean mechanization division.", compDetail.EnglishDescriptionEnhanced);
        Assert.Equal("Flawless—Cid", compDetail.EnglishTooltip);
        Assert.Equal("Auto-Assault", compDetail.EnglishSpecialActionName);
        Assert.Equal("Charges the target at high-speed.", compDetail.EnglishSpecialActionDescription);

        Assert.True(collectibles.TryResolveMountDetailById(20u, out var mountDetail));
        Assert.Equal("A magitek-powered steed.", mountDetail.EnglishDescription);
        Assert.Equal("Refitted for all-weather mechanization.", mountDetail.EnglishDescriptionEnhanced);
        Assert.Equal("A trusty steel-clad partner!", mountDetail.EnglishTooltip);

        // Selected override disambiguates duplicate ID 12 over ID 11 AND resolves soft-hyphen wraps.
        var minionOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CollectibleHandler.PopulateSelectedOverridesForSelection(
            CollectibleTextPolicy.MinionNoteBookAddon,
            12u,
            collectibles,
            minionOverrides);
        Assert.True(CollectibleTextPolicy.TryTranslatePlainText(
            CollectibleTextPolicy.MinionNoteBookAddon,
            "Shared descrip-\rtion.",
            collectibles,
            minionOverrides,
            out var overrideCn,
            out _));
        Assert.Equal("乙的專屬說明。", overrideCn);

        var mountOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CollectibleHandler.PopulateSelectedOverridesForSelection(
            CollectibleTextPolicy.MountNoteBookAddon,
            20u,
            collectibles,
            mountOverrides);
        Assert.True(CollectibleTextPolicy.TryTranslatePlainText(
            CollectibleTextPolicy.MountNoteBookAddon,
            "Refitted for all-weather mecha-\rnization.",
            collectibles,
            mountOverrides,
            out var mountOverrideCn,
            out _));
        Assert.Equal("經過全天候改造的強化機體。", mountOverrideCn);

        // MenuLookup preserves intra-word dashes and retries soft-hyphen wraps.
        var menus = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishAddons: [(2u, "Anti-aliasing and Screen Resolution Settings", false)],
            englishConfigKeys: [(1u, "Auto-sheathe weapon when not in battle"), (2u, "Real-time Reflections")]);

        Assert.True(menus.TryResolveMenuLabel("Auto-\rsheathe weapon when not in battle", out var cfg1));
        Assert.Equal("非戰鬥時自動收起武器", cfg1);
        Assert.True(menus.TryResolveMenuLabel("Real-\rtime Reflections", out var cfg2));
        Assert.Equal("即時反射品質", cfg2);
        Assert.True(menus.TryResolveMenuLabel("Anti-\raliasing and Screen Resolution Settings", out var addonDash));
        Assert.Equal("反鋸齒與螢幕解析度設定", addonDash);
        Assert.True(menus.TryResolveMenuLabel("Anti-aliasing and Screen Reso-\rlution Settings", out var addonSoft));
        Assert.Equal("反鋸齒與螢幕解析度設定", addonSoft);
    }

    [Fact]
    public void TitleLookupAndHandlers_ResolveGenderNeutralEnglishTitlesByPlayerSex()
    {
        var raw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Title"] = new()
            {
                [51u] = [Encoding.UTF8.GetBytes("拾荒男爵"), Encoding.UTF8.GetBytes("拾荒女爵")],
                [60u] = [Encoding.UTF8.GetBytes("捕魚之王"), Encoding.UTF8.GetBytes("捕魚女王")],
            },
        };

        var collectibles = CollectibleLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishTitles:
            [
                (51u, "Lord of the Fetch", "Lady of the Fetch"),
                (60u, "Master Fisher", "Master Fisher"),
            ]);

        // Gender-neutral English title resolves masculine vs feminine Chinese based on isFemale.
        Assert.True(collectibles.TryResolveTitleByEnglish("Master Fisher", out var maleTitle, isFemale: false));
        Assert.Equal("捕魚之王", maleTitle);
        Assert.True(collectibles.TryResolveTitleByEnglish("Master Fisher", out var femaleTitle, isFemale: true));
        Assert.Equal("捕魚女王", femaleTitle);

        // Distinct English masculine/feminine titles still resolve regardless of flag.
        Assert.True(collectibles.TryResolveTitleByEnglish("Lady of the Fetch", out var distinctFem, isFemale: false));
        Assert.Equal("拾荒女爵", distinctFem);
        Assert.True(collectibles.TryResolveTitleByEnglish("Lord of the Fetch", out var distinctMasc, isFemale: true));
        Assert.Equal("拾荒男爵", distinctMasc);

        // CollectibleHandler on TitleList reflects player sex with brackets preserved.
        var swapper = CreateSwapper();
        var titleAddon = Alloc<AtkUnitBase>();
        var titleRoot = Alloc<AtkResNode>();
        titleRoot->Width = 360;
        titleAddon->RootNode = titleRoot;
        titleAddon->IsVisible = true;
        var titleNode = AllocTextNode("«Master Fisher»", width: 220, height: 22, parent: titleRoot);
        titleRoot->ChildNode = (AtkResNode*)titleNode;

        Assert.True(CollectibleHandler.TranslateAddonCore(
            swapper,
            CollectibleTextPolicy.TitleListAddon,
            titleAddon,
            collectibles,
            isFemale: false));
        Assert.Equal("«捕魚之王»", ReadNodeText(titleNode));

        swapper.ClearAddon(CollectibleTextPolicy.TitleListAddon, titleAddon);
        Assert.True(CollectibleHandler.TranslateAddonCore(
            swapper,
            CollectibleTextPolicy.TitleListAddon,
            titleAddon,
            collectibles,
            isFemale: true));
        Assert.Equal("«捕魚女王»", ReadNodeText(titleNode));

        // MenuChromeHandler on Character reflects player sex for titles too.
        var surfaceLookup = NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [],
            [],
            extras: new NativeSurfaceExtraSheets(CollectibleLookup: collectibles));
        var charAddon = Alloc<AtkUnitBase>();
        var charRoot = Alloc<AtkResNode>();
        charRoot->Width = 420;
        charAddon->RootNode = charRoot;
        charAddon->IsVisible = true;
        var charTitleNode = AllocTextNode("«Master Fisher»", width: 220, height: 22, parent: charRoot);
        charRoot->ChildNode = (AtkResNode*)charTitleNode;
        var exclusions = new MenuExclusionContext();

        Assert.True(MenuChromeHandler.TranslateAddonCore(
            swapper,
            MenuChromeTextPolicy.CharacterAddon,
            charAddon,
            surfaceLookup,
            translateMenus: false,
            translateCollectibles: true,
            in exclusions,
            isFemale: true));
        Assert.Equal("«捕魚女王»", ReadNodeText(charTitleNode));
    }

    [Fact]
    public void MenuLookup_LogFilterAndLogKind_IndexesStaticDisplayStringsAndSkipsExamplesAndMacros()
    {
        byte[] binaryMacroBytes = [0x02, 0x08, 0x01, 0x03, .. Encoding.UTF8.GetBytes("動態頻道")];

        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["LogFilter"] = new()
            {
                // Real LogFilter.exh layout: slot 0 = Name, slot 1 = Example.
                [10u] = [Encoding.UTF8.GetBytes("系統訊息"), Encoding.UTF8.GetBytes("這是一條範例訊息。")],
                [11u] = [[], Encoding.UTF8.GetBytes("空名稱範例")],
            },
            ["LogKind"] = new()
            {
                // Real LogKind.exh layout: slot 0 = Format (static labels only; macro formats skipped).
                [20u] = [Encoding.UTF8.GetBytes("公告")],
                [21u] = [Encoding.UTF8.GetBytes("<StringParameter(1)/>：訊息")],
                [22u] = [binaryMacroBytes],
                [23u] = [[]],
            },
        };
        var fallbackRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["LogFilter"] = new()
            {
                [11u] = [Encoding.UTF8.GetBytes("后备频道过滤"), Encoding.UTF8.GetBytes("后备范例")],
            },
            ["LogKind"] = new()
            {
                [23u] = [Encoding.UTF8.GetBytes("后备公告类型")],
            },
        };

        var lookup = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRaw,
            englishLogFilters:
            [
                (10u, "System Messages"),
                (11u, "Fallback Filter"),
            ],
            englishLogKinds:
            [
                (20u, "Announcements"),
                (21u, "<StringParameter(1)/>: Message"),
                (22u, "Dynamic Binary Kind"),
                (23u, "Fallback Log Kind"),
            ]);

        // LogFilter slot 0 Name resolves (including S->T fallback); slot 1 Example is never indexed.
        Assert.True(lookup.TryResolveMenuLabel("System Messages", out var sysFilterCn));
        Assert.Equal("系統訊息", sysFilterCn);
        Assert.True(lookup.TryResolveMenuLabel("Fallback Filter", out var fbFilterCn));
        Assert.Equal("後備頻道過濾", fbFilterCn);
        Assert.False(lookup.TryResolveMenuLabel("這是一條範例訊息。", out _));

        // LogKind slot 0 static rows resolve (including fallback); text & binary macro rows are skipped.
        Assert.True(lookup.TryResolveMenuLabel("Announcements", out var annCn));
        Assert.Equal("公告", annCn);
        Assert.True(lookup.TryResolveMenuLabel("Fallback Log Kind", out var fbKindCn));
        Assert.Equal("後備公告類型", fbKindCn);
        Assert.False(lookup.TryResolveMenuLabel("<StringParameter(1)/>: Message", out _));
        Assert.False(lookup.TryResolveMenuLabel("Dynamic Binary Kind", out _));
    }

    [Fact]
    public void MenuChromeHandler_ExpandedAllowlist_TranslatesAllNewAddonsAndYieldsWhenOtherMenusSuperseded()
    {
        string[] expectedAddons =
        [
            MenuChromeTextPolicy.CharacterAddon,
            MenuChromeTextPolicy.CharacterStatusAddon,
            MenuChromeTextPolicy.CharacterClassAddon,
            MenuChromeTextPolicy.CharacterReputeAddon,
            MenuChromeTextPolicy.CharacterInspectAddon,
            MenuChromeTextPolicy.ConfigSystemAddon,
            MenuChromeTextPolicy.ConfigCharacterAddon,
            MenuChromeTextPolicy.ConfigKeybindAddon,
            MenuChromeTextPolicy.SystemMenuAddon,
            MenuChromeTextPolicy.MainCommandAddon,
            MenuChromeTextPolicy.MainMenuSmallAddon,
            MenuChromeTextPolicy.HudLayoutScreenAddon,
            MenuChromeTextPolicy.HudLayoutWindowAddon,
            MenuChromeTextPolicy.CurrencyAddon,
        ];

        Assert.Equal(expectedAddons.Length, MenuChromeTextPolicy.AllowedAddons.Count);
        foreach (var addonName in expectedAddons)
            Assert.True(MenuChromeTextPolicy.IsAllowedAddon(addonName), $"Expected allowlisted addon: {addonName}");

        // CharacterInspect is a character profile addon (hosts CollectibleNames too); the other 7 new addons are not.
        Assert.True(MenuChromeTextPolicy.IsCharacterProfileAddon(MenuChromeTextPolicy.CharacterAddon));
        Assert.True(MenuChromeTextPolicy.IsCharacterProfileAddon(MenuChromeTextPolicy.CharacterStatusAddon));
        Assert.True(MenuChromeTextPolicy.IsCharacterProfileAddon(MenuChromeTextPolicy.CharacterInspectAddon));
        string[] nonProfileNewAddons =
        [
            MenuChromeTextPolicy.ConfigKeybindAddon,
            MenuChromeTextPolicy.SystemMenuAddon,
            MenuChromeTextPolicy.MainCommandAddon,
            MenuChromeTextPolicy.MainMenuSmallAddon,
            MenuChromeTextPolicy.HudLayoutScreenAddon,
            MenuChromeTextPolicy.HudLayoutWindowAddon,
            MenuChromeTextPolicy.CurrencyAddon,
        ];
        foreach (var addonName in nonProfileNewAddons)
            Assert.False(MenuChromeTextPolicy.IsCharacterProfileAddon(addonName));

        // Verify all 7 non-profile new addons translate static menu labels, skip editable inputs, and restore cleanly.
        var surfaceLookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();
        var exclusions = new MenuExclusionContext();

        foreach (var addonName in nonProfileNewAddons)
        {
            var addon = Alloc<AtkUnitBase>();
            var root = Alloc<AtkResNode>();
            root->Width = 420;
            addon->RootNode = root;
            addon->IsVisible = true;

            var labelNode = AllocTextNode("Display Settings", width: 200, height: 22, parent: root);
            var numericNode = AllocTextNode("2,000", width: 80, height: 20, parent: root);
            var inputText = AllocTextNode("Screen Resolution", width: 180, height: 20, parent: root);
            var inputComp = AllocComponentNode(ComponentType.TextInput, [inputText]);

            root->ChildNode = (AtkResNode*)labelNode;
            labelNode->AtkResNode.NextSiblingNode = (AtkResNode*)numericNode;
            numericNode->AtkResNode.NextSiblingNode = (AtkResNode*)inputComp;

            Assert.True(MenuChromeHandler.TranslateAddonCore(
                swapper,
                addonName,
                addon,
                surfaceLookup,
                translateMenus: true,
                translateCollectibles: false,
                in exclusions));
            Assert.Equal("顯示設定", ReadNodeText(labelNode));
            Assert.Equal("2,000", ReadNodeText(numericNode));
            Assert.Equal("Screen Resolution", ReadNodeText(inputText));

            swapper.ClearAddon(addonName, addon);
            Assert.Equal("Display Settings", ReadNodeText(labelNode));
        }

        // Verify SupersededByPageSurface: when OtherMenus is actively served in NativePage, Menus yields cleanly
        // across all menu-only addons while CharacterInspect stays enabled only for CollectibleNames.
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;

        config.MenuSettings.Mode = DisplayMode.InGameText;
        config.CollectibleNameSettings.Mode = DisplayMode.InGameText;
        config.OtherMenuSettings.Mode = DisplayMode.NativePage;

        // Before NativePage serves OtherMenus, Menus still runs in InGameText.
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
        Assert.True(MenuChromeTextPolicy.IsMenusInGameText(config));
        Assert.True(MenuChromeTextPolicy.IsAddonEnabled(config, MenuChromeTextPolicy.SystemMenuAddon));
        Assert.True(MenuChromeTextPolicy.IsAddonEnabled(config, MenuChromeTextPolicy.CharacterInspectAddon));

        // Once NativePage serves OtherMenus, Menus yields while CollectibleNames stays independent.
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.OtherMenus]);
        Assert.False(MenuChromeTextPolicy.IsMenusInGameText(config));
        Assert.Equal(DisplayMode.Off, NativeUiPolicy.ModeFor(config, TranslationSurface.Menus));
        foreach (var addonName in nonProfileNewAddons)
            Assert.False(MenuChromeTextPolicy.IsAddonEnabled(config, addonName));
        Assert.True(MenuChromeTextPolicy.IsAddonEnabled(config, MenuChromeTextPolicy.CharacterInspectAddon));

        config.CollectibleNameSettings.Mode = DisplayMode.Off;
        Assert.False(MenuChromeTextPolicy.IsAddonEnabled(config, MenuChromeTextPolicy.CharacterInspectAddon));
        Assert.False(MenuChromeTextPolicy.IsAnyMenuChromeInGameText(config));
    }

    [Fact]
    public void CharacterInspectAndConfigKeybind_SafetyGuards_SkipBuddyInspectPlayerAuthoredTextAndActiveKeybindEdit()
    {
        var surfaceLookup = CreateSampleSurfaceLookup();
        var swapper = CreateSwapper();

        // 1. Buddy inspect MUST skip CharacterInspect completely.
        var buddySnapshot = new CharacterInspectSnapshot(
            CurrentEntityId: 0x1000_0042u,
            SelectedItemSlot: 0,
            IsBuddyInspect: true,
            FreeCompanyName: null,
            SearchComment: null);
        Assert.True(MenuChromeHandler.ShouldSkipCharacterInspect(in buddySnapshot));

        var playerSnapshot = new CharacterInspectSnapshot(
            CurrentEntityId: 0x1000_0099u,
            SelectedItemSlot: 2,
            IsBuddyInspect: false,
            FreeCompanyName: "Knights of the Round",
            SearchComment: "Looking for static!\nAttributes and Paladin welcome.");
        Assert.False(MenuChromeHandler.ShouldSkipCharacterInspect(in playerSnapshot));

        // Signature changes whenever CurrentEntityId, SelectedItemSlot, or IsBuddyInspect changes.
        var sigBase = MenuChromeHandler.ComputeCharacterInspectSignature(0x1000_0099u, 2, false);
        Assert.NotEqual(sigBase, MenuChromeHandler.ComputeCharacterInspectSignature(0x1000_0100u, 2, false));
        Assert.NotEqual(sigBase, MenuChromeHandler.ComputeCharacterInspectSignature(0x1000_0099u, 3, false));
        Assert.NotEqual(sigBase, MenuChromeHandler.ComputeCharacterInspectSignature(0x1000_0099u, 2, true));

        // 2. CharacterInspect exclusion merge protects inspected player name, FC name/tag, home/current world,
        //    and wrapped/multi-line search comment while still translating static UI labels & collectibles.
        var baseExclusions = new MenuExclusionContext(
            PlayerName: "Cloud Strife",
            FreeCompanyName: "Avalanche",
            FreeCompanyTag: "AVAL",
            WorldName: "Gilgamesh",
            HomeWorldName: "Balmung");
        var inspectedEntity = new InspectedEntityInfo(
            PlayerName: "Tifa Lockhart",
            FreeCompanyTag: "KOTR",
            WorldName: "Cactuar",
            HomeWorldName: "Sargatanas");
        var mergedExclusions = MenuChromeHandler.BuildCharacterInspectExclusions(
            in baseExclusions,
            in playerSnapshot,
            inspectedEntity);

        var inspectAddon = Alloc<AtkUnitBase>();
        var root = Alloc<AtkResNode>();
        root->Width = 480;
        inspectAddon->RootNode = root;
        inspectAddon->IsVisible = true;

        var inspectedNameNode = AllocTextNode("Tifa Lockhart", width: 200, height: 22, parent: root);
        var inspectedWorldHeader = AllocTextNode("Tifa Lockhart (Sargatanas)", width: 240, height: 22, parent: root);
        var inspectedFcNameNode = AllocTextNode("Knights of the Round", width: 200, height: 20, parent: root);
        var inspectedFcTagNode = AllocTextNode("«KOTR»", width: 120, height: 20, parent: root);
        var inspectedCurrentWorldNode = AllocTextNode("Cactuar", width: 140, height: 20, parent: root);
        var inspectedHomeWorldNode = AllocTextNode("Sargatanas", width: 140, height: 20, parent: root);
        var inspectedCommentNode = AllocTextNode("Looking for static!\rAttributes and Paladin welcome.", width: 320, height: 44, parent: root);
        var titleNode = AllocTextNode("«The Legend»", width: 180, height: 20, parent: root);
        var raceNode = AllocTextNode("Hyur", width: 120, height: 20, parent: root);
        var jobNode = AllocTextNode("Paladin", width: 140, height: 20, parent: root);
        var statLabelNode = AllocTextNode("Critical Hit", width: 160, height: 20, parent: root);
        var statValueNode = AllocTextNode("4,210", width: 80, height: 20, parent: root);

        ChainSiblings(
            root,
            inspectedNameNode,
            inspectedWorldHeader,
            inspectedFcNameNode,
            inspectedFcTagNode,
            inspectedCurrentWorldNode,
            inspectedHomeWorldNode,
            inspectedCommentNode,
            titleNode,
            raceNode,
            jobNode,
            statLabelNode,
            statValueNode);

        Assert.True(MenuChromeHandler.TranslateAddonCore(
            swapper,
            MenuChromeTextPolicy.CharacterInspectAddon,
            inspectAddon,
            surfaceLookup,
            translateMenus: true,
            translateCollectibles: true,
            in mergedExclusions));

        // Static UI chrome & collectibles translate!
        Assert.Equal("«傳說之人»", ReadNodeText(titleNode));
        Assert.Equal("人族", ReadNodeText(raceNode));
        Assert.Equal("騎士", ReadNodeText(jobNode));
        Assert.Equal("暴擊", ReadNodeText(statLabelNode));

        // Inspected player-authored identity, FC, worlds, search comment, and numeric stats stay untouched!
        Assert.Equal("Tifa Lockhart", ReadNodeText(inspectedNameNode));
        Assert.Equal("Tifa Lockhart (Sargatanas)", ReadNodeText(inspectedWorldHeader));
        Assert.Equal("Knights of the Round", ReadNodeText(inspectedFcNameNode));
        Assert.Equal("«KOTR»", ReadNodeText(inspectedFcTagNode));
        Assert.Equal("Cactuar", ReadNodeText(inspectedCurrentWorldNode));
        Assert.Equal("Sargatanas", ReadNodeText(inspectedHomeWorldNode));
        Assert.Equal("Looking for static!\rAttributes and Paladin welcome.", ReadNodeText(inspectedCommentNode));
        Assert.Equal("4,210", ReadNodeText(statValueNode));

        swapper.ClearAddon(MenuChromeTextPolicy.CharacterInspectAddon, inspectAddon);
        Assert.Equal("«The Legend»", ReadNodeText(titleNode));
        Assert.Equal("Paladin", ReadNodeText(jobNode));

        // 3. ConfigKeybind editing guard skips ConfigKeybind only while IsUserEditing is true.
        Assert.True(MenuChromeHandler.ShouldSkipConfigKeybind(MenuChromeTextPolicy.ConfigKeybindAddon, isUserEditing: true));
        Assert.False(MenuChromeHandler.ShouldSkipConfigKeybind(MenuChromeTextPolicy.ConfigKeybindAddon, isUserEditing: false));
        Assert.False(MenuChromeHandler.ShouldSkipConfigKeybind(MenuChromeTextPolicy.ConfigSystemAddon, isUserEditing: true));

        // 4. Delegate overload short-circuits without invoking callback for non-ConfigKeybind addons.
        var keybindCalls = 0;
        Assert.False(MenuChromeHandler.ShouldSkipConfigKeybind(MenuChromeTextPolicy.ConfigSystemAddon, () => { keybindCalls++; return true; }));
        Assert.Equal(0, keybindCalls);
        Assert.True(MenuChromeHandler.ShouldSkipConfigKeybind(MenuChromeTextPolicy.ConfigKeybindAddon, () => { keybindCalls++; return true; }));
        Assert.Equal(1, keybindCalls);

        // 5. CharacterInspect gender resolves from inspected target when present and falls back to local player.
        Assert.True(MenuChromeHandler.ResolveCharacterInspectIsFemale(new InspectedEntityInfo("A", null, null, null, IsFemale: true), localPlayerIsFemale: false));
        Assert.False(MenuChromeHandler.ResolveCharacterInspectIsFemale(new InspectedEntityInfo("A", null, null, null, IsFemale: false), localPlayerIsFemale: true));
        Assert.True(MenuChromeHandler.ResolveCharacterInspectIsFemale(new InspectedEntityInfo("A", null, null, null, IsFemale: null), localPlayerIsFemale: true));
        Assert.False(MenuChromeHandler.ResolveCharacterInspectIsFemale(null, localPlayerIsFemale: false));

        // 6. Search comment is pre-collapsed in BuildCharacterInspectExclusions and CollapseWhitespace reuses collapsed strings.
        var rawCommentSnapshot = new CharacterInspectSnapshot(1u, -1, false, "FC", "  Looking\r\nfor   static!  ");
        var collapsedExclusions = MenuChromeHandler.BuildCharacterInspectExclusions(in baseExclusions, in rawCommentSnapshot, inspectedEntity);
        Assert.Equal("Looking for static!", collapsedExclusions.InspectedSearchComment);
        var alreadyCollapsed = "Looking for static!";
        Assert.Same(alreadyCollapsed, MenuChromeTextPolicy.CollapseWhitespace(alreadyCollapsed));
    }

    [Fact]
    public void TranslateAddonCore_WhenSwapFails_ReturnsFalseForCollectibleAndMenuChrome()
    {
        var surfaceLookup = CreateSampleSurfaceLookup();
        var failingSwapper = new DrawNodeSwapper(new DrawNodeOperations(
            WriteRawNodeText,
            node => node->Height = 500,
            (AtkTextNode* node, out ushort w, out ushort h) =>
            {
                w = node->Width;
                h = 20;
            },
            static (_, text) => ((ushort)(text.Length * 40), 20)));

        var addon = Alloc<AtkUnitBase>();
        addon->IsVisible = true;
        var root = Alloc<AtkResNode>();
        root->Width = 40;
        var node = AllocTextNode("Bahamut", width: 20, height: 20, parent: root);
        node->TextFlags = TextFlags.MultiLine;
        addon->RootNode = root;
        root->ChildNode = (AtkResNode*)node;

        Assert.False(CollectibleHandler.TranslateAddonCore(
            failingSwapper,
            CollectibleTextPolicy.MinionNoteBookAddon,
            addon,
            surfaceLookup.Collectibles!,
            selectedOverrides: null));

        var menuNode = AllocTextNode("Critical Hit", width: 20, height: 20, parent: root);
        menuNode->TextFlags = TextFlags.MultiLine;
        root->ChildNode = (AtkResNode*)menuNode;
        MenuExclusionContext emptyExclusions = default;
        Assert.False(MenuChromeHandler.TranslateAddonCore(
            failingSwapper,
            MenuChromeTextPolicy.CharacterAddon,
            addon,
            surfaceLookup,
            translateMenus: true,
            translateCollectibles: true,
            in emptyExclusions));
    }

    private static NativeSurfaceLookup CreateSampleSurfaceLookup()
    {
        var raw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["Companion"] = new() { [305u] = [Encoding.UTF8.GetBytes("迷你巴哈姆特"), []] },
            ["CompanionTransient"] = new()
            {
                [305u] =
                [
                    Encoding.UTF8.GetBytes("以蠻神為原型打造的發條人偶。"),
                    [],
                    Encoding.UTF8.GetBytes("小小蠻神，大大威嚴。"),
                    [],
                    [],
                ],
            },
            ["CompanionMove"] = new() { [1u] = [Encoding.UTF8.GetBytes("跟隨")] },
            ["Mount"] = new() { [1u] = [Encoding.UTF8.GetBytes("專屬陸行鳥"), []] },
            ["MountTransient"] = new() { [1u] = [[], [], Encoding.UTF8.GetBytes("可靠的旅伴！")] },
            ["Title"] = new()
            {
                [50u] = [Encoding.UTF8.GetBytes("傳說之人"), Encoding.UTF8.GetBytes("傳說之人")],
                [51u] = [Encoding.UTF8.GetBytes("拾荒男爵"), Encoding.UTF8.GetBytes("拾荒女爵")],
            },
            ["Race"] = new() { [1u] = [Encoding.UTF8.GetBytes("人族"), Encoding.UTF8.GetBytes("人族")] },
            ["BaseParam"] = new() { [27u] = [Encoding.UTF8.GetBytes("暴擊"), []] },
            ["ClassJob"] = new() { [19u] = [Encoding.UTF8.GetBytes("騎士"), Encoding.UTF8.GetBytes("PLD"), Encoding.UTF8.GetBytes("騎士"), []] },
            ["ConfigKey"] = new()
            {
                [10u] = [Encoding.UTF8.GetBytes("MOVE_FORE"), Encoding.UTF8.GetBytes("顯示設定")],
                [11u] = [Encoding.UTF8.GetBytes("SCREEN_RES"), Encoding.UTF8.GetBytes("畫面解析度")],
            },
            ["Addon"] = new() { [100u] = [Encoding.UTF8.GetBytes("角色屬性")] },
        };

        var collectibles = CollectibleLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishCompanions: [(305u, "Wind-up Bahamut", "")],
            englishCompanionTransients: [(305u, "A clockwork primal.", "", "Tiny primal, big energy.", "", "")],
            englishCompanionMoves: [(1u, "Obedient")],
            englishMounts: [(1u, "Company Chocobo", "")],
            englishMountTransients: [(1u, "", "", "A trusty steed!")],
            englishTitles: [(50u, "The Legend", "The Legend"), (51u, "Lord of the Fetch", "Lady of the Fetch")],
            englishRaces: [(1u, "Hyur", "Hyur")]);

        var menus = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            raw,
            englishAddons: [(100u, "Attributes", false)],
            englishConfigKeys: [(10u, "Display Settings"), (11u, "Screen Resolution")],
            englishClassJobs: [(19u, "paladin", "paladin")],
            englishBaseParams: [(27u, "Critical Hit")]);

        return NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [],
            [],
            extras: new NativeSurfaceExtraSheets(
                CollectibleLookup: collectibles,
                MenuLookup: menus));
    }

    private DrawNodeSwapper CreateSwapper()
        => new(new DrawNodeOperations(
            setText: (node, utf8) =>
            {
                _setTextCalls++;
                WriteRawNodeText(node, utf8);
            },
            resizeNode: node =>
            {
                _resizeCalls++;
                var text = ReadNodeText(node);
                var lines = Math.Max(1, text.Split('\n').Length);
                node->Height = (ushort)Math.Max((int)node->Height, lines * 18);
            },
            measureNode: (AtkTextNode* node, out ushort width, out ushort height) =>
            {
                var text = ReadNodeText(node);
                width = (ushort)(text.Length * 10);
                height = 18;
            },
            measureText: (_, text) => ((ushort)(text.Length * 10), (ushort)18)));

    private T* Alloc<T>() where T : unmanaged => _atk.Alloc<T>();

    private AtkTextNode* AllocTextNode(string text, ushort width, ushort height, AtkResNode* parent)
        => AllocTextNodeRaw(DrawNodeSwapper.ToNullTerminatedUtf8(text), width, height, parent);

    private AtkTextNode* AllocTextNodeRaw(byte[] utf8NullTerminated, ushort width, ushort height, AtkResNode* parent)
    {
        var node = Alloc<AtkTextNode>();
        node->AtkResNode.Type = NodeType.Text;
        node->AtkResNode.NodeFlags = NodeFlags.Visible;
        node->AtkResNode.ParentNode = parent;
        node->Width = width;
        node->Height = height;
        node->FontSize = 12;
        node->LineSpacing = 14;
        WriteRawNodeText(node, utf8NullTerminated);
        return node;
    }

    private AtkComponentNode* AllocComponentNode(ComponentType componentType, AtkTextNode*[] children)
    {
        var compNode = Alloc<AtkComponentNode>();
        compNode->AtkResNode.Type = (NodeType)1001;
        compNode->AtkResNode.NodeFlags = NodeFlags.Visible;

        var comp = Alloc<AtkComponentBase>();
        var objInfo = Alloc<AtkUldComponentInfo>();
        objInfo->ComponentType = componentType;
        comp->UldManager.Objects = (AtkUldObjectInfo*)objInfo;
        comp->UldManager.ObjectCount = 1;

        if (children.Length > 0)
        {
            var listPtr = (AtkResNode**)NativeMemory.AllocZeroed((nuint)(children.Length * sizeof(nint)));
            _atk.Track((nint)listPtr);
            for (var i = 0; i < children.Length; i++)
                listPtr[i] = (AtkResNode*)children[i];
            comp->UldManager.NodeList = listPtr;
            comp->UldManager.NodeListCount = (ushort)children.Length;
        }

        compNode->Component = comp;
        return compNode;
    }

    private AtkComponentNode* AllocListComponentNode(AtkTextNode* rowText, int allocatedLength, int listLength)
    {
        var compNode = Alloc<AtkComponentNode>();
        compNode->AtkResNode.Type = (NodeType)1001;
        compNode->AtkResNode.NodeFlags = NodeFlags.Visible;

        var listComp = Alloc<AtkComponentList>();
        var objInfo = Alloc<AtkUldComponentInfo>();
        objInfo->ComponentType = ComponentType.List;
        listComp->AtkComponentBase.UldManager.Objects = (AtkUldObjectInfo*)objInfo;
        listComp->AtkComponentBase.UldManager.ObjectCount = 1;
        listComp->ListLength = listLength;
        listComp->AllocatedItemRendererListLength = allocatedLength;

        if (allocatedLength > 0)
        {
            var renderers = (AtkComponentList.ListItem*)NativeMemory.AllocZeroed(
                (nuint)(allocatedLength * sizeof(AtkComponentList.ListItem)));
            _atk.Track((nint)renderers);
            var itemRenderer = Alloc<AtkComponentListItemRenderer>();
            itemRenderer->ButtonTextNode = rowText;
            renderers[0].AtkComponentListItemRenderer = itemRenderer;
            listComp->ItemRendererList = renderers;
        }

        compNode->Component = &listComp->AtkComponentBase;
        return compNode;
    }

    private static void ChainSiblings(AtkResNode* parent, params AtkTextNode*[] nodes)
    {
        if (nodes.Length == 0)
            return;

        parent->ChildNode = (AtkResNode*)nodes[0];
        for (var i = 0; i < nodes.Length - 1; i++)
            nodes[i]->AtkResNode.NextSiblingNode = (AtkResNode*)nodes[i + 1];
    }

    private void WriteRawNodeText(AtkTextNode* node, byte[] utf8NullTerminated)
        => _atk.WriteRawNodeText(node, utf8NullTerminated);

    private static string ReadNodeText(AtkTextNode* node)
        => AtkNodeFixture.ReadNodeText(node);
}
