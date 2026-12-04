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

        /// <summary>Paired, until the game is over or the match is left or ended.</summary>
        InMatch
    }

    /// <summary>Why a match ended, as seen by this client.</summary>
    public enum MatchEndCause
    {
        YouLeft,
        OpponentLeft,
        OpponentDisconnected,

        /// <summary>This client lost its connection, so the server ended the match.</summary>
        ConnectionLost,

        /// <summary>The server gave a reason this client does not know.</summary>
        Unknown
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
    /// The player's side of matchmaking: searching, cancelling, being paired and leaving the match.
    /// The game itself is followed by <see cref="OnlineGame"/>; here "game_over" only ends the match.
    /// It sends the requests and follows the server's answers. It does not talk to the network itself:
    /// the owner gives it the message router, a way to send, and the connection state changes.
    /// Use it from one thread (in Unity, the main thread).
    /// <para>
    /// Only one request is in flight at a time, and the state changes when the server answers, so a
    /// screen can enable its buttons from <see cref="CanSearch"/>, <see cref="CanCancel"/> and
    /// <see cref="CanLeaveMatch"/>. Losing the connection ends the search or the match, because the
    /// server removes the player from both; after reconnecting, the player searches again.
    /// </para>
    /// </summary>
    public sealed class MatchmakingClient : IDisposable
    {
        private enum Request
        {
            None,
            Join,
            Cancel,
            LeaveMatch
        }

        private readonly Func<string, object, string> _send;
        private readonly Action<string> _reportProblem;
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();

        private bool _connected;
        private string _pendingId;
        private Request _pending = Request.None;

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
            _subscriptions.Add(router.On<MatchEndedPayload>(MessageTypes.MatchEnded, OnMatchEnded));
            _subscriptions.Add(router.On<GameOverPayload>(MessageTypes.GameOver, OnGameOver));
            _subscriptions.Add(router.On<ErrorPayload>(MessageTypes.Error, OnError));
        }

        public MatchmakingState State { get; private set; }

        /// <summary>The current match, or null unless <see cref="State"/> is <see cref="MatchmakingState.InMatch"/>.</summary>
        public MatchInfo CurrentMatch { get; private set; }

        /// <summary>True while the connection is open and logged in.</summary>
        public bool IsConnected => _connected;

        /// <summary>True while a request waits for the server's answer.</summary>
        public bool IsBusy => _pending != Request.None;

        public bool CanSearch => _connected && State == MatchmakingState.Idle && _pending == Request.None;

        public bool CanCancel => _connected && State == MatchmakingState.Searching && _pending == Request.None;

        public bool CanLeaveMatch => _connected && State == MatchmakingState.InMatch && _pending == Request.None;

        /// <summary>Raised after anything a screen shows changed: the state, a request or the connection.</summary>
        public event Action Changed;

        /// <summary>Raised when the player is paired. <see cref="CurrentMatch"/> is already set.</summary>
        public event Action<MatchInfo> MatchFound;

        /// <summary>
        /// Raised when a match ends without a result. <see cref="State"/> is already
        /// <see cref="MatchmakingState.Idle"/>. A "game_over" does not raise it.
        /// </summary>
        public event Action<MatchEndCause> MatchEnded;

        /// <summary>Asks to join the queue. Returns false, sending nothing, if <see cref="CanSearch"/> is false.</summary>
        public bool Search() => CanSearch && StartRequest(MessageTypes.QueueJoin, Request.Join);

        /// <summary>Asks to leave the queue. Returns false, sending nothing, if <see cref="CanCancel"/> is false.</summary>
        public bool Cancel() => CanCancel && StartRequest(MessageTypes.QueueLeave, Request.Cancel);

        /// <summary>
        /// Asks to leave the match. The match ends when the server says so, not before.
        /// Returns false, sending nothing, if <see cref="CanLeaveMatch"/> is false.
        /// </summary>
        public bool LeaveMatch() => CanLeaveMatch && StartRequest(MessageTypes.MatchLeave, Request.LeaveMatch);

        /// <summary>
        /// Tells the client how the connection changed. Only <see cref="ConnectionState.Connected"/> counts as
        /// connected. Losing the connection resets the client, because the server has dropped the player
        /// from the queue and from the match.
        /// </summary>
        public void OnConnectionStateChanged(ConnectionState state)
        {
            bool connected = state == ConnectionState.Connected;
            if (connected == _connected) return;

            _connected = connected;
            if (connected)
            {
                Changed?.Invoke();
                return;
            }

            _pendingId = null;
            _pending = Request.None;

            bool wasInMatch = State == MatchmakingState.InMatch;
            State = MatchmakingState.Idle;
            CurrentMatch = null;
            Changed?.Invoke();

            if (wasInMatch) MatchEnded?.Invoke(MatchEndCause.ConnectionLost);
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
            // A status cannot answer "match_leave".
            if (State != MatchmakingState.InMatch && request != Request.LeaveMatch)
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
                // The server already counts the player as in this match, so leave it instead of staying out of step.
                _reportProblem($"\"match_found\" has an unknown color \"{found.Color}\"; leaving that match.");
                _send(MessageTypes.MatchLeave, null);
                return;
            }

            if (State == MatchmakingState.InMatch)
            {
                _reportProblem("\"match_found\" arrived during a match and was ignored.");
                return;
            }

            CurrentMatch = new MatchInfo(
                found.MatchId, isWhite, found.OpponentName, found.OpponentElo,
                found.TimeControl.InitialSeconds, found.TimeControl.IncrementSeconds);
            State = MatchmakingState.InMatch;
            Changed?.Invoke();
            MatchFound?.Invoke(CurrentMatch);
        }

        private void OnMatchEnded(MatchEndedPayload ended, MessageEnvelope envelope)
        {
            // The reply to "match_leave" copies its id, so it also frees the request.
            bool answered = IsAnswerToPendingRequest(envelope);
            if (answered) FinishRequest();

            // The server may report a match this client never heard of (docs/protocol.md): ignore it.
            if (State != MatchmakingState.InMatch || CurrentMatch.MatchId != ended.MatchId)
            {
                if (answered) Changed?.Invoke();
                return;
            }

            EndMatch(CauseOf(ended.Reason));
        }

        // The game has a result: the player is free to search again, and the screen keeps showing it.
        private void OnGameOver(GameOverPayload over, MessageEnvelope envelope)
        {
            if (State != MatchmakingState.InMatch || CurrentMatch.MatchId != over.MatchId) return;

            State = MatchmakingState.Idle;
            CurrentMatch = null;
            Changed?.Invoke();
        }

        private void OnError(ErrorPayload error, MessageEnvelope envelope)
        {
            // Errors for other requests are not ours.
            if (!IsAnswerToPendingRequest(envelope)) return;

            Request request = FinishRequest();

            if (request == Request.LeaveMatch && error.Code == ErrorCodes.NoMatch)
            {
                // The server says the match is already over.
                if (State == MatchmakingState.InMatch)
                {
                    EndMatch(MatchEndCause.YouLeft);
                    return;
                }
            }
            else
            {
                _reportProblem($"The server refused \"{request}\" ({error.Code}): {error.Message}");
            }

            Changed?.Invoke();
        }

        private void EndMatch(MatchEndCause cause)
        {
            State = MatchmakingState.Idle;
            CurrentMatch = null;
            Changed?.Invoke();
            MatchEnded?.Invoke(cause);
        }

        private static MatchEndCause CauseOf(string reason)
        {
            switch (reason)
            {
                case MatchEndReasons.YouLeft: return MatchEndCause.YouLeft;
                case MatchEndReasons.OpponentLeft: return MatchEndCause.OpponentLeft;
                case MatchEndReasons.OpponentDisconnected: return MatchEndCause.OpponentDisconnected;
                default: return MatchEndCause.Unknown;
            }
        }
    }
}
