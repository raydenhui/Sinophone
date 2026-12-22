using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Pure gating, SeString preservation, and text-resolution rules for compatible-native
/// (<c>InGameText</c>) Codex &amp; Notes windows (<c>AkatsukiNote</c>, <c>WeeklyBingo</c>,
/// <c>MYCWarResultNotebook</c>, <c>VVDNotebook</c>, <c>MKDLoreBook</c>, <c>QuestRedo</c>, and
/// <c>RelicNoteBook</c>).
/// </summary>
internal static class CodexTextPolicy
{
    public const string AkatsukiNoteAddon = "AkatsukiNote";
    public const string WeeklyBingoAddon = "WeeklyBingo";
    public const string MycWarResultNotebookAddon = "MYCWarResultNotebook";
    public const string VvdNotebookAddon = "VVDNotebook";
    public const string MkdLoreBookAddon = "MKDLoreBook";
    public const string QuestRedoAddon = "QuestRedo";
    public const string RelicNoteBookAddon = "RelicNoteBook";

    public static readonly IReadOnlyList<string> SupportedAddons =
    [
        AkatsukiNoteAddon,
        WeeklyBingoAddon,
        MycWarResultNotebookAddon,
        VvdNotebookAddon,
        MkdLoreBookAddon,
        QuestRedoAddon,
        RelicNoteBookAddon,
    ];

    private static readonly HashSet<string> SupportedAddonSet =
        new(SupportedAddons, StringComparer.Ordinal);

    public static bool IsCodexInGameText(Configuration configuration)
        => configuration.Enabled
           && NativeUiPolicy.IsInGameText(configuration, TranslationSurface.CodexAndNotes);

    public static bool IsAddonEnabled(Configuration configuration, string addonName)
        => IsCodexInGameText(configuration)
           && SupportedAddonSet.Contains(addonName);

    private readonly record struct TranslateSeStringState(
        string AddonName,
        NativeSurfaceLookup Lookup);

    /// <summary>
    /// Translates a single visible text node inside a Codex &amp; Notes addon while preserving
    /// outer SeString formatting macros verbatim and re-encoding line breaks as binary SeString
    /// <c>NewLine</c> (<c>02 10 01 03</c>).
    /// </summary>
    public static bool TryTranslateSeString(
        string addonName,
        ReadOnlySpan<byte> rawBytes,
        NativeSurfaceLookup lookup,
        out string displayKey,
        out byte[] translatedUtf8,
        out bool isMultiLine,
        bool nodeIsMultiLine = false,
        Func<string, string>? fitPlainText = null)
    {
        var state = new TranslateSeStringState(addonName, lookup);
        return SeStringNodeText.TryTranslatePreservingOuterFormatting(
            rawBytes,
            in state,
            static (in TranslateSeStringState s, string plain, out string translated, out bool multiLine)
                => TryTranslatePlainText(s.AddonName, plain, s.Lookup, out translated, out multiLine),
            nodeIsMultiLine,
            fitPlainText,
            out displayKey,
            out translatedUtf8,
            out isMultiLine);
    }

    public static bool TryTranslatePlainText(
        string addonName,
        string? nodeText,
        NativeSurfaceLookup lookup,
        out string translated,
        out bool isMultiLine)
    {
        translated = string.Empty;
        isMultiLine = false;

        if (string.IsNullOrWhiteSpace(nodeText))
            return false;

        var trimmed = nodeText.Trim();
        if (trimmed.Length <= 1 || LooksNumericOrCounter(trimmed))
            return false;

        string? chinese = null;
        if (lookup.Codex.TryResolveCodexText(trimmed, out var codexCn))
        {
            chinese = codexCn;
        }
        else if (string.Equals(addonName, WeeklyBingoAddon, StringComparison.Ordinal)
                 && lookup.Duties.TryResolveDutyNameByEnglish(trimmed, out var dutyCn, out _))
        {
            chinese = dutyCn;
        }
        else if (string.Equals(addonName, RelicNoteBookAddon, StringComparison.Ordinal)
                 && (lookup.Duties.TryResolveDutyNameByEnglish(trimmed, out var relicDutyCn, out _)
                     || lookup.Maps.TryResolvePlaceNameByEnglish(trimmed, out relicDutyCn)
                     || lookup.Quests.TryResolveLeveNameByEnglish(trimmed, out relicDutyCn)))
        {
            chinese = relicDutyCn;
        }
        else if (lookup.Menus.TryResolveMenuLabel(trimmed, out var menuCn))
        {
            chinese = menuCn;
        }

        if (string.IsNullOrWhiteSpace(chinese) || string.Equals(chinese, trimmed, StringComparison.Ordinal))
            return false;

        translated = chinese;
        isMultiLine = nodeText.IndexOfAny(['\r', '\n']) >= 0
                      || chinese.IndexOf('\n') >= 0;
        return true;
    }

    public static NodeFitMode FitModeFor(bool isMultiLine, bool isAutoAdjustSingleLine = false)
        => isMultiLine
            ? NodeFitMode.WrapMultiLine
            : isAutoAdjustSingleLine
                ? NodeFitMode.GrowSingleLine
                : NodeFitMode.PreserveLayout;

    private static bool LooksNumericOrCounter(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsLetter(text[i]))
                return false;
        }

        return true;
    }
}
