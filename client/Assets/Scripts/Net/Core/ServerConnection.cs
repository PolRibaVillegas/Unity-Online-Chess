// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Chess.Protocol;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    /// <summary>
    /// Keeps an authenticated WebSocket connection to the server: connects, logs in with the session
    /// token, sends the heartbeat and reconnects until stopped, out of retries or refused for good. It runs on background threads and uses no Unity API.
    /// Everything it has to report goes into <see cref="Events"/>.
    /// </summary>
    public sealed class ServerConnection
    {
        private readonly Uri _address;
        private readonly ConnectionSettings _settings;
        private readonly string _token;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();

        private volatile Session _session;
        private volatile bool _keepReconnecting;
        private Task _run;

        /// <param name="token">The session token from the login. It is sent on every connection.</param>
        public ServerConnection(Uri address, ConnectionSettings settings, string token)
        {
            if (string.IsNullOrEmpty(token)) throw new ArgumentException("A session token is needed.", nameof(token));

            _token = token;
            _address = address ?? throw new ArgumentNullException(nameof(address));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        /// <summary>Filled by the background threads. The owner empties it.</summary>
        public ConcurrentQueue<NetworkEvent> Events { get; } = new ConcurrentQueue<NetworkEvent>();

        /// <summary>
        /// On during a match: a lost connection is retried every <see cref="ConnectionSettings.MatchReconnectDelay"/>
        /// with no limit on the attempts, so the player can return before their disconnect timer runs out.
        /// It is read before each wait, so it can be set at any time from any thread. A refused login,
        /// a replaced login and a logout still end the connection for good.
        /// </summary>
        public bool KeepReconnecting
        {
            get => _keepReconnecting;
            set => _keepReconnecting = value;
        }

        public void Start()
        {
            if (_run != null) throw new InvalidOperationException("The connection was already started.");

            // Task.Run keeps all the work away from Unity's main thread.
            _run = Task.Run(RunAsync);
        }

        /// <summary>Closes the connection and stops reconnecting. The task ends when that is done.</summary>
        public Task StopAsync()
        {
            _stop.Cancel();
            return _run ?? Task.CompletedTask;
        }

        /// <summary>
        /// Queues a message. Returns false while not connected and authenticated: nothing is kept for later,
        /// because an old request could be wrong after reconnecting.
        /// True means queued, not delivered.
        /// </summary>
        public bool Send(string message)
        {
            Session session = _session;
            if (session == null) return false;

            session.Enqueue(message);
            return true;
        }

        private async Task RunAsync()
        {
            var backoff = new ReconnectBackoff(_settings.FirstReconnectDelay, _settings.MaxReconnectDelay);
            var random = new Random();
            string finalDetail = null;
            DisconnectCause finalCause = DisconnectCause.Other;
            int retries = 0;
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    Publish(NetworkEvent.StateChanged(ConnectionState.Connecting));

                    SessionResult result = await RunSessionAsync();
                    if (_stop.IsCancellationRequested) break;

                    // Trying again would be refused, or would take the account back from a newer login.
                    if (result.Cause != DisconnectCause.Other)
                    {
                        finalDetail = result.Reason;
                        finalCause = result.Cause;
                        break;
                    }

                    // Only an accepted login counts as a success. A pong proves less.
                    if (result.Authenticated)
                    {
                        backoff.Reset();
                        retries = 0;
                    }

                    bool inMatch = _keepReconnecting;
                    if (!inMatch && retries >= _settings.MaxReconnectAttempts)
                    {
                        finalDetail = $"{result.Reason} Gave up after {retries} retries.";
                        break;
                    }

                    retries++;
                    TimeSpan delay;
                    string retry;
                    if (inMatch)
                    {
                        delay = ReconnectBackoff.Vary(_settings.MatchReconnectDelay, random.NextDouble());
                        retry = $"Retry {retries} (in a match, no limit)";
                    }
                    else
                    {
                        delay = backoff.NextDelay();
                        retry = $"Retry {retries} of {_settings.MaxReconnectAttempts}";
                    }

                    Publish(NetworkEvent.Waiting(
                        $"{result.Reason} {retry} in {delay.TotalSeconds:0.0} s.", retries, delay));

                    await Task.Delay(delay, _stop.Token);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                // Stopped while waiting to reconnect.
            }
            catch (Exception exception)
            {
                finalDetail = "The connection code failed: " + exception;
                Publish(NetworkEvent.Problem(finalDetail));
            }
            finally
            {
                Publish(NetworkEvent.StateChanged(ConnectionState.Disconnected, finalDetail, finalCause));
            }
        }

        // One attempt: connect, then run until the connection ends.
        private async Task<SessionResult> RunSessionAsync()
        {
            using (var socket = new ClientWebSocket())
            {
                try
                {
                    // Aborting is used to give up, because not every runtime honours the token here.
                    Task connecting = socket.ConnectAsync(_address, CancellationToken.None);
                    if (!await CompletesWithinAsync(connecting, _settings.ConnectTimeout, _stop.Token))
                    {
                        socket.Abort();
                        Observe(connecting);
                        return new SessionResult("Connecting timed out.");
                    }

                    await connecting;
                }
                catch (Exception exception)
                {
                    return new SessionResult("Could not connect: " + exception.Message);
                }

                var session = new Session(socket);

                // Queued before the heartbeat starts, so it is the first message. The state becomes
                // Connected, and Send starts working, when the server answers "auth_ok".
                session.Enqueue(ProtocolCodec.Encode(
                    MessageTypes.Auth, "a1",
                    new AuthPayload { Token = _token, ProtocolVersion = ProtocolInfo.Version }));

                using (var loops = new CancellationTokenSource())
                using (var stopSignal = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    // Each loop returns why it ended, or null when it was told to end.
                    Task<string> receiving = ReceiveLoopAsync(session);
                    Task<string> sending = SendLoopAsync(session, loops.Token);
                    Task<string> heartbeat = HeartbeatLoopAsync(session, loops.Token);
                    Task stopped = Task.Delay(Timeout.Infinite, stopSignal.Token);

                    Task first = await Task.WhenAny(receiving, sending, heartbeat, stopped);

                    bool leaving = first == stopped;
                    _session = null;
                    loops.Cancel();
                    // Ends the "stopped" task, so that nothing is left waiting after this session.
                    stopSignal.Cancel();

                    string reason = leaving ? "Stopped." : await (Task<string>)first;

                    // Close properly when we are leaving, or when the server asked to close.
                    if (leaving || session.ServerAskedToClose)
                    {
                        await CloseAsync(session, sending, receiving);
                    }

                    // Ends any pending receive or send, so that the loops finish.
                    socket.Abort();
                    await Task.WhenAll(receiving, sending, heartbeat);

                    // The receive loop may have accepted "auth_ok" after the first reset above.
                    _session = null;

                    // Read only now: the close code may have arrived after another loop had failed.
                    return new SessionResult(
                        reason ?? "The connection ended.", session.Authenticated, session.Cause);
                }
            }
        }

        private async Task CloseAsync(Session session, Task sending, Task receiving)
        {
            // A WebSocket allows one send at a time, so the send loop has to finish first.
            if (!await CompletesWithinAsync(sending, _settings.CloseTimeout, CancellationToken.None)) return;

            WebSocketState state = session.Socket.State;
            if (state != WebSocketState.Open && state != WebSocketState.CloseReceived) return;

            try
            {
                Task closing = session.Socket.CloseOutputAsync(
                    WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
                if (!await CompletesWithinAsync(closing, _settings.CloseTimeout, CancellationToken.None))
                {
                    Observe(closing);
                    return;
                }

                await closing;
                await CompletesWithinAsync(receiving, _settings.CloseTimeout, CancellationToken.None);
            }
            catch (Exception exception)
            {
                Publish(NetworkEvent.Problem("Closing failed: " + exception.Message));
            }
        }

        private async Task<string> ReceiveLoopAsync(Session session)
        {
            var buffer = new byte[4096];
            try
            {
                using (var message = new MemoryStream())
                {
                    while (true)
                    {
                        WebSocketReceiveResult result = await session.Socket.ReceiveAsync(
                            new ArraySegment<byte>(buffer), CancellationToken.None);

                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            session.ServerAskedToClose = true;
                            DisconnectCause cause = CauseOf((int?)result.CloseStatus);
                            // A message before the close can have said more than the code does.
                            if (session.Cause == DisconnectCause.Other) session.Cause = cause;
                            return $"The server closed the connection ({(int?)result.CloseStatus} " +
                                   $"{result.CloseStatusDescription}).";
                        }

                        if (result.MessageType != WebSocketMessageType.Text)
                            return "The server sent a binary message.";

                        if (message.Length + result.Count > _settings.MaxMessageBytes)
                            return "The server sent a message that is too big.";

                        message.Write(buffer, 0, result.Count);
                        if (!result.EndOfMessage) continue;

                        string text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                        message.SetLength(0);
                        Handle(session, text);
                    }
                }
            }
            catch (Exception exception)
            {
                return "Receiving failed: " + exception.Message;
            }
        }

        private void Handle(Session session, string text)
        {
            session.MarkReceived();

            if (!ProtocolCodec.TryDecode(text, out MessageEnvelope envelope, out string error))
            {
                Publish(NetworkEvent.Problem("Unreadable message from the server. " + error));
                return;
            }

            // Latency is measured here, so that the frame rate does not add to it.
            if (envelope.Type == MessageTypes.Pong && envelope.Id != null
                && session.PendingPings.TryRemove(envelope.Id, out long sentAt))
            {
                Publish(NetworkEvent.Latency((int)(session.ElapsedMs - sentAt)));
                return;
            }

            if (envelope.Type == MessageTypes.AuthOk && !session.Authenticated)
            {
                session.Authenticated = true;
                _session = session;
                // Published before the message, so its handlers already see a connected client.
                Publish(NetworkEvent.StateChanged(ConnectionState.Connected));
            }
            else if (envelope.Type == MessageTypes.AuthFailed)
            {
                // Final even if the close that follows never arrives.
                session.Cause = DisconnectCause.LoginRejected;
            }
            else if (envelope.Type == MessageTypes.Error && !session.Authenticated
                && ProtocolCodec.TryReadPayload(envelope, out ErrorPayload refusal)
                && refusal.Code == ErrorCodes.VersionMismatch)
            {
                // Final too. Only the server's number tells which side is the old one.
                session.Cause = refusal.ServerVersion < ProtocolInfo.Version
                    ? DisconnectCause.ServerOutdated
                    : DisconnectCause.ClientOutdated;
            }

            Publish(NetworkEvent.Received(envelope));
        }

        private static DisconnectCause CauseOf(int? closeCode)
        {
            switch (closeCode)
            {
                case SocketCloseCodes.Replaced: return DisconnectCause.Replaced;
                case SocketCloseCodes.AuthFailed: return DisconnectCause.LoginRejected;
                case SocketCloseCodes.SessionEnded: return DisconnectCause.SessionEnded;
                case SocketCloseCodes.VersionMismatch: return DisconnectCause.ClientOutdated;
                default: return DisconnectCause.Other;
            }
        }

        private async Task<string> SendLoopAsync(Session session, CancellationToken end)
        {
            try
            {
                while (true)
                {
                    await session.Waiting.WaitAsync(end);
                    if (!session.Outbox.TryDequeue(out string message)) continue;

                    var bytes = new ArraySegment<byte>(Encoding.UTF8.GetBytes(message));
                    Task send = session.Socket.SendAsync(
                        bytes, WebSocketMessageType.Text, true, CancellationToken.None);

                    if (!await CompletesWithinAsync(send, _settings.SendTimeout, CancellationToken.None))
                    {
                        Observe(send);
                        return "Sending timed out.";
                    }

                    await send;
                }
            }
            catch (OperationCanceledException) when (end.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception exception)
            {
                return "Sending failed: " + exception.Message;
            }
        }

        // Runs in the background, so a slow or paused main thread cannot stop the heartbeat.
        private async Task<string> HeartbeatLoopAsync(Session session, CancellationToken end)
        {
            TimeSpan step = TimeSpan.FromMilliseconds(
                Math.Min(250, _settings.PingInterval.TotalMilliseconds));
            long nextPingAt = 0;
            int pingNumber = 0;

            try
            {
                while (true)
                {
                    if (session.SilentForMs > _settings.ReceiveTimeout.TotalMilliseconds)
                        return "The server stopped replying.";

                    long now = session.ElapsedMs;
                    if (now >= nextPingAt)
                    {
                        // The "p" keeps these ids apart from the ids of other requests.
                        string id = "p" + ++pingNumber;
                        session.PendingPings[id] = now;
                        session.Enqueue(ProtocolCodec.Encode(MessageTypes.Ping, id));
                        nextPingAt = now + (long)_settings.PingInterval.TotalMilliseconds;
                    }

                    await Task.Delay(step, end);
                }
            }
            catch (OperationCanceledException) when (end.IsCancellationRequested)
            {
                return null;
            }
        }

        private void Publish(NetworkEvent networkEvent) => Events.Enqueue(networkEvent);

        private static async Task<bool> CompletesWithinAsync(Task task, TimeSpan limit, CancellationToken stop)
        {
            using (var timer = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                Task first = await Task.WhenAny(task, Task.Delay(limit, timer.Token));
                timer.Cancel();
                return first == task;
            }
        }

        // Reads the error of an abandoned task, so that it is not reported as unobserved.
        private static void Observe(Task task) =>
            task.ContinueWith(failed => { _ = failed.Exception; }, TaskContinuationOptions.OnlyOnFaulted);

        private readonly struct SessionResult
        {
            public SessionResult(
                string reason, bool authenticated = false, DisconnectCause cause = DisconnectCause.Other)
            {
                Reason = reason;
                Authenticated = authenticated;
                Cause = cause;
            }

            public string Reason { get; }

            public bool Authenticated { get; }

            public DisconnectCause Cause { get; }
        }

        // The state of one connected socket. It is thrown away on disconnect.
        private sealed class Session
        {
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private long _lastReceivedMs;
            private volatile bool _authenticated;
            private volatile DisconnectCause _cause;
            private volatile bool _serverAskedToClose;

            public Session(ClientWebSocket socket)
            {
                Socket = socket;
            }

            public ClientWebSocket Socket { get; }

            public ConcurrentQueue<string> Outbox { get; } = new ConcurrentQueue<string>();

            // Counts the queued messages. It needs no disposal, as its wait handle is never used.
            public SemaphoreSlim Waiting { get; } = new SemaphoreSlim(0);

            /// <summary>Send time of each unanswered ping.</summary>
            public ConcurrentDictionary<string, long> PendingPings { get; } =
                new ConcurrentDictionary<string, long>();

            public long ElapsedMs => _clock.ElapsedMilliseconds;

            public long SilentForMs => ElapsedMs - Interlocked.Read(ref _lastReceivedMs);

            public bool Authenticated
            {
                get => _authenticated;
                set => _authenticated = value;
            }

            public DisconnectCause Cause
            {
                get => _cause;
                set => _cause = value;
            }

            public bool ServerAskedToClose
            {
                get => _serverAskedToClose;
                set => _serverAskedToClose = value;
            }

            public void MarkReceived()
            {
                Interlocked.Exchange(ref _lastReceivedMs, ElapsedMs);
            }

            public void Enqueue(string message)
            {
                Outbox.Enqueue(message);
                Waiting.Release();
            }
        }
    }
}
