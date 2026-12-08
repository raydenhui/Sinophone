using Dalamud.Configuration;
using Dalamud.Plugin;
using Sinophone.Display;

namespace Sinophone;

public enum ChineseVariant
{
    Simplified = 0,
    Traditional = 1,
}

/// <summary>
/// Optional conversion applied to the translated text before it is shown.
/// </summary>
public enum ChineseConversion
{
    None = 0,
    SimplifiedToTraditional = 1,
    TraditionalToSimplified = 2,
}

/// <summary>
/// Language of the settings window. <see cref="Auto"/> follows Dalamud's own UI language.
/// </summary>
public enum InterfaceLanguage
{
    Auto = 0,
    English = 1,
    SimplifiedChinese = 2,
    TraditionalChinese = 3,
    Japanese = 4,
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;

    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Language of the settings window. Independent of <see cref="Variant"/>, which picks
    /// the translation data, and of the game's own client language.
    /// </summary>
    public InterfaceLanguage InterfaceLanguage { get; set; } = InterfaceLanguage.Auto;

    public ChineseVariant Variant { get; set; } = ChineseVariant.Traditional;

    /// <summary>
    /// Converts the translated text after lookup. Independent of <see cref="Variant"/>,
    /// which picks the data that is loaded.
    /// </summary>
    public ChineseConversion Conversion { get; set; } = ChineseConversion.None;

    /// <summary>
    /// When the primary variant has no row for a line, fall back to the other variant.
    /// </summary>
    /// <remarks>
    /// Off by default. Loading both artifacts doubles load time and memory, and the
    /// other variant only fills a handful of lines. Measured on the 2026-11-01 data,
    /// Traditional from Simplified adds 6 lines the Traditional dump lacks. Turn it
    /// on to see Simplified text where the Traditional dump has no row.
    /// </remarks>
    public bool UseFallbackVariant { get; set; }

    /// <summary>
    /// Download both language variants. Off downloads only <see cref="Variant"/>,
    /// which keeps updates small but leaves the fallback variant without data.
    /// </summary>
    public bool DownloadBothVariants { get; set; } = true;

    /// <summary>
    /// Story page policy. The first release uses All; Auto is reserved for the later
    /// compatibility profile.
    /// </summary>
    public StoryPagePolicy StoryPages { get; set; } = StoryPagePolicy.All;

    /// <summary>
    /// Advanced: allow page replacement for sheets the compatibility audit marks sensitive.
    /// </summary>
    public bool PageSensitiveSheets { get; set; }

    /// <summary>
    /// Experiment: serve the exact raw page for every sheet the game has, so the client shows the
    /// Chinese data everywhere and no component or column rule takes part. Used to separate a page
    /// that the game rejects from a surface whose text does not come from a page at all.
    /// </summary>
    public bool PageAllSheets { get; set; }

    /// <summary>Set after the first-run setup is applied. A fresh config is false.</summary>
    public bool FirstRunCompleted { get; set; }

    /// <summary>
    /// True when a font mod replaced the game font on the last run. The load-time check runs
    /// before Penumbra registers its IPC, so the answer is kept for the next start, where it stops
    /// a second replacement from mixing two font sets.
    /// </summary>
    public bool PenumbraSuppliesFonts { get; set; }

    /// <summary>Saved preference for the Talk surface.</summary>
    public SurfacePreference TalkSettings { get; set; } = new();

    public SurfacePreference SubtitleSettings { get; set; } = new();

    public SurfacePreference SelectionSettings { get; set; } = new();

    public SurfacePreference BattleTalkSettings { get; set; } = new();

    public SurfacePreference ChatBubblesSettings { get; set; } = new();

    public SurfacePreference NameplateSettings { get; set; } = new() { ShowEnglish = true };

    public SurfacePreference ItemNameSettings { get; set; } = new() { ShowEnglish = true };

    public SurfacePreference ActionSettings { get; set; } = new() { ShowEnglish = true };

    public SurfacePreference ActionDescriptionSettings { get; set; } = new();

    public SurfacePreference MapSettings { get; set; } = new() { ShowEnglish = true };

    public SurfacePreference MenuSettings { get; set; } = new();

    public SurfacePreference QuestSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference DutySettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference ChatLogSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference SocialSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference OtherSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public bool ShowInTalk { get; set; } = true;

    public bool ShowInTalkSubtitle { get; set; } = true;

