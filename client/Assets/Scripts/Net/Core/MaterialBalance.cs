// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System.Collections.Generic;
using System.Linq;
using Chess.Core;

namespace ChessClient.Net
{
    /// <summary>
    /// Which pieces one side has more of than the other, and who is ahead in points. It compares
    /// what is on the board, so equal losses cancel out and a promoted pawn counts as its new piece.
    /// </summary>
    public sealed class MaterialBalance
    {
        // By piece id. A type that is not here is shown, but is worth nothing.
        private static readonly Dictionary<string, int> Points = new Dictionary<string, int>
        {
            { "pawn", 1 }, { "knight", 3 }, { "bishop", 3 }, { "rook", 5 }, { "queen", 9 }
        };

        private readonly List<PieceType> _white = new List<PieceType>();
        private readonly List<PieceType> _black = new List<PieceType>();
        private readonly int _whiteLead;

        public MaterialBalance(Board board)
        {
            // Positive where white has more.
            var difference = new Dictionary<PieceType, int>();
            foreach (Square square in board.Squares())
            {
                Piece piece = board[square];
                if (piece == null || piece.Type.IsRoyal) continue;

                difference.TryGetValue(piece.Type, out int count);
                difference[piece.Type] = count + (piece.Color == PlayerColor.White ? 1 : -1);
            }

            // The cheapest first. The id keeps knights and bishops apart, always in the same order.
            foreach (KeyValuePair<PieceType, int> entry in difference
                         .OrderBy(entry => PointsOf(entry.Key)).ThenByDescending(entry => entry.Key.Id))
            {
                _whiteLead += entry.Value * PointsOf(entry.Key);
                List<PieceType> side = entry.Value > 0 ? _white : _black;
                for (int i = 0; i < System.Math.Abs(entry.Value); i++) side.Add(entry.Key);
            }
        }

        /// <summary>
        /// The pieces this side has more of. In a normal game without promotions, they are what it
        /// captured and the opponent did not.
        /// </summary>
        public IReadOnlyList<PieceType> ExtraPieces(PlayerColor color) =>
            color == PlayerColor.White ? _white : _black;

        /// <summary>How many points this side is ahead. Zero if it is level or behind.</summary>
        public int Lead(PlayerColor color) =>
            System.Math.Max(0, color == PlayerColor.White ? _whiteLead : -_whiteLead);

        private static int PointsOf(PieceType type) => Points.TryGetValue(type.Id, out int points) ? points : 0;
    }
}
