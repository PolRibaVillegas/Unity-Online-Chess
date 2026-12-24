using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Chess.Protocol;
using Chess.Server.Auth;
using Microsoft.Extensions.Options;

namespace Chess.Server.Networking;

/// <summary>
/// One WebSocket. A receive loop reads messages, and a send loop is the only code that writes
/// to the socket, because a WebSocket allows just one send at a time.
/// </summary>
public sealed class ClientConnection
{
    private readonly WebSocket _socket;
    private readonly WebSocketServerOptions _options;
    private readonly ILogger _logger;
    private readonly Channel<string> _outbound;
    private readonly MessageAllowance _allowance;
    private int _rejectedMessages;
    private volatile string? _matchId;

    // Cancelled when the client has been silent too long, or has not finished a close in time.
    private readonly CancellationTokenSource _deadline = new();

    // Guards the fields below, which other threads reach through Close.
    private readonly object _gate = new();
    private DisconnectReason? _reason;
    private WebSocketCloseStatus _closeStatus = WebSocketCloseStatus.NormalClosure;
    private string _closeDescription = "";
    private bool _closing;
    private bool _finished;
    private AuthenticatedUser? _user;

    public ClientConnection(
        string id, WebSocket socket, IOptions<WebSocketServerOptions> options, ILogger logger)
    {
        Id = id;
        _socket = socket;
        _options = options.Value;
        _logger = logger;
        _outbound = Channel.CreateBounded<string>(
            new BoundedChannelOptions(_options.SendQueueCapacity) { SingleReader = true });
        _allowance = new MessageAllowance(TimeProvider.System, _options.MessageBurst, _options.MessagesPerSecond);
    }

    /// <summary>Identifies the connection in logs.</summary>
    public string Id { get; }

    /// <summary>
    /// The match this connection plays, or was playing when it ended, for the logs. Null outside a match.
    /// Only the matchmaker sets it.
    /// </summary>
    public string? MatchId
    {
        get => _matchId;
        set => _matchId = value;
    }

    /// <summary>
    /// The connection in a log line, such as "3", or "3 (match ...)" during a match, so that a search
    /// for the match id also finds what happened to its players' connections.
    /// </summary>
    public string LogName => MatchId is { } matchId ? $"{Id} (match {matchId})" : Id;

    /// <summary>
    /// The most pieces one message may arrive in. Only complete messages are counted against the
    /// allowance, so without this a client could send empty fragments without end.
    /// </summary>
    public const int MaxFragments = 64;

    /// <summary>Rejected messages that are logged one by one. The rest only show at the Debug level.</summary>
    public const int LoggedRejections = 5;

    /// <summary>Messages from this client that the server rejected so far.</summary>
    public int RejectedMessages => Volatile.Read(ref _rejectedMessages);

    /// <summary>
    /// Counts a rejected message. Returns the level to log it at, so that a client which sends
    /// nothing else cannot fill the log.
    /// </summary>
    public LogLevel CountRejection(LogLevel level) =>
        Interlocked.Increment(ref _rejectedMessages) <= LoggedRejections ? level : LogLevel.Debug;

    /// <summary>
    /// Raised once, as soon as the connection starts closing or its receiving ends, whatever the cause. It runs on the thread
    /// that started the close, outside the connection's lock. A handler must not call back into
    /// the connection's locked members while holding a lock that another thread takes before calling Close.
    /// </summary>
    public event Action<ClientConnection>? Closing;

    /// <summary>True once the connection is closing or has ended.</summary>
    public bool IsClosing
    {
        get
        {
            lock (_gate)
            {
                return _closing || _finished;
            }
        }
    }

    /// <summary>Who this connection belongs to, or null until it authenticates. After that only its Elo changes.</summary>
    public AuthenticatedUser? User
    {
        get
        {
            lock (_gate)
            {
                return _user;
            }
        }
    }

    /// <summary>Why the connection ended, or null until it has ended completely.</summary>
    public DisconnectReason? EndReason
    {
        get
        {
            lock (_gate)
            {
                return _finished ? _reason ?? DisconnectReason.ConnectionLost : null;
            }
        }
    }

