using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Pure gating, bilingual formatting, affix-preservation, and dynamic description matching rules
/// for compatible-native <c>Duties</c> and <c>DutyDescriptions</c> rendering.
/// </summary>
internal static class DutyTextPolicy
{
    public const string ContentsFinderAddon = "ContentsFinder";
    public const string RaidFinderAddon = "RaidFinder";
    public const string JournalDetailAddon = "JournalDetail";
    public const string ContentsFinderConfirmAddon = "ContentsFinderConfirm";
    public const string ContentsFinderStatusAddon = "ContentsFinderStatus";
    public const string ContentsInfoAddon = "ContentsInfo";
    public const string ContentsNoteAddon = "ContentsNote";
    public const string LookingForGroupAddon = "LookingForGroup";
    public const string LookingForGroupDetailAddon = "LookingForGroupDetail";

    /// <summary>
    /// Internal placeholder standing in for CN <c>ContentRoulette</c> <c>&lt;SetResetTime&gt;&lt;If(...)&gt;</c>
    /// daily reset-hour macros until substituted from the live English reset time.
    /// </summary>
    internal const string ResetHourPlaceholder = DutyLookup.ResetHourPlaceholder;

    public static bool IsDutyNameInGameText(Configuration configuration)
        => configuration.Enabled
           && NativeUiPolicy.IsInGameText(configuration, TranslationSurface.Duties);

    public static bool IsDutyDescriptionInGameText(Configuration configuration)
        => configuration.Enabled
           && NativeUiPolicy.IsInGameText(configuration, TranslationSurface.DutyDescriptions);

    public static bool IsAnyDutyInGameText(Configuration configuration)
        => IsDutyNameInGameText(configuration) || IsDutyDescriptionInGameText(configuration);

    public static bool IsMapInGameText(Configuration configuration)
        => configuration.Enabled
           && NativeUiPolicy.IsInGameText(configuration, TranslationSurface.Map);

    /// <summary>
    /// True when <paramref name="addonName"/> has at least one active compatible-native surface.
    /// <c>RaidFinder</c>, <c>ContentsFinderConfirm</c>, <c>ContentsFinderStatus</c>, and
    /// <c>LookingForGroup</c> only display duty names (never duty descriptions; <c>RaidFinder</c>'s
    /// description lives in its embedded <c>JournalDetail</c>), so they stay idle when only
    /// <c>DutyDescriptions</c> is enabled. <c>LookingForGroupDetail</c> also translates place names
    /// when <c>Map</c> is active.
    /// </summary>
    public static bool IsAddonEnabled(Configuration configuration, string addonName)
        => addonName switch
        {
            ContentsFinderAddon
                or JournalDetailAddon
                or ContentsInfoAddon
                or ContentsNoteAddon => IsAnyDutyInGameText(configuration),
            RaidFinderAddon
                or ContentsFinderConfirmAddon
                or ContentsFinderStatusAddon
                or LookingForGroupAddon => IsDutyNameInGameText(configuration),
            LookingForGroupDetailAddon => IsDutyNameInGameText(configuration) || IsMapInGameText(configuration),
            _ => false,
        };

    /// <summary>
    /// True for Party Finder addons that other Dalamud plugins (such as SimpleTweaks
    /// <c>EchoPartyFinder</c>) read between frames and therefore require mandatory <c>PostDraw</c>
    /// English restoration.
    /// </summary>
    public static bool RequiresPostDrawRestore(string addonName)
        => string.Equals(addonName, LookingForGroupAddon, StringComparison.Ordinal)
           || string.Equals(addonName, LookingForGroupDetailAddon, StringComparison.Ordinal);

    /// <summary>
    /// Formats a duty or roulette title with an optional bilingual English suffix.
    /// </summary>
    public static string FormatDutyName(string chineseName, string? englishName, bool showEnglish)
        => NativeSurfaceLookup.FormatBilingual(chineseName, englishName?.Trim(), showEnglish);

    /// <summary>
    /// Resolves the active <see cref="ContentsId"/> from <c>AgentContentsFinder</c> without
    /// assuming <see cref="ContentsType.Regular"/> when the Duty Roulette tab (<c>SelectedTab == 0</c>)
    /// is active.
    /// </summary>
    public static ContentsId ResolveFallbackSelectedDuty(
        ContentsId agentSelectedDuty,
        int interfaceSubSelectedDutyId,
        byte selectedTab)
    {
        if (agentSelectedDuty.Id != 0)
            return agentSelectedDuty;

        if (interfaceSubSelectedDutyId <= 0)
            return default;

        return new ContentsId
        {
            ContentType = selectedTab == 0 ? ContentsType.Roulette : ContentsType.Regular,
            Id = (uint)interfaceSubSelectedDutyId,
        };
    }

