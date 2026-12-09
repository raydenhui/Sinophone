using Newtonsoft.Json.Linq;

namespace Sinophone.Display;

/// <summary>Maps legacy v1–v4 per-surface booleans to v5 <see cref="SurfacePreference"/> modes once.</summary>
internal static class ConfigurationMigration
{
    public static void MigrateToV5(Configuration configuration)
    {
        var legacy = configuration.LegacyProperties;
        var nativeTextMode = ReadBool(legacy, "NativeTextMode", false);
        var showInSelectionDialogs = configuration.Version < 2
            ? nativeTextMode
            : ReadBool(legacy, "ShowInSelectionDialogs", false);
        var subtitleNativeTextMode = configuration.Version < 4
            ? nativeTextMode
            : ReadBool(legacy, "SubtitleNativeTextMode", false);

        var nativeUiEnabled = configuration.NativeUiEnabled;
        var showInTalk = ReadBool(legacy, "ShowInTalk", true);
        var showInTalkSubtitle = ReadBool(legacy, "ShowInTalkSubtitle", true);
        var showInBattleTalk = ReadBool(legacy, "ShowInBattleTalk", false);
        var showInChatBubbles = ReadBool(legacy, "ShowInChatBubbles", false);
        var showTargetName = ReadBool(legacy, "ShowTargetName", false);
        var showItemName = ReadBool(legacy, "ShowItemName", false);
        var itemNameNativeMode = ReadBool(legacy, "ItemNameNativeMode", false);

        var nativeTalk = ReadBool(legacy, "NativeTalk", true);
        var nativeSelection = ReadBool(legacy, "NativeSelection", true);
        var nativeBattleTalk = ReadBool(legacy, "NativeBattleTalk", true);
        var nativeChatBubbles = ReadBool(legacy, "NativeChatBubbles", false);
        var nativeNames = ReadBool(legacy, "NativeNames", true);
        var nativeItems = ReadBool(legacy, "NativeItems", true);
        var nativeActions = ReadBool(legacy, "NativeActions", true);
        var nativeMap = ReadBool(legacy, "NativeMap", true);
        var nativeMenus = ReadBool(legacy, "NativeMenus", false);

        configuration.TalkSettings = new()
        {
            Mode = nativeUiEnabled && nativeTalk
                ? DisplayMode.NativePage
                : !showInTalk
                    ? DisplayMode.Off
                    : nativeTextMode
                        ? DisplayMode.InGameText
                        : DisplayMode.Overlay,
            ShowEnglish = true,
        };

        configuration.SubtitleSettings = new()
        {
            Mode = !showInTalkSubtitle
                ? DisplayMode.Off
                : subtitleNativeTextMode
                    ? DisplayMode.InGameText
                    : DisplayMode.Overlay,
        };

        configuration.SelectionSettings = new()
        {
            Mode = nativeUiEnabled && nativeSelection
                ? DisplayMode.NativePage
                : showInSelectionDialogs
                    ? DisplayMode.InGameText
                    : DisplayMode.Off,
        };

        configuration.BattleTalkSettings = new()
        {
            Mode = nativeUiEnabled && nativeBattleTalk
                ? DisplayMode.NativePage
                : showInBattleTalk
                    ? DisplayMode.InGameText
                    : DisplayMode.Off,
        };

        configuration.ChatBubblesSettings = new()
        {
            Mode = nativeUiEnabled && nativeChatBubbles
                ? DisplayMode.NativePage
                : showInChatBubbles
                    ? DisplayMode.InGameText
                    : DisplayMode.Off,
        };

        configuration.NameplateSettings = new()
        {
            Mode = nativeUiEnabled && nativeNames
                ? DisplayMode.NativePage
                : showTargetName
                    ? DisplayMode.InGameText
                    : DisplayMode.Off,
            ShowEnglish = ReadBool(legacy, "TargetNameShowEnglish", true),
        };

        configuration.ItemNameSettings = new()
        {
            Mode = nativeUiEnabled && nativeItems
                ? DisplayMode.NativePage
                : itemNameNativeMode
                    ? DisplayMode.InGameText
                    : showItemName
                        ? DisplayMode.Overlay
                        : DisplayMode.Off,
            ShowEnglish = ReadBool(legacy, "ShowOriginal", true),
        };

        configuration.ActionSettings = new()
        {
            Mode = nativeUiEnabled && nativeActions ? DisplayMode.NativePage : DisplayMode.Off,
            ShowEnglish = ReadBool(legacy, "NativeBilingualActions", true),
        };

        configuration.ActionDescriptionSettings = new() { Mode = configuration.ActionSettings.Mode };

        configuration.MapSettings = new()
        {
            Mode = nativeUiEnabled && nativeMap ? DisplayMode.NativePage : DisplayMode.Off,
            ShowEnglish = ReadBool(legacy, "NativeBilingualMap", true),
        };

        configuration.MenuSettings = new()
        {
            Mode = nativeUiEnabled && nativeMenus ? DisplayMode.NativePage : DisplayMode.Off,
        };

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

        configuration.LegacyProperties = null;
        configuration.Version = 5;
    }

    public static void MigrateToV6(Configuration configuration)
    {
        // TalkSettings.ShowEnglish was unused in v5 and defaulted to false. Restore the
        // pre-0.6.0 default of showing the English speaker name alongside Chinese once,
        // unless the user chose Full Chinese with bilingual names off.
        configuration.TalkSettings.ShowEnglish =
            ComponentPresets.DetectActivePreset(configuration) != ComponentPreset.FullChinese
            || configuration.NameplateSettings.ShowEnglish;
        configuration.Version = 6;
    }

    private static bool ReadBool(Dictionary<string, JToken>? legacy, string name, bool defaultValue)
    {
        if (legacy is not null
            && legacy.TryGetValue(name, out var token)
            && token.Type == JTokenType.Boolean)
        {
            return token.Value<bool>();
        }

        return defaultValue;
    }
}
