namespace ChessClient.App
{
    /// <summary>
    /// Who is using the client. Placeholder data until Phase 4, when the server provides it.
    /// </summary>
    public sealed class PlayerSession
    {
        public const int StartingElo = 1200;

        public PlayerSession(string username, int elo)
        {
            Username = username;
            Elo = elo;
        }

        public string Username { get; }

        public int Elo { get; }
    }
}
