namespace Sinophone.Fonts;

public enum FontReloadGuardResult
{
    Allowed,
    Disposed,
    FrameworkUnloading,
    PenumbraActive,
    ReloadInProgress,
    UiUnavailable,
    UiNotReady,
}

/// <summary>
/// Pure lifecycle and guard rules for hot-reloading game fonts via <c>AtkModule</c>.
/// </summary>
public static class FontReloadPolicy
{
    public static FontReloadGuardResult EvaluateGuard(
        bool disposed,
        bool frameworkUnloading,
        bool penumbraSuppliesFonts,
        bool reloadInProgress,
        bool hasAtkModule,
        bool isUiReady)
    {
        if (disposed)
            return FontReloadGuardResult.Disposed;

        if (frameworkUnloading)
            return FontReloadGuardResult.FrameworkUnloading;

        if (penumbraSuppliesFonts)
            return FontReloadGuardResult.PenumbraActive;

        if (reloadInProgress)
            return FontReloadGuardResult.ReloadInProgress;

        if (!hasAtkModule)
            return FontReloadGuardResult.UiUnavailable;

        if (!isUiReady)
            return FontReloadGuardResult.UiNotReady;

        return FontReloadGuardResult.Allowed;
    }

    public static bool HasPendingChange(
        bool enabled,
        bool penumbraSuppliesFonts,
        string selectedPackId,
        string appliedPackId,
        bool packExists)
    {
        var selected = enabled ? (selectedPackId?.Trim() ?? string.Empty) : string.Empty;
        var applied = appliedPackId?.Trim() ?? string.Empty;

        if (penumbraSuppliesFonts || selected.Length == 0)
            return applied.Length > 0;

        if (!packExists)
            return false;

        return !string.Equals(selected, applied, StringComparison.Ordinal);
    }

    /// <summary>
    /// Packs already read by FFXIV in the current session may still have open handles until
    /// unloaded, so disk deletion is deferred to disposal rather than deleting active files.
    /// </summary>
    public static bool CanRemoveImmediately(string packId, bool wasServedInSession)
        => string.IsNullOrWhiteSpace(packId) || !wasServedInSession;
}
