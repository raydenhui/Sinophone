using Sinophone.Data;
using Sinophone.Diagnostics;
using Sinophone.Display;

namespace Sinophone.Handlers;

/// <summary>
/// Pure lookup, gating, speaker-name, scene-memory, and layout policy helpers for
/// <see cref="TalkHandler"/>. Kept outside the unsafe addon hook class so coverage tracks them.
/// </summary>
internal static class TalkTextPolicy
{
    internal const string TalkAddonName = "Talk";
    internal const string TalkSubtitleAddonName = "TalkSubtitle";

    internal static bool IsTalk(string addonName)
        => string.Equals(addonName, TalkAddonName, StringComparison.Ordinal);

    internal static bool IsSubtitle(string addonName)
        => string.Equals(addonName, TalkSubtitleAddonName, StringComparison.Ordinal);

    /// <summary>
    /// The first line of a line, shortened for a log. An empty result means the text
    /// starts with a line break, which draws as a blank first line.
    /// </summary>
    internal static string FirstLineOf(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "(empty)";

        var end = text.IndexOfAny(['\r', '\n']);
        var line = end < 0 ? text : text[..end];

        if (line.Length == 0)
            return "(blank line first)";

        return line.Length > 24 ? string.Concat(line.AsSpan(0, 24), "...") : line;
    }

    internal static ushort ComputeRepairedTalkWidth(ushort currentWidth, ushort containerWidth, float nodeX)
    {
        if (currentWidth >= 120 || containerWidth < 240)
            return 0;

        var leftMargin = nodeX > 0 && nodeX < containerWidth / 3f ? (int)MathF.Round(nodeX) : 64;
        var rightMargin = Math.Max(leftMargin, 64);
        var repaired = containerWidth - leftMargin - rightMargin;
        return repaired >= 120 ? (ushort)repaired : (ushort)0;
    }

    /// <summary>
    /// True when the Chinese in the addon's values came from the layout hook, so the
    /// line is already translated and must not be looked up or written again.
    /// </summary>
    internal static bool IsLaidOutByHook(string? englishText, string? laidOutChineseText)
        => !string.IsNullOrEmpty(laidOutChineseText)
           && string.Equals(englishText, laidOutChineseText, StringComparison.Ordinal);

    /// <summary>
    /// True when the translation should go into the game's own window. Native mode covers
    /// <c>Talk</c> and <c>TalkSubtitle</c>. A failed write falls back to the overlay.
    /// </summary>
    internal static bool ShouldUseNativeText(Configuration configuration, string addonName)
    {
        if (!IsTalk(addonName) && !IsSubtitle(addonName))
            return false;

        var surface = IsSubtitle(addonName) ? TranslationSurface.Subtitle : TranslationSurface.Talk;
        return NativeUiPolicy.IsInGameText(configuration, surface);
    }

    /// <summary>
    /// True when the addon's Chinese can be drawn natively. A subtitle is laid out from its
    /// <c>AtkValues</c>, so it needs that hook; without it the overlay is the only surface.
    /// </summary>
    internal static bool ShouldWriteNativeText(
        Configuration configuration,
        string addonName,
        bool valuesHooked)
        => ShouldUseNativeText(configuration, addonName)
           && (!IsSubtitle(addonName) || valuesHooked);

    /// <summary>
    /// True when the Chinese written into the game's dialogue box has to be put back on
    /// each draw. Talk only: a subtitle is drawn from its values, so nothing is written into
    /// its nodes to reapply. This runs every frame while the addon is visible, so it stays a
    /// plain setting check; the draw-time compare lives in <see cref="NativeTextWriter.Reapply"/>.
    /// </summary>
    internal static bool ShouldReapplyNativeText(Configuration configuration, string addonName)
        => configuration.Enabled && IsTalk(addonName) && ShouldUseNativeText(configuration, addonName);

    /// <summary>
    /// Attaches a verified <c>InstanceContentTextData</c> row id for an instanced
    /// <c>TalkSubtitle</c> line, checking the active subtitle clip before the content director.
    /// </summary>
    internal static DialogueContext ApplySubtitleInstanceContentIdentity(
        TranslationStore store,
        string? englishText,
        DialogueContext context,
        InstanceContentTextClipSnapshot? clip,
        Func<string?, DialogueRowId?>? readDirectorRow,
        FailureTrace? trace = null)
    {
        if (context.Row is not null || context.ScriptRow is not null || string.IsNullOrWhiteSpace(englishText))
            return context;

        if (clip is { HasRow: true, IsSubtitle: true })
        {
            var clipRow = new DialogueRowId("InstanceContentTextData", clip.Value.RowId, "Text");
            if (store.VerifyRowText(clipRow, englishText) != RowTextMatch.Mismatch)
            {
                trace?.Step("subtitle.clip", "hit", $"InstanceContentTextData row {clip.Value.RowId}");
                return context with { Row = clipRow };
            }

            trace?.Step("subtitle.clip", "mismatch", $"InstanceContentTextData row {clip.Value.RowId}");
        }

        if (readDirectorRow?.Invoke(englishText) is { } directorRow)
        {
            if (store.VerifyRowText(directorRow, englishText) != RowTextMatch.Mismatch)
            {
                trace?.Step("subtitle.director", "hit", $"InstanceContentTextData row {directorRow.RowId}");
                return context with { Row = directorRow };
            }

            trace?.Step("subtitle.director", "mismatch", $"InstanceContentTextData row {directorRow.RowId}");
        }

        return context;
    }

