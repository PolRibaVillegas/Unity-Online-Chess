namespace Chess.Core.Rules
{
    /// <summary>Decides whether the material on the board still allows a checkmate.</summary>
    public interface IMaterialRule
    {
        /// <summary>
        /// True if <paramref name="color"/> could still checkmate through some sequence of legal moves,
        /// even one that needs the opponent's cooperation.
        /// </summary>
        bool CanPossiblyCheckmate(Board board, PlayerColor color);
    }
}
