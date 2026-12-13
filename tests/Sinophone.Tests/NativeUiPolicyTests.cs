using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

[Collection("NativeUiRuntime")]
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
        Assert.Contains("Addon", sheets);
        Assert.DoesNotContain("Item", sheets);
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
    public void BilingualIsOnlyForShortNames()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            NameplateSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        Assert.Equal(NativePageTextMode.Bilingual, NativeUiPolicy.RuleFor("ENpcResident")!.Mode(configuration));
        Assert.Equal(NativePageTextMode.Chinese, NativeUiPolicy.RuleFor("DefaultTalk")!.Mode(configuration));
    }

    [Fact]
    public void NameComponentsAreTheFourNameSurfaces()
    {
        TranslationSurface[] expectedSurfaces =
            [TranslationSurface.Nameplates, TranslationSurface.Items, TranslationSurface.Actions, TranslationSurface.Map];
        NativeComponent[] expectedComponents =
            [NativeComponent.Names, NativeComponent.Items, NativeComponent.Actions, NativeComponent.Map];

        Assert.Equal(expectedSurfaces, SurfaceRegistry.NameSurfaces.Select(descriptor => descriptor.Surface));
        Assert.Equal(expectedComponents, NativeUiPolicy.NameComponents);
    }

    [Fact]
    public void BilingualIsOnlyForNameComponents()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage, ShowEnglish = true },
        };

        Assert.False(NativeUiPolicy.IsBilingual(configuration, NativeComponent.Talk));
        Assert.True(NativeUiPolicy.IsBilingual(configuration, NativeComponent.Items));
    }

    [Fact]
    public void ClaimsNeedsTheHookToBeServing()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        NativeUiRuntime.Serving = false;
        Assert.False(NativeUiPolicy.Claims(configuration, NativeComponent.Talk));

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Talk]);
        try
        {
            Assert.True(NativeUiPolicy.Claims(configuration, NativeComponent.Talk));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }

    [Fact]
    public void ClaimsIsFalseForAComponentWhosePageWasNotServed()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Talk]);
        try
        {
            Assert.True(NativeUiPolicy.Claims(configuration, NativeComponent.Talk));
            Assert.False(NativeUiPolicy.Claims(configuration, NativeComponent.Items));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }

    [Fact]
    public void SurfaceForMapsEveryPageComponent()
    {
        Assert.Equal(TranslationSurface.Talk, NativeUiPolicy.SurfaceFor(NativeComponent.Talk));
        Assert.Equal(TranslationSurface.Subtitle, NativeUiPolicy.SurfaceFor(NativeComponent.Subtitles));
        Assert.Equal(TranslationSurface.Selection, NativeUiPolicy.SurfaceFor(NativeComponent.Selection));
        Assert.Equal(TranslationSurface.BattleTalk, NativeUiPolicy.SurfaceFor(NativeComponent.BattleTalk));
        Assert.Equal(TranslationSurface.ChatBubbles, NativeUiPolicy.SurfaceFor(NativeComponent.ChatBubbles));
        Assert.Equal(TranslationSurface.Quests, NativeUiPolicy.SurfaceFor(NativeComponent.Quests));
        Assert.Equal(TranslationSurface.Nameplates, NativeUiPolicy.SurfaceFor(NativeComponent.Names));
        Assert.Equal(TranslationSurface.Items, NativeUiPolicy.SurfaceFor(NativeComponent.Items));
        Assert.Equal(TranslationSurface.Actions, NativeUiPolicy.SurfaceFor(NativeComponent.Actions));
        Assert.Equal(TranslationSurface.ActionDescriptions, NativeUiPolicy.SurfaceFor(NativeComponent.ActionDescriptions));
        Assert.Equal(TranslationSurface.Map, NativeUiPolicy.SurfaceFor(NativeComponent.Map));
        Assert.Equal(TranslationSurface.Menus, NativeUiPolicy.SurfaceFor(NativeComponent.Menus));
        Assert.Equal(TranslationSurface.Duties, NativeUiPolicy.SurfaceFor(NativeComponent.Duties));
        Assert.Equal(TranslationSurface.ChatLog, NativeUiPolicy.SurfaceFor(NativeComponent.ChatLog));
        Assert.Equal(TranslationSurface.Social, NativeUiPolicy.SurfaceFor(NativeComponent.Social));
        Assert.Equal(TranslationSurface.Others, NativeUiPolicy.SurfaceFor(NativeComponent.Others));
    }

    [Fact]
    public void ModeForUsesPageThenText()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        NativeUiRuntime.Serving = false;
        Assert.Equal(DisplayMode.InGameText, NativeUiPolicy.ModeFor(configuration, TranslationSurface.Talk));

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Talk]);
        try
        {
            Assert.Equal(DisplayMode.NativePage, NativeUiPolicy.ModeFor(configuration, TranslationSurface.Talk));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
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
    public void QuestsComponentOwnsQuestAndStoryScriptSheetsEvenWhenTalkIsOff()
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
        };
        foreach (var surface in Enum.GetValues<TranslationSurface>())
            config.SurfaceSettingsFor(surface).Mode = DisplayMode.Off;
        config.QuestSettings.Mode = DisplayMode.NativePage;

        Assert.Contains(NativeComponent.Quests, NativeUiPolicy.ScriptComponents(config));
        Assert.Contains(NativeComponent.Quests, NativeUiPolicy.ScriptOwnersFor("quest/000/ClsAcn001_00001"));
        Assert.Contains(NativeComponent.Quests, NativeUiPolicy.ScriptOwnersFor("story/000/Prologue_00001"));
        Assert.Contains(NativeComponent.Quests, NativeUiPolicy.ScriptOwnersFor("opening/000/Opening_00001"));
        Assert.DoesNotContain(NativeComponent.Quests, NativeUiPolicy.ScriptOwnersFor("leve/000/Leve_00001"));
        Assert.DoesNotContain(NativeComponent.Quests, NativeUiPolicy.ScriptOwnersFor("guild_order/000/Order_00001"));

        string[] sheetNames =
        [
            "quest/000/ClsAcn001_00001",
            "custom/000/CmnDef_00001",
        ];

        var expanded = NativeUiPolicy.ExpandScripts(config, NativeUiPolicy.EnabledRules(config), sheetNames);
        Assert.Contains(expanded, r => r.Sheet == "quest/000/ClsAcn001_00001");
        Assert.DoesNotContain(expanded, r => r.Sheet == "custom/000/CmnDef_00001");
        Assert.Contains(expanded, r => r.Sheet == "ScenarioTree");
        Assert.Contains(expanded, r => r.Sheet == "QuestChapter");
        Assert.Contains(expanded, r => r.Sheet == "ContentTodo");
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
        => Assert.All(
            Enum.GetValues<NativeComponent>().Where(static c => c != NativeComponent.Others),
            component => Assert.False(string.IsNullOrEmpty(NativeUiPolicy.PrimarySheet(component))));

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

    [Fact]
    public void CategoriesContainAll16SurfacesWithoutDuplicates()
    {
        var story = SurfaceRegistry.InCategory(SurfaceCategory.StoryDialogue);
        var names = SurfaceRegistry.InCategory(SurfaceCategory.NamesWorld);
        var ui = SurfaceRegistry.InCategory(SurfaceCategory.UiSystems);

        Assert.Equal(6, story.Count);
        Assert.Equal(5, names.Count);
        Assert.Equal(5, ui.Count);
        Assert.Equal(16, story.Concat(names).Concat(ui).Select(d => d.Surface).Distinct().Count());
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
    public void TalkScriptRulesBindToTalkComponent()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        var rules = NativeUiPolicy.TalkScriptRules(configuration, ["quest/001/Example_00001"]);

        var rule = Assert.Single(rules);
        Assert.False(rule.Bilingual);
        Assert.Equal([NativeComponent.Talk], rule.Components);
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
    }

    [Fact]
    public void TalkScriptRulesAreOffWhenTalkIsOff()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.Off },
        };

        Assert.Empty(NativeUiPolicy.TalkScriptRules(configuration, ["quest/001/Example_00001"]));
    }

    [Fact]
    public void CustomScriptPagesFollowSelectionAndMenusWhenTalkIsOff()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.Off },
            SelectionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            MenuSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        var rule = Assert.Single(NativeUiPolicy.ScriptRules(configuration, ["custom/000/Example_00001"]));

        Assert.Contains(NativeComponent.Selection, rule.Components);
        Assert.Contains(NativeComponent.Menus, rule.Components);
        Assert.DoesNotContain(NativeComponent.Talk, rule.Components);
    }

    [Fact]
    public void SelectionCoversTheSeparateMenuSheets()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            SelectionSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
            MenuSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        var rules = NativeUiPolicy.EnabledRules(configuration).ToDictionary(rule => rule.Sheet);

        Assert.Contains("Warp", rules.Keys);
        Assert.Contains("CustomTalk", rules.Keys);
        Assert.Contains("SpecialShop", rules.Keys);
        Assert.Contains("TopicSelect", rules.Keys);
        Assert.Contains("InclusionShopCategory", rules.Keys);
        Assert.Contains("Treasure", rules.Keys);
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

        var enabledRuleList = NativeUiPolicy.EnabledRules(config);
        var enabledSheets = enabledRuleList
            .Select(rule => rule.Sheet)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("GoldSaucerTalk", enabledSheets);
        var goldSaucerRule = Assert.Single(enabledRuleList, rule => string.Equals(rule.Sheet, "GoldSaucerTalk", StringComparison.Ordinal));
        Assert.Equal(ScriptRowFilter.Dialogue, goldSaucerRule.RowFilter);
        Assert.Equal(RowFilterMode.ChoiceColumns, goldSaucerRule.FilterMode);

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

        string[] expectedDialogueRoots = ["cut_scene", "dungeon", "opening", "quest", "raid", "story", "warp"];
        Assert.Equal(expectedDialogueRoots, enabledScriptRoots);

        // Shared story roots must strip Selection rows when Selection is Off.
        var byRoot = enabledScriptRules.ToDictionary(rule => rule.Sheet.Split('/', 2)[0], StringComparer.Ordinal);
        Assert.Equal(
            ScriptRowFilter.Dialogue | ScriptRowFilter.Quest | ScriptRowFilter.BattleTalk | ScriptRowFilter.ChatBubbles,
            byRoot["quest"].RowFilter);
        Assert.Equal(
            ScriptRowFilter.Dialogue | ScriptRowFilter.Quest | ScriptRowFilter.BattleTalk | ScriptRowFilter.ChatBubbles,
            byRoot["story"].RowFilter);
        Assert.Equal(
            ScriptRowFilter.Dialogue | ScriptRowFilter.Quest | ScriptRowFilter.BattleTalk | ScriptRowFilter.ChatBubbles,
            byRoot["opening"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["cut_scene"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["raid"].RowFilter);
        Assert.Equal(ScriptRowFilter.Dialogue, byRoot["warp"].RowFilter);
        Assert.Equal(ScriptRowFilter.All, byRoot["dungeon"].RowFilter);

        var transportRules = NativeUiPolicy.ScriptRules(config, ["transport/ChocoboTaxiStand", "transport/Aetheryte"]);
        var taxiRule = Assert.Single(transportRules);
        Assert.Equal("transport/ChocoboTaxiStand", taxiRule.Sheet);
        Assert.Equal(ScriptRowFilter.Dialogue, taxiRule.RowFilter);
        Assert.Equal(RowFilterMode.ScriptKey, taxiRule.FilterMode);
    }

    [Fact]
    public void EveryScriptRootMapsToExpectedOwnersAndTrackedScriptComponents()
    {
        NativeComponent[] questOwners =
        [
            NativeComponent.Talk,
            NativeComponent.Quests,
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
            ["dungeon"] = [NativeComponent.Talk, NativeComponent.Duties],
            ["leve"] = [NativeComponent.Selection],
            ["system"] = [NativeComponent.Selection],
            ["guild_order"] = [NativeComponent.Selection, NativeComponent.Duties],
            ["content"] = [NativeComponent.Selection, NativeComponent.Duties],
            ["raid"] = [NativeComponent.Talk, NativeComponent.Selection, NativeComponent.Duties],
            ["custom"] = [NativeComponent.Selection, NativeComponent.Menus],
            ["shop"] = [NativeComponent.Selection, NativeComponent.Menus],
            ["transport"] = [NativeComponent.Selection, NativeComponent.Map, NativeComponent.Menus],
            ["warp"] = [NativeComponent.Talk, NativeComponent.Selection, NativeComponent.Map, NativeComponent.Menus],
        };

        Assert.Equal(NativeSheetCatalog.ScriptRoots.Count, expectedOwners.Count);

        var allEnabled = new Configuration { Enabled = true };
        allEnabled.EnableEveryComponent();
        var trackedComponents = NativeUiPolicy.ScriptComponents(allEnabled).ToHashSet();

        foreach (var root in NativeSheetCatalog.ScriptRoots)
        {
            var actual = NativeUiPolicy.ScriptOwnersFor($"{root}/001/Example_00001");
            Assert.Equal(expectedOwners[root], actual);
            Assert.All(actual, component => Assert.Contains(component, trackedComponents));
        }

        Assert.Equal(
            [NativeComponent.Talk, NativeComponent.Selection, NativeComponent.Map, NativeComponent.Menus],
            NativeUiPolicy.ScriptOwnersFor("transport/ChocoboTaxiStand"));
        Assert.Equal(
            [NativeComponent.Selection, NativeComponent.Map, NativeComponent.Menus],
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
            "GimmickYesNo",
            "GoldSaucerTalk",
            "Warp",
            "WarpLogic",
            "CustomTalk",
            "Addon",
            "PreHandler",
            "PointMenu",
            "PointMenuString",
            "HalloweenNpcSelect",
        ];

        Assert.Equal(expectedSelectionSheets.OrderBy(static s => s, StringComparer.Ordinal), enabledSheets.OrderBy(static s => s, StringComparer.Ordinal));

        var goldSaucerRule = Assert.Single(enabledRuleList, rule => string.Equals(rule.Sheet, "GoldSaucerTalk", StringComparison.Ordinal));
        Assert.Equal(ScriptRowFilter.Selection, goldSaucerRule.RowFilter);
        Assert.Equal(RowFilterMode.ChoiceColumns, goldSaucerRule.FilterMode);

        var allRootSamples = NativeSheetCatalog.ScriptRoots
            .Select(root => $"{root}/001/Example_00001")
            .ToArray();

        var rulesByRoot = NativeUiPolicy.ScriptRules(config, allRootSamples)
            .ToDictionary(rule => rule.Sheet.Split('/', 2)[0], StringComparer.Ordinal);

        string[] expectedFullMenuRoots =
        [
            "content",
            "custom",
            "guild_order",
            "leve",
            "shop",
            "system",
            "transport",
        ];
        string[] expectedRowFilteredRoots =
        [
            "cut_scene",
            "opening",
            "quest",
            "raid",
            "story",
            "warp",
        ];

        Assert.Equal(
            expectedFullMenuRoots.Concat(expectedRowFilteredRoots).OrderBy(static r => r, StringComparer.Ordinal),
            rulesByRoot.Keys.OrderBy(static r => r, StringComparer.Ordinal));

        foreach (var root in expectedFullMenuRoots)
            Assert.Equal(ScriptRowFilter.All, rulesByRoot[root].RowFilter);

        foreach (var root in expectedRowFilteredRoots)
            Assert.Equal(ScriptRowFilter.Selection, rulesByRoot[root].RowFilter);

        Assert.DoesNotContain("dungeon", rulesByRoot.Keys);

        var transportRules = NativeUiPolicy.ScriptRules(config, ["transport/ChocoboTaxiStand", "transport/Aetheryte"])
            .ToDictionary(rule => rule.Sheet, StringComparer.Ordinal);
        Assert.Equal(ScriptRowFilter.Selection, transportRules["transport/ChocoboTaxiStand"].RowFilter);
        Assert.Equal(RowFilterMode.ScriptKey, transportRules["transport/ChocoboTaxiStand"].FilterMode);
        Assert.Equal(ScriptRowFilter.All, transportRules["transport/Aetheryte"].RowFilter);
        Assert.Equal(RowFilterMode.None, transportRules["transport/Aetheryte"].FilterMode);
    }

    [Fact]
    public void GoldSaucerTextDataBelongsToSocialNotTalk()
    {
        var rule = NativeUiPolicy.RuleFor("GoldSaucerTextData");

        Assert.NotNull(rule);
        Assert.Equal([NativeComponent.Social], rule.Components);
    }

    [Fact]
    public void NonSelectionMultiOwnerStaticRulesAreOnlyExpectedSharedSheets()
    {
        var multiOwner = NativeUiPolicy.Rules
            .Where(static rule => rule.Components.Length > 1)
            .ToDictionary(static rule => rule.Sheet, static rule => rule.Components, StringComparer.Ordinal);

        Assert.Equal(4, multiOwner.Count);
        Assert.Equal([NativeComponent.Talk, NativeComponent.Selection], multiOwner["GoldSaucerTalk"]);
        Assert.Equal([NativeComponent.Selection, NativeComponent.Menus], multiOwner["CustomTalk"]);
        Assert.Equal([NativeComponent.Selection, NativeComponent.Menus], multiOwner["Addon"]);
        Assert.Equal([NativeComponent.BattleTalk, NativeComponent.ChatBubbles], multiOwner["NpcYell"]);
    }
}

