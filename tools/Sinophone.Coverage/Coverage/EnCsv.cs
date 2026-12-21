using System.Text.RegularExpressions;
using Sinophone.Data;

namespace Sinophone.Coverage;

/// <summary>
/// One sheet of the English datamining dump, read as the slots the store pairs with the artifact.
/// </summary>
/// <remarks>
/// The English dump is the only English source the plugin has offline: the artifact stores the
/// Chinese keyed by row id. Columns are resolved by name so a multi-slot field taken from
/// <c>Text[0]</c>, <c>Text[1]</c>, and so on keeps the artifact's slot order.
/// </remarks>
internal sealed class EnCsv
{
    private readonly Dictionary<uint, string[]> _slots;

    private EnCsv(int[] columns, Dictionary<uint, string[]> slots)
    {
        Columns = columns;
        _slots = slots;
    }

    /// <summary>Column indices the sheet's field was found at, in slot order.</summary>
    public int[] Columns { get; }

    public int SlotCount => Columns.Length;

    public static EnCsv Load(string path, string field)
    {
        var rows = Csv.Parse(File.ReadAllText(path));
        var headerIndex = rows.FindIndex(row => row.Length > 0 && row[0].Trim() == "#");
        if (headerIndex < 0)
            throw new InvalidDataException($"{Path.GetFileName(path)} has no '#' header row.");

        var header = rows[headerIndex];
        var columns = ResolveColumns(header, field);
        if (columns.Length == 0)
            throw new InvalidDataException(
                $"{Path.GetFileName(path)} has no column for '{field}'. Header: {string.Join(", ", header.Take(12))}");

        var slots = new Dictionary<uint, string[]>(rows.Count);
        for (var i = headerIndex + 1; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Length == 0 || !uint.TryParse(row[0].Trim(), out var rowId))
                continue;

            var texts = new string[columns.Length];
            for (var c = 0; c < columns.Length; c++)
                texts[c] = columns[c] < row.Length ? row[columns[c]] : string.Empty;

            slots[rowId] = texts;
        }

        return new EnCsv(columns, slots);
    }

    public bool TryGetSlots(uint rowId, out string[] texts) => _slots.TryGetValue(rowId, out texts!);

    /// <summary>
    /// Finds the field's columns: <c>Text</c> alone, or <c>Text[0]</c>, <c>Text[1]</c>… in slot
    /// order for a field the dump splits.
    /// </summary>
    private static int[] ResolveColumns(string[] header, string field)
    {
        var exact = Array.FindIndex(header, name => string.Equals(name.Trim(), field, StringComparison.OrdinalIgnoreCase));
        if (exact >= 0)
            return [exact];

        var numbered = new List<(int Slot, int Column)>();
        for (var i = 0; i < header.Length; i++)
        {
            var name = header[i].Trim();
            if (!name.StartsWith(field + "[", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(']'))
                continue;

            if (int.TryParse(name[(field.Length + 1)..^1], out var slot))
                numbered.Add((slot, i));
        }

        return numbered.OrderBy(entry => entry.Slot).Select(entry => entry.Column).ToArray();
    }
}

/// <summary>A sheet descriptor over the English dump, so the store indexes without the game.</summary>
internal sealed class EnCsvSheetDescriptor : ISheetDescriptor, IParameterizedTemplateDescriptor
{
    private readonly EnCsv _csv;

    public EnCsvSheetDescriptor(string name, string fieldName, bool isNameSheet, EnCsv csv)
    {
        Name = name;
        FieldName = fieldName;
        IsNameSheet = isNameSheet;
        _csv = csv;
    }

    public string Name { get; }

    public string FieldName { get; }

    public bool IsNameSheet { get; }

    /// <summary>
    /// Builds the Addon match template from the dump text, where the game fills a value at the
    /// literal word <c>UNKNOWN</c>. The live client builds the same template from the SeString's
    /// parameter macros; the dump has no macros, so the word is the only thing to go on.
    /// </summary>
    public bool TryBuildTemplate(uint rowId, out AddonParameterTemplate template)
    {
        template = null!;

        if (!_csv.TryGetSlots(rowId, out var slots) || slots.Length == 0)
            return false;

        var text = slots[0];
        if (text.Length == 0)
            return false;

        // Two shapes carry a value: the word UNKNOWN, and a run of two spaces where the game
        // splices an item or a name. Both are wildcards in the template.
        string built;
        if (Regex.IsMatch(text, @"\s{2,}", RegexOptions.CultureInvariant))
            built = ScriptTextTemplate.BuildBlankGapTemplate(text);
        else if (text.Contains("UNKNOWN", StringComparison.Ordinal))
            built = ScriptTextTemplate.BuildLooseFromPlainText(text);
        else
            return false;
        if (built.Length == 0)
            return false;

        var indices = new int[built.Count(character => character == ScriptTextTemplate.Wildcard)];
        Array.Fill(indices, -1);
        template = new AddonParameterTemplate(built, indices);
        return true;
    }

    public bool TryExtract(uint rowId, out IReadOnlyList<IReadOnlyList<string>> texts)
    {
        if (!_csv.TryGetSlots(rowId, out var slots))
        {
            texts = [];
            return false;
        }

        var variants = new IReadOnlyList<string>[slots.Length];
        for (var i = 0; i < slots.Length; i++)
            variants[i] = SplitConditionals(slots[i]);

        texts = variants;
        return true;
    }

