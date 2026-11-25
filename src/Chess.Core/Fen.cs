using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Chess.Core
{
    /// <summary>FEN reading and writing. Invalid or inconsistent input throws FormatException.</summary>
    internal static class Fen
    {
        public static Position Parse(string fen, Variant variant)
        {
            if (fen == null) throw new ArgumentNullException(nameof(fen));

            string[] fields = fen.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 4 || fields.Length > 6)
                throw Error("expected 4 to 6 fields", fen);

            Board board = ParsePlacement(fields[0], variant, fen);

            PlayerColor sideToMove;
            if (fields[1] == "w") sideToMove = PlayerColor.White;
            else if (fields[1] == "b") sideToMove = PlayerColor.Black;
            else throw Error("side to move must be 'w' or 'b'", fen);

            int castlingRights = ParseCastling(fields[2], board, variant, fen);
            Square? enPassant = ParseEnPassant(fields[3], board, sideToMove, fen);
            int halfmove = fields.Length > 4 ? ParseNumber(fields[4], 0, fen) : 0;
            int fullmove = fields.Length > 5 ? ParseNumber(fields[5], 1, fen) : 1;

            var position = new Position(variant, board, sideToMove, castlingRights, enPassant, halfmove, fullmove);

            if (position.FindCheckedRoyal(sideToMove.Opponent()).HasValue)
                throw Error("the side that is not moving is in check", fen);

            return position;
        }

        public static string Write(Position position)
        {
            return WritePositionFields(position, position.EnPassantTarget)
                + " " + position.HalfmoveClock.ToString(CultureInfo.InvariantCulture)
                + " " + position.FullmoveNumber.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The first four FEN fields: placement, side, castling and en passant.</summary>
        public static string WritePositionFields(Position position, Square? enPassant)
        {
            var text = new StringBuilder(90);
            Board board = position.Board;

            for (int rank = board.Height - 1; rank >= 0; rank--)
            {
                int empty = 0;
                for (int file = 0; file < board.Width; file++)
                {
                    Piece piece = board[new Square(file, rank)];
                    if (piece == null)
                    {
                        empty++;
                        continue;
                    }

                    if (empty > 0) text.Append(empty);
                    empty = 0;
                    text.Append(piece.FenChar);
                }

                if (empty > 0) text.Append(empty);
                if (rank > 0) text.Append('/');
            }

            text.Append(position.SideToMove == PlayerColor.White ? " w " : " b ");

            if (position.CastlingRights == 0)
            {
                text.Append('-');
            }
            else
            {
                IReadOnlyList<CastlingDefinition> castlings = position.Variant.Castlings;
                for (int i = 0; i < castlings.Count; i++)
                {
                    if (position.HasCastlingRight(i)) text.Append(castlings[i].FenChar);
                }
            }

            text.Append(' ');
            text.Append(enPassant.HasValue ? enPassant.Value.ToString() : "-");
            return text.ToString();
        }

        private static Board ParsePlacement(string placement, Variant variant, string fen)
        {
            string[] rows = placement.Split('/');
            if (rows.Length != variant.Height) throw Error("wrong number of ranks", fen);

            var board = new Board(variant.Width, variant.Height);
            int whiteRoyals = 0;
            int blackRoyals = 0;

            for (int row = 0; row < rows.Length; row++)
            {
                int rank = variant.Height - 1 - row;
                int file = 0;
                int empty = 0;

                foreach (char symbol in rows[row])
                {
                    if (symbol >= '0' && symbol <= '9')
                    {
                        // Consecutive digits form one number, for boards wider than 9.
                        empty = empty * 10 + (symbol - '0');
                        if (empty == 0 || empty > variant.Width) throw Error("invalid empty-square count", fen);
                        continue;
                    }

                    file += empty;
                    empty = 0;

                    PieceType type = variant.FindPieceType(symbol);
                    if (type == null) throw Error("unknown piece '" + symbol + "'", fen);
                    if (file >= variant.Width) throw Error("a rank is too long", fen);
                    if (type.IsPawn && (rank == 0 || rank == variant.Height - 1))
                        throw Error("pawn on the first or last rank", fen);

                    PlayerColor color = char.IsUpper(symbol) ? PlayerColor.White : PlayerColor.Black;
                    board[new Square(file, rank)] = new Piece(type, color);

                    if (type.IsRoyal)
                    {
                        if (color == PlayerColor.White) whiteRoyals++;
                        else blackRoyals++;
                    }

                    file++;
                }

                file += empty;
                if (file != variant.Width) throw Error("a rank has the wrong length", fen);
            }

            if (whiteRoyals != 1 || blackRoyals != 1) throw Error("each side needs exactly one king", fen);

            return board;
        }

        private static int ParseCastling(string field, Board board, Variant variant, string fen)
        {
            if (field == "-") return 0;

            int rights = 0;
            foreach (char symbol in field)
            {
                int index = -1;
                for (int i = 0; i < variant.Castlings.Count; i++)
                {
                    if (variant.Castlings[i].FenChar == symbol) index = i;
                }

                if (index < 0) throw Error("unknown castling flag '" + symbol + "'", fen);

                CastlingDefinition castling = variant.Castlings[index];
                if (!new Piece(castling.KingType, castling.Color).Equals(board[castling.KingFrom]) ||
                    !new Piece(castling.RookType, castling.Color).Equals(board[castling.RookFrom]))
                {
                    throw Error("castling flag '" + symbol + "' does not match the board", fen);
                }

                rights |= 1 << index;
            }

            return rights;
        }

        private static Square? ParseEnPassant(string field, Board board, PlayerColor sideToMove, string fen)
        {
            if (field == "-") return null;

            if (!Square.TryParse(field, out Square target) || !board.Contains(target))
                throw Error("invalid en passant square", fen);

            // The target is the square a pawn of the other side has just skipped.
            int expectedRank = sideToMove == PlayerColor.White ? board.Height - 3 : 2;
            if (target.Rank != expectedRank) throw Error("en passant square on the wrong rank", fen);

            int pawnDirection = sideToMove == PlayerColor.White ? -1 : 1;
            Piece pawn = board[target.Offset(0, pawnDirection)];
            if (pawn == null || !pawn.Type.IsPawn || pawn.Color == sideToMove ||
                !board.IsEmpty(target) || !board.IsEmpty(target.Offset(0, -pawnDirection)))
            {
                throw Error("en passant square does not match the board", fen);
            }

            return target;
        }

        private static int ParseNumber(string field, int minimum, string fen)
        {
            if (!int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < minimum)
                throw Error("invalid move counter", fen);
            return value;
        }

        private static FormatException Error(string reason, string fen)
        {
            return new FormatException("Invalid FEN (" + reason + "): " + fen);
        }
    }
}
