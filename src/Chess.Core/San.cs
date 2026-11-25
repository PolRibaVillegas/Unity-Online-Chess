using System.Collections.Generic;
using System.Text;
using Chess.Core.Movement;

namespace Chess.Core
{
    /// <summary>Standard Algebraic Notation, without the check and mate suffixes.</summary>
    internal static class San
    {
        public static string Describe(Position before, in MoveCandidate candidate, IReadOnlyList<MoveCandidate> legalMoves)
        {
            Move move = candidate.Move;

            if (candidate.IsCastling)
                return move.To.File > move.From.File ? "O-O" : "O-O-O";

            Piece piece = before.Board[move.From];
            var text = new StringBuilder(8);

            if (piece.Type.IsPawn)
            {
                if (candidate.IsCapture) text.Append(move.From.FileName);
            }
            else
            {
                text.Append(piece.Type.Letter);
                AppendDisambiguation(text, before.Board, piece, move, legalMoves);
            }

            if (candidate.IsCapture) text.Append('x');
            text.Append(move.To.ToString());
            if (move.Promotion != null) text.Append('=').Append(move.Promotion.Letter);

            return text.ToString();
        }

        // Needed when another piece of the same type can also reach the destination.
        private static void AppendDisambiguation(
            StringBuilder text, Board board, Piece piece, Move move, IReadOnlyList<MoveCandidate> legalMoves)
        {
            bool ambiguous = false;
            bool sharesFile = false;
            bool sharesRank = false;

            foreach (MoveCandidate other in legalMoves)
            {
                Square from = other.Move.From;
                if (from == move.From || other.Move.To != move.To) continue;
                if (board[from].Type != piece.Type) continue;

                ambiguous = true;
                if (from.File == move.From.File) sharesFile = true;
                if (from.Rank == move.From.Rank) sharesRank = true;
            }

            if (!ambiguous) return;

            if (!sharesFile) text.Append(move.From.FileName);
            else if (!sharesRank) text.Append(move.From.RankName);
            else text.Append(move.From.ToString());
        }
    }
}
