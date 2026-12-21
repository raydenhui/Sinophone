using Sinophone.Display;

namespace Sinophone.Tests;

public class DisplayModeResolverTests
{
    private static Configuration Coverage => new()
    {
        StoryPages = StoryPagePolicy.All,
        TalkSettings = new SurfacePreference { Mode = DisplayMode.Auto },
        ChatBubblesSettings = new SurfacePreference { Mode = DisplayMode.Auto },
    };

    private static Configuration Compatibility => new()
    {
        StoryPages = StoryPagePolicy.None,
        TalkSettings = new SurfacePreference { Mode = DisplayMode.Auto },
    };

    [Fact]
    public void CoverageFirstUsesStoryPages()
    {
        var decision = Resolve(Coverage, TranslationSurface.Talk, pageServed: true);

        Assert.Equal(DisplayMode.NativePage, decision.Mode);
    }

    [Fact]
    public void CompatibilityUsesStoryText()
    {
        var decision = Resolve(Compatibility, TranslationSurface.Talk, pageServed: true);

        Assert.Equal(DisplayMode.InGameText, decision.Mode);
    }

    [Fact]
    public void AutoStoryPolicyFollowsAutomationDetection()
    {
        var configuration = new Configuration { StoryPages = StoryPagePolicy.Auto };
        configuration.TalkSettings.Mode = DisplayMode.Auto;

        Assert.Equal(
            DisplayMode.NativePage,
            Resolve(configuration, TranslationSurface.Talk, pageServed: true, automation: false).Mode);
        Assert.Equal(
            DisplayMode.InGameText,
            Resolve(configuration, TranslationSurface.Talk, pageServed: true, automation: true).Mode);
    }

    [Fact]
    public void SensitiveSurfaceNeedsTheAdvancedPageSwitch()
    {
        var compatibility = new Configuration { StoryPages = StoryPagePolicy.None };
        compatibility.SelectionSettings.Mode = DisplayMode.Auto;

        Assert.Equal(DisplayMode.InGameText, Resolve(compatibility, TranslationSurface.Selection, pageServed: true).Mode);
        Assert.Equal(DisplayMode.NativePage, Resolve(compatibility, TranslationSurface.Selection, pageServed: true, sensitivePages: true).Mode);

        compatibility.SelectionSettings.Mode = DisplayMode.NativePage;
        Assert.Equal(DisplayMode.NativePage, Resolve(compatibility, TranslationSurface.Selection, pageServed: true, sensitivePages: false).Mode);
    }

    [Fact]
    public void PageOnlySurfaceWithoutTextOrOverlayFallsOff()
    {
        var decision = Resolve(new Configuration(), TranslationSurface.OtherMenus, pageServed: false);

        Assert.Equal(DisplayMode.Off, decision.Mode);
    }

    [Fact]
    public void SupersededByPageReturnsOffEvenWhenInGameTextOrOverlayIsSelected()
    {
        var config = new Configuration
        {
            MenuSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.Overlay },
        };

        var menuDecision = DisplayModeResolver.Resolve(
            config,
            TranslationSurface.Menus,
            pageServed: false,
            fontAvailable: true,
            automationPluginInstalled: false,
            supersededByPage: true);
        Assert.Equal(DisplayMode.Off, menuDecision.Mode);
        Assert.Contains("superseded", menuDecision.Reason);

