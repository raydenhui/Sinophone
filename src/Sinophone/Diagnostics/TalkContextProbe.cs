#if SINOPHONE_TESTING
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Network;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Sinophone.Diagnostics;

/// <summary>
/// Debug-only probe for issues #56 and #249. Logs the event ids, scene data, event yields and
/// Lua text keys active while a Talk addon refreshes, so the id lookup can be checked against the
/// real game before it is trusted for a surface.
/// </summary>
/// <remarks>
/// Everything that touches this class is behind <c>SINOPHONE_TESTING</c>, so a release build
/// contains no probe and no probe tab. Nothing is written or saved; the probe only
/// reads state that Dalamud and FFXIVClientStructs already expose.
/// </remarks>
public sealed class TalkContextProbe : IDisposable
{
    private static readonly string[] Addons = ["Talk", "TalkSubtitle"];

    private readonly IAddonLifecycle _addonLifecycle;
    private readonly ITargetManager _targetManager;
    private readonly IGameInteropProvider _interop;
    private readonly PluginLog _log;
    private readonly TalkEventReader _reader = null!;
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;
    private readonly YieldHistory _yields = new();
    private Hook<HandleEventYieldPacketDelegate>? _yieldHook;
    private string? _lastDisplayedLine;
    private bool _disposed;

