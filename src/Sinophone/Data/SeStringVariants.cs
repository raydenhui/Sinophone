using System.Text;
using Lumina.Text.Expressions;
using Lumina.Text.Payloads;

namespace Sinophone.Data;

/// <summary>
/// Splits a SeString into the text of each conditional branch.
/// </summary>
/// <remarks>
/// Lumina's <c>ExtractText</c> skips <c>If</c> macros entirely, branches included.
/// A row such as <c>&lt;If(gender)&gt;Sir&lt;Else/&gt;Madam&lt;/If&gt;, hello.</c> became
/// <c>, hello.</c>, which never matched the line the game showed. Each branch is
/// returned as its own string so every possible line gets a key.
/// </remarks>
public static class SeStringVariants
{
    /// <summary>Guard against a pathological row with many nested conditionals.</summary>
    private const int MaxVariants = 16;

    /// <summary>Returns one string per possible branch combination.</summary>
    /// <remarks>
    /// The plain path is the branch extractor too, so a macro is handled the same whether it sits
    /// inside a conditional or not. Lumina's <c>ExtractText</c> drops every macro, including
    /// <c>PcName</c>, which left a sheet line's index key without the player name.
    /// </remarks>
    public static IReadOnlyList<string> Extract(ReadOnlySeString value)
        => ExtractBranches(value.AsSpan());

    private static List<string> ExtractBranches(ReadOnlySeStringSpan span)
    {
        if (span.Data.IsEmpty)
            return [string.Empty];

        if (span.Data.IndexOfAny((byte)0x00, (byte)0x02) < 0)
            return [Encoding.UTF8.GetString(span.Data)];

        var variants = new List<StringBuilder> { new(span.Data.Length) };

        foreach (var payload in span)
        {
            if (payload.Type == ReadOnlySePayloadType.Text)
            {
                AppendText(variants, Encoding.UTF8.GetString(payload.Body));
                continue;
            }

            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            if (payload.MacroCode == MacroCode.If)
            {
                var branches = ExtractIfBranches(payload);
                if (branches is not null)
                {
                    variants = Combine(variants, branches);
                    continue;
                }
            }
            else if (payload.MacroCode == MacroCode.IfPcGender)
            {
                if (payload.TryGetExpression(out var onFemale, out var onMale)
                    && onFemale.TryGetString(out var femaleText)
                    && onMale.TryGetString(out var maleText))
                {
                    var branches = new List<string>(ExtractBranches(femaleText));
                    branches.AddRange(ExtractBranches(maleText));
                    variants = Combine(variants, branches);
                    continue;
                }
            }
            else if (payload.MacroCode == MacroCode.Ruby)
            {
                if (payload.TryGetExpression(out var baseText, out _)
                    && baseText.TryGetString(out var baseSpan))
                {
                    variants = Combine(variants, ExtractBranches(baseSpan));
                    continue;
                }
            }
            else if (payload.MacroCode == MacroCode.Switch)
            {
                // Switch has a condition followed by one string per case. Lumina's
                // ExtractText drops the whole macro, so every case needs its own key.
                var branches = new List<string>();
                var first = true;
                foreach (var expression in payload)
                {
                    if (first)
                    {
                        first = false;
                        continue;
                    }

                    if (expression.TryGetString(out var caseText))
                        branches.AddRange(ExtractBranches(caseText));
                }

                if (branches.Count > 0)
                {
                    variants = Combine(variants, branches);
                    continue;
                }
            }

            AppendText(variants, MacroText(payload));
        }

        var strings = new List<string>(variants.Count);
        for (var i = 0; i < variants.Count; i++)
            strings.Add(variants[i].ToString());

        return strings;
    }

    private static List<string>? ExtractIfBranches(ReadOnlySePayloadSpan payload)
    {
        if (payload.TryGetExpression(out _, out var onTrue, out var onFalse))
        {
            if (onTrue.TryGetString(out var trueText) && onFalse.TryGetString(out var falseText))
            {
                var branches = new List<string>(ExtractBranches(trueText));
                branches.AddRange(ExtractBranches(falseText));
                return branches;
            }

            return null;
        }

        // An If with no false branch is still a valid payload.
        if (payload.TryGetExpression(out _, out var onlyTrue) && onlyTrue.TryGetString(out var text))
            return ExtractBranches(text);

        return null;
    }

    private static List<StringBuilder> Combine(List<StringBuilder> prefixes, List<string> branches)
    {
        if (branches.Count == 1)
        {
            AppendText(prefixes, branches[0]);
            return prefixes;
        }

        var result = new List<StringBuilder>(Math.Min(prefixes.Count * branches.Count, MaxVariants));

        foreach (var prefix in prefixes)
        {
            foreach (var branch in branches)
            {
                if (result.Count >= MaxVariants)
                    return result;

                result.Add(new StringBuilder(prefix.Length + branch.Length).Append(prefix).Append(branch));
            }
        }

        return result;
    }

    private static void AppendText(List<StringBuilder> variants, string text)
    {
        if (text.Length == 0)
            return;

        for (var i = 0; i < variants.Count; i++)
            variants[i].Append(text);
    }

    private static string MacroText(ReadOnlySePayloadSpan payload)
        => payload.MacroCode switch
        {
            MacroCode.NewLine => "\n",
            MacroCode.NonBreakingSpace => "\u00A0",
            MacroCode.Hyphen => "-",
            // The dumps write the player's name as "Player"; the live sheet can use PcName,
            // <string(gstr1)>, <split(<string(gstr1)>, ...)>, or a case wrapper around them.
            // Keep the placeholder so the lookup can put the real name back.
            MacroCode.PcName => MacroNormalizer.SinglePlayerNamePlaceholder,
            MacroCode.String
            or MacroCode.Split
            or MacroCode.Head
            or MacroCode.HeadAll
            or MacroCode.Caps
            or MacroCode.Lower
            or MacroCode.LowerHead => IsPlayerNameMacro(payload)
                ? MacroNormalizer.SinglePlayerNamePlaceholder
                : string.Empty,
            _ => string.Empty,
        };

    private static bool IsPlayerNameMacro(ReadOnlySePayloadSpan payload)
        => payload.MacroCode switch
        {
            MacroCode.PcName => true,
            MacroCode.String => payload.TryGetExpression(out var expr) && IsGlobalString1(expr),
            MacroCode.Split => payload.TryGetExpression(out var sourceExpr, out _, out _)
                               && IsPlayerNameExpression(sourceExpr),
            MacroCode.Head
            or MacroCode.HeadAll
            or MacroCode.Caps
            or MacroCode.Lower
            or MacroCode.LowerHead => payload.TryGetExpression(out var innerExpr)
                                      && IsPlayerNameExpression(innerExpr),
            _ => false,
        };

    private static bool IsPlayerNameExpression(ReadOnlySeExpressionSpan expr)
    {
        if (IsGlobalString1(expr))
            return true;

        if (!expr.TryGetString(out var innerSpan))
            return false;

        foreach (var inner in innerSpan)
        {
            if (inner.Type == ReadOnlySePayloadType.Macro && IsPlayerNameMacro(inner))
                return true;
        }

        return false;
    }

    private static bool IsGlobalString1(ReadOnlySeExpressionSpan expr)
        => expr.TryGetParameterExpression(out var paramType, out var operand)
           && paramType == (byte)ExpressionType.GlobalString
           && operand.TryGetUInt(out var index)
           && index == MacroNormalizer.PlayerNameParameter;
}
