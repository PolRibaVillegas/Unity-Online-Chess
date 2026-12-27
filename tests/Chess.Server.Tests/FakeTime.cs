namespace Chess.Server.Tests;

/// <summary>
/// Elapsed time and timers that only move when a test says so, for the match clocks.
/// <see cref="FakeClock"/> covers the date and time of the login tests.
/// </summary>
internal sealed class FakeTime : TimeProvider
{
    private readonly object _lock = new();
    private readonly List<FakeTimer> _timers = new();
    private long _now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>How far each reading moves the time, for code that must not read it twice.</summary>
    public TimeSpan StepPerReading { get; set; }

    public override long GetTimestamp()
    {
        lock (_lock)
        {
            _now += StepPerReading.Ticks;
            return _now;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new FakeTimer(this, callback, state);
        lock (_lock)
        {
            _timers.Add(timer);
        }

        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Moves the time forward and runs, in order, the timers that come due.</summary>
    public void Advance(TimeSpan time)
    {
        long end = GetTimestamp() + time.Ticks;
        while (true)
        {
            FakeTimer? next;
            lock (_lock)
            {
                next = _timers.Where(timer => timer.Due <= end).OrderBy(timer => timer.Due).FirstOrDefault();
                if (next == null)
                {
                    _now = end;
                    return;
                }

                _now = Math.Max(_now, next.Due!.Value);
                next.Due = null;
            }

            // Outside the lock: the callback reads the time and changes timers.
            next.Run();
        }
    }

    /// <summary>Moves the time forward without running any timer, like a timer that is late.</summary>
    public void AdvanceWithoutTimers(TimeSpan time)
    {
        lock (_lock)
        {
            _now += time.Ticks;
        }
    }

    private sealed class FakeTimer : ITimer
    {
        private readonly FakeTime _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;

        public FakeTimer(FakeTime owner, TimerCallback callback, object? state)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
        }

        // When it fires next, or null when it is not set. Guarded by the owner's lock.
        public long? Due { get; set; }

        public void Run() => _callback(_state);

        // One-shot timers only: the server uses no other kind here.
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_owner._lock)
            {
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : _owner._now + dueTime.Ticks;
                return true;
            }
        }

        public void Dispose()
        {
            lock (_owner._lock)
            {
                Due = null;
                _owner._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
