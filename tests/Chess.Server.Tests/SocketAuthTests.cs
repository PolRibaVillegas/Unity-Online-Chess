using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Auth;
using Chess.Protocol.Messages;
using Chess.Server.Networking;

namespace Chess.Server.Tests;

/// <summary>Authentication of WebSocket connections, with raw sockets.</summary>
public class SocketAuthTests
{
    [Fact]
    public async Task ValidToken_GetsAuthOkAndUnlocksOtherMessages()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("PolR");
        using var client = await server.ConnectAsync();

        await client.SendAuthAsync(token, "7");
        MessageEnvelope reply = await client.ReceiveMessageAsync();

        Assert.Equal(MessageTypes.AuthOk, reply.Type);
        Assert.Equal("7", reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out AuthOkPayload user));
        Assert.Equal("PolR", user.Username);
        Assert.Equal(1200, user.Elo);

        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Echo, "8", new EchoPayload { Text = "hi" }));
        Assert.Equal(MessageTypes.EchoReply, (await client.ReceiveMessageAsync()).Type);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("expired")]
    [InlineData("revoked")]
    public async Task UnusableToken_GetsAuthFailedAndTheConnectionCloses(string problem)
    {
        await using var server = await RunningServer.StartAsync();
        string token = problem switch
        {
            "expired" => await server.CreateSessionAsync(lifetime: TimeSpan.FromMinutes(-1)),
            "revoked" => await server.CreateSessionAsync(revoked: true),
            _ => "no-such-token"
        };
        using var client = await server.ConnectAsync();

        await client.SendAuthAsync(token, "1");
        MessageEnvelope reply = await client.ReceiveMessageAsync();

        Assert.Equal(MessageTypes.AuthFailed, reply.Type);
        Assert.Equal("1", reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out AuthFailedPayload failure));
        Assert.Equal(AuthFailureReasons.InvalidToken, failure.Reason);
        Assert.Equal(Code(SocketCloseCodes.AuthFailed), await client.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.AuthenticationFailed, await server.NextDisconnectAsync());
    }

    [Theory]
    [InlineData("""{"type":"echo","id":"3","payload":{"text":"hi"}}""")]
    [InlineData("""{"type":"dance","id":"3"}""")]
    public async Task BeforeAuthentication_OtherMessagesAreRefused(string message)
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();

        await client.SendTextAsync(message);

        await AssertErrorAsync(client, "3", ErrorCodes.NotAuthenticated);
        await client.AssertAnswersPingAsync();
    }

    [Theory]
    [InlineData("""{"type":"auth","id":"2"}""")]
    [InlineData("""{"type":"auth","id":"2","payload":{"token":"abc"}}""")]
    public async Task IncompleteAuth_IsAnInvalidPayload(string message)
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();

        await client.SendTextAsync(message);

        await AssertErrorAsync(client, "2", ErrorCodes.InvalidPayload);
        await client.AssertAnswersPingAsync();
    }

    [Theory]
    [InlineData(ProtocolInfo.Version - 1)]
    [InlineData(ProtocolInfo.Version + 1)]
    [InlineData(int.MinValue)]
    public async Task OtherProtocolVersion_IsRefusedWithTheServersVersion(int version)
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync();
        using var client = await server.ConnectAsync();

        await client.SendAuthAsync(token, "7", version);

        MessageEnvelope reply = await client.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.Error, reply.Type);
        Assert.Equal("7", reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out ErrorPayload error));
        Assert.Equal(ErrorCodes.VersionMismatch, error.Code);
        Assert.Equal(ProtocolInfo.Version, error.ServerVersion);
        Assert.Equal(Code(SocketCloseCodes.VersionMismatch), await client.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.VersionMismatch, await server.NextDisconnectAsync());
    }

    [Fact]
    public async Task RefusedVersion_LeavesTheAccountsOpenConnectionAndSessionAlone()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync();
        using var open = await server.ConnectAuthenticatedAsync(token);
        using var old = await server.ConnectAsync();

        await old.SendAuthAsync(token, version: ProtocolInfo.Version - 1);

        await AssertErrorAsync(old, "a1", ErrorCodes.VersionMismatch);
        await open.AssertAnswersPingAsync();
        using var updated = await server.ConnectAuthenticatedAsync(token);
    }

    [Fact]
    public async Task SecondAuth_IsRefused()
    {
        await using var server = await RunningServer.StartAsync();
        string other = await server.CreateSessionAsync("Other");
        using var client = await server.ConnectAuthenticatedAsync();

        await client.SendAuthAsync(other, "9");

        await AssertErrorAsync(client, "9", ErrorCodes.AlreadyAuthenticated);
        await client.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task UnauthenticatedConnection_IsClosedEvenIfItPings()
    {
        await using var server = await RunningServer.StartAsync(authenticationTimeout: "00:00:01");
        using var client = await server.ConnectAsync();
        using var timeout = TestClient.Timeout();
        var buffer = new byte[4096];

        WebSocketReceiveResult result;
        do
        {
            await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping));
            result = await client.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
            if (result.MessageType != WebSocketMessageType.Close) await Task.Delay(200);
        }
        while (result.MessageType != WebSocketMessageType.Close);

        Assert.Equal(Code(SocketCloseCodes.AuthTimeout), result.CloseStatus);
        await client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
        Assert.Equal(DisconnectReason.AuthenticationTimeout, await server.NextDisconnectAsync());
    }

    [Fact]
    public async Task AuthenticatedConnection_OutlivesTheAuthenticationTimeout()
    {
        await using var server = await RunningServer.StartAsync(authenticationTimeout: "00:00:03");
        using var client = await server.ConnectAuthenticatedAsync();

        await Task.Delay(TimeSpan.FromSeconds(4));

        await client.AssertAnswersPingAsync();
        Assert.False(server.HasPendingDisconnect);
    }

    [Fact]
    public async Task NewerLoginOfAnAccount_ReplacesTheOlderConnection()
    {
        await using var server = await RunningServer.StartAsync();
        using var older = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("PolR"));

        using var newer = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("PolR"));

        Assert.Equal(Code(SocketCloseCodes.Replaced), await older.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.Replaced, await server.NextDisconnectAsync());
        await newer.AssertAnswersPingAsync();

        // The replaced connection did not take its successor's place away when it ended.
        using var newest = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("PolR"));
        Assert.Equal(Code(SocketCloseCodes.Replaced), await newer.ReceiveCloseAsync());
    }

    [Fact]
    public async Task DifferentAccounts_StayConnected()
    {
        await using var server = await RunningServer.StartAsync();
        using var first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));

        using var second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));

        await first.AssertAnswersPingAsync();
        await second.AssertAnswersPingAsync();
        Assert.Equal(2, server.Connections.Count);
    }

    [Fact]
    public async Task Logout_ClosesTheConnectionOfThatSessionOnly()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("First");
        using var leaving = await server.ConnectAuthenticatedAsync(token);
        using var staying = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));

        await server.LogOutAsync(token);

        Assert.Equal(Code(SocketCloseCodes.SessionEnded), await leaving.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.SessionEnded, await server.NextDisconnectAsync());
        await staying.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task LogoutOfAnotherSession_KeepsTheConnection()
    {
        await using var server = await RunningServer.StartAsync();
        string connected = await server.CreateSessionAsync("PolR");
        string elsewhere = await server.CreateSessionAsync("PolR");
        using var client = await server.ConnectAuthenticatedAsync(connected);

        await server.LogOutAsync(elsewhere);

        await client.AssertAnswersPingAsync();
        Assert.False(server.HasPendingDisconnect);
    }

    [Fact]
    public async Task TokenThatCannotBeChecked_ClosesWithoutAuthFailed()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync();
        await server.BreakSessionStorageAsync();
        using var client = await server.ConnectAsync();

        await client.SendAuthAsync(token);

        // The close is the first thing received, so the client has no reason to discard the token.
        Assert.Equal(WebSocketCloseStatus.InternalServerError, await client.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.ServerError, await server.NextDisconnectAsync());
    }

    [Fact]
    public async Task TokenFromTheEmailLogin_WorksUntilTheSessionExpires()
    {
        await using var server = await AuthTestServer.StartAsync();
        LoginResult login = await server.LogInAsync("pol@example.com", "PolR");
        using var open = await ConnectAsync(server.SocketAddress, login.Token);
        Assert.Equal(MessageTypes.AuthOk, (await open.ReceiveMessageAsync()).Type);

        server.Clock.Advance(TimeSpan.FromDays(30));

        // An open connection carries on; only a new one is checked.
        await open.AssertAnswersPingAsync();
        using var late = await ConnectAsync(server.SocketAddress, login.Token);
        Assert.Equal(MessageTypes.AuthFailed, (await late.ReceiveMessageAsync()).Type);
    }

    private static async Task<ClientWebSocket> ConnectAsync(Uri address, string token)
    {
        var client = new ClientWebSocket();
        using var timeout = TestClient.Timeout();
        await client.ConnectAsync(address, timeout.Token);
        await client.SendAuthAsync(token);
        return client;
    }

    private static async Task AssertErrorAsync(ClientWebSocket client, string id, string code)
    {
        MessageEnvelope reply = await client.ReceiveMessageAsync();

        Assert.Equal(MessageTypes.Error, reply.Type);
        Assert.Equal(id, reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out ErrorPayload error));
        Assert.Equal(code, error.Code);
    }

    private static WebSocketCloseStatus Code(int code) => (WebSocketCloseStatus)code;
}
