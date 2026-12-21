using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

/// <summary>
/// Structural invariant tests over <see cref="NativeUiPolicy"/>, <see cref="NativeProtection"/>,
/// <see cref="SheetSlotGroup"/>, bilingual slot rules, dynamic sheet classification, and
/// <see cref="RawExdTranslationLoader.SheetSpecs"/>.
/// </summary>
public class NativeUiPolicyInvariantTests
{
    [Fact]
    public void RuleList_HasNoDuplicatesAndNoBlockedSheets()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rule in NativeUiPolicy.Rules)
        {
            Assert.True(seen.Add(rule.Sheet), $"Duplicate rule for sheet '{rule.Sheet}'.");
            Assert.False(
                NativeProtection.Default.IsBlockedSheet(rule.Sheet),
                $"Dead rule: '{rule.Sheet}' is blocked by NativeProtection.Default.");
            Assert.NotEmpty(rule.Components);
        }
    }

    [Fact]
    public void EveryDedicatedNativeComponent_OwnsAtLeastOneRuleAndValidPrimarySheet()
    {
        foreach (var component in Enum.GetValues<NativeComponent>())
        {
            if (component == NativeComponent.Others)
            {
                Assert.Equal(string.Empty, NativeUiPolicy.PrimarySheet(component));
                continue;
            }

            var primary = NativeUiPolicy.PrimarySheet(component);
            Assert.False(string.IsNullOrWhiteSpace(primary), $"Missing PrimarySheet for {component}.");

            var primaryRule = NativeUiPolicy.RuleFor(primary);
            Assert.NotNull(primaryRule);
            Assert.Contains(component, primaryRule.Components);

            var ownedCount = NativeUiPolicy.Rules.Count(r => r.Components.Contains(component));
            Assert.True(ownedCount > 0, $"{component} owns zero rules in NativeUiPolicy.Rules.");
        }
    }

    [Fact]
    public void SlotGroups_AreDisjointExactAndCollapseWhenAllOwnersEnabled()
    {
        var slotGroupRules = NativeUiPolicy.Rules
            .Where(static r => r.SlotGroups is { Length: > 0 })
            .ToArray();

        Assert.NotEmpty(slotGroupRules);

        foreach (var rule in slotGroupRules)
        {
            var groups = rule.SlotGroups!;
            var seenSlots = new HashSet<int>();
            var groupComponents = new HashSet<NativeComponent>();

            foreach (var group in groups)
            {
                Assert.Contains(group.Component, rule.Components);
                Assert.True(groupComponents.Add(group.Component), $"Duplicate SlotGroup in '{rule.Sheet}' for {group.Component}.");
                Assert.NotEmpty(group.Slots);

                foreach (var slot in group.Slots)
                {
                    Assert.True(slot >= 0, $"Negative slot {slot} in '{rule.Sheet}'.");
                    Assert.True(seenSlots.Add(slot), $"Overlapping slot {slot} in '{rule.Sheet}'.");
                }
            }

            foreach (var owner in rule.Components)
                Assert.Contains(owner, groupComponents);

            // Enabling only one owner yields its exact slot subset.
            foreach (var group in groups)
            {
                var singleConfig = MakeAllOffPageConfig();
                var surface = NativeUiPolicy.SurfaceFor(group.Component)!.Value;
                singleConfig.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;

                var enabled = Assert.Single(NativeUiPolicy.EnabledRules(singleConfig), r => r.Sheet == rule.Sheet);
                Assert.NotNull(enabled.AllowedStringSlots);
                Assert.Equal(group.Slots.OrderBy(static s => s).ToArray(), enabled.AllowedStringSlots);
            }

            // Enabling all owners collapses AllowedStringSlots to null for fast full-sheet path.
            var allConfig = MakeAllOffPageConfig();
            foreach (var owner in rule.Components)
            {
                var surface = NativeUiPolicy.SurfaceFor(owner)!.Value;
                allConfig.SurfaceSettingsFor(surface).Mode = DisplayMode.NativePage;
            }

            var collapsed = Assert.Single(NativeUiPolicy.EnabledRules(allConfig), r => r.Sheet == rule.Sheet);
            Assert.Null(collapsed.AllowedStringSlots);
        }
    }

    [Fact]
    public void BilingualRules_HaveValidSlotsMatchingBilingualSurfacesAndNoProtectedOverlap()
    {
        var bilingualRules = NativeUiPolicy.Rules.Where(static r => r.Bilingual).ToArray();
        Assert.NotEmpty(bilingualRules);

        foreach (var rule in bilingualRules)
        {
            Assert.NotNull(rule.BilingualStringSlots);
            Assert.NotEmpty(rule.BilingualStringSlots);
            Assert.All(rule.BilingualStringSlots, static slot => Assert.True(slot >= 0));

            var hasBilingualOwner = rule.Components.Any(static c =>
            {
                var surface = NativeUiPolicy.SurfaceFor(c);
                return surface is not null && SurfaceRegistry.For(surface.Value).SupportsBilingualPage;
            });
            Assert.True(hasBilingualOwner, $"Bilingual rule '{rule.Sheet}' has no SupportsBilingualPage owner.");

            // Verify zero overlap with NativeProtection for sheets where string slot == EXH column index
            // (for example ContentFinderCondition slot 0 is protected, while BilingualStringSlots is [1, 2]).
            if (rule.Sheet is "ContentFinderCondition" or "Quest" or "ClassJob")
            {
                foreach (var slot in rule.BilingualStringSlots)
                {
                    Assert.False(
                        NativeProtection.Default.IsProtected(rule.Sheet, slot),
                        $"Bilingual slot {slot} on '{rule.Sheet}' collides with NativeProtection.Default.");
                }
            }
        }

        // Every SupportsBilingualPage surface must be in NameComponents and own >=1 Bilingual rule.
        foreach (var descriptor in SurfaceRegistry.All.Where(static d => d.SupportsBilingualPage))
        {
            var component = descriptor.PageComponent!.Value;
            Assert.Contains(component, NativeUiPolicy.NameComponents);
            Assert.Contains(
                NativeUiPolicy.Rules,
                r => r.Bilingual && r.Components.Contains(component));
        }
    }

    [Theory]
    [InlineData("AkatsukiNoteExtra", NativeComponent.CodexAndNotes)]
    [InlineData("VVDNotebookExtra", NativeComponent.CodexAndNotes)]
    [InlineData("WeeklyBingoExtra", NativeComponent.CodexAndNotes)]
    [InlineData("LoadingTipsExtra", NativeComponent.CodexAndNotes)]
    [InlineData("ItemUICategoryExtra", NativeComponent.ItemCategories)]
    [InlineData("OrchestrionExtra", NativeComponent.ItemCategories)]
    [InlineData("ActionTransientExtra", NativeComponent.ActionDescriptions)]
    [InlineData("ActionExtra", NativeComponent.Actions)]
    [InlineData("AddonExtra", NativeComponent.OtherMenus)]
    [InlineData("LobbyExtra", NativeComponent.OtherMenus)]
    [InlineData("MainCommandExtra", NativeComponent.OtherMenus)]
    [InlineData("LogMessageExtra", NativeComponent.CombatAndLinkedChatLog)]
    [InlineData("LogFilterExtra", NativeComponent.CombatAndLinkedChatLog)]
    [InlineData("WKSExtraMission", NativeComponent.DutyExtraDetails)]
    [InlineData("HWDExtraBoard", NativeComponent.DutyExtraDetails)]
    [InlineData("MKDExtraZone", NativeComponent.DutyExtraDetails)]
    [InlineData("IKDExtraRoute", NativeComponent.DutyExtraDetails)]
    [InlineData("ChocoboTaxiExtra", NativeComponent.MapExtras)]
    [InlineData("FieldMarkerExtra", NativeComponent.MapExtras)]
    [InlineData("WorldPhysicalDCExtra", NativeComponent.MapExtras)]
    [InlineData("PlaceNameExtra", NativeComponent.Map)]
    [InlineData("SpecialShopExtra", NativeComponent.Shops)]
    [InlineData("HousingSpecialShop", NativeComponent.Shops)]
    [InlineData("HousingExtra", NativeComponent.Housing)]
    [InlineData("HowToExtra", NativeComponent.Guides)]
    [InlineData("AchievementExtra", NativeComponent.Achievements)]
    [InlineData("SubmarineExtra", NativeComponent.Voyages)]
    [InlineData("BannerExtra", NativeComponent.Portraits)]
    [InlineData("GoldSaucerExtra", NativeComponent.GoldSaucer)]
    [InlineData("EmoteExtra", NativeComponent.Social)]
    [InlineData("MountExtra", NativeComponent.CollectibleNames)]
    [InlineData("CompanionExtra", NativeComponent.MinionsAndPets)]
    [InlineData("EObjNameExtra", NativeComponent.Interactables)]
    [InlineData("ENpcResidentExtra", NativeComponent.Names)]
    [InlineData("FateExtra", NativeComponent.OverworldActivities)]
    [InlineData("ContentTodoExtra", NativeComponent.QuestDetails)]
    [InlineData("ContentFinderConditionExtra", NativeComponent.Duties)]
    [InlineData("ContentFinderConditionTransientExtra", NativeComponent.DutyDescriptions)]
    [InlineData("MovieSubtitle999", NativeComponent.Subtitles)]
    [InlineData("BalloonExtra", NativeComponent.ChatBubbles)]
    [InlineData("DefaultTalkExtra", NativeComponent.Talk)]
    [InlineData("InstanceContentTextExtra", NativeComponent.BattleTalk)]
    public void ClassifyDynamicSheet_RoutesFutureSheetsToValidSupportsPageComponents(
        string sheetName,
        NativeComponent expected)
    {
        var actual = NativeUiPolicy.ClassifyDynamicSheet(sheetName);
        Assert.Equal(expected, actual);

        var surface = NativeUiPolicy.SurfaceFor(expected);
        Assert.NotNull(surface);
        Assert.True(SurfaceRegistry.For(surface.Value).SupportsPage);
    }

    [Fact]
    public void ClassifyDynamicSheet_ReturnsNullForEveryExplicitRuleAndBlockedSheet()
    {
        foreach (var rule in NativeUiPolicy.Rules)
            Assert.Null(NativeUiPolicy.ClassifyDynamicSheet(rule.Sheet));

        foreach (var blocked in NativeProtection.DefaultSheets)
            Assert.Null(NativeUiPolicy.ClassifyDynamicSheet(blocked));

        // Plugin-matched sheets intentionally fall to Others instead of Tier-3 prefix rules.
        Assert.Null(NativeUiPolicy.ClassifyDynamicSheet("GcArmyExpedition"));
        Assert.Null(NativeUiPolicy.ClassifyDynamicSheet("GoldSaucerTextData"));
        Assert.Null(NativeUiPolicy.ClassifyDynamicSheet("TripleTriadRule"));
    }

    [Fact]
    public void RawExdSheetSpecs_HasNoDuplicatesValidSlotsAndMatchesPolicyRules()
    {
        HashSet<string> expectedOthersFallbackSpecs = ["GoldSaucerTextData", "GcArmyExpedition"];
        var seen = new HashSet<(string Sheet, string Field)>();

        foreach (var spec in RawExdTranslationLoader.SheetSpecs)
        {
            Assert.NotEmpty(spec.Fields);
            if (expectedOthersFallbackSpecs.Contains(spec.SheetName))
            {
                Assert.Null(NativeUiPolicy.RuleFor(spec.SheetName));
                Assert.Null(NativeUiPolicy.ClassifyDynamicSheet(spec.SheetName));
                Assert.False(NativeProtection.Default.IsBlockedSheet(spec.SheetName));
            }
            else
            {
                Assert.NotNull(NativeUiPolicy.RuleFor(spec.SheetName));
            }

            foreach (var field in spec.Fields)
            {
                Assert.True(seen.Add((spec.SheetName, field.FieldName)), $"Duplicate SheetSpec '{spec.SheetName}.{field.FieldName}'.");
                Assert.NotEmpty(field.StringSlots);
                Assert.All(field.StringSlots, static slot => Assert.True(slot >= 0));
            }
        }
    }

    private static Configuration MakeAllOffPageConfig()
    {
        var config = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            PageAllSheets = false,
            StoryPages = StoryPagePolicy.All,
            PageSensitiveSheets = true,
        };
        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;
        return config;
    }
}
