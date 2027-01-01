using System.Text;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

[Collection("NativeUiRuntime")]
public sealed class QuickToggleTests : IDisposable
{
    public QuickToggleTests()
    {
        ResetRuntime();
    }

    public void Dispose()
    {
        ResetRuntime();
    }

    private static void ResetRuntime()
    {
        NativeUiRuntime.Reset();
        QuickToggleRuntime.Reset();
    }

    private static Configuration AllOffConfig(bool enabled = true, bool showQuickToggle = true)
    {
        var config = new Configuration
        {
            Enabled = enabled,
            ShowQuickToggleButton = showQuickToggle,
            NativeUiEnabled = false,
            PageAllSheets = false,
        };

        foreach (var descriptor in SurfaceRegistry.All)
            config.SurfaceSettingsFor(descriptor.Surface).Mode = DisplayMode.Off;

        return config;
    }

    // 1. QuickToggleState

    [Fact]
    public void SurfaceMask_MapsEveryDefinedSurfaceToUniqueBit_AndRejectsOutOfRange()
    {
        var seenMasks = new HashSet<ulong>();
        foreach (var surface in Enum.GetValues<TranslationSurface>())
        {
            var mask = QuickToggleState.SurfaceMask(surface);
            Assert.NotEqual(0UL, mask);
            Assert.Equal(1UL << (int)surface, mask);
            Assert.True(seenMasks.Add(mask), $"Duplicate mask for {surface}");
            Assert.True(QuickToggleState.ContainsSurface(mask, surface));
        }

        Assert.Equal(0UL, QuickToggleState.SurfaceMask((TranslationSurface)(-1)));
        Assert.Equal(0UL, QuickToggleState.SurfaceMask((TranslationSurface)64));
        Assert.Equal(0UL, QuickToggleState.SurfaceMask((TranslationSurface)999));

        Assert.False(QuickToggleState.ContainsSurface(0UL, TranslationSurface.Items));
        Assert.False(QuickToggleState.ContainsSurface(ulong.MaxValue, (TranslationSurface)(-1)));
        Assert.False(QuickToggleState.ContainsSurface(ulong.MaxValue, (TranslationSurface)64));
        Assert.False(
            QuickToggleState.ContainsSurface(
                QuickToggleState.SurfaceMask(TranslationSurface.Items),
                TranslationSurface.Shops));
    }

    [Fact]
    public void ToggleMask_FollowsAnyActivePausesAll_AndAllPausedUnpausesAll()
    {
        var state = new QuickToggleState();
        var itemsMask = QuickToggleState.SurfaceMask(TranslationSurface.Items);
        var shopsMask = QuickToggleState.SurfaceMask(TranslationSurface.Shops);
        var mapMask = QuickToggleState.SurfaceMask(TranslationSurface.Map);
        var groupMask = itemsMask | shopsMask;

        Assert.False(state.AnyPaused);
        Assert.Equal(0, state.PausedCount);
        Assert.Equal(0UL, state.PausedMask);

        // Empty mask is a no-op and returns false.
        Assert.False(state.ToggleMask(0UL));
        Assert.False(state.AnyPaused);
        Assert.Equal(0, state.PausedCount);

        // Unrelated surface paused first so we verify group toggles leave it alone.
        Assert.True(state.ToggleMask(mapMask));
        Assert.True(state.AnyPaused);
        Assert.Equal(1, state.PausedCount);
        Assert.True(state.IsPaused(TranslationSurface.Map));

        // Any-active (none in group paused) -> pause all in group, returns true.
        Assert.True(state.ToggleMask(groupMask));
        Assert.Equal(3, state.PausedCount);
        Assert.True(state.IsPaused(TranslationSurface.Items));
        Assert.True(state.IsPaused(TranslationSurface.Shops));
        Assert.True(state.IsPaused(TranslationSurface.Map));

        // All-paused -> unpause all in group, returns false; unrelated Map bit stays set.
        Assert.False(state.ToggleMask(groupMask));
        Assert.Equal(1, state.PausedCount);
        Assert.False(state.IsPaused(TranslationSurface.Items));
        Assert.False(state.IsPaused(TranslationSurface.Shops));
        Assert.True(state.IsPaused(TranslationSurface.Map));

        // Partial-paused (Items paused, Shops active) -> pauses remaining Shops, returns true.
        Assert.True(state.ToggleMask(itemsMask));
        Assert.Equal(2, state.PausedCount);
        Assert.True(state.ToggleMask(groupMask));
        Assert.Equal(3, state.PausedCount);
        Assert.True(state.IsPaused(TranslationSurface.Items));
        Assert.True(state.IsPaused(TranslationSurface.Shops));
        Assert.True(state.IsPaused(TranslationSurface.Map));

        // Toggling again now that all group bits are paused unpauses both.
        Assert.False(state.ToggleMask(groupMask));
        Assert.Equal(1, state.PausedCount);
        Assert.Equal(mapMask, state.PausedMask);
    }

