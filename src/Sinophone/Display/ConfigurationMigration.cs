namespace Sinophone.Display;

/// <summary>Maps the old per-surface booleans to the new surface preferences once.</summary>
internal static class ConfigurationMigration
{
    public static void MigrateToV5(Configuration configuration)
    {
        SyncLegacySurfaceSettings(configuration);
        configuration.Version = 5;
    }

    /// <summary>
    /// Keeps the new surface preferences in step with the old controls until the settings UI
    /// is replaced. The old controls are still the only UI in this slice.
    /// </summary>
    public static void SyncLegacySurfaceSettings(Configuration configuration)
    {
        configuration.TalkSettings = Talk(configuration);
        configuration.SubtitleSettings = Subtitle(configuration);
        configuration.SelectionSettings = Selection(configuration);
        configuration.BattleTalkSettings = BattleTalk(configuration);
        configuration.ChatBubblesSettings = ChatBubbles(configuration);
        configuration.NameplateSettings = Nameplates(configuration);
        configuration.ItemNameSettings = ItemName(configuration);
        configuration.ActionSettings = Actions(configuration);
        configuration.ActionDescriptionSettings = new SurfacePreference { Mode = configuration.ActionSettings.Mode };
        configuration.MapSettings = Map(configuration);
        configuration.MenuSettings = Menus(configuration);

        // Any story surface can own the story-page policy. A config that never used pages
        // keeps the current value, which is All for a first release.
        if (configuration.TalkSettings.Mode == DisplayMode.NativePage
            || configuration.BattleTalkSettings.Mode == DisplayMode.NativePage
            || configuration.ChatBubblesSettings.Mode == DisplayMode.NativePage)
        {
            configuration.StoryPages = StoryPagePolicy.All;
        }

        configuration.PageSensitiveSheets =
            configuration.SelectionSettings.Mode == DisplayMode.NativePage
            || configuration.NameplateSettings.Mode == DisplayMode.NativePage
            || configuration.ItemNameSettings.Mode == DisplayMode.NativePage
            || configuration.ActionSettings.Mode == DisplayMode.NativePage
            || configuration.MapSettings.Mode == DisplayMode.NativePage
            || configuration.MenuSettings.Mode == DisplayMode.NativePage;
    }

    private static SurfacePreference Talk(Configuration c)
        => new()
        {
            Mode = c.NativeUiEnabled && c.NativeTalk
                ? DisplayMode.NativePage
                : !c.ShowInTalk
                    ? DisplayMode.Off
                    : c.NativeTextMode
                        ? DisplayMode.InGameText
                        : DisplayMode.Overlay,
        };

    private static SurfacePreference Subtitle(Configuration c)
        => new()
        {
            Mode = !c.ShowInTalkSubtitle
                ? DisplayMode.Off
                : c.SubtitleNativeTextMode
                    ? DisplayMode.InGameText
                    : DisplayMode.Overlay,
        };

    private static SurfacePreference Selection(Configuration c)
        => new()
        {
            Mode = c.NativeUiEnabled && c.NativeSelection
                ? DisplayMode.NativePage
                : c.ShowInSelectionDialogs
                    ? DisplayMode.InGameText
                    : DisplayMode.Off,
        };

    private static SurfacePreference BattleTalk(Configuration c)
        => new()
        {
            Mode = c.NativeUiEnabled && c.NativeBattleTalk
                ? DisplayMode.NativePage
                : c.ShowInBattleTalk
                    ? DisplayMode.InGameText
                    : DisplayMode.Off,
        };

    private static SurfacePreference ChatBubbles(Configuration c)
        => new()
        {
            Mode = c.NativeUiEnabled && c.NativeChatBubbles
                ? DisplayMode.NativePage
                : c.ShowInChatBubbles
                    ? DisplayMode.InGameText
                    : DisplayMode.Off,
        };

    private static SurfacePreference Nameplates(Configuration c)
        => new()
        {
            Mode = c.NativeUiEnabled && c.NativeNames
                ? DisplayMode.NativePage
                : c.ShowTargetName
                    ? DisplayMode.InGameText
                    : DisplayMode.Off,
            ShowEnglish = c.TargetNameShowEnglish,
        };

    private static SurfacePreference ItemName(Configuration c)
        => new()
        {
            Mode = c.NativeUiEnabled && c.NativeItems
                ? DisplayMode.NativePage
                : c.ItemNameNativeMode
                    ? DisplayMode.InGameText
                    : c.ShowItemName
                        ? DisplayMode.Overlay
                        : DisplayMode.Off,
            ShowEnglish = c.ShowOriginal,
        };

    private static SurfacePreference Actions(Configuration c)
        => new()
        {
            Mode = c.NativeUiEnabled && c.NativeActions ? DisplayMode.NativePage : DisplayMode.Off,
            ShowEnglish = c.NativeBilingualActions,
        };

    private static SurfacePreference Map(Configuration c)
        => new()
        {
            Mode = c.NativeUiEnabled && c.NativeMap ? DisplayMode.NativePage : DisplayMode.Off,
            ShowEnglish = c.NativeBilingualMap,
        };

    private static SurfacePreference Menus(Configuration c)
        => new()
        {
            Mode = c.NativeUiEnabled && c.NativeMenus ? DisplayMode.NativePage : DisplayMode.Off,
        };
}
