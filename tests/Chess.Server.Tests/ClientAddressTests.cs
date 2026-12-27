using System.Net;
using System.Net.WebSockets;
using Chess.Protocol.Auth;
using Chess.Server.Networking;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>Whose address the server sees, also behind a proxy, and the limits that count by it.</summary>
public class ClientAddressTests
{
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:3:4:5:6", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:ffff::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:3::1", "2001:db8:1:3::/64")]
    public void LimitKey_IsTheAddress_OrTheNetworkForIPv6(string address, string key)
    {
        Assert.Equal(key, ClientAddress.LimitKey(IPAddress.Parse(address)));
    }

    [Fact]
    public void UnknownAddress_HasTextAndKey()
    {
        Assert.Equal("unknown", ClientAddress.LimitKey(null));
        Assert.Equal("unknown", ClientAddress.Text(null));
        Assert.Equal("203.0.113.7", ClientAddress.Text(IPAddress.Parse("::ffff:203.0.113.7")));
        Assert.Equal("2001:db8::5", ClientAddress.Text(IPAddress.Parse("2001:db8::5")));
    }

    [Fact]
    public async Task ConnectionsOverTheAddressLimit_AreRefused_AndOtherAddressesAreNot()
    {
        await using var server = await RunningServer.StartAsync(settings: "WebSocket:MaxConnectionsPerAddress=2");
        using var first = await server.ConnectAsync("203.0.113.7");
        using var second = await server.ConnectAsync("203.0.113.7");

        await AssertRefusedAsync(server, "203.0.113.7");
        await AssertRefusedAsync(server, "203.0.113.7");

        using var other = await server.ConnectAsync("203.0.113.8");
        await other.AssertAnswersPingAsync();
        await second.AssertAnswersPingAsync();

        using var closing = TestClient.Timeout();
        await first.CloseAsync(WebSocketCloseStatus.NormalClosure, "", closing.Token);
        await server.NextDisconnectAsync();
        using ClientWebSocket next = await ConnectSoonAsync(server, "203.0.113.7");
        await next.AssertAnswersPingAsync();

        // Its place was taken again, and only one was free.
        await AssertRefusedAsync(server, "203.0.113.7");
    }

    [Fact]
    public async Task RefusedConnections_DoNotUseUpTheTotal()
    {
        await using var server = await RunningServer.StartAsync(
            settings: new[] { "WebSocket:MaxConnectionsPerAddress=1", "WebSocket:MaxConnections=2" });
        using var first = await server.ConnectAsync("203.0.113.7");
        for (int i = 0; i < 5; i++) await AssertRefusedAsync(server, "203.0.113.7");

        using var other = await ConnectSoonAsync(server, "203.0.113.8");
        await other.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task OnlyTheAddressAddedByTheProxyCounts()
    {
        await using var server = await RunningServer.StartAsync(settings: "WebSocket:MaxConnectionsPerAddress=1");
        using var first = await server.ConnectAsync("198.51.100.1, 203.0.113.7");

        // The client changed the part it can make up. The last address is the proxy's.
        await AssertRefusedAsync(server, "198.51.100.2, 203.0.113.7");
    }

    [Fact]
    public async Task WithoutAProxy_TheDirectAddressCounts()
    {
        await using var server = await RunningServer.StartAsync(settings: "WebSocket:MaxConnectionsPerAddress=1");
        using var first = await server.ConnectAsync();

        await AssertRefusedAsync(server, null);
        await AssertRefusedAsync(server, "not an address");
    }

    /// <summary>A header sent straight to the server from another machine must not be believed.</summary>
    [Fact]
    public async Task HeaderFromAnotherMachine_IsIgnored()
    {
        await using var server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<IStartupFilter>(new FromAnotherMachine()),
            settings: "WebSocket:MaxConnectionsPerAddress=1");
        using var first = await server.ConnectAsync("203.0.113.7");

        await AssertRefusedAsync(server, "203.0.113.8");
    }

    [Fact]
    public async Task LoginLimits_CountEachForwardedAddress_AndTheEmailNamesIt()
    {
        await using var server = await AuthTestServer.StartAsync(settings: "Auth:MaxCodeRequestsPerIpPerHour=1");

        Assert.Equal(HttpStatusCode.OK, (await server.RequestCodeAsync("a@example.com", "2001:db8:1:2::5")).Status);
        Assert.Contains("from IP address 2001:db8:1:2::5.", server.Mail.Sent[^1].Body);

        // Another address of the same home.
        (await server.RequestCodeAsync("b@example.com", "2001:db8:1:2::6"))
            .AssertError(HttpStatusCode.TooManyRequests, AuthErrorCodes.RateLimited);
        Assert.Equal(HttpStatusCode.OK, (await server.RequestCodeAsync("b@example.com", "2001:db8:1:3::5")).Status);
    }

    /// <summary>Makes every request look like it came straight from a computer on the network.</summary>
    private sealed class FromAnotherMachine : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
                return following(context);
            });
            next(app);
        };
    }

    private static async Task AssertRefusedAsync(RunningServer server, string? forwardedFor)
    {
        using var refused = new ClientWebSocket();
        refused.Options.CollectHttpResponseDetails = true;
        if (forwardedFor != null) refused.Options.SetRequestHeader("X-Forwarded-For", forwardedFor);
        using var timeout = TestClient.Timeout();
        await Assert.ThrowsAsync<WebSocketException>(() => refused.ConnectAsync(server.SocketAddress, timeout.Token));
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.HttpStatusCode);
    }

    // A place is free just after its connection is reported as ended, so the first try can be too early.
    private static async Task<ClientWebSocket> ConnectSoonAsync(RunningServer server, string forwardedFor)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return await server.ConnectAsync(forwardedFor);
            }
            catch (WebSocketException) when (attempt < 50)
            {
                await Task.Delay(20);
            }
        }
    }
}