    [Fact]
    public void ToggleGroup_MatchesMaskSemantics_AndHandlesEmptySpan()
    {
        var state = new QuickToggleState();
        TranslationSurface[] pair = [TranslationSurface.Quests, TranslationSurface.QuestDetails];

        Assert.False(state.ToggleGroup(ReadOnlySpan<TranslationSurface>.Empty));
        Assert.False(state.AnyPaused);

        // Pause both via span.
        Assert.True(state.ToggleGroup(pair));
        Assert.Equal(2, state.PausedCount);
        Assert.True(state.IsPaused(TranslationSurface.Quests));
        Assert.True(state.IsPaused(TranslationSurface.QuestDetails));

        // Unpause one individually, then ToggleGroup pauses the remaining active surface.
        Assert.False(state.ToggleGroup([TranslationSurface.Quests]));
        Assert.Equal(1, state.PausedCount);
        Assert.False(state.IsPaused(TranslationSurface.Quests));
        Assert.True(state.IsPaused(TranslationSurface.QuestDetails));

        Assert.True(state.ToggleGroup(pair));
        Assert.Equal(2, state.PausedCount);
        Assert.True(state.IsPaused(TranslationSurface.Quests));
        Assert.True(state.IsPaused(TranslationSurface.QuestDetails));

        // All paused -> unpause all.
        Assert.False(state.ToggleGroup(pair));
        Assert.False(state.AnyPaused);
        Assert.Equal(0, state.PausedCount);
    }

    [Fact]
    public void Clear_ReturnsPreviousMaskAndResetsState()
    {
        var state = new QuickToggleState();
        Assert.Equal(0UL, state.Clear());

        var expected = QuickToggleState.SurfaceMask(TranslationSurface.Actions)
                       | QuickToggleState.SurfaceMask(TranslationSurface.Menus);
        state.ToggleMask(expected);

        var previous = state.Clear();
        Assert.Equal(expected, previous);
        Assert.Equal(0UL, state.PausedMask);
        Assert.False(state.AnyPaused);
        Assert.Equal(0, state.PausedCount);
        Assert.Equal(0UL, state.Clear());
    }

    [Fact]
    public void PruneIneligible_ClearsOnlyIneligibleBits_AndReturnsRemovedMask()
    {
        var state = new QuickToggleState();
        Assert.Throws<ArgumentNullException>(() => state.PruneIneligible(null!));

        // Empty state returns 0 without invoking predicate.
        var calls = 0;
        Assert.Equal(0UL, state.PruneIneligible(_ =>
        {
            calls++;
            return false;
        }));
        Assert.Equal(0, calls);

        var items = QuickToggleState.SurfaceMask(TranslationSurface.Items);
        var shops = QuickToggleState.SurfaceMask(TranslationSurface.Shops);
        var chat = QuickToggleState.SurfaceMask(TranslationSurface.ChatLog);
        state.ToggleMask(items | shops | chat);

        // All eligible -> nothing removed.
        Assert.Equal(0UL, state.PruneIneligible(_ => true));
        Assert.Equal(items | shops | chat, state.PausedMask);

        // Keep only Shops -> Items and ChatLog are removed and returned.
        var removed = state.PruneIneligible(s => s == TranslationSurface.Shops);
        Assert.Equal(items | chat, removed);
        Assert.Equal(shops, state.PausedMask);
        Assert.Equal(1, state.PausedCount);
        Assert.True(state.IsPaused(TranslationSurface.Shops));
        Assert.False(state.IsPaused(TranslationSurface.Items));
        Assert.False(state.IsPaused(TranslationSurface.ChatLog));
    }

    // 2. QuickTogglePolicy

    [Fact]
    public void TryFindAddon_MatchesEverySupportedAddonAsExactAndNulTerminatedUtf8()
    {
        Assert.NotEmpty(QuickTogglePolicy.SupportedAddons);

        foreach (var expected in QuickTogglePolicy.SupportedAddons)
        {
            var utf8 = Encoding.UTF8.GetBytes(expected.AddonName);
            Assert.True(
                QuickTogglePolicy.TryFindAddon(utf8, out var exact),
                $"Expected TryFindAddon to match {expected.AddonName}");
            Assert.Same(expected, exact);

            // Simulate a fixed-size NUL-terminated game buffer with trailing non-zero bytes.
            var fixedBuffer = new byte[utf8.Length + 5];
            utf8.CopyTo(fixedBuffer, 0);
            fixedBuffer[utf8.Length] = 0;
            fixedBuffer[utf8.Length + 1] = (byte)'X';
            fixedBuffer[utf8.Length + 2] = (byte)'Y';
            Assert.True(
                QuickTogglePolicy.TryFindAddon(fixedBuffer, out var fromFixed),
                $"Expected TryFindAddon to match NUL-terminated {expected.AddonName}");
            Assert.Same(expected, fromFixed);
        }
    }

