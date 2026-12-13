namespace Sinophone.Localization;

/// <summary>
/// Every piece of text the settings window and its status lines show. Each language fills every
/// member, so a missing translation is a compile error instead of an English line in the middle
/// of a Chinese window.
/// </summary>
public sealed class InterfaceStrings
{
    public required string TabGeneral { get; init; }
    public required string TabComponents { get; init; }
    public required string TabData { get; init; }
    public required string TabLogs { get; init; }
    public required string TabStatus { get; init; }
    public required string TabNativeUi { get; init; }
    public required string NativeIntro { get; init; }
    public required string NativeMaster { get; init; }
    public required string NativeMasterHint { get; init; }
    public required string NativeActions { get; init; }
    public required string NativeActionDescriptions { get; init; }
    public required string NativeMap { get; init; }
    public required string NativeMenus { get; init; }
    public required string NativeBilingual { get; init; }
    public required string NativeBilingualHint { get; init; }
    public required string NativePrepare { get; init; }
    public required string NativeApplyPages { get; init; }
    public required string NativeRebuildCache { get; init; }
    public required string NativeClear { get; init; }
    public required string NativePendingChangesHint { get; init; }
    public required string NativePackMissing { get; init; }
    public required string NativeStatus { get; init; }
    public required string NativeRestart { get; init; }
    public required string NativeSummary { get; init; }
    public required string NativeRawTitle { get; init; }
    public required string NativeRawHint { get; init; }
    public required string NativeRawDownload { get; init; }
    public required string NativeRawClear { get; init; }
    public required string NativeRawStatus { get; init; }
    public required string NativeRawVersion { get; init; }

    public required string SectionStoryPages { get; init; }
    public required string StoryPagesAuto { get; init; }
    public required string StoryPagesAll { get; init; }
    public required string StoryPagesNone { get; init; }
    public required string StoryPagesHint { get; init; }
    public required string PageSensitiveSheets { get; init; }
    public required string PageAllSheets { get; init; }
    public required string PageSensitiveSheetsHint { get; init; }
    public required string PageAllSheetsHint { get; init; }
    public required string ModeOff { get; init; }
    public required string ModeAuto { get; init; }
    public required string ModeNativePage { get; init; }
    public required string ModeMixed { get; init; }
    public required string ModeLegend { get; init; }
    public required string SectionPresets { get; init; }
    public required string PresetsHint { get; init; }
    public required string PresetFullChinese { get; init; }
    public required string PresetFullChineseHint { get; init; }
    public required string PresetPluginSafe { get; init; }
    public required string PresetPluginSafeHint { get; init; }
    public required string PresetStoryOnly { get; init; }
    public required string PresetStoryOnlyHint { get; init; }
    public required string PresetOverlayOnly { get; init; }
    public required string PresetOverlayOnlyHint { get; init; }
    public required string CategoryStoryDialogue { get; init; }
    public required string CategoryNamesWorld { get; init; }
    public required string CategoryUiSystems { get; init; }
    public required string GroupQuests { get; init; }
    public required string GroupNames { get; init; }
    public required string GroupItems { get; init; }
    public required string GroupActions { get; init; }
    public required string GroupStatuses { get; init; }
    public required string GroupDuties { get; init; }
    public required string SurfaceQuests { get; init; }
    public required string SurfaceQuestNames { get; init; }
    public required string SurfaceQuestDetails { get; init; }
    public required string SurfaceNameplates { get; init; }
    public required string SurfaceCollectibleNames { get; init; }
    public required string SurfaceItemNames { get; init; }
    public required string SurfaceItemDescriptions { get; init; }
    public required string SurfaceActionNames { get; init; }
    public required string SurfaceActionDescriptions { get; init; }
    public required string SurfaceStatusNames { get; init; }
    public required string SurfaceStatusDescriptions { get; init; }
    public required string SurfaceDuties { get; init; }
    public required string SurfaceDutyNames { get; init; }
    public required string SurfaceDutyDescriptions { get; init; }
    public required string SurfaceChatLog { get; init; }
    public required string SurfaceSocial { get; init; }
    public required string SurfaceOthers { get; init; }
    public required string TabOtherSurfaces { get; init; }
    public required string OtherSurfacesHint { get; init; }
    public required string OpenSetup { get; init; }
    public required string FirstRunTitle { get; init; }
    public required string FirstRunIntro { get; init; }
    public required string FirstRunFontHint { get; init; }
    public required string FirstRunNativeStory { get; init; }
    public required string FirstRunNativeStoryHint { get; init; }
    public required string FirstRunNativeText { get; init; }
    public required string FirstRunNativeTextHint { get; init; }
    public required string FirstRunOverlay { get; init; }
    public required string FirstRunOverlayHint { get; init; }
    public required string FirstRunApply { get; init; }
    public required string FirstRunLater { get; init; }
    public required string FirstRunWarning { get; init; }
    public required string FirstRunRestart { get; init; }

