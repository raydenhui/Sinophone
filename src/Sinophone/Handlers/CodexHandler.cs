using FFXIVClientStructs.FFXIV.Component.GUI;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Translates Codex &amp; Notes windows (<c>AkatsukiNote</c>, <c>WeeklyBingo</c>,
/// <c>MYCWarResultNotebook</c>, <c>VVDNotebook</c>, <c>MKDLoreBook</c>, <c>QuestRedo</c>, and
/// <c>RelicNoteBook</c>) in compatible-native (<c>InGameText</c>) mode without modifying any EXD
/// pages.
/// </summary>
/// <remarks>
/// Uses persistent <c>PreDraw</c> swaps via <see cref="DrawNodeSwapper"/> (no <c>PostDraw</c>
/// restore), keeps <c>maxWrapExtraHeight: 0</c> so scrollable panes preserve scrollbar geometry,
/// and restores original English text on hide, close, disable, or dispose.
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class CodexHandler : IDisposable
{
    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly Dictionary<string, ulong> _signatures = new(StringComparer.Ordinal);
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private bool _disposed;

    public CodexHandler(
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
        _log = new PluginLog(log, configuration, LogCategory.NativeText);
        _onAddonEvent = OnAddonEvent;

        AddonLifecycleRegistration.RegisterStandard(_addonLifecycle, CodexTextPolicy.SupportedAddons, _onAddonEvent);
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "Codex native refresh", () =>
        {
            _signatures.Clear();

            if (!CodexTextPolicy.IsCodexInGameText(_configuration))
            {
                _swapper.RestoreAllLive(_gameGui, CodexTextPolicy.SupportedAddons);
                return;
            }

            foreach (var addonName in CodexTextPolicy.SupportedAddons)
            {
                var liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
                RefreshAddonCore(_swapper, addonName, liveAddon, CodexTextPolicy.IsAddonEnabled(_configuration, addonName));
            }
        });
    }

    internal static bool RefreshAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* liveAddon,
        bool enabled)
    {
        swapper.ClearAddon(addonName, liveAddon);
        if (enabled)
            swapper.MarkDirty(addonName);

        return false;
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        _signatures.Clear();
        _swapper.RestoreAllLive(_gameGui, CodexTextPolicy.SupportedAddons);
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        HookGuard.Run(
            _log,
            "Codex native",
            (Self: this, EventType: eventType, Args: args),
            static state => state.Self.HandleAddonEvent(state.EventType, state.Args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;
        var liveAddon = args.GetAddonPointer<AtkUnitBase>();

        if (eventType == AddonEvent.PreDraw)
        {
            HandlePreDraw(addonName, liveAddon);
            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose)
        {
            _swapper.ClearAddon(addonName, liveAddon);
            ResetSignature(addonName);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            _swapper.DropAddon(addonName);
            ResetSignature(addonName);
            return;
        }

        _swapper.MarkDirty(addonName);
    }

    private void HandlePreDraw(string addonName, AtkUnitBase* liveAddon)
    {
        if (liveAddon is null)
            liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);

        if (!CodexTextPolicy.IsAddonEnabled(_configuration, addonName))
        {
            if (_swapper.HasEntries(addonName))
                _swapper.ClearAddon(addonName, liveAddon);
            ResetSignature(addonName);
            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        var sig = ComputeLiveSignature(liveAddon);
        if (!_signatures.TryGetValue(addonName, out var previous) || sig != previous)
        {
            _signatures[addonName] = sig;
            _swapper.MarkDirty(addonName);
        }
        else
        {
            _swapper.CheckPeriodicFingerprint(
                addonName,
                liveAddon,
                includeListRenderers: true,
                skipEditableInputs: true,
                includeNestedListRenderers: true);
        }

        var changedByGame = _swapper.SyncForDraw(addonName, liveAddon);
        if (changedByGame
            || _swapper.IsDirty(addonName)
            || _swapper.ShouldRetryEmptyScan(addonName, 250))
        {
            _swapper.ClearAddon(addonName, liveAddon);
            TranslateAddon(addonName, liveAddon);
        }
    }

    private void TranslateAddon(string addonName, AtkUnitBase* addon)
    {
        var lookup = _getLookup();
        if (lookup is null || addon is null || !addon->IsVisible)
            return;

        _signatures[addonName] = ComputeLiveSignature(addon);
        TranslateAddonCore(_swapper, addonName, addon, lookup);
        _swapper.RecordVisibleTextFingerprint(
            addonName,
            addon,
            includeListRenderers: true,
            skipEditableInputs: true,
            includeNestedListRenderers: true);
    }

    /// <summary>
    /// Core node collection, pruning, and translation routine shared by live hooks and allocated
    /// unmanaged ATK-node tests across all Codex &amp; Notes windows.
    /// </summary>
    internal static bool TranslateAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        NativeSurfaceLookup lookup)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(addonName, addon);
        var nodes = swapper.CollectTextNodes(addon, skipEditableInputs: true, includeNestedListRenderers: true);
        swapper.PruneToCollectedNodes(addonName);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!AtkNodeHelpers.IsNodeVisible(node))
                continue;

            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
                continue;

            var nodeHasMultiLine = (node->TextFlags & TextFlags.MultiLine) != 0;
            var isAutoAdjustSingleLine = !nodeHasMultiLine
                                         && (node->TextFlags & TextFlags.AutoAdjustNodeSize) != 0;
            Func<string, string>? fitPlainText = null;
            if (!nodeHasMultiLine && !isAutoAdjustSingleLine)
            {
                var maxWidth = swapper.GetColumnMaxWidth(addonName, node);
                if (maxWidth >= 80)
                {
                    fitPlainText = text => TextFitter.TruncateToFit(
                        text,
                        maxWidth,
                        candidate => swapper.MeasureText(node, candidate).Width);
                }
            }

            if (!CodexTextPolicy.TryTranslateSeString(
                    addonName,
                    rawSpan,
                    lookup,
                    out var displayKey,
                    out var translatedBytes,
                    out var isMultiLine,
                    nodeIsMultiLine: nodeHasMultiLine,
                    fitPlainText: fitPlainText))
            {
                continue;
            }

            var fitMode = CodexTextPolicy.FitModeFor(isMultiLine, isAutoAdjustSingleLine);
            swappedAny |= swapper.SwapUtf8(
                addonName,
                node,
                displayKey,
                translatedBytes,
                fitMode,
                maxWrapExtraHeight: 0);
        }

        swapper.MarkScanned(addonName, clearDirty: true);
        return swappedAny;
    }

    private static ulong ComputeLiveSignature(AtkUnitBase* addon)
    {
        var hash = AtkHash.OffsetBasis;
        hash = AtkHash.MixUInt(hash, (uint)(addon is not null ? addon->UldManager.NodeListCount : 0));
        return hash;
    }

    private void ResetSignature(string addonName)
    {
        _signatures.Remove(addonName);
        _swapper.ResetFingerprint(addonName);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        AddonLifecycleRegistration.UnregisterStandard(_addonLifecycle, CodexTextPolicy.SupportedAddons, _onAddonEvent);

        _signatures.Clear();
        _swapper.RestoreAllLive(_gameGui, CodexTextPolicy.SupportedAddons);
    }
}
