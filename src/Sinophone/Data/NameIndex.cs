namespace Sinophone.Data;

internal enum NameMatch
{
    None,
    Exact,
    Trimmed,
}

/// <summary>
/// Chinese names keyed by the English name and by the sheet row the game names. Names are matched
/// without case: the sheet stores generic NPC names in lower case ("skywatcher") and the game
/// shows them capitalised ("Skywatcher").
/// </summary>
internal sealed class NameIndex
{
    private static readonly string[] SpeakerSheetPriority =
    [
        "ENpcResident",
        "SnipeTalkName",
        "BNpcName",
        "EObjName",
    ];

    private readonly Dictionary<string, string> _byText = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _speakerAliases = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string>> _bySheetText = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Sheet, uint RowId), string> _byRow = new();
    private Dictionary<string, string>? _englishByChinese;

    public int Count => _byText.Count;

    internal bool HasEnglishSpeakerLookup => Volatile.Read(ref _englishByChinese) is not null;

    public KanaTextAdd AddText(string key, string display)
    {
        Volatile.Write(ref _englishByChinese, null);
        return KanaText.TryAddPreferred(_byText, key, display);
    }

    /// <summary>Records a sheet-scoped name lookup so colliding sheets never shadow each other.</summary>
    public KanaTextAdd AddSheetText(string sheet, string key, string display)
    {
        Volatile.Write(ref _englishByChinese, null);
        if (!_bySheetText.TryGetValue(sheet, out var map))
        {
            map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _bySheetText[sheet] = map;
        }

        return KanaText.TryAddPreferred(map, key, display);
    }

    public bool HasSheetText(string sheet)
        => _bySheetText.ContainsKey(sheet);

    public bool TryGetSheetText(string sheet, string key, out string stored)
    {
        if (_bySheetText.TryGetValue(sheet, out var map) && map.TryGetValue(key, out stored!))
            return true;

        stored = string.Empty;
        return false;
    }

    /// <summary>Adds a speaker alias, which never has a rival row to prefer over.</summary>
    public void AddIfMissing(string key, string display)
    {
        var addedText = _byText.TryAdd(key, display);
        var addedAlias = _speakerAliases.TryAdd(key, display);
        if (addedText || addedAlias)
            Volatile.Write(ref _englishByChinese, null);
    }

    /// <summary>
    /// Prebuilds the reverse Chinese-to-English speaker map on the background load thread so the
    /// first NPC talk on the game thread does not pay a lazy build spike.
    /// </summary>
    public void PrepareEnglishSpeakerLookup()
    {
        if (Volatile.Read(ref _englishByChinese) is not null)
            return;

        var built = BuildEnglishSpeakerLookup();
        Interlocked.CompareExchange(ref _englishByChinese, built, null);
    }

    public bool TryGetEnglishSpeakerName(string chineseName, out string englishName)
    {
        englishName = string.Empty;
        var trimmed = chineseName.Trim();
        if (trimmed.Length == 0 || IsMask(trimmed))
            return false;

        var lookup = Volatile.Read(ref _englishByChinese);
        if (lookup is null)
        {
            var built = BuildEnglishSpeakerLookup();
            lookup = Interlocked.CompareExchange(ref _englishByChinese, built, null) ?? built;
        }

        if (!lookup.TryGetValue(trimmed, out var matched) || matched.Length == 0)
            return false;

        englishName = CapitalizeLeadingLetter(matched);
        return true;
    }

    private Dictionary<string, string> BuildEnglishSpeakerLookup()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var tierKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var sheet in SpeakerSheetPriority)
        {
            if (!_bySheetText.TryGetValue(sheet, out var sheetEntries) || sheetEntries.Count == 0)
                continue;

            tierKeys.Clear();
            foreach (var (english, chinese) in sheetEntries)
                AddReverseCandidate(map, tierKeys, english, chinese);
        }

        // Only pure script speaker aliases sit after the priority speaker sheets so
        // Treasure, ENpcResident.Title, Item, and other non-speaker sheets never pollute lookup.
        tierKeys.Clear();
        foreach (var (english, chinese) in _speakerAliases)
            AddReverseCandidate(map, tierKeys, english, chinese);

        return map;
    }

    private static void AddReverseCandidate(
        Dictionary<string, string> map,
        HashSet<string> tierKeys,
        string english,
        string chinese)
    {
        var trimmedChinese = chinese.Trim();
        var trimmedEnglish = english.Trim();
        if (trimmedChinese.Length == 0
            || trimmedEnglish.Length == 0
            || IsMask(trimmedChinese)
            || trimmedChinese.Contains('<'))
        {
            return;
        }

        if (!map.TryGetValue(trimmedChinese, out var existing))
        {
            map[trimmedChinese] = trimmedEnglish;
            tierKeys.Add(trimmedChinese);
            return;
        }

        // Keep an earlier, higher-priority tier's entry (or ambiguity sentinel).
        if (!tierKeys.Contains(trimmedChinese))
            return;

        if (existing.Length == 0)
            return;

        if (string.Equals(existing, trimmedEnglish, StringComparison.OrdinalIgnoreCase))
        {
            if (char.IsUpper(trimmedEnglish[0]) && !char.IsUpper(existing[0]))
                map[trimmedChinese] = trimmedEnglish;
            return;
        }

        // Distinct English names share one Chinese speaker name; fail open instead of guessing.
        map[trimmedChinese] = string.Empty;
    }

    private static bool IsMask(string text)
    {
        foreach (var ch in text)
        {
            if (ch is not ('?' or '？'))
                return false;
        }

        return true;
    }

    private static string CapitalizeLeadingLetter(string value)
        => value.Length > 0 && value[0] is >= 'a' and <= 'z'
            ? string.Create(value.Length, value, static (span, source) =>
            {
                source.CopyTo(span);
                span[0] = (char)(span[0] - 'a' + 'A');
            })
            : value;

    public void AddRow(string sheet, uint rowId, string display)
        => _byRow.TryAdd((sheet, rowId), display);

    public bool TryGetRow(string sheet, uint rowId, out string stored)
        => _byRow.TryGetValue((sheet, rowId), out stored!);

    public NameMatch Match(string key, out string stored, out string matchedKey)
    {
        if (_byText.TryGetValue(key, out stored!))
        {
            matchedKey = key;
            return NameMatch.Exact;
        }

        // Speaker aliases can carry punctuation, for example "Pattin?". The name sheet stores
        // the name without it.
        var trimmed = key.TrimEnd('?', '!', '.', '？', '！', '。', '…');
        if (trimmed.Length == 0 || trimmed == key || !_byText.TryGetValue(trimmed, out stored!))
        {
            matchedKey = key;
            return NameMatch.None;
        }

        matchedKey = trimmed;
        return NameMatch.Trimmed;
    }

    public void WriteTo(BinaryWriter writer)
    {
        IndexCacheFormat.WriteStrings(writer, _byText);
        IndexCacheFormat.WriteStrings(writer, _speakerAliases);

        writer.Write(_bySheetText.Count);
        foreach (var (sheet, map) in _bySheetText)
        {
            writer.Write(sheet);
            IndexCacheFormat.WriteStrings(writer, map);
        }

        writer.Write(_byRow.Count);
        foreach (var ((sheet, rowId), value) in _byRow)
        {
            writer.Write(sheet);
            writer.Write(rowId);
            writer.Write(value);
        }
    }

    public void ReadFrom(BinaryReader reader, Dictionary<string, string>? internPool = null)
    {
        Volatile.Write(ref _englishByChinese, null);
        IndexCacheFormat.ReadStrings(reader, _byText);
        IndexCacheFormat.ReadStrings(reader, _speakerAliases);

        var sheetCount = IndexCacheFormat.ReadCount(reader, IndexCacheFormat.MaxSmallCollection, minBytesPerItem: 5);
        _bySheetText.EnsureCapacity(_bySheetText.Count + sheetCount);
        for (var i = 0; i < sheetCount; i++)
        {
            var sheet = IndexCacheFormat.ReadInternedString(reader, internPool);
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IndexCacheFormat.ReadStrings(reader, map);
            _bySheetText[sheet] = map;
        }

        var count = IndexCacheFormat.ReadCount(reader, IndexCacheFormat.MaxEntries, minBytesPerItem: 6);
        _byRow.EnsureCapacity(_byRow.Count + count);
        for (var i = 0; i < count; i++)
            _byRow.Add(
                (IndexCacheFormat.ReadInternedString(reader, internPool), reader.ReadUInt32()),
                IndexCacheFormat.ReadInternedString(reader, internPool));
    }
}
