using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Pure gating, <c>PostDraw</c> policy, HQ/Collectible/stack-suffix preservation, and
/// SeString-safe translation rules for compatible-native (<c>InGameText</c>) <c>Items</c> and
/// <c>Shops</c> rendering across vendor, glamour-crystallize, and loot-roll addons.
/// </summary>
internal static class ShopTextPolicy
{
    public const string ShopAddon = "Shop";
    public const string InclusionShopAddon = "InclusionShop";
    public const string ShopExchangeCurrencyAddon = "ShopExchangeCurrency";
    public const string ShopExchangeItemAddon = "ShopExchangeItem";
    public const string CollectablesShopAddon = "CollectablesShop";
    public const string GrandCompanyExchangeAddon = "GrandCompanyExchange";
    public const string FreeCompanyCreditShopAddon = "FreeCompanyCreditShop";
    public const string DisposalShopAddon = "DisposalShop";
    public const string LotteryExchangeShopAddon = "LotteryExchangeShop";
    public const string FittingShopAddon = "FittingShop";
    public const string MiragePrismPrismBoxCrystallizeAddon = "MiragePrismPrismBoxCrystallize";
    public const string NeedGreedAddon = "NeedGreed";

    /// <summary>High-quality icon glyph (<c>SeIconChar.HighQuality</c>) preserved for PennyPincher.</summary>
    public const char HighQualityGlyph = '\uE03C';

    /// <summary>Collectible icon glyph (<c>SeIconChar.Collectible</c>).</summary>
    public const char CollectibleGlyph = '\uE03D';

    private static readonly byte[] NewLineMacroBytes = [0x02, (byte)MacroCode.NewLine, 0x01, 0x03];

