using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Networking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Chess.Server.Tests;

/// <summary>Searching the log for a match id must show everything that happened in the match.</summary>
public class MatchLogTests
{
    [Fact]
    public async Task LinesAboutAPlayerInAMatch_NameTheMatch()
    {
        var logs = new RecordingLogs();
        await using var server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<ILoggerProvider>(logs));
        string token = await server.CreateSessionAsync("First");
        ClientWebSocket first = await server.ConnectAuthenticatedAsync(token);
        using ClientWebSocket second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));
        string matchId = await PairAsync(first, second);

        await first.SendTextAsync("not json");
        Assert.Equal(MessageTypes.Error, (await first.ReceiveMessageAsync()).Type);
        AssertLogged(logs, LogLevel.Warning, matchId, "rejected a message: invalid_message");

        first.Abort();
        first.Dispose();
        await server.NextDisconnectAsync();
        AssertLogged(logs, LogLevel.Warning, matchId, "had 1 rejected messages in total");
        AssertLogged(logs, LogLevel.Information, matchId, "disconnected: ConnectionLost");

        // The line is written just after "auth_ok" is sent, and before the next message is handled.
        using ClientWebSocket back = await server.ConnectAuthenticatedAsync(token);
        await back.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping, "p"));
        while ((await back.ReceiveMessageAsync()).Type != MessageTypes.Pong)
        {
        }

        AssertLogged(logs, LogLevel.Information, matchId, "authenticated as user");
    }

    [Fact]
    public async Task AfterTheMatch_LinesAboutThePlayerDoNotNameItAnyMore()
    {
        var logs = new RecordingLogs();
        await using var server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<ILoggerProvider>(logs));
        using ClientWebSocket first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        using ClientWebSocket second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));
        string matchId = await PairAsync(first, second);
        await first.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, "r", new MatchActionPayload { MatchId = matchId }));
        Assert.Equal(MessageTypes.GameOver, (await first.ReceiveMessageAsync()).Type);

        await first.SendTextAsync("not json");
        Assert.Equal(MessageTypes.Error, (await first.ReceiveMessageAsync()).Type);

        string line = Assert.Single(logs.At(LogLevel.Warning), text => text.Contains("rejected a message"));
        Assert.DoesNotContain(matchId, line);
    }

    [Fact]
    public async Task AServerStop_NamesTheMatchForBothPlayers()
    {
        var logs = new RecordingLogs();
        await using var server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<ILoggerProvider>(logs));
        using ClientWebSocket first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        using ClientWebSocket second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));
        string matchId = await PairAsync(first, second);

        await server.StopAsync();

        Assert.Equal(2, logs.At(LogLevel.Information).Count(line =>
            line.Contains(matchId) && line.Contains("disconnected: " + DisconnectReason.ServerShutdown)));
    }

    private static void AssertLogged(RecordingLogs logs, LogLevel level, string matchId, string text) =>
        Assert.Contains(logs.At(level), line => line.Contains(matchId) && line.Contains(text));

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
            matchId = found.MatchId;
            Assert.Equal(MessageTypes.MatchState, (await player.ReceiveMessageAsync()).Type);
        }

        return matchId;
    }
}
