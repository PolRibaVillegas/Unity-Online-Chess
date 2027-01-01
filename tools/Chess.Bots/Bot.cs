using System.Diagnostics;
using Chess.Core;
using Chess.Protocol;
using Chess.Protocol.Messages;
using ChessClient.Net;

namespace Chess.Bots;

/// <summary>
/// One player: searches, plays random legal moves and searches again. Now and then it resigns, offers or
/// answers a draw, or goes away and comes back. It uses the client classes the way the game does.
/// </summary>
internal sealed class Bot
{
    private const double ResignChance = 0.003;
    private const double DrawOfferChance = 0.02;
    private const double AcceptDrawChance = 0.2;
    private const double LeaveChance = 0.005;

    // Of the times it leaves, how often it stays away for too long and loses the game.
    private const double StayAwayChance = 0.05;
    private static readonly TimeSpan TooLong = TimeSpan.FromSeconds(65);

    // Without an answer for this long, something is stuck.
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(10);

    private readonly string _name;
    private readonly string _token;
    private readonly Uri _address;
    private readonly StressOptions _options;
    private readonly StressStats _stats;
    private readonly Random _random = new();

    private MessageRouter _router = null!;
    private MatchmakingClient _client = null!;
    private OnlineGame _game = null!;
    private ServerConnection? _connection;
    private long _lastRequestId;
    private string? _matchId;
    private bool _leftThisMatch;

    // The move waiting for its confirmation, and when it was sent.
    private string? _moveId;
    private long _moveSentAt;

    // To explain a slow move: how long this bot was not running meanwhile, and the collector's pauses before it.
    private long _pumpedAt;
    private double _longestGap;
    private TimeSpan _pauseAtMove;

    // When to act on the current position, which is told apart by its number of moves.
    private int _thinkingAbout = -1;
    private long _actAt;

    private long _searchAt;
    private long _returnAt;
    private bool _wasConnected;

    public Bot(string name, string token, Uri address, StressOptions options, StressStats stats)
    {
        _name = name;
        _token = token;
        _address = address;
        _options = options;
        _stats = stats;
    }

    /// <summary>What it is doing, for a report about a bot that does not finish.</summary>
    public string Status =>
        $"{_name}: {_client?.State}, game {_game?.Phase}, match {_matchId ?? "none"}, " +
        (_connection == null ? "away" : _wasConnected ? "connected" : "connecting");

    /// <summary>Plays until told to stop. It then resigns its game, so that every match gets a result.</summary>
    public async Task RunAsync(CancellationToken stop, CancellationToken giveUp)
    {
        try
        {
            OpenGame();
            Connect();
            while (!giveUp.IsCancellationRequested)
            {
                bool stopping = stop.IsCancellationRequested;
                if (_connection == null)
                {
                    if (stopping || Now >= _returnAt) Connect();
                }
                else
                {
                    Pump(_connection, live: true);
                    CheckAnswer();
                    if (stopping && _wasConnected && Now >= _searchAt
                        && _client.State == MatchmakingState.Idle && !_client.IsBusy)
                    {
                        break;
                    }

                    await ActAsync(stopping);
                }

                await Task.Delay(10, CancellationToken.None);
            }
        }
        catch (Exception exception)
        {
            _stats.Fail($"{_name} crashed: {exception}");
        }
        finally
        {
            if (_connection != null) await _connection.StopAsync();
        }
    }

    private static long Now => Environment.TickCount64;

    private long In(double milliseconds) => Now + (long)milliseconds;

