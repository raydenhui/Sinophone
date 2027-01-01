#if SINOPHONE_TESTING
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using AddonSheet = Lumina.Excel.Sheets.Addon;

namespace Sinophone.Diagnostics;

/// <summary>
/// Debug-only probe for the selection and battle-talk identity questions (#250, #251). It logs the
/// displayed text, the node's raw <c>TextId</c>/<c>SheetType</c>, the addon's <c>AtkValues</c>, the
/// Addon sheet rows whose English template matches, and the active content director's text rows.
/// </summary>
/// <remarks>
/// Everything here is behind <c>SINOPHONE_TESTING</c>. The director text block is read only
/// when the tab's extra checkbox is on, using the typed <c>ContentDirector.InstanceContentTexts</c>
/// field. The probe never writes to an addon.
/// </remarks>
public sealed class IdentityProbe : IDisposable
{
    private const string BattleTalkAddon = "_BattleTalk";
    private const int MaxTreeDepth = 64;
    private const int MaxNodesLogged = 24;
    private const int MaxDirectorRows = 128;

    private static readonly string[] SelectionAddons =
    [
        "SelectYesno",
        "DifficultySelectYesNo",
        "SelectString",
        "SelectIconString",
        "SelectOk",
        "CutSceneSelectString",
    ];

    private readonly IAddonLifecycle _addonLifecycle;
    private readonly IDataManager _dataManager;
    private readonly IGameGui _gameGui;
    private readonly ITargetManager _targetManager;
    private readonly PluginLog _log;
    private readonly TalkEventReader _reader;
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;
    private List<AddonRow>? _addonRows;
    private string _lastAddonName = string.Empty;
    private bool _disposed;