    /// <summary>
    /// One string per conditional branch, so a row with a gender conditional gets a key for each
    /// wording the game can show. The live extractor does the same from the SeString.
    /// </summary>
    private static IReadOnlyList<string> SplitConditionals(string text)
    {
        if (!ConditionalText.HasConditional(text))
            return [text];

        var first = ConditionalText.Resolve(text, _ => true);
        var second = ConditionalText.Resolve(text, _ => false);
        return string.Equals(first, second, StringComparison.Ordinal) ? [first] : [first, second];
    }
}

/// <summary>
/// Multi-column named reader over a datamining CSV, used by <see cref="InGameTextEvaluator"/> and
/// <see cref="NativePageEvaluator"/> to read arbitrary columns without re-parsing the file.
/// </summary>
internal sealed class EnCsvTable
{
    private readonly Dictionary<string, int> _columns;
    private readonly Dictionary<uint, string[]> _rows;
    private readonly List<uint> _rowOrder;

    private EnCsvTable(
        Dictionary<string, int> columns,
        Dictionary<uint, string[]> rows,
        List<uint> rowOrder)
    {
        _columns = columns;
        _rows = rows;
        _rowOrder = rowOrder;
    }

    public int RowCount => _rows.Count;

    public IReadOnlyList<uint> RowIds => _rowOrder;

    public static EnCsvTable Load(string path)
        => Parse(File.ReadAllText(path), Path.GetFileName(path));

    public static EnCsvTable Parse(string content, string sourceName = "<memory>")
    {
        var parsed = Csv.Parse(content);
        var headerIndex = parsed.FindIndex(row => row.Length > 0 && row[0].Trim() == "#");
        if (headerIndex < 0)
            throw new InvalidDataException($"{sourceName} has no '#' header row.");

        var header = parsed[headerIndex];
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Length; i++)
        {
            var name = header[i].Trim();
            if (name.Length > 0 && !columns.ContainsKey(name))
                columns[name] = i;
        }

        var rows = new Dictionary<uint, string[]>(parsed.Count);
        var order = new List<uint>(parsed.Count);
        for (var i = headerIndex + 1; i < parsed.Count; i++)
        {
            var row = parsed[i];
            if (row.Length == 0 || !uint.TryParse(row[0].Trim(), out var rowId))
                continue;

            if (!rows.ContainsKey(rowId))
                order.Add(rowId);
            rows[rowId] = row;
        }

        return new EnCsvTable(columns, rows, order);
    }

    public bool TryGetColumnIndex(string columnName, out int index)
        => _columns.TryGetValue(columnName, out index);

    public string GetValue(uint rowId, string columnName)
    {
        if (!_columns.TryGetValue(columnName, out var index) || !_rows.TryGetValue(rowId, out var row))
            return string.Empty;

        return index < row.Length ? row[index] : string.Empty;
    }

    public string GetValueOrFirst(uint rowId, params string[] candidateColumns)
    {
        foreach (var col in candidateColumns)
        {
            if (_columns.TryGetValue(col, out var index) && _rows.TryGetValue(rowId, out var row))
                return index < row.Length ? row[index] : string.Empty;
        }

        return string.Empty;
    }

    public List<(uint Id, string Value)> ReadColumn(params string[] candidateColumns)
    {
        var colIndex = -1;
        foreach (var col in candidateColumns)
        {
            if (_columns.TryGetValue(col, out colIndex))
                break;
        }

        var list = new List<(uint Id, string Value)>();
        if (colIndex < 0)
            return list;

        foreach (var id in _rowOrder)
        {
            var row = _rows[id];
            var value = colIndex < row.Length ? row[colIndex] : string.Empty;
            if (!string.IsNullOrWhiteSpace(value))
                list.Add((id, value));
        }

        return list;
    }

    public List<(uint Id, string Col1, string Col2)> ReadTwoColumns(string col1, string col2)
    {
        var idx1 = _columns.TryGetValue(col1, out var i1) ? i1 : -1;
        var idx2 = _columns.TryGetValue(col2, out var i2) ? i2 : -1;
        var list = new List<(uint Id, string Col1, string Col2)>();
        if (idx1 < 0 && idx2 < 0)
            return list;

        foreach (var id in _rowOrder)
        {
            var row = _rows[id];
            var v1 = idx1 >= 0 && idx1 < row.Length ? row[idx1] : string.Empty;
            var v2 = idx2 >= 0 && idx2 < row.Length ? row[idx2] : string.Empty;
            if (!string.IsNullOrWhiteSpace(v1) || !string.IsNullOrWhiteSpace(v2))
                list.Add((id, v1, v2));
        }

        return list;
    }

    public List<(uint Id, string Col1, string Col2, string Col3)> ReadThreeColumns(
        string col1,
        string col2,
        string col3)
    {
        var idx1 = _columns.TryGetValue(col1, out var i1) ? i1 : -1;
        var idx2 = _columns.TryGetValue(col2, out var i2) ? i2 : -1;
        var idx3 = _columns.TryGetValue(col3, out var i3) ? i3 : -1;
        var list = new List<(uint Id, string Col1, string Col2, string Col3)>();
        if (idx1 < 0 && idx2 < 0 && idx3 < 0)
            return list;

        foreach (var id in _rowOrder)
        {
            var row = _rows[id];
            var v1 = idx1 >= 0 && idx1 < row.Length ? row[idx1] : string.Empty;
            var v2 = idx2 >= 0 && idx2 < row.Length ? row[idx2] : string.Empty;
            var v3 = idx3 >= 0 && idx3 < row.Length ? row[idx3] : string.Empty;
            if (!string.IsNullOrWhiteSpace(v1)
                || !string.IsNullOrWhiteSpace(v2)
                || !string.IsNullOrWhiteSpace(v3))
            {
                list.Add((id, v1, v2, v3));
            }
        }

        return list;
    }
}
