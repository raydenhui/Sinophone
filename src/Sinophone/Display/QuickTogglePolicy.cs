using System.Diagnostics.CodeAnalysis;
using Sinophone.NativeUi;

namespace Sinophone.Display;

/// <summary>Computed button visibility and pause state for one supported game window.</summary>
public readonly record struct QuickToggleWindowState(bool Visible, bool IsPaused, ulong EligibleMask);

/// <summary>Describes one persistent game addon that can host a quick-toggle button.</summary>
public sealed class QuickToggleAddonEntry
{
    public QuickToggleAddonEntry(
        string addonName,
        TranslationSurface[] surfaces,
        bool requiresStandaloneOrGuildLeveJournalDetail = false,
        bool suppressWhenBuddyInspect = false)
    {
        AddonName = addonName;
        AddonNameUtf8 = Encoding.UTF8.GetBytes(addonName);
        Surfaces = surfaces;
        RequiresStandaloneOrGuildLeveJournalDetail = requiresStandaloneOrGuildLeveJournalDetail;
        SuppressWhenBuddyInspect = suppressWhenBuddyInspect;
    }

    public string AddonName { get; }

    public byte[] AddonNameUtf8 { get; }

    public TranslationSurface[] Surfaces { get; }

    public bool RequiresStandaloneOrGuildLeveJournalDetail { get; }

    public bool SuppressWhenBuddyInspect { get; }
}

/// <summary>
/// Pure catalog and eligibility rules for the quick-toggle button attached to compatible-native
/// (<see cref="DisplayMode.InGameText"/>) game windows.
/// </summary>
public static class QuickTogglePolicy
{
    private static readonly QuickToggleAddonEntry[] SupportedAddonEntries =
    [
        // Codex & Notes
        new("AkatsukiNote", [TranslationSurface.CodexAndNotes]),
        new("WeeklyBingo", [TranslationSurface.CodexAndNotes]),
        new("MYCWarResultNotebook", [TranslationSurface.CodexAndNotes]),
        new("VVDNotebook", [TranslationSurface.CodexAndNotes]),
        new("MKDLoreBook", [TranslationSurface.CodexAndNotes]),
        new("QuestRedo", [TranslationSurface.CodexAndNotes]),
        new("RelicNoteBook", [TranslationSurface.CodexAndNotes]),

        // Minions & Pets
        new("MinionNoteBook", [TranslationSurface.MinionsAndPets]),

        // Collectible Names
        new("MountNoteBook", [TranslationSurface.CollectibleNames]),
        new("OrnamentNoteBook", [TranslationSurface.CollectibleNames]),
        new("TitleList", [TranslationSurface.CollectibleNames]),
        new("CharacterTitle", [TranslationSurface.CollectibleNames]),

        // Map
        new("AreaMap", [TranslationSurface.Map]),
        new("Teleport", [TranslationSurface.Map]),
        new("TelepotTown", [TranslationSurface.Map]),

        // Actions
        new("ActionMenu", [TranslationSurface.Actions]),
        new("PvPCharacter", [TranslationSurface.Actions]),
        new("PvpProfile", [TranslationSurface.Actions]),
        new("AOZNotebook", [TranslationSurface.Actions, TranslationSurface.ActionDescriptions]),

        // Menus
        new("SystemMenu", [TranslationSurface.Menus]),
        new("ConfigSystem", [TranslationSurface.Menus]),
        new("ConfigCharacter", [TranslationSurface.Menus]),
        new("ConfigKeybind", [TranslationSurface.Menus]),
        new("Currency", [TranslationSurface.Menus]),
        new("Character", [TranslationSurface.Menus, TranslationSurface.CollectibleNames]),
        new("CharacterInspect", [TranslationSurface.Menus, TranslationSurface.CollectibleNames], suppressWhenBuddyInspect: true),

        // Quests
        new("RecommendList", [TranslationSurface.Quests]),
        new("Journal", [TranslationSurface.Quests, TranslationSurface.QuestDetails]),
        new("JournalAccept", [TranslationSurface.Quests, TranslationSurface.QuestDetails]),
        new("JournalResult", [TranslationSurface.Quests, TranslationSurface.QuestDetails]),
        new("JournalDetail", [TranslationSurface.Quests, TranslationSurface.QuestDetails], requiresStandaloneOrGuildLeveJournalDetail: true),

        // Duties
        new("LookingForGroup", [TranslationSurface.Duties]),
        new("LookingForGroupDetail", [TranslationSurface.Duties, TranslationSurface.Map]),
        new("ContentsFinder", [TranslationSurface.Duties, TranslationSurface.DutyDescriptions]),
        new("RaidFinder", [TranslationSurface.Duties, TranslationSurface.DutyDescriptions]),
        new("ContentsInfo", [TranslationSurface.Duties, TranslationSurface.DutyDescriptions]),
        new("ContentsNote", [TranslationSurface.Duties, TranslationSurface.DutyDescriptions]),

        // Items & Shops
        new("NeedGreed", [TranslationSurface.Items]),
        new("MiragePrismPrismBoxCrystallize", [TranslationSurface.Items]),
        new("Shop", [TranslationSurface.Items, TranslationSurface.Shops]),
        new("InclusionShop", [TranslationSurface.Items, TranslationSurface.Shops]),
        new("ShopExchangeCurrency", [TranslationSurface.Items, TranslationSurface.Shops]),
        new("ShopExchangeItem", [TranslationSurface.Items, TranslationSurface.Shops]),
        new("CollectablesShop", [TranslationSurface.Items, TranslationSurface.Shops]),
        new("GrandCompanyExchange", [TranslationSurface.Items, TranslationSurface.Shops]),
        new("FreeCompanyCreditShop", [TranslationSurface.Items, TranslationSurface.Shops]),
        new("DisposalShop", [TranslationSurface.Items, TranslationSurface.Shops]),
        new("LotteryExchangeShop", [TranslationSurface.Items, TranslationSurface.Shops]),
        new("FittingShop", [TranslationSurface.Items, TranslationSurface.Shops]),

        // Chat Log
        new("ChatLog", [TranslationSurface.ChatLog]),
        new("ChatLogPanel_1", [TranslationSurface.ChatLog]),
        new("ChatLogPanel_2", [TranslationSurface.ChatLog]),
        new("ChatLogPanel_3", [TranslationSurface.ChatLog]),
    ];

