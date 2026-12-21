using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativeUiPolicyTests
{
    [Fact]
    public void MasterSwitchGatesEveryComponent()
    {
        var configuration = new Configuration { Enabled = true, NativeUiEnabled = false };
        configuration.TalkSettings.Mode = DisplayMode.NativePage;

        Assert.False(NativeUiPolicy.IsComponentEnabled(configuration, NativeComponent.Talk));
        Assert.Empty(NativeUiPolicy.EnabledRules(configuration));
    }

    [Fact]
    public void TalkOwnsDefaultTalkAndAddonBelongsToSelection()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            SelectionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        var sheets = NativeUiPolicy.EnabledRules(configuration).Select(rule => rule.Sheet).ToHashSet();

        Assert.Contains("DefaultTalk", sheets);
        Assert.DoesNotContain("NpcYell", sheets);
        Assert.Contains("Warp", sheets);
        Assert.Contains("CustomTalk", sheets);
        Assert.DoesNotContain("Addon", sheets);
        Assert.DoesNotContain("Item", sheets);

        var addonRule = NativeUiPolicy.RuleFor("Addon");
        Assert.NotNull(addonRule);
        Assert.Equal([NativeComponent.OtherMenus], addonRule.Components);
    }

    [Fact]
    public void SharedSheetIsServedWhenEitherOwnerIsOn()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            ChatBubblesSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        var rule = NativeUiPolicy.RuleFor("NpcYell");

        Assert.NotNull(rule);
        Assert.True(rule.IsEnabled(configuration));
    }

    [Fact]
    public void NameComponentsAndBilingual_ApplyOnlyToTheEightNameComponents()
    {
        NativeComponent[] expectedComponents =
        [
            NativeComponent.Quests,
            NativeComponent.Names,
            NativeComponent.Interactables,
            NativeComponent.OtherItemNames,
            NativeComponent.Actions,
            NativeComponent.StatusNames,
            NativeComponent.Map,
            NativeComponent.Duties,
        ];

        Assert.Equal(expectedComponents, NativeUiPolicy.NameComponents);
        Assert.DoesNotContain(NativeComponent.Talk, NativeUiPolicy.NameComponents);

        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            NameplateSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            OtherItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
        };

        Assert.False(NativeUiPolicy.IsBilingual(configuration, NativeComponent.Talk));
        Assert.True(NativeUiPolicy.IsBilingual(configuration, NativeComponent.OtherItemNames));
        Assert.Equal(NativePageTextMode.Bilingual, NativeUiPolicy.RuleFor("ENpcResident")!.Mode(configuration));
        Assert.Equal(NativePageTextMode.Chinese, NativeUiPolicy.RuleFor("DefaultTalk")!.Mode(configuration));
    }

    [Fact]
    public void SurfaceForMapsEveryPageComponentToAUniqueSurface()
    {
        var allComponents = Enum.GetValues<NativeComponent>();
        var mapped = allComponents.Select(NativeUiPolicy.SurfaceFor).ToArray();

        Assert.All(mapped, surface => Assert.NotNull(surface));
        Assert.Equal(allComponents.Length, mapped.Distinct().Count());
    }

    [Fact]
    public void UsesRawComponents_TracksEnabledRulesAndMasterSwitch()
    {
        var off = new Configuration { Enabled = false, NativeUiEnabled = true };
        off.TalkSettings.Mode = DisplayMode.NativePage;
        Assert.False(NativeUiPolicy.UsesRawComponents(off));

        var allOff = new Configuration { Enabled = true, NativeUiEnabled = true };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            allOff.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
        Assert.False(NativeUiPolicy.UsesRawComponents(allOff));

        allOff.TalkSettings.Mode = DisplayMode.NativePage;
        Assert.True(NativeUiPolicy.UsesRawComponents(allOff));
    }

    [Fact]
    public void StoryPolicyGatesAutoTalkPageWhileExplicitNativePageStaysOn()
    {
        var autoConfig = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            StoryPages = StoryPagePolicy.All,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.Auto },
        };

        Assert.True(NativeUiPolicy.PageRequested(autoConfig, NativeComponent.Talk));

        autoConfig.StoryPages = StoryPagePolicy.None;
        Assert.False(NativeUiPolicy.PageRequested(autoConfig, NativeComponent.Talk));

        autoConfig.TalkSettings.Mode = DisplayMode.NativePage;
        Assert.True(NativeUiPolicy.PageRequested(autoConfig, NativeComponent.Talk));
    }

    [Fact]
    public void QuestDetailsComponentOwnsQuestAndStoryScriptSheetsEvenWhenTalkIsOff()
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
        };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            config.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
        config.QuestDetailSettings.Mode = DisplayMode.NativePage;

        Assert.Contains(NativeComponent.QuestDetails, NativeUiPolicy.ScriptComponents(config));
        Assert.Contains(NativeComponent.QuestDetails, NativeUiPolicy.ScriptOwnersFor("quest/000/ClsAcn001_00001"));
        Assert.Contains(NativeComponent.QuestDetails, NativeUiPolicy.ScriptOwnersFor("story/000/Prologue_00001"));
        Assert.Contains(NativeComponent.QuestDetails, NativeUiPolicy.ScriptOwnersFor("opening/000/Opening_00001"));
        Assert.DoesNotContain(NativeComponent.QuestDetails, NativeUiPolicy.ScriptOwnersFor("leve/000/Leve_00001"));
        Assert.DoesNotContain(NativeComponent.QuestDetails, NativeUiPolicy.ScriptOwnersFor("guild_order/000/Order_00001"));
        Assert.DoesNotContain(NativeComponent.Quests, NativeUiPolicy.ScriptOwnersFor("quest/000/ClsAcn001_00001"));

        string[] sheetNames =
        [
            "quest/000/ClsAcn001_00001",
            "custom/000/CmnDef_00001",
        ];

        var expanded = NativeUiPolicy.ExpandScripts(config, NativeUiPolicy.EnabledRules(config), sheetNames);
        Assert.Contains(expanded, r => r.Sheet == "quest/000/ClsAcn001_00001");
        Assert.DoesNotContain(expanded, r => r.Sheet == "custom/000/CmnDef_00001");
        Assert.DoesNotContain(expanded, r => r.Sheet == "ScenarioTree");
        Assert.DoesNotContain(expanded, r => r.Sheet == "QuestChapter");
        Assert.Contains(expanded, r => r.Sheet == "ContentTodo");
        Assert.DoesNotContain(expanded, r => r.Sheet == "Snipe");
        Assert.DoesNotContain(expanded, r => r.Sheet == "Fate");

        // Quests owns Quest/CompleteJournal titles, not quest/ scripts or codex/journal detail sheets.
        config.QuestDetailSettings.Mode = DisplayMode.Off;
        config.QuestSettings.Mode = DisplayMode.NativePage;
        var questNamesExpanded = NativeUiPolicy.ExpandScripts(config, NativeUiPolicy.EnabledRules(config), sheetNames);
        Assert.DoesNotContain(questNamesExpanded, r => r.Sheet == "quest/000/ClsAcn001_00001");
        Assert.Contains(questNamesExpanded, r => r.Sheet == "Quest");
        Assert.Contains(questNamesExpanded, r => r.Sheet == "CompleteJournal");
        Assert.DoesNotContain(questNamesExpanded, r => r.Sheet == "QuestChapter");
        Assert.DoesNotContain(questNamesExpanded, r => r.Sheet == "ContentTodo");
        Assert.DoesNotContain(questNamesExpanded, r => r.Sheet == "Snipe");
    }

    [Fact]
    public void SettingsSnapshotDetectsPageAllSheetsChange()
    {
        var configuration = new Configuration { Enabled = true, PageAllSheets = false };
        var before = SettingsSnapshot.Capture(configuration);

        configuration.PageAllSheets = true;
        var after = SettingsSnapshot.Capture(configuration);

        Assert.True(after.Diff(before).PageSettingsChanged);
    }

    [Fact]
    public void ItemRuleBilingualizesNamesAndSingularOnly()
    {
        var itemRule = NativeUiPolicy.RuleFor("Item");
        Assert.NotNull(itemRule);
        Assert.True(itemRule.Bilingual);
        Assert.NotNull(itemRule.BilingualStringSlots);
        Assert.Contains(0, itemRule.BilingualStringSlots);
        Assert.Contains(3, itemRule.BilingualStringSlots);
        Assert.DoesNotContain(2, itemRule.BilingualStringSlots);

        // ENpcBase has no string columns and should not be in the page rules.
        Assert.Null(NativeUiPolicy.RuleFor("ENpcBase"));
    }

    [Fact]
    public void EveryDedicatedComponentHasAPrimarySheet()
    {
        Assert.All(
            Enum.GetValues<NativeComponent>().Where(static c => c != NativeComponent.Others),
            component => Assert.False(string.IsNullOrEmpty(NativeUiPolicy.PrimarySheet(component))));
        Assert.Equal(string.Empty, NativeUiPolicy.PrimarySheet(NativeComponent.Others));
    }

    [Fact]
    public void ActionDescriptionsCanUseNativePageWhileActionsUsesCompatibleNative()
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            ActionSettings = new SurfacePreference { Mode = DisplayMode.InGameText, ShowEnglish = true },
            ActionDescriptionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        Assert.False(NativeUiPolicy.PageRequested(config, NativeComponent.Actions));
        Assert.True(NativeUiPolicy.PageRequested(config, NativeComponent.ActionDescriptions));
        Assert.False(NativeUiPolicy.RuleFor("Action")!.IsEnabled(config));
        Assert.False(NativeUiPolicy.RuleFor("Status")!.IsEnabled(config));
        Assert.True(NativeUiPolicy.RuleFor("ActionTransient")!.IsEnabled(config));
        Assert.True(NativeUiPolicy.RuleFor("TraitTransient")!.IsEnabled(config));
    }

    [Fact]
    public void ScriptRulesCombinePrimaryAndFallbackSheetLists()
    {
        string[] primary = ["DefaultTalk"];
        string[] fallback = ["quest/001/Example_00001"];
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        var rules = NativeUiPolicy.ScriptRules(configuration, primary.Concat(fallback));

        var rule = Assert.Single(rules);
        Assert.Equal("quest/001/Example_00001", rule.Sheet);
        Assert.False(rule.Bilingual);
        Assert.Equal([NativeComponent.Talk], rule.Components);

        configuration.TalkSettings.Mode = DisplayMode.Off;
        Assert.Empty(NativeUiPolicy.ScriptRules(configuration, fallback));
    }

    [Fact]
    public void CustomScriptPagesFollowSelectionAndOtherMenusWhenTalkIsOff()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.Off },
            SelectionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            OtherMenuSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        var rule = Assert.Single(NativeUiPolicy.ScriptRules(configuration, ["custom/000/Example_00001"]));

        Assert.Contains(NativeComponent.Selection, rule.Components);
        Assert.Contains(NativeComponent.OtherMenus, rule.Components);
        Assert.DoesNotContain(NativeComponent.Talk, rule.Components);
    }

    [Fact]
    public void SelectionAndShopsCoverTheSeparateMenuAndVendorSheets()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            SelectionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            ShopSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        var rules = NativeUiPolicy.EnabledRules(configuration).ToDictionary(rule => rule.Sheet);

        Assert.Contains("Warp", rules.Keys);
        Assert.Contains("CustomTalk", rules.Keys);
        Assert.Contains("SpecialShop", rules.Keys);
        Assert.Contains("GilShop", rules.Keys);
        Assert.Contains("TopicSelect", rules.Keys);
        Assert.Contains("InclusionShopCategory", rules.Keys);
        Assert.DoesNotContain("Addon", rules.Keys);
        Assert.DoesNotContain("Treasure", rules.Keys);
        Assert.Equal([NativeComponent.Interactables], NativeUiPolicy.RuleFor("Treasure")!.Components);
    }

    [Fact]
    public void ScriptRootPathsAreRecognized()
    {
        Assert.True(NativeSheetCatalog.IsScriptSheet("quest/006/Example_00001"));
        Assert.True(NativeSheetCatalog.IsScriptSheet("cut_scene/060/VoiceMan_06000"));
        Assert.False(NativeSheetCatalog.IsScriptSheet("DefaultTalk"));
    }

    [Fact]
    public void EveryRuleHasAtLeastOneComponent()
        => Assert.All(NativeUiPolicy.Rules, rule => Assert.NotEmpty(rule.Components));

    [Fact]
    public void SheetNamesAreUnique()
        => Assert.Equal(
            NativeUiPolicy.Rules.Count,
            NativeUiPolicy.Rules.Select(rule => rule.Sheet).Distinct(StringComparer.Ordinal).Count());

    [Fact]
    public void StoryDialogueWithoutSelectionExcludesSelectionSheetsAndMenuScripts()
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
        };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            config.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;

        config.TalkSettings.Mode = DisplayMode.NativePage;
        config.SubtitleSettings.Mode = DisplayMode.NativePage;
        config.BattleTalkSettings.Mode = DisplayMode.NativePage;
        config.ChatBubblesSettings.Mode = DisplayMode.NativePage;
        config.QuestSettings.Mode = DisplayMode.NativePage;
        config.QuestDetailSettings.Mode = DisplayMode.NativePage;

        var enabledRuleList = NativeUiPolicy.EnabledRules(config);
        var enabledSheets = enabledRuleList
            .Select(rule => rule.Sheet)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("GoldSaucerTalk", enabledSheets);
        var goldSaucerRule = Assert.Single(enabledRuleList, rule => string.Equals(rule.Sheet, "GoldSaucerTalk", StringComparison.Ordinal));
        Assert.Equal(ScriptRowFilter.Dialogue, goldSaucerRule.RowFilter);
        Assert.Equal(RowFilterMode.ChoiceColumns, goldSaucerRule.FilterMode);

        Assert.Contains("FateEvent", enabledSheets);
        var fateEventRule = Assert.Single(enabledRuleList, rule => string.Equals(rule.Sheet, "FateEvent", StringComparison.Ordinal));
        Assert.Equal(ScriptRowFilter.Dialogue, fateEventRule.RowFilter);
        Assert.Equal(RowFilterMode.FateEventWidget, fateEventRule.FilterMode);

        string[] forbiddenSelectionSheets =
        [
            "GimmickYesNo",
            "GoldSaucerTextData",
            "Addon",
            "CustomTalk",
            "Warp",
            "WarpLogic",
            "PreHandler",
            "PointMenu",
            "PointMenuString",
            "HalloweenNpcSelect",
            "EventPathMove",
            "OpenContentCandidateName",
        ];

        foreach (var sheet in forbiddenSelectionSheets)
            Assert.DoesNotContain(sheet, enabledSheets);

        var allRootSamples = NativeSheetCatalog.ScriptRoots
            .Select(root => $"{root}/001/Example_00001")
            .ToArray();

        var enabledScriptRules = NativeUiPolicy.ScriptRules(config, allRootSamples);
        var enabledScriptRoots = enabledScriptRules
            .Select(rule => rule.Sheet.Split('/', 2)[0])
            .OrderBy(static root => root, StringComparer.Ordinal)
            .ToArray();

        string[] expectedDialogueRoots =
        [
            "content",
            "custom",
            "cut_scene",
            "dungeon",
            "guild_order",
            "leve",
            "opening",
            "quest",
            "raid",
            "story",
            "transport",
            "warp",
        ];
        Assert.Equal(expectedDialogueRoots, enabledScriptRoots);

        // Shared story roots must strip Selection rows when Selection is Off, while Quests keeps Quest | Ui.
        var byRoot = enabledScriptRules.ToDictionary(rule => rule.Sheet.Split('/', 2)[0], StringComparer.Ordinal);
        const ScriptRowFilter storyWithoutSelection =
            ScriptRowFilter.Dialogue | ScriptRowFilter.Quest | ScriptRowFilter.Ui | ScriptRowFilter.BattleTalk | ScriptRowFilter.ChatBubbles;
        Assert.Equal(storyWithoutSelection, byRoot["quest"].RowFilter);
        Assert.Equal(storyWithoutSelection, byRoot["story"].RowFilter);
        Assert.Equal(storyWithoutSelection, byRoot["opening"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["content"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["custom"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["cut_scene"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["guild_order"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["leve"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["raid"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["transport"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["warp"].RowFilter);
        Assert.Equal(ScriptRowFilter.All, byRoot["dungeon"].RowFilter);

        var transportRules = NativeUiPolicy.ScriptRules(config, ["transport/ChocoboTaxiStand", "transport/Aetheryte"])
            .ToDictionary(rule => rule.Sheet, StringComparer.Ordinal);
        Assert.Equal(2, transportRules.Count);
        Assert.Equal(ScriptRowFilter.Dialogue, transportRules["transport/ChocoboTaxiStand"].RowFilter);
        Assert.Equal(RowFilterMode.ScriptKey, transportRules["transport/ChocoboTaxiStand"].FilterMode);
        Assert.Equal(ScriptRowFilter.Dialogue, transportRules["transport/Aetheryte"].RowFilter);
        Assert.Equal(RowFilterMode.ScriptKey, transportRules["transport/Aetheryte"].FilterMode);
    }

    [Fact]
    public void EveryScriptRootMapsToExpectedOwnersAndTrackedScriptComponents()
    {
        NativeComponent[] questOwners =
        [
            NativeComponent.Talk,
            NativeComponent.QuestDetails,
            NativeComponent.Selection,
            NativeComponent.BattleTalk,
            NativeComponent.ChatBubbles,
        ];

        var expectedOwners = new Dictionary<string, NativeComponent[]>(StringComparer.Ordinal)
        {
            ["cut_scene"] = [NativeComponent.Talk, NativeComponent.Subtitles, NativeComponent.Selection],
            ["quest"] = questOwners,
            ["story"] = questOwners,
            ["opening"] = questOwners,
            ["dungeon"] = [NativeComponent.Talk, NativeComponent.Subtitles],
            ["leve"] = [NativeComponent.Talk, NativeComponent.Selection],
            ["system"] = [NativeComponent.Selection],
            ["guild_order"] = [NativeComponent.Talk, NativeComponent.Selection],
            ["content"] = [NativeComponent.Talk, NativeComponent.Selection],
            ["raid"] = [NativeComponent.Talk, NativeComponent.Selection],
            ["custom"] = [NativeComponent.Talk, NativeComponent.Selection, NativeComponent.OtherMenus],
            ["shop"] = [NativeComponent.Selection, NativeComponent.Shops],
            ["transport"] = [NativeComponent.Talk, NativeComponent.Selection],
            ["warp"] = [NativeComponent.Talk, NativeComponent.Selection],
        };

        Assert.Equal(NativeSheetCatalog.ScriptRoots.Count, expectedOwners.Count);

        var allEnabled = new Configuration { Enabled = true };
        allEnabled.EnableEveryComponent();
        var trackedComponents = NativeUiPolicy.ScriptComponents(allEnabled).ToHashSet();
        Assert.DoesNotContain(NativeComponent.Quests, trackedComponents);
        Assert.DoesNotContain(NativeComponent.Duties, trackedComponents);
        Assert.DoesNotContain(NativeComponent.Map, trackedComponents);

        foreach (var root in NativeSheetCatalog.ScriptRoots)
        {
            var actual = NativeUiPolicy.ScriptOwnersFor($"{root}/001/Example_00001");
            Assert.Equal(expectedOwners[root], actual);
            Assert.All(actual, component => Assert.Contains(component, trackedComponents));
        }

        Assert.Equal(
            [NativeComponent.Talk, NativeComponent.Selection],
            NativeUiPolicy.ScriptOwnersFor("transport/ChocoboTaxiStand"));
        Assert.Equal(
            [NativeComponent.Talk, NativeComponent.Selection],
            NativeUiPolicy.ScriptOwnersFor("transport/Aetheryte"));
    }

    [Fact]
    public void SelectionOwnsSelectionSheetsMenuRootsAndRowFilteredStoryChoices()
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
        };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            config.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;

        config.SelectionSettings.Mode = DisplayMode.NativePage;

        var enabledRuleList = NativeUiPolicy.EnabledRules(config);
        var enabledSheets = enabledRuleList
            .Select(rule => rule.Sheet)
            .ToHashSet(StringComparer.Ordinal);

        string[] expectedSelectionSheets =
        [
            "CustomTalk",
            "EventPathMove",
            "FateEvent",
            "GimmickYesNo",
            "GoldSaucerTalk",
            "HalloweenNpcSelect",
            "OpenContentCandidateName",
            "PointMenu",
            "PointMenuString",
            "PreHandler",
            "Warp",
            "WarpLogic",
        ];

        Assert.Equal(expectedSelectionSheets.OrderBy(static s => s, StringComparer.Ordinal), enabledSheets.OrderBy(static s => s, StringComparer.Ordinal));

        var goldSaucerRule = Assert.Single(enabledRuleList, rule => string.Equals(rule.Sheet, "GoldSaucerTalk", StringComparison.Ordinal));
        Assert.Equal(ScriptRowFilter.Selection, goldSaucerRule.RowFilter);
        Assert.Equal(RowFilterMode.ChoiceColumns, goldSaucerRule.FilterMode);

        var fateEventRule = Assert.Single(enabledRuleList, rule => string.Equals(rule.Sheet, "FateEvent", StringComparison.Ordinal));
        Assert.Equal(ScriptRowFilter.Selection, fateEventRule.RowFilter);
        Assert.Equal(RowFilterMode.FateEventWidget, fateEventRule.FilterMode);

        var allRootSamples = NativeSheetCatalog.ScriptRoots
            .Select(root => $"{root}/001/Example_00001")
            .ToArray();

        var rulesByRoot = NativeUiPolicy.ScriptRules(config, allRootSamples)
            .ToDictionary(rule => rule.Sheet.Split('/', 2)[0], StringComparer.Ordinal);

        string[] expectedFullMenuRoots = ["system"];
        string[] expectedRowFilteredRoots =
        [
            "content",
            "custom",
            "cut_scene",
            "guild_order",
            "leve",
            "opening",
            "quest",
            "raid",
            "shop",
            "story",
            "transport",
            "warp",
        ];

        Assert.Equal(
            expectedFullMenuRoots.Concat(expectedRowFilteredRoots).OrderBy(static r => r, StringComparer.Ordinal),
            rulesByRoot.Keys.OrderBy(static r => r, StringComparer.Ordinal));

        foreach (var root in expectedFullMenuRoots)
            Assert.Equal(ScriptRowFilter.All, rulesByRoot[root].RowFilter);

        foreach (var root in expectedRowFilteredRoots)
        {
            Assert.Equal(ScriptRowFilter.Selection, rulesByRoot[root].RowFilter);
            Assert.Equal(RowFilterMode.ScriptKey, rulesByRoot[root].FilterMode);
        }

        Assert.DoesNotContain("dungeon", rulesByRoot.Keys);

        var transportRules = NativeUiPolicy.ScriptRules(config, ["transport/ChocoboTaxiStand", "transport/Aetheryte"])
            .ToDictionary(rule => rule.Sheet, StringComparer.Ordinal);
        Assert.Equal(ScriptRowFilter.Selection, transportRules["transport/ChocoboTaxiStand"].RowFilter);
        Assert.Equal(RowFilterMode.ScriptKey, transportRules["transport/ChocoboTaxiStand"].FilterMode);
        Assert.Equal(ScriptRowFilter.Selection, transportRules["transport/Aetheryte"].RowFilter);
        Assert.Equal(RowFilterMode.ScriptKey, transportRules["transport/Aetheryte"].FilterMode);
    }

    [Fact]
    public void GoldSaucerTextDataBelongsToGoldSaucerNotTalk()
    {
        var rule = NativeUiPolicy.RuleFor("GoldSaucerTextData");

        Assert.NotNull(rule);
        Assert.Equal([NativeComponent.GoldSaucer], rule.Components);
    }

    [Fact]
    public void NonSelectionMultiOwnerStaticRulesAreOnlyExpectedSharedSheets()
    {
        var multiOwnerRules = NativeUiPolicy.Rules
            .Where(static rule => rule.Components.Length > 1)
            .ToArray();

        var nonSlotGroup = multiOwnerRules
            .Where(static rule => rule.SlotGroups is null)
            .ToDictionary(static rule => rule.Sheet, static rule => rule.Components, StringComparer.Ordinal);
        Assert.Equal(5, nonSlotGroup.Count);
        Assert.Equal([NativeComponent.Talk, NativeComponent.Selection], nonSlotGroup["GoldSaucerTalk"]);
        Assert.Equal([NativeComponent.Talk, NativeComponent.Selection], nonSlotGroup["FateEvent"]);
        Assert.Equal([NativeComponent.BattleTalk, NativeComponent.ChatBubbles], nonSlotGroup["NpcYell"]);
        Assert.Equal([NativeComponent.BattleTalk, NativeComponent.Talk], nonSlotGroup["ContentTalk"]);
        Assert.Equal([NativeComponent.Talk, NativeComponent.QuestDetails], nonSlotGroup["GimmickBill"]);

        var slotGroupRules = multiOwnerRules
            .Where(static rule => rule.SlotGroups is { Length: > 0 })
            .ToArray();
        Assert.NotEmpty(slotGroupRules);

        Assert.All(slotGroupRules, rule =>
        {
            Assert.Equal(rule.Components, rule.SlotGroups!.Select(g => g.Component).ToArray());
            var allSlots = rule.SlotGroups!.SelectMany(g => g.Slots).ToArray();
            Assert.All(rule.SlotGroups!, g => Assert.NotEmpty(g.Slots));
            Assert.Equal(allSlots.Length, allSlots.Distinct().Count());
        });
    }

    [Fact]
    public void PrimarySheetForSelectionIsWarpAndPlaceNameBilingualSlotIsNameOnly()
    {
        Assert.Equal("Warp", NativeUiPolicy.PrimarySheet(NativeComponent.Selection));

        var placeName = NativeUiPolicy.RuleFor("PlaceName");
        Assert.NotNull(placeName);
        Assert.True(placeName.Bilingual);
        Assert.NotNull(placeName.BilingualStringSlots);
        Assert.Equal([0], placeName.BilingualStringSlots);

        Assert.Null(NativeUiPolicy.RuleFor("TerritoryType"));
        Assert.Null(NativeUiPolicy.RuleFor("ScenarioTree"));
    }

    [Theory]
    [InlineData("EventPathMove", NativeComponent.Selection)]
    [InlineData("OpenContentCandidateName", NativeComponent.Selection)]
    [InlineData("CustomTalk", NativeComponent.Selection)]
    [InlineData("Snipe", NativeComponent.OverworldActivities)]
    [InlineData("Fate", NativeComponent.OverworldActivities)]
    [InlineData("Leve", NativeComponent.OverworldActivities)]
    [InlineData("EventSituationIconTooltip", NativeComponent.MapExtras)]
    [InlineData("HousingAethernet", NativeComponent.Map)]
    [InlineData("FishParameter", NativeComponent.CraftingLogs)]
    [InlineData("SubmarineMap", NativeComponent.Voyages)]
    [InlineData("AirshipExplorationPoint", NativeComponent.Voyages)]
    [InlineData("AnimaWeapon5Param", NativeComponent.CraftingLogs)]
    [InlineData("AnimaWeapon5PatternGroup", NativeComponent.CraftingLogs)]
    [InlineData("HugeCraftworksNpc", NativeComponent.CraftingLogs)]
    [InlineData("RecipeSubCategory", NativeComponent.CraftingLogs)]
    [InlineData("InclusionShopWelcomText", NativeComponent.Shops)]
    [InlineData("GilShop", NativeComponent.Shops)]
    [InlineData("SpecialShop", NativeComponent.Shops)]
    [InlineData("TopicSelect", NativeComponent.Shops)]
    [InlineData("InclusionShopCategory", NativeComponent.Shops)]
    [InlineData("KTGTypeWordTextData", NativeComponent.GoldSaucer)]
    [InlineData("RideShootingTextData", NativeComponent.GoldSaucer)]
    [InlineData("EmjVoiceNpc", NativeComponent.GoldSaucer)]
    [InlineData("MinionRules", NativeComponent.GoldSaucer)]
    [InlineData("MinionStage", NativeComponent.GoldSaucer)]
    [InlineData("HousingAppeal", NativeComponent.Housing)]
    [InlineData("MJIText", NativeComponent.Housing)]
    [InlineData("BannerBg", NativeComponent.Portraits)]
    [InlineData("CharaCardBase", NativeComponent.Portraits)]
    [InlineData("GroupPoseStamp", NativeComponent.Portraits)]
    [InlineData("EObjName", NativeComponent.Interactables)]
    [InlineData("Treasure", NativeComponent.Interactables)]
    [InlineData("Companion", NativeComponent.MinionsAndPets)]
    [InlineData("Pet", NativeComponent.MinionsAndPets)]
    [InlineData("PetMirage", NativeComponent.MinionsAndPets)]
    [InlineData("XBMPet", NativeComponent.GoldSaucer)]
    [InlineData("Mount", NativeComponent.CollectibleNames)]
    [InlineData("CharaMakeName", NativeComponent.OtherMenus)]
    [InlineData("Addon", NativeComponent.OtherMenus)]
    [InlineData("QuickChatTransient", NativeComponent.OtherMenus)]
    [InlineData("Description", NativeComponent.Guides)]
    [InlineData("ContentsTutorial", NativeComponent.Guides)]
    [InlineData("HowTo", NativeComponent.Guides)]
    [InlineData("GuideTitle", NativeComponent.Guides)]
    [InlineData("MultipleHelp", NativeComponent.Guides)]
    [InlineData("Achievement", NativeComponent.Achievements)]
    [InlineData("WKSAchievement", NativeComponent.Achievements)]
    [InlineData("PartyContentTextData", NativeComponent.DutyExtraDetails)]
    [InlineData("HWDDevLevelWebText", NativeComponent.DutyExtraDetails)]
    [InlineData("WKSMissionText", NativeComponent.DutyExtraDetails)]
    [InlineData("WKSEmergencyInfoText", NativeComponent.DutyExtraDetails)]
    [InlineData("CSBonusTextData", NativeComponent.DutyExtraDetails)]
    [InlineData("DawnMemberUIParam", NativeComponent.DutyExtraDetails)]
    [InlineData("IKDRoute", NativeComponent.DutyExtraDetails)]
    [InlineData("WKSPlanetSelect", NativeComponent.DutyExtraDetails)]
    [InlineData("WKSText", NativeComponent.Talk)]
    [InlineData("InstanceContentTextData", NativeComponent.BattleTalk)]
    [InlineData("PublicContentTextData", NativeComponent.BattleTalk)]
    [InlineData("AkatsukiNoteString", NativeComponent.CodexAndNotes)]
    [InlineData("CompleteJournal", NativeComponent.Quests)]
    [InlineData("Stain", NativeComponent.ItemCategories)]
    [InlineData("BaseParam", NativeComponent.ActionExtraSystems)]
    [InlineData("LogMessage", NativeComponent.CombatAndLinkedChatLog)]
    [InlineData("DeepDungeon", NativeComponent.Duties)]
    public void PromotedAndReassignedStaticSheetsHaveExpectedSingleOwner(string sheet, NativeComponent expectedOwner)
    {
        var rule = NativeUiPolicy.RuleFor(sheet);
        Assert.NotNull(rule);
        Assert.Equal([expectedOwner], rule.Components);
        Assert.Null(rule.SlotGroups);
    }

    [Fact]
    public void NpcYellAndFateEventEffectiveRowFiltersAdaptToOwnersAndPageAllSheets()
    {
        static Configuration Only(params TranslationSurface[] surfaces)
        {
            var cfg = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var surface in Enum.GetValues<TranslationSurface>())
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
            foreach (var surface in surfaces)
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
            return cfg;
        }

        static NativeSheetRule EffectiveRule(Configuration cfg, string sheet)
            => Assert.Single(NativeUiPolicy.EnabledRules(cfg), r => string.Equals(r.Sheet, sheet, StringComparison.Ordinal));

        var yellBattle = EffectiveRule(Only(TranslationSurface.BattleTalk), "NpcYell");
        Assert.Equal(ScriptRowFilter.BattleTalk, yellBattle.RowFilter);
        Assert.Equal(RowFilterMode.NpcYellOutput, yellBattle.FilterMode);

        var yellBubbles = EffectiveRule(Only(TranslationSurface.ChatBubbles), "NpcYell");
        Assert.Equal(ScriptRowFilter.ChatBubbles, yellBubbles.RowFilter);
        Assert.Equal(RowFilterMode.NpcYellOutput, yellBubbles.FilterMode);

        var yellBoth = EffectiveRule(Only(TranslationSurface.BattleTalk, TranslationSurface.ChatBubbles), "NpcYell");
        Assert.Equal(ScriptRowFilter.All, yellBoth.RowFilter);
        Assert.Equal(RowFilterMode.None, yellBoth.FilterMode);

        var fateTalk = EffectiveRule(Only(TranslationSurface.Talk), "FateEvent");
        Assert.Equal(ScriptRowFilter.Dialogue, fateTalk.RowFilter);
        Assert.Equal(RowFilterMode.FateEventWidget, fateTalk.FilterMode);

        var fateSel = EffectiveRule(Only(TranslationSurface.Selection), "FateEvent");
        Assert.Equal(ScriptRowFilter.Selection, fateSel.RowFilter);
        Assert.Equal(RowFilterMode.FateEventWidget, fateSel.FilterMode);

        var fateBoth = EffectiveRule(Only(TranslationSurface.Talk, TranslationSurface.Selection), "FateEvent");
        Assert.Equal(ScriptRowFilter.All, fateBoth.RowFilter);
        Assert.Equal(RowFilterMode.None, fateBoth.FilterMode);

        var pageAll = new Configuration { Enabled = true, NativeUiEnabled = false, PageAllSheets = true };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            pageAll.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;

        var yellPageAll = EffectiveRule(pageAll, "NpcYell");
        Assert.Equal(ScriptRowFilter.All, yellPageAll.RowFilter);
        Assert.Equal(RowFilterMode.None, yellPageAll.FilterMode);
        Assert.Null(yellPageAll.AllowedStringSlots);

        var fatePageAll = EffectiveRule(pageAll, "FateEvent");
        Assert.Equal(ScriptRowFilter.All, fatePageAll.RowFilter);
        Assert.Equal(RowFilterMode.None, fatePageAll.FilterMode);
        Assert.Null(fatePageAll.AllowedStringSlots);
    }

    [Fact]
    public void SlotGroups_ComputeEffectiveAllowedStringSlotsForPartialAllAndPageAllSheets()
    {
        static Configuration Only(params TranslationSurface[] surfaces)
        {
            var cfg = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var surface in Enum.GetValues<TranslationSurface>())
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
            foreach (var surface in surfaces)
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
            return cfg;
        }

        static NativeSheetRule EffectiveRule(Configuration cfg, string sheet)
            => Assert.Single(NativeUiPolicy.EnabledRules(cfg), r => string.Equals(r.Sheet, sheet, StringComparison.Ordinal));

        (string Sheet, TranslationSurface NameSurface, int[] NameSlots, TranslationSurface DescSurface, int[] DescSlots)[] cases =
        [
            ("Item", TranslationSurface.OtherItemNames, [0, 1, 3], TranslationSurface.ItemDescriptions, [2]),
            ("Status", TranslationSurface.StatusNames, [0], TranslationSurface.StatusDescriptions, [1]),
            ("CraftAction", TranslationSurface.Actions, [0], TranslationSurface.ActionDescriptions, [1]),
            ("ContentRoulette", TranslationSurface.Duties, [0, 1, 2, 4], TranslationSurface.DutyDescriptions, [3]),
            ("ContentsNote", TranslationSurface.Duties, [0], TranslationSurface.DutyDescriptions, [1]),
        ];

        var pageAll = new Configuration { Enabled = true, NativeUiEnabled = false, PageAllSheets = true };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            pageAll.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;

        foreach (var (sheet, nameSurface, nameSlots, descSurface, descSlots) in cases)
        {
            // Name owner only -> exact name slots
            var nameOnlyRule = EffectiveRule(Only(nameSurface), sheet);
            Assert.Equal(nameSlots, nameOnlyRule.AllowedStringSlots);

            // Description owner only -> exact description slots
            var descOnlyRule = EffectiveRule(Only(descSurface), sheet);
            Assert.Equal(descSlots, descOnlyRule.AllowedStringSlots);

            // Both owners enabled -> AllowedStringSlots cleared to null (reuses full bucket)
            var bothRule = EffectiveRule(Only(nameSurface, descSurface), sheet);
            Assert.Null(bothRule.AllowedStringSlots);

            // PageAllSheets -> AllowedStringSlots cleared to null even with individual surfaces Off
            var pageAllRule = EffectiveRule(pageAll, sheet);
            Assert.Null(pageAllRule.AllowedStringSlots);
            Assert.Equal(ScriptRowFilter.All, pageAllRule.RowFilter);
            Assert.Equal(RowFilterMode.None, pageAllRule.FilterMode);
        }
    }

    [Fact]
    public void NativeSheetRuleMode_ReturnsChineseWhenBilingualOwnerIsOffOrBilingualSlotsDoNotIntersectAllowedSlots()
    {
        static Configuration MakeConfig(
            DisplayMode itemsMode,
            bool itemsShowEnglish,
            DisplayMode itemDescMode,
            DisplayMode statusNamesMode = DisplayMode.Off,
            bool statusNamesShowEnglish = true,
            DisplayMode statusDescMode = DisplayMode.Off)
        {
            var cfg = new Configuration { Enabled = true, NativeUiEnabled = true };
            foreach (var surface in Enum.GetValues<TranslationSurface>())
                cfg.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
            cfg.OtherItemNameSettings.Mode = itemsMode;
            cfg.OtherItemNameSettings.ShowEnglish = itemsShowEnglish;
            cfg.ItemDescriptionSettings.Mode = itemDescMode;
            cfg.StatusNameSettings.Mode = statusNamesMode;
            cfg.StatusNameSettings.ShowEnglish = statusNamesShowEnglish;
            cfg.StatusDescriptionSettings.Mode = statusDescMode;
            return cfg;
        }

        // OtherItemNames=Off (even with ShowEnglish=true) + ItemDescriptions=Page -> Chinese mode on Item.
        var itemDescOnlyCfg = MakeConfig(DisplayMode.Off, itemsShowEnglish: true, DisplayMode.NativePage);
        var itemDescRule = Assert.Single(NativeUiPolicy.EnabledRules(itemDescOnlyCfg), r => r.Sheet == "Item");
        Assert.NotNull(itemDescRule.AllowedStringSlots);
        Assert.Equal([2], itemDescRule.AllowedStringSlots);
        Assert.Equal(NativePageTextMode.Chinese, itemDescRule.Mode(itemDescOnlyCfg));

        // OtherItemNames=Page (ShowEnglish=true) + ItemDescriptions=Off -> Bilingual mode on Item.
        var itemNamesOnlyCfg = MakeConfig(DisplayMode.NativePage, itemsShowEnglish: true, DisplayMode.Off);
        var itemNamesRule = Assert.Single(NativeUiPolicy.EnabledRules(itemNamesOnlyCfg), r => r.Sheet == "Item");
        Assert.NotNull(itemNamesRule.AllowedStringSlots);
        Assert.Equal([0, 1, 3], itemNamesRule.AllowedStringSlots);
        Assert.Equal(NativePageTextMode.Bilingual, itemNamesRule.Mode(itemNamesOnlyCfg));

        // StatusNames=Off (ShowEnglish=true) + StatusDescriptions=Page -> Chinese mode on Status.
        var statusDescOnlyCfg = MakeConfig(
            DisplayMode.Off, false, DisplayMode.Off,
            statusNamesMode: DisplayMode.Off, statusNamesShowEnglish: true, statusDescMode: DisplayMode.NativePage);
        var statusDescRule = Assert.Single(NativeUiPolicy.EnabledRules(statusDescOnlyCfg), r => r.Sheet == "Status");
        Assert.NotNull(statusDescRule.AllowedStringSlots);
        Assert.Equal([1], statusDescRule.AllowedStringSlots);
        Assert.Equal(NativePageTextMode.Chinese, statusDescRule.Mode(statusDescOnlyCfg));

        // StatusNames=Page (ShowEnglish=true) + StatusDescriptions=Off -> Bilingual mode on Status.
        var statusNamesOnlyCfg = MakeConfig(
            DisplayMode.Off, false, DisplayMode.Off,
            statusNamesMode: DisplayMode.NativePage, statusNamesShowEnglish: true, statusDescMode: DisplayMode.Off);
        var statusNamesRule = Assert.Single(NativeUiPolicy.EnabledRules(statusNamesOnlyCfg), r => r.Sheet == "Status");
        Assert.NotNull(statusNamesRule.AllowedStringSlots);
        Assert.Equal([0], statusNamesRule.AllowedStringSlots);
        Assert.Equal(NativePageTextMode.Bilingual, statusNamesRule.Mode(statusNamesOnlyCfg));

        // Disjoint AllowedStringSlots vs BilingualStringSlots returns Chinese even when bilingual owner is enabled with ShowEnglish=true.
        var disjointRule = new NativeSheetRule(
            "SyntheticDisjoint",
            [NativeComponent.OtherItemNames],
            Bilingual: true,
            BilingualStringSlots: [0, 3],
            AllowedStringSlots: [2]);
        Assert.Equal(NativePageTextMode.Chinese, disjointRule.Mode(itemNamesOnlyCfg));
    }

    [Fact]
    public void QuestAndContentFinderCondition_HaveExpectedBilingualSlotsAndModes()
    {
        var questRule = NativeUiPolicy.RuleFor("Quest");
        Assert.NotNull(questRule);
        Assert.True(questRule.Bilingual);
        Assert.NotNull(questRule.BilingualStringSlots);
        Assert.Equal([0], questRule.BilingualStringSlots);
        Assert.Equal([NativeComponent.Quests], questRule.Components);

        var cfcRule = NativeUiPolicy.RuleFor("ContentFinderCondition");
        Assert.NotNull(cfcRule);
        Assert.True(cfcRule.Bilingual);
        Assert.NotNull(cfcRule.BilingualStringSlots);
        Assert.Equal([1, 2], cfcRule.BilingualStringSlots);
        // Slot 0 is ShortCode and must never be bilingualized.
        Assert.DoesNotContain(0, cfcRule.BilingualStringSlots);
        Assert.Equal([NativeComponent.Duties], cfcRule.Components);

        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            QuestSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            DutySettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
        };
        Assert.Equal(NativePageTextMode.Bilingual, questRule.Mode(config));
        Assert.Equal(NativePageTextMode.Bilingual, cfcRule.Mode(config));

        config.QuestSettings.ShowEnglish = false;
        config.DutySettings.ShowEnglish = false;
        Assert.Equal(NativePageTextMode.Chinese, questRule.Mode(config));
        Assert.Equal(NativePageTextMode.Chinese, cfcRule.Mode(config));
    }

    [Fact]
    public void McGuffinUIDataBelongsToItemsAndFollowsItemsModeAndShowEnglish()
    {
        var questDetailsOnly = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            QuestDetailSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.InGameText, ShowEnglish = true },
        };
        Assert.DoesNotContain(
            NativeUiPolicy.EnabledRules(questDetailsOnly),
            rule => string.Equals(rule.Sheet, "McGuffinUIData", StringComparison.Ordinal));

        var itemsNativeBilingual = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            OtherItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
        };
        var bilingualRule = Assert.Single(
            NativeUiPolicy.EnabledRules(itemsNativeBilingual),
            rule => string.Equals(rule.Sheet, "McGuffinUIData", StringComparison.Ordinal));
        Assert.Equal([NativeComponent.OtherItemNames], bilingualRule.Components);
        Assert.Equal(NativePageTextMode.Bilingual, bilingualRule.Mode(itemsNativeBilingual));
        Assert.NotNull(bilingualRule.BilingualStringSlots);
        Assert.Equal([0], bilingualRule.BilingualStringSlots);

        var itemsNativeChineseOnly = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            OtherItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = false },
        };
        var chineseRule = Assert.Single(
            NativeUiPolicy.EnabledRules(itemsNativeChineseOnly),
            rule => string.Equals(rule.Sheet, "McGuffinUIData", StringComparison.Ordinal));
        Assert.Equal(NativePageTextMode.Chinese, chineseRule.Mode(itemsNativeChineseOnly));
    }

    [Fact]
    public void NoBlockedSheetsExistInStaticRules_AndBilingualParityCoversSplitNameSheets()
    {
        Assert.All(NativeUiPolicy.Rules, rule => Assert.False(NativeProtection.Default.IsBlockedSheet(rule.Sheet)));
        Assert.Null(NativeUiPolicy.RuleFor("WebURL"));
        Assert.Null(NativeUiPolicy.RuleFor("TextCommandParam"));

        Assert.Equal([0], NativeUiPolicy.RuleFor("Treasure")!.BilingualStringSlots!);
        Assert.Equal([0], NativeUiPolicy.RuleFor("CraftAction")!.BilingualStringSlots!);
        Assert.Equal([0], NativeUiPolicy.RuleFor("GeneralAction")!.BilingualStringSlots!);
        Assert.Equal([0], NativeUiPolicy.RuleFor("Town")!.BilingualStringSlots!);
        Assert.Equal([0], NativeUiPolicy.RuleFor("Weather")!.BilingualStringSlots!);
        Assert.Equal([0], NativeUiPolicy.RuleFor("GatheringPointName")!.BilingualStringSlots!);
        Assert.Equal([0, 1, 4], NativeUiPolicy.RuleFor("ContentRoulette")!.BilingualStringSlots!);
        Assert.Equal([0], NativeUiPolicy.RuleFor("DeepDungeon")!.BilingualStringSlots!);
    }

    [Fact]
    public void All38ComponentsOnEnablesBilingualAndAllowsOthers()
    {
        var configuration = new Configuration { Enabled = true };
        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
        configuration.EnableEveryComponent();

        Assert.Equal(38, Enum.GetValues<NativeComponent>().Length);
        foreach (var component in Enum.GetValues<NativeComponent>())
            Assert.True(NativeUiPolicy.PageRequested(configuration, component));
    }

    [Theory]
    [InlineData("WKSNewMission2", NativeComponent.DutyExtraDetails)]
    [InlineData("WKSAchievement2", NativeComponent.Achievements)]
    [InlineData("WKSMissionToDo2", NativeComponent.QuestDetails)]
    [InlineData("MKDZoneText", NativeComponent.DutyExtraDetails)]
    [InlineData("MKDLore2", NativeComponent.CodexAndNotes)]
    [InlineData("MKDSupportJob2", NativeComponent.ActionExtraSystems)]
    [InlineData("VVDNotebook3", NativeComponent.CodexAndNotes)]
    [InlineData("HWDSeason2", NativeComponent.DutyExtraDetails)]
    [InlineData("IKDRouteBonus", NativeComponent.DutyExtraDetails)]
    [InlineData("HousingExterior2", NativeComponent.Housing)]
    [InlineData("HousingAethernet2", NativeComponent.Map)]
    [InlineData("MJINewBuilding", NativeComponent.Housing)]
    [InlineData("MJIDisposalShopExtra", NativeComponent.Housing)]
    [InlineData("BannerFrame2", NativeComponent.Portraits)]
    [InlineData("CharaCardNew", NativeComponent.Portraits)]
    [InlineData("GroupPoseFilter", NativeComponent.Portraits)]
    [InlineData("TofuExtra", NativeComponent.Portraits)]
    [InlineData("HowToPatch8", NativeComponent.Guides)]
    [InlineData("GuidePageExtra", NativeComponent.Guides)]
    [InlineData("ContentsTutorialExtra", NativeComponent.Guides)]
    [InlineData("SubmarineZone2", NativeComponent.Voyages)]
    [InlineData("AirshipSector2", NativeComponent.Voyages)]
    [InlineData("SpecialShop2", NativeComponent.Shops)]
    [InlineData("Patch8TokenShop", NativeComponent.Shops)]
    [InlineData("AchievementNew", NativeComponent.Achievements)]
    [InlineData("AddonNew", NativeComponent.OtherMenus)]
    [InlineData("LobbyExtra", NativeComponent.OtherMenus)]
    [InlineData("LogMessage2", NativeComponent.CombatAndLinkedChatLog)]
    [InlineData("EObjName2", NativeComponent.Interactables)]
    [InlineData("CompanionNew", NativeComponent.MinionsAndPets)]
    [InlineData("PetActionExtra", NativeComponent.Actions)]
    [InlineData("PetExtra", NativeComponent.MinionsAndPets)]
    [InlineData("MountExtra", NativeComponent.CollectibleNames)]
    [InlineData("RecipePatch8", NativeComponent.CraftingLogs)]
    [InlineData("TuralCraftWorks", NativeComponent.CraftingLogs)]
    [InlineData("ItemUICategory2", NativeComponent.ItemCategories)]
    [InlineData("ActionTransient2", NativeComponent.ActionDescriptions)]
    [InlineData("ContentFinderCondition2", NativeComponent.Duties)]
    [InlineData("ContentFinderConditionTransient2", NativeComponent.DutyDescriptions)]
    [InlineData("FateExtra", NativeComponent.OverworldActivities)]
    [InlineData("GoldSaucerExtra", NativeComponent.GoldSaucer)]
    [InlineData("EmoteExtra", NativeComponent.Social)]
    [InlineData("MovieSubtitle700", NativeComponent.Subtitles)]
    [InlineData("BalloonExtra", NativeComponent.ChatBubbles)]
    [InlineData("DefaultTalkExtra", NativeComponent.Talk)]
    [InlineData("WeatherExtra", NativeComponent.Map)]
    [InlineData("FieldMarker2", NativeComponent.MapExtras)]
    public void ClassifyDynamicSheet_RoutesFuturePatchSheetsToExpectedOwner(
        string sheetName,
        NativeComponent expectedOwner)
        => Assert.Equal(expectedOwner, NativeUiPolicy.ClassifyDynamicSheet(sheetName));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("quest/000/Example_00001")]
    [InlineData("WebURL")]
    [InlineData("TextCommandParam")]
    [InlineData("World")]
    [InlineData("TerritoryType")]
    [InlineData("ScenarioTree")]
    [InlineData("TextCommandNew")]
    [InlineData("XBMPet")]
    [InlineData("WKSPlanetSelect")]
    [InlineData("WKSText")]
    [InlineData("GoldSaucerTalk")]
    [InlineData("FateEvent")]
    [InlineData("HousingAethernet")]
    [InlineData("CompletelyUnknownSheet")]
    public void ClassifyDynamicSheet_ReturnsNullForBlockedExplicitGuardedScriptOrUnknownSheets(string sheetName)
        => Assert.Null(NativeUiPolicy.ClassifyDynamicSheet(sheetName));

    [Fact]
    public void DynamicRulesAndExpandDynamicSheets_RespectEnabledOwnersExplicitRulesAndProtection()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            config.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;

        config.HousingSettings.Mode = DisplayMode.NativePage;
        config.GuideSettings.Mode = DisplayMode.NativePage;
        config.DutyExtraDetailSettings.Mode = DisplayMode.NativePage;

        string[] candidateSheets =
        [
            "HousingExterior2",          // dynamic -> Housing (enabled)
            "HowToPatch8",               // dynamic -> Guides (enabled)
            "WKSNewMission2",            // dynamic -> DutyExtraDetails (enabled)
            "WKSNewMission2",            // duplicate -> deduplicated
            "SpecialShop2",              // dynamic -> Shops (disabled -> excluded)
            "HousingAethernet2",         // dynamic -> Map (disabled -> excluded, NOT Housing!)
            "HousingAethernet",          // explicit static -> Map (disabled -> excluded)
            "HousingAppeal",             // explicit static -> already in baseRules (not duplicated)
            "WKSText",                   // explicit static -> [Talk] (not duplicated)
            "WebURL",                    // protected -> excluded
            "World",                     // protected -> excluded
            "TextCommandNew",            // guarded -> excluded
            "CompletelyUnknownSheet",    // unclassified -> Others only (excluded)
            "quest/000/Example_00001",   // script -> handled by ScriptRules, not DynamicRules
        ];

        var dynamicRules = NativeUiPolicy.DynamicRules(config, candidateSheets);
        Assert.Equal(
            ["HousingExterior2", "HowToPatch8", "WKSNewMission2"],
            dynamicRules.Select(static r => r.Sheet).ToArray());
        Assert.Equal([NativeComponent.Housing], dynamicRules[0].Components);
        Assert.Equal([NativeComponent.Guides], dynamicRules[1].Components);
        Assert.Equal([NativeComponent.DutyExtraDetails], dynamicRules[2].Components);
        Assert.All(dynamicRules, static r => Assert.False(r.Bilingual));

        // ExpandDynamicSheets combines fixed baseRules + scripts + dynamic without duplicating explicit rules.
        config.TalkSettings.Mode = DisplayMode.NativePage;
        var baseRules = NativeUiPolicy.EnabledRules(config);
        var expanded = NativeUiPolicy.ExpandDynamicSheets(config, baseRules, candidateSheets);
        Assert.Contains(expanded, static r => r.Sheet == "HousingExterior2");
        Assert.Contains(expanded, static r => r.Sheet == "HowToPatch8");
        Assert.Contains(expanded, static r => r.Sheet == "WKSNewMission2");
        Assert.Contains(expanded, static r => r.Sheet == "quest/000/Example_00001");
        Assert.Single(expanded, static r => r.Sheet == "HousingAppeal");
        Assert.Single(expanded, static r => r.Sheet == "WKSText");
        Assert.DoesNotContain(expanded, static r => r.Sheet == "SpecialShop2");
        Assert.DoesNotContain(expanded, static r => r.Sheet == "HousingAethernet2");
        Assert.DoesNotContain(expanded, static r => r.Sheet == "CompletelyUnknownSheet");
    }
}

