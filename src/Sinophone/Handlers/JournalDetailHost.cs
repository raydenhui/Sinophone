using FFXIVClientStructs.FFXIV.Client.UI;

namespace Sinophone.Handlers;

/// <summary>
/// Identifies which host window owns a live <c>JournalDetail</c> child addon so
/// <see cref="DutyHandler"/> and <see cref="QuestHandler"/> never fight over or clobber each
/// other's <c>JournalDetail</c> instance (even when both <c>Journal</c> and <c>ContentsFinder</c>
/// are open simultaneously).
/// </summary>
internal enum JournalDetailOwner
{
    None,
    ContentsFinder,
    RaidFinder,
    Journal,
    GuildLeve,
}

/// <summary>
/// Shared host-ownership lookup for <c>JournalDetail</c>, which FFXIV embeds via
/// <c>AtkAddonControl</c> into <c>ContentsFinder</c>, <c>RaidFinder</c>, <c>Journal</c>, and
/// <c>GuildLeve</c>.
/// </summary>
internal static unsafe class JournalDetailHost
{
    public const string JournalDetailAddon = "JournalDetail";
    public const string GuildLeveJournalDetailSwapperKey = "JournalDetail#GuildLeve";
    public const string ContentsFinderAddon = "ContentsFinder";
    public const string RaidFinderAddon = "RaidFinder";
    public const string JournalAddon = "Journal";
    public const string GuildLeveAddon = "GuildLeve";

    private const int MaxJournalDetailInstances = 4;
    private const int MaxChildAddonWalk = 32;
    private const int MaxOwnerCacheEntries = 16;
    private static readonly Dictionary<(nint AddonAddress, ushort HostId, ushort ParentId), JournalDetailOwner> OwnerCache = new();

    public static bool IsDutyOwned(JournalDetailOwner owner)
        => owner is JournalDetailOwner.ContentsFinder or JournalDetailOwner.RaidFinder;

    public static bool IsQuestOrLeveOwned(JournalDetailOwner owner)
        => owner is JournalDetailOwner.Journal or JournalDetailOwner.GuildLeve;

    public static string QuestSwapperKeyFor(JournalDetailOwner owner)
        => owner == JournalDetailOwner.GuildLeve ? GuildLeveJournalDetailSwapperKey : JournalDetailAddon;

    internal static void InvalidateCache(AtkUnitBase* journalDetail)
    {
        if (journalDetail is null || OwnerCache.Count == 0)
            return;

        var address = (nint)journalDetail;
        List<(nint AddonAddress, ushort HostId, ushort ParentId)>? toRemove = null;
        foreach (var key in OwnerCache.Keys)
        {
            if (key.AddonAddress == address)
            {
                toRemove ??= [];
                toRemove.Add(key);
            }
        }

        if (toRemove is null)
            return;

        for (var i = 0; i < toRemove.Count; i++)
            OwnerCache.Remove(toRemove[i]);
    }

    internal static void ClearCache() => OwnerCache.Clear();

