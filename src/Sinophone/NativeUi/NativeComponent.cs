using Sinophone.Native;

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
    private static volatile bool _serving;
    private static HashSet<NativeComponent>? _served;

    public static bool Serving
    {
        get => _serving;
        set => _serving = value;
    }

    /// <summary>The components whose primary page was actually written for this cache.</summary>
    public static bool IsServed(NativeComponent component)
    {
        var served = Volatile.Read(ref _served);
        return served is not null && served.Contains(component);
    }

    public static void SetServed(IEnumerable<NativeComponent>? components)
        => Volatile.Write(ref _served, components is null ? null : new HashSet<NativeComponent>(components));
}