    /// <summary>Gives the connection its user. Returns false if it is already closing or has one.</summary>
    public bool TryAuthenticate(AuthenticatedUser user)
    {
        lock (_gate)
        {
            if (_closing || _finished || _user != null) return false;

            _user = user;
            return true;
        }
    }

    /// <summary>Keeps the user's Elo current after a rated match. Does nothing before authentication.</summary>
    public void UpdateElo(int elo)
    {
        lock (_gate)
        {
            if (_user != null)
            {
                _user = _user with { Elo = elo };
            }
        }
    }

    /// <summary>
    /// Queues a message. Returns false if it was dropped because the connection is closing or its queue
    /// is full (which closes it). A queued message can still be lost if the connection breaks before it is sent.
    /// Safe to call from any thread.
    /// </summary>
    public bool Send(string message)
    {
        lock (_gate)
        {
            if (_closing || _finished) return false;
            if (_outbound.Writer.TryWrite(message)) return true;

            _reason ??= DisconnectReason.SendQueueFull;
            _closing = true;
        }

        RaiseClosing();
        _socket.Abort();
        return false;
    }

    /// <summary>
    /// Starts closing from the server side. Messages already queued are sent first.
    /// Safe to call from any thread.
    /// </summary>
    public void Close(DisconnectReason reason, WebSocketCloseStatus status, string description)
    {
        if (BeginClose(reason, status, description))
        {
            RaiseClosing();
        }
    }

    // Returns true if this call started the close. Safe to call while holding the lock.
    private bool BeginClose(DisconnectReason reason, WebSocketCloseStatus status, string description)
    {
        lock (_gate)
        {
            if (_closing || _finished) return false;

            _reason ??= reason;
            _closeStatus = status;
            _closeDescription = description;
            _closing = true;
            _deadline.CancelAfter(_options.CloseTimeout);
            _outbound.Writer.TryComplete();
            return true;
        }
    }

    private void RaiseClosing()
    {
        try
        {
            Closing?.Invoke(this);
        }
        catch (Exception exception)
        {
            // A failing handler must not stop the close.
            _logger.LogError(exception, "Client {Client}: a handler of Closing failed.", LogName);
        }
    }

    /// <summary>Runs until the connection ends, and returns why it ended.</summary>
    public async Task<DisconnectReason> RunAsync(
        Func<ClientConnection, string, CancellationToken, Task> onMessage, CancellationToken aborted)
    {
        Task sending = SendLoopAsync();
        using var authentication = new CancellationTokenSource(_options.AuthenticationTimeout);
        using CancellationTokenRegistration authenticationTimer =
            authentication.Token.Register(CloseIfNotAuthenticated);
        try
        {
            await ReceiveLoopAsync(onMessage, aborted);
        }
        finally
        {
            // The receive loop has ended, so the connection is over even if no close was started
            // (the client closed, the heartbeat timed out, the connection broke). Tell the listeners now.
            if (BeginClose(DisconnectReason.ConnectionLost, WebSocketCloseStatus.NormalClosure, ""))
            {
                RaiseClosing();
            }

            // Lets the send loop drain the queue, answer the close, and end.
            _outbound.Writer.TryComplete();
            try
            {
                await sending.WaitAsync(_options.CloseTimeout);
            }
            catch (TimeoutException)
            {
                // A client that reads slowly must not keep its place after leaving.
                _socket.Abort();
                await sending;
            }

            lock (_gate)
            {
                _finished = true;
                _deadline.Dispose();
            }
        }

        lock (_gate)
        {
            return _reason ?? DisconnectReason.ConnectionLost;
        }
    }

    private void CloseIfNotAuthenticated()
    {
        bool started;

        // One lock for the check and the close, so that authentication cannot happen between them.
        // The Closing event is raised after the lock is released.
        lock (_gate)
        {
            if (_user != null) return;

            started = BeginClose(DisconnectReason.AuthenticationTimeout,
                (WebSocketCloseStatus)SocketCloseCodes.AuthTimeout, "Not authenticated in time.");
        }

        if (started) RaiseClosing();
    }

