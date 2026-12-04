using Chess.Core;
using Chess.Server.Networking;

namespace Chess.Server.Matchmaking;

/// <summary>
/// A match and the two connections playing it. Only the <see cref="Matchmaker"/> changes it,
/// while holding its lock.
/// </summary>
public sealed class MatchRoom
{
    public MatchRoom(Match match, ClientConnection white, ClientConnection black)
    {
        Match = match;
        White = white;
        Black = black;
    }

    public Match Match { get; }

    public ClientConnection White { get; }

    public ClientConnection Black { get; }

    /// <summary>True once the match has ended and nobody is in it any more. Used only while holding the matchmaker's lock.</summary>
    public bool Ended { get; set; }

    /// <summary>Fires when the side to move runs out of time.</summary>
    public ITimer? FlagTimer { get; set; }

    public PlayerColor ColorOf(ClientConnection player) => player == White ? PlayerColor.White : PlayerColor.Black;

    public ClientConnection OpponentOf(ClientConnection player) => player == White ? Black : White;
}
