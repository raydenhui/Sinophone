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
        out string translated)
    {
        translated = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var (prefix, core, suffix) = SplitTitleBrackets(text);
        if (core.Length <= 1)
            return false;

        if (!lookup.TryResolveTitleByEnglish(core, out var chinese) || string.IsNullOrWhiteSpace(chinese))
            return false;

        var built = string.Concat(prefix, chinese, suffix);
        if (string.Equals(built, text, StringComparison.Ordinal))
            return false;

        translated = built;
        return true;
    }

    /// <summary>
    /// Translates a single visible text node inside a collectible addon while preserving SeString
    /// formatting macros (<c>UIForeground</c>, <c>UIGlow</c>, <c>Italic</c>, etc.) verbatim.
    /// </summary>
    public static bool TryTranslateSeString(
        string addonName,
        ReadOnlySpan<byte> rawBytes,
        CollectibleLookup lookup,
        IReadOnlyDictionary<string, string>? selectedOverrides,
        out string displayKey,
        out byte[] translatedUtf8,
        out bool isMultiLine)
    {
        displayKey = string.Empty;
        translatedUtf8 = [];
        isMultiLine = false;

        if (rawBytes.IsEmpty)
            return false;

        if (!rawBytes.Contains((byte)0x02))
        {
            var plain = Encoding.UTF8.GetString(rawBytes);
            if (!TryTranslatePlainText(addonName, plain, lookup, selectedOverrides, out var chinese, out isMultiLine))
                return false;

            displayKey = chinese;
            translatedUtf8 = DrawNodeSwapper.ToNullTerminatedUtf8(chinese);
            return true;
        }

        if (!NativeSeString.TryValidate(rawBytes, out _))
            return false;

        // Collect all text segments while keeping macro envelopes intact. If the node contains a
        // single text run (or multiple runs separated only by NewLine), translate the joined text
        // and wrap with the outer leading/trailing formatting envelopes.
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
        if (!TryTranslatePlainText(addonName, combinedPlain, lookup, selectedOverrides, out var translatedText, out isMultiLine))
            return false;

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
        CollectibleLookup lookup,
        IReadOnlyDictionary<string, string>? selectedOverrides,
        out string translated,
        out bool isMultiLine)
    {
        translated = string.Empty;
        isMultiLine = false;

        if (string.IsNullOrWhiteSpace(nodeText))
            return false;

        var trimmed = nodeText.Trim();
        if (trimmed.Length <= 1 || LooksNumericOrCounter(trimmed))
            return false;

        var normalizedKey = ShopLookup.NormalizeKey(trimmed);
        if (normalizedKey.Length <= 1)
            return false;

        string? chinese = null;
        if (selectedOverrides is not null && selectedOverrides.TryGetValue(normalizedKey, out var selectedCn))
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
                || lookup.TryResolveCollectibleTextByEnglish(trimmed, out mountCn))
            {
                chinese = mountCn;
            }
        }
        else if (string.Equals(addonName, OrnamentNoteBookAddon, StringComparison.Ordinal))
        {
            if (lookup.TryResolveOrnamentByEnglish(trimmed, out var ornCn)
                || lookup.TryResolveCollectibleTextByEnglish(trimmed, out ornCn))
            {
                chinese = ornCn;
            }
        }
        else if (string.Equals(addonName, TitleListAddon, StringComparison.Ordinal)
                 || string.Equals(addonName, CharacterTitleAddon, StringComparison.Ordinal))
        {
            if (TryResolveTitleWithBrackets(nodeText, lookup, out var titleCn))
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
                      || chinese.IndexOf('\n') >= 0
                      || trimmed.Length >= 36;
        return true;
    }

    public static NodeFitMode FitModeFor(bool isMultiLine)
        => isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.FitColumnEllipsis;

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