    /// <summary>
    /// Write Chinese into the game's own subtitle band (<c>TalkSubtitle</c>) instead of the
    /// overlay. Alpha and off by default, because the game font has no CJK glyphs and needs a
    /// font mod. Falls back to the overlay if the subtitle band cannot be hooked.
    /// </summary>
    public bool SubtitleNativeTextMode { get; set; }

    /// <summary>
    /// Translate the chat bubbles the game draws above an NPC's head. Native text only: the
    /// game's own bubble is changed in place, with no overlay. Off by default because it needs
    /// a CJK font mod, and because the bubble layout is still being checked in game.
    /// </summary>
    public bool ShowInChatBubbles { get; set; }

    /// <summary>
    /// Alpha. Write the translation into the game's own dialogue box and subtitle band instead
    /// of drawing the overlay. Needs a font mod: without one the game font has no CJK glyphs
    /// and the line shows the missing-glyph character. Off by default.
    /// </summary>
    public bool NativeTextMode { get; set; }

    /// <summary>
    /// Translate battle talk: the large line a boss, dungeon narration, or a duty NPC shows near
    /// the top of the screen. Native text only, and off by default because it needs a CJK font mod.
    /// The Chinese is passed to the game before it measures the box, so the box is sized for it.
    /// </summary>
    public bool ShowInBattleTalk { get; set; }

    /// <summary>
    /// Native Talk mode only. Off by default: the caller's <c>AtkValue</c> strings are put back
    /// after the game has read them, so the chat log's Story tab, the game logic, and any other
    /// plugin that reads those values see the English line while the dialogue box shows Chinese.
    /// Turn it on to leave the Chinese in place, so everything that reads the line sees the
    /// translation.
    /// </summary>
    public bool NativeTextSharesTranslation { get; set; }

    /// <summary>
    /// Replace the game's own font files with an added font pack, so native mode can draw
    /// Chinese without Penumbra or TexTools. The replacement is game-wide, so the setting is on
    /// the General tab. The plugin ships no font data.
    /// </summary>
    public bool BuiltInFontEnabled { get; set; }

    /// <summary>
    /// A <c>.ttmp2</c> font mod or a folder that holds the game's font files. This is the old
    /// single-path setting: it is imported into <see cref="ActiveFontPack"/> once and then cleared.
    /// </summary>
    public string BuiltInFontPackPath { get; set; } = string.Empty;

    /// <summary>
    /// Folder id of the added font pack the built-in replacement uses. Empty selects the game's
    /// original font. The pack lives under the plugin config folder, so the downloaded
    /// <c>.ttmp2</c> can be deleted after it is added.
    /// </summary>
    public string ActiveFontPack { get; set; } = string.Empty;

    public bool ShowSpeakerName { get; set; } = true;

    /// <summary>Color of the speaker name line in the dialogue overlay.</summary>
    public Vector4 SpeakerNameColor { get; set; } = new(1f, 0.84f, 0.35f, 1f);

    /// <summary>Color of the translated line in the dialogue overlay.</summary>
    public Vector4 TranslatedTextColor { get; set; } = new(1f, 1f, 1f, 1f);

    /// <summary>Color of the original English line in the dialogue overlay.</summary>
    public Vector4 OriginalTextColor { get; set; } = new(0.72f, 0.76f, 0.82f, 1f);

    /// <summary>
    /// Show the Chinese name of every visible NPC or object in the game's own nameplate
    /// above it. Needs a font mod, because the game font has no CJK glyphs. Off by default.
    /// </summary>
    public bool ShowTargetName { get; set; }

    /// <summary>
    /// Show the English name with the Chinese name in the nameplate. It follows the
    /// Chinese name in brackets on the same line, for every nameplate.
    /// </summary>
    public bool TargetNameShowEnglish { get; set; } = true;

    /// <summary>
    /// Show the Chinese name of the item under the mouse in a small overlay.
    /// Off by default until the surface has been checked in game.
    /// </summary>
    public bool ShowItemName { get; set; }

    /// <summary>
    /// Write the Chinese item name into the game's own item tooltip instead of drawing
    /// an overlay. Needs a font mod, because the game font has no CJK glyphs. Off by
    /// default. A tooltip the plugin cannot write falls back to the overlay.
    /// </summary>
    public bool ItemNameNativeMode { get; set; }

    /// <summary>
    /// Translate the game's selection dialogs in place. Native text only: the
    /// English prompt and options are replaced with Chinese, with no overlay.
    /// Off by default because it needs a CJK font mod.
    /// </summary>
    public bool ShowInSelectionDialogs { get; set; }