    public static bool MatchesSelectedDescription(string? nodeText, string? agentDescription)
        => DutyLookup.MatchesSelectedDescription(nodeText, agentDescription);

    public static string NormalizeDescriptionForMatch(string? text)
        => DutyLookup.NormalizeDescriptionForMatch(text);

    public static bool MatchesExpectedDescription(string? nodeText, string? expectedExdDescription)
        => DutyLookup.MatchesExpectedDescription(nodeText, expectedExdDescription);

    public static bool TryExtractResetHour24(string? englishText, out int hour24)
        => DutyLookup.TryExtractResetHour24(englishText, out hour24);

    public static bool TryExtractResetTime24(string? englishText, out int hour24, out int minute)
        => DutyLookup.TryExtractResetTime24(englishText, out hour24, out minute);

    public static bool TryExtractResetTime24(string? englishText, out string formattedTime24)
        => DutyLookup.TryExtractResetTime24(englishText, out formattedTime24);

    public static string ApplyRouletteResetHour(
        string chineseDesc,
        string? liveEnglishDesc,
        int? fallbackHour24 = null)
        => DutyLookup.ApplyRouletteResetHour(chineseDesc, liveEnglishDesc, fallbackHour24);

    /// <summary>
    /// Splits leading runtime markers (PUA icons, bullets, level/item-level badges) and trailing
    /// runtime suffixes (numeric counters/timers) away from the translatable duty name while
    /// keeping real duty suffixes such as <c>(Hard)</c>, <c>(Extreme)</c>, <c>(Savage)</c>, or
    /// <c>(Ultimate)</c> intact inside <c>Core</c>.
    /// </summary>
    public static (string Prefix, string Core, string Suffix) SplitAffixes(string input)
    {
        if (string.IsNullOrEmpty(input))
            return (string.Empty, string.Empty, string.Empty);

        var (prefix, core, suffix) = QuestTextPolicy.SplitAffixes(input);
        if (core.Length == 0)
            return (prefix, core, suffix);

        // Also peel optional leading item-level badge ("iLv 650 ", "iLv. 650 ", "[iLv 650] ")
        // that appears on some duty list rows.
        var shifted = SkipLeadingItemLevelBadge(core);
        if (shifted > 0 && shifted < core.Length)
        {
            prefix = string.Concat(prefix, core.AsSpan(0, shifted));
            core = core[shifted..];
        }

        return (prefix, core, suffix);
    }

    /// <summary>
    /// Attempts to translate a duty label while preserving any runtime prefix/suffix affixes.
    /// Always tries the verbatim trimmed string first so duty titles naturally containing
    /// parentheses or numbers match directly.
    /// </summary>
    public static bool TryTranslateWithAffixes(
        string input,
        Func<string, string?> translateCore,
        out string translated)
    {
        translated = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var leadWs = 0;
        while (leadWs < input.Length && char.IsWhiteSpace(input[leadWs]))
            leadWs++;

        var trailWs = input.Length;
        while (trailWs > leadWs && char.IsWhiteSpace(input[trailWs - 1]))
            trailWs--;

        var fullCore = input[leadWs..trailWs];
        var direct = translateCore(fullCore);
        if (!string.IsNullOrEmpty(direct))
        {
            translated = leadWs == 0 && trailWs == input.Length
                ? direct
                : string.Concat(input.AsSpan(0, leadWs), direct, input.AsSpan(trailWs));
            return true;
        }

        var (prefix, core, suffix) = SplitAffixes(input);
        if (core.Length == 0 || string.Equals(core, fullCore, StringComparison.Ordinal))
            return false;

        var mapped = translateCore(core);
        if (string.IsNullOrEmpty(mapped))
            return false;

        translated = string.Concat(prefix, mapped, suffix);
        return true;
    }

    private static int SkipLeadingItemLevelBadge(string text)
    {
        var i = 0;
        var bracketed = text.Length > 0 && text[0] == '[';
        if (bracketed)
            i++;

        if (i + 3 >= text.Length)
            return 0;

        if ((text[i] is not ('i' or 'I'))
            || (text[i + 1] is not ('l' or 'L'))
            || (text[i + 2] is not ('v' or 'V')))
        {
            return 0;
        }

        i += 3;
        if (i < text.Length && text[i] == '.')
            i++;

        while (i < text.Length && char.IsWhiteSpace(text[i]))
            i++;

        var digits = 0;
        while (i < text.Length && text[i] is >= '0' and <= '9')
        {
            i++;
            digits++;
        }

        if (digits is < 1 or > 4)
            return 0;

        if (bracketed)
        {
            if (i >= text.Length || text[i] != ']')
                return 0;
            i++;
        }
        else if (i >= text.Length || !char.IsWhiteSpace(text[i]))
        {
            return 0;
        }

        while (i < text.Length && char.IsWhiteSpace(text[i]))
            i++;

        return i < text.Length ? i : 0;
    }
}
