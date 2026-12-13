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
        Assert.Contains("Warp", sheets);
        Assert.Contains("CustomTalk", sheets);
        Assert.DoesNotContain("Addon", sheets);
        Assert.DoesNotContain("Item", sheets);

        var addonRule = NativeUiPolicy.RuleFor("Addon");
        Assert.NotNull(addonRule);
        Assert.Equal([NativeComponent.Menus], addonRule.Components);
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
        Assert.DoesNotContain(expanded, r => r.Sheet == "ScenarioTree");
        Assert.Contains(expanded, r => r.Sheet == "QuestChapter");
        Assert.Contains(expanded, r => r.Sheet == "ContentTodo");
        Assert.Contains(expanded, r => r.Sheet == "Snipe");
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
        Assert.DoesNotContain("Treasure", rules.Keys);
        Assert.Equal([NativeComponent.Names], NativeUiPolicy.RuleFor("Treasure")!.Components);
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
            ["dungeon"] = [NativeComponent.Talk, NativeComponent.Subtitles],
            ["leve"] = [NativeComponent.Talk, NativeComponent.Selection],
            ["system"] = [NativeComponent.Selection],
            ["guild_order"] = [NativeComponent.Talk, NativeComponent.Selection],
            ["content"] = [NativeComponent.Talk, NativeComponent.Selection],
            ["raid"] = [NativeComponent.Talk, NativeComponent.Selection],
            ["custom"] = [NativeComponent.Talk, NativeComponent.Selection, NativeComponent.Menus],
            ["shop"] = [NativeComponent.Selection, NativeComponent.Menus],
            ["transport"] = [NativeComponent.Talk, NativeComponent.Selection],
            ["warp"] = [NativeComponent.Talk, NativeComponent.Selection],
        };

        Assert.Equal(NativeSheetCatalog.ScriptRoots.Count, expectedOwners.Count);

        var allEnabled = new Configuration { Enabled = true };
        allEnabled.EnableEveryComponent();
        var trackedComponents = NativeUiPolicy.ScriptComponents(allEnabled).ToHashSet();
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

        Assert.Equal(9, multiOwner.Count);
        Assert.Equal([NativeComponent.Talk, NativeComponent.Selection], multiOwner["GoldSaucerTalk"]);
        Assert.Equal([NativeComponent.Talk, NativeComponent.Selection], multiOwner["FateEvent"]);
        Assert.Equal([NativeComponent.BattleTalk, NativeComponent.ChatBubbles], multiOwner["NpcYell"]);
        Assert.Equal([NativeComponent.BattleTalk, NativeComponent.Duties], multiOwner["InstanceContentTextData"]);
        Assert.Equal([NativeComponent.BattleTalk, NativeComponent.Duties], multiOwner["MassivePcContentTextData"]);
        Assert.Equal([NativeComponent.Duties, NativeComponent.BattleTalk], multiOwner["PublicContentTextData"]);
        Assert.Equal([NativeComponent.Talk, NativeComponent.Duties], multiOwner["WKSText"]);
        Assert.Equal([NativeComponent.BattleTalk, NativeComponent.Talk], multiOwner["ContentTalk"]);
        Assert.Equal([NativeComponent.Talk, NativeComponent.Quests], multiOwner["GimmickBill"]);
    }

    [Fact]
    public void PrimarySheetForSelectionIsWarpAndPlaceNameBilingualSlotIsNameOnly()
    {
        Assert.Equal("Warp", NativeUiPolicy.PrimarySheet(NativeComponent.Selection));
        Assert.True(NativeUiPolicy.ScriptPolicyVersion >= 5);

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
    [InlineData("Snipe", NativeComponent.Quests)]
    [InlineData("EventSituationIconTooltip", NativeComponent.Map)]
    [InlineData("AnimaWeapon5Param", NativeComponent.Items)]
    [InlineData("AnimaWeapon5PatternGroup", NativeComponent.Items)]
    [InlineData("InclusionShopWelcomText", NativeComponent.Items)]
    [InlineData("HugeCraftworksNpc", NativeComponent.Items)]
    [InlineData("KTGTypeWordTextData", NativeComponent.Social)]
    [InlineData("RideShootingTextData", NativeComponent.Social)]
    [InlineData("Treasure", NativeComponent.Names)]
    [InlineData("Addon", NativeComponent.Menus)]
    [InlineData("QuickChatTransient", NativeComponent.Menus)]
    [InlineData("Description", NativeComponent.Menus)]
    [InlineData("ContentsTutorial", NativeComponent.Menus)]
    [InlineData("HowTo", NativeComponent.Menus)]
    [InlineData("GuideTitle", NativeComponent.Menus)]
    [InlineData("MultipleHelp", NativeComponent.Menus)]
    [InlineData("PartyContentTextData", NativeComponent.Duties)]
    [InlineData("HWDDevLevelWebText", NativeComponent.Duties)]
    [InlineData("WKSMissionText", NativeComponent.Duties)]
    [InlineData("WKSEmergencyInfoText", NativeComponent.Duties)]
    [InlineData("CSBonusTextData", NativeComponent.Duties)]
    [InlineData("DeepDungeon", NativeComponent.Duties)]
    public void PromotedAndReassignedStaticSheetsHaveExpectedSingleOwner(string sheet, NativeComponent expectedOwner)
    {
        var rule = NativeUiPolicy.RuleFor(sheet);
        Assert.NotNull(rule);
        Assert.Equal([expectedOwner], rule.Components);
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