    /// <summary>Replaces null surface objects left by an older or hand-edited config.</summary>
    public void NormalizeSurfaceSettings()
    {
        TalkSettings ??= new();
        SubtitleSettings ??= new();
        SelectionSettings ??= new();
        BattleTalkSettings ??= new();
        ChatBubblesSettings ??= new();
        NameplateSettings ??= new() { ShowEnglish = true };
        ItemNameSettings ??= new() { ShowEnglish = true };
        ActionSettings ??= new() { ShowEnglish = true };
        ActionDescriptionSettings ??= new() { Mode = ActionSettings.Mode };
        MapSettings ??= new() { ShowEnglish = true };
        MenuSettings ??= new();
        QuestSettings ??= new() { Mode = DisplayMode.Off };
        DutySettings ??= new() { Mode = DisplayMode.Off };
        ChatLogSettings ??= new() { Mode = DisplayMode.Off };
        SocialSettings ??= new() { Mode = DisplayMode.Off };
        OtherSettings ??= new() { Mode = DisplayMode.Off };
    }

    /// <summary>The saved preference for one surface.</summary>
    public SurfacePreference SurfaceSettingsFor(TranslationSurface surface)
        => surface switch
        {
            TranslationSurface.Talk => TalkSettings,
            TranslationSurface.Subtitle => SubtitleSettings,
            TranslationSurface.Selection => SelectionSettings,
            TranslationSurface.BattleTalk => BattleTalkSettings,
            TranslationSurface.ChatBubbles => ChatBubblesSettings,
            TranslationSurface.Quests => QuestSettings,
            TranslationSurface.Nameplates => NameplateSettings,
            TranslationSurface.Items => ItemNameSettings,
            TranslationSurface.Actions => ActionSettings,
            TranslationSurface.ActionDescriptions => ActionDescriptionSettings,
            TranslationSurface.Map => MapSettings,
            TranslationSurface.Menus => MenuSettings,
            TranslationSurface.Duties => DutySettings,
            TranslationSurface.ChatLog => ChatLogSettings,
            TranslationSurface.Social => SocialSettings,
            TranslationSurface.Others => OtherSettings,
            _ => throw new ArgumentOutOfRangeException(nameof(surface), surface, null),
        };

    /// <summary>
    /// Turns every component on. A dev build calls this once, so testing a new feature does not
    /// start from a mostly-off install; a release config keeps the off defaults.
    /// </summary>
    public void EnableEveryComponent()
    {
        Enabled = true;
        ShowInTalk = true;
        ShowInTalkSubtitle = true;
        ShowInChatBubbles = true;
        ShowInBattleTalk = true;
        ShowInSelectionDialogs = true;
        ShowTargetName = true;
        ShowItemName = true;
        NativeUiEnabled = true;
        NativeTalk = true;
        NativeSelection = true;
        NativeBattleTalk = true;
        NativeChatBubbles = true;
        NativeNames = true;
        NativeItems = true;
        NativeActions = true;
        NativeMap = true;
        NativeMenus = true;

        TalkSettings.Mode = DisplayMode.NativePage;
        SubtitleSettings.Mode = DisplayMode.NativePage;
        SelectionSettings.Mode = DisplayMode.NativePage;
        BattleTalkSettings.Mode = DisplayMode.NativePage;
        ChatBubblesSettings.Mode = DisplayMode.NativePage;
        QuestSettings.Mode = DisplayMode.NativePage;
        NameplateSettings.Mode = DisplayMode.NativePage;
        ItemNameSettings.Mode = DisplayMode.NativePage;
        ActionSettings.Mode = DisplayMode.NativePage;
        ActionDescriptionSettings.Mode = DisplayMode.NativePage;
        MapSettings.Mode = DisplayMode.NativePage;
        MenuSettings.Mode = DisplayMode.NativePage;
        DutySettings.Mode = DisplayMode.NativePage;
        ChatLogSettings.Mode = DisplayMode.NativePage;
        SocialSettings.Mode = DisplayMode.NativePage;
        OtherSettings.Mode = DisplayMode.NativePage;
        StoryPages = StoryPagePolicy.All;
        PageSensitiveSheets = true;
    }

    /// <summary>Translate the Yes/No prompt and its buttons.</summary>
    public bool SelectionYesNo { get; set; } = true;

    /// <summary>Translate the list of text options.</summary>
    public bool SelectionString { get; set; } = true;

    /// <summary>Translate the list of icon options.</summary>
    public bool SelectionIconString { get; set; } = true;

