using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Chess.Server.Matchmaking;

/// <summary>
/// A lock that measures how long callers wait for it and how long they hold it, in milliseconds. Every
/// match shares the matchmaker's lock, so these times show when it becomes a problem. Like <c>lock</c>,
/// the thread that has it can take it again; only the outermost use is measured.
/// Use it with <c>using</c>, and never across an <c>await</c>.
/// </summary>
public sealed class TimedLock
{
    public const string MeterName = "Chess.Server";
    public const string WaitName = "chess.matchmaker.lock.wait";
    public const string HoldName = "chess.matchmaker.lock.hold";

    private readonly object _monitor = new();
    private readonly Histogram<double> _wait;
    private readonly Histogram<double> _hold;

    public TimedLock(IMeterFactory meters)
    {
        Meter meter = meters.Create(MeterName);
        _wait = meter.CreateHistogram<double>(WaitName, "ms", "Time spent waiting for the matchmaker's lock.");
        _hold = meter.CreateHistogram<double>(HoldName, "ms", "Time the matchmaker's lock was held.");
    }

    public Holder Enter()
    {
        if (Monitor.IsEntered(_monitor))
        {
            Monitor.Enter(_monitor);
            return new Holder(this, null);
        }

        long asked = Stopwatch.GetTimestamp();
        Monitor.Enter(_monitor);
        long entered = Stopwatch.GetTimestamp();
        return new Holder(this, (asked, entered));
    }

    public readonly struct Holder : IDisposable
    {
        private readonly TimedLock _owner;
        private readonly (long Asked, long Entered)? _times;

        internal Holder(TimedLock owner, (long Asked, long Entered)? times)
        {
            _owner = owner;
            _times = times;
        }

        public void Dispose()
        {
            long left = Stopwatch.GetTimestamp();
            Monitor.Exit(_owner._monitor);

            // Reported after leaving, so that a listener cannot make the others wait.
            if (_times is not { } times) return;

            _owner._wait.Record(Stopwatch.GetElapsedTime(times.Asked, times.Entered).TotalMilliseconds);
            _owner._hold.Record(Stopwatch.GetElapsedTime(times.Entered, left).TotalMilliseconds);
        }
    }
}
