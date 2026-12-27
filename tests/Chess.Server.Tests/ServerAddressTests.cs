using System.Text;
using ChessClient.Net;

namespace Chess.Server.Tests;

/// <summary>Where the client finds its server: "-server", then server.txt, then this PC.</summary>
public sealed class ServerAddressTests : IDisposable
{
    private static readonly string[] NoOption = { "client.exe", "-screen-fullscreen", "0" };

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"server-{Guid.NewGuid():N}.txt");

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void WithoutTheOptionOrTheFile_ItIsThisPc()
    {
        ServerAddress address = ServerAddress.Choose(NoOption, _file, out string problem);

        Assert.Same(ServerAddress.Default, address);
        Assert.Equal("http://localhost:5260", address.Http);
        Assert.Equal("ws://localhost:5260/ws", address.Socket);
        Assert.Null(problem);
    }

    [Theory]
    [InlineData("192.168.1.20:5260", "http://192.168.1.20:5260", "ws://192.168.1.20:5260/ws")]
    [InlineData("192.168.1.20", "http://192.168.1.20:5260", "ws://192.168.1.20:5260/ws")]
    [InlineData("my-pc.local:6000", "http://my-pc.local:6000", "ws://my-pc.local:6000/ws")]
    [InlineData("https://a-b.example.com", "https://a-b.example.com", "wss://a-b.example.com/ws")]
    [InlineData("https://a-b.example.com/", "https://a-b.example.com", "wss://a-b.example.com/ws")]
    [InlineData("HTTPS://A-B.Example.com:443", "https://a-b.example.com", "wss://a-b.example.com/ws")]
    [InlineData("https://example.com:8443", "https://example.com:8443", "wss://example.com:8443/ws")]
    public void AnAddress_GivesBothEndpoints(string value, string http, string socket)
    {
        File.WriteAllText(_file, value);

        ServerAddress fromOption = ServerAddress.Choose(new[] { "client.exe", "-SERVER", value }, null, out _);
        ServerAddress fromFile = ServerAddress.Choose(NoOption, _file, out _);

        Assert.Equal(http, fromOption.Http);
        Assert.Equal(socket, fromOption.Socket);
        Assert.Equal(http, fromFile.Http);
        Assert.Equal(socket, fromFile.Socket);
    }

    [Fact]
    public void TheOption_WinsOverTheFile()
    {
        File.WriteAllText(_file, "https://example.com");

        ServerAddress address = ServerAddress.Choose(
            new[] { "client.exe", "-server", "localhost" }, _file, out string problem);

        Assert.Equal("http://localhost:5260", address.Http);
        Assert.Null(problem);
    }

    // As Notepad may save it: with a byte order mark, and blank lines around the address.
    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    public void TheFile_MayHaveBlankLinesAndAByteOrderMark(string encoding)
    {
        File.WriteAllText(_file, "\r\n  https://example.com \r\n\r\n", Encoding.GetEncoding(encoding));

        ServerAddress address = ServerAddress.Choose(NoOption, _file, out _);

        Assert.Equal("https://example.com", address.Http);
    }

    [Theory]
    [InlineData("192.168.1.20:0")]
    [InlineData("192.168.1.20:70000")]
    [InlineData("192.168.1.20:abc")]
    [InlineData("http://192.168.1.20")]
    [InlineData("wss://example.com")]
    [InlineData("https://")]
    [InlineData("https://example.com/play")]
    [InlineData("https://example.com?a=1")]
    [InlineData("https://name@example.com")]
    [InlineData("https://one.example.com\nhttps://two.example.com")]
    [InlineData("server=example.com")]
    public void ABadValue_IsReportedAndNoServerIsUsed(string value)
    {
        File.WriteAllText(_file, value);

        Assert.Null(ServerAddress.Choose(new[] { "client.exe", "-server", value }, null, out string optionProblem));
        Assert.Null(ServerAddress.Choose(NoOption, _file, out string fileProblem));

        Assert.Contains("\"-server\" is not valid: " + value.Replace('\n', ' '), optionProblem);
        Assert.Contains("server.txt is not valid: " + value.Replace('\n', ' '), fileProblem);
    }

    [Fact]
    public void AMissingValue_IsReported()
    {
        File.WriteAllText(_file, " \r\n");

        // A bad option does not fall back to the file either.
        Assert.Null(ServerAddress.Choose(new[] { "client.exe", "-server" }, _file, out string optionProblem));
        Assert.Null(ServerAddress.Choose(NoOption, _file, out string fileProblem));

        Assert.Contains("\"-server\" is missing", optionProblem);
        Assert.Contains("server.txt is missing", fileProblem);
    }

    [Fact]
    public void ALongBadValue_IsCutInTheMessage()
    {
        File.WriteAllText(_file, new string('?', 5000));

        ServerAddress.Choose(NoOption, _file, out string problem);

        Assert.InRange(problem.Length, 1, 400);
    }

    [Fact]
    public void AFileThatCannotBeOpened_IsReported()
    {
        using var locked = new FileStream(_file, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        Assert.Null(ServerAddress.Choose(NoOption, _file, out string problem));
        Assert.Contains("could not be opened", problem);
    }
}
