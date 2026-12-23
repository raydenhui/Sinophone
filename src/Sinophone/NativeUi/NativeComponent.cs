using Sinophone.Native;

using Sinophone.Display;

namespace Sinophone.NativeUi;

/// <summary>A group of sheets that one settings component controls.</summary>
public enum NativeComponent
{
    Talk,
    Subtitles,
    Selection,
    BattleTalk,
    ChatBubbles,
    Quests,
    Names,
    Actions,
    ActionDescriptions,
    Map,
    Duties,
    Social,
    Others,
    QuestDetails,
    CollectibleNames,
    ItemDescriptions,
    StatusNames,
    StatusDescriptions,
    DutyDescriptions,
    OverworldActivities,
    Interactables,
    MinionsAndPets,
    Shops,
    CraftingLogs,
    Voyages,
    Guides,
    Achievements,
    Housing,
    Portraits,
    GoldSaucer,
    CodexAndNotes,
    OtherItemNames,
    ItemCategories,
    ActionExtraSystems,
    MapExtras,
    OtherMenus,
    DutyExtraDetails,
    CombatAndLinkedChatLog,
}

/// <summary>Maps one owner component to the zero-based string slots it controls on a shared sheet.</summary>
public readonly record struct SheetSlotGroup(NativeComponent Component, int[] Slots);

/// <summary>
/// Which native sheets a component owns, and which string slots carry short names eligible for
/// bilingual (<c>中文 (English)</c>) formatting.
/// </summary>
public sealed record NativeSheetRule(
    string Sheet,
    NativeComponent[] Components,
    bool Bilingual,
    int[]? BilingualStringSlots = null,
    ScriptRowFilter RowFilter = ScriptRowFilter.All,
    RowFilterMode FilterMode = RowFilterMode.None,
    int[]? AllowedStringSlots = null,
    SheetSlotGroup[]? SlotGroups = null)
{
    public bool IsEnabled(Configuration configuration)
    {
        for (var i = 0; i < Components.Length; i++)
        {
            if (NativeUiPolicy.IsComponentEnabled(configuration, Components[i]))
                return true;
        }

        return false;
    }

    public NativePageTextMode Mode(Configuration configuration)
    {
        if (!Bilingual)
            return NativePageTextMode.Chinese;

        var anyBilingual = false;
        for (var i = 0; i < Components.Length; i++)
        {
            if (NativeUiPolicy.IsBilingual(configuration, Components[i]))
            {
                anyBilingual = true;
                break;
            }
        }

        if (!anyBilingual)
            return NativePageTextMode.Chinese;

        if (AllowedStringSlots is { Length: > 0 } && BilingualStringSlots is { Length: > 0 })
        {
            var hasOverlap = false;
            for (var i = 0; i < BilingualStringSlots.Length; i++)
            {
                if (Array.IndexOf(AllowedStringSlots, BilingualStringSlots[i]) >= 0)
                {
                    hasOverlap = true;
                    break;
                }
            }

            if (!hasOverlap)
                return NativePageTextMode.Chinese;
        }

        return NativePageTextMode.Bilingual;
    }

    public IReadOnlySet<int>? BilingualSlotSet()
        => BilingualStringSlots is { Length: > 0 }
            ? new HashSet<int>(BilingualStringSlots)
            : null;

    public HashSet<int>? AllowedSlotSet()
        => AllowedStringSlots is { Length: > 0 }
            ? new HashSet<int>(AllowedStringSlots)
            : null;
}

/// <summary>
/// The runtime switch that says the page hook is actually serving. A handler falls back to its
/// own path until this is true, so a missing pack or a failed preparation never removes the
/// translation the plugin already has.
/// </summary>
public static class NativeUiRuntime
{
    private static readonly int SurfaceCount = Enum.GetValues<TranslationSurface>().Length;
    private static readonly int[] LastNonPageModes = new int[SurfaceCount];

    private static volatile bool _serving;
    private static volatile bool _sessionLocked;
    private static HashSet<NativeComponent>? _served;

