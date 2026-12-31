// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;
using Chess.Core;
using Chess.Protocol;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    public enum WatchPhase
    {
        /// <summary>Nothing is being watched.</summary>
        None,

        /// <summary>The server has been asked for a match and has not answered.</summary>
        Asking,

        Watching,

        /// <summary>
        /// The match is over, or it cannot be followed any more. Its moves stay until
        /// <see cref="WatchedGame.Stop"/>.
        /// </summary>
        Over
    }

    /// <summary>
    /// A match of two other players, watched live. It only follows the server's messages: nothing here
    /// can change the match. The viewer can go through the moves in <see cref="Line"/> meanwhile.
    /// It does not talk to the network itself, and it is used from one thread (in Unity, the main one).
    /// </summary>
    public sealed class WatchedGame : IDisposable
    {
        private readonly Func<string, object, string> _send;
        private readonly Action<string> _reportProblem;
        private readonly Func<double> _seconds;
        private readonly MatchClocks _clocks;
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();

        private string _matchId;

        // Of the latest "watch", while it waits for its reply. Everything else about the match is ignored
        // meanwhile, because the reply has it all.
        private string _id;

        // The moves as the server sent them, and the position after them.
        private readonly List<PlayedMovePayload> _moves = new List<PlayedMovePayload>();
        private string _startFen;
        private int _initialSeconds;
        private GameState _live;

        private DisconnectTimersPayload _away;
        private double _awayReceived;
        private ReplayClocks _replayClocks;

        /// <param name="router">Where the server's messages arrive.</param>
        /// <param name="send">As for <see cref="MatchmakingClient"/>.</param>
        /// <param name="reportProblem">Told about messages that make no sense. Must not be null.</param>
        /// <param name="seconds">A time in seconds that only moves forward.</param>
        public WatchedGame(
            MessageRouter router, Func<string, object, string> send, Action<string> reportProblem,
            Func<double> seconds)
        {
            if (router == null) throw new ArgumentNullException(nameof(router));

            _send = send ?? throw new ArgumentNullException(nameof(send));
            _reportProblem = reportProblem ?? throw new ArgumentNullException(nameof(reportProblem));
            _seconds = seconds ?? throw new ArgumentNullException(nameof(seconds));
            _clocks = new MatchClocks(seconds);

            _subscriptions.Add(router.On(MessageTypes.WatchState, OnState));
            _subscriptions.Add(router.On<MoveAppliedPayload>(MessageTypes.WatchMove, OnMove));
            _subscriptions.Add(router.On<WatchStatusPayload>(MessageTypes.WatchStatus, OnStatus));
            _subscriptions.Add(router.On<WatchOverPayload>(MessageTypes.WatchOver, OnOver));
            _subscriptions.Add(router.On<ViewersPayload>(MessageTypes.Viewers, OnViewers));
            _subscriptions.Add(router.On<ErrorPayload>(MessageTypes.Error, OnError));
        }

        /// <summary>Raised after anything a screen shows changed, except the clocks counting down.</summary>
        public event Action Changed;

        /// <summary>Raised when the match that was asked for is there to be shown.</summary>
        public event Action Started;

        /// <summary>
        /// Raised when the match that was asked for cannot be watched, with one of <see cref="ErrorCodes"/>, or
        /// null if there was no useful answer. The phase is None again.
        /// </summary>
        public event Action<string> Refused;

        public WatchPhase Phase { get; private set; }

        /// <summary>Null until the match has been received, like <see cref="Black"/> and <see cref="Line"/>.</summary>
        public WatchedPlayerPayload White { get; private set; }

        public WatchedPlayerPayload Black { get; private set; }

        /// <summary>
        /// The moves of the match, to go through them. A new move is added at the end. The position follows
        /// it only if it was at the end already. It stays the same object while the match is watched.
        /// </summary>
        public MoveLine Line { get; private set; }

        /// <summary>Whether <see cref="Line"/> shows the newest position of the match.</summary>
        public bool IsAtNewest => Line != null && !Line.IsInSideLine && Line.Ply == Line.MainLine.Count;

        /// <summary>How many are watching, this player included. 0 when it is not known.</summary>
        public int Viewers { get; private set; }

        /// <summary>
        /// True from losing the connection until the server has sent the match again. The match is asked for
        /// as soon as the connection is back.
        /// </summary>
        public bool IsReconnecting { get; private set; }

        /// <summary>
        /// One of <see cref="GameResults"/>. Null before the match is over, and if it ended or was lost without
        /// this client being told the result.
        /// </summary>
        public string Result { get; private set; }

        /// <summary>One of <see cref="GameOverReasons"/>, with <see cref="Result"/>.</summary>
        public string Reason { get; private set; }

        /// <summary>Both rating changes. Null if the match was not rated.</summary>
        public EloChangesPayload Elo { get; private set; }

        /// <summary>
        /// Whether the match had ended when the connection came back. The phase is Over then, and
        /// <see cref="Result"/> is null.
        /// </summary>
        public bool EndedWhileAway { get; private set; }

        /// <summary>The clock that is counting down. None is while both players are offline.</summary>
        public PlayerColor? RunningClock =>
            Phase != WatchPhase.Watching || (_away?.White != null && _away.Black != null)
                ? (PlayerColor?)null
                : _live.SideToMove;

        /// <summary>
        /// Main time left. During the match it is the time now, also while an earlier position is shown.
        /// Afterwards it is the time at the position that is shown.
        /// </summary>
        public double SecondsLeft(PlayerColor color)
        {
            if (Phase == WatchPhase.Over && _replayClocks != null) return _replayClocks.SecondsLeft(color, Line);
            return _clocks.IsSet ? _clocks.SecondsLeft(color, RunningClock) : 0;
        }

        /// <summary>First-move grace left, or 0.</summary>
        public double GraceSecondsLeft(PlayerColor color) =>
            Phase == WatchPhase.Watching && _clocks.IsSet ? _clocks.GraceSecondsLeft(color, RunningClock) : 0;

        /// <summary>
        /// While this player is offline, the time they have left to return, never below 0. It stands still
        /// while both are offline. Null while they are connected.
        /// </summary>
        public double? ReturnSecondsLeft(PlayerColor color)
        {
            long? ms = color == PlayerColor.White ? _away?.White : _away?.Black;
            if (Phase != WatchPhase.Watching || ms == null) return null;

            bool both = _away.White != null && _away.Black != null;
            return Math.Max(0, ms.Value / 1000.0 - (both ? 0 : _seconds() - _awayReceived));
        }

        /// <summary>
        /// Asks to watch a match. <see cref="Started"/> or <see cref="Refused"/> follows, the second one at
        /// once if nothing can be sent. Does nothing while another match is asked for or watched.
        /// </summary>
        public void Watch(string matchId)
        {
            if (matchId == null) throw new ArgumentNullException(nameof(matchId));
            if (Phase != WatchPhase.None) return;

            _matchId = matchId;
            _id = Ask();
            if (_id == null)
            {
                Refuse(null);
                return;
            }

            Phase = WatchPhase.Asking;
            Changed?.Invoke();
        }

        /// <summary>Stops watching, or forgets a match that is over. The server is told if it needs to be.</summary>
        public void Stop()
        {
            if (Phase == WatchPhase.None) return;

            // Without a connection nothing is sent, and the server has already stopped by itself.
            if (Phase != WatchPhase.Over) _send(MessageTypes.Unwatch, null);
            Reset();
            Changed?.Invoke();
        }

        /// <summary>Tells it how the connection changed. A match that is being watched is asked for again.</summary>
        public void OnConnectionStateChanged(ConnectionState state)
        {
            if (state != ConnectionState.Connected)
            {
                // The reply cannot arrive any more.
                _id = null;
                if (Phase == WatchPhase.Asking)
                {
                    Refuse(null);
                }
                else if (Phase == WatchPhase.Watching && !IsReconnecting)
                {
                    IsReconnecting = true;
                    Viewers = 0;
                    Changed?.Invoke();
                }

                return;
            }

            if (Phase != WatchPhase.Watching || !IsReconnecting) return;

            // If it cannot be sent, the connection is gone again, and this runs again when it is back.
            _id = Ask();
        }

        /// <summary>Stops listening to the router.</summary>
        public void Dispose()
        {
            foreach (IDisposable subscription in _subscriptions) subscription.Dispose();
            _subscriptions.Clear();
        }

        private string Ask() => _send(MessageTypes.Watch, new WatchPayload { MatchId = _matchId });

        private void Reset()
        {
            Phase = WatchPhase.None;
            _matchId = null;
            _id = null;
            _moves.Clear();
            _startFen = null;
            _live = null;
            _away = null;
            _replayClocks = null;
            _clocks.Clear();
            White = null;
            Black = null;
            Line = null;
            Viewers = 0;
            IsReconnecting = false;
            Result = null;
            Reason = null;
            Elo = null;
            EndedWhileAway = false;
        }

        private void Refuse(string code)
        {
            Reset();
            Changed?.Invoke();
            Refused?.Invoke(code);
        }

        private void OnState(MessageEnvelope envelope)
        {
            // The reply to an earlier request.
            if (_id == null || envelope.Id != _id) return;

            _id = null;
            if (!ProtocolCodec.TryReadPayload(envelope, out WatchStatePayload state) || !Take(state))
            {
                _reportProblem("\"watch_state\" does not add up. The match cannot be watched.");
                _send(MessageTypes.Unwatch, null);
                if (Phase == WatchPhase.Asking) Refuse(null);
                else End(false);
                return;
            }

            bool starts = Phase == WatchPhase.Asking;
            Phase = WatchPhase.Watching;
            IsReconnecting = false;
            Changed?.Invoke();
            if (starts) Started?.Invoke();
        }

        // Returns false, changing nothing, if it makes no sense or is not how the match goes on.
        private bool Take(WatchStatePayload watch)
        {
            MatchStatePayload state = watch.State;
            if (state.MatchId != _matchId || state.Clocks?.White == null || state.Clocks.Black == null) return false;

            GameState live = Replay(state.StartFen, state.Moves, out List<Move> moves);
            if (live == null || live.ToFen() != state.Fen) return false;

            if (Line == null)
            {
                Line = new MoveLine(live.Variant, state.StartFen, moves);
            }
            else
            {
                // The one on screen is kept, with what was played meanwhile added to it.
                int known = Line.MainLine.Count;
                if (state.StartFen != _startFen || moves.Count < known
                    || !Line.MainLine.Select(record => record.Move).SequenceEqual(moves.Take(known)))
                {
                    return false;
                }

                foreach (Move move in moves.Skip(known)) Line.TryExtend(move);
            }

            White = watch.White;
            Black = watch.Black;
            _initialSeconds = watch.InitialSeconds;
            _startFen = state.StartFen;
            _live = live;
            _moves.Clear();
            _moves.AddRange(state.Moves);
            _clocks.Set(state.Clocks);
            SetAway(state.DisconnectMsLeft);
            Viewers = Math.Max(0, watch.Viewers);
            return true;
        }

        // True for news of the match that is being watched, unless a "watch_state" with all of it is coming.
        private bool IsNews(string matchId) => Phase == WatchPhase.Watching && _id == null && matchId == _matchId;

        private void OnMove(MoveAppliedPayload applied, MessageEnvelope envelope)
        {
            if (!IsNews(applied.MatchId) || applied.Ply <= _moves.Count) return;

            PlayerColor mover = _live.SideToMove;
            if (applied.Ply != _moves.Count + 1
                || !OnlineGame.TryFindMove(_live, applied.From, applied.To, applied.Promotion, out Move move)
                || !_live.TryApply(move) || _live.ToFen() != applied.Fen)
            {
                _reportProblem("The watched match is out of step with the server; asking for its state.");
                _id = Ask();
                return;
            }

            _moves.Add(new PlayedMovePayload
            {
                From = applied.From,
                To = applied.To,
                Promotion = applied.Promotion,
                MsLeft = (mover == PlayerColor.White ? applied.Clocks.White : applied.Clocks.Black).MsLeft
            });
            Line.TryExtend(move);
            _clocks.Set(applied.Clocks);
            Changed?.Invoke();
        }

        private void OnStatus(WatchStatusPayload status, MessageEnvelope envelope)
        {
            if (!IsNews(status.MatchId)) return;

            _clocks.Set(status.Clocks);
            SetAway(status.DisconnectMsLeft);
            Changed?.Invoke();
        }

        private void OnViewers(ViewersPayload viewers, MessageEnvelope envelope)
        {
            if (!IsNews(viewers.MatchId)) return;

            Viewers = Math.Max(0, viewers.Count);
            Changed?.Invoke();
        }

        // Also while a "watch_state" was asked for: it will not come any more.
        private void OnOver(WatchOverPayload over, MessageEnvelope envelope)
        {
            if (Phase != WatchPhase.Watching || over.MatchId != _matchId) return;

            _clocks.Set(over.Clocks);
            Result = over.Result;
            Reason = over.Reason;
            Elo = over.Elo;
            End(false);
        }

        private void OnError(ErrorPayload error, MessageEnvelope envelope)
        {
            // Errors for other requests are not ours.
            if (_id == null || envelope.Id != _id) return;

            _id = null;
            if (Phase == WatchPhase.Asking)
            {
                Refuse(error.Code);
                return;
            }

            if (error.Code != ErrorCodes.NoMatch)
                _reportProblem($"The server refused to go on showing the match ({error.Code}): {error.Message}");
            End(error.Code == ErrorCodes.NoMatch);
        }

        private void End(bool whileAway)
        {
            _id = null;
            Phase = WatchPhase.Over;
            EndedWhileAway = whileAway;
            IsReconnecting = false;
            Viewers = 0;
            _away = null;
            // Without a result, these are the last times that are known.
            if (_moves.All(move => move.MsLeft != null))
            {
                _replayClocks = new ReplayClocks(
                    GameState.FromFen(_startFen).SideToMove, _initialSeconds, _moves.Select(move => move.MsLeft.Value),
                    _clocks.MsLeft(PlayerColor.White), _clocks.MsLeft(PlayerColor.Black));
            }

            Changed?.Invoke();
        }

        private void SetAway(DisconnectTimersPayload away)
        {
            _away = away;
            _awayReceived = _seconds();
        }

        // Null if the position or a move is not valid.
        private static GameState Replay(string startFen, List<PlayedMovePayload> moves, out List<Move> played)
        {
            played = new List<Move>();
            GameState game;
            try
            {
                game = GameState.FromFen(startFen);
            }
            catch (FormatException)
            {
                return null;
            }

            foreach (PlayedMovePayload next in moves)
            {
                if (next == null || !OnlineGame.TryFindMove(game, next.From, next.To, next.Promotion, out Move move)
                    || !game.TryApply(move))
                {
                    return null;
                }

                played.Add(move);
            }

            return game;
        }
    }
}
