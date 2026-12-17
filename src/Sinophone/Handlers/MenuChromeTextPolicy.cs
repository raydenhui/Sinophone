using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Live character/world strings that <see cref="MenuChromeHandler"/> must never translate inside
/// <c>Character</c> / <c>CharacterStatus</c> windows (local player name, FC name/tag, and worlds).
/// </summary>
internal readonly record struct MenuExclusionContext(
    string? PlayerName = null,
    string? FreeCompanyName = null,
    string? FreeCompanyTag = null,
    string? WorldName = null,
    string? HomeWorldName = null);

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
    public const string ConfigSystemAddon = "ConfigSystem";
    public const string ConfigCharacterAddon = "ConfigCharacter";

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
        ConfigSystemAddon,
        ConfigCharacterAddon,
    ];

    public static bool IsAllowedAddon(string? addonName)
        => addonName is CharacterAddon
            or CharacterStatusAddon
            or CharacterClassAddon
            or CharacterReputeAddon
            or ConfigSystemAddon
            or ConfigCharacterAddon;

    public static bool IsCharacterProfileAddon(string? addonName)
        => addonName is CharacterAddon or CharacterStatusAddon;

    public static bool IsMenusInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.Menus)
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
            || MatchesExcludedIdentity(trimmed, exclusions.HomeWorldName, matchSubstring: false))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Translates one visible text node on an allowlisted UI window while preserving outer SeString
    /// color/formatting envelopes verbatim and enforcing all safety guards.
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
        out bool isMultiLine)
    {
        displayKey = string.Empty;
        translatedUtf8 = [];
        isMultiLine = false;

        if (rawBytes.IsEmpty || !IsAllowedAddon(addonName))
            return false;

        if (!rawBytes.Contains((byte)0x02))
        {
            var plain = Encoding.UTF8.GetString(rawBytes);
            if (!TryTranslatePlainText(
                    addonName,
                    plain,
                    lookup,
                    translateMenus,
                    translateCollectibles,
                    in exclusions,
                    out var chinese,
                    out isMultiLine))
            {
                return false;
            }

            displayKey = chinese;
            translatedUtf8 = DrawNodeSwapper.ToNullTerminatedUtf8(chinese);
            return true;
        }

        if (!NativeSeString.TryValidate(rawBytes, out _))
            return false;

        var leadingMacros = new List<byte>();
        var trailingMacros = new List<byte>();
        var textBuilder = new StringBuilder(rawBytes.Length);
        var sawText = false;
        var hasInteriorMacro = false;

        Span<byte> envScratch = stackalloc byte[256];
        foreach (var payload in new ReadOnlySeStringSpan(rawBytes))
        {
            if (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
            {
                if (trailingMacros.Count > 0)
                {
                    hasInteriorMacro = true;
                    break;
                }

                sawText = true;
                textBuilder.Append(Encoding.UTF8.GetString(payload.Body));
            }
            else if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                if (sawText && payload.MacroCode == MacroCode.NewLine && trailingMacros.Count == 0)
                {
                    textBuilder.Append('\n');
                    continue;
                }

                var len = payload.EnvelopeByteLength;
                var buf = len <= envScratch.Length ? envScratch : new byte[len];
                var written = payload.WriteEnvelopeTo(buf);
                var target = sawText ? trailingMacros : leadingMacros;
                for (var i = 0; i < written; i++)
                    target.Add(buf[i]);
            }
        }

        if (!sawText || hasInteriorMacro)
            return false;

        var combinedPlain = textBuilder.ToString();
        if (!TryTranslatePlainText(
                addonName,
                combinedPlain,
                lookup,
                translateMenus,
                translateCollectibles,
                in exclusions,
                out var translatedText,
                out isMultiLine))
        {
            return false;
        }

        var output = new List<byte>(leadingMacros.Count + Encoding.UTF8.GetByteCount(translatedText) + trailingMacros.Count + 1);
        output.AddRange(leadingMacros);
        AppendWithSeNewLines(output, translatedText);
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
        out bool isMultiLine)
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
            if (CollectibleTextPolicy.TryResolveTitleWithBrackets(raw, lookup.Collectibles, out var bracketedTitle))
            {
                translated = bracketedTitle;
                isMultiLine = bracketedTitle.IndexOf('\n') >= 0;
                return true;
            }

            if (lookup.Collectibles.TryResolveCharacterCollectibleByEnglish(trimmed, out var charCollectible)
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

    public static NodeFitMode FitModeFor(bool isMultiLine)
        => isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.FitColumnEllipsis;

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
