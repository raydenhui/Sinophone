using System.Globalization;
using System.Text;

namespace Sinophone.NativeUi;

public readonly record struct PlayerParameterContext(
    byte ClassJobId,
    int ActualLevel,
    int EffectiveLevel);

/// <summary>
/// Evaluates <c>&lt;If(...)&gt;</c> conditional expressions in raw <c>ActionTransient</c>
/// descriptions against the live player job and level parameters so tooltips show the active
/// branch instead of staying English.
/// </summary>
public static class ActionDescriptionEvaluator
{
    private enum IfTokenKind
    {
        OpenIf,
        Else,
        CloseIf,
    }

    public static string? TryEvaluateAuto(string rawDescription, PlayerParameterContext context)
    {
        if (string.IsNullOrEmpty(rawDescription))
            return rawDescription;

        var isLuminaMacro = rawDescription.Contains("<if([", StringComparison.OrdinalIgnoreCase)
                            || rawDescription.Contains("<switch(", StringComparison.OrdinalIgnoreCase)
                            || (rawDescription.Contains("<if(", StringComparison.Ordinal)
                                && !rawDescription.Contains("</If>", StringComparison.OrdinalIgnoreCase));
        return isLuminaMacro
            ? TryEvaluateLumina(rawDescription, context)
            : TryEvaluate(rawDescription, context);
    }

    public static string? TryEvaluate(string rawDescription, PlayerParameterContext context)
    {
        if (string.IsNullOrEmpty(rawDescription)
            || !rawDescription.Contains("<If(", StringComparison.OrdinalIgnoreCase))
        {
            return rawDescription;
        }

        var builder = new StringBuilder(rawDescription.Length);
        return EvaluateSpan(rawDescription.AsSpan(), context, builder) ? builder.ToString() : null;
    }

    private static bool EvaluateSpan(ReadOnlySpan<char> input, PlayerParameterContext context, StringBuilder output)
    {
        var pos = 0;
        while (pos < input.Length)
        {
            var remaining = input[pos..];
            var ifRel = remaining.IndexOf("<If(".AsSpan(), StringComparison.OrdinalIgnoreCase);
            if (ifRel < 0)
            {
                output.Append(remaining);
                return true;
            }

            if (ifRel > 0)
                output.Append(remaining[..ifRel]);

            var condStart = pos + ifRel + 4;
            if (!TryReadCondition(input, condStart, out var condEndAfterGt, out var condition))
                return false;

            var matched = EvaluateCondition(condition, context);
            if (matched is null)
                return false;

            if (!TrySplitBranches(input, condEndAfterGt, out var trueBranch, out var falseBranch, out var endAfterClose))
                return false;

            var selected = matched.Value ? trueBranch : falseBranch;
            if (!EvaluateSpan(selected, context, output))
                return false;

            pos = endAfterClose;
        }

        return true;
    }

