namespace ChessClient.App
{
    /// <summary>Who is logged in, as the server described them.</summary>
    public sealed class PlayerSession
    {
        public PlayerSession(string username, int elo)
        {
            Username = username;
            Elo = elo;
        }

        public string Username { get; }

        public int Elo { get; }
    }
}
