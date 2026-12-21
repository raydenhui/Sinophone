using Dalamud.Game.Gui;
using Lumina.Excel.Sheets;
using Lumina.Text;
using Lumina.Text.Parse;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.NativeUi;

public readonly record struct ActionTooltipResult(
    string FormattedName,
    byte[]? EncodedDescriptionUtf8);

public readonly record struct StatusLookupEntry(
    string ChineseName,
    string CleanDescription);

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
    public static string? TryEvaluateAuto(string rawDescription, PlayerParameterContext context)
    {
        if (string.IsNullOrEmpty(rawDescription))
            return rawDescription;

        var isLuminaIf = rawDescription.Contains("<if([", StringComparison.OrdinalIgnoreCase)
                         || (rawDescription.Contains("<if(", StringComparison.Ordinal)
                             && !rawDescription.Contains("</If>", StringComparison.OrdinalIgnoreCase));
        return isLuminaIf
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
            var kind = 2; // 0 = If, 1 = Else, 2 = End
            if (nextIf >= 0 && nextIf < minRel)
            {
                minRel = nextIf;
                kind = 0;
            }

            if (nextElse >= 0 && nextElse < minRel)
            {
                minRel = nextElse;
                kind = 1;
            }

            if (kind == 0)
            {
                depth++;
                i += minRel + 4;
            }
            else if (kind == 1)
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

        if (!TryReadParameter(leftText, context, out var leftVal)
            || !int.TryParse(rightText, System.Globalization.CultureInfo.InvariantCulture, out var rightVal))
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
            || !macroString.Contains("<if(", StringComparison.OrdinalIgnoreCase))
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
            if (ifRel < 0)
            {
                output.Append(remaining);
                return true;
            }

            if (ifRel > 0)
                output.Append(remaining[..ifRel]);

            var bodyStart = pos + ifRel + 4;
            if (!TryFindMatchingTagParenClose(input, bodyStart, out var closeParenIdx)
                || closeParenIdx + 1 >= input.Length
                || input[closeParenIdx + 1] != '>')
            {
                return false;
            }

            var args = input[bodyStart..closeParenIdx];
            if (!TrySplitLuminaIfArgs(args, out var cond, out var trueBranch, out var falseBranch))
                return false;

            var matched = EvaluateLuminaCondition(cond, context);
            if (matched is null)
                return false;

            var selected = matched.Value ? trueBranch : falseBranch;
            if (!EvaluateLuminaSpan(selected, context, output))
                return false;

            pos = closeParenIdx + 2;
        }

        return true;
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

        if (firstComma < 0 || secondComma < 0 || parenDepth != 0 || bracketDepth != 0 || angleDepth != 0)
            return false;

        cond = args[..firstComma];
        trueBranch = args[(firstComma + 1)..secondComma];
        falseBranch = args[(secondComma + 1)..];
        return true;
    }

    private static bool? EvaluateLuminaCondition(ReadOnlySpan<char> cond, PlayerParameterContext context)
    {
        cond = cond.Trim();
        if (!cond.StartsWith("[gnum", StringComparison.OrdinalIgnoreCase) || !cond.EndsWith("]"))
            return null;

        var inner = cond[5..^1];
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

        if (!int.TryParse(inner[..opIndex].Trim(), System.Globalization.CultureInfo.InvariantCulture, out var paramId)
            || !int.TryParse(inner[(opIndex + matchedOp.Length)..].Trim(), System.Globalization.CultureInfo.InvariantCulture, out var rightVal)
            || !TryGetContextParameter(paramId, context, out var leftVal))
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

    private static bool TryReadParameter(ReadOnlySpan<char> expr, PlayerParameterContext context, out int value)
    {
        value = 0;
        const string prefix = "PlayerParameter(";
        if (!expr.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !expr.EndsWith(")"))
            return false;

        var idSpan = expr[prefix.Length..^1].Trim();
        return int.TryParse(idSpan, System.Globalization.CultureInfo.InvariantCulture, out var id)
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

/// <summary>
/// Inspects and compacts SeString descriptions while preserving color/edge macro envelopes verbatim.
/// </summary>
public static class SeStringCompact
{
    private static readonly byte[] FullWidthSpaceUtf8 = Encoding.UTF8.GetBytes("　");

    public static bool HasDynamicMacro(ReadOnlySpan<byte> utf8Bytes)
    {
        var span = TrimTrailingNull(utf8Bytes);
        if (span.IsEmpty || !NativeSeString.TryValidate(span, out _))
            return false;

        foreach (var payload in new ReadOnlySeStringSpan(span))
        {
            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            if (payload.MacroCode is MacroCode.If
                or MacroCode.IfPcGender
                or MacroCode.IfPcName
                or MacroCode.IfSelf
                or MacroCode.Sheet
                or MacroCode.SheetSub)
            {
                return true;
            }
        }

        return false;
    }

    public static bool HasIfMacro(ReadOnlySpan<byte> utf8Bytes)
    {
        var span = TrimTrailingNull(utf8Bytes);
        if (span.IsEmpty || !NativeSeString.TryValidate(span, out _))
            return false;

        foreach (var payload in new ReadOnlySeStringSpan(span))
        {
            if (payload.Type == ReadOnlySePayloadType.Macro && payload.MacroCode == MacroCode.If)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Collapses line breaks (<see cref="MacroCode.NewLine"/> and literal CR/LF) into full-width spaces
    /// while keeping all other SeString macro payloads intact. Always returns a null-terminated buffer.
    /// </summary>
    public static byte[] CollapseNewLines(ReadOnlySpan<byte> utf8Bytes)
    {
        var span = TrimTrailingNull(utf8Bytes);
        if (span.IsEmpty)
            return [0];

        if (!NativeSeString.TryValidate(span, out _))
        {
            var plain = Encoding.UTF8.GetString(span)
                .Replace("\r\n", "　", StringComparison.Ordinal)
                .Replace("\r", "　", StringComparison.Ordinal)
                .Replace("\n", "　", StringComparison.Ordinal);
            var count = Encoding.UTF8.GetByteCount(plain);
            var buf = new byte[count + 1];
            Encoding.UTF8.GetBytes(plain, buf);
            return buf;
        }

        var output = new List<byte>(span.Length + 16);
        Span<byte> envelopeBuf = stackalloc byte[256];
        Span<byte> textBuf = stackalloc byte[512];
        foreach (var payload in new ReadOnlySeStringSpan(span))
        {
            if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                if (payload.MacroCode == MacroCode.NewLine)
                {
                    AppendSeparatorIfNeeded(output);
                }
                else
                {
                    var envLen = payload.EnvelopeByteLength;
                    var dest = envLen <= envelopeBuf.Length ? envelopeBuf : new byte[envLen];
                    var written = payload.WriteEnvelopeTo(dest);
                    for (var i = 0; i < written; i++)
                        output.Add(dest[i]);
                }

                continue;
            }

            if (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
            {
                var text = Encoding.UTF8.GetString(payload.Body);
                if (text.IndexOfAny(['\r', '\n']) >= 0)
                {
                    text = text.Replace("\r\n", "　", StringComparison.Ordinal)
                               .Replace("\r", "　", StringComparison.Ordinal)
                               .Replace("\n", "　", StringComparison.Ordinal);
                }

                var byteLen = Encoding.UTF8.GetByteCount(text);
                var dest = byteLen <= textBuf.Length ? textBuf : new byte[byteLen];
                Encoding.UTF8.GetBytes(text, dest);
                for (var i = 0; i < byteLen; i++)
                    output.Add(dest[i]);
            }
        }

        output.Add(0);
        return output.ToArray();
    }

    private static ReadOnlySpan<byte> TrimTrailingNull(ReadOnlySpan<byte> bytes)
        => bytes.Length > 0 && bytes[^1] == 0 ? bytes[..^1] : bytes;

    private static void AppendSeparatorIfNeeded(List<byte> output)
    {
        if (output.Count == 0)
            return;

        if (output.Count >= FullWidthSpaceUtf8.Length)
        {
            var start = output.Count - FullWidthSpaceUtf8.Length;
            if (output[start] == FullWidthSpaceUtf8[0]
                && output[start + 1] == FullWidthSpaceUtf8[1]
                && output[start + 2] == FullWidthSpaceUtf8[2])
            {
                return;
            }
        }

        output.AddRange(FullWidthSpaceUtf8);
    }
}

public sealed record NativeSurfaceExtraSheets(
    IReadOnlySet<uint>? PlayerActionIds = null,
    IReadOnlyList<(uint Id, string Name)>? BuddyActions = null,
    IReadOnlyList<(uint Id, string Name)>? CraftActions = null,
    IReadOnlyList<(uint Id, string Name)>? ExtraCommands = null,
    IReadOnlyList<(uint Id, string Name)>? CompanyActions = null,
    IReadOnlyList<(uint Id, string Name)>? BgcArmyActions = null,
    IReadOnlyList<(uint Id, string Name, string InternalName)>? Performs = null,
    IReadOnlyList<(uint Id, string Name)>? ActionComboRoutes = null,
    IReadOnlyList<(uint Id, string Name)>? PvPSelectTraits = null,
    IReadOnlyList<(uint Id, string Name)>? MkdTraits = null,
    IReadOnlyDictionary<uint, uint>? AozActionToActionId = null,
    IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? PrimaryRawSheets = null,
    IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? FallbackRawSheets = null,
    QuestLookup? QuestLookup = null,
    DutyLookup? DutyLookup = null,
    MapLookup? MapLookup = null,
    ShopLookup? ShopLookup = null,
    CollectibleLookup? CollectibleLookup = null,
    MenuLookup? MenuLookup = null,
    ChatLogLookup? ChatLogLookup = null,
    IReadOnlyList<(uint Id, string Name, string Description)>? StatusDetails = null,
    IReadOnlyList<(uint Id, string Description)>? AozActionDescriptions = null,
    IReadOnlyList<(uint Id, string Description)>? ActionDescriptions = null);

/// <summary>
/// Prebuilt in-memory lookup tables for compatible native (<c>InGameText</c>) rendering of
/// actions, traits, main commands, status tooltips, and place/aetheryte names.
/// </summary>
public sealed class NativeSurfaceLookup
{
    private static readonly IReadOnlyDictionary<uint, string> EmptyUintMap = new Dictionary<uint, string>();

    private static readonly IReadOnlyDictionary<uint, DescSource> EmptyDescMap = new Dictionary<uint, DescSource>();

    private static readonly IReadOnlyDictionary<string, StatusCandidate[]> EmptyStatusCandidateMap =
        new Dictionary<string, StatusCandidate[]>(StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, string> EmptyIgnoreCaseMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    internal readonly record struct DescSource(
        string? LuminaTemplate,
        byte[]? PreEncodedNullTerminatedUtf8);

    internal readonly record struct StatusCandidate(
        string ChineseName,
        string CleanDescription,
        string NormalizedEnglishDescription,
        string NormalizedChineseDescription);

    private readonly IReadOnlyDictionary<DetailKind, Dictionary<uint, string>> _extraNamesByKind;
    private readonly IReadOnlyDictionary<DetailKind, Dictionary<uint, DescSource>> _descSourcesByKind;
    private readonly IReadOnlyDictionary<string, StatusLookupEntry> _statusByChineseName;
    private readonly IReadOnlyDictionary<string, StatusCandidate[]> _statusCandidatesByEnglish;
    private readonly IReadOnlyDictionary<string, StatusCandidate[]> _statusCandidatesByChinese;
    private readonly IReadOnlyDictionary<uint, DescSource> _itemDescById;
    private readonly IReadOnlyDictionary<uint, DescSource> _eventItemDescById;
    private readonly IReadOnlyDictionary<string, string> _actionDescByEnglish;

    public NativeSurfaceLookup(
        IReadOnlyDictionary<uint, string> actionById,
        IReadOnlyDictionary<uint, string> actionDescById,
        IReadOnlyDictionary<uint, string> traitById,
        IReadOnlyDictionary<uint, string> mainCommandById,
        IReadOnlyDictionary<uint, string> mainCommandDescById,
        IReadOnlyDictionary<string, string> actionNameByText,
        IReadOnlyDictionary<string, StatusLookupEntry> statusByName,
        IReadOnlyDictionary<string, string> placeNameByText,
        IReadOnlyDictionary<uint, string>? generalActionById = null,
        IReadOnlyDictionary<uint, string>? generalActionDescById = null,
        IReadOnlyDictionary<uint, string>? petActionById = null,
        IReadOnlyDictionary<uint, string>? petActionDescById = null)
        : this(
            actionById,
            actionDescById,
            traitById,
            mainCommandById,
            mainCommandDescById,
            actionNameByText,
            statusByName,
            placeNameByText,
            generalActionById,
            generalActionDescById,
            petActionById,
            petActionDescById,
            extraNamesByKind: null,
            descSourcesByKind: null,
            statusByChineseName: null)
    {
    }

    internal NativeSurfaceLookup(
        IReadOnlyDictionary<uint, string> actionById,
        IReadOnlyDictionary<uint, string> actionDescById,
        IReadOnlyDictionary<uint, string> traitById,
        IReadOnlyDictionary<uint, string> mainCommandById,
        IReadOnlyDictionary<uint, string> mainCommandDescById,
        IReadOnlyDictionary<string, string> actionNameByText,
        IReadOnlyDictionary<string, StatusLookupEntry> statusByName,
        IReadOnlyDictionary<string, string> placeNameByText,
        IReadOnlyDictionary<uint, string>? generalActionById,
        IReadOnlyDictionary<uint, string>? generalActionDescById,
        IReadOnlyDictionary<uint, string>? petActionById,
        IReadOnlyDictionary<uint, string>? petActionDescById,
        IReadOnlyDictionary<DetailKind, Dictionary<uint, string>>? extraNamesByKind,
        IReadOnlyDictionary<DetailKind, Dictionary<uint, DescSource>>? descSourcesByKind,
        IReadOnlyDictionary<string, StatusLookupEntry>? statusByChineseName = null,
        IReadOnlyDictionary<uint, DescSource>? itemDescById = null,
        IReadOnlyDictionary<uint, DescSource>? eventItemDescById = null,
        QuestLookup? quests = null,
        DutyLookup? duties = null,
        MapLookup? maps = null,
        ShopLookup? shops = null,
        CollectibleLookup? collectibles = null,
        MenuLookup? menus = null,
        ChatLogLookup? chatLog = null,
        IReadOnlyDictionary<string, StatusCandidate[]>? statusCandidatesByEnglish = null,
        IReadOnlyDictionary<string, StatusCandidate[]>? statusCandidatesByChinese = null,
        IReadOnlyDictionary<string, string>? actionDescByEnglish = null)
    {
        ActionById = actionById;
        ActionDescById = actionDescById;
        TraitById = traitById;
        MainCommandById = mainCommandById;
        MainCommandDescById = mainCommandDescById;
        ActionNameByText = actionNameByText;
        StatusByName = statusByName;
        PlaceNameByText = placeNameByText;
        GeneralActionById = generalActionById ?? EmptyUintMap;
        GeneralActionDescById = generalActionDescById ?? EmptyUintMap;
        PetActionById = petActionById ?? EmptyUintMap;
        PetActionDescById = petActionDescById ?? EmptyUintMap;
        _extraNamesByKind = extraNamesByKind ?? new Dictionary<DetailKind, Dictionary<uint, string>>();
        _descSourcesByKind = descSourcesByKind ?? new Dictionary<DetailKind, Dictionary<uint, DescSource>>
        {
            [DetailKind.Action] = SeedMacroDescs(actionDescById),
            [DetailKind.MainCommand] = SeedMacroDescs(mainCommandDescById),
            [DetailKind.GeneralAction] = SeedMacroDescs(GeneralActionDescById),
            [DetailKind.PetOrder] = SeedMacroDescs(PetActionDescById),
        };
        _statusByChineseName = statusByChineseName ?? BuildStatusByChineseName(statusByName);
        _statusCandidatesByEnglish = statusCandidatesByEnglish ?? EmptyStatusCandidateMap;
        _statusCandidatesByChinese = statusCandidatesByChinese ?? EmptyStatusCandidateMap;
        _itemDescById = itemDescById ?? EmptyDescMap;
        _eventItemDescById = eventItemDescById ?? EmptyDescMap;
        _actionDescByEnglish = actionDescByEnglish ?? EmptyIgnoreCaseMap;
        Quests = quests ?? QuestLookup.Empty;
        Duties = duties ?? DutyLookup.Empty;
        Maps = maps ?? MapLookup.FromPlaceNamesOnly(placeNameByText);
        Shops = shops ?? ShopLookup.Empty;
        Collectibles = collectibles ?? CollectibleLookup.Empty;
        Menus = menus ?? MenuLookup.Empty;
        ChatLog = chatLog ?? ChatLogLookup.Empty;
    }

    private static Dictionary<string, StatusLookupEntry> BuildStatusByChineseName(
        IReadOnlyDictionary<string, StatusLookupEntry> statusByName)
    {
        var byChinese = new Dictionary<string, StatusLookupEntry>(statusByName.Count, StringComparer.Ordinal);
        foreach (var entry in statusByName.Values)
        {
            if (string.IsNullOrWhiteSpace(entry.ChineseName))
                continue;

            if (!byChinese.TryGetValue(entry.ChineseName, out var existing)
                || (string.IsNullOrEmpty(existing.CleanDescription) && !string.IsNullOrEmpty(entry.CleanDescription)))
            {
                byChinese[entry.ChineseName] = entry;
            }
        }

        return byChinese;
    }

    private static Dictionary<uint, DescSource> SeedMacroDescs(IReadOnlyDictionary<uint, string> map)
    {
        var result = new Dictionary<uint, DescSource>(map.Count);
        foreach (var (id, desc) in map)
        {
            if (!string.IsNullOrEmpty(desc))
                result[id] = new DescSource(desc, null);
        }

        return result;
    }

    public IReadOnlyDictionary<uint, string> ActionById { get; }
    public IReadOnlyDictionary<uint, string> ActionDescById { get; }
    public IReadOnlyDictionary<uint, string> TraitById { get; }
    public IReadOnlyDictionary<uint, string> MainCommandById { get; }
    public IReadOnlyDictionary<uint, string> MainCommandDescById { get; }
    public IReadOnlyDictionary<string, string> ActionNameByText { get; }
    public IReadOnlyDictionary<string, StatusLookupEntry> StatusByName { get; }
    public IReadOnlyDictionary<string, string> PlaceNameByText { get; }
    public IReadOnlyDictionary<uint, string> GeneralActionById { get; }
    public IReadOnlyDictionary<uint, string> GeneralActionDescById { get; }
    public IReadOnlyDictionary<uint, string> PetActionById { get; }
    public IReadOnlyDictionary<uint, string> PetActionDescById { get; }
    public int ItemDescriptionCount => _itemDescById.Count;
    public int EventItemDescriptionCount => _eventItemDescById.Count;
    public QuestLookup Quests { get; }
    public DutyLookup Duties { get; }
    public MapLookup Maps { get; }
    public ShopLookup Shops { get; }
    public CollectibleLookup Collectibles { get; }
    public MenuLookup Menus { get; }
    public ChatLogLookup ChatLog { get; }

    /// <summary>
    /// Resolves a Chinese item description for a raw hovered item id (stripping HQ &gt;= 1,000,000
    /// and collectible &gt;= 500,000 offsets, and routing event items &gt;= 2,000,000 to
    /// <c>EventItemHelp</c>).
    /// </summary>
    public bool TryResolveItemDescription(
        ulong rawItemId,
        out byte[] encodedDescriptionUtf8,
        PlayerParameterContext playerContext = default)
    {
        encodedDescriptionUtf8 = [];
        if (rawItemId == 0)
            return false;

        if (rawItemId >= 2_000_000)
            return TryResolveItemDescription("EventItem", (uint)rawItemId, out encodedDescriptionUtf8, playerContext);

        var baseId = rawItemId >= 1_000_000
            ? (uint)(rawItemId - 1_000_000)
            : rawItemId >= 500_000
                ? (uint)(rawItemId - 500_000)
                : (uint)rawItemId;
        return baseId != 0
               && TryResolveItemDescription("Item", baseId, out encodedDescriptionUtf8, playerContext);
    }

    /// <summary>
    /// Resolves a Chinese item description by sheet (<c>Item</c> or <c>EventItem</c>/<c>EventItemHelp</c>)
    /// and numeric row id. Works dynamically for every row present in the installed raw archive.
    /// </summary>
    public bool TryResolveItemDescription(
        string sheet,
        uint rowId,
        out byte[] encodedDescriptionUtf8,
        PlayerParameterContext playerContext = default)
    {
        encodedDescriptionUtf8 = [];
        if (rowId == 0)
            return false;

        var map = string.Equals(sheet, "EventItem", StringComparison.Ordinal)
                  || string.Equals(sheet, "EventItemHelp", StringComparison.Ordinal)
            ? _eventItemDescById
            : string.Equals(sheet, "Item", StringComparison.Ordinal)
                ? _itemDescById
                : null;
        if (map is null || !map.TryGetValue(rowId, out var descSource) || descSource == default)
            return false;

        return TryEncodeDescSource(descSource, playerContext, out encodedDescriptionUtf8);
    }

    private static bool TryEncodeDescSource(
        DescSource descSource,
        PlayerParameterContext playerContext,
        out byte[] encoded)
    {
        if (descSource.PreEncodedNullTerminatedUtf8 is { Length: > 1 } rawUtf8)
        {
            encoded = rawUtf8;
            return true;
        }

        if (descSource.LuminaTemplate is { } lumina)
        {
            var evaluated = ActionDescriptionEvaluator.TryEvaluateAuto(lumina, playerContext);
            if (!string.IsNullOrWhiteSpace(evaluated) && TryEncodeLuminaMacro(evaluated, out var bytes))
            {
                encoded = bytes;
                return true;
            }
        }

        encoded = [];
        return false;
    }

    public static string FormatBilingual(string chinese, string? english, bool showEnglish)
    {
        if (!showEnglish
            || string.IsNullOrWhiteSpace(english)
            || string.Equals(chinese, english, StringComparison.Ordinal))
        {
            return chinese;
        }

        return $"{chinese} ({english})";
    }

    public bool TryResolveHoveredAction(
        DetailKind kind,
        uint actionId,
        uint baseActionId,
        string? englishName,
        bool showEnglish,
        out ActionTooltipResult result,
        PlayerParameterContext playerContext = default)
    {
        result = default;
        if (actionId == 0 && baseActionId == 0 && string.IsNullOrWhiteSpace(englishName))
            return false;

        string? chineseName = null;
        DescSource descSource = default;

        switch (kind)
        {
            case DetailKind.Action:
            case DetailKind.PhantomAction:
                if (TryGetFirst(ActionById, actionId, baseActionId, out chineseName))
                    TryGetFirstDesc(DetailKind.Action, actionId, baseActionId, out descSource);
                break;
            case DetailKind.GeneralAction:
                // GeneralAction puts its own row id in BaseActionId (e.g. Sprint = 4) and the linked Action in ActionId (3).
                if (TryGetFirst(GeneralActionById, baseActionId, actionId, out chineseName))
                    TryGetFirstDesc(DetailKind.GeneralAction, baseActionId, actionId, out descSource);
                else if (actionId != 0 && ActionById.TryGetValue(actionId, out chineseName))
                    TryGetFirstDesc(DetailKind.Action, actionId, 0, out descSource);
                break;
            case DetailKind.Trait:
                if (TryGetFirst(TraitById, actionId, baseActionId, out chineseName))
                    TryGetFirstDesc(DetailKind.Trait, actionId, baseActionId, out descSource);
                break;
            case DetailKind.MainCommand:
                if (TryGetFirst(MainCommandById, actionId, baseActionId, out chineseName))
                    TryGetFirstDesc(DetailKind.MainCommand, actionId, baseActionId, out descSource);
                break;
            case DetailKind.PetOrder:
                if (TryGetFirst(PetActionById, actionId, baseActionId, out chineseName))
                    TryGetFirstDesc(DetailKind.PetOrder, actionId, baseActionId, out descSource);
                break;
            case DetailKind.BuddyOrder:
            case DetailKind.BuddyAction:
            case DetailKind.CraftingAction:
            case DetailKind.ExtraCommand:
            case DetailKind.CompanyAction:
            case DetailKind.ActionComboRoute:
            case DetailKind.PvPSelectTrait:
            case DetailKind.BgcArmyAction:
            case DetailKind.Perform:
            case DetailKind.MKDTrait:
                var normalizedKind = kind == DetailKind.BuddyOrder ? DetailKind.BuddyAction : kind;
                if (_extraNamesByKind.TryGetValue(normalizedKind, out var kindNames)
                    && TryGetFirst(kindNames, actionId, baseActionId, out chineseName))
                {
                    TryGetFirstDesc(normalizedKind, actionId, baseActionId, out descSource);
                }
                break;
            case DetailKind.Companion:
                return TryResolveCollectibleHoveredAction(
                    kind, actionId, baseActionId, englishName, showEnglish, out result);
            case DetailKind.Mount:
                return TryResolveCollectibleHoveredAction(
                    kind, actionId, baseActionId, englishName, showEnglish, out result);
            case DetailKind.Ornament:
                return TryResolveCollectibleHoveredAction(
                    kind, actionId, baseActionId, englishName, showEnglish, out result);
            default:
                return false;
        }

        if (string.IsNullOrEmpty(chineseName) && kind != DetailKind.MainCommand && !string.IsNullOrWhiteSpace(englishName))
            ActionNameByText.TryGetValue(englishName.Trim(), out chineseName);

        if (string.IsNullOrEmpty(chineseName))
            return false;

        byte[]? encodedDesc = null;
        if (descSource.PreEncodedNullTerminatedUtf8 is { } rawUtf8)
        {
            encodedDesc = rawUtf8;
        }
        else if (descSource.LuminaTemplate is { } lumina)
        {
            var evaluated = ActionDescriptionEvaluator.TryEvaluateAuto(lumina, playerContext);
            if (!string.IsNullOrWhiteSpace(evaluated) && TryEncodeLuminaMacro(evaluated, out var bytes))
                encodedDesc = bytes;
        }

        result = new ActionTooltipResult(
            FormatBilingual(chineseName, englishName, showEnglish),
            encodedDesc);
        return true;
    }

    private bool TryResolveCollectibleHoveredAction(
        DetailKind kind,
        uint actionId,
        uint baseActionId,
        string? englishName,
        bool showEnglish,
        out ActionTooltipResult result)
    {
        result = default;
        string? chineseName = null;
        string? chineseDesc = null;
        uint matchedId = 0;

        switch (kind)
        {
            case DetailKind.Companion:
                if (actionId != 0 && Collectibles.TryResolveCompanionById(actionId, out var cCn1, out _))
                {
                    chineseName = cCn1;
                    matchedId = actionId;
                }
                else if (baseActionId != 0 && baseActionId != actionId
                         && Collectibles.TryResolveCompanionById(baseActionId, out var cCn2, out _))
                {
                    chineseName = cCn2;
                    matchedId = baseActionId;
                }
                else if (!string.IsNullOrWhiteSpace(englishName)
                         && Collectibles.TryResolveCompanionByEnglish(englishName, out var cCnByEn))
                {
                    chineseName = cCnByEn;
                }

                if (matchedId != 0 && Collectibles.TryResolveCompanionDetailById(matchedId, out var cDetail))
                {
                    chineseDesc = !string.IsNullOrWhiteSpace(cDetail.Description)
                        ? cDetail.Description
                        : cDetail.Tooltip;
                }

                break;

            case DetailKind.Mount:
                if (actionId != 0 && Collectibles.TryResolveMountById(actionId, out var mCn1, out _))
                {
                    chineseName = mCn1;
                    matchedId = actionId;
                }
                else if (baseActionId != 0 && baseActionId != actionId
                         && Collectibles.TryResolveMountById(baseActionId, out var mCn2, out _))
                {
                    chineseName = mCn2;
                    matchedId = baseActionId;
                }
                else if (!string.IsNullOrWhiteSpace(englishName)
                         && Collectibles.TryResolveMountByEnglish(englishName, out var mCnByEn))
                {
                    chineseName = mCnByEn;
                }

                if (matchedId != 0 && Collectibles.TryResolveMountDetailById(matchedId, out var mDetail))
                {
                    chineseDesc = !string.IsNullOrWhiteSpace(mDetail.Description)
                        ? mDetail.Description
                        : mDetail.Tooltip;
                }

                break;

            case DetailKind.Ornament:
                if (actionId != 0 && Collectibles.TryResolveOrnamentById(actionId, out var oCn1, out var oDesc1))
                {
                    chineseName = oCn1;
                    chineseDesc = oDesc1;
                }
                else if (baseActionId != 0 && baseActionId != actionId
                         && Collectibles.TryResolveOrnamentById(baseActionId, out var oCn2, out var oDesc2))
                {
                    chineseName = oCn2;
                    chineseDesc = oDesc2;
                }
                else if (!string.IsNullOrWhiteSpace(englishName)
                         && Collectibles.TryResolveOrnamentByEnglish(englishName, out var oCnByEn))
                {
                    chineseName = oCnByEn;
                }

                break;
        }

        if (string.IsNullOrEmpty(chineseName))
            return false;

        byte[]? encodedDesc = null;
        if (!string.IsNullOrWhiteSpace(chineseDesc))
        {
            var trimmedDesc = chineseDesc.Trim();
            var byteCount = Encoding.UTF8.GetByteCount(trimmedDesc);
            encodedDesc = new byte[byteCount + 1];
            Encoding.UTF8.GetBytes(trimmedDesc, encodedDesc);
        }

        result = new ActionTooltipResult(
            FormatBilingual(chineseName, englishName, showEnglish),
            encodedDesc);
        return true;
    }

    public bool TryResolveActionDescriptionByEnglish(string? englishDescription, out string chineseDescription)
    {
        chineseDescription = string.Empty;
        if (string.IsNullOrWhiteSpace(englishDescription) || _actionDescByEnglish.Count == 0)
            return false;

        var key = WrappedTextNormalizer.NormalizeKey(englishDescription);
        if (key.Length > 0 && _actionDescByEnglish.TryGetValue(key, out var cn))
        {
            chineseDescription = cn;
            return !string.Equals(cn, englishDescription, StringComparison.Ordinal);
        }

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(englishDescription, key, out var softKey)
            && _actionDescByEnglish.TryGetValue(softKey, out cn))
        {
            chineseDescription = cn;
            return !string.Equals(cn, englishDescription, StringComparison.Ordinal);
        }

        return false;
    }

    public bool TryResolveActionName(string? englishText, bool showEnglish, out string formatted)
    {
        formatted = string.Empty;
        if (string.IsNullOrWhiteSpace(englishText))
            return false;

        var trimmed = englishText.Trim();
        if (!ActionNameByText.TryGetValue(trimmed, out var chinese) || string.IsNullOrEmpty(chinese))
            return false;

        formatted = FormatBilingual(chinese, trimmed, showEnglish);
        return !string.Equals(formatted, englishText, StringComparison.Ordinal);
    }

    public bool TryResolveStatusTooltip(string? englishText, bool showEnglish, out string formatted)
        => TryResolveStatusTooltip(englishText, translateName: true, translateDescription: true, showEnglish, out formatted);

    public bool TryResolveStatusTooltip(
        string? englishText,
        bool translateName,
        bool translateDescription,
        bool showEnglish,
        out string formatted)
    {
        formatted = string.Empty;
        if (string.IsNullOrWhiteSpace(englishText) || (!translateName && !translateDescription))
            return false;

        var newlineIndex = englishText.IndexOfAny(['\r', '\n']);
        if (newlineIndex <= 0)
            return false;

        var rest = englishText[newlineIndex..];
        if (string.IsNullOrWhiteSpace(rest))
            return false;

        var title = englishText[..newlineIndex].Trim();
        if (title.Length == 0 || !TryLookupStatusTitle(title, rest, out var entry, out var englishTitle))
            return false;

        var titleText = translateName
            ? FormatBilingual(entry.ChineseName, englishTitle, showEnglish)
            : title;

        if (translateDescription && !string.IsNullOrWhiteSpace(entry.CleanDescription))
        {
            formatted = $"{titleText}\n{entry.CleanDescription}";
            return !string.Equals(formatted, englishText, StringComparison.Ordinal);
        }

        formatted = titleText + rest;
        return !string.Equals(formatted, englishText, StringComparison.Ordinal);
    }

    private bool TryLookupStatusTitle(
        string title,
        string rest,
        out StatusLookupEntry entry,
        out string? englishTitle)
    {
        var hasCandidates = _statusCandidatesByEnglish.Count > 0 || _statusCandidatesByChinese.Count > 0;
        if (hasCandidates)
        {
            if (_statusCandidatesByEnglish.TryGetValue(title, out var enCandidates)
                && TrySelectStatusCandidate(enCandidates, rest, requiredChineseName: null, out entry))
            {
                englishTitle = string.Equals(title, entry.ChineseName, StringComparison.Ordinal)
                    ? null
                    : title;
                return true;
            }

            if (_statusCandidatesByChinese.TryGetValue(title, out var cnCandidates)
                && TrySelectStatusCandidate(cnCandidates, rest, requiredChineseName: null, out entry))
            {
                englishTitle = null;
                return true;
            }
        }
        else
        {
            if (StatusByName.TryGetValue(title, out entry))
            {
                englishTitle = string.Equals(title, entry.ChineseName, StringComparison.Ordinal)
                    ? null
                    : title;
                return true;
            }

            if (_statusByChineseName.TryGetValue(title, out entry))
            {
                englishTitle = null;
                return true;
            }
        }

        // Mixed mode (StatusNames = NativePage bilingual + StatusDescriptions = InGameText):
        // the live tooltip title is already formatted as "中文 (English)" by the native page.
        if (title.Length >= 5 && title[^1] == ')')
        {
            var hasChineseFallback = false;
            StatusLookupEntry fallbackEntry = default;
            string? fallbackEnglish = null;

            var searchFrom = 0;
            while (searchFrom < title.Length)
            {
                var openIdx = title.IndexOf(" (", searchFrom, StringComparison.Ordinal);
                if (openIdx <= 0)
                    break;

                var prefix = title[..openIdx].Trim();
                var suffix = title[(openIdx + 2)..^1].Trim();
                if (prefix.Length > 0 && suffix.Length > 0)
                {
                    if (hasCandidates)
                    {
                        if (_statusCandidatesByEnglish.TryGetValue(suffix, out var byEnglishCandidates)
                            && TrySelectStatusCandidate(byEnglishCandidates, rest, requiredChineseName: prefix, out var byEnglish))
                        {
                            entry = byEnglish;
                            englishTitle = suffix;
                            return true;
                        }

                        if (_statusCandidatesByChinese.TryGetValue(prefix, out var byChineseCandidates)
                            && ContainsCjk(prefix)
                            && TrySelectStatusCandidate(byChineseCandidates, rest, requiredChineseName: null, out var byChinese))
                        {
                            hasChineseFallback = true;
                            fallbackEntry = byChinese;
                            fallbackEnglish = suffix;
                        }
                    }
                    else
                    {
                        if (StatusByName.TryGetValue(suffix, out var byEnglish)
                            && string.Equals(prefix, byEnglish.ChineseName, StringComparison.Ordinal))
                        {
                            entry = byEnglish;
                            englishTitle = suffix;
                            return true;
                        }

                        // Keep scanning so a later split can match an exact (Chinese, English) pair;
                        // overwriting retains the longest Chinese prefix if we fall back after the loop.
                        if (_statusByChineseName.TryGetValue(prefix, out var byChinese)
                            && ContainsCjk(prefix))
                        {
                            hasChineseFallback = true;
                            fallbackEntry = byChinese;
                            fallbackEnglish = suffix;
                        }
                    }
                }

                searchFrom = openIdx + 2;
            }

            if (hasChineseFallback)
            {
                entry = fallbackEntry;
                englishTitle = fallbackEnglish;
                return true;
            }
        }

        entry = default;
        englishTitle = null;
        return false;
    }

    private static bool TrySelectStatusCandidate(
        StatusCandidate[] candidates,
        string rest,
        string? requiredChineseName,
        out StatusLookupEntry entry)
    {
        entry = default;
        var normRest = NormalizeStatusDescription(rest);
        if (normRest.Length == 0)
            return false;

        var hasSoftHyphenRest = TryNormalizeStatusWithoutSoftHyphenWraps(rest, normRest, out var softHyphenRest);
        var hasMatch = false;
        StatusLookupEntry bestMatch = default;

        foreach (var candidate in candidates)
        {
            if (requiredChineseName is not null
                && !string.Equals(candidate.ChineseName, requiredChineseName, StringComparison.Ordinal))
            {
                continue;
            }

            var matchesEnglish = candidate.NormalizedEnglishDescription.Length > 0
                && (string.Equals(candidate.NormalizedEnglishDescription, normRest, StringComparison.Ordinal)
                    || (hasSoftHyphenRest
                        && string.Equals(candidate.NormalizedEnglishDescription, softHyphenRest, StringComparison.Ordinal)));
            var matchesChinese = !matchesEnglish
                && candidate.NormalizedChineseDescription.Length > 0
                && (string.Equals(candidate.NormalizedChineseDescription, normRest, StringComparison.Ordinal)
                    || (hasSoftHyphenRest
                        && string.Equals(candidate.NormalizedChineseDescription, softHyphenRest, StringComparison.Ordinal)));

            if (!matchesEnglish && !matchesChinese)
                continue;

            var matched = new StatusLookupEntry(candidate.ChineseName, candidate.CleanDescription);
            if (!hasMatch || (string.IsNullOrEmpty(bestMatch.CleanDescription) && !string.IsNullOrEmpty(matched.CleanDescription)))
            {
                bestMatch = matched;
                hasMatch = true;
                if (!string.IsNullOrEmpty(bestMatch.CleanDescription))
                    break;
            }
        }

        if (!hasMatch)
            return false;

        entry = bestMatch;
        return true;
    }

    internal static string NormalizeStatusDescription(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var trimmed = text.Trim();
        var sb = new StringBuilder(trimmed.Length);
        var lastWasSpace = false;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < trimmed.Length && trimmed[i + 1] == '\n')
                    i++;

                if (!lastWasSpace && sb.Length > 0 && !EndsWithIntraWordDash(sb))
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            if (c == '\u00A0' || char.IsWhiteSpace(c))
            {
                if (!lastWasSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            sb.Append(c);
            lastWasSpace = false;
        }

        return sb.ToString().Trim();
    }

    private static bool EndsWithIntraWordDash(StringBuilder sb)
        => sb.Length >= 2
           && sb[^1] is '-' or '─' or '—' or '–'
           && sb[^2] != ' ';

    private static bool TryNormalizeStatusWithoutSoftHyphenWraps(
        string rawText,
        string primaryNormalized,
        out string fallbackNormalized)
    {
        fallbackNormalized = string.Empty;
        if (string.IsNullOrEmpty(rawText) || !ContainsSoftHyphenBreak(rawText))
            return false;

        var sb = new StringBuilder(rawText.Length);
        for (var i = 0; i < rawText.Length; i++)
        {
            if (rawText[i] == '-'
                && i > 0
                && !char.IsWhiteSpace(rawText[i - 1])
                && i + 1 < rawText.Length
                && rawText[i + 1] is '\r' or '\n')
            {
                i++;
                if (rawText[i] == '\r' && i + 1 < rawText.Length && rawText[i + 1] == '\n')
                    i++;
                continue;
            }

            sb.Append(rawText[i]);
        }

        var normalized = NormalizeStatusDescription(sb.ToString());
        if (normalized.Length == 0 || string.Equals(normalized, primaryNormalized, StringComparison.Ordinal))
            return false;

        fallbackNormalized = normalized;
        return true;
    }

    private static bool ContainsSoftHyphenBreak(string text)
    {
        for (var i = 1; i + 1 < text.Length; i++)
        {
            if (text[i] == '-' && !char.IsWhiteSpace(text[i - 1]) && text[i + 1] is '\r' or '\n')
                return true;
        }

        return false;
    }

    private static bool ContainsCjk(string text)
    {
        foreach (var ch in text)
        {
            if (ch is (>= '\u4E00' and <= '\u9FFF') or (>= '\u3400' and <= '\u4DBF'))
                return true;
        }

        return false;
    }

    public bool TryResolvePlaceName(string? englishText, bool showEnglish, out string formatted)
    {
        formatted = string.Empty;
        if (string.IsNullOrWhiteSpace(englishText))
            return false;

        var trimmed = englishText.Trim();
        if (trimmed.Length < 2 || LooksLikeCoordinates(trimmed))
            return false;

        if (!PlaceNameByText.TryGetValue(trimmed, out var chinese) || string.IsNullOrEmpty(chinese))
            return false;

        formatted = FormatBilingual(chinese, trimmed, showEnglish);
        return !string.Equals(formatted, englishText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Resolves a place name inside raw SeString bytes while preserving surrounding macros
    /// (such as inline flight wing <c>BitmapFontIcon.FlyZone</c> or color tags) and Private
    /// Use Area icon glyphs verbatim.
    /// </summary>
    public bool TryResolvePlaceNameSeString(
        ReadOnlySpan<byte> rawBytes,
        bool showEnglish,
        Func<string, bool, string>? fitPlainText,
        out string displayKey,
        out byte[] translatedUtf8)
    {
        displayKey = string.Empty;
        translatedUtf8 = [];
        if (rawBytes.IsEmpty)
            return false;

        var seString = new ReadOnlySeStringSpan(rawBytes);
        var hasDecorIcon = false;
        var matchedIndex = -1;
        var totalPayloadCount = 0;
        var prefix = string.Empty;
        var suffix = string.Empty;
        var fullTranslated = string.Empty;

        foreach (var payload in seString)
        {
            var currentIndex = totalPayloadCount++;
            if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                if (payload.MacroCode is MacroCode.Icon or MacroCode.Icon2)
                    hasDecorIcon = true;
                continue;
            }

            if (payload.Type != ReadOnlySePayloadType.Text || matchedIndex >= 0 || payload.Body.IsEmpty)
                continue;

            var text = Encoding.UTF8.GetString(payload.Body);
            if (!TrySplitPlaceCore(text, out var pPrefix, out var core, out var pSuffix, out var textHasPua))
                continue;

            if (TryResolvePlaceName(core, showEnglish, out var resolved))
            {
                matchedIndex = currentIndex;
                prefix = pPrefix;
                suffix = pSuffix;
                fullTranslated = resolved;
                if (textHasPua)
                    hasDecorIcon = true;
            }
        }

        if (matchedIndex < 0)
            return false;

        var fittedCore = fitPlainText is not null ? fitPlainText(fullTranslated, hasDecorIcon) : fullTranslated;
        var replacementText = string.Concat(prefix, fittedCore, suffix);
        var replacementByteCount = Encoding.UTF8.GetByteCount(replacementText);

        var outputByteCount = 0;
        var idx = 0;
        foreach (var payload in seString)
        {
            outputByteCount += idx == matchedIndex ? replacementByteCount : payload.EnvelopeByteLength;
            idx++;
        }

        var output = new byte[outputByteCount + 1];
        var cursor = 0;
        idx = 0;
        foreach (var payload in seString)
        {
            if (idx == matchedIndex)
            {
                Encoding.UTF8.GetBytes(replacementText, output.AsSpan(cursor, replacementByteCount));
                cursor += replacementByteCount;
            }
            else
            {
                cursor += payload.WriteEnvelopeTo(output.AsSpan(cursor));
            }

            idx++;
        }

        if (output.AsSpan(0, cursor).SequenceEqual(rawBytes))
            return false;

        displayKey = fullTranslated;
        translatedUtf8 = output;
        return true;
    }

    private static bool TrySplitPlaceCore(
        string text,
        out string prefix,
        out string core,
        out string suffix,
        out bool hasPua)
    {
        var start = 0;
        hasPua = false;
        while (start < text.Length && IsEdgeDecorOrSpace(text[start], ref hasPua))
            start++;

        var end = text.Length - 1;
        while (end >= start && IsEdgeDecorOrSpace(text[end], ref hasPua))
            end--;

        if (end < start)
        {
            prefix = string.Empty;
            core = string.Empty;
            suffix = string.Empty;
            return false;
        }

        prefix = text[..start];
        core = text[start..(end + 1)];
        suffix = text[(end + 1)..];
        return true;
    }

    private static bool IsEdgeDecorOrSpace(char c, ref bool hasPua)
    {
        if (c is >= '\uE000' and <= '\uF8FF')
        {
            hasPua = true;
            return true;
        }

        return char.IsWhiteSpace(c);
    }

    public static NativeSurfaceLookup BuildFromDataManager(
        IDataManager dataManager,
        NativeRawPageSource? primaryRaw,
        NativeRawPageSource? fallbackRaw,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
    {
        static List<(uint Id, string Name)> ReadSheetList<T>(
            IDataManager dm,
            Func<T, string> selector)
            where T : struct, IExcelRow<T>
        {
            var sheet = dm.GetExcelSheet<T>();
            if (sheet is null)
                return [];

            var list = new List<(uint Id, string Name)>(sheet.Count);
            foreach (var row in sheet)
            {
                var name = selector(row);
                if (!string.IsNullOrWhiteSpace(name))
                    list.Add((row.RowId, name));
            }

            return list;
        }

        var actions = dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>();
        var englishActions = new List<(uint Id, string Name)>(actions?.Count ?? 0);
        var playerActionIds = new HashSet<uint>();
        if (actions is not null)
        {
            foreach (var row in actions)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    englishActions.Add((row.RowId, name));

                if (row.IsPlayerAction || row.IsPvP)
                    playerActionIds.Add(row.RowId);
            }
        }

        var englishTraits = ReadSheetList<Trait>(dataManager, static r => r.Name.ExtractText());
        var englishCommands = ReadSheetList<MainCommand>(dataManager, static r => r.Name.ExtractText());

        var generalActions = dataManager.GetExcelSheet<GeneralAction>();
        var linkedGeneralActions = new List<(uint Id, uint ActionId, string Name)>(generalActions?.Count ?? 0);
        if (generalActions is not null)
        {
            foreach (var row in generalActions)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    linkedGeneralActions.Add((row.RowId, row.Action.RowId, name));
            }
        }

        var petActions = dataManager.GetExcelSheet<PetAction>();
        var linkedPetActions = new List<(uint Id, uint ActionId, string Name)>(petActions?.Count ?? 0);
        if (petActions is not null)
        {
            foreach (var row in petActions)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    linkedPetActions.Add((row.RowId, row.Action.RowId, name));
            }
        }

        var buddyActions = ReadSheetList<BuddyAction>(dataManager, static r => r.Name.ExtractText());
        var craftActions = ReadSheetList<CraftAction>(dataManager, static r => r.Name.ExtractText());
        var extraCommands = ReadSheetList<ExtraCommand>(dataManager, static r => r.Name.ExtractText());
        var companyActions = ReadSheetList<CompanyAction>(dataManager, static r => r.Name.ExtractText());
        var bgcArmyActions = ReadSheetList<BgcArmyAction>(dataManager, static r => r.Name.ExtractText());
        var actionComboRoutes = ReadSheetList<ActionComboRoute>(dataManager, static r => r.Name.ExtractText());
        var pvpSelectTraits = ReadSheetList<PvPSelectTrait>(dataManager, static r => r.Effect.ExtractText());
        var mkdTraits = ReadSheetList<MKDTrait>(dataManager, static r => r.Name.ExtractText());

        var performSheet = dataManager.GetExcelSheet<Perform>();
        var performs = new List<(uint Id, string Name, string InternalName)>(performSheet?.Count ?? 0);
        if (performSheet is not null)
        {
            foreach (var row in performSheet)
            {
                var name = row.Instrument.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    performs.Add((row.RowId, name, row.Name.ExtractText()));
            }
        }

        var aozActionSheet = dataManager.GetExcelSheet<AozAction>();
        var aozActionToActionId = new Dictionary<uint, uint>();
        if (aozActionSheet is not null)
        {
            foreach (var row in aozActionSheet)
            {
                if (row.Action.RowId != 0)
                    aozActionToActionId[row.RowId] = row.Action.RowId;
            }
        }

        var aozActionDescriptions = ReadSheetList<AozActionTransient>(
            dataManager,
            static r => r.Description.ExtractText());
        var actionDescriptions = ReadSheetList<ActionTransient>(
            dataManager,
            static r => r.Description.ExtractText());

        var statusSheet = dataManager.GetExcelSheet<Status>();
        var englishStatuses = new List<(uint Id, string Name)>(statusSheet?.Count ?? 0);
        var englishStatusDetails = new List<(uint Id, string Name, string Description)>(statusSheet?.Count ?? 0);
        if (statusSheet is not null)
        {
            foreach (var row in statusSheet)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    englishStatuses.Add((row.RowId, name));
                    englishStatusDetails.Add((row.RowId, name, row.Description.ExtractText()));
                }
            }
        }

        var places = dataManager.GetExcelSheet<PlaceName>();
        var aetherytes = dataManager.GetExcelSheet<Aetheryte>();
        var englishPlaces = new List<(uint Id, string Sheet, string Name)>((places?.Count ?? 0) + (aetherytes?.Count ?? 0));
        if (places is not null)
        {
            foreach (var row in places)
            {
                var name = row.Name.ExtractText();
                if (!string.IsNullOrWhiteSpace(name))
                    englishPlaces.Add((row.RowId, "PlaceName", name));

                var noArticle = row.NameNoArticle.ExtractText();
                if (!string.IsNullOrWhiteSpace(noArticle)
                    && !string.Equals(noArticle, name, StringComparison.Ordinal))
                {
                    englishPlaces.Add((row.RowId, "PlaceName", noArticle));
                }
            }
        }

        if (aetherytes is not null)
        {
            foreach (var row in aetherytes)
            {
                var singular = row.Singular.ExtractText();
                if (!string.IsNullOrWhiteSpace(singular))
                    englishPlaces.Add((row.RowId, "Aetheryte", singular));
            }
        }

        var primaryRawSheets = ReadRawActionSheets(primaryRaw);
        var fallbackRawSheets = ReadRawActionSheets(fallbackRaw);
        var questLookup = QuestLookup.BuildFromDataManager(
            dataManager,
            primaryRaw,
            fallbackRaw,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var dutyLookup = DutyLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var mapLookup = MapLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var shopLookup = ShopLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var collectibleLookup = CollectibleLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var menuLookup = MenuLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);
        var chatLogLookup = ChatLogLookup.BuildFromDataManager(
            dataManager,
            primaryRawSheets,
            fallbackRawSheets,
            primaryVariant,
            conversion);

        var extras = new NativeSurfaceExtraSheets(
            PlayerActionIds: playerActionIds,
            BuddyActions: buddyActions,
            CraftActions: craftActions,
            ExtraCommands: extraCommands,
            CompanyActions: companyActions,
            BgcArmyActions: bgcArmyActions,
            Performs: performs,
            ActionComboRoutes: actionComboRoutes,
            PvPSelectTraits: pvpSelectTraits,
            MkdTraits: mkdTraits,
            AozActionToActionId: aozActionToActionId,
            PrimaryRawSheets: primaryRawSheets,
            FallbackRawSheets: fallbackRawSheets,
            QuestLookup: questLookup,
            DutyLookup: dutyLookup,
            MapLookup: mapLookup,
            ShopLookup: shopLookup,
            CollectibleLookup: collectibleLookup,
            MenuLookup: menuLookup,
            ChatLogLookup: chatLogLookup,
            StatusDetails: englishStatusDetails,
            AozActionDescriptions: aozActionDescriptions,
            ActionDescriptions: actionDescriptions);

        return Build(
            primaryVariant,
            conversion,
            englishActions,
            englishTraits,
            englishCommands,
            englishStatuses,
            englishPlaces,
            linkedGeneralActions,
            linkedPetActions,
            extras);
    }

    public static NativeSurfaceLookup Build(
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyList<(uint Id, string Name)> englishActions,
        IReadOnlyList<(uint Id, string Name)> englishTraits,
        IReadOnlyList<(uint Id, string Name)> englishCommands,
        IReadOnlyList<(uint Id, string Name)> englishStatuses,
        IReadOnlyList<(uint Id, string Sheet, string Name)> englishPlaces,
        IReadOnlyList<(uint Id, uint ActionId, string Name)>? linkedGeneralActions = null,
        IReadOnlyList<(uint Id, uint ActionId, string Name)>? linkedPetActions = null,
        NativeSurfaceExtraSheets? extras = null)
    {
        var fallbackConversion = primaryVariant == ChineseVariant.Traditional
            ? ChineseConversion.SimplifiedToTraditional
            : ChineseConversion.TraditionalToSimplified;
        var primaryRaw = extras?.PrimaryRawSheets;
        var fallbackRaw = extras?.FallbackRawSheets;

        string? ResolveRawName(string sheet, uint rowId, int colIndex)
        {
            if (TryReadRawCellBytes(primaryRaw, fallbackRaw, sheet, rowId, colIndex, fallbackConversion, conversion, out var converted))
            {
                var plain = ExtractPlainText(converted).Trim();
                if (!IsReservedOrEmpty(plain) && !NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(plain)))
                    return plain;
            }

            return null;
        }

        DescSource ResolveRawDesc(string sheet, uint rowId, int colIndex)
        {
            if (!TryReadRawCellBytes(primaryRaw, fallbackRaw, sheet, rowId, colIndex, fallbackConversion, conversion, out var converted))
                return default;

            if (IsReservedOrEmpty(ExtractPlainText(converted)))
                return default;

            if (SeStringCompact.HasIfMacro(converted))
            {
                var macroString = new ReadOnlySeString(converted).ToMacroString();
                return string.IsNullOrWhiteSpace(macroString)
                    ? default
                    : new DescSource(macroString, null);
            }

            if (SeStringCompact.HasDynamicMacro(converted))
                return default;

            var nullTerminated = new byte[converted.Length + 1];
            Buffer.BlockCopy(converted, 0, nullTerminated, 0, converted.Length);
            return new DescSource(null, nullTerminated);
        }

        Dictionary<uint, DescSource> BuildDynamicDescriptions(string sheet, int colIndex)
        {
            var result = new Dictionary<uint, DescSource>();
            if (primaryRaw is not null && primaryRaw.TryGetValue(sheet, out var primarySheet))
            {
                foreach (var rowId in primarySheet.Keys)
                {
                    var desc = ResolveRawDesc(sheet, rowId, colIndex);
                    if (desc != default)
                        result[rowId] = desc;
                }
            }

            if (fallbackRaw is not null && fallbackRaw.TryGetValue(sheet, out var fallbackSheet))
            {
                foreach (var rowId in fallbackSheet.Keys)
                {
                    if (result.ContainsKey(rowId))
                        continue;

                    var desc = ResolveRawDesc(sheet, rowId, colIndex);
                    if (desc != default)
                        result[rowId] = desc;
                }
            }

            return result;
        }

        var actionById = new Dictionary<uint, string>(englishActions.Count);
        var actionDescById = new Dictionary<uint, string>();
        var actionDescSources = new Dictionary<uint, DescSource>();
        var actionNameByText = new Dictionary<string, string>(StringComparer.Ordinal);
        var playerActionIds = extras?.PlayerActionIds;
        var deferredMonsterActionNames = new List<(string English, string Chinese)>();

        foreach (var (id, en) in englishActions)
        {
            var cn = ResolveRawName("Action", id, 0);
            if (cn is not null)
            {
                actionById[id] = cn;
                var trimmed = en.Trim();
                if (playerActionIds is null || playerActionIds.Contains(id))
                    actionNameByText.TryAdd(trimmed, cn);
                else
                    deferredMonsterActionNames.Add((trimmed, cn));
            }

            var rawDesc = ResolveRawDesc("ActionTransient", id, 0);
            if (rawDesc != default)
            {
                actionDescSources[id] = rawDesc;
                if (rawDesc.LuminaTemplate is not null)
                    actionDescById[id] = rawDesc.LuminaTemplate;
            }
        }

        if (extras?.AozActionToActionId is { } aozMap)
        {
            foreach (var (aozId, actionId) in aozMap)
            {
                if (actionDescSources.ContainsKey(actionId))
                    continue;

                var aozDesc = ResolveRawDesc("AozActionTransient", aozId, 1);
                if (aozDesc != default)
                    actionDescSources[actionId] = aozDesc;
            }
        }

        // Index static (non-conditional) action descriptions by normalized English text so fixed
        // spellbook panels like AOZNotebook can translate selected descriptions on PreDraw.
        var actionDescByEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void IndexActionDescriptionsByEnglish(
            IReadOnlyList<(uint Id, string Description)>? rows,
            string sheetName,
            int colIndex)
        {
            if (rows is null || rows.Count == 0)
                return;

            foreach (var (id, enDesc) in rows)
            {
                var key = WrappedTextNormalizer.NormalizeKey(enDesc);
                if (key.Length == 0 || actionDescByEnglish.ContainsKey(key))
                    continue;

                if (!TryReadRawCellBytes(primaryRaw, fallbackRaw, sheetName, id, colIndex, fallbackConversion, conversion, out var converted))
                    continue;

                if (SeStringCompact.HasDynamicMacro(converted))
                    continue;

                var plain = ExtractPlainText(converted).Trim();
                if (IsReservedOrEmpty(plain) || NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(plain)))
                    continue;

                actionDescByEnglish.TryAdd(key, plain);
            }
        }

        IndexActionDescriptionsByEnglish(extras?.AozActionDescriptions, "AozActionTransient", 1);
        IndexActionDescriptionsByEnglish(extras?.ActionDescriptions, "ActionTransient", 0);

        var descSourcesByKind = new Dictionary<DetailKind, Dictionary<uint, DescSource>>
        {
            [DetailKind.Action] = actionDescSources,
        };
        var extraNamesByKind = new Dictionary<DetailKind, Dictionary<uint, string>>();

        var generalActionById = new Dictionary<uint, string>();
        var generalActionDescById = new Dictionary<uint, string>();
        var generalDescSources = new Dictionary<uint, DescSource>();
        if (linkedGeneralActions is not null)
        {
            foreach (var (id, actionId, en) in linkedGeneralActions)
            {
                var cn = ResolveRawName("GeneralAction", id, 0)
                         ?? (actionId != 0 && actionById.TryGetValue(actionId, out var linkedCn) ? linkedCn : null);
                if (cn is not null)
                {
                    generalActionById[id] = cn;
                    actionNameByText.TryAdd(en.Trim(), cn);
                }

                var rawDesc = ResolveRawDesc("GeneralAction", id, 1);
                if (rawDesc != default)
                {
                    generalDescSources[id] = rawDesc;
                }
                else if (actionId != 0 && actionDescSources.TryGetValue(actionId, out var linkedDesc))
                {
                    generalDescSources[id] = linkedDesc;
                    if (linkedDesc.LuminaTemplate is not null)
                        generalActionDescById[id] = linkedDesc.LuminaTemplate;
                }
            }
        }
        descSourcesByKind[DetailKind.GeneralAction] = generalDescSources;

        var petActionById = new Dictionary<uint, string>();
        var petActionDescById = new Dictionary<uint, string>();
        var petDescSources = new Dictionary<uint, DescSource>();
        if (linkedPetActions is not null)
        {
            foreach (var (id, actionId, en) in linkedPetActions)
            {
                var cn = ResolveRawName("PetAction", id, 0)
                         ?? (actionId != 0 && actionById.TryGetValue(actionId, out var linkedCn) ? linkedCn : null);
                if (cn is not null)
                {
                    petActionById[id] = cn;
                    actionNameByText.TryAdd(en.Trim(), cn);
                }

                var rawDesc = ResolveRawDesc("PetAction", id, 1);
                if (rawDesc != default)
                {
                    petDescSources[id] = rawDesc;
                }
                else if (actionId != 0 && actionDescSources.TryGetValue(actionId, out var linkedDesc))
                {
                    petDescSources[id] = linkedDesc;
                    if (linkedDesc.LuminaTemplate is not null)
                        petActionDescById[id] = linkedDesc.LuminaTemplate;
                }
            }
        }
        descSourcesByKind[DetailKind.PetOrder] = petDescSources;

        var traitById = new Dictionary<uint, string>(englishTraits.Count);
        var traitDescSources = new Dictionary<uint, DescSource>();
        foreach (var (id, en) in englishTraits)
        {
            var cn = ResolveRawName("Trait", id, 0);
            if (cn is not null)
            {
                traitById[id] = cn;
                actionNameByText.TryAdd(en.Trim(), cn);
            }

            var rawDesc = ResolveRawDesc("TraitTransient", id, 0);
            if (rawDesc != default)
                traitDescSources[id] = rawDesc;
        }
        descSourcesByKind[DetailKind.Trait] = traitDescSources;

        void PopulateKind(
            DetailKind kind,
            IReadOnlyList<(uint Id, string Name)>? rows,
            string nameSheet,
            int nameCol,
            string? descSheet,
            int descCol)
        {
            if (rows is null || rows.Count == 0)
                return;

            var names = new Dictionary<uint, string>(rows.Count);
            var descs = new Dictionary<uint, DescSource>();
            foreach (var (id, en) in rows)
            {
                var cn = ResolveRawName(nameSheet, id, nameCol);
                if (cn is not null)
                {
                    names[id] = cn;
                    actionNameByText.TryAdd(en.Trim(), cn);
                }

                if (descSheet is not null && descCol >= 0)
                {
                    var rawDesc = ResolveRawDesc(descSheet, id, descCol);
                    if (rawDesc != default)
                        descs[id] = rawDesc;
                }
            }

            extraNamesByKind[kind] = names;
            descSourcesByKind[kind] = descs;
        }

        PopulateKind(DetailKind.BuddyAction, extras?.BuddyActions, "BuddyAction", 0, "BuddyAction", 1);
        PopulateKind(DetailKind.CraftingAction, extras?.CraftActions, "CraftAction", 0, "CraftAction", 1);
        PopulateKind(DetailKind.ExtraCommand, extras?.ExtraCommands, "ExtraCommand", 0, "ExtraCommand", 1);
        PopulateKind(DetailKind.CompanyAction, extras?.CompanyActions, "CompanyAction", 0, "CompanyAction", 1);
        PopulateKind(DetailKind.BgcArmyAction, extras?.BgcArmyActions, "BgcArmyAction", 0, "BgcArmyActionTransient", 0);
        PopulateKind(DetailKind.ActionComboRoute, extras?.ActionComboRoutes, "ActionComboRoute", 0, "ActionComboRouteTransient", 0);
        PopulateKind(DetailKind.PvPSelectTrait, extras?.PvPSelectTraits, "PvPSelectTrait", 0, "PvPSelectTraitTransient", 0);
        PopulateKind(DetailKind.MKDTrait, extras?.MkdTraits, "MKDTrait", 0, "MKDTrait", 1);

        if (extras?.Performs is { Count: > 0 } performs)
        {
            var names = new Dictionary<uint, string>(performs.Count);
            var descs = new Dictionary<uint, DescSource>();
            foreach (var (id, en, internalName) in performs)
            {
                var col0 = ResolveRawName("Perform", id, 0);
                var col1 = ResolveRawName("Perform", id, 1);
                var cn = col0 is not null && !string.Equals(col0, internalName, StringComparison.Ordinal)
                    ? col0
                    : col1 is not null && !string.Equals(col1, internalName, StringComparison.Ordinal)
                        ? col1
                        : col0 ?? col1;
                if (cn is not null)
                {
                    names[id] = cn;
                    actionNameByText.TryAdd(en.Trim(), cn);
                }

                var rawDesc = ResolveRawDesc("PerformTransient", id, 0);
                if (rawDesc != default)
                    descs[id] = rawDesc;
            }

            extraNamesByKind[DetailKind.Perform] = names;
            descSourcesByKind[DetailKind.Perform] = descs;
        }

        // Monster/NPC actions fill any remaining text keys only after all player/UI sheets have registered.
        foreach (var (en, cn) in deferredMonsterActionNames)
            actionNameByText.TryAdd(en, cn);

        // MainCommand names resolve only via DetailKind.MainCommand; keeping them out of ActionNameByText
        // prevents window titles such as "Actions & Traits" from being translated on the Actions surface.
        var mainCommandById = new Dictionary<uint, string>(englishCommands.Count);
        var mainCommandDescById = new Dictionary<uint, string>();
        var mainCommandDescSources = new Dictionary<uint, DescSource>();
        foreach (var (id, _) in englishCommands)
        {
            var cn = ResolveRawName("MainCommand", id, 0);
            if (cn is not null)
                mainCommandById[id] = cn;

            var desc = ResolveRawDesc("MainCommand", id, 1);
            if (desc != default)
            {
                mainCommandDescSources[id] = desc;
                if (desc.LuminaTemplate is not null)
                    mainCommandDescById[id] = desc.LuminaTemplate;
            }
        }
        descSourcesByKind[DetailKind.MainCommand] = mainCommandDescSources;

        var statusByName = new Dictionary<string, StatusLookupEntry>(StringComparer.OrdinalIgnoreCase);
        var statusByChineseName = new Dictionary<string, StatusLookupEntry>(StringComparer.Ordinal);
        Dictionary<string, List<StatusCandidate>>? statusCandidateListsByEnglish = null;
        Dictionary<string, List<StatusCandidate>>? statusCandidateListsByChinese = null;
        Dictionary<uint, string>? englishStatusDescById = null;

        if (extras?.StatusDetails is { Count: > 0 } statusDetails)
        {
            statusCandidateListsByEnglish = new Dictionary<string, List<StatusCandidate>>(StringComparer.OrdinalIgnoreCase);
            statusCandidateListsByChinese = new Dictionary<string, List<StatusCandidate>>(StringComparer.Ordinal);
            englishStatusDescById = new Dictionary<uint, string>(statusDetails.Count);
            foreach (var (id, _, desc) in statusDetails)
                englishStatusDescById[id] = desc;
        }

        static void AddOrUpgradeStatusCandidate(
            Dictionary<string, List<StatusCandidate>> map,
            string key,
            StatusCandidate candidate)
        {
            if (!map.TryGetValue(key, out var list))
            {
                map[key] = [candidate];
                return;
            }

            for (var i = 0; i < list.Count; i++)
            {
                var existing = list[i];
                if (string.Equals(existing.ChineseName, candidate.ChineseName, StringComparison.Ordinal)
                    && string.Equals(existing.NormalizedEnglishDescription, candidate.NormalizedEnglishDescription, StringComparison.Ordinal))
                {
                    if (string.IsNullOrEmpty(existing.CleanDescription) && !string.IsNullOrEmpty(candidate.CleanDescription))
                        list[i] = candidate;
                    return;
                }
            }

            list.Add(candidate);
        }

        void IndexStatusRow(uint id, string en, string enDesc)
        {
            var cnName = ResolveRawName("Status", id, 0);
            if (cnName is null)
                return;

            var cleanDesc = string.Empty;
            if (TryReadRawCellBytes(primaryRaw, fallbackRaw, "Status", id, 1, fallbackConversion, conversion, out var descBytes)
                && !SeStringCompact.HasDynamicMacro(descBytes))
            {
                cleanDesc = ExtractPlainText(descBytes).Trim();
            }

            var enTrimmed = en.Trim();
            var entry = new StatusLookupEntry(cnName, cleanDesc);
            if (!statusByName.TryGetValue(enTrimmed, out var existingEn)
                || (string.IsNullOrEmpty(existingEn.CleanDescription) && !string.IsNullOrEmpty(cleanDesc)))
            {
                statusByName[enTrimmed] = entry;
            }

            if (!statusByChineseName.TryGetValue(cnName, out var existingCn)
                || (string.IsNullOrEmpty(existingCn.CleanDescription) && !string.IsNullOrEmpty(cleanDesc)))
            {
                statusByChineseName[cnName] = entry;
            }

            if (statusCandidateListsByEnglish is not null && statusCandidateListsByChinese is not null)
            {
                var candidate = new StatusCandidate(
                    cnName,
                    cleanDesc,
                    NormalizeStatusDescription(enDesc),
                    NormalizeStatusDescription(cleanDesc));
                AddOrUpgradeStatusCandidate(statusCandidateListsByEnglish, enTrimmed, candidate);
                AddOrUpgradeStatusCandidate(statusCandidateListsByChinese, cnName, candidate);
            }
        }

        if (extras?.StatusDetails is { Count: > 0 } providedStatusDetails && englishStatuses.Count == 0)
        {
            foreach (var (id, en, enDesc) in providedStatusDetails)
                IndexStatusRow(id, en, enDesc);
        }
        else
        {
            foreach (var (id, en) in englishStatuses)
            {
                var enDesc = englishStatusDescById is not null
                    && englishStatusDescById.TryGetValue(id, out var foundDesc)
                    ? foundDesc
                    : string.Empty;
                IndexStatusRow(id, en, enDesc);
            }
        }

        // Index Chinese names after English keys so mixed-mode Status tooltips
        // (StatusNames = NativePage, StatusDescriptions = InGameText) resolve cleanly.
        foreach (var (cnName, entry) in statusByChineseName)
            statusByName.TryAdd(cnName, entry);

        IReadOnlyDictionary<string, StatusCandidate[]>? statusCandidatesByEnglish = null;
        IReadOnlyDictionary<string, StatusCandidate[]>? statusCandidatesByChinese = null;
        if (statusCandidateListsByEnglish is not null && statusCandidateListsByChinese is not null)
        {
            var byEn = new Dictionary<string, StatusCandidate[]>(statusCandidateListsByEnglish.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in statusCandidateListsByEnglish)
                byEn[k] = v.ToArray();
            statusCandidatesByEnglish = byEn;

            var byCn = new Dictionary<string, StatusCandidate[]>(statusCandidateListsByChinese.Count, StringComparer.Ordinal);
            foreach (var (k, v) in statusCandidateListsByChinese)
                byCn[k] = v.ToArray();
            statusCandidatesByChinese = byCn;
        }

        var placeNameByText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, sheet, en) in englishPlaces)
        {
            var cn = ResolveRawName(sheet, id, 0);
            if (cn is not null)
                placeNameByText.TryAdd(en.Trim(), cn);
        }

        var mapLookup = extras?.MapLookup;
        if (mapLookup is null && (primaryRaw is not null || fallbackRaw is not null))
        {
            var placeRows = new List<(uint Id, string Name, string NameNoArticle)>();
            var aetheryteRows = new List<(uint Id, uint PlaceNameId, uint AethernetNameId, string Singular, string Plural)>();
            var townRows = new List<(uint Id, string Name)>();
            foreach (var (id, sheet, en) in englishPlaces)
            {
                if (string.Equals(sheet, "PlaceName", StringComparison.Ordinal))
                    placeRows.Add((id, en, string.Empty));
                else if (string.Equals(sheet, "Aetheryte", StringComparison.Ordinal))
                    aetheryteRows.Add((id, 0, 0, en, string.Empty));
                else if (string.Equals(sheet, "Town", StringComparison.Ordinal))
                    townRows.Add((id, en));
            }

            mapLookup = MapLookup.Build(
                primaryVariant,
                conversion,
                primaryRawSheets: primaryRaw,
                fallbackRawSheets: fallbackRaw,
                englishPlaces: placeRows,
                englishAetherytes: aetheryteRows,
                englishTowns: townRows);
        }

        if (mapLookup is not null)
        {
            foreach (var (en, cn) in mapLookup.PlaceNameByEnglish)
                placeNameByText.TryAdd(en, cn);
        }
        else
        {
            mapLookup = MapLookup.FromPlaceNamesOnly(placeNameByText);
        }

        var itemDescById = BuildDynamicDescriptions("Item", 2);
        var eventItemDescById = BuildDynamicDescriptions("EventItemHelp", 0);
        var questLookup = extras?.QuestLookup
            ?? (primaryRaw is not null || fallbackRaw is not null
                ? QuestLookup.Build(
                    primaryVariant,
                    conversion,
                    primaryRawSheets: primaryRaw,
                    fallbackRawSheets: fallbackRaw)
                : QuestLookup.Empty);
        var dutyLookup = extras?.DutyLookup
            ?? (primaryRaw is not null || fallbackRaw is not null
                ? DutyLookup.Build(
                    primaryVariant,
                    conversion,
                    primaryRawSheets: primaryRaw,
                    fallbackRawSheets: fallbackRaw)
                : DutyLookup.Empty);
        var shopLookup = extras?.ShopLookup
            ?? (primaryRaw is not null || fallbackRaw is not null
                ? ShopLookup.Build(
                    primaryVariant,
                    conversion,
                    primaryRawSheets: primaryRaw,
                    fallbackRawSheets: fallbackRaw)
                : ShopLookup.Empty);
        var collectibleLookup = extras?.CollectibleLookup
            ?? (primaryRaw is not null || fallbackRaw is not null
                ? CollectibleLookup.Build(
                    primaryVariant,
                    conversion,
                    primaryRawSheets: primaryRaw,
                    fallbackRawSheets: fallbackRaw)
                : CollectibleLookup.Empty);
        var menuLookup = extras?.MenuLookup
            ?? (primaryRaw is not null || fallbackRaw is not null
                ? MenuLookup.Build(
                    primaryVariant,
                    conversion,
                    primaryRawSheets: primaryRaw,
                    fallbackRawSheets: fallbackRaw)
                : MenuLookup.Empty);
        var chatLogLookup = extras?.ChatLogLookup
            ?? (primaryRaw is not null || fallbackRaw is not null
                ? ChatLogLookup.Build(
                    primaryVariant,
                    conversion,
                    primaryRawSheets: primaryRaw,
                    fallbackRawSheets: fallbackRaw)
                : ChatLogLookup.Empty);

        return new NativeSurfaceLookup(
            actionById,
            actionDescById,
            traitById,
            mainCommandById,
            mainCommandDescById,
            actionNameByText,
            statusByName,
            placeNameByText,
            generalActionById,
            generalActionDescById,
            petActionById,
            petActionDescById,
            extraNamesByKind,
            descSourcesByKind,
            statusByChineseName,
            itemDescById,
            eventItemDescById,
            questLookup,
            dutyLookup,
            mapLookup,
            shopLookup,
            collectibleLookup,
            menuLookup,
            chatLogLookup,
            statusCandidatesByEnglish,
            statusCandidatesByChinese,
            actionDescByEnglish);
    }

    private bool TryGetFirstDesc(
        DetailKind kind,
        uint primaryId,
        uint secondaryId,
        out DescSource desc)
    {
        if (_descSourcesByKind.TryGetValue(kind, out var map))
        {
            if (primaryId != 0 && map.TryGetValue(primaryId, out desc) && desc != default)
                return true;

            if (secondaryId != 0 && secondaryId != primaryId && map.TryGetValue(secondaryId, out desc) && desc != default)
                return true;
        }

        desc = default;
        return false;
    }

    private static bool TryEncodeLuminaMacro(string macroString, out byte[] nullTerminated)
    {
        nullTerminated = [];
        try
        {
            var builder = new SeStringBuilder();
            builder.AppendMacroString(macroString, default(MacroStringParseOptions));
            var data = builder.ToArray();
            if (data.Length == 0
                || Array.IndexOf(data, (byte)0) >= 0
                || !NativeSeString.TryValidate(data, out _)
                || SeStringCompact.HasDynamicMacro(data))
            {
                return false;
            }

            nullTerminated = new byte[data.Length + 1];
            Buffer.BlockCopy(data, 0, nullTerminated, 0, data.Length);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal static Dictionary<string, Dictionary<uint, byte[][]>>? ReadRawActionSheets(NativeRawPageSource? source)
    {
        if (source is null)
            return null;

        ReadOnlySpan<string> sheetNames =
        [
            "Action",
            "ActionTransient",
            "Trait",
            "TraitTransient",
            "MainCommand",
            "Status",
            "PlaceName",
            "Aetheryte",
            "HousingAethernet",
            "Weather",
            "FishingSpot",
            "GatheringPointName",
            "Town",
            "ExVersion",
            "GeneralAction",
            "BuddyAction",
            "PetAction",
            "CraftAction",
            "ExtraCommand",
            "CompanyAction",
            "BgcArmyAction",
            "BgcArmyActionTransient",
            "Perform",
            "PerformTransient",
            "ActionComboRoute",
            "ActionComboRouteTransient",
            "AozActionTransient",
            "PvPSelectTrait",
            "PvPSelectTraitTransient",
            "MKDTrait",
            "Item",
            "EventItem",
            "EventItemHelp",
            "GilShop",
            "SpecialShop",
            "SpecialShopItemCategory",
            "TopicSelect",
            "InclusionShop",
            "InclusionShopCategory",
            "InclusionShopWelcomText",
            "CollectablesShop",
            "CollectablesShopItemGroup",
            "DisposalShop",
            "DisposalShopFilterType",
            "FccShop",
            "GCShopItemCategory",
            "LotteryExchangeShop",
            "FittingShopCategory",
            "FittingShopItemSet",
            "TomestoneConvert",
            "Quest",
            "Leve",
            "JournalCategory",
            "JournalGenre",
            "JournalSection",
            "ContentFinderCondition",
            "ContentFinderConditionTransient",
            "ContentRoulette",
            "ContentType",
            "ContentUICategory",
            "ContentsNote",
            "DeepDungeon",
            "InstanceContentTextData",
            "MassivePcContentTextData",
            "PublicContentTextData",
            "WKSMissionText",
            "Companion",
            "CompanionTransient",
            "CompanionMove",
            "Pet",
            "MinionRace",
            "MinionSkillType",
            "Mount",
            "MountTransient",
            "Ornament",
            "OrnamentTransient",
            "Title",
            "Race",
            "Tribe",
            "GuardianDeity",
            "OnlineStatus",
            "Addon",
            "MainCommandCategory",
            "ConfigKey",
            "ClassJob",
            "BaseParam",
            "BeastTribe",
            "LogMessage",
            "LogFilter",
            "LogKind",
        ];

        var map = new Dictionary<string, Dictionary<uint, byte[][]>>(sheetNames.Length, StringComparer.Ordinal);
        foreach (var sheetName in sheetNames)
        {
            var rows = source.ReadSheetStrings(sheetName);
            if (rows is not null && rows.Count > 0)
                map[sheetName] = rows;
        }

        return map.Count > 0 ? map : null;
    }

    internal static bool TryReadRawCellBytes(
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRaw,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRaw,
        string sheet,
        uint rowId,
        int colIndex,
        ChineseConversion fallbackConversion,
        ChineseConversion outputConversion,
        out byte[] converted)
    {
        converted = [];
        byte[]? rawCell = null;
        var fromFallback = false;

        if (primaryRaw is not null
            && primaryRaw.TryGetValue(sheet, out var primarySheet)
            && primarySheet.TryGetValue(rowId, out var primaryCols)
            && (uint)colIndex < (uint)primaryCols.Length
            && primaryCols[colIndex].Length > 0)
        {
            var candidate = primaryCols[colIndex];
            if (!NativeTextScript.IsProbablyUntranslated(candidate))
                rawCell = candidate;
        }

        if (rawCell is null
            && fallbackRaw is not null
            && fallbackRaw.TryGetValue(sheet, out var fallbackSheet)
            && fallbackSheet.TryGetValue(rowId, out var fallbackCols)
            && (uint)colIndex < (uint)fallbackCols.Length
            && fallbackCols[colIndex].Length > 0)
        {
            var candidate = fallbackCols[colIndex];
            if (!NativeTextScript.IsProbablyUntranslated(candidate))
            {
                rawCell = candidate;
                fromFallback = true;
            }
        }

        if (rawCell is null)
            return false;

        var bytes = rawCell;
        if (fromFallback && fallbackConversion != ChineseConversion.None)
            bytes = ConvertRawBytes(bytes, fallbackConversion);

        if (outputConversion != ChineseConversion.None)
            bytes = ConvertRawBytes(bytes, outputConversion);

        if (bytes.Length == 0 || !NativeSeString.TryValidate(bytes, out _))
            return false;

        converted = bytes;
        return true;
    }

    internal static byte[] ConvertRawBytes(byte[] bytes, ChineseConversion conversion)
    {
        if (Array.IndexOf(bytes, (byte)0x02) < 0)
            return Encoding.UTF8.GetBytes(ChineseConverter.Convert(Encoding.UTF8.GetString(bytes), conversion));

        return NativeTextScript.ConvertLiterals(bytes, s => ChineseConverter.Convert(s, conversion));
    }

    private static string ExtractPlainText(ReadOnlySpan<byte> seStringBytes)
    {
        if (seStringBytes.IsEmpty)
            return string.Empty;

        if (!seStringBytes.Contains((byte)0x02))
            return Encoding.UTF8.GetString(seStringBytes);

        return new ReadOnlySeStringSpan(seStringBytes).ExtractText();
    }

    private static bool TryGetFirst(
        IReadOnlyDictionary<uint, string> map,
        uint primaryId,
        uint secondaryId,
        out string? value)
    {
        if (primaryId != 0 && map.TryGetValue(primaryId, out value))
            return true;

        if (secondaryId != 0 && secondaryId != primaryId && map.TryGetValue(secondaryId, out value))
            return true;

        value = null;
        return false;
    }

    private static bool IsReservedOrEmpty(string value)
        => string.IsNullOrWhiteSpace(value)
           || value.StartsWith("_rsv_", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeCoordinates(string text)
        => text.Contains("X:", StringComparison.OrdinalIgnoreCase)
           || text.Contains("Y:", StringComparison.OrdinalIgnoreCase);
}
