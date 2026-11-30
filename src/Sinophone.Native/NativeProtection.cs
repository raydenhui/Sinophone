namespace Sinophone.Native;

/// <summary>
/// Sheets and columns whose string cells are script data, not text for a player.
/// </summary>
/// <remarks>
/// Phase A starts with the two sheets whose string columns hold quest and talk opcodes. The
/// list grows only after a column is checked against the game's data; a column is never
/// assumed safe because its name looks like text.
/// </remarks>
public sealed class NativeProtection
{
    private readonly HashSet<string> _sheets;
    private readonly Dictionary<string, HashSet<int>> _columns;

    public NativeProtection(
        IEnumerable<string>? protectedSheets = null,
        IReadOnlyDictionary<string, IEnumerable<int>>? protectedColumns = null)
    {
        _sheets = new HashSet<string>(
            protectedSheets ?? DefaultSheets,
            StringComparer.OrdinalIgnoreCase);

        _columns = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        if (protectedColumns is null)
            return;

        foreach (var (sheet, columns) in protectedColumns)
            _columns[sheet] = new HashSet<int>(columns);
    }

    /// <summary>The default alpha list. It deliberately stays short.</summary>
    public static IReadOnlyList<string> DefaultSheets { get; } = ["Quest", "CustomTalk"];

    public static NativeProtection Default { get; } = new();

    public bool IsProtected(string sheet, int columnIndex)
        => _sheets.Contains(sheet)
           || (_columns.TryGetValue(sheet, out var columns) && columns.Contains(columnIndex));

    /// <summary>True when the whole sheet is protected, so the builder can skip the file.</summary>
    public bool BlocksSheet(string sheet) => _sheets.Contains(sheet);
}
