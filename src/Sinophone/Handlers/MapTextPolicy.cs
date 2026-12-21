using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Pure gating, <c>PostDraw</c> policy, coordinate/rank/level/icon affix preservation, and
/// non-colliding map-tooltip translation rules for compatible-native (<c>InGameText</c>)
/// <c>Map</c> rendering.
/// </summary>
internal static class MapTextPolicy
{
    public const string AreaMapAddon = "AreaMap";
    public const string NaviMapAddon = "_NaviMap";
    public const string LocationTitleAddon = "_LocationTitle";
    public const string LocationTitleShortAddon = "_LocationTitleShort";
    public const string DtrAddon = "_DTR";
    public const string TeleportAddon = "Teleport";
    public const string TelepotTownAddon = "TelepotTown";
    public const string TooltipAddon = "Tooltip";

    private static readonly byte[] NewLineMacroBytes = [0x02, (byte)MacroCode.NewLine, 0x01, 0x03];

    public static bool IsMapInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.Map)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Map) == DisplayMode.InGameText;

    /// <summary>
    /// True for teleport addons that other Dalamud plugins (such as Lifestream and
    /// GatherBuddyReborn) inspect between frames and therefore require mandatory <c>PostDraw</c>
    /// English restoration.
    /// </summary>
    public static bool RequiresPostDrawRestore(string addonName)
        => string.Equals(addonName, TelepotTownAddon, StringComparison.Ordinal)
           || string.Equals(addonName, TeleportAddon, StringComparison.Ordinal);

    /// <summary>
    /// True for addons where weather and gathering-point hover labels can appear.
    /// </summary>
    public static bool SupportsTooltipCategories(string addonName)
        => string.Equals(addonName, TooltipAddon, StringComparison.Ordinal)
           || string.Equals(addonName, AreaMapAddon, StringComparison.Ordinal);

    /// <summary>
    /// Determines whether <c>Tooltip</c> should be scanned by <see cref="PlaceNameHandler"/>.
    /// When <c>AreaMap</c>, <c>Teleport</c>, and <c>TelepotTown</c> are all closed, falls back
    /// to strictly weather-only mode while <c>_NaviMap</c> is visible so minimap weather icon
    /// hovers translate without touching unrelated UI tooltips.
    /// </summary>
    public static bool ShouldTranslateTooltip(
        bool anyMapAddonVisible,
        bool naviMapVisible,
        out bool weatherOnly)
    {
        if (anyMapAddonVisible)
        {
            weatherOnly = false;
            return true;
        }

        if (naviMapVisible)
        {
            weatherOnly = true;
            return true;
        }

        weatherOnly = false;
        return false;
    }

    /// <summary>
    /// Formats a map, aetheryte, weather, or gathering-point name with an optional bilingual
    /// English suffix.
    /// </summary>
    public static string FormatMapName(string chineseName, string? englishName, bool showEnglish)
        => NativeSurfaceLookup.FormatBilingual(chineseName, englishName, showEnglish);

    /// <summary>
    /// Returns true when the text is purely a coordinate string (for example
    /// <c>X: 11.4  Y: 12.8</c> or <c>( 12.3 , 14.5 )</c>) with no translatable place name.
    /// </summary>
    public static bool IsCoordinateOnly(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        return TryMatchParenthesizedCoords(trimmed, 0, trimmed.Length)
               || TryMatchBareXYCoords(trimmed, 0, trimmed.Length)
               || TryMatchBareNumericPair(trimmed);
    }

    /// <summary>
    /// Splits leading icon/level/rank prefixes and trailing icon/coordinate/level/rank suffixes
    /// away from a translatable map or marker label so runtime annotations stay verbatim.
    /// </summary>
    public static (string Prefix, string Core, string Suffix, bool HasPua) SplitAffixes(string input)
    {
        if (string.IsNullOrEmpty(input))
            return (string.Empty, string.Empty, string.Empty, false);

        var start = 0;
        var end = input.Length;
        var hasPua = false;

        // Strip leading PUA glyphs, whitespace, and optional level/rank badges.
        while (start < end)
        {
            var before = start;
            while (start < end && IsEdgeDecorOrSpace(input[start], ref hasPua))
                start++;

            if (start < end)
            {
                var badgeLen = MatchLeadingLevelOrRankBadge(input, start, end);
                if (badgeLen > 0 && start + badgeLen < end)
                    start += badgeLen;
            }

            if (start == before)
                break;
        }

        // Strip trailing PUA glyphs, whitespace, coordinate suffixes, and trailing level/rank tags.
        while (end > start)
        {
            var before = end;
            while (end > start && IsEdgeDecorOrSpace(input[end - 1], ref hasPua))
                end--;

            if (end > start)
            {
                var coordStart = FindTrailingCoordinateStart(input, start, end);
                if (coordStart >= start && coordStart < end)
                {
                    end = coordStart;
                    continue;
                }

                var badgeStart = FindTrailingLevelOrRankStart(input, start, end);
                if (badgeStart > start && badgeStart < end)
                {
                    end = badgeStart;
                    continue;
                }
            }

            if (end == before)
                break;
        }

        if (end <= start)
            return (input, string.Empty, string.Empty, hasPua);

        return (input[..start], input[start..end], input[end..], hasPua);
    }

    /// <summary>
    /// Returns true when <paramref name="plainTooltipText"/> looks like a buff/debuff status
    /// tooltip owned by <c>ActionStatusHandler</c>, so <c>PlaceNameHandler</c> never collides with
    /// status tooltips even while <c>AreaMap</c> or <c>TelepotTown</c> is open.
    /// </summary>
    public static bool IsStatusTooltipText(NativeSurfaceLookup lookup, string plainTooltipText)
    {
        if (string.IsNullOrWhiteSpace(plainTooltipText))
            return false;

        if (!lookup.TryResolveStatusTooltip(
                plainTooltipText,
                translateName: true,
                translateDescription: true,
                showEnglish: false,
                out _))
        {
            return false;
        }

        // A status tooltip is always "StatusName\nDescription...". If line 2+ is purely a
        // coordinate or known map/place label, treat it as a map tooltip instead of a status.
        var nl = plainTooltipText.IndexOfAny(['\r', '\n']);
        if (nl < 0)
            return false;

        var secondLine = plainTooltipText[(nl + 1)..].Trim();
        var secondNl = secondLine.IndexOfAny(['\r', '\n']);
        if (secondNl >= 0)
            secondLine = secondLine[..secondNl].Trim();

        if (secondLine.Length == 0)
            return false;

        if (IsCoordinateOnly(secondLine))
            return false;

        if (lookup.Maps.TryResolveLabelByEnglish(secondLine, includeTooltipCategories: true, out _, out _))
            return false;

        var (_, core, _, _) = SplitAffixes(secondLine);
        if (core.Length > 0
            && lookup.Maps.TryResolveLabelByEnglish(core, includeTooltipCategories: true, out _, out _))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Translates one plain map or tooltip line while preserving coordinates, level/rank badges,
    /// and PUA icon glyphs. Tries exact trimmed match first so place names containing parentheses
    /// match verbatim before any suffix stripping.
    /// </summary>
    public static bool TryTranslateLine(
        string line,
        MapLookup mapLookup,
        IReadOnlyDictionary<string, string>? priorityOverrides,
        bool includeTooltipCategories,
        bool showEnglish,
        out string translated,
        out bool hasPua)
    {
        translated = string.Empty;
        hasPua = false;
        if (string.IsNullOrWhiteSpace(line))
            return false;

        var leadWs = 0;
        while (leadWs < line.Length && char.IsWhiteSpace(line[leadWs]))
            leadWs++;

        var trailWs = line.Length;
        while (trailWs > leadWs && char.IsWhiteSpace(line[trailWs - 1]))
            trailWs--;

        var fullCore = line[leadWs..trailWs];
        if (fullCore.Length < 2 || IsCoordinateOnly(fullCore))
            return false;

        if (TryResolveCore(fullCore, mapLookup, priorityOverrides, includeTooltipCategories, showEnglish, out var direct))
        {
            translated = leadWs == 0 && trailWs == line.Length
                ? direct
                : string.Concat(line.AsSpan(0, leadWs), direct, line.AsSpan(trailWs));
            return !string.Equals(translated, line, StringComparison.Ordinal);
        }

        var (prefix, core, suffix, foundPua) = SplitAffixes(line);
        hasPua = foundPua;
        if (core.Length < 2
            || string.Equals(core, fullCore, StringComparison.Ordinal)
            || IsCoordinateOnly(core))
        {
            return false;
        }

        if (!TryResolveCore(core, mapLookup, priorityOverrides, includeTooltipCategories, showEnglish, out var mapped))
            return false;

        translated = string.Concat(prefix, mapped, suffix);
        return !string.Equals(translated, line, StringComparison.Ordinal);
    }

    /// <summary>
    /// Translates raw SeString bytes from any map, teleport, or map-marker tooltip node while
    /// preserving all SeString macros (inline icons, colors, line breaks), PUA glyphs, coordinates,
    /// and rank/level badges.
    /// </summary>
    public static bool TryTranslateSeString(
        ReadOnlySpan<byte> rawBytes,
        NativeSurfaceLookup lookup,
        IReadOnlyDictionary<string, string>? priorityOverrides,
        bool includeTooltipCategories,
        bool excludeStatusTooltips,
        bool showEnglish,
        Func<string, bool, string>? fitPlainText,
        out string displayKey,
        out byte[] translatedUtf8,
        out bool isMultiLine)
    {
        displayKey = string.Empty;
        translatedUtf8 = [];
        isMultiLine = false;

        if (rawBytes.IsEmpty)
            return false;

        var seString = new ReadOnlySeStringSpan(rawBytes);

        // Extract plain text once for status-tooltip exclusion, whole-SeString lookup, and multiline detection.
        var plainBuilder = new StringBuilder(rawBytes.Length);
        var hasDecorIcon = false;
        var hasNewLineMacro = false;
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
                        plainBuilder.Append('\n');
                        hasNewLineMacro = true;
                        isMultiLine = true;
                        break;
                    case MacroCode.Hyphen:
                        plainBuilder.Append('-');
                        break;
                    case MacroCode.NonBreakingSpace:
                        plainBuilder.Append(' ');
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
                if (firstTextIndex < 0)
                    firstTextIndex = currentIndex;
                else if (seenIconAfterText)
                    hasInteriorIcon = true;

                lastTextIndex = currentIndex;
                var segment = Encoding.UTF8.GetString(payload.Body);
                if (segment.Contains('\u00A0'))
                    segment = segment.Replace('\u00A0', ' ');
                if (segment.IndexOfAny(['\r', '\n']) >= 0)
                    isMultiLine = true;
                plainBuilder.Append(segment);
            }
        }

        var plainText = plainBuilder.ToString();
        if (string.IsNullOrWhiteSpace(plainText))
            return false;

        if (excludeStatusTooltips && IsStatusTooltipText(lookup, plainText))
            return false;

        // Try matching the full reconstructed SeString plain text first so multi-line,
        // hyphenated, and mid-phrase italicized PlaceNames (for example
        // "Carline Canopy<br>(Adventurers' Guild)", "Atelier Fen<-->Yll", and
        // "The <italic(1)>Astalicia<italic(0)>") translate as one label while preserving
        // any outer color/icon envelope macros.
        if (firstTextIndex >= 0
            && !hasInteriorIcon
            && (payloadCount > 1 || isMultiLine)
            && TryTranslateLine(
                plainText,
                lookup.Maps,
                priorityOverrides,
                includeTooltipCategories,
                showEnglish,
                out var wholeTranslated,
                out var wholePua))
        {
            if (wholeTranslated.IndexOfAny(['\r', '\n']) >= 0)
                isMultiLine = true;

            var wholeDecorPresent = hasDecorIcon || wholePua;
            if (!isMultiLine && fitPlainText is not null)
                wholeTranslated = fitPlainText(wholeTranslated, wholeDecorPresent);

            if (!string.IsNullOrEmpty(wholeTranslated))
            {
                var encodeNewLines = hasNewLineMacro || wholeTranslated.IndexOfAny(['\r', '\n']) >= 0;
                var wholeBytes = BuildWholeSeStringOutput(seString, firstTextIndex, lastTextIndex, wholeTranslated, encodeNewLines);
                if (!wholeBytes.AsSpan(0, wholeBytes.Length - 1).SequenceEqual(rawBytes))
                {
                    displayKey = wholeTranslated;
                    translatedUtf8 = wholeBytes;
                    return true;
                }
            }
        }

        string?[]? replacements = null;
        var anyTranslated = false;
        var anyPua = false;
        var firstTranslatedKey = string.Empty;
        var index = 0;

        foreach (var payload in seString)
        {
            var currentIndex = index++;
            if (payload.Type != ReadOnlySePayloadType.Text || payload.Body.IsEmpty)
                continue;

            var text = Encoding.UTF8.GetString(payload.Body);
            if (TryTranslateTextPayload(
                    text,
                    lookup.Maps,
                    priorityOverrides,
                    includeTooltipCategories,
                    showEnglish,
                    out var replaced,
                    out var payloadHasPua))
            {
                replacements ??= new string?[payloadCount];
                replacements[currentIndex] = replaced;
                anyTranslated = true;
                if (payloadHasPua)
                    anyPua = true;
                if (firstTranslatedKey.Length == 0)
                    firstTranslatedKey = replaced;
            }
        }

        if (!anyTranslated || replacements is null)
            return false;

        var decorPresent = hasDecorIcon || anyPua;

        // Apply optional column truncation on single-line nodes (e.g. Teleport / TelepotTown /
        // AreaMap dropdown rows) while keeping inline SeString macros intact.
        if (!isMultiLine && fitPlainText is not null)
        {
            for (var i = 0; i < replacements.Length; i++)
            {
                if (replacements[i] is { Length: > 0 } singleLine)
                    replacements[i] = fitPlainText(singleLine, decorPresent);
            }
        }

        var outputByteCount = 0;
        index = 0;
        foreach (var payload in seString)
        {
            outputByteCount += replacements[index] is { } rep
                ? MeasureTranslatedSeStringBytes(rep)
                : payload.EnvelopeByteLength;
            index++;
        }

        var output = new byte[outputByteCount + 1];
        var cursor = 0;
        index = 0;
        foreach (var payload in seString)
        {
            if (replacements[index] is { } rep)
            {
                cursor += WriteTranslatedSeStringBytes(rep, output.AsSpan(cursor));
            }
            else
            {
                cursor += payload.WriteEnvelopeTo(output.AsSpan(cursor));
            }

            index++;
        }

        if (output.AsSpan(0, cursor).SequenceEqual(rawBytes))
            return false;

        displayKey = firstTranslatedKey;
        translatedUtf8 = output;
        return true;
    }

    /// <summary>
    /// Strictly translates <c>_NaviMap</c> weather icon hover tooltips when no full map or
    /// teleport window is open. Requires the first non-empty line to match a <c>Weather</c> name
    /// and rejects any multi-line tooltip whose subsequent lines are neither a matching
    /// <c>Weather</c> description nor pure coordinates, preventing collisions with unrelated UI
    /// or status tooltips.
    /// </summary>
    public static bool TryTranslateWeatherTooltipSeString(
        ReadOnlySpan<byte> rawBytes,
        NativeSurfaceLookup lookup,
        bool showEnglish,
        out string displayKey,
        out byte[] translatedUtf8,
        out bool isMultiLine)
    {
        displayKey = string.Empty;
        translatedUtf8 = [];
        isMultiLine = false;

        if (rawBytes.IsEmpty)
            return false;

        var seString = new ReadOnlySeStringSpan(rawBytes);
        var plainBuilder = new StringBuilder(rawBytes.Length);
        var hasNewLineMacro = false;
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
                        plainBuilder.Append('\n');
                        hasNewLineMacro = true;
                        isMultiLine = true;
                        break;
                    case MacroCode.Hyphen:
                        plainBuilder.Append('-');
                        break;
                    case MacroCode.NonBreakingSpace:
                        plainBuilder.Append(' ');
                        break;
                    case MacroCode.Icon:
                    case MacroCode.Icon2:
                        if (firstTextIndex >= 0)
                            seenIconAfterText = true;
                        break;
                }

                continue;
            }

            if (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
            {
                if (firstTextIndex < 0)
                    firstTextIndex = currentIndex;
                else if (seenIconAfterText)
                    hasInteriorIcon = true;

                lastTextIndex = currentIndex;
                var segment = Encoding.UTF8.GetString(payload.Body);
                if (segment.Contains('\u00A0'))
                    segment = segment.Replace('\u00A0', ' ');
                if (segment.IndexOfAny(['\r', '\n']) >= 0)
                    isMultiLine = true;
                plainBuilder.Append(segment);
            }
        }

        if (firstTextIndex < 0 || hasInteriorIcon)
            return false;

        var plainText = plainBuilder.ToString();
        if (string.IsNullOrWhiteSpace(plainText) || IsStatusTooltipText(lookup, plainText))
            return false;

        var segments = SplitLineSegments(plainText);
        var firstNonEmptyIdx = -1;
        for (var i = 0; i < segments.Count; i++)
        {
            if (!IsWhitespaceOnly(plainText, segments[i].Start, segments[i].End))
            {
                firstNonEmptyIdx = i;
                break;
            }
        }

        if (firstNonEmptyIdx < 0)
            return false;

        var firstSeg = segments[firstNonEmptyIdx];
        var firstLine = plainText[firstSeg.Start..firstSeg.End];
        if (!TryTranslateWeatherNameLine(firstLine, lookup.Maps, showEnglish, out var translatedFirstLine))
            return false;

        var sb = new StringBuilder(plainText.Length + 16);
        for (var i = 0; i < firstNonEmptyIdx; i++)
        {
            sb.Append(plainText, segments[i].Start, segments[i].End - segments[i].Start);
            AppendSegmentBreak(sb, plainText, segments[i]);
        }

        sb.Append(translatedFirstLine);

        var nextNonEmptyIdx = -1;
        for (var i = firstNonEmptyIdx + 1; i < segments.Count; i++)
        {
            if (!IsWhitespaceOnly(plainText, segments[i].Start, segments[i].End))
            {
                nextNonEmptyIdx = i;
                break;
            }
        }

        if (nextNonEmptyIdx >= 0)
        {
            var lastNonEmptyIdx = segments.Count - 1;
            while (lastNonEmptyIdx > nextNonEmptyIdx
                   && IsWhitespaceOnly(plainText, segments[lastNonEmptyIdx].Start, segments[lastNonEmptyIdx].End))
            {
                lastNonEmptyIdx--;
            }

            var restText = plainText[segments[nextNonEmptyIdx].Start..segments[lastNonEmptyIdx].End];
            if (lookup.Maps.TryResolveWeatherDescriptionByEnglish(restText, out var cnDesc))
            {
                sb.Append('\n');
                sb.Append(cnDesc);
                isMultiLine = true;
            }
            else if (AreAllNonEmptyLinesCoordinates(plainText, segments, nextNonEmptyIdx, lastNonEmptyIdx))
            {
                AppendSegmentBreak(sb, plainText, firstSeg);
                for (var i = firstNonEmptyIdx + 1; i < segments.Count; i++)
                {
                    sb.Append(plainText, segments[i].Start, segments[i].End - segments[i].Start);
                    AppendSegmentBreak(sb, plainText, segments[i]);
                }

                isMultiLine = true;
            }
            else
            {
                // Non-weather body text: reject so an unrelated tooltip whose title happens to
                // match a weather name is never altered when map windows are closed.
                return false;
            }
        }

        var translated = sb.ToString();
        if (string.Equals(translated, plainText, StringComparison.Ordinal))
            return false;

        var encodeNewLines = hasNewLineMacro || isMultiLine || translated.IndexOfAny(['\r', '\n']) >= 0;
        var output = BuildWholeSeStringOutput(seString, firstTextIndex, lastTextIndex, translated, encodeNewLines);
        if (output.AsSpan(0, output.Length - 1).SequenceEqual(rawBytes))
            return false;

        displayKey = translated;
        translatedUtf8 = output;
        return true;
    }

    private static bool TryTranslateWeatherNameLine(
        string line,
        MapLookup mapLookup,
        bool showEnglish,
        out string translated)
    {
        translated = string.Empty;
        if (string.IsNullOrWhiteSpace(line))
            return false;

        var start = 0;
        var end = line.Length;
        var hasPua = false;
        while (start < end && IsEdgeDecorOrSpace(line[start], ref hasPua))
            start++;
        while (end > start && IsEdgeDecorOrSpace(line[end - 1], ref hasPua))
            end--;

        if (end - start < 2)
            return false;

        var core = line[start..end];
        if (!mapLookup.TryResolveWeatherByEnglish(core, out var chineseWeather))
            return false;

        var formatted = FormatMapName(chineseWeather, core, showEnglish);
        translated = start == 0 && end == line.Length
            ? formatted
            : string.Concat(line.AsSpan(0, start), formatted, line.AsSpan(end));
        return !string.Equals(translated, line, StringComparison.Ordinal);
    }

    private static bool AreAllNonEmptyLinesCoordinates(
        string text,
        List<LineSegment> segments,
        int fromIndex,
        int toIndex)
    {
        for (var i = fromIndex; i <= toIndex; i++)
        {
            if (IsWhitespaceOnly(text, segments[i].Start, segments[i].End))
                continue;

            if (!IsCoordinateOnly(text[segments[i].Start..segments[i].End]))
                return false;
        }

        return true;
    }

    private static bool TryTranslateTextPayload(
        string text,
        MapLookup mapLookup,
        IReadOnlyDictionary<string, string>? priorityOverrides,
        bool includeTooltipCategories,
        bool showEnglish,
        out string replaced,
        out bool hasPua)
    {
        hasPua = false;
        if (text.IndexOfAny(['\r', '\n']) < 0)
            return TryTranslateLine(text, mapLookup, priorityOverrides, includeTooltipCategories, showEnglish, out replaced, out hasPua);

        // Try translating the combined multi-line string before splitting line by line.
        if (TryTranslateLine(text, mapLookup, priorityOverrides, includeTooltipCategories, showEnglish, out replaced, out hasPua))
            return true;

        var segments = SplitLineSegments(text);
        var sb = new StringBuilder(text.Length + 16);
        var anyLineChanged = false;
        const int maxWrappedSpan = 8;

        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            var matchedSpanEnd = -1;
            var translatedSpan = string.Empty;
            var spanHasPua = false;

            if (!IsWhitespaceOnly(text, seg.Start, seg.End))
            {
                // Try joining adjacent wrapped lines (for example a WordWrap-broken Weather
                // description after a Weather name line) before falling back to a single line.
                var maxEnd = Math.Min(segments.Count - 1, i + maxWrappedSpan - 1);
                var spanLimit = i;
                while (spanLimit < maxEnd
                       && segments[spanLimit + 1].End > segments[spanLimit + 1].Start
                       && !IsWhitespaceOnly(text, segments[spanLimit + 1].Start, segments[spanLimit + 1].End))
                {
                    spanLimit++;
                }

                for (var endIdx = spanLimit; endIdx > i; endIdx--)
                {
                    // Whole text (0..Count-1) was already tried above.
                    if (i == 0 && endIdx == segments.Count - 1)
                        continue;

                    var spanText = text[seg.Start..segments[endIdx].End];
                    if (TryTranslateLine(spanText, mapLookup, priorityOverrides, includeTooltipCategories, showEnglish, out var candidate, out var candidatePua))
                    {
                        matchedSpanEnd = endIdx;
                        translatedSpan = candidate;
                        spanHasPua = candidatePua;
                        break;
                    }
                }
            }

            if (matchedSpanEnd >= 0)
            {
                sb.Append(translatedSpan);
                anyLineChanged = true;
                if (spanHasPua)
                    hasPua = true;
                AppendSegmentBreak(sb, text, segments[matchedSpanEnd]);
                i = matchedSpanEnd;
                continue;
            }

            var line = text[seg.Start..seg.End];
            if (TryTranslateLine(line, mapLookup, priorityOverrides, includeTooltipCategories, showEnglish, out var translatedLine, out var linePua))
            {
                sb.Append(translatedLine);
                anyLineChanged = true;
                if (linePua)
                    hasPua = true;
            }
            else
            {
                sb.Append(line);
            }

            AppendSegmentBreak(sb, text, seg);
        }

        if (!anyLineChanged)
        {
            replaced = string.Empty;
            return false;
        }

        replaced = sb.ToString();
        return true;
    }

    private readonly record struct LineSegment(int Start, int End, int BreakLength);

    private static List<LineSegment> SplitLineSegments(string text)
    {
        var segments = new List<LineSegment>(4);
        var pos = 0;
        while (pos < text.Length)
        {
            var nlRel = text.AsSpan(pos).IndexOfAny('\r', '\n');
            if (nlRel < 0)
            {
                segments.Add(new LineSegment(pos, text.Length, 0));
                break;
            }

            var lineEnd = pos + nlRel;
            var breakLen = text[lineEnd] == '\r' && lineEnd + 1 < text.Length && text[lineEnd + 1] == '\n'
                ? 2
                : 1;
            segments.Add(new LineSegment(pos, lineEnd, breakLen));
            pos = lineEnd + breakLen;
        }

        return segments;
    }

    private static void AppendSegmentBreak(StringBuilder sb, string text, LineSegment seg)
    {
        if (seg.BreakLength > 0)
            sb.Append(text, seg.End, seg.BreakLength);
    }

    private static bool IsWhitespaceOnly(string text, int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (!char.IsWhiteSpace(text[i]))
                return false;
        }

        return true;
    }

    private static byte[] BuildWholeSeStringOutput(
        ReadOnlySeStringSpan seString,
        int firstTextIndex,
        int lastTextIndex,
        string translated,
        bool encodeNewLinesAsMacro)
    {
        var skippedItalicCount = 0;
        var index = 0;
        var outputByteCount = encodeNewLinesAsMacro
            ? MeasureTranslatedSeStringBytes(translated)
            : Encoding.UTF8.GetByteCount(translated);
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
                // Drop trailing closing <Italic(0)> whose opening <Italic(1)> sat inside the
                // replaced phrase (such as "The <italic(1)>Astalicia<italic(0)>").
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
            {
                cursor += encodeNewLinesAsMacro
                    ? WriteTranslatedSeStringBytes(translated, output.AsSpan(cursor))
                    : Encoding.UTF8.GetBytes(translated, output.AsSpan(cursor));
            }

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

    private static int MeasureTranslatedSeStringBytes(string translated)
    {
        if (translated.IndexOfAny(['\r', '\n']) < 0)
            return Encoding.UTF8.GetByteCount(translated);

        var bytes = 0;
        var pos = 0;
        while (pos < translated.Length)
        {
            var nlRel = translated.AsSpan(pos).IndexOfAny('\r', '\n');
            var segEnd = nlRel < 0 ? translated.Length : pos + nlRel;
            if (segEnd > pos)
                bytes += Encoding.UTF8.GetByteCount(translated.AsSpan(pos, segEnd - pos));

            if (segEnd >= translated.Length)
                break;

            bytes += NewLineMacroBytes.Length;
            pos = translated[segEnd] == '\r' && segEnd + 1 < translated.Length && translated[segEnd + 1] == '\n'
                ? segEnd + 2
                : segEnd + 1;
        }

        return bytes;
    }

    private static int WriteTranslatedSeStringBytes(string translated, Span<byte> destination)
    {
        if (translated.IndexOfAny(['\r', '\n']) < 0)
            return Encoding.UTF8.GetBytes(translated, destination);

        var cursor = 0;
        var pos = 0;
        while (pos < translated.Length)
        {
            var nlRel = translated.AsSpan(pos).IndexOfAny('\r', '\n');
            var segEnd = nlRel < 0 ? translated.Length : pos + nlRel;
            if (segEnd > pos)
                cursor += Encoding.UTF8.GetBytes(translated.AsSpan(pos, segEnd - pos), destination[cursor..]);

            if (segEnd >= translated.Length)
                break;

            NewLineMacroBytes.CopyTo(destination[cursor..]);
            cursor += NewLineMacroBytes.Length;
            pos = translated[segEnd] == '\r' && segEnd + 1 < translated.Length && translated[segEnd + 1] == '\n'
                ? segEnd + 2
                : segEnd + 1;
        }

        return cursor;
    }

    private static bool TryResolveCore(
        string core,
        MapLookup mapLookup,
        IReadOnlyDictionary<string, string>? priorityOverrides,
        bool includeTooltipCategories,
        bool showEnglish,
        out string formatted)
    {
        if (priorityOverrides is not null && priorityOverrides.Count > 0)
        {
            var key = MapLookup.NormalizeKey(core);
            if (key.Length > 0)
            {
                if (priorityOverrides.TryGetValue(key, out var overrideCn) && !string.IsNullOrEmpty(overrideCn))
                {
                    var englishForDisplay = core.IndexOfAny(['\r', '\n']) >= 0 ? key : core;
                    formatted = FormatMapName(overrideCn, englishForDisplay, showEnglish);
                    return true;
                }

                if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(core, key, out var softHyphenKey)
                    && priorityOverrides.TryGetValue(softHyphenKey, out overrideCn)
                    && !string.IsNullOrEmpty(overrideCn))
                {
                    formatted = FormatMapName(overrideCn, softHyphenKey, showEnglish);
                    return true;
                }
            }
        }

        if (mapLookup.TryResolveLabelByEnglish(
                core,
                includeTooltipCategories,
                out var chinese,
                out var supportsBilingual,
                out var matchedEnglishKey))
        {
            var englishForDisplay = showEnglish && core.IndexOfAny(['\r', '\n']) >= 0
                ? matchedEnglishKey
                : core;
            formatted = supportsBilingual ? FormatMapName(chinese, englishForDisplay, showEnglish) : chinese;
            return true;
        }

        formatted = string.Empty;
        return false;
    }

    private static bool IsEdgeDecorOrSpace(char c, ref bool hasPua)
    {
        if (c is >= '\uE000' and <= '\uF8FF')
        {
            hasPua = true;
            return true;
        }

        return char.IsWhiteSpace(c);
    }

    private static int MatchLeadingLevelOrRankBadge(string text, int start, int end)
    {
        var i = start;
        var bracketed = i < end && text[i] == '[';
        if (bracketed)
            i++;

        // Try "Lv. 90" / "Lv90" / "Lv 90"
        if (i + 2 <= end && (text[i] is 'L' or 'l') && (text[i + 1] is 'v' or 'V'))
        {
            var j = i + 2;
            if (j < end && text[j] == '.')
                j++;
            while (j < end && text[j] == ' ')
                j++;
            var digits = 0;
            while (j < end && text[j] is >= '0' and <= '9')
            {
                j++;
                digits++;
            }

            if (digits is >= 1 and <= 3)
                return FinishLeadingBadge(text, start, j, end, bracketed);
        }

        // Try "[90] "
        if (bracketed)
        {
            var j = i;
            var digits = 0;
            while (j < end && text[j] is >= '0' and <= '9')
            {
                j++;
                digits++;
            }

            if (digits is >= 1 and <= 3 && j < end && text[j] == ']')
                return FinishLeadingBadge(text, start, j, end, bracketed: true);
        }

        // Try "Rank S " / "Rank A " / "Rank B " / "[Rank S] "
        if (i + 5 <= end
            && text.AsSpan(i, 4).Equals("Rank", StringComparison.OrdinalIgnoreCase)
            && text[i + 4] == ' ')
        {
            var j = i + 5;
            while (j < end && text[j] == ' ')
                j++;
            if (j < end && text[j] is 'S' or 'A' or 'B' or 's' or 'a' or 'b')
            {
                j++;
                if (j < end && text[j] is 'S' or 's')
                    j++;
                return FinishLeadingBadge(text, start, j, end, bracketed);
            }
        }

        return 0;
    }

    private static int FinishLeadingBadge(string text, int start, int j, int end, bool bracketed)
    {
        if (bracketed)
        {
            if (j >= end || text[j] != ']')
                return 0;
            j++;
            if (j < end && !char.IsWhiteSpace(text[j]))
                return 0;
        }
        else if (j >= end || !char.IsWhiteSpace(text[j]))
        {
            return 0;
        }

        while (j < end && char.IsWhiteSpace(text[j]))
            j++;

        return j < end ? j - start : 0;
    }

    private static int FindTrailingCoordinateStart(string text, int start, int end)
    {
        // Case 1: Parenthesized coordinate suffix "( 12.3 , 14.5 )" / "(X: 12.3, Y: 14.5)"
        if (end > start && text[end - 1] == ')')
        {
            var open = text.LastIndexOf('(', end - 1, end - start);
            if (open >= start && TryMatchParenthesizedCoords(text, open, end))
            {
                var beforeOpen = open;
                while (beforeOpen > start && char.IsWhiteSpace(text[beforeOpen - 1]))
                    beforeOpen--;
                return beforeOpen;
            }
        }

        // Case 2: Bare trailing "X:12.3 Y:14.5" / "X: 12.3, Y: 14.5"
        for (var i = end - 1; i >= start; i--)
        {
            if (text[i] is not ('X' or 'x'))
                continue;

            if (i > start && !char.IsWhiteSpace(text[i - 1]))
                continue;

            if (TryMatchBareXYCoords(text, i, end))
            {
                var beforeX = i;
                while (beforeX > start && char.IsWhiteSpace(text[beforeX - 1]))
                    beforeX--;
                return beforeX;
            }
        }

        return -1;
    }

    private static int FindTrailingLevelOrRankStart(string text, int start, int end)
    {
        if (end <= start + 3)
            return -1;

        var close = text[end - 1];
        if (close is not (')' or ']'))
            return -1;

        var openChar = close == ')' ? '(' : '[';
        var open = text.LastIndexOf(openChar, end - 1, end - start);
        if (open <= start)
            return -1;

        var inner = text.AsSpan(open + 1, end - open - 2).Trim();
        if (IsLevelOrRankTag(inner))
        {
            var beforeOpen = open;
            while (beforeOpen > start && char.IsWhiteSpace(text[beforeOpen - 1]))
                beforeOpen--;
            return beforeOpen;
        }

        return -1;
    }

    private static bool IsLevelOrRankTag(ReadOnlySpan<char> inner)
    {
        if (inner.Length < 3)
            return false;

        if ((inner[0] is 'L' or 'l') && (inner[1] is 'v' or 'V'))
        {
            var i = 2;
            if (i < inner.Length && inner[i] == '.')
                i++;
            while (i < inner.Length && inner[i] == ' ')
                i++;
            var digits = 0;
            while (i < inner.Length && inner[i] is >= '0' and <= '9')
            {
                i++;
                digits++;
            }

            return digits is >= 1 and <= 3 && i == inner.Length;
        }

        if (inner.Length >= 6
            && inner[..4].Equals("Rank", StringComparison.OrdinalIgnoreCase)
            && inner[4] == ' ')
        {
            var rest = inner[5..].Trim();
            return rest.Equals("S", StringComparison.OrdinalIgnoreCase)
                   || rest.Equals("SS", StringComparison.OrdinalIgnoreCase)
                   || rest.Equals("A", StringComparison.OrdinalIgnoreCase)
                   || rest.Equals("B", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static bool TryMatchParenthesizedCoords(string text, int open, int end)
    {
        if (end - open < 5 || text[open] != '(' || text[end - 1] != ')')
            return false;

        var innerStart = open + 1;
        var innerEnd = end - 1;
        while (innerStart < innerEnd && char.IsWhiteSpace(text[innerStart]))
            innerStart++;
        while (innerEnd > innerStart && char.IsWhiteSpace(text[innerEnd - 1]))
            innerEnd--;

        if (innerStart >= innerEnd)
            return false;

        if (TryMatchBareXYCoords(text, innerStart, innerEnd))
            return true;

        return TryMatchBareNumericPair(text.AsSpan(innerStart, innerEnd - innerStart));
    }

    private static bool TryMatchBareXYCoords(string text, int start, int end)
    {
        var i = start;
        if (!ConsumeLabeledAxis(text, ref i, end, 'X'))
            return false;

        SkipAxisSeparator(text, ref i, end);
        if (!ConsumeLabeledAxis(text, ref i, end, 'Y'))
            return false;

        SkipAxisSeparator(text, ref i, end);
        if (i < end)
        {
            if (!ConsumeLabeledAxis(text, ref i, end, 'Z'))
                return false;
            while (i < end && char.IsWhiteSpace(text[i]))
                i++;
        }

        return i == end;
    }

    private static bool ConsumeLabeledAxis(string text, ref int i, int end, char axis)
    {
        if (i >= end || char.ToUpperInvariant(text[i]) != axis)
            return false;
        i++;

        while (i < end && char.IsWhiteSpace(text[i]))
            i++;

        if (i >= end || text[i] is not (':' or '：'))
            return false;
        i++;

        while (i < end && char.IsWhiteSpace(text[i]))
            i++;

        return ConsumeCoordinateNumber(text, ref i, end);
    }

    private static void SkipAxisSeparator(string text, ref int i, int end)
    {
        while (i < end && (char.IsWhiteSpace(text[i]) || text[i] is ',' or '，'))
            i++;
    }

    private static bool TryMatchBareNumericPair(ReadOnlySpan<char> span)
    {
        var s = span.Trim();
        if (s.Length < 3)
            return false;

        var i = 0;
        if (!ConsumeCoordinateNumber(s, ref i))
            return false;

        var sawComma = false;
        while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] is ',' or '，'))
        {
            if (s[i] is ',' or '，')
                sawComma = true;
            i++;
        }

        if (!sawComma || !ConsumeCoordinateNumber(s, ref i))
            return false;

        while (i < s.Length && char.IsWhiteSpace(s[i]))
            i++;

        // Optional Z coordinate: "( 12.3 , 14.5 , 0.2 )"
        if (i < s.Length && s[i] is ',' or '，')
        {
            i++;
            while (i < s.Length && char.IsWhiteSpace(s[i]))
                i++;
            if (!ConsumeCoordinateNumber(s, ref i))
                return false;
            while (i < s.Length && char.IsWhiteSpace(s[i]))
                i++;
        }

        return i == s.Length;
    }

    private static bool ConsumeCoordinateNumber(string text, ref int i, int end)
    {
        var slice = text.AsSpan(i, end - i);
        var rel = 0;
        if (!ConsumeCoordinateNumber(slice, ref rel))
            return false;
        i += rel;
        return true;
    }

    private static bool ConsumeCoordinateNumber(ReadOnlySpan<char> span, ref int i)
    {
        if (i < span.Length && span[i] is '+' or '-')
            i++;

        var intDigits = 0;
        while (i < span.Length && span[i] is >= '0' and <= '9')
        {
            i++;
            intDigits++;
        }

        if (intDigits is < 1 or > 3)
            return false;

        if (i < span.Length && span[i] == '.')
        {
            i++;
            var fracDigits = 0;
            while (i < span.Length && span[i] is >= '0' and <= '9')
            {
                i++;
                fracDigits++;
            }

            if (fracDigits is < 1 or > 2)
                return false;
        }

        return true;
    }
}
