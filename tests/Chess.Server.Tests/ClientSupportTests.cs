using System.Net;
using System.Net.Sockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using ChessClient.Net;

namespace Chess.Server.Tests;

/// <summary>The client's reconnect delays and message handlers.</summary>
public class ClientSupportTests
{
    [Fact]
    public void Backoff_DoublesUpToTheLimitAndStartsOverAfterReset()
    {
        // 0.5 is the middle of the random range, which means no variation.
        var backoff = new ReconnectBackoff(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), () => 0.5);

        foreach (int seconds in new[] { 1, 2, 4, 8, 16, 30, 30 })
        {
            Assert.Equal(seconds, backoff.NextDelay().TotalSeconds, 3);
        }

        backoff.Reset();
        Assert.Equal(1, backoff.NextDelay().TotalSeconds, 3);
    }

    [Theory]
    [InlineData(0.0, 0.8)]
    [InlineData(1.0, 1.2)]
    public void Backoff_VariesTheDelayByUpToTwentyPercent(double random, double expectedSeconds)
    {
        var backoff = new ReconnectBackoff(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), () => random);

        Assert.Equal(expectedSeconds, backoff.NextDelay().TotalSeconds, 3);
    }

    [Theory]
    [InlineData(0.0, 1.6)]
    [InlineData(0.5, 2.0)]
    [InlineData(1.0, 2.4)]
    public void Vary_ChangesAFixedDelayByUpToTwentyPercent(double random, double expectedSeconds) =>
        Assert.Equal(expectedSeconds, ReconnectBackoff.Vary(TimeSpan.FromSeconds(2), random).TotalSeconds, 3);

    [Fact]
    public async Task KeepReconnecting_RetriesWithoutALimit_UntilItIsTurnedOff()
    {
        // Accepts each connection and closes it at once, so every attempt fails quickly.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Task accepting = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using TcpClient client = await listener.AcceptTcpClientAsync();
                }
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
            {
                // The listener was stopped.
            }
        });

        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var connection = new ServerConnection(new Uri($"ws://127.0.0.1:{port}/ws"), new ConnectionSettings
        {
            MaxReconnectAttempts = 1,
            MatchReconnectDelay = TimeSpan.FromMilliseconds(20)
        }, "token") { KeepReconnecting = true };
        var states = new List<NetworkEvent>();
        try
        {
            connection.Start();
            await WaitForAsync(connection, states,
                () => states.Count(e => e.State == ConnectionState.WaitingToReconnect) >= 5);
            Assert.DoesNotContain(states, e => e.State == ConnectionState.Disconnected);
            NetworkEvent waiting = states.Last(e => e.State == ConnectionState.WaitingToReconnect);
            Assert.Contains("no limit", waiting.Detail);
            Assert.Equal(states.Count(e => e.State == ConnectionState.WaitingToReconnect), waiting.Retry);
            Assert.InRange(waiting.RetryDelay.TotalMilliseconds, 16, 24);

            // Without a match, the retries already made are over the limit.
            connection.KeepReconnecting = false;
            await WaitForAsync(connection, states, () => states.Any(e => e.State == ConnectionState.Disconnected));

            NetworkEvent last = states.Last();
            Assert.Equal(ConnectionState.Disconnected, last.State);
            Assert.Contains("Gave up", last.Detail);
            Assert.Equal(DisconnectCause.Other, last.Cause);
        }
        finally
        {
            await connection.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
            listener.Stop();
            await accepting;
        }
    }

    // Collects the state changes of the connection until the condition holds.
    private static async Task WaitForAsync(ServerConnection connection, List<NetworkEvent> states, Func<bool> condition)
    {
        using var timeout = TestClient.Timeout();
        while (true)
        {
            while (connection.Events.TryDequeue(out NetworkEvent? next))
            {
                if (next.Kind == NetworkEventKind.StateChanged) states.Add(next);
            }

            if (condition()) return;
            await Task.Delay(10, timeout.Token);
        }
    }

    [Fact]
    public void Router_PassesTheTypedPayloadUntilUnsubscribed()
    {
        var problems = new List<string>();
        var received = new List<string>();
        var router = new MessageRouter(problems.Add);
        IDisposable subscription = router.On<DrawDeclinedPayload>(
            MessageTypes.DrawDeclined, (payload, envelope) => received.Add(envelope.Id + ":" + payload.MatchId));

        router.Dispatch(Declined("1", "a"));
        subscription.Dispose();
        router.Dispatch(Declined("2", "b"));

        Assert.Equal(new[] { "1:a" }, received);
        Assert.Single(problems); // The second message had no handler.
    }

    [Fact]
    public void Router_ReportsABadPayloadWithoutCallingTheHandler()
    {
        var problems = new List<string>();
        var router = new MessageRouter(problems.Add);
        bool called = false;
        router.On<DrawDeclinedPayload>(MessageTypes.DrawDeclined, (_, _) => called = true);

        router.Dispatch(new MessageEnvelope(MessageTypes.DrawDeclined));

        Assert.False(called);
        Assert.Single(problems);
    }

    [Fact]
    public void Router_AFailingHandlerDoesNotStopTheOthers()
    {
        var problems = new List<string>();
        var router = new MessageRouter(problems.Add);
        int calls = 0;
        router.On(MessageTypes.Error, _ => throw new InvalidOperationException("broken"));
        router.On(MessageTypes.Error, _ => calls++);

        router.Dispatch(new MessageEnvelope(MessageTypes.Error));

        Assert.Equal(1, calls);
        Assert.Contains("broken", Assert.Single(problems));
    }

    private static MessageEnvelope Declined(string id, string matchId)
    {
        string json = ProtocolCodec.Encode(MessageTypes.DrawDeclined, id, new DrawDeclinedPayload { MatchId = matchId });
        Assert.True(ProtocolCodec.TryDecode(json, out MessageEnvelope envelope, out _));
        return envelope;
    }
}