    // What the game builds when it starts.
    private void OpenGame()
    {
        _router = new MessageRouter(Problem);
        _router.On(MessageTypes.AuthOk, _ => { });
        _router.On(MessageTypes.AuthFailed, _ => _stats.Fail($"{_name}: the login was refused."));
        _router.On<ErrorPayload>(MessageTypes.Error, OnError);
        _router.On<GameOverPayload>(MessageTypes.GameOver, (over, _) => _stats.Result(_name, over));
        _router.On<MatchAbandonedPayload>(MessageTypes.MatchAbandoned,
            (_, _) => _stats.Fail($"{_name}: a match was abandoned, but the server never stopped."));

        _router.On(MessageTypes.Viewers, _ => _stats.ViewersTold());

        _client = new MatchmakingClient(_router, Send, Problem);
        _game = new OnlineGame(_router, Send, Problem, () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        _client.MatchFound += match =>
        {
            if (match.MatchId != _matchId) _leftThisMatch = false;
            _matchId = match.MatchId;
            _stats.Started(match.MatchId);
            _game.Begin(match);
        };
        _client.MatchEnded += _ =>
        {
            // The result went to the connection this bot was closing. The check of the database finds it.
            _stats.ResultNotSeen(_matchId!);
            _game.Clear();
        };
    }

    private void Connect()
    {
        _wasConnected = false;
        _thinkingAbout = -1;
        _moveId = null;
        _connection = new ServerConnection(_address, new ConnectionSettings(), _token)
        {
            KeepReconnecting = _client.WantsToKeepReconnecting
        };
        _connection.Start();
    }

    private void Pump(ServerConnection connection, bool live)
    {
        long now = Stopwatch.GetTimestamp();
        if (_moveId != null) _longestGap = Math.Max(_longestGap, Stopwatch.GetElapsedTime(_pumpedAt, now).TotalMilliseconds);
        _pumpedAt = now;

        while (connection.Events.TryDequeue(out NetworkEvent? next))
        {
            if (next.Kind == NetworkEventKind.MessageReceived)
            {
                if (_moveId != null && next.Message.Id == _moveId)
                {
                    if (next.Message.Type == MessageTypes.MoveApplied) _stats.MoveConfirmed(_moveSentAt, _longestGap, _pauseAtMove);
                    _moveId = null;
                }

                _stats.MessageReceived();
                _router.Dispatch(next.Message);
            }
            else if (next.Kind == NetworkEventKind.StateChanged && live)
            {
                if (next.State is ConnectionState.Disconnected or ConnectionState.WaitingToReconnect)
                {
                    _stats.Fail($"{_name} lost its connection: {next.Detail}");
                    _wasConnected = false;
                }
                else if (next.State == ConnectionState.Connected)
                {
                    _wasConnected = true;

                    // A match in progress arrives right after the login, so it does not search at once.
                    _searchAt = In(1000);
                }

                _client.OnConnectionStateChanged(next.State);
                _game.OnConnectionStateChanged(next.State);
            }

            connection.KeepReconnecting = _client.WantsToKeepReconnecting;
        }
    }

    private async Task ActAsync(bool stopping)
    {
        if (_client.State == MatchmakingState.Searching)
        {
            if (stopping && _client.CanCancel) _client.Cancel();
            return;
        }

        if (_client.State == MatchmakingState.Idle)
        {
            if (!stopping && _wasConnected && Now >= _searchAt && _client.CanSearch) _client.Search();
            return;
        }

        if (stopping)
        {
            _game.Resign();
            return;
        }

        if (_game.CanAnswerDraw)
        {
            if (_random.NextDouble() < AcceptDrawChance) _game.AcceptDraw();
            else _game.DeclineDraw();
            return;
        }

        if (!_game.CanMove) return;

        int position = _game.Position.History.Count;
        if (position != _thinkingAbout)
        {
            _thinkingAbout = position;
            _actAt = In(_options.MoveDelay.TotalMilliseconds * (0.5 + _random.NextDouble()));
        }

        if (Now < _actAt) return;

        double roll = _random.NextDouble();
        if (roll < ResignChance && _game.Resign()) return;
        if (roll < ResignChance + LeaveChance)
        {
            await LeaveAsync();
            return;
        }

        if (_random.NextDouble() < DrawOfferChance) _game.OfferDraw();

        IReadOnlyList<Move> moves = _game.Position.LegalMoves();
        Move move = moves[_random.Next(moves.Count)];
        if (!_game.TryMove(move.From, move.To, move.Promotion)) _stats.Fail($"{_name}: could not play {move}.");
    }

    // Half of the time the connection drops and the game stays open; otherwise the game is closed too.
    private async Task LeaveAsync()
    {
        DateTimeOffset from = DateTimeOffset.UtcNow;
        _leftThisMatch = true;
        bool closesTheGame = _random.Next(2) == 0;
        ServerConnection connection = _connection!;
        await connection.StopAsync();
        _stats.Left(_name, from, DateTimeOffset.UtcNow);
        Pump(connection, live: false);
        _connection = null;
        _wasConnected = false;
        _returnAt = _random.NextDouble() < StayAwayChance
            ? In(TooLong.TotalMilliseconds)
            : In(500 + 4500 * _random.NextDouble());

        if (closesTheGame)
        {
            _client.Dispose();
            _game.Dispose();
            OpenGame();
            return;
        }

        _client.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        _game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
    }

    private string? Send(string type, object? payload)
    {
        string id = "r" + ++_lastRequestId;
        if (_connection == null || !_connection.Send(ProtocolCodec.Encode(type, id, payload))) return null;

        if (type == MessageTypes.Move)
        {
            _moveId = id;
            _moveSentAt = Stopwatch.GetTimestamp();
            _longestGap = 0;
            _pauseAtMove = GC.GetTotalPauseDuration();
        }

        return id;
    }

    private void CheckAnswer()
    {
        // The game can end by a resignation or a timeout while a move is on its way; that has no other answer.
        if (_moveId == null || Stopwatch.GetElapsedTime(_moveSentAt) < AnswerLimit) return;

        _stats.Fail($"{_name}: a move in match {_matchId} got no answer in {AnswerLimit.TotalSeconds} s.");
        _moveId = null;
    }

    private void OnError(ErrorPayload error, MessageEnvelope envelope)
    {
        // These two can happen when both players act at the same moment. And a client that left and came
        // back may not know that it had already offered a draw.
        if (error.Code is ErrorCodes.NoMatch or ErrorCodes.NoDrawOffer
            || (error.Code == ErrorCodes.DrawOfferNotAllowed && _leftThisMatch))
        {
            _stats.ExpectedRefusal();
        }
        else _stats.Fail($"{_name}: the server answered \"{error.Code}\": {error.Message}");
    }

    private void Problem(string problem) => _stats.Fail($"{_name}: {problem}");
}