        var itemDecision = DisplayModeResolver.Resolve(
            config,
            TranslationSurface.Items,
            pageServed: false,
            fontAvailable: true,
            automationPluginInstalled: false,
            supersededByPage: true);
        Assert.Equal(DisplayMode.Off, itemDecision.Mode);
        Assert.Contains("superseded", itemDecision.Reason);
    }

    [Fact]
    public void SelectionHasNoOverlayYet()
    {
        var configuration = new Configuration
        {
            SelectionSettings = new SurfacePreference { Mode = DisplayMode.Overlay },
        };

        Assert.Equal(DisplayMode.InGameText, Resolve(configuration, TranslationSurface.Selection).Mode);
    }

    [Fact]
    public void MissingPageFallsToText()
    {
        var decision = Resolve(Coverage, TranslationSurface.Talk, pageServed: false);

        Assert.Equal(DisplayMode.InGameText, decision.Mode);
    }

    [Fact]
    public void MissingFontDoesNotUseNativeText()
    {
        var decision = Resolve(Compatibility, TranslationSurface.Talk, pageServed: true, font: false);

        Assert.Equal(DisplayMode.Overlay, decision.Mode);
    }

    [Fact]
    public void StoryPagesCoverBattleTalkWithoutTheSensitiveSwitch()
    {
        var configuration = new Configuration { StoryPages = StoryPagePolicy.All };
        configuration.BattleTalkSettings.Mode = DisplayMode.Auto;

        Assert.Equal(DisplayMode.NativePage, Resolve(configuration, TranslationSurface.BattleTalk, pageServed: true).Mode);
        var compatibility = new Configuration { StoryPages = StoryPagePolicy.None };
        compatibility.BattleTalkSettings.Mode = DisplayMode.Auto;
        Assert.Equal(DisplayMode.InGameText, Resolve(compatibility, TranslationSurface.BattleTalk, pageServed: true).Mode);
    }

    [Fact]
    public void ChatBubblesCanUseStoryPages()
    {
        var decision = Resolve(Coverage, TranslationSurface.ChatBubbles, pageServed: true);

        Assert.Equal(DisplayMode.NativePage, decision.Mode);
    }

    [Fact]
    public void ExplicitOffStaysOff()
    {
        var configuration = new Configuration
        {
            TalkSettings = new SurfacePreference { Mode = DisplayMode.Off },
        };

        Assert.Equal(DisplayMode.Off, Resolve(configuration, TranslationSurface.Talk, pageServed: true).Mode);
    }

    [Fact]
    public void ExplicitPageFallsBackWhenTheHookIsNotServing()
    {
        var configuration = new Configuration
        {
            StoryPages = StoryPagePolicy.All,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        Assert.Equal(DisplayMode.InGameText, Resolve(configuration, TranslationSurface.Talk, pageServed: false).Mode);
    }

    [Fact]
    public void ExplicitTextFallsBackToOverlayWithoutAFont()
    {
        var configuration = new Configuration
        {
            TalkSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
        };

        Assert.Equal(DisplayMode.Overlay, Resolve(configuration, TranslationSurface.Talk, font: false).Mode);
    }

    [Fact]
    public void AutoUsesOverlayWhenPageAndTextAreUnavailable()
    {
        var configuration = new Configuration
        {
            StoryPages = StoryPagePolicy.None,
            ItemNameSettings = new SurfacePreference { Mode = DisplayMode.Auto },
        };

        Assert.Equal(DisplayMode.Overlay, Resolve(configuration, TranslationSurface.Items, font: false).Mode);
    }

    [Fact]
    public void SubtitleCanUseNativePageWhenEnabled()
    {
        var configuration = new Configuration
        {
            StoryPages = StoryPagePolicy.All,
            SubtitleSettings = new SurfacePreference { Mode = DisplayMode.NativePage },
        };

        Assert.Equal(DisplayMode.NativePage, Resolve(configuration, TranslationSurface.Subtitle, pageServed: true).Mode);
        Assert.Equal(DisplayMode.InGameText, Resolve(configuration, TranslationSurface.Subtitle, pageServed: false).Mode);
    }

    [Fact]
    public void ActionAndMapSurfacesSupportCompatibleNativeMode()
    {
        var config = new Configuration
        {
            ActionSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            MapSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
        };

        Assert.Equal(DisplayMode.InGameText, Resolve(config, TranslationSurface.Actions, pageServed: false, font: true).Mode);
        Assert.Equal(DisplayMode.InGameText, Resolve(config, TranslationSurface.Map, pageServed: false, font: true).Mode);
    }

    [Fact]
    public void PageAllSheets_OverridesOffPreferenceOnlyWhenPageIsServed()
    {
        var config = new Configuration
        {
            PageAllSheets = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.Off },
        };

        Assert.Equal(DisplayMode.NativePage, Resolve(config, TranslationSurface.Talk, pageServed: true).Mode);
        Assert.Equal(DisplayMode.Off, Resolve(config, TranslationSurface.Talk, pageServed: false).Mode);
    }

    [Fact]
    public void ExplicitInGameText_FallsBackToNativePage_WhenFontUnavailableAndPageServed()
    {
        var config = new Configuration
        {
            StoryPages = StoryPagePolicy.All,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
        };

        var decision = Resolve(config, TranslationSurface.Talk, pageServed: true, font: false);
        Assert.Equal(DisplayMode.NativePage, decision.Mode);
        Assert.Contains("page fallback", decision.Reason);
    }

    [Fact]
    public void ExplicitOverlay_FallsBackToNativePage_WhenOverlayUnsupportedAndPageAllowed()
    {
        var config = new Configuration
        {
            StoryPages = StoryPagePolicy.All,
            BattleTalkSettings = new SurfacePreference { Mode = DisplayMode.Overlay },
        };

        var decision = Resolve(config, TranslationSurface.BattleTalk, pageServed: true, font: true);
        Assert.Equal(DisplayMode.NativePage, decision.Mode);
        Assert.Contains("page fallback", decision.Reason);
    }

    private static DisplayDecision Resolve(
        Configuration configuration,
        TranslationSurface surface,
        bool pageServed = false,
        bool font = true,
        bool automation = false,
        bool sensitivePages = false)
    {
        configuration.PageSensitiveSheets = sensitivePages;
        return DisplayModeResolver.Resolve(configuration, surface, pageServed, font, automation);
    }
}
