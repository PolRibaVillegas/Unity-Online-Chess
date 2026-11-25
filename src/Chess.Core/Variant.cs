using System;
using System.Collections.Generic;
using Chess.Core.Rules;

namespace Chess.Core
{
    /// <summary>Everything that defines a game type: board size, pieces, setup and limits.</summary>
    public sealed class Variant
    {
        public Variant(
            string id,
            int width,
            int height,
            string startFen,
            IReadOnlyList<PieceType> pieceTypes,
            IReadOnlyList<PieceType> promotionTypes,
            PieceType defaultPromotion,
            IReadOnlyList<CastlingDefinition> castlings,
            IMaterialRule materialRule,
            int halfmoveDrawLimit,
            int repetitionDrawCount)
        {
            // Castling rights are stored as bits of an int.
            if (castlings.Count > 32) throw new ArgumentException("Too many castling definitions.", nameof(castlings));

            Id = id;
            Width = width;
            Height = height;
            StartFen = startFen;
            PieceTypes = pieceTypes;
            PromotionTypes = promotionTypes;
            DefaultPromotion = defaultPromotion;
            Castlings = castlings;
            MaterialRule = materialRule;
            HalfmoveDrawLimit = halfmoveDrawLimit;
            RepetitionDrawCount = repetitionDrawCount;
        }

        public string Id { get; }

        public int Width { get; }

        public int Height { get; }

        public string StartFen { get; }

        public IReadOnlyList<PieceType> PieceTypes { get; }

        public IReadOnlyList<PieceType> PromotionTypes { get; }

        /// <summary>Used when a promotion move does not name a piece.</summary>
        public PieceType DefaultPromotion { get; }

        public IReadOnlyList<CastlingDefinition> Castlings { get; }

        public IMaterialRule MaterialRule { get; }

        /// <summary>Plies without a capture or pawn move that cause a draw (100 in standard chess).</summary>
        public int HalfmoveDrawLimit { get; }

        public int RepetitionDrawCount { get; }

        public PieceType FindPieceType(char letter)
        {
            char upper = char.ToUpperInvariant(letter);
            foreach (PieceType type in PieceTypes)
            {
                if (type.Letter == upper) return type;
            }

            return null;
        }

        public static Variant Standard { get; } = CreateStandard();

        private static Variant CreateStandard()
        {
            var castlings = new[]
            {
                Castle(PlayerColor.White, 'K', "e1", "g1", "h1", "f1"),
                Castle(PlayerColor.White, 'Q', "e1", "c1", "a1", "d1"),
                Castle(PlayerColor.Black, 'k', "e8", "g8", "h8", "f8"),
                Castle(PlayerColor.Black, 'q', "e8", "c8", "a8", "d8")
            };

            return new Variant(
                "standard",
                8,
                8,
                "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1",
                StandardPieces.All,
                new[] { StandardPieces.Queen, StandardPieces.Rook, StandardPieces.Bishop, StandardPieces.Knight },
                StandardPieces.Queen,
                castlings,
                new StandardMaterialRule(),
                halfmoveDrawLimit: 100,
                repetitionDrawCount: 3);
        }

        private static CastlingDefinition Castle(
            PlayerColor color, char fenChar, string kingFrom, string kingTo, string rookFrom, string rookTo)
        {
            return new CastlingDefinition(
                color,
                fenChar,
                Square.Parse(kingFrom),
                Square.Parse(kingTo),
                Square.Parse(rookFrom),
                Square.Parse(rookTo),
                StandardPieces.King,
                StandardPieces.Rook);
        }
    }
}
