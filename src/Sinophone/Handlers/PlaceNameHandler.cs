using FFXIVClientStructs.FFXIV.Client.UI;
using Sinophone.Display;

namespace Sinophone.Handlers;

/// <summary>
/// Translates zone, area, sub-area, and aetheryte names across the map, location banners,
/// server info bar, and Teleport list in compatible native (<c>InGameText</c>) mode while
/// restoring original English after every draw.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class PlaceNameHandler : IDisposable
{
    private const string AreaMapAddon = "AreaMap";

    private static readonly string[] AddonNames =
    [
        AreaMapAddon,
        "_NaviMap",
        "_LocationTitle",
        "_LocationTitleShort",
        "_DTR",
        "Teleport",
    ];

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private bool _disposed;

    public PlaceNameHandler(
        IGameGui gameGui,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<NativeSurfaceLookup?> getLookup,
        IPluginLog log)
    {
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getLookup = getLookup;
        _log = new PluginLog(log, configuration, LogCategory.Plugin);
        _onAddonEvent = OnAddonEvent;

        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostDraw, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        if (!IsEnabled())
        {
            RestoreAll();
            return;
        }

        foreach (var addonName in AddonNames)
        {
            _swapper.ClearAddon(addonName);
            TranslateAddon(addonName);
        }
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        _swapper.RestoreAll();
    }

    private bool IsEnabled()
        => _configuration.Enabled
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.Map) == DisplayMode.InGameText;

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Place names native", () => HandleAddonEvent(eventType, args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;

        if (eventType == AddonEvent.PostDraw)
        {
            _swapper.RestoreAfterDraw(addonName);
            return;
        }

        if (eventType == AddonEvent.PreDraw)
        {
            if (!IsEnabled())
            {
                _swapper.ClearAddon(addonName);
                return;
            }

            if (_swapper.ApplyForDraw(addonName))
            {
                _swapper.ClearAddon(addonName);
                TranslateAddon(addonName);
                _swapper.ApplyForDraw(addonName);
            }

            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose or AddonEvent.PreFinalize)
        {
            _swapper.ClearAddon(addonName);
            if (eventType == AddonEvent.PreFinalize)
                _swapper.DropAddon(addonName);
            return;
        }

        _swapper.ClearAddon(addonName);
        if (IsEnabled())
            TranslateAddon(addonName);
    }

    private void TranslateAddon(string addonName)
    {
        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        if (addon is null || !addon->IsVisible)
            return;

        var nodes = _swapper.CollectTextNodes(addon);
        if (string.Equals(addonName, AreaMapAddon, StringComparison.Ordinal))
        {
            var areaMap = (AddonAreaMap*)addon;
            _swapper.AddNode(areaMap->AreaTextNode);
            _swapper.AddNode(areaMap->SubAreaTextNode);
            _swapper.AddNode(areaMap->TitleTextNode);
        }

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Map).ShowEnglish;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            var text = node->NodeText.ToString();
            if (lookup.TryResolvePlaceName(text, showEnglish, out var chinese))
                _swapper.SwapText(addonName, node, chinese, singleLineGrowWidth: true);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }

        _swapper.RestoreAll();
    }
}
