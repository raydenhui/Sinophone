using Sinophone.Data;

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
/// Pure layout, change-detection, and selector-pairing helpers for
/// <see cref="SelectionDialogHandler"/>. Kept free of game pointers so every sizing, hashing,
/// and option-verification rule is unit tested.
/// </summary>
internal static class SelectionLayoutPolicy
{
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    /// <summary>
    /// Maps an ATK component's runtime <see cref="ComponentType"/> to its visual text role so
    /// radio buttons (such as <c>DifficultySelectYesNo</c> difficulty options) and untyped buttons
    /// discovered during the node tree walk keep button/list-item layout bounds.
    /// </summary>
    public static SelectionNodeRole RoleForComponentType(ComponentType componentType)
        => componentType switch
        {
            ComponentType.Button
                or ComponentType.CheckBox
                or ComponentType.RadioButton
                or ComponentType.HoldButton => SelectionNodeRole.Button,
            ComponentType.ListItemRenderer => SelectionNodeRole.ListItem,
            _ => SelectionNodeRole.Other,
        };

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

    /// <summary>
    /// Pairs <see cref="EventHandlerSelector"/> options with <c>PopupMenu.EntryNames</c> text,
    /// verifying each option against its live sheet row text when available so filtered/reordered
    /// menus and <c>CustomTalk.SubOption</c> entries resolve accurately and never assign a
    /// neighbor's row ID to an unrelated entry (such as "Cancel").
    /// </summary>
    public static Dictionary<string, DialogueRowId>? BuildSelectorRowMap(
        IReadOnlyList<SelectionSelectorOption> selectorOptions,
        IReadOnlyList<string> popupEntryTexts,
        Func<DialogueRowId, string, RowTextMatch> verifyRowText)
    {
        if (selectorOptions.Count == 0 || popupEntryTexts.Count == 0)
            return null;

        var entryKeys = new string[popupEntryTexts.Count];
        for (var i = 0; i < popupEntryTexts.Count; i++)
            entryKeys[i] = MacroNormalizer.NormalizeKey(popupEntryTexts[i]);

        var map = new Dictionary<string, DialogueRowId>(StringComparer.Ordinal);
        var conflicts = new HashSet<string>(StringComparer.Ordinal);

        foreach (var option in selectorOptions)
        {
            if (option.Row is not { } primaryRow)
                continue;

            var hasSecondary = SelectionEventSurfaces.TryGetSecondaryRow(primaryRow, out var secondaryRow);
            var matched = false;

            // Fast path: check the aligned popup entry first.
            if (option.Index >= 0 && option.Index < entryKeys.Length)
            {
                var alignedKey = entryKeys[option.Index];
                if (alignedKey.Length > 0)
                {
                    var primaryCheck = verifyRowText(primaryRow, popupEntryTexts[option.Index]);
                    if (primaryCheck == RowTextMatch.Matched)
                    {
                        AddCandidate(map, conflicts, alignedKey, primaryRow);
                        matched = true;
                    }
                    else if (hasSecondary
                             && verifyRowText(secondaryRow, popupEntryTexts[option.Index]) == RowTextMatch.Matched)
                    {
                        AddCandidate(map, conflicts, alignedKey, secondaryRow);
                        matched = true;
                    }
                    else if (primaryCheck == RowTextMatch.Unavailable)
                    {
                        AddCandidate(map, conflicts, alignedKey, primaryRow);
                        matched = true;
                    }
                }
            }

            if (matched)
                continue;

            // Shifted or filtered menu: scan all popup entries for a verified sheet-text match
            // (covering both primary and secondary fields such as CustomTalk.SubOption).
            for (var i = 0; i < entryKeys.Length; i++)
            {
                var key = entryKeys[i];
                if (key.Length == 0)
                    continue;

                if (verifyRowText(primaryRow, popupEntryTexts[i]) == RowTextMatch.Matched)
                {
                    AddCandidate(map, conflicts, key, primaryRow);
                }
                else if (hasSecondary
                         && verifyRowText(secondaryRow, popupEntryTexts[i]) == RowTextMatch.Matched)
                {
                    AddCandidate(map, conflicts, key, secondaryRow);
                }
            }
        }

        return map.Count > 0 ? map : null;
    }

    private static void AddCandidate(
        Dictionary<string, DialogueRowId> map,
        HashSet<string> conflicts,
        string key,
        DialogueRowId row)
    {
        if (conflicts.Contains(key))
            return;

        if (map.TryGetValue(key, out var existingRow))
        {
            if (existingRow != row)
            {
                map.Remove(key);
                conflicts.Add(key);
            }

            return;
        }

        map[key] = row;
    }
}
