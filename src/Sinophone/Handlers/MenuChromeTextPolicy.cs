using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Live character/world strings that <see cref="MenuChromeHandler"/> must never translate inside
/// <c>Character</c> / <c>CharacterStatus</c> / <c>CharacterInspect</c> windows (local and
/// inspected player names, FC names/tags, worlds, and inspected search comments).
/// </summary>
internal readonly record struct MenuExclusionContext(
    string? PlayerName = null,
    string? FreeCompanyName = null,
    string? FreeCompanyTag = null,
    string? WorldName = null,
    string? HomeWorldName = null,
    string? InspectedPlayerName = null,
    string? InspectedFreeCompanyName = null,
    string? InspectedFreeCompanyTag = null,
    string? InspectedWorldName = null,
    string? InspectedHomeWorldName = null,
    string? InspectedSearchComment = null)
{
    public MenuExclusionContext WithInspectedTarget(
        string? playerName,
        string? freeCompanyName,
        string? freeCompanyTag,
        string? worldName,
        string? homeWorldName,
        string? searchComment)
        => this with
        {
            InspectedPlayerName = playerName,
            InspectedFreeCompanyName = freeCompanyName,
            InspectedFreeCompanyTag = freeCompanyTag,
            InspectedWorldName = worldName,
            InspectedHomeWorldName = homeWorldName,
            InspectedSearchComment = searchComment,
        };
}

/// <summary>
/// Pure allowlist, independent surface gating, safety-exclusion, and static-chrome resolution rules
/// for compatible-native (<c>InGameText</c>) selective safe <c>Menus</c> chrome.
/// </summary>
internal static class MenuChromeTextPolicy
{
    public const string CharacterAddon = "Character";
    public const string CharacterStatusAddon = "CharacterStatus";
    public const string CharacterClassAddon = "CharacterClass";
    public const string CharacterReputeAddon = "CharacterRepute";
    public const string CharacterInspectAddon = "CharacterInspect";
    public const string ConfigSystemAddon = "ConfigSystem";
    public const string ConfigCharacterAddon = "ConfigCharacter";
    public const string ConfigKeybindAddon = "ConfigKeybind";
    public const string SystemMenuAddon = "SystemMenu";
    public const string MainCommandAddon = "_MainCommand";
    public const string MainMenuSmallAddon = "MainMenuSmall";
    public const string HudLayoutScreenAddon = "_HudLayoutScreen";
    public const string HudLayoutWindowAddon = "_HudLayoutWindow";
    public const string CurrencyAddon = "Currency";

    /// <summary>
    /// Curated allowlist of safe static UI windows. Player-text, chat, party-finder, social-list,
    /// and selection addons are intentionally excluded.
    /// </summary>
    public static readonly IReadOnlyList<string> AllowedAddons =
    [
        CharacterAddon,
        CharacterStatusAddon,
        CharacterClassAddon,
        CharacterReputeAddon,
        CharacterInspectAddon,
        ConfigSystemAddon,
        ConfigCharacterAddon,
        ConfigKeybindAddon,
        SystemMenuAddon,
        MainCommandAddon,
        MainMenuSmallAddon,
        HudLayoutScreenAddon,
        HudLayoutWindowAddon,
        CurrencyAddon,
    ];

    public static bool IsAllowedAddon(string? addonName)
        => addonName is CharacterAddon
            or CharacterStatusAddon
            or CharacterClassAddon
            or CharacterReputeAddon
            or CharacterInspectAddon
            or ConfigSystemAddon
            or ConfigCharacterAddon
            or ConfigKeybindAddon
            or SystemMenuAddon
            or MainCommandAddon
            or MainMenuSmallAddon
            or HudLayoutScreenAddon
            or HudLayoutWindowAddon
            or CurrencyAddon;

    public static bool IsCharacterProfileAddon(string? addonName)
        => addonName is CharacterAddon or CharacterStatusAddon or CharacterInspectAddon;

