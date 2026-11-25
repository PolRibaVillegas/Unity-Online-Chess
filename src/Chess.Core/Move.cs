using System;

namespace Chess.Core
{
    /// <summary>
    /// A player's intention: origin, destination and, for promotions, the chosen piece type.
    /// This is all that needs to travel over the network.
    /// </summary>
    public readonly struct Move : IEquatable<Move>
    {
        public Move(Square from, Square to, PieceType promotion = null)
        {
            From = from;
            To = to;
            Promotion = promotion;
        }

        public Square From { get; }

        public Square To { get; }

        /// <summary>Null when the move is not a promotion.</summary>
        public PieceType Promotion { get; }

        /// <summary>Coordinate notation, for example "e2e4" or "a7a8q".</summary>
        public override string ToString()
        {
            string text = From.ToString() + To.ToString();
            return Promotion == null ? text : text + char.ToLowerInvariant(Promotion.Letter);
        }

        public bool Equals(Move other) => From == other.From && To == other.To && Promotion == other.Promotion;

        public override bool Equals(object obj) => obj is Move other && Equals(other);

        public override int GetHashCode()
        {
            int hash = (From.GetHashCode() * 397) ^ To.GetHashCode();
            return Promotion == null ? hash : (hash * 397) ^ Promotion.GetHashCode();
        }

        public static bool operator ==(Move left, Move right) => left.Equals(right);

        public static bool operator !=(Move left, Move right) => !left.Equals(right);
    }
}