    internal static DialogueContext ApplySceneMemory(
        Dictionary<string, uint> dialogScenes,
        TranslationStore store,
        string addonName,
        string? englishText,
        DialogueContext context,
        PluginLog? log = null)
    {
        if (context.CutsceneId != 0)
        {
            dialogScenes[addonName] = context.CutsceneId;
            return context;
        }

        if (store.TryGetCutsceneId(englishText, out var scene))
        {
            dialogScenes[addonName] = scene;
            return context with { CutsceneId = scene };
        }

        if (dialogScenes.TryGetValue(addonName, out var remembered) && remembered != 0)
        {
            log?.Debug(
                "{Addon}: using scene {Scene} remembered from an earlier line for {Text}.",
                addonName, remembered, englishText ?? string.Empty);
            return context with { CutsceneId = remembered };
        }

        return context;
    }

    /// <summary>
    /// Decides what the overlay should show for one dialogue line. Pure apart from
    /// the store lookup, so tests can call it without building addon args.
    /// Returns null when nothing should be shown.
    /// </summary>
    internal static TalkHandler.OverlayContent? Resolve(
        TranslationStore store,
        Configuration configuration,
        string? englishText,
        string? englishName,
        DialogueContext context = default,
        IReadOnlyList<int>? integerParameters = null,
        FailureTrace? trace = null)
    {
        if (string.IsNullOrWhiteSpace(englishText))
        {
            trace?.Step("talk.text", "empty");
            return null;
        }

        var hasLineAlias = store.TryGetLineSpeakerAlias(englishText, out var aliasEnglish, out var aliasChinese);
        string? rawSpeakerName;
        string? dialogueSpeakerName;
        if (hasLineAlias)
        {
            rawSpeakerName = aliasEnglish;
            dialogueSpeakerName = aliasEnglish;
        }
        else
        {
            var alias = MacroNormalizer.ExtractSpeakerPrefix(englishText);
            if (alias.Length > 0)
            {
                rawSpeakerName = alias;
                dialogueSpeakerName = alias;
            }
            else
            {
                rawSpeakerName = englishName;
                dialogueSpeakerName = RecoverEnglishSpeakerName(store, englishName);
            }
        }

        trace?.Input("name", dialogueSpeakerName);

        var hasText = store.TryGetDialogue(englishText, in context, dialogueSpeakerName, out var chineseText, trace);
        trace?.Step("talk.text", hasText ? "hit" : "miss");

        if (!hasText && configuration.HideWhenNoTranslation)
        {
            trace?.Step("display", "hidden");
            return null;
        }

        var speakerName = !configuration.ShowSpeakerName
            ? string.Empty
            : hasLineAlias
                ? FormatSpeakerName(aliasChinese, aliasEnglish, configuration.TalkSettings.ShowEnglish)
                : ResolveSpeakerName(store, configuration, rawSpeakerName, trace);

        var styledText = MacroNormalizer.ResolveIntegerParameters(chineseText, integerParameters);
        store.TryGetStyle(styledText, out var style);

        return new TalkHandler.OverlayContent(styledText, speakerName, style);
    }

    /// <summary>
    /// Formats a speaker name for display, appending the English name in parentheses when
    /// <paramref name="showEnglish"/> is true and the name is not intentionally masked.
    /// </summary>
    internal static string FormatSpeakerName(string? chineseName, string? englishName, bool showEnglish = true)
    {
        var chinese = chineseName?.Trim() ?? string.Empty;
        var english = englishName?.Trim() ?? string.Empty;

        if (chinese.Length == 0)
            return english;

        // A masked name such as "???" is intentional. Do not reveal the English
        // name next to it.
        if (chinese.All(static ch => ch is '?' or '？'))
            return chinese;

        if (!showEnglish || english.Length == 0 || string.Equals(chinese, english, StringComparison.Ordinal))
            return chinese;

        return $"{chinese} ({english})";
    }

