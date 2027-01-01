// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using Chess.Core;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    /// <summary>
    /// Both clocks of a match in progress, as the server last sent them, counted down here since then.
    /// They stop at 0, where the client waits: only the server declares a timeout.
    /// </summary>
    public sealed class MatchClocks
    {
        private readonly Func<double> _seconds;
        private ClocksPayload _clocks;
        private double _received;

        /// <param name="seconds">A time in seconds that only moves forward.</param>
        public MatchClocks(Func<double> seconds) => _seconds = seconds ?? throw new ArgumentNullException(nameof(seconds));

        /// <summary>False until the server has sent them.</summary>
        public bool IsSet => _clocks != null;

        /// <summary>Takes the server's clocks. Does nothing if one is missing.</summary>
        public void Set(ClocksPayload clocks)
        {
            if (clocks?.White == null || clocks.Black == null) return;

            _clocks = clocks;
            _received = _seconds();
        }

        public void Clear() => _clocks = null;

        /// <summary>The main time as the server sent it, in milliseconds. Only when <see cref="IsSet"/>.</summary>
        public long MsLeft(PlayerColor color) => Of(color).MsLeft;

        /// <summary>The main time left now. Only when <see cref="IsSet"/>.</summary>
        /// <param name="running">The clock that is counting down, or null.</param>
        public double SecondsLeft(PlayerColor color, PlayerColor? running)
        {
            PlayerClockPayload clock = Of(color);
            double overGrace = Math.Max(0, Elapsed(color, running) - clock.GraceMsLeft / 1000.0);
            return Math.Max(0, clock.MsLeft / 1000.0 - overGrace);
        }

        /// <summary>The first-move grace left now, or 0. Only when <see cref="IsSet"/>.</summary>
        /// <param name="running">The clock that is counting down, or null.</param>
        public double GraceSecondsLeft(PlayerColor color, PlayerColor? running) =>
            Math.Max(0, Of(color).GraceMsLeft / 1000.0 - Elapsed(color, running));

        private double Elapsed(PlayerColor color, PlayerColor? running) =>
            running == color ? Math.Max(0, _seconds() - _received) : 0;

        private PlayerClockPayload Of(PlayerColor color) =>
            color == PlayerColor.White ? _clocks.White : _clocks.Black;
    }
}
