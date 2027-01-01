namespace Sinophone.Handlers;

/// <summary>
/// Bounded, thread-safe ring buffer caching rendered English chat lines to their Chinese
/// translations for display-side <c>ChatLogPanel_0..3</c> rewriting, plus a short pending queue of
/// recent <c>IChatGui.LogMessage</c> IDs for correlating parameterized system lines.
/// </summary>
internal sealed class ChatLogTranslationCache
{
    public const int DefaultCapacity = 512;
    public const int DefaultPendingLogIdCapacity = 16;
    public const long DefaultPendingMaxAgeMs = 250;

    private readonly object _gate = new();
    private readonly int _capacity;
    private readonly int _pendingCapacity;
    private readonly long _pendingMaxAgeMs;
    private readonly LinkedList<(string Key, string Chinese)> _lru = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, string Chinese)>> _byEnglish;
    private readonly Queue<(uint LogMessageId, long TickMs)> _pendingLogIds;

    public ChatLogTranslationCache(
        int capacity = DefaultCapacity,
        int pendingCapacity = DefaultPendingLogIdCapacity,
        long pendingMaxAgeMs = DefaultPendingMaxAgeMs)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        if (pendingCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(pendingCapacity));

        _capacity = capacity;
        _pendingCapacity = pendingCapacity;
        _pendingMaxAgeMs = pendingMaxAgeMs;
        _byEnglish = new Dictionary<string, LinkedListNode<(string Key, string Chinese)>>(
            Math.Min(capacity, 64),
            StringComparer.Ordinal);
        _pendingLogIds = new Queue<(uint, long)>(pendingCapacity);
    }

    public int Count
    {
        get
        {
            lock (_gate)
                return _byEnglish.Count;
        }
    }

    /// <summary>Records one English-to-Chinese chat line pair, evicting the oldest when full.</summary>
    public void Record(string? english, string? chinese)
    {
        var key = ChatLogTextPolicy.NormalizeLineKey(english);
        var value = ChatLogTextPolicy.NormalizeLineKey(chinese);
        if (key.Length == 0 || value.Length == 0 || string.Equals(key, value, StringComparison.Ordinal))
            return;

        lock (_gate)
        {
            if (_byEnglish.TryGetValue(key, out var existing))
            {
                existing.Value = (key, value);
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return;
            }

            var node = new LinkedListNode<(string Key, string Chinese)>((key, value));
            _lru.AddFirst(node);
            _byEnglish[key] = node;

            while (_lru.Count > _capacity)
            {
                var oldest = _lru.Last!;
                _lru.RemoveLast();
                _byEnglish.Remove(oldest.Value.Key);
            }
        }
    }

    /// <summary>Looks up a cached Chinese translation for a rendered English chat line.</summary>
    public bool TryGetChinese(string? english, out string chinese)
    {
        var key = ChatLogTextPolicy.NormalizeLineKey(english);
        if (key.Length == 0)
        {
            chinese = string.Empty;
            return false;
        }

        lock (_gate)
        {
            if (_byEnglish.TryGetValue(key, out var node))
            {
                chinese = node.Value.Chinese;
                return true;
            }
        }

        chinese = string.Empty;
        return false;
    }

    /// <summary>Queues a recently observed <c>IChatGui.LogMessage</c> row ID for the next chat line.</summary>
    public void EnqueuePendingLogMessageId(uint logMessageId, long nowTickMs)
    {
        if (logMessageId == 0)
            return;

        lock (_gate)
        {
            PruneExpiredPendingLocked(nowTickMs);
            while (_pendingLogIds.Count >= _pendingCapacity)
                _pendingLogIds.Dequeue();

            _pendingLogIds.Enqueue((logMessageId, nowTickMs));
        }
    }

    /// <summary>
    /// Attempts to consume a pending <c>LogMessageId</c> that resolves <paramref name="renderedEnglish"/>
    /// via <paramref name="resolver"/>, leaving unmatched IDs untouched for subsequent messages.
    /// </summary>
    public bool TryConsumePendingLogMessage(
        string renderedEnglish,
        long nowTickMs,
        Func<uint, string, string?> resolver,
        out string chinese)
    {
        chinese = string.Empty;
        if (string.IsNullOrWhiteSpace(renderedEnglish))
            return false;

        Span<uint> stackIds = stackalloc uint[DefaultPendingLogIdCapacity];
        uint[]? heapIds = null;
        int count;

        lock (_gate)
        {
            PruneExpiredPendingLocked(nowTickMs);
            count = _pendingLogIds.Count;
            if (count == 0)
                return false;

            if (count > stackIds.Length)
                heapIds = new uint[count];

            var dest = heapIds is not null ? heapIds.AsSpan() : stackIds;
            var index = 0;
            foreach (var entry in _pendingLogIds)
                dest[index++] = entry.LogMessageId;
        }

        ReadOnlySpan<uint> snapshot = heapIds is not null ? heapIds.AsSpan(0, count) : stackIds[..count];
        uint matchedId = 0;
        for (var i = 0; i < snapshot.Length; i++)
        {
            var id = snapshot[i];
            if (resolver(id, renderedEnglish) is { Length: > 0 } resolved)
            {
                chinese = resolved;
                matchedId = id;
                break;
            }
        }

        if (matchedId == 0)
            return false;

        lock (_gate)
        {
            var remaining = _pendingLogIds.Count;
            var removed = false;
            for (var i = 0; i < remaining; i++)
            {
                var entry = _pendingLogIds.Dequeue();
                if (!removed && entry.LogMessageId == matchedId)
                {
                    removed = true;
                    continue;
                }

                _pendingLogIds.Enqueue(entry);
            }
        }

        return true;
    }

    public void Clear()
    {
        lock (_gate)
        {
            _lru.Clear();
            _byEnglish.Clear();
            _pendingLogIds.Clear();
        }
    }

    private void PruneExpiredPendingLocked(long nowTickMs)
    {
        while (_pendingLogIds.Count > 0 && nowTickMs - _pendingLogIds.Peek().TickMs > _pendingMaxAgeMs)
            _pendingLogIds.Dequeue();
    }
}