[Collection("NativeUiRuntime")]
public class NativeUiPolicyRuntimeTests
{
    [Fact]
    public void Claims_RequiresServingAndServedComponent()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            OtherItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        NativeUiRuntime.Serving = false;
        Assert.False(NativeUiPolicy.Claims(configuration, NativeComponent.Talk));

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Talk]);
        try
        {
            Assert.True(NativeUiPolicy.Claims(configuration, NativeComponent.Talk));
            Assert.False(NativeUiPolicy.Claims(configuration, NativeComponent.OtherItemNames));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }

    [Fact]
    public void ModeFor_RespectsPageServingAndNonPageModes()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            SubtitleSettings = new SurfacePreference { Mode = DisplayMode.Overlay },
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.Off },
        };

        NativeUiRuntime.Serving = false;
        Assert.Equal(DisplayMode.InGameText, NativeUiPolicy.ModeFor(configuration, TranslationSurface.Talk));
        Assert.True(NativeUiPolicy.IsInGameText(configuration, TranslationSurface.Talk));
        Assert.True(NativeUiPolicy.IsOverlay(configuration, TranslationSurface.Subtitle));
        Assert.False(NativeUiPolicy.IsSurfaceEnabled(configuration, TranslationSurface.Items));

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Talk]);
        try
        {
            Assert.Equal(DisplayMode.NativePage, NativeUiPolicy.ModeFor(configuration, TranslationSurface.Talk));
            Assert.Equal(DisplayMode.Overlay, NativeUiPolicy.ModeFor(configuration, TranslationSurface.Subtitle));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }

    [Fact]
    public void PageAllSheetsOverridesEveryComponentSetting()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = false,
            StoryPages = StoryPagePolicy.None,
            PageSensitiveSheets = false,
            PageAllSheets = true,
        };

        foreach (var surface in Enum.GetValues<TranslationSurface>())
            configuration.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;

        configuration.SurfaceSettingsFor(TranslationSurface.Talk).Mode = DisplayMode.Overlay;
        configuration.SurfaceSettingsFor(TranslationSurface.Items).Mode = DisplayMode.InGameText;

        Assert.Equal(NativeUiPolicy.Rules.Count, NativeUiPolicy.EnabledRules(configuration).Count);

        foreach (var component in Enum.GetValues<NativeComponent>())
            Assert.True(NativeUiPolicy.PageRequested(configuration, component));

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed(Enum.GetValues<NativeComponent>());
        try
        {
            foreach (var surface in Enum.GetValues<TranslationSurface>())
            {
                if (SurfaceRegistry.For(surface).SupportsPage)
                    Assert.Equal(DisplayMode.NativePage, NativeUiPolicy.ModeFor(configuration, surface));
            }
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }

    [Fact]
    public void SubtitlesClaimCutsceneScriptsAndMovieSubtitle()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
        };
        configuration.SubtitleSettings.Mode = DisplayMode.NativePage;

        Assert.Contains(NativeComponent.Subtitles, NativeUiPolicy.ScriptOwnersFor("cut_scene/060/VoiceMan_06000"));
        Assert.Contains(NativeComponent.Subtitles, NativeUiPolicy.ScriptComponents(configuration));

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Subtitles]);
        try
        {
            Assert.True(NativeUiPolicy.Claims(configuration, NativeComponent.Subtitles));
            Assert.Equal(DisplayMode.NativePage, NativeUiPolicy.ModeFor(configuration, TranslationSurface.Subtitle));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }

    [Theory]
    [InlineData("HousingSpecialShop")]
    [InlineData("MJISpecialShop")]
    [InlineData("HousingShopItemCategory")]
    [InlineData("MJIShopItemGroup")]
    public void ClassifyDynamicSheet_RoutesHousingAndMjiShopSheetsToShopsBeforeHousing(string sheetName)
        => Assert.Equal(NativeComponent.Shops, NativeUiPolicy.ClassifyDynamicSheet(sheetName));
}
