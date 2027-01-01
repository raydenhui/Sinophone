using System.Text;
using Lumina.Excel.Sheets;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Dynamic lookup tables for compatible-native (<c>InGameText</c>) rendering of FFXIV
/// <c>LogMessage</c> system lines inside <c>ChatLogPanel_0..3</c>.
/// </summary>
/// <remarks>
/// Reads <c>LogMessage</c> (string column 0 = <c>Text</c>) dynamically from installed raw SqPack
/// archives with OpenCC and fallback-variant support and zero hardcoded row IDs. Static rows are
/// indexed both by numeric <c>LogMessageId</c> and exact English text; simple value-parameterized
/// rows (with no branching/conditional/sheet macros) are compiled into strict literal-segment
/// templates keyed by <c>LogMessageId</c> that always fail open on any mismatch.
/// </remarks>
public sealed class ChatLogLookup
{
    /// <summary>Verified EXD string column index for <see cref="LogMessage.Text"/>.</summary>
    public const int LogMessageTextColumn = 0;

    private static readonly IReadOnlyDictionary<uint, string> EmptyStaticById =
        new Dictionary<uint, string>();
    private static readonly IReadOnlyDictionary<string, string> EmptyStaticByEnglish =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly IReadOnlyDictionary<uint, LogMessageTemplate> EmptyTemplatesById =
        new Dictionary<uint, LogMessageTemplate>();

    public static ChatLogLookup Empty { get; } = new(EmptyStaticById, EmptyStaticById, EmptyStaticByEnglish, EmptyTemplatesById);

    private readonly IReadOnlyDictionary<uint, string> _staticById;
    private readonly IReadOnlyDictionary<uint, string> _staticEnglishById;
    private readonly IReadOnlyDictionary<string, string> _staticByExactEnglish;
    private readonly IReadOnlyDictionary<uint, LogMessageTemplate> _templatesById;

    private ChatLogLookup(
        IReadOnlyDictionary<uint, string> staticById,
        IReadOnlyDictionary<uint, string> staticEnglishById,
        IReadOnlyDictionary<string, string> staticByExactEnglish,
        IReadOnlyDictionary<uint, LogMessageTemplate> templatesById)
    {
        _staticById = staticById;
        _staticEnglishById = staticEnglishById;
        _staticByExactEnglish = staticByExactEnglish;
        _templatesById = templatesById;
    }

    public int StaticByIdCount => _staticById.Count;
    public int StaticByEnglishCount => _staticByExactEnglish.Count;
    public int TemplateCount => _templatesById.Count;

    /// <summary>
    /// Resolves a <c>LogMessage</c> line by numeric row ID and rendered English text.
    /// When <paramref name="logMessageId"/> is non-zero, validates strictly against that row's
    /// static entry or parameterized template (failing open without falling back to unrelated
    /// static rows). When <paramref name="logMessageId"/> is zero, resolves by exact static
    /// English text.
    /// </summary>
    public bool TryResolveLogMessage(uint logMessageId, string? renderedEnglish, out string chinese)
    {
        if (logMessageId != 0)
            return TryResolveByLogMessageId(logMessageId, renderedEnglish, out chinese);

        return TryResolveStaticEnglish(renderedEnglish, out chinese);
    }

