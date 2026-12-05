using Dalamud.Game.Gui;
using Sinophone.Display;

namespace Sinophone.Handlers;

/// <summary>
/// Translates hovered actions, traits, main commands, status tooltips, and the ActionMenu in
/// compatible native (<c>InGameText</c>) mode while restoring original English after every draw.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class ActionStatusHandler : IDisposable
{
    private const string ActionDetailAddon = "ActionDetail";
    private const string TooltipAddon = "Tooltip";
    private const string ActionMenuAddon = "ActionMenu";

    private static readonly string[] AddonNames =
    [
        ActionDetailAddon,
        TooltipAddon,
        ActionMenuAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IDataManager _dataManager;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly EventHandler<HoveredAction> _onHoveredActionChanged;
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private HoveredAction? _lastHovered;
    private bool _disposed;

    public ActionStatusHandler(
        IGameGui gameGui,
        IDataManager dataManager,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<NativeSurfaceLookup?> getLookup,
        IPluginLog log)
    {
        _gameGui = gameGui;
        _dataManager = dataManager;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getLookup = getLookup;
        _log = new PluginLog(log, configuration, LogCategory.Plugin);
        _onHoveredActionChanged = OnHoveredActionChanged;
        _onAddonEvent = OnAddonEvent;

        _gameGui.HoveredActionChanged += _onHoveredActionChanged;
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

        _swapper.ClearAddon(ActionDetailAddon);
        _swapper.ClearAddon(TooltipAddon);
        _swapper.ClearAddon(ActionMenuAddon);
        TranslateAddon(ActionDetailAddon);
        TranslateAddon(TooltipAddon);
        TranslateAddon(ActionMenuAddon);
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        _swapper.RestoreAll();
    }

    private bool IsEnabled()
        => _configuration.Enabled
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.Actions) == DisplayMode.InGameText;

    private void OnHoveredActionChanged(object? sender, HoveredAction hovered)
    {
        if (_disposed)
            return;

        _lastHovered = hovered;

        HookGuard.Run(_log, "Action detail", () =>
        {
            if (!IsEnabled())
            {
                _swapper.ClearAddon(ActionDetailAddon);
                return;
            }

            _swapper.ClearAddon(ActionDetailAddon);
            TranslateActionDetail();
        });
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Action/Status native", () => HandleAddonEvent(eventType, args));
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
        if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
        {
            TranslateActionDetail();
            return;
        }

        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        if (addon is null || !addon->IsVisible)
            return;

        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Actions).ShowEnglish;
        var nodes = _swapper.CollectTextNodes(addon);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            var text = node->NodeText.ToString();
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (string.Equals(addonName, TooltipAddon, StringComparison.Ordinal))
            {
                if (lookup.TryResolveStatusTooltip(text, showEnglish, out var translated))
                {
                    var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0;
                    _swapper.SwapText(addonName, node, translated, singleLineGrowWidth: !isMultiLine, maxWrapExtraHeight: 48);
                }
            }
            else if (lookup.TryResolveActionName(text, showEnglish, out var actionText))
            {
                _swapper.SwapText(addonName, node, actionText, singleLineGrowWidth: true);
            }
        }
    }

    private void TranslateActionDetail()
    {
        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        if (addon is null || !addon->IsVisible)
            return;

        var hovered = _lastHovered ?? _gameGui.HoveredAction;
        if (hovered is null || hovered.DetailKind == DetailKind.None)
            return;

        var englishName = ReadEnglishHoveredName(hovered);
        var showEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Actions).ShowEnglish;
        if (!lookup.TryResolveHoveredAction(
                hovered.DetailKind,
                hovered.ActionId,
                hovered.BaseActionId,
                englishName,
                showEnglish,
                out var resolved))
        {
            return;
        }

        var nodes = _swapper.CollectTextNodes(addon);
        AtkTextNode* descriptionCandidate = null;
        var longestDescriptionLength = 0;

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            var text = node->NodeText.ToString();
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var trimmed = text.Trim();
            if (!string.IsNullOrWhiteSpace(englishName)
                && string.Equals(trimmed, englishName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                _swapper.SwapText(ActionDetailAddon, node, resolved.FormattedName, singleLineGrowWidth: true);
                continue;
            }

            if (resolved.EncodedDescriptionUtf8 is not null
                && trimmed.Length > longestDescriptionLength
                && trimmed.Length >= 20
                && !trimmed.StartsWith("Cast", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("Recast", StringComparison.OrdinalIgnoreCase))
            {
                longestDescriptionLength = trimmed.Length;
                descriptionCandidate = node;
            }
        }

        if (descriptionCandidate is not null && resolved.EncodedDescriptionUtf8 is { } descBytes)
        {
            var key = $"{hovered.DetailKind}:{hovered.ActionId}:{hovered.BaseActionId}";
            _swapper.SwapUtf8(
                ActionDetailAddon,
                descriptionCandidate,
                key,
                descBytes,
                singleLineGrowWidth: false,
                maxWrapExtraHeight: 64);
        }
    }

    private string? ReadEnglishHoveredName(HoveredAction hovered)
    {
        return hovered.DetailKind switch
        {
            DetailKind.Trait => LookupRowName(
                _dataManager.GetExcelSheet<Trait>(),
                hovered.ActionId,
                hovered.BaseActionId,
                static r => r.Name.ExtractText()),
            DetailKind.MainCommand => LookupRowName(
                _dataManager.GetExcelSheet<MainCommand>(),
                hovered.ActionId,
                hovered.BaseActionId,
                static r => r.Name.ExtractText()),
            _ => LookupRowName(
                _dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(),
                hovered.ActionId,
                hovered.BaseActionId,
                static r => r.Name.ExtractText()),
        };
    }

    private static string? LookupRowName<T>(
        ExcelSheet<T>? sheet,
        uint primaryId,
        uint secondaryId,
        Func<T, string> selector)
        where T : struct, IExcelRow<T>
    {
        if (sheet is null)
            return null;

        if (primaryId != 0 && sheet.GetRowOrDefault(primaryId) is { } first)
        {
            var value = selector(first);
            if (!string.IsNullOrWhiteSpace(value))
                return value;
        }

        if (secondaryId != 0 && secondaryId != primaryId && sheet.GetRowOrDefault(secondaryId) is { } second)
        {
            var value = selector(second);
            if (!string.IsNullOrWhiteSpace(value))
                return value;
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _gameGui.HoveredActionChanged -= _onHoveredActionChanged;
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
