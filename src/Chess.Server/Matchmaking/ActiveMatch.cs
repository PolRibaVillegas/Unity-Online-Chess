using Chess.Server.Networking;

namespace Chess.Server.Matchmaking;

/// <summary>
/// The temporary match of Phase 5: two paired players, held in memory. Phase 6 turns it into the
/// real match. Only the <see cref="Matchmaker"/> changes it, while holding its lock.
/// </summary>
public sealed class ActiveMatch
{
    public const int InitialSeconds = 5 * 60;
    public const int IncrementSeconds = 0;

    public ActiveMatch(string id, ClientConnection white, ClientConnection black)
    {
        Id = id;
        White = white;
        Black = black;
    }

    public string Id { get; }

    public ClientConnection White { get; }

    public ClientConnection Black { get; }

    /// <summary>True once the match has ended and nobody is in it any more. Used only while holding the matchmaker's lock.</summary>
    public bool Ended { get; set; }

    public ClientConnection OpponentOf(ClientConnection player) => player == White ? Black : White;
}
