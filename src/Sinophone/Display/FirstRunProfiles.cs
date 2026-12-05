namespace Sinophone.Display;

/// <summary>The three first-release setup profiles.</summary>
public enum FirstRunProfile
{
    NativeStory,
    NativeText,
    Overlay,
}

/// <summary>Applies a first-run profile to the saved preferences.</summary>
public static class FirstRunProfiles
{
    public static void Apply(Configuration configuration, FirstRunProfile profile)
    {
        configuration.Enabled = true;
        configuration.FirstRunCompleted = true;

        configuration.TalkSettings = new SurfacePreference();
        configuration.SubtitleSettings = new SurfacePreference();
        configuration.SelectionSettings = new SurfacePreference();
        configuration.BattleTalkSettings = new SurfacePreference();
        configuration.ChatBubblesSettings = new SurfacePreference();
        configuration.NameplateSettings = new SurfacePreference { ShowEnglish = true };
        configuration.ItemNameSettings = new SurfacePreference { ShowEnglish = true };
        configuration.ActionSettings = new SurfacePreference { ShowEnglish = true };
        configuration.ActionDescriptionSettings = new SurfacePreference();
        configuration.MapSettings = new SurfacePreference { ShowEnglish = true };
        configuration.MenuSettings = new SurfacePreference();
        configuration.QuestSettings = new SurfacePreference { Mode = DisplayMode.Off };
        configuration.DutySettings = new SurfacePreference { Mode = DisplayMode.Off };
        configuration.ChatLogSettings = new SurfacePreference { Mode = DisplayMode.Off };
        configuration.SocialSettings = new SurfacePreference { Mode = DisplayMode.Off };
        configuration.OtherSettings = new SurfacePreference { Mode = DisplayMode.Off };

        configuration.StoryPages = StoryPagePolicy.None;
        configuration.PageSensitiveSheets = false;
        configuration.NativeUiEnabled = false;
        configuration.NativeTextSharesTranslation = false;
        configuration.SelectionSharesTranslation = false;

        switch (profile)
        {
            case FirstRunProfile.NativeStory:
                ApplyNativeStory(configuration);
                break;
            case FirstRunProfile.NativeText:
                ApplyNativeText(configuration);
                break;
            default:
                ApplyOverlay(configuration);
                break;
        }
    }

    private static void ApplyNativeStory(Configuration configuration)
    {
        configuration.NativeUiEnabled = true;
        configuration.StoryPages = StoryPagePolicy.All;
        configuration.TalkSettings.Mode = DisplayMode.NativePage;
        configuration.SubtitleSettings.Mode = DisplayMode.InGameText;
        configuration.SelectionSettings.Mode = DisplayMode.InGameText;
        configuration.BattleTalkSettings.Mode = DisplayMode.NativePage;
        configuration.ChatBubblesSettings.Mode = DisplayMode.NativePage;
        configuration.NameplateSettings.Mode = DisplayMode.InGameText;
        configuration.ItemNameSettings.Mode = DisplayMode.InGameText;
        configuration.ActionSettings.Mode = DisplayMode.Off;
        configuration.ActionDescriptionSettings.Mode = DisplayMode.Off;
        configuration.MapSettings.Mode = DisplayMode.Off;
        configuration.MenuSettings.Mode = DisplayMode.Off;
    }

    private static void ApplyNativeText(Configuration configuration)
    {
        configuration.TalkSettings.Mode = DisplayMode.InGameText;
        configuration.SubtitleSettings.Mode = DisplayMode.InGameText;
        configuration.SelectionSettings.Mode = DisplayMode.InGameText;
        configuration.BattleTalkSettings.Mode = DisplayMode.InGameText;
        configuration.ChatBubblesSettings.Mode = DisplayMode.InGameText;
        configuration.NameplateSettings.Mode = DisplayMode.InGameText;
        configuration.ItemNameSettings.Mode = DisplayMode.InGameText;
        configuration.ActionSettings.Mode = DisplayMode.Off;
        configuration.ActionDescriptionSettings.Mode = DisplayMode.Off;
        configuration.MapSettings.Mode = DisplayMode.Off;
        configuration.MenuSettings.Mode = DisplayMode.Off;
    }

    private static void ApplyOverlay(Configuration configuration)
    {
        configuration.TalkSettings.Mode = DisplayMode.Overlay;
        configuration.SubtitleSettings.Mode = DisplayMode.Overlay;
        configuration.ItemNameSettings.Mode = DisplayMode.Overlay;
        configuration.SelectionSettings.Mode = DisplayMode.Off;
        configuration.BattleTalkSettings.Mode = DisplayMode.Off;
        configuration.ChatBubblesSettings.Mode = DisplayMode.Off;
        configuration.NameplateSettings.Mode = DisplayMode.Off;
        configuration.ActionSettings.Mode = DisplayMode.Off;
        configuration.ActionDescriptionSettings.Mode = DisplayMode.Off;
        configuration.MapSettings.Mode = DisplayMode.Off;
        configuration.MenuSettings.Mode = DisplayMode.Off;
    }
}
