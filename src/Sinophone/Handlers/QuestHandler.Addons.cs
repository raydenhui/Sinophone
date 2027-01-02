using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.NativeUi;


namespace Sinophone.Handlers;

public sealed unsafe partial class QuestHandler
{
    internal static bool TranslateToDoListCore(
        DrawNodeSwapper swapper,
        AddonToDoList* addon,
        ReadOnlySpan<uint> trackedQuestIds,
        ReadOnlySpan<uint> trackedLeveIds,
        IReadOnlyDictionary<string, uint>? trackedQuestIdByName,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        PluginLog? log = null)
        => TranslateToDoListCore(
            swapper,
            addon,
            trackedQuestIds,
            trackedLeveIds,
            trackedQuestIdByName,
            lookup,
            store,
            translateTitles,
            translateDetails,
            showEnglish,
            playerName,
            out _,
            log);

    internal static bool TranslateToDoListCore(
        DrawNodeSwapper swapper,
        AddonToDoList* addon,
        ReadOnlySpan<uint> trackedQuestIds,
        ReadOnlySpan<uint> trackedLeveIds,
        IReadOnlyDictionary<string, uint>? trackedQuestIdByName,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        out bool hasPendingScripts,
        PluginLog? log = null)
    {
        hasPendingScripts = false;
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(QuestTextPolicy.ToDoListAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        swapper.PruneToCollectedNodes(QuestTextPolicy.ToDoListAddon);

        var rightAligned = addon->RightAligned;
        var swappedAny = false;
        var loggedFitFailure = false;

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0;

            if (translateTitles
                && TryTranslateTitleText(
                    text,
                    trackedQuestIdByName,
                    trackedLeveIds,
                    lookup,
                    showEnglish,
                    out var translatedTitle))
            {
                var fitMode = QuestTextPolicy.ChooseToDoListFitMode(isTitle: true, isMultiLine, rightAligned);
                if (SwapQuestNode(swapper, QuestTextPolicy.ToDoListAddon, node, translatedTitle, fitMode, isDetail: false))
                    swappedAny = true;
                continue;
            }

            if (translateDetails)
            {
                var translatedDetailMatched = TryTranslateDetailBlock(
                    text,
                    trackedQuestIds,
                    trackedLeveIds,
                    lookup,
                    store,
                    playerName,
                    out var translatedDetail,
                    out var nodePending);
                hasPendingScripts |= nodePending;

                if (translatedDetailMatched)
                {
                    var fitMode = QuestTextPolicy.ChooseToDoListFitMode(isTitle: false, isMultiLine, rightAligned);
                    if (SwapQuestNode(swapper, QuestTextPolicy.ToDoListAddon, node, translatedDetail, fitMode, isDetail: true))
                    {
                        swappedAny = true;
                    }
                    else if (!loggedFitFailure)
                    {
                        loggedFitFailure = true;
                        LogDetailFitFailure(log, swapper, QuestTextPolicy.ToDoListAddon, node, fitMode, translatedDetail.Length);
                    }
                }
            }
        }

        return swappedAny;
    }

