using System.Globalization;
using Dalamud.Game.Text.Evaluator;
using Lumina.Text.Expressions;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Diagnostics;

namespace Sinophone.Handlers;

/// <summary>
/// Validates and evaluates Lumina SeString macro templates against captured selection-dialog
/// parameters via <see cref="ISeStringEvaluator"/>, failing open to <see langword="null"/>
/// whenever a template depends on game-time registers, client-locale sheets, or uncaptured locals.
/// </summary>
internal static class AddonTemplateEvaluator
{
    private const int MaxMacroInspectDepth = 32;
    private const int MaxLocalParameterIndex = 256;

    /// <summary>
    /// Evaluates the converted Chinese template with the values captured from the live prompt.
    /// Returns null when the template cannot be safely evaluated here and the caller should fall
    /// back to <see cref="SelectionPromptText.ResolveAddonText"/>.
    /// </summary>
    /// <remarks>
    /// A <c>settime</c>/<c>setresettime</c> or time-placeholder template needs the game's time
    /// registers, which the rendered date does not hold. <c>sheet</c>/<c>noun</c>/<c>fixed</c>/
    /// <c>levelpos</c>/<c>ordinal</c> would read the client's own (English) sheets or locale,
    /// and <c>float</c> divides its raw integer operand whereas captures hold the already-scaled
    /// decimal text. Any referenced <c>lnum</c>/<c>lstr</c> parameter that was not explicitly
    /// captured with a consistent matching type—or any <c>switch</c> local outside its 1-based
    /// case range—also falls back to <see cref="SelectionPromptText.ResolveAddonText"/> rather
    /// than letting default zero/empty locals render the wrong value or branch.
    /// </remarks>
    internal static string? Evaluate(
        ISeStringEvaluator? evaluator,
        string? macroTemplate,
        IReadOnlyList<string>? values,
        IReadOnlyList<int>? indices,
        FailureTrace? trace = null,
        ClientLanguage clientLanguage = ClientLanguage.English,
        IReadOnlyList<int>? integerParameters = null)
    {
        if (evaluator is null || string.IsNullOrEmpty(macroTemplate))
            return null;

        ReadOnlySeString parsed;
        try
        {
            parsed = ReadOnlySeString.FromMacroString(macroTemplate);
        }
        catch (Exception ex)
        {
            trace?.Step("addonTemplate.parse", ex.GetType().Name);
            return null;
        }

        var requiredNumbers = new HashSet<int>();
        var requiredStrings = new HashSet<int>();
        var switchChecks = new List<(int ParamIndex, int CaseCount)>();

        if (!TryInspectMacroSpan(parsed.AsSpan(), requiredNumbers, requiredStrings, switchChecks, 0))
        {
            trace?.Step("addonTemplate.inspect", "unsupported");
            return null;
        }

        if (!TryBuildValidatedLocals(
                values, indices, requiredNumbers, requiredStrings, switchChecks, clientLanguage, integerParameters, out var locals))
        {
            trace?.Step("addonTemplate.locals", "invalid");
            return null;
        }

        try
        {
            var text = evaluator.Evaluate(parsed, locals).ExtractText();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception ex)
        {
            trace?.Step("addonTemplate.eval", ex.GetType().Name);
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
        ClientLanguage clientLanguage,
        IReadOnlyList<int>? integerParameters,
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

        if (highest > MaxLocalParameterIndex)
            return false;

        var hasCaptures = values is not null && indices is not null;
        var hasIntegerParams = integerParameters is not null && integerParameters.Count > 0;
        if (!hasCaptures && (requiredStrings.Count > 0 || !hasIntegerParams))
            return false;

        var count = hasCaptures ? Math.Min(indices!.Count, values!.Count) : 0;
        var maxCapturedIndex = 0;
        if (hasCaptures)
        {
            for (var i = 0; i < count; i++)
            {
                var idx = indices![i];
                if (idx > maxCapturedIndex && idx <= MaxLocalParameterIndex)
                    maxCapturedIndex = idx;
            }
        }

        var maxAvailableIndex = Math.Max(maxCapturedIndex, integerParameters?.Count ?? 0);
        if (highest > maxAvailableIndex)
            return false;

        locals = new SeStringParameter[highest];
        var populated = new bool[highest];

        if (hasCaptures)
        {
            for (var i = 0; i < count; i++)
            {
                var index = indices![i];
                if (index <= 0 || index > locals.Length)
                    continue;

                var isRequiredString = requiredStrings.Contains(index);
                var isRequiredNumber = requiredNumbers.Contains(index);
                if (!isRequiredString && !isRequiredNumber)
                    continue;

                var value = values![i].Trim();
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

                if (!TryParseUnsignedInteger(value, clientLanguage, out var number))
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
        }

        // Fill only numeric slots that text captures left empty; captures always win.
        if (integerParameters is not null)
        {
            foreach (var index in requiredNumbers)
            {
                if (index > 0
                    && index <= locals.Length
                    && !populated[index - 1]
                    && index <= integerParameters.Count
                    && integerParameters[index - 1] >= 0)
                {
                    locals[index - 1] = new SeStringParameter((uint)integerParameters[index - 1]);
                    populated[index - 1] = true;
                }
            }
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
    /// Parses a plain unsigned integer (<c>5</c>, <c>05</c>, <c>2000</c>) or a strictly
    /// thousands-grouped unsigned integer (<c>2,000</c>, German <c>2.000</c>, French
    /// <c>2&nbsp;000</c>). Rejects mixed separators, malformed groupings, and non-locale separators.
    /// </summary>
    private static bool TryParseUnsignedInteger(string value, ClientLanguage clientLanguage, out uint number)
    {
        number = 0;
        if (value.Length == 0)
            return false;

        var normalized = AddonTimeParser.NormalizeFullwidthDigits(value);
        char separator = '\0';
        for (var i = 0; i < normalized.Length; i++)
        {
            var ch = normalized[i];
            if (ch is >= '0' and <= '9')
                continue;

            var allowed = ch == ','
                          || (ch == '.' && clientLanguage == ClientLanguage.German)
                          || (ch is '\u00A0' or '\u202F' && clientLanguage == ClientLanguage.French);
            if (!allowed)
                return false;

            if (separator == '\0')
                separator = ch;
            else if (separator != ch)
                return false;
        }

        if (separator == '\0')
            return uint.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out number);

        var sepIndex = normalized.IndexOf(separator);
        if (sepIndex is 0 or > 3)
            return false;

        var pos = sepIndex;
        while (pos < normalized.Length)
        {
            if (normalized[pos] != separator || pos + 3 >= normalized.Length)
                return false;

            if (normalized[pos + 1] is < '0' or > '9'
                || normalized[pos + 2] is < '0' or > '9'
                || normalized[pos + 3] is < '0' or > '9')
            {
                return false;
            }

            pos += 4;
        }

        var numeric = normalized.Replace(separator.ToString(), string.Empty, StringComparison.Ordinal);
        return uint.TryParse(numeric, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }
}
