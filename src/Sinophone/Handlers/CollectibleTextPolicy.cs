using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Display;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Pure gating, SeString preservation, bracket handling, and text-resolution rules for
/// compatible-native (<c>InGameText</c>) collectible windows (<c>MinionNoteBook</c>,
/// <c>MountNoteBook</c>, <c>OrnamentNoteBook</c>, <c>TitleList</c>, and <c>CharacterTitle</c>).
/// </summary>
internal static class CollectibleTextPolicy
{
    public const string MinionNoteBookAddon = "MinionNoteBook";
    public const string MountNoteBookAddon = "MountNoteBook";
    public const string OrnamentNoteBookAddon = "OrnamentNoteBook";
    public const string TitleListAddon = "TitleList";
    public const string CharacterTitleAddon = "CharacterTitle";

    public static readonly IReadOnlyList<string> SupportedAddons =
    [
        MinionNoteBookAddon,
        MountNoteBookAddon,
        OrnamentNoteBookAddon,
        TitleListAddon,
        CharacterTitleAddon,
    ];

    public static bool IsMinionsAndPetsInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.MinionsAndPets)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.MinionsAndPets) == DisplayMode.InGameText;

    public static bool IsCollectibleNamesInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.CollectibleNames)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.CollectibleNames) == DisplayMode.InGameText;

    public static bool IsAnyCollectibleInGameText(Configuration configuration)
        => IsMinionsAndPetsInGameText(configuration) || IsCollectibleNamesInGameText(configuration);

    public static bool IsAddonEnabled(Configuration configuration, string addonName)
        => addonName switch
        {
            MinionNoteBookAddon => IsMinionsAndPetsInGameText(configuration),
            MountNoteBookAddon or OrnamentNoteBookAddon or TitleListAddon or CharacterTitleAddon
                => IsCollectibleNamesInGameText(configuration),
            _ => false,
        };

    /// <summary>
    /// Strips optional title brackets (<c>«Title»</c> or <c>&lt;Title&gt;</c>) around a title
    /// string so both plain and bracketed titles resolve cleanly and keep their original wrapper.
    /// </summary>
    public static (string Prefix, string Core, string Suffix) SplitTitleBrackets(string text)
    {
        if (string.IsNullOrEmpty(text))
            return (string.Empty, string.Empty, string.Empty);

        var trimmed = text.Trim();
        var leadLen = text.IndexOf(trimmed, StringComparison.Ordinal);
        var leading = leadLen > 0 ? text[..leadLen] : string.Empty;
        var trailing = leadLen + trimmed.Length < text.Length ? text[(leadLen + trimmed.Length)..] : string.Empty;

        if (trimmed.Length >= 3)
        {
            if ((trimmed[0] == '«' && trimmed[^1] == '»')
                || (trimmed[0] == '<' && trimmed[^1] == '>'))
            {
                return (
                    leading + trimmed[0],
                    trimmed[1..^1].Trim(),
                    trimmed[^1] + trailing);
            }
        }

        return (leading, trimmed, trailing);
    }

    public static bool TryResolveTitleWithBrackets(
        string text,
        CollectibleLookup lookup,
        out string translated,
        bool isFemale = false)
    {
        translated = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var (prefix, core, suffix) = SplitTitleBrackets(text);
        if (core.Length <= 1)
            return false;

        if (!lookup.TryResolveTitleByEnglish(core, out var chinese, isFemale) || string.IsNullOrWhiteSpace(chinese))
            return false;

        var built = string.Concat(prefix, chinese, suffix);
        if (string.Equals(built, text, StringComparison.Ordinal))
            return false;

        translated = built;
        return true;
    }

    /// <summary>
    /// Translates a single visible text node inside a collectible addon while preserving outer
    /// SeString formatting macros (<c>UIForeground</c>, <c>UIGlow</c>, <c>Italic</c>, etc.)
    /// verbatim, decoding inline <c>Hyphen</c>/<c>NonBreakingSpace</c>/<c>SoftHyphen</c>/<c>NewLine</c>,
    /// and allowing balanced interior formatting pairs.
    /// </summary>
    public static bool TryTranslateSeString(
        string addonName,
        ReadOnlySpan<byte> rawBytes,
        CollectibleLookup lookup,
        IReadOnlyDictionary<string, string>? selectedOverrides,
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

        if (rawBytes.IsEmpty)
            return false;

        if (!rawBytes.Contains((byte)0x02))
        {
            var plain = Encoding.UTF8.GetString(rawBytes);
            if (plain.Contains('\u00A0'))
                plain = plain.Replace('\u00A0', ' ');
            if (!TryTranslatePlainText(addonName, plain, lookup, selectedOverrides, out var chinese, out var textMultiLine, isFemale))
                return false;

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
        if (!TryTranslatePlainText(addonName, combinedPlain, lookup, selectedOverrides, out var translatedText, out var combinedMultiLine, isFemale))
            return false;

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
        CollectibleLookup lookup,
        IReadOnlyDictionary<string, string>? selectedOverrides,
        out string translated,
        out bool isMultiLine,
        bool isFemale = false)
    {
        translated = string.Empty;
        isMultiLine = false;

        if (string.IsNullOrWhiteSpace(nodeText))
            return false;

        var trimmed = nodeText.Trim();
        if (trimmed.Length <= 1 || LooksNumericOrCounter(trimmed))
            return false;

        var normalizedKey = CollectibleLookup.NormalizeKey(trimmed);
        if (normalizedKey.Length <= 1)
            return false;

        string? chinese = null;
        if (selectedOverrides is not null && TryGetSelectedOverride(selectedOverrides, trimmed, normalizedKey, out var selectedCn))
        {
            chinese = selectedCn;
        }
        else if (string.Equals(addonName, MinionNoteBookAddon, StringComparison.Ordinal))
        {
            if (lookup.TryResolveMinionTextByEnglish(trimmed, out var minionCn))
                chinese = minionCn;
        }
        else if (string.Equals(addonName, MountNoteBookAddon, StringComparison.Ordinal))
        {
            if (lookup.TryResolveMountByEnglish(trimmed, out var mountCn)
                || lookup.TryResolveCollectibleTextByEnglish(trimmed, out mountCn, isFemale))
            {
                chinese = mountCn;
            }
        }
        else if (string.Equals(addonName, OrnamentNoteBookAddon, StringComparison.Ordinal))
        {
            if (lookup.TryResolveOrnamentByEnglish(trimmed, out var ornCn)
                || lookup.TryResolveCollectibleTextByEnglish(trimmed, out ornCn, isFemale))
            {
                chinese = ornCn;
            }
        }
        else if (string.Equals(addonName, TitleListAddon, StringComparison.Ordinal)
                 || string.Equals(addonName, CharacterTitleAddon, StringComparison.Ordinal))
        {
            if (TryResolveTitleWithBrackets(nodeText, lookup, out var titleCn, isFemale))
            {
                translated = titleCn;
                isMultiLine = titleCn.IndexOf('\n') >= 0;
                return true;
            }

            return false;
        }

        if (string.IsNullOrWhiteSpace(chinese) || string.Equals(chinese, nodeText, StringComparison.Ordinal))
            return false;

        translated = chinese;
        isMultiLine = nodeText.IndexOfAny(['\r', '\n']) >= 0
                      || chinese.IndexOf('\n') >= 0;
        return true;
    }

    private static bool TryGetSelectedOverride(
        IReadOnlyDictionary<string, string> selectedOverrides,
        string trimmed,
        string normalizedKey,
        out string chinese)
    {
        if (selectedOverrides.TryGetValue(normalizedKey, out chinese!))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(trimmed, normalizedKey, out var fallbackKey)
            && selectedOverrides.TryGetValue(fallbackKey, out chinese!))
        {
            return true;
        }

        chinese = string.Empty;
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

    private static bool LooksNumericOrCounter(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsLetter(c))
                return false;
        }

        return true;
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

            // SeString MacroCode.NewLine envelope: 0x02 0x10 0x01 0x03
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
