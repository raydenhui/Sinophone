namespace Sinophone.Localization;

internal static class EnglishStrings
{
    public static readonly InterfaceStrings Value = new()
    {
        TabGeneral = "General",
        TabComponents = "Components",
        TabData = "Data",
        TabLogs = "Logs",
        TabStatus = "Status",
        TabNativeUi = "Native UI",
        NativeIntro =
            "Alpha. The plugin prepares the game's own sheet pages from the native pack, so the " +
            "game draws Chinese instead of the overlay. A pack is required. Other plugins still " +
            "read the English game data.",
        NativeMaster = "Use native pages",
        NativeMasterHint =
            "Off leaves every existing component on its normal path. Turning it on needs a " +
            "native pack and one restart after the pages are prepared.",
        NativeActions = "Action & status names",
        NativeActionDescriptions = "Action descriptions",
        NativeMap = "Place names & map",
        NativeMenus = "Character & system menus",
        NativeBilingual = "Show English for short names",
        NativeBilingualHint =
            "Writes names, item names, actions, and place names as 中文 (English). " +
            "Story lines stay Chinese only.",
        NativePrepare = "Prepare pages",
        NativeApplyPages = "Apply game pages",
        NativeRebuildCache = "Rebuild cache",
        NativeClear = "Clear prepared pages",
        NativePendingChangesHint =
            "Game page settings changed. Click Apply game pages to switch unloaded sheets and refresh UI handlers.",
        NativePackMissing = "Translation data (ixion) not found. Download it in the Data tab.",
        NativeStatus = "Status",
        NativeRestart = "Restart the game to apply new settings.",
        NativeSummary = "{0} sheet(s), {1} page(s).",
        NativeRawTitle = "Raw EXD pages",
        NativeRawHint =
            "Uses official CN/TC client game data published by ixion for overlay, compatible native text, and full native pages.",
        NativeRawDownload = "Download raw EXD pages",
        NativeRawClear = "Remove raw EXD pages",
        NativeRawStatus = "Raw EXD status",
        NativeRawVersion = "Version: {0}",

        SectionStoryPages = "Story and Talk pages",
        StoryPagesAuto = "Auto",
        StoryPagesAll = "All story and Talk pages",
        StoryPagesNone = "No story pages",
        StoryPagesHint =
            "Replaces every static Talk sheet and every script root, not only main story. Auto and " +
            "None are reserved for the later compatibility profile.",
        PageSensitiveSheets = "Page sensitive UI sheets (advanced)",
        PageSensitiveSheetsHint =
            "Also replace selection, item, name, action, map, and menu sheets. Other plugins " +
            "reading those sheets see Chinese.",
        PageAllSheets = "Replace every sheet (Chinese client test)",
        PageAllSheetsHint =
            "Serves the raw Chinese page for every sheet the game reads, so the client shows " +
            "Chinese everywhere. For testing only: other plugins read these pages too.",
        ModeOff = "Off",
        ModeAuto = "Auto",
        ModeNativePage = "Full native (replaces data)",
        ModeCoveredByFullNative = "Covered by full native",
        ModeMixed = "Mixed",
        ModeLegend = "Full native swaps game data (fastest, widest coverage; requires font & restart). Compatible native swaps text on draw (safe for other plugins).",
        ComponentCoverageGuideHint = "See what each component translates in every mode:",
        OpenComponentCoverageGuide = "Component coverage guide",
        SectionPresets = "Presets",
        PresetsHint = "Pick a starting profile, then fine-tune any class or item below.",
        PresetFullChinese = "Full Chinese",
        PresetFullChineseHint = "Replace every localized sheet using full native mode. Best when you do not use English-matching plugins. Needs a CJK font.",
        PresetPluginSafe = "Plugin-safe (Hybrid)",
        PresetPluginSafeHint = "Uses compatible native text for dialogue, choices, names, tooltips, descriptions, map, menus, and chat, plus safe game pages for codex, guides, achievements, housing, social, and Gold Saucer. Keeps plugin-sensitive data English.",
        PresetStoryOnly = "Story-focused (Plugin-safe)",
        PresetStoryOnlyHint = "Uses full native pages for dialogue, cutscenes, chat bubbles, battle talk, codex, and overworld events, plus compatible native text for choices, quests, names, items, actions, statuses, map, and duties. Keeps plugin-sensitive data English.",
        PresetOverlayOnly = "Overlay only (No font mod)",
        PresetOverlayOnlyHint = "Show Talk, subtitles, and hovered item names in Sinophone's own windows. Works without installing a game font.",
        CategoryStoryDialogue = "Story & Dialogue",
        CategoryNamesWorld = "Names & World",
        CategoryUiSystems = "UI & Systems",
        GroupQuests = "Quests & Journal",
        GroupNames = "Names & Entities",
        GroupItems = "Items & Shops",
        GroupActions = "Actions",
        GroupStatuses = "Statuses & Buffs",
        GroupMap = "Map & Voyages",
        GroupMenus = "Menus & Guides",
        GroupDuties = "Duties & Contents",
        GroupChatLog = "Chat Log",
        GroupSocial = "Social & Lifestyle",
        SurfaceQuests = "Quests & Journal",
        SurfaceQuestNames = "Quest names",
        SurfaceQuestDetails = "Journal & objectives",
        SurfaceCodexAndNotes = "Codex, lore & activity notes",
        SurfaceOverworldActivities = "FATEs, leves & field events",
        SurfaceNameplates = "NPC & enemy nameplates",
        SurfaceInteractables = "World objects & interactables",
        SurfaceMinionsAndPets = "Minions & pets",
        SurfaceCollectibleNames = "Mounts, fashion & titles",
        SurfaceItemNames = "Item tooltips & shop names",
        SurfaceOtherItemNames = "All item lists & windows",
        SurfaceItemDescriptions = "Item tooltip descriptions",
        SurfaceItemCategories = "Item categories, dyes & catalogs",
        SurfaceShops = "Shops & vendors",
        SurfaceCraftingLogs = "Crafting & gathering logs",
        SurfaceActionNames = "Action names & tooltips",
        SurfaceActionDescriptions = "Action descriptions",
        SurfaceActionExtraSystems = "Job, attribute & special mode terms",
        SurfaceStatusNames = "Status names",
        SurfaceStatusDescriptions = "Status descriptions",
        SurfaceMapExtras = "World, travel & marker labels",
        SurfaceVoyages = "Submersible & airship voyages",
        SurfaceOtherMenus = "Other menus, UI labels & lobby",
        SurfaceGuides = "Tutorials, guides & help",
        SurfaceDuties = "Duties & Contents",
        SurfaceDutyNames = "Duty & roulette names",
        SurfaceDutyDescriptions = "Duty Finder & challenge descriptions",
        SurfaceDutyExtraDetails = "Field ops, Cosmic, Firmament & PvP",
        SurfaceAchievements = "Achievements",
        SurfaceChatLog = "System & story chat messages",
        SurfaceCombatAndLinkedChatLog = "Combat log, linked lines & log settings",
        SurfaceSocial = "Emotes, FC & Grand Company",
        SurfaceHousing = "Housing & Island Sanctuary",
        SurfacePortraits = "Portraits, plates & GPose",
        SurfaceGoldSaucer = "Gold Saucer & minigames",
        SurfaceOthers = "Others (Remaining sheets)",
        TabOtherSurfaces = "Other surfaces",
        OtherSurfacesHint = "These surfaces have no overlay yet. Off leaves them to the game; game pages uses the native page path.",

        OpenSetup = "Run setup again",
        FirstRunTitle = "Sinophone setup",
        FirstRunIntro = "Choose how Sinophone should show Chinese. You can change every choice later.",
        FirstRunFontHint = "Native modes draw Chinese with the game font. Install a Chinese font mod first, or choose Overlay.",
        FirstRunNativeStory = "Native story (recommended)",
        FirstRunNativeStoryHint = "Use the game's own pages for story dialogue. Sensitive UI, names, items, actions, and map stay on text or overlay.",
        FirstRunNativeText = "Native text",
        FirstRunNativeTextHint = "Keep game data original and write Chinese into the game's own windows.",
        FirstRunOverlay = "Overlay",
        FirstRunOverlayHint = "Use the plugin's own overlay. Story dialogue outside Talk stays English.",
        FirstRunApply = "Apply",
        FirstRunLater = "Later",
        FirstRunWarning = "Questionable, AutoDuty, or TextAdvance may read translated script pages. A compatibility profile is planned later.",
        FirstRunRestart = "Restart the game after applying a native page profile.",

        SetupSubtitle = "Setup wizard",
        SetupStepLanguage = "Language",
        SetupStepFont = "Game Font",
        SetupStepSource = "Chinese Source",
        SetupStepMode = "Display Mode",
        SetupStepSummary = "Summary",
        SetupBack = "Back",
        SetupNext = "Next",
        SetupFinish = "Finish & Apply",
        SetupSkip = "Skip for now",
        SetupLanguageTitle = "Choose setup & settings language",
        SetupLanguageIntro = "Changes apply immediately. You can still use either Traditional or Simplified Chinese for game translations.",
        SetupOverviewTitle = "Welcome to Sinophone",
        SetupOverviewBody = "This short setup will check if your game font can draw Chinese characters, pick your preferred Chinese text variant, and apply a display mode preset.",
        SetupFontPreviewTitle = "Live FFXIV Font Check",
        SetupFontPreviewInstructions = "Look at the native FFXIV notification banner now shown on screen and compare it with the reference sample below.",
        SetupFontReferenceLabel = "Reference (must show Chinese characters, not \"=\" or boxes):",
        SetupFontShowNative = "Show FFXIV preview window",
        SetupFontTestNative = "Test in game window",
        SetupFontLoginRequired = "Log in with a character to display the live FFXIV banner window, or use the automatic font check result below.",
        SetupFontQuestion = "Can you read the Chinese text clearly in the FFXIV window?",
        SetupFontYes = "Yes — Chinese displays clearly",
        SetupFontYesHint = "A Chinese font mod or Sinophone font pack is already active in FFXIV.",
        SetupFontNo = "No — I see \"=\" or boxes (Install built-in CJK font)",
        SetupFontNoHint = "Download Sinophone's Source Han Sans font pack or import a .ttmp2 font pack.",
        SetupFontOverlay = "Skip game font — use Overlay mode only",
        SetupFontOverlayHint = "Draws Chinese in Sinophone's own windows without touching FFXIV's game font.",
        SetupFontInstallTitle = "Install & activate game font replacement",
        SetupFontDownloadButton = "Download & activate Sinophone CJK font",
        SetupFontReadyPending = "Font pack installed ({0}). It will take effect after you restart the game.",
        SetupFontPenumbraHint = "Penumbra is currently supplying fonts. Sinophone's built-in font replacement stays off.",
        SetupFontNextBlockedHint = "Download or import a font pack first, or choose Overlay mode above to continue.",
        SetupSourceDataNote = "Official game translation data from ixion downloads automatically in the background once setup finishes.",
        SetupBadgeRecommended = "Recommended",
        SetupBadgeNoRestart = "No restart needed",
        SetupBadgeRestartRequired = "Restart required",
        SetupShowEnglishShortNames = "Show English alongside short names (中文 (English))",
        SetupShowEnglishShortNamesHint = "Keeps English names in brackets on nameplates, items, actions, statuses, places, quests, and duties.",
        SetupSummaryTitle = "Review your setup",
        SetupSummaryLanguage = "Settings language",
        SetupSummaryFont = "Game font",
        SetupSummarySource = "Chinese source",
        SetupSummaryMode = "Display mode",
        SetupSummaryBilingual = "Short names",
        SetupSummaryData = "Translation data",
        SetupSummaryBilingualOn = "Bilingual: 中文 (English)",
        SetupSummaryBilingualOff = "Chinese only",
        SetupSummaryFontExisting = "Using active game font (Chinese glyphs verified)",
        SetupSummaryFontPackPending = "Built-in font pack ready ({0}; takes effect after restart)",
        SetupSummaryFontOverlay = "Overlay only (game font unchanged)",
        SetupSummaryRestartNote = "Please restart FFXIV after finishing so the selected font pack or full native game pages can load.",

        TabTranslation = "Translation",
        TabAppearance = "Appearance",
        TabGameFont = "Game font",

        SectionInterface = "Interface",
        InterfaceLanguageLabel = "Language",
        InterfaceLanguageHint =
            "Only the settings window changes. The translation still follows the Chinese text " +
            "source below.",
        InterfaceLanguageAuto = "Follow Dalamud",
        LanguageEnglish = "English",
        LanguageSimplifiedChinese = "Simplified Chinese",
        LanguageTraditionalChinese = "Traditional Chinese",
        LanguageJapanese = "Japanese",

        GeneralEnable = "Enable translations",
        SectionChineseSource = "Chinese text source",
        GeneralSourceHelp =
            "Choose which official game version supplies the translation. " +
            "TC is the Traditional Chinese release for Taiwan and Hong Kong. " +
            "CN is the Simplified Chinese release for mainland China.",
        VariantTraditional = "Traditional Chinese (TC)",
        VariantTraditionalHint = "Taiwan / Hong Kong game version",
        VariantSimplified = "Simplified Chinese (CN)",
        VariantSimplifiedHint = "Mainland China game version",
        GeneralFallback = "Use the other version when a line is missing",
        GeneralFallbackHint =
            "May mix Traditional and Simplified characters for missing rows. " +
            "Off by default: it loads both data files and doubles the load time " +
            "for a few extra lines.",
        SectionConversion = "Convert displayed text",
        GeneralConversionHelp =
            "Optional. Changes the characters after lookup without changing which " +
            "game version supplies the translation.",
        ConversionNone = "No conversion (keep official text)",
        ConversionToTraditional = "Simplified to Traditional (CN to TC)",
        ConversionToSimplified = "Traditional to Simplified (TC to CN)",
        SectionFontOverlay = "Font and overlay",
        FontSize = "Font size",
        OverlayOpacityDefault = "Background opacity (default)",
        CustomFontPath = "Custom font path (optional, .ttf/.ttc/.otf)",
        SectionColors = "Colors (defaults)",
        ColorNpcName = "NPC name",
        ColorTranslatedText = "Translated text",
        ColorOriginalText = "Original text",
        GeneralColorHint =
            "The Show English switch for each name component is in the Components tab.",
        SectionSharedActions = "Shared actions",
        UseDefaultColorsAll = "Use the default colors for every component",
        ResetAll = "Reset all settings",

        TabTalk = "Talk",
        TabSubtitles = "Subtitles",
        TabChatBubbles = "Chat bubbles",
        TabBattleTalk = "Battle talk",
        TabSelection = "Selection",
        TabNameplates = "Nameplates",
        TabItemName = "Item name",
        TabNames = "Names",

        TalkEnable = "Enable translation in the Talk dialogue",
        SectionMode = "Mode",
        ModeOverlay = "Overlay",
        ModeNative = "Compatible native (plugin-safe)",
        TalkNativeWarning =
            "Native mode writes Chinese into the game's own dialogue box and subtitle band. " +
            "The game's font has no Chinese glyphs, so install a CJK game font first: a font mod, " +
            "or an added pack in the settings.",
        OpenFontGuide = "Open the font setup guide",
        GameFontInGeneral = "The game font setting is on General → Game font.",
        GameFontHint =
            "Native modes draw Chinese with the game's own font, which has no Chinese glyphs. " +
            "Install a font that has them with Penumbra or TexTools, or add a pack below. " +
            "The game font is shared by " +
            "every native surface and by the rest of the game.",
        SectionFontPacks = "Added font packs",
        FontPackHint =
            "Add a global-client .ttmp2 font pack, or download the Sinophone CJK font above. " +
            "An added pack is copied into the plugin folder, so the downloaded .ttmp2 can be " +
            "deleted. The game reads the selected pack on its next start. The plugin ships no font data.",
        UseOriginalFont = "Use the game's original font",
        AddFontPack = "Add a .ttmp2 font pack",
        AddingFontPack = "Adding the font pack...",
        RemoveFontPack = "Remove",
        FontPacksEmpty = "No font packs added yet.",
        DownloadCjkFont = "Download Sinophone CJK font",
        DownloadingCjkFont = "Downloading the font pack...",
        CjkFontHint =
            "The Sinophone CJK pack is built from Source Han Sans under the SIL Open Font " +
            "License. It covers dialogue, window titles, tabs, names, and tooltips. The pack " +
            "is downloaded once and selected like an added pack.",
        CjkFontLicense = "Font license (SIL OFL)",
        FontPackPartialCoverage =
            "This pack leaves some in-game font families Latin-only ({0}). " +
            "Window titles, tabs, and some HUD labels may show the missing-glyph mark. " +
            "Download the Sinophone CJK font for full coverage.",
        FontApplyReload = "Apply & reload font",
        FontReloadNow = "Reload game font",
        FontPendingApplyHint =
            "Font selection changed. Click Apply & reload font to load it now (no restart required).",
        SectionDisplay = "Display",
        ShowSpeakerName = "Show speaker name",
        ShowSpeakerNameEnglish = "Show English speaker name",
        ShowSpeakerNameHint = "The Chinese name is shown with the English name in parentheses.",
        HideWhenNoTranslation = "Hide when no translation is found",
        HideWhenNoTranslationHint =
            "When off, an untranslated line falls back to the English text. " +
            "The overlay never shows both languages at once.",
        SectionOtherReaders = "What other readers see",
        OtherReadersHint =
            "The screen always shows Chinese. Choose English original so other plugins and the " +
            "game log still read English, or Chinese translation to share the translated text.",
        ShareOriginal = "English original",
        ShareTranslation = "Chinese translation",
        SectionOverlayPosition = "Overlay position",
        LockOverlay = "Lock overlay position",
        Clickthrough = "Click-through",
        OverlayWidth = "Width",
        OverlayOffsetX = "Horizontal offset (0 = center)",
        OffsetFromBottom = "Distance from screen bottom",
        AnchorOverlayBottom = "Keep the bottom line fixed when text grows",
        PreviewOverlay = "Preview overlay",
        ResetTalkLayout = "Reset Talk layout",
        SectionAppearance = "Appearance",
        UseDefaultAppearance = "Use the default colors and opacity",
        FollowingDefaults = "Following the defaults on General → Appearance.",
        ColorSpeakerName = "Speaker name",
        ColorUntranslatedFallback = "Untranslated fallback",
        BackgroundOpacity = "Background opacity",

        SubtitleEnable = "Enable translation in Talk subtitles",
        SubtitleHint = "Subtitles use the Talk overlay's appearance.",
        ResetSubtitleLayout = "Reset subtitle layout",

        BubbleEnable = "Translate NPC chat bubbles",
        BubbleHint = "The Chinese is written into the game's own bubble, above the NPC's head.",
        BubbleWarning =
            "Chat bubbles use the game's own font and need a CJK game font (a font mod, or an " +
            "added pack in the settings). " +
            "The bubble layout is still being checked in game, so this is off by default.",

        BattleTalkEnable = "Translate battle talk",
        BattleTalkHint =
            "Boss shouts, dungeon narration, and duty NPC lines, in the game's own box at the top " +
            "of the screen. The name follows the speaker name setting on the Talk tab.",
        BattleTalkWarning =
            "Battle talk uses the game's own font and needs a CJK game font (a font mod, or an " +
            "added pack in the settings). A line with no " +
            "translation stays English, and so does the line already on screen when the switch is " +
            "turned off. This is off by default.",

        SelectionEnable = "Enable translation in selection dialogs",
        SelectionWarning =
            "Selection dialogs are translated in place, with no overlay. " +
            "This needs a CJK game font (a font mod, or an added pack in the settings), " +
            "or the Chinese text shows the missing-glyph character.",
        SelectionHint = "Prompts and option labels are replaced in the game's own dialog.",
        SelectionAdvanced = "Advanced: choose dialog types",
        SelectionYesNo = "Yes / No prompt",
        SelectionString = "List of text options",
        SelectionIcon = "List of icon options",
        SelectionOk = "Single OK prompt",
        SelectionCutScene = "Cutscene choice",

        NameplateWarning =
            "The Chinese name is written into the game's own nameplate above every visible NPC " +
            "and object, such as a summoning bell, company chest, or door. " +
            "It needs a CJK game font (a font mod, or an added pack in the settings), " +
            "or the name shows the missing-glyph character. " +
            "Nameplates must be visible in the game settings.",
        NameplateEnable = "Show Chinese names on nameplates",
        NameplateHint =
            "Every visible nameplate is translated, not only the target. " +
            "Player names are not translated.",
        NameplateShowEnglish = "Show the English name too",
        BilingualHint = "The English name follows the Chinese name in brackets, on the same line.",
        NamesHint = "Every surface that shows a name. Each row has its own mode and English switch.",
        NamesNativeWarning =
            "Native modes write Chinese into the game's own windows. The game's font has no " +
            "Chinese glyphs, so install a CJK game font first: a font mod, or an added pack in " +
            "the settings.",
        ShowEnglishColumn = "Show English",

        ItemEnable = "Show the Chinese name of the hovered item",
        ItemNative = "Native item tooltip",
        ItemNativeWarning =
            "Native mode writes the name into the game's own item tooltip. " +
            "The game's font has no Chinese glyphs, so install a CJK game font first: a font mod, " +
            "or an added pack in the settings.",
        ItemNativeFallback = "A tooltip the plugin cannot write falls back to the overlay.",
        ItemOverlayHint = "The name follows the mouse, above the item tooltip.",
        SectionLanguage = "Language",
        ItemChineseOnly = "Chinese only",
        ItemBoth = "Chinese and English",
        ItemNativeAppearance = "Native mode draws the name with the game's own colors and size.",
        ColorTranslatedName = "Translated name",
        ColorEnglishName = "English name",

        DataDownloadOnLoad = "Download data updates on load",
        DataDownloadOnLoadHint =
            "Runs in the background. The old data stays in use until the new data is ready.",
        DataDownloadBoth = "Download both language variants",
        DataDownloadBothHint =
            "Off downloads only the selected variant. Fallback uses the other variant only if it " +
            "is already on disk.",
        Cancel = "Cancel",
        DownloadUpdate = "Download update",
        DownloadOrUpdate = "Download / update data",
        CheckForUpdates = "Check for updates",

        LogsIntro =
            "Choose which of the plugin's own messages appear in Dalamud's plugin log. " +
            "Each switch hides one group's detail messages. Warnings and errors always show.",
        ShowEveryGroup = "Show every group",
        HideEveryDetail = "Hide every detail message",
        SectionGroups = "Groups",
        LogDialogue = "Dialogue lookups",
        LogDialogueHint = "Every Talk and subtitle line, with the lookup that answered it.",
        LogNativeText = "Native text",
        LogNativeTextHint = "Writes into the game's own windows, and the game font replacement.",
        LogSelection = "Selection dialogs",
        LogSelectionHint = "Each prompt and option the plugin translates.",
        LogNameplates = "Nameplates",
        LogNameplatesHint = "One line for every name it puts on a nameplate.",
        LogItemNames = "Item names",
        LogItemNamesHint = "Item name lookups that find no translation.",
        LogData = "Translation data",
        LogDataHint = "Loading, indexing, and download checks.",
        LogPlugin = "Plugin",
        LogPluginHint = "Load, unload, and settings changes.",

        StatusWarning =
            "Early development. Some NPC dialogue is not detected, " +
            "and text that exists in no game dump stays untranslated.",
        StatusActive = "Active",
        StatusPaused = "Paused",

        StatusNoData = "No translation data loaded. Use \"Download / update data\" in the settings.",
        StatusFont = "Font: {0}",
        StatusFontMissing = "Font: not found (Chinese text may render as boxes).",
        StatusSystemFontSuffix = " (system font)",
        StatusVariantSimplified = "Simplified",
        StatusVariantTraditional = "Traditional",
        StatusFallbackSuffix = " + fallback",
        StatusSummary = "{0}: {1:N0} dialogue entries, {2:N0} name entries.\n{3}",
        DataSourceBuiltIn = "No translation data installed yet. Download ixion data below.",
        DataSourceMissingVariant =
            "Using downloaded ixion data. One variant is still missing.",
        DataSourceSelectedOnly = "Using ixion data ({0}) for the selected variant only.",
        DataSourceBoth = "Using ixion data ({0}).",
        DataSourceUnknownVersion = "unknown version",
        DataSourceVersion = "version {0}",
        AboutText = "Sinophone {0} by {1}",
    };
}
