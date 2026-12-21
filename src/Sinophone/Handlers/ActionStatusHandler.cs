using Dalamud.Game.Gui;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Translates hovered actions, traits, main commands, hotbar collectibles, status tooltips,
/// <c>ActionMenu</c>, <c>_CastBar</c>, <c>AOZNotebook</c>, and <c>PvPCharacter</c> /
/// <c>PvpProfile</c> in compatible native (<c>InGameText</c>) mode.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class ActionStatusHandler : IDisposable
{
    private const string ActionDetailAddon = "ActionDetail";
    private const string TooltipAddon = "Tooltip";
    private const string ActionMenuAddon = "ActionMenu";
    internal const string CastBarAddon = "_CastBar";
    internal const string AozNotebookAddon = "AOZNotebook";
    internal const string PvpCharacterAddon = "PvPCharacter";
    internal const string PvpProfileAddon = "PvpProfile";

    private static readonly string[] AddonNames =
    [
        ActionDetailAddon,
        TooltipAddon,
        ActionMenuAddon,
        CastBarAddon,
        AozNotebookAddon,
        PvpCharacterAddon,
        PvpProfileAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IDataManager _dataManager;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly TooltipVerticalReflow _actionDetailReflow = new();
    private readonly List<ActionDetailNodeInfo> _detailNodeInfos = [];
    private readonly List<nint> _detailNodeAddresses = [];
    private readonly EventHandler<HoveredAction> _onHoveredActionChanged;
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private HoveredAction? _lastHovered;
    private (DetailKind Kind, uint ActionId, uint BaseActionId) _lastTranslatedHoverKey;
    private ulong _actionMenuFingerprint;
    private long _lastActionMenuFingerprintTickMs;
    private ulong _castBarSignature;
    private ulong _aozNotebookSignature;
    private ulong _aozNotebookFingerprint;
    private long _lastAozNotebookFingerprintTickMs;
    private ulong _pvpProfileSignature;
    private ulong _pvpProfileFingerprint;
    private long _lastPvpProfileFingerprintTickMs;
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

        HookGuard.Run(_log, "Action/Status refresh", () =>
        {
            if (!IsEnabled())
            {
                RestoreAll();
                return;
            }

            _lastTranslatedHoverKey = default;
            ResetAllTracking();
            var actionDetailAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
            RestoreActionDetailLayout(actionDetailAddon);

            foreach (var addonName in AddonNames)
            {
                var liveAddon = string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal)
                    ? actionDetailAddon
                    : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
                _swapper.ClearAddon(addonName, liveAddon);
            }

            if (IsActionDetailEnabled())
                _swapper.MarkDirty(ActionDetailAddon);
            if (IsStatusEnabled())
                _swapper.MarkDirty(TooltipAddon);
            if (IsActionNameEnabled())
            {
                _swapper.MarkDirty(ActionMenuAddon);
                _swapper.MarkDirty(CastBarAddon);
                _swapper.MarkDirty(PvpCharacterAddon);
                _swapper.MarkDirty(PvpProfileAddon);
            }

            if (IsActionEnabled())
                _swapper.MarkDirty(AozNotebookAddon);
        });
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        _lastTranslatedHoverKey = default;
        ResetAllTracking();
        var actionDetailAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        RestoreActionDetailLayout(actionDetailAddon);
        foreach (var addonName in AddonNames)
        {
            var liveAddon = string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal)
                ? actionDetailAddon
                : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
            _swapper.ClearAddon(addonName, liveAddon);
        }
    }

    private bool IsActionNameEnabled()
        => _configuration.Enabled
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.Actions) == DisplayMode.InGameText;

    private bool IsActionDescriptionEnabled()
        => _configuration.Enabled
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.ActionDescriptions) == DisplayMode.InGameText;

    private bool IsStatusNameEnabled()
        => _configuration.Enabled
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.StatusNames) == DisplayMode.InGameText;

    private bool IsStatusDescriptionEnabled()
        => _configuration.Enabled
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.StatusDescriptions) == DisplayMode.InGameText;

    private bool IsMinionsEnabled()
        => _configuration.Enabled
           && !NativeUiPolicy.Claims(_configuration, NativeComponent.MinionsAndPets)
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.MinionsAndPets) == DisplayMode.InGameText;

    private bool IsCollectibleNamesEnabled()
        => _configuration.Enabled
           && !NativeUiPolicy.Claims(_configuration, NativeComponent.CollectibleNames)
           && NativeUiPolicy.ModeFor(_configuration, TranslationSurface.CollectibleNames) == DisplayMode.InGameText;

    private bool IsActionEnabled()
        => IsActionNameEnabled() || IsActionDescriptionEnabled();

    private bool IsActionDetailEnabled()
        => IsActionEnabled() || IsMinionsEnabled() || IsCollectibleNamesEnabled();

    private bool IsStatusEnabled()
        => IsStatusNameEnabled() || IsStatusDescriptionEnabled();

    private bool IsEnabled()
        => IsActionDetailEnabled() || IsStatusEnabled();

    /// <summary>
    /// Resolves per-<see cref="DetailKind"/> gating for hotbar <c>ActionDetail</c> hovers so
    /// <c>Companion</c> follows <c>MinionsAndPets</c> and <c>Mount</c>/<c>Ornament</c> follow
    /// <c>CollectibleNames</c> independently of <c>Actions</c>.
    /// </summary>
    internal static bool TryGetActionDetailGating(
        DetailKind kind,
        bool actionNameEnabled,
        bool actionDescriptionEnabled,
        bool actionShowEnglish,
        bool minionsEnabled,
        bool collectibleNamesEnabled,
        out bool translateNames,
        out bool translateDescriptions,
        out bool showEnglish)
    {
        switch (kind)
        {
            case DetailKind.Companion:
                translateNames = minionsEnabled;
                translateDescriptions = minionsEnabled;
                showEnglish = false;
                return minionsEnabled;
            case DetailKind.Mount:
            case DetailKind.Ornament:
                translateNames = collectibleNamesEnabled;
                translateDescriptions = collectibleNamesEnabled;
                showEnglish = false;
                return collectibleNamesEnabled;
            default:
                translateNames = actionNameEnabled;
                translateDescriptions = actionDescriptionEnabled;
                showEnglish = actionShowEnglish;
                return actionNameEnabled || actionDescriptionEnabled;
        }
    }

    private void OnHoveredActionChanged(object? sender, HoveredAction hovered)
    {
        if (_disposed)
            return;

        _lastHovered = hovered;

        HookGuard.Run(_log, "Action detail", () =>
        {
            if (!IsActionDetailEnabled())
            {
                var liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
                RestoreActionDetailLayout(liveAddon);
                _swapper.ClearAddon(ActionDetailAddon, liveAddon);
                return;
            }

            _swapper.MarkDirty(ActionDetailAddon);
        });
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        // Value-tuple + static lambda keeps PreDraw allocation-free.
        HookGuard.Run(
            _log,
            "Action/Status native",
            (Self: this, EventType: eventType, Args: args),
            static state => state.Self.HandleAddonEvent(state.EventType, state.Args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;
        var liveAddon = args.GetAddonPointer<AtkUnitBase>();

        if (eventType == AddonEvent.PreDraw)
        {
            if (liveAddon is null)
                liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);

            if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
            {
                if (!IsActionDetailEnabled())
                {
                    RestoreActionDetailLayout(liveAddon);
                    _swapper.ClearAddon(ActionDetailAddon, liveAddon);
                    return;
                }

                var live = _gameGui.HoveredAction;
                var hovered = live.DetailKind != DetailKind.None ? live : _lastHovered;
                var hoverKey = hovered is not null
                    ? (hovered.DetailKind, hovered.ActionId, hovered.BaseActionId)
                    : default;

                var changedByGame = _swapper.SyncForDraw(ActionDetailAddon, liveAddon);
                if (hoverKey != _lastTranslatedHoverKey
                    || changedByGame
                    || _swapper.IsDirty(ActionDetailAddon)
                    || (hoverKey.Item1 != DetailKind.None && _swapper.ShouldRetryEmptyScan(ActionDetailAddon, 100)))
                {
                    RestoreActionDetailLayout(liveAddon);
                    _swapper.ClearAddon(ActionDetailAddon, liveAddon);
                    TranslateActionDetail(hovered, liveAddon);
                }
                else
                {
                    ReapplyActionDetailLayoutIfReset(liveAddon);
                }

                return;
            }

            var isTooltip = string.Equals(addonName, TooltipAddon, StringComparison.Ordinal);
            var isAozNotebook = string.Equals(addonName, AozNotebookAddon, StringComparison.Ordinal);
            var isCastBar = string.Equals(addonName, CastBarAddon, StringComparison.Ordinal);
            var isPvpProfile = IsPvpProfileAddon(addonName);

            var addonEnabled = isTooltip
                ? IsStatusEnabled()
                : isAozNotebook
                    ? IsActionEnabled()
                    : IsActionNameEnabled();
            if (!addonEnabled)
            {
                _swapper.ClearAddon(addonName, liveAddon);
                ResetTrackingForAddon(addonName);
                return;
            }

            if (liveAddon is not null && liveAddon->IsVisible)
            {
                if (isCastBar)
                {
                    var castSig = ComputeCastBarSignature((AddonCastBar*)liveAddon);
                    if (castSig != _castBarSignature)
                    {
                        _castBarSignature = castSig;
                        _swapper.MarkDirty(addonName);
                    }
                }
                else if (isAozNotebook)
                {
                    var aozSig = ComputeAozNotebookSignature((AddonAOZNotebook*)liveAddon);
                    if (aozSig != _aozNotebookSignature)
                    {
                        _aozNotebookSignature = aozSig;
                        _swapper.MarkDirty(addonName);
                    }
                    else if (!_swapper.IsDirty(addonName))
                    {
                        var now = Environment.TickCount64;
                        if (now - _lastAozNotebookFingerprintTickMs >= 150)
                        {
                            _lastAozNotebookFingerprintTickMs = now;
                            var fp = _swapper.ComputeVisibleTextFingerprint(liveAddon, includeListRenderers: true);
                            if (fp != _aozNotebookFingerprint)
                                _swapper.MarkDirty(addonName);
                        }
                    }
                }
                else if (isPvpProfile)
                {
                    var pvpSig = ComputePvpProfileSignature();
                    if (pvpSig != _pvpProfileSignature)
                    {
                        _pvpProfileSignature = pvpSig;
                        _swapper.MarkDirty(addonName);
                    }
                    else if (!_swapper.IsDirty(addonName))
                    {
                        var now = Environment.TickCount64;
                        if (now - _lastPvpProfileFingerprintTickMs >= 150)
                        {
                            _lastPvpProfileFingerprintTickMs = now;
                            var fp = _swapper.ComputeVisibleTextFingerprint(liveAddon, includeListRenderers: true);
                            if (fp != _pvpProfileFingerprint)
                                _swapper.MarkDirty(addonName);
                        }
                    }
                }
                else if (!isTooltip && !_swapper.IsDirty(addonName))
                {
                    var now = Environment.TickCount64;
                    if (now - _lastActionMenuFingerprintTickMs >= 150)
                    {
                        _lastActionMenuFingerprintTickMs = now;
                        var fp = _swapper.ComputeVisibleTextFingerprint(liveAddon, includeListRenderers: true);
                        if (fp != _actionMenuFingerprint)
                            _swapper.MarkDirty(addonName);
                    }
                }
            }

            var otherChanged = _swapper.SyncForDraw(addonName, liveAddon);
            if (otherChanged
                || _swapper.IsDirty(addonName)
                || (!isCastBar && _swapper.ShouldRetryEmptyScan(addonName, 250)))
            {
                _swapper.ClearAddon(addonName, liveAddon);
                TranslateAddon(addonName, liveAddon);
            }

            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose)
        {
            if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
            {
                RestoreActionDetailLayout(liveAddon);
                _lastTranslatedHoverKey = default;
            }
            else
            {
                ResetTrackingForAddon(addonName);
            }

            _swapper.ClearAddon(addonName, liveAddon);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
            {
                DropActionDetailLayout();
                _lastTranslatedHoverKey = default;
            }
            else
            {
                ResetTrackingForAddon(addonName);
            }

            _swapper.DropAddon(addonName);
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private static bool IsPvpProfileAddon(string addonName)
        => string.Equals(addonName, PvpCharacterAddon, StringComparison.Ordinal)
           || string.Equals(addonName, PvpProfileAddon, StringComparison.Ordinal);

    private void ResetAllTracking()
    {
        _actionMenuFingerprint = 0;
        _lastActionMenuFingerprintTickMs = 0;
        _castBarSignature = 0;
        _aozNotebookSignature = 0;
        _aozNotebookFingerprint = 0;
        _lastAozNotebookFingerprintTickMs = 0;
        _pvpProfileSignature = 0;
        _pvpProfileFingerprint = 0;
        _lastPvpProfileFingerprintTickMs = 0;
    }

    private void ResetTrackingForAddon(string addonName)
    {
        if (string.Equals(addonName, ActionMenuAddon, StringComparison.Ordinal))
        {
            _actionMenuFingerprint = 0;
            _lastActionMenuFingerprintTickMs = 0;
        }
        else if (string.Equals(addonName, CastBarAddon, StringComparison.Ordinal))
        {
            _castBarSignature = 0;
        }
        else if (string.Equals(addonName, AozNotebookAddon, StringComparison.Ordinal))
        {
            _aozNotebookSignature = 0;
            _aozNotebookFingerprint = 0;
            _lastAozNotebookFingerprintTickMs = 0;
        }
        else if (IsPvpProfileAddon(addonName))
        {
            _pvpProfileSignature = 0;
            _pvpProfileFingerprint = 0;
            _lastPvpProfileFingerprintTickMs = 0;
        }
    }

    private void TranslateAddon(string addonName, AtkUnitBase* liveAddon = null)
    {
        if (string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal))
        {
            var live = _gameGui.HoveredAction;
            TranslateActionDetail(live.DetailKind != DetailKind.None ? live : _lastHovered, liveAddon);
            return;
        }

        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        if (addon is null || !addon->IsVisible)
            return;

        var isTooltip = string.Equals(addonName, TooltipAddon, StringComparison.Ordinal);
        var isCastBar = string.Equals(addonName, CastBarAddon, StringComparison.Ordinal);
        var isAozNotebook = string.Equals(addonName, AozNotebookAddon, StringComparison.Ordinal);
        var isPvpProfile = IsPvpProfileAddon(addonName);

        var translateNames = isTooltip ? IsStatusNameEnabled() : IsActionNameEnabled();
        var translateDescriptions = isTooltip
            ? IsStatusDescriptionEnabled()
            : isAozNotebook && IsActionDescriptionEnabled();

        if (!translateNames && !translateDescriptions)
        {
            _swapper.MarkScanned(addonName, clearDirty: true);
            return;
        }

        var showEnglish = _configuration.SurfaceSettingsFor(
            isTooltip ? TranslationSurface.StatusNames : TranslationSurface.Actions).ShowEnglish;

        int scannedNodes;
        if (isTooltip)
        {
            scannedNodes = TranslateStatusTooltipCore(
                _swapper, addon, lookup, translateNames, translateDescriptions, showEnglish);
        }
        else if (isCastBar)
        {
            _castBarSignature = ComputeCastBarSignature((AddonCastBar*)addon);
            scannedNodes = TranslateCastBarCore(_swapper, addon, lookup, showEnglish);
        }
        else if (isAozNotebook)
        {
            _aozNotebookSignature = ComputeAozNotebookSignature((AddonAOZNotebook*)addon);
            scannedNodes = TranslateAozNotebookCore(
                _swapper, addon, lookup, translateNames, translateDescriptions, showEnglish);
            _aozNotebookFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastAozNotebookFingerprintTickMs = Environment.TickCount64;
        }
        else if (isPvpProfile)
        {
            _pvpProfileSignature = ComputePvpProfileSignature();
            scannedNodes = TranslatePvpProfileCore(_swapper, addonName, addon, lookup, showEnglish);
            _pvpProfileFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastPvpProfileFingerprintTickMs = Environment.TickCount64;
        }
        else
        {
            scannedNodes = TranslateActionMenuCore(_swapper, addon, lookup, showEnglish);
            _actionMenuFingerprint = _swapper.ComputeVisibleTextFingerprint(addon, includeListRenderers: true);
            _lastActionMenuFingerprintTickMs = Environment.TickCount64;
        }

        _swapper.MarkScanned(addonName, clearDirty: isCastBar || scannedNodes > 0);
    }

    internal static int TranslateStatusTooltipCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        NativeSurfaceLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish)
    {
        if (addon is null)
            return 0;

        swapper.BindAddon(TooltipAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.PruneToCollectedNodes(TooltipAddon);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

            var text = SeStringNodeText.DecodeSeStringPlainText(rawSpan);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (lookup.TryResolveStatusTooltip(text, translateNames, translateDescriptions, showEnglish, out var translated))
            {
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.GrowSingleLine;
                if (SeStringNodeText.HasSeStringMacros(rawSpan) && translated.IndexOfAny(['\r', '\n']) >= 0)
                {
                    swapper.SwapUtf8(
                        TooltipAddon,
                        node,
                        translated,
                        SeStringNodeText.EncodeSeStringWithNewLines(translated),
                        fitMode,
                        maxWrapExtraHeight: 48);
                }
                else
                {
                    swapper.SwapText(TooltipAddon, node, translated, fitMode, maxWrapExtraHeight: 48);
                }
            }
        }

        return nodes.Count;
    }

    /// <summary>
    /// Discovers <c>ActionMenu</c> text and list-renderer nodes without casting to high-offset
    /// <c>AddonActionMenu*</c> fields, and keeps persistent reused rows on
    /// <see cref="NodeFitMode.PreserveLayout"/> with <see cref="TextFitter"/> trimming.
    /// </summary>
    internal static int TranslateActionMenuCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        NativeSurfaceLookup lookup,
        bool showEnglish)
    {
        if (addon is null)
            return 0;

        swapper.BindAddon(ActionMenuAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(ActionMenuAddon);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if ((node->AtkResNode.NodeFlags & NodeFlags.Visible) == 0)
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (lookup.TryResolveActionName(text, showEnglish, out var actionText))
            {
                var maxWidth = swapper.GetColumnMaxWidth(ActionMenuAddon, node);
                var fittedText = maxWidth >= 80
                    ? TextFitter.TruncateToFit(
                        actionText,
                        maxWidth,
                        candidate => swapper.MeasureText(node, candidate).Width)
                    : actionText;
                swapper.SwapUtf8(
                    ActionMenuAddon,
                    node,
                    actionText,
                    DrawNodeSwapper.ToNullTerminatedUtf8(fittedText),
                    NodeFitMode.PreserveLayout);
            }
        }

        return nodes.Count;
    }

    /// <summary>
    /// Translates the active spell name on <c>_CastBar</c> while skipping ticking numeric cast
    /// timer nodes and keeping persistent HUD nodes free of forced <c>TextFlags.Ellipsis</c>.
    /// </summary>
    internal static int TranslateCastBarCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        NativeSurfaceLookup lookup,
        bool showEnglish)
    {
        if (addon is null)
            return 0;

        swapper.BindAddon(CastBarAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.PruneToCollectedNodes(CastBarAddon);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if ((node->AtkResNode.NodeFlags & NodeFlags.Visible) == 0)
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (!HasLetter(text))
                continue;

            if (!lookup.TryResolveActionName(text, showEnglish, out var actionText))
                continue;

            var autoGrow = (node->TextFlags & TextFlags.AutoAdjustNodeSize) != 0;
            if (autoGrow)
            {
                swapper.SwapText(CastBarAddon, node, actionText, NodeFitMode.GrowSingleLine);
                continue;
            }

            var maxWidth = swapper.GetColumnMaxWidth(CastBarAddon, node);
            var fittedText = maxWidth >= 80
                ? TextFitter.TruncateToFit(
                    actionText,
                    maxWidth,
                    candidate => swapper.MeasureText(node, candidate).Width)
                : actionText;
            swapper.SwapUtf8(
                CastBarAddon,
                node,
                actionText,
                DrawNodeSwapper.ToNullTerminatedUtf8(fittedText),
                NodeFitMode.PreserveLayout);
        }

        return nodes.Count;
    }

    /// <summary>
    /// Translates spell names and fixed-panel spell descriptions in the Blue Mage Spellbook
    /// (<c>AOZNotebook</c>). Keeps persistent grid/list nodes on <see cref="NodeFitMode.PreserveLayout"/>
    /// and fixed descriptions on <see cref="NodeFitMode.WrapMultiLine"/> with zero extra height.
    /// </summary>
    internal static int TranslateAozNotebookCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        NativeSurfaceLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish)
    {
        if (addon is null)
            return 0;

        swapper.BindAddon(AozNotebookAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(AozNotebookAddon);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if ((node->AtkResNode.NodeFlags & NodeFlags.Visible) == 0)
                continue;

            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

            var text = SeStringNodeText.DecodeSeStringPlainText(rawSpan);
            if (!HasLetter(text))
                continue;

            if (translateNames && lookup.TryResolveActionName(text, showEnglish, out var actionText))
            {
                var maxWidth = swapper.GetColumnMaxWidth(AozNotebookAddon, node);
                var fittedText = maxWidth >= 80
                    ? TextFitter.TruncateToFit(
                        actionText,
                        maxWidth,
                        candidate => swapper.MeasureText(node, candidate).Width)
                    : actionText;
                swapper.SwapUtf8(
                    AozNotebookAddon,
                    node,
                    actionText,
                    DrawNodeSwapper.ToNullTerminatedUtf8(fittedText),
                    NodeFitMode.PreserveLayout);
                continue;
            }

            if (translateDescriptions && lookup.TryResolveActionDescriptionByEnglish(text, out var chineseDesc))
            {
                if (SeStringNodeText.HasSeStringMacros(rawSpan) && chineseDesc.IndexOfAny(['\r', '\n']) >= 0)
                {
                    swapper.SwapUtf8(
                        AozNotebookAddon,
                        node,
                        chineseDesc,
                        SeStringNodeText.EncodeSeStringWithNewLines(chineseDesc),
                        NodeFitMode.WrapMultiLine,
                        maxWrapExtraHeight: 0);
                }
                else
                {
                    swapper.SwapText(
                        AozNotebookAddon,
                        node,
                        chineseDesc,
                        NodeFitMode.WrapMultiLine,
                        maxWrapExtraHeight: 0);
                }
            }
        }

        return nodes.Count;
    }

    /// <summary>
    /// Translates PvP job action and trait labels across <c>PvPCharacter</c> / <c>PvpProfile</c>
    /// without touching version-fragile struct fields or forcing <c>TextFlags.Ellipsis</c>.
    /// </summary>
    internal static int TranslatePvpProfileCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        NativeSurfaceLookup lookup,
        bool showEnglish)
    {
        if (addon is null)
            return 0;

        swapper.BindAddon(addonName, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(addonName);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if ((node->AtkResNode.NodeFlags & NodeFlags.Visible) == 0)
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (!HasLetter(text))
                continue;

            if (lookup.TryResolveActionName(text, showEnglish, out var actionText))
            {
                var maxWidth = swapper.GetColumnMaxWidth(addonName, node);
                var fittedText = maxWidth >= 80
                    ? TextFitter.TruncateToFit(
                        actionText,
                        maxWidth,
                        candidate => swapper.MeasureText(node, candidate).Width)
                    : actionText;
                swapper.SwapUtf8(
                    addonName,
                    node,
                    actionText,
                    DrawNodeSwapper.ToNullTerminatedUtf8(fittedText),
                    NodeFitMode.PreserveLayout);
            }
        }

        return nodes.Count;
    }

    private static bool HasLetter(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsLetter(text[i]))
                return true;
        }

        return false;
    }

    private static ulong ComputeCastBarSignature(AddonCastBar* castBar)
    {
        var hash = 14695981039346656037UL;
        if (castBar is null)
            return hash;

        var span = castBar->CastName.AsSpan();
        for (var i = 0; i < span.Length; i++)
        {
            hash ^= span[i];
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private static ulong ComputeAozNotebookSignature(AddonAOZNotebook* notebook)
    {
        var hash = 14695981039346656037UL;
        if (notebook is null)
            return hash;

        hash ^= unchecked((uint)notebook->TabIndex);
        hash *= 1099511628211UL;
        hash ^= unchecked((uint)notebook->TabCount);
        hash *= 1099511628211UL;
        return hash;
    }

    private static ulong ComputePvpProfileSignature()
    {
        var hash = 14695981039346656037UL;
        var agent = AgentPvpProfile.Instance();
        if (agent is null)
            return hash;

        hash ^= unchecked((uint)agent->SelectedTab);
        hash *= 1099511628211UL;
        var span = agent->JobName.AsSpan();
        for (var i = 0; i < span.Length; i++)
        {
            hash ^= span[i];
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private void TranslateActionDetail(HoveredAction? hovered, AtkUnitBase* liveAddon = null)
    {
        var lookup = _getLookup();
        if (lookup is null)
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        if (addon is null || !addon->IsVisible)
            return;

        if (hovered is null || hovered.DetailKind == DetailKind.None)
            return;

        if (!TryGetActionDetailGating(
                hovered.DetailKind,
                IsActionNameEnabled(),
                IsActionDescriptionEnabled(),
                _configuration.SurfaceSettingsFor(TranslationSurface.Actions).ShowEnglish,
                IsMinionsEnabled(),
                IsCollectibleNamesEnabled(),
                out var translateNames,
                out var translateDescriptions,
                out var showEnglish))
        {
            _lastTranslatedHoverKey = (hovered.DetailKind, hovered.ActionId, hovered.BaseActionId);
            _swapper.MarkScanned(ActionDetailAddon, clearDirty: true);
            return;
        }

        var (englishPrimary, englishSecondary) = ReadEnglishHoveredNames(hovered);
        if (string.IsNullOrWhiteSpace(englishPrimary) && string.IsNullOrWhiteSpace(englishSecondary))
        {
            _lastTranslatedHoverKey = (hovered.DetailKind, hovered.ActionId, hovered.BaseActionId);
            _swapper.MarkScanned(ActionDetailAddon, clearDirty: true);
            return;
        }

        var playerContext = ReadPlayerParameterContext();

        var outcome = TranslateActionDetailCore(
            _swapper,
            _actionDetailReflow,
            _detailNodeInfos,
            _detailNodeAddresses,
            addon,
            hovered.DetailKind,
            hovered.ActionId,
            hovered.BaseActionId,
            englishPrimary,
            englishSecondary,
            lookup,
            playerContext,
            translateNames,
            translateDescriptions,
            showEnglish,
            out var reflowOrigH,
            out var reflowFitH,
            out var reflowDelta);

        if (reflowOrigH > 0)
        {
            _log.Debug(
                "ActionDetail reflow for action {ActionId}: desc {OrigH}->{FitH}, delta={Delta}, rootH={RootH}, children={ChildCount}",
                hovered.ActionId,
                reflowOrigH,
                reflowFitH,
                reflowDelta,
                addon->RootNode is not null ? addon->RootNode->Height : 0,
                _actionDetailReflow.LastChildCount);
        }

        // If the addon hasn't updated its text nodes for this hover yet, keep Dirty true so the
        // next PreDraw retries instead of caching an empty or stale result.
        if (outcome != ActionDetailScanOutcome.StaleOrPending)
        {
            _lastTranslatedHoverKey = (hovered.DetailKind, hovered.ActionId, hovered.BaseActionId);
            _swapper.MarkScanned(ActionDetailAddon, clearDirty: true);
        }
        else
        {
            _swapper.MarkScanned(ActionDetailAddon, clearDirty: false);
        }
    }

    internal enum ActionDetailScanOutcome
    {
        StaleOrPending,
        NoTranslation,
        Matched,
    }

    internal static ActionDetailScanOutcome TranslateActionDetailCore(
        DrawNodeSwapper swapper,
        TooltipVerticalReflow reflow,
        List<ActionDetailNodeInfo> detailNodeInfos,
        List<nint> detailNodeAddresses,
        AtkUnitBase* addon,
        DetailKind detailKind,
        uint actionId,
        uint baseActionId,
        string? englishPrimary,
        string? englishSecondary,
        NativeSurfaceLookup lookup,
        PlayerParameterContext playerContext,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        out ushort reflowOrigHeight,
        out ushort reflowFitHeight,
        out int reflowDelta,
        int? screenHeight = null)
    {
        reflowOrigHeight = 0;
        reflowFitHeight = 0;
        reflowDelta = 0;

        if (addon is null)
            return ActionDetailScanOutcome.StaleOrPending;

        swapper.BindAddon(ActionDetailAddon, addon);

        AtkTextNode* titleCandidate = null;
        string? titleMatchedText = null;
        var titleById = FindTextNodeById(addon, DrawNodeWrapPolicy.ActionDetailTitleNodeId);
        var titleByIdText = string.Empty;
        var titleByIdHasText = false;
        if (titleById is not null && IsNodeVisibleInTree(&titleById->AtkResNode))
        {
            var rawTitleText = SeStringNodeText.ReadNodePlainText(titleById);
            if (!string.IsNullOrWhiteSpace(rawTitleText))
            {
                titleByIdText = rawTitleText.Trim();
                titleByIdHasText = true;
                if (MatchesAnyTitle(titleByIdText, englishPrimary, englishSecondary))
                {
                    titleCandidate = titleById;
                    titleMatchedText = titleByIdText;
                }
            }
        }

        AtkTextNode* descriptionCandidate = null;
        var descById = FindTextNodeById(addon, DrawNodeWrapPolicy.ActionDetailDescriptionNodeId);
        if (descById is not null
            && descById != titleCandidate
            && IsNodeVisibleInTree(&descById->AtkResNode)
            && !string.IsNullOrWhiteSpace(SeStringNodeText.ReadNodePlainText(descById)))
        {
            descriptionCandidate = descById;
        }

        if (titleCandidate is null || descriptionCandidate is null)
        {
            var nodes = swapper.CollectTextNodes(addon);
            detailNodeInfos.Clear();
            detailNodeAddresses.Clear();

            foreach (var address in nodes)
            {
                var node = (AtkTextNode*)address;
                var visible = IsNodeVisibleInTree(&node->AtkResNode);
                var text = SeStringNodeText.ReadNodePlainText(node);
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                var trimmed = text.Trim();
                if (titleById is null && node->AtkResNode.NodeId == DrawNodeWrapPolicy.ActionDetailTitleNodeId && visible)
                {
                    titleById = node;
                    titleByIdText = trimmed;
                    titleByIdHasText = true;
                }

                var isTitle = node == titleCandidate;
                if (titleCandidate is null && visible && MatchesAnyTitle(trimmed, englishPrimary, englishSecondary))
                {
                    titleCandidate = node;
                    titleMatchedText = trimmed;
                    isTitle = true;
                }

                if (descriptionCandidate is null)
                {
                    detailNodeAddresses.Add(address);
                    detailNodeInfos.Add(new ActionDetailNodeInfo(
                        node->AtkResNode.NodeId,
                        visible,
                        (node->TextFlags & TextFlags.MultiLine) != 0,
                        isTitle,
                        trimmed));
                }
            }

            if (descriptionCandidate is null && detailNodeInfos.Count > 0)
            {
                var selected = DrawNodeWrapPolicy.SelectActionDetailDescriptionIndex(
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(detailNodeInfos),
                    IsMetadataLabel);
                if (selected >= 0)
                    descriptionCandidate = (AtkTextNode*)detailNodeAddresses[selected];
            }

            if (titleCandidate is not null)
                swapper.AddNode(titleCandidate);
            if (descriptionCandidate is not null)
                swapper.AddNode(descriptionCandidate);
            swapper.PruneToCollectedNodes(ActionDetailAddon);
        }
        else
        {
            swapper.CollectTextNodesFrom(null);
            swapper.AddNode(titleCandidate);
            swapper.AddNode(descriptionCandidate);
            swapper.PruneToCollectedNodes(ActionDetailAddon);
        }

        if (!lookup.TryResolveHoveredAction(
                detailKind,
                actionId,
                baseActionId,
                titleMatchedText ?? englishPrimary ?? englishSecondary,
                showEnglish,
                out var resolved,
                playerContext))
        {
            return ActionDetailScanOutcome.NoTranslation;
        }

        // Guard against stale _lastHovered: when node 5 is visible and holds a different action's
        // title (neither the hovered action's English name nor its Chinese/bilingual name in mixed
        // NativePage+InGameText mode), never overwrite node 19 with the wrong action's description.
        if (titleByIdHasText && titleCandidate is null)
        {
            var chineseOnlyName = lookup.TryResolveHoveredAction(
                detailKind,
                actionId,
                baseActionId,
                englishPrimary ?? englishSecondary,
                showEnglish: false,
                out var cnOnly,
                playerContext)
                ? cnOnly.FormattedName
                : null;
            if (!MatchesAnyTitle(titleByIdText, resolved.FormattedName, chineseOnlyName))
                return ActionDetailScanOutcome.StaleOrPending;
        }

        if (translateNames && titleCandidate is not null)
        {
            if (titleCandidate == titleById
                && DrawNodeWrapPolicy.TryRepairNarrowActionDetailTitleSize(
                    titleCandidate->Width,
                    titleCandidate->Height,
                    titleCandidate->X,
                    titleCandidate->ParentNode is not null ? titleCandidate->ParentNode->Width : 0f,
                    out var repairedWidth,
                    out var repairedHeight))
            {
                titleCandidate->Width = repairedWidth;
                titleCandidate->Height = repairedHeight;
            }

            swapper.SwapText(ActionDetailAddon, titleCandidate, resolved.FormattedName, NodeFitMode.GrowSingleLine);
        }

        if (translateDescriptions && descriptionCandidate is not null && resolved.EncodedDescriptionUtf8 is { } descBytes)
        {
            var key = $"{detailKind}:{actionId}:{baseActionId}:{playerContext.ClassJobId}:{playerContext.EffectiveLevel}";
            var originalDescHeight = swapper.MeasureCurrentWrappedHeight(descriptionCandidate);
            var payloadBytes = SeStringNodeText.HasSeStringMacros(descriptionCandidate->NodeText.AsSpan())
                ? SeStringNodeText.EnsureSeStringNewLines(descBytes)
                : descBytes;
            if (swapper.SwapUtf8(
                    ActionDetailAddon,
                    descriptionCandidate,
                    key,
                    payloadBytes,
                    NodeFitMode.WrapMultiLine,
                    maxWrapExtraHeight: ActionDetailLayoutPolicy.MaxExtraDescriptionHeight,
                    compactFallbackUtf8: SeStringCompact.CollapseNewLines(payloadBytes),
                    allowShrinkHeight: true))
            {
                reflowOrigHeight = originalDescHeight;
                reflowFitHeight = descriptionCandidate->Height;
                reflowDelta = screenHeight.HasValue
                    ? reflow.Apply(addon, descriptionCandidate, originalDescHeight, descriptionCandidate->Height, screenHeight.Value)
                    : reflow.Apply(addon, descriptionCandidate, originalDescHeight, descriptionCandidate->Height);
            }
        }

        var matchedAnything = (translateNames && titleCandidate is not null)
                              || (translateDescriptions && descriptionCandidate is not null)
                              || (translateDescriptions && resolved.EncodedDescriptionUtf8 is null && titleCandidate is not null);
        return matchedAnything ? ActionDetailScanOutcome.Matched : ActionDetailScanOutcome.StaleOrPending;
    }

    private static AtkTextNode* FindTextNodeById(AtkUnitBase* addon, uint nodeId)
    {
        if (addon is null || addon->UldManager.NodeList is null)
            return null;

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var candidate = addon->UldManager.NodeList[i];
            if (candidate is not null && candidate->NodeId == nodeId && candidate->Type == NodeType.Text)
                return (AtkTextNode*)candidate;
        }

        return null;
    }

    private static bool IsNodeVisibleInTree(AtkResNode* node)
    {
        if (node is null)
            return false;

        var current = node;
        for (var depth = 0; depth < 16 && current is not null; depth++)
        {
            if ((current->NodeFlags & NodeFlags.Visible) == 0)
                return false;
            current = current->ParentNode;
        }

        return true;
    }

    private static PlayerParameterContext ReadPlayerParameterContext()
    {
        var uiState = UIState.Instance();
        if (uiState is null)
            return default;

        ref readonly var playerState = ref uiState->PlayerState;
        var actual = playerState.CurrentLevel > 0 ? playerState.CurrentLevel : 1;
        var effective = playerState.IsLevelSynced && playerState.SyncedLevel > 0
            ? playerState.SyncedLevel
            : actual;
        return new PlayerParameterContext(playerState.CurrentClassJobId, actual, effective);
    }

    private static bool MatchesAnyTitle(string trimmedNodeText, string? primary, string? secondary)
        => DrawNodeWrapPolicy.MatchesActionTitle(trimmedNodeText, primary, secondary);

    private static bool IsMetadataLabel(string trimmed)
        => trimmed.StartsWith("Cast", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Recast", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Range", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Radius", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Acquired", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Affinity", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("MP Cost", StringComparison.OrdinalIgnoreCase);

    private (string? Primary, string? Secondary) ReadEnglishHoveredNames(HoveredAction hovered)
    {
        return hovered.DetailKind switch
        {
            DetailKind.Action or DetailKind.PhantomAction => ReadSheetNames(
                _dataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.GeneralAction => ReadSheetNames(
                _dataManager.GetExcelSheet<GeneralAction>(), hovered.BaseActionId, hovered.ActionId, static r => r.Name.ExtractText()),
            DetailKind.BuddyOrder or DetailKind.BuddyAction => ReadSheetNames(
                _dataManager.GetExcelSheet<BuddyAction>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.Trait => ReadSheetNames(
                _dataManager.GetExcelSheet<Trait>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.MainCommand => ReadSheetNames(
                _dataManager.GetExcelSheet<MainCommand>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.CraftingAction => ReadSheetNames(
                _dataManager.GetExcelSheet<CraftAction>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.ExtraCommand => ReadSheetNames(
                _dataManager.GetExcelSheet<ExtraCommand>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.CompanyAction => ReadSheetNames(
                _dataManager.GetExcelSheet<CompanyAction>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.PetOrder => ReadSheetNames(
                _dataManager.GetExcelSheet<PetAction>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.ActionComboRoute => ReadSheetNames(
                _dataManager.GetExcelSheet<ActionComboRoute>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.PvPSelectTrait => ReadSheetNames(
                _dataManager.GetExcelSheet<PvPSelectTrait>(), hovered.ActionId, hovered.BaseActionId, static r => r.Effect.ExtractText()),
            DetailKind.BgcArmyAction => ReadSheetNames(
                _dataManager.GetExcelSheet<BgcArmyAction>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.Perform => ReadSheetNames(
                _dataManager.GetExcelSheet<Perform>(), hovered.ActionId, hovered.BaseActionId, static r => r.Instrument.ExtractText()),
            DetailKind.MKDTrait => ReadSheetNames(
                _dataManager.GetExcelSheet<MKDTrait>(), hovered.ActionId, hovered.BaseActionId, static r => r.Name.ExtractText()),
            DetailKind.Companion => ReadSheetNames(
                _dataManager.GetExcelSheet<Companion>(), hovered.ActionId, hovered.BaseActionId, static r => r.Singular.ExtractText()),
            DetailKind.Mount => ReadSheetNames(
                _dataManager.GetExcelSheet<Mount>(), hovered.ActionId, hovered.BaseActionId, static r => r.Singular.ExtractText()),
            DetailKind.Ornament => ReadSheetNames(
                _dataManager.GetExcelSheet<Ornament>(), hovered.ActionId, hovered.BaseActionId, static r => r.Singular.ExtractText()),
            _ => default,
        };
    }

    private static (string? Primary, string? Secondary) ReadSheetNames<T>(
        ExcelSheet<T>? sheet,
        uint primaryId,
        uint secondaryId,
        Func<T, string> selector)
        where T : struct, IExcelRow<T>
    {
        if (sheet is null)
            return default;

        string? first = null;
        if (primaryId != 0 && sheet.GetRowOrDefault(primaryId) is { } r1)
        {
            var value = selector(r1);
            if (!string.IsNullOrWhiteSpace(value))
                first = value;
        }

        string? second = null;
        if (secondaryId != 0 && secondaryId != primaryId && sheet.GetRowOrDefault(secondaryId) is { } r2)
        {
            var value = selector(r2);
            if (!string.IsNullOrWhiteSpace(value))
                second = value;
        }

        return first is not null ? (first, second) : (second, null);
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
            _addonLifecycle.UnregisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }

        var actionDetailAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        RestoreActionDetailLayout(actionDetailAddon);
        foreach (var addonName in AddonNames)
        {
            var liveAddon = string.Equals(addonName, ActionDetailAddon, StringComparison.Ordinal)
                ? actionDetailAddon
                : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
            _swapper.ClearAddon(addonName, liveAddon);
        }
    }

    private void RestoreActionDetailLayout(AtkUnitBase* liveAddon = null)
    {
        if (!_actionDetailReflow.HasActiveReflow)
            return;

        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        _actionDetailReflow.Restore(addon, node => _swapper.HasIntactSwap(ActionDetailAddon, node));
    }

    private void ReapplyActionDetailLayoutIfReset(AtkUnitBase* liveAddon = null)
    {
        var addon = liveAddon is not null
            ? liveAddon
            : (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(ActionDetailAddon, 1);
        _actionDetailReflow.ReapplyIfReset(addon, node => _swapper.HasIntactSwap(ActionDetailAddon, node));
    }

    private void DropActionDetailLayout()
        => _actionDetailReflow.Drop();
}
