using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace Chess.Server.Tests;

/// <summary>"leaderboard_request" through real sockets and a real database file.</summary>
public class LeaderboardTests
{
    [Fact]
    public async Task WithoutFinishedMatches_NobodyHasAPlace()
    {
        await using var server = await RunningServer.StartAsync();
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync();

        LeaderboardPayload leaderboard = await AskAsync(client);

        Assert.Empty(leaderboard.Entries);
        Assert.Null(leaderboard.You);
    }

    [Fact]
    public async Task OnlyPlayersWithAFinishedMatch_AreInIt()
    {
        await using var server = await RunningServer.StartAsync();
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Watcher"));
        await AddPlayersAsync(server, ("White", 1210), ("Black", 1190));

        LeaderboardPayload leaderboard = await AskAsync(client);

        // Watcher has 1200, between the two, but has not played.
        Assert.Equal(new[] { "1 White 1210", "2 Black 1190" }, Rows(leaderboard));
        Assert.Null(leaderboard.You);
    }

    [Fact]
    public async Task EqualElo_SharesThePlaceInAlphabeticalOrder()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("bob");
        await AddPlayersAsync(server, ("dora", 1100), ("Carl", 1250), ("bob", 1250), ("Anna", 1300));
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);

        LeaderboardPayload leaderboard = await AskAsync(client);

        Assert.Equal(new[] { "1 Anna 1300", "2 bob 1250", "2 Carl 1250", "4 dora 1100" }, Rows(leaderboard));
        Assert.Equal("2 bob 1250", Row(leaderboard.You));
    }

    [Fact]
    public async Task ItStopsAtTenRows_AndAPlayerBelowGetsTheirOwnPlace()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("Me");
        await AddPlayersAsync(server, Enumerable.Range(1, 11)
            .Select(i => ("Player" + i.ToString("00"), 2000 - i)).Append(("Me", 1000)).ToArray());
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);

        LeaderboardPayload leaderboard = await AskAsync(client);

        Assert.Equal(10, leaderboard.Entries.Length);
        Assert.Equal("10 Player10 1990", Row(leaderboard.Entries[9]));
        Assert.Equal("12 Me 1000", Row(leaderboard.You));
    }

    [Fact]
    public async Task ATieForTheLastRow_KeepsTheSharedPlaceOfThePlayerLeftOut()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("Zoe");
        await AddPlayersAsync(server, Enumerable.Range(1, 9)
            .Select(i => ("Player" + i, 2000 - i)).Append(("Adam", 1500)).Append(("Zoe", 1500)).ToArray());
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);

        LeaderboardPayload leaderboard = await AskAsync(client);

        Assert.Equal("10 Adam 1500", Row(leaderboard.Entries[9]));
        Assert.Equal("10 Zoe 1500", Row(leaderboard.You));
    }

    [Fact]
    public async Task AFinishedMatch_UpdatesIt()
    {
        await using var server = await RunningServer.StartAsync();
        using ClientWebSocket first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Winner"));
        using ClientWebSocket second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Loser"));
        await first.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        await second.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        MessageEnvelope found = await ReadUntilAsync(second, MessageTypes.MatchFound);
        Assert.True(ProtocolCodec.TryReadPayload(found, out MatchFoundPayload match));

        // A match in progress gives nobody a place.
        Assert.Empty((await AskAsync(first)).Entries);

        await second.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, null, new MatchActionPayload { MatchId = match.MatchId }));
        await ReadUntilAsync(first, MessageTypes.GameOver);

        LeaderboardPayload leaderboard = await AskAsync(first);
        Assert.Equal(new[] { "1 Winner 1216", "2 Loser 1184" }, Rows(leaderboard));
        Assert.Equal("1 Winner 1216", Row(leaderboard.You));
        Assert.Equal("2 Loser 1184", Row((await AskAsync(second)).You));
    }

    [Fact]
    public async Task NoEmailIsSent()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("Me");
        await AddPlayersAsync(server, ("Other", 1300), ("Me", 1200));
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);

        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.LeaderboardRequest, "l1"));
        string text = ProtocolCodec.Encode(await ReadUntilAsync(client, MessageTypes.Leaderboard));

        Assert.Contains("Other", text);
        Assert.DoesNotContain("@", text);
        Assert.DoesNotContain("email", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BeforeTheLogin_ItIsRefused()
    {
        await using var server = await RunningServer.StartAsync();
        using ClientWebSocket client = await server.ConnectAsync();

        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.LeaderboardRequest, "l1"));

        await AssertErrorAsync(client, ErrorCodes.NotAuthenticated);
    }

    [Fact]
    public async Task IfTheDatabaseFails_TheConnectionStaysOpen()
    {
        await using var server = await RunningServer.StartAsync();
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync();
        await server.QueryAsync(db => db.Database.ExecuteSqlRawAsync("DROP TABLE Matches"));

        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.LeaderboardRequest, "l1"));

        await AssertErrorAsync(client, ErrorCodes.Unavailable);
        await client.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task WhileTheDatabaseIsBeingWritten_ItStillAnswers()
    {
        await using var server = await RunningServer.StartAsync();
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync();
        using IDisposable locked = server.LockDatabase();

        Assert.Empty((await AskAsync(client)).Entries);
    }

    // Gives each player this Elo and one finished match, against the next one in the list. A name that
    // has no account yet gets one.
    private static Task AddPlayersAsync(RunningServer server, params (string Name, int Elo)[] players) =>
        server.QueryAsync(async db =>
        {
            var users = new List<User>();
            foreach ((string name, int elo) in players)
            {
                string normalized = AccountNormalizer.Username(name);
                User? user = await db.Users.SingleOrDefaultAsync(u => u.UsernameNormalized == normalized);
                if (user == null)
                {
                    user = new User(name, normalized + "@example.com", DateTimeOffset.UtcNow);
                    db.Users.Add(user);
                }

                user.Elo = elo;
                users.Add(user);
            }

            await db.SaveChangesAsync();

            for (int i = 0; i + 1 < users.Count; i++)
            {
                var match = new FinishedMatch(
                    Guid.NewGuid().ToString("N"), users[i].Id, users[i + 1].Id, GameResults.Draw,
                    GameOverReasons.DrawAgreement, null, "", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null);
                db.Matches.Add(new MatchRecord(match, 1200, 1200, 1200, 1200));
            }

            return await db.SaveChangesAsync();
        });

    private static async Task<LeaderboardPayload> AskAsync(ClientWebSocket client)
    {
        string id = Guid.NewGuid().ToString("N");
        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.LeaderboardRequest, id));
        MessageEnvelope reply = await ReadUntilAsync(client, MessageTypes.Leaderboard);
        Assert.Equal(id, reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out LeaderboardPayload leaderboard));
        return leaderboard;
    }

    private static async Task AssertErrorAsync(ClientWebSocket client, string code)
    {
        MessageEnvelope reply = await client.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.Error, reply.Type);
        Assert.Equal("l1", reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out ErrorPayload error));
        Assert.Equal(code, error.Code);
    }

    private static async Task<MessageEnvelope> ReadUntilAsync(ClientWebSocket client, string type)
    {
        while (true)
        {
            MessageEnvelope message = await client.ReceiveMessageAsync();
            if (message.Type == type) return message;
        }
    }

    private static string[] Rows(LeaderboardPayload leaderboard) => leaderboard.Entries.Select(Row).ToArray();

    private static string Row(LeaderboardEntryPayload entry) => $"{entry.Place} {entry.Username} {entry.Elo}";
}
