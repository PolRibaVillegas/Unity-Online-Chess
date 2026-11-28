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

namespace ChessClient.Net
{
    /// <summary>
    /// Keeps a WebSocket connection to the server: connects, sends the heartbeat and
    /// reconnects until stopped or out of retries. It runs on background threads and uses no Unity API.
    /// Everything it has to report goes into <see cref="Events"/>.
    /// </summary>
    public sealed class ServerConnection
    {
        private readonly Uri _address;
        private readonly ConnectionSettings _settings;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();

        private volatile Session _session;
        private Task _run;

        public ServerConnection(Uri address, ConnectionSettings settings)
        {
            _address = address ?? throw new ArgumentNullException(nameof(address));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        /// <summary>Filled by the background threads. The owner empties it.</summary>
        public ConcurrentQueue<NetworkEvent> Events { get; } = new ConcurrentQueue<NetworkEvent>();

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
        /// Queues a message. Returns false while not connected: nothing is kept for later,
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
            string finalDetail = null;
            int retries = 0;
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    Publish(NetworkEvent.StateChanged(ConnectionState.Connecting));

                    SessionResult result = await RunSessionAsync();
                    if (_stop.IsCancellationRequested) break;

                    // Only a connection that delivered something counts as a success.
                    if (result.ReceivedAnything)
                    {
                        backoff.Reset();
                        retries = 0;
                    }

                    if (retries >= _settings.MaxReconnectAttempts)
                    {
                        finalDetail = $"{result.Reason} Gave up after {retries} retries.";
                        break;
                    }

                    retries++;
                    TimeSpan delay = backoff.NextDelay();
                    Publish(NetworkEvent.StateChanged(ConnectionState.WaitingToReconnect,
                        $"{result.Reason} Retry {retries} of {_settings.MaxReconnectAttempts} " +
                        $"in {delay.TotalSeconds:0.0} s."));

                    // Phase 4 must not reconnect after the server replaces this login with a newer one.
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
                Publish(NetworkEvent.StateChanged(ConnectionState.Disconnected, finalDetail));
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
                        return new SessionResult("Connecting timed out.", false);
                    }

                    await connecting;
                }
                catch (Exception exception)
                {
                    return new SessionResult("Could not connect: " + exception.Message, false);
                }

                var session = new Session(socket);
                _session = session;
                Publish(NetworkEvent.StateChanged(ConnectionState.Connected));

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

                    return new SessionResult(reason ?? "The connection ended.", session.ReceivedAnything);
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

            Publish(NetworkEvent.Received(envelope));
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
            public SessionResult(string reason, bool receivedAnything)
            {
                Reason = reason;
                ReceivedAnything = receivedAnything;
            }

            public string Reason { get; }

            public bool ReceivedAnything { get; }
        }

        // The state of one connected socket. It is thrown away on disconnect.
        private sealed class Session
        {
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private long _lastReceivedMs;
            private volatile bool _receivedAnything;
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

            public bool ReceivedAnything => _receivedAnything;

            public bool ServerAskedToClose
            {
                get => _serverAskedToClose;
                set => _serverAskedToClose = value;
            }

            public void MarkReceived()
            {
                Interlocked.Exchange(ref _lastReceivedMs, ElapsedMs);
                _receivedAnything = true;
            }

            public void Enqueue(string message)
            {
                Outbox.Enqueue(message);
                Waiting.Release();
            }
        }
    }
}
