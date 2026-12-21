using Sinophone.Display;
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
           && NativeUiPolicy.IsInGameText(configuration, TranslationSurface.MinionsAndPets);

    public static bool IsCollectibleNamesInGameText(Configuration configuration)
        => configuration.Enabled
           && NativeUiPolicy.IsInGameText(configuration, TranslationSurface.CollectibleNames);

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

    private readonly record struct TranslateSeStringState(
        string AddonName,
        CollectibleLookup Lookup,
        IReadOnlyDictionary<string, string>? SelectedOverrides,
        bool IsFemale);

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
        var state = new TranslateSeStringState(addonName, lookup, selectedOverrides, isFemale);
        return SeStringNodeText.TryTranslatePreservingOuterFormatting(
            rawBytes,
            in state,
            static (in TranslateSeStringState s, string plain, out string translated, out bool multiLine)
                => TryTranslatePlainText(s.AddonName, plain, s.Lookup, s.SelectedOverrides, out translated, out multiLine, s.IsFemale),
            nodeIsMultiLine,
            fitPlainText,
            out displayKey,
            out translatedUtf8,
            out isMultiLine);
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
}