    public required string SetupSubtitle { get; init; }
    public required string SetupStepLanguage { get; init; }
    public required string SetupStepFont { get; init; }
    public required string SetupStepSource { get; init; }
    public required string SetupStepMode { get; init; }
    public required string SetupStepSummary { get; init; }
    public required string SetupBack { get; init; }
    public required string SetupNext { get; init; }
    public required string SetupFinish { get; init; }
    public required string SetupSkip { get; init; }
    public required string SetupLanguageTitle { get; init; }
    public required string SetupLanguageIntro { get; init; }
    public required string SetupOverviewTitle { get; init; }
    public required string SetupOverviewBody { get; init; }
    public required string SetupFontPreviewTitle { get; init; }
    public required string SetupFontPreviewInstructions { get; init; }
    public required string SetupFontReferenceLabel { get; init; }
    public required string SetupFontShowNative { get; init; }
    public required string SetupFontTestNative { get; init; }
    public required string SetupFontLoginRequired { get; init; }
    public required string SetupFontQuestion { get; init; }
    public required string SetupFontYes { get; init; }
    public required string SetupFontYesHint { get; init; }
    public required string SetupFontNo { get; init; }
    public required string SetupFontNoHint { get; init; }
    public required string SetupFontOverlay { get; init; }
    public required string SetupFontOverlayHint { get; init; }
    public required string SetupFontInstallTitle { get; init; }
    public required string SetupFontDownloadButton { get; init; }
    public required string SetupFontReadyPending { get; init; }
    public required string SetupFontPenumbraHint { get; init; }
    public required string SetupFontNextBlockedHint { get; init; }
    public required string SetupSourceDataNote { get; init; }
    public required string SetupBadgeRecommended { get; init; }
    public required string SetupBadgeNoRestart { get; init; }
    public required string SetupBadgeRestartRequired { get; init; }
    public required string SetupShowEnglishShortNames { get; init; }
    public required string SetupShowEnglishShortNamesHint { get; init; }
    public required string SetupSummaryTitle { get; init; }
    public required string SetupSummaryLanguage { get; init; }
    public required string SetupSummaryFont { get; init; }
    public required string SetupSummarySource { get; init; }
    public required string SetupSummaryMode { get; init; }
    public required string SetupSummaryBilingual { get; init; }
    public required string SetupSummaryData { get; init; }
    public required string SetupSummaryBilingualOn { get; init; }
    public required string SetupSummaryBilingualOff { get; init; }
    public required string SetupSummaryFontExisting { get; init; }
    public required string SetupSummaryFontPackPending { get; init; }
    public required string SetupSummaryFontOverlay { get; init; }
    public required string SetupSummaryRestartNote { get; init; }

    public required string TabTranslation { get; init; }
    public required string TabAppearance { get; init; }
    public required string TabGameFont { get; init; }

    public required string SectionInterface { get; init; }
    public required string InterfaceLanguageLabel { get; init; }
    public required string InterfaceLanguageHint { get; init; }
    public required string InterfaceLanguageAuto { get; init; }
    public required string LanguageEnglish { get; init; }
    public required string LanguageSimplifiedChinese { get; init; }
    public required string LanguageTraditionalChinese { get; init; }
    public required string LanguageJapanese { get; init; }

