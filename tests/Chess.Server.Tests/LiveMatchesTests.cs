using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Data;
using Chess.Server.Matchmaking;
using ChessClient.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>"live_matches_request": the best matches being played, and what the menu shows.</summary>
public class LiveMatchesTests
{
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private sealed class FirstIsWhite : IMatchRandom
    {
        public bool FirstPlayerIsWhite() => true;
    }

    [Fact]
    public async Task WithoutMatches_TheListIsEmpty()
    {
        await using RunningServer server = await StartAsync(new FakeTime());
        using ClientWebSocket viewer = await server.ConnectAuthenticatedAsync();

        Assert.Empty(await AskAsync(viewer));
    }

    [Fact]
    public async Task AMatch_IsShownToAnybody_WithItsPlayersAndMoveNumber()
    {
        var time = new FakeTime();
        await using RunningServer server = await StartAsync(time);
        using ClientWebSocket viewer = await server.ConnectAuthenticatedAsync();
        await using Pair pair = await PairAsync(server, "Anna", 1250, "Bob", 1190);

        LiveMatchPayload match = Assert.Single(await AskAsync(viewer));
        Assert.Equal(
            (pair.MatchId, "Anna", 1250, "Bob", 1190, 1),
            (match.MatchId, match.WhiteName, match.WhiteElo, match.BlackName, match.BlackElo, match.MoveNumber));

        // Move 2 starts when Black has moved. The players may ask too.
        await MoveAsync(pair, pair.White, "e2", "e4");
        time.Advance(OneSecond);
        Assert.Equal(1, Assert.Single(await AskAsync(viewer)).MoveNumber);
        await MoveAsync(pair, pair.Black, "e7", "e5");
        time.Advance(OneSecond);
        Assert.Equal(2, Assert.Single(await AskAsync(pair.White)).MoveNumber);
    }

    [Fact]
    public async Task TheBestFive_AreInTheList_TheNewestFirstIfTheyAreEqual()
    {
        await using RunningServer server = await StartAsync(new FakeTime());
        using ClientWebSocket viewer = await server.ConnectAuthenticatedAsync();
        // The average counts, not the best player.
        await using Pair weakest = await PairAsync(server, "A1", 1500, "A2", 800);
        await using Pair older = await PairAsync(server, "B1", 1200, "B2", 1200);
        await using Pair best = await PairAsync(server, "C1", 1300, "C2", 1301);
        await using Pair newer = await PairAsync(server, "D1", 1190, "D2", 1210);
        await using Pair second = await PairAsync(server, "E1", 1300, "E2", 1300);
        await using Pair fifth = await PairAsync(server, "F1", 1151, "F2", 1150);

        Assert.Equal(new[] { "C1", "E1", "D1", "B1", "F1" }, (await AskAsync(viewer)).Select(match => match.WhiteName));
    }

