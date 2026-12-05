using Dalamud.Game.Gui;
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
        if (op.Equals("GreaterThanOrEqualTo", StringComparison.OrdinalIgnoreCase))
            return leftVal >= rightVal;
        if (op.Equals("GreaterThan", StringComparison.OrdinalIgnoreCase))
            return leftVal > rightVal;
        if (op.Equals("LessThanOrEqualTo", StringComparison.OrdinalIgnoreCase))
            return leftVal <= rightVal;
        if (op.Equals("LessThan", StringComparison.OrdinalIgnoreCase))
            return leftVal < rightVal;

        return null;
    }

    private static bool TryReadParameter(ReadOnlySpan<char> expr, PlayerParameterContext context, out int value)
    {
        value = 0;
        const string prefix = "PlayerParameter(";
        if (!expr.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !expr.EndsWith(")"))
            return false;

        var idSpan = expr[prefix.Length..^1].Trim();
        if (!int.TryParse(idSpan, System.Globalization.CultureInfo.InvariantCulture, out var id))
            return false;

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
/// Prebuilt in-memory lookup tables for compatible native (<c>InGameText</c>) rendering of
/// actions, traits, main commands, status tooltips, and place/aetheryte names.
/// </summary>
public sealed class NativeSurfaceLookup
{
    private static readonly IReadOnlyDictionary<uint, string> EmptyUintMap = new Dictionary<uint, string>();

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
        string? rawDesc = null;

        switch (kind)
        {
            case DetailKind.Trait:
                TryGetFirst(TraitById, actionId, baseActionId, out chineseName);
                break;
            case DetailKind.MainCommand:
                if (TryGetFirst(MainCommandById, actionId, baseActionId, out chineseName))
                    TryGetFirst(MainCommandDescById, actionId, baseActionId, out rawDesc);
                break;
            case DetailKind.GeneralAction:
                if (TryGetFirst(GeneralActionById, actionId, baseActionId, out chineseName))
                    TryGetFirst(GeneralActionDescById, actionId, baseActionId, out rawDesc);
                break;
            case DetailKind.PetOrder:
                if (TryGetFirst(PetActionById, actionId, baseActionId, out chineseName))
                    TryGetFirst(PetActionDescById, actionId, baseActionId, out rawDesc);
                break;
            default:
                if (TryGetFirst(ActionById, actionId, baseActionId, out chineseName))
                    TryGetFirst(ActionDescById, actionId, baseActionId, out rawDesc);
                break;
        }

        if (string.IsNullOrEmpty(chineseName) && !string.IsNullOrWhiteSpace(englishName))
            ActionNameByText.TryGetValue(englishName.Trim(), out chineseName);

        if (string.IsNullOrEmpty(chineseName))
            return false;

        byte[]? encodedDesc = null;
        var evaluatedDesc = rawDesc is null
            ? null
            : ActionDescriptionEvaluator.TryEvaluate(rawDesc, playerContext);
        if (!string.IsNullOrWhiteSpace(evaluatedDesc)
            && LuminaMacroEncoder.TryEncode(evaluatedDesc, out var bytes, out _)
            && bytes.Length > 0)
        {
            var nullTerminated = new byte[bytes.Length + 1];
            Buffer.BlockCopy(bytes, 0, nullTerminated, 0, bytes.Length);
            encodedDesc = nullTerminated;
        }

        result = new ActionTooltipResult(
            FormatBilingual(chineseName, englishName, showEnglish),
            encodedDesc);
        return true;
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
        var title = (newlineIndex < 0 ? englishText : englishText[..newlineIndex]).Trim();
        if (title.Length == 0 || !StatusByName.TryGetValue(title, out var entry))
            return false;

        var titleText = translateName
            ? FormatBilingual(entry.ChineseName, title, showEnglish)
            : title;

        if (newlineIndex < 0)
        {
            formatted = titleText;
            return !string.Equals(formatted, englishText, StringComparison.Ordinal);
        }

        if (translateDescription && !string.IsNullOrWhiteSpace(entry.CleanDescription))
        {
            formatted = $"{titleText}\n{entry.CleanDescription}";
            return !string.Equals(formatted, englishText, StringComparison.Ordinal);
        }

        var rest = englishText[newlineIndex..];
        formatted = titleText + rest;
        return !string.Equals(formatted, englishText, StringComparison.Ordinal);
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
        NativeSheetIndex primary,
        NativeSheetIndex? fallback,
        ChineseVariant primaryVariant,
        ChineseConversion conversion)
    {
        var actions = dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>();
        var traits = dataManager.GetExcelSheet<Trait>();
        var commands = dataManager.GetExcelSheet<MainCommand>();
        var generalActions = dataManager.GetExcelSheet<GeneralAction>();
        var petActions = dataManager.GetExcelSheet<PetAction>();
        var statuses = dataManager.GetExcelSheet<Status>();
        var places = dataManager.GetExcelSheet<PlaceName>();
        var aetherytes = dataManager.GetExcelSheet<Aetheryte>();

        var englishActions = new List<(uint Id, string Name)>(actions.Count);
        foreach (var row in actions)
        {
            var name = row.Name.ExtractText();
            if (!string.IsNullOrWhiteSpace(name))
                englishActions.Add((row.RowId, name));
        }

        var englishTraits = new List<(uint Id, string Name)>(traits.Count);
        foreach (var row in traits)
        {
            var name = row.Name.ExtractText();
            if (!string.IsNullOrWhiteSpace(name))
                englishTraits.Add((row.RowId, name));
        }

        var englishCommands = new List<(uint Id, string Name)>(commands.Count);
        foreach (var row in commands)
        {
            var name = row.Name.ExtractText();
            if (!string.IsNullOrWhiteSpace(name))
                englishCommands.Add((row.RowId, name));
        }

        var linkedGeneralActions = new List<(uint Id, uint ActionId, string Name)>(generalActions.Count);
        foreach (var row in generalActions)
        {
            var name = row.Name.ExtractText();
            if (!string.IsNullOrWhiteSpace(name) && row.Action.RowId != 0)
                linkedGeneralActions.Add((row.RowId, row.Action.RowId, name));
        }

        var linkedPetActions = new List<(uint Id, uint ActionId, string Name)>(petActions.Count);
        foreach (var row in petActions)
        {
            var name = row.Name.ExtractText();
            if (!string.IsNullOrWhiteSpace(name) && row.Action.RowId != 0)
                linkedPetActions.Add((row.RowId, row.Action.RowId, name));
        }

        var englishStatuses = new List<(uint Id, string Name)>(statuses.Count);
        foreach (var row in statuses)
        {
            var name = row.Name.ExtractText();
            if (!string.IsNullOrWhiteSpace(name))
                englishStatuses.Add((row.RowId, name));
        }

        var englishPlaces = new List<(uint Id, string Sheet, string Name)>(places.Count + aetherytes.Count);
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

        foreach (var row in aetherytes)
        {
            var singular = row.Singular.ExtractText();
            if (!string.IsNullOrWhiteSpace(singular))
                englishPlaces.Add((row.RowId, "Aetheryte", singular));
        }

        return Build(
            primary,
            fallback,
            primaryVariant,
            conversion,
            englishActions,
            englishTraits,
            englishCommands,
            englishStatuses,
            englishPlaces,
            linkedGeneralActions,
            linkedPetActions);
    }

    public static NativeSurfaceLookup Build(
        NativeSheetIndex primary,
        NativeSheetIndex? fallback,
        ChineseVariant primaryVariant,
        ChineseConversion conversion,
        IReadOnlyList<(uint Id, string Name)> englishActions,
        IReadOnlyList<(uint Id, string Name)> englishTraits,
        IReadOnlyList<(uint Id, string Name)> englishCommands,
        IReadOnlyList<(uint Id, string Name)> englishStatuses,
        IReadOnlyList<(uint Id, string Sheet, string Name)> englishPlaces,
        IReadOnlyList<(uint Id, uint ActionId, string Name)>? linkedGeneralActions = null,
        IReadOnlyList<(uint Id, uint ActionId, string Name)>? linkedPetActions = null)
    {
        var fallbackConversion = primaryVariant == ChineseVariant.Traditional
            ? ChineseConversion.SimplifiedToTraditional
            : ChineseConversion.TraditionalToSimplified;

        string? ResolveCell(string sheet, uint rowId, string column)
        {
            string? text = null;
            if (primary.TryGet(sheet, rowId, column, out var primaryText) && !IsReservedOrEmpty(primaryText))
                text = primaryText;

            if ((text is null || NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(text)))
                && fallback is not null
                && fallback.TryGet(sheet, rowId, column, out var fbText)
                && !IsReservedOrEmpty(fbText))
            {
                text = ChineseConverter.Convert(fbText, fallbackConversion);
            }

            return text is null ? null : ChineseConverter.Convert(text, conversion);
        }

        var actionById = new Dictionary<uint, string>(englishActions.Count);
        var actionDescById = new Dictionary<uint, string>();
        var actionNameByText = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, en) in englishActions)
        {
            var cn = ResolveCell("Action", id, "Name");
            if (cn is not null)
            {
                actionById[id] = cn;
                actionNameByText.TryAdd(en.Trim(), cn);
            }

            var desc = ResolveCell("ActionTransient", id, "Description");
            if (desc is not null)
                actionDescById[id] = desc;
        }

        var generalActionById = new Dictionary<uint, string>();
        var generalActionDescById = new Dictionary<uint, string>();
        if (linkedGeneralActions is not null)
        {
            foreach (var (id, actionId, en) in linkedGeneralActions)
            {
                if (actionById.TryGetValue(actionId, out var cn))
                {
                    generalActionById[id] = cn;
                    actionNameByText.TryAdd(en.Trim(), cn);
                }

                if (actionDescById.TryGetValue(actionId, out var desc))
                    generalActionDescById[id] = desc;
            }
        }

        var petActionById = new Dictionary<uint, string>();
        var petActionDescById = new Dictionary<uint, string>();
        if (linkedPetActions is not null)
        {
            foreach (var (id, actionId, en) in linkedPetActions)
            {
                if (actionById.TryGetValue(actionId, out var cn))
                {
                    petActionById[id] = cn;
                    actionNameByText.TryAdd(en.Trim(), cn);
                }

                if (actionDescById.TryGetValue(actionId, out var desc))
                    petActionDescById[id] = desc;
            }
        }

        var traitById = new Dictionary<uint, string>(englishTraits.Count);
        foreach (var (id, en) in englishTraits)
        {
            var cn = ResolveCell("Trait", id, "Name");
            if (cn is not null)
            {
                traitById[id] = cn;
                actionNameByText.TryAdd(en.Trim(), cn);
            }
        }

        var mainCommandById = new Dictionary<uint, string>(englishCommands.Count);
        var mainCommandDescById = new Dictionary<uint, string>();
        foreach (var (id, en) in englishCommands)
        {
            var cn = ResolveCell("MainCommand", id, "Name");
            if (cn is not null)
            {
                mainCommandById[id] = cn;
                actionNameByText.TryAdd(en.Trim(), cn);
            }

            var desc = ResolveCell("MainCommand", id, "Description");
            if (desc is not null)
                mainCommandDescById[id] = desc;
        }

        var statusByName = new Dictionary<string, StatusLookupEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, en) in englishStatuses)
        {
            var cnName = ResolveCell("Status", id, "Name");
            if (cnName is null)
                continue;

            var rawDesc = ResolveCell("Status", id, "Description");
            var cleanDesc = string.IsNullOrWhiteSpace(rawDesc) || rawDesc.Contains("<If(", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : MacroNormalizer.CleanForDisplay(rawDesc).Trim();
            statusByName.TryAdd(en.Trim(), new StatusLookupEntry(cnName, cleanDesc));
        }

        var placeNameByText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, sheet, en) in englishPlaces)
        {
            var col = sheet == "Aetheryte" ? "Singular" : "Name";
            var cn = ResolveCell(sheet, id, col);
            if (cn is not null)
                placeNameByText.TryAdd(en.Trim(), cn);
        }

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
            petActionDescById);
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
