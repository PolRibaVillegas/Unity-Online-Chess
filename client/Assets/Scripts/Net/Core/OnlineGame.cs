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
    public enum OnlineGamePhase
    {
        /// <summary>No game.</summary>
        None,

        /// <summary>Paired, and the first "match_state" has not arrived.</summary>
        Starting,

        Playing,

        /// <summary>"game_over" arrived. The final position stays until <see cref="OnlineGame.Clear"/>.</summary>
        Over
    }

    /// <summary>
    /// The game of an online match as this client sees it. The server decides everything; this class
    /// sends the player's requests, follows the server's messages and counts the clocks down between
    /// them. The player's own move shows at once and is taken back if the server refuses it.
    /// It does not talk to the network itself, and it is used from one thread (in Unity, the main one).
    /// </summary>
    public sealed class OnlineGame : IDisposable
    {
        /// <summary>Own moves needed after a draw offer before the next one. The server enforces it too.</summary>
        public const int MovesBetweenDrawOffers = 5;

        private readonly Func<string, object, string> _send;
        private readonly Action<string> _reportProblem;
        private readonly Func<double> _seconds;
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();

        // The moves the server has confirmed, from _startFen.
        private readonly List<PlayedMovePayload> _moves = new List<PlayedMovePayload>();
        private string _startFen;
        private PlayerColor _startSide;

        // The player's move that waits for the server's answer.
        private PlayedMovePayload _pendingMove;
        private string _moveId;

        private string _drawId;
        private string _resignId;
        private bool _syncing;
        private PlayerColor? _drawOfferBy;

        // How many moves the player had made at their last draw offer.
        private int? _movesAtOffer;

        private readonly MatchClocks _clocks;

        private bool _connected = true;

        // The opponent's disconnect timer, while they are offline.
        private long? _opponentAwayMs;
        private double _opponentAwayReceived;

        /// <param name="router">Where the server's messages arrive.</param>
        /// <param name="send">As for <see cref="MatchmakingClient"/>.</param>
        /// <param name="reportProblem">Told about messages that make no sense. Must not be null.</param>
        /// <param name="seconds">A time in seconds that only moves forward.</param>
        public OnlineGame(
            MessageRouter router, Func<string, object, string> send, Action<string> reportProblem,
            Func<double> seconds)
        {
            if (router == null) throw new ArgumentNullException(nameof(router));

            _send = send ?? throw new ArgumentNullException(nameof(send));
            _reportProblem = reportProblem ?? throw new ArgumentNullException(nameof(reportProblem));
            _seconds = seconds ?? throw new ArgumentNullException(nameof(seconds));
            _clocks = new MatchClocks(seconds);

            _subscriptions.Add(router.On<MatchStatePayload>(MessageTypes.MatchState, OnState));
            _subscriptions.Add(router.On<MoveAppliedPayload>(MessageTypes.MoveApplied, OnMoveApplied));
            _subscriptions.Add(router.On<MoveRejectedPayload>(MessageTypes.MoveRejected, OnMoveRejected));
            _subscriptions.Add(router.On<GameOverPayload>(MessageTypes.GameOver, OnGameOver));
            _subscriptions.Add(router.On<DrawOfferedPayload>(MessageTypes.DrawOffered, OnDrawOffered));
            _subscriptions.Add(router.On<DrawDeclinedPayload>(MessageTypes.DrawDeclined, OnDrawDeclined));
            _subscriptions.Add(router.On<OpponentDisconnectedPayload>(
                MessageTypes.OpponentDisconnected, OnOpponentDisconnected));
            _subscriptions.Add(router.On<OpponentReconnectedPayload>(
                MessageTypes.OpponentReconnected, OnOpponentReconnected));
            _subscriptions.Add(router.On<ViewersPayload>(MessageTypes.Viewers, OnViewers));
            _subscriptions.Add(router.On<ErrorPayload>(MessageTypes.Error, OnError));
        }

        /// <summary>Raised after anything a screen shows changed, except the clocks counting down.</summary>
        public event Action Changed;

        /// <summary>Raised when the server refused the player's move, which has been taken back.</summary>
        public event Action MoveRejected;

        public OnlineGamePhase Phase { get; private set; }

        /// <summary>Null while <see cref="Phase"/> is None.</summary>
        public MatchInfo Match { get; private set; }

        /// <summary>
        /// The position to show, with its history, including the player's unconfirmed move.
        /// Null before the first "match_state". Read it again after <see cref="Changed"/>: it is replaced by a
        /// new object when a move is taken back and when a "match_state" arrives.
        /// </summary>
        public GameState Position { get; private set; }

        /// <summary>The move number of the starting position, for the move list. 1 before "match_state".</summary>
        public int FirstMoveNumber { get; private set; } = 1;

        /// <summary>
        /// True after a "match_state" that made no sense, until a good one. The game cannot go on,
        /// but it can still be resigned.
        /// </summary>
        public bool IsStateInvalid { get; private set; }

        /// <summary>
        /// True while a game in progress waits for its connection: from losing it until the server has sent
        /// the match again after reconnecting. The board and the moves stay, the clocks keep counting down,
        /// and nothing can be sent.
        /// </summary>
        public bool IsReconnecting { get; private set; }

        /// <summary>
        /// While the opponent is offline, the time they have left to return before they lose (or the game
        /// is drawn); counted down here and never below 0. Null while they are connected.
        /// </summary>
        public double? OpponentReturnSecondsLeft =>
            _opponentAwayMs == null
                ? (double?)null
                : Math.Max(0, _opponentAwayMs.Value / 1000.0 - (_seconds() - _opponentAwayReceived));

        /// <summary>How many are watching the match. 0 while the connection is down and after the game.</summary>
        public int Viewers { get; private set; }

        /// <summary>True after the server refused the player's move, until the next one.</summary>
        public bool WasMoveRejected { get; private set; }

        /// <summary>
        /// True after the opponent turned down the player's draw offer, by saying so or by moving,
        /// until the next move.
        /// </summary>
        public bool WasDrawDeclined { get; private set; }

        /// <summary>Own moves still needed before the player can offer a draw again. 0 when none.</summary>
        public int MovesUntilDrawOffer =>
            _movesAtOffer == null
                ? 0
                : Math.Max(0, MovesBetweenDrawOffers - (MyConfirmedMoves() - _movesAtOffer.Value));

        public PlayerColor MyColor => Match != null && !Match.IsWhite ? PlayerColor.Black : PlayerColor.White;

        /// <summary>From "game_over": one of <see cref="GameResults"/>, or null.</summary>
        public string Result { get; private set; }

        /// <summary>From "game_over": one of <see cref="GameOverReasons"/>, or null.</summary>
        public string Reason { get; private set; }

        /// <summary>
        /// From "game_over": what the game did to this player's rating. Null before the game is over,
        /// and after a game the server could not rate.
        /// </summary>
        public EloChangePayload MyElo { get; private set; }

        public bool IsMovePending => _pendingMove != null;

        public bool CanMove =>
            Phase == OnlineGamePhase.Playing && !IsReconnecting && !_syncing && !IsStateInvalid && _pendingMove == null
            && _resignId == null && !Position.IsOver && Position.SideToMove == MyColor;

        public bool CanResign =>
            (Phase == OnlineGamePhase.Playing || (Phase == OnlineGamePhase.Starting && IsStateInvalid))
            && !IsReconnecting && _resignId == null;

        public bool CanOfferDraw =>
            Phase == OnlineGamePhase.Playing && !IsReconnecting && !IsStateInvalid && _drawId == null
            && _resignId == null
            && _drawOfferBy == null
            && (_movesAtOffer == null || MyConfirmedMoves() - _movesAtOffer >= MovesBetweenDrawOffers);

        /// <summary>True while the player's own offer waits for the opponent.</summary>
        public bool IsDrawOfferedByMe => _drawOfferBy == MyColor;

        /// <summary>
        /// True while the opponent's offer can be accepted or declined. A move of the player declines it,
        /// so it is false as soon as one is sent.
        /// </summary>
        public bool CanAnswerDraw =>
            Phase == OnlineGamePhase.Playing && !IsReconnecting && !IsStateInvalid && _drawId == null
            && _resignId == null
            && _pendingMove == null
            && _drawOfferBy == MyColor.Opponent();

        /// <summary>The clock that is counting down, or null. It changes when the server confirms a move.</summary>
        public PlayerColor? RunningClock
        {
            get
            {
                if (Phase != OnlineGamePhase.Playing) return null;
                return _moves.Count % 2 == 0 ? _startSide : _startSide.Opponent();
            }
        }

        /// <summary>
        /// Main time left. It stops at 0, where the client waits: only the server declares a timeout.
        /// </summary>
        public double SecondsLeft(PlayerColor color) =>
            _clocks.IsSet ? _clocks.SecondsLeft(color, RunningClock) : Match == null ? 0 : Match.InitialSeconds;

        /// <summary>First-move grace left; 0 when there is none or before the first "match_state".</summary>
        public double GraceSecondsLeft(PlayerColor color) =>
            _clocks.IsSet ? _clocks.GraceSecondsLeft(color, RunningClock) : 0;

        /// <summary>Starts following a new match. Call it before its "match_state" is dispatched.</summary>
        public void Begin(MatchInfo match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));

            Reset();
            Match = match;
            Phase = OnlineGamePhase.Starting;
            Changed?.Invoke();
        }

        /// <summary>
        /// Tells the game how the connection changed; only <see cref="ConnectionState.Connected"/> counts as
        /// connected. Losing it during a game makes it wait (<see cref="IsReconnecting"/>), and forgets the
        /// requests in flight, whose replies cannot arrive: the "match_state" sent after reconnecting says
        /// what the server did with them.
        /// </summary>
        public void OnConnectionStateChanged(ConnectionState state)
        {
            bool connected = state == ConnectionState.Connected;
            if (connected == _connected) return;

            _connected = connected;
            if (connected || (Phase != OnlineGamePhase.Starting && Phase != OnlineGamePhase.Playing)) return;

            if (_pendingMove != null) RestoreConfirmedPosition();
            ForgetRequests();
            _syncing = false;
            // The server tells the number again if there are any after the player returns.
            Viewers = 0;
            IsReconnecting = true;
            Changed?.Invoke();
        }

        /// <summary>Forgets the game: it was abandoned without a result, or the player has left the result.</summary>
        public void Clear()
        {
            if (Phase == OnlineGamePhase.None) return;

            Reset();
            Changed?.Invoke();
        }

        /// <summary>
        /// Plays the player's move: shows it and sends it. A promotion without a piece becomes a queen.
        /// Returns false, changing nothing, if it is not allowed now or not legal.
        /// </summary>
        public bool TryMove(Square from, Square to, PieceType promotion = null)
        {
            if (!CanMove || !Position.TryApply(new Move(from, to, promotion))) return false;

            Move applied = Position.History[Position.History.Count - 1].Move;
            var move = new PlayedMovePayload
            {
                From = applied.From.ToString(),
                To = applied.To.ToString(),
                Promotion = applied.Promotion?.Id
            };

            string id = _send(MessageTypes.Move, new MovePayload
            {
                MatchId = Match.MatchId, From = move.From, To = move.To, Promotion = move.Promotion
            });
            if (id == null)
            {
                RestoreConfirmedPosition();
                return false;
            }

            _moveId = id;
            _pendingMove = move;
            WasMoveRejected = false;
            WasDrawDeclined = false;
            Changed?.Invoke();
            return true;
        }

        public bool Resign() => CanResign && SendAction(MessageTypes.Resign, ref _resignId);

        public bool OfferDraw() => CanOfferDraw && SendAction(MessageTypes.DrawOffer, ref _drawId);

        public bool AcceptDraw() => CanAnswerDraw && SendAction(MessageTypes.DrawAccept, ref _drawId);

        public bool DeclineDraw() => CanAnswerDraw && SendAction(MessageTypes.DrawDecline, ref _drawId);

        /// <summary>
        /// The moves of the game in <see cref="Position"/>, to step through them when it is over.
        /// Null if there is no position.
        /// </summary>
        public MoveLine CreateReplay() =>
            Position == null
                ? null
                : new MoveLine(Position.Variant, _startFen, Position.History.Select(record => record.Move));

        /// <summary>
        /// The clocks for <see cref="CreateReplay"/>. Null before the game is over, and if the server did not
        /// say what they showed at some move.
        /// </summary>
        public ReplayClocks CreateReplayClocks() =>
            Phase != OnlineGamePhase.Over || Position == null || !_clocks.IsSet
                || _moves.Any(move => move.MsLeft == null)
                ? null
                : new ReplayClocks(
                    _startSide, Match.InitialSeconds, _moves.Select(move => move.MsLeft.Value),
                    _clocks.MsLeft(PlayerColor.White), _clocks.MsLeft(PlayerColor.Black));

        /// <summary>Stops listening to the router.</summary>
        public void Dispose()
        {
            foreach (IDisposable subscription in _subscriptions) subscription.Dispose();
            _subscriptions.Clear();
        }

        private bool SendAction(string type, ref string pendingId)
        {
            string id = _send(type, new MatchActionPayload { MatchId = Match.MatchId });
            if (id == null) return false;

            pendingId = id;
            Changed?.Invoke();
            return true;
        }

        private void Reset()
        {
            Phase = OnlineGamePhase.None;
            Match = null;
            Position = null;
            Result = null;
            Reason = null;
            MyElo = null;
            _moves.Clear();
            _startFen = null;
            _startSide = PlayerColor.White;
            _clocks.Clear();
            Viewers = 0;
            _syncing = false;
            _drawOfferBy = null;
            _movesAtOffer = null;
            FirstMoveNumber = 1;
            IsStateInvalid = false;
            IsReconnecting = false;
            _opponentAwayMs = null;
            WasMoveRejected = false;
            WasDrawDeclined = false;
            ForgetRequests();
        }

        private void ForgetRequests()
        {
            _pendingMove = null;
            _moveId = null;
            _drawId = null;
            _resignId = null;
        }

        // True for a message about the game that is in progress.
        private bool IsLive(string matchId) =>
            (Phase == OnlineGamePhase.Starting || Phase == OnlineGamePhase.Playing) && Match.MatchId == matchId;

        private void OnState(MatchStatePayload state, MessageEnvelope envelope)
        {
            if (!IsLive(state.MatchId)) return;

            GameState position = Replay(state.StartFen, state.Moves, out PlayerColor startSide);
            // Even one that makes no sense: the server has the match again.
            if (_connected) IsReconnecting = false;
            SetOpponentAway(state.DisconnectMsLeft == null
                ? null
                : MyColor == PlayerColor.White ? state.DisconnectMsLeft.Black : state.DisconnectMsLeft.White);

            if (position == null || position.ToFen() != state.Fen)
            {
                // Asking again would give the same answer, so only report it.
                _reportProblem("\"match_state\" does not add up and was ignored.");
                IsStateInvalid = true;
                Changed?.Invoke();
                return;
            }

            _startFen = state.StartFen;
            _startSide = startSide;
            // The replay has checked that the text is a valid position.
            FirstMoveNumber = GameState.FromFen(state.StartFen).FullmoveNumber;
            IsStateInvalid = false;
            _moves.Clear();
            _moves.AddRange(state.Moves);
            Position = position;
            _pendingMove = null;
            _moveId = null;
            _syncing = false;
            WasDrawDeclined = false;
            _drawOfferBy = ColorOf(state.DrawOfferBy);
            _clocks.Set(state.Clocks);
            Phase = OnlineGamePhase.Playing;
            Changed?.Invoke();
        }

        private void OnMoveApplied(MoveAppliedPayload applied, MessageEnvelope envelope)
        {
            // While resyncing, the coming "match_state" has everything.
            if (!IsLive(applied.MatchId) || Phase != OnlineGamePhase.Playing || _syncing) return;

            // Already included, by a "match_state".
            if (applied.Ply <= _moves.Count) return;

            PlayerColor mover = RunningClock.Value;
            bool confirmsMine = _pendingMove != null && _pendingMove.From == applied.From
                && _pendingMove.To == applied.To && _pendingMove.Promotion == applied.Promotion;

            bool agrees = applied.Ply == _moves.Count + 1
                && (confirmsMine || (_pendingMove == null && Apply(Position, applied.From, applied.To, applied.Promotion)))
                && Position.ToFen() == applied.Fen;
            if (!agrees)
            {
                Resync();
                return;
            }

            _moves.Add(new PlayedMovePayload
            {
                From = applied.From,
                To = applied.To,
                Promotion = applied.Promotion,
                MsLeft = (mover == PlayerColor.White ? applied.Clocks.White : applied.Clocks.Black).MsLeft
            });
            _pendingMove = null;
            _moveId = null;

            // A move by the other side cancels an offer.
            bool cancelsOffer = _drawOfferBy != null && _drawOfferBy != mover;
            // The player's own move, confirmed here, was already counted when it was sent: a decline
            // that arrived since then still stands.
            if (!confirmsMine) WasDrawDeclined = cancelsOffer && _drawOfferBy == MyColor;
            if (cancelsOffer) _drawOfferBy = null;

            _clocks.Set(applied.Clocks);
            Changed?.Invoke();
        }

        private void OnMoveRejected(MoveRejectedPayload rejected, MessageEnvelope envelope)
        {
            if (!IsLive(rejected.MatchId) || _moveId == null || envelope.Id != _moveId) return;

            _reportProblem($"The server rejected the move ({rejected.Reason}).");

            // The server sends "match_state" next; no new move until it arrives.
            _syncing = true;
            RestoreConfirmedPosition();
            _pendingMove = null;
            _moveId = null;
            WasMoveRejected = true;
            Changed?.Invoke();
            MoveRejected?.Invoke();
        }

        /// <summary>The rating change of the player who got this "game_over", or null if it was not rated.</summary>
        public static EloChangePayload EloOfReceiver(GameOverPayload over)
        {
            if (over.Elo == null) return null;
            return over.Color == MatchColors.White ? over.Elo.White : over.Elo.Black;
        }

        private void OnGameOver(GameOverPayload over, MessageEnvelope envelope)
        {
            if (!IsLive(over.MatchId)) return;

            // A move that was not confirmed was not played, for example on a timeout.
            if (_pendingMove != null) RestoreConfirmedPosition();

            ForgetRequests();
            _syncing = false;
            IsReconnecting = false;
            _opponentAwayMs = null;
            _drawOfferBy = null;
            Viewers = 0;
            _clocks.Set(over.Clocks);
            Result = over.Result;
            Reason = over.Reason;
            MyElo = EloOfReceiver(over);
            Phase = OnlineGamePhase.Over;
            Changed?.Invoke();
        }

        private void OnDrawOffered(DrawOfferedPayload offered, MessageEnvelope envelope)
        {
            if (!IsLive(offered.MatchId)) return;

            if (_drawId != null && envelope.Id == _drawId) _drawId = null;
            _drawOfferBy = ColorOf(offered.By);
            if (_drawOfferBy == MyColor) _movesAtOffer = MyConfirmedMoves();
            Changed?.Invoke();
        }

        private void OnDrawDeclined(DrawDeclinedPayload declined, MessageEnvelope envelope)
        {
            if (!IsLive(declined.MatchId)) return;

            if (_drawId != null && envelope.Id == _drawId) _drawId = null;
            if (_drawOfferBy == MyColor) WasDrawDeclined = true;
            _drawOfferBy = null;
            Changed?.Invoke();
        }

        private void OnOpponentDisconnected(OpponentDisconnectedPayload away, MessageEnvelope envelope)
        {
            if (!IsLive(away.MatchId)) return;

            SetOpponentAway(away.MsLeft);
            Changed?.Invoke();
        }

        private void OnOpponentReconnected(OpponentReconnectedPayload back, MessageEnvelope envelope)
        {
            if (!IsLive(back.MatchId)) return;

            SetOpponentAway(null);
            Changed?.Invoke();
        }

        private void OnViewers(ViewersPayload viewers, MessageEnvelope envelope)
        {
            if (!IsLive(viewers.MatchId)) return;

            Viewers = Math.Max(0, viewers.Count);
            Changed?.Invoke();
        }

        private void SetOpponentAway(long? msLeft)
        {
            _opponentAwayMs = msLeft == null ? (long?)null : Math.Max(0, msLeft.Value);
            _opponentAwayReceived = _seconds();
        }

        private void OnError(ErrorPayload error, MessageEnvelope envelope)
        {
            // Errors for requests of others, or of a finished game, are not ours.
            if (envelope.Id == null) return;

            if (envelope.Id == _moveId)
            {
                RestoreConfirmedPosition();
                _pendingMove = null;
                _moveId = null;
                if (error.Code != ErrorCodes.NoMatch)
                {
                    _reportProblem($"The server refused the move ({error.Code}): {error.Message}");
                    WasMoveRejected = true;
                    Resync();
                }
            }
            else if (envelope.Id == _drawId)
            {
                _drawId = null;
                if (error.Code == ErrorCodes.DrawOfferNotAllowed) _movesAtOffer = MyConfirmedMoves();
                else if (error.Code == ErrorCodes.NoDrawOffer) _drawOfferBy = null;
                else if (error.Code != ErrorCodes.NoMatch)
                    _reportProblem($"The server refused the draw message ({error.Code}): {error.Message}");
            }
            else if (envelope.Id == _resignId)
            {
                _resignId = null;
                if (error.Code != ErrorCodes.NoMatch)
                    _reportProblem($"The server refused the resignation ({error.Code}): {error.Message}");
            }
            else
            {
                return;
            }

            Changed?.Invoke();
        }

        private void Resync()
        {
            _reportProblem("The game is out of step with the server; asking for its state.");
            RestoreConfirmedPosition();
            _pendingMove = null;
            _moveId = null;
            _syncing = true;
            _send(MessageTypes.RequestState, new RequestStatePayload { MatchId = Match.MatchId });
            Changed?.Invoke();
        }

        // Drops anything applied to the position that the server has not confirmed.
        private void RestoreConfirmedPosition() => Position = Replay(_startFen, _moves, out _);

        // Null if the position or a move is not valid.
        private static GameState Replay(string startFen, List<PlayedMovePayload> moves, out PlayerColor startSide)
        {
            startSide = PlayerColor.White;
            GameState game;
            try
            {
                game = GameState.FromFen(startFen);
            }
            catch (FormatException)
            {
                return null;
            }

            startSide = game.SideToMove;
            foreach (PlayedMovePayload move in moves)
            {
                if (move == null || !Apply(game, move.From, move.To, move.Promotion)) return null;
            }

            return game;
        }

        // Applies a move as the server names it: the promotion must match exactly.
        private static bool Apply(GameState game, string from, string to, string promotion) =>
            TryFindMove(game, from, to, promotion, out Move move) && game.TryApply(move);

        /// <summary>
        /// Finds the legal move that the server names, without playing it: the promotion must match exactly.
        /// False if there is none.
        /// </summary>
        public static bool TryFindMove(GameState game, string from, string to, string promotion, out Move move)
        {
            move = default;
            if (!Square.TryParse(from, out Square origin) || !Square.TryParse(to, out Square target)) return false;

            foreach (Move legal in game.LegalMoves())
            {
                if (legal.From != origin || legal.To != target || legal.Promotion?.Id != promotion) continue;

                move = legal;
                return true;
            }

            return false;
        }

        private int MyConfirmedMoves()
        {
            // The side that started has the moves at even positions.
            int first = _startSide == MyColor ? 1 : 0;
            return (_moves.Count + first) / 2;
        }

        private static PlayerColor? ColorOf(string color)
        {
            if (color == MatchColors.White) return PlayerColor.White;
            if (color == MatchColors.Black) return PlayerColor.Black;
            return null;
        }
    }
}
