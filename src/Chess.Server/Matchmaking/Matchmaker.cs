using Chess.Core;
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

/// <summary>What a resignation or draw message did, as far as the sender's reply is concerned.</summary>
public enum ActionOutcome
{
    /// <summary>It was carried out, and the messages are sent.</summary>
    Done,

    /// <summary>The player is not in that match, or it has just ended on time.</summary>
    NoMatch,

    OfferNotAllowed,
    NoOffer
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
    private readonly TimeProvider _time;
    private readonly ILogger<Matchmaker> _logger;
    private bool _stopping;

    public Matchmaker(
        MatchmakingQueue queue, IMatchRandom random, MatchSettings settings, TimeProvider time,
        ILogger<Matchmaker> logger)
    {
        _time = time;
        _queue = queue;
        _random = random;
        _settings = settings;
        _logger = logger;

        foreach (string key in settings.IgnoredKeys)
        {
            logger.LogWarning("{Key} is ignored outside Development.", key);
        }

        if (settings.StartFen != null)
        {
            logger.LogWarning("Every match starts from the test position {Fen}.", settings.StartFen);
        }

        if (settings.InitialSeconds != Match.DefaultInitialSeconds)
        {
            logger.LogWarning("Every match uses the test time of {Seconds} seconds.", settings.InitialSeconds);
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
            if (_matches.TryGetValue(connection, out MatchRoom? room) && !EndIfTimeIsUp(room))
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
            // A game already lost on time cannot be left: it ends with its result instead.
            if (!_matches.TryGetValue(connection, out MatchRoom? room) || EndIfTimeIsUp(room))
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
    /// A move that arrives after the time has run out is not applied: both get "game_over" only.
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
            if (verdict == MoveVerdict.TimeUp)
            {
                Finish(room);
                return true;
            }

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
                LogResult(over);
            }
            else
            {
                ScheduleFlag(room);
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
    /// Answers "request_state". Returns false if the player is not in that match. If its time has run
    /// out, both players get "game_over" and the answer is false too.
    /// </summary>
    public bool SendState(ClientConnection connection, string? requestId, string matchId)
    {
        lock (_lock)
        {
            if (!_matches.TryGetValue(connection, out MatchRoom? room) || room.Match.Id != matchId || EndIfTimeIsUp(room))
            {
                return false;
            }

            Send(connection, MessageTypes.MatchState, requestId, room.Match.State());
            return true;
        }
    }

    /// <summary>
    /// Carries out "resign", "draw_offer", "draw_accept" or "draw_decline". A game that ends sends
    /// "game_over" to both players; an offer or a refusal of one is told to both, with the request id
    /// for the sender. For any other outcome than Done, no reply was sent to the request.
    /// </summary>
    /// <param name="type">One of those four message types.</param>
    public ActionOutcome Act(ClientConnection connection, string? requestId, string type, string matchId)
    {
        lock (_lock)
        {
            if (!_matches.TryGetValue(connection, out MatchRoom? room) || room.Match.Id != matchId)
            {
                return ActionOutcome.NoMatch;
            }

            PlayerColor color = room.ColorOf(connection);
            ActionVerdict verdict = type switch
            {
                MessageTypes.Resign => room.Match.Resign(color),
                MessageTypes.DrawOffer => room.Match.OfferDraw(color),
                MessageTypes.DrawAccept => room.Match.AcceptDraw(color),
                MessageTypes.DrawDecline => room.Match.DeclineDraw(color),
                _ => throw new ArgumentException("Not a match action: " + type, nameof(type))
            };

            switch (verdict)
            {
                case ActionVerdict.GameEnded:
                    Finish(room);
                    return ActionOutcome.Done;

                case ActionVerdict.TimeUp:
                    Finish(room);
                    return ActionOutcome.NoMatch;

                case ActionVerdict.DrawOffered:
                    string by = color == PlayerColor.White ? MatchColors.White : MatchColors.Black;
                    Tell(room, connection, requestId, MessageTypes.DrawOffered,
                        new DrawOfferedPayload { MatchId = matchId, By = by });
                    return ActionOutcome.Done;

                case ActionVerdict.DrawDeclined:
                    Tell(room, connection, requestId, MessageTypes.DrawDeclined,
                        new DrawDeclinedPayload { MatchId = matchId });
                    return ActionOutcome.Done;

                case ActionVerdict.OfferNotAllowed:
                    return ActionOutcome.OfferNotAllowed;

                default:
                    return ActionOutcome.NoOffer;
            }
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

            // Time that ran out before the connection ended decides the game.
            if (!_stopping && EndIfTimeIsUp(room))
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

    // Called with the lock held. Sends the same news to both players of a match that goes on.
    private static void Tell(
        MatchRoom room, ClientConnection sender, string? requestId, string type, object payload)
    {
        ClientConnection opponent = room.OpponentOf(sender);
        Send(sender, type, requestId, payload);

        // A failed send ends the match, and the opponent has then been told.
        if (!room.Ended)
        {
            Send(opponent, type, null, payload);
        }
    }

    // Called with the lock held. True if the match ended because its time ran out.
    private bool EndIfTimeIsUp(MatchRoom room)
    {
        if (!room.Match.CheckFlag())
        {
            return false;
        }

        Finish(room);
        return true;
    }

    // Called with the lock held, for a match that has a result but no last move to report.
    private void Finish(MatchRoom room)
    {
        GameOverPayload over = room.Match.Result()!;
        End(room);
        LogResult(over);
        Send(room.White, MessageTypes.GameOver, null, over);
        Send(room.Black, MessageTypes.GameOver, null, over);
    }

    private void LogResult(GameOverPayload over) =>
        _logger.LogInformation(
            "Match {MatchId} result: {Result} ({Reason}).", over.MatchId, over.Result, over.Reason);

    // Called with the lock held.
    private void ScheduleFlag(MatchRoom room)
    {
        if (room.Match.TimeUntilFlag() is TimeSpan left)
        {
            // Whole milliseconds, rounded up: a timer drops fractions and would fire too early.
            var due = TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(left.TotalMilliseconds)));
            room.FlagTimer?.Change(due, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnFlagTimer(MatchRoom room)
    {
        try
        {
            lock (_lock)
            {
                // The timer can fire just after the match ended, or after a move restarted it.
                if (_stopping || room.Ended)
                {
                    return;
                }

                if (!EndIfTimeIsUp(room))
                {
                    ScheduleFlag(room);
                }
            }
        }
        // An exception on a timer thread would stop the whole server.
        catch (Exception exception)
        {
            _logger.LogError(exception, "Match {MatchId}: the flag timer failed.", room.Match.Id);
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
                new Match(Guid.NewGuid().ToString("N"), _settings.StartFen, _time, _settings.InitialSeconds),
                firstIsWhite ? first! : second!,
                firstIsWhite ? second! : first!);

            _matches[room.White] = room;
            _matches[room.Black] = room;
            _logger.LogInformation(
                "Match {MatchId} started: {White} (white) against {Black} (black). Matches: {Count}",
                room.Match.Id, room.White.User?.Username, room.Black.User?.Username, _matches.Count / 2);

            room.FlagTimer = _time.CreateTimer(
                _ => OnFlagTimer(room), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            ScheduleFlag(room);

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
        room.FlagTimer?.Dispose();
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
                InitialSeconds = room.Match.InitialSeconds,
                IncrementSeconds = Match.IncrementSeconds,
                FirstMoveGraceSeconds = Match.FirstMoveGraceSeconds
            }
        };

        // No request id: the server sends it on its own.
        receiver.Send(ProtocolCodec.Encode(MessageTypes.MatchFound, null, payload));
    }

    private static void SendMatchEnded(ClientConnection receiver, string? requestId, MatchRoom room, string reason) =>
        Send(receiver, MessageTypes.MatchEnded, requestId,
            new MatchEndedPayload { MatchId = room.Match.Id, Reason = reason });
}
