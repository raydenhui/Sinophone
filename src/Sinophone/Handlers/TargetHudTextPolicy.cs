using System.Text;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Diagnostics;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>Snapshot of a live game entity eligible for target HUD name translation.</summary>
internal readonly record struct TargetHudEntity(
    ObjectKind Kind,
    uint BaseId,
    uint NameId,
    string EnglishName,
    BattleNpcSubKind BattleNpcKind = BattleNpcSubKind.None)
{
    public static TargetHudEntity? FromGameObject(IGameObject? gameObject)
    {
        if (!NamePlateNameWriter.IsSupportedGameObject(gameObject))
            return null;

        var englishName = NamePlateNameWriter.ReadCleanSeString(gameObject!.Name);
        if (string.IsNullOrWhiteSpace(englishName))
            return null;

        var bnpc = gameObject as IBattleNpc;
        var nameId = bnpc is not null ? bnpc.NameId : 0u;
        var battleNpcKind = bnpc is not null ? bnpc.BattleNpcKind : BattleNpcSubKind.None;
        return new TargetHudEntity(gameObject.ObjectKind, gameObject.BaseId, nameId, englishName, battleNpcKind);
    }
}

/// <summary>Pre-resolved Chinese HUD candidate paired with its live English display name.</summary>
internal readonly record struct ResolvedHudCandidate(
    string EnglishName,
    string ChineseName,
    bool ShowEnglish);

/// <summary>
/// Pure gating, entity-to-surface routing, bilingual formatting, and dynamic affix-preserving
/// live-text matching rules for compatible-native target HUD addons (<c>_TargetInfo</c>,
/// <c>_TargetInfoMainTarget</c>, <c>_TargetInfoTargetOfTarget</c>, <c>_FocusTargetInfo</c>, and
/// <c>_EnemyList</c>).
/// </summary>
internal static class TargetHudTextPolicy
{
    public const string TargetInfoAddon = "_TargetInfo";
    public const string TargetInfoMainTargetAddon = "_TargetInfoMainTarget";
    public const string TargetInfoTargetOfTargetAddon = "_TargetInfoTargetOfTarget";
    public const string FocusTargetInfoAddon = "_FocusTargetInfo";
    public const string EnemyListAddon = "_EnemyList";

    /// <summary>FFXIV sentinel entity ID representing no object in HUD/enemy-list arrays.</summary>
    public const uint InvalidEntityId = 0xE000_0000u;