public class NativeTalkPageCoverageTests
{
    [Fact]
    public void StoryPagesCoverEveryTalkSheetAndDialogueScriptRoot()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        Assert.Equal(StoryPagePolicy.All, configuration.StoryPages);
        Assert.All(
            NativeUiPolicy.Rules.Where(rule => rule.Components.Contains(NativeComponent.Talk)),
            rule => Assert.True(rule.IsEnabled(configuration)));

        var sheets = NativeSheetCatalog.ScriptRoots
            .Select(root => $"{root}/001/Example_00001")
            .ToArray();

        var scriptRules = NativeUiPolicy.ScriptRules(configuration, sheets);
        var enabledRoots = scriptRules
            .Select(rule => rule.Sheet.Split('/', 2)[0])
            .OrderBy(static root => root, StringComparer.Ordinal)
            .ToArray();

        string[] expectedDialogueRoots = ["cut_scene", "dungeon", "opening", "quest", "raid", "story", "warp"];
        Assert.Equal(expectedDialogueRoots, enabledRoots);
        Assert.All(scriptRules, rule => Assert.Contains(NativeComponent.Talk, rule.Components));
    }

    [Fact]
    public void All16ComponentsOnEnablesBilingualAndAllowsOthers()
    {
        var configuration = new Configuration { Enabled = true };
        configuration.EnableEveryComponent();

        Assert.True(NativeUiPolicy.PageRequested(configuration, NativeComponent.ActionDescriptions));
        Assert.True(NativeUiPolicy.PageRequested(configuration, NativeComponent.Others));
        Assert.True(NativeUiPolicy.PageRequested(configuration, NativeComponent.Subtitles));
        Assert.True(NativeUiPolicy.PageRequested(configuration, NativeComponent.Quests));
        Assert.True(NativeUiPolicy.PageRequested(configuration, NativeComponent.Duties));
        Assert.True(NativeUiPolicy.PageRequested(configuration, NativeComponent.ChatLog));
        Assert.True(NativeUiPolicy.PageRequested(configuration, NativeComponent.Social));
    }
}
