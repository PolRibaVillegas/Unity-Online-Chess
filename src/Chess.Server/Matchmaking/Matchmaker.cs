using System.Diagnostics.Metrics;
using System.Net.WebSockets;
using Chess.Core;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Auth;
using Chess.Server.Data;
using Chess.Server.Networking;
using Chess.Server.Rating;
using Microsoft.Extensions.Options;

namespace Chess.Server.Matchmaking;

public enum JoinOutcome
{
    /// <summary>The player is in the queue. They may have been paired at once.</summary>
    Searching,

    /// <summary>The connection is closing, so nothing was queued.</summary>
    NotSearching,

    /// <summary>The player is in a match and must finish it first. No reply was sent.</summary>
    AlreadyInMatch
}

/// <summary>What a resignation or draw message did, as far as the sender's reply is concerned.</summary>
public enum ActionOutcome
{
    /// <summary>It was carried out, and the messages are sent.</summary>
    Done,

    /// <summary>The player is not in that match, or it has just ended on time or by abandonment.</summary>
    NoMatch,

    OfferNotAllowed,
    NoOffer
}

/// <summary>What happened to a "watch".</summary>
public enum WatchOutcome
{
    /// <summary>The state was sent. There is nothing more to answer.</summary>
    Watching,

    /// <summary>The match does not exist or has ended.</summary>
    NoMatch,

    AlreadyInMatch,
    AlreadySearching,
    TooManyViewers
}

/// <summary>
/// Runs the queue and the matches. One lock covers both, so a player is never in the queue
/// and in a match at once, and a connection that ends is removed from both together.
/// <para>
/// A match belongs to the two accounts, not to their connections. When a player's connection ends,
/// they keep their seat and a disconnect timer starts; if they do not log in again before it runs out,
/// the other player wins. A newer connection of the same account takes the seat over.
/// </para>
/// </summary>
public sealed class Matchmaker
{
    /// <summary>How long a disconnected player has to come back before the other player wins.</summary>
    public static readonly TimeSpan DisconnectLimit = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long after a result was sent a login that replaces the account's connection gets it again.
    /// It covers the time the server can take to notice a broken connection, plus the client's reconnect delays.
    /// </summary>
    public static readonly TimeSpan RecentResultLimit = TimeSpan.FromMinutes(2);

    /// <summary>How long both players can be offline at once before the game is a draw.</summary>
    public static readonly TimeSpan BothOfflineLimit = TimeSpan.FromSeconds(30);

    /// <summary>How many can watch one match. Each of them is sent every move.</summary>
    public const int MaxViewers = 50;

    /// <summary>The number of viewers of a match is told at most this often.</summary>
    public static readonly TimeSpan TimeBetweenViewerCounts = TimeSpan.FromSeconds(1);

    private readonly TimedLock _lock;

    // Both players of each match, by account.
    private readonly Dictionary<int, MatchRoom> _rooms = new();

    // The same matches, by their id.
    private readonly Dictionary<string, MatchRoom> _roomsById = new();

    // The match each viewer is watching.
    private readonly Dictionary<ClientConnection, MatchRoom> _watching = new();

    // The result of each account's last game, if it could not be sent; it goes out after their next login.
    private readonly Dictionary<int, GameOverPayload> _missedResults = new();

    // The result of each account's last game that was sent, where and when. It may have gone to a broken
    // connection the server had not noticed yet, so a login soon after can get it again.
    private readonly Dictionary<int, (GameOverPayload Result, ClientConnection SentTo, long SentAt)> _recentResults = new();

    // When each account's last match started, for those that must still wait before the next one.
    private readonly Dictionary<int, long> _lastStarts = new();
    private readonly TimeSpan _timeBetweenMatches;

    // Fires when the next waiting player may play again.
    private readonly ITimer _pairingTimer;
    private readonly MatchmakingQueue _queue;
    private readonly IMatchRandom _random;
    private readonly MatchSettings _settings;
    private readonly MatchRecorder _recorder;
    private readonly OpenMatchStore _openMatches;
    private readonly TimeProvider _time;
    private readonly ILogger<Matchmaker> _logger;
    private bool _stopping;