    /// <summary>
    /// Strictly resolves a non-zero <c>LogMessageId</c> against its indexed static row or
    /// parameterized template without falling back to unrelated static English text.
    /// </summary>
    public bool TryResolveByLogMessageId(uint logMessageId, string? renderedEnglish, out string chinese)
    {
        chinese = string.Empty;
        if (logMessageId == 0)
            return false;

        if (_staticById.TryGetValue(logMessageId, out var staticCn))
        {
            if (_staticEnglishById.TryGetValue(logMessageId, out var expectedEnglish))
            {
                var normalizedRendered = NormalizeKey(renderedEnglish);
                if (!string.Equals(normalizedRendered, expectedEnglish, StringComparison.Ordinal))
                    return false;
            }

            chinese = staticCn;
            return true;
        }

        if (_templatesById.TryGetValue(logMessageId, out var template))
        {
            var normalizedRendered = NormalizeKey(renderedEnglish);
            if (normalizedRendered.Length > 0
                && template.TryResolve(normalizedRendered, out chinese))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves a parameterless static <c>LogMessage</c> line by exact normalized English text.
    /// </summary>
    public bool TryResolveStaticEnglish(string? renderedEnglish, out string chinese)
    {
        var key = NormalizeKey(renderedEnglish);
        if (key.Length > 1 && _staticByExactEnglish.TryGetValue(key, out var exact))
        {
            chinese = exact;
            return true;
        }

        chinese = string.Empty;
        return false;
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public static ChatLogLookup BuildFromDataManager(
        IDataManager dataManager,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
    {
        var englishRows = new List<(uint Id, byte[] RawBytes)>();
        var sheet = dataManager.GetExcelSheet<LogMessage>();
        if (sheet is not null)
        {
            foreach (var row in sheet)
            {
                var span = row.Text.Data.Span;
                if (span.IsEmpty)
                    continue;

                englishRows.Add((row.RowId, span.ToArray()));
            }
        }

        return Build(
            primaryVariant,
            conversion,
            primaryRawSheets,
            fallbackRawSheets,
            englishRows);
    }

    public static ChatLogLookup Build(
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRawSheets,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRawSheets = null,
        IReadOnlyList<(uint Id, byte[] RawBytes)>? englishLogMessages = null)
    {
        var fallbackConversion = TextLanguageHelpers.FallbackConversionFor(primaryVariant);

        var staticById = new Dictionary<uint, string>();
        var staticEnglishById = new Dictionary<uint, string>();
        var staticByEnglish = new Dictionary<string, string>(StringComparer.Ordinal);
        var templatesById = new Dictionary<uint, LogMessageTemplate>();

        if (englishLogMessages is not null && englishLogMessages.Count > 0)
        {
            foreach (var (rowId, englishRaw) in englishLogMessages)
            {
                if (rowId == 0 || englishRaw is null || englishRaw.Length == 0)
                    continue;

                if (!RawLookupHelpers.TryReadRawCellBytes(
                        primaryRawSheets,
                        fallbackRawSheets,
                        "LogMessage",
                        rowId,
                        LogMessageTextColumn,
                        fallbackConversion,
                        conversion,
                        out var chineseRaw))
                {
                    continue;
                }

                var enHasMacro = ContainsRuntimeMacro(englishRaw);
                var cnHasMacro = ContainsRuntimeMacro(chineseRaw);

                if (!enHasMacro && !cnHasMacro)
                {
                    var cleanCn = RawLookupHelpers.DecodeCleanText(chineseRaw);
                    if (IsReservedOrEmpty(cleanCn)
                        || ContainsRawMacroSyntax(cleanCn)
                        || NativeTextScript.IsProbablyUntranslated(cleanCn.AsSpan()))
                    {
                        continue;
                    }

                    var cleanEn = NormalizeKey(RawLookupHelpers.DecodeCleanText(englishRaw));
                    if (cleanEn.Length == 0 || IsReservedOrEmpty(cleanEn))
                        continue;

                    staticById[rowId] = cleanCn;
                    staticEnglishById[rowId] = cleanEn;
                    if (cleanEn.Length > 1 && !RawLookupHelpers.IsPureNumericOrSymbol(cleanEn))
                        staticByEnglish.TryAdd(cleanEn, cleanCn);

                    continue;
                }

                if (TryBuildTemplate(englishRaw, chineseRaw, out var template))
                    templatesById[rowId] = template;
            }
        }
        else
        {
            foreach (var rowId in RawLookupHelpers.EnumerateRowIds(primaryRawSheets, fallbackRawSheets, "LogMessage"))
            {
                if (!RawLookupHelpers.TryReadRawCellBytes(
                        primaryRawSheets,
                        fallbackRawSheets,
                        "LogMessage",
                        rowId,
                        LogMessageTextColumn,
                        fallbackConversion,
                        conversion,
                        out var chineseRaw))
                {
                    continue;
                }

                if (ContainsRuntimeMacro(chineseRaw))
                    continue;

                var cleanCn = RawLookupHelpers.DecodeCleanText(chineseRaw);
                if (IsReservedOrEmpty(cleanCn)
                    || ContainsRawMacroSyntax(cleanCn)
                    || NativeTextScript.IsProbablyUntranslated(cleanCn.AsSpan()))
                {
                    continue;
                }

                staticById[rowId] = cleanCn;
            }
        }

        return new ChatLogLookup(staticById, staticEnglishById, staticByEnglish, templatesById);
    }

    internal static bool ContainsRuntimeMacro(ReadOnlySpan<byte> rawBytes)
        => RawLookupHelpers.ContainsRuntimeMacro(rawBytes, allowNewLine: false);

    internal static bool TryBuildTemplate(
        ReadOnlySpan<byte> englishRaw,
        ReadOnlySpan<byte> chineseRaw,
        out LogMessageTemplate template)
    {
        template = null!;
        if (!TryParseTemplateParts(englishRaw, out var englishParts, out var englishParamKeys)
            || !TryParseTemplateParts(chineseRaw, out var chineseParts, out var chineseParamKeys))
        {
            return false;
        }

        if (englishParamKeys.Count == 0 || chineseParamKeys.Count == 0)
            return false;

        // Every placeholder in Chinese must be captured from English.
        foreach (var key in chineseParamKeys)
        {
            if (!englishParamKeys.Contains(key))
                return false;
        }

        // Reject ambiguous English templates: need a non-empty literal separator between adjacent
        // placeholders and enough alphanumeric literal characters to identify the row (4 when
        // anchored by alphanumeric text on at least one end; 8 when both ends are placeholders
        // modulo punctuation, mirroring ScriptTextTemplate.CanIdentify).
        var literalAlphaNum = 0;
        var hasChineseHan = false;
        for (var i = 0; i < englishParts.Count; i++)
        {
            var part = englishParts[i];
            if (part.IsPlaceholder)
            {
                if (i > 0 && englishParts[i - 1].IsPlaceholder)
                    return false;
            }
            else
            {
                if (IsReservedText(part.Value) || ContainsRawMacroSyntax(part.Value))
                    return false;

                foreach (var c in part.Value)
                {
                    if (char.IsLetterOrDigit(c))
                        literalAlphaNum++;
                }
            }
        }

        if (literalAlphaNum < 4)
            return false;

        var startsUnanchored = englishParts[0].IsPlaceholder || !HasLetterOrDigit(englishParts[0].Value);
        var endsUnanchored = englishParts[^1].IsPlaceholder || !HasLetterOrDigit(englishParts[^1].Value);
        if (startsUnanchored && endsUnanchored && literalAlphaNum < 8)
            return false;

        foreach (var part in chineseParts)
        {
            if (part.IsPlaceholder)
                continue;

            if (IsReservedText(part.Value) || ContainsRawMacroSyntax(part.Value))
                return false;

            if (!hasChineseHan && !NativeTextScript.IsProbablyUntranslated(part.Value.AsSpan()))
                hasChineseHan = true;
        }

        if (!hasChineseHan)
            return false;

        template = LogMessageTemplate.Compile(englishParts, chineseParts);
        return true;
    }

    private static bool TryParseTemplateParts(
        ReadOnlySpan<byte> rawBytes,
        out List<TemplatePart> parts,
        out HashSet<string> paramKeys)
    {
        var parsedParts = new List<TemplatePart>();
        var parsedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        parts = parsedParts;
        paramKeys = parsedKeys;

        if (rawBytes.IsEmpty)
            return false;

        var literalBuilder = new StringBuilder();

        void FlushLiteral()
        {
            if (literalBuilder.Length == 0)
                return;

            var text = literalBuilder.ToString();
            literalBuilder.Clear();

            if (parsedParts.Count > 0 && !parsedParts[^1].IsPlaceholder)
                parsedParts[^1] = new TemplatePart(false, parsedParts[^1].Value + text);
            else
                parsedParts.Add(new TemplatePart(false, text));
        }

        if (rawBytes.Contains((byte)0x02))
        {
            if (!NativeSeString.TryValidate(rawBytes, out _))
                return false;

            foreach (var payload in new ReadOnlySeStringSpan(rawBytes))
            {
                if (payload.Type == ReadOnlySePayloadType.Text)
                {
                    if (payload.Body.IsEmpty)
                        continue;

                    var chunk = Encoding.UTF8.GetString(payload.Body);
                    if (!AppendTextOrTextMacros(chunk, literalBuilder, parsedParts, parsedKeys, FlushLiteral))
                        return false;
                }
                else if (payload.Type == ReadOnlySePayloadType.Macro)
                {
                    var code = payload.MacroCode;
                    if (code == MacroCode.Hyphen)
                    {
                        literalBuilder.Append('-');
                        continue;
                    }

                    if (code == MacroCode.NonBreakingSpace)
                    {
                        literalBuilder.Append(' ');
                        continue;
                    }

                    if (code == MacroCode.SoftHyphen)
                        continue;

                    if (IsBenignFormattingMacro(code))
                        continue;

                    if (code == MacroCode.NewLine)
                        return false;

                    if (!IsSupportedValuePlaceholderMacro(code))
                        return false;

                    if (!TryExtractBinaryParamKey(payload, out var paramKey))
                        return false;

                    FlushLiteral();
                    parsedParts.Add(new TemplatePart(true, paramKey));
                    parsedKeys.Add(paramKey);
                }
            }
        }
        else
        {
            var text = Encoding.UTF8.GetString(rawBytes);
            if (!AppendTextOrTextMacros(text, literalBuilder, parsedParts, parsedKeys, FlushLiteral))
                return false;
        }

        FlushLiteral();

        // Trim outer whitespace on leading/trailing literal parts so rendered English trims cleanly.
        if (parsedParts.Count > 0 && !parsedParts[0].IsPlaceholder)
        {
            var trimmedStart = parsedParts[0].Value.TrimStart();
            if (trimmedStart.Length == 0)
                parsedParts.RemoveAt(0);
            else
                parsedParts[0] = new TemplatePart(false, trimmedStart);
        }

        if (parsedParts.Count > 0 && !parsedParts[^1].IsPlaceholder)
        {
            var trimmedEnd = parsedParts[^1].Value.TrimEnd();
            if (trimmedEnd.Length == 0)
                parsedParts.RemoveAt(parsedParts.Count - 1);
            else
                parsedParts[^1] = new TemplatePart(false, trimmedEnd);
        }

        return parsedParts.Count > 0;
    }

    private static bool AppendTextOrTextMacros(
        string text,
        StringBuilder literalBuilder,
        List<TemplatePart> parts,
        HashSet<string> paramKeys,
        System.Action flushLiteral)
    {
        if (text.IndexOfAny(['\r', '\n']) >= 0)
            return false;

        if (text.Contains('\u00A0'))
            text = text.Replace('\u00A0', ' ');

        if (text.IndexOf('<') < 0)
        {
            literalBuilder.Append(text);
            return true;
        }

        var pos = 0;
        while (pos < text.Length)
        {
            var open = text.IndexOf('<', pos);
            if (open < 0)
            {
                literalBuilder.Append(text, pos, text.Length - pos);
                break;
            }

            if (open > pos)
                literalBuilder.Append(text, pos, open - pos);

            var close = text.IndexOf('>', open + 1);
            if (close < 0)
            {
                literalBuilder.Append(text, open, text.Length - open);
                break;
            }

            var tag = text.AsSpan(open + 1, close - open - 1).Trim();
            if (TryExtractTextFormParamKey(tag, out var paramKey))
            {
                flushLiteral();
                parts.Add(new TemplatePart(true, paramKey));
                paramKeys.Add(paramKey);
                pos = close + 1;
                continue;
            }

            // Any other angle-bracket macro syntax fails open so we never emit raw macro tags.
            if (LooksLikeMacroTag(tag))
                return false;

            literalBuilder.Append(text, open, close - open + 1);
            pos = close + 1;
        }

        return true;
    }

    private static bool TryExtractBinaryParamKey(ReadOnlySePayloadSpan payload, out string paramKey)
    {
        paramKey = string.Empty;
        var maxExprs = IsMultiArgValuePlaceholderMacro(payload.MacroCode) ? 3 : 1;
        if (payload.ExpressionCount < 1 || payload.ExpressionCount > maxExprs)
            return false;

        if (!payload.TryGetExpression(out var expr))
            return false;

        var key = expr.ToString().Trim();
        if (key.Length == 0)
            return false;

        return TryNormalizeParamKey(key, out paramKey);
    }

    private static bool IsMultiArgValuePlaceholderMacro(MacroCode code)
        => code is MacroCode.Kilo
            or MacroCode.Digit
            or MacroCode.Fixed
            or MacroCode.Float;

    private static bool TryExtractTextFormParamKey(ReadOnlySpan<char> tag, out string paramKey)
    {
        paramKey = string.Empty;
        if (tag.EndsWith("/"))
            tag = tag[..^1].Trim();

        // Direct parameter forms: StringParameter(1), IntegerParameter(2)
        if (TryNormalizeParamKey(tag, out paramKey))
            return true;

        // Wrapper forms: string(lstr1), num(lnum2), kilo(lnum1), digit(lnum1), Format(IntegerParameter(1),...)
        var openParen = tag.IndexOf('(');
        if (openParen <= 0 || !tag.EndsWith(")"))
            return false;

        var func = tag[..openParen].Trim();
        if (!IsSupportedTextWrapper(func))
            return false;

        var inner = tag[(openParen + 1)..^1].Trim();
        var comma = inner.IndexOf(',');
        var firstArg = comma >= 0 ? inner[..comma].Trim() : inner;
        return TryNormalizeParamKey(firstArg, out paramKey);
    }

    private static bool IsSupportedTextWrapper(ReadOnlySpan<char> func)
        => func.Equals("string", StringComparison.OrdinalIgnoreCase)
           || func.Equals("num", StringComparison.OrdinalIgnoreCase)
           || func.Equals("kilo", StringComparison.OrdinalIgnoreCase)
           || func.Equals("digit", StringComparison.OrdinalIgnoreCase)
           || func.Equals("float", StringComparison.OrdinalIgnoreCase)
           || func.Equals("sec", StringComparison.OrdinalIgnoreCase)
           || func.Equals("byte", StringComparison.OrdinalIgnoreCase)
           || func.Equals("hex", StringComparison.OrdinalIgnoreCase)
           || func.Equals("fixed", StringComparison.OrdinalIgnoreCase)
           || func.Equals("caps", StringComparison.OrdinalIgnoreCase)
           || func.Equals("head", StringComparison.OrdinalIgnoreCase)
           || func.Equals("headall", StringComparison.OrdinalIgnoreCase)
           || func.Equals("lower", StringComparison.OrdinalIgnoreCase)
           || func.Equals("lowerhead", StringComparison.OrdinalIgnoreCase)
           || func.Equals("format", StringComparison.OrdinalIgnoreCase);

    private static bool TryNormalizeParamKey(ReadOnlySpan<char> raw, out string normalized)
    {
        normalized = string.Empty;
        raw = raw.Trim();

        // Lumina expression forms: lstr1, lnum2, gstr1, gnum2
        if ((raw.StartsWith("lstr", StringComparison.OrdinalIgnoreCase)
             || raw.StartsWith("lnum", StringComparison.OrdinalIgnoreCase)
             || raw.StartsWith("gstr", StringComparison.OrdinalIgnoreCase)
             || raw.StartsWith("gnum", StringComparison.OrdinalIgnoreCase))
            && raw.Length > 4
            && TextLanguageHelpers.IsAsciiDigits(raw[4..]))
        {
            normalized = raw.ToString().ToLowerInvariant();
            return true;
        }

        // SaintCoinach / EXD text forms: StringParameter(1) -> lstr1, IntegerParameter(2) -> lnum2
        if (TryExtractIndexedParam(raw, "StringParameter(", out var strIndex))
        {
            normalized = $"lstr{strIndex}";
            return true;
        }

        if (TryExtractIndexedParam(raw, "IntegerParameter(", out var intIndex))
        {
            normalized = $"lnum{intIndex}";
            return true;
        }

        return false;
    }

    private static bool TryExtractIndexedParam(ReadOnlySpan<char> raw, string prefix, out string digits)
    {
        digits = string.Empty;
        if (!raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !raw.EndsWith(")"))
            return false;

        var inner = raw[prefix.Length..^1].Trim();
        if (inner.IsEmpty || !TextLanguageHelpers.IsAsciiDigits(inner))
            return false;

        digits = inner.ToString();
        return true;
    }

    private static bool IsBenignFormattingMacro(MacroCode code)
        => RawLookupHelpers.IsBenignFormattingMacro(code, allowNewLine: false);

    private static bool IsSupportedValuePlaceholderMacro(MacroCode code)
        => code is MacroCode.String
            or MacroCode.Num
            or MacroCode.Kilo
            or MacroCode.Digit
            or MacroCode.Float
            or MacroCode.Sec
            or MacroCode.Byte
            or MacroCode.Hex
            or MacroCode.Fixed
            or MacroCode.Caps
            or MacroCode.Head
            or MacroCode.HeadAll
            or MacroCode.Lower
            or MacroCode.LowerHead;

    private static bool LooksLikeMacroTag(ReadOnlySpan<char> tag)
        => tag.Contains('(')
           || tag.StartsWith("/", StringComparison.Ordinal)
           || tag.EndsWith("/", StringComparison.Ordinal);

    internal static bool ContainsRawMacroSyntax(string? text)
        => RawLookupHelpers.ContainsRawMacroSyntax(text);

    internal static string NormalizeKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var normalized = text.Contains('\u00A0') ? text.Replace('\u00A0', ' ') : text;
        return normalized.Replace("\r\n", "\n", StringComparison.Ordinal)
                         .Replace('\r', '\n')
                         .Trim();
    }

    private static bool HasLetterOrDigit(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsLetterOrDigit(text[i]))
                return true;
        }

        return false;
    }

    private static bool IsReservedOrEmpty(string text)
        => string.IsNullOrWhiteSpace(text) || IsReservedText(text);

    private static bool IsReservedText(string text)
        => text.Contains("_rsv_", StringComparison.OrdinalIgnoreCase);
}

internal readonly record struct TemplatePart(bool IsPlaceholder, string Value);

internal readonly record struct CompiledTemplatePart(int SlotIndex, string Literal)
{
    public bool IsPlaceholder => SlotIndex >= 0;
}

internal sealed class LogMessageTemplate
{
    private readonly CompiledTemplatePart[] _englishParts;
    private readonly CompiledTemplatePart[] _chineseParts;
    private readonly int _slotCount;

