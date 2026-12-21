namespace Sinophone.Handlers;

/// <summary>
/// Registers and unregisters the standard <see cref="IAddonLifecycle"/> event set shared by
/// compatible-native (<c>InGameText</c>) handlers.
/// </summary>
internal static class AddonLifecycleRegistration
{
    public static void RegisterStandard(
        IAddonLifecycle addonLifecycle,
        IReadOnlyList<string> addonNames,
        IAddonLifecycle.AddonEventDelegate handler,
        Func<string, bool>? requiresPostDraw = null)
    {
        for (var i = 0; i < addonNames.Count; i++)
        {
            var addonName = addonNames[i];
            addonLifecycle.RegisterListener(AddonEvent.PostSetup, addonName, handler);
            addonLifecycle.RegisterListener(AddonEvent.PostShow, addonName, handler);
            addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addonName, handler);
            addonLifecycle.RegisterListener(AddonEvent.PreDraw, addonName, handler);
            if (requiresPostDraw is not null && requiresPostDraw(addonName))
                addonLifecycle.RegisterListener(AddonEvent.PostDraw, addonName, handler);
            addonLifecycle.RegisterListener(AddonEvent.PostHide, addonName, handler);
            addonLifecycle.RegisterListener(AddonEvent.PostClose, addonName, handler);
            addonLifecycle.RegisterListener(AddonEvent.PreFinalize, addonName, handler);
        }
    }

    public static void UnregisterStandard(
        IAddonLifecycle addonLifecycle,
        IReadOnlyList<string> addonNames,
        IAddonLifecycle.AddonEventDelegate handler,
        Func<string, bool>? requiresPostDraw = null)
    {
        for (var i = 0; i < addonNames.Count; i++)
        {
            var addonName = addonNames[i];
            addonLifecycle.UnregisterListener(AddonEvent.PostSetup, addonName, handler);
            addonLifecycle.UnregisterListener(AddonEvent.PostShow, addonName, handler);
            addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, addonName, handler);
            addonLifecycle.UnregisterListener(AddonEvent.PreDraw, addonName, handler);
            if (requiresPostDraw is not null && requiresPostDraw(addonName))
                addonLifecycle.UnregisterListener(AddonEvent.PostDraw, addonName, handler);
            addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, handler);
            addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, handler);
            addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, handler);
        }
    }
}
