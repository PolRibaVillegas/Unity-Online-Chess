// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;

namespace ChessClient.Net
{
    /// <summary>
    /// The waits between connection attempts: each one doubles, up to a limit.
    /// A random variation of 20% stops many clients from retrying at the same moment.
    /// </summary>
    public sealed class ReconnectBackoff
    {
        private readonly TimeSpan _first;
        private readonly TimeSpan _max;
        private readonly Func<double> _random;
        private int _attempt;

        /// <param name="random">Returns a number from 0 to 1. The tests pass a fixed one.</param>
        public ReconnectBackoff(TimeSpan first, TimeSpan max, Func<double> random = null)
        {
            _first = first;
            _max = max;
            _random = random ?? new Random().NextDouble;
        }

        public TimeSpan NextDelay()
        {
            double doubled = _first.TotalMilliseconds * Math.Pow(2, _attempt);
            if (doubled < _max.TotalMilliseconds) _attempt++;

            double varied = Math.Min(doubled, _max.TotalMilliseconds) * (0.8 + 0.4 * _random());
            return TimeSpan.FromMilliseconds(Math.Min(varied, _max.TotalMilliseconds));
        }

        public void Reset() => _attempt = 0;

        /// <summary>A fixed wait, varied by up to 20% either way. <paramref name="random"/> is from 0 to 1.</summary>
        public static TimeSpan Vary(TimeSpan delay, double random) =>
            TimeSpan.FromMilliseconds(delay.TotalMilliseconds * (0.8 + 0.4 * random));
    }
}