    public static bool IsItemNameInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.OtherItemNames)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Items) == DisplayMode.InGameText;

    public static bool IsShopInGameText(Configuration configuration)
        => configuration.Enabled
           && !NativeUiPolicy.Claims(configuration, NativeComponent.Shops)
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Shops) == DisplayMode.InGameText;

    public static bool IsAnyShopSurfaceInGameText(Configuration configuration)
        => IsItemNameInGameText(configuration) || IsShopInGameText(configuration);

    /// <summary>
    /// True for addons that only host item names (<c>MiragePrismPrismBoxCrystallize</c> and
    /// <c>NeedGreed</c>) and must never translate shop titles or category labels.
    /// </summary>
    public static bool IsItemOnlyAddon(string addonName)
        => addonName is MiragePrismPrismBoxCrystallizeAddon or NeedGreedAddon;

    /// <summary>
    /// True when <paramref name="addonName"/> has at least one active compatible-native surface.
    /// <c>MiragePrismPrismBoxCrystallize</c> and <c>NeedGreed</c> display item rows without vendor
    /// shop chrome, so they activate only when <c>Items</c> is in <c>InGameText</c> mode.
    /// </summary>
    public static bool IsAddonEnabled(Configuration configuration, string addonName)
        => addonName switch
        {
            ShopAddon
                or InclusionShopAddon
                or ShopExchangeCurrencyAddon
                or ShopExchangeItemAddon
                or CollectablesShopAddon
                or GrandCompanyExchangeAddon
                or FreeCompanyCreditShopAddon
                or DisposalShopAddon
                or LotteryExchangeShopAddon
                or FittingShopAddon => IsAnyShopSurfaceInGameText(configuration),
            MiragePrismPrismBoxCrystallizeAddon
                or NeedGreedAddon => IsItemNameInGameText(configuration),
            _ => false,
        };

    /// <summary>
    /// True for all twelve shop, glamour-crystallize, and loot-roll addons so plugins such as
    /// ItemVendorLocation, PandorasBox, AutoRetainer, PennyPincher, LazyLoot, and AutoLoot always
    /// read original English (and exact HQ <c>\uE03C</c>) bytes between frames.
    /// </summary>
    public static bool RequiresPostDrawRestore(string addonName)
        => addonName is ShopAddon
            or InclusionShopAddon
            or ShopExchangeCurrencyAddon
            or ShopExchangeItemAddon
            or CollectablesShopAddon
            or GrandCompanyExchangeAddon
            or FreeCompanyCreditShopAddon
            or DisposalShopAddon
            or LotteryExchangeShopAddon
            or FittingShopAddon
            or MiragePrismPrismBoxCrystallizeAddon
            or NeedGreedAddon;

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

        // Extract plain text once for whole-SeString lookup (hyphenated items, NBSP, mid-phrase
        // italic, and multi-line InclusionShopWelcomText), decor-icon budgeting, and multiline detection.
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

        if (payloadCount == 0)
            return false;

        var plainText = plainBuilder.ToString();
        if (string.IsNullOrWhiteSpace(plainText))
            return false;

        // Try matching the full reconstructed SeString plain text first so hyphenated items
        // ("Hi<Hyphen>Potion", "Neo<Hyphen>Ishgardian ..."), NBSP labels, mid-phrase italics,
        // and multi-line InclusionShopWelcomText translate as one entry while preserving outer
        // color/icon macro envelopes and trailing HQ/Collectible/stack suffixes.
        if (firstTextIndex >= 0
            && !hasInteriorIcon
            && (payloadCount > 1 || isMultiLine)
            && TryTranslateLine(
                plainText,
                shopLookup,
                itemOverrides,
                shopOverrides,
                translateItems,
                translateShops,
                showItemEnglish,
                out var wholePrefix,
                out var wholeCore,
                out var wholeSuffix,
                out var wholePua))
        {
            var wholeHead = wholePrefix.Length == 0 ? wholeCore : string.Concat(wholePrefix, wholeCore);
            if (wholeHead.IndexOfAny(['\r', '\n']) >= 0 || wholeSuffix.IndexOfAny(['\r', '\n']) >= 0)
                isMultiLine = true;

            var wholeDecorPresent = hasDecorIcon || wholePua;
            var wholeTranslated = !isMultiLine && fitCoreWithSuffix is not null
                ? fitCoreWithSuffix(wholeHead, wholeSuffix, wholeDecorPresent)
                : wholeSuffix.Length == 0
                    ? wholeHead
                    : string.Concat(wholeHead, wholeSuffix);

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
                    hasDecorIcon,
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

        // Try translating the combined multi-line string before splitting line by line.
        if (TryTranslateLine(
                text,
                shopLookup,
                itemOverrides,
                shopOverrides,
                translateItems,
                translateShops,
                showItemEnglish,
                out var wholePrefix,
                out var wholeCore,
                out var wholeSuffix,
                out _))
        {
            replaced = string.Concat(wholePrefix, wholeCore, wholeSuffix);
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

        var hasLineBreak = core.IndexOfAny(['\r', '\n']) >= 0;
        string? softHyphenKey = null;
        var softHyphenComputed = false;
        string? GetSoftHyphenKey()
        {
            if (!softHyphenComputed)
            {
                softHyphenComputed = true;
                if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(core, key, out var fallback))
                    softHyphenKey = fallback;
            }

            return softHyphenKey;
        }

        if (translateItems)
        {
            if (itemOverrides is not null && itemOverrides.Count > 0)
            {
                if (itemOverrides.TryGetValue(key, out var overrideItemCn))
                {
                    var englishForDisplay = showItemEnglish && hasLineBreak ? key : core;
                    formatted = FormatItemName(overrideItemCn, englishForDisplay, showItemEnglish);
                    return true;
                }

                if (GetSoftHyphenKey() is { } itemSoftKey
                    && itemOverrides.TryGetValue(itemSoftKey, out overrideItemCn))
                {
                    formatted = FormatItemName(overrideItemCn, itemSoftKey, showItemEnglish);
                    return true;
                }
            }

            if (shopLookup.TryResolveItemByEnglish(core, out var itemCn, out var matchedItemKey))
            {
                var englishForDisplay = showItemEnglish && hasLineBreak ? matchedItemKey : core;
                formatted = FormatItemName(itemCn, englishForDisplay, showItemEnglish);
                return true;
            }
        }

        if (translateShops)
        {
            if (shopOverrides is not null && shopOverrides.Count > 0)
            {
                if (shopOverrides.TryGetValue(key, out var overrideShopCn))
                {
                    formatted = overrideShopCn;
                    return true;
                }

                if (GetSoftHyphenKey() is { } shopSoftKey
                    && shopOverrides.TryGetValue(shopSoftKey, out overrideShopCn))
                {
                    formatted = overrideShopCn;
                    return true;
                }
            }

            if (shopLookup.TryResolveShopTextByEnglish(core, out var shopCn))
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
