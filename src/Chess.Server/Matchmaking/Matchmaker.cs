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
/// Runs the queue and the matches. One lock covers both, so a player is never in the queue
/// and in a match at once, and a connection that ends is removed from both together.
/// </summary>
public sealed class Matchmaker
{
    private readonly object _lock = new();
    private readonly Dictionary<ClientConnection, MatchRoom> _matches = new();
    private readonly MatchmakingQueue _queue;
    private readonly IMatchRandom _random;
    private readonly MatchSettings _settings;
    private readonly ILogger<Matchmaker> _logger;
    private bool _stopping;

    public Matchmaker(
        MatchmakingQueue queue, IMatchRandom random, MatchSettings settings, ILogger<Matchmaker> logger)
    {
        _queue = queue;
        _random = random;
        _settings = settings;
        _logger = logger;

        if (settings.IgnoredStartFen)
        {
            logger.LogWarning("{Key} is ignored outside Development.", MatchSettings.StartFenKey);
        }
        else if (settings.StartFen != null)
        {
            logger.LogWarning("Every match starts from the test position {Fen}.", settings.StartFen);
        }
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
    /// created and both get "match_found" and then "match_state", after the status. Does nothing for a player in a match.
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
            if (!_matches.TryGetValue(connection, out MatchRoom? room))
            {
                return false;
            }

            End(room);
            SendMatchEnded(connection, requestId, room, MatchEndReasons.YouLeft);
            SendMatchEnded(room.OpponentOf(connection), null, room, MatchEndReasons.OpponentLeft);
            return true;
        }
    }

    /// <summary>
    /// Plays a move. An applied move goes to both players, followed by "game_over" if it ends the game.
    /// A refused one is answered with "move_rejected" and "match_state", and the opponent sees nothing.
    /// Returns false, and sends nothing, if the player is not in the match the message names.
    /// </summary>
    public bool Move(ClientConnection connection, string? requestId, MovePayload move)
    {
        lock (_lock)
        {
            if (!_matches.TryGetValue(connection, out MatchRoom? room) || room.Match.Id != move.MatchId)
            {
                return false;
            }

            MoveVerdict verdict = room.Match.TryMove(room.ColorOf(connection), move.From, move.To, move.Promotion);
            if (verdict != MoveVerdict.Applied)
            {
                Reject(room, connection, requestId, verdict);
                return true;
            }

            ClientConnection opponent = room.OpponentOf(connection);
            MoveAppliedPayload applied = room.Match.LastMove();
            GameOverPayload? over = room.Match.Result();

            // A finished match is removed before anything is sent, so that a send that fails
            // cannot report it to the other player as a disconnection.
            if (over != null)
            {
                End(room);
                _logger.LogInformation(
                    "Match {MatchId} result: {Result} ({Reason}).", over.MatchId, over.Result, over.Reason);
            }

            Send(connection, MessageTypes.MoveApplied, requestId, applied);

            // While the game goes on, a failed send ends the match, and the opponent has then been told.
            if (over == null && room.Ended)
            {
                return true;
            }

            Send(opponent, MessageTypes.MoveApplied, null, applied);
            if (over != null)
            {
                Send(connection, MessageTypes.GameOver, null, over);
                Send(opponent, MessageTypes.GameOver, null, over);
            }

            return true;
        }
    }

    /// <summary>
    /// Answers "request_state". Returns false, and sends nothing, if the player is not in that match.
    /// </summary>
    public bool SendState(ClientConnection connection, string? requestId, string matchId)
    {
        lock (_lock)
        {
            if (!_matches.TryGetValue(connection, out MatchRoom? room) || room.Match.Id != matchId)
            {
                return false;
            }

            Send(connection, MessageTypes.MatchState, requestId, room.Match.State());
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

            if (!_matches.TryGetValue(connection, out MatchRoom? room))
            {
                return;
            }

            End(room);
            if (!_stopping)
            {
                SendMatchEnded(room.OpponentOf(connection), null, room, MatchEndReasons.OpponentDisconnected);
            }
        }
    }

    // Called with the lock held.
    private void Reject(MatchRoom room, ClientConnection sender, string? requestId, MoveVerdict verdict)
    {
        _logger.LogInformation("Match {MatchId}: a move was rejected ({Verdict}).", room.Match.Id, verdict);

        string reason = verdict == MoveVerdict.NotYourTurn
            ? MoveRejectReasons.NotYourTurn
            : MoveRejectReasons.IllegalMove;
        Send(sender, MessageTypes.MoveRejected, requestId,
            new MoveRejectedPayload { MatchId = room.Match.Id, Reason = reason });

        if (!room.Ended)
        {
            Send(sender, MessageTypes.MatchState, null, room.Match.State());
        }
    }

    // Called with the lock held.
    private void PairWaitingPlayers()
    {
        // Each join adds one player, so one pair at most, but a loop costs nothing and cannot miss one.
        while (_queue.TryTakePair(out ClientConnection? first, out ClientConnection? second))
        {
            bool firstIsWhite = _random.FirstPlayerIsWhite();
            var room = new MatchRoom(
                new Match(Guid.NewGuid().ToString("N"), _settings.StartFen),
                firstIsWhite ? first! : second!,
                firstIsWhite ? second! : first!);

            _matches[room.White] = room;
            _matches[room.Black] = room;
            _logger.LogInformation(
                "Match {MatchId} started: {White} (white) against {Black} (black). Matches: {Count}",
                room.Match.Id, room.White.User?.Username, room.Black.User?.Username, _matches.Count / 2);

            // A send that fails can end the match, through ConnectionEnded, before the next one is sent.
            SendMatchFound(room, room.White);
            if (!room.Ended)
            {
                SendMatchFound(room, room.Black);
            }

            MatchStatePayload state = room.Match.State();
            if (!room.Ended)
            {
                Send(room.White, MessageTypes.MatchState, null, state);
            }

            if (!room.Ended)
            {
                Send(room.Black, MessageTypes.MatchState, null, state);
            }
        }
    }

    // Called with the lock held.
    private void End(MatchRoom room)
    {
        room.Ended = true;
        _matches.Remove(room.White);
        _matches.Remove(room.Black);
        _logger.LogInformation("Match {MatchId} ended. Matches: {Count}", room.Match.Id, _matches.Count / 2);
    }

    private static void Send(ClientConnection receiver, string type, string? requestId, object payload) =>
        receiver.Send(ProtocolCodec.Encode(type, requestId, payload));

    private static void SendQueueStatus(ClientConnection connection, string? requestId, bool searching) =>
        connection.Send(ProtocolCodec.Encode(
            MessageTypes.QueueStatus, requestId, new QueueStatusPayload { Searching = searching }));

    private static void SendMatchFound(MatchRoom room, ClientConnection receiver)
    {
        ClientConnection opponent = room.OpponentOf(receiver);
        var payload = new MatchFoundPayload
        {
            MatchId = room.Match.Id,
            Color = receiver == room.White ? MatchColors.White : MatchColors.Black,
            OpponentName = opponent.User!.Username,
            OpponentElo = opponent.User.Elo,
            TimeControl = new TimeControlPayload
            {
                InitialSeconds = Match.InitialSeconds,
                IncrementSeconds = Match.IncrementSeconds
            }
        };

        // No request id: the server sends it on its own.
        receiver.Send(ProtocolCodec.Encode(MessageTypes.MatchFound, null, payload));
    }

    private static void SendMatchEnded(ClientConnection receiver, string? requestId, MatchRoom room, string reason) =>
        Send(receiver, MessageTypes.MatchEnded, requestId,
            new MatchEndedPayload { MatchId = room.Match.Id, Reason = reason });
}