    /// <summary>Translate the single OK prompt.</summary>
    public bool SelectionOk { get; set; } = true;

    /// <summary>Translate the cutscene choice prompt and its options.</summary>
    public bool SelectionCutScene { get; set; } = true;

    /// <summary>
    /// Selection dialogs only. Off by default: the Chinese text is swapped in for drawing and
    /// restored to English right after, so other plugins reading the prompt or buttons always
    /// see English. Turn it on to leave Chinese in the text nodes across frames.
    /// </summary>
    public bool SelectionSharesTranslation { get; set; }

    /// <summary>
    /// Alpha master switch for the native page service. Off by default in a release build; a
    /// dev build turns it on with the other components. The service needs a native pack.
    /// </summary>
    public bool NativeUiEnabled { get; set; }

    /// <summary>Let the native page service own the Talk window instead of the overlay.</summary>
    public bool NativeTalk { get; set; } = true;

    public bool NativeSelection { get; set; } = true;

    public bool NativeBattleTalk { get; set; } = true;

    /// <summary>
    /// Off by default: the bubble text can come from a node the sheet does not expose, so this
    /// stays a separate in-game check.
    /// </summary>
    public bool NativeChatBubbles { get; set; }

    public bool NativeNames { get; set; } = true;

    public bool NativeItems { get; set; } = true;

    public bool NativeActions { get; set; } = true;

    public bool NativeMap { get; set; } = true;

    /// <summary>Off by default until the menu surfaces have been checked in game.</summary>
    public bool NativeMenus { get; set; }

    public bool NativeBilingualNames { get; set; } = true;

    public bool NativeBilingualItems { get; set; } = true;

    public bool NativeBilingualActions { get; set; } = true;

    public bool NativeBilingualMap { get; set; } = true;

    /// <summary>
    /// Show the English name with the Chinese name in the item name surface. It follows
    /// the Chinese name in brackets on the same line, like an NPC nameplate. Off shows
    /// Chinese only. The target name has its own switch, <see cref="TargetNameShowEnglish"/>.
    /// </summary>
    public bool ShowOriginal { get; set; } = true;

    /// <summary>
    /// Talk overlay only. When false, the English line is shown if no Chinese
    /// translation was found.
    /// </summary>
    public bool HideWhenNoTranslation { get; set; } = true;

    public bool LockOverlay { get; set; } = true;

    public bool Clickthrough { get; set; } = true;

    public float OverlayOpacity { get; set; } = 0.72f;

    /// <summary>
    /// Use the global colors and opacity for the Talk overlay. Turn off to set
    /// them for Talk and its subtitles only.
    /// </summary>
    public bool TalkUseGlobalAppearance { get; set; } = true;

    public Vector4 TalkSpeakerNameColor { get; set; } = new(1f, 0.84f, 0.35f, 1f);

    public Vector4 TalkTranslatedTextColor { get; set; } = new(1f, 1f, 1f, 1f);

    /// <summary>Color of the English fallback when a line has no translation.</summary>
    public Vector4 TalkOriginalTextColor { get; set; } = new(0.72f, 0.76f, 0.82f, 1f);

    public float TalkOverlayOpacity { get; set; } = 0.72f;

    /// <summary>Use the global colors and opacity for the item name window.</summary>
    public bool ItemNameUseGlobalAppearance { get; set; } = true;

    public Vector4 ItemNameColor { get; set; } = new(1f, 1f, 1f, 1f);

    public Vector4 ItemNameOriginalColor { get; set; } = new(0.72f, 0.76f, 0.82f, 1f);

    public float ItemNameOpacity { get; set; } = 0.72f;

    /// <summary>Show the plugin's own detail logs. One switch per log group.</summary>
    public bool LogPlugin { get; set; } = true;

    /// <summary>Talk and subtitle lookups.</summary>
    public bool LogDialogue { get; set; } = true;

    /// <summary>Writes into the game's own dialogue box.</summary>
    public bool LogNativeText { get; set; } = true;

    /// <summary>Selection dialog prompts and options.</summary>
    public bool LogSelectionDialogs { get; set; } = true;

    /// <summary>Nameplate names.</summary>
    public bool LogNamePlates { get; set; } = true;

    /// <summary>Item name lookups.</summary>
    public bool LogItemNames { get; set; } = true;

    /// <summary>Translation data loading, indexing, and downloads.</summary>
    public bool LogData { get; set; } = true;

