namespace Chess.Core
{
    /// <summary>One castling option: where the king and rook start and end. Both stay on one rank.</summary>
    public sealed class CastlingDefinition
    {
        public CastlingDefinition(
            PlayerColor color,
            char fenChar,
            Square kingFrom,
            Square kingTo,
            Square rookFrom,
            Square rookTo,
            PieceType kingType,
            PieceType rookType)
        {
            Color = color;
            FenChar = fenChar;
            KingFrom = kingFrom;
            KingTo = kingTo;
            RookFrom = rookFrom;
            RookTo = rookTo;
            KingType = kingType;
            RookType = rookType;
        }

        public PlayerColor Color { get; }

        public char FenChar { get; }

        public Square KingFrom { get; }

        public Square KingTo { get; }

        public Square RookFrom { get; }

        public Square RookTo { get; }

        public PieceType KingType { get; }

        public PieceType RookType { get; }
    }
}
