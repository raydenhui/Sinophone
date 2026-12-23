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
internal readonly record struct SurfaceSnapshot(DisplayMode Mode, bool ShowEnglish);

internal readonly record struct SettingsSnapshot(
    ChineseVariant Variant,
    ChineseConversion Conversion,
    bool UseFallbackVariant,
    bool DownloadBothVariants,
    bool Enabled,
    string ActiveFontPack,
    bool SelectionYesNo,
    bool SelectionString,
    bool SelectionIconString,
    bool SelectionOk,
    bool SelectionCutScene,
    float FontSize,
    string CustomFontPath,
    StoryPagePolicy StoryPages,
    bool PageSensitiveSheets,
    bool PageAllSheets,
    bool NativeUiEnabled,
    bool ShowQuickToggleButton,
    SurfaceSnapshot[] Surfaces)
{
    private static readonly Dictionary<TranslationSurface, int> SurfaceIndex = BuildSurfaceIndex();

    public static SettingsSnapshot Capture(Configuration configuration)
    {
        var descriptors = SurfaceRegistry.All;
        var surfaces = new SurfaceSnapshot[descriptors.Count];
        for (var i = 0; i < descriptors.Count; i++)
        {
            var preference = configuration.SurfaceSettingsFor(descriptors[i].Surface);
            surfaces[i] = new SurfaceSnapshot(preference.Mode, preference.ShowEnglish);
        }

        return new SettingsSnapshot(
            configuration.Variant,
            configuration.Conversion,
            configuration.UseFallbackVariant,
            configuration.DownloadBothVariants,
            configuration.Enabled,
            configuration.ActiveFontPack ?? string.Empty,
            configuration.SelectionYesNo,
            configuration.SelectionString,
            configuration.SelectionIconString,
            configuration.SelectionOk,
            configuration.SelectionCutScene,
            configuration.FontSize,
            configuration.CustomFontPath ?? string.Empty,
            configuration.StoryPages,
            configuration.PageSensitiveSheets,
            configuration.PageAllSheets,
            configuration.NativeUiEnabled,
            configuration.ShowQuickToggleButton,
            surfaces);
    }

    internal SurfaceSnapshot Surface(TranslationSurface surface)
        => SurfaceIndex.TryGetValue(surface, out var index) ? SurfaceAt(index) : default;

    internal DisplayMode ModeOf(TranslationSurface surface)
        => Surface(surface).Mode;

    /// <summary>What changed between <paramref name="previous"/> and this snapshot.</summary>
    public SettingsChanges Diff(SettingsSnapshot previous)
    {
        var storeReload = Variant != previous.Variant
                          || Conversion != previous.Conversion
                          || UseFallbackVariant != previous.UseFallbackVariant;
        var baseRefresh = storeReload || Enabled != previous.Enabled;

        var fontRebuild = storeReload
                          || Math.Abs(FontSize - previous.FontSize) > 0.01f
                          || PathChanged(CustomFontPath, previous.CustomFontPath);

        var targetNameEnglishChanged = ShowEnglishChanged(previous, TranslationSurface.Nameplates)
                                       || ShowEnglishChanged(previous, TranslationSurface.Interactables);
        var targetRefresh = baseRefresh
                            || targetNameEnglishChanged
                            || ModeChanged(previous, TranslationSurface.Nameplates)
                            || ModeChanged(previous, TranslationSurface.Interactables)
                            || ModeChanged(previous, TranslationSurface.MinionsAndPets);

        var itemSurfaceChanged = SurfaceChanged(previous, TranslationSurface.Items)
                                 || ModeChanged(previous, TranslationSurface.OtherItemNames);
        var itemRefresh = baseRefresh
                          || itemSurfaceChanged
                          || ModeChanged(previous, TranslationSurface.ItemDescriptions);

        var shopRefresh = baseRefresh
                          || itemSurfaceChanged
                          || ModeChanged(previous, TranslationSurface.Shops);

        var collectibleChanged = ModeChanged(previous, TranslationSurface.MinionsAndPets)
                                 || ModeChanged(previous, TranslationSurface.CollectibleNames);

        var actionsRefresh = baseRefresh
                             || collectibleChanged
                             || SurfaceChanged(previous, TranslationSurface.Actions)
                             || ModeChanged(previous, TranslationSurface.ActionDescriptions)
                             || SurfaceChanged(previous, TranslationSurface.StatusNames)
                             || ModeChanged(previous, TranslationSurface.StatusDescriptions);

        var mapRefresh = baseRefresh || SurfaceChanged(previous, TranslationSurface.Map);

        var questRefresh = baseRefresh
                           || SurfaceChanged(previous, TranslationSurface.Quests)
                           || ModeChanged(previous, TranslationSurface.QuestDetails);

        var dutyRefresh = baseRefresh
                          || SurfaceChanged(previous, TranslationSurface.Duties)
                          || ModeChanged(previous, TranslationSurface.DutyDescriptions);

        var collectibleRefresh = baseRefresh || collectibleChanged;

        var codexRefresh = baseRefresh || ModeChanged(previous, TranslationSurface.CodexAndNotes);

        var menuRefresh = baseRefresh
                          || ModeChanged(previous, TranslationSurface.Menus)
                          || ModeChanged(previous, TranslationSurface.OtherMenus)
                          || ModeChanged(previous, TranslationSurface.CollectibleNames);

        var chatLogRefresh = baseRefresh
                             || ModeChanged(previous, TranslationSurface.ChatLog)
                             || ModeChanged(previous, TranslationSurface.CombatAndLinkedChatLog);

        var pageSettingsChanged = NativeUiEnabled != previous.NativeUiEnabled
                                  || StoryPages != previous.StoryPages
                                  || PageSensitiveSheets != previous.PageSensitiveSheets
                                  || PageAllSheets != previous.PageAllSheets
                                  || ((NativeUiEnabled || PageAllSheets) && storeReload)
                                  || AnySurfacePageSettingChanged(previous);

        return new SettingsChanges(
            StoreReload: storeReload,
            PageSettingsChanged: pageSettingsChanged,
            DownloadCheck: DownloadBothVariants != previous.DownloadBothVariants,
            FontRebuild: fontRebuild,
            TargetNameEnglishChanged: targetNameEnglishChanged,
            TargetRefresh: targetRefresh,
            ItemRefresh: itemRefresh,
            ShopRefresh: shopRefresh,
            ActionsRefresh: actionsRefresh,
            MapRefresh: mapRefresh,
            QuestRefresh: questRefresh,
            DutyRefresh: dutyRefresh,
            CollectibleRefresh: collectibleRefresh,
            CodexRefresh: codexRefresh,
            MenuRefresh: menuRefresh,
            ChatLogRefresh: chatLogRefresh,
            NativeTextModeChanged: ModeChanged(previous, TranslationSurface.Talk)
                                   || ModeChanged(previous, TranslationSurface.Subtitle),
            ChatBubbleSettingsChanged: ModeChanged(previous, TranslationSurface.ChatBubbles),
            SelectionSettingsChanged: SelectionSettingsChanged(previous),
            PluginDisabled: previous.Enabled && !Enabled,
            PluginPowerChanged: Enabled != previous.Enabled,
            FontPackChanged: PathChanged(ActiveFontPack, previous.ActiveFontPack),
            QuickToggleDisabled: previous.ShowQuickToggleButton && !ShowQuickToggleButton);
    }

    private bool ModeChanged(SettingsSnapshot previous, TranslationSurface surface)
        => Surface(surface).Mode != previous.Surface(surface).Mode;

    private bool ShowEnglishChanged(SettingsSnapshot previous, TranslationSurface surface)
        => Surface(surface).ShowEnglish != previous.Surface(surface).ShowEnglish;

    private bool SurfaceChanged(SettingsSnapshot previous, TranslationSurface surface)
        => Surface(surface) != previous.Surface(surface);

    private bool AnySurfacePageSettingChanged(SettingsSnapshot previous)
    {
        var descriptors = SurfaceRegistry.All;
        for (var i = 0; i < descriptors.Count; i++)
        {
            var descriptor = descriptors[i];
            if (!descriptor.SupportsPage)
                continue;

            var current = SurfaceAt(i);
            var prior = previous.SurfaceAt(i);

            var currentPage = IsPageMode(current.Mode);
            var priorPage = previous.IsPageMode(prior.Mode);
            if (currentPage != priorPage)
                return true;

            if (descriptor.SupportsBilingualPage && currentPage && current.ShowEnglish != prior.ShowEnglish)
                return true;
        }

        return false;
    }

    private SurfaceSnapshot SurfaceAt(int index)
        => Surfaces is not null && (uint)index < (uint)Surfaces.Length
            ? Surfaces[index]
            : default;

    private bool SelectionSettingsChanged(SettingsSnapshot previous)
        => ModeOf(TranslationSurface.Selection) != previous.ModeOf(TranslationSurface.Selection)
           || SelectionYesNo != previous.SelectionYesNo
           || SelectionString != previous.SelectionString
           || SelectionIconString != previous.SelectionIconString
           || SelectionOk != previous.SelectionOk
           || SelectionCutScene != previous.SelectionCutScene;

    private bool IsPageMode(DisplayMode mode)
        => mode == DisplayMode.NativePage
           || (mode == DisplayMode.Auto && NativeUiEnabled);

    private static bool PathChanged(string current, string previous)
        => !string.Equals(current, previous, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<TranslationSurface, int> BuildSurfaceIndex()
    {
        var descriptors = SurfaceRegistry.All;
        var index = new Dictionary<TranslationSurface, int>(descriptors.Count);
        for (var i = 0; i < descriptors.Count; i++)
            index[descriptors[i].Surface] = i;
        return index;
    }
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
    bool ShopRefresh,
    bool ActionsRefresh,
    bool MapRefresh,
    bool QuestRefresh,
    bool DutyRefresh,
    bool CollectibleRefresh,
    bool CodexRefresh,
    bool MenuRefresh,
    bool ChatLogRefresh,
    bool NativeTextModeChanged,
    bool ChatBubbleSettingsChanged,
    bool SelectionSettingsChanged,
    bool PluginDisabled,
    bool PluginPowerChanged,
    bool FontPackChanged,
    bool QuickToggleDisabled);
