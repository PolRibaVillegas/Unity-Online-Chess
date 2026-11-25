using System;
using System.Collections.Generic;
using Chess.Core.Movement;

namespace Chess.Core
{
    /// <summary>
    /// Describes a kind of piece as data plus movement rules.
    /// A new piece is a new instance of this class; the engine has no per-piece switch statements.
    /// </summary>
    public sealed class PieceType
    {
        public PieceType(
            string id,
            char letter,
            IReadOnlyList<IMovementRule> movementRules,
            bool isRoyal = false,
            bool isPawn = false)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("An id is required.", nameof(id));
            if (!char.IsLetter(letter)) throw new ArgumentException("The letter must be a letter.", nameof(letter));

            Id = id;
            Letter = char.ToUpperInvariant(letter);
            MovementRules = movementRules ?? throw new ArgumentNullException(nameof(movementRules));
            IsRoyal = isRoyal;
            IsPawn = isPawn;
        }

        /// <summary>Stable identifier, suitable for protocol messages and asset lookup.</summary>
        public string Id { get; }

        /// <summary>Uppercase letter used in FEN and SAN.</summary>
        public char Letter { get; }

        public IReadOnlyList<IMovementRule> MovementRules { get; }

        /// <summary>A royal piece may never be left attacked.</summary>
        public bool IsRoyal { get; }

        /// <summary>
        /// Pawn-like pieces reset the halfmove clock, have no letter in SAN
        /// and cannot be placed on the first or last rank.
        /// </summary>
        public bool IsPawn { get; }

        public override string ToString() => Id;
    }
}
