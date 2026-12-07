namespace Sinophone.NativeUi;

/// <summary>
/// Tracks staged vs. active game-page configurations so editing multiple component modes does
/// not trigger repeated background rebuilds until the user clicks Apply.
/// </summary>
internal sealed class NativePageApplyState
{
    public string ServingKey { get; private set; } = string.Empty;

    public string DesiredKey { get; private set; } = string.Empty;

    public bool AwaitingManualApply { get; private set; }

    public bool AutoPrepare { get; private set; } = true;

    public bool HasEverActivatedOrPrepared { get; private set; }

    public void SetDesiredKey(string desiredKey)
        => DesiredKey = desiredKey ?? string.Empty;

    public void MarkSettingsChanged(bool pageSettingsChanged, bool enabled)
    {
        if (!enabled)
        {
            AwaitingManualApply = false;
            return;
        }

        if (pageSettingsChanged && HasEverActivatedOrPrepared)
            AwaitingManualApply = true;
    }

    public void ApplyNow()
    {
        AwaitingManualApply = false;
        AutoPrepare = true;
    }

    public void MarkServing(string key)
    {
        var normalized = key ?? string.Empty;
        ServingKey = normalized;
        HasEverActivatedOrPrepared = true;

        if (DesiredKey.Length == 0 || string.Equals(normalized, DesiredKey, StringComparison.Ordinal))
            AwaitingManualApply = false;
    }

    public void RequestRebuild()
    {
        AwaitingManualApply = false;
        AutoPrepare = true;
        ServingKey = string.Empty;
        HasEverActivatedOrPrepared = true;
    }

    public void PauseServing()
        => ServingKey = string.Empty;

    public void DisableAutoPrepare()
    {
        AutoPrepare = false;
        AwaitingManualApply = false;
        ServingKey = string.Empty;
    }

    public bool HasPendingChanges(string currentDesiredKey, bool enabled)
        => AwaitingManualApply
           && enabled
           && !string.Equals(currentDesiredKey ?? string.Empty, ServingKey, StringComparison.Ordinal);

    public bool ShouldPrepare(string currentDesiredKey, bool enabled)
        => enabled
           && AutoPrepare
           && !AwaitingManualApply
           && !string.Equals(currentDesiredKey ?? string.Empty, ServingKey, StringComparison.Ordinal);
}
