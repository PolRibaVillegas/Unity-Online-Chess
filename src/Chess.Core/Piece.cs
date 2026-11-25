using System;

namespace Chess.Core
{
    /// <summary>An immutable piece: a type and an owner.</summary>
    public sealed class Piece : IEquatable<Piece>
    {
        public Piece(PieceType type, PlayerColor color)
        {
            Type = type ?? throw new ArgumentNullException(nameof(type));
            Color = color;
        }

        public PieceType Type { get; }

        public PlayerColor Color { get; }

        /// <summary>FEN letter: uppercase for white, lowercase for black.</summary>
        public char FenChar => Color == PlayerColor.White ? Type.Letter : char.ToLowerInvariant(Type.Letter);

        public bool Equals(Piece other) => other != null && Type == other.Type && Color == other.Color;

        public override bool Equals(object obj) => Equals(obj as Piece);

        public override int GetHashCode() => (Type.GetHashCode() * 397) ^ (int)Color;

        public override string ToString() => Color + " " + Type.Id;
    }
}
