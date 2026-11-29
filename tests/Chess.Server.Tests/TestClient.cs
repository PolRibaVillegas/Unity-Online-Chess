using System.Net.WebSockets;
using System.Text;
using Chess.Protocol;
using Chess.Protocol.Messages;

namespace Chess.Server.Tests;

/// <summary>Short helpers for the client side of a test. Every wait has a time limit.</summary>
internal static class TestClient
{
    public static CancellationTokenSource Timeout() => new(TimeSpan.FromSeconds(10));

    public static Task SendTextAsync(this ClientWebSocket client, string text) =>
        client.SendBytesAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text);

    public static Task SendAuthAsync(
        this ClientWebSocket client, string token, string id = "a1", int version = ProtocolInfo.Version) =>
        client.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Auth, id, new AuthPayload { Token = token, ProtocolVersion = version }));

    /// <summary>Sends a ping and expects its pong: the connection is still served.</summary>
    public static async Task AssertAnswersPingAsync(this ClientWebSocket client)
    {
        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping, "alive"));
        Assert.Equal(MessageTypes.Pong, (await client.ReceiveMessageAsync()).Type);
    }

    public static async Task SendBytesAsync(
        this ClientWebSocket client, byte[] bytes, WebSocketMessageType type, bool endOfMessage = true)
    {
        using var timeout = Timeout();
        await client.SendAsync(new ArraySegment<byte>(bytes), type, endOfMessage, timeout.Token);
    }

    public static async Task<MessageEnvelope> ReceiveMessageAsync(this ClientWebSocket client)
    {
        using var timeout = Timeout();
        using var message = new MemoryStream();
        var buffer = new byte[4096];

        WebSocketReceiveResult result;
        do
        {
            result = await client.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, result.MessageType);
            message.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        string text = Encoding.UTF8.GetString(message.ToArray());
        bool decoded = ProtocolCodec.TryDecode(text, out MessageEnvelope envelope, out string error);
        Assert.True(decoded, error);
        return envelope;
    }

    /// <summary>Waits for the server's close, answers it, and returns its status.</summary>
    public static async Task<WebSocketCloseStatus?> ReceiveCloseAsync(this ClientWebSocket client)
    {
        using var timeout = Timeout();
        var buffer = new byte[4096];

        WebSocketReceiveResult result =
            await client.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
        Assert.Equal(WebSocketMessageType.Close, result.MessageType);

        await client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
        return result.CloseStatus;
    }
}
