using System.Collections.Generic;

namespace Chess.Core
{
    /// <summary>What a match needs from a game. The server can depend on this alone.</summary>
    public interface IGameState
    {
        PlayerColor SideToMove { get; }

        /// <summary>The number of the move being played, as players count: it grows after each Black move.</summary>
        int FullmoveNumber { get; }

        GameStatus Status { get; }

        bool IsOver { get; }

        /// <summary>Null while the game is ongoing and when it is a draw.</summary>
        PlayerColor? Winner { get; }

        IReadOnlyList<MoveRecord> History { get; }

        /// <summary>Empty once the game is over.</summary>
        IReadOnlyList<Move> LegalMoves();

        /// <summary>Applies the move if it is legal. Returns false and changes nothing otherwise.</summary>
        bool TryApply(Move move);

        /// <summary>Used for the timeout rule: a flag fall is a draw if the opponent cannot mate.</summary>
        bool CanPossiblyCheckmate(PlayerColor color);

        string ToFen();
    }
}
