using System;
using System.Globalization;

namespace Chess.Core
{
    /// <summary>A board coordinate. File 0 is "a" and rank 0 is "1".</summary>
    public readonly struct Square : IEquatable<Square>
    {
        public Square(int file, int rank)
        {
            File = file;
            Rank = rank;
        }

        public int File { get; }

        public int Rank { get; }

        public Square Offset(int files, int ranks)
        {
            return new Square(File + files, Rank + ranks);
        }

        /// <summary>Parses algebraic names such as "e4". It does not check any board size.</summary>
        public static bool TryParse(string text, out Square square)
        {
            square = default;
            if (string.IsNullOrEmpty(text) || text.Length < 2) return false;
            if (text[0] < 'a' || text[0] > 'z') return false;
            if (!int.TryParse(text.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int rank)) return false;
            if (rank < 1) return false;

            square = new Square(text[0] - 'a', rank - 1);
            return true;
        }

        public static Square Parse(string text)
        {
            if (!TryParse(text, out Square square))
                throw new FormatException("Invalid square: '" + text + "'.");
            return square;
        }

        public string FileName => ((char)('a' + File)).ToString();

        public string RankName => (Rank + 1).ToString(CultureInfo.InvariantCulture);

        public override string ToString() => FileName + RankName;

        public bool Equals(Square other) => File == other.File && Rank == other.Rank;

        public override bool Equals(object obj) => obj is Square other && Equals(other);

        public override int GetHashCode() => (File * 397) ^ Rank;

        public static bool operator ==(Square left, Square right) => left.Equals(right);

        public static bool operator !=(Square left, Square right) => !left.Equals(right);
    }
}
