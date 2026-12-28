// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System.Collections.Generic;
using Chess.Core;

namespace ChessClient.Net
{
    /// <summary>A piece that went from one square to another between two boards.</summary>
    public readonly struct PieceSlide
    {
        public PieceSlide(Square from, Square to)
        {
            From = from;
            To = to;
        }

        public Square From { get; }

        public Square To { get; }

        /// <summary>
        /// Compares the board before and after a move, played or taken back. It knows no rules, so
        /// castling, en passant and the moves of new pieces need nothing special. A piece that
        /// appears without coming from anywhere, like a capture that is taken back, does not slide.
        /// </summary>
        /// <param name="before">The occupied squares before the move.</param>
        public static List<PieceSlide> Between(IReadOnlyDictionary<Square, Piece> before, Board after)
        {
            var left = new List<Square>();
            var arrived = new List<Square>();
            foreach (Square square in after.Squares())
            {
                before.TryGetValue(square, out Piece old);
                Piece now = after[square];
                if (Equals(old, now)) continue;

                if (old != null) left.Add(square);
                if (now != null) arrived.Add(square);
            }

            var slides = new List<PieceSlide>();
            // The same piece first. What remains of the same color is a promotion.
            foreach (bool sameType in new[] { true, false })
            {
                foreach (Square to in arrived.ToArray())
                {
                    int index = left.FindIndex(from =>
                        before[from].Color == after[to].Color
                        && (!sameType || before[from].Type == after[to].Type));
                    if (index < 0) continue;

                    // Changed on its own square, so there is nowhere to slide from.
                    if (left[index] != to) slides.Add(new PieceSlide(left[index], to));
                    left.RemoveAt(index);
                    arrived.Remove(to);
                }
            }

            return slides;
        }

        /// <summary>
        /// Whether two positions are one move apart in the same line, forwards or backwards. The
        /// arguments are the moves that led to each of them.
        /// </summary>
        public static bool IsOneMove(IReadOnlyList<MoveRecord> before, IReadOnlyList<MoveRecord> after)
        {
            if (System.Math.Abs(before.Count - after.Count) != 1) return false;

            int common = System.Math.Min(before.Count, after.Count);
            return common == 0 || before[common - 1].FenAfter == after[common - 1].FenAfter;
        }

        public override string ToString() => From + "-" + To;
    }
}
