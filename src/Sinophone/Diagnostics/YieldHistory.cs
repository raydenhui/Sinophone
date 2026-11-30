namespace Sinophone.Diagnostics;

/// <summary>One event yield captured by the dev probe.</summary>
/// <param name="EventId">The event that yielded, such as a quest or a custom talk.</param>
/// <param name="Scene">The scene the yield names; -1 when the handler has no scene.</param>
/// <param name="YieldId">The id the Lua script yielded. The probe checks whether it indexes
/// <c>LuaTexts</c>.</param>
/// <param name="Parameters">The yield's integer parameters, copied.</param>
/// <param name="Timestamp">The time the yield was recorded.</param>
internal sealed record YieldRecord(
    uint EventId,
    short Scene,
    byte YieldId,
    int[] Parameters,
    long Timestamp);

/// <summary>
/// The last few event yields, newest first. The game sends a yield before the addon draws the
/// line, so a Talk refresh can compare the yield id with the active handler's text map.
/// </summary>
/// <remarks>
/// The probe is the only caller. The core is compiled in every build so the tests can run
/// without the game; the hook and the log stay behind <c>SINOPHONE_TESTING</c>.
/// </remarks>
internal sealed class YieldHistory
{
    private readonly int _capacity;
    private readonly Queue<YieldRecord> _records;
    private readonly object _gate = new();

    public YieldHistory(int capacity = 8)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity));

        _capacity = capacity;
        _records = new Queue<YieldRecord>(capacity);
    }

    public int Capacity => _capacity;

    public int Count
    {
        get
        {
            lock (_gate)
                return _records.Count;
        }
    }

    /// <summary>
    /// Records one yield and drops the oldest when the history is full. The parameter array is
    /// copied, because the game's buffer is only valid for the call.
    /// </summary>
    public void Add(YieldRecord record)
    {
        var parameters = new int[record.Parameters.Length];
        Array.Copy(record.Parameters, parameters, parameters.Length);

        lock (_gate)
        {
            _records.Enqueue(record with { Parameters = parameters });
            while (_records.Count > _capacity)
                _records.Dequeue();
        }
    }

    /// <summary>The recorded yields, newest first, so the caller logs the line just drawn first.</summary>
    public IReadOnlyList<YieldRecord> Snapshot()
    {
        lock (_gate)
        {
            var result = new YieldRecord[_records.Count];
            var index = result.Length;
            foreach (var record in _records)
                result[--index] = record;

            return result;
        }
    }

    public void Clear()
    {
        lock (_gate)
            _records.Clear();
    }
}
