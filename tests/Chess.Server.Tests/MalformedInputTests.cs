using System.Net.WebSockets;
using System.Text;
using Chess.Protocol;
using Chess.Protocol.Auth;
using Chess.Protocol.Messages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Chess.Server.Tests;

/// <summary>
/// Thousands of broken messages. The seeds are fixed, so a failure can be repeated. A server failure is
/// logged as an error, so "nothing broke" means no such log, and that two other players can still play.
/// </summary>
public class MalformedInputTests
{
    // Fast enough for the tests to send as they like. The limit has its own tests.
    private static readonly string[] NoMessageLimit =
        { "WebSocket:MessageBurst=1000000", "WebSocket:MessagesPerSecond=1000000" };

    private static readonly string[] OddValues =
    {
        "null", "true", "0", "-1", "1e400", "-1e-400", "99999999999999999999999999", "2147483648", "0.1",
        new string('9', 3000), "NaN", "Infinity", "undefined", "''", "'single'", "new Date(0)", "/* comment */ 1",
        """ "" """, """ " " """, """ "\u0000" """, """ "\ud800" """, """ "♞😀" """,
        """ "e2" """, """ "E2" """, """ "a0" """, """ "z99" """, """ "a2147483647" """, """ "a99999999999" """,
        """ "queen" """, """ "king" """, """ "2026-01-01T00:00:00Z" """, """ "' OR 1=1 --" """,
        """ "\r\nfake log line" """, """ "{0} {MatchId}" """, "\"" + new string('x', 5000) + "\"",
        "[]", "{}", """[[1],{"a":null}]""", """{"$type":"System.Object"}"""
    };

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task BrokenMessagesInAMatch_NeverBreakTheServer(int seed)
    {
        var logs = new RecordingLogs();
        await using var server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<ILoggerProvider>(logs), settings: NoMessageLimit);
        var random = new Random(seed);
        using var sender = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Sender"));
        using var opponent = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Opponent"));
        string[] valid = ValidMessages(await PairAsync(sender, opponent));