    public required string GeneralEnable { get; init; }
    public required string SectionChineseSource { get; init; }
    public required string GeneralSourceHelp { get; init; }
    public required string VariantTraditional { get; init; }
    public required string VariantTraditionalHint { get; init; }
    public required string VariantSimplified { get; init; }
    public required string VariantSimplifiedHint { get; init; }
    public required string GeneralFallback { get; init; }
    public required string GeneralFallbackHint { get; init; }
    public required string SectionConversion { get; init; }
    public required string GeneralConversionHelp { get; init; }
    public required string ConversionNone { get; init; }
    public required string ConversionToTraditional { get; init; }
    public required string ConversionToSimplified { get; init; }
    public required string SectionFontOverlay { get; init; }
    public required string FontSize { get; init; }
    public required string OverlayOpacityDefault { get; init; }
    public required string CustomFontPath { get; init; }
    public required string SectionColors { get; init; }
    public required string ColorNpcName { get; init; }
    public required string ColorTranslatedText { get; init; }
    public required string ColorOriginalText { get; init; }
    public required string GeneralColorHint { get; init; }
    public required string SectionSharedActions { get; init; }
    public required string UseDefaultColorsAll { get; init; }
    public required string ResetAll { get; init; }

    public required string TabTalk { get; init; }
    public required string TabSubtitles { get; init; }
    public required string TabChatBubbles { get; init; }
    public required string TabBattleTalk { get; init; }
    public required string TabSelection { get; init; }
    public required string TabNameplates { get; init; }
    public required string TabItemName { get; init; }
    public required string TabNames { get; init; }

    public required string TalkEnable { get; init; }
    public required string SectionMode { get; init; }
    public required string ModeOverlay { get; init; }
    public required string ModeNative { get; init; }
    public required string TalkNativeWarning { get; init; }
    public required string OpenFontGuide { get; init; }
    public required string GameFontInGeneral { get; init; }
    public required string GameFontHint { get; init; }
    public required string SectionFontPacks { get; init; }
    public required string FontPackHint { get; init; }
    public required string UseOriginalFont { get; init; }
    public required string AddFontPack { get; init; }
    public required string AddingFontPack { get; init; }
    public required string RemoveFontPack { get; init; }
    public required string FontPacksEmpty { get; init; }
    public required string DownloadCjkFont { get; init; }
    public required string DownloadingCjkFont { get; init; }
    public required string CjkFontHint { get; init; }
    public required string CjkFontLicense { get; init; }
    public required string FontPackPartialCoverage { get; init; }
    public required string FontApplyReload { get; init; }
    public required string FontReloadNow { get; init; }
    public required string FontPendingApplyHint { get; init; }
    public required string SectionDisplay { get; init; }
    public required string ShowSpeakerName { get; init; }
    public required string ShowSpeakerNameEnglish { get; init; }
    public required string ShowSpeakerNameHint { get; init; }
    public required string HideWhenNoTranslation { get; init; }
    public required string HideWhenNoTranslationHint { get; init; }
    public required string SectionOtherReaders { get; init; }
    public required string OtherReadersHint { get; init; }
    public required string ShareOriginal { get; init; }
    public required string ShareTranslation { get; init; }
    public required string SectionOverlayPosition { get; init; }
    public required string LockOverlay { get; init; }
    public required string Clickthrough { get; init; }
    public required string OverlayWidth { get; init; }
    public required string OverlayOffsetX { get; init; }
    public required string OffsetFromBottom { get; init; }
    public required string AnchorOverlayBottom { get; init; }
    public required string PreviewOverlay { get; init; }
    public required string ResetTalkLayout { get; init; }
    public required string SectionAppearance { get; init; }
    public required string UseDefaultAppearance { get; init; }
    public required string FollowingDefaults { get; init; }
    public required string ColorSpeakerName { get; init; }
    public required string ColorUntranslatedFallback { get; init; }
    public required string BackgroundOpacity { get; init; }

    public required string SubtitleEnable { get; init; }
    public required string SubtitleHint { get; init; }
    public required string ResetSubtitleLayout { get; init; }

