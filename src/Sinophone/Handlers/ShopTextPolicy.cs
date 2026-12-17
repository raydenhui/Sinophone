using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Pure gating, <c>PostDraw</c> policy, HQ/Collectible/stack-suffix preservation, and
/// SeString-safe translation rules for compatible-native (<c>InGameText</c>) <c>Items</c> and
/// <c>Shops</c> rendering across vendor and glamour-crystallize addons.
/// </summary>
internal static class ShopTextPolicy
{
    public const string ShopAddon = "Shop";
    public const string InclusionShopAddon = "InclusionShop";
    public const string ShopExchangeCurrencyAddon = "ShopExchangeCurrency";
    public const string ShopExchangeItemAddon = "ShopExchangeItem";
    public const string MiragePrismPrismBoxCrystallizeAddon = "MiragePrismPrismBoxCrystallize";

    /// <summary>High-quality icon glyph (<c>SeIconChar.HighQuality</c>) preserved for PennyPincher.</summary>
    public const char HighQualityGlyph = '\uE03C';

    /// <summary>Collectible icon glyph (<c>SeIconChar.Collectible</c>).</summary>
    public const char CollectibleGlyph = '\uE03D';

    public static bool IsItemNameInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.Items)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Items) == DisplayMode.InGameText;

    public static bool IsShopInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.Shops)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Shops) == DisplayMode.InGameText;

    public static bool IsAnyShopSurfaceInGameText(Configuration configuration)
        => IsItemNameInGameText(configuration) || IsShopInGameText(configuration);

    /// <summary>
    /// True when <paramref name="addonName"/> has at least one active compatible-native surface.
    /// <c>MiragePrismPrismBoxCrystallize</c> displays inventory items for glamour conversion (not
    /// vendor shop titles/categories), so it activates only when <c>Items</c> is in
    /// <c>InGameText</c> mode.
    /// </summary>
    public static bool IsAddonEnabled(Configuration configuration, string addonName)
        => addonName switch
        {
            ShopAddon
                or InclusionShopAddon
                or ShopExchangeCurrencyAddon
                or ShopExchangeItemAddon => IsAnyShopSurfaceInGameText(configuration),
            MiragePrismPrismBoxCrystallizeAddon => IsItemNameInGameText(configuration),
            _ => false,
        };

    /// <summary>
    /// True for all five shop/crystallize addons so plugins such as ItemVendorLocation,
    /// PandorasBox (<c>DisableKnownGlam</c>), AutoRetainer, and PennyPincher always read original
    /// English (and exact HQ <c>\uE03C</c>) bytes between frames.
    /// </summary>
    public static bool RequiresPostDrawRestore(string addonName)
        => addonName is ShopAddon
            or InclusionShopAddon
            or ShopExchangeCurrencyAddon
            or ShopExchangeItemAddon
            or MiragePrismPrismBoxCrystallizeAddon;

    /// <summary>
    /// Formats an item name with an optional bilingual English suffix when <c>Items.ShowEnglish</c>
    /// is enabled.
    /// </summary>
    public static string FormatItemName(string chineseName, string? englishName, bool showEnglish)
        => NativeSurfaceLookup.FormatBilingual(chineseName, englishName, showEnglish);

    /// <summary>
    /// Splits leading icon/bullet prefixes and trailing HQ (<c>\uE03C</c>), Collectible
    /// (<c>\uE03D</c>), PUA glyphs, and stack/quantity suffixes (<c>x99</c>, <c>×99</c>,
    /// <c>(3)</c>) away from the translatable item or shop label so exact original suffixes are
    /// always re-appended verbatim. Guarantees <c>Prefix + Core + Suffix == input</c>.
    /// </summary>
    public static (string Prefix, string Core, string Suffix, bool HasDecorIcon) SplitItemAffixes(string input)
    {
        if (string.IsNullOrEmpty(input))
            return (string.Empty, string.Empty, string.Empty, false);

        var start = 0;
        var end = input.Length;
        var hasDecorIcon = false;

        // Peel leading whitespace, PUA icons, and optional bullet prefixes.
        while (start < end)
        {
            var before = start;
            while (start < end && IsEdgeDecorOrSpace(input[start], ref hasDecorIcon))
                start++;

            if (start + 1 < end && input[start] is '•' or '·' && char.IsWhiteSpace(input[start + 1]))
            {
                start += 2;
                while (start < end && char.IsWhiteSpace(input[start]))
                    start++;
            }

            if (start == before)
                break;
        }

        // Peel trailing whitespace, PUA icons (including HQ \uE03C / Collectible \uE03D),
        // stack multipliers ("x99", "× 5"), and parenthesized counts ("(3)").
        while (end > start)
        {
            var before = end;
            while (end > start && IsEdgeDecorOrSpace(input[end - 1], ref hasDecorIcon))
                end--;

            if (end > start)
            {
                var stackStart = FindTrailingStackSuffixStart(input, start, end);
                if (stackStart > start && stackStart < end)
                {
                    end = stackStart;
                    continue;
                }

                var countStart = FindTrailingParenCountStart(input, start, end);
                if (countStart > start && countStart < end)
                {
                    end = countStart;
                    continue;
                }
            }

            if (end == before)
                break;
        }

        if (end <= start)
            return (input, string.Empty, string.Empty, hasDecorIcon);

        return (input[..start], input[start..end], input[end..], hasDecorIcon);
    }

    /// <summary>
    /// True when <paramref name="text"/> contains no letters (pure gil prices, counts, timers, or
    /// punctuation) and should be skipped without dictionary lookup.
    /// </summary>
    public static bool IsNumericOrPunctuationOnly(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;

        foreach (var c in text)
        {
            if (char.IsLetter(c))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Translates one plain item or shop line while preserving leading PUA icons, HQ
    /// (<c>\uE03C</c>), Collectible (<c>\uE03D</c>), and stack/quantity suffixes. Tries exact
    /// trimmed lookup before stripping trailing numeric/parenthesized suffixes so item or shop
    /// names naturally containing numbers match verbatim first.
    /// </summary>
    public static bool TryTranslateLine(
        string line,
        ShopLookup shopLookup,
        IReadOnlyDictionary<string, string>? itemOverrides,
        IReadOnlyDictionary<string, string>? shopOverrides,
        bool translateItems,
        bool translateShops,
        bool showItemEnglish,
        out string prefix,
        out string translatedCore,
        out string suffix,
        out bool hasDecorIcon)
    {
        prefix = string.Empty;
        translatedCore = string.Empty;
        suffix = string.Empty;
        hasDecorIcon = false;

        if (string.IsNullOrWhiteSpace(line) || (!translateItems && !translateShops))
            return false;

        var leadWs = 0;
        while (leadWs < line.Length && char.IsWhiteSpace(line[leadWs]))
            leadWs++;

        var trailWs = line.Length;
        while (trailWs > leadWs && char.IsWhiteSpace(line[trailWs - 1]))
            trailWs--;

        var fullCore = line[leadWs..trailWs];
        if (fullCore.Length < 2 || IsNumericOrPunctuationOnly(fullCore))
            return false;

        // 1. Try verbatim trimmed text first (skipping if it contains HQ/Collectible icons so they
        //    always land cleanly in Suffix and survive column truncation).
        if (!ContainsEdgeDecor(fullCore)
            && TryResolveCore(
                fullCore,
                shopLookup,
                itemOverrides,
                shopOverrides,
                translateItems,
                translateShops,
                showItemEnglish,
                out var direct))
        {
            prefix = leadWs == 0 ? string.Empty : line[..leadWs];
            translatedCore = direct;
            suffix = trailWs == line.Length ? string.Empty : line[trailWs..];
            return !string.Equals(string.Concat(prefix, translatedCore, suffix), line, StringComparison.Ordinal);
        }

        // 2. Peel PUA icons (\uE03C, \uE03D, etc.) and stack/quantity suffixes ("x99", "(3)").
        var (affixPrefix, core, affixSuffix, foundDecor) = SplitItemAffixes(line);
        hasDecorIcon = foundDecor;
        if (core.Length < 2 || IsNumericOrPunctuationOnly(core))
            return false;

        if (string.Equals(core, fullCore, StringComparison.Ordinal) && !foundDecor)
            return false;

        if (!TryResolveCore(
                core,
                shopLookup,
                itemOverrides,
                shopOverrides,
                translateItems,
                translateShops,
                showItemEnglish,
                out var mapped))
        {
            return false;
        }

        prefix = affixPrefix;
        translatedCore = mapped;
        suffix = affixSuffix;
        return !string.Equals(string.Concat(prefix, translatedCore, suffix), line, StringComparison.Ordinal);
    }

    /// <summary>
    /// Translates raw SeString bytes from a shop or glamour-crystallize text node while preserving
    /// all SeString macros (colors, icons, line breaks), HQ (<c>\uE03C</c>), Collectible
    /// (<c>\uE03D</c>), and stack/quantity suffixes. Optional <paramref name="fitCoreWithSuffix"/>
    /// truncates only the translated core so trailing HQ/stack suffixes are never clipped by
    /// ellipsis on narrow list columns.
    /// </summary>
    public static bool TryTranslateSeString(
        ReadOnlySpan<byte> rawBytes,
        ShopLookup shopLookup,
        IReadOnlyDictionary<string, string>? itemOverrides,
        IReadOnlyDictionary<string, string>? shopOverrides,
        bool translateItems,
        bool translateShops,
        bool showItemEnglish,
        Func<string, string, bool, string>? fitCoreWithSuffix,
        out string displayKey,
        out byte[] translatedUtf8,
        out bool isMultiLine)
    {
        displayKey = string.Empty;
        translatedUtf8 = [];
        isMultiLine = false;

        if (rawBytes.IsEmpty || (!translateItems && !translateShops))
            return false;

        var seString = new ReadOnlySeStringSpan(rawBytes);

        var hasMacroDecor = false;
        var payloadCount = 0;
        foreach (var payload in seString)
        {
            payloadCount++;
            if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                if (payload.MacroCode == MacroCode.NewLine)
                    isMultiLine = true;
                else if (payload.MacroCode == MacroCode.Icon)
                    hasMacroDecor = true;
            }
            else if (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
            {
                if (payload.Body.IndexOfAny((byte)'\r', (byte)'\n') >= 0)
                    isMultiLine = true;
            }
        }

        if (payloadCount == 0)
            return false;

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
            if (TryTranslateTextPayload(
                    text,
                    shopLookup,
                    itemOverrides,
                    shopOverrides,
                    translateItems,
                    translateShops,
                    showItemEnglish,
                    !isMultiLine ? fitCoreWithSuffix : null,
                    hasMacroDecor,
                    out var replaced))
            {
                replacements ??= new string?[payloadCount];
                replacements[currentIndex] = replaced;
                anyTranslated = true;
                if (firstTranslatedKey.Length == 0)
                    firstTranslatedKey = replaced;
            }
        }

        if (!anyTranslated || replacements is null)
            return false;

        var outputByteCount = 0;
        index = 0;
        foreach (var payload in seString)
        {
            outputByteCount += replacements[index] is { } rep
                ? Encoding.UTF8.GetByteCount(rep)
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
                var written = Encoding.UTF8.GetBytes(rep, output.AsSpan(cursor));
                cursor += written;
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

    private static bool TryTranslateTextPayload(
        string text,
        ShopLookup shopLookup,
        IReadOnlyDictionary<string, string>? itemOverrides,
        IReadOnlyDictionary<string, string>? shopOverrides,
        bool translateItems,
        bool translateShops,
        bool showItemEnglish,
        Func<string, string, bool, string>? fitCoreWithSuffix,
        bool hasMacroDecor,
        out string replaced)
    {
        if (text.IndexOfAny(['\r', '\n']) < 0)
        {
            if (!TryTranslateLine(
                    text,
                    shopLookup,
                    itemOverrides,
                    shopOverrides,
                    translateItems,
                    translateShops,
                    showItemEnglish,
                    out var prefix,
                    out var core,
                    out var suffix,
                    out var hasPua))
            {
                replaced = string.Empty;
                return false;
            }

            var head = prefix.Length == 0 ? core : string.Concat(prefix, core);
            replaced = fitCoreWithSuffix is not null
                ? fitCoreWithSuffix(head, suffix, hasMacroDecor || hasPua)
                : suffix.Length == 0
                    ? head
                    : string.Concat(head, suffix);
            return !string.Equals(replaced, text, StringComparison.Ordinal);
        }

        var sb = new StringBuilder(text.Length + 16);
        var anyLineChanged = false;
        var pos = 0;
        while (pos < text.Length)
        {
            var nextBreak = text.IndexOfAny(['\r', '\n'], pos);
            var lineEnd = nextBreak < 0 ? text.Length : nextBreak;
            var line = text[pos..lineEnd];
            if (TryTranslateLine(
                    line,
                    shopLookup,
                    itemOverrides,
                    shopOverrides,
                    translateItems,
                    translateShops,
                    showItemEnglish,
                    out var prefix,
                    out var core,
                    out var suffix,
                    out _))
            {
                sb.Append(prefix).Append(core).Append(suffix);
                anyLineChanged = true;
            }
            else
            {
                sb.Append(line);
            }

            if (nextBreak < 0)
                break;

            if (text[nextBreak] == '\r' && nextBreak + 1 < text.Length && text[nextBreak + 1] == '\n')
            {
                sb.Append("\r\n");
                pos = nextBreak + 2;
            }
            else
            {
                sb.Append(text[nextBreak]);
                pos = nextBreak + 1;
            }
        }

        if (!anyLineChanged)
        {
            replaced = string.Empty;
            return false;
        }

        replaced = sb.ToString();
        return !string.Equals(replaced, text, StringComparison.Ordinal);
    }

    private static bool TryResolveCore(
        string core,
        ShopLookup shopLookup,
        IReadOnlyDictionary<string, string>? itemOverrides,
        IReadOnlyDictionary<string, string>? shopOverrides,
        bool translateItems,
        bool translateShops,
        bool showItemEnglish,
        out string formatted)
    {
        var key = ShopLookup.NormalizeKey(core);
        if (key.Length == 0)
        {
            formatted = string.Empty;
            return false;
        }

        if (translateItems)
        {
            if (itemOverrides is not null && itemOverrides.TryGetValue(key, out var overrideItemCn))
            {
                formatted = FormatItemName(overrideItemCn, core, showItemEnglish);
                return true;
            }

            if (shopLookup.TryResolveItemByEnglish(key, out var itemCn))
            {
                formatted = FormatItemName(itemCn, core, showItemEnglish);
                return true;
            }
        }

        if (translateShops)
        {
            if (shopOverrides is not null && shopOverrides.TryGetValue(key, out var overrideShopCn))
            {
                formatted = overrideShopCn;
                return true;
            }

            if (shopLookup.TryResolveShopTextByEnglish(key, out var shopCn))
            {
                formatted = shopCn;
                return true;
            }
        }

        formatted = string.Empty;
        return false;
    }

    private static bool ContainsEdgeDecor(string text)
    {
        if (text.Length == 0)
            return false;

        return IsPrivateUseGlyph(text[0]) || IsPrivateUseGlyph(text[^1]);
    }

    private static bool IsEdgeDecorOrSpace(char c, ref bool hasDecorIcon)
    {
        if (char.IsWhiteSpace(c))
            return true;

        if (IsPrivateUseGlyph(c))
        {
            hasDecorIcon = true;
            return true;
        }

        return false;
    }

    private static bool IsPrivateUseGlyph(char c)
        => c is >= '\uE000' and <= '\uF8FF';

    /// <summary>
    /// Matches trailing stack multipliers such as <c>" x99"</c>, <c>" ×5"</c>, <c>" x 12"</c>, or
    /// <c>" x1,000"</c> (must be preceded by whitespace or a PUA icon so English words never match).
    /// </summary>
    private static int FindTrailingStackSuffixStart(string text, int start, int end)
    {
        var i = end - 1;
        var digitCount = 0;
        while (i >= start && (char.IsAsciiDigit(text[i]) || text[i] == ','))
        {
            if (char.IsAsciiDigit(text[i]))
                digitCount++;
            i--;
        }

        if (digitCount == 0 || i < start)
            return -1;

        while (i >= start && text[i] == ' ')
            i--;

        if (i < start || text[i] is not ('x' or 'X' or '×'))
            return -1;

        var opPos = i;
        if (opPos <= start)
            return -1;

        // Require a word boundary (whitespace or PUA icon) immediately before 'x'/'×'.
        var prev = text[opPos - 1];
        if (!char.IsWhiteSpace(prev) && !IsPrivateUseGlyph(prev))
            return -1;

        var suffixStart = opPos;
        while (suffixStart > start && char.IsWhiteSpace(text[suffixStart - 1]))
            suffixStart--;

        return suffixStart > start ? suffixStart : -1;
    }

    /// <summary>
    /// Matches trailing parenthesized numeric counts such as <c>" (3)"</c> or <c>" (1,000)"</c>.
    /// Non-numeric parentheticals stay inside <c>Core</c>.
    /// </summary>
    private static int FindTrailingParenCountStart(string text, int start, int end)
    {
        if (end - start < 4 || text[end - 1] != ')')
            return -1;

        var open = text.LastIndexOf('(', end - 2, end - start - 1);
        if (open <= start)
            return -1;

        var digitCount = 0;
        for (var i = open + 1; i < end - 1; i++)
        {
            var c = text[i];
            if (char.IsAsciiDigit(c))
                digitCount++;
            else if (c is not (',' or ' '))
                return -1;
        }

        if (digitCount == 0)
            return -1;

        var prev = text[open - 1];
        if (!char.IsWhiteSpace(prev) && !IsPrivateUseGlyph(prev))
            return -1;

        var suffixStart = open;
        while (suffixStart > start && char.IsWhiteSpace(text[suffixStart - 1]))
            suffixStart--;

        return suffixStart > start ? suffixStart : -1;
    }
}
