using System.Diagnostics;
using Chess.Protocol;
using Chess.Protocol.Messages;
using ChessClient.Net;

namespace Chess.Bots;

/// <summary>
/// Somebody who never plays: it takes a match from the live list and watches it, sometimes to the end.
/// Now and then it changes to another one, or loses the connection and comes back. It uses the client
/// classes the way the game does.
/// </summary>
internal sealed class Viewer
{
    private const double LoseConnectionChance = 0.25;
    private const double StopChance = 0.35;

    // Without an answer for this long, something is stuck.
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(10);

    private readonly string _name;
    private readonly string _token;
    private readonly Uri _address;
    private readonly StressStats _stats;
    private readonly Random _random = new();
    private readonly MessageRouter _router;
    private readonly ServerQuery<LiveMatchesPayload> _list;
    private readonly WatchedGame _game;

    private ServerConnection? _connection;
    private ConnectionState _state = ConnectionState.Disconnected;
    private long _lastRequestId;
    private string? _matchId;

    // Whether the server just refused this viewer because the match is full.
    private bool _isFull;

    // When to do the next thing: choose a match, leave the one it watches, or connect again.
    private long _actAt;
    private long _waitsSince;

    public Viewer(string name, string token, Uri address, StressStats stats)
    {
        _name = name;
        _token = token;
        _address = address;
        _stats = stats;

        _router = new MessageRouter(Problem);
        _router.On(MessageTypes.AuthOk, _ => { });
        _router.On(MessageTypes.AuthFailed, _ => _stats.Fail($"{_name}: the login was refused."));
        // Before the others, so that it is known when they report it.
        _router.On<ErrorPayload>(MessageTypes.Error, (error, _) => _isFull = error.Code == ErrorCodes.TooManyViewers);
        _list = new ServerQuery<LiveMatchesPayload>(
            _router, Send, Problem, MessageTypes.LiveMatchesRequest, MessageTypes.LiveMatches);
        _list.Changed += ChooseMatch;
        _game = new WatchedGame(
            _router, Send, Problem, () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        _game.Started += () =>
        {
            _stats.WatchStarted();
            _actAt = In(3000 + 22000 * _random.NextDouble());
        };
        _game.Refused += code =>
        {
            // The match ended after the list was made, or it is full.
            if (code is ErrorCodes.NoMatch or ErrorCodes.TooManyViewers) _stats.WatchRefused();
            else _stats.Fail($"{_name}: match {_matchId} could not be watched ({code ?? "no answer"}).");
            _actAt = In(1000);
        };
    }

    public string Status => $"{_name}: {_game.Phase}, match {_matchId ?? "none"}, {_state}";

    /// <summary>The moves of the match it is watching. It keeps the position after each one in memory.</summary>
    public int MovesHeld => _game.Line?.MainLine.Count ?? 0;

    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            _actAt = In(3000 * _random.NextDouble());
            Connect();
            while (!stop.IsCancellationRequested)
            {
                if (_connection != null) Pump(_connection);
                await ActAsync();
                await Task.Delay(20, CancellationToken.None);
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

    private static long In(double milliseconds) => Now + (long)milliseconds;

    private void Connect()
    {
        _connection = new ServerConnection(_address, new ConnectionSettings(), _token);
        _connection.Start();
    }

    private void Pump(ServerConnection connection)
    {
        while (connection.Events.TryDequeue(out NetworkEvent? next))
        {
            if (next.Kind == NetworkEventKind.MessageReceived)
            {
                _stats.MessageReceived();
                _router.Dispatch(next.Message);
            }
            else if (next.Kind == NetworkEventKind.StateChanged)
            {
                if (next.State is ConnectionState.Disconnected or ConnectionState.WaitingToReconnect)
                    _stats.Fail($"{_name} lost its connection: {next.Detail}");
                Tell(next.State);
            }
        }
    }

    private void Tell(ConnectionState state)
    {
        _state = state;
        _game.OnConnectionStateChanged(state);
        _list.OnConnectionStateChanged(state);
    }

    private async Task ActAsync()
    {
        if (_connection == null)
        {
            if (Now >= _actAt)
            {
                Connect();
                _actAt = In(3000 + 10000 * _random.NextDouble());
            }

            return;
        }

        CheckAnswer();
        if (_state != ConnectionState.Connected) return;

        if (_game.Phase == WatchPhase.Over)
        {
            if (_game.Result != null)
            {
                _stats.Watched(_name, _matchId!, _game.Result, _game.Reason, _game.Elo,
                    string.Join(" ", _game.Line.MainLine.Select(record => record.Move)));
            }
            else if (_isFull)
            {
                // Others took its place while it was away.
                _stats.WatchRefused();
            }
            else if (!_game.EndedWhileAway)
            {
                _stats.Fail($"{_name}: match {_matchId} could not be watched any more.");
            }

            _game.Stop();
            _actAt = In(1000 * _random.NextDouble());
            return;
        }

        if (Now < _actAt) return;

        if (_game.Phase == WatchPhase.None)
        {
            if (_list.State == QueryState.Loading) return;

            // For a request that fails. A match that opens sets its own time.
            _actAt = In(1000);
            _list.Load();
        }
        else if (_game.Phase == WatchPhase.Watching && !_game.IsReconnecting)
        {
            double roll = _random.NextDouble();
            if (roll < LoseConnectionChance)
            {
                await LeaveAsync();
            }
            else if (roll < LoseConnectionChance + StopChance)
            {
                _game.Stop();
                _actAt = In(1000 * _random.NextDouble());
            }
            else
            {
                // It stays to the end.
                _actAt = long.MaxValue;
            }
        }
    }

    private void ChooseMatch()
    {
        if (_list.State != QueryState.Loaded || _game.Phase != WatchPhase.None) return;

        LiveMatchPayload[] matches = _list.Result.Matches;
        if (matches.Length == 0)
        {
            _actAt = In(1000);
            return;
        }

        _matchId = matches[_random.Next(matches.Length)].MatchId;
        _isFull = false;
        _game.Watch(_matchId);
    }

    private async Task LeaveAsync()
    {
        _stats.ViewerLeft();
        _isFull = false;
        await _connection!.StopAsync();
        _connection = null;
        Tell(ConnectionState.WaitingToReconnect);
        _actAt = In(500 + 4500 * _random.NextDouble());
    }

    private void CheckAnswer()
    {
        bool waits = _game.Phase == WatchPhase.Asking || _game.IsReconnecting || _list.State == QueryState.Loading
            || _state != ConnectionState.Connected;
        if (!waits)
        {
            _waitsSince = 0;
            return;
        }

        if (_waitsSince == 0) _waitsSince = Now;
        if (Now - _waitsSince < AnswerLimit.TotalMilliseconds) return;

        _stats.Fail($"{Status}: no answer in {AnswerLimit.TotalSeconds} s.");
        _waitsSince = Now;
    }

    private string? Send(string type, object? payload)
    {
        string id = "v" + ++_lastRequestId;
        return _connection != null && _connection.Send(ProtocolCodec.Encode(type, id, payload)) ? id : null;
    }

    private void Problem(string problem)
    {
        if (!_isFull) _stats.Fail($"{_name}: {problem}");
    }
}
