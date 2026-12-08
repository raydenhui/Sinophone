namespace Sinophone.Handlers;

/// <summary>
/// Which visual role a text node plays inside a selection dialog, so box sizing preserves
/// alignment without letting translated text clip or shift off-center.
/// </summary>
internal enum SelectionNodeRole
{
    Other,
    Prompt,
    Button,
    ListItem,
}

/// <summary>
/// Pure layout and change-detection helpers for <see cref="SelectionDialogHandler"/>.
/// Kept free of game pointers so every sizing and hashing rule is unit tested.
/// </summary>
internal static class SelectionLayoutPolicy
{
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    /// <summary>
    /// Computes the draw-time box size for a translated node. Buttons and list items keep at
    /// least their original English width/height so centered labels do not shift left and list
    /// row baselines stay aligned when Chinese text is shorter than English.
    /// </summary>
    public static (ushort Width, ushort Height) ComputeFittedBounds(
        SelectionNodeRole role,
        ushort originalWidth,
        ushort originalHeight,
        ushort measuredWidth,
        ushort measuredHeight)
    {
        return role switch
        {
            SelectionNodeRole.Button => (
                originalWidth > 0 ? Math.Max(originalWidth, measuredWidth) : measuredWidth,
                originalHeight > 0 ? Math.Max(originalHeight, measuredHeight) : measuredHeight),

            SelectionNodeRole.ListItem => (
                originalWidth > 0 ? Math.Max(originalWidth, measuredWidth) : measuredWidth,
                originalHeight > 0 ? Math.Max(originalHeight, measuredHeight) : measuredHeight),

            SelectionNodeRole.Prompt => (
                originalWidth > 0 ? Math.Max(originalWidth, measuredWidth) : measuredWidth,
                measuredHeight > 0 ? measuredHeight : originalHeight),

            _ => (
                measuredWidth > 0 ? measuredWidth : originalWidth,
                measuredHeight > 0 ? measuredHeight : originalHeight),
        };
    }

    /// <summary>
    /// Computes a zero-allocation FNV-1a 64-bit hash of raw node bytes so steady-state
    /// <c>PreDraw</c> checks detect list scrolling or late option population without decoding
    /// strings or walking the full node tree.
    /// </summary>
    public static ulong HashBytes(ReadOnlySpan<byte> bytes)
    {
        var hash = FnvOffsetBasis;
        for (var i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= FnvPrime;
        }

        return hash;
    }
}