    public static bool IsNameplatesInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.Names)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Nameplates) == DisplayMode.InGameText;

    public static bool IsInteractablesInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.Interactables)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Interactables) == DisplayMode.InGameText;

    public static bool IsMinionsAndPetsInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.MinionsAndPets)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.MinionsAndPets) == DisplayMode.InGameText;

    public static bool IsAnyHudTargetInGameText(Configuration configuration)
        => IsNameplatesInGameText(configuration)
           || IsInteractablesInGameText(configuration)
           || IsMinionsAndPetsInGameText(configuration);

    public static bool IsSurfaceInGameText(Configuration configuration, TranslationSurface surface)
        => surface switch
        {
            TranslationSurface.Nameplates => IsNameplatesInGameText(configuration),
            TranslationSurface.Interactables => IsInteractablesInGameText(configuration),
            TranslationSurface.MinionsAndPets => IsMinionsAndPetsInGameText(configuration),
            _ => false,
        };

    /// <summary>
    /// True only for NPC, interactable, and summoned-minion object kinds owned by
    /// <c>Nameplates</c>, <c>Interactables</c>, or <c>MinionsAndPets</c>. Player characters
    /// (<see cref="ObjectKind.Pc"/>) are always skipped.
    /// </summary>
    public static bool IsSupportedKind(ObjectKind kind)
        => kind is ObjectKind.BattleNpc
            or ObjectKind.EventNpc
            or ObjectKind.EventObj
            or ObjectKind.Treasure
            or ObjectKind.Aetheryte
            or ObjectKind.GatheringPoint
            or ObjectKind.Companion;

    public static bool TryGetSurface(ObjectKind kind, out TranslationSurface surface)
        => TryGetSurface(kind, BattleNpcSubKind.None, out surface);

    public static bool TryGetSurface(
        ObjectKind kind,
        BattleNpcSubKind battleNpcKind,
        out TranslationSurface surface)
    {
        if (!IsSupportedKind(kind)
            || (kind == ObjectKind.BattleNpc && NamePlateNameWriter.IsSkippedBattleNpcSubKind(battleNpcKind)))
        {
            surface = default;
            return false;
        }

        surface = kind switch
        {
            ObjectKind.EventObj
                or ObjectKind.Treasure
                or ObjectKind.Aetheryte
                or ObjectKind.GatheringPoint => TranslationSurface.Interactables,
            ObjectKind.Companion => TranslationSurface.MinionsAndPets,
            ObjectKind.BattleNpc when battleNpcKind == BattleNpcSubKind.Pet => TranslationSurface.MinionsAndPets,
            _ => TranslationSurface.Nameplates,
        };
        return true;
    }

    public static bool TryGetSurface(IGameObject? gameObject, out TranslationSurface surface)
    {
        if (!NamePlateNameWriter.IsSupportedGameObject(gameObject))
        {
            surface = default;
            return false;
        }

        surface = NamePlateNameWriter.SurfaceFor(gameObject);
        return true;
    }

    public static bool IsEntityEnabled(Configuration configuration, ObjectKind kind)
        => TryGetSurface(kind, out var surface) && IsSurfaceInGameText(configuration, surface);

    public static bool IsEntityEnabled(Configuration configuration, IGameObject? gameObject)
        => TryGetSurface(gameObject, out var surface) && IsSurfaceInGameText(configuration, surface);

    public static (string? Sheet, uint RowId) IdentifyNameSource(TargetHudEntity entity)
        => entity.Kind switch
        {
            ObjectKind.BattleNpc when !NamePlateNameWriter.IsSkippedBattleNpcSubKind(entity.BattleNpcKind)
                                      && entity.NameId != 0
                => ("BNpcName", entity.NameId),
            ObjectKind.EventNpc when entity.BaseId != 0 => ("ENpcResident", entity.BaseId),
            ObjectKind.Treasure when entity.BaseId != 0 => ("Treasure", entity.BaseId),
            ObjectKind.EventObj or ObjectKind.Aetheryte when entity.BaseId != 0
                => ("EObjName", entity.BaseId),
            ObjectKind.GatheringPoint => ("GatheringPointName", 0u),
            ObjectKind.Companion when entity.BaseId != 0 => ("Companion", entity.BaseId),
            _ => (null, 0u),
        };

    public static bool TryResolveEntity(
        IGameObject? gameObject,
        Configuration configuration,
        TranslationStore? store,
        out ResolvedHudCandidate candidate,
        FailureTrace? trace = null,
        NativeSurfaceLookup? lookup = null)
    {
        candidate = default;
        if (gameObject is null || (store is null && lookup is null) || !TryGetSurface(gameObject, out var surface))
            return false;

        if (!IsSurfaceInGameText(configuration, surface))
            return false;

        var englishName = NamePlateNameWriter.ReadCleanSeString(gameObject.Name);
        if (string.IsNullOrWhiteSpace(englishName))
            return false;

        var (sheet, rowId) = NamePlateNameWriter.IdentifyNameSource(gameObject);
        var chineseName = NamePlateNameWriter.ResolveName(store, lookup, sheet, rowId, englishName, trace);
        if (string.IsNullOrWhiteSpace(chineseName))
            return false;

        var showEnglish = surface != TranslationSurface.MinionsAndPets
                          && configuration.SurfaceSettingsFor(surface).ShowEnglish;
        candidate = new ResolvedHudCandidate(englishName.Trim(), chineseName, showEnglish);
        return true;
    }

    public static bool TryResolveEntity(
        TargetHudEntity entity,
        Configuration configuration,
        TranslationStore? store,
        out ResolvedHudCandidate candidate,
        FailureTrace? trace = null,
        NativeSurfaceLookup? lookup = null)
    {
        candidate = default;
        if ((store is null && lookup is null)
            || string.IsNullOrWhiteSpace(entity.EnglishName)
            || !TryGetSurface(entity.Kind, entity.BattleNpcKind, out var surface)
            || !IsSurfaceInGameText(configuration, surface))
        {
            return false;
        }

        var (sheet, rowId) = IdentifyNameSource(entity);
        var chineseName = NamePlateNameWriter.ResolveName(store, lookup, sheet, rowId, entity.EnglishName, trace);
        if (string.IsNullOrWhiteSpace(chineseName))
            return false;

        var showEnglish = surface != TranslationSurface.MinionsAndPets
                          && configuration.SurfaceSettingsFor(surface).ShowEnglish;
        candidate = new ResolvedHudCandidate(entity.EnglishName.Trim(), chineseName, showEnglish);
        return true;
    }

    /// <summary>
    /// Formats a HUD target name using the same bilingual pattern as
    /// <see cref="NamePlateNameWriter.FormatNamePlateText"/>, omitting redundant brackets when
    /// Chinese and English text are identical.
    /// </summary>
    public static string FormatHudName(string chineseName, string? englishName, bool showEnglish)
    {
        if (!showEnglish || string.IsNullOrWhiteSpace(englishName))
            return chineseName;

        var trimmedEnglish = englishName.Trim();
        if (string.Equals(chineseName, trimmedEnglish, StringComparison.Ordinal))
            return chineseName;

        return NamePlateNameWriter.FormatNamePlateText(chineseName, trimmedEnglish, showEnglish: true);
    }

    /// <summary>
    /// Matches a single-line HUD <c>AtkTextNode</c> string against the live entity's English name
    /// while validating that any surrounding characters are solely allowed HUD affixes (leading
    /// PUA icon glyphs or level badges such as <c>Lv. 90 </c>/<c>Lv90 </c>/<c>[90] </c>, and an
    /// optional trailing duplicate-enemy letter suffix <c>" A"</c>..<c>" Z"</c>).
    /// </summary>
    public static bool TryMatchHudNodeText(
        string nodeText,
        string expectedEnglishName,
        out string prefix,
        out string matchedName,
        out string suffix)
    {
        prefix = string.Empty;
        matchedName = string.Empty;
        suffix = string.Empty;

        if (string.IsNullOrWhiteSpace(nodeText)
            || string.IsNullOrWhiteSpace(expectedEnglishName)
            || nodeText.IndexOfAny(['\r', '\n']) >= 0)
        {
            return false;
        }

        var target = expectedEnglishName.Trim();
        if (target.Length == 0 || target.Length > nodeText.Length)
            return false;

        var searchStart = 0;
        while (searchStart <= nodeText.Length - target.Length)
        {
            var index = nodeText.IndexOf(target, searchStart, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                return false;

            var prefixSpan = nodeText.AsSpan(0, index);
            var suffixSpan = nodeText.AsSpan(index + target.Length);
            if (IsAllowedHudPrefix(prefixSpan) && IsAllowedHudSuffix(suffixSpan))
            {
                prefix = prefixSpan.ToString();
                matchedName = nodeText.Substring(index, target.Length);
                suffix = suffixSpan.ToString();
                return true;
            }

            searchStart = index + 1;
        }

        return false;
    }

    /// <summary>
    /// Translates a HUD text node against the active entity candidates, preferring exact matches
    /// (no duplicate-enemy letter suffix) before affix matches and preserving all leading/trailing
    /// HUD affixes verbatim.
    /// </summary>
    public static bool TryTranslateHudNodeText(
        string nodeText,
        ReadOnlySpan<ResolvedHudCandidate> candidates,
        out string translated)
    {
        translated = string.Empty;
        if (!TryMatchBestCandidate(nodeText, candidates, out var prefix, out var formatted, out var suffix))
            return false;

        translated = string.Concat(prefix, formatted, suffix);
        return true;
    }

    /// <summary>
    /// Fast zero-allocation pre-check + match test used by periodic late-node polling so ticking
    /// numeric HUD nodes (HP%, cast timers, buff countdowns) never allocate or trigger rescans.
    /// </summary>
    public static bool MatchesAnyCandidate(
        ReadOnlySpan<byte> rawBytes,
        ReadOnlySpan<ResolvedHudCandidate> candidates)
    {
        if (rawBytes.IsEmpty || candidates.IsEmpty || !HasPotentialNameBytes(rawBytes))
            return false;

        return TryTranslateSeString(rawBytes, candidates, fitHeadWithSuffix: null, out _, out _);
    }

    private static bool HasPotentialNameBytes(ReadOnlySpan<byte> rawBytes)
    {
        for (var i = 0; i < rawBytes.Length; i++)
        {
            var b = rawBytes[i];
            if ((b >= (byte)'A' && b <= (byte)'Z')
                || (b >= (byte)'a' && b <= (byte)'z')
                || b >= 0x80)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Translates raw SeString bytes from a target, focus-target, or enemy-list HUD text node
    /// while decoding binary <see cref="MacroCode.Hyphen"/> and
    /// <see cref="MacroCode.NonBreakingSpace"/> payloads, preserving outer SeString color/icon
    /// macro envelopes, and reserving column width for trailing duplicate-enemy letters
    /// (<c>" A"</c>..<c>" Z"</c>).
    /// </summary>
    public static bool TryTranslateSeString(
        ReadOnlySpan<byte> rawBytes,
        ReadOnlySpan<ResolvedHudCandidate> candidates,
        Func<string, string, bool, string>? fitHeadWithSuffix,
        out string displayKey,
        out byte[] translatedUtf8)
    {
        displayKey = string.Empty;
        translatedUtf8 = [];
        if (rawBytes.IsEmpty || candidates.IsEmpty)
            return false;

        if (!SeStringNodeText.HasSeStringMacros(rawBytes) || !NativeSeString.TryValidate(rawBytes, out _))
        {
            var plainText = SeStringNodeText.DecodeSeStringPlainText(rawBytes);
            if (!TryMatchBestCandidate(plainText, candidates, out var prefix, out var formatted, out var suffix))
                return false;

            var head = prefix.Length == 0 ? formatted : string.Concat(prefix, formatted);
            var hasPua = ContainsPrivateUseGlyph(prefix) || ContainsPrivateUseGlyph(suffix);
            var finalText = fitHeadWithSuffix is not null
                ? fitHeadWithSuffix(head, suffix, hasPua)
                : suffix.Length == 0
                    ? head
                    : string.Concat(head, suffix);
            if (string.IsNullOrEmpty(finalText))
                return false;

            var output = DrawNodeSwapper.ToNullTerminatedUtf8(finalText);
            if (output.AsSpan(0, output.Length - 1).SequenceEqual(rawBytes))
                return false;

            displayKey = finalText;
            translatedUtf8 = output;
            return true;
        }

        var seString = new ReadOnlySeStringSpan(rawBytes);
        var plainBuilder = new StringBuilder(rawBytes.Length);
        var hasDecorIcon = false;
        var hasInteriorIcon = false;
        var seenIconAfterText = false;
        var firstTextIndex = -1;
        var lastTextIndex = -1;
        var payloadCount = 0;

        foreach (var payload in seString)
        {
            var currentIndex = payloadCount++;
            if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                switch (payload.MacroCode)
                {
                    case MacroCode.NewLine:
                        return false;
                    case MacroCode.Hyphen:
                        plainBuilder.Append('-');
                        break;
                    case MacroCode.NonBreakingSpace:
                        plainBuilder.Append(' ');
                        break;
                    case MacroCode.SoftHyphen:
                        break;
                    case MacroCode.Icon:
                    case MacroCode.Icon2:
                        hasDecorIcon = true;
                        if (firstTextIndex >= 0)
                            seenIconAfterText = true;
                        break;
                }

                continue;
            }

            if (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
            {
                var segment = Encoding.UTF8.GetString(payload.Body);
                if (segment.IndexOfAny(['\r', '\n']) >= 0)
                    return false;

                if (segment.Contains('\u00A0'))
                    segment = segment.Replace('\u00A0', ' ');

                // Ignore trailing whitespace-only text payloads after an icon so they neither mark
                // an interior icon nor cause BuildWholeSeStringOutput to swallow the icon payload.
                if (seenIconAfterText && string.IsNullOrWhiteSpace(segment))
                    continue;

                if (firstTextIndex < 0)
                    firstTextIndex = currentIndex;
                else if (seenIconAfterText)
                    hasInteriorIcon = true;

                lastTextIndex = currentIndex;
                plainBuilder.Append(segment);
            }
        }

        if (firstTextIndex < 0)
            return false;

        if (!hasInteriorIcon)
        {
            var decodedText = plainBuilder.ToString();
            if (TryMatchBestCandidate(decodedText, candidates, out var sePrefix, out var seFormatted, out var seSuffix))
            {
                var seHead = sePrefix.Length == 0 ? seFormatted : string.Concat(sePrefix, seFormatted);
                var seHasDecor = hasDecorIcon || ContainsPrivateUseGlyph(sePrefix) || ContainsPrivateUseGlyph(seSuffix);
                var seFinalText = fitHeadWithSuffix is not null
                    ? fitHeadWithSuffix(seHead, seSuffix, seHasDecor)
                    : seSuffix.Length == 0
                        ? seHead
                        : string.Concat(seHead, seSuffix);
                if (!string.IsNullOrEmpty(seFinalText))
                {
                    var seOutput = BuildWholeSeStringOutput(seString, firstTextIndex, lastTextIndex, seFinalText);
                    if (!seOutput.AsSpan(0, seOutput.Length - 1).SequenceEqual(rawBytes))
                    {
                        displayKey = seFinalText;
                        translatedUtf8 = seOutput;
                        return true;
                    }
                }
            }

            return false;
        }

        // Fall through to per-payload Text replacement when an inline Icon/Icon2 separates text
        // payloads (for example "[Text 'Lv. 90 '] [Icon] [Text 'Spriggan A']"), preserving every
        // icon and formatting envelope verbatim.
        string?[]? replacements = null;
        var anyTranslated = false;
        var firstTranslatedKey = string.Empty;
        var index = 0;

        foreach (var payload in seString)
        {
            var currentIndex = index++;
            if (payload.Type != ReadOnlySePayloadType.Text || payload.Body.IsEmpty)
                continue;

            var text = Encoding.UTF8.GetString(payload.Body);
            if (text.Contains('\u00A0'))
                text = text.Replace('\u00A0', ' ');

            if (!TryMatchBestCandidate(text, candidates, out var pPrefix, out var pFormatted, out var pSuffix))
                continue;

            var pHead = pPrefix.Length == 0 ? pFormatted : string.Concat(pPrefix, pFormatted);
            var pHasDecor = hasDecorIcon || ContainsPrivateUseGlyph(pPrefix) || ContainsPrivateUseGlyph(pSuffix);
            var pFinalText = fitHeadWithSuffix is not null
                ? fitHeadWithSuffix(pHead, pSuffix, pHasDecor)
                : pSuffix.Length == 0
                    ? pHead
                    : string.Concat(pHead, pSuffix);
            if (string.IsNullOrEmpty(pFinalText) || string.Equals(pFinalText, text, StringComparison.Ordinal))
                continue;

            replacements ??= new string?[payloadCount];
            replacements[currentIndex] = pFinalText;
            anyTranslated = true;
            if (firstTranslatedKey.Length == 0)
                firstTranslatedKey = pFinalText;
        }

        if (!anyTranslated || replacements is null)
            return false;

        var perPayloadByteCount = 0;
        index = 0;
        foreach (var payload in seString)
        {
            perPayloadByteCount += replacements[index] is { } rep
                ? Encoding.UTF8.GetByteCount(rep)
                : payload.EnvelopeByteLength;
            index++;
        }

        var perPayloadOutput = new byte[perPayloadByteCount + 1];
        var cursor = 0;
        index = 0;
        foreach (var payload in seString)
        {
            if (replacements[index] is { } rep)
                cursor += Encoding.UTF8.GetBytes(rep, perPayloadOutput.AsSpan(cursor));
            else
                cursor += payload.WriteEnvelopeTo(perPayloadOutput.AsSpan(cursor));

            index++;
        }

        if (perPayloadOutput.AsSpan(0, cursor).SequenceEqual(rawBytes))
            return false;

        displayKey = firstTranslatedKey;
        translatedUtf8 = perPayloadOutput;
        return true;
    }

    private static bool TryMatchBestCandidate(
        string nodeText,
        ReadOnlySpan<ResolvedHudCandidate> candidates,
        out string bestPrefix,
        out string bestFormatted,
        out string bestSuffix)
    {
        bestPrefix = string.Empty;
        bestFormatted = string.Empty;
        bestSuffix = string.Empty;
        if (candidates.IsEmpty || string.IsNullOrWhiteSpace(nodeText))
            return false;

        var hasFallback = false;
        var fallbackPrefix = string.Empty;
        var fallbackFormatted = string.Empty;
        var fallbackSuffix = string.Empty;

        for (var i = 0; i < candidates.Length; i++)
        {
            ref readonly var candidate = ref candidates[i];
            if (!TryMatchHudNodeText(
                    nodeText,
                    candidate.EnglishName,
                    out var prefix,
                    out var matchedName,
                    out var suffix))
            {
                continue;
            }

            var formatted = FormatHudName(candidate.ChineseName, matchedName, candidate.ShowEnglish);
            var built = string.Concat(prefix, formatted, suffix);
            if (string.Equals(built, nodeText, StringComparison.Ordinal))
                continue;

            // Exact match (no trailing enemy-letter suffix) wins immediately.
            if (suffix.Trim().Length == 0)
            {
                bestPrefix = prefix;
                bestFormatted = formatted;
                bestSuffix = suffix;
                return true;
            }

            if (!hasFallback)
            {
                hasFallback = true;
                fallbackPrefix = prefix;
                fallbackFormatted = formatted;
                fallbackSuffix = suffix;
            }
        }

        if (!hasFallback)
            return false;

        bestPrefix = fallbackPrefix;
        bestFormatted = fallbackFormatted;
        bestSuffix = fallbackSuffix;
        return true;
    }

    private static byte[] BuildWholeSeStringOutput(
        ReadOnlySeStringSpan seString,
        int firstTextIndex,
        int lastTextIndex,
        string translated)
    {
        var skippedItalicCount = 0;
        var index = 0;
        var outputByteCount = Encoding.UTF8.GetByteCount(translated);
        foreach (var payload in seString)
        {
            if (index >= firstTextIndex && index <= lastTextIndex)
            {
                if (payload.Type == ReadOnlySePayloadType.Macro && payload.MacroCode == MacroCode.Italic)
                    skippedItalicCount++;
            }
            else if (index > lastTextIndex
                     && skippedItalicCount > 0
                     && payload.Type == ReadOnlySePayloadType.Macro
                     && payload.MacroCode == MacroCode.Italic)
            {
                skippedItalicCount--;
            }
            else
            {
                outputByteCount += payload.EnvelopeByteLength;
            }

            index++;
        }

        var output = new byte[outputByteCount + 1];
        var cursor = 0;
        var remainingSkippedItalics = 0;
        index = 0;
        foreach (var payload in seString)
        {
            if (index == firstTextIndex)
                cursor += Encoding.UTF8.GetBytes(translated, output.AsSpan(cursor));

            if (index >= firstTextIndex && index <= lastTextIndex)
            {
                if (payload.Type == ReadOnlySePayloadType.Macro && payload.MacroCode == MacroCode.Italic)
                    remainingSkippedItalics++;
            }
            else if (index > lastTextIndex
                     && remainingSkippedItalics > 0
                     && payload.Type == ReadOnlySePayloadType.Macro
                     && payload.MacroCode == MacroCode.Italic)
            {
                remainingSkippedItalics--;
            }
            else
            {
                cursor += payload.WriteEnvelopeTo(output.AsSpan(cursor));
            }

            index++;
        }

        return output;
    }

    private static bool ContainsPrivateUseGlyph(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (IsPrivateUseGlyph(text[i]))
                return true;
        }

        return false;
    }

    private static bool IsAllowedHudPrefix(ReadOnlySpan<char> prefix)
    {
        var i = SkipWhitespaceAndIcons(prefix, 0);
        if (i == prefix.Length)
            return true;

        var afterBadge = TrySkipLevelBadge(prefix, i);
        if (afterBadge <= i)
            return false;

        // Require at least one separator (whitespace or PUA glyph) between the level badge and name.
        var afterSep = SkipWhitespaceAndIcons(prefix, afterBadge);
        return afterSep > afterBadge && afterSep == prefix.Length;
    }

    private static bool IsAllowedHudSuffix(ReadOnlySpan<char> suffix)
    {
        if (suffix.IsEmpty)
            return true;

        var trimmedEnd = suffix.TrimEnd();
        if (trimmedEnd.IsEmpty)
            return true;

        // Duplicate-enemy letter markers are separated by whitespace and consist of a single
        // uppercase ASCII letter ('A'..'Z'), e.g. "Spriggan A" or "Spriggan Z".
        if (!char.IsWhiteSpace(trimmedEnd[0]))
            return false;

        var i = 0;
        while (i < trimmedEnd.Length && char.IsWhiteSpace(trimmedEnd[i]))
            i++;

        return i == trimmedEnd.Length - 1 && trimmedEnd[i] is >= 'A' and <= 'Z';
    }

    private static int SkipWhitespaceAndIcons(ReadOnlySpan<char> text, int index)
    {
        while (index < text.Length && (char.IsWhiteSpace(text[index]) || IsPrivateUseGlyph(text[index])))
            index++;

        return index;
    }

    private static int TrySkipLevelBadge(ReadOnlySpan<char> text, int start)
    {
        if (start >= text.Length)
            return start;

        // Bracketed level badge: "[90]"
        if (text[start] == '[')
        {
            var i = start + 1;
            var digits = 0;
            while (i < text.Length && text[i] is >= '0' and <= '9')
            {
                i++;
                digits++;
            }

            if (digits is >= 1 and <= 3 && i < text.Length && text[i] == ']')
                return i + 1;

            return start;
        }

        // Standard level badge: "Lv90", "Lv.90", "Lv. 90", "Lv 90", "LV90"
        if (start + 2 >= text.Length
            || text[start] is not ('L' or 'l')
            || text[start + 1] is not ('V' or 'v'))
        {
            return start;
        }

        var pos = start + 2;
        if (pos < text.Length && text[pos] == '.')
            pos++;

        while (pos < text.Length && char.IsWhiteSpace(text[pos]))
            pos++;

        var levelDigits = 0;
        while (pos < text.Length && text[pos] is >= '0' and <= '9')
        {
            pos++;
            levelDigits++;
        }

        return levelDigits is >= 1 and <= 3 ? pos : start;
    }

    private static bool IsPrivateUseGlyph(char c)
        => c is >= '\uE000' and <= '\uF8FF';
}