    private LogMessageTemplate(
        CompiledTemplatePart[] englishParts,
        CompiledTemplatePart[] chineseParts,
        int slotCount)
    {
        _englishParts = englishParts;
        _chineseParts = chineseParts;
        _slotCount = slotCount;
    }

    public static LogMessageTemplate Compile(List<TemplatePart> englishParts, List<TemplatePart> chineseParts)
    {
        var slotMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        int SlotFor(string key)
        {
            if (!slotMap.TryGetValue(key, out var slot))
            {
                slot = slotMap.Count;
                slotMap[key] = slot;
            }

            return slot;
        }

        var compiledEn = new CompiledTemplatePart[englishParts.Count];
        for (var i = 0; i < englishParts.Count; i++)
        {
            var part = englishParts[i];
            compiledEn[i] = part.IsPlaceholder
                ? new CompiledTemplatePart(SlotFor(part.Value), string.Empty)
                : new CompiledTemplatePart(-1, part.Value);
        }

        var compiledCn = new CompiledTemplatePart[chineseParts.Count];
        for (var i = 0; i < chineseParts.Count; i++)
        {
            var part = chineseParts[i];
            compiledCn[i] = part.IsPlaceholder
                ? new CompiledTemplatePart(SlotFor(part.Value), string.Empty)
                : new CompiledTemplatePart(-1, part.Value);
        }

        return new LogMessageTemplate(compiledEn, compiledCn, slotMap.Count);
    }