    private async Task ReceiveLoopAsync(
        Func<ClientConnection, string, CancellationToken, Task> onMessage, CancellationToken aborted)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_deadline.Token, aborted);
        var buffer = new byte[4096];
        using var message = new MemoryStream();
        int fragments = 0;

        RestartHeartbeatTimeout();
        try
        {
            while (true)
            {
                // Cancelling a receive also aborts the socket.
                ValueWebSocketReceiveResult result =
                    await _socket.ReceiveAsync(buffer.AsMemory(), linked.Token);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    SetReason(DisconnectReason.ClosedByClient);
                    return;
                }

                // While closing, incoming data is read and dropped until the client's close arrives.
                if (IsClosing) continue;

                if (result.MessageType == WebSocketMessageType.Binary)
                {
                    Close(DisconnectReason.ProtocolViolation,
                        WebSocketCloseStatus.InvalidMessageType, "Only text messages are accepted.");
                    continue;
                }

                if (message.Length + result.Count > _options.MaxMessageBytes)
                {
                    Close(DisconnectReason.ProtocolViolation,
                        WebSocketCloseStatus.MessageTooBig, "The message is too big.");
                    continue;
                }

                message.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage)
                {
                    if (++fragments >= MaxFragments) CloseForTooManyMessages();
                    continue;
                }

                fragments = 0;

                // Only a complete message counts, so trickling fragments cannot keep a connection open.
                RestartHeartbeatTimeout();

                if (!_allowance.TryTake())
                {
                    CloseForTooManyMessages();
                    continue;
                }

                // .NET has already checked that a text message is valid UTF-8.
                string text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                message.SetLength(0);

                // The time the server spends on the message does not count as silence.
                PauseHeartbeatTimeout();

                // Messages are handled one at a time, so replies keep the order of the requests.
                await onMessage(this, text, linked.Token);
                RestartHeartbeatTimeout();
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException
            or IOException or ObjectDisposedException)
        {
            // .NET reports Faulted when the data breaks the rules, such as invalid UTF-8.
            bool brokeRules = exception is WebSocketException { WebSocketErrorCode: WebSocketError.Faulted };

            // If a reason was set earlier (a close or a full queue), it is kept.
            if (_deadline.IsCancellationRequested)
            {
                SetReason(DisconnectReason.HeartbeatTimeout);
            }
            else
            {
                _logger.LogDebug(exception, "Client {Client}: receiving failed.", LogName);
                SetReason(brokeRules ? DisconnectReason.ProtocolViolation : DisconnectReason.ConnectionLost);
            }

            // After broken rules .NET sends a close code itself. Aborting then could reset the
            // connection before the code reaches the client, so the request just ends.
            if (!brokeRules) _socket.Abort();
        }
    }

    private void CloseForTooManyMessages() =>
        Close(DisconnectReason.TooManyMessages,
            (WebSocketCloseStatus)SocketCloseCodes.TooManyMessages, "Too many messages.");

    private async Task SendLoopAsync()
    {
        try
        {
            await foreach (string message in _outbound.Reader.ReadAllAsync())
            {
                if (_socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived)) return;

                using var timeout = new CancellationTokenSource(_options.SendTimeout);
                await _socket.SendAsync(
                    Encoding.UTF8.GetBytes(message).AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
            }

            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                WebSocketCloseStatus status;
                string description;
                lock (_gate)
                {
                    status = _closeStatus;
                    description = _closeDescription;
                }

                using var timeout = new CancellationTokenSource(_options.SendTimeout);
                await _socket.CloseOutputAsync(status, description, timeout.Token);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException
            or IOException or ObjectDisposedException)
        {
            _logger.LogDebug(exception, "Client {Client}: sending failed.", LogName);
            SetReason(DisconnectReason.ConnectionLost);
            _socket.Abort();
        }
    }

    private void PauseHeartbeatTimeout()
    {
        lock (_gate)
        {
            if (!_closing) _deadline.CancelAfter(Timeout.InfiniteTimeSpan);
        }
    }

    private void RestartHeartbeatTimeout()
    {
        lock (_gate)
        {
            // While closing, the close timeout is running instead.
            if (!_closing) _deadline.CancelAfter(_options.HeartbeatTimeout);
        }
    }

    private void SetReason(DisconnectReason reason)
    {
        lock (_gate)
        {
            _reason ??= reason;
        }
    }
}
