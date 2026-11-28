using System;
using Chess.Core;

namespace ChessClient.Game
{
    /// <summary>
    /// Counts down each player's time for display only. It has no authority: reaching zero
    /// does not end the game. From Phase 6 the server owns the clocks and the grace period.
    /// </summary>
    public sealed class LocalClock
    {
        private readonly double[] _remaining;

        private PlayerColor? _running;
        private double _lastUpdate;

        public LocalClock(double secondsPerPlayer)
        {
            _remaining = new[] { secondsPerPlayer, secondsPerPlayer };
        }

        /// <summary>The player whose time is going down, or null when the clock is stopped.</summary>
        public PlayerColor? Running => _running;

        public double Remaining(PlayerColor color) => _remaining[(int)color];

        /// <summary>
        /// Charges the time since the previous call to whoever was running until now,
        /// then lets the given player's time run. Null stops the clock.
        /// </summary>
        public void Update(double now, PlayerColor? running)
        {
            if (_running.HasValue)
            {
                int index = (int)_running.Value;
                _remaining[index] = Math.Max(0d, _remaining[index] - (now - _lastUpdate));
            }

            _running = running;
            _lastUpdate = now;
        }
    }
}