    private static bool TryReadCondition(
        ReadOnlySpan<char> input,
        int condStart,
        out int afterCloseGt,
        out ReadOnlySpan<char> condition)
    {
        afterCloseGt = 0;
        condition = default;
        var depth = 1;
        for (var i = condStart; i < input.Length; i++)
        {
            var c = input[i];
            if (c == '(')
                depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0)
                {
                    if (i + 1 >= input.Length || input[i + 1] != '>')
                        return false;

                    condition = input[condStart..i];
                    afterCloseGt = i + 2;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TrySplitBranches(
        ReadOnlySpan<char> input,
        int bodyStart,
        out ReadOnlySpan<char> trueBranch,
        out ReadOnlySpan<char> falseBranch,
        out int afterClose)
    {
        trueBranch = default;
        falseBranch = default;
        afterClose = 0;

        var depth = 0;
        var elsePos = -1;
        var i = bodyStart;
        while (i < input.Length)
        {
            var rem = input[i..];
            var nextIf = rem.IndexOf("<If(".AsSpan(), StringComparison.OrdinalIgnoreCase);
            var nextElse = rem.IndexOf("<Else/>".AsSpan(), StringComparison.OrdinalIgnoreCase);
            var nextEnd = rem.IndexOf("</If>".AsSpan(), StringComparison.OrdinalIgnoreCase);

            if (nextEnd < 0)
                return false;

            var minRel = nextEnd;
            var tokenKind = IfTokenKind.CloseIf;
            if (nextIf >= 0 && nextIf < minRel)
            {
                minRel = nextIf;
                tokenKind = IfTokenKind.OpenIf;
            }

            if (nextElse >= 0 && nextElse < minRel)
            {
                minRel = nextElse;
                tokenKind = IfTokenKind.Else;
            }

            if (tokenKind == IfTokenKind.OpenIf)
            {
                depth++;
                i += minRel + 4;
            }
            else if (tokenKind == IfTokenKind.Else)
            {
                if (depth == 0 && elsePos < 0)
                    elsePos = i + minRel;
                i += minRel + 7;
            }
            else
            {
                if (depth == 0)
                {
                    var closeStart = i + minRel;
                    if (elsePos >= 0)
                    {
                        trueBranch = input[bodyStart..elsePos];
                        falseBranch = input[(elsePos + 7)..closeStart];
                    }
                    else
                    {
                        trueBranch = input[bodyStart..closeStart];
                        falseBranch = ReadOnlySpan<char>.Empty;
                    }

                    afterClose = closeStart + 5;
                    return true;
                }

                depth--;
                i += minRel + 5;
            }
        }

        return false;
    }

    private static bool? EvaluateCondition(ReadOnlySpan<char> condition, PlayerParameterContext context)
    {
        condition = condition.Trim();
        var openParen = condition.IndexOf('(');
        if (openParen <= 0 || !condition.EndsWith(")"))
            return null;

        var op = condition[..openParen].Trim();
        var args = condition[(openParen + 1)..^1];

        var comma = args.LastIndexOf(',');
        if (comma <= 0)
            return null;

        var leftText = args[..comma].Trim();
        var rightText = args[(comma + 1)..].Trim();

        if (!TryReadXmlOperand(leftText, context, out var leftVal)
            || !TryReadXmlOperand(rightText, context, out var rightVal))
        {
            return null;
        }

        if (op.Equals("Equal", StringComparison.OrdinalIgnoreCase))
            return leftVal == rightVal;
        if (op.Equals("NotEqual", StringComparison.OrdinalIgnoreCase))
            return leftVal != rightVal;
        if (op.Equals("GreaterThanOrEqualTo", StringComparison.OrdinalIgnoreCase)
            || op.Equals("GreaterThanOrEqual", StringComparison.OrdinalIgnoreCase))
            return leftVal >= rightVal;
        if (op.Equals("GreaterThan", StringComparison.OrdinalIgnoreCase))
            return leftVal > rightVal;
        if (op.Equals("LessThanOrEqualTo", StringComparison.OrdinalIgnoreCase)
            || op.Equals("LessThanOrEqual", StringComparison.OrdinalIgnoreCase))
            return leftVal <= rightVal;
        if (op.Equals("LessThan", StringComparison.OrdinalIgnoreCase))
            return leftVal < rightVal;

        return null;
    }

    public static string? TryEvaluateLumina(string macroString, PlayerParameterContext context)
    {
        if (string.IsNullOrEmpty(macroString)
            || (!macroString.Contains("<if(", StringComparison.OrdinalIgnoreCase)
                && !macroString.Contains("<switch(", StringComparison.OrdinalIgnoreCase)))
        {
            return macroString;
        }

        var builder = new StringBuilder(macroString.Length);
        return EvaluateLuminaSpan(macroString.AsSpan(), context, builder) ? builder.ToString() : null;
    }

    private static bool EvaluateLuminaSpan(ReadOnlySpan<char> input, PlayerParameterContext context, StringBuilder output)
    {
        var pos = 0;
        while (pos < input.Length)
        {
            var remaining = input[pos..];
            var ifRel = remaining.IndexOf("<if(".AsSpan(), StringComparison.OrdinalIgnoreCase);
            var switchRel = remaining.IndexOf("<switch(".AsSpan(), StringComparison.OrdinalIgnoreCase);

            var tagRel = -1;
            var isSwitch = false;
            if (ifRel >= 0 && (switchRel < 0 || ifRel < switchRel))
            {
                tagRel = ifRel;
            }
            else if (switchRel >= 0)
            {
                tagRel = switchRel;
                isSwitch = true;
            }

            if (tagRel < 0)
            {
                output.Append(remaining);
                return true;
            }

            if (tagRel > 0)
                output.Append(remaining[..tagRel]);

            var bodyStart = pos + tagRel + (isSwitch ? 8 : 4);
            if (!TryFindMatchingTagParenClose(input, bodyStart, out var closeParenIdx)
                || closeParenIdx + 1 >= input.Length
                || input[closeParenIdx + 1] != '>')
            {
                return false;
            }

            var args = input[bodyStart..closeParenIdx];
            if (isSwitch)
            {
                if (!TrySelectLuminaSwitchBranch(args, context, out var switchSelected)
                    || !EvaluateLuminaSpan(switchSelected, context, output))
                {
                    return false;
                }
            }
            else
            {
                if (!TrySplitLuminaIfArgs(args, out var cond, out var trueBranch, out var falseBranch))
                    return false;

                var matched = EvaluateLuminaCondition(cond, context);
                if (matched is null)
                    return false;

                var selected = matched.Value ? trueBranch : falseBranch;
                if (!EvaluateLuminaSpan(selected, context, output))
                    return false;
            }

            pos = closeParenIdx + 2;
        }

        return true;
    }

    private static bool TrySelectLuminaSwitchBranch(
        ReadOnlySpan<char> args,
        PlayerParameterContext context,
        out ReadOnlySpan<char> selected)
    {
        selected = default;
        var parenDepth = 0;
        var bracketDepth = 0;
        var angleDepth = 0;
        var segmentStart = 0;
        var partIndex = 0;
        var selectorValue = -1;
        var found = false;

        for (var i = 0; i <= args.Length; i++)
        {
            if (i < args.Length && args[i] == '\\')
            {
                i++;
                continue;
            }

            var atEnd = i == args.Length;
            if (!atEnd)
            {
                switch (args[i])
                {
                    case '(':
                        parenDepth++;
                        continue;
                    case ')':
                        if (parenDepth == 0)
                            return false;
                        parenDepth--;
                        continue;
                    case '[':
                        bracketDepth++;
                        continue;
                    case ']':
                        if (bracketDepth == 0)
                            return false;
                        bracketDepth--;
                        continue;
                    case '<' when bracketDepth == 0:
                        angleDepth++;
                        continue;
                    case '>' when bracketDepth == 0:
                        if (angleDepth > 0)
                            angleDepth--;
                        continue;
                    case ',' when parenDepth == 0 && bracketDepth == 0 && angleDepth == 0:
                        break;
                    default:
                        continue;
                }
            }
            else if (parenDepth != 0 || bracketDepth != 0 || angleDepth != 0)
            {
                return false;
            }

            var part = args[segmentStart..i];
            if (partIndex == 0)
            {
                var selectorSpan = part.Trim();
                if (selectorSpan.Length >= 2 && selectorSpan[0] == '[' && selectorSpan[^1] == ']')
                    selectorSpan = selectorSpan[1..^1].Trim();

                if (!TryReadLuminaOperand(selectorSpan, context, out selectorValue) || selectorValue < 1)
                    return false;
            }
            else if (partIndex == selectorValue)
            {
                selected = part;
                found = true;
            }

            partIndex++;
            segmentStart = i + 1;
        }

        return partIndex >= 2 && found;
    }

    private static bool TryFindMatchingTagParenClose(ReadOnlySpan<char> input, int start, out int closeIdx)
    {
        var depth = 1;
        for (var i = start; i < input.Length; i++)
        {
            if (input[i] == '\\')
            {
                i++;
                continue;
            }

            if (input[i] == '(')
                depth++;
            else if (input[i] == ')')
            {
                depth--;
                if (depth == 0)
                {
                    closeIdx = i;
                    return true;
                }
            }
        }

        closeIdx = -1;
        return false;
    }

    private static bool TrySplitLuminaIfArgs(
        ReadOnlySpan<char> args,
        out ReadOnlySpan<char> cond,
        out ReadOnlySpan<char> trueBranch,
        out ReadOnlySpan<char> falseBranch)
    {
        cond = default;
        trueBranch = default;
        falseBranch = default;

        var firstComma = -1;
        var secondComma = -1;
        var parenDepth = 0;
        var bracketDepth = 0;
        var angleDepth = 0;

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == '\\')
            {
                i++;
                continue;
            }

            switch (args[i])
            {
                case '(':
                    parenDepth++;
                    break;
                case ')':
                    if (parenDepth > 0)
                        parenDepth--;
                    else
                        return false;
                    break;
                case '[':
                    bracketDepth++;
                    break;
                case ']':
                    if (bracketDepth > 0)
                        bracketDepth--;
                    else
                        return false;
                    break;
                case '<' when bracketDepth == 0:
                    angleDepth++;
                    break;
                case '>' when bracketDepth == 0:
                    if (angleDepth > 0)
                        angleDepth--;
                    break;
                case ',' when parenDepth == 0 && bracketDepth == 0 && angleDepth == 0:
                    if (firstComma < 0)
                        firstComma = i;
                    else if (secondComma < 0)
                        secondComma = i;
                    else
                        return false;
                    break;
            }
        }

        if (firstComma < 0 || parenDepth != 0 || bracketDepth != 0 || angleDepth != 0)
            return false;

        cond = args[..firstComma];
        if (secondComma < 0)
        {
            trueBranch = args[(firstComma + 1)..];
            falseBranch = ReadOnlySpan<char>.Empty;
            return true;
        }

        trueBranch = args[(firstComma + 1)..secondComma];
        falseBranch = args[(secondComma + 1)..];
        return true;
    }