    /// <summary>
    /// Resolves a raw speaker name (English, bilingual <c>中文 (English)</c>, or paged Chinese)
    /// according to <see cref="Configuration.ShowSpeakerName"/> and <see cref="Configuration.TalkSettings"/>.
    /// </summary>
    internal static string ResolveSpeakerName(
        TranslationStore store,
        Configuration configuration,
        string? rawName,
        FailureTrace? trace = null)
    {
        if (!configuration.ShowSpeakerName || string.IsNullOrWhiteSpace(rawName))
            return string.Empty;

        var showEnglish = configuration.TalkSettings.ShowEnglish;
        var trimmed = rawName.Trim();

        if (TrySplitBilingualName(trimmed, out var splitChinese, out var splitEnglish))
            return FormatSpeakerName(splitChinese, splitEnglish, showEnglish);

        if (store.TryGetName(trimmed, out var chineseName, trace))
            return FormatSpeakerName(chineseName, trimmed, showEnglish);

        if (ContainsHan(trimmed))
        {
            return showEnglish && store.TryGetEnglishSpeakerName(trimmed, out var reversedEnglish)
                ? FormatSpeakerName(trimmed, reversedEnglish, showEnglish: true)
                : trimmed;
        }

        trace?.Step("talk.name", "miss");
        return trimmed;
    }

    /// <summary>
    /// Extracts the English speaker name from a bilingual or Chinese-only paged speaker name so
    /// script line disambiguation continues to match English speaker tokens.
    /// </summary>
    internal static string? RecoverEnglishSpeakerName(TranslationStore store, string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return rawName;

        if (TrySplitBilingualName(rawName, out _, out var splitEnglish))
            return splitEnglish;

        if (ContainsHan(rawName) && store.TryGetEnglishSpeakerName(rawName, out var reversedEnglish))
            return reversedEnglish;

        return rawName;
    }

    /// <summary>
    /// Splits a bilingual <c>中文 (English)</c> speaker string back into its Chinese and English parts.
    /// </summary>
    internal static bool TrySplitBilingualName(string? rawName, out string chinese, out string english)
    {
        chinese = string.Empty;
        english = string.Empty;

        if (string.IsNullOrWhiteSpace(rawName))
            return false;

        var trimmed = rawName.Trim();
        if (!trimmed.EndsWith(')'))
            return false;

        var depth = 0;
        var openIndex = -1;
        for (var i = trimmed.Length - 1; i >= 0; i--)
        {
            if (trimmed[i] == ')')
            {
                depth++;
            }
            else if (trimmed[i] == '(')
            {
                depth--;
                if (depth == 0)
                {
                    openIndex = i;
                    break;
                }
            }
        }

        if (openIndex < 2 || trimmed[openIndex - 1] != ' ')
            return false;

        var left = trimmed[..(openIndex - 1)].Trim();
        var right = trimmed[(openIndex + 1)..^1].Trim();
        if (left.Length == 0 || right.Length == 0 || !ContainsHan(left) || ContainsHan(right) || !ContainsLatin(right))
            return false;

        chinese = left;
        english = right;
        return true;
    }

    /// <summary>
    /// True when <paramref name="addonName"/> is running in native-page mode and should check
    /// untranslated lines against <see cref="TranslationStore"/>.
    /// </summary>
    internal static bool ShouldTryNativePageFallback(Configuration configuration, string addonName)
    {
        if (!configuration.Enabled || configuration.PageAllSheets)
            return false;

        if (!IsTalk(addonName) && !IsSubtitle(addonName))
            return false;

        var surface = IsSubtitle(addonName) ? TranslationSurface.Subtitle : TranslationSurface.Talk;
        return NativeUiPolicy.ModeFor(configuration, surface) == DisplayMode.NativePage;
    }

    internal static bool NeedsNativePageFallback(string? text)
        => NativePageFallbackText.NeedsFallback(text);

    /// <summary>
    /// True for the events that mean the addon is gone. A conversation usually
    /// ends by hiding the Talk addon, not by closing it, so listening for
    /// <see cref="AddonEvent.PostClose"/> alone left the overlay on screen.
    /// </summary>
    internal static bool ShouldHideOverlay(AddonEvent eventType)
        => eventType is AddonEvent.PostClose or AddonEvent.PostHide or AddonEvent.PreFinalize;

    /// <summary>
    /// True for both string kinds. The game sends dialogue as ManagedString
    /// (Managed | String); the plain String kind is a caller-owned cstring. Both
    /// store the pointer in the same union field, so one read path serves both.
    /// </summary>
    internal static bool IsStringValue(AtkValueType type)
        => type == AtkValueType.String || type == AtkValueType.ManagedString;

    internal static bool IsName(string text, string? englishName)
        => !string.IsNullOrWhiteSpace(englishName)
           && string.Equals(text.Trim(), englishName.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reads a game string as plain text. The Talk text node holds a SeString, and a
    /// line with italics or bold carries a formatting macro in the middle of it.
    /// Reading the bytes as UTF-8 leaves the macro's payload bytes in the sentence,
    /// so the lookup key never matched. ExtractText keeps the text and drops the
    /// macros.
    /// </summary>
    internal static string ExtractPlainText(ReadOnlySpan<byte> seString)
        => new ReadOnlySeStringSpan(seString).ExtractText();

    private static bool ContainsHan(string text)
        => NativePageFallbackText.ContainsHan(text);

    private static bool ContainsLatin(string text)
    {
        foreach (var ch in text)
        {
            if (ch is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z'))
                return true;
        }

        return false;
    }
}