    private static readonly QuickToggleAddonEntry[]?[] EntriesByLength = BuildEntriesByLength(SupportedAddonEntries);
    private static readonly ulong SupportedSurfaceMask = BuildSupportedSurfaceMask(SupportedAddonEntries);

    /// <summary>Persistent game addons that can display a quick-toggle button.</summary>
    public static readonly IReadOnlyList<QuickToggleAddonEntry> SupportedAddons = SupportedAddonEntries;

    /// <summary>True when <paramref name="surface"/> has at least one persistent window that can host a quick-toggle button.</summary>
    public static bool SupportsQuickToggle(TranslationSurface surface)
        => (SupportedSurfaceMask & QuickToggleState.SurfaceMask(surface)) != 0UL;

    /// <summary>
    /// Zero-allocation lookup of a supported addon entry by its raw UTF-8 name bytes.
    /// Accepts either trimmed spans or NUL-terminated fixed buffers.
    /// </summary>
    public static bool TryFindAddon(ReadOnlySpan<byte> rawNameUtf8, [NotNullWhen(true)] out QuickToggleAddonEntry? entry)
    {
        if (rawNameUtf8.IsEmpty)
        {
            entry = null;
            return false;
        }

        var nul = rawNameUtf8.IndexOf((byte)0);
        if (nul >= 0)
            rawNameUtf8 = rawNameUtf8[..nul];

        var length = rawNameUtf8.Length;
        if (length == 0 || length >= EntriesByLength.Length)
        {
            entry = null;
            return false;
        }

        var bucket = EntriesByLength[length];
        if (bucket is null)
        {
            entry = null;
            return false;
        }

        for (var i = 0; i < bucket.Length; i++)
        {
            var candidate = bucket[i];
            if (rawNameUtf8.SequenceEqual(candidate.AddonNameUtf8))
            {
                entry = candidate;
                return true;
            }
        }

        entry = null;
        return false;
    }

    /// <summary>
    /// True when <paramref name="surface"/> can be toggled right now (plugin and button enabled,
    /// per-surface quick-toggle enabled, not overridden by <see cref="Configuration.PageAllSheets"/>,
    /// and active runtime mode resolved to <see cref="DisplayMode.InGameText"/>).
    /// </summary>
    public static bool IsSurfaceEligible(Configuration configuration, TranslationSurface surface)
        => configuration.Enabled
           && configuration.ShowQuickToggleButton
           && !configuration.PageAllSheets
           && SupportsQuickToggle(surface)
           && configuration.SurfaceSettingsFor(surface).ShowQuickToggle
           && NativeUiPolicy.ModeForIgnoringQuickToggle(configuration, surface) == DisplayMode.InGameText;

    /// <summary>
    /// Evaluates whether a window with <paramref name="surfaces"/> should show a quick-toggle
    /// button and whether it currently reflects a paused (English) state.
    /// </summary>
    public static QuickToggleWindowState EvaluateWindow(
        Configuration configuration,
        QuickToggleState state,
        ReadOnlySpan<TranslationSurface> surfaces)
    {
        ulong eligibleMask = 0UL;
        for (var i = 0; i < surfaces.Length; i++)
        {
            var surface = surfaces[i];
            if (IsSurfaceEligible(configuration, surface))
                eligibleMask |= QuickToggleState.SurfaceMask(surface);
        }

        if (eligibleMask == 0UL)
            return default;

        // Show Chinese when any eligible surface is active; show English only when all are paused.
        var isPaused = (state.PausedMask & eligibleMask) == eligibleMask;
        return new QuickToggleWindowState(Visible: true, IsPaused: isPaused, EligibleMask: eligibleMask);
    }

    /// <summary>True when a settings change requires clearing all temporary quick-toggle pauses.</summary>
    internal static bool ShouldClearAll(SettingsChanges changes)
        => changes.PluginDisabled || changes.QuickToggleDisabled;

    private static ulong BuildSupportedSurfaceMask(QuickToggleAddonEntry[] entries)
    {
        ulong mask = 0UL;
        for (var i = 0; i < entries.Length; i++)
        {
            var surfaces = entries[i].Surfaces;
            for (var j = 0; j < surfaces.Length; j++)
                mask |= QuickToggleState.SurfaceMask(surfaces[j]);
        }

        return mask;
    }

    private static QuickToggleAddonEntry[]?[] BuildEntriesByLength(QuickToggleAddonEntry[] entries)
    {
        var maxLength = 0;
        for (var i = 0; i < entries.Length; i++)
        {
            if (entries[i].AddonNameUtf8.Length > maxLength)
                maxLength = entries[i].AddonNameUtf8.Length;
        }

        var lists = new List<QuickToggleAddonEntry>?[maxLength + 1];
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var len = entry.AddonNameUtf8.Length;
            lists[len] ??= [];
            lists[len]!.Add(entry);
        }

        var buckets = new QuickToggleAddonEntry[]?[maxLength + 1];
        for (var i = 0; i < lists.Length; i++)
        {
            if (lists[i] is { Count: > 0 } bucket)
                buckets[i] = bucket.ToArray();
        }

        return buckets;
    }
}
