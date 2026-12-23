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

/// <summary>Corner where the quick-toggle overlay button attaches to a supported game window.</summary>
public enum QuickToggleCorner
{
    BottomRight = 0,
    BottomLeft = 1,
    TopRight = 2,
    TopLeft = 3,
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public const int CurrentVersion = 9;

    public int Version { get; set; } = CurrentVersion;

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

    /// <summary>
    /// Show a small toggle button on supported compatible-native game windows to switch
    /// between Chinese and English temporarily without changing saved settings.
    /// </summary>
    public bool ShowQuickToggleButton { get; set; }

    /// <summary>Corner where the quick-toggle button attaches to a supported game window.</summary>
    public QuickToggleCorner QuickTogglePosition { get; set; } = QuickToggleCorner.BottomRight;

    /// <summary>Saved preference for the Talk surface.</summary>
    public SurfacePreference TalkSettings { get; set; } = new() { Mode = DisplayMode.Overlay, ShowEnglish = true };

    public SurfacePreference SubtitleSettings { get; set; } = new() { Mode = DisplayMode.Overlay };

    public SurfacePreference SelectionSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference BattleTalkSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference ChatBubblesSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference NameplateSettings { get; set; } = new() { Mode = DisplayMode.Off, ShowEnglish = true };

    public SurfacePreference CollectibleNameSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference ItemNameSettings { get; set; } = new() { Mode = DisplayMode.Off, ShowEnglish = true };

    public SurfacePreference OtherItemNameSettings { get; set; } = new() { Mode = DisplayMode.Off, ShowEnglish = true };

    public SurfacePreference ItemDescriptionSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference ItemCategorySettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference ActionSettings { get; set; } = new() { Mode = DisplayMode.Off, ShowEnglish = true };

    public SurfacePreference ActionDescriptionSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference ActionExtraSystemSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference StatusNameSettings { get; set; } = new() { Mode = DisplayMode.Off, ShowEnglish = true };

    public SurfacePreference StatusDescriptionSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference MapSettings { get; set; } = new() { Mode = DisplayMode.Off, ShowEnglish = true };

    public SurfacePreference MapExtraSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference MenuSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference OtherMenuSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference QuestSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference QuestDetailSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference CodexAndNotesSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference OverworldActivitySettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference InteractableSettings { get; set; } = new() { Mode = DisplayMode.Off, ShowEnglish = true };

    public SurfacePreference MinionAndPetSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference ShopSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference CraftingLogSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference VoyageSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference GuideSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference DutySettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference DutyDescriptionSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference DutyExtraDetailSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference AchievementSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference ChatLogSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference CombatAndLinkedChatLogSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference SocialSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference HousingSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference PortraitSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference GoldSaucerSettings { get; set; } = new() { Mode = DisplayMode.Off };

    public SurfacePreference OtherSettings { get; set; } = new() { Mode = DisplayMode.Off };

    /// <summary>
    /// Captures legacy v1–v4 per-surface JSON fields during deserialization so
    /// <see cref="ConfigurationMigration.MigrateToV5"/> can read them without keeping dead properties
    /// on <see cref="Configuration"/> or writing them back to disk.
    /// </summary>
    [Newtonsoft.Json.JsonExtensionData(ReadData = true, WriteData = false)]
    internal Dictionary<string, Newtonsoft.Json.Linq.JToken>? LegacyProperties { get; set; }

    /// <summary>
    /// Legacy v1 single-path font setting. Read during deserialization for one-time migration into
    /// <see cref="ActiveFontPack"/>, never written back to disk.
    /// </summary>
    public bool BuiltInFontEnabled { get; set; }

    public bool ShouldSerializeBuiltInFontEnabled() => false;

    /// <summary>
    /// Legacy v1 <c>.ttmp2</c> or folder path. Imported into <see cref="ActiveFontPack"/> once and
    /// never written back to disk.
    /// </summary>
    public string BuiltInFontPackPath { get; set; } = string.Empty;

    public bool ShouldSerializeBuiltInFontPackPath() => false;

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

    /// <summary>User-saved custom component profiles (Custom 1–4).</summary>
    public List<CustomComponentProfile> CustomProfiles { get; set; } = [];

