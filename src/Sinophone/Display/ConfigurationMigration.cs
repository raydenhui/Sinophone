using Newtonsoft.Json.Linq;

namespace Sinophone.Display;

/// <summary>Migrates older saved configurations forward to <see cref="Configuration.CurrentVersion"/>.</summary>
internal static class ConfigurationMigration
{
    private static readonly TranslationSurface[] V5Surfaces =
    [
        TranslationSurface.Talk,
        TranslationSurface.Subtitle,
        TranslationSurface.Selection,
        TranslationSurface.BattleTalk,
        TranslationSurface.ChatBubbles,
        TranslationSurface.Quests,
        TranslationSurface.Nameplates,
        TranslationSurface.Items,
        TranslationSurface.Actions,
        TranslationSurface.ActionDescriptions,
        TranslationSurface.Map,
        TranslationSurface.Menus,
        TranslationSurface.Duties,
        TranslationSurface.ChatLog,
        TranslationSurface.Social,
        TranslationSurface.Others,
    ];

    /// <summary>Runs any pending version migrations in order. Returns true when the configuration changed.</summary>
    public static bool Migrate(Configuration configuration)
    {
        var migrated = false;

        if (configuration.Version < 5)
        {
            MigrateToV5(configuration);
            migrated = true;
        }

        if (configuration.Version < 6)
        {
            MigrateToV6(configuration);
            migrated = true;
        }

        if (configuration.Version < 7)
        {
            MigrateToV7(configuration);
            migrated = true;
        }

        if (configuration.Version < 8)
        {
            MigrateToV8(configuration);
            migrated = true;
        }

        if (configuration.Version < 9)
        {
            MigrateToV9(configuration);
            migrated = true;
        }

        return migrated;
    }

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
        // unless the user chose Full Chinese with bilingual names off. Check only the v5
        // surfaces so a v5 JSON file missing v7 properties still matches Full Chinese.
        configuration.TalkSettings.ShowEnglish =
            !IsFullChineseBeforeV7(configuration)
            || configuration.NameplateSettings.ShowEnglish;
        configuration.Version = 6;
    }

    public static void MigrateToV7(Configuration configuration)
    {
        configuration.NormalizeSurfaceSettings();

        // Split existing v6 components cleanly without turning on bilingual suffixes unexpectedly
        // or enabling page-only detail surfaces for users who only used InGameText or Overlay.
        configuration.QuestDetailSettings.Mode = configuration.QuestSettings.Mode;
        configuration.QuestSettings.ShowEnglish = false;

        configuration.DutyDescriptionSettings.Mode = configuration.DutySettings.Mode;
        configuration.DutySettings.ShowEnglish = false;

        configuration.ItemDescriptionSettings.Mode = IsNativePageOrAuto(
            configuration.ItemNameSettings.Mode,
            configuration.NativeUiEnabled)
            ? DisplayMode.NativePage
            : DisplayMode.Off;

        configuration.CollectibleNameSettings.Mode = IsNativePageOrAuto(
            configuration.NameplateSettings.Mode,
            configuration.NativeUiEnabled)
            ? DisplayMode.NativePage
            : DisplayMode.Off;

        configuration.StatusNameSettings.Mode = configuration.ActionSettings.Mode;
        configuration.StatusNameSettings.ShowEnglish = configuration.ActionSettings.ShowEnglish;
        configuration.StatusDescriptionSettings.Mode = configuration.ActionDescriptionSettings.Mode;

        configuration.Version = 7;
    }

    public static void MigrateToV8(Configuration configuration)
    {
        configuration.NormalizeSurfaceSettings();

        // Preserve existing v7 settings losslessly across the 11 newly split components without
        // turning on NativeUiEnabled or assigning InGameText to page-only surfaces.
        DisplayMode PageOrOff(DisplayMode mode)
            => IsNativePageOrAuto(mode, configuration.NativeUiEnabled)
                ? DisplayMode.NativePage
                : DisplayMode.Off;

        configuration.OverworldActivitySettings.Mode = PageOrOff(configuration.QuestDetailSettings.Mode);

        configuration.InteractableSettings.Mode = configuration.NameplateSettings.Mode;
        configuration.InteractableSettings.ShowEnglish = configuration.NameplateSettings.ShowEnglish;

        configuration.MinionAndPetSettings.Mode = PageOrOff(configuration.CollectibleNameSettings.Mode);

        configuration.ShopSettings.Mode = PageOrOff(configuration.MenuSettings.Mode);
        configuration.GuideSettings.Mode = PageOrOff(configuration.MenuSettings.Mode);

        configuration.CraftingLogSettings.Mode = PageOrOff(configuration.ItemDescriptionSettings.Mode);

        configuration.VoyageSettings.Mode = PageOrOff(configuration.MapSettings.Mode);

        configuration.AchievementSettings.Mode = PageOrOff(configuration.DutyDescriptionSettings.Mode);

        var socialPageMode = PageOrOff(configuration.SocialSettings.Mode);
        configuration.HousingSettings.Mode = socialPageMode;
        configuration.PortraitSettings.Mode = socialPageMode;
        configuration.GoldSaucerSettings.Mode = socialPageMode;

        configuration.Version = 8;
    }

    public static void MigrateToV9(Configuration configuration)
    {
        configuration.NormalizeSurfaceSettings();

        DisplayMode PageOrOff(DisplayMode mode)
            => IsNativePageOrAuto(mode, configuration.NativeUiEnabled)
                ? DisplayMode.NativePage
                : DisplayMode.Off;

        // Move monolithic NativePage ownership from Items/Menus/ChatLog to their new page-only
        // siblings while keeping InGameText / Overlay / Off preferences intact.
        configuration.OtherItemNameSettings.ShowEnglish = configuration.ItemNameSettings.ShowEnglish;
        if (IsNativePageOrAuto(configuration.ItemNameSettings.Mode, configuration.NativeUiEnabled))
        {
            configuration.OtherItemNameSettings.Mode = DisplayMode.NativePage;
            configuration.ItemNameSettings.Mode = DisplayMode.Off;
        }
        else
        {
            configuration.OtherItemNameSettings.Mode = DisplayMode.Off;
        }

        if (IsNativePageOrAuto(configuration.MenuSettings.Mode, configuration.NativeUiEnabled))
        {
            configuration.OtherMenuSettings.Mode = DisplayMode.NativePage;
            configuration.MenuSettings.Mode = DisplayMode.Off;
        }
        else
        {
            configuration.OtherMenuSettings.Mode = DisplayMode.Off;
        }

        if (IsNativePageOrAuto(configuration.ChatLogSettings.Mode, configuration.NativeUiEnabled))
        {
            configuration.CombatAndLinkedChatLogSettings.Mode = DisplayMode.NativePage;
            configuration.ChatLogSettings.Mode = DisplayMode.Off;
        }
        else
        {
            configuration.CombatAndLinkedChatLogSettings.Mode = DisplayMode.Off;
        }

        // Initialize newly split Tier-3 page-only components from their v8 parent's page state
        // without enabling NativePage for users who only used InGameText or Overlay.
        configuration.CodexAndNotesSettings.Mode =
            PageOrOff(configuration.QuestDetailSettings.Mode) == DisplayMode.NativePage
            || PageOrOff(configuration.QuestSettings.Mode) == DisplayMode.NativePage
                ? DisplayMode.NativePage
                : DisplayMode.Off;

        configuration.ItemCategorySettings.Mode =
            PageOrOff(configuration.ItemDescriptionSettings.Mode) == DisplayMode.NativePage
            || configuration.OtherItemNameSettings.Mode == DisplayMode.NativePage
                ? DisplayMode.NativePage
                : DisplayMode.Off;

        configuration.ActionExtraSystemSettings.Mode =
            PageOrOff(configuration.ActionSettings.Mode) == DisplayMode.NativePage
            || PageOrOff(configuration.ActionDescriptionSettings.Mode) == DisplayMode.NativePage
                ? DisplayMode.NativePage
                : DisplayMode.Off;

        configuration.MapExtraSettings.Mode = PageOrOff(configuration.MapSettings.Mode);
        configuration.DutyExtraDetailSettings.Mode = PageOrOff(configuration.DutyDescriptionSettings.Mode);

        configuration.Version = 9;
    }

    private static bool IsFullChineseBeforeV7(Configuration configuration)
    {
        if (!configuration.Enabled || configuration.PageAllSheets || !configuration.NativeUiEnabled)
            return false;

        foreach (var surface in V5Surfaces)
        {
            var mode = ComponentPresets.IsSupersededInUi(configuration, surface)
                ? DisplayMode.NativePage
                : ComponentPresets.EffectiveUiMode(configuration, surface);
            if (mode != DisplayMode.NativePage)
                return false;
        }

        return true;
    }

    private static bool IsNativePageOrAuto(DisplayMode mode, bool nativeUiEnabled)
        => mode == DisplayMode.NativePage
           || (mode == DisplayMode.Auto && nativeUiEnabled);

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