    [Fact]
    public async Task AMatch_StaysWhileAPlayerIsAway_AndLeavesWhenItEnds()
    {
        var time = new FakeTime();
        await using RunningServer server = await StartAsync(time);
        using ClientWebSocket viewer = await server.ConnectAuthenticatedAsync();
        await using Pair pair = await PairAsync(server, "Anna", 1250, "Bob", 1190);

        pair.Black.Abort();
        await ReadUntilAsync(pair.White, MessageTypes.OpponentDisconnected);
        time.Advance(OneSecond);
        Assert.Single(await AskAsync(viewer));

        await pair.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, null, new MatchActionPayload { MatchId = pair.MatchId }));
        await ReadUntilAsync(pair.White, MessageTypes.GameOver);
        time.Advance(OneSecond);
        Assert.Empty(await AskAsync(viewer));
    }

    [Fact]
    public async Task TheList_IsMadeAtMostOnceASecond()
    {
        var time = new FakeTime();
        await using RunningServer server = await StartAsync(time);
        using ClientWebSocket viewer = await server.ConnectAuthenticatedAsync();
        Assert.Empty(await AskAsync(viewer));
        await using Pair pair = await PairAsync(server, "Anna", 1250, "Bob", 1190);

        time.Advance(OneSecond - TimeSpan.FromMilliseconds(1));
        Assert.Empty(await AskAsync(viewer));
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Single(await AskAsync(viewer));
    }

    [Fact]
    public async Task WhileTheMatchmakerIsBusy_OnlyOneWaits_AndTheOthersGetTheOldList()
    {
        var time = new FakeTime();
        await using RunningServer server = await StartAsync(time);
        await using Pair pair = await PairAsync(server, "Anna", 1250, "Bob", 1190);
        var list = new LiveMatchList(server.Matchmaker, time);
        LiveMatchesPayload old = list.Read();
        Assert.Single(old.Matches);
        time.Advance(OneSecond);

        // This handler runs with the matchmaker's lock held, like the saving of a match.
        using var busy = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        server.Matchmaker.ResultDecided += _ =>
        {
            busy.Set();
            release.Wait(TimeSpan.FromSeconds(20));
        };
        try
        {
            await pair.White.SendTextAsync(ProtocolCodec.Encode(
                MessageTypes.Resign, null, new MatchActionPayload { MatchId = pair.MatchId }));
            Assert.True(await Task.Run(() => busy.Wait(TimeSpan.FromSeconds(10))));

            Task<LiveMatchesPayload>[] readers = { Task.Run(list.Read), Task.Run(list.Read) };
            Task<LiveMatchesPayload> first = await Task.WhenAny(readers).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Same(old, await first);
            Task<LiveMatchesPayload> waiting = readers.Single(reader => reader != first);
            Assert.False(waiting.IsCompleted);

            release.Set();
            Assert.Empty((await waiting.WaitAsync(TimeSpan.FromSeconds(10))).Matches);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task NoEmailIsSent()
    {
        await using RunningServer server = await StartAsync(new FakeTime());
        using ClientWebSocket viewer = await server.ConnectAuthenticatedAsync();
        await using Pair pair = await PairAsync(server, "Anna", 1250, "Bob", 1190);

        await viewer.SendTextAsync(ProtocolCodec.Encode(MessageTypes.LiveMatchesRequest));
        string text = ProtocolCodec.Encode(await ReadUntilAsync(viewer, MessageTypes.LiveMatches));

        Assert.Contains("Anna", text);
        Assert.DoesNotContain("@", text);
    }

    [Fact]
    public async Task WithoutALogin_TheListIsRefused()
    {
        await using RunningServer server = await StartAsync(new FakeTime());
        using ClientWebSocket stranger = await server.ConnectAsync();

        await stranger.SendTextAsync(ProtocolCodec.Encode(MessageTypes.LiveMatchesRequest));

        MessageEnvelope reply = await ReadUntilAsync(stranger, MessageTypes.Error);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out ErrorPayload error));
        Assert.Equal(ErrorCodes.NotAuthenticated, error.Code);
    }

    [Fact]
    public void Texts_SayWhyThereAreNoRows()
    {
        var none = new LiveMatchesPayload { Matches = Array.Empty<LiveMatchPayload>() };
        var one = new LiveMatchesPayload { Matches = new[] { new LiveMatchPayload() } };

        Assert.Equal(LiveMatchesTexts.NotLoggedIn, LiveMatchesTexts.Message(false, false, QueryState.Failed, null));
        Assert.Equal(LiveMatchesTexts.NotConnected, LiveMatchesTexts.Message(true, false, QueryState.Failed, null));
        // An old list is not shown: its matches may be over.
        Assert.Equal(LiveMatchesTexts.NotConnected, LiveMatchesTexts.Message(true, false, QueryState.Loaded, one));
        Assert.Equal(LiveMatchesTexts.Loading, LiveMatchesTexts.Message(true, true, QueryState.Loading, null));
        Assert.Equal(LiveMatchesTexts.Failed, LiveMatchesTexts.Message(true, true, QueryState.Failed, null));
        Assert.Equal(LiveMatchesTexts.Empty, LiveMatchesTexts.Message(true, true, QueryState.Loaded, none));
        Assert.Null(LiveMatchesTexts.Message(true, true, QueryState.Loaded, one));
    }

    [Fact]
    public void ARow_HasThePlayersAndTheMove()
    {
        var match = new LiveMatchPayload
        {
            WhiteName = "Anna", WhiteElo = 1250, BlackName = "Bob", BlackElo = 1190, MoveNumber = 14
        };

        Assert.Equal("Anna (1250) vs Bob (1190)", LiveMatchesTexts.Players(match));
        Assert.Equal("Move 14", LiveMatchesTexts.Move(match));
    }

    private sealed record Pair(ClientWebSocket White, ClientWebSocket Black, string MatchId) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            White.Dispose();
            Black.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private static Task<RunningServer> StartAsync(FakeTime time) => RunningServer.StartAsync(configureServices: services =>
    {
        services.AddSingleton<IMatchRandom>(new FirstIsWhite());
        services.AddSingleton<TimeProvider>(time);
    });

    private static async Task<Pair> PairAsync(
        RunningServer server, string white, int whiteElo, string black, int blackElo)
    {
        ClientWebSocket first = await ConnectAsync(server, white, whiteElo);
        ClientWebSocket second = await ConnectAsync(server, black, blackElo);
        await first.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        await ReadUntilAsync(first, MessageTypes.QueueStatus);
        await second.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        await ReadUntilAsync(first, MessageTypes.MatchState);
        MessageEnvelope state = await ReadUntilAsync(second, MessageTypes.MatchState);
        Assert.True(ProtocolCodec.TryReadPayload(state, out MatchStatePayload match));
        return new Pair(first, second, match.MatchId);
    }

    private static async Task<ClientWebSocket> ConnectAsync(RunningServer server, string name, int elo)
    {
        string token = await server.CreateSessionAsync(name);
        await server.QueryAsync(async db =>
        {
            User user = await db.Users.SingleAsync(u => u.Username == name);
            user.Elo = elo;
            return await db.SaveChangesAsync();
        });
        return await server.ConnectAuthenticatedAsync(token);
    }

    private static async Task MoveAsync(Pair pair, ClientWebSocket player, string from, string to)
    {
        await player.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Move, null, new MovePayload { MatchId = pair.MatchId, From = from, To = to }));
        await ReadUntilAsync(player, MessageTypes.MoveApplied);
    }

    private static async Task<LiveMatchPayload[]> AskAsync(ClientWebSocket client)
    {
        string id = Guid.NewGuid().ToString("N");
        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.LiveMatchesRequest, id));
        MessageEnvelope reply = await ReadUntilAsync(client, MessageTypes.LiveMatches);
        Assert.Equal(id, reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out LiveMatchesPayload live));
        return live.Matches;
    }

    private static async Task<MessageEnvelope> ReadUntilAsync(ClientWebSocket client, string type)
    {
        while (true)
        {
            MessageEnvelope message = await client.ReceiveMessageAsync();
            if (message.Type == type) return message;
        }
    }
}