    public IdentityProbe(
        IAddonLifecycle addonLifecycle,
        IDataManager dataManager,
        IGameGui gameGui,
        ITargetManager targetManager,
        Configuration configuration,
        IPluginLog log)
    {
        _addonLifecycle = addonLifecycle;
        _dataManager = dataManager;
        _gameGui = gameGui;
        _targetManager = targetManager;
        _log = new PluginLog(log, configuration, LogCategory.Diagnostics);
        _reader = new TalkEventReader(log, configuration, LogCategory.Diagnostics);
        _onAddonEvent = OnAddonEvent;

        foreach (var addon in SelectionAddons)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PostSetup, addon, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addon, _onAddonEvent);
        }

        _addonLifecycle.RegisterListener(AddonEvent.PostSetup, BattleTalkAddon, _onAddonEvent);
        _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, BattleTalkAddon, _onAddonEvent);
    }

    /// <summary>When false, the listeners stay registered but do no work.</summary>
    public bool Enabled { get; set; }

    /// <summary>Reads the raw content director text block. Off by default; the offset is unverified.</summary>
    public bool ReadDirectorText { get; set; }

    public int LastNodeCount { get; private set; }

    public string LastResult { get; private set; } = "No probe yet.";

    /// <summary>Logs the last addon again, if it is still open.</summary>
    public unsafe void LogCurrent()
    {
        if (_lastAddonName.Length == 0)
        {
            LastResult = "No selection dialog or battle talk seen yet.";
            _log.Info("Identity probe: {Result}", LastResult);
            return;
        }

        var addon = _gameGui.GetAddonByName<AtkUnitBase>(_lastAddonName, 1);
        if (addon is null)
        {
            LastResult = $"{_lastAddonName} is not open.";
            _log.Info("Identity probe: {Result}", LastResult);
            return;
        }

        if (_lastAddonName == BattleTalkAddon)
            LogBattleTalk(addon);
        else
            LogSelection(addon);
    }

    private unsafe void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (!Enabled || _disposed)
            return;

        var addon = args.GetAddonPointer<AtkUnitBase>();
        if (addon is null)
            return;

        _lastAddonName = args.AddonName;
        try
        {
            if (args.AddonName == BattleTalkAddon)
                LogBattleTalk(addon);
            else
                LogSelection(addon);
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Identity probe: could not read {Addon}.", args.AddonName);
        }
    }

    private unsafe void LogSelection(AtkUnitBase* addon)
    {
        var addonName = _lastAddonName;
        var nodes = CollectNodes(addon);
        LogAddon("selection", addonName, addon, nodes);
        LastResult = $"Selection {addonName}: {nodes.Count} text node(s). See the log.";
    }

    private unsafe void LogBattleTalk(AtkUnitBase* addon)
    {
        var nodes = CollectNodes(addon);
        LogAddon("battle talk", BattleTalkAddon, addon, nodes);
        var matchedRow = LogDirector(nodes);
        LastResult = matchedRow is { } row
            ? $"Battle talk: director row {row} matches the line."
            : $"Battle talk: {nodes.Count} text node(s). See the log.";
    }

    private unsafe void LogAddon(
        string kind,
        string addonName,
        AtkUnitBase* addon,
        IReadOnlyList<ProbeNode> nodes)
    {
        LastNodeCount = nodes.Count;
        _log.Info(
            "Identity probe {Kind}: addon {Addon}, {Count} text node(s), AtkValues [{Values}].",
            kind,
            addonName,
            nodes.Count,
            DescribeValues(addon));

        foreach (var node in nodes.Take(MaxNodesLogged))
        {
            var rows = FindAddonRows(node.Text);
            _log.Info(
                "Identity probe {Kind} node {NodeId}: \"{Text}\" raw TextId {TextId}, raw SheetType {SheetType}, " +
                "addon rows [{Rows}].",
                kind,
                node.NodeId,
                NodeText(node.Text),
                node.RawTextId,
                node.RawSheetType,
                string.Join(", ", rows.Select(row => row.RowId)));
        }

        LogHandlers(kind);
    }

    /// <summary>Returns the row id whose text matches the line, or null.</summary>
    private unsafe uint? LogDirector(IReadOnlyList<ProbeNode> nodes)
    {
        var displayed = nodes.Select(node => node.Text).FirstOrDefault(text => text.Length > 0);
        if (string.IsNullOrWhiteSpace(displayed))
            return null;

        var framework = EventFramework.Instance();
        if (framework is null)
        {
            _log.Info("Identity probe director: EventFramework is not available.");
            return null;
        }

        var director = framework->GetInstanceContentDirector();
        if (director is null)
        {
            _log.Info("Identity probe director: no instance content director (not in instanced content).");
            return null;
        }

        var start = director->InstanceContentTextStartRowId;
        var count = director->InstanceContentTextRowCount;
        var texts = director->InstanceContentTexts;
        _log.Info(
            "Identity probe director: start {Start}, count {Count}, text pointer {Pointer:X}, read text {Read}.",
            start,
            count,
            (nint)texts,
            ReadDirectorText);

        if (!ReadDirectorText)
            return null;

        if (texts is null)
        {
            _log.Info("Identity probe director: the text pointer is null.");
            return null;
        }

        var normalized = MacroNormalizer.NormalizeKey(displayed);
        uint? match = null;

        for (var i = 0; i < count && i < MaxDirectorRows; i++)
        {
            var text = (texts + i)->ToString();
            if (text.Length == 0)
                continue;

            var rowId = start + (uint)i;
            var isMatch = normalized.Length > 0
                          && string.Equals(MacroNormalizer.NormalizeKey(text), normalized, StringComparison.Ordinal);

            if (isMatch)
                match = rowId;

            _log.Info(
                "Identity probe director row {RowId}: {Text}{Match}.",
                rowId,
                NodeText(text),
                isMatch ? "  <= displayed" : string.Empty);
        }

        return match;
    }

    private void LogHandlers(string kind)
    {
        var snapshot = _reader.ReadSnapshot(_targetManager.Target?.Address ?? 0);
        if (snapshot is null)
            return;

        foreach (var handler in snapshot.Handlers.Take(6))
        {
            if (handler.LuaKey.Length == 0)
                continue;

            _log.Info(
                "Identity probe {Kind} handler: event {EventId}, content {ContentId}, lua key {LuaKey}, lua texts {Count}.",
                kind,
                handler.EventId,
                handler.ContentId,
                handler.LuaKey,
                handler.LuaTexts?.Count ?? 0);
        }
    }

    private unsafe List<ProbeNode> CollectNodes(AtkUnitBase* addon)
    {
        var nodes = new List<ProbeNode>();
        var visited = new HashSet<nint>();
        if (addon->RootNode is not null)
            CollectNodes(addon->RootNode, 0, nodes, visited);

        if (addon->UldManager.NodeList is not null)
        {
            for (var i = 0; i < addon->UldManager.NodeListCount; i++)
                CollectNodes(addon->UldManager.NodeList[i], 0, nodes, visited);
        }

        return nodes;
    }

    private unsafe void CollectNodes(AtkResNode* node, int depth, List<ProbeNode> nodes, HashSet<nint> visited)
    {
        if (node is null || depth > MaxTreeDepth)
            return;

        VisitNode(node, depth, nodes, visited);

        for (var prev = node->PrevSiblingNode; prev is not null; prev = prev->PrevSiblingNode)
        {
            if (!VisitNode(prev, depth, nodes, visited))
                break;
        }

        for (var next = node->NextSiblingNode; next is not null; next = next->NextSiblingNode)
        {
            if (!VisitNode(next, depth, nodes, visited))
                break;
        }
    }

    private unsafe bool VisitNode(AtkResNode* current, int depth, List<ProbeNode> nodes, HashSet<nint> visited)
    {
        if (current is null || !visited.Add((nint)current))
            return false;

        if (current->Type == NodeType.Text)
        {
            var textNode = current->GetAsAtkTextNode();
            if (textNode is not null)
            {
                var text = textNode->NodeText.ToString();
                if (text.Length > 0)
                {
                    nodes.Add(new ProbeNode(
                        current->NodeId,
                        text,
                        textNode->TextId,
                        (byte)textNode->SheetType));
                }
            }
        }

        if ((ushort)current->Type >= 1000)
        {
            var componentNode = (AtkComponentNode*)current;
            var component = componentNode->Component;
            if (component is not null && component->UldManager.NodeList is not null)
            {
                for (var i = 0; i < component->UldManager.NodeListCount; i++)
                    CollectNodes(component->UldManager.NodeList[i], depth + 1, nodes, visited);
            }
        }

        if (current->ChildNode is not null)
            CollectNodes(current->ChildNode, depth + 1, nodes, visited);

        return true;
    }

    private static unsafe string DescribeValues(AtkUnitBase* addon)
        => TalkContextProbe.FormatAtkValues(
            addon->AtkValues,
            Math.Min(addon->AtkValuesCount, 24u),
            static text => NodeText(text ?? string.Empty));

    private IReadOnlyList<AddonRow> FindAddonRows(string displayed)
    {
        if (string.IsNullOrWhiteSpace(displayed))
            return [];

        _addonRows ??= LoadAddonRows();

        return _addonRows
            .Where(row => IdentityMatch.MatchesAddonRow(row.Text, displayed))
            .Take(4)
            .ToList();
    }

    private List<AddonRow> LoadAddonRows()
    {
        var rows = new List<AddonRow>();
        try
        {
            var sheet = _dataManager.GetExcelSheet<AddonSheet>();
            if (sheet is null)
                return rows;

            foreach (var row in sheet)
            {
                var text = row.Text.ToString();
                if (!string.IsNullOrWhiteSpace(text))
                    rows.Add(new AddonRow(row.RowId, text));
            }
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Identity probe: could not read the Addon sheet.");
        }

        return rows;
    }

    private static string NodeText(string text)
    {
        var flat = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return flat.Length <= 160 ? flat : string.Concat(flat.AsSpan(0, 160), "…");
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        foreach (var addon in SelectionAddons)
        {
            _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, addon, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, addon, _onAddonEvent);
        }

        _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, BattleTalkAddon, _onAddonEvent);
        _addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, BattleTalkAddon, _onAddonEvent);
    }

    private readonly record struct ProbeNode(uint NodeId, string Text, uint RawTextId, byte RawSheetType);

    private readonly record struct AddonRow(uint RowId, string Text);
}
#endif
