using Sinophone.Display;

namespace Sinophone;

/// <summary>
/// The settings <see cref="Plugin.ApplySettings"/> compares. One capture is taken at load and
/// another on every change, so a value cannot be compared without also being updated.
/// </summary>
/// <remarks>
/// Every field here is compared in <see cref="Diff"/>. A setting that should trigger work must be
/// added to both, or the change is silently ignored. Conversion was once missing from the old
/// hand-written snapshot and a change to it reloaded no data.
/// </remarks>
internal readonly record struct SettingsSnapshot(
    ChineseVariant Variant,
    ChineseConversion Conversion,
    bool UseFallbackVariant,
    bool DownloadBothVariants,
    bool Enabled,
    bool ShowTargetName,
    bool TargetNameShowEnglish,
    bool ShowItemName,
    bool ItemNameNativeMode,
    bool ShowOriginal,
    bool NativeTextMode,
    bool SubtitleNativeTextMode,
    bool NativeTextSharesTranslation,
    string ActiveFontPack,
    bool ShowInChatBubbles,
    bool ShowInSelectionDialogs,
    bool SelectionYesNo,
    bool SelectionString,
    bool SelectionIconString,
    bool SelectionOk,
    bool SelectionCutScene,
    bool SelectionSharesTranslation,
    float FontSize,
    string CustomFontPath,
    StoryPagePolicy StoryPages,
    bool PageSensitiveSheets,
    bool PageAllSheets,
    bool NativeUiEnabled,
    DisplayMode TalkMode,
    DisplayMode SubtitleMode,
    DisplayMode SelectionMode,
    DisplayMode BattleTalkMode,
    DisplayMode ChatBubblesMode,
    DisplayMode NameplatesMode,
    DisplayMode ItemsMode,
    DisplayMode ActionsMode,
    DisplayMode ActionDescriptionsMode,
    DisplayMode MapMode,
    DisplayMode MenusMode,
    DisplayMode QuestsMode,
    DisplayMode DutiesMode,
    DisplayMode ChatLogMode,
    DisplayMode SocialMode,
    DisplayMode OthersMode,
    bool NameplatesShowEnglish,
    bool ItemsShowEnglish,
    bool ActionsShowEnglish,
    bool MapShowEnglish)
{
    public static SettingsSnapshot Capture(Configuration configuration) => new(
        configuration.Variant,
        configuration.Conversion,
        configuration.UseFallbackVariant,
        configuration.DownloadBothVariants,
        configuration.Enabled,
        configuration.ShowTargetName,
        configuration.TargetNameShowEnglish,
        configuration.ShowItemName,
        configuration.ItemNameNativeMode,
        configuration.ShowOriginal,
        configuration.NativeTextMode,
        configuration.SubtitleNativeTextMode,
        configuration.NativeTextSharesTranslation,
        configuration.ActiveFontPack ?? string.Empty,
        configuration.ShowInChatBubbles,
        configuration.ShowInSelectionDialogs,
        configuration.SelectionYesNo,
        configuration.SelectionString,
        configuration.SelectionIconString,
        configuration.SelectionOk,
        configuration.SelectionCutScene,
        configuration.SelectionSharesTranslation,
        configuration.FontSize,
        configuration.CustomFontPath ?? string.Empty,
        configuration.StoryPages,
        configuration.PageSensitiveSheets,
        configuration.PageAllSheets,
        configuration.NativeUiEnabled,
        configuration.SurfaceSettingsFor(TranslationSurface.Talk).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Subtitle).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Selection).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.BattleTalk).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.ChatBubbles).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Nameplates).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Items).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Actions).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.ActionDescriptions).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Map).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Menus).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Quests).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Duties).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.ChatLog).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Social).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Others).Mode,
        configuration.SurfaceSettingsFor(TranslationSurface.Nameplates).ShowEnglish,
        configuration.SurfaceSettingsFor(TranslationSurface.Items).ShowEnglish,
        configuration.SurfaceSettingsFor(TranslationSurface.Actions).ShowEnglish,
        configuration.SurfaceSettingsFor(TranslationSurface.Map).ShowEnglish);

    /// <summary>What changed between <paramref name="previous"/> and this snapshot.</summary>
    public SettingsChanges Diff(SettingsSnapshot previous)
    {
        var storeReload = Variant != previous.Variant
                          || Conversion != previous.Conversion
                          || UseFallbackVariant != previous.UseFallbackVariant;

        var fontRebuild = storeReload
                          || Math.Abs(FontSize - previous.FontSize) > 0.01f
                          || PathChanged(CustomFontPath, previous.CustomFontPath);

        var targetNameEnglishChanged = NameplatesShowEnglish != previous.NameplatesShowEnglish;
        var targetRefresh = storeReload
                            || Enabled != previous.Enabled
                            || NameplatesMode != previous.NameplatesMode
                            || targetNameEnglishChanged;

        var itemRefresh = storeReload
                          || Enabled != previous.Enabled
                          || ItemsMode != previous.ItemsMode
                          || ItemsShowEnglish != previous.ItemsShowEnglish;

        var actionsRefresh = storeReload
                             || Enabled != previous.Enabled
                             || ActionsMode != previous.ActionsMode
                             || ActionDescriptionsMode != previous.ActionDescriptionsMode
                             || ActionsShowEnglish != previous.ActionsShowEnglish;

        var mapRefresh = storeReload
                         || Enabled != previous.Enabled
                         || MapMode != previous.MapMode
                         || MapShowEnglish != previous.MapShowEnglish;

        var pageSettingsChanged = NativeUiEnabled != previous.NativeUiEnabled
                                  || StoryPages != previous.StoryPages
                                  || PageSensitiveSheets != previous.PageSensitiveSheets
                                  || PageAllSheets != previous.PageAllSheets
                                  || ((NativeUiEnabled || PageAllSheets)
                                      && (UseFallbackVariant != previous.UseFallbackVariant
                                          || Variant != previous.Variant
                                          || Conversion != previous.Conversion))
                                  || IsPageMode(TalkMode) != previous.IsPageMode(previous.TalkMode)
                                  || IsPageMode(SubtitleMode) != previous.IsPageMode(previous.SubtitleMode)
                                  || IsPageMode(BattleTalkMode) != previous.IsPageMode(previous.BattleTalkMode)
                                  || IsPageMode(ChatBubblesMode) != previous.IsPageMode(previous.ChatBubblesMode)
                                  || IsPageMode(SelectionMode) != previous.IsPageMode(previous.SelectionMode)
                                  || IsPageMode(NameplatesMode) != previous.IsPageMode(previous.NameplatesMode)
                                  || IsPageMode(ItemsMode) != previous.IsPageMode(previous.ItemsMode)
                                  || IsPageMode(ActionsMode) != previous.IsPageMode(previous.ActionsMode)
                                  || IsPageMode(ActionDescriptionsMode) != previous.IsPageMode(previous.ActionDescriptionsMode)
                                  || IsPageMode(MapMode) != previous.IsPageMode(previous.MapMode)
                                  || IsPageMode(MenusMode) != previous.IsPageMode(previous.MenusMode)
                                  || IsPageMode(QuestsMode) != previous.IsPageMode(previous.QuestsMode)
                                  || IsPageMode(DutiesMode) != previous.IsPageMode(previous.DutiesMode)
                                  || IsPageMode(ChatLogMode) != previous.IsPageMode(previous.ChatLogMode)
                                  || IsPageMode(SocialMode) != previous.IsPageMode(previous.SocialMode)
                                  || IsPageMode(OthersMode) != previous.IsPageMode(previous.OthersMode)
                                  || (IsPageMode(NameplatesMode) && NameplatesShowEnglish != previous.NameplatesShowEnglish)
                                  || (IsPageMode(ItemsMode) && ItemsShowEnglish != previous.ItemsShowEnglish)
                                  || (IsPageMode(ActionsMode) && ActionsShowEnglish != previous.ActionsShowEnglish)
                                  || (IsPageMode(MapMode) && MapShowEnglish != previous.MapShowEnglish);

        return new SettingsChanges(
            StoreReload: storeReload,
            PageSettingsChanged: pageSettingsChanged,
            DownloadCheck: DownloadBothVariants != previous.DownloadBothVariants,
            FontRebuild: fontRebuild,
            TargetNameEnglishChanged: targetNameEnglishChanged,
            TargetRefresh: targetRefresh,
            ItemRefresh: itemRefresh,
            ActionsRefresh: actionsRefresh,
            MapRefresh: mapRefresh,
            NativeTextModeChanged: TalkMode != previous.TalkMode || SubtitleMode != previous.SubtitleMode,
            SharesTranslationChanged: NativeTextSharesTranslation != previous.NativeTextSharesTranslation,
            ChatBubbleSettingsChanged: ChatBubblesMode != previous.ChatBubblesMode,
            SelectionSettingsChanged: SelectionSettingsChanged(previous),
            PluginDisabled: previous.Enabled && !Enabled,
            PluginPowerChanged: Enabled != previous.Enabled,
            FontPackChanged: PathChanged(ActiveFontPack, previous.ActiveFontPack));
    }

    private bool SelectionSettingsChanged(SettingsSnapshot previous)
        => SelectionMode != previous.SelectionMode
           || SelectionYesNo != previous.SelectionYesNo
           || SelectionString != previous.SelectionString
           || SelectionIconString != previous.SelectionIconString
           || SelectionOk != previous.SelectionOk
           || SelectionCutScene != previous.SelectionCutScene
           || SelectionSharesTranslation != previous.SelectionSharesTranslation;

    private bool IsPageMode(DisplayMode mode)
        => mode == DisplayMode.NativePage
           || (mode == DisplayMode.Auto && NativeUiEnabled);

    private static bool PathChanged(string current, string previous)
        => !string.Equals(current, previous, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The work a settings change needs, worked out once per comparison.</summary>
internal readonly record struct SettingsChanges(
    bool StoreReload,
    bool PageSettingsChanged,
    bool DownloadCheck,
    bool FontRebuild,
    bool TargetNameEnglishChanged,
    bool TargetRefresh,
    bool ItemRefresh,
    bool ActionsRefresh,
    bool MapRefresh,
    bool NativeTextModeChanged,
    bool SharesTranslationChanged,
    bool ChatBubbleSettingsChanged,
    bool SelectionSettingsChanged,
    bool PluginDisabled,
    bool PluginPowerChanged,
    bool FontPackChanged);
