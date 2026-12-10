using ChessClient.Net;

namespace Chess.Server.Tests;

/// <summary>The client's "-server" command-line option.</summary>
public class ServerAddressTests
{
    [Fact]
    public void WithoutTheOption_ItIsThisPc()
    {
        var problems = new List<string>();

        ServerAddress address = ServerAddress.FromCommandLine(new[] { "client.exe", "-screen-fullscreen", "0" }, problems.Add);

        Assert.Same(ServerAddress.Default, address);
        // The same text as before the option existed, so saved logins still match.
        Assert.Equal("http://localhost:5260", address.Http);
        Assert.Equal("ws://localhost:5260/ws", address.Socket);
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("192.168.1.20:5260", "http://192.168.1.20:5260", "ws://192.168.1.20:5260/ws")]
    [InlineData("192.168.1.20", "http://192.168.1.20:5260", "ws://192.168.1.20:5260/ws")]
    [InlineData("my-pc.local:6000", "http://my-pc.local:6000", "ws://my-pc.local:6000/ws")]
    public void TheOption_GivesBothAddresses(string value, string http, string socket)
    {
        ServerAddress address = ServerAddress.FromCommandLine(new[] { "client.exe", "-SERVER", value }, _ => { });

        Assert.Equal(http, address.Http);
        Assert.Equal(socket, address.Socket);
    }

    [Theory]
    [InlineData("192.168.1.20:0")]
    [InlineData("192.168.1.20:70000")]
    [InlineData("192.168.1.20:abc")]
    [InlineData("http://192.168.1.20")]
    [InlineData("")]
    public void ABadValue_IsReportedAndThisPcIsUsed(string value)
    {
        var problems = new List<string>();

        ServerAddress address = ServerAddress.FromCommandLine(new[] { "client.exe", "-server", value }, problems.Add);

        Assert.Same(ServerAddress.Default, address);
        Assert.Single(problems);
    }

    [Fact]
    public void TheOptionWithoutAValue_IsReported()
    {
        var problems = new List<string>();

        ServerAddress address = ServerAddress.FromCommandLine(new[] { "client.exe", "-server" }, problems.Add);

        Assert.Same(ServerAddress.Default, address);
        Assert.Single(problems);
    }
}
