namespace Sinophone.Native;

/// <summary>
/// Sheets and columns whose string cells are script data, not text for a player.
/// </summary>
/// <remarks>
/// Every entry is verified against live game data; a column is never assumed safe from its name
/// alone.
/// </remarks>
public sealed class NativeProtection
{
    private readonly HashSet<string> _sheets;
    private readonly Dictionary<string, HashSet<int>> _columns;
    private readonly bool _blockUnlistedTextCommandSheets;

    public NativeProtection(
        IEnumerable<string>? protectedSheets = null,
        IReadOnlyDictionary<string, IEnumerable<int>>? protectedColumns = null,
        bool blockUnlistedTextCommandSheets = false)
    {
        _sheets = new HashSet<string>(
            protectedSheets ?? DefaultSheets,
            StringComparer.OrdinalIgnoreCase);
        _blockUnlistedTextCommandSheets = blockUnlistedTextCommandSheets;

        _columns = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        if (protectedColumns is null)
            return;

        foreach (var (sheet, columns) in protectedColumns)
            _columns[sheet] = new HashSet<int>(columns);
    }

    /// <summary>
    /// Sheets blocked from native-page replacement. CN raw pages replace global sqex.to URLs in
    /// <c>WebURL</c>, English slash subcommands in <c>TextCommandParam</c>, and server names in
    /// <c>World</c> (matched by Honorific on <c>CharacterInspect</c>).
    /// </summary>
    public static IReadOnlyList<string> DefaultSheets { get; } =
    [
        "WebURL",
        "TextCommandParam",
        "World",
    ];

    /// <summary>
    /// Verified non-display string columns (script opcodes, internal IDs, audio/VFX paths,
    /// slash commands, and short codes) that must keep the live client's bytes.
    /// </summary>
    private static readonly Dictionary<string, IEnumerable<int>> DefaultColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        // Col 2 is the internal script Name and 3..32 are script instructions; 64/65 are display options.
        ["CustomTalk"] = Enumerable.Range(2, 31),
        // Col 1 is internal Id and 50..149 are script instructions; 0 is display Name.
        ["Quest"] = [1, .. Enumerable.Range(50, 100)],
        // Col 1 is WarpName and 3..12 are script functions; 23..25 are Question/Yes/No.
        ["WarpLogic"] = [1, .. Enumerable.Range(3, 10)],
        ["Mount"] = Enumerable.Range(18, 3),
        ["QTE"] = Enumerable.Range(6, 3),
        ["ChatBubbleType"] = Enumerable.Range(2, 3),
        ["LotteryExchangeShop"] = [129],
        ["Perform"] = [0],
        ["PerformGuideScore"] = [0],
        ["Aetheryte"] = [17],
        ["Hud"] = [1, 2],
        ["ConfigKey"] = [0],
        ["ContentFinderCondition"] = [0],
        ["ContentGauge"] = [4],
        ["GroupPoseFrame"] = [2],
        ["Snipe"] = Enumerable.Range(11, 4),
        ["EventVfx"] = [2],
        ["ClassJob"] = [1, 30],
        ["MKDSupportJob"] = [4],
        ["MYCWarResultNotebook"] = [8],
        // Keep English commands and aliases; only col 7 (Description) translates.
        ["TextCommand"] = [5, 6, 8, 9],
        // Keep Dawntrail Ambitious/Modest Lure chat messages (cols 1..3) English for AutoHook
        // and GatherBuddyReborn; only col 0 (Fishing Log description Text) translates.
        ["FishParameter"] = [1, 2, 3],
    };

    public static NativeProtection Default { get; } = new(
        protectedSheets: DefaultSheets,
        protectedColumns: DefaultColumns,
        blockUnlistedTextCommandSheets: true);

    public bool IsProtected(string sheet, int columnIndex)
        => IsBlockedSheet(sheet)
           || (_columns.TryGetValue(sheet, out var columns) && columns.Contains(columnIndex));

    /// <summary>True when the whole sheet is blocked from native-page replacement.</summary>
    public bool IsBlockedSheet(string sheetName)
        => !string.IsNullOrEmpty(sheetName)
           && (_sheets.Contains(sheetName)
               || (_blockUnlistedTextCommandSheets
                   && sheetName.StartsWith("TextCommand", StringComparison.OrdinalIgnoreCase)
                   && !string.Equals(sheetName, "TextCommand", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Alias for <see cref="IsBlockedSheet"/> kept for compatibility.</summary>
    public bool BlocksSheet(string sheet) => IsBlockedSheet(sheet);

    /// <summary>True when the sheet is blocked or defines any protected column indices.</summary>
    public bool HasProtectedColumns(string sheetName)
        => !string.IsNullOrEmpty(sheetName)
           && (IsBlockedSheet(sheetName) || _columns.ContainsKey(sheetName));

    /// <summary>Enumerates every configured protected (sheet, EXH column index) entry.</summary>
    public IEnumerable<(string Sheet, int ColumnIndex)> EnumerateProtectedColumns()
    {
        foreach (var (sheet, columns) in _columns)
        {
            foreach (var columnIndex in columns)
                yield return (sheet, columnIndex);
        }
    }

    /// <summary>
    /// Returns the string-column slot indices (<c>0..StringColumns.Length - 1</c>) allowed for
    /// <paramref name="sheetName"/> after removing protected columns and intersecting with
    /// <paramref name="requestedSlots"/>. Returns <see langword="null"/> when every string slot is
    /// allowed and unprotected, or an empty set when the sheet or every slot is blocked.
    /// </summary>
    public HashSet<int>? AllowedStringSlotsFor(
        string sheetName,
        ExhSchema schema,
        IReadOnlySet<int>? requestedSlots = null)
    {
        if (IsBlockedSheet(sheetName))
            return [];

        var totalSlots = schema.StringColumns.Length;
        if (totalSlots == 0)
            return null;

        _columns.TryGetValue(sheetName, out var protectedCols);
        if (protectedCols is null && requestedSlots is null)
            return null;

        var allowed = new HashSet<int>(totalSlots);
        for (var slot = 0; slot < totalSlots; slot++)
        {
            if (requestedSlots is not null && !requestedSlots.Contains(slot))
                continue;

            var columnIndex = schema.StringColumns[slot].Index;
            if (protectedCols is not null && protectedCols.Contains(columnIndex))
                continue;

            allowed.Add(slot);
        }

        return allowed.Count == totalSlots ? null : allowed;
    }
}
