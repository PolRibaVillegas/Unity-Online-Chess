namespace Chess.Server.Auth;

/// <summary>At most <paramref name="Limit"/> requests for <paramref name="Key"/> in any period of <paramref name="Window"/>.</summary>
public readonly record struct RequestLimit(string Key, int Limit, TimeSpan Window);

/// <summary>Sliding-window rate limits, kept in memory: a restart clears them.</summary>
public sealed class RequestLimiter
{
    private const int CallsBetweenCleanups = 1000;

    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private readonly Dictionary<(string Key, TimeSpan Window), Queue<DateTimeOffset>> _history = new();
    private int _callsSinceCleanup;

    public RequestLimiter(TimeProvider time)
    {
        _time = time;
    }

    /// <summary>
    /// Counts one request against every limit, if all of them allow it. A refused request is not
    /// counted, so retrying early does not make the wait longer.
    /// </summary>
    /// <param name="retryAfter">When refused, how long until the request would be allowed.</param>
    public bool TryAcquire(out TimeSpan retryAfter, params RequestLimit[] limits) =>
        TryAcquire(out retryAfter, out _, limits);

    /// <param name="refusedBy">When refused, the key of the limit with the longest wait. Otherwise null.</param>
    public bool TryAcquire(out TimeSpan retryAfter, out string? refusedBy, params RequestLimit[] limits)
    {
        lock (_lock)
        {
            DateTimeOffset now = _time.GetUtcNow();
            RemoveOldKeys(now);
            retryAfter = TimeSpan.Zero;
            refusedBy = null;

            var queues = new List<Queue<DateTimeOffset>>(limits.Length);
            foreach (RequestLimit limit in limits)
            {
                if (!_history.TryGetValue((limit.Key, limit.Window), out Queue<DateTimeOffset>? times))
                {
                    times = new Queue<DateTimeOffset>();
                    _history.Add((limit.Key, limit.Window), times);
                }

                while (times.Count > 0 && now - times.Peek() >= limit.Window)
                {
                    times.Dequeue();
                }

                if (times.Count >= limit.Limit)
                {
                    TimeSpan wait = times.Peek() + limit.Window - now;
                    if (wait > retryAfter)
                    {
                        retryAfter = wait;
                        refusedBy = limit.Key;
                    }
                }

                queues.Add(times);
            }

            if (retryAfter > TimeSpan.Zero)
            {
                return false;
            }

            foreach (Queue<DateTimeOffset> times in queues)
            {
                times.Enqueue(now);
            }

            return true;
        }
    }

    // Without this, every address ever seen would stay in memory.
    private void RemoveOldKeys(DateTimeOffset now)
    {
        if (++_callsSinceCleanup < CallsBetweenCleanups)
        {
            return;
        }

        _callsSinceCleanup = 0;
        foreach (var entry in _history.ToArray())
        {
            if (entry.Value.All(time => now - time >= entry.Key.Window))
            {
                _history.Remove(entry.Key);
            }
        }
    }
}