    internal static bool TranslateJournalCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        QuestLookup lookup,
        bool translateTitles,
        bool showEnglish,
        MapLookup? mapLookup = null,
        MenuLookup? menuLookup = null,
        TranslationStore? store = null)
        => TranslateQuestTitleListCore(
            swapper,
            QuestTextPolicy.JournalAddon,
            addon,
            lookup,
            translateTitles,
            showEnglish,
            mapLookup,
            menuLookup,
            store);

    private static bool TranslateQuestTitleListCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        QuestLookup lookup,
        bool translateTitles,
        bool showEnglish,
        MapLookup? mapLookup = null,
        MenuLookup? menuLookup = null,
        TranslationStore? store = null)
    {
        if (addon is null || !translateTitles)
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

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (QuestTextPolicy.TryTranslateWithAffixes(
                    text,
                    core =>
                    {
                        if (lookup.TryResolveQuestNameByEnglish(core, out var qCn, out var qId, out var matchedQuestEn))
                        {
                            var cleanEn = lookup.TryGetEnglishQuestName(qId, out var en)
                                ? QuestLookup.NormalizeKey(en)
                                : matchedQuestEn;
                            return QuestTextPolicy.FormatQuestTitle(qCn, cleanEn, showEnglish);
                        }

                        if (lookup.TryResolveLeveNameByEnglish(core, out var lCn, out var matchedLeveEn))
                            return QuestTextPolicy.FormatQuestTitle(lCn, matchedLeveEn, showEnglish);
                        if (lookup.TryResolveJournalLabel(core, out var labelCn))
                            return labelCn;
                        if (mapLookup is not null && mapLookup.TryResolvePlaceNameByEnglish(core, out var placeCn))
                            return placeCn;
                        if (QuestTextPolicy.TryResolveJournalChromeLabel(core, menuLookup, store, out var chromeCn))
                            return chromeCn;
                        return null;
                    },
                    out var translated)
                && SwapPreservingRowLayout(swapper, addonName, node, translated))
            {
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    internal static bool TranslateJournalDetailCore(
        DrawNodeSwapper swapper,
        AddonJournalDetail* addon,
        uint selectedQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        PluginLog? log = null,
        uint secondarySelectedQuestId = 0,
        MenuLookup? menuLookup = null,
        string swapperKey = QuestTextPolicy.JournalDetailAddon)
        => TranslateJournalDetailCore(
            swapper,
            addon,
            selectedQuestId,
            lookup,
            store,
            translateTitles,
            translateDetails,
            showEnglish,
            playerName,
            out _,
            log,
            secondarySelectedQuestId,
            menuLookup,
            swapperKey);

    internal static bool TranslateJournalDetailCore(
        DrawNodeSwapper swapper,
        AddonJournalDetail* addon,
        uint selectedQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        out bool hasPendingScripts,
        PluginLog? log = null,
        uint secondarySelectedQuestId = 0,
        MenuLookup? menuLookup = null,
        string swapperKey = QuestTextPolicy.JournalDetailAddon)
    {
        hasPendingScripts = false;
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(swapperKey, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        var titleNode = addon->DutyNameTextNode;
        if (titleNode is not null && titleNode->AtkResNode.Type == NodeType.Text)
            swapper.AddNode(titleNode);
        else
            titleNode = null;
        swapper.PruneToCollectedNodes(swapperKey);

        var titleText = ReadNodePlainText(titleNode);
        var titleTrimmed = titleText.Trim();
        Span<uint> questIdsBuffer = stackalloc uint[16];
        var resolvedQuestId = ResolveQuestCandidates(
            selectedQuestId,
            secondarySelectedQuestId,
            titleText,
            lookup,
            questIdsBuffer,
            out var questIdCount);
        var questIds = questIdsBuffer[..questIdCount];

        var swappedAny = false;
        var loggedFitFailure = false;

        if (translateTitles && IsNodeVisible(titleNode))
        {
            if (titleTrimmed.Length > 0
                && TryTranslateTitleForQuestId(titleText, resolvedQuestId, lookup, showEnglish, out var translatedTitle))
            {
                var titleFitMode = (titleNode->TextFlags & TextFlags.MultiLine) != 0
                    ? NodeFitMode.PreserveLayout
                    : NodeFitMode.GrowSingleLine;
                if (swapper.SwapUtf8(
                        swapperKey,
                        titleNode,
                        translatedTitle,
                        DrawNodeSwapper.ToNullTerminatedUtf8(translatedTitle),
                        titleFitMode,
                        maxWrapExtraHeight: 0))
                {
                    swappedAny = true;
                }
            }
        }

        if (!translateDetails)
            return swappedAny;

        HashSet<nint>? excludedButtons = null;
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AcceptMapButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->InitiateButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AbandonDeclineButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AtkComponentButton2C8, ref excludedButtons);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (node == titleNode || !IsNodeVisible(node))
                continue;

            if (excludedButtons is not null && excludedButtons.Contains(address))
            {
                var btnText = ReadNodePlainText(node);
                if (QuestTextPolicy.TryResolveJournalChromeLabel(btnText, menuLookup, store, out var btnCn)
                    && SwapPreservingRowLayout(swapper, swapperKey, node, btnCn))
                {
                    swappedAny = true;
                }

                // Never let button labels fall through to TryTranslateDetailBlock.
                continue;
            }

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var matched = TryTranslateDetailBlock(
                text,
                questIds,
                [],
                lookup,
                store,
                playerName,
                out var translatedDetail,
                out var nodePending);
            hasPendingScripts |= nodePending;

            if (matched)
            {
                // Keep maxWrapExtraHeight = 0 so AtkComponentJournalCanvas scroll/paragraph
                // container geometry is never altered; keep single-line persistent nodes off Ellipsis.
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.PreserveLayout;
                if (SwapQuestNode(
                        swapper,
                        swapperKey,
                        node,
                        translatedDetail,
                        fitMode,
                        isDetail: true))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDetailFitFailure(log, swapper, swapperKey, node, fitMode, translatedDetail.Length);
                }
            }
            else if (!nodePending
                     && QuestTextPolicy.TryResolveJournalChromeLabel(text, menuLookup, store, out var headingCn)
                     && SwapPreservingRowLayout(swapper, swapperKey, node, headingCn))
            {
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    internal static bool TranslateJournalAcceptCore(
        DrawNodeSwapper swapper,
        AddonJournalAccept* addon,
        uint activeQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        PluginLog? log = null)
        => TranslateJournalAcceptCore(
            swapper,
            addon,
            activeQuestId,
            lookup,
            store,
            translateTitles,
            translateDetails,
            showEnglish,
            playerName,
            out _,
            log);

    internal static bool TranslateJournalAcceptCore(
        DrawNodeSwapper swapper,
        AddonJournalAccept* addon,
        uint activeQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        out bool hasPendingScripts,
        PluginLog? log = null)
    {
        hasPendingScripts = false;
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(QuestTextPolicy.JournalAcceptAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        if (addon->QuestTitleText is not null)
            swapper.AddNode(addon->QuestTitleText);
        if (addon->JournalCanvasText is not null)
            swapper.AddNode(addon->JournalCanvasText);
        swapper.PruneToCollectedNodes(QuestTextPolicy.JournalAcceptAddon);

        var titleNode = addon->QuestTitleText;
        var canvasNode = addon->JournalCanvasText;

        var titleText = ReadNodePlainText(titleNode);
        Span<uint> questIdsBuffer = stackalloc uint[16];
        var resolvedQuestId = ResolveQuestCandidates(
            activeQuestId,
            secondaryQuestId: 0,
            titleText,
            lookup,
            questIdsBuffer,
            out var questIdCount);
        var questIds = questIdsBuffer[..questIdCount];

        var swappedAny = false;
        var loggedFitFailure = false;

        if (translateTitles && IsNodeVisible(titleNode))
        {
            if (!string.IsNullOrWhiteSpace(titleText)
                && TryTranslateTitleForQuestId(titleText, resolvedQuestId, lookup, showEnglish, out var translatedTitle))
            {
                if (swapper.SwapText(QuestTextPolicy.JournalAcceptAddon, titleNode, translatedTitle, NodeFitMode.FitColumnEllipsis))
                    swappedAny = true;
            }
        }

        if (!translateDetails)
            return swappedAny;

        HashSet<nint>? excludedButtons = null;
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AcceptButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->DeclineButton, ref excludedButtons);

        if (IsNodeVisible(canvasNode))
        {
            var canvasText = ReadNodePlainText(canvasNode);
            if (!string.IsNullOrWhiteSpace(canvasText))
            {
                var canvasMatched = TryTranslateDetailBlock(
                    canvasText,
                    questIds,
                    [],
                    lookup,
                    store,
                    playerName,
                    out var translatedCanvas,
                    out var canvasPending);
                hasPendingScripts |= canvasPending;

                if (canvasMatched)
                {
                    if (SwapQuestNode(swapper, QuestTextPolicy.JournalAcceptAddon, canvasNode, translatedCanvas, NodeFitMode.WrapMultiLine, isDetail: true))
                    {
                        swappedAny = true;
                    }
                    else if (!loggedFitFailure)
                    {
                        loggedFitFailure = true;
                        LogDetailFitFailure(log, swapper, QuestTextPolicy.JournalAcceptAddon, canvasNode, NodeFitMode.WrapMultiLine, translatedCanvas.Length);
                    }
                }
            }
        }

        swappedAny |= TranslateJournalDetailNodesCore(
            swapper,
            QuestTextPolicy.JournalAcceptAddon,
            nodes,
            titleNode,
            canvasNode,
            excludedButtons,
            questIds,
            lookup,
            store,
            playerName,
            ref hasPendingScripts,
            ref loggedFitFailure,
            log);

        return swappedAny;
    }

    internal static bool TranslateJournalResultCore(
        DrawNodeSwapper swapper,
        AddonJournalResult* addon,
        uint activeQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        PluginLog? log = null)
        => TranslateJournalResultCore(
            swapper,
            addon,
            activeQuestId,
            lookup,
            store,
            translateTitles,
            translateDetails,
            showEnglish,
            playerName,
            out _,
            log);

    internal static bool TranslateJournalResultCore(
        DrawNodeSwapper swapper,
        AddonJournalResult* addon,
        uint activeQuestId,
        QuestLookup lookup,
        TranslationStore? store,
        bool translateTitles,
        bool translateDetails,
        bool showEnglish,
        string? playerName,
        out bool hasPendingScripts,
        PluginLog? log = null)
    {
        hasPendingScripts = false;
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(QuestTextPolicy.JournalResultAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);
        if (addon->AtkTextNode250 is not null)
            swapper.AddNode(addon->AtkTextNode250);
        if (addon->AtkTextNode258 is not null)
            swapper.AddNode(addon->AtkTextNode258);
        swapper.PruneToCollectedNodes(QuestTextPolicy.JournalResultAddon);

        var primaryNode = addon->AtkTextNode250;
        var secondaryNode = addon->AtkTextNode258;

        Span<uint> questIdsBuffer = stackalloc uint[16];
        var resolvedQuestId = ResolveResultQuestCandidates(
            primaryNode,
            secondaryNode,
            activeQuestId,
            lookup,
            questIdsBuffer,
            out var questIdCount);
        var questIds = questIdsBuffer[..questIdCount];

        var swappedAny = false;
        var loggedFitFailure = false;
        AtkTextNode* translatedTitleNode = null;

        if (translateTitles)
        {
            if (TrySwapResultTitleNode(swapper, primaryNode, resolvedQuestId, lookup, showEnglish))
            {
                translatedTitleNode = primaryNode;
                swappedAny = true;
            }
            else if (TrySwapResultTitleNode(swapper, secondaryNode, resolvedQuestId, lookup, showEnglish))
            {
                translatedTitleNode = secondaryNode;
                swappedAny = true;
            }
        }

        if (!translateDetails)
            return swappedAny;

        HashSet<nint>? excludedButtons = null;
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->CompleteButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->DeclineButton, ref excludedButtons);

        // Only translate matched quest-detail summary text; never touch reward item names or
        // Complete/Decline buttons (and PostDraw restores every swapped node back to English).
        swappedAny |= TranslateJournalDetailNodesCore(
            swapper,
            QuestTextPolicy.JournalResultAddon,
            nodes,
            translatedTitleNode,
            skipNode2: null,
            excludedButtons,
            questIds,
            lookup,
            store,
            playerName,
            ref hasPendingScripts,
            ref loggedFitFailure,
            log);

        return swappedAny;
    }

    /// <summary>
    /// Translates the Main Scenario Guide (<c>ScenarioTree</c>) HUD using authoritative
    /// <c>AgentScenarioTree</c> MSQ/job quest IDs first, then English title fallback, while
    /// preserving persistent HUD layout (never forcing <c>TextFlags.Ellipsis</c>).
    /// </summary>
    internal static bool TranslateScenarioTreeCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        ReadOnlySpan<uint> scenarioQuestIds,
        QuestLookup lookup,
        bool translateTitles,
        bool showEnglish)
    {
        if (addon is null || !translateTitles)
            return false;

        swapper.BindAddon(QuestTextPolicy.ScenarioTreeAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.PruneToCollectedNodes(QuestTextPolicy.ScenarioTreeAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryTranslateTitleForCandidateIds(text, scenarioQuestIds, lookup, showEnglish, out var translated)
                && SwapPreservingRowLayout(swapper, QuestTextPolicy.ScenarioTreeAddon, node, translated))
            {
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates Recommendations (<c>RecommendList</c>) quest/leve titles and journal section
    /// labels while preserving persistent list row layout.
    /// </summary>
    internal static bool TranslateRecommendListCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        QuestLookup lookup,
        bool translateTitles,
        bool showEnglish)
        => TranslateQuestTitleListCore(swapper, QuestTextPolicy.RecommendListAddon, addon, lookup, translateTitles, showEnglish);

    private static bool TryTranslateTitleForCandidateIds(
        string nodeText,
        ReadOnlySpan<uint> candidateQuestIds,
        QuestLookup lookup,
        bool showEnglish,
        out string translated)
    {
        var trimmed = nodeText.Trim();
        var (prefix, core, suffix) = QuestTextPolicy.SplitAffixes(nodeText);
        var normalizedTrimmed = QuestLookup.NormalizeKey(trimmed);
        var normalizedCore = QuestLookup.NormalizeKey(core);

        for (var i = 0; i < candidateQuestIds.Length; i++)
        {
            var questRowId = QuestLookup.NormalizeQuestRowId(candidateQuestIds[i]);
            if (questRowId == 0
                || !lookup.TryResolveQuestNameById(questRowId, out var idChinese)
                || !lookup.TryGetEnglishQuestName(questRowId, out var expectedEn))
            {
                continue;
            }

            var normalizedExpected = QuestLookup.NormalizeKey(expectedEn);
            if (normalizedExpected.Length == 0)
                continue;

            if (MatchesNormalizedSingle(trimmed, normalizedTrimmed, normalizedExpected))
            {
                translated = QuestTextPolicy.FormatQuestTitle(idChinese, normalizedExpected, showEnglish);
                return true;
            }

            if (normalizedCore.Length > 0 && MatchesNormalizedSingle(core, normalizedCore, normalizedExpected))
            {
                translated = string.Concat(prefix, QuestTextPolicy.FormatQuestTitle(idChinese, normalizedExpected, showEnglish), suffix);
                return true;
            }
        }

        return QuestTextPolicy.TryTranslateWithAffixes(
            nodeText,
            c =>
            {
                if (lookup.TryResolveQuestNameByEnglish(c, out var qCn, out var qId, out var matchedQuestEn))
                {
                    var cleanEn = lookup.TryGetEnglishQuestName(qId, out var en)
                        ? QuestLookup.NormalizeKey(en)
                        : matchedQuestEn;
                    return QuestTextPolicy.FormatQuestTitle(qCn, cleanEn, showEnglish);
                }

                if (lookup.TryResolveLeveNameByEnglish(c, out var lCn, out var matchedLeveEn))
                    return QuestTextPolicy.FormatQuestTitle(lCn, matchedLeveEn, showEnglish);

                if (lookup.TryResolveJournalLabel(c, out var labelCn))
                    return labelCn;

                return null;
            },
            out translated);
    }

    private static int ReadScenarioTreeQuestIds(Span<uint> destination)
    {
        var count = 0;
        var agent = AgentScenarioTree.Instance();
        if (agent is null || agent->Data is null)
            return 0;

        var data = agent->Data;
        foreach (var rawId in data->MainScenarioQuestIds)
            AppendUniqueQuestId(destination, ref count, QuestLookup.NormalizeQuestRowId(rawId));

        foreach (var rawId in data->JobQuestIds)
            AppendUniqueQuestId(destination, ref count, QuestLookup.NormalizeQuestRowId(rawId));

        return count;
    }

    private static ulong ComputeScenarioTreeSignature()
    {
        var hash = AtkHash.OffsetBasis;
        var agent = AgentScenarioTree.Instance();
        if (agent is null || agent->Data is null)
            return hash;

        var data = agent->Data;
        hash = AtkHash.MixUInt(hash, data->DisplayMode);
        hash = AtkHash.MixUInt(hash, data->ScenarioTreeTipsId);
        hash = AtkHash.MixUInt(hash, data->MSQPathIndex);

        foreach (var id in data->MainScenarioQuestIds)
            hash = AtkHash.MixUInt(hash, id);

        foreach (var id in data->JobQuestIds)
            hash = AtkHash.MixUInt(hash, id);

        return hash;
    }

    private static uint ResolveQuestCandidates(
        uint primaryQuestId,
        uint secondaryQuestId,
        string titleText,
        QuestLookup lookup,
        Span<uint> destination,
        out int candidateCount)
    {
        candidateCount = 0;
        var primary = QuestLookup.NormalizeQuestRowId(primaryQuestId);
        var secondary = QuestLookup.NormalizeQuestRowId(secondaryQuestId);

        var normalizedTitle = QuestLookup.NormalizeKey(titleText);
        var titleCore = string.Empty;
        var normalizedTitleCore = string.Empty;
        if (normalizedTitle.Length > 0)
        {
            (_, titleCore, _) = QuestTextPolicy.SplitAffixes(titleText);
            normalizedTitleCore = QuestLookup.NormalizeKey(titleCore);
        }

        if (IsAuthoritativeCandidate(primary, titleText, titleCore, normalizedTitle, normalizedTitleCore, lookup))
        {
            AppendUniqueQuestId(destination, ref candidateCount, primary);
            return primary;
        }

        if (secondary != 0
            && secondary != primary
            && IsAuthoritativeCandidate(secondary, titleText, titleCore, normalizedTitle, normalizedTitleCore, lookup))
        {
            AppendUniqueQuestId(destination, ref candidateCount, secondary);
            return secondary;
        }

        if (normalizedTitle.Length > 0)
        {
            var matchedByTitle = lookup.GetQuestIdsByTitle(titleText, destination);
            if (matchedByTitle == 0 && titleCore.Length > 0)
                matchedByTitle = lookup.GetQuestIdsByTitle(titleCore, destination);
            candidateCount = matchedByTitle;
        }

        AppendUniqueQuestId(destination, ref candidateCount, primary);
        AppendUniqueQuestId(destination, ref candidateCount, secondary);
        return candidateCount > 0 ? destination[0] : 0;
    }

    private static uint ResolveResultQuestCandidates(
        AtkTextNode* primaryNode,
        AtkTextNode* secondaryNode,
        uint activeQuestId,
        QuestLookup lookup,
        Span<uint> destination,
        out int candidateCount)
    {
        candidateCount = 0;
        var normalizedActive = QuestLookup.NormalizeQuestRowId(activeQuestId);
        var primaryText = IsNodeVisible(primaryNode) ? ReadNodePlainText(primaryNode) : string.Empty;
        var secondaryText = IsNodeVisible(secondaryNode) ? ReadNodePlainText(secondaryNode) : string.Empty;

        // If authoritative EventFramework activeQuestId matches either displayed title node, keep it
        // intact so duplicate-English-name quests always load the active quest's own script.
        if (normalizedActive != 0 && MatchesCandidateQuestTitle(normalizedActive, primaryText, secondaryText, lookup))
        {
            AppendUniqueQuestId(destination, ref candidateCount, normalizedActive);
            return normalizedActive;
        }

        var count = GetQuestIdsFromTitle(primaryText, lookup, destination);
        if (count == 0)
            count = GetQuestIdsFromTitle(secondaryText, lookup, destination);
        candidateCount = count;

        AppendUniqueQuestId(destination, ref candidateCount, normalizedActive);
        return candidateCount > 0 ? destination[0] : 0;
    }

    private static bool IsAuthoritativeCandidate(
        uint normalizedQuestId,
        string rawTitle,
        string rawCore,
        string normalizedTitle,
        string normalizedTitleCore,
        QuestLookup lookup)
    {
        if (normalizedQuestId == 0)
            return false;

        if (normalizedTitle.Length == 0)
            return true;

        var hasEnglish = lookup.TryGetEnglishQuestName(normalizedQuestId, out var expectedEn);
        if (hasEnglish && MatchesNormalizedTitle(rawTitle, rawCore, normalizedTitle, normalizedTitleCore, expectedEn))
            return true;

        var hasChinese = lookup.TryResolveQuestNameById(normalizedQuestId, out var expectedCn);
        if (hasChinese && MatchesNormalizedTitle(rawTitle, rawCore, normalizedTitle, normalizedTitleCore, expectedCn))
            return true;

        if (hasEnglish && hasChinese)
        {
            var expectedBilingual = QuestTextPolicy.FormatQuestTitle(expectedCn, expectedEn, showEnglish: true);
            if (MatchesNormalizedTitle(rawTitle, rawCore, normalizedTitle, normalizedTitleCore, expectedBilingual))
                return true;
        }

        return !hasEnglish && !hasChinese;
    }

    private static bool MatchesCandidateQuestTitle(
        uint normalizedQuestId,
        string primaryText,
        string secondaryText,
        QuestLookup lookup)
    {
        var hasEnglish = lookup.TryGetEnglishQuestName(normalizedQuestId, out var expectedEn);
        if (hasEnglish && (MatchesTitle(primaryText, expectedEn) || MatchesTitle(secondaryText, expectedEn)))
            return true;

        var hasChinese = lookup.TryResolveQuestNameById(normalizedQuestId, out var expectedCn);
        if (hasChinese && (MatchesTitle(primaryText, expectedCn) || MatchesTitle(secondaryText, expectedCn)))
            return true;

        if (hasEnglish && hasChinese)
        {
            var expectedBilingual = QuestTextPolicy.FormatQuestTitle(expectedCn, expectedEn, showEnglish: true);
            if (MatchesTitle(primaryText, expectedBilingual) || MatchesTitle(secondaryText, expectedBilingual))
                return true;
        }

        return false;
    }

    private static bool MatchesTitle(string nodeText, string expectedTitle)
    {
        var normalizedNode = QuestLookup.NormalizeKey(nodeText);
        if (normalizedNode.Length == 0)
            return false;

        var (_, core, _) = QuestTextPolicy.SplitAffixes(nodeText);
        return MatchesNormalizedTitle(nodeText, core, normalizedNode, QuestLookup.NormalizeKey(core), expectedTitle);
    }

    private static bool MatchesNormalizedTitle(
        string rawTitle,
        string rawCore,
        string normalizedTitle,
        string normalizedCore,
        string expectedTitle)
    {
        var normalizedExpected = QuestLookup.NormalizeKey(expectedTitle);
        if (normalizedExpected.Length == 0)
            return false;

        if (string.Equals(normalizedTitle, normalizedExpected, StringComparison.OrdinalIgnoreCase)
            || (normalizedCore.Length > 0
                && string.Equals(normalizedCore, normalizedExpected, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawTitle, normalizedTitle, out var softTitle)
            && string.Equals(softTitle, normalizedExpected, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalizedCore.Length > 0
               && WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawCore, normalizedCore, out var softCore)
               && string.Equals(softCore, normalizedExpected, StringComparison.OrdinalIgnoreCase);
    }

    private static int GetQuestIdsFromTitle(string nodeText, QuestLookup lookup, Span<uint> destination)
    {
        if (string.IsNullOrWhiteSpace(nodeText))
            return 0;

        var count = lookup.GetQuestIdsByTitle(nodeText, destination);
        if (count > 0)
            return count;

        var (_, core, _) = QuestTextPolicy.SplitAffixes(nodeText);
        return core.Length > 0 ? lookup.GetQuestIdsByTitle(core, destination) : 0;
    }

    private static void AppendUniqueQuestId(Span<uint> destination, ref int count, uint questRowId)
    {
        if (questRowId == 0 || count >= destination.Length)
            return;

        for (var i = 0; i < count; i++)
        {
            if (destination[i] == questRowId)
                return;
        }

        destination[count++] = questRowId;
    }

    private static bool TrySwapResultTitleNode(
        DrawNodeSwapper swapper,
        AtkTextNode* node,
        uint resolvedQuestId,
        QuestLookup lookup,
        bool showEnglish)
    {
        if (!IsNodeVisible(node))
            return false;

        var text = ReadNodePlainText(node);
        if (string.IsNullOrWhiteSpace(text))
            return false;

        if (!TryTranslateTitleForQuestId(text, resolvedQuestId, lookup, showEnglish, out var translated))
            return false;

        return swapper.SwapText(QuestTextPolicy.JournalResultAddon, node, translated, NodeFitMode.FitColumnEllipsis);
    }

    private static bool TryTranslateTitleForQuestId(
        string nodeText,
        uint questRowId,
        QuestLookup lookup,
        bool showEnglish,
        out string translated)
    {
        if (questRowId != 0 && lookup.TryResolveQuestNameById(questRowId, out var idChinese))
        {
            var (prefix, core, suffix) = QuestTextPolicy.SplitAffixes(nodeText);
            var trimmed = nodeText.Trim();
            var normalizedTrimmed = QuestLookup.NormalizeKey(trimmed);
            var normalizedCore = QuestLookup.NormalizeKey(core);
            if (lookup.TryGetEnglishQuestName(questRowId, out var expectedEn))
            {
                var normalizedExpected = QuestLookup.NormalizeKey(expectedEn);
                if (MatchesNormalizedSingle(trimmed, normalizedTrimmed, normalizedExpected))
                {
                    translated = QuestTextPolicy.FormatQuestTitle(idChinese, normalizedExpected, showEnglish);
                    return true;
                }

                if (normalizedCore.Length > 0 && MatchesNormalizedSingle(core, normalizedCore, normalizedExpected))
                {
                    translated = string.Concat(prefix, QuestTextPolicy.FormatQuestTitle(idChinese, normalizedExpected, showEnglish), suffix);
                    return true;
                }
            }
            else if (core.Length > 0 && !string.Equals(core, trimmed, StringComparison.Ordinal))
            {
                translated = string.Concat(prefix, QuestTextPolicy.FormatQuestTitle(idChinese, QuestLookup.NormalizeKey(core), showEnglish), suffix);
                return true;
            }
            else
            {
                translated = QuestTextPolicy.FormatQuestTitle(idChinese, QuestLookup.NormalizeKey(trimmed), showEnglish);
                return true;
            }
        }

        return QuestTextPolicy.TryTranslateWithAffixes(
            nodeText,
            core =>
            {
                if (lookup.TryResolveQuestNameByEnglish(core, out var qCn, out var qId, out var matchedQuestEn))
                {
                    var cleanEn = lookup.TryGetEnglishQuestName(qId, out var en)
                        ? QuestLookup.NormalizeKey(en)
                        : matchedQuestEn;
                    return QuestTextPolicy.FormatQuestTitle(qCn, cleanEn, showEnglish);
                }

                if (lookup.TryResolveLeveNameByEnglish(core, out var lCn, out var matchedLeveEn))
                    return QuestTextPolicy.FormatQuestTitle(lCn, matchedLeveEn, showEnglish);
                return null;
            },
            out translated);
    }

    private ref struct TitleTranslateState
    {
        public IReadOnlyDictionary<string, uint>? TrackedQuestIdByName;
        public ReadOnlySpan<uint> TrackedLeveIds;
        public QuestLookup Lookup;
        public bool ShowEnglish;
    }

    private ref struct DetailTranslateState
    {
        public ReadOnlySpan<uint> CandidateQuestRowIds;
        public ReadOnlySpan<uint> CandidateLeveIds;
        public QuestLookup Lookup;
        public TranslationStore? Store;
        public string? PlayerName;
        public bool AnyPending;
    }

    private static bool TryTranslateTitleText(
        string text,
        IReadOnlyDictionary<string, uint>? trackedQuestIdByName,
        ReadOnlySpan<uint> trackedLeveIds,
        QuestLookup lookup,
        bool showEnglish,
        out string translated)
    {
        var state = new TitleTranslateState
        {
            TrackedQuestIdByName = trackedQuestIdByName,
            TrackedLeveIds = trackedLeveIds,
            Lookup = lookup,
            ShowEnglish = showEnglish,
        };
        return QuestTextPolicy.TryTranslateWithAffixes(
            text,
            ref state,
            static (ref s, core) => ResolveTitleCore(ref s, core),
            out translated);
    }

    private static string? ResolveTitleCore(ref TitleTranslateState state, string core)
    {
        var lookup = state.Lookup;
        if (state.TrackedQuestIdByName is not null
            && TryGetTrackedQuestId(state.TrackedQuestIdByName, core, out var trackedId, out var trackedKey)
            && lookup.TryResolveQuestNameById(trackedId, out var trackedCn))
        {
            var cleanEn = lookup.TryGetEnglishQuestName(trackedId, out var trackedEn)
                ? QuestLookup.NormalizeKey(trackedEn)
                : trackedKey;
            return QuestTextPolicy.FormatQuestTitle(trackedCn, cleanEn, state.ShowEnglish);
        }

        if (lookup.TryResolveQuestNameByEnglish(core, out var qCn, out var qId, out var matchedQuestEn))
        {
            var cleanEn = lookup.TryGetEnglishQuestName(qId, out var en)
                ? QuestLookup.NormalizeKey(en)
                : matchedQuestEn;
            return QuestTextPolicy.FormatQuestTitle(qCn, cleanEn, state.ShowEnglish);
        }

        if (!state.TrackedLeveIds.IsEmpty)
        {
            var normCore = QuestLookup.NormalizeKey(core);
            for (var i = 0; i < state.TrackedLeveIds.Length; i++)
            {
                var leveId = state.TrackedLeveIds[i];
                if (lookup.TryGetEnglishLeveName(leveId, out var leveEn)
                    && MatchesNormalizedSingle(core, normCore, QuestLookup.NormalizeKey(leveEn))
                    && lookup.TryResolveLeveNameById(leveId, out var leveCn))
                {
                    return QuestTextPolicy.FormatQuestTitle(leveCn, QuestLookup.NormalizeKey(leveEn), state.ShowEnglish);
                }
            }
        }

        if (lookup.TryResolveLeveNameByEnglish(core, out var lCn, out var matchedLeveEn))
            return QuestTextPolicy.FormatQuestTitle(lCn, matchedLeveEn, state.ShowEnglish);

        return null;
    }

    private static bool MatchesNormalizedSingle(string rawText, string normalizedText, string normalizedExpected)
        => string.Equals(normalizedText, normalizedExpected, StringComparison.OrdinalIgnoreCase)
           || (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawText, normalizedText, out var soft)
               && string.Equals(soft, normalizedExpected, StringComparison.OrdinalIgnoreCase));

    private static bool TryGetTrackedQuestId(
        IReadOnlyDictionary<string, uint> trackedQuestIdByName,
        string rawCore,
        out uint questId,
        out string matchedKey)
    {
        matchedKey = QuestLookup.NormalizeKey(rawCore);
        if (matchedKey.Length == 0)
        {
            questId = 0;
            return false;
        }

        if (trackedQuestIdByName.TryGetValue(matchedKey, out questId))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawCore, matchedKey, out var softKey)
            && trackedQuestIdByName.TryGetValue(softKey, out questId))
        {
            matchedKey = softKey;
            return true;
        }

        questId = 0;
        return false;
    }

    private static bool TryTranslateDetailBlock(
        string text,
        ReadOnlySpan<uint> candidateQuestRowIds,
        ReadOnlySpan<uint> candidateLeveIds,
        QuestLookup lookup,
        TranslationStore? store,
        string? playerName,
        out string translated,
        out bool hasPendingScripts)
    {
        var state = new DetailTranslateState
        {
            CandidateQuestRowIds = candidateQuestRowIds,
            CandidateLeveIds = candidateLeveIds,
            Lookup = lookup,
            Store = store,
            PlayerName = playerName,
            AnyPending = false,
        };

        var ok = QuestTextPolicy.TryTranslateMultiLine(
            text,
            ref state,
            static (ref s, line) => ResolveDetailLine(ref s, line),
            out translated,
            shouldAbort: static (ref s) => s.AnyPending);

        hasPendingScripts = state.AnyPending;
        return ok;
    }

    private static string? ResolveDetailLine(ref DetailTranslateState state, string line)
    {
        var lookup = state.Lookup;
        if (lookup.TryResolveQuestDetailLineForAny(state.CandidateQuestRowIds, line, state.Store, out var cn, out var linePending, state.PlayerName))
            return cn;

        if (linePending)
        {
            state.AnyPending = true;
            return null;
        }

        if (!state.CandidateLeveIds.IsEmpty)
        {
            var normLine = QuestLookup.NormalizeKey(line);
            for (var i = 0; i < state.CandidateLeveIds.Length; i++)
            {
                var leveId = state.CandidateLeveIds[i];
                if (lookup.TryGetEnglishLeveDescription(leveId, out var leveEnDesc)
                    && MatchesNormalizedSingle(line, normLine, QuestLookup.NormalizeKey(leveEnDesc))
                    && lookup.TryResolveLeveDescriptionById(leveId, out var leveCnDesc))
                {
                    return leveCnDesc;
                }
            }

            if (lookup.TryResolveLeveDescriptionByEnglish(line, out var fallbackLeveDesc))
                return fallbackLeveDesc;
        }

        return null;
    }

    private static void ReadTrackedQuests(
        List<uint> questIds,
        List<uint> leveIds,
        Dictionary<string, uint> questIdByName)
    {
        questIds.Clear();
        leveIds.Clear();
        questIdByName.Clear();

        var ui = UIState.Instance();
        if (ui is null)
            return;

        var tracked = ui->QuestTodoList.Todo.TrackedQuests;
        if (tracked.Count == 0)
            return;

        foreach (ref var entry in tracked.AsSpan())
        {
            var normalizedId = QuestLookup.NormalizeQuestRowId(entry.QuestId);
            if (normalizedId != 0)
            {
                if (!questIds.Contains(normalizedId))
                    questIds.Add(normalizedId);

                var name = SeStringNodeText.ReadUtf8PlainText(ref entry.Name);
                if (!string.IsNullOrWhiteSpace(name))
                    questIdByName.TryAdd(QuestLookup.NormalizeKey(name), normalizedId);
            }

            if (entry.LeveDataId > 0)
            {
                var leveId = (uint)entry.LeveDataId;
                if (!leveIds.Contains(leveId))
                    leveIds.Add(leveId);
            }
        }
    }

    private static ulong ComputeToDoSignature(AddonToDoList* addon)
    {
        var hash = AtkHash.OffsetBasis;
        if (addon is not null)
            hash = AtkHash.MixUInt(hash, addon->RightAligned ? 1u : 0u);

        var ui = UIState.Instance();
        if (ui is null)
            return hash;

        var tracked = ui->QuestTodoList.Todo.TrackedQuests;
        hash = AtkHash.MixUInt(hash, (uint)tracked.Count);

        foreach (ref var entry in tracked.AsSpan())
        {
            hash = AtkHash.MixUInt(hash, entry.QuestId);
            hash = AtkHash.MixUInt(hash, entry.Sequence);
            hash = AtkHash.MixUInt(hash, (uint)entry.ObjectivesCount);
            hash = AtkHash.MixUInt(hash, (uint)entry.LeveDataId);
        }

        return hash;
    }

    private static ulong ComputeJournalDetailSignature(AddonJournalDetail* addon)
    {
        var (primary, secondary, isCompleted) = ReadSelectedJournalQuestIds();
        var hash = ComputeJournalDetailSignature(primary, addon);
        hash = AtkHash.MixUInt(hash, secondary);
        hash = AtkHash.MixUInt(hash, isCompleted ? 1u : 0u);
        return hash;
    }

    internal static ulong ComputeJournalDetailSignature(uint selectedQuestId, AddonJournalDetail* addon)
    {
        var hash = AtkHash.MixUInt(AtkHash.OffsetBasis, selectedQuestId);

        if (addon is not null
            && addon->DutyNameTextNode is not null
            && addon->DutyNameTextNode->AtkResNode.Type == NodeType.Text)
        {
            hash = AtkHash.MixBytes(hash, addon->DutyNameTextNode->NodeText.AsSpan());
        }

        return hash;
    }

    private static (uint Primary, uint Secondary, bool IsCompleted) ReadSelectedJournalQuestIds()
    {
        var agent = AgentQuestJournal.Instance();
        if (agent is null)
            return (0, 0, false);

        var active = QuestLookup.NormalizeQuestRowId(agent->SelectedQuestId);
        var completed = QuestLookup.NormalizeQuestRowId(agent->SelectedCompletedQuestId);
        return agent->IsDisplayingCompletedQuests
            ? (completed, active, true)
            : (active, completed, false);
    }

    private static uint ReadActiveQuestRowIdFromEventFramework()
    {
        var framework = EventFramework.Instance();
        if (framework is null)
            return 0;

        var first = ExtractQuestRowId(framework->EventState1.EventId);
        if (first != 0)
            return first;

        return ExtractQuestRowId(framework->EventState2.EventId);
    }

    private static bool IsNodeVisible(AtkTextNode* node)
        => AtkNodeHelpers.IsNodeVisible(node);

    internal static string ReadNodePlainText(AtkTextNode* node)
        => SeStringNodeText.ReadNodePlainText(node);

    private static bool SwapPreservingRowLayout(
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        string text)
        => swapper.SwapFittedPreserveLayout(addonName, node, text);

    private static bool SwapQuestNode(
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        string translated,
        NodeFitMode fitMode,
        bool isDetail)
    {
        if (isDetail && translated.IndexOfAny(['\r', '\n']) >= 0)
        {
            var encodedBytes = SeStringNodeText.EncodeSeStringWithNewLines(translated);
            return swapper.SwapUtf8(addonName, node, translated, encodedBytes, fitMode, maxWrapExtraHeight: 0);
        }

        if (fitMode == NodeFitMode.PreserveLayout)
            return SwapPreservingRowLayout(swapper, addonName, node, translated);

        if (fitMode == NodeFitMode.FitColumnEllipsis)
            return swapper.SwapText(addonName, node, translated, fitMode, maxWrapExtraHeight: 0);

        return swapper.SwapUtf8(
            addonName,
            node,
            translated,
            DrawNodeSwapper.ToNullTerminatedUtf8(translated),
            fitMode,
            maxWrapExtraHeight: 0);
    }

    private static void LogDetailFitFailure(
        PluginLog? log,
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        NodeFitMode fitMode,
        int translatedLength)
    {
        if (!swapper.TryLatchDiagnosticKey(addonName, $"fit:{node->NodeId}:{fitMode}:{translatedLength}"))
            return;

        log?.Debug(
            "Quest detail swap did not fit on {Addon} (node {NodeId}, {Width}x{Height}, fit={FitMode}, len={Length}).",
            addonName,
            node->NodeId,
            node->Width,
            node->Height,
            fitMode,
            translatedLength);
    }


    private static bool TranslateJournalDetailNodesCore(
        DrawNodeSwapper swapper,
        string addonName,
        List<nint> nodes,
        AtkTextNode* skipNode1,
        AtkTextNode* skipNode2,
        HashSet<nint>? excludedButtons,
        ReadOnlySpan<uint> questIds,
        QuestLookup lookup,
        TranslationStore? store,
        string? playerName,
        ref bool hasPendingScripts,
        ref bool loggedFitFailure,
        PluginLog? log)
    {
        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (node == skipNode1
                || node == skipNode2
                || !IsNodeVisible(node)
                || (excludedButtons is not null && excludedButtons.Contains(address)))
            {
                continue;
            }

            var text = ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            var matched = TryTranslateDetailBlock(
                text,
                questIds,
                [],
                lookup,
                store,
                playerName,
                out var translatedDetail,
                out var nodePending);
            hasPendingScripts |= nodePending;

            if (matched)
            {
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.FitColumnEllipsis;
                if (SwapQuestNode(
                        swapper,
                        addonName,
                        node,
                        translatedDetail,
                        fitMode,
                        isDetail: true))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDetailFitFailure(log, swapper, addonName, node, fitMode, translatedDetail.Length);
                }
            }
        }

        return swappedAny;
    }
}