    private const int MaxBacktrackSteps = 64;
    private const int StackSlotLimit = 16;

    public bool TryResolve(string renderedEnglish, out string chinese)
    {
        chinese = string.Empty;
        if (string.IsNullOrEmpty(renderedEnglish) || _englishParts.Length == 0)
            return false;

        // Check anchored leading/trailing literals before capturing slots.
        var first = _englishParts[0];
        if (!first.IsPlaceholder
            && !renderedEnglish.StartsWith(first.Literal, StringComparison.Ordinal))
        {
            return false;
        }

        var last = _englishParts[^1];
        if (!last.IsPlaceholder
            && !renderedEnglish.EndsWith(last.Literal, StringComparison.Ordinal))
        {
            return false;
        }

        Span<Range> captures = _slotCount <= StackSlotLimit
            ? stackalloc Range[_slotCount]
            : new Range[_slotCount];
        Span<bool> hasCapture = _slotCount <= StackSlotLimit
            ? stackalloc bool[_slotCount]
            : new bool[_slotCount];

        var input = renderedEnglish.AsSpan();
        var steps = 0;
        if (!MatchPart(input, _englishParts, partIdx: 0, pos: 0, captures, hasCapture, ref steps))
            return false;

        var sb = new StringBuilder(renderedEnglish.Length + 16);
        foreach (var part in _chineseParts)
        {
            if (part.IsPlaceholder)
            {
                if (!hasCapture[part.SlotIndex])
                    return false;

                sb.Append(input[captures[part.SlotIndex]]);
            }
            else
            {
                sb.Append(part.Literal);
            }
        }

        var result = sb.ToString();
        if (string.IsNullOrWhiteSpace(result) || ChatLogLookup.ContainsRawMacroSyntax(result))
            return false;

        chinese = result;
        return true;
    }