    [Theory]
    [InlineData("AkatsukiNote", new[] { TranslationSurface.CodexAndNotes })]
    [InlineData("WeeklyBingo", new[] { TranslationSurface.CodexAndNotes })]
    [InlineData("MinionNoteBook", new[] { TranslationSurface.MinionsAndPets })]
    [InlineData("MountNoteBook", new[] { TranslationSurface.CollectibleNames })]
    [InlineData("AreaMap", new[] { TranslationSurface.Map })]
    [InlineData("Teleport", new[] { TranslationSurface.Map })]
    [InlineData("ActionMenu", new[] { TranslationSurface.Actions })]
    [InlineData("AOZNotebook", new[] { TranslationSurface.Actions, TranslationSurface.ActionDescriptions })]
    [InlineData("ConfigSystem", new[] { TranslationSurface.Menus })]
    [InlineData("SystemMenu", new[] { TranslationSurface.Menus })]
    [InlineData("Character", new[] { TranslationSurface.Menus, TranslationSurface.CollectibleNames })]
    [InlineData("CharacterInspect", new[] { TranslationSurface.Menus, TranslationSurface.CollectibleNames })]
    [InlineData("Journal", new[] { TranslationSurface.Quests, TranslationSurface.QuestDetails })]
    [InlineData("JournalDetail", new[] { TranslationSurface.Quests, TranslationSurface.QuestDetails })]
    [InlineData("ContentsFinder", new[] { TranslationSurface.Duties, TranslationSurface.DutyDescriptions })]
    [InlineData("LookingForGroup", new[] { TranslationSurface.Duties })]
    [InlineData("NeedGreed", new[] { TranslationSurface.Items })]
    [InlineData("MiragePrismPrismBoxCrystallize", new[] { TranslationSurface.Items })]
    [InlineData("Shop", new[] { TranslationSurface.Items, TranslationSurface.Shops })]
    [InlineData("GrandCompanyExchange", new[] { TranslationSurface.Items, TranslationSurface.Shops })]
    [InlineData("ChatLog", new[] { TranslationSurface.ChatLog })]
    [InlineData("ChatLogPanel_1", new[] { TranslationSurface.ChatLog })]
    [InlineData("ChatLogPanel_2", new[] { TranslationSurface.ChatLog })]
    [InlineData("ChatLogPanel_3", new[] { TranslationSurface.ChatLog })]
    public void TryFindAddon_MatchesTierAAndTierBAddonsWithExpectedSurfaces(
        string addonName,
        TranslationSurface[] expectedSurfaces)
    {
        Assert.True(QuickTogglePolicy.TryFindAddon(Encoding.UTF8.GetBytes(addonName), out var entry));
        Assert.NotNull(entry);
        Assert.Equal(addonName, entry.AddonName);
        Assert.Equal(expectedSurfaces, entry.Surfaces);
    }

    [Theory]
    [InlineData("Talk")]
    [InlineData("ItemDetail")]
    [InlineData("Tooltip")]
    [InlineData("ActionDetail")]
    [InlineData("ChatLogPanel_0")]
    [InlineData("shop")]
    [InlineData("XXXX")]
    [InlineData("UnknownAddon")]
    [InlineData("AddonNameFarLongerThanAnySupportedAddonInTheCatalog")]
    public void TryFindAddon_RejectsExcludedAndUnknownAddons(string addonName)
    {
        Assert.False(QuickTogglePolicy.TryFindAddon(Encoding.UTF8.GetBytes(addonName), out var entry));
        Assert.Null(entry);
    }

    [Fact]
    public void TryFindAddon_RejectsEmptyAndLeadingNulSpans()
    {
        Assert.False(QuickTogglePolicy.TryFindAddon(ReadOnlySpan<byte>.Empty, out var emptyEntry));
        Assert.Null(emptyEntry);

        ReadOnlySpan<byte> leadingNul = [0, (byte)'S', (byte)'h', (byte)'o', (byte)'p'];
        Assert.False(QuickTogglePolicy.TryFindAddon(leadingNul, out var nulEntry));
        Assert.Null(nulEntry);
    }

    [Fact]
    public void SupportedAddons_SetsSpecialFlagsOnlyOnCharacterInspectAndJournalDetail()
    {
        Assert.True(QuickTogglePolicy.TryFindAddon("CharacterInspect"u8, out var inspect));
        Assert.NotNull(inspect);
        Assert.True(inspect.SuppressWhenBuddyInspect);
        Assert.False(inspect.RequiresStandaloneOrGuildLeveJournalDetail);

        Assert.True(QuickTogglePolicy.TryFindAddon("JournalDetail"u8, out var journalDetail));
        Assert.NotNull(journalDetail);
        Assert.True(journalDetail.RequiresStandaloneOrGuildLeveJournalDetail);
        Assert.False(journalDetail.SuppressWhenBuddyInspect);

        foreach (var entry in QuickTogglePolicy.SupportedAddons)
        {
            if (entry.AddonName != "CharacterInspect")
                Assert.False(entry.SuppressWhenBuddyInspect, $"Unexpected SuppressWhenBuddyInspect on {entry.AddonName}");
            if (entry.AddonName != "JournalDetail")
            {
                Assert.False(
                    entry.RequiresStandaloneOrGuildLeveJournalDetail,
                    $"Unexpected RequiresStandaloneOrGuildLeveJournalDetail on {entry.AddonName}");
            }
        }
    }

