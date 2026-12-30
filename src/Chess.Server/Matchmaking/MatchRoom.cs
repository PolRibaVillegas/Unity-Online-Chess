using Chess.Core;
using Chess.Server.Auth;
using Chess.Server.Networking;

namespace Chess.Server.Matchmaking;

/// <summary>
/// One player's place in a match. The place belongs to the account, so it outlives connections:
/// a player who disconnects keeps it, and gets it back by logging in again.
/// Only the <see cref="Matchmaker"/> changes it, while holding its lock.
/// </summary>
public sealed class Seat
{
    public Seat(PlayerColor color, AuthenticatedUser user, ClientConnection connection)
    {
        Color = color;
        UserId = user.UserId;
        Username = user.Username;
        Elo = user.Elo;
        Connection = connection;
    }

    public PlayerColor Color { get; }

    public int UserId { get; }

    /// <summary>The name as it was when the match started.</summary>
    public string Username { get; }

    /// <summary>The Elo as it was when the match started.</summary>
    public int Elo { get; }

    /// <summary>The connection that plays this seat, or null while the player is offline.</summary>
    public ClientConnection? Connection { get; set; }

    /// <summary>
    /// True once <see cref="Connection"/> has been sent "match_found" and "match_state". Until then it gets
    /// no other news of the match, because it would not know the match yet.
    /// </summary>
    public bool Ready { get; set; }

    /// <summary>
    /// The disconnect timer: the time the player had left to return when it last started or was paused,
    /// or null while the player is not offline. It is set when the player's connection ends, and cleared
    /// only once a new connection is ready.
    /// </summary>
    public TimeSpan? OfflineLeft { get; set; }

    /// <summary>
    /// When the disconnect timer last started running (a timestamp of the matchmaker's time provider),
    /// or null while it is paused (both players offline) or not set.
    /// </summary>
    public long? OfflineSince { get; set; }

    public bool IsOffline => OfflineLeft != null;
}

/// <summary>
/// A match and its two seats. Only the <see cref="Matchmaker"/> changes it, while holding its lock.
/// </summary>
public sealed class MatchRoom
{
    public MatchRoom(Match match, Seat white, Seat black)
    {
        Match = match;
        White = white;
        Black = black;
    }

    public Match Match { get; }

    public Seat White { get; }

    public Seat Black { get; }

    public IEnumerable<Seat> Seats => new[] { White, Black };

    /// <summary>True once the match has ended and nobody is in it any more. Used only while holding the matchmaker's lock.</summary>
    public bool Ended { get; set; }

    /// <summary>
    /// When both players were last found offline (a timestamp of the matchmaker's time provider), or null
    /// unless both are offline. Meanwhile the clocks and both disconnect timers are paused.
    /// </summary>
    public long? BothOfflineSince { get; set; }

    /// <summary>Fires at the next moment something can end the game: a flag fall or a disconnect timer.</summary>
    public ITimer? Timer { get; set; }

    /// <summary>The connections that watch the match. A player never does.</summary>
    public HashSet<ClientConnection> Viewers { get; } = new();

    /// <summary>The number of viewers that everybody knows, or null if they were told different ones.</summary>
    public int? ViewersTold { get; set; } = 0;

    /// <summary>When it was told (a timestamp of the matchmaker's time provider), or null if it never was.</summary>
    public long? ViewersToldAt { get; set; }

    /// <summary>Fires when a new number of viewers may be told. Null until it is needed.</summary>
    public ITimer? ViewersTimer { get; set; }

    /// <summary>The seat of this account. The account must be one of the two players.</summary>
    public Seat SeatOf(int userId) => White.UserId == userId ? White : Black;

    public Seat OpponentOf(Seat seat) => seat == White ? Black : White;
}
