using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.Scheduler.Clip;

namespace Sinophone.Handlers;

/// <summary>
/// Row identity captured while <c>InstanceContentTextClip.Publish</c> runs synchronously on the
/// main thread. Restored when <c>Publish</c> returns so nested calls stay isolated and stale clip
/// state never leaks into unrelated battle-talk or subtitle lines.
/// </summary>
internal readonly record struct InstanceContentTextClipSnapshot(
    uint RowId,
    uint BNpcNameRowId,
    bool IsSubtitle)
{
    public bool HasRow => RowId > 0;

    internal static InstanceContentTextClipSnapshot? FromClipValues(
        uint resolvedRowId,
        uint resolvedBNpcNameRowId,
        uint typedRowId,
        uint typedBNpcNameRowId,
        bool isSubtitle)
    {
        var rowId = resolvedRowId > 0 ? resolvedRowId : typedRowId;
        if (rowId == 0)
            return null;

        var bNpcNameRowId = resolvedBNpcNameRowId > 0 ? resolvedBNpcNameRowId : typedBNpcNameRowId;
        return new InstanceContentTextClipSnapshot(rowId, bNpcNameRowId, isSubtitle);
    }
}

/// <summary>
/// Hooks <c>InstanceContentTextClip.StaticVirtualTablePointer-&gt;Publish</c> so synchronous
/// <c>ShowBattleTalkImage</c> and <c>TalkSubtitle</c> calls can read the active
/// <c>InstanceContentTextData</c> row id and <c>BNpcName</c> speaker row id. Fails open when the
/// vtable is unavailable or hooking fails.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class InstanceContentTextClipTracker : IDisposable
{
    private readonly PluginLog _log;
    private readonly Configuration _configuration;
    private Hook<PublishDelegate>? _hook;
    private bool _disposed;

    private unsafe delegate void PublishDelegate(InstanceContentTextClip* clip);

    public InstanceContentTextClipTracker(
        IGameInteropProvider interop,
        Configuration configuration,
        IPluginLog log)
    {
        _configuration = configuration;
        _log = new PluginLog(log, configuration, LogCategory.Dialogue);
        InstallHook(interop);
    }

    internal InstanceContentTextClipSnapshot? Current { get; private set; }

    internal bool IsHooked => _hook is not null;

    private unsafe void InstallHook(IGameInteropProvider interop)
    {
        try
        {
            var table = InstanceContentTextClip.StaticVirtualTablePointer;
            var address = table is null ? 0 : (nint)table->Publish;
            if (address == 0)
            {
                _log.Warning("Instance content text clip tracker: Publish address is unavailable; using director/text fallback.");
                return;
            }

            _hook = interop.HookFromAddress<PublishDelegate>(address, OnPublish);
            _hook.Enable();
            _log.Debug("Instance content text clip tracker: hooked Publish at {Address:X}.", address);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Instance content text clip tracker: could not hook Publish; using director/text fallback.");
        }
    }

    private unsafe void OnPublish(InstanceContentTextClip* clip)
    {
        var hook = _hook;
        if (hook is null)
            return;

        if (_disposed || !_configuration.Enabled || clip is null)
        {
            hook.Original(clip);
            return;
        }

        var previous = Current;
        var updated = false;

        try
        {
            var typedData = clip->TypedData;
            var typedRowId = typedData is null ? 0u : typedData->RowId;
            var typedBNpcNameRowId = typedData is null ? 0u : typedData->BNpcNameRowId;
            var isSubtitle = typedData is not null
                             && typedData->DisplayMode == InstanceContentTextClip.InstanceContentTextDisplayMode.TalkSubtitle;

            var snapshot = InstanceContentTextClipSnapshot.FromClipValues(
                clip->ResolvedRowId,
                clip->ResolvedBNpcNameRowId,
                typedRowId,
                typedBNpcNameRowId,
                isSubtitle);

            if (snapshot is not null)
            {
                Current = snapshot;
                updated = true;
            }
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Instance content text clip tracker: could not read clip state; leaving fallback lookup.");
        }

        try
        {
            hook.Original(clip);
        }
        finally
        {
            if (updated)
                Current = previous;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Current = null;
        _hook?.Dispose();
        _hook = null;
    }
}
