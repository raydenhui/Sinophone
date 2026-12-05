using Dalamud.Game.Gui;
using Sinophone.Native;

namespace Sinophone.NativeUi;

public readonly record struct ActionTooltipResult(
    string FormattedName,
    byte[]? EncodedDescriptionUtf8);

public readonly record struct StatusLookupEntry(
    string ChineseName,
    string CleanDescription);

/// <summary>
/// Prebuilt in-memory lookup tables for compatible native (<c>InGameText</c>) rendering of
/// actions, traits, main commands, status tooltips, and place/aetheryte names.
/// </summary>
public sealed class NativeSurfaceLookup
{
    public NativeSurfaceLookup(
        IReadOnlyDictionary<uint, string> actionById,
        IReadOnlyDictionary<uint, string> actionDescById,
        IReadOnlyDictionary<uint, string> traitById,
        IReadOnlyDictionary<uint, string> mainCommandById,
        IReadOnlyDictionary<uint, string> mainCommandDescById,
        IReadOnlyDictionary<string, string> actionNameByText,
        IReadOnlyDictionary<string, StatusLookupEntry> statusByName,
        IReadOnlyDictionary<string, string> placeNameByText)
    {
        ActionById = actionById;
        ActionDescById = actionDescById;
        TraitById = traitById;
        MainCommandById = mainCommandById;
        MainCommandDescById = mainCommandDescById;
        ActionNameByText = actionNameByText;
        StatusByName = statusByName;
        PlaceNameByText = placeNameByText;
    }

    public IReadOnlyDictionary<uint, string> ActionById { get; }
    public IReadOnlyDictionary<uint, string> ActionDescById { get; }
    public IReadOnlyDictionary<uint, string> TraitById { get; }
    public IReadOnlyDictionary<uint, string> MainCommandById { get; }
    public IReadOnlyDictionary<uint, string> MainCommandDescById { get; }
    public IReadOnlyDictionary<string, string> ActionNameByText { get; }
    public IReadOnlyDictionary<string, StatusLookupEntry> StatusByName { get; }
    public IReadOnlyDictionary<string, string> PlaceNameByText { get; }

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
        out ActionTooltipResult result)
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
        if (!string.IsNullOrWhiteSpace(rawDesc)
            && !rawDesc.Contains("<If(", StringComparison.OrdinalIgnoreCase)
            && LuminaMacroEncoder.TryEncode(rawDesc, out var bytes, out _)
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
    {
        formatted = string.Empty;
        if (string.IsNullOrWhiteSpace(englishText))
            return false;

        var newlineIndex = englishText.IndexOfAny(['\r', '\n']);
        var title = (newlineIndex < 0 ? englishText : englishText[..newlineIndex]).Trim();
        if (title.Length == 0 || !StatusByName.TryGetValue(title, out var entry))
            return false;

        var translatedTitle = FormatBilingual(entry.ChineseName, title, showEnglish);
        if (newlineIndex < 0)
        {
            formatted = translatedTitle;
            return !string.Equals(formatted, englishText, StringComparison.Ordinal);
        }

        if (!string.IsNullOrWhiteSpace(entry.CleanDescription))
        {
            formatted = $"{translatedTitle}\n{entry.CleanDescription}";
            return !string.Equals(formatted, englishText, StringComparison.Ordinal);
        }

        var rest = englishText[newlineIndex..];
        formatted = translatedTitle + rest;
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
            englishPlaces);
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
        IReadOnlyList<(uint Id, string Sheet, string Name)> englishPlaces)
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
            placeNameByText);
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
