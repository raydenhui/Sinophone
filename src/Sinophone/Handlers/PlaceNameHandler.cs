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

    private ulong _areaHeaderSignature;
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
            _addonLifecycle.RegisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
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

        _areaHeaderSignature = 0;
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

        _areaHeaderSignature = 0;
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

        if (eventType == AddonEvent.PreDraw)
        {
            if (!IsEnabled())
            {
                _swapper.ClearAddon(addonName);
                return;
            }

            if (string.Equals(addonName, AreaMapAddon, StringComparison.Ordinal))
            {
                var areaMap = (AddonAreaMap*)args.Addon.Address;
                if (areaMap is not null)
                {
                    var sig = ComputeAreaHeaderSignature(areaMap);
                    if (sig != _areaHeaderSignature)
                    {
                        _areaHeaderSignature = sig;
                        _swapper.MarkDirty(AreaMapAddon);
                    }
                }
            }

            var changedByGame = _swapper.SyncForDraw(addonName);
            if (changedByGame
                || _swapper.IsDirty(addonName)
                || _swapper.ShouldRetryEmptyScan(addonName, 250))
            {
                _swapper.ClearAddon(addonName);
                TranslateAddon(addonName);
            }

            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose)
        {
            _swapper.ClearAddon(addonName);
            if (string.Equals(addonName, AreaMapAddon, StringComparison.Ordinal))
                _areaHeaderSignature = 0;
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            _swapper.DropAddon(addonName);
            if (string.Equals(addonName, AreaMapAddon, StringComparison.Ordinal))
                _areaHeaderSignature = 0;
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private void TranslateAddon(string addonName)
    {
        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        if (addon is null || !addon->IsVisible)
            return;

        var isAreaMap = string.Equals(addonName, AreaMapAddon, StringComparison.Ordinal);
        var isLocationBanner = string.Equals(addonName, "_LocationTitle", StringComparison.Ordinal)
                               || string.Equals(addonName, "_LocationTitleShort", StringComparison.Ordinal);

        var nodes = _swapper.CollectTextNodes(addon);
        nint areaHeaderNode = 0;
        nint subAreaHeaderNode = 0;
        nint titleHeaderNode = 0;
        if (isAreaMap)
        {
            var areaMap = (AddonAreaMap*)addon;
            areaHeaderNode = (nint)areaMap->AreaTextNode;
            subAreaHeaderNode = (nint)areaMap->SubAreaTextNode;
            titleHeaderNode = (nint)areaMap->TitleTextNode;
            _swapper.AddNode(areaMap->AreaTextNode);
            _swapper.AddNode(areaMap->SubAreaTextNode);
            _swapper.AddNode(areaMap->TitleTextNode);
        }

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Map).ShowEnglish;
        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

            var fitMode = isLocationBanner
                || (isAreaMap && (address == areaHeaderNode || address == subAreaHeaderNode || address == titleHeaderNode))
                ? NodeFitMode.GrowSingleLine
                : NodeFitMode.FitColumnEllipsis;

            Func<string, bool, string>? fitPlainText = null;
            if (fitMode == NodeFitMode.FitColumnEllipsis)
            {
                var maxWidth = _swapper.GetColumnMaxWidth(node);
                if (maxWidth > 0)
                {
                    fitPlainText = (text, hasDecorIcon) =>
                    {
                        var budget = hasDecorIcon ? Math.Max(32, maxWidth - 22) : maxWidth;
                        return TextFitter.TruncateToFit(
                            text,
                            budget,
                            candidate => AtkTextMeasure.Measure(node, candidate).Width);
                    };
                }
            }

            if (!lookup.TryResolvePlaceNameSeString(
                    rawSpan,
                    showEnglish,
                    fitPlainText,
                    out var displayKey,
                    out var translatedBytes))
            {
                continue;
            }

            _swapper.SwapUtf8(addonName, node, displayKey, translatedBytes, fitMode);
            swappedAny = true;
        }

        if (isAreaMap)
            _areaHeaderSignature = ComputeAreaHeaderSignature((AddonAreaMap*)addon);

        _swapper.MarkScanned(addonName, clearDirty: swappedAny);
    }

    private static ulong ComputeAreaHeaderSignature(AddonAreaMap* areaMap)
    {
        var hash = 14695981039346656037UL;
        hash = HashNodeText(hash, areaMap->AreaTextNode);
        hash = HashNodeText(hash, areaMap->SubAreaTextNode);
        return HashNodeText(hash, areaMap->TitleTextNode);
    }

    private static ulong HashNodeText(ulong hash, AtkTextNode* node)
    {
        hash ^= 0xFF;
        hash *= 1099511628211UL;
        if (node is null)
            return hash;

        var span = node->NodeText.AsSpan();
        for (var i = 0; i < span.Length; i++)
        {
            hash ^= span[i];
            hash *= 1099511628211UL;
        }

        return hash;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }

        _swapper.RestoreAll();
    }
}
