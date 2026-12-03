using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Networking;

namespace Chess.Server.Matchmaking;

public enum JoinOutcome
{
    /// <summary>The player is in the queue. They may have been paired at once.</summary>
    Searching,

    /// <summary>The connection is closing, so nothing was queued.</summary>
    NotSearching,

    /// <summary>The player is in a match and must leave it first. No reply was sent.</summary>
    AlreadyInMatch
}

/// <summary>
/// Runs the queue and the temporary matches. One lock covers both, so a player is never in the queue
/// and in a match at once, and a connection that ends is removed from both together.
/// </summary>
public sealed class Matchmaker
{
    private readonly object _lock = new();
    private readonly Dictionary<ClientConnection, ActiveMatch> _matches = new();
    private readonly MatchmakingQueue _queue;
    private readonly IMatchRandom _random;
    private readonly ILogger<Matchmaker> _logger;
    private bool _stopping;

    public Matchmaker(MatchmakingQueue queue, IMatchRandom random, ILogger<Matchmaker> logger)
    {
        _queue = queue;
        _random = random;
        _logger = logger;
    }

    /// <summary>Number of matches in progress.</summary>
    public int ActiveMatchCount
    {
        get
        {
            lock (_lock)
            {
                return _matches.Count / 2;
            }
        }
    }

    /// <summary>
    /// Queues the player and answers with "queue_status". If that makes two players, the match is
    /// created and both get "match_found", after the status. Does nothing for a player in a match.
    /// </summary>
    public JoinOutcome Join(ClientConnection connection, string? requestId)
    {
        lock (_lock)
        {
            if (_matches.ContainsKey(connection))
            {
                return JoinOutcome.AlreadyInMatch;
            }

            bool searching = _queue.TryJoin(connection);
            SendQueueStatus(connection, requestId, searching);
            if (searching)
            {
                PairWaitingPlayers();
            }

            return searching ? JoinOutcome.Searching : JoinOutcome.NotSearching;
        }
    }

    /// <summary>
    /// Takes the player out of the queue and answers with "queue_status". A player who was already
    /// paired is not queued, so the answer is the same and the match goes on.
    /// </summary>
    public void LeaveQueue(ClientConnection connection, string? requestId)
    {
        lock (_lock)
        {
            _queue.Remove(connection);
            SendQueueStatus(connection, requestId, false);
        }
    }

    /// <summary>
    /// Ends the player's match. The player gets "match_ended" as the reply and the opponent gets it
    /// on its own. Returns false, and sends nothing, if the player is not in a match.
    /// </summary>
    public bool LeaveMatch(ClientConnection connection, string? requestId)
    {
        lock (_lock)
        {
            if (!_matches.TryGetValue(connection, out ActiveMatch? match))
            {
                return false;
            }

            End(match);
            SendMatchEnded(connection, requestId, match, MatchEndReasons.YouLeft);
            SendMatchEnded(match.OpponentOf(connection), null, match, MatchEndReasons.OpponentLeft);
            return true;
        }
    }

    /// <summary>
    /// Called when the server starts to stop, before the connections are closed. From then on a
    /// connection that ends does not tell its opponent, because the opponent's connection is closing
    /// too and its client must see the lost connection, not "opponent disconnected".
    /// </summary>
    public void BeginShutdown()
    {
        lock (_lock)
        {
            _stopping = true;
        }
    }

    /// <summary>
    /// Removes a connection that is closing or has ended from the queue and from its match, and tells
    /// the opponent, unless the server is stopping. Safe to call again for the same connection.
    /// </summary>
    public void ConnectionEnded(ClientConnection connection)
    {
        lock (_lock)
        {
            _queue.Remove(connection);

            if (!_matches.TryGetValue(connection, out ActiveMatch? match))
            {
                return;
            }

            End(match);
            if (!_stopping)
            {
                SendMatchEnded(match.OpponentOf(connection), null, match, MatchEndReasons.OpponentDisconnected);
            }
        }
    }

    // Called with the lock held.
    private void PairWaitingPlayers()
    {
        // Each join adds one player, so one pair at most, but a loop costs nothing and cannot miss one.
        while (_queue.TryTakePair(out ClientConnection? first, out ClientConnection? second))
        {
            bool firstIsWhite = _random.FirstPlayerIsWhite();
            var match = new ActiveMatch(
                Guid.NewGuid().ToString("N"),
                firstIsWhite ? first! : second!,
                firstIsWhite ? second! : first!);

            _matches[match.White] = match;
            _matches[match.Black] = match;
            _logger.LogInformation(
                "Match {MatchId} started: {White} (white) against {Black} (black). Matches: {Count}",
                match.Id, match.White.User?.Username, match.Black.User?.Username, _matches.Count / 2);

            SendMatchFound(match, match.White);

            // A send that fails can end the match, through ConnectionEnded, before the second is sent.
            if (!match.Ended)
            {
                SendMatchFound(match, match.Black);
            }
        }
    }

    // Called with the lock held.
    private void End(ActiveMatch match)
    {
        match.Ended = true;
        _matches.Remove(match.White);
        _matches.Remove(match.Black);
        _logger.LogInformation("Match {MatchId} ended. Matches: {Count}", match.Id, _matches.Count / 2);
    }

    private static void SendQueueStatus(ClientConnection connection, string? requestId, bool searching) =>
        connection.Send(ProtocolCodec.Encode(
            MessageTypes.QueueStatus, requestId, new QueueStatusPayload { Searching = searching }));

    private static void SendMatchFound(ActiveMatch match, ClientConnection receiver)
    {
        ClientConnection opponent = match.OpponentOf(receiver);
        var payload = new MatchFoundPayload
        {
            MatchId = match.Id,
            Color = receiver == match.White ? MatchColors.White : MatchColors.Black,
            OpponentName = opponent.User!.Username,
            OpponentElo = opponent.User.Elo,
            TimeControl = new TimeControlPayload
            {
                InitialSeconds = ActiveMatch.InitialSeconds,
                IncrementSeconds = ActiveMatch.IncrementSeconds
            }
        };

        // No request id: the server sends it on its own.
        receiver.Send(ProtocolCodec.Encode(MessageTypes.MatchFound, null, payload));
    }

    private static void SendMatchEnded(ClientConnection receiver, string? requestId, ActiveMatch match, string reason) =>
        receiver.Send(ProtocolCodec.Encode(
            MessageTypes.MatchEnded, requestId, new MatchEndedPayload { MatchId = match.Id, Reason = reason }));
}
