using System.Globalization;
using Dalamud.Game.Text.Evaluator;
using Lumina.Text.Expressions;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;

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
}