    [Fact]
    public void IsSurfaceEligible_RequiresEnabledButtonNonAllSheetsAndInGameTextMode()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);

        // Off -> false.
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));

        // Overlay -> false.
        config.ItemNameSettings.Mode = DisplayMode.Overlay;
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));

        // InGameText -> true.
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        Assert.True(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));

        // Remains eligible while paused so the button stays visible to unpause.
        QuickToggleRuntime.State.ToggleMask(QuickToggleState.SurfaceMask(TranslationSurface.Items));
        Assert.True(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));
        QuickToggleRuntime.Reset();

        // Enabled = false -> false.
        config.Enabled = false;
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));
        config.Enabled = true;

        // ShowQuickToggleButton = false -> false.
        config.ShowQuickToggleButton = false;
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));
        config.ShowQuickToggleButton = true;

        // PageAllSheets = true -> false even for non-page surfaces like Items.
        config.PageAllSheets = true;
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));
        config.PageAllSheets = false;

        // Served NativePage -> false.
        config.NativeUiEnabled = true;
        config.QuestSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Quests]);
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Quests));

        // SupersededByPageSurface when sibling serves NativePage -> false.
        config.OtherItemNameSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.SetServed([NativeComponent.OtherItemNames]);
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));

        // Once sibling stops serving NativePage, Items is eligible again.
        NativeUiRuntime.SetServed(null);
        Assert.True(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));
    }

    [Fact]
    public void EvaluateWindow_HandlesSingleMultiAndPartialEligibility()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        var state = new QuickToggleState();

        // Empty surface list -> invisible default.
        Assert.Equal(
            default,
            QuickTogglePolicy.EvaluateWindow(config, state, ReadOnlySpan<TranslationSurface>.Empty));

        // Single surface: Off -> invisible.
        Assert.Equal(
            default,
            QuickTogglePolicy.EvaluateWindow(config, state, [TranslationSurface.Map]));

        // Single surface: InGameText -> visible, active then paused.
        config.MapSettings.Mode = DisplayMode.InGameText;
        var mapMask = QuickToggleState.SurfaceMask(TranslationSurface.Map);
        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: false, EligibleMask: mapMask),
            QuickTogglePolicy.EvaluateWindow(config, state, [TranslationSurface.Map]));

        state.ToggleMask(mapMask);
        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: true, EligibleMask: mapMask),
            QuickTogglePolicy.EvaluateWindow(config, state, [TranslationSurface.Map]));

        // Multi-surface (Items + Shops): any-active -> IsPaused == false; all-paused -> IsPaused == true.
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.ShopSettings.Mode = DisplayMode.InGameText;
        TranslationSurface[] shopSurfaces = [TranslationSurface.Items, TranslationSurface.Shops];
        var itemsMask = QuickToggleState.SurfaceMask(TranslationSurface.Items);
        var shopsMask = QuickToggleState.SurfaceMask(TranslationSurface.Shops);
        var bothShopMask = itemsMask | shopsMask;

        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: false, EligibleMask: bothShopMask),
            QuickTogglePolicy.EvaluateWindow(config, state, shopSurfaces));

        state.ToggleMask(itemsMask);
        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: false, EligibleMask: bothShopMask),
            QuickTogglePolicy.EvaluateWindow(config, state, shopSurfaces));

        state.ToggleMask(shopsMask);
        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: true, EligibleMask: bothShopMask),
            QuickTogglePolicy.EvaluateWindow(config, state, shopSurfaces));

        // Partial eligibility: Items superseded by serving OtherItemNames -> only Shops bit remains.
        state.Clear();
        config.NativeUiEnabled = true;
        config.OtherItemNameSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.OtherItemNames]);

        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: false, EligibleMask: shopsMask),
            QuickTogglePolicy.EvaluateWindow(config, state, shopSurfaces));

        // Pausing only Shops is enough to report IsPaused == true because Items is ineligible.
        state.ToggleMask(shopsMask);
        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: true, EligibleMask: shopsMask),
            QuickTogglePolicy.EvaluateWindow(config, state, shopSurfaces));

        // Multi-surface (Quests + QuestDetails) with partial eligibility when Quests is served NativePage.
        state.Clear();
        config.QuestSettings.Mode = DisplayMode.NativePage;
        config.QuestDetailSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.SetServed([NativeComponent.Quests]);
        TranslationSurface[] questSurfaces = [TranslationSurface.Quests, TranslationSurface.QuestDetails];
        var questDetailsMask = QuickToggleState.SurfaceMask(TranslationSurface.QuestDetails);

        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: false, EligibleMask: questDetailsMask),
            QuickTogglePolicy.EvaluateWindow(config, state, questSurfaces));

        state.ToggleMask(questDetailsMask);
        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: true, EligibleMask: questDetailsMask),
            QuickTogglePolicy.EvaluateWindow(config, state, questSurfaces));
    }

    [Fact]
    public void ShouldClearAll_ReturnsTrueOnlyOnPluginOrQuickToggleDisable()
    {
        var none = default(SettingsChanges);
        Assert.False(QuickTogglePolicy.ShouldClearAll(none));
        Assert.False(QuickTogglePolicy.ShouldClearAll(none with { PluginPowerChanged = true, ItemRefresh = true }));
        Assert.False(QuickTogglePolicy.ShouldClearAll(none with { PageSettingsChanged = true, StoreReload = true }));

        Assert.True(QuickTogglePolicy.ShouldClearAll(none with { PluginDisabled = true }));
        Assert.True(QuickTogglePolicy.ShouldClearAll(none with { QuickToggleDisabled = true }));
        Assert.True(QuickTogglePolicy.ShouldClearAll(none with { PluginDisabled = true, QuickToggleDisabled = true }));
    }

    // 3. NativeUiPolicy.ModeFor vs ModeForIgnoringQuickToggle

    [Fact]
    public void NativeUiPolicy_ModeFor_RespectsQuickToggleOnlyWhenEnabledAndInGameText()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        config.ShopSettings.Mode = DisplayMode.InGameText;
        config.ItemNameSettings.Mode = DisplayMode.Overlay;

        var shopsMask = QuickToggleState.SurfaceMask(TranslationSurface.Shops);
        var itemsMask = QuickToggleState.SurfaceMask(TranslationSurface.Items);

        // Before pause: both methods agree.
        Assert.Equal(DisplayMode.InGameText, NativeUiPolicy.ModeFor(config, TranslationSurface.Shops));
        Assert.Equal(DisplayMode.InGameText, NativeUiPolicy.ModeForIgnoringQuickToggle(config, TranslationSurface.Shops));

        // When ShowQuickToggleButton == true and Shops is paused:
        // ModeFor yields Off, while ModeForIgnoringQuickToggle stays InGameText.
        QuickToggleRuntime.State.ToggleMask(shopsMask | itemsMask);
        Assert.Equal(DisplayMode.Off, NativeUiPolicy.ModeFor(config, TranslationSurface.Shops));
        Assert.False(NativeUiPolicy.IsInGameText(config, TranslationSurface.Shops));
        Assert.Equal(DisplayMode.InGameText, NativeUiPolicy.ModeForIgnoringQuickToggle(config, TranslationSurface.Shops));

        // Overlay surface is unaffected even if its pause bit is set.
        Assert.Equal(DisplayMode.Overlay, NativeUiPolicy.ModeFor(config, TranslationSurface.Items));

        // When ShowQuickToggleButton == false even with a stale pause bit set:
        // ModeFor still returns InGameText.
        config.ShowQuickToggleButton = false;
        Assert.True(QuickToggleRuntime.IsPaused(TranslationSurface.Shops));
        Assert.Equal(DisplayMode.InGameText, NativeUiPolicy.ModeFor(config, TranslationSurface.Shops));
        Assert.Equal(DisplayMode.InGameText, NativeUiPolicy.ModeForIgnoringQuickToggle(config, TranslationSurface.Shops));
    }

    // 4. Plugin.NeedsSurfaceLookup while paused

    [Theory]
    [InlineData(TranslationSurface.Items)]
    [InlineData(TranslationSurface.Shops)]
    [InlineData(TranslationSurface.Quests)]
    [InlineData(TranslationSurface.Actions)]
    [InlineData(TranslationSurface.Menus)]
    [InlineData(TranslationSurface.ChatLog)]
    public void Plugin_NeedsSurfaceLookup_StaysTrueWhenOnlyInGameTextSurfaceIsQuickToggledPaused(
        TranslationSurface surface)
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        config.SurfaceSettingsFor(surface).Mode = DisplayMode.InGameText;

        Assert.True(Plugin.NeedsSurfaceLookup(config));

        QuickToggleRuntime.State.ToggleMask(QuickToggleState.SurfaceMask(surface));
        Assert.Equal(DisplayMode.Off, NativeUiPolicy.ModeFor(config, surface));
        Assert.True(Plugin.NeedsSurfaceLookup(config));
    }

    // 5. ChatLogTextPolicy.ShouldObserveChatLog vs IsChatLogInGameText while paused

    [Fact]
    public void ChatLogTextPolicy_ShouldObserveChatLog_StaysTrueWhileChatLogIsPaused()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        config.ChatLogSettings.Mode = DisplayMode.InGameText;

        Assert.True(ChatLogTextPolicy.ShouldObserveChatLog(config));
        Assert.True(ChatLogTextPolicy.IsChatLogInGameText(config));

        // Pause ChatLog via QuickToggleRuntime: observation stays on, display swap turns off.
        QuickToggleRuntime.State.ToggleMask(QuickToggleState.SurfaceMask(TranslationSurface.ChatLog));
        Assert.True(ChatLogTextPolicy.ShouldObserveChatLog(config));
        Assert.False(ChatLogTextPolicy.IsChatLogInGameText(config));

        // Unpause -> display swap resumes.
        QuickToggleRuntime.Reset();
        Assert.True(ChatLogTextPolicy.ShouldObserveChatLog(config));
        Assert.True(ChatLogTextPolicy.IsChatLogInGameText(config));

        // When CombatAndLinkedChatLog serves NativePage, both observe and display yield.
        config.NativeUiEnabled = true;
        config.CombatAndLinkedChatLogSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.CombatAndLinkedChatLog]);
        Assert.False(ChatLogTextPolicy.ShouldObserveChatLog(config));
        Assert.False(ChatLogTextPolicy.IsChatLogInGameText(config));

        // When plugin is disabled, both return false.
        NativeUiRuntime.SetServed(null);
        config.CombatAndLinkedChatLogSettings.Mode = DisplayMode.Off;
        config.Enabled = false;
        Assert.False(ChatLogTextPolicy.ShouldObserveChatLog(config));
        Assert.False(ChatLogTextPolicy.IsChatLogInGameText(config));
    }

    // 6. Per-component ShowQuickToggle selection

    [Fact]
    public void SupportsQuickToggle_MatchesExactFourteenSupportedSurfaces()
    {
        var expected = new HashSet<TranslationSurface>
        {
            TranslationSurface.Quests,
            TranslationSurface.QuestDetails,
            TranslationSurface.CodexAndNotes,
            TranslationSurface.MinionsAndPets,
            TranslationSurface.CollectibleNames,
            TranslationSurface.Items,
            TranslationSurface.Shops,
            TranslationSurface.Actions,
            TranslationSurface.ActionDescriptions,
            TranslationSurface.Map,
            TranslationSurface.Menus,
            TranslationSurface.Duties,
            TranslationSurface.DutyDescriptions,
            TranslationSurface.ChatLog,
        };

        foreach (var descriptor in SurfaceRegistry.All)
        {
            Assert.Equal(
                expected.Contains(descriptor.Surface),
                QuickTogglePolicy.SupportsQuickToggle(descriptor.Surface));
        }
    }

    [Fact]
    public void IsSurfaceEligible_AndEvaluateWindow_RespectPerSurfaceShowQuickToggle()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        var state = new QuickToggleState();
        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.ShopSettings.Mode = DisplayMode.InGameText;

        TranslationSurface[] shopSurfaces = [TranslationSurface.Items, TranslationSurface.Shops];
        var itemsMask = QuickToggleState.SurfaceMask(TranslationSurface.Items);
        var shopsMask = QuickToggleState.SurfaceMask(TranslationSurface.Shops);

        // Both default to ShowQuickToggle = true.
        Assert.True(config.ItemNameSettings.ShowQuickToggle);
        Assert.True(config.ShopSettings.ShowQuickToggle);
        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: false, EligibleMask: itemsMask | shopsMask),
            QuickTogglePolicy.EvaluateWindow(config, state, shopSurfaces));

        // Disabling ShowQuickToggle on Items leaves Shops eligible on the shared Shop window.
        config.ItemNameSettings.ShowQuickToggle = false;
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));
        Assert.True(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Shops));
        Assert.Equal(
            new QuickToggleWindowState(Visible: true, IsPaused: false, EligibleMask: shopsMask),
            QuickTogglePolicy.EvaluateWindow(config, state, shopSurfaces));

        // Disabling ShowQuickToggle on Shops too hides the button on Shop completely.
        config.ShopSettings.ShowQuickToggle = false;
        Assert.Equal(default, QuickTogglePolicy.EvaluateWindow(config, state, shopSurfaces));

        // Unsupported surface stays ineligible even if ShowQuickToggle is true.
        config.TalkSettings.Mode = DisplayMode.InGameText;
        config.TalkSettings.ShowQuickToggle = true;
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Talk));
    }

    // 7. Session-locked restart-only NativePage transitions

    [Fact]
    public void SessionLocked_NativePageToNonPage_KeepsPageActiveAndHidesQuickToggleUntilRestart()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        config.NativeUiEnabled = true;
        config.QuestSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Quests]);
        NativeUiRuntime.BeginSession(config);

        var initial = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Quests);
        Assert.Equal(DisplayMode.NativePage, initial.ActiveMode);
        Assert.Equal(DisplayMode.NativePage, initial.ConfiguredMode);
        Assert.False(initial.PendingRestart);
        Assert.False(NativeUiPolicy.AnySurfacePendingRestart(config));

        // Switching NativePage -> InGameText keeps active mode NativePage until restart and hides quick-toggle (Option A).
        config.QuestSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.SyncNonPageModes(config);

        var pendingInGame = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Quests);
        Assert.Equal(DisplayMode.NativePage, pendingInGame.ActiveMode);
        Assert.Equal(DisplayMode.InGameText, pendingInGame.ConfiguredMode);
        Assert.True(pendingInGame.PendingRestart);
        Assert.True(NativeUiPolicy.AnySurfacePendingRestart(config));
        Assert.Equal(DisplayMode.NativePage, NativeUiPolicy.ModeFor(config, TranslationSurface.Quests));
        Assert.True(NativeUiPolicy.Claims(config, NativeComponent.Quests));
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Quests));

        // Switching NativePage -> Off also stays NativePage until restart.
        config.QuestSettings.Mode = DisplayMode.Off;
        var pendingOff = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Quests);
        Assert.Equal(DisplayMode.NativePage, pendingOff.ActiveMode);
        Assert.Equal(DisplayMode.Off, pendingOff.ConfiguredMode);
        Assert.True(pendingOff.PendingRestart);
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Quests));

        // Reverting back to NativePage clears PendingRestart.
        config.QuestSettings.Mode = DisplayMode.NativePage;
        var reverted = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Quests);
        Assert.Equal(DisplayMode.NativePage, reverted.ActiveMode);
        Assert.Equal(DisplayMode.NativePage, reverted.ConfiguredMode);
        Assert.False(reverted.PendingRestart);
        Assert.False(NativeUiPolicy.AnySurfacePendingRestart(config));
    }

    [Fact]
    public void SessionLocked_SupersededSibling_StaysSupersededAndHidesQuickToggleUntilRestart()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        config.NativeUiEnabled = true;
        config.SurfaceSettingsFor(TranslationSurface.OtherMenus).Mode = DisplayMode.NativePage;
        config.MenuSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.OtherMenus]);
        NativeUiRuntime.BeginSession(config);

        var initialMenus = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Menus);
        Assert.Equal(DisplayMode.Off, initialMenus.ActiveMode);
        Assert.True(initialMenus.IsSupersededActive);
        Assert.True(initialMenus.IsSupersededConfigured);
        Assert.False(initialMenus.PendingRestart);
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Menus));

        // Turning OtherMenus off mid-session leaves OtherMenus active in NativePage until restart,
        // so Menus stays superseded and its quick-toggle button stays hidden until restart.
        config.SurfaceSettingsFor(TranslationSurface.OtherMenus).Mode = DisplayMode.Off;

        var pendingMenus = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Menus);
        Assert.Equal(DisplayMode.Off, pendingMenus.ActiveMode);
        Assert.Equal(DisplayMode.InGameText, pendingMenus.ConfiguredMode);
        Assert.True(pendingMenus.IsSupersededActive);
        Assert.False(pendingMenus.IsSupersededConfigured);
        Assert.True(pendingMenus.PendingRestart);
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Menus));
    }

    [Fact]
    public void SessionLocked_NonPageToNativePage_KeepsLastNonPageModeUntilRestart()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        config.NativeUiEnabled = true;
        config.MapSettings.Mode = DisplayMode.Off;
        config.ShopSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.BeginSession(config);

        // Off -> NativePage stays Off (does NOT unexpectedly fall back into InGameText).
        config.MapSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.SyncNonPageModes(config);

        var mapStatus = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Map);
        Assert.Equal(DisplayMode.Off, mapStatus.ActiveMode);
        Assert.Equal(DisplayMode.NativePage, mapStatus.ConfiguredMode);
        Assert.True(mapStatus.PendingRestart);
        Assert.Equal(DisplayMode.Off, NativeUiPolicy.ModeFor(config, TranslationSurface.Map));
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Map));

        // InGameText -> Off -> NativePage keeps Off (the latest non-page mode) until restart.
        config.ShopSettings.Mode = DisplayMode.Off;
        NativeUiRuntime.SyncNonPageModes(config);
        Assert.Equal(DisplayMode.Off, NativeUiPolicy.ModeFor(config, TranslationSurface.Shops));

        config.ShopSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.SyncNonPageModes(config);
        var shopStatus = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Shops);
        Assert.Equal(DisplayMode.Off, shopStatus.ActiveMode);
        Assert.Equal(DisplayMode.NativePage, shopStatus.ConfiguredMode);
        Assert.True(shopStatus.PendingRestart);
        Assert.False(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Shops));
    }

    [Fact]
    public void SessionLocked_NonPageToNonPage_AppliesImmediatelyWithoutRestart()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        config.ItemNameSettings.Mode = DisplayMode.Off;
        NativeUiRuntime.BeginSession(config);

        config.ItemNameSettings.Mode = DisplayMode.Overlay;
        NativeUiRuntime.SyncNonPageModes(config);
        var overlayStatus = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Items);
        Assert.Equal(DisplayMode.Overlay, overlayStatus.ActiveMode);
        Assert.Equal(DisplayMode.Overlay, overlayStatus.ConfiguredMode);
        Assert.False(overlayStatus.PendingRestart);

        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        NativeUiRuntime.SyncNonPageModes(config);
        var inGameStatus = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Items);
        Assert.Equal(DisplayMode.InGameText, inGameStatus.ActiveMode);
        Assert.Equal(DisplayMode.InGameText, inGameStatus.ConfiguredMode);
        Assert.False(inGameStatus.PendingRestart);
        Assert.True(QuickTogglePolicy.IsSurfaceEligible(config, TranslationSurface.Items));

        config.ItemNameSettings.Mode = DisplayMode.Off;
        NativeUiRuntime.SyncNonPageModes(config);
        var offStatus = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Items);
        Assert.Equal(DisplayMode.Off, offStatus.ActiveMode);
        Assert.False(offStatus.PendingRestart);
        Assert.False(NativeUiPolicy.AnySurfacePendingRestart(config));
    }

    [Fact]
    public void SessionLocked_DisablePluginWhilePageServed_ReportsPendingRestart()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        config.NativeUiEnabled = true;
        config.QuestSettings.Mode = DisplayMode.NativePage;
        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Quests]);
        NativeUiRuntime.BeginSession(config);

        config.Enabled = false;
        var status = NativeUiPolicy.GetSurfaceStatus(config, TranslationSurface.Quests);
        Assert.Equal(DisplayMode.NativePage, status.ActiveMode);
        Assert.Equal(DisplayMode.Off, status.ConfiguredMode);
        Assert.True(status.PendingRestart);
        Assert.True(NativeUiPolicy.AnySurfacePendingRestart(config));
    }

    // 8. ComponentPresets & ComponentProfiles ShowQuickToggle integration

    [Fact]
    public void ComponentPresets_QuickToggleHelpers_RespectSupportAndEffectiveMode()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);

        Assert.True(ComponentPresets.GroupSupportsQuickToggle(SurfaceGroup.Items));
        Assert.False(ComponentPresets.GroupSupportsQuickToggle(SurfaceGroup.Statuses));
        Assert.False(ComponentPresets.GroupCanShowQuickToggle(config, SurfaceGroup.Items));

        config.ItemNameSettings.Mode = DisplayMode.InGameText;
        config.ShopSettings.Mode = DisplayMode.InGameText;
        Assert.True(ComponentPresets.CanShowQuickToggle(config, TranslationSurface.Items));
        Assert.True(ComponentPresets.GroupCanShowQuickToggle(config, SurfaceGroup.Items));
        Assert.True(ComponentPresets.GetGroupShowQuickToggle(config, SurfaceGroup.Items));

        ComponentPresets.SetGroupShowQuickToggle(config, SurfaceGroup.Items, showQuickToggle: false);
        Assert.False(config.ItemNameSettings.ShowQuickToggle);
        Assert.False(config.ShopSettings.ShowQuickToggle);
        Assert.False(ComponentPresets.GetGroupShowQuickToggle(config, SurfaceGroup.Items));

        // Category-level bulk toggle flips only active InGameText quick-toggle-capable surfaces.
        var namesDescriptors = SurfaceRegistry.InCategory(SurfaceCategory.NamesWorld);
        Assert.True(ComponentPresets.AnyCanShowQuickToggle(config, namesDescriptors));
        Assert.False(ComponentPresets.GetShowQuickToggle(config, namesDescriptors));

        ComponentPresets.SetShowQuickToggle(config, namesDescriptors, showQuickToggle: true);
        Assert.True(config.ItemNameSettings.ShowQuickToggle);
        Assert.True(config.ShopSettings.ShowQuickToggle);
        Assert.True(ComponentPresets.GetShowQuickToggle(config, namesDescriptors));
    }

    [Fact]
    public void ComponentProfiles_PreservesShowQuickToggle_AndDefaultsMissingFieldToTrue()
    {
        var source = AllOffConfig(enabled: true, showQuickToggle: true);
        source.ItemNameSettings.Mode = DisplayMode.InGameText;
        source.ShopSettings.Mode = DisplayMode.InGameText;
        source.ItemNameSettings.ShowQuickToggle = false;
        source.ShopSettings.ShowQuickToggle = true;

        ComponentProfiles.SaveSlot(source, 0, "Toggle Test");
        Assert.Equal(0, ComponentProfiles.DetectActiveSlot(source));

        // Changing ShowQuickToggle on an active InGameText quick-toggle surface unmatches the slot.
        source.ItemNameSettings.ShowQuickToggle = true;
        Assert.Null(ComponentProfiles.DetectActiveSlot(source));

        // Loading the slot restores ShowQuickToggle = false on Items.
        Assert.True(ComponentProfiles.TryLoadSlot(source, 0));
        Assert.False(source.ItemNameSettings.ShowQuickToggle);
        Assert.True(source.ShopSettings.ShowQuickToggle);
        Assert.Equal(0, ComponentProfiles.DetectActiveSlot(source));

        // Export/import JSON round-trip preserves ShowQuickToggle.
        var json = ComponentProfiles.ExportJson(source);
        var imported = AllOffConfig(enabled: true, showQuickToggle: true);
        var result = ComponentProfiles.ImportJson(json, imported);
        Assert.True(result.Success);
        Assert.False(imported.ItemNameSettings.ShowQuickToggle);
        Assert.True(imported.ShopSettings.ShowQuickToggle);

        // Legacy JSON without showQuickToggle defaults to true.
        var legacyJson = System.Text.RegularExpressions.Regex.Replace(
            json,
            @",\s*""showQuickToggle""\s*:\s*(true|false)",
            string.Empty);
        Assert.DoesNotContain("showQuickToggle", legacyJson, StringComparison.Ordinal);
        var fromLegacy = AllOffConfig(enabled: true, showQuickToggle: true);
        fromLegacy.ItemNameSettings.ShowQuickToggle = false;
        var legacyResult = ComponentProfiles.ImportJson(legacyJson, fromLegacy);
        Assert.True(legacyResult.Success);
        Assert.True(fromLegacy.ItemNameSettings.ShowQuickToggle);
    }

    [Fact]
    public void LookingForGroupDetail_IncludesMapSurfaceInQuickTogglePolicy()
    {
        var config = AllOffConfig(enabled: true, showQuickToggle: true);
        config.SurfaceSettingsFor(TranslationSurface.Duties).Mode = DisplayMode.InGameText;
        config.SurfaceSettingsFor(TranslationSurface.Map).Mode = DisplayMode.InGameText;

        Assert.True(QuickTogglePolicy.TryFindAddon("LookingForGroupDetail"u8, out var entry));
        var state = QuickTogglePolicy.EvaluateWindow(config, new QuickToggleState(), entry.Surfaces);
        Assert.True(state.Visible);
        Assert.True(QuickToggleState.ContainsSurface(state.EligibleMask, TranslationSurface.Duties));
        Assert.True(QuickToggleState.ContainsSurface(state.EligibleMask, TranslationSurface.Map));
    }

    [Fact]
    public void ModeFor_ReturnsOffWhenPluginDisabled_WhenNotSessionLocked()
    {
        var config = AllOffConfig(enabled: false, showQuickToggle: true);
        config.NativeUiEnabled = true;
        config.PageAllSheets = true;
        config.TalkSettings.Mode = DisplayMode.InGameText;
        config.DutySettings.Mode = DisplayMode.NativePage;

        Assert.Equal(DisplayMode.Off, NativeUiPolicy.ModeFor(config, TranslationSurface.Talk));
        Assert.Equal(DisplayMode.Off, NativeUiPolicy.ModeFor(config, TranslationSurface.Duties));
    }

    [Fact]
    public void TranslationSurface_FitsWithin64BitQuickToggleMask()
    {
        var values = Enum.GetValues<TranslationSurface>();
        Assert.True(values.Length <= 64);
        Assert.All(values, s => Assert.InRange((int)s, 0, 63));
    }
}
