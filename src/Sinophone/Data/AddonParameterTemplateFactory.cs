using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;

namespace Sinophone.Data;

/// <summary>
/// Builds an Addon match template from the raw SeString. Unlike CSV text, the raw
/// value keeps the parameter expression indices used by IntegerParameter and
/// StringParameter macros.
/// </summary>
internal static class AddonParameterTemplateFactory
{
    public static bool TryBuild(ReadOnlySeStringSpan span, out AddonParameterTemplate template)
    {
        template = null!;

        var builder = new StringBuilder();
        var indices = new List<int>();
        AppendSpan(span, builder, indices, depth: 0);

        var result = MacroNormalizer.NormalizeKey(builder.ToString());
        if (result.Length == 0 || indices.Count == 0)
            return false;

        template = new AddonParameterTemplate(result, indices.ToArray());
        return true;
    }

    private static void AppendSpan(ReadOnlySeStringSpan span, StringBuilder builder, List<int> indices, int depth)
    {
        if (depth > 8)
            return;

        foreach (var payload in span)
        {
            if (payload.Type == ReadOnlySePayloadType.Text)
            {
                builder.Append(Encoding.UTF8.GetString(payload.Body));
                continue;
            }

            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            switch (payload.MacroCode)
            {
                case MacroCode.Ruby:
                    if (payload.TryGetExpression(out var baseText, out _)
                        && baseText.TryGetString(out var baseSpan))
                    {
                        AppendSpan(baseSpan, builder, indices, depth + 1);
                    }
                    break;

                // Every macro that renders a value. Format and ZeroPaddedValue in the
                // Chinese dumps parse as Digit. Head and its siblings draw the
                // expression they wrap, such as a class name. Time draws nothing but
                // sets the date values, so its wildcard matches an empty span.
                case MacroCode.Num:
                case MacroCode.Hex:
                case MacroCode.Kilo:
                case MacroCode.Byte:
                case MacroCode.Sec:
                case MacroCode.Time:
                case MacroCode.Float:
                case MacroCode.Fixed:
                case MacroCode.Digit:
                case MacroCode.Ordinal:
                case MacroCode.String:
                case MacroCode.Head:
                case MacroCode.HeadAll:
                case MacroCode.Caps:
                case MacroCode.Lower:
                case MacroCode.LowerHead:
                    builder.Append(ScriptTextTemplate.Wildcard);
                    indices.Add(TryGetParameterIndex(payload, out var index) ? index : -1);
                    break;

                // EnNoun and its language siblings draw a name from another sheet, as Sheet does
                // for the Chinese client. Addon row 11194 writes an item as
                // "Exchange <Kilo> <EnNoun Item> for the following item?".
                case MacroCode.If:
                case MacroCode.Switch:
                case MacroCode.SwitchPlatform:
                case MacroCode.PcName:
                case MacroCode.IfPcGender:
                case MacroCode.IfPcName:
                case MacroCode.IfSelf:
                case MacroCode.Sheet:
                case MacroCode.SheetSub:
                case MacroCode.EnNoun:
                case MacroCode.JaNoun:
                case MacroCode.DeNoun:
                case MacroCode.FrNoun:
                case MacroCode.ChNoun:
                case MacroCode.Split:
                    builder.Append(ScriptTextTemplate.Wildcard);
                    indices.Add(-1);
                    break;

                case MacroCode.NewLine:
                case MacroCode.NonBreakingSpace:
                    builder.Append(' ');
                    break;

                case MacroCode.Hyphen:
                    builder.Append('-');
                    break;
            }
        }
    }

    private static bool TryGetParameterIndex(ReadOnlySePayloadSpan payload, out int index)
    {
        index = -1;

        if (!payload.TryGetExpression(out var expression)
            || !expression.TryGetParameterExpression(out _, out var operand)
            || !operand.TryGetUInt(out var value)
            || value == 0
            || value > int.MaxValue)
        {
            return false;
        }

        index = (int)value;
        return true;
    }
}
