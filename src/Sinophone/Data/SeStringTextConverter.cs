using System.Globalization;
using System.Text;
using Lumina.Text.Expressions;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;

namespace Sinophone.Data;

/// <summary>
/// Converts raw FFXIV binary SeStrings read from SqPack EXD files into the text
/// and macro formats expected by <see cref="TranslationStore"/>,
/// <see cref="MacroNormalizer"/>, <see cref="ConditionalText"/>,
/// <see cref="UiTextStyle"/>, and <c>SelectionPromptText</c>.
/// </summary>
public static class SeStringTextConverter
{
    public static string ToStoreText(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.IsEmpty)
            return string.Empty;

        if (!rawBytes.Contains((byte)0x02))
            return Encoding.UTF8.GetString(rawBytes);

        var builder = new StringBuilder(rawBytes.Length);
        AppendSpan(builder, new ReadOnlySeStringSpan(rawBytes));
        return builder.ToString();
    }

    public static string? ToAddonMacroTemplate(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.IsEmpty || !rawBytes.Contains((byte)0x02))
            return null;

        try
        {
            var macro = new ReadOnlySeStringSpan(rawBytes).ToMacroString();
            return string.IsNullOrWhiteSpace(macro) ? null : macro;
        }
        catch
        {
            return null;
        }
    }

    private static void AppendSpan(StringBuilder builder, ReadOnlySeStringSpan span)
    {
        foreach (var payload in span)
        {
            if (payload.Type == ReadOnlySePayloadType.Text)
            {
                builder.Append(Encoding.UTF8.GetString(payload.Body));
                continue;
            }

            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            AppendMacro(builder, payload);
        }
    }

    private static void AppendMacro(StringBuilder builder, ReadOnlySePayloadSpan payload)
    {
        switch (payload.MacroCode)
        {
            case MacroCode.NewLine:
                builder.Append('\n');
                return;

            case MacroCode.NonBreakingSpace:
                builder.Append('\u00A0');
                return;

            case MacroCode.Hyphen:
                builder.Append('-');
                return;

            case MacroCode.SoftHyphen:
                return;

            case MacroCode.ColorType:
                AppendColorTag(builder, payload, "UIForeground");
                return;

            case MacroCode.EdgeColorType:
                AppendColorTag(builder, payload, "UIGlow");
                return;

            case MacroCode.PcName:
                builder.Append("<Highlight>");
                builder.Append(payload.TryGetExpression(out var pcExpr) ? FormatExpr(pcExpr) : "ObjectParameter(1)");
                builder.Append("</Highlight>");
                return;

            case MacroCode.String:
            case MacroCode.Head:
            case MacroCode.HeadAll:
            case MacroCode.Caps:
            case MacroCode.Lower:
            case MacroCode.LowerHead:
                if (payload.TryGetExpression(out var strExpr))
                {
                    var formattedStr = FormatExpr(strExpr);
                    if (formattedStr.Length > 0)
                    {
                        if (formattedStr.Contains("<Highlight>", StringComparison.Ordinal))
                            builder.Append(formattedStr);
                        else
                            builder.Append("<Highlight>").Append(formattedStr).Append("</Highlight>");
                    }
                }
                return;

            case MacroCode.Split:
                if (payload.TryGetExpression(out var splitSource, out var splitDelimiter, out var splitIndex))
                {
                    var formatted = FormatExpr(splitSource);
                    if (formatted.Length > 0)
                    {
                        if ((string.Equals(formatted, "ObjectParameter(1)", StringComparison.Ordinal)
                             || string.Equals(formatted, "<Highlight>ObjectParameter(1)</Highlight>", StringComparison.Ordinal))
                            && string.Equals(FormatExpr(splitDelimiter), " ", StringComparison.Ordinal)
                            && splitIndex.TryGetUInt(out var partIndex)
                            && partIndex is 1 or 2)
                        {
                            builder.Append("<Highlight>ObjectParameter(1,")
                                .Append(partIndex.ToString(CultureInfo.InvariantCulture))
                                .Append(")</Highlight>");
                            return;
                        }

                        if (formatted.Contains("<Highlight>", StringComparison.Ordinal))
                            builder.Append(formatted);
                        else
                            builder.Append("<Highlight>").Append(formatted).Append("</Highlight>");
                    }
                }
                return;

            case MacroCode.If:
                AppendIf(builder, payload);
                return;

            case MacroCode.IfPcGender:
                if (payload.TryGetExpression(out var onFemale, out var onMale))
                {
                    builder.Append("<If(PlayerParameter(4))>")
                        .Append(FormatExpr(onFemale))
                        .Append("<Else/>")
                        .Append(FormatExpr(onMale))
                        .Append("</If>");
                }
                return;

            case MacroCode.IfPcName:
            case MacroCode.IfSelf:
                AppendConditionalFallback(builder, payload);
                return;

            case MacroCode.Switch:
                AppendSwitch(builder, payload);
                return;

            case MacroCode.SetTime:
                if (payload.TryGetExpression(out var timeExpr))
                    builder.Append("<Time(").Append(FormatExpr(timeExpr)).Append(")/>");
                return;

            case MacroCode.Kilo:
                if (payload.TryGetExpression(out var kiloVal, out _))
                    builder.Append("<Format(").Append(FormatExpr(kiloVal)).Append(",FF022C)/>");
                else if (payload.TryGetExpression(out var singleKiloVal))
                    builder.Append("<Format(").Append(FormatExpr(singleKiloVal)).Append(",FF022C)/>");
                return;

            case MacroCode.Digit:
                if (payload.TryGetExpression(out var digitVal, out var digitWidth))
                    builder.Append("<Digit(").Append(FormatExpr(digitVal)).Append(',').Append(FormatExpr(digitWidth)).Append(")/>");
                else if (payload.TryGetExpression(out var singleDigitVal))
                    builder.Append("<Digit(").Append(FormatExpr(singleDigitVal)).Append(",2)/>");
                return;

            case MacroCode.Num:
            case MacroCode.Hex:
            case MacroCode.Float:
            case MacroCode.Ordinal:
            case MacroCode.Byte:
                if (payload.TryGetExpression(out var numExpr))
                    builder.Append("<Value>").Append(FormatExpr(numExpr)).Append("</Value>");
                return;

            case MacroCode.Fixed:
                if (payload.TryGetExpression(out var fixedVal, out _))
                    builder.Append("<Value>").Append(FormatExpr(fixedVal)).Append("</Value>");
                else if (payload.TryGetExpression(out var singleFixedVal))
                    builder.Append("<Value>").Append(FormatExpr(singleFixedVal)).Append("</Value>");
                return;

            case MacroCode.Sec:
                if (payload.TryGetExpression(out var secExpr))
                    builder.Append("<TwoDigitValue>").Append(FormatExpr(secExpr)).Append("</TwoDigitValue>");
                return;

            case MacroCode.Sheet:
            case MacroCode.SheetSub:
                AppendSheet(builder, payload);
                return;

            case MacroCode.Ruby:
                if (payload.TryGetExpression(out var baseText, out _))
                    builder.Append(FormatExpr(baseText));
                return;
        }
    }

    private static void AppendColorTag(StringBuilder builder, ReadOnlySePayloadSpan payload, string tagName)
    {
        builder.Append('<').Append(tagName).Append('>');
        if (payload.TryGetExpression(out var expr) && expr.TryGetUInt(out var key) && key != 0)
            builder.Append(key.ToString("X4", CultureInfo.InvariantCulture));
        else
            builder.Append("01");
        builder.Append("</").Append(tagName).Append('>');
    }

    private static void AppendIf(StringBuilder builder, ReadOnlySePayloadSpan payload)
    {
        if (payload.TryGetExpression(out var cond, out var onTrue, out var onFalse))
        {
            builder.Append("<If(")
                .Append(FormatExpr(cond))
                .Append(")>")
                .Append(FormatExpr(onTrue))
                .Append("<Else/>")
                .Append(FormatExpr(onFalse))
                .Append("</If>");
            return;
        }

        if (payload.TryGetExpression(out var singleCond, out var onlyTrue))
        {
            builder.Append("<If(")
                .Append(FormatExpr(singleCond))
                .Append(")>")
                .Append(FormatExpr(onlyTrue))
                .Append("</If>");
        }
    }

    private static void AppendConditionalFallback(StringBuilder builder, ReadOnlySePayloadSpan payload)
    {
        if (payload.TryGetExpression(out _, out var onTrue3, out var onFalse3))
        {
            builder.Append("<If(1)>").Append(FormatExpr(onTrue3)).Append("<Else/>").Append(FormatExpr(onFalse3)).Append("</If>");
            return;
        }

        if (payload.TryGetExpression(out var onTrue2, out var onFalse2))
            builder.Append("<If(1)>").Append(FormatExpr(onTrue2)).Append("<Else/>").Append(FormatExpr(onFalse2)).Append("</If>");
    }

    private static void AppendSwitch(StringBuilder builder, ReadOnlySePayloadSpan payload)
    {
        var index = 0;
        var hasCondition = false;

        foreach (var expr in payload)
        {
            if (index == 0)
            {
                builder.Append("<Switch(").Append(FormatExpr(expr)).Append(")>");
                hasCondition = true;
            }
            else
            {
                builder.Append("<Case(").Append(index.ToString(CultureInfo.InvariantCulture)).Append(")>")
                    .Append(FormatExpr(expr))
                    .Append("</Case>");
            }

            index++;
        }

        if (hasCondition)
            builder.Append("</Switch>");
    }

    private static void AppendSheet(StringBuilder builder, ReadOnlySePayloadSpan payload)
    {
        string? sheet = null;
        string? row = null;
        string? third = null;
        string? fourth = null;
        var index = 0;

        foreach (var expr in payload)
        {
            switch (index)
            {
                case 0:
                    sheet = FormatExpr(expr);
                    break;
                case 1:
                    row = FormatExpr(expr);
                    break;
                case 2:
                    third = FormatExpr(expr);
                    break;
                case 3:
                    fourth = FormatExpr(expr);
                    break;
            }

            index++;
        }

        if (sheet is null || row is null)
            return;

        if (payload.MacroCode == MacroCode.SheetSub)
        {
            builder.Append("<SheetSub(")
                .Append(sheet)
                .Append(',')
                .Append(row)
                .Append(',')
                .Append(third ?? "0")
                .Append(',')
                .Append(fourth ?? "0")
                .Append(")/>");
            return;
        }

        builder.Append("<Sheet(")
            .Append(sheet)
            .Append(',')
            .Append(row)
            .Append(',')
            .Append(third ?? "0")
            .Append(")/>");
    }

    private static string FormatExpr(ReadOnlySeExpressionSpan expr)
    {
        if (expr.TryGetUInt(out var u))
            return u.ToString(CultureInfo.InvariantCulture);

        if (expr.TryGetInt(out var i))
            return i.ToString(CultureInfo.InvariantCulture);

        if (expr.TryGetString(out var s))
        {
            var nested = new StringBuilder();
            AppendSpan(nested, s);
            return nested.ToString();
        }

        if (expr.TryGetPlaceholderExpression(out var placeholder))
        {
            // Lumina time placeholders are 216..223 (Millisecond..Year); SaintCoinach /
            // SelectionPromptText index them one lower (215..222).
            var index = placeholder is >= 216 and <= 223 ? placeholder - 1 : placeholder;
            return $"TopLevelParameter({index.ToString(CultureInfo.InvariantCulture)})";
        }

        if (expr.TryGetParameterExpression(out var paramType, out var operand))
        {
            var opText = FormatExpr(operand);
            return paramType switch
            {
                (byte)ExpressionType.LocalNumber => $"IntegerParameter({opText})",
                (byte)ExpressionType.GlobalNumber => $"PlayerParameter({opText})",
                (byte)ExpressionType.LocalString => $"StringParameter({opText})",
                (byte)ExpressionType.GlobalString => $"ObjectParameter({opText})",
                _ => $"Parameter{paramType}({opText})",
            };
        }

        if (expr.TryGetBinaryExpression(out var binaryType, out var left, out var right))
        {
            var leftText = FormatExpr(left);
            var rightText = FormatExpr(right);
            return binaryType switch
            {
                (byte)ExpressionType.GreaterThanOrEqualTo => $"GreaterThanOrEqual({leftText},{rightText})",
                (byte)ExpressionType.GreaterThan => $"GreaterThan({leftText},{rightText})",
                (byte)ExpressionType.LessThanOrEqualTo => $"LessThanOrEqual({leftText},{rightText})",
                (byte)ExpressionType.LessThan => $"LessThan({leftText},{rightText})",
                (byte)ExpressionType.Equal => $"Equal({leftText},{rightText})",
                (byte)ExpressionType.NotEqual => $"NotEqual({leftText},{rightText})",
                _ => string.Empty,
            };
        }

        return string.Empty;
    }
}
