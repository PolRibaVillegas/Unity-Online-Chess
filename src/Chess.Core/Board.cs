using System;
using System.Collections.Generic;

namespace Chess.Core
{
    /// <summary>
    /// A rectangular grid of pieces. Code outside Chess.Core can only read it,
    /// so the only way to change a game is through GameState.TryApply.
    /// </summary>
    public sealed class Board
    {
        private readonly Piece[] _cells;

        internal Board(int width, int height)
        {
            // Square names use one letter per file.
            if (width < 1 || width > 26) throw new ArgumentOutOfRangeException(nameof(width));
            if (height < 1) throw new ArgumentOutOfRangeException(nameof(height));

            Width = width;
            Height = height;
            _cells = new Piece[width * height];
        }

        private Board(Board source)
        {
            Width = source.Width;
            Height = source.Height;
            _cells = (Piece[])source._cells.Clone();
        }

        public int Width { get; }

        public int Height { get; }

        /// <summary>The piece on a square, or null when the square is empty.</summary>
        public Piece this[Square square]
        {
            get => _cells[IndexOf(square)];
            internal set => _cells[IndexOf(square)] = value;
        }

        public bool Contains(Square square)
        {
            return square.File >= 0 && square.File < Width && square.Rank >= 0 && square.Rank < Height;
        }

        public bool IsEmpty(Square square) => this[square] == null;

        /// <summary>All squares, from a1 along each rank upwards.</summary>
        public IEnumerable<Square> Squares()
        {
            for (int rank = 0; rank < Height; rank++)
            {
                for (int file = 0; file < Width; file++)
                {
                    yield return new Square(file, rank);
                }
            }
        }

        internal Board Clone() => new Board(this);

        private int IndexOf(Square square)
        {
            if (!Contains(square))
                throw new ArgumentOutOfRangeException(nameof(square), "Square is outside the board: " + square);
            return square.Rank * Width + square.File;
        }
    }
}
