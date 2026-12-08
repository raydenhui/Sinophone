using System.Globalization;
using Dalamud.Game.Text.Evaluator;
using Lumina.Text.Expressions;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Diagnostics;

namespace Sinophone.Handlers;

/// <summary>
/// The text work for a selection dialog: find the line, fill its runtime values, fit the prompt
/// to the box, and read the date the game drew. Kept out of the addon hooks so it can be tested
/// without the game.
/// </summary>
internal static class SelectionPromptText
{
    private static readonly Regex QuotedText = new(
        @"[“""「『]([^”""」』]+)[”""」』]",
        RegexOptions.CultureInvariant);

    private static readonly Regex EnglishLevel = new(
        @"(?<!Item\s)(?<!アイテム)\b(?:Level|レベル)\s*[:：]?\s*(\d+)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex EnglishItemLevel = new(
        @"(?:Item level|アイテムレベル)\s*[:：]?\s*(\d+)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex QuestBattleLevel = new(@"<Sheet\(QuestBattle,IntegerParameter\(2\),3\)\s*/>", RegexOptions.CultureInvariant);

    /// <summary>A number as the English shows it, including thousands separators.</summary>
    private static readonly Regex EnglishDigits = new(
        // A trailing comma is punctuation, not part of the number. The last character
        // has to be a digit so "2,000, and ..." captures "2,000".
        @"\d[\d,]*\d|\d",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// Digits or spelled-out small numbers (<c>one</c>..<c>twelve</c>) in document order.
    /// English Addon rows often spell out small counts (e.g. "One materia affixed", "for one
    /// leve allowance") while the Chinese row uses <c>&lt;Value&gt;IntegerParameter(n)&lt;/Value&gt;</c>.
    /// </summary>
    private static readonly Regex EnglishNumbersOrWords = new(
        @"\d[\d,]*\d|\d|\b(?:zero|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// A macro that renders its value from the expression inside the tag, such as
    /// <c>&lt;Format(IntegerParameter(1),FF022C)/&gt;</c>. The tag itself has no text,
    /// so the value must be substituted before the macro strip removes the tag.
    /// </summary>
    private static readonly Regex FormattedValue = new(
        @"<(?:Format|Digit)\(IntegerParameter\((\d+)\)[^<>]*/>",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// A SetTime macro. It fills the date and time values the row draws, and draws
    /// nothing itself, so the whole tag goes.
    /// </summary>
    private static readonly Regex TimeSetter = new(
        @"<\s*Time\([^<>]*\)\s*/>",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// A date or clock value drawn from a SetTime macro, such as
    /// <c>&lt;Value&gt;TopLevelParameter(222)&lt;/Value&gt;</c>. TwoDigitValue pads
    /// the value to two digits.
    /// </summary>
    private static readonly Regex TimeValue = new(
        @"<(Value|TwoDigitValue)>TopLevelParameter\((\d+)\)</\1>",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Bare <c>TopLevelParameter(n)</c> inside a conditional or switch expression, such as
    /// <c>&lt;Switch(TopLevelParameter(220))&gt;</c> for the day of week.
    /// </summary>
    private static readonly Regex BareTopLevelParameter = new(
        @"TopLevelParameter\((\d+)\)",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// A numeric calendar date using a consistent separator: slash dates with or without a year
    /// (8/27, 27/8, 8/27/2026, 2026/8/27), or 3-part hyphen/dot dates with a 4-digit year
    /// (2026-08-27, 27.08.2026). Rejects 2-part version/decimal numbers (7.2), semver (7.2.1),
    /// and plain hyphen ranges (10-12).
    /// </summary>
    private static readonly Regex NumericDate = new(
        @"(?<![\d/.-])(?:(\d{4})([/.-])(\d{1,2})\2(\d{1,2})|(\d{1,2})/(\d{1,2})(?:/(\d{4}|\d{2}))?|(\d{1,2})([.-])(\d{1,2})\9(\d{4}))(?![\d/-]|\.\d)",
        RegexOptions.CultureInvariant);

    /// <summary>A Japanese date such as 2013年8月27日 or 8月27日.</summary>
    private static readonly Regex JapaneseDate = new(
        @"(?:(\d{4})年)?(\d{1,2})月(\d{1,2})日",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// A clock value such as 8:00, 8:00:00, 8:00 p.m., 9 p.m., 8時, 8時00分, 午前8時 or 午後8時.
    /// </summary>
    private static readonly Regex ClockValue = new(
        @"(?<![\d:])(?:(?:(午前|午後)\s*)?(\d{1,2})(?::(\d{2})(?::(\d{2}))?|時(\d{1,2})?分?)(?:\s*([aApP])\.?\s*[mM]\.?(?![A-Za-z]))?|(\d{1,2})\s*([aApP])\.?\s*[mM]\.?(?![A-Za-z]))",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// English weekday name fallback for <c>TopLevelParameter(220)</c> when the prompt states a
    /// recurring weekly schedule without a calendar date (e.g. "every Saturday at 9 p.m.").
    /// </summary>
    private static readonly Regex EnglishWeekday = new(
        @"\b(Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>UI icon placeholders from the Chinese client; they are not text.</summary>
    private static readonly Regex PrivateUseCharacter = new(@"[\uE000-\uF8FF]", RegexOptions.CultureInvariant);

    /// <summary>
    /// <c>IntegerParameter(n)</c> reference inside a nested <c>&lt;Sheet(...)&gt;</c> tag.
    /// </summary>
    private static readonly Regex IntegerParamRef = new(
        @"IntegerParameter\((\d+)\)",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// Binary comparison inside an <c>&lt;If(...)&gt;</c> condition, such as
    /// <c>GreaterThan(IntegerParameter(2),0)</c>.
    /// </summary>
    private static readonly Regex BinaryCondition = new(
        @"^(Equal|NotEqual|GreaterThanOrEqual|GreaterThan|LessThanOrEqual|LessThan)\(([^,]+),([^,]+)\)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// The scene every text in one dialog belongs to, or 0 when they name different scenes or
    /// none. Options from two scenes are not narrowed, because one of them would be wrong.
    /// </summary>
    internal static uint DialogCutscene(TranslationStore store, IEnumerable<string> texts)
    {
        uint scene = 0;

        foreach (var text in texts)
        {
            if (!store.TryGetCutsceneId(text, out var candidate))
                continue;

            if (scene == 0)
                scene = candidate;
            else if (scene != candidate)
                return 0;
        }

        return scene;
    }

    /// <summary>
    /// Looks up one selection-dialog string. Short UI labels are also tried with a
    /// trailing period, because the Addon sheet stores "Yes." while the button can
    /// show "Yes".
    /// </summary>
    internal static bool TryTranslate(TranslationStore store, string? text, out string chinese)
        => TryTranslate(store, text, default, null, out chinese);

    internal static bool TryTranslate(
        TranslationStore store,
        string? text,
        DialogueContext context,
        out string chinese)
        => TryTranslate(store, text, context, null, out chinese);

    internal static bool TryTranslate(
        TranslationStore store,
        string? text,
        DialogueContext context,
        ISeStringEvaluator? evaluator,
        out string chinese,
        FailureTrace? trace = null,
        ChineseConversion conversion = ChineseConversion.None)
    {
        chinese = string.Empty;

        if (string.IsNullOrWhiteSpace(text))
        {
            trace?.Step("dialog.text", "empty");
            return false;
        }

        var plainText = MacroNormalizer.CleanForDisplay(text);

        // Try exact runtime identity first (event handler row, cutscene sheet row, or Lua script
        // key) before generic Addon label text lookup, so a context-specific choice or button is
        // never shadowed by an unrelated Addon row that happens to share the same English label.
        // Always verify the row's live sheet text when available so a misaligned or button-leaked
        // row ID can never replace "Cancel"/"Yes" with a neighbor's quest or place name.
        if (context.Row is { } idRow
            && store.VerifyRowText(idRow, text) != RowTextMatch.Mismatch
            && store.TryGetNameById(idRow.Sheet, idRow.RowId, out var nameById, trace))
        {
            trace?.Step("dialog.path", "nameById");
            chinese = nameById;
            return true;
        }

        if ((context.Row is not null || context.ScriptRow is not null || context.ScriptKeys is { Count: > 0 })
            && store.TryGetDialogueById(text, in context, out var idDialogue, trace))
        {
            var isRawAddon = context.Row is { Sheet: "Addon" } && AddonIndex.HasRuntimeParameters(idDialogue);
            var resolvedById = ResolveAddonText(idDialogue, plainText, store: store);
            if (isRawAddon)
                resolvedById = ChineseConverter.Convert(resolvedById, conversion);

            if (resolvedById.Length > 0)
            {
                trace?.Step("dialog.path", "id");
                chinese = resolvedById;
                return true;
            }

            trace?.Step("dialog.id", "unresolved");
        }

        // Strip already-tried direct IDs from the text-lookup context so retries never re-run
        // TryGetDialogueById or return raw unresolved Addon macros.
        var textContext = context.Row is not null || context.ScriptRow is not null || context.ScriptKeys is not null
            ? context with { Row = null, ScriptRow = null, ScriptKeys = null }
            : context;

        if (store.TryGetAddonLabel(plainText, out var addonLabel, trace))
        {
            chinese = ResolveAddonText(addonLabel, plainText, store: store);
            if (chinese.Length > 0)
            {
                trace?.Step("dialog.path", "label");
                return true;
            }

            trace?.Step("dialog.label", "unresolved");
        }

        // The context matters here: a cutscene choice is a VOICEMAN script line, and several
        // cutscenes can share one English option. The scene number picks the right one.
        if (store.TryGetDialogue(text, in textContext, speakerName: null, out chinese, trace))
        {
            // A line found by its text can hold values the dialog does not pass, such as the price
            // in "Pay 2,000 gil?". The same resolve the templates use fills them from the English
            // line, and leaves the prompt English when a value cannot be filled.
            chinese = ResolveAddonText(chinese, plainText, store: store);
            if (chinese.Length > 0)
            {
                trace?.Step("dialog.path", "dialogue");
                return true;
            }

            trace?.Step("dialog.dialogue", "unresolved");
        }

        // Try exact parameterized Addon rows and every matching Addon template in specificity
        // order until one resolves cleanly with all required parameters filled.
        if (store.TryResolveAddonText(
                plainText,
                (addonText, captures, parameterIndices, macroTemplate) =>
                {
                    var evaluated = EvaluateAddonTemplate(evaluator, macroTemplate, captures, parameterIndices);
                    if (evaluated is not null)
                    {
                        var converted = ChineseConverter.Convert(
                            MacroNormalizer.CleanForDisplay(evaluated),
                            conversion);
                        if (converted.Length > 0)
                            return converted;
                    }

                    var resolved = ResolveAddonText(addonText, plainText, captures, store, parameterIndices);
                    if (resolved.Length == 0)
                        return null;

                    return ChineseConverter.Convert(resolved, conversion);
                },
                out chinese,
                trace))
        {
            trace?.Step("dialog.path", "template", approximate: true);
            return true;
        }

        // The retries keep the scene. A cutscene option that needs one of them would otherwise
        // miss even though the scene was available.
        var trimmed = text.TrimEnd('.', '。', '!', '！', '?', '？');
        if (trimmed.Length > 0 && trimmed != text)
        {
            var trimmedPlain = MacroNormalizer.CleanForDisplay(trimmed);
            if (store.TryGetDialogue(trimmed, in textContext, null, out var trimmedDialogue, trace))
            {
                trimmedDialogue = ResolveAddonText(trimmedDialogue, trimmedPlain, store: store);
                if (trimmedDialogue.Length > 0)
                {
                    trace?.Step("dialog.path", "trimmed", approximate: true);
                    chinese = trimmedDialogue;
                    return true;
                }
            }

            if (store.TryResolveAddonText(
                    trimmedPlain,
                    (addonText, captures, parameterIndices, macroTemplate) =>
                    {
                        var evaluated = EvaluateAddonTemplate(evaluator, macroTemplate, captures, parameterIndices);
                        if (evaluated is not null)
                        {
                            var converted = ChineseConverter.Convert(
                                MacroNormalizer.CleanForDisplay(evaluated),
                                conversion);
                            if (converted.Length > 0)
                                return converted;
                        }

                        var resolved = ResolveAddonText(addonText, trimmedPlain, captures, store, parameterIndices);
                        if (resolved.Length == 0)
                            return null;

                        return ChineseConverter.Convert(resolved, conversion);
                    },
                    out chinese,
                    trace))
            {
                trace?.Step("dialog.path", "trimmedTemplate", approximate: true);
                return true;
            }
        }

        // "Yes" / "No" / "OK" / "Cancel" are short. Do not apply this to normal
        // dialogue, where adding a period could match a different line.
        if (text.Length <= 16
            && text.Length > 0
            && !text.EndsWith('.')
            && store.TryGetDialogue(string.Concat(text, "."), in textContext, null, out var periodDialogue, trace))
        {
            periodDialogue = ResolveAddonText(periodDialogue, plainText, store: store);
            if (periodDialogue.Length > 0)
            {
                trace?.Step("dialog.path", "period", approximate: true);
                chinese = periodDialogue;
                return true;
            }
        }

        // Selection menus such as Aethernet shards, quest pickers, and duty lists show entity
        // names directly as options. Check selection entity sheets first so PlaceName/GrandCompany
        // beat BNpcName/Item collisions, and check names last so UI labels and dialogue always win.
        if (store.TryGetSelectionEntityName(plainText, out chinese, trace))
        {
            trace?.Step("dialog.path", "name");
            return true;
        }

        chinese = string.Empty;
        return false;
    }

    /// <summary>
    /// A selection dialog is laid out for the line count of the English text. A
    /// translation with more lines grows the text node past the box and down over
    /// the controls below it, such as the item icon in an exchange prompt. Join the
    /// lines when the joined line still fits the box the game sized for the English
    /// text; keep them when it does not, since a wrapped line would overlap anyway.
    /// </summary>
    internal static string FitPromptLines(
        string source,
        string chinese,
        ushort maxWidth,
        ushort maxHeight,
        Func<string, (ushort Width, ushort Height)> measure)
    {
        if (maxWidth == 0 || maxHeight == 0)
            return chinese;

        if (CountLines(chinese) <= CountLines(source))
            return chinese;

        var joined = JoinLines(chinese);
        var (width, height) = measure(joined);
        return width <= maxWidth && height <= maxHeight ? joined : chinese;
    }

    private static int CountLines(string text)
    {
        var lines = 1;
        foreach (var ch in text)
        {
            if (ch == '\n')
                lines++;
        }

        return lines;
    }

    /// <summary>Joins the lines of a translated prompt into one, trimming each line.</summary>
    private static string JoinLines(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var line in text.Split('\n'))
            builder.Append(line.Trim());

        return builder.ToString();
    }

    private const int MaxMacroInspectDepth = 32;
    private const int MaxLocalParameterIndex = 256;

    /// <summary>
    /// Evaluates the converted Chinese template with the values captured from the
    /// live prompt. Returns null when the template cannot be safely evaluated here
    /// and the caller should fall back to <see cref="ResolveAddonText"/>.
    /// </summary>
    /// <remarks>
    /// A <c>settime</c>/<c>setresettime</c> or time-placeholder template needs the game's time
    /// registers, which the rendered date does not hold. <c>sheet</c>/<c>noun</c>/<c>fixed</c>/
    /// <c>levelpos</c>/<c>ordinal</c> would read the client's own (English) sheets or locale,
    /// and <c>float</c> divides its raw integer operand whereas captures hold the already-scaled
    /// decimal text. Any referenced <c>lnum</c>/<c>lstr</c> parameter that was not explicitly
    /// captured with a consistent matching type—or any <c>switch</c> local outside its 1-based
    /// case range—also falls back to <see cref="ResolveAddonText"/> rather than letting default
    /// zero/empty locals render the wrong value or branch.
    /// </remarks>
    internal static string? EvaluateAddonTemplate(
        ISeStringEvaluator? evaluator,
        string? macroTemplate,
        IReadOnlyList<string>? values,
        IReadOnlyList<int>? indices)
    {
        if (evaluator is null || string.IsNullOrEmpty(macroTemplate))
            return null;

        ReadOnlySeString parsed;
        try
        {
            parsed = ReadOnlySeString.FromMacroString(macroTemplate);
        }
        catch (Exception)
        {
            return null;
        }

        var requiredNumbers = new HashSet<int>();
        var requiredStrings = new HashSet<int>();
        var switchChecks = new List<(int ParamIndex, int CaseCount)>();

        if (!TryInspectMacroSpan(parsed.AsSpan(), requiredNumbers, requiredStrings, switchChecks, 0))
            return null;

        if (!TryBuildValidatedLocals(values, indices, requiredNumbers, requiredStrings, switchChecks, out var locals))
            return null;

        try
        {
            var text = evaluator.Evaluate(parsed, locals).ExtractText();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool TryInspectMacroSpan(
        ReadOnlySeStringSpan span,
        HashSet<int> requiredNumbers,
        HashSet<int> requiredStrings,
        List<(int ParamIndex, int CaseCount)> switchChecks,
        int depth)
    {
        if (depth > MaxMacroInspectDepth)
            return false;

        foreach (var payload in span)
        {
            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            switch (payload.MacroCode)
            {
                case MacroCode.SetTime:
                case MacroCode.SetResetTime:
                case MacroCode.Sheet:
                case MacroCode.SheetSub:
                case MacroCode.EnNoun:
                case MacroCode.JaNoun:
                case MacroCode.DeNoun:
                case MacroCode.FrNoun:
                case MacroCode.ChNoun:
                case MacroCode.Fixed:
                case MacroCode.LevelPos:
                case MacroCode.Ordinal:
                case MacroCode.Float:
                    return false;
            }

            var isSwitch = payload.MacroCode == MacroCode.Switch;
            var switchParamIndex = 0;
            var exprCount = 0;

            foreach (var expr in payload)
            {
                if (isSwitch && exprCount == 0
                    && expr.TryGetParameterExpression(out var switchParamType, out var switchOperand)
                    && switchParamType == (byte)ExpressionType.LocalNumber
                    && switchOperand.TryGetUInt(out var switchIdx)
                    && switchIdx > 0
                    && switchIdx <= MaxLocalParameterIndex)
                {
                    switchParamIndex = (int)switchIdx;
                }

                if (!TryInspectMacroExpression(expr, requiredNumbers, requiredStrings, switchChecks, depth + 1))
                    return false;

                exprCount++;
            }

            if (isSwitch)
            {
                var caseCount = exprCount - 1;
                if (caseCount <= 0)
                    return false;

                if (switchParamIndex > 0)
                    switchChecks.Add((switchParamIndex, caseCount));
            }
        }

        return true;
    }

    private static bool TryInspectMacroExpression(
        ReadOnlySeExpressionSpan expr,
        HashSet<int> requiredNumbers,
        HashSet<int> requiredStrings,
        List<(int ParamIndex, int CaseCount)> switchChecks,
        int depth)
    {
        if (depth > MaxMacroInspectDepth)
            return false;

        if (expr.TryGetString(out var nestedSpan))
            return TryInspectMacroSpan(nestedSpan, requiredNumbers, requiredStrings, switchChecks, depth + 1);

        if (expr.TryGetPlaceholderExpression(out var placeholder))
        {
            // Time placeholders (Millisecond..Year) cannot be evaluated without SetTime's unix timestamp.
            return placeholder is < (byte)ExpressionType.Millisecond or > (byte)ExpressionType.Year;
        }

        if (expr.TryGetParameterExpression(out var paramType, out var operand))
        {
            if (!TryInspectMacroExpression(operand, requiredNumbers, requiredStrings, switchChecks, depth + 1))
                return false;

            if (paramType == (byte)ExpressionType.LocalNumber)
            {
                if (!operand.TryGetUInt(out var index) || index == 0 || index > MaxLocalParameterIndex)
                    return false;

                requiredNumbers.Add((int)index);
            }
            else if (paramType == (byte)ExpressionType.LocalString)
            {
                if (!operand.TryGetUInt(out var index) || index == 0 || index > MaxLocalParameterIndex)
                    return false;

                requiredStrings.Add((int)index);
            }

            return true;
        }

        if (expr.TryGetBinaryExpression(out _, out var left, out var right))
        {
            return TryInspectMacroExpression(left, requiredNumbers, requiredStrings, switchChecks, depth + 1)
                   && TryInspectMacroExpression(right, requiredNumbers, requiredStrings, switchChecks, depth + 1);
        }

        return true;
    }

    private static bool TryBuildValidatedLocals(
        IReadOnlyList<string>? values,
        IReadOnlyList<int>? indices,
        HashSet<int> requiredNumbers,
        HashSet<int> requiredStrings,
        List<(int ParamIndex, int CaseCount)> switchChecks,
        out SeStringParameter[] locals)
    {
        locals = [];

        // A single Span<SeStringParameter> slot cannot simultaneously satisfy lnumN and lstrN.
        foreach (var numberIndex in requiredNumbers)
        {
            if (requiredStrings.Contains(numberIndex))
                return false;
        }

        var highest = 0;
        foreach (var index in requiredNumbers)
            highest = Math.Max(highest, index);
        foreach (var index in requiredStrings)
            highest = Math.Max(highest, index);

        if (highest == 0)
            return true;

        if (highest > MaxLocalParameterIndex || values is null || indices is null)
            return false;

        var count = Math.Min(indices.Count, values.Count);
        var maxCapturedIndex = 0;
        for (var i = 0; i < count; i++)
        {
            var idx = indices[i];
            if (idx > maxCapturedIndex && idx <= MaxLocalParameterIndex)
                maxCapturedIndex = idx;
        }

        if (highest > maxCapturedIndex)
            return false;

        locals = new SeStringParameter[highest];
        var populated = new bool[highest];

        for (var i = 0; i < count; i++)
        {
            var index = indices[i];
            if (index <= 0 || index > locals.Length)
                continue;

            var isRequiredString = requiredStrings.Contains(index);
            var isRequiredNumber = requiredNumbers.Contains(index);
            if (!isRequiredString && !isRequiredNumber)
                continue;

            var value = values[i].Trim();
            if (value.Length == 0)
                return false;

            if (isRequiredString)
            {
                if (populated[index - 1])
                {
                    if (!string.Equals(locals[index - 1].StringValue.ExtractText(), value, StringComparison.Ordinal))
                        return false;

                    continue;
                }

                locals[index - 1] = new SeStringParameter(value);
                populated[index - 1] = true;
                continue;
            }

            if (!TryParseUnsignedInteger(value, out var number))
                return false;

            if (populated[index - 1])
            {
                if (locals[index - 1].UIntValue != number)
                    return false;

                continue;
            }

            locals[index - 1] = new SeStringParameter(number);
            populated[index - 1] = true;
        }

        foreach (var index in requiredNumbers)
        {
            if (index <= 0 || index > locals.Length || !populated[index - 1] || locals[index - 1].IsString)
                return false;
        }

        foreach (var index in requiredStrings)
        {
            if (index <= 0 || index > locals.Length || !populated[index - 1] || !locals[index - 1].IsString)
                return false;
        }

        foreach (var (paramIndex, caseCount) in switchChecks)
        {
            var selected = locals[paramIndex - 1].UIntValue;
            if (selected == 0 || selected > (uint)caseCount)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Parses a plain unsigned integer (<c>5</c>, <c>05</c>, <c>2000</c>) or a properly
    /// thousands-grouped unsigned integer (<c>2,000</c>, <c>1,234,567</c>). Rejects malformed
    /// comma strings such as <c>1,2</c>, <c>,5,</c>, or <c>1,,000</c>.
    /// </summary>
    private static bool TryParseUnsignedInteger(string value, out uint number)
    {
        number = 0;
        if (value.Length == 0)
            return false;

        var commaIndex = value.IndexOf(',');
        if (commaIndex < 0)
            return uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);

        // First group must be 1..3 ASCII digits, followed by one or more ",ddd" groups.
        if (commaIndex is 0 or > 3)
            return false;

        for (var i = 0; i < commaIndex; i++)
        {
            if (value[i] is < '0' or > '9')
                return false;
        }

        var pos = commaIndex;
        while (pos < value.Length)
        {
            if (value[pos] != ',' || pos + 3 >= value.Length)
                return false;

            if (value[pos + 1] is < '0' or > '9'
                || value[pos + 2] is < '0' or > '9'
                || value[pos + 3] is < '0' or > '9')
            {
                return false;
            }

            pos += 4;
        }

        var numeric = value.Replace(",", string.Empty, StringComparison.Ordinal);
        return uint.TryParse(numeric, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    /// <summary>
    /// Places each captured value at the parameter index the Chinese row uses.
    /// A value that is a whole number becomes a number, so <c>lnum</c> can read it;
    /// anything else stays a string for <c>lstr</c>.
    /// </summary>
    internal static SeStringParameter[] BuildAddonLocals(
        IReadOnlyList<string>? values,
        IReadOnlyList<int>? indices)
    {
        var highest = 0;
        if (indices is not null)
        {
            foreach (var index in indices)
                highest = Math.Max(highest, index);
        }

        var locals = new SeStringParameter[highest];
        if (indices is null || values is null)
            return locals;

        var count = Math.Min(indices.Count, values.Count);
        for (var i = 0; i < count; i++)
        {
            var index = indices[i];
            if (index <= 0 || index > locals.Length)
                continue;

            var value = values[i].Trim();
            locals[index - 1] = TryParseUnsignedInteger(value, out var number)
                ? new SeStringParameter(number)
                : new SeStringParameter(value);
        }

        return locals;
    }

    /// <summary>
    /// Fills the parameters in an Addon-sheet prompt from the live English text.
    /// The sheet stores UNKNOWN where the game puts the quest name and levels.
    /// </summary>
    internal static string ResolveAddonText(
        string chinese,
        string liveEnglish,
        IReadOnlyList<string>? captures = null,
        TranslationStore? store = null,
        IReadOnlyList<int>? parameterIndices = null,
        DateTime? now = null)
    {
        var questName = QuotedText.Match(liveEnglish).Groups[1].Value;
        var level = EnglishLevel.Match(liveEnglish).Groups[1].Value;
        var itemLevel = EnglishItemLevel.Match(liveEnglish).Groups[1].Value;

        var consumedBySheet = new HashSet<int>();
        var resolved = ResolveItemMacros(chinese, liveEnglish, captures, store);
        resolved = ResolveSheetNames(resolved, captures, parameterIndices, store, consumedBySheet);

        // A date or clock in the row is drawn from a SetTime macro. The game
        // converts the timestamp to the player's local time, and it does not pass
        // the result to the addon, so the values are read back from the English.
        if (!TryResolveTimeValues(resolved, liveEnglish, now ?? DateTime.Now, out resolved))
            return string.Empty;

        // Addon rows such as "Garden n: Patch n" use the first two integer
        // parameters. The numbers in the live prompt are their fallback value, and a price keeps the
        // separators the English showed: "2,000" is one number, not two.
        var numbers = new List<string>();
        foreach (System.Text.RegularExpressions.Match match in EnglishDigits.Matches(liveEnglish))
            numbers.Add(match.Value);

        // English rows also spell out small numbers ("One materia affixed", "for one leve
        // allowance", "wheel slot one") while the Chinese row uses IntegerParameter(n).
        var numbersAndWords = ExtractNumbersAndWords(liveEnglish);

        // Resolve <If(...)> and <Switch(...)> before substituting parameters, using any known
        // integer parameters and picking the parameter-free <Else/> branch when an optional
        // clause references a parameter that is absent from the live prompt.
        Dictionary<int, string>? preCondIntMap = null;
        if (ConditionalText.HasConditional(resolved))
        {
            var remainingBeforeCond = CollectRemainingIntegerParameterIndices(resolved);
            preCondIntMap = BuildRemainingNumberMap(
                resolved, captures, parameterIndices, level, itemLevel, numbers, numbersAndWords, consumedBySheet);
            var knownInts = CollectKnownIntegerParameters(
                captures, parameterIndices, level, itemLevel, numbers, numbersAndWords, remainingBeforeCond, consumedBySheet);
            var availableIntParams = CollectAvailableIntParamIndices(
                captures, parameterIndices, level, itemLevel, numbers, numbersAndWords, remainingBeforeCond, consumedBySheet);
            var availableStrParams = CollectAvailableStringParamIndices(captures, parameterIndices, questName);

            resolved = ConditionalText.Resolve(
                resolved,
                cond => EvaluateAddonCondition(cond, knownInts),
                expr => EvaluateAddonSwitch(expr, knownInts),
                (trueBranch, falseBranch) =>
                {
                    var trueMissing = HasMissingParameter(trueBranch, availableIntParams, availableStrParams);
                    var falseMissing = HasMissingParameter(falseBranch, availableIntParams, availableStrParams);
                    return trueMissing && !falseMissing ? false : true;
                },
                switchExpr => switchExpr.Contains("IntegerParameter(", StringComparison.Ordinal)
                              || switchExpr.Contains("TopLevelParameter(", StringComparison.Ordinal));
        }

        // Map remaining numeric IntegerParameter(k) slots when lower indices were already consumed
        // by <Sheet(...)/> name lookups (e.g. Sheet uses IntegerParameter(1) for item/aetheryte id,
        // leaving only IntegerParameter(2) for the single gil amount in the English text).
        var remainingIntMap = BuildRemainingNumberMap(
            resolved, captures, parameterIndices, level, itemLevel, numbers, numbersAndWords, consumedBySheet)
            ?? preCondIntMap;

        // A Format macro has no text of its own: it renders the value of the
        // expression inside the tag. Replace the whole tag, or the macro strip
        // removes the value along with the tag.
        var missingValue = false;
        resolved = FormattedValue.Replace(resolved, match =>
        {
            if (!int.TryParse(match.Groups[1].Value, out var index))
                return match.Value;

            if (TryGetFormattedNumber(index, captures, parameterIndices, numbers, numbersAndWords, remainingIntMap, out var formatted))
                return formatted;

            missingValue = true;
            return match.Value;
        });

        if (missingValue)
            return string.Empty;

        if (parameterIndices is not null && captures is not null)
        {
            var count = Math.Min(parameterIndices.Count, captures.Count);
            for (var i = 0; i < count; i++)
            {
                var index = parameterIndices[i];
                if (index <= 0)
                    continue;

                var captured = captures[i];
                if (captured.Length > 0)
                    resolved = resolved.Replace($"StringParameter({index})", captured, StringComparison.Ordinal);

                if (TryParseNumberToken(captured, out var numberText))
                    resolved = resolved.Replace($"IntegerParameter({index})", numberText, StringComparison.Ordinal);
            }
        }

        if (level.Length > 0)
            resolved = QuestBattleLevel.Replace(resolved, level);
        if (questName.Length > 0)
            resolved = resolved.Replace("StringParameter(1)", questName, StringComparison.Ordinal);
        if (level.Length > 0)
            resolved = resolved.Replace("IntegerParameter(2)", level, StringComparison.Ordinal);
        if (itemLevel.Length > 0)
            resolved = resolved.Replace("IntegerParameter(3)", itemLevel, StringComparison.Ordinal);

        if (remainingIntMap is not null)
        {
            foreach (var (paramIndex, value) in remainingIntMap)
                resolved = resolved.Replace($"IntegerParameter({paramIndex})", value, StringComparison.Ordinal);
        }

        for (var i = 0; i < numbers.Count; i++)
            resolved = resolved.Replace($"IntegerParameter({i + 1})", numbers[i], StringComparison.Ordinal);

        // When English spelled out small numbers as words ("one".."twelve") and has no digit
        // tokens at all, use them for IntegerParameter slots. Never mix positions from both lists:
        // an English pronoun/compound like "one-time" before a digit would shift indices and
        // duplicate the digit into a missing parameter.
        if (numbers.Count == 0 && resolved.Contains("IntegerParameter(", StringComparison.Ordinal))
        {
            for (var i = 0; i < numbersAndWords.Count; i++)
                resolved = resolved.Replace($"IntegerParameter({i + 1})", numbersAndWords[i], StringComparison.Ordinal);
        }

        resolved = Regex.Replace(resolved, @"IntegerParameter(\d+)", string.Empty);

        // If a required parameter could not be filled, do not show a broken
        // Chinese prompt. Leaving the original English is safer.
        if (resolved.Contains("IntegerParameter(", StringComparison.Ordinal)
            || resolved.Contains("StringParameter(", StringComparison.Ordinal)
            || resolved.Contains("PlayerParameter(", StringComparison.Ordinal)
            || resolved.Contains("TopLevelParameter(", StringComparison.Ordinal)
            || resolved.Contains("<Sheet(", StringComparison.OrdinalIgnoreCase)
            || resolved.Contains("<Switch(", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        // Private-use characters are UI icons, not text. The English client font
        // does not draw them.
        resolved = PrivateUseCharacter.Replace(resolved, string.Empty);

        return MacroNormalizer.CleanForDisplay(resolved);
    }

    private static List<int> CollectRemainingIntegerParameterIndices(string text)
    {
        var seen = new HashSet<int>();
        foreach (System.Text.RegularExpressions.Match match in IntegerParamRef.Matches(text))
        {
            if (int.TryParse(match.Groups[1].Value, out var index) && index > 0)
                seen.Add(index);
        }

        var sorted = new List<int>(seen);
        sorted.Sort();
        return sorted;
    }

    private static Dictionary<int, string>? BuildRemainingNumberMap(
        string resolved,
        IReadOnlyList<string>? captures,
        IReadOnlyList<int>? parameterIndices,
        string level,
        string itemLevel,
        List<string> numbers,
        List<string> numbersAndWords,
        HashSet<int> consumedBySheet)
    {
        // Only remap remaining IntegerParameter(k) slots when a resolved <Sheet(...)/> tag
        // actually consumed an earlier IntegerParameter index; never guess for unconsumed gaps
        // or reuse digits already claimed by Level / Item level.
        if (consumedBySheet.Count == 0
            || level.Length > 0
            || itemLevel.Length > 0
            || !resolved.Contains("IntegerParameter(", StringComparison.Ordinal))
        {
            return null;
        }

        var remaining = CollectRemainingIntegerParameterIndices(resolved);
        if (remaining.Count == 0)
            return null;

        // Exclude indices already supplied explicitly by parameterIndices.
        if (parameterIndices is not null && captures is not null)
        {
            var count = Math.Min(parameterIndices.Count, captures.Count);
            for (var i = 0; i < count; i++)
            {
                if (parameterIndices[i] > 0 && TryParseNumberToken(captures[i], out _))
                    remaining.Remove(parameterIndices[i]);
            }
        }

        if (remaining.Count == 0)
            return null;

        List<string>? source = null;
        if (remaining.Count == numbers.Count)
            source = numbers;
        else if (numbers.Count == 0 && remaining.Count == numbersAndWords.Count)
            source = numbersAndWords;

        if (source is null)
            return null;

        var map = new Dictionary<int, string>(remaining.Count);
        for (var i = 0; i < remaining.Count; i++)
            map[remaining[i]] = source[i];

        return map;
    }

    private static bool TryGetFormattedNumber(
        int index,
        IReadOnlyList<string>? captures,
        IReadOnlyList<int>? parameterIndices,
        List<string> numbers,
        List<string> numbersAndWords,
        Dictionary<int, string>? remainingIntMap,
        out string value)
    {
        value = string.Empty;
        if (index <= 0)
            return false;

        if (parameterIndices is not null && captures is not null)
        {
            var count = Math.Min(parameterIndices.Count, captures.Count);
            for (var i = 0; i < count; i++)
            {
                if (parameterIndices[i] == index)
                {
                    var trimmed = captures[i].Trim();
                    if (trimmed.Length > 0)
                    {
                        value = TryParseNumberWord(trimmed, out var wordNum) ? wordNum : trimmed;
                        return true;
                    }
                }
            }
        }

        if (remainingIntMap is not null && remainingIntMap.TryGetValue(index, out var mapped))
        {
            value = mapped;
            return true;
        }

        if (index <= numbers.Count)
        {
            value = numbers[index - 1];
            return true;
        }

        if (numbers.Count == 0 && index <= numbersAndWords.Count)
        {
            value = numbersAndWords[index - 1];
            return true;
        }

        return false;
    }

    private static List<string> ExtractNumbersAndWords(string text)
    {
        var result = new List<string>();
        foreach (System.Text.RegularExpressions.Match match in EnglishNumbersOrWords.Matches(text))
        {
            if (TryParseNumberWord(match.Value, out var wordDigit))
                result.Add(wordDigit);
            else
                result.Add(match.Value);
        }

        return result;
    }

    private static bool TryParseNumberToken(string text, out string numeric)
    {
        var digits = EnglishDigits.Match(text);
        if (digits.Success)
        {
            numeric = digits.Value;
            return true;
        }

        if (TryParseNumberWord(text.Trim(), out numeric))
            return true;

        numeric = string.Empty;
        return false;
    }

    private static bool TryParseNumberWord(string word, out string numeric)
    {
        numeric = word.ToLowerInvariant() switch
        {
            "zero" => "0",
            "one" => "1",
            "two" => "2",
            "three" => "3",
            "four" => "4",
            "five" => "5",
            "six" => "6",
            "seven" => "7",
            "eight" => "8",
            "nine" => "9",
            "ten" => "10",
            "eleven" => "11",
            "twelve" => "12",
            _ => string.Empty,
        };
        return numeric.Length > 0;
    }

    private static Dictionary<int, int> CollectKnownIntegerParameters(
        IReadOnlyList<string>? captures,
        IReadOnlyList<int>? parameterIndices,
        string level,
        string itemLevel,
        List<string> numbers,
        List<string> numbersAndWords,
        List<int> remainingIndices,
        HashSet<int> consumedBySheet)
    {
        var values = new Dictionary<int, int>();

        if (parameterIndices is not null && captures is not null)
        {
            var count = Math.Min(parameterIndices.Count, captures.Count);
            for (var i = 0; i < count; i++)
            {
                var idx = parameterIndices[i];
                if (idx <= 0)
                    continue;

                if (TryParseNumberToken(captures[i], out var text)
                    && int.TryParse(text.Replace(",", string.Empty, StringComparison.Ordinal), out var parsed))
                {
                    values[idx] = parsed;
                }
            }
        }

        if (level.Length > 0 && int.TryParse(level, out var parsedLevel))
            values.TryAdd(2, parsedLevel);
        if (itemLevel.Length > 0 && int.TryParse(itemLevel, out var parsedItemLevel))
            values.TryAdd(3, parsedItemLevel);

        // When lower indices were consumed by <Sheet(...)/> lookups and the remaining slot count
        // matches the extracted numbers exactly, bind them to those exact remaining indices first.
        var canRemap = consumedBySheet.Count > 0 && level.Length == 0 && itemLevel.Length == 0;
        if (canRemap && remainingIndices.Count == numbers.Count && remainingIndices.Count > 0)
        {
            for (var i = 0; i < remainingIndices.Count; i++)
            {
                if (int.TryParse(numbers[i].Replace(",", string.Empty, StringComparison.Ordinal), out var parsed))
                    values.TryAdd(remainingIndices[i], parsed);
            }
        }
        else
        {
            for (var i = 0; i < numbers.Count; i++)
            {
                if (int.TryParse(numbers[i].Replace(",", string.Empty, StringComparison.Ordinal), out var parsed))
                    values.TryAdd(i + 1, parsed);
            }
        }

        if (values.Count == 0)
        {
            if (canRemap && remainingIndices.Count == numbersAndWords.Count && remainingIndices.Count > 0)
            {
                for (var i = 0; i < remainingIndices.Count; i++)
                {
                    if (int.TryParse(numbersAndWords[i].Replace(",", string.Empty, StringComparison.Ordinal), out var parsed))
                        values.TryAdd(remainingIndices[i], parsed);
                }
            }
            else
            {
                for (var i = 0; i < numbersAndWords.Count; i++)
                {
                    if (int.TryParse(numbersAndWords[i].Replace(",", string.Empty, StringComparison.Ordinal), out var parsed))
                        values.TryAdd(i + 1, parsed);
                }
            }
        }

        return values;
    }

    private static HashSet<int> CollectAvailableIntParamIndices(
        IReadOnlyList<string>? captures,
        IReadOnlyList<int>? parameterIndices,
        string level,
        string itemLevel,
        List<string> numbers,
        List<string> numbersAndWords,
        List<int> remainingIndices,
        HashSet<int> consumedBySheet)
    {
        var available = new HashSet<int>();
        if (parameterIndices is not null && captures is not null)
        {
            var count = Math.Min(parameterIndices.Count, captures.Count);
            for (var i = 0; i < count; i++)
            {
                if (parameterIndices[i] > 0 && TryParseNumberToken(captures[i], out _))
                    available.Add(parameterIndices[i]);
            }
        }

        if (level.Length > 0)
            available.Add(2);
        if (itemLevel.Length > 0)
            available.Add(3);

        var canRemap = consumedBySheet.Count > 0 && level.Length == 0 && itemLevel.Length == 0;
        if (canRemap && remainingIndices.Count == numbers.Count && remainingIndices.Count > 0)
        {
            foreach (var index in remainingIndices)
                available.Add(index);
        }
        else if (canRemap && numbers.Count == 0 && remainingIndices.Count == numbersAndWords.Count && remainingIndices.Count > 0)
        {
            foreach (var index in remainingIndices)
                available.Add(index);
        }
        else
        {
            var fallbackCount = numbers.Count > 0 ? numbers.Count : numbersAndWords.Count;
            for (var i = 1; i <= fallbackCount; i++)
                available.Add(i);
        }

        return available;
    }

    private static HashSet<int> CollectAvailableStringParamIndices(
        IReadOnlyList<string>? captures,
        IReadOnlyList<int>? parameterIndices,
        string questName)
    {
        var available = new HashSet<int>();
        if (questName.Length > 0)
            available.Add(1);

        if (parameterIndices is not null && captures is not null)
        {
            var count = Math.Min(parameterIndices.Count, captures.Count);
            for (var i = 0; i < count; i++)
            {
                if (parameterIndices[i] > 0 && !string.IsNullOrWhiteSpace(captures[i]))
                    available.Add(parameterIndices[i]);
            }
        }

        return available;
    }

    private static bool? EvaluateAddonCondition(string condition, Dictionary<int, int> knownInts)
    {
        var trimmed = condition.Trim();
        if (int.TryParse(trimmed, out var literal))
            return literal != 0;

        if (TryReadConditionInt(trimmed, knownInts, out var single))
            return single != 0;

        var match = BinaryCondition.Match(trimmed);
        if (!match.Success)
            return null;

        if (!TryReadConditionInt(match.Groups[2].Value.Trim(), knownInts, out var left)
            || !TryReadConditionInt(match.Groups[3].Value.Trim(), knownInts, out var right))
        {
            return null;
        }

        return match.Groups[1].Value.ToLowerInvariant() switch
        {
            "equal" => left == right,
            "notequal" => left != right,
            "greaterthan" => left > right,
            "greaterthanorequal" => left >= right,
            "lessthan" => left < right,
            "lessthanorequal" => left <= right,
            _ => null,
        };
    }

    private static int? EvaluateAddonSwitch(string expr, Dictionary<int, int> knownInts)
        => TryReadConditionInt(expr.Trim(), knownInts, out var value) ? value : null;

    private static bool TryReadConditionInt(string expr, Dictionary<int, int> knownInts, out int value)
    {
        if (int.TryParse(expr, out value))
            return true;

        if (expr.StartsWith("IntegerParameter(", StringComparison.Ordinal)
            && expr.EndsWith(')')
            && int.TryParse(expr.AsSpan(17, expr.Length - 18), out var index)
            && knownInts.TryGetValue(index, out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool HasMissingParameter(
        string branch,
        HashSet<int> availableIntParams,
        HashSet<int> availableStrParams)
    {
        if (branch.Contains("<Sheet(", StringComparison.OrdinalIgnoreCase)
            || branch.Contains("TopLevelParameter(", StringComparison.Ordinal))
        {
            return true;
        }

        foreach (System.Text.RegularExpressions.Match match in IntegerParamRef.Matches(branch))
        {
            if (!int.TryParse(match.Groups[1].Value, out var index) || !availableIntParams.Contains(index))
                return true;
        }

        var strPos = 0;
        while ((strPos = branch.IndexOf("StringParameter(", strPos, StringComparison.Ordinal)) >= 0)
        {
            var close = branch.IndexOf(')', strPos + 16);
            if (close < 0
                || !int.TryParse(branch.AsSpan(strPos + 16, close - strPos - 16), out var index)
                || !availableStrParams.Contains(index))
            {
                return true;
            }

            strPos = close + 1;
        }

        return false;
    }

    /// <summary>
    /// Fills a name the Chinese row reads from another sheet, including nested sheet lookups such
    /// as <c>&lt;Sheet(PlaceName,&lt;Sheet(Aetheryte,IntegerParameter(1),8)/&gt;,0)/&gt;</c>.
    /// The English line shows the name the game drew, so the store's name lookup translates it. A
    /// name the store does not know keeps the English prompt.
    /// </summary>
    private static string ResolveSheetNames(
        string chinese,
        IReadOnlyList<string>? captures,
        IReadOnlyList<int>? parameterIndices,
        TranslationStore? store,
        HashSet<int> consumedBySheet)
    {
        if (store is null
            || captures is null
            || !chinese.Contains("<Sheet(", StringComparison.OrdinalIgnoreCase))
        {
            return chinese;
        }

        // A capture with a numeric parameter index fills an IntegerParameter slot, so it is
        // not a name unless the capture itself is non-numeric text (e.g. a Head-wrapped class name).
        var used = new bool[captures.Count];
        for (var i = 0; i < captures.Count; i++)
        {
            used[i] = parameterIndices is not null
                      && i < parameterIndices.Count
                      && parameterIndices[i] > 0
                      && IsPureNumericCapture(captures[i]);
        }

        var resolvedByExpr = new Dictionary<string, string>(StringComparer.Ordinal);
        var builder = new StringBuilder(chinese.Length);
        var index = 0;

        while (index < chinese.Length)
        {
            var start = chinese.IndexOf("<Sheet(", index, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                builder.Append(chinese, index, chinese.Length - index);
                break;
            }

            builder.Append(chinese, index, start - index);

            if (!TryFindBalancedSelfClosingTag(chinese, start, out var endExclusive))
            {
                builder.Append(chinese, start, chinese.Length - start);
                break;
            }

            var tag = chinese[start..endExclusive];
            if (resolvedByExpr.TryGetValue(tag, out var cached))
            {
                builder.Append(cached);
                index = endExclusive;
                continue;
            }

            var sheetName = ExtractOuterSheetName(tag);
            string? replacement = null;

            // Prefer a capture whose parameter index matches the IntegerParameter(n) inside this
            // tag when that capture holds a name rather than a number.
            var paramMatch = IntegerParamRef.Match(tag);
            if (paramMatch.Success
                && parameterIndices is not null
                && int.TryParse(paramMatch.Groups[1].Value, out var wantedParam))
            {
                var count = Math.Min(parameterIndices.Count, captures.Count);
                for (var i = 0; i < count; i++)
                {
                    if (used[i] || parameterIndices[i] != wantedParam)
                        continue;

                    if (TryLookupSheetName(store, sheetName, captures[i], out var mapped))
                    {
                        used[i] = true;
                        replacement = mapped;
                        break;
                    }
                }
            }

            if (replacement is null)
            {
                for (var i = 0; i < captures.Count; i++)
                {
                    if (used[i] || string.IsNullOrWhiteSpace(captures[i]))
                        continue;

                    if (TryLookupSheetName(store, sheetName, captures[i], out var mapped))
                    {
                        used[i] = true;
                        replacement = mapped;
                        break;
                    }
                }
            }

            if (replacement is not null)
            {
                foreach (System.Text.RegularExpressions.Match consumed in IntegerParamRef.Matches(tag))
                {
                    if (int.TryParse(consumed.Groups[1].Value, out var consumedIndex) && consumedIndex > 0)
                        consumedBySheet.Add(consumedIndex);
                }

                resolvedByExpr[tag] = replacement;
                builder.Append(replacement);
            }
            else
            {
                builder.Append(tag);
            }

            index = endExclusive;
        }

        return builder.ToString();
    }

    private static bool IsPureNumericCapture(string capture)
    {
        var trimmed = capture.Trim();
        if (trimmed.Length == 0)
            return false;

        var hasDigit = false;
        foreach (var ch in trimmed)
        {
            if (char.IsDigit(ch))
            {
                hasDigit = true;
                continue;
            }

            if (ch is ',' or '.')
                continue;

            return false;
        }

        return hasDigit;
    }

    /// <summary>
    /// Finds the closing <c>/&gt;</c> of a balanced tag starting at <paramref name="start"/>,
    /// handling nested tags such as <c>&lt;Sheet(A,&lt;Sheet(B,1,0)/&gt;,0)/&gt;</c>.
    /// </summary>
    private static bool TryFindBalancedSelfClosingTag(string text, int start, out int endExclusive)
    {
        var depth = 0;
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '<')
            {
                depth++;
            }
            else if (text[i] == '>')
            {
                depth--;
                if (depth == 0)
                {
                    endExclusive = i + 1;
                    return true;
                }
            }
        }

        endExclusive = start;
        return false;
    }

    private static string ExtractOuterSheetName(string tag)
    {
        if (!tag.StartsWith("<Sheet(", StringComparison.OrdinalIgnoreCase))
            return string.Empty;

        var comma = tag.IndexOf(',', 7);
        return comma > 7 ? tag[7..comma].Trim() : string.Empty;
    }

    private static bool TryLookupSheetName(
        TranslationStore store,
        string sheetName,
        string rawCapture,
        out string translated)
    {
        translated = string.Empty;

        // A numeric token (such as "0" from a placeholder CSV or a gil count) is never an entity
        // name; rejecting it prevents <Sheet(Item,...)> from matching Addon label "0".
        if (IsPureNumericCapture(rawCapture))
            return false;

        var cleaned = PrivateUseCharacter.Replace(rawCapture, string.Empty).Trim();
        var baseName = cleaned.Length > 0 ? cleaned : rawCapture;
        if (IsPureNumericCapture(baseName))
            return false;

        var withoutArticle = NormalizeItemName(baseName);
        var singular = withoutArticle.Length > 3
                       && withoutArticle.EndsWith('s')
                       && !withoutArticle.EndsWith("ss", StringComparison.OrdinalIgnoreCase)
            ? withoutArticle[..^1]
            : string.Empty;

        if (string.Equals(sheetName, "Addon", StringComparison.OrdinalIgnoreCase))
        {
            return TryLookupAddonLabelVariants(store, rawCapture, cleaned, withoutArticle, singular, out translated);
        }

        // When the requested sheet is indexed in the store, resolve ONLY within that sheet (and
        // its alias such as Item -> EventItem) so BNpcName/Item collisions never shadow PlaceName,
        // GrandCompany, ClassJob, or ContentFinderCondition.
        if (sheetName.Length > 0 && store.HasNameSheet(sheetName))
        {
            return TryLookupInSheetVariants(store, sheetName, rawCapture, cleaned, withoutArticle, singular, out translated);
        }

        // Unindexed sheet (or minimal test store): fall back across selection entity names,
        // general names, and Addon labels.
        return TryLookupGeneralNameVariants(store, rawCapture, cleaned, withoutArticle, singular, out translated);
    }

    private static bool TryLookupInSheetVariants(
        TranslationStore store,
        string sheetName,
        string rawCapture,
        string cleaned,
        string withoutArticle,
        string singular,
        out string translated)
    {
        if (store.TryGetNameInSheet(sheetName, rawCapture, out translated))
            return true;

        if (cleaned.Length > 0
            && !string.Equals(cleaned, rawCapture, StringComparison.Ordinal)
            && store.TryGetNameInSheet(sheetName, cleaned, out translated))
        {
            return true;
        }

        if (withoutArticle.Length > 0 && store.TryGetNameInSheet(sheetName, withoutArticle, out translated))
            return true;

        if (singular.Length > 0 && store.TryGetNameInSheet(sheetName, singular, out translated))
            return true;

        translated = string.Empty;
        return false;
    }

    private static bool TryLookupAddonLabelVariants(
        TranslationStore store,
        string rawCapture,
        string cleaned,
        string withoutArticle,
        string singular,
        out string translated)
    {
        if (store.TryGetAddonLabel(rawCapture, out translated))
            return true;

        if (cleaned.Length > 0
            && !string.Equals(cleaned, rawCapture, StringComparison.Ordinal)
            && store.TryGetAddonLabel(cleaned, out translated))
        {
            return true;
        }

        if (withoutArticle.Length > 0 && store.TryGetAddonLabel(withoutArticle, out translated))
            return true;

        if (singular.Length > 0 && store.TryGetAddonLabel(singular, out translated))
            return true;

        translated = string.Empty;
        return false;
    }

    private static bool TryLookupGeneralNameVariants(
        TranslationStore store,
        string rawCapture,
        string cleaned,
        string withoutArticle,
        string singular,
        out string translated)
    {
        if (store.TryGetSelectionEntityName(rawCapture, out translated)
            || store.TryGetAddonLabel(rawCapture, out translated))
        {
            return true;
        }

        if (cleaned.Length > 0 && !string.Equals(cleaned, rawCapture, StringComparison.Ordinal))
        {
            if (store.TryGetSelectionEntityName(cleaned, out translated)
                || store.TryGetAddonLabel(cleaned, out translated))
            {
                return true;
            }
        }

        if (withoutArticle.Length > 0
            && (store.TryGetSelectionEntityName(withoutArticle, out translated)
                || store.TryGetAddonLabel(withoutArticle, out translated)))
        {
            return true;
        }

        if (singular.Length > 0
            && (store.TryGetSelectionEntityName(singular, out translated)
                || store.TryGetAddonLabel(singular, out translated)))
        {
            return true;
        }

        translated = string.Empty;
        return false;
    }

    /// <summary>
    /// Fills the date and time values a Chinese Addon row draws from one or more SetTime
    /// macros. Processes each <c>&lt;Time(...)/&gt;</c> segment sequentially so prompts with a
    /// start and end time fill both timestamps accurately. Returns false when a value the row
    /// needs is not in the English line, because a half-filled date reads worse than the English.
    /// </summary>
    private static bool TryResolveTimeValues(
        string chinese,
        string liveEnglish,
        DateTime now,
        out string resolved)
    {
        if (!chinese.Contains("TopLevelParameter(", StringComparison.Ordinal))
        {
            resolved = TimeSetter.Replace(chinese, string.Empty);
            return true;
        }

        var dates = ReadAllDates(liveEnglish, now);
        var clocks = ReadAllClocks(liveEnglish);
        var weekdays = ReadAllWeekdays(liveEnglish);

        var setterMatches = TimeSetter.Matches(chinese);
        if (setterMatches.Count <= 1)
        {
            var stripped = TimeSetter.Replace(chinese, string.Empty);
            var date = dates.Count > 0 ? dates[0] : (DateTime?)null;
            var clock = clocks.Count > 0 ? clocks[0] : ((int, int, int)?)null;
            var weekday = weekdays.Count > 0 ? weekdays[0] : (int?)null;
            return TryResolveTimeSegment(stripped, date, clock, weekday, out resolved);
        }

        var builder = new StringBuilder(chinese.Length);
        var pos = 0;
        var segmentIndex = -1;

        for (var i = 0; i <= setterMatches.Count; i++)
        {
            var segEnd = i < setterMatches.Count ? setterMatches[i].Index : chinese.Length;
            var segment = chinese[pos..segEnd];

            if (segment.Contains("TopLevelParameter(", StringComparison.Ordinal))
            {
                var idx = Math.Max(0, segmentIndex);
                // Reuse the single date only for same-day multi-clock ranges ("8/27 10:00 - 12:00").
                // Never duplicate a missing clock or weekday onto a later timestamp segment.
                DateTime? date = idx < dates.Count
                    ? dates[idx]
                    : dates.Count == 1 && clocks.Count > 1 ? dates[0] : null;
                (int Hour, int Minute, int Second)? clock = idx < clocks.Count ? clocks[idx] : null;
                int? weekday = idx < weekdays.Count ? weekdays[idx] : null;
                if (!TryResolveTimeSegment(segment, date, clock, weekday, out var resolvedSegment))
                {
                    resolved = chinese;
                    return false;
                }

                builder.Append(resolvedSegment);
            }
            else
            {
                builder.Append(segment);
            }

            if (i < setterMatches.Count)
            {
                pos = setterMatches[i].Index + setterMatches[i].Length;
                segmentIndex++;
            }
        }

        resolved = builder.ToString();
        return true;
    }

    private static bool TryResolveTimeSegment(
        string segment,
        DateTime? date,
        (int Hour, int Minute, int Second)? clock,
        int? weekday,
        out string resolved)
    {
        var missing = false;
        resolved = TimeValue.Replace(segment, match =>
        {
            var value = ReadTopLevelValue(match.Groups[2].Value, date, clock, weekday);
            if (value is null)
            {
                missing = true;
                return match.Value;
            }

            return string.Equals(match.Groups[1].Value, "TwoDigitValue", StringComparison.OrdinalIgnoreCase)
                ? value.PadLeft(2, '0')
                : value;
        });

        if (missing)
            return false;

        // Also substitute bare TopLevelParameter(n) inside <Switch(TopLevelParameter(220))> or <If(...)>.
        if (resolved.Contains("TopLevelParameter(", StringComparison.Ordinal))
        {
            resolved = BareTopLevelParameter.Replace(resolved, match =>
            {
                var value = ReadTopLevelValue(match.Groups[1].Value, date, clock, weekday);
                if (value is null)
                {
                    missing = true;
                    return match.Value;
                }

                return value;
            });
        }

        return !missing;
    }

    /// <summary>
    /// Reads all dates the game drew in the live line, in order. The year is often left out.
    /// The prompt names a time close to now, so a month and day that have already passed belong
    /// to next year.
    /// </summary>
    private static List<DateTime> ReadAllDates(string text, DateTime now)
    {
        var result = new List<DateTime>(2);

        foreach (System.Text.RegularExpressions.Match japanese in JapaneseDate.Matches(text))
        {
            var hasYear = japanese.Groups[1].Success;
            var year = hasYear ? int.Parse(japanese.Groups[1].Value) : now.Year;
            var built = BuildDate(
                year,
                int.Parse(japanese.Groups[2].Value),
                int.Parse(japanese.Groups[3].Value),
                hasYear,
                now);
            if (built.HasValue)
                result.Add(built.Value);
        }

        if (result.Count > 0)
            return result;

        foreach (System.Text.RegularExpressions.Match match in NumericDate.Matches(text))
        {
            int numericYear;
            int first;
            int second;
            bool numericHasYear;
            var yearFirst = match.Groups[1].Success;

            if (yearFirst)
            {
                // Year first, as in 2026/8/27, 2026-08-27, or 2026.08.27.
                numericYear = int.Parse(match.Groups[1].Value);
                first = int.Parse(match.Groups[3].Value);
                second = int.Parse(match.Groups[4].Value);
                numericHasYear = true;
            }
            else if (match.Groups[5].Success)
            {
                // Slash date: 8/27, 27/8, 8/27/2026, or 8/27/26.
                first = int.Parse(match.Groups[5].Value);
                second = int.Parse(match.Groups[6].Value);
                numericHasYear = match.Groups[7].Success;
                numericYear = numericHasYear ? int.Parse(match.Groups[7].Value) : now.Year;
                if (numericHasYear && numericYear < 100)
                    numericYear += 2000;
            }
            else
            {
                // 3-part dot or hyphen date with 4-digit year: 27.08.2026 or 08-27-2026.
                first = int.Parse(match.Groups[8].Value);
                second = int.Parse(match.Groups[10].Value);
                numericYear = int.Parse(match.Groups[11].Value);
                numericHasYear = true;
            }

            // The English client writes the month first. A number above 12 can only
            // be a day, so a client that writes the day first still reads right.
            var month = first;
            var day = second;
            if (!yearFirst && first > 12)
            {
                month = second;
                day = first;
            }

            var built = BuildDate(numericYear, month, day, numericHasYear, now);
            if (built.HasValue)
                result.Add(built.Value);
        }

        return result;
    }

    private static DateTime? BuildDate(int year, int month, int day, bool hasYear, DateTime now)
    {
        if (year is < 1900 or > 2100 || month is < 1 or > 12 || day is < 1 or > 31)
            return null;

        if (day > DateTime.DaysInMonth(year, month))
            return null;

        var date = new DateTime(year, month, day);
        if (!hasYear && date < now.Date)
            date = date.AddYears(1);

        return date;
    }

    /// <summary>Reads all clock times the game drew in the live line, in order.</summary>
    private static List<(int Hour, int Minute, int Second)> ReadAllClocks(string text)
    {
        var result = new List<(int Hour, int Minute, int Second)>(2);

        foreach (System.Text.RegularExpressions.Match match in ClockValue.Matches(text))
        {
            int hour;
            int minute;
            int second;
            bool morning;
            bool afternoon;

            if (match.Groups[7].Success)
            {
                // Minute-less AM/PM clock such as "9 p.m." or "5 a.m.".
                hour = int.Parse(match.Groups[7].Value);
                minute = 0;
                second = 0;
                var meridiem = char.ToLowerInvariant(match.Groups[8].Value[0]);
                morning = meridiem == 'a';
                afternoon = meridiem == 'p';
            }
            else
            {
                hour = int.Parse(match.Groups[2].Value);
                minute = match.Groups[3].Success
                    ? int.Parse(match.Groups[3].Value)
                    : match.Groups[5].Success ? int.Parse(match.Groups[5].Value) : 0;
                second = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 0;

                morning = string.Equals(match.Groups[1].Value, "午前", StringComparison.Ordinal)
                          || (match.Groups[6].Success
                              && char.ToLowerInvariant(match.Groups[6].Value[0]) == 'a');
                afternoon = string.Equals(match.Groups[1].Value, "午後", StringComparison.Ordinal)
                            || (match.Groups[6].Success
                                && char.ToLowerInvariant(match.Groups[6].Value[0]) == 'p');
            }

            if (morning)
                hour %= 12;
            else if (afternoon)
                hour = (hour % 12) + 12;

            if (hour > 23 || minute > 59 || second > 59)
                continue;

            result.Add((hour, minute, second));
        }

        return result;
    }

    private static List<int> ReadAllWeekdays(string text)
    {
        var result = new List<int>(2);
        foreach (System.Text.RegularExpressions.Match match in EnglishWeekday.Matches(text))
        {
            var day = match.Groups[1].Value.ToLowerInvariant() switch
            {
                "sunday" => 1,
                "monday" => 2,
                "tuesday" => 3,
                "wednesday" => 4,
                "thursday" => 5,
                "friday" => 6,
                "saturday" => 7,
                _ => 0,
            };

            if (day > 0)
                result.Add(day);
        }

        return result;
    }

    /// <summary>
    /// Reads one date or clock value by its TopLevelParameter index. The SetTime
    /// macro sets 222 year, 221 month, 220 weekday, 219 day, 218 hour, 217 minute,
    /// 216 second and 215 millisecond.
    /// </summary>
    private static string? ReadTopLevelValue(
        string indexText,
        DateTime? date,
        (int Hour, int Minute, int Second)? clock,
        int? weekday)
    {
        if (!int.TryParse(indexText, out var index))
            return null;

        if (index is 215 or 216 or 217 or 218)
        {
            if (clock is not { } clockTime)
                return null;

            return index switch
            {
                215 => "0",
                216 => clockTime.Second.ToString(),
                217 => clockTime.Minute.ToString(),
                _ => clockTime.Hour.ToString(),
            };
        }

        if (index == 220 && date is null && weekday is { } parsedWeekday)
            return parsedWeekday.ToString();

        if (date is not { } parsedDate)
            return null;

        return index switch
        {
            219 => parsedDate.Day.ToString(),
            220 => ((int)parsedDate.DayOfWeek + 1).ToString(),
            221 => parsedDate.Month.ToString(),
            222 => parsedDate.Year.ToString(),
            _ => null,
        };
    }

    private static string ResolveItemMacros(
        string chinese,
        string liveEnglish,
        IReadOnlyList<string>? captures,
        TranslationStore? store)
    {
        if (!chinese.Contains("Sheet(Item,IntegerParameter(", StringComparison.Ordinal))
            return chinese;

        // Addon row 6413: "Prepare the bed with <item> and <item>?"
        var match = Regex.Match(liveEnglish, @"^Prepare the bed with (.+) and (.+)\?$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!match.Success)
            return chinese;

        var first = NormalizeItemName(match.Groups[1].Value);
        var second = NormalizeItemName(match.Groups[2].Value);

        if (store is not null)
        {
            if (store.TryGetName(first, out var firstChinese))
                first = firstChinese;
            if (store.TryGetName(second, out var secondChinese))
                second = secondChinese;
        }

        chinese = Regex.Replace(chinese, @"<Sheet\(Item,IntegerParameter\(1\),0\)\s*/>", first);
        return Regex.Replace(chinese, @"<Sheet\(Item,IntegerParameter\(2\),0\)\s*/>", second);
    }

    private static string NormalizeItemName(string name)
    {
        var normalized = MacroNormalizer.NormalizeKey(name);

        if (normalized.StartsWith("an ", StringComparison.OrdinalIgnoreCase))
            return normalized[3..];

        if (normalized.StartsWith("a ", StringComparison.OrdinalIgnoreCase))
            return normalized[2..];

        if (normalized.StartsWith("the ", StringComparison.OrdinalIgnoreCase))
            return normalized[4..];

        return normalized;
    }
}