    private static bool? EvaluateLuminaCondition(ReadOnlySpan<char> cond, PlayerParameterContext context)
    {
        cond = cond.Trim();
        if (cond.Length < 4 || cond[0] != '[' || cond[^1] != ']')
            return null;

        var inner = cond[1..^1];
        ReadOnlySpan<string> ops = ["==", "!=", ">=", "<=", ">", "<"];
        string? matchedOp = null;
        var opIndex = -1;
        foreach (var op in ops)
        {
            var idx = inner.IndexOf(op.AsSpan(), StringComparison.Ordinal);
            if (idx > 0)
            {
                matchedOp = op;
                opIndex = idx;
                break;
            }
        }

        if (matchedOp is null)
            return null;

        if (!TryReadLuminaOperand(inner[..opIndex].Trim(), context, out var leftVal)
            || !TryReadLuminaOperand(inner[(opIndex + matchedOp.Length)..].Trim(), context, out var rightVal))
        {
            return null;
        }

        return matchedOp switch
        {
            "==" => leftVal == rightVal,
            "!=" => leftVal != rightVal,
            ">=" => leftVal >= rightVal,
            ">" => leftVal > rightVal,
            "<=" => leftVal <= rightVal,
            "<" => leftVal < rightVal,
            _ => null,
        };
    }

