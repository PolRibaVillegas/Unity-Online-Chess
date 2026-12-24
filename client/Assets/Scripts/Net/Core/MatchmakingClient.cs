// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Collections.Generic;
using Chess.Protocol;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    public enum MatchmakingState
    {
        Idle,

        /// <summary>The server confirmed that the player is in the queue.</summary>
        Searching,

        /// <summary>
        /// Paired, until the game is over or the match is gone. It stays on while the connection is being
        /// restored: see <see cref="MatchmakingClient.IsReconnecting"/>.
        /// </summary>
        InMatch
    }

    /// <summary>Why a match ended without a result, as seen by this client.</summary>
    public enum MatchEndCause
    {
        /// <summary>
        /// The connection ended for good during the match (a deliberate disconnect, a replaced login, a logout,
        /// a refused login, or the retries ran out), so this client stops following it. On the server the match
        /// goes on: a newer login of the account takes it over, otherwise the disconnect timer runs.
        /// </summary>
        ConnectionLost,

        /// <summary>After reconnecting, the server no longer had the match and sent no result for it.</summary>
        NoLongerAvailable,

        /// <summary>The server stopped during the match, which is gone without a result.</summary>
        ServerRestarted
    }

    /// <summary>What "match_found" told this player about the match.</summary>
    public sealed class MatchInfo
    {
        public MatchInfo(
            string matchId, bool isWhite, string opponentName, int opponentElo, int initialSeconds, int incrementSeconds)
        {
            MatchId = matchId;
            IsWhite = isWhite;
            OpponentName = opponentName;
            OpponentElo = opponentElo;
            InitialSeconds = initialSeconds;
            IncrementSeconds = incrementSeconds;
        }

        public string MatchId { get; }

        public bool IsWhite { get; }

        public string OpponentName { get; }

        public int OpponentElo { get; }

        public int InitialSeconds { get; }

        public int IncrementSeconds { get; }
    }

    /// <summary>
    /// The player's side of matchmaking: searching, cancelling and being paired.
    /// The game itself is followed by <see cref="OnlineGame"/>; here "game_over" only ends the match.
    /// It sends the requests and follows the server's answers. It does not talk to the network itself:
    /// the owner gives it the message router, a way to send, and the connection state changes.
    /// Use it from one thread (in Unity, the main thread).
    /// <para>
    /// Only one request is in flight at a time, and the state changes when the server answers, so a
    /// screen can enable its buttons from <see cref="CanSearch"/> and <see cref="CanCancel"/>.
    /// </para>
    /// <para>
    /// Losing the connection ends a search, because the server removes the player from the queue; after
    /// reconnecting, the player searches again. A match survives it: the server keeps it for 60 seconds, so
    /// the client stays in it, asks for it again after reconnecting, and ends it only if the server no longer
    /// has it. While in a match the owner should set <see cref="ServerConnection.KeepReconnecting"/>
    /// (see <see cref="WantsToKeepReconnecting"/>).
    /// </para>
    /// </summary>
    public sealed class MatchmakingClient : IDisposable
    {
        private enum Request
        {
            None,
            Join,
            Cancel
        }

        private readonly Func<string, object, string> _send;
        private readonly Action<string> _reportProblem;
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();

        private bool _connected;
        private string _pendingId;
        private Request _pending = Request.None;

        // The "request_state" sent after reconnecting during a match. Its "no_match" means the match is gone.
        private string _resumeId;

        // True after reconnecting during a match, until the server gives the match back or ends it.
        private bool _awaitingMatch;

        // The last match that ended with a result, whose "game_over" may arrive again.
        private string _finishedMatchId;

        /// <param name="router">Where the server's messages arrive.</param>
        /// <param name="send">Sends a message of this type and payload (or null). Returns its request id,
        /// or null when nothing was sent. <c>NetworkClient.Send</c> fits.</param>
        /// <param name="reportProblem">Told about replies that make no sense. Must not be null.</param>
        public MatchmakingClient(MessageRouter router, Func<string, object, string> send, Action<string> reportProblem)
        {
            if (router == null) throw new ArgumentNullException(nameof(router));

            _send = send ?? throw new ArgumentNullException(nameof(send));
            _reportProblem = reportProblem ?? throw new ArgumentNullException(nameof(reportProblem));

            // The router outlives this object, so Dispose removes these.
            _subscriptions.Add(router.On<QueueStatusPayload>(MessageTypes.QueueStatus, OnQueueStatus));
            _subscriptions.Add(router.On<MatchFoundPayload>(MessageTypes.MatchFound, OnMatchFound));
            _subscriptions.Add(router.On<MatchAbandonedPayload>(MessageTypes.MatchAbandoned, OnMatchAbandoned));
            _subscriptions.Add(router.On<GameOverPayload>(MessageTypes.GameOver, OnGameOver));
            _subscriptions.Add(router.On<ErrorPayload>(MessageTypes.Error, OnError));
        }

        public MatchmakingState State { get; private set; }

        /// <summary>The current match, or null unless <see cref="State"/> is <see cref="MatchmakingState.InMatch"/>.</summary>
        public MatchInfo CurrentMatch { get; private set; }

        /// <summary>True while the connection is open and logged in.</summary>
        public bool IsConnected => _connected;

        /// <summary>
        /// True in a match while the connection is down, or back but the server has not yet sent the match
        /// again. Moves cannot be sent meanwhile.
        /// </summary>
        public bool IsReconnecting => State == MatchmakingState.InMatch && (!_connected || _awaitingMatch);

        /// <summary>
        /// True in a match: a lost connection should then be retried quickly and without a limit, because
        /// the player loses the game if they do not return within 60 seconds.
        /// </summary>
        public bool WantsToKeepReconnecting => State == MatchmakingState.InMatch;

        /// <summary>True while a request waits for the server's answer.</summary>
        public bool IsBusy => _pending != Request.None;

        public bool CanSearch => _connected && State == MatchmakingState.Idle && _pending == Request.None;

        public bool CanCancel => _connected && State == MatchmakingState.Searching && _pending == Request.None;

        /// <summary>Raised after anything a screen shows changed: the state, a request or the connection.</summary>
        public event Action Changed;

        /// <summary>
        /// Raised when the player is paired, and when the server gives back a match this client was not
        /// following (for example after the game was restarted). <see cref="CurrentMatch"/> is already set.
        /// </summary>
        public event Action<MatchInfo> MatchFound;

        /// <summary>
        /// Raised when a match ends without a result. <see cref="State"/> is already
        /// <see cref="MatchmakingState.Idle"/>. A "game_over" does not raise it.
        /// With <see cref="MatchEndCause.ServerRestarted"/> it can also be a match this client was not
        /// following, for example because the game was restarted too.
        /// </summary>
        public event Action<MatchEndCause> MatchEnded;

        /// <summary>
        /// Raised for the result of a game this client was not following, which the server sends after
        /// logging in: the game ended while the player was away. <see cref="MatchmakingTexts.MissedResult"/>
        /// describes it.
        /// </summary>
        public event Action<GameOverPayload> MissedResult;

        /// <summary>Raised with the player's new Elo when a rated game of theirs ends, or ended while they were away.</summary>
        public event Action<int> EloChanged;

        /// <summary>Asks to join the queue. Returns false, sending nothing, if <see cref="CanSearch"/> is false.</summary>
        public bool Search() => CanSearch && StartRequest(MessageTypes.QueueJoin, Request.Join);

        /// <summary>Asks to leave the queue. Returns false, sending nothing, if <see cref="CanCancel"/> is false.</summary>
        public bool Cancel() => CanCancel && StartRequest(MessageTypes.QueueLeave, Request.Cancel);

        /// <summary>
        /// Tells the client how the connection changed. Only <see cref="ConnectionState.Connected"/> counts as
        /// connected. Losing the connection ends a search, because the server has dropped the player from the
        /// queue. A match is kept while the connection is being restored, and asked for again once it is back.
        /// <see cref="ConnectionState.Disconnected"/> means the connection has ended for good, which ends it
        /// with <see cref="MatchEndCause.ConnectionLost"/>.
        /// </summary>
        public void OnConnectionStateChanged(ConnectionState state)
        {
            bool connected = state == ConnectionState.Connected;
            bool endsForGood = state == ConnectionState.Disconnected;
            if (connected == _connected && !endsForGood) return;

            bool wasConnected = _connected;
            _connected = connected;

            if (connected)
            {
                if (State == MatchmakingState.InMatch) AskForTheMatch();
                Changed?.Invoke();
                return;
            }

            // A lost connection loses the replies to every request in flight.
            _pendingId = null;
            _pending = Request.None;
            _resumeId = null;
            _awaitingMatch = false;

            if (State == MatchmakingState.InMatch && endsForGood)
            {
                EndMatch(MatchEndCause.ConnectionLost);
                return;
            }

            if (State == MatchmakingState.Searching) State = MatchmakingState.Idle;
            if (wasConnected) Changed?.Invoke();
        }

        // The server sends the match after "auth_ok" by itself; this asks for it too, because the reply
        // tells whether the match is gone. Anything about the match arrives before that reply.
        private void AskForTheMatch()
        {
            _awaitingMatch = true;
            _resumeId = _send(MessageTypes.RequestState, new RequestStatePayload { MatchId = CurrentMatch.MatchId });
        }

        /// <summary>
        /// Stops following the current match while it cannot be reached, for example because the server
        /// stays down. It tells the server nothing: the match goes on there, and the player loses it if they
        /// do not return in time. If the server still has it after reconnecting, it sends it back with
        /// "match_found", which starts following it again. Raises no <see cref="MatchEnded"/>.
        /// Returns false, changing nothing, unless <see cref="IsReconnecting"/>.
        /// </summary>
        public bool LeaveMatch()
        {
            if (!IsReconnecting) return false;

            _awaitingMatch = false;
            _resumeId = null;
            State = MatchmakingState.Idle;
            CurrentMatch = null;
            Changed?.Invoke();
            return true;
        }

        /// <summary>Stops listening to the router.</summary>
        public void Dispose()
        {
            foreach (IDisposable subscription in _subscriptions) subscription.Dispose();
            _subscriptions.Clear();
        }

        private bool StartRequest(string type, Request kind)
        {
            string id = _send(type, null);
            if (id == null) return false;

            _pendingId = id;
            _pending = kind;
            Changed?.Invoke();
            return true;
        }

        // Returns what the request was, and forgets it.
        private Request FinishRequest()
        {
            Request kind = _pending;
            _pendingId = null;
            _pending = Request.None;
            return kind;
        }

        private bool IsAnswerToPendingRequest(MessageEnvelope envelope) =>
            _pendingId != null && envelope.Id == _pendingId;

        private void OnQueueStatus(QueueStatusPayload status, MessageEnvelope envelope)
        {
            if (!IsAnswerToPendingRequest(envelope))
            {
                _reportProblem("An unexpected \"queue_status\" arrived and was ignored.");
                return;
            }

            Request request = FinishRequest();

            // A match that was found in the meantime wins: the player is no longer in the queue anyway.
            if (State != MatchmakingState.InMatch)
            {
                State = request == Request.Join && status.Searching
                    ? MatchmakingState.Searching
                    : MatchmakingState.Idle;
            }

            Changed?.Invoke();
        }

        private void OnMatchFound(MatchFoundPayload found, MessageEnvelope envelope)
        {
            bool isWhite;
            if (found.Color == MatchColors.White) isWhite = true;
            else if (found.Color == MatchColors.Black) isWhite = false;
            else
            {
                // The server already counts the player as in this match, so resign it instead of staying out of step.
                _reportProblem($"\"match_found\" has an unknown color \"{found.Color}\"; resigning that match.");
                _send(MessageTypes.Resign, new MatchActionPayload { MatchId = found.MatchId });
                return;
            }

            if (State == MatchmakingState.InMatch)
            {
                if (found.MatchId == CurrentMatch.MatchId && found.Resumed)
                {
                    // The match this client kept while reconnecting. Its "match_state" follows.
                    _awaitingMatch = false;
                    _resumeId = null;
                    Changed?.Invoke();
                    return;
                }

                if (!found.Resumed)
                {
                    _reportProblem("\"match_found\" arrived during a match and was ignored.");
                    return;
                }

                // The server's match wins: the one this client was following is gone.
                _reportProblem("The server gave back another match than the one in progress; following it.");
            }

            _awaitingMatch = false;
            _resumeId = null;
            CurrentMatch = new MatchInfo(
                found.MatchId, isWhite, found.OpponentName, found.OpponentElo,
                found.TimeControl.InitialSeconds, found.TimeControl.IncrementSeconds);
            State = MatchmakingState.InMatch;
            Changed?.Invoke();
            MatchFound?.Invoke(CurrentMatch);
        }

        // The server restarted during the match. This arrives after logging in, before the reply that
        // would end the match as "no longer available".
        private void OnMatchAbandoned(MatchAbandonedPayload abandoned, MessageEnvelope envelope)
        {
            // Its result was shown here, but the server could not save it.
            if (abandoned.MatchId == _finishedMatchId) return;

            if (State == MatchmakingState.InMatch && CurrentMatch.MatchId != abandoned.MatchId)
            {
                _reportProblem("\"match_abandoned\" arrived for another match and was ignored.");
                return;
            }

            if (State == MatchmakingState.InMatch) EndMatch(MatchEndCause.ServerRestarted);
            else MatchEnded?.Invoke(MatchEndCause.ServerRestarted);
        }

        // The game has a result: the player is free to search again, and the screen keeps showing it.
        private void OnGameOver(GameOverPayload over, MessageEnvelope envelope)
        {
            // Also for a game this client does not follow: the rating is the account's.
            EloChangePayload elo = OnlineGame.EloOfReceiver(over);
            if (elo != null) EloChanged?.Invoke(elo.After);

            if (State == MatchmakingState.InMatch && CurrentMatch.MatchId == over.MatchId)
            {
                _finishedMatchId = over.MatchId;
                _awaitingMatch = false;
                _resumeId = null;
                State = MatchmakingState.Idle;
                CurrentMatch = null;
                Changed?.Invoke();
                return;
            }

            // A result sent again, for a game this client has already finished.
            if (over.MatchId == _finishedMatchId) return;

            if (over.Missed)
            {
                _finishedMatchId = over.MatchId;
                MissedResult?.Invoke(over);
            }
        }

        private void OnError(ErrorPayload error, MessageEnvelope envelope)
        {
            if (_resumeId != null && envelope.Id == _resumeId)
            {
                _resumeId = null;

                // Gone, and its result (if any) would have arrived before this reply.
                if (error.Code == ErrorCodes.NoMatch && State == MatchmakingState.InMatch)
                {
                    EndMatch(MatchEndCause.NoLongerAvailable);
                    return;
                }

                _reportProblem($"The server refused to send the match ({error.Code}): {error.Message}");
                return;
            }

            // Errors for other requests are not ours.
            if (!IsAnswerToPendingRequest(envelope)) return;

            Request request = FinishRequest();
            _reportProblem($"The server refused \"{request}\" ({error.Code}): {error.Message}");
            Changed?.Invoke();
        }

        private void EndMatch(MatchEndCause cause)
        {
            _awaitingMatch = false;
            _resumeId = null;
            State = MatchmakingState.Idle;
            CurrentMatch = null;
            Changed?.Invoke();
            MatchEnded?.Invoke(cause);
        }
    }
}