    /// <summary>The debug probes. Debug builds only.</summary>
    public bool LogDiagnostics { get; set; } = true;

    /// <summary>
    /// Log the path of each failure case file. Development builds only; the case
    /// files are written either way.
    /// </summary>
    public bool LogFailureFiles { get; set; }

    public float FontSize { get; set; } = 20f;

    public float OverlayWidth { get; set; } = 620f;

    public float OffsetFromBottom { get; set; } = 180f;

    /// <summary>Horizontal offset from the screen center for the dialogue overlay.</summary>
    public float OverlayOffsetX { get; set; }

    /// <summary>
    /// When true, the overlay keeps its bottom edge fixed when the text height changes,
    /// so new lines grow upward instead of covering the Talk window.
    /// </summary>
    public bool AnchorOverlayBottom { get; set; } = true;

    public float SubtitleOverlayWidth { get; set; } = 620f;

    public float SubtitleOffsetFromBottom { get; set; } = 180f;

    /// <summary>Horizontal offset from the screen center for the subtitle overlay.</summary>
    public float SubtitleOverlayOffsetX { get; set; }

    /// <summary>
    /// Optional path to a .ttf/.ttc/.otf file. Leave empty to use a Windows CJK system font.
    /// </summary>
    public string CustomFontPath { get; set; } = string.Empty;

    /// <summary>
    /// Download published translation data when it differs from the installed copy.
    /// The download runs in the background, so the old data keeps working until the
    /// new data is ready.
    /// </summary>
    public bool CheckForDataUpdates { get; set; } = true;

    /// <summary>
    /// Version of the translation data downloaded into the plugin config directory.
    /// Empty when the copy embedded in the plugin is in use.
    /// </summary>
    public string LastDataVersion { get; set; } = string.Empty;

    /// <summary>True when the downloaded Simplified artifact matches <see cref="LastDataVersion"/>.</summary>
    public bool HasSimplifiedData { get; set; }

    /// <summary>True when the downloaded Traditional artifact matches <see cref="LastDataVersion"/>.</summary>
    public bool HasTraditionalData { get; set; }

    /// <summary>
    /// True when the settings show this group's detail logs. Warnings and errors are
    /// always written, so turning a group off cannot hide a failure.
    /// </summary>
    public bool IsLogEnabled(LogCategory category)
        => category switch
        {
            LogCategory.Plugin => LogPlugin,
            LogCategory.Dialogue => LogDialogue,
            LogCategory.NativeText => LogNativeText,
            LogCategory.SelectionDialogs => LogSelectionDialogs,
            LogCategory.NamePlates => LogNamePlates,
            LogCategory.ItemNames => LogItemNames,
            LogCategory.Data => LogData,
            LogCategory.Diagnostics => LogDiagnostics,
            _ => true,
        };

    /// <summary>
    /// True when one selection-dialog addon is switched on. The master switch
    /// <see cref="ShowInSelectionDialogs"/> is checked by the handler.
    /// </summary>
    public bool IsSelectionDialogEnabled(string addonName)
        => addonName switch
        {
            "SelectYesno" or "DifficultySelectYesNo" => SelectionYesNo,
            "SelectString" => SelectionString,
            "SelectIconString" => SelectionIconString,
            "SelectOk" => SelectionOk,
            "CutSceneSelectString" => SelectionCutScene,
            _ => false,
        };

    // Per-component appearance falls back to the global value until the user
    // turns the override off. Kept as methods so the config file only stores
    // the fields above.

    public Vector4 GetTalkSpeakerNameColor()
        => TalkUseGlobalAppearance ? SpeakerNameColor : TalkSpeakerNameColor;

    public Vector4 GetTalkTranslatedTextColor()
        => TalkUseGlobalAppearance ? TranslatedTextColor : TalkTranslatedTextColor;

    public Vector4 GetTalkOriginalTextColor()
        => TalkUseGlobalAppearance ? OriginalTextColor : TalkOriginalTextColor;

    public float GetTalkOpacity()
        => TalkUseGlobalAppearance ? OverlayOpacity : TalkOverlayOpacity;

    public Vector4 GetItemNameColor()
        => ItemNameUseGlobalAppearance ? TranslatedTextColor : ItemNameColor;

    public Vector4 GetItemNameOriginalColor()
        => ItemNameUseGlobalAppearance ? OriginalTextColor : ItemNameOriginalColor;

    public float GetItemNameOpacity()
        => ItemNameUseGlobalAppearance ? OverlayOpacity : ItemNameOpacity;
}
