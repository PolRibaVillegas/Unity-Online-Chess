namespace Chess.Core
{
    /// <summary>
    /// Results that follow from the rules and the board. Resignation, timeout and
    /// draw agreement are match events and belong to the server.
    /// </summary>
    public enum GameStatus
    {
        Ongoing,
        Checkmate,
        Stalemate,
        DrawByInsufficientMaterial,
        DrawByFiftyMoveRule,
        DrawByRepetition
    }
}