    public TalkContextProbe(
        IAddonLifecycle addonLifecycle,
        ITargetManager targetManager,
        IGameInteropProvider interop,
        Configuration configuration,
        IPluginLog log)
    {
        _addonLifecycle = addonLifecycle;
        _targetManager = targetManager;
        _interop = interop;
        _log = new PluginLog(log, configuration, LogCategory.Diagnostics);
        _reader = new TalkEventReader(log, configuration, LogCategory.Diagnostics);
        _onAddonEvent = OnAddonEvent;

        foreach (var addon in Addons)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PostSetup, addon, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addon, _onAddonEvent);
        }
    }

    private bool _enabled;

    /// <summary>When false, the listener does no work and the yield hook stays disabled.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            if (_disposed)
                return;

            if (value)
            {
                if (_yieldHook is null)
                    InstallYieldHook();
                else
                    _yieldHook.Enable();
            }
            else
            {
                _yieldHook?.Disable();
            }
        }
    }

    /// <summary>The number of yields kept for the next log.</summary>
    public int YieldCount => _yields.Count;

    /// <summary>Drops the kept yields so the next run starts clean.</summary>
    public void ClearYields() => _yields.Clear();

    private unsafe delegate void HandleEventYieldPacketDelegate(
        EventId eventId,
        short scene,
        byte yieldId,
        int* intParams,
        byte intParamCount);

    private unsafe void InstallYieldHook()
    {
        try
        {
            var address = (nint)PacketDispatcher.MemberFunctionPointers.HandleEventYieldPacket;
            if (address == 0)
            {
                _log.Warning("Talk probe: the yield packet has no address; yields are not logged.");
                return;
            }

            _yieldHook = _interop.HookFromAddress<HandleEventYieldPacketDelegate>(address, OnYield);
            _yieldHook.Enable();
            _log.Info("Talk probe: yield hook installed at {Address:X}.", address);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Talk probe: could not hook the yield packet; yields are not logged.");
        }
    }

    /// <summary>
    /// Copies the yield before the game's handler runs. The game calls this on its own frame, so
    /// the callback only records values and always forwards to the original.
    /// </summary>
    private unsafe void OnYield(
        EventId eventId,
        short scene,
        byte yieldId,
        int* intParams,
        byte intParamCount)
    {
        var hook = _yieldHook;
        try
        {
            if (!Enabled)
                return;

            var count = intParams is null ? 0 : intParamCount;
            var parameters = count == 0 ? [] : new int[count];
            for (var i = 0; i < count; i++)
                parameters[i] = intParams[i];

            _yields.Add(new YieldRecord(eventId.Id, scene, yieldId, parameters, Environment.TickCount64));
            _log.Debug(
                "Talk probe yield: event {EventId}, scene {Scene}, yield {YieldId}, params [{Parameters}].",
                eventId.Id,
                scene,
                yieldId,
                string.Join(", ", parameters));
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Talk probe: could not record a yield.");
        }
        finally
        {
            hook?.Original(eventId, scene, yieldId, intParams, intParamCount);
        }
    }

    /// <summary>Short result of the last probe, shown in the debug tab.</summary>
    public string LastResult { get; private set; } = "No probe yet.";

    /// <summary>Reads and logs the current event state once.</summary>
    public void LogCurrent()
    {
        var yields = _yields.Snapshot();
        LogYields(yields);

        var target = _targetManager.Target;
        _log.Info("Talk probe target: {Name} ({ObjectId}), address {Address}.",
            target?.Name.ToString() ?? "(none)",
            target?.GameObjectId ?? 0,
            target?.Address ?? 0);

        var snapshot = _reader.ReadSnapshot(target?.Address ?? 0);
        if (snapshot is null)
        {
            LastResult = $"{DescribeYields(yields)} EventFramework is not available.";
            _log.Info("Talk probe: {Result}", LastResult);
            return;
        }

        var sceneData = string.Join(",", snapshot.SceneData.Take(16));
        _log.Info(
            "Talk probe: scene {Scene}, object {SceneObjectId}, scene data [{SceneData}] ({SceneDataCount}), " +
            "event state 1 {State1}, event state 2 {State2}, all handlers {HandlerCount}, matched {MatchedCount}.",
            snapshot.Scene,
            snapshot.SceneGameObjectId,
            sceneData,
            snapshot.SceneData.Count,
            Describe(snapshot.EventState1),
            Describe(snapshot.EventState2),
            snapshot.HandlerCount,
            snapshot.Handlers.Count);

        foreach (var handler in snapshot.Handlers.Take(8))
        {
            _log.Info(
                "Talk probe handler: event {EventId}, content {ContentId}, entry {EntryId}, scene {Scene}, " +
                "lua key {LuaKey}, lua texts {LuaCount}.",
                handler.EventId,
                handler.ContentId,
                handler.EntryId,
                handler.Scene,
                handler.LuaKey,
                handler.LuaTexts?.Count ?? 0);

            if (handler.LuaTexts is null)
                continue;

            foreach (var line in handler.LuaTexts.Take(12))
                _log.Info(
                    "Talk probe lua text: {Key} row {RowId} = {Value}",
                    line.Key, line.RowId, line.Value);
        }

        LogYieldMatches(yields, snapshot);

        LastResult =
            $"{DescribeYields(yields)} Event state 1 {Describe(snapshot.EventState1)}; " +
            $"{snapshot.Handlers.Count} matching handler(s). See the plugin log.";
    }

    private void LogYields(IReadOnlyList<YieldRecord> yields)
    {
        if (yields.Count == 0)
        {
            _log.Info("Talk probe: no yields recorded. Turn on the checkbox before talking.");
            return;
        }

        foreach (var yield in yields)
            _log.Info(
                "Talk probe yield: event {EventId}, scene {Scene}, yield {YieldId}, params [{Parameters}] at {Timestamp}.",
                yield.EventId,
                yield.Scene,
                yield.YieldId,
                string.Join(", ", yield.Parameters),
                yield.Timestamp);
    }

    /// <summary>
    /// For each kept yield, finds the handler for the same event and the Lua text whose map key
    /// is the yield id. Logs whether that text is the line the addon shows, which is the Phase 0
    /// question from issue #249.
    /// </summary>
    private void LogYieldMatches(IReadOnlyList<YieldRecord> yields, TalkEventSnapshot snapshot)
    {
        if (yields.Count == 0)
            return;

        var displayed = _lastDisplayedLine;
        var normalized = displayed is null ? string.Empty : MacroNormalizer.NormalizeKey(displayed);

        foreach (var yield in yields)
        {
            var line = FindYieldLine(snapshot, yield);

            if (line is not { } match)
            {
                _log.Info(
                    "Talk probe yield: no LuaTexts entry with row id {YieldId} in the handlers for event {EventId}.",
                    yield.YieldId,
                    yield.EventId);
                LogMatchingTexts(snapshot, yield.EventId, normalized);
                continue;
            }

            var templateMatches = normalized.Length > 0
                                  && ScriptTextTemplate.Matches(match.Template, normalized);

            _log.Info(
                "Talk probe yield match: row {RowId}, key {Key}, value {Value}, displayed {Displayed}, " +
                "template match {Matches}.",
                match.RowId,
                match.Key,
                match.Value,
                displayed ?? "(none)",
                templateMatches);
        }
    }

    /// <summary>
    /// Shows every Lua text that could be the displayed line when the yield id did not name one.
    /// That tells the probe reader which entry the yield id should have pointed at.
    /// </summary>
    private void LogMatchingTexts(TalkEventSnapshot snapshot, uint eventId, string normalized)
    {
        if (normalized.Length == 0)
            return;

        var logged = 0;
        foreach (var handler in snapshot.Handlers)
        {
            if (handler.EventId != eventId || handler.LuaTexts is null)
                continue;

            foreach (var line in handler.LuaTexts)
            {
                if (line.Key.Length == 0 || !ScriptTextTemplate.Matches(line.Template, normalized))
                    continue;

                _log.Info(
                    "Talk probe lua text match: {Key} row {RowId} = {Value}",
                    line.Key,
                    line.RowId,
                    line.Value);

                if (++logged >= 8)
                    return;
            }
        }
    }

    private static LuaTextLine? FindYieldLine(TalkEventSnapshot snapshot, YieldRecord yield)
    {
        foreach (var handler in snapshot.Handlers)
        {
            if (handler.EventId != yield.EventId)
                continue;

            if (YieldIdentity.Find(yield, handler.LuaTexts) is { } match)
                return match;
        }

        return null;
    }

    private static string DescribeYields(IReadOnlyList<YieldRecord> yields)
    {
        if (yields.Count == 0)
            return "No yield.";

        var last = yields[0];
        return $"Last yield event {last.EventId}, scene {last.Scene}, id {last.YieldId}; {yields.Count} kept.";
    }

    /// <summary>
    /// Dumps the Talk addon's own strings and Param. If the game stores the row or
    /// text key on the addon, this is where the id path gets it without guessing
    /// which event handler is active.
    /// </summary>
    private unsafe void LogAddon(AddonArgs args)
    {
        if (!string.Equals(args.AddonName, "Talk", StringComparison.Ordinal))
            return;

        try
        {
            var addon = args.GetAddonPointer<AtkUnitBase>();
            if (addon is null)
                return;

            var talk = (AddonTalk*)addon;
            _log.Info("Talk probe addon: param {Param}, strings: {Strings}.",
                talk->Param,
                string.Join(" | ", new[]
                {
                    DescribeString(talk->String268),
                    DescribeString(talk->String2D0),
                    DescribeString(talk->String338),
                    DescribeString(talk->String408),
                    DescribeString(talk->String470),
                    DescribeString(talk->String4D8),
                    DescribeString(talk->String540),
                }));
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Talk probe addon read failed.");
        }
    }

    private static string DescribeString(FFXIVClientStructs.FFXIV.Client.System.String.Utf8String value)
    {
        var text = value.ToString().Trim();
        return text.Length == 0 ? "(empty)" : $"[{text.Length}] {text[..Math.Min(text.Length, 80)]}";
    }

    private static string Describe(TalkEventState state)
        => state.EventId == 0
            ? "none"
            : $"event {state.EventId}, content {state.ContentId}, entry {state.EntryId}, object {state.ObjectId}, current {state.CurrentEvent}, param {state.CurrentEventParam}";

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (!Enabled || _disposed)
            return;

        HookGuard.Run(_log, "Talk probe", () =>
        {
            _log.Debug("Talk probe triggered by {Addon} {Event}.", args.AddonName, eventType);
            LogAtkValues(args);
            LogAddon(args);
            LogCurrent();
        });
    }

    private unsafe void LogAtkValues(AddonArgs args)
    {
        AtkValue* values;
        uint count;

        switch (args)
        {
            case AddonSetupArgs setup when setup.AtkValues != IntPtr.Zero && setup.AtkValueCount > 0:
                values = (AtkValue*)setup.AtkValues;
                count = setup.AtkValueCount;
                break;

            case AddonRefreshArgs refresh when refresh.AtkValues != IntPtr.Zero && refresh.AtkValueCount > 0:
                values = (AtkValue*)refresh.AtkValues;
                count = refresh.AtkValueCount;
                break;

            default:
                return;
        }

        var formatted = FormatAtkValues(
            values,
            count,
            static text => Shorten(text),
            text => _lastDisplayedLine = text);

        _log.Info("Talk probe AtkValues: {Values}", formatted);
    }

    internal static unsafe string FormatAtkValues(
        AtkValue* values,
        uint count,
        Func<string?, string> formatString,
        Action<string?>? onFirstString = null)
    {
        if (values is null || count == 0)
            return string.Empty;

        var builder = new StringBuilder();
        for (uint i = 0; i < count; i++)
        {
            ref var value = ref values[i];
            if (i > 0)
                builder.Append(", ");

            builder.Append(i).Append(':');
            switch (value.Type)
            {
                case AtkValueType.Int:
                    builder.Append(value.Int);
                    break;
                case AtkValueType.UInt:
                    builder.Append(value.UInt);
                    break;
                case AtkValueType.Bool:
                    builder.Append(value.Bool);
                    break;
                case AtkValueType.Float:
                    builder.Append(value.Float);
                    break;
                case AtkValueType.Int64:
                    builder.Append(value.Int64);
                    break;
                case AtkValueType.UInt64:
                    builder.Append(value.UInt64);
                    break;
                case AtkValueType.String:
                case AtkValueType.ManagedString:
                {
                    var text = ReadAtkValueString(ref value);
                    if (i == 0)
                        onFirstString?.Invoke(text);

                    builder.Append(formatString(text));
                    break;
                }
                default:
                    builder.Append(value.Type);
                    break;
            }
        }

        return builder.ToString();
    }

    /// <summary>The text of a string AtkValue, read whole so an italic macro does not cut it.</summary>
    internal static unsafe string? ReadAtkValueString(ref AtkValue value)
    {
        if (!value.String.HasValue)
            return null;

        var text = MemoryHelper.ReadSeStringAsString(
            out _,
            (nint)value.String.Value,
            8192,
            false,
            string.Empty);

        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string Shorten(string? text)
        => string.IsNullOrEmpty(text)
            ? "(empty)"
            : text.Length <= 120 ? text : string.Concat(text.AsSpan(0, 120), "…");

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        _yieldHook?.Dispose();
        _yieldHook = null;

        foreach (var addon in Addons)
        {
            _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, addon, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, addon, _onAddonEvent);
        }
    }
}
#endif
