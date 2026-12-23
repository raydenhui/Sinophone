using System.Numerics;

namespace Sinophone.Display;

/// <summary>
/// Thread-safe bitmask tracking which <see cref="TranslationSurface"/> values are temporarily
/// paused in English by the quick-toggle overlay button. Never persisted to disk.
/// </summary>
public sealed class QuickToggleState
{
    private ulong _pausedMask;

    /// <summary>Returns the single-bit mask for <paramref name="surface"/>, or <c>0</c> if out of range.</summary>
    public static ulong SurfaceMask(TranslationSurface surface)
        => (uint)surface < 64 ? 1UL << (int)surface : 0UL;

    /// <summary>True when <paramref name="mask"/> contains the bit for <paramref name="surface"/>.</summary>
    public static bool ContainsSurface(ulong mask, TranslationSurface surface)
        => (mask & SurfaceMask(surface)) != 0UL;

    /// <summary>True when <paramref name="surface"/> is currently paused.</summary>
    public bool IsPaused(TranslationSurface surface)
        => ContainsSurface(Volatile.Read(ref _pausedMask), surface);

    /// <summary>Snapshot of the paused surface bitmask.</summary>
    public ulong PausedMask => Volatile.Read(ref _pausedMask);

    /// <summary>True when at least one surface is temporarily paused.</summary>
    public bool AnyPaused => Volatile.Read(ref _pausedMask) != 0UL;

    /// <summary>Number of surfaces currently paused.</summary>
    public int PausedCount => BitOperations.PopCount(Volatile.Read(ref _pausedMask));

    /// <summary>
    /// Toggles all surfaces in <paramref name="eligibleMask"/> together.
    /// If every eligible surface is already paused, clears those bits and returns <c>false</c>
    /// (back to Chinese). Otherwise sets all eligible bits and returns <c>true</c> (paused in English).
    /// </summary>
    public bool ToggleMask(ulong eligibleMask)
    {
        if (eligibleMask == 0UL)
            return false;

        while (true)
        {
            var current = Volatile.Read(ref _pausedMask);
            var allPaused = (current & eligibleMask) == eligibleMask;
            var next = allPaused
                ? current & ~eligibleMask
                : current | eligibleMask;

            if (Interlocked.CompareExchange(ref _pausedMask, next, current) == current)
                return !allPaused;
        }
    }

    /// <summary>Builds a mask from <paramref name="surfaces"/> and toggles them atomically.</summary>
    public bool ToggleGroup(ReadOnlySpan<TranslationSurface> surfaces)
    {
        ulong mask = 0UL;
        for (var i = 0; i < surfaces.Length; i++)
            mask |= SurfaceMask(surfaces[i]);

        return ToggleMask(mask);
    }

    /// <summary>Clears all paused surfaces and returns the previously paused bitmask.</summary>
    public ulong Clear()
        => Interlocked.Exchange(ref _pausedMask, 0UL);

    /// <summary>
    /// Clears any paused surface for which <paramref name="isEligible"/> returns <c>false</c>,
    /// and returns the bitmask of surfaces that were removed.
    /// </summary>
    public ulong PruneIneligible(Func<TranslationSurface, bool> isEligible)
    {
        ArgumentNullException.ThrowIfNull(isEligible);

        while (true)
        {
            var current = Volatile.Read(ref _pausedMask);
            if (current == 0UL)
                return 0UL;

            ulong removed = 0UL;
            var remaining = current;
            while (remaining != 0UL)
            {
                var bitIndex = BitOperations.TrailingZeroCount(remaining);
                var bit = 1UL << bitIndex;
                remaining &= remaining - 1;

                if (!isEligible((TranslationSurface)bitIndex))
                    removed |= bit;
            }

            if (removed == 0UL)
                return 0UL;

            var next = current & ~removed;
            if (Interlocked.CompareExchange(ref _pausedMask, next, current) == current)
                return removed;
        }
    }
}

/// <summary>
/// Process-wide quick-toggle runtime state read by <see cref="NativeUiPolicy.ModeFor"/>.
/// Kept separate from saved configuration so pauses reset cleanly on plugin unload or disable.
/// </summary>
public static class QuickToggleRuntime
{
    public static QuickToggleState State { get; } = new();

    public static bool IsPaused(TranslationSurface surface) => State.IsPaused(surface);

    public static void Reset() => State.Clear();
}
