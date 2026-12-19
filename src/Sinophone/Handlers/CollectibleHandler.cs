using Dalamud.Game.Player;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Translates collectible notebook and title-list windows (<c>MinionNoteBook</c>,
/// <c>MountNoteBook</c>, <c>OrnamentNoteBook</c>, <c>TitleList</c>, and <c>CharacterTitle</c>) in
/// compatible-native (<c>InGameText</c>) mode without modifying any EXD pages.
/// </summary>
/// <remarks>
/// <para>
/// <c>MinionsAndPets</c> (<c>MinionNoteBook</c>) and <c>CollectibleNames</c> (<c>MountNoteBook</c>,
/// <c>OrnamentNoteBook</c>, <c>TitleList</c>, <c>CharacterTitle</c>) are gated independently and
/// yield whenever <see cref="NativeUiPolicy.Claims"/> reports Native Page ownership.
/// </para>
/// <para>
/// Uses persistent <c>PreDraw</c> via hardened <see cref="DrawNodeSwapper"/> (zero per-frame
/// allocations, zero steady-state <c>SetText</c>, and clean restoration on hide, close, disable,
/// or dispose) plus exact ID lookup for the currently selected minion/mount via
/// <see cref="AgentMinionNoteBook"/> and <see cref="AgentMountNoteBook"/>.
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class CollectibleHandler : IDisposable
{
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    private static readonly string[] AddonNames =
    [
        CollectibleTextPolicy.MinionNoteBookAddon,
        CollectibleTextPolicy.MountNoteBookAddon,
        CollectibleTextPolicy.OrnamentNoteBookAddon,
        CollectibleTextPolicy.TitleListAddon,
        CollectibleTextPolicy.CharacterTitleAddon,
    ];

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly Func<bool> _isLocalPlayerFemale;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _swapper = new();
    private readonly Dictionary<string, string> _selectedOverrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private ulong _minionSignature;
    private ulong _mountSignature;
    private ulong _ornamentSignature;
    private ulong _titleListSignature;
    private ulong _characterTitleSignature;
    private readonly ulong[] _fingerprints = new ulong[5];
    private readonly long[] _lastFingerprintTickMs = new long[5];
    private bool _disposed;

    public CollectibleHandler(
        IGameGui gameGui,
        IDataManager dataManager,
        IAddonLifecycle addonLifecycle,
        Configuration configuration,
        Func<NativeSurfaceLookup?> getLookup,
        IPluginLog log,
        Func<bool>? isLocalPlayerFemale = null)
    {
        _ = dataManager;
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _configuration = configuration;
        _getLookup = getLookup;
        _isLocalPlayerFemale = isLocalPlayerFemale ?? DefaultIsLocalPlayerFemale;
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

        HookGuard.Run(_log, "Collectibles native refresh", () =>
        {
            ResetAllSignatures();

            if (!CollectibleTextPolicy.IsAnyCollectibleInGameText(_configuration))
            {
                _swapper.RestoreAll();
                return;
            }

            foreach (var addonName in AddonNames)
            {
                var liveAddon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
                RefreshAddonCore(
                    _swapper,
                    addonName,
                    liveAddon,
                    CollectibleTextPolicy.IsAddonEnabled(_configuration, addonName));
            }
        });
    }

    /// <summary>
    /// Refreshes a single collectible addon without translating synchronously inside
    /// <c>UiBuilder.Draw</c> / <c>OnTick</c>: clears tracked swaps and marks enabled addons dirty
    /// so the next <c>PreDraw</c> translates without hitching.
    /// </summary>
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

        ResetAllSignatures();
        _swapper.RestoreAll();
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        // Value-tuple + static lambda keeps PreDraw allocation-free.
        HookGuard.Run(
            _log,
            "Collectibles native",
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

        if (!CollectibleTextPolicy.IsAddonEnabled(_configuration, addonName))
        {
            if (_swapper.HasEntries(addonName))
                _swapper.ClearAddon(addonName, liveAddon);
            ResetSignature(addonName);
            return;
        }

        if (liveAddon is null || !liveAddon->IsVisible)
            return;

        var isFemale = _isLocalPlayerFemale();
        var sig = ComputeLiveSignature(addonName, liveAddon, isFemale);
        if (sig != GetSignature(addonName))
        {
            SetSignature(addonName, sig);
            _swapper.MarkDirty(addonName);
        }
        else if (!_swapper.IsDirty(addonName))
        {
            var idx = IndexOfAddon(addonName);
            if (idx >= 0)
            {
                var now = Environment.TickCount64;
                if (now - _lastFingerprintTickMs[idx] >= 150)
                {
                    _lastFingerprintTickMs[idx] = now;
                    var fp = _swapper.ComputeVisibleTextFingerprint(
                        liveAddon,
                        includeListRenderers: true,
                        skipEditableInputs: true);
                    if (fp != _fingerprints[idx])
                        _swapper.MarkDirty(addonName);
                }
            }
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

        var collectibles = lookup.Collectibles;
        var isFemale = _isLocalPlayerFemale();
        _selectedOverrides.Clear();
        PopulateSelectedOverrides(addonName, collectibles);

        SetSignature(addonName, ComputeLiveSignature(addonName, addon, isFemale));

        TranslateAddonCore(
            _swapper,
            addonName,
            addon,
            collectibles,
            _selectedOverrides.Count > 0 ? _selectedOverrides : null,
            isFemale);

        var idx = IndexOfAddon(addonName);
        if (idx >= 0)
        {
            _fingerprints[idx] = _swapper.ComputeVisibleTextFingerprint(
                addon,
                includeListRenderers: true,
                skipEditableInputs: true);
            _lastFingerprintTickMs[idx] = Environment.TickCount64;
        }
    }

    /// <summary>
    /// Core node collection, pruning, and translation routine shared by live hooks and allocated
    /// unmanaged ATK-node tests across all collectible windows.
    /// </summary>
    internal static bool TranslateAddonCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        CollectibleLookup collectibles,
        IReadOnlyDictionary<string, string>? selectedOverrides = null,
        bool isFemale = false)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(addonName, addon);
        var nodes = swapper.CollectTextNodes(addon, skipEditableInputs: true);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(addonName);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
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

            if (!CollectibleTextPolicy.TryTranslateSeString(
                    addonName,
                    rawSpan,
                    collectibles,
                    selectedOverrides,
                    out var displayKey,
                    out var translatedBytes,
                    out var isMultiLine,
                    nodeIsMultiLine: nodeHasMultiLine,
                    fitPlainText: fitPlainText,
                    isFemale: isFemale))
            {
                continue;
            }

            var fitMode = CollectibleTextPolicy.FitModeFor(isMultiLine, isAutoAdjustSingleLine);
            swapper.SwapUtf8(
                addonName,
                node,
                displayKey,
                translatedBytes,
                fitMode,
                maxWrapExtraHeight: 0);
            swappedAny = true;
        }

        swapper.MarkScanned(addonName, clearDirty: true);
        return swappedAny;
    }

    private void PopulateSelectedOverrides(string addonName, CollectibleLookup collectibles)
    {
        uint selectedId = 0;
        if (string.Equals(addonName, CollectibleTextPolicy.MinionNoteBookAddon, StringComparison.Ordinal))
        {
            var agent = AgentMinionNoteBook.Instance();
            if (agent is not null && agent->CurrentSelection is not null)
                selectedId = agent->CurrentSelection->Id;
        }
        else if (string.Equals(addonName, CollectibleTextPolicy.MountNoteBookAddon, StringComparison.Ordinal))
        {
            var agent = AgentMountNoteBook.Instance();
            if (agent is not null && agent->CurrentSelection is not null)
                selectedId = agent->CurrentSelection->Id;
        }

        PopulateSelectedOverridesForSelection(addonName, selectedId, collectibles, _selectedOverrides);
    }

    internal static void PopulateSelectedOverridesForSelection(
        string addonName,
        uint selectedId,
        CollectibleLookup collectibles,
        Dictionary<string, string> overrides)
    {
        if (selectedId == 0)
            return;

        if (string.Equals(addonName, CollectibleTextPolicy.MinionNoteBookAddon, StringComparison.Ordinal))
        {
            if (collectibles.TryResolveCompanionById(selectedId, out var cnName, out var enName)
                && !string.IsNullOrWhiteSpace(enName))
            {
                AddOverride(overrides, enName, cnName);
            }

            if (collectibles.TryResolveCompanionDetailById(selectedId, out var detail))
            {
                AddOverride(overrides, detail.EnglishDescription, detail.Description);
                AddOverride(overrides, detail.EnglishDescriptionEnhanced, detail.DescriptionEnhanced);
                AddOverride(overrides, detail.EnglishTooltip, detail.Tooltip);
                AddOverride(overrides, detail.EnglishSpecialActionName, detail.SpecialActionName);
                AddOverride(overrides, detail.EnglishSpecialActionDescription, detail.SpecialActionDescription);
            }

            return;
        }

        if (string.Equals(addonName, CollectibleTextPolicy.MountNoteBookAddon, StringComparison.Ordinal))
        {
            if (collectibles.TryResolveMountById(selectedId, out var cnName, out var enName)
                && !string.IsNullOrWhiteSpace(enName))
            {
                AddOverride(overrides, enName, cnName);
            }

            if (collectibles.TryResolveMountDetailById(selectedId, out var detail))
            {
                AddOverride(overrides, detail.EnglishDescription, detail.Description);
                AddOverride(overrides, detail.EnglishDescriptionEnhanced, detail.DescriptionEnhanced);
                AddOverride(overrides, detail.EnglishTooltip, detail.Tooltip);
            }
        }
    }

    private static void AddOverride(Dictionary<string, string> overrides, string? english, string? chinese)
    {
        if (string.IsNullOrWhiteSpace(english) || string.IsNullOrWhiteSpace(chinese))
            return;

        var key = CollectibleLookup.NormalizeKey(english);
        if (key.Length > 1)
            overrides[key] = chinese;
    }

    private static bool DefaultIsLocalPlayerFemale()
        => Plugin.PlayerState is { IsLoaded: true, Sex: Sex.Female };

    private static ulong ComputeLiveSignature(string addonName, AtkUnitBase* addon, bool isFemale)
    {
        var hash = FnvOffsetBasis;
        hash = MixUInt(hash, (uint)(addon is not null ? addon->UldManager.NodeListCount : 0));
        hash = MixUInt(hash, isFemale ? 1u : 0u);

        if (string.Equals(addonName, CollectibleTextPolicy.MinionNoteBookAddon, StringComparison.Ordinal))
        {
            var agent = AgentMinionNoteBook.Instance();
            if (agent is not null)
            {
                hash = MixUInt(hash, (uint)agent->ViewType);
                if (agent->CurrentSelection is not null)
                {
                    hash = MixUInt(hash, agent->CurrentSelection->Id);
                    hash = MixUInt(hash, agent->CurrentSelection->Page);
                    hash = MixUInt(hash, agent->CurrentSelection->Index);
                }
            }
        }
        else if (string.Equals(addonName, CollectibleTextPolicy.MountNoteBookAddon, StringComparison.Ordinal))
        {
            var agent = AgentMountNoteBook.Instance();
            if (agent is not null)
            {
                hash = MixUInt(hash, (uint)agent->ViewType);
                if (agent->CurrentSelection is not null)
                {
                    hash = MixUInt(hash, agent->CurrentSelection->Id);
                    hash = MixUInt(hash, agent->CurrentSelection->Page);
                    hash = MixUInt(hash, agent->CurrentSelection->Index);
                }
            }
        }

        return hash;
    }

    private static ulong MixUInt(ulong hash, uint value)
    {
        hash ^= value;
        hash *= FnvPrime;
        return hash;
    }

    private ulong GetSignature(string addonName)
        => addonName switch
        {
            CollectibleTextPolicy.MinionNoteBookAddon => _minionSignature,
            CollectibleTextPolicy.MountNoteBookAddon => _mountSignature,
            CollectibleTextPolicy.OrnamentNoteBookAddon => _ornamentSignature,
            CollectibleTextPolicy.TitleListAddon => _titleListSignature,
            CollectibleTextPolicy.CharacterTitleAddon => _characterTitleSignature,
            _ => 0UL,
        };

    private void SetSignature(string addonName, ulong value)
    {
        if (string.Equals(addonName, CollectibleTextPolicy.MinionNoteBookAddon, StringComparison.Ordinal))
            _minionSignature = value;
        else if (string.Equals(addonName, CollectibleTextPolicy.MountNoteBookAddon, StringComparison.Ordinal))
            _mountSignature = value;
        else if (string.Equals(addonName, CollectibleTextPolicy.OrnamentNoteBookAddon, StringComparison.Ordinal))
            _ornamentSignature = value;
        else if (string.Equals(addonName, CollectibleTextPolicy.TitleListAddon, StringComparison.Ordinal))
            _titleListSignature = value;
        else if (string.Equals(addonName, CollectibleTextPolicy.CharacterTitleAddon, StringComparison.Ordinal))
            _characterTitleSignature = value;
    }

    private static int IndexOfAddon(string addonName)
        => addonName switch
        {
            CollectibleTextPolicy.MinionNoteBookAddon => 0,
            CollectibleTextPolicy.MountNoteBookAddon => 1,
            CollectibleTextPolicy.OrnamentNoteBookAddon => 2,
            CollectibleTextPolicy.TitleListAddon => 3,
            CollectibleTextPolicy.CharacterTitleAddon => 4,
            _ => -1,
        };

    private void ResetSignature(string addonName)
    {
        SetSignature(addonName, 0UL);
        var idx = IndexOfAddon(addonName);
        if (idx >= 0)
        {
            _fingerprints[idx] = 0;
            _lastFingerprintTickMs[idx] = 0;
        }
    }

    private void ResetAllSignatures()
    {
        _minionSignature = 0;
        _mountSignature = 0;
        _ornamentSignature = 0;
        _titleListSignature = 0;
        _characterTitleSignature = 0;
        Array.Clear(_fingerprints);
        Array.Clear(_lastFingerprintTickMs);
    }

    private static bool IsNodeVisible(AtkTextNode* node)
        => node is not null && (node->AtkResNode.NodeFlags & NodeFlags.Visible) != 0;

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

        ResetAllSignatures();
        _swapper.RestoreAll();
    }
}
