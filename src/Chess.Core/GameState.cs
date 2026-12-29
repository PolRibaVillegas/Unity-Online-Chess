using System;
using System.Collections.Generic;
using Chess.Core.Movement;

namespace Chess.Core
{
    /// <summary>
    /// A game in progress: position, history and result. This is the main entry point of the library.
    /// Not thread-safe; the server must handle one match on one thread at a time.
    /// </summary>
    public sealed class GameState : IGameState
    {
        private readonly Position _position;
        private readonly List<MoveRecord> _history = new List<MoveRecord>();
        private readonly Dictionary<string, int> _repetitions = new Dictionary<string, int>(StringComparer.Ordinal);

        private List<MoveCandidate> _legalCandidates;
        private IReadOnlyList<Move> _legalMoves;
        private Square? _checkedSquare;
        private int _currentRepetitions;

        private GameState(Position position)
        {
            _position = position;
            Refresh();
        }

        /// <summary>Starts a new game. Uses standard chess when no variant is given.</summary>
        public static GameState NewGame(Variant variant = null)
        {
            Variant actual = variant ?? Variant.Standard;
            return FromFen(actual.StartFen, actual);
        }

        /// <summary>
        /// Loads a position. FEN carries no earlier positions, so repetition counting starts here.
        /// Throws FormatException for invalid input.
        /// </summary>
        public static GameState FromFen(string fen, Variant variant = null)
        {
            return new GameState(Fen.Parse(fen, variant ?? Variant.Standard));
        }

        public Variant Variant => _position.Variant;

        /// <summary>The live board. It changes as moves are applied.</summary>
        public Board Board => _position.Board;

        public PlayerColor SideToMove => _position.SideToMove;

        public int HalfmoveClock => _position.HalfmoveClock;

        public int FullmoveNumber => _position.FullmoveNumber;

        public GameStatus Status { get; private set; }

        public bool IsOver => Status != GameStatus.Ongoing;

        public PlayerColor? Winner =>
            Status == GameStatus.Checkmate ? SideToMove.Opponent() : (PlayerColor?)null;

        public bool IsCheck => _checkedSquare.HasValue;

        /// <summary>Square of the checked king, for highlighting. Null when not in check.</summary>
        public Square? CheckedSquare => _checkedSquare;

        public IReadOnlyList<MoveRecord> History => _history;

        public IReadOnlyList<Move> LegalMoves() => _legalMoves;

        public IReadOnlyList<Move> LegalMovesFrom(Square from)
        {
            var moves = new List<Move>();
            foreach (Move move in _legalMoves)
            {
                if (move.From == from) moves.Add(move);
            }

            return moves;
        }

        /// <summary>True if moving between these squares is a legal promotion, so a picker is needed.</summary>
        public bool IsPromotion(Square from, Square to)
        {
            foreach (Move move in _legalMoves)
            {
                if (move.From == from && move.To == to && move.Promotion != null) return true;
            }

            return false;
        }

        public bool TryApply(Move move) => TryApply(move, out _);

        /// <summary>
        /// Applies the move if it is legal. A promotion without a chosen piece
        /// promotes to the variant's default (queen).
        /// </summary>
        public bool TryApply(Move move, out MoveRecord record)
        {
            record = null;
            if (IsOver) return false;
            if (!TryFindCandidate(move, out MoveCandidate candidate)) return false;

            string san = San.Describe(_position, candidate, _legalCandidates);
            Piece piece = _position.Board[candidate.Move.From];

            Position.UndoInfo undo = _position.Make(candidate);
            Refresh();

            if (Status == GameStatus.Checkmate) san += "#";
            else if (IsCheck) san += "+";

            record = new MoveRecord(candidate.Move, piece, undo.Captured, candidate.CapturedSquare, san, ToFen());
            _history.Add(record);
            return true;
        }

        public bool CanPossiblyCheckmate(PlayerColor color)
        {
            return Variant.MaterialRule.CanPossiblyCheckmate(Board, color);
        }

        public string ToFen() => Fen.Write(_position);

        internal Position ClonePosition() => _position.Clone();

        private bool TryFindCandidate(Move move, out MoveCandidate found)
        {
            foreach (MoveCandidate candidate in _legalCandidates)
            {
                Move legal = candidate.Move;
                if (legal.From != move.From || legal.To != move.To) continue;

                PieceType wanted = move.Promotion;
                if (wanted == null && legal.Promotion != null) wanted = Variant.DefaultPromotion;
                if (legal.Promotion != wanted) continue;

                found = candidate;
                return true;
            }

            found = default;
            return false;
        }

        // Recomputes everything that depends on the current position.
        private void Refresh()
        {
            _legalCandidates = MoveGenerator.LegalMoves(_position);
            _checkedSquare = _position.FindCheckedRoyal(_position.SideToMove);
            RecordRepetition();
            Status = EvaluateStatus();

            var moves = new List<Move>();
            if (Status == GameStatus.Ongoing)
            {
                foreach (MoveCandidate candidate in _legalCandidates) moves.Add(candidate.Move);
            }

            _legalMoves = moves.AsReadOnly();
        }

        private void RecordRepetition()
        {
            // For repetition, en passant only matters when the capture is actually legal.
            Square? enPassant = null;
            if (_position.EnPassantTarget.HasValue)
            {
                foreach (MoveCandidate candidate in _legalCandidates)
                {
                    if (candidate.Move.To == _position.EnPassantTarget.Value &&
                        _position.Board[candidate.Move.From].Type.IsPawn)
                    {
                        enPassant = _position.EnPassantTarget;
                        break;
                    }
                }
            }

            string key = Fen.WritePositionFields(_position, enPassant);
            _repetitions.TryGetValue(key, out int count);
            _currentRepetitions = count + 1;
            _repetitions[key] = _currentRepetitions;
        }

        // Order matters: checkmate on the last move beats the move-count draws.
        private GameStatus EvaluateStatus()
        {
            if (_legalCandidates.Count == 0)
                return IsCheck ? GameStatus.Checkmate : GameStatus.Stalemate;

            if (!CanPossiblyCheckmate(PlayerColor.White) && !CanPossiblyCheckmate(PlayerColor.Black))
                return GameStatus.DrawByInsufficientMaterial;

            if (_position.HalfmoveClock >= Variant.HalfmoveDrawLimit)
                return GameStatus.DrawByFiftyMoveRule;

            if (_currentRepetitions >= Variant.RepetitionDrawCount)
                return GameStatus.DrawByRepetition;

            return GameStatus.Ongoing;
        }
    }
}