    private static bool MatchPart(
        ReadOnlySpan<char> input,
        CompiledTemplatePart[] parts,
        int partIdx,
        int pos,
        Span<Range> captures,
        Span<bool> hasCapture,
        ref int steps)
    {
        if (partIdx == parts.Length)
            return pos == input.Length;

        var part = parts[partIdx];
        if (!part.IsPlaceholder)
        {
            var lit = part.Literal.AsSpan();
            if (!input[pos..].StartsWith(lit, StringComparison.Ordinal))
                return false;

            return MatchPart(input, parts, partIdx + 1, pos + lit.Length, captures, hasCapture, ref steps);
        }

        var slot = part.SlotIndex;
        var hadCapture = hasCapture[slot];
        var prevRange = hadCapture ? captures[slot] : default;

        if (partIdx == parts.Length - 1)
        {
            if (pos >= input.Length)
                return false;

            var value = input[pos..];
            if (hadCapture)
                return input[prevRange].SequenceEqual(value);

            hasCapture[slot] = true;
            captures[slot] = pos..input.Length;
            return true;
        }

        var nextLiteral = parts[partIdx + 1];
        if (nextLiteral.IsPlaceholder)
            return false;

        var litSpan = nextLiteral.Literal.AsSpan();
        var searchStart = pos + 1;
        if (searchStart >= input.Length)
            return false;

        if (partIdx + 1 == parts.Length - 1)
        {
            var nextIndex = input.Length - litSpan.Length;
            if (nextIndex < searchStart)
                return false;

            var value = input[pos..nextIndex];
            if (hadCapture)
                return input[prevRange].SequenceEqual(value);

            hasCapture[slot] = true;
            captures[slot] = pos..nextIndex;
            return true;
        }

        var maxStart = input.Length - litSpan.Length;
        var searchFrom = searchStart;
        var prevLen = hadCapture ? input[prevRange].Length : 0;
        while (searchFrom <= maxStart)
        {
            var rel = input[searchFrom..].IndexOf(litSpan, StringComparison.Ordinal);
            if (rel < 0)
                return false;

            var nextIndex = searchFrom + rel;
            var candidate = input[pos..nextIndex];
            if (hadCapture)
            {
                if (candidate.Length > prevLen)
                    return false;

                if (input[prevRange].SequenceEqual(candidate))
                {
                    if (++steps > MaxBacktrackSteps)
                        return false;

                    if (MatchPart(input, parts, partIdx + 2, nextIndex + litSpan.Length, captures, hasCapture, ref steps))
                        return true;
                }
            }
            else
            {
                if (++steps > MaxBacktrackSteps)
                    return false;

                hasCapture[slot] = true;
                captures[slot] = pos..nextIndex;
                if (MatchPart(input, parts, partIdx + 2, nextIndex + litSpan.Length, captures, hasCapture, ref steps))
                    return true;

                hasCapture[slot] = false;
            }

            searchFrom = nextIndex + 1;
        }

        return false;
    }
}