    public static bool IsMenusInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.OtherMenus)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Menus) == DisplayMode.InGameText;

    public static bool IsCollectibleNamesInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.CollectibleNames)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.CollectibleNames) == DisplayMode.InGameText;

    public static bool IsAnyMenuChromeInGameText(Configuration configuration)
        => IsMenusInGameText(configuration) || IsCollectibleNamesInGameText(configuration);

    public static bool IsAddonEnabled(Configuration configuration, string? addonName)
    {
        if (!IsAllowedAddon(addonName))
            return false;

        if (IsCharacterProfileAddon(addonName))
            return IsMenusInGameText(configuration) || IsCollectibleNamesInGameText(configuration);

        return IsMenusInGameText(configuration);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="nodeText"/> must be left untouched for
    /// safety: empty or ultra-short strings (<c>Length &lt;= 1</c>), CJK-containing text, numeric
    /// or <c>CharacterPanelRefined</c>-style stat values, or the local player's name, FC name/tag,
    /// or world names.
    /// </summary>
    public static bool ShouldSkipNodeText(string? nodeText, in MenuExclusionContext exclusions)
    {
        if (string.IsNullOrWhiteSpace(nodeText))
            return true;

        var trimmed = nodeText.Trim();
        if (trimmed.Length <= 1)
            return true;

        if (ContainsCjk(trimmed))
            return true;

        if (LooksLikeNumericStat(trimmed))
            return true;

        if (MatchesExcludedIdentity(trimmed, exclusions.PlayerName, matchSubstring: true)
            || MatchesExcludedIdentity(trimmed, exclusions.FreeCompanyName, matchSubstring: false)
            || MatchesExcludedIdentity(trimmed, exclusions.FreeCompanyTag, matchSubstring: false)
            || MatchesExcludedIdentity(trimmed, exclusions.WorldName, matchSubstring: false)
            || MatchesExcludedIdentity(trimmed, exclusions.HomeWorldName, matchSubstring: false)
            || MatchesExcludedIdentity(trimmed, exclusions.InspectedPlayerName, matchSubstring: true)
            || MatchesExcludedIdentity(trimmed, exclusions.InspectedFreeCompanyName, matchSubstring: false)
            || MatchesExcludedIdentity(trimmed, exclusions.InspectedFreeCompanyTag, matchSubstring: false)
            || MatchesExcludedIdentity(trimmed, exclusions.InspectedWorldName, matchSubstring: false)
            || MatchesExcludedIdentity(trimmed, exclusions.InspectedHomeWorldName, matchSubstring: false)
            || MatchesSearchComment(trimmed, exclusions.InspectedSearchComment))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Translates one visible text node on an allowlisted UI window while preserving outer SeString
    /// color/formatting envelopes verbatim, decoding inline <c>Hyphen</c>/<c>NonBreakingSpace</c>/
    /// <c>SoftHyphen</c>/<c>NewLine</c>, allowing balanced interior formatting pairs, and enforcing
    /// all safety guards.
    /// </summary>
    public static bool TryTranslateSeString(
        string addonName,
        ReadOnlySpan<byte> rawBytes,
        NativeSurfaceLookup lookup,
        bool translateMenus,
        bool translateCollectibles,
        in MenuExclusionContext exclusions,
        out string displayKey,
        out byte[] translatedUtf8,
        out bool isMultiLine,
        bool nodeIsMultiLine = false,
        Func<string, string>? fitPlainText = null,
        bool isFemale = false)
    {
        displayKey = string.Empty;
        translatedUtf8 = [];
        isMultiLine = false;

        if (rawBytes.IsEmpty || !IsAllowedAddon(addonName))
            return false;

        if (!rawBytes.Contains((byte)0x02))
        {
            var plain = Encoding.UTF8.GetString(rawBytes);
            if (plain.Contains('\u00A0'))
                plain = plain.Replace('\u00A0', ' ');
            if (!TryTranslatePlainText(
                    addonName,
                    plain,
                    lookup,
                    translateMenus,
                    translateCollectibles,
                    in exclusions,
                    out var chinese,
                    out var textMultiLine,
                    isFemale))
            {
                return false;
            }

            isMultiLine = nodeIsMultiLine || textMultiLine;
            var fitted = !isMultiLine && fitPlainText is not null ? fitPlainText(chinese) : chinese;
            displayKey = chinese;
            translatedUtf8 = SeStringNodeText.EnsureSeStringNewLines(DrawNodeSwapper.ToNullTerminatedUtf8(fitted));
            return true;
        }

        if (!NativeSeString.TryValidate(rawBytes, out _))
            return false;

        var seString = new ReadOnlySeStringSpan(rawBytes);
        var firstTextIndex = -1;
        var lastTextIndex = -1;
        var payloadIndex = 0;
        foreach (var payload in seString)
        {
            if (IsTextContributingPayload(payload))
            {
                if (firstTextIndex < 0)
                    firstTextIndex = payloadIndex;
                lastTextIndex = payloadIndex;
            }

            payloadIndex++;
        }

        if (firstTextIndex < 0)
            return false;

        Dictionary<MacroCode, int>? leadingCounts = null;
        Dictionary<MacroCode, int>? interiorCounts = null;
        Dictionary<MacroCode, int>? trailingCounts = null;
        var textBuilder = new StringBuilder(rawBytes.Length);
        var idx = 0;
        foreach (var payload in seString)
        {
            if (idx < firstTextIndex)
            {
                if (payload.Type == ReadOnlySePayloadType.Macro && IsBenignFormattingMacro(payload.MacroCode))
                    IncrementCount(ref leadingCounts, payload.MacroCode);
            }
            else if (idx > lastTextIndex)
            {
                if (payload.Type == ReadOnlySePayloadType.Macro && IsBenignFormattingMacro(payload.MacroCode))
                    IncrementCount(ref trailingCounts, payload.MacroCode);
            }
            else if (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
            {
                var chunk = Encoding.UTF8.GetString(payload.Body);
                textBuilder.Append(chunk.Contains('\u00A0') ? chunk.Replace('\u00A0', ' ') : chunk);
            }
            else if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                switch (payload.MacroCode)
                {
                    case MacroCode.NewLine:
                        textBuilder.Append('\n');
                        break;
                    case MacroCode.Hyphen:
                        textBuilder.Append('-');
                        break;
                    case MacroCode.NonBreakingSpace:
                        textBuilder.Append(' ');
                        break;
                    case MacroCode.SoftHyphen:
                        break;
                    default:
                        if (!IsBenignFormattingMacro(payload.MacroCode))
                            return false;
                        IncrementCount(ref interiorCounts, payload.MacroCode);
                        break;
                }
            }

            idx++;
        }

        HashSet<MacroCode>? dropOuterFormatting = null;
        if (interiorCounts is not null)
        {
            foreach (var (code, interiorCount) in interiorCounts)
            {
                if ((interiorCount & 1) == 0)
                    continue;

                var leadCount = leadingCounts is not null ? leadingCounts.GetValueOrDefault(code) : 0;
                var trailCount = trailingCounts is not null ? trailingCounts.GetValueOrDefault(code) : 0;
                if (((leadCount + interiorCount + trailCount) & 1) != 0)
                    return false;

                dropOuterFormatting ??= [];
                dropOuterFormatting.Add(code);
            }
        }

        var combinedPlain = textBuilder.ToString();
        if (!TryTranslatePlainText(
                addonName,
                combinedPlain,
                lookup,
                translateMenus,
                translateCollectibles,
                in exclusions,
                out var translatedText,
                out var combinedMultiLine,
                isFemale))
        {
            return false;
        }

        isMultiLine = nodeIsMultiLine || combinedMultiLine;
        var fittedText = !isMultiLine && fitPlainText is not null ? fitPlainText(translatedText) : translatedText;

        var leadingMacros = new List<byte>();
        var trailingMacros = new List<byte>();
        Span<byte> envScratch = stackalloc byte[256];
        idx = 0;
        foreach (var payload in seString)
        {
            if ((idx < firstTextIndex || idx > lastTextIndex)
                && payload.Type == ReadOnlySePayloadType.Macro
                && (dropOuterFormatting is null || !dropOuterFormatting.Contains(payload.MacroCode)))
            {
                var len = payload.EnvelopeByteLength;
                var buf = len <= envScratch.Length ? envScratch : new byte[len];
                var written = payload.WriteEnvelopeTo(buf);
                var target = idx < firstTextIndex ? leadingMacros : trailingMacros;
                for (var i = 0; i < written; i++)
                    target.Add(buf[i]);
            }

            idx++;
        }

        var output = new List<byte>(leadingMacros.Count + Encoding.UTF8.GetByteCount(fittedText) + trailingMacros.Count + 1);
        output.AddRange(leadingMacros);
        AppendWithSeNewLines(output, fittedText);
        output.AddRange(trailingMacros);
        output.Add(0);

        displayKey = translatedText;
        translatedUtf8 = output.ToArray();
        return true;
    }

    public static bool TryTranslatePlainText(
        string addonName,
        string? nodeText,
        NativeSurfaceLookup lookup,
        bool translateMenus,
        bool translateCollectibles,
        in MenuExclusionContext exclusions,
        out string translated,
        out bool isMultiLine,
        bool isFemale = false)
    {
        translated = string.Empty;
        isMultiLine = false;

        if (!IsAllowedAddon(addonName) || ShouldSkipNodeText(nodeText, in exclusions))
            return false;

        var raw = nodeText!;
        var trimmed = raw.Trim();

        // Character / CharacterStatus also host Title, Race, Tribe, GuardianDeity, and OnlineStatus
        // under CollectibleNames, gated independently from Menus.
        if (IsCharacterProfileAddon(addonName) && translateCollectibles)
        {
            if (CollectibleTextPolicy.TryResolveTitleWithBrackets(raw, lookup.Collectibles, out var bracketedTitle, isFemale))
            {
                translated = bracketedTitle;
                isMultiLine = bracketedTitle.IndexOf('\n') >= 0;
                return true;
            }

            if (lookup.Collectibles.TryResolveCharacterCollectibleByEnglish(trimmed, out var charCollectible, isFemale)
                && !string.Equals(charCollectible, raw, StringComparison.Ordinal))
            {
                translated = charCollectible;
                isMultiLine = charCollectible.IndexOf('\n') >= 0 || raw.IndexOfAny(['\r', '\n']) >= 0;
                return true;
            }
        }

        if (!translateMenus)
            return false;

        if (lookup.Menus.TryResolveMenuLabel(trimmed, out var menuLabel)
            && !string.Equals(menuLabel, raw, StringComparison.Ordinal))
        {
            translated = menuLabel;
            isMultiLine = menuLabel.IndexOf('\n') >= 0 || raw.IndexOfAny(['\r', '\n']) >= 0;
            return true;
        }

        return false;
    }

    public static NodeFitMode FitModeFor(bool isMultiLine, bool isAutoAdjustSingleLine = false)
        => isMultiLine
            ? NodeFitMode.WrapMultiLine
            : isAutoAdjustSingleLine
                ? NodeFitMode.GrowSingleLine
                : NodeFitMode.PreserveLayout;

    private static bool IsTextContributingPayload(ReadOnlySePayloadSpan payload)
        => (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
           || (payload.Type == ReadOnlySePayloadType.Macro
               && payload.MacroCode is MacroCode.Hyphen or MacroCode.NonBreakingSpace);

    private static bool IsBenignFormattingMacro(MacroCode code)
        => code is MacroCode.Color
            or MacroCode.EdgeColor
            or MacroCode.ShadowColor
            or MacroCode.ColorType
            or MacroCode.EdgeColorType
            or MacroCode.Bold
            or MacroCode.Italic
            or MacroCode.Edge
            or MacroCode.Shadow;

    private static void IncrementCount(ref Dictionary<MacroCode, int>? counts, MacroCode code)
    {
        counts ??= [];
        counts[code] = counts.TryGetValue(code, out var n) ? n + 1 : 1;
    }

    /// <summary>
    /// True when the string looks like a numeric stat, percentage, cooldown/GCD seconds value,
    /// ratio, level badge, or <c>CharacterPanelRefined</c> formatted stat value (e.g. <c>"4,210"</c>,
    /// <c>"2.47s"</c>, <c>"25.4% (+1.2%)"</c>, <c>"Lv. 100"</c>, <c>"12,345 / 20,000"</c>).
    /// </summary>
    internal static bool LooksLikeNumericStat(string trimmed)
    {
        var hasDigit = false;
        var letterCount = 0;

        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (char.IsDigit(c))
            {
                hasDigit = true;
            }
            else if (char.IsLetter(c))
            {
                letterCount++;
            }
        }

        // Pure numbers/punctuation/symbols (no letters at all): always skip.
        if (letterCount == 0)
            return true;

        if (!hasDigit)
            return false;

        // Short numeric-with-unit patterns: "2.47s", "100%", "Lv. 100", "IL 730", "1.5x", "+15%", "x99".
        if (letterCount <= 2)
            return true;

        // Level / item-level / HP / MP / XP prefixes followed by digits.
        if (trimmed.StartsWith("Lv", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("IL", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("EXP", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool MatchesExcludedIdentity(string trimmed, string? excluded, bool matchSubstring)
    {
        if (string.IsNullOrWhiteSpace(excluded))
            return false;

        var cleanExcluded = excluded.Trim();
        if (cleanExcluded.Length == 0)
            return false;

        var stripped = StripOuterBrackets(trimmed);
        if (string.Equals(trimmed, cleanExcluded, StringComparison.OrdinalIgnoreCase)
            || string.Equals(stripped, cleanExcluded, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (matchSubstring
            && cleanExcluded.Length >= 3
            && trimmed.Contains(cleanExcluded, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool MatchesSearchComment(string trimmed, string? searchComment)
    {
        if (string.IsNullOrWhiteSpace(searchComment))
            return false;

        var collapsedComment = CollapseWhitespace(searchComment);
        if (collapsedComment.Length == 0)
            return false;

        var collapsedNode = CollapseWhitespace(trimmed);
        if (string.Equals(collapsedNode, collapsedComment, StringComparison.OrdinalIgnoreCase))
            return true;

        return collapsedComment.Length >= 3
               && collapsedNode.Contains(collapsedComment, StringComparison.OrdinalIgnoreCase);
    }

    private static string CollapseWhitespace(string value)
    {
        var sb = new StringBuilder(value.Length);
        var inWhitespace = false;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0)
                    inWhitespace = true;
            }
            else
            {
                if (inWhitespace)
                {
                    sb.Append(' ');
                    inWhitespace = false;
                }

                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static string StripOuterBrackets(string value)
    {
        if (value.Length >= 3
            && ((value[0] == '«' && value[^1] == '»')
                || (value[0] == '<' && value[^1] == '>')
                || (value[0] == '[' && value[^1] == ']')))
        {
            return value[1..^1].Trim();
        }

        return value;
    }

    private static bool ContainsCjk(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if ((c >= '\u4E00' && c <= '\u9FFF')
                || (c >= '\u3400' && c <= '\u4DBF')
                || (c >= '\uF900' && c <= '\uFAFF'))
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendWithSeNewLines(List<byte> output, string text)
    {
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n')
                continue;

            if (i > start)
                output.AddRange(Encoding.UTF8.GetBytes(text.AsSpan(start, i - start).ToString()));

            output.Add(0x02);
            output.Add(0x10);
            output.Add(0x01);
            output.Add(0x03);
            start = i + 1;
        }

        if (start < text.Length)
            output.AddRange(Encoding.UTF8.GetBytes(text[start..]));
    }
}
