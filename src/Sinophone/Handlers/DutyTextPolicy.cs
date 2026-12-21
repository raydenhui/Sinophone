using System.Globalization;
using System.Text.RegularExpressions;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Pure gating, bilingual formatting, affix-preservation, and dynamic description matching rules
/// for compatible-native <c>Duties</c> and <c>DutyDescriptions</c> rendering.
/// </summary>
internal static partial class DutyTextPolicy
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
    internal const string ResetHourPlaceholder = "{SINOPHONE_RESET_HOUR}";

    [GeneratedRegex(
        @"resets at\s+(?:(?<h12>1[0-2]|0?[1-9])(?::[0-5]\d)?\s*(?<meridiem>[ap])\.m\.|(?<h24>[01]?\d|2[0-3]):[0-5]\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ResetTimeRegex();

    public static bool IsDutyNameInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.Duties)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Duties) == DisplayMode.InGameText;

    public static bool IsDutyDescriptionInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.DutyDescriptions)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.DutyDescriptions) == DisplayMode.InGameText;

    public static bool IsAnyDutyInGameText(Configuration configuration)
        => IsDutyNameInGameText(configuration) || IsDutyDescriptionInGameText(configuration);

    public static bool IsMapInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.Map)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Map) == DisplayMode.InGameText;

    /// <summary>
    /// True when <paramref name="addonName"/> has at least one active compatible-native surface.
    /// <c>RaidFinder</c>, <c>ContentsFinderConfirm</c>, <c>ContentsFinderStatus</c>,
    /// <c>LookingForGroup</c>, and <c>LookingForGroupDetail</c> only display duty names (never
    /// duty descriptions; <c>RaidFinder</c>'s description lives in its embedded <c>JournalDetail</c>),
    /// so they stay idle when only <c>DutyDescriptions</c> is enabled.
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
                or LookingForGroupAddon
                or LookingForGroupDetailAddon => IsDutyNameInGameText(configuration),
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
    /// Formats a duty or roulette title with an optional bilingual English suffix, matching
    /// <c>QuestTextPolicy</c>, <c>ItemNameHandler</c>, and <c>NamePlateNameWriter</c>.
    /// </summary>
    public static string FormatDutyName(string chineseName, string? englishName, bool showEnglish)
    {
        if (!showEnglish || string.IsNullOrWhiteSpace(englishName))
            return chineseName;

        var trimmedEnglish = englishName.Trim();
        if (string.Equals(chineseName, trimmedEnglish, StringComparison.Ordinal))
            return chineseName;

        return $"{chineseName} ({trimmedEnglish})";
    }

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

    /// <summary>
    /// Checks whether a visible Duty Finder / <c>JournalDetail</c> text node holds the currently
    /// selected duty's description reported by <c>AgentContentsFinder.InterfaceSub.Description</c>
    /// or <c>AgentRaidFinder.InterfaceSub.Description</c>, avoiding hardcoded ULD node IDs.
    /// </summary>
    public static bool MatchesSelectedDescription(string? nodeText, string? agentDescription)
    {
        var normalizedNode = DutyLookup.NormalizeKey(nodeText);
        var normalizedAgent = DutyLookup.NormalizeKey(agentDescription);
        if (normalizedNode.Length == 0 || normalizedAgent.Length == 0)
            return false;

        if (string.Equals(normalizedNode, normalizedAgent, StringComparison.OrdinalIgnoreCase))
            return true;

        return WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(nodeText, normalizedNode, out var softHyphenNode)
               && string.Equals(softHyphenNode, normalizedAgent, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Normalizes a duty or roulette description for EXD lookup matching by collapsing wraps and
    /// stripping runtime-evaluated daily reset times (<c>resets at 11 p.m.</c> -&gt; <c>resets at</c>)
    /// so live <c>ContentRoulette</c> nodes match macro-stripped EXD rows.
    /// </summary>
    public static string NormalizeDescriptionForMatch(string? text)
    {
        var normalized = DutyLookup.NormalizeKey(text);
        if (normalized.Length == 0)
            return string.Empty;

        if (normalized.Contains("resets at", StringComparison.OrdinalIgnoreCase))
            normalized = ResetTimeRegex().Replace(normalized, "resets at");

        return normalized;
    }

    /// <summary>
    /// Checks whether a live description node matches an EXD description, tolerating both
    /// soft-hyphen wraps and runtime-evaluated <c>ContentRoulette</c> daily reset times.
    /// </summary>
    public static bool MatchesExpectedDescription(string? nodeText, string? expectedExdDescription)
    {
        var normalizedExpected = NormalizeDescriptionForMatch(expectedExdDescription);
        if (normalizedExpected.Length == 0)
            return false;

        var normalizedNode = NormalizeDescriptionForMatch(nodeText);
        if (normalizedNode.Length == 0)
            return false;

        if (string.Equals(normalizedNode, normalizedExpected, StringComparison.OrdinalIgnoreCase))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(nodeText, DutyLookup.NormalizeKey(nodeText), out var softNode))
        {
            var normalizedSoft = softNode.Contains("resets at", StringComparison.OrdinalIgnoreCase)
                ? ResetTimeRegex().Replace(softNode, "resets at")
                : softNode;
            return string.Equals(normalizedSoft, normalizedExpected, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>
    /// Extracts the 24-hour daily reset hour (0..23) from a live English <c>ContentRoulette</c>
    /// description such as <c>Reward eligibility resets at 11 p.m. (Earth time) each day.</c>.
    /// </summary>
    public static bool TryExtractResetHour24(string? englishText, out int hour24)
    {
        hour24 = 0;
        if (string.IsNullOrWhiteSpace(englishText))
            return false;

        var normalized = DutyLookup.NormalizeKey(englishText);
        var match = ResetTimeRegex().Match(normalized);
        if (!match.Success)
            return false;

        var h12Group = match.Groups["h12"];
        if (h12Group.Success
            && int.TryParse(h12Group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var h12))
        {
            var isPm = match.Groups["meridiem"].ValueSpan[0] is 'p' or 'P';
            hour24 = isPm
                ? (h12 == 12 ? 12 : h12 + 12)
                : (h12 == 12 ? 0 : h12);
            return true;
        }

        var h24Group = match.Groups["h24"];
        if (h24Group.Success
            && int.TryParse(h24Group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var h24))
        {
            hour24 = h24;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Substitutes <see cref="ResetHourPlaceholder"/> in CN <c>ContentRoulette</c> descriptions
    /// using the 24-hour reset time read from the live English description (or local equivalent of
    /// FFXIV's 15:00 UTC daily reset when unavailable) so the placeholder never leaks to the UI.
    /// </summary>
    public static string ApplyRouletteResetHour(
        string chineseDesc,
        string? liveEnglishDesc,
        int? fallbackHour24 = null)
    {
        if (string.IsNullOrEmpty(chineseDesc)
            || !chineseDesc.Contains(ResetHourPlaceholder, StringComparison.Ordinal))
        {
            return chineseDesc;
        }

        int hour24;
        if (!TryExtractResetHour24(liveEnglishDesc, out hour24))
        {
            hour24 = fallbackHour24
                     ?? new DateTimeOffset(DateTime.UtcNow.Date.AddHours(15), TimeSpan.Zero).ToLocalTime().Hour;
        }

        return chineseDesc.Replace(
            ResetHourPlaceholder,
            hour24.ToString(CultureInfo.InvariantCulture),
            StringComparison.Ordinal);
    }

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
