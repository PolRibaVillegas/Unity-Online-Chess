using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>The shortest time between the starts of two matches of one account, with fake time.</summary>
public class MatchPauseTests
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(10);

    private readonly FakeTime _time = new();

    [Fact]
    public async Task PlayersWhoJustPlayed_SearchUntilThePauseEnds()
    {
        await using RunningServer server = await StartAsync();
        using var a = await ConnectAsync(server, "A");
        using var b = await ConnectAsync(server, "B");
        await PlayAndResignAsync(a, b);
        Advance(server, TimeSpan.FromSeconds(4));

        await JoinAsync(a);
        await JoinAsync(b);
        Assert.Equal(2, server.Queue.Count);
        Advance(server, TimeSpan.FromSeconds(5.9));
        Assert.Equal(0, server.Matchmaker.ActiveMatchCount);

        Advance(server, TimeSpan.FromSeconds(0.1));

        Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
        Assert.Equal(0, server.Queue.Count);
        await ReadMatchAsync(a);
        await ReadMatchAsync(b);
    }

    [Fact]
    public async Task AfterALongerGame_ThereIsNoWait()
    {
        await using RunningServer server = await StartAsync();
        using var a = await ConnectAsync(server, "A");
        using var b = await ConnectAsync(server, "B");
        string matchId = await StartMatchAsync(a, b);
        Advance(server, Pause);
        await ResignAsync(matchId, a, b);

        await JoinAsync(a);
        await JoinAsync(b);

        Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task OthersArePairedMeanwhile_AndTheWaitingPlayerKeepsTheirPlace()
    {
        await using RunningServer server = await StartAsync();
        using var a = await ConnectAsync(server, "A");
        using var b = await ConnectAsync(server, "B");
        using var c = await ConnectAsync(server, "C");
        using var d = await ConnectAsync(server, "D");
        using var e = await ConnectAsync(server, "E");
        await PlayAndResignAsync(a, b);

        await JoinAsync(a);
        await JoinAsync(c);
        Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
        await JoinAsync(d);

        Assert.Equal("D", (await ReadMatchAsync(c)).OpponentName);
        Assert.Equal("C", (await ReadMatchAsync(d)).OpponentName);
        await JoinAsync(e);
        Assert.Equal(2, server.Queue.Count);

        Advance(server, Pause);
        Assert.Equal("E", (await ReadMatchAsync(a)).OpponentName);
        Assert.Equal("A", (await ReadMatchAsync(e)).OpponentName);
    }

    [Fact]
    public async Task ReconnectingDoesNotSkipThePause()
    {
        await using RunningServer server = await StartAsync();
        using var a = await ConnectAsync(server, "A");
        using var b = await ConnectAsync(server, "B");
        using var c = await ConnectAsync(server, "C");
        await PlayAndResignAsync(a, b);

        using var again = await ConnectAsync(server, "A");
        await JoinAsync(c);
        await JoinAsync(again, skipMissedResult: true);
        Assert.Equal(0, server.Matchmaker.ActiveMatchCount);

        Advance(server, Pause);
        Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task CancellingDuringThePause_StartsNoMatch()
    {
        await using RunningServer server = await StartAsync();
        using var a = await ConnectAsync(server, "A");
        using var b = await ConnectAsync(server, "B");
        await PlayAndResignAsync(a, b);
        await JoinAsync(a);
        await JoinAsync(b);

        await a.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueLeave, "l"));
        Assert.Equal(MessageTypes.QueueStatus, (await a.ReceiveMessageAsync()).Type);
        Advance(server, Pause);

        Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
        Assert.Equal(1, server.Queue.Count);
        await JoinAsync(a);
        Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task PausesThatEndAtDifferentTimes_PairWhenTheSecondEnds()
    {
        await using RunningServer server = await StartAsync();
        using var a = await ConnectAsync(server, "A");
        using var b = await ConnectAsync(server, "B");
        using var c = await ConnectAsync(server, "C");
        using var d = await ConnectAsync(server, "D");
        await PlayAndResignAsync(a, b);
        Advance(server, TimeSpan.FromSeconds(5));
        await PlayAndResignAsync(c, d);
        await JoinAsync(a);
        await JoinAsync(c);

        Advance(server, TimeSpan.FromSeconds(9));
        Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
        Advance(server, TimeSpan.FromSeconds(1));

        Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
    }

    /// <summary>
    /// The pause can end while the server is pairing. Each round makes it end one reading of the time
    /// later, so that some round hits every moment of the pairing.
    /// </summary>
    [Fact]
    public async Task PauseThatEndsDuringThePairing_LeavesNobodyWaiting()
    {
        await using RunningServer server = await StartAsync();
        using var a = await ConnectAsync(server, "A");
        using var b = await ConnectAsync(server, "B");
        for (int round = 0; round < 40; round++)
        {
            string matchId = await StartMatchAsync(a, b);
            await ResignAsync(matchId, a, b);
            await JoinAsync(a);
            _time.AdvanceWithoutTimers(Pause - TimeSpan.FromTicks(round));

            _time.StepPerReading = TimeSpan.FromTicks(1);
            await JoinAsync(b);
            WaitForServer(server);
            _time.StepPerReading = TimeSpan.Zero;
            Advance(server, TimeSpan.FromSeconds(1));

            Assert.True(server.Matchmaker.ActiveMatchCount == 1, $"Nobody was paired in round {round}.");
            await ReadMatchAsync(a);
            await ResignAsync((await ReadMatchAsync(b)).MatchId, a, b);
            Advance(server, Pause);
        }
    }

    private Task<RunningServer> StartAsync() => RunningServer.StartAsync(
        configureServices: services => services.AddSingleton<TimeProvider>(_time),
        settings: new[]
        {
            "Matchmaking:TimeBetweenMatches=" + Pause,
            // This limit uses the real time, in which these tests send many messages at once.
            "WebSocket:MessageBurst=1000"
        });

    // The reply to a join is sent before the server looks for a pair. Reading the count waits for its lock,
    // so the pairing and its timer are done when this returns.
    private static void WaitForServer(RunningServer server) => _ = server.Matchmaker.ActiveMatchCount;

    private void Advance(RunningServer server, TimeSpan time)
    {
        WaitForServer(server);
        _time.Advance(time);
    }

    private static async Task<ClientWebSocket> ConnectAsync(RunningServer server, string name) =>
        await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Player" + name));

    private static async Task JoinAsync(ClientWebSocket client, bool skipMissedResult = false)
    {
        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin, "j"));
        MessageEnvelope reply = await client.ReceiveMessageAsync();
        if (skipMissedResult && reply.Type == MessageTypes.GameOver) reply = await client.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.QueueStatus, reply.Type);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out QueueStatusPayload status));
        Assert.True(status.Searching);
    }

    private static async Task<MatchFoundPayload> ReadMatchAsync(ClientWebSocket client)
    {
        MessageEnvelope found = await client.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.MatchFound, found.Type);
        Assert.Equal(MessageTypes.MatchState, (await client.ReceiveMessageAsync()).Type);
        Assert.True(ProtocolCodec.TryReadPayload(found, out MatchFoundPayload payload));
        payload.OpponentName = payload.OpponentName.Replace("Player", "");
        return payload;
    }

    private static async Task<string> StartMatchAsync(ClientWebSocket a, ClientWebSocket b)
    {
        await JoinAsync(a);
        await JoinAsync(b);
        await ReadMatchAsync(a);
        return (await ReadMatchAsync(b)).MatchId;
    }

    private static async Task PlayAndResignAsync(ClientWebSocket a, ClientWebSocket b) =>
        await ResignAsync(await StartMatchAsync(a, b), a, b);

    private static async Task ResignAsync(string matchId, ClientWebSocket a, ClientWebSocket b)
    {
        await a.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Resign, "r", new MatchActionPayload { MatchId = matchId }));
        Assert.Equal(MessageTypes.GameOver, (await a.ReceiveMessageAsync()).Type);
        Assert.Equal(MessageTypes.GameOver, (await b.ReceiveMessageAsync()).Type);
    }
}