    public required string BubbleEnable { get; init; }
    public required string BubbleHint { get; init; }
    public required string BubbleWarning { get; init; }

    public required string BattleTalkEnable { get; init; }
    public required string BattleTalkHint { get; init; }
    public required string BattleTalkWarning { get; init; }

    public required string SelectionEnable { get; init; }
    public required string SelectionWarning { get; init; }
    public required string SelectionHint { get; init; }
    public required string SelectionAdvanced { get; init; }
    public required string SelectionYesNo { get; init; }
    public required string SelectionString { get; init; }
    public required string SelectionIcon { get; init; }
    public required string SelectionOk { get; init; }
    public required string SelectionCutScene { get; init; }

    public required string NameplateWarning { get; init; }
    public required string NameplateEnable { get; init; }
    public required string NameplateHint { get; init; }
    public required string NameplateShowEnglish { get; init; }
    public required string BilingualHint { get; init; }
    public required string NamesHint { get; init; }
    public required string NamesNativeWarning { get; init; }
    public required string ShowEnglishColumn { get; init; }

    public required string ItemEnable { get; init; }
    public required string ItemNative { get; init; }
    public required string ItemNativeWarning { get; init; }
    public required string ItemNativeFallback { get; init; }
    public required string ItemOverlayHint { get; init; }
    public required string SectionLanguage { get; init; }
    public required string ItemChineseOnly { get; init; }
    public required string ItemBoth { get; init; }
    public required string ItemNativeAppearance { get; init; }
    public required string ColorTranslatedName { get; init; }
    public required string ColorEnglishName { get; init; }

    public required string DataDownloadOnLoad { get; init; }
    public required string DataDownloadOnLoadHint { get; init; }
    public required string DataDownloadBoth { get; init; }
    public required string DataDownloadBothHint { get; init; }
    public required string Cancel { get; init; }
    public required string DownloadUpdate { get; init; }
    public required string DownloadOrUpdate { get; init; }
    public required string CheckForUpdates { get; init; }

    public required string LogsIntro { get; init; }
    public required string ShowEveryGroup { get; init; }
    public required string HideEveryDetail { get; init; }
    public required string SectionGroups { get; init; }
    public required string LogDialogue { get; init; }
    public required string LogDialogueHint { get; init; }
    public required string LogNativeText { get; init; }
    public required string LogNativeTextHint { get; init; }
    public required string LogSelection { get; init; }
    public required string LogSelectionHint { get; init; }
    public required string LogNameplates { get; init; }
    public required string LogNameplatesHint { get; init; }
    public required string LogItemNames { get; init; }
    public required string LogItemNamesHint { get; init; }
    public required string LogData { get; init; }
    public required string LogDataHint { get; init; }
    public required string LogPlugin { get; init; }
    public required string LogPluginHint { get; init; }

    public required string StatusWarning { get; init; }
    public required string StatusActive { get; init; }
    public required string StatusPaused { get; init; }

    public required string StatusNoData { get; init; }
    public required string StatusFont { get; init; }
    public required string StatusFontMissing { get; init; }
    public required string StatusSystemFontSuffix { get; init; }
    public required string StatusVariantSimplified { get; init; }
    public required string StatusVariantTraditional { get; init; }
    public required string StatusFallbackSuffix { get; init; }
    public required string StatusSummary { get; init; }
    public required string DataSourceBuiltIn { get; init; }
    public required string DataSourceMissingVariant { get; init; }
    public required string DataSourceSelectedOnly { get; init; }
    public required string DataSourceBoth { get; init; }
    public required string DataSourceUnknownVersion { get; init; }
    public required string DataSourceVersion { get; init; }
    public required string AboutText { get; init; }

    public static InterfaceStrings For(InterfaceLanguage language)
        => language switch
        {
            InterfaceLanguage.SimplifiedChinese => SimplifiedChineseStrings.Value,
            InterfaceLanguage.TraditionalChinese => TraditionalChineseStrings.Value,
            InterfaceLanguage.Japanese => JapaneseStrings.Value,
            _ => EnglishStrings.Value,
        };
}