        for (int batch = 0; batch < 60; batch++)
        {
            for (int i = 0; i < 25; i++)
            {
                await sender.SendTextAsync(Break(valid[random.Next(valid.Length)], random));
            }

            // Its answer proves that all of them were handled and that the connection is still open.
            string marker = "marker-" + batch;
            await sender.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping, marker));
            while ((await sender.ReceiveMessageAsync()).Id != marker)
            {
            }
        }

        Assert.False(server.HasPendingDisconnect);
        Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
        await AssertTwoOthersCanPlayAsync(server);
        Assert.Empty(logs.Failures);
    }

    [Fact]
    public async Task BrokenLogins_AndRandomBytes_NeverBreakTheServer()
    {
        var logs = new RecordingLogs();
        await using var server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<ILoggerProvider>(logs), settings: NoMessageLimit);
        var random = new Random(4);
        string auth = ProtocolCodec.Encode(
            MessageTypes.Auth, "a1", new AuthPayload { Token = "unknown", ProtocolVersion = ProtocolInfo.Version });

        for (int i = 0; i < 300; i++)
        {
            using var client = await server.ConnectAsync();
            byte[] bytes;
            if (i % 2 == 0)
            {
                bytes = Encoding.UTF8.GetBytes(Break(auth, random));
            }
            else
            {
                bytes = new byte[random.Next(200)];
                random.NextBytes(bytes);
            }

            await client.SendBytesAsync(
                bytes, i % 10 == 1 ? WebSocketMessageType.Binary : WebSocketMessageType.Text, endOfMessage: i % 7 != 0);

            // Some leave at once, and the others after the server's answer, if there is one.
            if (i % 3 == 0) await Task.Delay(5);
            client.Abort();
            await server.NextDisconnectAsync();
        }

        Assert.Equal(0, server.Connections.Count);
        await AssertTwoOthersCanPlayAsync(server);
        Assert.Empty(logs.Failures);
    }

    [Fact]
    public async Task BrokenHttpRequests_GetAClientError_AndLoginStillWorks()
    {
        var logs = new RecordingLogs();
        await using var server = await AuthTestServer.StartAsync(
            services => services.AddSingleton<ILoggerProvider>(logs),
            "Auth:MaxCodeRequestsPerIpPerHour=1000000", "Auth:MaxVerificationsPerIp=1000000");
        var random = new Random(5);
        using var http = new HttpClient { BaseAddress = server.HttpAddress, Timeout = TimeSpan.FromSeconds(10) };
        string[] bodies =
        {
            ProtocolCodec.EncodeBody(new RequestCodeBody { Email = "someone@example.com" }),
            ProtocolCodec.EncodeBody(new VerifyCodeBody
            {
                Email = "someone@example.com", Code = "123456", Username = "Someone"
            })
        };
        string[] routes = { AuthRoutes.RequestCode, AuthRoutes.Verify, AuthRoutes.Logout };
        string[] logins = { "Bearer", "Bearer x", "Basic eDp5", "Bearer " + new string('t', 4000) };

        for (int i = 0; i < 1500; i++)
        {
            byte[] body = Encoding.UTF8.GetBytes(Break(bodies[random.Next(bodies.Length)], random));
            if (i % 5 == 0 && body.Length > 0) body[random.Next(body.Length)] = 0xFF;

            using var request = new HttpRequestMessage(HttpMethod.Post, routes[random.Next(routes.Length)]);
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.TryAddWithoutValidation(
                "Content-Type", i % 20 == 0 ? "text/plain" : "application/json");
            if (i % 3 == 0)
            {
                request.Headers.TryAddWithoutValidation("Authorization", logins[random.Next(logins.Length)]);
            }

            using HttpResponseMessage response = await http.SendAsync(request);
            Assert.True((int)response.StatusCode < 500, $"Request {i} got {response.StatusCode}.");
        }

        LoginResult login = await server.LogInAsync("pol@example.com", "PolR");
        Assert.Equal("PolR", login.Username);
        Assert.Empty(logs.Failures);
    }

    // "resign" and "draw_accept" are left out: a change can leave them valid, which would end the match.
    // They are read by the same code as "draw_offer".
    private static string[] ValidMessages(string matchId) => new[]
    {
        ProtocolCodec.Encode(MessageTypes.Move, "m", new MovePayload { MatchId = matchId, From = "e2", To = "e4" }),
        ProtocolCodec.Encode(MessageTypes.Move, "p",
            new MovePayload { MatchId = matchId, From = "a7", To = "a8", Promotion = "queen" }),
        ProtocolCodec.Encode(MessageTypes.RequestState, "s", new RequestStatePayload { MatchId = matchId }),
        ProtocolCodec.Encode(MessageTypes.DrawOffer, "d", new MatchActionPayload { MatchId = matchId }),
        ProtocolCodec.Encode(MessageTypes.DrawDecline, "n", new MatchActionPayload { MatchId = matchId }),
        ProtocolCodec.Encode(MessageTypes.QueueJoin, "q"),
        ProtocolCodec.Encode(MessageTypes.QueueLeave, "l"),
        ProtocolCodec.Encode(MessageTypes.LeaderboardRequest, "b"),
        ProtocolCodec.Encode(MessageTypes.LiveMatchesRequest, "l"),
        ProtocolCodec.Encode(MessageTypes.Watch, "w", new WatchPayload { MatchId = matchId }),
        ProtocolCodec.Encode(MessageTypes.Unwatch, "u"),
        ProtocolCodec.Encode(MessageTypes.MyGamesRequest, "g"),
        ProtocolCodec.Encode(MessageTypes.SavedMatchRequest, "v", new SavedMatchRequestPayload { MatchId = matchId }),
        ProtocolCodec.Encode(MessageTypes.Auth, "a", new AuthPayload { Token = "x", ProtocolVersion = 1 })
    };

    // One random change to a message that was fine.
    private static string Break(string message, Random random)
    {
        int at = random.Next(message.Length);
        switch (random.Next(8))
        {
            case 0: return message[..at];
            case 1: return message.Remove(at, 1);
            case 2: return message.Insert(at, ((char)random.Next(1, 0xD800)).ToString());
            case 3: return message + message;
            case 4:
                // Deep nesting in the first object after the outer one, or in the only one.
                int depth = random.Next(1, 2000);
                int open = message.LastIndexOf('{') + 1;
                return message.Insert(open, "\"deep\":" + new string('[', depth) + new string(']', depth) + ",");
            case 5: return new string(Enumerable.Range(0, at).Select(_ => (char)random.Next(1, 0xD800)).ToArray());
            default:
                // Replaces the value of one field.
                int[] colons = Enumerable.Range(0, message.Length).Where(i => message[i] == ':').ToArray();
                int start = colons[random.Next(colons.Length)] + 1;
                int end = message.IndexOfAny(new[] { ',', '}' }, start);
                return message[..start] + OddValues[random.Next(OddValues.Length)] + message[end..];
        }
    }

    private static async Task AssertTwoOthersCanPlayAsync(RunningServer server)
    {
        using var first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        using var second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));
        string matchId = await PairAsync(first, second);

        await first.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, "r", new MatchActionPayload { MatchId = matchId }));

        foreach (ClientWebSocket player in new[] { first, second })
        {
            MessageEnvelope over = await player.ReceiveMessageAsync();
            Assert.Equal(MessageTypes.GameOver, over.Type);
            Assert.True(ProtocolCodec.TryReadPayload(over, out GameOverPayload result));
            Assert.Equal(GameOverReasons.Resignation, result.Reason);
            Assert.NotNull(result.Elo);
        }
    }

    // Joins the queue with both and reads everything up to the first "match_state". Returns the match id.
    private static async Task<string> PairAsync(ClientWebSocket first, ClientWebSocket second)
    {
        foreach (ClientWebSocket player in new[] { first, second })
        {
            await player.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
            Assert.Equal(MessageTypes.QueueStatus, (await player.ReceiveMessageAsync()).Type);
        }

        string matchId = "";
        foreach (ClientWebSocket player in new[] { first, second })
        {
            Assert.True(ProtocolCodec.TryReadPayload(await player.ReceiveMessageAsync(), out MatchFoundPayload found));
            Assert.Equal(MessageTypes.MatchState, (await player.ReceiveMessageAsync()).Type);
            matchId = found.MatchId;
        }

        return matchId;
    }
}
