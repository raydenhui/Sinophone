using Sinophone.Display;
using Dalamud.Game.Text.Evaluator;

using FFXIVClientStructs.FFXIV.Client.UI;

using Sinophone.Data;
using Sinophone.Diagnostics;

namespace Sinophone.Handlers;

/// <summary>
/// Translates the game's selection dialogs in place. Native mode only: the English
/// text in the addon is replaced with Chinese, and no overlay is shown.
/// </summary>
/// <remarks>
/// The dialog addons are small trees of text nodes. The handler walks the current
/// tree, looks each visible string up in the translation store, and writes the
/// result back into the same node. A miss leaves the English text alone.
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class SelectionDialogHandler : IDisposable
{
    private static readonly string[] AddonNames =
    [
        "SelectYesno",
        "DifficultySelectYesNo",
        "SelectString",
        "SelectIconString",
        "SelectOk",
        "CutSceneSelectString",
    ];

    private const int MaxTreeDepth = 64;

    /// <summary>
    /// Sheet type value indicating an <c>AtkTextNode.TextId</c> points into the <c>Addon</c> sheet.
    /// </summary>
    internal const byte AddonTextSheetType = 0;

    /// <summary>
    /// Converts a text node's raw <c>TextId</c> and <c>SheetType</c> pair into an <c>Addon</c>
    /// row id when it references the <c>Addon</c> sheet.
    /// </summary>
    internal static bool TryResolveNodeAddonRow(uint textId, byte sheetType, out DialogueRowId row)
    {
        if (textId > 0 && sheetType == AddonTextSheetType)
        {
            row = new DialogueRowId("Addon", textId, "Text");
            return true;
        }

        row = default;
        return false;
    }

    /// <summary>
    /// The cutscene addon builds its option list after setup. Try again for a short
    /// time on later frames when no text has been observed yet, then stop so an empty
    /// dialog does not walk its tree every frame.
    /// </summary>
    private const int MaxLateAttempts = 12;

    private readonly IAddonLifecycle _addonLifecycle;
    private readonly IGameGui _gameGui;
    private readonly ITargetManager _targetManager;
    private readonly IDataManager _dataManager;
    private readonly PluginLog _log;
    private readonly Configuration _configuration;
    private readonly Func<TranslationStore?> _getStore;
    private readonly ISeStringEvaluator _evaluator;
    private readonly TalkEventReader _eventReader;
    private readonly FailureRecorder? _failures;
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private readonly List<nint> _nodes = [];
    private readonly HashSet<nint> _nodeSet = [];
    private readonly HashSet<nint> _visitedResNodes = [];
    private readonly Dictionary<nint, SelectionNodeRole> _nodeRoles = [];
    private readonly Dictionary<string, DialogState> _states = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _lateAttempts = new(StringComparer.Ordinal);

    /// <summary>
    /// The script keys the open dialog has exposed, from the active Lua handler and from the
    /// lines it has already shown. Options come from one script, so a key from the prompt can
    /// pick the line for an option that many scripts share.
    /// </summary>
    private readonly Dictionary<string, List<string>> _dialogScriptHints = new(StringComparer.Ordinal);

    /// <summary>
    /// The event context for each text already read in this dialog refresh. The context walks the
    /// whole handler map, so reading it again for every node and every retry made a large menu
    /// visibly hitch.
    /// </summary>
    private readonly Dictionary<string, Dictionary<string, DialogueContext>> _dialogContexts = new(StringComparer.Ordinal);

    /// <summary>Addons already reported as waiting for the translation store, so the log stays one line.</summary>
    private readonly HashSet<string> _waitingForStore = new(StringComparer.Ordinal);

    /// <summary>
    /// Addons whose AtkValues were already logged. The values are what a future
    /// change needs to fill the template locals exactly, but they are only read
    /// for the log once per dialog.
    /// </summary>
    private readonly HashSet<string> _loggedAtkValues = new(StringComparer.Ordinal);

    /// <summary>
    /// The last text each node failed on, so a dialog retried multiple times logs one line per
    /// node instead of repeating.
    /// </summary>
    private readonly Dictionary<nint, string> _reportedMiss = [];

    private bool _disposed;

    public SelectionDialogHandler(
        IAddonLifecycle addonLifecycle,
        IGameGui gameGui,
        ITargetManager targetManager,
        IDataManager dataManager,
        IPluginLog log,
        Configuration configuration,
        Func<TranslationStore?> getStore,
        ISeStringEvaluator evaluator,
        FailureRecorder? failures = null)
    {
        _addonLifecycle = addonLifecycle;
        _gameGui = gameGui;
        _targetManager = targetManager;
        _dataManager = dataManager;
        _log = new PluginLog(log, configuration, LogCategory.SelectionDialogs);
        _configuration = configuration;
        _getStore = getStore;
        _evaluator = evaluator;
        _failures = failures;
        _eventReader = new TalkEventReader(log, configuration, LogCategory.SelectionDialogs, dataManager);
        _onAddonEvent = OnAddonEvent;

        foreach (var addonName in AddonNames)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostDraw, addonName, _onAddonEvent);
        }
    }

    private unsafe void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        // This is a hook callback, so a throw would reach the game's frame. Wrap every
        // event here rather than in each branch: the dialogue keeps its English text.
        // Pass state via a value tuple + static lambda so PreDraw/PostDraw allocate nothing.
        HookGuard.Run(
            _log,
            "Selection dialog",
            (Self: this, EventType: eventType, Args: args),
            static state => state.Self.HandleAddonEvent(state.EventType, state.Args));
    }

    private unsafe void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;

        if (eventType == AddonEvent.PostDraw)
        {
            // Put the game's English back right after the draw, so other plugins reading
            // the addon between frames always see the original text.
            var liveAddon = args.GetAddonPointer<AtkUnitBase>();
            if (liveAddon is null)
                liveAddon = GetAddon(addonName);
            RestoreAfterDraw(addonName, liveAddon);
            return;
        }

        if (eventType == AddonEvent.PreDraw)
        {
            if (!IsEnabled(addonName))
            {
                // Turned off while the dialog is open. Put the game's own text back.
                ClearTracked(addonName);
                return;
            }

            var liveAddon = args.GetAddonPointer<AtkUnitBase>();
            if (liveAddon is null)
                liveAddon = GetAddon(addonName);
            if (liveAddon is null)
                return;

            SyncBeforeDraw(addonName, liveAddon);
            ApplyForDraw(addonName, liveAddon);
            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose or AddonEvent.PreFinalize)
        {
            var liveAddon = args.GetAddonPointer<AtkUnitBase>();
            if (liveAddon is null)
                liveAddon = GetAddon(addonName);
            RestoreAfterDraw(addonName, liveAddon);
            _dialogScriptHints.Remove(addonName);
            _dialogContexts.Remove(addonName);
            _loggedAtkValues.Remove(addonName);

            // A delayed hide from an old dialog must not drop state for a newer dialog on
            // a reused addon, so only drop the translation table on finalize.
            if (eventType == AddonEvent.PreFinalize)
            {
                _lateAttempts.Remove(addonName);
                _states.Remove(addonName);
            }
            return;
        }

        var currentAddon = args.GetAddonPointer<AtkUnitBase>();
        if (currentAddon is null)
            currentAddon = GetAddon(addonName);
        RestoreAfterDraw(addonName, currentAddon);
        _states.Remove(addonName);

        if (eventType == AddonEvent.PostSetup)
        {
            _dialogScriptHints.Remove(addonName);
            _dialogContexts.Remove(addonName);
            _loggedAtkValues.Remove(addonName);
        }
        else if (eventType == AddonEvent.PostRefresh)
        {
            _dialogContexts.Remove(addonName);
        }

        if (!IsEnabled(addonName))
            return;

        _lateAttempts[addonName] = 0;
        _reportedMiss.Clear();
        Translate(addonName, args.GetAddonPointer<AtkUnitBase>());
    }

    private unsafe void Translate(string addonName, AtkUnitBase* knownAddon = null)
    {
        var store = _getStore();
        if (store is null)
            return;

        var addon = knownAddon is not null ? knownAddon : GetAddon(addonName);
        if (addon is null)
            return;

        var isNativePageFallback = IsNativePageFallback(_configuration);

        _nodes.Clear();
        _nodeSet.Clear();
        _visitedResNodes.Clear();
        _nodeRoles.Clear();

        // Collect typed fields first so each node's visual role (Prompt, Button, ListItem) is
        // recorded before the generic tree walk visits the same node pointers.
        CollectTypedTextNodes(addonName, addon);

        // Most addons expose their text under RootNode, but the cutscene selection
        // addon can have its nodes only in UldManager's list. Walk both.
        if (addon->RootNode is not null)
            CollectTextNodes(addon->RootNode, 0);

        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
                VisitSingleResNode(addon->UldManager.NodeList[i], 0);
        }

        var traceNodes = string.Equals(addonName, "CutSceneSelectString", StringComparison.Ordinal)
                         && _lateAttempts.GetValueOrDefault(addonName) <= 1;
        if (traceNodes)
            _log.Debug("CutSceneSelectString scan: {Count} text nodes.", _nodes.Count);

        var scriptHints = DialogScriptHints(addonName);
        uint dialogCutscene = 0;
        Dictionary<string, DialogueRowId>? selectorRowsByText = null;
        var lookupContextReady = false;
        var loggedFallback = false;

        if (!isNativePageFallback)
        {
            ReadLookupContext(addonName, addon, store, scriptHints, out dialogCutscene, out selectorRowsByText);
            lookupContextReady = true;
        }

        var addonAddress = (nint)addon;
        if (!_states.TryGetValue(addonName, out var state) || state.AddonAddress != addonAddress)
        {
            state = new DialogState(addonAddress);
            _states[addonName] = state;
        }

        var sameState = ReferenceEquals(state.Store, store)
                        && state.IsNativePageFallback == isNativePageFallback;
        state.Store = store;
        state.IsNativePageFallback = isNativePageFallback;
        var existing = state.Translations;
        var observed = state.Observed;

        // Prune tracked pointers that are no longer part of the live addon tree so freed or
        // recreated child/list renderer nodes are never dereferenced on later PreDraw/PostDraw.
        PruneMissingNodes(existing, _nodeSet);
        PruneMissingNodes(observed, _nodeSet);

        foreach (var nodeAddress in _nodes)
        {
            var node = (AtkTextNode*)nodeAddress;
            var nodeId = node->NodeId;
            if (nodeId == 0)
                continue;

            var rawSpan = node->NodeText.AsSpan();
            if (rawSpan.IsEmpty)
            {
                existing.Remove(nodeAddress);
                observed.Remove(nodeAddress);
                continue;
            }

            if (sameState
                && existing.TryGetValue(nodeAddress, out var currentEntry)
                && (rawSpan.SequenceEqual(currentEntry.OriginalBytes)
                    || rawSpan.SequenceEqual(currentEntry.AppliedBytes)))
            {
                observed[nodeAddress] = new NodeFingerprint(
                    SelectionLayoutPolicy.HashBytes(currentEntry.OriginalBytes),
                    currentEntry.OriginalBytes.Length);
                continue;
            }

            var rawHash = SelectionLayoutPolicy.HashBytes(rawSpan);
            var rawFingerprint = new NodeFingerprint(rawHash, rawSpan.Length);
            if (sameState
                && observed.TryGetValue(nodeAddress, out var previousFingerprint)
                && previousFingerprint == rawFingerprint
                && !existing.ContainsKey(nodeAddress))
            {
                // This node still holds the exact same bytes we already saw and left untouched.
                continue;
            }

            observed[nodeAddress] = rawFingerprint;

            var source = TalkHandler.ExtractPlainText(rawSpan);
            if (!ShouldTranslateText(isNativePageFallback, source))
            {
                existing.Remove(nodeAddress);
                continue;
            }

            if (isNativePageFallback && !loggedFallback)
            {
                loggedFallback = true;
                _log.Debug(
                    "Selection dialog {Addon} (page mode): untranslated text detected; falling back to store lookup.",
                    addonName);
            }

            if (!lookupContextReady)
            {
                ReadLookupContext(addonName, addon, store, scriptHints, out dialogCutscene, out selectorRowsByText);
                lookupContextReady = true;
            }

            if (traceNodes)
                _log.Debug("CutSceneSelectString node {NodeId}: {Text}", nodeId, source);

            var context = DialogContext(addonName, source, scriptHints.Count == 0);
            var learnedHint = AddDialogHints(scriptHints, context.ScriptKeys);
            learnedHint |= AddDialogHints(scriptHints, context.ScriptKeyHints);
            if (learnedHint)
            {
                _log.Debug(
                    "Selection dialog {Addon}: script hints now {Hints}.",
                    addonName, string.Join(", ", scriptHints));
            }

            if (context.CutsceneId == 0 && dialogCutscene != 0)
                context = context with { CutsceneId = dialogCutscene };
            if (scriptHints.Count > 0)
                context = context with { ScriptKeyHints = scriptHints };
            if (context.Row is null
                && selectorRowsByText is not null
                && selectorRowsByText.TryGetValue(MacroNormalizer.NormalizeKey(source), out var selectorRow))
            {
                context = context with { Row = selectorRow };
            }

            var trace = _failures?.Begin("selection", nameof(SelectionDialogHandler), source);
            if (context.Row is null && TryResolveNodeAddonRow(node->TextId, node->SheetType, out var nodeRow))
            {
                var match = store.VerifyRowText(nodeRow, source);
                if (match == RowTextMatch.Matched)
                {
                    context = context with { Row = nodeRow };
                    trace?.Step("selection.nodeTextId", "hit", $"Addon row {nodeRow.RowId}");
                }
                else
                {
                    trace?.Step(
                        "selection.nodeTextId",
                        match == RowTextMatch.Mismatch ? "mismatch" : "unavailable",
                        $"Addon row {nodeRow.RowId}");
                }
            }

            if (trace is not null)
            {
                trace.Input("addon", addonName);
                trace.Input("node", nodeId.ToString());
                if (node->TextId > 0)
                {
                    trace.Input("nodeTextId", node->TextId.ToString());
                    trace.Input("nodeSheetType", node->SheetType.ToString());
                }
                if (isNativePageFallback)
                    trace.Input("path", "native-page-fallback");
                if (context.Row is { } row)
                {
                    trace.Input("sheet", row.Sheet);
                    trace.Input("row", row.RowId.ToString());
                }

                if (context.ScriptKeys is { Count: > 0 } keys)
                    trace.Input("scriptKeys", string.Join(", ", keys));
            }

            if (!SelectionPromptText.TryTranslate(
                    store,
                    source,
                    context,
                    _evaluator,
                    out var chinese,
                    trace,
                    _configuration.Conversion,
                    _dataManager.Language))
            {
                trace?.Finish(FailureOutcome.Miss, "no-translation");

                // Drop a stale translation if this node moved on to an untranslated line.
                existing.Remove(nodeAddress);

                // Log once per node and text when debug logging is enabled; DescribeMiss re-runs
                // store lookups and template matching, so skip it completely when no sink listens.
                if (_log.IsEnabled
                    && (!_reportedMiss.TryGetValue(nodeAddress, out var reported)
                        || !string.Equals(reported, source, StringComparison.Ordinal)))
                {
                    _reportedMiss[nodeAddress] = source;

                    _log.Debug(
                        "Selection dialog {Addon} node {NodeId}: no translation for {Text} " +
                        "({Length} chars) — {Trace}",
                        addonName,
                        nodeId,
                        Excerpt(source),
                        source.Length,
                        DescribeMiss(store, source, context, _dataManager.Language));
                }

                continue;
            }

            var role = _nodeRoles.GetValueOrDefault(nodeAddress, SelectionNodeRole.Other);
            var fitted = FitPromptLines(node, source, chinese);
            var entry = CreateTranslation(node, role, rawSpan, fitted);
            if (entry is null)
            {
                trace?.Finish(FailureOutcome.Miss, "empty-translation");
                continue;
            }

            existing[nodeAddress] = entry;
            trace?.Finish(FailureOutcome.Hit);
            _log.Debug(
                isNativePageFallback
                    ? "Selection dialog {Addon} (page fallback) node {NodeId}: {Source} -> {Chinese}"
                    : "Selection dialog {Addon} node {NodeId}: {Source} -> {Chinese}",
                addonName, nodeId, source, fitted);
        }
    }

    private unsafe void ReadLookupContext(
        string addonName,
        AtkUnitBase* addon,
        TranslationStore store,
        List<string> scriptHints,
        out uint dialogCutscene,
        out Dictionary<string, DialogueRowId>? selectorRowsByText)
    {
        LogAtkValues(addonName, addon);

        // The live cutscene task is not always there when the options appear, but every option
        // comes from the same scene. One unambiguous option can name the scene for the rest.
        dialogCutscene = ReadDialogCutscene(store);
        if (dialogCutscene != 0)
        {
            _log.Debug(
                "Selection dialog {Addon}: using scene {Scene} from the dialog text.",
                addonName, dialogCutscene);
        }

        selectorRowsByText = ReadSelectorRowMap(addonName, addon, store, scriptHints);
    }

    private static void PruneMissingNodes<T>(Dictionary<nint, T> tracked, HashSet<nint> liveNodes)
    {
        if (tracked.Count == 0)
            return;

        List<nint>? stale = null;
        foreach (var address in tracked.Keys)
        {
            if (!liveNodes.Contains(address))
            {
                stale ??= [];
                stale.Add(address);
            }
        }

        if (stale is null)
            return;

        foreach (var address in stale)
            tracked.Remove(address);
    }

    /// <summary>
    /// Maps each unambiguous <see cref="EventHandlerSelector"/> option's English entry text to its
    /// exact sheet row id and adds every selector handler's <c>LuaKey</c> to the dialog's script
    /// hints. Verifies against live sheet text so filtered/shifted menus and
    /// <c>CustomTalk.SubOption</c> entries pair cleanly and never assign a neighbor's row ID.
    /// </summary>
    private unsafe Dictionary<string, DialogueRowId>? ReadSelectorRowMap(
        string addonName,
        AtkUnitBase* addon,
        TranslationStore store,
        List<string> scriptHints)
    {
        if (addonName is not ("SelectIconString" or "SelectString"))
            return null;

        var selectorOptions = _eventReader.ReadSelectionSelectorOptions(addon->Id);
        if (selectorOptions.Count == 0)
            return null;

        foreach (var option in selectorOptions)
        {
            if (option.LuaKey.Length > 0
                && !scriptHints.Contains(option.LuaKey, StringComparer.OrdinalIgnoreCase))
            {
                scriptHints.Add(option.LuaKey);
            }
        }

        PopupMenu* popup = addonName == "SelectIconString"
            ? &((AddonSelectIconString*)addon)->PopupMenu.PopupMenu
            : &((AddonSelectString*)addon)->PopupMenu.PopupMenu;

        if (popup is null || popup->EntryNames is null || popup->EntryCount <= 0)
            return null;

        var entryCount = ClampPopupEntryCount(popup->EntryCount);
        if (entryCount == 0)
            return null;

        var entryTexts = new string[entryCount];
        for (var i = 0; i < entryCount; i++)
        {
            var entryPtr = popup->EntryNames[i];
            entryTexts[i] = entryPtr.HasValue
                ? MemoryHelper.ReadSeStringAsString(out _, (nint)entryPtr.Value, 2048, false, string.Empty)
                : string.Empty;
        }

        return SelectionLayoutPolicy.BuildSelectorRowMap(selectorOptions, entryTexts, store.VerifyRowText);
    }

    internal static int ClampPopupEntryCount(int rawCount)
        => rawCount <= 0 ? 0 : Math.Min(rawCount, 256);

    private DialogueContext DialogContext(string addonName, string source, bool scanAllLuaTexts)
    {
        if (!_dialogContexts.TryGetValue(addonName, out var contexts))
        {
            contexts = new Dictionary<string, DialogueContext>(StringComparer.Ordinal);
            _dialogContexts[addonName] = contexts;
        }

        if (contexts.TryGetValue(source, out var context))
            return context;

        var targetAddress = _targetManager.Target?.Address ?? 0;
        context = _eventReader.ReadContext(
            source,
            targetAddress,
            includeHandlerHints: true,
            scanAllLuaTexts: scanAllLuaTexts);
        contexts[source] = context;
        return context;
    }

    private List<string> DialogScriptHints(string addonName)
    {
        if (!_dialogScriptHints.TryGetValue(addonName, out var hints))
        {
            hints = [];
            _dialogScriptHints[addonName] = hints;
        }

        return hints;
    }

    private static bool AddDialogHints(List<string> hints, IReadOnlyList<string>? keys)
    {
        if (keys is null)
            return false;

        var added = false;
        foreach (var key in keys)
        {
            if (key.Length == 0 || hints.Contains(key, StringComparer.OrdinalIgnoreCase))
                continue;

            hints.Add(key);
            added = true;
        }

        return added;
    }

    private unsafe uint ReadDialogCutscene(TranslationStore store)
    {
        var sources = new List<string>(_nodes.Count);

        foreach (var nodeAddress in _nodes)
        {
            var source = TalkHandler.ExtractPlainText(((AtkTextNode*)nodeAddress)->NodeText.AsSpan());
            if (!string.IsNullOrWhiteSpace(source))
                sources.Add(source);
        }

        return SelectionPromptText.DialogCutscene(store, sources);
    }

    private unsafe AtkUnitBase* GetAddon(string addonName)
        => _gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);

    /// <summary>
    /// Diagnostic dump of the addon's <c>AtkValues</c>, once per dialog when debug logging is on.
    /// </summary>
    private unsafe void LogAtkValues(string addonName, AtkUnitBase* addon)
    {
        if (!_log.IsEnabled || !_loggedAtkValues.Add(addonName))
            return;

        if (addon->AtkValues is null || addon->AtkValuesCount == 0)
        {
            _log.Debug("Selection dialog {Addon}: no AtkValues.", addonName);
            return;
        }

        var count = Math.Min((int)addon->AtkValuesCount, 16);
        var values = new StringBuilder(count * 12);
        for (var i = 0; i < count; i++)
        {
            if (i > 0)
                values.Append(", ");

            values.Append('[').Append(i).Append("] ").Append(addon->AtkValues[i].GetValueAsString());
        }

        _log.Debug(
            "Selection dialog {Addon}: {Count} AtkValues: {Values}",
            addonName, addon->AtkValuesCount, values);
    }

    /// <summary>
    /// Some dialogs keep their prompt and options in typed component fields, not
    /// in the normal node tree. Add those text nodes to the scan.
    /// </summary>
    private unsafe void CollectTypedTextNodes(string addonName, AtkUnitBase* addon)
    {
        switch (addonName)
        {
            case "SelectYesno":
            {
                var yesNo = (AddonSelectYesno*)addon;
                if (yesNo->PromptText is not null)
                    AddNode(yesNo->PromptText, SelectionNodeRole.Prompt);
                if (yesNo->AtkTextNode298 is not null)
                    AddNode(yesNo->AtkTextNode298, SelectionNodeRole.Prompt);

                AddButtonNode(yesNo->YesButton);
                AddButtonNode(yesNo->NoButton);
                AddButtonNode(yesNo->AtkComponentButton238);
                AddButtonNode(yesNo->AtkComponentButton260);
                AddButtonNode(yesNo->AtkComponentButton268);
                AddButtonNode(yesNo->AtkComponentButton270);
                if (yesNo->ConfirmCheckBox is not null)
                    AddButtonNode(&yesNo->ConfirmCheckBox->AtkComponentButton);
                if (yesNo->AtkComponentHoldButton278 is not null)
                    AddButtonNode(&yesNo->AtkComponentHoldButton278->AtkComponentButton);
                if (yesNo->AtkComponentHoldButton280 is not null)
                    AddButtonNode(&yesNo->AtkComponentHoldButton280->AtkComponentButton);
                if (yesNo->AtkComponentHoldButton288 is not null)
                    AddButtonNode(&yesNo->AtkComponentHoldButton288->AtkComponentButton);
                break;
            }

            case "DifficultySelectYesNo":
            {
                var diffYesNo = (AddonDifficultySelectYesNo*)addon;
                if (diffYesNo->PromptText is not null)
                    AddNode(diffYesNo->PromptText, SelectionNodeRole.Prompt);

                AddButtonNode(diffYesNo->ProceedButton);
                AddButtonNode(diffYesNo->LeaveButton);
                break;
            }

            case "SelectOk":
            {
                var selectOk = (AddonSelectOk*)addon;
                if (selectOk->PromptText is not null)
                    AddNode(selectOk->PromptText, SelectionNodeRole.Prompt);

                AddButtonNode(selectOk->OkButton);
                break;
            }

            case "SelectString":
                AddListNodes(((AddonSelectString*)addon)->PopupMenu.PopupMenu.List);
                break;

            case "SelectIconString":
                AddListNodes(((AddonSelectIconString*)addon)->PopupMenu.PopupMenu.List);
                break;

            case "CutSceneSelectString":
            {
                var cutScene = (AddonCutSceneSelectString*)addon;
                if (cutScene->TextLabel is not null && cutScene->TextLabel->AtkTextNode is not null)
                    AddNode(cutScene->TextLabel->AtkTextNode, SelectionNodeRole.Prompt);

                AddListNodes(cutScene->OptionList);
                break;
            }
        }
    }

    private unsafe void AddButtonNode(AtkComponentButton* button)
    {
        if (button is not null && button->ButtonTextNode is not null)
            AddNode(button->ButtonTextNode, SelectionNodeRole.Button);
    }

    private unsafe void AddListNodes(AtkComponentList* list)
        => CollectListNodesCore(list, _nodes, _nodeSet, _nodeRoles);

    internal static unsafe void CollectListNodesCore(
        AtkComponentList* list,
        List<nint> nodes,
        HashSet<nint> nodeSet,
        Dictionary<nint, SelectionNodeRole> nodeRoles)
    {
        if (list is null
            || list->ItemRendererList is null
            || list->ListLength <= 0
            || list->AllocatedItemRendererListLength <= 0)
        {
            return;
        }

        var count = Math.Min(Math.Min(list->ListLength, list->AllocatedItemRendererListLength), 256);
        for (var i = 0; i < count; i++)
        {
            var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
            if (renderer is not null && renderer->ButtonTextNode is not null)
                AddNodeCore(renderer->ButtonTextNode, SelectionNodeRole.ListItem, nodes, nodeSet, nodeRoles);
        }
    }

    private unsafe void AddNode(AtkTextNode* textNode, SelectionNodeRole role = SelectionNodeRole.Other)
        => AddNodeCore(textNode, role, _nodes, _nodeSet, _nodeRoles);

    private static unsafe void AddNodeCore(
        AtkTextNode* textNode,
        SelectionNodeRole role,
        List<nint> nodes,
        HashSet<nint> nodeSet,
        Dictionary<nint, SelectionNodeRole> nodeRoles)
    {
        var address = (nint)textNode;
        if (role != SelectionNodeRole.Other)
            nodeRoles.TryAdd(address, role);

        if (nodeSet.Add(address))
            nodes.Add(address);
    }

    private unsafe void CollectTextNodes(AtkResNode* node, int depth)
        => CollectTextNodesCore(node, depth, _nodes, _nodeSet, _visitedResNodes, _nodeRoles);

    internal static unsafe void CollectTextNodesCore(
        AtkResNode* node,
        int depth,
        List<nint> nodes,
        HashSet<nint> nodeSet,
        HashSet<nint> visitedResNodes,
        Dictionary<nint, SelectionNodeRole> nodeRoles)
    {
        if (node is null || depth > MaxTreeDepth)
            return;

        // Live FFXIV ULD widgets point Parent->ChildNode to the highest-id child and link
        // siblings backwards via PrevSiblingNode (while tests often link via NextSiblingNode).
        VisitSingleResNodeCore(node, depth, nodes, nodeSet, visitedResNodes, nodeRoles);

        var steps = 0;
        for (var current = node->PrevSiblingNode;
             current is not null && current != node && steps < 4096;
             current = current->PrevSiblingNode, steps++)
        {
            VisitSingleResNodeCore(current, depth, nodes, nodeSet, visitedResNodes, nodeRoles);
        }

        steps = 0;
        for (var current = node->NextSiblingNode;
             current is not null && current != node && steps < 4096;
             current = current->NextSiblingNode, steps++)
        {
            VisitSingleResNodeCore(current, depth, nodes, nodeSet, visitedResNodes, nodeRoles);
        }
    }

    private unsafe void VisitSingleResNode(AtkResNode* current, int depth)
        => VisitSingleResNodeCore(current, depth, _nodes, _nodeSet, _visitedResNodes, _nodeRoles);

    internal static unsafe void VisitSingleResNodeCore(
        AtkResNode* current,
        int depth,
        List<nint> nodes,
        HashSet<nint> nodeSet,
        HashSet<nint> visitedResNodes,
        Dictionary<nint, SelectionNodeRole> nodeRoles)
    {
        if (current is null || depth > MaxTreeDepth || !visitedResNodes.Add((nint)current))
            return;

        if (current->Type == NodeType.Text)
            AddNodeCore((AtkTextNode*)current, SelectionNodeRole.Other, nodes, nodeSet, nodeRoles);

        // Some addons, such as the SelectString popup, keep their entries in a
        // component's own node list or RootNode. Walk both as well as the normal child
        // tree so those entries are not missed.
        if ((ushort)current->Type >= 1000)
        {
            var componentNode = (AtkComponentNode*)current;
            var component = componentNode->Component;
            if (component is not null)
            {
                // Classify button/checkbox/radio-button/hold-button/list-item components before
                // walking their child node lists so untyped controls (such as DifficultySelectYesNo
                // radio buttons) receive Button/ListItem layout bounds rather than Other.
                if (DrawNodeSwapper.TryGetComponentType(component, out var componentType))
                {
                    var componentRole = SelectionLayoutPolicy.RoleForComponentType(componentType);
                    if (componentRole == SelectionNodeRole.Button
                        && ((AtkComponentButton*)component)->ButtonTextNode is not null)
                    {
                        AddNodeCore(((AtkComponentButton*)component)->ButtonTextNode, SelectionNodeRole.Button, nodes, nodeSet, nodeRoles);
                    }
                    else if (componentRole == SelectionNodeRole.ListItem
                             && ((AtkComponentListItemRenderer*)component)->ButtonTextNode is not null)
                    {
                        AddNodeCore(((AtkComponentListItemRenderer*)component)->ButtonTextNode, SelectionNodeRole.ListItem, nodes, nodeSet, nodeRoles);
                    }
                }

                if (component->UldManager.RootNode is not null)
                    CollectTextNodesCore(component->UldManager.RootNode, depth + 1, nodes, nodeSet, visitedResNodes, nodeRoles);

                if (component->UldManager.NodeList is not null)
                {
                    for (var i = 0; i < component->UldManager.NodeListCount; i++)
                        VisitSingleResNodeCore(component->UldManager.NodeList[i], depth + 1, nodes, nodeSet, visitedResNodes, nodeRoles);
                }
            }
        }

        if (current->ChildNode is not null)
            CollectTextNodesCore(current->ChildNode, depth + 1, nodes, nodeSet, visitedResNodes, nodeRoles);
    }

    internal static bool IsSelectionAddon(string addonName)
        => addonName is "SelectYesno"
            or "DifficultySelectYesNo"
            or "SelectString"
            or "SelectIconString"
            or "SelectOk"
            or "CutSceneSelectString";

    internal static bool IsNativePageFallback(Configuration configuration)
        => configuration.Enabled
           && !configuration.PageAllSheets
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.Selection) == DisplayMode.NativePage;

    internal static bool ShouldHandleAddon(Configuration configuration, string addonName)
    {
        if (!configuration.Enabled || !IsSelectionAddon(addonName))
            return false;

        var mode = NativeUiPolicy.ModeFor(configuration, TranslationSurface.Selection);
        if (mode == DisplayMode.InGameText)
            return configuration.IsSelectionDialogEnabled(addonName);

        return mode == DisplayMode.NativePage && !configuration.PageAllSheets;
    }

    internal static bool ShouldTranslateText(bool isNativePageFallback, string? text)
        => !isNativePageFallback
            ? !string.IsNullOrWhiteSpace(text)
            : NativePageFallbackText.NeedsFallback(text);

    private bool IsEnabled(string addonName)
        => ShouldHandleAddon(_configuration, addonName);

    /// <summary>
    /// Fast zero-allocation <c>PreDraw</c> sync: skips walking the node tree when the store is
    /// unchanged and every observed node (translated or known-miss) still holds the same bytes.
    /// Automatically re-translates if the store finishes loading, if options populate late, or if
    /// the user scrolls a list menu into new entries.
    /// </summary>
    private unsafe void SyncBeforeDraw(string addonName, AtkUnitBase* addon)
    {
        if (!IsEnabled(addonName))
            return;

        var store = _getStore();
        if (store is null)
        {
            // The index is still loading. Spending an attempt here would end the retries before
            // the store exists, and a dialog opened during a reload would stay English for its
            // whole life even though every line is in the data.
            if (_waitingForStore.Add(addonName))
                _log.Debug("Selection dialog {Addon}: the translation store is not ready yet; retrying.", addonName);

            return;
        }

        _waitingForStore.Remove(addonName);

        var addonAddress = (nint)addon;
        var isNativePageFallback = IsNativePageFallback(_configuration);
        if (!_states.TryGetValue(addonName, out var state)
            || state.AddonAddress != addonAddress
            || !ReferenceEquals(state.Store, store)
            || state.IsNativePageFallback != isNativePageFallback)
        {
            RestoreAfterDraw(addonName, addon);
            _states.Remove(addonName);
            Translate(addonName, addon);
            return;
        }

        // If no text nodes have been observed yet (for example CutSceneSelectString before it
        // fills its option list), keep trying for a short bounded window.
        if (state.Observed.Count == 0)
        {
            var attempts = _lateAttempts.GetValueOrDefault(addonName);
            if (attempts >= MaxLateAttempts)
                return;

            _lateAttempts[addonName] = attempts + 1;
            Translate(addonName, addon);
            return;
        }

        // Check whether any observed node's text changed (including list scrolling on a
        // previously missed slot) or a list renderer gained a new node pointer.
        if (HasObservedNodeChanged(addonName, addon, state))
        {
            Translate(addonName, addon);
            return;
        }
    }

    internal static unsafe bool HasObservedNodeChanged(string addonName, AtkUnitBase* addon, DialogState state)
    {
        foreach (var (address, expected) in state.Observed)
        {
            var node = (AtkTextNode*)address;
            if (node is null || node->AtkResNode.Type != NodeType.Text)
                continue;

            var current = node->NodeText.AsSpan();
            if (state.Translations.TryGetValue(address, out var entry)
                && current.SequenceEqual(entry.AppliedBytes))
            {
                continue;
            }

            if (current.Length != expected.Length
                || SelectionLayoutPolicy.HashBytes(current) != expected.Hash)
            {
                return true;
            }
        }

        AtkComponentList* list = addonName switch
        {
            "SelectString" => ((AddonSelectString*)addon)->PopupMenu.PopupMenu.List,
            "SelectIconString" => ((AddonSelectIconString*)addon)->PopupMenu.PopupMenu.List,
            "CutSceneSelectString" => ((AddonCutSceneSelectString*)addon)->OptionList,
            _ => null,
        };

        return HasUntrackedListNode(list, state);
    }

    internal static unsafe bool HasUntrackedListNode(AtkComponentList* list, DialogState state)
    {
        if (list is null
            || list->ItemRendererList is null
            || list->ListLength <= 0
            || list->AllocatedItemRendererListLength <= 0)
        {
            return false;
        }

        var count = Math.Min(Math.Min(list->ListLength, list->AllocatedItemRendererListLength), 256);
        for (var i = 0; i < count; i++)
        {
            var renderer = list->ItemRendererList[i].AtkComponentListItemRenderer;
            if (renderer is null || renderer->ButtonTextNode is null)
                continue;

            var node = renderer->ButtonTextNode;
            var span = node->NodeText.AsSpan();
            if (span.IsEmpty)
                continue;

            if (!state.Observed.ContainsKey((nint)node))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Which lookup step failed, for a prompt that stayed English. Each step is re-run on its own
    /// so the log says whether the label, the dialogue text, the template, or the resolve after the
    /// template is the one that gave up.
    /// </summary>
    private static string DescribeMiss(
        TranslationStore store,
        string text,
        DialogueContext context,
        ClientLanguage clientLanguage = ClientLanguage.English)
    {
        var plain = MacroNormalizer.CleanForDisplay(text);

        var label = store.TryGetAddonLabel(plain, out _);
        var dialogue = store.TryGetDialogue(text, in context, out _);
        var entity = store.TryGetSelectionEntityName(plain, out _);

        var matchedTemplates = 0;
        var firstCaptureCount = 0;
        var firstRawLength = 0;
        var resolvedLength = 0;
        var resolvedOk = store.TryResolveAddonText(
            plain,
            (addonText, captures, indices, _) =>
            {
                if (matchedTemplates == 0)
                {
                    firstCaptureCount = captures.Length;
                    firstRawLength = addonText.Length;
                }

                matchedTemplates++;
                var candidate = SelectionPromptText.ResolveAddonText(
                    addonText, plain, captures, store, indices, clientLanguage: clientLanguage);
                if (candidate.Length == 0)
                    return null;

                resolvedLength = candidate.Length;
                return candidate;
            },
            out _);

        if (matchedTemplates == 0)
        {
            return $"label {label}, dialogue {dialogue}, entity {entity}, template false, " +
                   $"{store.AddonTemplateCount:N0} templates, row like this: {store.HasAddonPromptLike(text)}";
        }

        return $"template true ({matchedTemplates} matched, {firstCaptureCount} captures, {firstRawLength} chars), " +
               $"resolved {(resolvedOk ? resolvedLength : 0)} chars";
    }

    /// <summary>
    /// The text on one line, long enough to compare with the sheet. The game wraps a prompt with
    /// line breaks, so the whole text is flattened rather than cut at the first break.
    /// </summary>
    private static string Excerpt(string text)
    {
        var flat = string.Join(' ', text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= 200 ? flat : flat[..200] + "…";
    }

    private static unsafe NodeTranslation? CreateTranslation(
        AtkTextNode* node,
        SelectionNodeRole role,
        ReadOnlySpan<byte> originalBytes,
        string chinese)
        => CreateTranslationCore(
            node,
            role,
            originalBytes,
            chinese,
            static (n, utf8) => n->SetText(utf8),
            static n => n->ResizeNodeForCurrentText());

    internal static unsafe NodeTranslation? CreateTranslationCore(
        AtkTextNode* node,
        SelectionNodeRole role,
        ReadOnlySpan<byte> originalBytes,
        string chinese,
        SetNodeTextDelegate setText,
        ResizeNodeDelegate resizeNode)
    {
        if (string.IsNullOrWhiteSpace(chinese))
            return null;

        var originalWidth = node->Width;
        var originalHeight = node->Height;

        var originalUtf8 = new byte[originalBytes.Length + 1];
        originalBytes.CopyTo(originalUtf8);

        var chineseByteCount = Encoding.UTF8.GetByteCount(chinese);
        var chineseUtf8 = new byte[chineseByteCount + 1];
        Encoding.UTF8.GetBytes(chinese, chineseUtf8);

        setText(node, chineseUtf8);
        resizeNode(node);
        var (fittedWidth, fittedHeight) = SelectionLayoutPolicy.ComputeFittedBounds(
            role,
            originalWidth,
            originalHeight,
            node->Width,
            node->Height);

        // Set fitted dimensions before capturing post-SetText AppliedUtf8 so WordWrap
        // wraps against FittedWidth and matches ApplyForDraw byte-for-byte.
        node->Width = fittedWidth;
        node->Height = fittedHeight;
        setText(node, chineseUtf8);
        var appliedUtf8 = SeStringNodeText.CopyNullTerminated(node->NodeText.AsSpan());

        DrawNodeSwapper.RestoreOriginalTextWithoutRewrap(
            node,
            originalUtf8,
            node->TextFlags,
            originalWidth,
            originalHeight,
            setText);

        return new NodeTranslation(originalUtf8, chineseUtf8, appliedUtf8, originalWidth, originalHeight, fittedWidth, fittedHeight);
    }

    private unsafe void ApplyForDraw(string addonName, AtkUnitBase* addon, bool allowRetranslate = true)
    {
        if (!IsEnabled(addonName)
            || !_states.TryGetValue(addonName, out var state)
            || state.AddonAddress != (nint)addon)
        {
            return;
        }

        var changed = ApplyStateEntriesCore(state, static (n, utf8) => n->SetText(utf8));
        if (changed && allowRetranslate)
        {
            // Restore already-swapped nodes to English before re-scanning so ReadDialogCutscene
            // and node reads never inspect half-swapped Chinese text.
            RestoreAfterDraw(addonName, addon);
            Translate(addonName, addon);
            ApplyForDraw(addonName, addon, allowRetranslate: false);
        }
    }

    internal static unsafe bool ApplyStateEntriesCore(DialogState state, SetNodeTextDelegate setText)
    {
        var changed = false;
        foreach (var (address, entry) in state.Translations)
        {
            var node = (AtkTextNode*)address;
            if (node is null || node->AtkResNode.Type != NodeType.Text)
                continue;

            var current = node->NodeText.AsSpan();
            if (current.SequenceEqual(entry.AppliedBytes))
                continue;

            if (!current.SequenceEqual(entry.OriginalBytes))
            {
                changed = true;
                continue;
            }

            node->Width = entry.FittedWidth;
            node->Height = entry.FittedHeight;
            setText(node, entry.ChineseUtf8);
            var postSpan = node->NodeText.AsSpan();
            if (!postSpan.SequenceEqual(entry.AppliedBytes))
                entry.AppliedUtf8 = SeStringNodeText.CopyNullTerminated(postSpan);
            node->Width = entry.FittedWidth;
            node->Height = entry.FittedHeight;
        }

        return changed;
    }

    private unsafe void RestoreAfterDraw(string addonName, AtkUnitBase* liveAddon = null)
    {
        if (!_states.TryGetValue(addonName, out var state))
            return;

        if (!RestoreStateForLiveAddonCore(state, liveAddon, static (n, utf8) => n->SetText(utf8)))
        {
            // The addon is absent or was recreated at a new address; drop stale node pointers.
            _states.Remove(addonName);
        }
    }

    internal static unsafe bool RestoreStateForLiveAddonCore(
        DialogState state,
        AtkUnitBase* liveAddon,
        SetNodeTextDelegate setText)
    {
        if (liveAddon is null || state.AddonAddress != (nint)liveAddon)
            return false;

        foreach (var (address, entry) in state.Translations)
        {
            var node = (AtkTextNode*)address;
            if (node is null
                || node->AtkResNode.Type != NodeType.Text
                || !node->NodeText.AsSpan().SequenceEqual(entry.AppliedBytes))
            {
                continue;
            }

            // Restore the original box size and temporarily clear WordWrap/Ellipsis so FFXIV
            // does not re-wrap already-wrapped English text and insert extra \r breaks.
            DrawNodeSwapper.RestoreOriginalTextWithoutRewrap(
                node,
                entry.OriginalUtf8,
                node->TextFlags,
                entry.OriginalWidth,
                entry.OriginalHeight,
                setText);
        }

        return true;
    }

    private unsafe void ClearTracked(string addonName)
    {
        _lateAttempts.Remove(addonName);
        RestoreAfterDraw(addonName, GetAddon(addonName));
        _states.Remove(addonName);
    }

    internal readonly record struct NodeFingerprint(ulong Hash, int Length);

    internal sealed class DialogState(nint addonAddress)
    {
        public nint AddonAddress { get; } = addonAddress;
        public TranslationStore? Store { get; set; }
        public bool IsNativePageFallback { get; set; }
        public Dictionary<nint, NodeTranslation> Translations { get; } = [];
        public Dictionary<nint, NodeFingerprint> Observed { get; } = [];
    }

    internal sealed record NodeTranslation(
        byte[] OriginalUtf8,
        byte[] ChineseUtf8,
        byte[] AppliedUtf8,
        ushort OriginalWidth,
        ushort OriginalHeight,
        ushort FittedWidth,
        ushort FittedHeight)
    {
        public byte[] AppliedUtf8 { get; set; } = AppliedUtf8;

        public ReadOnlySpan<byte> OriginalBytes => OriginalUtf8.AsSpan(0, OriginalUtf8.Length - 1);

        public ReadOnlySpan<byte> AppliedBytes => AppliedUtf8.AsSpan(0, AppliedUtf8.Length - 1);
    }

    private static unsafe string FitPromptLines(AtkTextNode* node, string source, string chinese)
        => SelectionPromptText.FitPromptLines(
            source,
            chinese,
            node->Width,
            node->Height,
            text => AtkTextMeasure.Measure(node, text));

    /// <summary>
    /// Puts the game's own text back into every dialog this handler has changed.
    /// Called when a setting turns the surface off, so an open dialog does not
    /// keep Chinese until it closes.
    /// </summary>
    public void RestoreAll()
    {
        if (_disposed)
            return;

        foreach (var addonName in AddonNames)
            ClearTracked(addonName);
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
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostDraw, addonName, _onAddonEvent);
            ClearTracked(addonName);
        }
    }
}
