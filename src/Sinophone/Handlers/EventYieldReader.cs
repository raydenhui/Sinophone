using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Network;
using Sinophone.Diagnostics;

namespace Sinophone.Handlers;

/// <summary>
/// Captures recent event yields from <c>PacketDispatcher.HandleEventYieldPacket</c> so
/// <see cref="TalkEventReader"/> can prefer the exact <c>LuaTexts[yieldId]</c> entry before
/// falling back to value matching. Fails open when the address is unavailable or hooking fails.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class EventYieldReader : IDisposable
{
    private readonly PluginLog _log;
    private readonly Configuration _configuration;
    private readonly YieldHistory _history = new();
    private Hook<HandleEventYieldPacketDelegate>? _hook;
    private bool _disposed;

    private unsafe delegate void HandleEventYieldPacketDelegate(
        EventId eventId,
        short scene,
        byte yieldId,
        int* intParams,
        byte intParamCount);

    public EventYieldReader(
        IGameInteropProvider interop,
        Configuration configuration,
        IPluginLog log)
    {
        _configuration = configuration;
        _log = new PluginLog(log, configuration, LogCategory.Dialogue);
        InstallHook(interop);
    }

    public int Count => _history.Count;

    internal IReadOnlyList<YieldRecord> Snapshot() => _history.Snapshot();

    public void Clear() => _history.Clear();

    private unsafe void InstallHook(IGameInteropProvider interop)
    {
        try
        {
            var address = (nint)PacketDispatcher.MemberFunctionPointers.HandleEventYieldPacket;
            if (address == 0)
            {
                _log.Warning("Event yield reader: HandleEventYieldPacket address is unavailable; using text fallback.");
                return;
            }

            _hook = interop.HookFromAddress<HandleEventYieldPacketDelegate>(address, OnYield);
            _hook.Enable();
            _log.Debug("Event yield reader: hook installed at {Address:X}.", address);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Event yield reader: could not hook HandleEventYieldPacket; using text fallback.");
        }
    }

    private unsafe void OnYield(
        EventId eventId,
        short scene,
        byte yieldId,
        int* intParams,
        byte intParamCount)
    {
        var hook = _hook;
        try
        {
            if (!_disposed && _configuration.Enabled)
            {
                var count = intParams is null ? 0 : intParamCount;
                var parameters = count == 0 ? [] : new int[count];
                for (var i = 0; i < count; i++)
                    parameters[i] = intParams[i];

                HookGuard.Run(_log, "Event yield", () => RecordYield(eventId.Id, scene, yieldId, parameters));
            }
        }
        finally
        {
            hook?.Original(eventId, scene, yieldId, intParams, intParamCount);
        }
    }

    private void RecordYield(uint eventId, short scene, byte yieldId, int[] parameters)
        => _history.Add(new YieldRecord(eventId, scene, yieldId, parameters, Environment.TickCount64));

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _hook?.Dispose();
        _hook = null;
        _history.Clear();
    }
}
