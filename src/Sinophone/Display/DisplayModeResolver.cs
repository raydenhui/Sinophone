namespace Sinophone.Display;

/// <summary>
/// Decides which backend owns a surface. The resolver is pure so the matrix can be tested
/// without the game.
/// </summary>
public static class DisplayModeResolver
{
    public static DisplayDecision Resolve(
        Configuration configuration,
        TranslationSurface surface,
        bool pageServed,
        bool fontAvailable,
        bool automationPluginInstalled,
        bool supersededByPage = false)
    {
        var descriptor = SurfaceRegistry.For(surface);
        var preference = configuration.SurfaceSettingsFor(surface);
        var pageAllowed = PageAllowed(configuration, descriptor, automationPluginInstalled);

        if (supersededByPage)
            return new DisplayDecision(DisplayMode.Off, "superseded by native page");

        if (configuration.PageAllSheets && descriptor.SupportsPage && pageServed)
            return new DisplayDecision(DisplayMode.NativePage, "replace every sheet");

        if (preference.Mode == DisplayMode.Off)
            return new DisplayDecision(DisplayMode.Off, "off");

        if (preference.Mode == DisplayMode.NativePage)
        {
            return descriptor.SupportsPage && pageServed
                ? new DisplayDecision(DisplayMode.NativePage, "explicit page")
                : Fallback(descriptor, descriptor.SupportsPage && pageServed, fontAvailable, "page unavailable");
        }

        if (preference.Mode == DisplayMode.InGameText)
        {
            return descriptor.SupportsInGameText && fontAvailable
                ? new DisplayDecision(DisplayMode.InGameText, "explicit text")
                : Fallback(descriptor, pageAllowed && pageServed, fontAvailable, "font unavailable");
        }

        if (preference.Mode == DisplayMode.Overlay)
        {
            return descriptor.SupportsOverlay
                ? new DisplayDecision(DisplayMode.Overlay, "explicit overlay")
                : Fallback(descriptor, pageAllowed && pageServed, fontAvailable, "overlay unsupported");
        }

        if (pageAllowed && pageServed)
            return new DisplayDecision(DisplayMode.NativePage, "auto page");

        if (descriptor.SupportsInGameText && fontAvailable)
            return new DisplayDecision(DisplayMode.InGameText, "auto text");

        if (descriptor.SupportsOverlay)
            return new DisplayDecision(DisplayMode.Overlay, "auto overlay");

        return new DisplayDecision(DisplayMode.Off, "no available backend");
    }

    private static DisplayDecision Fallback(
        SurfaceDescriptor descriptor,
        bool pageAllowed,
        bool fontAvailable,
        string reason)
    {
        // Keep NativePage when pageAllowed (including live startup HashTable sheets that remain
        // in FFXIV memory until restart, #403) instead of falling back mid-session.
        if (pageAllowed && descriptor.SupportsPage)
            return new DisplayDecision(DisplayMode.NativePage, reason + "; page fallback");

        if (descriptor.SupportsInGameText && fontAvailable)
            return new DisplayDecision(DisplayMode.InGameText, reason + "; text fallback");

        if (descriptor.SupportsOverlay)
            return new DisplayDecision(DisplayMode.Overlay, reason + "; overlay fallback");

        return new DisplayDecision(DisplayMode.Off, reason + "; off");
    }

    private static bool PageAllowed(
        Configuration configuration,
        SurfaceDescriptor descriptor,
        bool automationPluginInstalled)
    {
        if (!descriptor.SupportsPage)
            return false;

        if (configuration.PageAllSheets)
            return true;

        var storyAllowed = configuration.StoryPages switch
        {
            StoryPagePolicy.All => true,
            StoryPagePolicy.None => false,
            _ => !automationPluginInstalled,
        };

        // Story is the main coverage goal for the first release. A story surface follows
        // StoryPages and does not need the sensitive-sheet override. The compatibility profile
        // later turns story pages off with StoryPages=None.
        if (descriptor.IsStoryPage)
            return storyAllowed;

        return !descriptor.IsCompatibilitySensitive || configuration.PageSensitiveSheets;
    }
}
