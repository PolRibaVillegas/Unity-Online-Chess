// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;
using Chess.Core;

namespace ChessClient.Net
{
    /// <summary>
    /// What both clocks showed at each move of a finished match. After its last move they show what was left
    /// at the end of the match, which can be less, for example after a timeout.
    /// </summary>
    public sealed class ReplayClocks
    {
        private readonly PlayerColor _startSide;
        private readonly double _initialSeconds;
        private readonly long[] _msLeft;
        private readonly long _whiteEnd;
        private readonly long _blackEnd;

        /// <param name="startSide">The color that made the first move.</param>
        /// <param name="msLeft">For each move, what its player had left after it, in milliseconds.</param>
        /// <param name="whiteEnd">What White had left at the end of the match, in milliseconds.</param>
        /// <param name="blackEnd">The same for Black.</param>
        public ReplayClocks(
            PlayerColor startSide, double initialSeconds, IEnumerable<long> msLeft, long whiteEnd, long blackEnd)
        {
            if (msLeft == null) throw new ArgumentNullException(nameof(msLeft));

            _startSide = startSide;
            _initialSeconds = initialSeconds;
            _msLeft = msLeft.ToArray();
            _whiteEnd = whiteEnd;
            _blackEnd = blackEnd;
        }

        /// <summary>
        /// A player's time at the position of the line, which must have the moves of the match as its main
        /// line. The moves of a side line took no time, so it shows the clocks of where it starts.
        /// </summary>
        public double SecondsLeft(PlayerColor color, MoveLine line)
        {
            if (line == null) throw new ArgumentNullException(nameof(line));

            return SecondsLeft(color, line.IsInSideLine ? line.SideLineStart : line.Ply);
        }

        /// <summary>A player's time after this many moves of the match.</summary>
        public double SecondsLeft(PlayerColor color, int ply)
        {
            if (ply >= _msLeft.Length) return (color == PlayerColor.White ? _whiteEnd : _blackEnd) / 1000.0;

            // The last move of this color among the first ones. The start side has those at even positions.
            int last = ply - 1;
            if (last % 2 != (color == _startSide ? 0 : 1)) last--;
            return last < 0 ? _initialSeconds : _msLeft[last] / 1000.0;
        }
    }
}
