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

    [Fact]
    public void Router_PassesTheTypedPayloadUntilUnsubscribed()
    {
        var problems = new List<string>();
        var received = new List<string>();
        var router = new MessageRouter(problems.Add);
        IDisposable subscription = router.On<EchoPayload>(
            MessageTypes.EchoReply, (payload, envelope) => received.Add(envelope.Id + ":" + payload.Text));

        router.Dispatch(EchoReply("1", "a"));
        subscription.Dispose();
        router.Dispatch(EchoReply("2", "b"));

        Assert.Equal(new[] { "1:a" }, received);
        Assert.Single(problems); // The second message had no handler.
    }

    [Fact]
    public void Router_ReportsABadPayloadWithoutCallingTheHandler()
    {
        var problems = new List<string>();
        var router = new MessageRouter(problems.Add);
        bool called = false;
        router.On<EchoPayload>(MessageTypes.EchoReply, (_, _) => called = true);

        router.Dispatch(new MessageEnvelope(MessageTypes.EchoReply));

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

    private static MessageEnvelope EchoReply(string id, string text)
    {
        string json = ProtocolCodec.Encode(MessageTypes.EchoReply, id, new EchoPayload { Text = text });
        Assert.True(ProtocolCodec.TryDecode(json, out MessageEnvelope envelope, out _));
        return envelope;
    }
}