    /// <summary>Replaces null surface objects left by an older or hand-edited config.</summary>
    public void NormalizeSurfaceSettings()
    {
        TalkSettings ??= new() { Mode = DisplayMode.Overlay, ShowEnglish = true };
        SubtitleSettings ??= new() { Mode = DisplayMode.Overlay };
        SelectionSettings ??= new() { Mode = DisplayMode.Off };
        BattleTalkSettings ??= new() { Mode = DisplayMode.Off };
        ChatBubblesSettings ??= new() { Mode = DisplayMode.Off };
        NameplateSettings ??= new() { Mode = DisplayMode.Off, ShowEnglish = true };
        CollectibleNameSettings ??= new() { Mode = DisplayMode.Off };
        ItemNameSettings ??= new() { Mode = DisplayMode.Off, ShowEnglish = true };
        OtherItemNameSettings ??= new() { Mode = DisplayMode.Off, ShowEnglish = true };
        ItemDescriptionSettings ??= new() { Mode = DisplayMode.Off };
        ItemCategorySettings ??= new() { Mode = DisplayMode.Off };
        ActionSettings ??= new() { Mode = DisplayMode.Off, ShowEnglish = true };
        ActionDescriptionSettings ??= new() { Mode = DisplayMode.Off };
        ActionExtraSystemSettings ??= new() { Mode = DisplayMode.Off };
        StatusNameSettings ??= new() { Mode = DisplayMode.Off, ShowEnglish = true };
        StatusDescriptionSettings ??= new() { Mode = DisplayMode.Off };
        MapSettings ??= new() { Mode = DisplayMode.Off, ShowEnglish = true };
        MapExtraSettings ??= new() { Mode = DisplayMode.Off };
        MenuSettings ??= new() { Mode = DisplayMode.Off };
        OtherMenuSettings ??= new() { Mode = DisplayMode.Off };
        QuestSettings ??= new() { Mode = DisplayMode.Off };
        QuestDetailSettings ??= new() { Mode = DisplayMode.Off };
        CodexAndNotesSettings ??= new() { Mode = DisplayMode.Off };
        OverworldActivitySettings ??= new() { Mode = DisplayMode.Off };
        InteractableSettings ??= new() { Mode = DisplayMode.Off, ShowEnglish = true };
        MinionAndPetSettings ??= new() { Mode = DisplayMode.Off };
        ShopSettings ??= new() { Mode = DisplayMode.Off };
        CraftingLogSettings ??= new() { Mode = DisplayMode.Off };
        VoyageSettings ??= new() { Mode = DisplayMode.Off };
        GuideSettings ??= new() { Mode = DisplayMode.Off };
        DutySettings ??= new() { Mode = DisplayMode.Off };
        DutyDescriptionSettings ??= new() { Mode = DisplayMode.Off };
        DutyExtraDetailSettings ??= new() { Mode = DisplayMode.Off };
        AchievementSettings ??= new() { Mode = DisplayMode.Off };
        ChatLogSettings ??= new() { Mode = DisplayMode.Off };
        CombatAndLinkedChatLogSettings ??= new() { Mode = DisplayMode.Off };
        SocialSettings ??= new() { Mode = DisplayMode.Off };
        HousingSettings ??= new() { Mode = DisplayMode.Off };
        PortraitSettings ??= new() { Mode = DisplayMode.Off };
        GoldSaucerSettings ??= new() { Mode = DisplayMode.Off };
        OtherSettings ??= new() { Mode = DisplayMode.Off };
        if (!Enum.IsDefined(QuickTogglePosition))
            QuickTogglePosition = QuickToggleCorner.BottomRight;
        ComponentProfiles.NormalizeSlots(this);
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
            TranslationSurface.QuestDetails => QuestDetailSettings,
            TranslationSurface.CodexAndNotes => CodexAndNotesSettings,
            TranslationSurface.OverworldActivities => OverworldActivitySettings,
            TranslationSurface.Nameplates => NameplateSettings,
            TranslationSurface.Interactables => InteractableSettings,
            TranslationSurface.MinionsAndPets => MinionAndPetSettings,
            TranslationSurface.CollectibleNames => CollectibleNameSettings,
            TranslationSurface.Items => ItemNameSettings,
            TranslationSurface.OtherItemNames => OtherItemNameSettings,
            TranslationSurface.ItemDescriptions => ItemDescriptionSettings,
            TranslationSurface.ItemCategories => ItemCategorySettings,
            TranslationSurface.Shops => ShopSettings,
            TranslationSurface.CraftingLogs => CraftingLogSettings,
            TranslationSurface.Actions => ActionSettings,
            TranslationSurface.ActionDescriptions => ActionDescriptionSettings,
            TranslationSurface.ActionExtraSystems => ActionExtraSystemSettings,
            TranslationSurface.StatusNames => StatusNameSettings,
            TranslationSurface.StatusDescriptions => StatusDescriptionSettings,
            TranslationSurface.Map => MapSettings,
            TranslationSurface.MapExtras => MapExtraSettings,
            TranslationSurface.Voyages => VoyageSettings,
            TranslationSurface.Menus => MenuSettings,
            TranslationSurface.OtherMenus => OtherMenuSettings,
            TranslationSurface.Guides => GuideSettings,
            TranslationSurface.Duties => DutySettings,
            TranslationSurface.DutyDescriptions => DutyDescriptionSettings,
            TranslationSurface.DutyExtraDetails => DutyExtraDetailSettings,
            TranslationSurface.Achievements => AchievementSettings,
            TranslationSurface.ChatLog => ChatLogSettings,
            TranslationSurface.CombatAndLinkedChatLog => CombatAndLinkedChatLogSettings,
            TranslationSurface.Social => SocialSettings,
            TranslationSurface.Housing => HousingSettings,
            TranslationSurface.Portraits => PortraitSettings,
            TranslationSurface.GoldSaucer => GoldSaucerSettings,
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
        NativeUiEnabled = true;

        foreach (var descriptor in SurfaceRegistry.All)
            SurfaceSettingsFor(descriptor.Surface).Mode = descriptor.SupportsPage
                ? DisplayMode.NativePage
                : DisplayMode.Off;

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
    /// Master switch for the native page service (<c>Full native</c>). Off by default in a release
    /// build; turned on automatically when a preset or component selects <see cref="DisplayMode.NativePage"/>.
    /// </summary>
    public bool NativeUiEnabled { get; set; }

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
    /// True when one selection-dialog addon is switched on. The selection surface mode is
    /// checked separately by the handler.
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