    public Matchmaker(
        MatchmakingQueue queue, IMatchRandom random, MatchSettings settings, MatchRecorder recorder,
        OpenMatchStore openMatches, IOptions<MatchmakingOptions> options, TimeProvider time, IMeterFactory meters, ILogger<Matchmaker> logger)
    {
        _lock = new TimedLock(meters);
        _recorder = recorder;
        _openMatches = openMatches;
        _time = time;
        _queue = queue;
        _random = random;
        _settings = settings;
        _logger = logger;
        _timeBetweenMatches = options.Value.TimeBetweenMatches;
        _pairingTimer = time.CreateTimer(
            _ => OnPairingTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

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

    /// <summary>
    /// Raised once for each match that ends with a result, also when no player is connected to receive it.
    /// The match has been rated and saved by then, if it could be. The payload has no receiver's color.
    /// It runs while the matchmaker's lock is held: a handler must be quick and must not call the matchmaker.
    /// </summary>
    public event Action<GameOverPayload>? ResultDecided;

    /// <summary>Number of matches in progress, including those with a player offline.</summary>
    public int ActiveMatchCount
    {
        get
        {
            using (_lock.Enter())
            {
                return _rooms.Count / 2;
            }
        }
    }

    /// <summary>Number of connections that are watching a match.</summary>
    public int ViewerCount
    {
        get
        {
            using (_lock.Enter())
            {
                return _watching.Count;
            }
        }
    }

    /// <summary>
    /// The matches in progress with the highest average Elo, best first, including those with a player
    /// offline. Of those with the same average, the newest goes first.
    /// </summary>
    public LiveMatchPayload[] BestMatches(int count)
    {
        using (_lock.Enter())
        {
            return _rooms
                // Each match is there once per player.
                .Where(entry => entry.Key == entry.Value.White.UserId)
                .Select(entry => entry.Value)
                .OrderByDescending(room => room.White.Elo + room.Black.Elo)
                .ThenByDescending(room => room.Match.StartedAt)
                .Take(count)
                .Select(room => new LiveMatchPayload
                {
                    MatchId = room.Match.Id,
                    WhiteName = room.White.Username,
                    WhiteElo = room.White.Elo,
                    BlackName = room.Black.Username,
                    BlackElo = room.Black.Elo,
                    MoveNumber = room.Match.MoveNumber
                })
                .ToArray();
        }
    }

    /// <summary>
    /// Queues the player and answers with "queue_status". If that makes two players, the match is
    /// created and both get "match_found" and then "match_state", after the status. A player whose last match
    /// started a moment ago waits in the queue until they may play again. Does nothing for a player in a match.
    /// </summary>
    public JoinOutcome Join(ClientConnection connection, string? requestId)
    {
        using (_lock.Enter())
        {
            if (connection.User is { } user && _rooms.TryGetValue(user.UserId, out MatchRoom? room) && !EndIfDue(room))
            {
                return JoinOutcome.AlreadyInMatch;
            }

            // A new match never interrupts what somebody is watching: searching ends the watching.
            StopWatching(connection);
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
        using (_lock.Enter())
        {
            _queue.Remove(connection);
            SendQueueStatus(connection, requestId, false);
        }
    }

    /// <summary>
    /// Plays a move. An applied move goes to both players, followed by "game_over" if it ends the game.
    /// A refused one is answered with "move_rejected" and "match_state", and the opponent sees nothing.
    /// A move that arrives after the game was decided by time or by a disconnect timer is not applied:
    /// both get "game_over" only.
    /// Returns false, and sends nothing, if the player is not in the match the message names.
    /// </summary>
    public bool Move(ClientConnection connection, string? requestId, MovePayload move)
    {
        using (_lock.Enter())
        {
            if (!TryGetPlayer(connection, move.MatchId, out MatchRoom? room, out Seat? seat))
            {
                return false;
            }

            if (EndIfDue(room))
            {
                return true;
            }

            MoveVerdict verdict = room.Match.TryMove(seat.Color, move.From, move.To, move.Promotion);
            if (verdict == MoveVerdict.TimeUp)
            {
                Finish(room);
                return true;
            }

            if (verdict != MoveVerdict.Applied)
            {
                Reject(room, seat, requestId, verdict);
                return true;
            }

            Seat opponent = room.OpponentOf(seat);
            MoveAppliedPayload applied = room.Match.LastMove();
            GameOverPayload? over = room.Match.Result();

            // A finished match is removed before anything is sent, so that a send that fails
            // cannot start a disconnect timer in it.
            if (over != null)
            {
                Conclude(room, over);
            }
            else
            {
                Schedule(room);
            }

            // A failed send takes that player offline, and the other one is told; the rest still goes out.
            SendTo(seat, MessageTypes.MoveApplied, requestId, applied);
            SendTo(opponent, MessageTypes.MoveApplied, null, applied);
            if (over != null)
            {
                SendResult(seat, over);
                SendResult(opponent, over);
            }

            // The players come first.
            TellViewers(room, MessageTypes.WatchMove, applied);
            if (over != null) TellViewersResult(room, over);
            return true;
        }
    }

    /// <summary>
    /// Answers "request_state". Returns false if the player is not in that match. If the game has just
    /// been decided by time or by a disconnect timer, both players get "game_over" and the answer is false too.
    /// </summary>
    public bool SendState(ClientConnection connection, string? requestId, string matchId)
    {
        using (_lock.Enter())
        {
            if (!TryGetPlayer(connection, matchId, out MatchRoom? room, out Seat? seat) || EndIfDue(room))
            {
                return false;
            }

            SendTo(seat, MessageTypes.MatchState, requestId, StateFor(room));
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
        using (_lock.Enter())
        {
            if (!TryGetPlayer(connection, matchId, out MatchRoom? room, out Seat? seat) || EndIfDue(room))
            {
                return ActionOutcome.NoMatch;
            }

            PlayerColor color = seat.Color;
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
                    Tell(room, seat, requestId, MessageTypes.DrawOffered,
                        new DrawOfferedPayload { MatchId = matchId, By = by });
                    return ActionOutcome.Done;

                case ActionVerdict.DrawDeclined:
                    Tell(room, seat, requestId, MessageTypes.DrawDeclined,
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
    /// Called while a connection is being registered for its account, after it has its user and before
    /// the account's earlier connection is closed. If the account has a match, this connection takes
    /// the seat, silently: the earlier connection's end then changes nothing, and the opponent is not told.
    /// The seat gets no news until <see cref="Resume"/> has sent it the match.
    /// </summary>
    public void ClaimSeat(ClientConnection connection)
    {
        using (_lock.Enter())
        {
            if (_stopping || connection.IsClosing || connection.User is not { } user
                || !_rooms.TryGetValue(user.UserId, out MatchRoom? room))
            {
                return;
            }

            Seat seat = room.SeatOf(user.UserId);
            if (seat.Connection == connection)
            {
                return;
            }

            bool handover = seat.Connection != null;
            seat.Connection = connection;
            seat.Ready = false;
            connection.MatchId = room.Match.Id;
            _logger.LogInformation(
                handover
                    ? "Match {MatchId}: a newer connection of user {UserId} takes over the seat."
                    : "Match {MatchId}: user {UserId} is back.",
                room.Match.Id, user.UserId);
        }
    }

    /// <summary>
    /// Called after "auth_ok" has been queued. If this connection holds a seat that has not been sent
    /// the match yet, it gets "match_found" (resumed) and "match_state", then "opponent_disconnected"
    /// if the opponent is offline. A player who was offline is then back, and the opponent gets
    /// "opponent_reconnected".
    /// A result the player missed, including one decided just now, then follows as "game_over" with "missed".
    /// So does a result sent within <see cref="RecentResultLimit"/> when this login replaced an older
    /// connection, which may have been broken without the server knowing.
    /// </summary>
    /// <param name="replacing">True if this login closed an older connection of the account.</param>
    public void Resume(ClientConnection connection, bool replacing = false)
    {
        using (_lock.Enter())
        {
            if (_stopping || connection.User is not { } user)
            {
                return;
            }

            int userId = user.UserId;
            if (_rooms.TryGetValue(userId, out MatchRoom? room))
            {
                ResumeMatch(connection, user, room);
            }

            // Sent once. If the send is dropped, it is kept for the next login.
            if (_missedResults.Remove(userId, out GameOverPayload? missed))
            {
                CatchUpElo(connection, missed);
                if (!Send(connection, MessageTypes.GameOver, null, missed))
                {
                    _missedResults.TryAdd(userId, missed);
                }

                return;
            }

            if (!_recentResults.Remove(userId, out var recent))
            {
                return;
            }

            // Also when it is not sent again: this is the account's last result, so its rating is current.
            CatchUpElo(connection, recent.Result);

            // Sent again at most once, soon after, and only if it may not have arrived.
            if (_time.GetElapsedTime(recent.SentAt) < RecentResultLimit
                && (replacing || EndedBroken(recent.SentTo)))
            {
                Send(connection, MessageTypes.GameOver, null, recent.Result);
            }
        }
    }

    // True if the connection ended without a proper close, so what was queued to it may not have arrived.
    private static bool EndedBroken(ClientConnection connection) =>
        connection.EndReason is DisconnectReason.HeartbeatTimeout or DisconnectReason.ConnectionLost
            or DisconnectReason.SendQueueFull;

    // Called with the lock held, from Resume.
    private void ResumeMatch(ClientConnection connection, AuthenticatedUser user, MatchRoom room)
    {
        Seat seat = room.SeatOf(user.UserId);

        // The match may have started after ClaimSeat, with the account's older connection, which was
        // then closed. This connection is the account's newest (registrations run one at a time), so it takes the seat.
        if (seat.Connection == null && !connection.IsClosing)
        {
            seat.Connection = connection;
            seat.Ready = false;
            connection.MatchId = room.Match.Id;
            _logger.LogInformation(
                "Match {MatchId}: user {UserId} is back.", room.Match.Id, user.UserId);
        }

        // A game decided meanwhile is kept as a missed result, which Resume sends next.
        if (seat.Connection != connection || seat.Ready || EndIfDue(room))
        {
            return;
        }

        Introduce(room, seat, resumed: true);
    }

    /// <summary>
    /// Called when the server starts to stop, before the connections are closed. From then on a
    /// connection that ends drops its match without telling the opponent, because the opponent's
    /// connection is closing too and its client must see the lost connection. The match stays among the
    /// open ones in the database, so both players are told after the next start.
    /// </summary>
    public void BeginShutdown()
    {
        using (_lock.Enter())
        {
            _stopping = true;
            _pairingTimer.Dispose();
        }
    }

    /// <summary>
    /// Removes a connection that is closing or has ended from the queue. If it was playing a match,
    /// the player goes offline: their disconnect timer starts and the opponent gets "opponent_disconnected".
    /// If the game was already decided (a clock or a disconnect timer had run out), it ends instead.
    /// Safe to call again for the same connection, and does nothing for a connection whose seat was taken over.
    /// </summary>
    public void ConnectionEnded(ClientConnection connection)
    {
        using (_lock.Enter())
        {
            _queue.Remove(connection);
            StopWatching(connection);

            if (connection.User is not { } user || !_rooms.TryGetValue(user.UserId, out MatchRoom? room))
            {
                return;
            }

            Seat seat = room.SeatOf(user.UserId);
            if (seat.Connection != connection)
            {
                return;
            }

            if (_stopping)
            {
                End(room);
                return;
            }

            seat.Connection = null;
            seat.Ready = false;

            // One reading of the time, so that nothing can run out between the check and the pause below.
            long now = _time.GetTimestamp();

            // A game already decided by time is reported as such.
            if (EndIfDue(room, now))
            {
                return;
            }

            // A player whose new connection failed before getting the match was still offline,
            // and the opponent was never told they were back.
            if (seat.IsOffline)
            {
                return;
            }

            Seat opponent = room.OpponentOf(seat);
            seat.OfflineLeft = DisconnectLimit;

            if (!opponent.IsOffline)
            {
                seat.OfflineSince = now;
                _logger.LogInformation(
                    "Match {MatchId}: user {UserId} disconnected and has {Seconds} seconds to return.",
                    room.Match.Id, user.UserId, DisconnectLimit.TotalSeconds);
                Schedule(room);
                SendTo(opponent, MessageTypes.OpponentDisconnected, null,
                    new OpponentDisconnectedPayload { MatchId = room.Match.Id, MsLeft = Milliseconds(DisconnectLimit) });
                TellViewersStatus(room);
                return;
            }

            // Both are offline now: the clocks and both disconnect timers stop, and the draw timer starts.
            // No player is connected to be told.
            opponent.OfflineLeft = OfflineLeft(opponent, now);
            opponent.OfflineSince = null;
            room.Match.Pause(now);
            room.BothOfflineSince = now;
            _logger.LogInformation(
                "Match {MatchId}: both players are offline. It is a draw unless one returns within {Seconds} seconds.",
                room.Match.Id, BothOfflineLimit.TotalSeconds);
            Schedule(room);
            TellViewersStatus(room);
        }
    }

    // Called with the lock held. The room and seat of a ready connection in the named match.
    private bool TryGetPlayer(
        ClientConnection connection, string matchId,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MatchRoom? room,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Seat? seat)
    {
        seat = null;
        if (connection.User is not { } user || !_rooms.TryGetValue(user.UserId, out room) || room.Match.Id != matchId)
        {
            room = null;
            return false;
        }

        seat = room.SeatOf(user.UserId);
        return seat.Connection == connection && seat.Ready;
    }

    // Called with the lock held. Sends "match_found" and "match_state" to the seat's connection, which
    // makes it ready, then settles who is offline.
    private void Introduce(MatchRoom room, Seat seat, bool resumed)
    {
        if (room.Ended || seat.Connection is not { } connection)
        {
            return;
        }

        SendMatchFound(room, seat, connection, resumed);

        // The player's own timer stops as soon as they have the match, so it is not shown to them.
        Send(connection, MessageTypes.MatchState, null, StateFor(room, receiver: seat));

        // A send that failed has ended the connection, and the seat is offline again.
        if (room.Ended || seat.Connection != connection)
        {
            return;
        }

        seat.Ready = true;
        Seat opponent = room.OpponentOf(seat);

        // Read now: if telling the opponent below fails, their connection ends, and that already
        // sends this player "opponent_disconnected".
        bool opponentWasOffline = opponent.IsOffline;

        bool returned = seat.IsOffline;

        if (returned)
        {
            seat.OfflineLeft = null;
            seat.OfflineSince = null;

            // Back from both being offline: the clocks and the opponent's timer go on from where they stopped.
            if (room.BothOfflineSince != null)
            {
                long now = _time.GetTimestamp();
                room.BothOfflineSince = null;
                room.Match.Resume(now);
                opponent.OfflineSince = now;
            }

            _logger.LogInformation("Match {MatchId}: user {UserId} has returned.", room.Match.Id, seat.UserId);
            Schedule(room);
            SendTo(opponent, MessageTypes.OpponentReconnected, null,
                new OpponentReconnectedPayload { MatchId = room.Match.Id });
        }

        if (opponentWasOffline && opponent.IsOffline)
        {
            SendTo(seat, MessageTypes.OpponentDisconnected, null,
                new OpponentDisconnectedPayload { MatchId = room.Match.Id, MsLeft = OfflineMsLeft(opponent) });
        }

        // Last, because a send that fails takes the player offline again.
        if (returned) TellViewersStatus(room);
        if (room.Viewers.Count > 0)
        {
            SendTo(seat, MessageTypes.Viewers, null, ViewersOf(room));
            ToldOne(room);
        }
    }

    /// <summary>
    /// Makes the connection a viewer of the match and answers with "watch_state". From then on it gets
    /// "watch_move", "watch_status", "viewers" and, at the end, "watch_over". It can only watch: every
    /// message about playing the match is refused as from anybody who is not in it. A connection watches one
    /// match at a time, so this ends watching another one. For any other outcome than Watching, no reply
    /// was sent, and an earlier match is still watched.
    /// </summary>
    public WatchOutcome Watch(ClientConnection connection, string? requestId, string matchId)
    {
        using (_lock.Enter())
        {
            // Nobody would remove a connection that has already ended.
            if (_stopping || connection.IsClosing || connection.User is not { } user)
            {
                return WatchOutcome.NoMatch;
            }

            if (_rooms.TryGetValue(user.UserId, out MatchRoom? own) && !EndIfDue(own))
            {
                return WatchOutcome.AlreadyInMatch;
            }

            if (_queue.Contains(connection))
            {
                return WatchOutcome.AlreadySearching;
            }

            if (!_roomsById.TryGetValue(matchId, out MatchRoom? room) || EndIfDue(room))
            {
                return WatchOutcome.NoMatch;
            }

            // Asking again for the same match only gives its state again.
            if (!room.Viewers.Contains(connection))
            {
                if (room.Viewers.Count >= MaxViewers)
                {
                    return WatchOutcome.TooManyViewers;
                }

                StopWatching(connection);
                room.Viewers.Add(connection);
                _watching[connection] = room;
            }

            MatchStatePayload state = StateFor(room);
            // It is between the players.
            state.DrawOfferBy = null;
            Send(connection, MessageTypes.WatchState, requestId, new WatchStatePayload
            {
                White = new WatchedPlayerPayload { Name = room.White.Username, Elo = room.White.Elo },
                Black = new WatchedPlayerPayload { Name = room.Black.Username, Elo = room.Black.Elo },
                InitialSeconds = room.Match.InitialSeconds,
                State = state,
                Viewers = room.Viewers.Count
            });
            ToldOne(room);
            return WatchOutcome.Watching;
        }
    }

    /// <summary>Ends watching, if the connection watches a match. Safe to call again.</summary>
    public void StopWatching(ClientConnection connection)
    {
        using (_lock.Enter())
        {
            if (_watching.Remove(connection, out MatchRoom? room))
            {
                room.Viewers.Remove(connection);
                ViewersChanged(room);
            }
        }
    }

    // Called with the lock held. Sending only queues the message, so a slow viewer delays nobody. One
    // whose queue is full is disconnected, which removes it from the viewers: that is why they are copied.
    private static void TellViewers(MatchRoom room, string type, object payload)
    {
        if (room.Viewers.Count == 0)
        {
            return;
        }

        string message = ProtocolCodec.Encode(type, null, payload);
        foreach (ClientConnection viewer in room.Viewers.ToArray())
        {
            // Dropping one viewer can, in rare cases, end the match, which tells the others the result.
            // Nothing may follow that.
            if (room.Viewers.Contains(viewer)) viewer.Send(message);
        }
    }

    // Called with the lock held, when a player has disconnected or returned.
    private void TellViewersStatus(MatchRoom room)
    {
        if (room.Ended || room.Viewers.Count == 0)
        {
            return;
        }

        TellViewers(room, MessageTypes.WatchStatus, new WatchStatusPayload
        {
            MatchId = room.Match.Id,
            Clocks = room.Match.Clocks(),
            DisconnectMsLeft = DisconnectTimers(room)
        });
    }

    // Called with the lock held, after the players have been told. The match has been removed by then.
    private void TellViewersResult(MatchRoom room, GameOverPayload over)
    {
        TellViewers(room, MessageTypes.WatchOver, new WatchOverPayload
        {
            MatchId = over.MatchId,
            Result = over.Result,
            Reason = over.Reason,
            Clocks = over.Clocks,
            Elo = over.Elo
        });
        foreach (ClientConnection viewer in room.Viewers)
        {
            _watching.Remove(viewer);
        }

        room.Viewers.Clear();
    }

    private static ViewersPayload ViewersOf(MatchRoom room) =>
        new() { MatchId = room.Match.Id, Count = room.Viewers.Count };

    // Called with the lock held, after telling the number of viewers to one connection only. If the others
    // were last told another number, everybody is told again, even if it goes back to that one meanwhile:
    // otherwise this connection would keep a wrong number.
    private void ToldOne(MatchRoom room)
    {
        if (room.Viewers.Count != room.ViewersTold) room.ViewersTold = null;
        ViewersChanged(room);
    }

    // Called with the lock held. Tells the new number of viewers now, or later if one was told a moment ago.
    private void ViewersChanged(MatchRoom room)
    {
        if (_stopping || room.Ended || room.Viewers.Count == room.ViewersTold)
        {
            return;
        }

        TimeSpan wait = room.ViewersToldAt is long told
            ? TimeBetweenViewerCounts - _time.GetElapsedTime(told)
            : TimeSpan.Zero;
        if (wait > TimeSpan.Zero)
        {
            room.ViewersTimer ??= _time.CreateTimer(
                _ => OnViewersTimer(room), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            room.ViewersTimer.Change(TimerDelay(wait), Timeout.InfiniteTimeSpan);
            return;
        }

        // Before sending: a viewer whose send fails leaves, which calls this again.
        room.ViewersTold = room.Viewers.Count;
        room.ViewersToldAt = _time.GetTimestamp();
        ViewersPayload payload = ViewersOf(room);
        SendTo(room.White, MessageTypes.Viewers, null, payload);
        SendTo(room.Black, MessageTypes.Viewers, null, payload);
        TellViewers(room, MessageTypes.Viewers, payload);
    }

    private void OnViewersTimer(MatchRoom room)
    {
        try
        {
            using (_lock.Enter())
            {
                ViewersChanged(room);
            }
        }
        // An exception on a timer thread would stop the whole server.
        catch (Exception exception)
        {
            _logger.LogError(exception, "Match {MatchId}: the viewers timer failed.", room.Match.Id);
        }
    }

    // Called with the lock held. Sends the same news to both players of a match that goes on.
    private static void Tell(MatchRoom room, Seat sender, string? requestId, string type, object payload)
    {
        SendTo(sender, type, requestId, payload);
        SendTo(room.OpponentOf(sender), type, null, payload);
    }

    // Called with the lock held. Ends the game if it has been decided by the both-offline timer, a
    // disconnect timer or a clock that ran out, whichever came first, and returns true if so.
    private bool EndIfDue(MatchRoom room) => EndIfDue(room, _time.GetTimestamp());

    private bool EndIfDue(MatchRoom room, long now)
    {

        // While both are offline, nothing else runs.
        if (room.BothOfflineSince is long bothSince)
        {
            long drawAt = bothSince + Timestamps(BothOfflineLimit);
            if (drawAt > now || room.Match.EndBothDisconnected(drawAt) != ActionVerdict.GameEnded)
            {
                return false;
            }

            Finish(room);
            return true;
        }

        Seat? leaver = null;
        long leaverDeadline = long.MaxValue;
        foreach (Seat seat in room.Seats)
        {
            if (seat.OfflineSince is long since && seat.OfflineLeft is TimeSpan left)
            {
                long deadline = since + Timestamps(left);
                if (deadline <= now && deadline < leaverDeadline)
                {
                    leaver = seat;
                    leaverDeadline = deadline;
                }
            }
        }

        // Judged at the deadline, so a clock that ran out before it still wins on time.
        if (leaver != null
            && room.Match.Abandon(leaver.Color, leaverDeadline) is ActionVerdict.GameEnded or ActionVerdict.TimeUp)
        {
            Finish(room);
            return true;
        }

        if (!room.Match.CheckFlag(now))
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
        Conclude(room, over);
        SendResult(room.White, over);
        SendResult(room.Black, over);
        TellViewersResult(room, over);
    }

    // Called with the lock held, once per match, before anybody is told the result. Every match that ends
    // with a result goes through here. The match is removed first, so nothing can end it a second time.
    private void Conclude(MatchRoom room, GameOverPayload over)
    {
        End(room);

        // Waits for the database. Null if nothing was saved: the result then goes out without ratings.
        if (_recorder.Record(room.Match.ToFinished(room.White.UserId, room.Black.UserId, over)) is { } change)
        {
            over.Elo = new EloChangesPayload
            {
                White = new EloChangePayload { Before = change.WhiteEloBefore, After = change.WhiteEloAfter },
                Black = new EloChangePayload { Before = change.BlackEloBefore, After = change.BlackEloAfter }
            };

            // The next match of these connections starts from the new ratings.
            room.White.Connection?.UpdateElo(change.WhiteEloAfter);
            room.Black.Connection?.UpdateElo(change.BlackEloAfter);
        }

        LogResult(over);
    }

    // The result as this player gets it.
    private static GameOverPayload ResultFor(Seat seat, GameOverPayload over, bool missed) => new()
    {
        MatchId = over.MatchId,
        Color = seat.Color == PlayerColor.White ? MatchColors.White : MatchColors.Black,
        Result = over.Result,
        Reason = over.Reason,
        Clocks = over.Clocks,
        Elo = over.Elo,
        Missed = missed
    };

    // A login that read the account's Elo just before its match was rated has the old one.
    private static void CatchUpElo(ClientConnection connection, GameOverPayload result)
    {
        if (result.Elo is { } elo)
        {
            connection.UpdateElo(result.Color == MatchColors.White ? elo.White.After : elo.Black.After);
        }
    }

    // Called with the lock held. Sends "game_over" to the seat, or keeps it, marked as missed, for the
    // player's next login if they are offline or the send was dropped. It replaces an older missed result.
    private void SendResult(Seat seat, GameOverPayload over)
    {
        GameOverPayload missed = ResultFor(seat, over, missed: true);

        if (seat.Connection is { } connection
            && SendTo(seat, MessageTypes.GameOver, null, ResultFor(seat, over, missed: false)))
        {
            long now = _time.GetTimestamp();

            // Old entries are dropped here, so they never hold on to connections for long.
            foreach (var (userId, recent) in _recentResults.ToList())
            {
                if (_time.GetElapsedTime(recent.SentAt, now) >= RecentResultLimit)
                {
                    _recentResults.Remove(userId);
                }
            }

            _recentResults[seat.UserId] = (missed, connection, now);
            return;
        }

        _recentResults.Remove(seat.UserId);
        _missedResults[seat.UserId] = missed;
        _logger.LogInformation(
            "Match {MatchId}: user {UserId} will be told the result after their next login.",
            over.MatchId, seat.UserId);
    }

    private void LogResult(GameOverPayload over)
    {
        _logger.LogInformation(
            "Match {MatchId} result: {Result} ({Reason}).", over.MatchId, over.Result, over.Reason);
        try
        {
            ResultDecided?.Invoke(over);
        }
        catch (Exception exception)
        {
            // A failing handler must not stop the players from being told.
            _logger.LogError(exception, "Match {MatchId}: a handler of ResultDecided failed.", over.MatchId);
        }
    }

    // Called with the lock held. Sets the timer to the next flag fall or disconnect deadline.
    private void Schedule(MatchRoom room)
    {
        TimeSpan? next = room.Match.TimeUntilFlag();
        long now = _time.GetTimestamp();
        if (room.BothOfflineSince is long bothSince)
        {
            // The clocks and the disconnect timers are paused.
            next = BothOfflineLimit - _time.GetElapsedTime(bothSince, now);
        }

        foreach (Seat seat in room.Seats)
        {
            if (seat.OfflineSince != null)
            {
                TimeSpan left = OfflineLeft(seat, now);
                if (next == null || left < next)
                {
                    next = left;
                }
            }
        }

        if (next is TimeSpan due)
        {
            room.Timer?.Change(TimerDelay(due), Timeout.InfiniteTimeSpan);
        }
    }

    // Whole milliseconds, rounded up: a timer drops fractions and would fire too early.
    private static TimeSpan TimerDelay(TimeSpan due) =>
        TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(due.TotalMilliseconds)));

    private void OnTimer(MatchRoom room)
    {
        try
        {
            using (_lock.Enter())
            {
                // The timer can fire just after the match ended, or after something restarted it.
                if (_stopping || room.Ended)
                {
                    return;
                }

                if (!EndIfDue(room))
                {
                    Schedule(room);
                }
            }
        }
        // An exception on a timer thread would stop the whole server.
        catch (Exception exception)
        {
            _logger.LogError(exception, "Match {MatchId}: the timer failed.", room.Match.Id);
        }
    }

    // Called with the lock held.
    private void Reject(MatchRoom room, Seat sender, string? requestId, MoveVerdict verdict)
    {
        _logger.Log(
            sender.Connection?.CountRejection(LogLevel.Information) ?? LogLevel.Information,
            "Match {MatchId}: a move was rejected ({Verdict}).", room.Match.Id, verdict);

        string reason = verdict == MoveVerdict.NotYourTurn
            ? MoveRejectReasons.NotYourTurn
            : MoveRejectReasons.IllegalMove;
        SendTo(sender, MessageTypes.MoveRejected, requestId,
            new MoveRejectedPayload { MatchId = room.Match.Id, Reason = reason });
        SendTo(sender, MessageTypes.MatchState, null, StateFor(room));
    }

    // Called with the lock held.
    private void PairWaitingPlayers()
    {
        // One reading of the time: a pause that ended between pairing and setting the timer would
        // otherwise leave its player waiting with neither.
        long now = _time.GetTimestamp();
        while (_queue.TryTakePair(
            player => PauseLeft(player.User!.UserId, now) == TimeSpan.Zero, out ClientConnection? first, out ClientConnection? second))
        {
            string id = Guid.NewGuid().ToString("N");
            MatchRoom? room = null;
            try
            {
                room = StartMatch(id, first!, second!);
                Introduce(room, room.White, resumed: false);
                Introduce(room, room.Black, resumed: false);
            }
            catch (Exception exception)
            {
                // Both have left the queue, so neither may stay connected and believe they are searching.
                // The clients connect again on their own. No match may be left behind either.
                _logger.LogError(exception, "Match {MatchId}: its two players could not be paired.", id);
                if (room is { Ended: false }) End(room);
                _openMatches.Forget(id);

                foreach (ClientConnection player in new[] { first!, second! })
                {
                    player.Close(DisconnectReason.ServerError,
                        WebSocketCloseStatus.InternalServerError, "The server could not start the match.");
                }
            }
        }

        SchedulePairing(now);
    }

    // Called with the lock held. What the account must still wait before its next match can start.
    private TimeSpan PauseLeft(int userId, long now)
    {
        if (!_lastStarts.TryGetValue(userId, out long started))
        {
            return TimeSpan.Zero;
        }

        TimeSpan left = _timeBetweenMatches - _time.GetElapsedTime(started, now);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    // Called with the lock held. One player alone needs no timer: the next one to join starts the pairing.
    private void SchedulePairing(long now)
    {
        IReadOnlyList<int> waiting = _queue.WaitingUsers();
        if (_stopping || waiting.Count < 2)
        {
            return;
        }

        List<TimeSpan> pauses = waiting.Select(user => PauseLeft(user, now)).Where(left => left > TimeSpan.Zero).ToList();
        if (pauses.Count > 0)
        {
            _pairingTimer.Change(TimerDelay(pauses.Min()), Timeout.InfiniteTimeSpan);
        }
    }

    private void OnPairingTimer()
    {
        try
        {
            using (_lock.Enter())
            {
                if (!_stopping)
                {
                    PairWaitingPlayers();
                }
            }
        }
        // An exception on a timer thread would stop the whole server.
        catch (Exception exception)
        {
            _logger.LogError(exception, "The pairing timer failed.");
        }
    }

    // Called with the lock held, when a match has started.
    private void RememberStart(MatchRoom room)
    {
        if (_timeBetweenMatches == TimeSpan.Zero)
        {
            return;
        }

        // Old entries are dropped here, so only the accounts of the last few seconds stay in memory.
        long now = _time.GetTimestamp();
        foreach (int userId in _lastStarts.Keys.ToList())
        {
            if (PauseLeft(userId, now) == TimeSpan.Zero) _lastStarts.Remove(userId);
        }

        _lastStarts[room.White.UserId] = now;
        _lastStarts[room.Black.UserId] = now;
    }

    // Called with the lock held. Creates the match and starts its clock. Nobody has been told yet.
    private MatchRoom StartMatch(string id, ClientConnection first, ClientConnection second)
    {
        bool firstIsWhite = _random.FirstPlayerIsWhite();
        ClientConnection white = firstIsWhite ? first : second;
        ClientConnection black = firstIsWhite ? second : first;

        // Before the clock starts, because it waits for the database.
        _openMatches.Open(id, white.User!.UserId, black.User!.UserId, _time.GetUtcNow());
        var room = new MatchRoom(
            new Match(id, _settings.StartFen, _time, _settings.InitialSeconds),
            new Seat(PlayerColor.White, white.User!, white),
            new Seat(PlayerColor.Black, black.User!, black));
        room.Timer = _time.CreateTimer(
            _ => OnTimer(room), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Schedule(room);

        // Last, so that a failure above leaves nothing behind in memory. The caller forgets the open match.
        _rooms[room.White.UserId] = room;
        _rooms[room.Black.UserId] = room;
        _roomsById[id] = room;
        RememberStart(room);
        white.MatchId = id;
        black.MatchId = id;
        _logger.LogInformation(
            "Match {MatchId} started: {White} (white) against {Black} (black). Matches: {Count}",
            room.Match.Id, room.White.Username, room.Black.Username, _rooms.Count / 2);
        return room;
    }

    // Called with the lock held.
    private void End(MatchRoom room)
    {
        room.Ended = true;
        room.Timer?.Dispose();
        room.ViewersTimer?.Dispose();
        _rooms.Remove(room.White.UserId);
        _rooms.Remove(room.Black.UserId);
        _roomsById.Remove(room.Match.Id);
        foreach (Seat seat in room.Seats)
        {
            // A connection that is ending keeps it, so its last log lines still name the match.
            if (!_stopping && seat.Connection is { IsClosing: false } connection) connection.MatchId = null;
        }

        _logger.LogInformation("Match {MatchId} ended. Matches: {Count}", room.Match.Id, _rooms.Count / 2);
    }

    // Called with the lock held. The match's state, with the disconnect timers of the players who are
    // offline, apart from the receiver's own.
    private MatchStatePayload StateFor(MatchRoom room, Seat? receiver = null)
    {
        MatchStatePayload state = room.Match.State();
        state.DisconnectMsLeft = DisconnectTimers(room, receiver);
        return state;
    }

    // Called with the lock held. Null if nobody, apart from the receiver, is offline.
    private DisconnectTimersPayload? DisconnectTimers(MatchRoom room, Seat? receiver = null)
    {
        long? white = room.White != receiver && room.White.IsOffline ? OfflineMsLeft(room.White) : null;
        long? black = room.Black != receiver && room.Black.IsOffline ? OfflineMsLeft(room.Black) : null;
        return white == null && black == null ? null : new DisconnectTimersPayload { White = white, Black = black };
    }

    // What an offline player has left to return, never below zero. A paused timer does not go down.
    private TimeSpan OfflineLeft(Seat seat, long now)
    {
        TimeSpan left = seat.OfflineLeft ?? TimeSpan.Zero;
        if (seat.OfflineSince is long since)
        {
            left -= _time.GetElapsedTime(since, now);
        }

        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    private long OfflineMsLeft(Seat seat) => Milliseconds(OfflineLeft(seat, _time.GetTimestamp()));

    // Rounded up, so that 0 means no time at all, like the clocks.
    private static long Milliseconds(TimeSpan time) => (long)Math.Ceiling(time.TotalMilliseconds);

    // A duration in the time provider's timestamp units.
    private long Timestamps(TimeSpan duration) => duration.Ticks * _time.TimestampFrequency / TimeSpan.TicksPerSecond;

    // Only to a seat whose connection knows the match. Returns false if nothing was queued.
    private static bool SendTo(Seat seat, string type, string? requestId, object payload) =>
        seat.Ready && seat.Connection is { } connection && Send(connection, type, requestId, payload);

    private static bool Send(ClientConnection receiver, string type, string? requestId, object payload) =>
        receiver.Send(ProtocolCodec.Encode(type, requestId, payload));

    private static void SendQueueStatus(ClientConnection connection, string? requestId, bool searching) =>
        connection.Send(ProtocolCodec.Encode(
            MessageTypes.QueueStatus, requestId, new QueueStatusPayload { Searching = searching }));

    private static void SendMatchFound(MatchRoom room, Seat seat, ClientConnection receiver, bool resumed)
    {
        Seat opponent = room.OpponentOf(seat);
        var payload = new MatchFoundPayload
        {
            MatchId = room.Match.Id,
            Color = seat.Color == PlayerColor.White ? MatchColors.White : MatchColors.Black,
            OpponentName = opponent.Username,
            OpponentElo = opponent.Elo,
            TimeControl = new TimeControlPayload
            {
                InitialSeconds = room.Match.InitialSeconds,
                IncrementSeconds = Match.IncrementSeconds,
                FirstMoveGraceSeconds = Match.FirstMoveGraceSeconds
            },
            Resumed = resumed
        };

        // No request id: the server sends it on its own.
        Send(receiver, MessageTypes.MatchFound, null, payload);
    }
}
