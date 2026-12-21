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
            surfaces);
    }

    internal SurfaceSnapshot Surface(TranslationSurface surface)
        => SurfaceIndex.TryGetValue(surface, out var index) ? SurfaceAt(index) : default;

    internal DisplayMode ModeOf(TranslationSurface surface)
        => Surface(surface).Mode;

    internal bool ShowEnglishOf(TranslationSurface surface)
        => Surface(surface).ShowEnglish;

    /// <summary>What changed between <paramref name="previous"/> and this snapshot.</summary>
    public SettingsChanges Diff(SettingsSnapshot previous)
    {
        var storeReload = Variant != previous.Variant
                          || Conversion != previous.Conversion
                          || UseFallbackVariant != previous.UseFallbackVariant;

        var fontRebuild = storeReload
                          || Math.Abs(FontSize - previous.FontSize) > 0.01f
                          || PathChanged(CustomFontPath, previous.CustomFontPath);

        var nameplates = Surface(TranslationSurface.Nameplates);
        var previousNameplates = previous.Surface(TranslationSurface.Nameplates);
        var interactables = Surface(TranslationSurface.Interactables);
        var previousInteractables = previous.Surface(TranslationSurface.Interactables);
        var minionsAndPets = Surface(TranslationSurface.MinionsAndPets);
        var previousMinionsAndPets = previous.Surface(TranslationSurface.MinionsAndPets);
        var targetNameEnglishChanged = nameplates.ShowEnglish != previousNameplates.ShowEnglish
                                       || interactables.ShowEnglish != previousInteractables.ShowEnglish;
        var targetRefresh = storeReload
                            || Enabled != previous.Enabled
                            || nameplates.Mode != previousNameplates.Mode
                            || interactables.Mode != previousInteractables.Mode
                            || minionsAndPets.Mode != previousMinionsAndPets.Mode
                            || targetNameEnglishChanged;

        var items = Surface(TranslationSurface.Items);
        var previousItems = previous.Surface(TranslationSurface.Items);
        var otherItems = Surface(TranslationSurface.OtherItemNames);
        var previousOtherItems = previous.Surface(TranslationSurface.OtherItemNames);
        var itemDescriptions = Surface(TranslationSurface.ItemDescriptions);
        var previousItemDescriptions = previous.Surface(TranslationSurface.ItemDescriptions);
        var itemRefresh = storeReload
                          || Enabled != previous.Enabled
                          || items.Mode != previousItems.Mode
                          || items.ShowEnglish != previousItems.ShowEnglish
                          || otherItems.Mode != previousOtherItems.Mode
                          || itemDescriptions.Mode != previousItemDescriptions.Mode;

        var shops = Surface(TranslationSurface.Shops);
        var previousShops = previous.Surface(TranslationSurface.Shops);
        var shopRefresh = storeReload
                          || Enabled != previous.Enabled
                          || shops.Mode != previousShops.Mode
                          || items.Mode != previousItems.Mode
                          || items.ShowEnglish != previousItems.ShowEnglish
                          || otherItems.Mode != previousOtherItems.Mode;

        var collectibleNames = Surface(TranslationSurface.CollectibleNames);
        var previousCollectibleNames = previous.Surface(TranslationSurface.CollectibleNames);

        var actions = Surface(TranslationSurface.Actions);
        var previousActions = previous.Surface(TranslationSurface.Actions);
        var actionDescriptions = Surface(TranslationSurface.ActionDescriptions);
        var previousActionDescriptions = previous.Surface(TranslationSurface.ActionDescriptions);
        var statusNames = Surface(TranslationSurface.StatusNames);
        var previousStatusNames = previous.Surface(TranslationSurface.StatusNames);
        var statusDescriptions = Surface(TranslationSurface.StatusDescriptions);
        var previousStatusDescriptions = previous.Surface(TranslationSurface.StatusDescriptions);
        var actionsRefresh = storeReload
                             || Enabled != previous.Enabled
                             || actions.Mode != previousActions.Mode
                             || actionDescriptions.Mode != previousActionDescriptions.Mode
                             || actions.ShowEnglish != previousActions.ShowEnglish
                             || statusNames.Mode != previousStatusNames.Mode
                             || statusDescriptions.Mode != previousStatusDescriptions.Mode
                             || statusNames.ShowEnglish != previousStatusNames.ShowEnglish
                             || minionsAndPets.Mode != previousMinionsAndPets.Mode
                             || collectibleNames.Mode != previousCollectibleNames.Mode;

        var map = Surface(TranslationSurface.Map);
        var previousMap = previous.Surface(TranslationSurface.Map);
        var mapRefresh = storeReload
                         || Enabled != previous.Enabled
                         || map.Mode != previousMap.Mode
                         || map.ShowEnglish != previousMap.ShowEnglish;

        var quests = Surface(TranslationSurface.Quests);
        var previousQuests = previous.Surface(TranslationSurface.Quests);
        var questDetails = Surface(TranslationSurface.QuestDetails);
        var previousQuestDetails = previous.Surface(TranslationSurface.QuestDetails);
        var questRefresh = storeReload
                           || Enabled != previous.Enabled
                           || quests.Mode != previousQuests.Mode
                           || quests.ShowEnglish != previousQuests.ShowEnglish
                           || questDetails.Mode != previousQuestDetails.Mode;

        var duties = Surface(TranslationSurface.Duties);
        var previousDuties = previous.Surface(TranslationSurface.Duties);
        var dutyDescriptions = Surface(TranslationSurface.DutyDescriptions);
        var previousDutyDescriptions = previous.Surface(TranslationSurface.DutyDescriptions);
        var dutyRefresh = storeReload
                          || Enabled != previous.Enabled
                          || duties.Mode != previousDuties.Mode
                          || duties.ShowEnglish != previousDuties.ShowEnglish
                          || dutyDescriptions.Mode != previousDutyDescriptions.Mode;

        var collectibleRefresh = storeReload
                                 || Enabled != previous.Enabled
                                 || minionsAndPets.Mode != previousMinionsAndPets.Mode
                                 || collectibleNames.Mode != previousCollectibleNames.Mode;

        var menus = Surface(TranslationSurface.Menus);
        var previousMenus = previous.Surface(TranslationSurface.Menus);
        var otherMenus = Surface(TranslationSurface.OtherMenus);
        var previousOtherMenus = previous.Surface(TranslationSurface.OtherMenus);
        var menuRefresh = storeReload
                          || Enabled != previous.Enabled
                          || menus.Mode != previousMenus.Mode
                          || otherMenus.Mode != previousOtherMenus.Mode
                          || collectibleNames.Mode != previousCollectibleNames.Mode;

        var chatLog = Surface(TranslationSurface.ChatLog);
        var previousChatLog = previous.Surface(TranslationSurface.ChatLog);
        var combatChatLog = Surface(TranslationSurface.CombatAndLinkedChatLog);
        var previousCombatChatLog = previous.Surface(TranslationSurface.CombatAndLinkedChatLog);
        var chatLogRefresh = storeReload
                             || Enabled != previous.Enabled
                             || chatLog.Mode != previousChatLog.Mode
                             || combatChatLog.Mode != previousCombatChatLog.Mode;

        var pageSettingsChanged = NativeUiEnabled != previous.NativeUiEnabled
                                  || StoryPages != previous.StoryPages
                                  || PageSensitiveSheets != previous.PageSensitiveSheets
                                  || PageAllSheets != previous.PageAllSheets
                                  || ((NativeUiEnabled || PageAllSheets)
                                      && (UseFallbackVariant != previous.UseFallbackVariant
                                          || Variant != previous.Variant
                                          || Conversion != previous.Conversion))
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
            MenuRefresh: menuRefresh,
            ChatLogRefresh: chatLogRefresh,
            NativeTextModeChanged: ModeOf(TranslationSurface.Talk) != previous.ModeOf(TranslationSurface.Talk)
                                   || ModeOf(TranslationSurface.Subtitle) != previous.ModeOf(TranslationSurface.Subtitle),
            ChatBubbleSettingsChanged: ModeOf(TranslationSurface.ChatBubbles) != previous.ModeOf(TranslationSurface.ChatBubbles),
            SelectionSettingsChanged: SelectionSettingsChanged(previous),
            PluginDisabled: previous.Enabled && !Enabled,
            PluginPowerChanged: Enabled != previous.Enabled,
            FontPackChanged: PathChanged(ActiveFontPack, previous.ActiveFontPack));
    }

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
    bool MenuRefresh,
    bool ChatLogRefresh,
    bool NativeTextModeChanged,
    bool ChatBubbleSettingsChanged,
    bool SelectionSettingsChanged,
    bool PluginDisabled,
    bool PluginPowerChanged,
    bool FontPackChanged);