    private static bool TryReadXmlOperand(ReadOnlySpan<char> expr, PlayerParameterContext context, out int value)
        => TryReadParameter(expr, context, out value)
           || int.TryParse(expr, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static bool TryReadLuminaOperand(ReadOnlySpan<char> expr, PlayerParameterContext context, out int value)
    {
        value = 0;
        if (expr.StartsWith("gnum", StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(expr[4..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var paramId)
                   && TryGetContextParameter(paramId, context, out value);
        }

        return int.TryParse(expr, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryReadParameter(ReadOnlySpan<char> expr, PlayerParameterContext context, out int value)
    {
        value = 0;
        const string prefix = "PlayerParameter(";
        if (!expr.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !expr.EndsWith(")"))
            return false;

        var idSpan = expr[prefix.Length..^1].Trim();
        return int.TryParse(idSpan, CultureInfo.InvariantCulture, out var id)
               && TryGetContextParameter(id, context, out value);
    }

    private static bool TryGetContextParameter(int id, PlayerParameterContext context, out int value)
    {
        value = 0;
        switch (id)
        {
            case 68:
                value = context.ClassJobId;
                return true;
            case 69:
                value = context.ActualLevel;
                return true;
            case 72:
                value = context.EffectiveLevel;
                return true;
            default:
                return false;
        }
    }
}