    internal static JournalDetailOwner ResolveOwnerWithCache(
        AtkUnitBase* journalDetail,
        Func<JournalDetailOwner> computeOwner)
    {
        if (journalDetail is null)
            return JournalDetailOwner.None;

        var hostId = journalDetail->HostId;
        var parentId = journalDetail->ParentId;
        if (hostId == 0 && parentId == 0)
            return computeOwner();

        var key = ((nint)journalDetail, hostId, parentId);
        if (OwnerCache.TryGetValue(key, out var cached))
            return cached;

        var owner = computeOwner();
        if (owner != JournalDetailOwner.None)
        {
            if (OwnerCache.Count >= MaxOwnerCacheEntries)
                OwnerCache.Clear();
            OwnerCache[key] = owner;
        }

        return owner;
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static JournalDetailOwner ResolveOwner(AtkUnitBase* journalDetail, IGameGui gameGui)
    {
        if (journalDetail is null)
            return JournalDetailOwner.None;

        return ResolveOwnerWithCache(journalDetail, () =>
        {
            var contentsFinder = (AtkUnitBase*)gameGui.GetAddonByName<AtkUnitBase>(ContentsFinderAddon, 1);
            var raidFinder = (AtkUnitBase*)gameGui.GetAddonByName<AtkUnitBase>(RaidFinderAddon, 1);
            var journal = (AtkUnitBase*)gameGui.GetAddonByName<AtkUnitBase>(JournalAddon, 1);
            var guildLeve = (AtkUnitBase*)gameGui.GetAddonByName<AtkUnitBase>(GuildLeveAddon, 1);

            return ResolveOwnerCore(journalDetail, contentsFinder, raidFinder, journal, guildLeve);
        });
    }

    /// <summary>
    /// Scans live <c>JournalDetail</c> addon instances (indices 1..4) and returns the first
    /// instance owned by Duty/Raid Finder (<paramref name="dutyOwned"/> = true) or Quest/Leve
    /// (<paramref name="dutyOwned"/> = false).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static AtkUnitBase* FindOwnedJournalDetail(IGameGui gameGui, bool dutyOwned)
    {
        for (var index = 1; index <= MaxJournalDetailInstances; index++)
        {
            var candidate = (AtkUnitBase*)gameGui.GetAddonByName<AtkUnitBase>(JournalDetailAddon, index);
            if (candidate is null)
                continue;

            var owner = ResolveOwner(candidate, gameGui);
            if (dutyOwned ? IsDutyOwned(owner) : !IsDutyOwned(owner))
                return candidate;
        }

        return null;
    }

    /// <summary>
    /// Scans live <c>JournalDetail</c> addon instances (indices 1..4) and returns the instance
    /// mapped to <paramref name="swapperKey"/> (<see cref="GuildLeveJournalDetailSwapperKey"/> or
    /// <see cref="JournalDetailAddon"/> for Journal and standalone instances).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static AtkUnitBase* FindQuestJournalDetail(IGameGui gameGui, string swapperKey)
    {
        var wantGuildLeve = string.Equals(swapperKey, GuildLeveJournalDetailSwapperKey, StringComparison.Ordinal);
        for (var index = 1; index <= MaxJournalDetailInstances; index++)
        {
            var candidate = (AtkUnitBase*)gameGui.GetAddonByName<AtkUnitBase>(JournalDetailAddon, index);
            if (candidate is null)
                continue;

            var owner = ResolveOwner(candidate, gameGui);
            if (wantGuildLeve)
            {
                if (owner == JournalDetailOwner.GuildLeve)
                    return candidate;
            }
            else if (!IsDutyOwned(owner) && owner != JournalDetailOwner.GuildLeve)
            {
                return candidate;
            }
        }

        return null;
    }

    internal static JournalDetailOwner ResolveOwnerCore(
        AtkUnitBase* journalDetail,
        AtkUnitBase* contentsFinder,
        AtkUnitBase* raidFinder,
        AtkUnitBase* journal,
        AtkUnitBase* guildLeve)
    {
        if (journalDetail is null)
            return JournalDetailOwner.None;

        // 1. Authoritative: check AtkAddonControl.ChildAddons pointer ownership on Duty/Raid Finder.
        if (contentsFinder is not null
            && IsChildOfAddonControl(&((AddonContentsFinder*)contentsFinder)->AddonControl, journalDetail))
        {
            return JournalDetailOwner.ContentsFinder;
        }

        if (raidFinder is not null
            && IsChildOfAddonControl(&((AddonRaidFinder*)raidFinder)->AddonControl, journalDetail))
        {
            return JournalDetailOwner.RaidFinder;
        }

        // 2. Authoritative: match HostId or ParentId against live host addons.
        var hostId = journalDetail->HostId;
        var parentId = journalDetail->ParentId;
        if (hostId != 0 || parentId != 0)
        {
            if (MatchesAddonId(contentsFinder, hostId, parentId))
                return JournalDetailOwner.ContentsFinder;
            if (MatchesAddonId(raidFinder, hostId, parentId))
                return JournalDetailOwner.RaidFinder;
            if (MatchesAddonId(journal, hostId, parentId))
                return JournalDetailOwner.Journal;
            if (MatchesAddonId(guildLeve, hostId, parentId))
                return JournalDetailOwner.GuildLeve;
        }

        // 3. Fallback when HostId/ParentId/ChildAddons are unset: disambiguate by visible host.
        var cfVisible = contentsFinder is not null && contentsFinder->IsVisible;
        var rfVisible = raidFinder is not null && raidFinder->IsVisible;
        var journalVisible = journal is not null && journal->IsVisible;
        var guildLeveVisible = guildLeve is not null && guildLeve->IsVisible;

        if (!journalVisible && !guildLeveVisible)
        {
            if (cfVisible)
                return JournalDetailOwner.ContentsFinder;
            if (rfVisible)
                return JournalDetailOwner.RaidFinder;
            return JournalDetailOwner.None;
        }

        return guildLeveVisible && !journalVisible
            ? JournalDetailOwner.GuildLeve
            : JournalDetailOwner.Journal;
    }

    private static bool MatchesAddonId(AtkUnitBase* host, ushort hostId, ushort parentId)
        => host is not null
           && host->Id != 0
           && (host->Id == hostId || host->Id == parentId);

    private static bool IsChildOfAddonControl(AtkAddonControl* control, AtkUnitBase* target)
    {
        if (control is null || target is null)
            return false;

        var count = control->ChildAddons.LongCount;
        if (count <= 0 || count > MaxChildAddonWalk)
            return false;

        var steps = 0;
        foreach (var childPtr in control->ChildAddons)
        {
            if (++steps > MaxChildAddonWalk)
                break;

            var info = childPtr.Value;
            if (info is not null && info->AtkUnitBase == target)
                return true;
        }

        return false;
    }
}
