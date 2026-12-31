// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Collections.Generic;
using Chess.Core;

namespace ChessClient.Net
{
    /// <summary>
    /// A list of moves to step through and branch from: the main line, and at most one side line that
    /// leaves it after any of its moves. It is for looking at games, so it knows nothing of clocks or
    /// players. Every question about the rules is answered by GameState, so it works with any variant.
    /// A ply is the number of moves played from the start position, which is ply 0.
    /// </summary>
    public sealed class MoveLine
    {
        private readonly Variant _variant;
        private readonly string _startFen;
        private readonly bool _extendsMain;
        private readonly List<MoveRecord> _main = new List<MoveRecord>();
        private readonly List<MoveRecord> _side = new List<MoveRecord>();

        // The position at the end of the main line, never the same object as Position. Only made to extend
        // the line, and null when it is not known: playing all the moves again for each new one is slow.
        private GameState _end;

        /// <param name="variant">Null for standard chess.</param>
        /// <param name="startFen">Null for the start position of the variant.</param>
        /// <param name="moves">The main line, or null if it is empty. The line starts at its end.</param>
        /// <param name="extendsMain">
        /// Whether a move played at the end of the main line is added to it, as on an analysis board.
        /// Otherwise it starts a side line, so a finished game never changes.
        /// </param>
        /// <exception cref="FormatException">The start position is not valid.</exception>
        /// <exception cref="ArgumentException">A move is not legal.</exception>
        public MoveLine(
            Variant variant = null, string startFen = null, IEnumerable<Move> moves = null, bool extendsMain = false)
        {
            _variant = variant ?? Variant.Standard;
            _startFen = startFen ?? _variant.StartFen;
            _extendsMain = extendsMain;

            Position = GameState.FromFen(_startFen, _variant);
            FirstMoveNumber = Position.FullmoveNumber;
            if (moves == null) return;

            foreach (Move move in moves)
            {
                if (!Position.TryApply(move, out MoveRecord record))
                    throw new ArgumentException("Move " + (_main.Count + 1) + " is not legal: " + move, nameof(moves));

                _main.Add(record);
            }

            Ply = _main.Count;
        }

        /// <summary>
        /// The position to show, with the moves that led to it as its history. Play moves with
        /// <see cref="TryMove"/>, not on it. Read it again after every change: it can be a new object.
        /// </summary>
        public GameState Position { get; private set; }

        /// <summary>How many moves led to the position.</summary>
        public int Ply { get; private set; }

        /// <summary>Whether the position is in the side line. The one it leaves from is not.</summary>
        public bool IsInSideLine { get; private set; }

        /// <summary>The move number of the start position, for writing the moves.</summary>
        public int FirstMoveNumber { get; }

        public IReadOnlyList<MoveRecord> MainLine => _main;

        /// <summary>The moves of the side line only. Empty if there is none.</summary>
        public IReadOnlyList<MoveRecord> SideLine => _side;

        /// <summary>The ply of the main line where the side line leaves it. Meaningless if there is none.</summary>
        public int SideLineStart { get; private set; }

        public bool CanGoBack => Ply > 0;

        public bool CanGoForward => Ply < LastPly;

        // Of the line the position is in.
        private int LastPly => IsInSideLine ? SideLineStart + _side.Count : _main.Count;

        /// <summary>Goes to the start position.</summary>
        public void GoToStart() => GoTo(0, false);

        /// <summary>Goes back one move. From the first one of the side line, to the main line.</summary>
        public void GoBack()
        {
            if (CanGoBack) GoTo(Ply - 1, IsInSideLine);
        }

        /// <summary>Goes forward one move in the line the position is in.</summary>
        public void GoForward()
        {
            if (CanGoForward) GoTo(Ply + 1, IsInSideLine);
        }

        /// <summary>Goes to the end of the line the position is in.</summary>
        public void GoToEnd() => GoTo(LastPly, IsInSideLine);

        /// <summary>Goes to the position after this many moves of the main line.</summary>
        public void GoToMainLine(int ply)
        {
            if (ply < 0 || ply > _main.Count) throw new ArgumentOutOfRangeException(nameof(ply));

            GoTo(ply, false);
        }

        /// <summary>
        /// Goes to a position of the side line. The ply is counted from the start position, so the
        /// first move of the side line leads to <see cref="SideLineStart"/> + 1.
        /// </summary>
        public void GoToSideLine(int ply)
        {
            if (_side.Count == 0 || ply <= SideLineStart || ply > SideLineStart + _side.Count)
                throw new ArgumentOutOfRangeException(nameof(ply));

            GoTo(ply, true);
        }

        /// <summary>
        /// Plays a move in the position. If it is the next one of a line, this only goes forward. Any
        /// other move starts a new side line, or replaces the rest of the one the position is in.
        /// Returns false, changing nothing, if it is not legal.
        /// </summary>
        public bool TryMove(Move move)
        {
            if (!Position.TryApply(move, out MoveRecord record)) return false;

            // The record has the promotion filled in, so it can be compared.
            int ply = Ply++;
            if (IsInSideLine)
            {
                int index = ply - SideLineStart;
                if (IsNext(_side, index, record)) return true;

                _side.RemoveRange(index, _side.Count - index);
                _side.Add(record);
                return true;
            }

            if (IsNext(_main, ply, record)) return true;

            if (_extendsMain && ply == _main.Count)
            {
                _main.Add(record);
                _end = null;
                return true;
            }

            IsInSideLine = true;
            if (ply == SideLineStart && IsNext(_side, 0, record)) return true;

            _side.Clear();
            _side.Add(record);
            SideLineStart = ply;
            return true;
        }

        /// <summary>
        /// Adds a move at the end of the main line, as a match that is being played goes on. The position
        /// follows it only if it is at that end. Returns false, changing nothing, if it is not legal there.
        /// </summary>
        public bool TryExtend(Move move)
        {
            if (_end == null)
            {
                _end = GameState.FromFen(_startFen, _variant);
                foreach (MoveRecord played in _main) _end.TryApply(played.Move);
            }

            if (!_end.TryApply(move, out MoveRecord record)) return false;

            bool follows = !IsInSideLine && Ply == _main.Count;
            _main.Add(record);
            if (!follows) return true;

            Position.TryApply(move);
            Ply++;
            return true;
        }

        /// <summary>
        /// Removes all the moves and goes to the start position. Only for a line that grows with its
        /// moves: the one of a finished game never changes.
        /// </summary>
        public void Clear()
        {
            if (!_extendsMain) throw new InvalidOperationException("The moves of a finished game cannot be removed.");

            _main.Clear();
            _end = null;
            _side.Clear();
            GoTo(0, false);
        }

        private static bool IsNext(List<MoveRecord> line, int index, MoveRecord played) =>
            index < line.Count && line[index].Move == played.Move;

        // Played again from the start, because a repetition depends on all the earlier positions.
        private void GoTo(int ply, bool inSideLine)
        {
            inSideLine = inSideLine && ply > SideLineStart;

            GameState position = GameState.FromFen(_startFen, _variant);
            for (int i = 0; i < ply; i++)
            {
                MoveRecord next = inSideLine && i >= SideLineStart ? _side[i - SideLineStart] : _main[i];
                position.TryApply(next.Move);
            }

            Position = position;
            Ply = ply;
            IsInSideLine = inSideLine;
        }
    }
}