    public static bool Serving
    {
        get => _serving;
        set => _serving = value;
    }

    /// <summary>
    /// True once plugin startup has finished loading early native pages. While locked, switching a
    /// surface between <see cref="DisplayMode.NativePage"/> and non-page modes takes effect only
    /// after a game restart; non-page modes (<see cref="DisplayMode.Off"/>,
    /// <see cref="DisplayMode.InGameText"/>, <see cref="DisplayMode.Overlay"/>) still switch live.
    /// </summary>
    public static bool SessionLocked
    {
        get => _sessionLocked;
        set => _sessionLocked = value;
    }

    /// <summary>The components whose primary page was actually written for this session.</summary>
    public static bool IsServed(NativeComponent component)
    {
        var served = Volatile.Read(ref _served);
        return served is not null && served.Contains(component);
    }

    public static void SetServed(IEnumerable<NativeComponent>? components)
        => Volatile.Write(ref _served, components is null ? null : new HashSet<NativeComponent>(components));

    /// <summary>
    /// Snapshots each surface's starting non-page mode and locks native-page membership for the
    /// remainder of this game session.
    /// </summary>
    public static void BeginSession(Configuration configuration)
    {
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var index = (int)descriptor.Surface;
            if ((uint)index >= (uint)LastNonPageModes.Length)
                continue;

            var servedThisSession = descriptor.PageComponent is { } component
                                    && _serving
                                    && IsServed(component);
            if (servedThisSession)
            {
                Volatile.Write(ref LastNonPageModes[index], (int)DisplayMode.Off);
                continue;
            }

            var configured = NativeUiPolicy.ConfiguredModeFor(configuration, descriptor.Surface);
            var initialNonPage = configured == DisplayMode.NativePage
                ? DisplayMode.Off
                : configured;
            Volatile.Write(ref LastNonPageModes[index], (int)initialNonPage);
        }

        _sessionLocked = true;
    }

    /// <summary>
    /// Updates remembered non-page modes for surfaces that are not session-locked to
    /// <see cref="DisplayMode.NativePage"/> so switching <c>Off</c> ↔ <c>InGameText</c> ↔
    /// <c>Overlay</c> applies immediately and persists if the user later picks <c>NativePage</c>.
    /// </summary>
    public static void SyncNonPageModes(Configuration configuration)
    {
        if (!_sessionLocked)
            return;

        foreach (var descriptor in SurfaceRegistry.All)
        {
            var index = (int)descriptor.Surface;
            if ((uint)index >= (uint)LastNonPageModes.Length)
                continue;

            var servedThisSession = descriptor.PageComponent is { } component
                                    && _serving
                                    && IsServed(component);
            if (servedThisSession)
                continue;

            var configured = NativeUiPolicy.ConfiguredModeFor(configuration, descriptor.Surface);
            if (configured != DisplayMode.NativePage)
                Volatile.Write(ref LastNonPageModes[index], (int)configured);
        }
    }

    public static DisplayMode GetLastNonPageMode(TranslationSurface surface)
    {
        var index = (int)surface;
        if ((uint)index >= (uint)LastNonPageModes.Length)
            return DisplayMode.Off;

        return (DisplayMode)Volatile.Read(ref LastNonPageModes[index]);
    }

    public static void SetLastNonPageMode(TranslationSurface surface, DisplayMode mode)
    {
        var index = (int)surface;
        if ((uint)index >= (uint)LastNonPageModes.Length)
            return;

        Volatile.Write(ref LastNonPageModes[index], (int)(mode == DisplayMode.NativePage ? DisplayMode.Off : mode));
    }

    public static void Reset()
    {
        _serving = false;
        _sessionLocked = false;
        Volatile.Write(ref _served, null);
        for (var i = 0; i < LastNonPageModes.Length; i++)
            Volatile.Write(ref LastNonPageModes[i], (int)DisplayMode.Off);
    }
}
