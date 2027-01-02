using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

public sealed unsafe partial class DutyHandler
{
    internal static bool TranslateContentsFinderCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        ContentsId selectedDuty,
        string? selectedEnglishDescription,
        IReadOnlyDictionary<string, ContentsId>? contentListIdsByEnglish,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        PluginLog? log = null)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(DutyTextPolicy.ContentsFinderAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsFinderAddon);

        var swappedAny = false;
        var loggedFitFailure = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (translateDescriptions
                && TryResolveContentsFinderDescription(
                    text,
                    selectedDuty,
                    selectedEnglishDescription,
                    node,
                    lookup,
                    out var descCn))
            {
                if (SwapDescriptionText(
                        swapper,
                        DutyTextPolicy.ContentsFinderAddon,
                        node,
                        descCn,
                        NodeFitMode.WrapMultiLine))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDescriptionFitFailure(log, swapper, DutyTextPolicy.ContentsFinderAddon, node, NodeFitMode.WrapMultiLine, descCn.Length);
                }

                continue;
            }

            if (translateNames
                && TryResolveContentsFinderName(
                    text,
                    selectedDuty,
                    contentListIdsByEnglish,
                    lookup,
                    showEnglish,
                    out var nameCn))
            {
                if (SwapPreservingRowLayout(swapper, DutyTextPolicy.ContentsFinderAddon, node, nameCn))
                    swappedAny = true;
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates the High-end Duty (<c>RaidFinder</c>) duty list and category headers.
    /// Descriptions for the selected duty live in the embedded <c>JournalDetail</c> child addon.
    /// </summary>
    internal static bool TranslateRaidFinderCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        ContentsId selectedDuty,
        DutyLookup lookup,
        bool translateNames,
        bool showEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        swapper.BindAddon(DutyTextPolicy.RaidFinderAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(DutyTextPolicy.RaidFinderAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryResolveContentsFinderName(
                    text,
                    selectedDuty,
                    contentListIdsByEnglish: null,
                    lookup,
                    showEnglish,
                    out var nameCn)
                && SwapPreservingRowLayout(swapper, DutyTextPolicy.RaidFinderAddon, node, nameCn))
            {
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates the <c>JournalDetail</c> child addon hosted inside Duty Finder
    /// (<c>ContentsFinder</c>) and High-end Duty (<c>RaidFinder</c>) via <c>AtkAddonControl</c>.
    /// Translates <see cref="AddonJournalDetail.DutyNameTextNode"/> (<c>Duties</c>) and the duty
    /// or roulette description inside <see cref="AddonJournalDetail.JournalCanvasNode"/>
    /// (<c>DutyDescriptions</c>), keeping <c>maxWrapExtraHeight = 0</c> so the canvas scroll and
    /// Information/Requirements/Reward sections below stay aligned.
    /// </summary>
    internal static bool TranslateDutyJournalDetailCore(
        DrawNodeSwapper swapper,
        AddonJournalDetail* addon,
        ContentsId selectedDuty,
        string? selectedEnglishDescription,
        IReadOnlyDictionary<string, ContentsId>? contentListIdsByEnglish,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        PluginLog? log = null)
    {
        if (addon is null)
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(DutyTextPolicy.JournalDetailAddon, unitBase);
        var nodes = swapper.CollectTextNodes(unitBase);

        var titleNode = addon->DutyNameTextNode;
        if (titleNode is not null && titleNode->AtkResNode.Type == NodeType.Text)
            swapper.AddNode(titleNode);
        else
            titleNode = null;

        if (addon->JournalCanvasNode is not null)
            swapper.AppendComponentTextNodes(&addon->JournalCanvasNode->AtkComponentBase);
        swapper.PruneToCollectedNodes(DutyTextPolicy.JournalDetailAddon);

        var swappedAny = false;
        var loggedFitFailure = false;

        if (translateNames && IsNodeVisible(titleNode))
        {
            var titleText = SeStringNodeText.ReadNodePlainText(titleNode);
            if (!string.IsNullOrWhiteSpace(titleText)
                && TryResolveContentsFinderName(
                    titleText,
                    selectedDuty,
                    contentListIdsByEnglish,
                    lookup,
                    showEnglish,
                    out var translatedTitle))
            {
                var titleFitMode = (titleNode->TextFlags & TextFlags.MultiLine) != 0
                    ? NodeFitMode.PreserveLayout
                    : NodeFitMode.GrowSingleLine;
                if (swapper.SwapUtf8(
                        DutyTextPolicy.JournalDetailAddon,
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

        if (!translateDescriptions)
            return swappedAny;

        HashSet<nint>? excludedButtons = null;
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AcceptMapButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->InitiateButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AbandonDeclineButton, ref excludedButtons);
        AtkNodeHelpers.CollectButtonSubtreeNodes(addon->AtkComponentButton2C8, ref excludedButtons);

        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (node == titleNode
                || !IsNodeVisible(node)
                || (excludedButtons is not null && excludedButtons.Contains(address)))
            {
                continue;
            }

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryResolveContentsFinderDescription(
                    text,
                    selectedDuty,
                    selectedEnglishDescription,
                    node,
                    lookup,
                    out var descCn))
            {
                if (SwapDescriptionText(
                        swapper,
                        DutyTextPolicy.JournalDetailAddon,
                        node,
                        descCn,
                        NodeFitMode.WrapMultiLine))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDescriptionFitFailure(log, swapper, DutyTextPolicy.JournalDetailAddon, node, NodeFitMode.WrapMultiLine, descCn.Length);
                }
            }
        }

        return swappedAny;
    }

    internal static bool TranslateContentsFinderConfirmCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        ContentsId poppedDuty,
        byte queuedRouletteId,
        DutyLookup lookup,
        bool translateNames,
        bool showEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        swapper.BindAddon(DutyTextPolicy.ContentsFinderConfirmAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsFinderConfirmAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryResolvePoppedConfirmText(text, poppedDuty, queuedRouletteId, lookup, showEnglish, out var translated))
            {
                var fitMode = (node->TextFlags & TextFlags.MultiLine) != 0
                    ? NodeFitMode.PreserveLayout
                    : NodeFitMode.GrowSingleLine;
                if (swapper.SwapText(
                        DutyTextPolicy.ContentsFinderConfirmAddon,
                        node,
                        translated,
                        fitMode,
                        maxWrapExtraHeight: 0))
                {
                    swappedAny = true;
                }
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates queued duty and roulette titles in <c>ContentsFinderStatus</c> (Duty Queue
    /// progress window) while preserving persistent row layout.
    /// </summary>
    internal static bool TranslateContentsFinderStatusCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        ContentsId poppedDuty,
        byte queuedRouletteId,
        DutyLookup lookup,
        bool translateNames,
        bool showEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        swapper.BindAddon(DutyTextPolicy.ContentsFinderStatusAddon, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(DutyTextPolicy.ContentsFinderStatusAddon);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (TryResolvePoppedConfirmText(text, poppedDuty, queuedRouletteId, lookup, showEnglish, out var translated)
                && SwapPreservingRowLayout(swapper, DutyTextPolicy.ContentsFinderStatusAddon, node, translated))
            {
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    internal static bool TranslateContentsInfoCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        PluginLog? log = null)
        => TranslateDutyListWithDescriptionsCore(
            swapper,
            DutyTextPolicy.ContentsInfoAddon,
            addon,
            lookup,
            translateNames,
            translateDescriptions,
            showEnglish,
            log);

    /// <summary>
    /// Translates Challenge Log (<c>ContentsNote</c>) challenge titles and categories (<c>Duties</c>)
    /// alongside challenge descriptions (<c>DutyDescriptions</c>), preserving row layout and keeping
    /// <c>maxWrapExtraHeight = 0</c>.
    /// </summary>
    internal static bool TranslateContentsNoteCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        PluginLog? log = null)
        => TranslateDutyListWithDescriptionsCore(
            swapper,
            DutyTextPolicy.ContentsNoteAddon,
            addon,
            lookup,
            translateNames,
            translateDescriptions,
            showEnglish,
            log);

    private static bool TranslateDutyListWithDescriptionsCore(
        DrawNodeSwapper swapper,
        string addonName,
        AtkUnitBase* addon,
        DutyLookup lookup,
        bool translateNames,
        bool translateDescriptions,
        bool showEnglish,
        PluginLog? log)
    {
        if (addon is null)
            return false;

        swapper.BindAddon(addonName, addon);
        var nodes = swapper.CollectTextNodes(addon);
        swapper.CollectComponentListRendererNodes(addon, nodes);
        swapper.PruneToCollectedNodes(addonName);

        var swappedAny = false;
        var loggedFitFailure = false;
        foreach (var address in nodes)
        {
            var node = (AtkTextNode*)address;
            if (!AtkNodeHelpers.IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (translateNames
                && DutyTextPolicy.TryTranslateWithAffixes(
                    text,
                    core => ResolveDutyOrCategoryForDisplay(core, includeContentsNote: true, lookup, showEnglish),
                    out var translatedName))
            {
                if (SwapPreservingRowLayout(swapper, addonName, node, translatedName))
                    swappedAny = true;
                continue;
            }

            if (translateDescriptions && lookup.TryResolveAnyDescriptionByEnglish(text, out var descCn))
            {
                var isMultiLine = text.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
                var fitMode = isMultiLine ? NodeFitMode.WrapMultiLine : NodeFitMode.PreserveLayout;
                if (SwapDescriptionText(swapper, addonName, node, descCn, fitMode))
                {
                    swappedAny = true;
                }
                else if (!loggedFitFailure)
                {
                    loggedFitFailure = true;
                    LogDescriptionFitFailure(log, swapper, addonName, node, fitMode, descCn.Length);
                }
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates <c>LookingForGroup</c> (Party Finder list) duty names and category labels ONLY.
    /// Discovers <c>List</c>/<c>TreeList</c> and <c>RadioButton</c>/<c>Button</c> components from
    /// <c>addon-&gt;UldManager.NodeList</c> without high-offset <c>AddonLookingForGroup*</c> casts,
    /// using exact <c>ContentFinderCondition</c>/<c>ContentRoulette</c> (and category) matches so
    /// player PF comments and player leader names are never modified.
    /// </summary>
    internal static bool TranslateLookingForGroupCore(
        DrawNodeSwapper swapper,
        AtkUnitBase* addon,
        HashSet<nint> liveNodesScratch,
        DutyLookup lookup,
        bool translateNames,
        bool showEnglish)
    {
        if (addon is null || !translateNames)
            return false;

        swapper.BindAddon(DutyTextPolicy.LookingForGroupAddon, addon);
        liveNodesScratch.Clear();

        var swappedAny = false;

        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
            {
                var resNode = addon->UldManager.NodeList[i];
                if (resNode is null || (ushort)resNode->Type < 1000)
                    continue;

                var component = ((AtkComponentNode*)resNode)->Component;
                if (!DrawNodeSwapper.TryGetComponentType(component, out var componentType))
                    continue;

                if (componentType is ComponentType.List or ComponentType.TreeList)
                {
                    var list = componentType == ComponentType.TreeList
                        ? &((AtkComponentTreeList*)component)->AtkComponentList
                        : (AtkComponentList*)component;
                    swappedAny |= TranslateLfgListComponent(swapper, resNode, list, liveNodesScratch, lookup, showEnglish);
                }
                else if (componentType is ComponentType.RadioButton or ComponentType.Button)
                {
                    swappedAny |= TranslateLfgCategoryButton(swapper, resNode, (AtkComponentButton*)component, liveNodesScratch, lookup);
                }
            }
        }

        swapper.PruneMissingNodes(DutyTextPolicy.LookingForGroupAddon, liveNodesScratch);
        return swappedAny;
    }

    private static bool TranslateLfgCategoryButton(
        DrawNodeSwapper swapper,
        AtkResNode* buttonNode,
        AtkComponentButton* button,
        HashSet<nint> liveNodesScratch,
        DutyLookup lookup)
    {
        var nodes = swapper.CollectTextNodesFrom(buttonNode);
        if (button is not null && button->ButtonTextNode is not null)
            swapper.AddNode(button->ButtonTextNode);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            liveNodesScratch.Add(address);
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text) || text.IndexOfAny(['\r', '\n']) >= 0)
                continue;

            if (lookup.TryResolveCategoryLabelByEnglish(text, out var catCn))
            {
                if (swapper.SwapText(DutyTextPolicy.LookingForGroupAddon, node, catCn, NodeFitMode.FitColumnEllipsis))
                    swappedAny = true;
            }
        }

        return swappedAny;
    }

    private static bool TranslateLfgListComponent(
        DrawNodeSwapper swapper,
        AtkResNode* listNode,
        AtkComponentList* list,
        HashSet<nint> liveNodesScratch,
        DutyLookup lookup,
        bool showEnglish)
    {
        var nodes = swapper.CollectTextNodesFrom(listNode);
        swapper.AddComponentListRendererNodes(list);

        var swappedAny = false;
        foreach (var address in nodes)
        {
            liveNodesScratch.Add(address);
            var node = (AtkTextNode*)address;
            if (!IsNodeVisible(node))
                continue;

            // PF listing comments live in multi-line text nodes even when the player typed a
            // single line; duty titles in PF rows are single-line nodes.
            if ((node->TextFlags & TextFlags.MultiLine) != 0)
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text) || text.IndexOfAny(['\r', '\n']) >= 0)
                continue;

            // Match ONLY exact ContentFinderCondition / ContentRoulette names without affix
            // stripping so player PF comments ("• Ocean Fishing 0/8") or leader names are never
            // translated.
            var trimmed = text.Trim();
            string? translated = null;
            if (lookup.TryResolveDutyNameByEnglish(trimmed, out var dutyCn, out var dutyId, out var matchedDutyEn))
            {
                var cleanEn = lookup.TryGetEnglishDutyName(dutyId, out var expectedEn)
                    ? DutyLookup.NormalizeKey(expectedEn)
                    : matchedDutyEn;
                translated = DutyTextPolicy.FormatDutyName(dutyCn, cleanEn, showEnglish);
            }
            else if (lookup.TryResolveRouletteNameByEnglish(trimmed, out var rouletteCn, out var rouletteId, out var matchedRouletteEn))
            {
                var cleanEn = lookup.TryGetEnglishRouletteName(rouletteId, out var expectedEn)
                    ? DutyLookup.NormalizeKey(expectedEn)
                    : matchedRouletteEn;
                translated = DutyTextPolicy.FormatDutyName(rouletteCn, cleanEn, showEnglish);
            }

            if (!string.IsNullOrEmpty(translated)
                && swapper.SwapText(DutyTextPolicy.LookingForGroupAddon, node, translated, NodeFitMode.FitColumnEllipsis))
            {
                swappedAny = true;
            }
        }

        return swappedAny;
    }

    /// <summary>
    /// Translates <c>LookingForGroupDetail</c> targeting ONLY typed <c>DutyNameTextNode</c> and
    /// <c>LocationTextNode</c>. Explicitly never touches <c>DescriptionTextNode</c> (player PF
    /// comment) or <c>PartyLeaderTextNode</c> (player name).
    /// </summary>
    internal static bool TranslateLookingForGroupDetailCore(
        DrawNodeSwapper swapper,
        AddonLookingForGroupDetail* addon,
        uint lastViewedDutyId,
        DutyLookup lookup,
        NativeSurfaceLookup? surfaceLookup,
        bool translateNames,
        bool showEnglish,
        bool translateLocationPlace,
        bool mapShowEnglish)
    {
        if (addon is null || (!translateNames && !translateLocationPlace))
            return false;

        var unitBase = &addon->AtkUnitBase;
        swapper.BindAddon(DutyTextPolicy.LookingForGroupDetailAddon, unitBase);

        // Reset collected set and register ONLY the two safe typed nodes so player comments and
        // leader names can never enter the swap table.
        swapper.CollectTextNodesFrom(null);

        var dutyNode = addon->DutyNameTextNode;
        var locationNode = addon->LocationTextNode;
        var forbiddenDescNode = addon->DescriptionTextNode;
        var forbiddenLeaderNode = addon->PartyLeaderTextNode;

        if (dutyNode is not null
            && dutyNode->AtkResNode.Type == NodeType.Text
            && dutyNode != forbiddenDescNode
            && dutyNode != forbiddenLeaderNode)
        {
            swapper.AddNode(dutyNode);
        }
        else
        {
            dutyNode = null;
        }

        if (locationNode is not null
            && locationNode->AtkResNode.Type == NodeType.Text
            && locationNode != forbiddenDescNode
            && locationNode != forbiddenLeaderNode)
        {
            swapper.AddNode(locationNode);
        }
        else
        {
            locationNode = null;
        }

        swapper.PruneToCollectedNodes(DutyTextPolicy.LookingForGroupDetailAddon);

        var swappedAny = false;

        if (translateNames && IsNodeVisible(dutyNode))
        {
            var text = SeStringNodeText.ReadNodePlainText(dutyNode);
            if (!string.IsNullOrWhiteSpace(text)
                && TryResolveDutyTitleForConditionId(text, lastViewedDutyId, lookup, showEnglish, out var translatedDuty))
            {
                if (swapper.SwapText(
                        DutyTextPolicy.LookingForGroupDetailAddon,
                        dutyNode,
                        translatedDuty,
                        NodeFitMode.FitColumnEllipsis))
                {
                    swappedAny = true;
                }
            }
        }

        if (IsNodeVisible(locationNode))
        {
            var locText = SeStringNodeText.ReadNodePlainText(locationNode);
            if (!string.IsNullOrWhiteSpace(locText))
            {
                string? translatedLocation = null;

                if (translateNames
                    && DutyTextPolicy.TryTranslateWithAffixes(
                        locText,
                        core => ResolveDutyOrCategoryForDisplay(core, includeContentsNote: false, lookup, showEnglish),
                        out var dutyLoc))
                {
                    translatedLocation = dutyLoc;
                }
                else if (translateLocationPlace
                         && surfaceLookup is not null
                         && surfaceLookup.TryResolvePlaceName(locText, mapShowEnglish, out var placeCn))
                {
                    translatedLocation = placeCn;
                }

                if (!string.IsNullOrEmpty(translatedLocation)
                    && swapper.SwapText(
                        DutyTextPolicy.LookingForGroupDetailAddon,
                        locationNode,
                        translatedLocation,
                        NodeFitMode.FitColumnEllipsis))
                {
                    swappedAny = true;
                }
            }
        }

        return swappedAny;
    }

    private static bool TryResolveContentsFinderDescription(
        string nodeText,
        ContentsId selectedDuty,
        string? selectedEnglishDescription,
        AtkTextNode* node,
        DutyLookup lookup,
        out string chineseDesc)
    {
        if (DutyTextPolicy.MatchesSelectedDescription(nodeText, selectedEnglishDescription))
        {
            if (selectedDuty.ContentType == ContentsType.Roulette
                && selectedDuty.Id != 0
                && lookup.MatchesEnglishRouletteDescriptionOrUnknown(selectedDuty.Id, nodeText)
                && lookup.TryResolveRouletteDescriptionById(selectedDuty.Id, out var rawRouletteCn))
            {
                chineseDesc = DutyTextPolicy.ApplyRouletteResetHour(rawRouletteCn, nodeText);
                return true;
            }

            if (selectedDuty.ContentType != ContentsType.Roulette
                && selectedDuty.Id != 0
                && lookup.MatchesEnglishDutyDescriptionOrUnknown(selectedDuty.Id, nodeText)
                && lookup.TryResolveDutyDescriptionById(selectedDuty.Id, out chineseDesc))
            {
                return true;
            }

            if (lookup.TryResolveAnyDescriptionByEnglish(nodeText, out chineseDesc))
                return true;
        }

        var isMultiLine = nodeText.IndexOfAny(['\r', '\n']) >= 0 || (node->TextFlags & TextFlags.MultiLine) != 0;
        if (isMultiLine && lookup.TryResolveAnyDescriptionByEnglish(nodeText, out chineseDesc))
            return true;

        chineseDesc = string.Empty;
        return false;
    }

    private static bool TryResolveContentsFinderName(
        string nodeText,
        ContentsId selectedDuty,
        IReadOnlyDictionary<string, ContentsId>? contentListIdsByEnglish,
        DutyLookup lookup,
        bool showEnglish,
        out string translated)
    {
        if (TryResolveByContentsIdIfMatches(nodeText, selectedDuty, lookup, showEnglish, out translated))
            return true;

        return DutyTextPolicy.TryTranslateWithAffixes(
            nodeText,
            core =>
            {
                if (contentListIdsByEnglish is not null
                    && TryGetContentListId(contentListIdsByEnglish, core, out var listId, out var matchedKey))
                {
                    if (listId.ContentType == ContentsType.Roulette)
                    {
                        if (lookup.TryResolveRouletteNameById(listId.Id, out var rCn))
                        {
                            var en = lookup.TryGetEnglishRouletteName(listId.Id, out var expectedRouletteEn)
                                ? DutyLookup.NormalizeKey(expectedRouletteEn)
                                : matchedKey;
                            return DutyTextPolicy.FormatDutyName(rCn, en, showEnglish);
                        }
                    }
                    else if (listId.Id != 0 && lookup.TryResolveDutyNameById(listId.Id, out var dCn))
                    {
                        var en = lookup.TryGetEnglishDutyName(listId.Id, out var expectedDutyEn)
                            ? DutyLookup.NormalizeKey(expectedDutyEn)
                            : matchedKey;
                        return DutyTextPolicy.FormatDutyName(dCn, en, showEnglish);
                    }
                }

                return ResolveDutyOrCategoryForDisplay(core, includeContentsNote: false, lookup, showEnglish);
            },
            out translated);
    }

    private static bool TryResolvePoppedConfirmText(
        string nodeText,
        ContentsId poppedDuty,
        byte queuedRouletteId,
        DutyLookup lookup,
        bool showEnglish,
        out string translated)
    {
        if (TryResolveByContentsIdIfMatches(nodeText, poppedDuty, lookup, showEnglish, out translated))
            return true;

        if (queuedRouletteId != 0)
        {
            var rouletteContentsId = new ContentsId { ContentType = ContentsType.Roulette, Id = queuedRouletteId };
            if (TryResolveByContentsIdIfMatches(nodeText, rouletteContentsId, lookup, showEnglish, out translated))
                return true;
        }

        return DutyTextPolicy.TryTranslateWithAffixes(
            nodeText,
            core => ResolveDutyOrCategoryForDisplay(core, includeContentsNote: false, lookup, showEnglish),
            out translated);
    }

    private static bool TryResolveByContentsIdIfMatches(
        string nodeText,
        ContentsId contentsId,
        DutyLookup lookup,
        bool showEnglish,
        out string translated)
    {
        translated = string.Empty;
        if (contentsId.Id == 0)
            return false;

        string chinese;
        string expectedEnglish;
        if (contentsId.ContentType == ContentsType.Roulette)
        {
            if (!lookup.TryResolveRouletteNameById(contentsId.Id, out chinese))
                return false;
            lookup.TryGetEnglishRouletteName(contentsId.Id, out expectedEnglish);
        }
        else
        {
            if (!lookup.TryResolveDutyNameById(contentsId.Id, out chinese))
                return false;
            lookup.TryGetEnglishDutyName(contentsId.Id, out expectedEnglish);
        }

        var normalizedExpected = DutyLookup.NormalizeKey(expectedEnglish);
        if (normalizedExpected.Length == 0)
            return false;

        var trimmed = nodeText.Trim();
        if (MatchesExpectedEnglishTitle(trimmed, normalizedExpected))
        {
            translated = DutyTextPolicy.FormatDutyName(chinese, normalizedExpected, showEnglish);
            return true;
        }

        var (prefix, core, suffix) = DutyTextPolicy.SplitAffixes(nodeText);
        if (core.Length > 0 && MatchesExpectedEnglishTitle(core, normalizedExpected))
        {
            translated = string.Concat(prefix, DutyTextPolicy.FormatDutyName(chinese, normalizedExpected, showEnglish), suffix);
            return true;
        }

        return false;
    }

    private static bool TryResolveDutyTitleForConditionId(
        string nodeText,
        uint conditionId,
        DutyLookup lookup,
        bool showEnglish,
        out string translated)
    {
        if (conditionId != 0 && lookup.TryResolveDutyNameById(conditionId, out var idChinese))
        {
            var trimmed = nodeText.Trim();
            var (prefix, core, suffix) = DutyTextPolicy.SplitAffixes(nodeText);
            if (lookup.TryGetEnglishDutyName(conditionId, out var expectedEn))
            {
                var normalizedExpected = DutyLookup.NormalizeKey(expectedEn);
                if (normalizedExpected.Length > 0 && MatchesExpectedEnglishTitle(trimmed, normalizedExpected))
                {
                    translated = DutyTextPolicy.FormatDutyName(idChinese, normalizedExpected, showEnglish);
                    return true;
                }

                if (normalizedExpected.Length > 0 && core.Length > 0 && MatchesExpectedEnglishTitle(core, normalizedExpected))
                {
                    translated = string.Concat(prefix, DutyTextPolicy.FormatDutyName(idChinese, normalizedExpected, showEnglish), suffix);
                    return true;
                }
            }
            else if (core.Length > 0 && !string.Equals(core, trimmed, StringComparison.Ordinal))
            {
                translated = string.Concat(prefix, DutyTextPolicy.FormatDutyName(idChinese, DutyLookup.NormalizeKey(core), showEnglish), suffix);
                return true;
            }
            else
            {
                translated = DutyTextPolicy.FormatDutyName(idChinese, DutyLookup.NormalizeKey(trimmed), showEnglish);
                return true;
            }
        }

        return DutyTextPolicy.TryTranslateWithAffixes(
            nodeText,
            core => ResolveDutyOrCategoryForDisplay(core, includeContentsNote: false, lookup, showEnglish),
            out translated);
    }

    private static string? ResolveDutyOrCategoryForDisplay(
        string rawCore,
        bool includeContentsNote,
        DutyLookup lookup,
        bool showEnglish)
    {
        if (!lookup.TryResolveDutyOrCategoryByEnglish(
                rawCore,
                includeContentsNote,
                out var cn,
                out var bilingual,
                out var matchedEnglishKey))
        {
            return null;
        }

        return bilingual ? DutyTextPolicy.FormatDutyName(cn, matchedEnglishKey, showEnglish) : cn;
    }

    private static bool TryGetContentListId(
        IReadOnlyDictionary<string, ContentsId> contentListIdsByEnglish,
        string rawCore,
        out ContentsId contentsId,
        out string matchedKey)
    {
        matchedKey = DutyLookup.NormalizeKey(rawCore);
        if (matchedKey.Length == 0)
        {
            contentsId = default;
            return false;
        }

        if (contentListIdsByEnglish.TryGetValue(matchedKey, out contentsId))
            return true;

        if (WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawCore, matchedKey, out var softKey)
            && contentListIdsByEnglish.TryGetValue(softKey, out contentsId))
        {
            matchedKey = softKey;
            return true;
        }

        contentsId = default;
        return false;
    }

    private static bool MatchesExpectedEnglishTitle(string rawText, string normalizedExpected)
    {
        var normalized = DutyLookup.NormalizeKey(rawText);
        if (normalized.Length == 0)
            return false;

        if (string.Equals(normalized, normalizedExpected, StringComparison.OrdinalIgnoreCase))
            return true;

        return WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rawText, normalized, out var softKey)
               && string.Equals(softKey, normalizedExpected, StringComparison.OrdinalIgnoreCase);
    }

    private static void ReadContentsFinderAgentState(
        Dictionary<string, ContentsId> contentListIds,
        out ContentsId selectedDuty,
        out string? selectedEnglishDescription)
    {
        contentListIds.Clear();
        selectedDuty = default;
        selectedEnglishDescription = null;

        var agent = AgentContentsFinder.Instance();
        if (agent is null)
            return;

        selectedDuty = DutyTextPolicy.ResolveFallbackSelectedDuty(
            agent->SelectedDuty,
            agent->InterfaceSub.SelectedDutyId,
            agent->SelectedTab);

        var desc = SeStringNodeText.ReadUtf8PlainText(ref agent->InterfaceSub.Description);
        if (!string.IsNullOrWhiteSpace(desc))
            selectedEnglishDescription = desc;

        var rawCount = agent->ContentList.LongCount;
        var count = rawCount > 0 ? (int)Math.Min(rawCount, 4096) : 0;
        for (var i = 0; i < count; i++)
        {
            var entry = agent->ContentList[i].Value;
            if (entry is null || entry->Id.Id == 0)
                continue;

            var name = SeStringNodeText.ReadUtf8PlainText(ref entry->Name);
            var key = DutyLookup.NormalizeKey(name);
            if (key.Length > 0)
                contentListIds.TryAdd(key, entry->Id);
        }
    }

    private static void ReadRaidFinderAgentState(
        out ContentsId selectedDuty,
        out string? selectedEnglishDescription)
    {
        selectedDuty = default;
        selectedEnglishDescription = null;

        var agent = AgentRaidFinder.Instance();
        if (agent is null)
            return;

        if (agent->InterfaceSub.SelectedDutyId > 0)
        {
            selectedDuty = new ContentsId
            {
                ContentType = ContentsType.Regular,
                Id = (uint)agent->InterfaceSub.SelectedDutyId,
            };
        }

        var desc = SeStringNodeText.ReadUtf8PlainText(ref agent->InterfaceSub.Description);
        if (!string.IsNullOrWhiteSpace(desc))
            selectedEnglishDescription = desc;
    }

    private static void ReadPoppedQueueEntry(out ContentsId poppedDuty, out byte queuedRouletteId)
    {
        poppedDuty = default;
        queuedRouletteId = 0;

        var cf = ContentsFinder.Instance();
        if (cf is null)
            return;

        poppedDuty = cf->QueueInfo.PoppedQueueEntry;
        queuedRouletteId = cf->QueueInfo.QueuedContentRouletteId;
    }

    private static uint ReadLastViewedLfgDutyId()
    {
        var agent = AgentLookingForGroup.Instance();
        return agent is null ? 0u : agent->LastViewedListing.DutyId;
    }

    private static ulong ComputeContentsFinderAgentSignature()
    {
        var hash = AtkHash.OffsetBasis;
        var agent = AgentContentsFinder.Instance();
        if (agent is not null)
        {
            hash = AtkHash.MixUInt(hash, (uint)agent->SelectedDuty.ContentType);
            hash = AtkHash.MixUInt(hash, agent->SelectedDuty.Id);
            hash = AtkHash.MixUInt(hash, (uint)agent->InterfaceSub.SelectedDutyId);
            hash = AtkHash.MixUInt(hash, agent->SelectedTab);
            hash = AtkHash.MixUtf8Span(hash, agent->InterfaceSub.Description.AsSpan());
        }

        return hash;
    }

    private static ulong ComputeRaidFinderAgentSignature()
    {
        var hash = AtkHash.OffsetBasis;
        var agent = AgentRaidFinder.Instance();
        if (agent is not null)
        {
            hash = AtkHash.MixUInt(hash, agent->SelectedTab);
            hash = AtkHash.MixUInt(hash, agent->SelectedEntry);
            hash = AtkHash.MixUInt(hash, (uint)agent->InterfaceSub.SelectedDutyId);
        }

        return hash;
    }

    private static ulong ComputeLfgAgentSignature()
    {
        var hash = AtkHash.OffsetBasis;
        var agent = AgentLookingForGroup.Instance();
        if (agent is not null)
        {
            hash = AtkHash.MixUInt(hash, agent->NumberOfListingsDisplayed);
            hash = AtkHash.MixUInt(hash, agent->CategoryTab);
            hash = AtkHash.MixUInt(hash, agent->SearchAreaTab);
            hash = AtkHash.MixUInt(hash, agent->GroupTypeTab);
        }

        return hash;
    }

    private static ulong ComputeDutyJournalDetailSignature(AddonJournalDetail* addon, JournalDetailOwner owner)
    {
        ContentsId selectedDuty = default;
        byte selectedTab = 0;
        ReadOnlySpan<byte> agentDesc = default;

        if (owner == JournalDetailOwner.RaidFinder)
        {
            var agent = AgentRaidFinder.Instance();
            if (agent is not null)
            {
                if (agent->InterfaceSub.SelectedDutyId > 0)
                    selectedDuty = new ContentsId { ContentType = ContentsType.Regular, Id = (uint)agent->InterfaceSub.SelectedDutyId };
                selectedTab = (byte)agent->SelectedTab;
                agentDesc = agent->InterfaceSub.Description.AsSpan();
            }
        }
        else
        {
            var agent = AgentContentsFinder.Instance();
            if (agent is not null)
            {
                selectedDuty = DutyTextPolicy.ResolveFallbackSelectedDuty(
                    agent->SelectedDuty,
                    agent->InterfaceSub.SelectedDutyId,
                    agent->SelectedTab);
                selectedTab = agent->SelectedTab;
                agentDesc = agent->InterfaceSub.Description.AsSpan();
            }
        }

        return ComputeDutyJournalDetailSignature(addon, owner, selectedDuty, selectedTab, agentDesc);
    }

    internal static ulong ComputeDutyJournalDetailSignature(
        AddonJournalDetail* addon,
        JournalDetailOwner owner,
        ContentsId selectedDuty,
        byte selectedTab,
        ReadOnlySpan<byte> agentDescriptionBytes)
    {
        var hash = AtkHash.OffsetBasis;
        hash = AtkHash.MixUInt(hash, (uint)owner);
        hash = AtkHash.MixUInt(hash, (uint)selectedDuty.ContentType);
        hash = AtkHash.MixUInt(hash, selectedDuty.Id);
        hash = AtkHash.MixUInt(hash, selectedTab);
        hash = AtkHash.MixUtf8Span(hash, agentDescriptionBytes);

        if (addon is not null
            && addon->DutyNameTextNode is not null
            && addon->DutyNameTextNode->AtkResNode.Type == NodeType.Text)
        {
            hash = AtkHash.MixNodeText(hash, addon->DutyNameTextNode);
        }

        return hash;
    }

    private static ulong ComputeLfgSignature(AtkUnitBase* addon)
    {
        var hash = ComputeLfgAddonSignature(addon);

        var agent = AgentLookingForGroup.Instance();
        if (agent is not null)
        {
            hash = AtkHash.MixUInt(hash, agent->NumberOfListingsDisplayed);
            hash = AtkHash.MixUInt(hash, agent->CategoryTab);
            hash = AtkHash.MixUInt(hash, agent->SearchAreaTab);
            hash = AtkHash.MixUInt(hash, agent->GroupTypeTab);
        }

        return hash;
    }

    internal static ulong ComputeLfgAddonSignature(AtkUnitBase* addon)
    {
        var hash = AtkHash.OffsetBasis;
        if (addon is null || addon->UldManager.NodeList is null)
            return hash;

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var resNode = addon->UldManager.NodeList[i];
            if (resNode is null)
                continue;

            if (resNode->Type == NodeType.Text)
            {
                var textNode = (AtkTextNode*)resNode;
                if (IsNodeVisible(textNode))
                    hash = AtkHash.MixNodeText(hash, textNode);
                continue;
            }

            if ((ushort)resNode->Type < 1000)
                continue;

            var component = ((AtkComponentNode*)resNode)->Component;
            if (!DrawNodeSwapper.TryGetComponentType(component, out var componentType))
                continue;

            if (componentType == ComponentType.RadioButton)
            {
                hash = AtkHash.MixUInt(hash, ((AtkComponentRadioButton*)component)->Flags);
            }
            else if (componentType == ComponentType.TreeList)
            {
                var treeList = (AtkComponentTreeList*)component;
                hash = AtkHash.MixUInt(hash, treeList->ItemCount);
                hash = AtkHash.MixComponentList(hash, &treeList->AtkComponentList, maxRows: 32, includeSelectedIndex: false);
            }
            else if (componentType == ComponentType.List)
            {
                hash = AtkHash.MixComponentList(hash, (AtkComponentList*)component, maxRows: 32, includeSelectedIndex: false);
            }
        }

        return hash;
    }

    private static ulong ComputeLfgDetailSignature(AddonLookingForGroupDetail* addon)
    {
        ulong listingId = 0;
        uint dutyId = 0;
        var agent = AgentLookingForGroup.Instance();
        if (agent is not null)
        {
            listingId = agent->LastViewedListing.ListingId;
            dutyId = agent->LastViewedListing.DutyId;
        }

        return ComputeLfgDetailSignature(listingId, dutyId, addon);
    }

    internal static ulong ComputeLfgDetailSignature(ulong listingId, uint dutyId, AddonLookingForGroupDetail* addon)
    {
        var hash = AtkHash.OffsetBasis;
        hash = AtkHash.MixUInt(hash, (uint)listingId);
        hash = AtkHash.MixUInt(hash, (uint)(listingId >> 32));
        hash = AtkHash.MixUInt(hash, dutyId);

        if (addon is not null)
        {
            var dutyNode = addon->DutyNameTextNode;
            if (dutyNode is not null
                && dutyNode->AtkResNode.Type == NodeType.Text
                && dutyNode != addon->DescriptionTextNode
                && dutyNode != addon->PartyLeaderTextNode)
            {
                hash = AtkHash.MixNodeText(hash, dutyNode);
            }

            var locationNode = addon->LocationTextNode;
            if (locationNode is not null
                && locationNode->AtkResNode.Type == NodeType.Text
                && locationNode != addon->DescriptionTextNode
                && locationNode != addon->PartyLeaderTextNode)
            {
                hash = AtkHash.MixNodeText(hash, locationNode);
            }
        }

        return hash;
    }

    private static bool SwapPreservingRowLayout(
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        string text)
        => swapper.SwapFittedPreserveLayout(addonName, node, text);

    private static bool SwapDescriptionText(
        DrawNodeSwapper swapper,
        string addonName,
        AtkTextNode* node,
        string translated,
        NodeFitMode fitMode)
    {
        // Always encode CR/LF as SeString NewLine (02 10 01 03) because most English duty
        // descriptions are single-paragraph plain UTF-8 while Chinese translations often contain
        // multi-paragraph <br> breaks.
        if (translated.IndexOfAny(['\r', '\n']) >= 0)
        {
            var encodedBytes = SeStringNodeText.EncodeSeStringWithNewLines(translated);
            return swapper.SwapUtf8(addonName, node, translated, encodedBytes, fitMode, maxWrapExtraHeight: 0);
        }

        if (fitMode == NodeFitMode.PreserveLayout)
            return SwapPreservingRowLayout(swapper, addonName, node, translated);

        return swapper.SwapText(addonName, node, translated, fitMode, maxWrapExtraHeight: 0);
    }

    private static void LogDescriptionFitFailure(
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
            "Duty description swap did not fit on {Addon} (node {NodeId}, {Width}x{Height}, fit={FitMode}, len={Length}).",
            addonName,
            node->NodeId,
            node->Width,
            node->Height,
            fitMode,
            translatedLength);
    }

    private static bool IsNodeVisible(AtkTextNode* node)
        => AtkNodeHelpers.IsNodeVisible(node);

}
