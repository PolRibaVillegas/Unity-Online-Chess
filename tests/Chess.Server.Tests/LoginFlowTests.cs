using System.Net;
using System.Net.Sockets;
using ChessClient.Net;

namespace Chess.Server.Tests;

/// <summary>The Unity client's login steps, against the real server.</summary>
public sealed class LoginFlowTests : IAsyncLifetime
{
    private const string Email = "player@example.com";

    private AuthTestServer _server = null!;
    private AuthClient _client = null!;

    // The client's own clock, which a test moves separately from the server's.
    private TimeSpan _clientTime = TimeSpan.Zero;

    public async Task InitializeAsync()
    {
        _server = await AuthTestServer.StartAsync();
        _client = new AuthClient(_server.HttpAddress);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _server.DisposeAsync();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public async Task InvalidEmail_IsRefusedWithoutARequest(string email)
    {
        LoginFlow flow = NewFlow();

        await flow.SubmitEmailAsync(email);

        Assert.Equal(LoginStep.Email, flow.Step);
        Assert.Equal(LoginTexts.InvalidEmail, flow.Message);
        Assert.Empty(_server.Mail.Sent);
    }

    [Fact]
    public async Task NewPlayer_GoesThroughEveryStep()
    {
        LoginFlow flow = NewFlow();

        await flow.SubmitEmailAsync("  " + Email + " ");
        Assert.Equal(LoginStep.Code, flow.Step);
        Assert.Equal(Email, flow.Email);
        Assert.Equal(TimeSpan.FromMinutes(4), flow.CodeTimeLeft);

        Assert.Null(await flow.SubmitCodeAsync(_server.Mail.LastCode));
        Assert.Equal(LoginStep.Username, flow.Step);
        Assert.True(flow.CodeUsable);

        var login = await flow.SubmitUsernameAsync("NewPlayer");
        Assert.NotNull(login);
        Assert.Equal("NewPlayer", login!.Username);
        Assert.Equal(1200, login.Elo);
    }

    [Fact]
    public async Task ExistingPlayer_LogsInWithOnlyTheCode()
    {
        await _server.LogInAsync(Email, "Veteran");
        _server.Clock.Advance(TimeSpan.FromMinutes(2));
        LoginFlow flow = await FlowWithCodeAsync();

        var login = await flow.SubmitCodeAsync(_server.Mail.LastCode);

        Assert.Equal("Veteran", login?.Username);
    }

    [Fact]
    public async Task TokenFromTheFlow_IsAcceptedByTheSocket()
    {
        LoginFlow flow = await FlowWithCodeAsync();
        await flow.SubmitCodeAsync(_server.Mail.LastCode);
        var login = await flow.SubmitUsernameAsync("SocketPlayer");
        var connection = new ServerConnection(_server.SocketAddress, new ConnectionSettings(), login!.Token);
        connection.Start();

        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!connection.Events.TryDequeue(out NetworkEvent? next)
                   || next.Kind != NetworkEventKind.StateChanged || next.State != ConnectionState.Connected)
            {
                await Task.Delay(10, limit.Token);
            }
        }
        finally
        {
            await connection.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task CodeThatIsNotSixDigits_IsRefusedWithoutUsingATry()
    {
        LoginFlow flow = await FlowWithCodeAsync();

        await flow.SubmitCodeAsync("12345");
        Assert.Equal(LoginTexts.InvalidCodeShape, flow.Message);

        await flow.SubmitCodeAsync(WrongCode());
        Assert.Equal(LoginTexts.WrongCode(4), flow.Message);
    }

    [Fact]
    public async Task FifthWrongCode_NeedsANewOne()
    {
        LoginFlow flow = await FlowWithCodeAsync();

        for (int attempt = 0; attempt < 5; attempt++)
        {
            await flow.SubmitCodeAsync(WrongCode());
        }

        Assert.Equal(LoginStep.Code, flow.Step);
        Assert.False(flow.CodeUsable);
        Assert.Equal(LoginTexts.TooManyAttempts, flow.Message);

        // The message stays after the countdown ends too.
        _clientTime += TimeSpan.FromMinutes(5);
        Assert.Equal(LoginTexts.TooManyAttempts, flow.Message);
    }

    [Fact]
    public async Task CountdownAtZero_BlocksTheCodeWithoutAskingTheServer()
    {
        LoginFlow flow = await FlowWithCodeAsync();
        _clientTime += TimeSpan.FromMinutes(4);

        Assert.False(flow.CodeUsable);
        Assert.Equal(LoginTexts.CodeExpired, flow.Message);
        // The server's clock has not moved, so it would still have accepted this code.
        Assert.Null(await flow.SubmitCodeAsync(_server.Mail.LastCode));
        Assert.Equal(LoginStep.Code, flow.Step);
    }

    [Fact]
    public async Task CodeTheServerCallsExpired_CannotBeUsedAgain()
    {
        LoginFlow flow = await FlowWithCodeAsync();
        _server.Clock.Advance(TimeSpan.FromMinutes(4));

        Assert.Null(await flow.SubmitCodeAsync(_server.Mail.LastCode));

        Assert.False(flow.CodeUsable);
        Assert.Equal(LoginTexts.CodeExpired, flow.Message);
    }

    [Fact]
    public async Task ExpiryWhileChoosingAUsername_BlocksIt_AndANewCodeReturnsToTheCodeStep()
    {
        LoginFlow flow = await FlowWithCodeAsync();
        await flow.SubmitCodeAsync(_server.Mail.LastCode);
        _clientTime += TimeSpan.FromMinutes(4);
        _server.Clock.Advance(TimeSpan.FromMinutes(4));

        Assert.Equal(LoginStep.Username, flow.Step);
        Assert.Equal(LoginTexts.CodeExpired, flow.Message);
        Assert.Null(await flow.SubmitUsernameAsync("TooLate"));

        await flow.ResendAsync();

        Assert.Equal(LoginStep.Code, flow.Step);
        Assert.True(flow.CodeUsable);
        Assert.Equal(LoginTexts.NewCodeSent, flow.Message);
    }

    [Fact]
    public async Task NewCode_WaitsForTheCooldown_AndRestartsTheCountdown()
    {
        LoginFlow flow = await FlowWithCodeAsync();
        _clientTime += TimeSpan.FromSeconds(59);

        Assert.False(flow.CanResend);
        await flow.ResendAsync();
        Assert.Single(_server.Mail.Sent);

        _clientTime += TimeSpan.FromSeconds(1);
        _server.Clock.Advance(TimeSpan.FromSeconds(60));
        await flow.ResendAsync();

        Assert.Equal(2, _server.Mail.Sent.Count);
        Assert.Equal(TimeSpan.FromMinutes(4), flow.CodeTimeLeft);
        Assert.Equal(LoginFlow.ResendCooldown, flow.ResendWait);
    }

    [Fact]
    public async Task ResendRefusedByTheServer_ShowsTheServersWait()
    {
        LoginFlow flow = await FlowWithCodeAsync();
        // Only the client's cooldown has passed.
        _clientTime += TimeSpan.FromSeconds(60);

        await flow.ResendAsync();

        Assert.Equal(LoginTexts.RateLimited(60), flow.Message);
        Assert.Equal(TimeSpan.FromSeconds(60), flow.ResendWait);
        Assert.True(flow.CodeUsable);
    }

    [Fact]
    public async Task ResendRefusedAfterExpiry_ShowsWhyInsteadOfTheExpiry()
    {
        LoginFlow flow = await FlowWithCodeAsync();
        // Only the client's code has run out, so the server still refuses another one.
        _clientTime += TimeSpan.FromMinutes(4);

        await flow.ResendAsync();

        Assert.Equal(LoginTexts.RateLimited(60), flow.Message);
        Assert.False(flow.CodeUsable);
    }

    [Fact]
    public async Task EmailThatCannotBeSent_StaysOnTheEmailStep()
    {
        _server.Mail.Fails = true;
        LoginFlow flow = NewFlow();

        await flow.SubmitEmailAsync(Email);

        Assert.Equal(LoginStep.Email, flow.Step);
        Assert.Equal(LoginTexts.EmailFailed, flow.Message);

        // A minute later it works.
        _server.Mail.Fails = false;
        _server.Clock.Advance(TimeSpan.FromSeconds(60));
        await flow.SubmitEmailAsync(Email);
        Assert.Equal(LoginStep.Code, flow.Step);
    }

    [Fact]
    public async Task ResendThatCannotBeSent_EndsTheEarlierCode()
    {
        LoginFlow flow = await FlowWithCodeAsync();
        _clientTime += TimeSpan.FromSeconds(60);
        _server.Clock.Advance(TimeSpan.FromSeconds(60));
        _server.Mail.Fails = true;

        await flow.ResendAsync();

        Assert.Equal(LoginStep.Code, flow.Step);
        Assert.Equal(LoginTexts.EmailFailed, flow.Message);
        Assert.False(flow.CodeUsable);
        Assert.False(flow.CanResend);
        Assert.Equal(TimeSpan.FromSeconds(60), flow.ResendWait);
    }

    [Theory]
    [InlineData(60, "60 s")]
    [InlineData(61, "2 min")]
    [InlineData(3600, "60 min")]
    [InlineData(3601, "2 h")]
    [InlineData(86400, "24 h")]
    public void Wait_IsRoundedUp(int seconds, string expected)
    {
        Assert.Equal(expected, LoginTexts.Wait(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public async Task EmailRefusedByTheRateLimit_StaysOnTheEmailStep()
    {
        await FlowWithCodeAsync();
        LoginFlow second = NewFlow();

        await second.SubmitEmailAsync(Email);

        Assert.Equal(LoginStep.Email, second.Step);
        Assert.Equal(LoginTexts.RateLimited(60), second.Message);
    }

    [Fact]
    public async Task ChangingTheEmailAndBack_KeepsTheCodeAlreadySent()
    {
        LoginFlow flow = await FlowWithCodeAsync();
        flow.ChangeEmail();
        Assert.Equal(LoginStep.Email, flow.Step);

        await flow.SubmitEmailAsync(Email.ToUpperInvariant());

        Assert.Equal(LoginStep.Code, flow.Step);
        Assert.Equal(LoginTexts.CodeAlreadySent, flow.Message);
        Assert.Single(_server.Mail.Sent);
    }

    [Fact]
    public async Task TakenOrInvalidUsername_CanBeCorrected()
    {
        await _server.LogInAsync("first@example.com", "Taken");
        LoginFlow flow = await FlowWithCodeAsync();
        await flow.SubmitCodeAsync(_server.Mail.LastCode);

        Assert.Null(await flow.SubmitUsernameAsync("no spaces"));
        Assert.Equal(LoginTexts.InvalidUsername, flow.Message);
        Assert.Null(await flow.SubmitUsernameAsync("taken"));
        Assert.Equal(LoginTexts.UsernameTaken, flow.Message);
        Assert.Equal(LoginStep.Username, flow.Step);

        Assert.NotNull(await flow.SubmitUsernameAsync("Free"));
    }

    [Fact]
    public async Task SecondSubmitWhileWaiting_IsIgnored()
    {
        LoginFlow flow = NewFlow();

        Task first = flow.SubmitEmailAsync(Email);
        Task second = flow.SubmitEmailAsync("other@example.com");
        await Task.WhenAll(first, second);

        Assert.Single(_server.Mail.Sent);
        Assert.Equal(Email, flow.Email);
    }

    [Fact]
    public async Task UnreachableServer_IsReported()
    {
        using var client = new AuthClient(UnusedAddress());
        var flow = new LoginFlow(client);

        await flow.SubmitEmailAsync(Email);

        Assert.Equal(LoginTexts.Unreachable, flow.Message);
        Assert.Equal(LoginStep.Email, flow.Step);
        Assert.False(flow.Busy);
    }

    [Fact]
    public async Task SilentServer_TimesOut()
    {
        // The system accepts the connection, and nothing ever answers it.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        using var client = new AuthClient(AddressOf(silent), TimeSpan.FromMilliseconds(500));
        var flow = new LoginFlow(client);

        await flow.SubmitEmailAsync(Email).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(LoginTexts.TimedOut, flow.Message);
        Assert.False(flow.Busy);
    }

    [Fact]
    public async Task CancelledFlow_StopsWaitingWithoutAnError()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        using var client = new AuthClient(AddressOf(silent), TimeSpan.FromSeconds(30));
        var flow = new LoginFlow(client);
        Task waiting = flow.SubmitEmailAsync(Email);

        flow.Cancel();
        await waiting.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(LoginStep.Email, flow.Step);
        Assert.False(flow.Busy);
    }

    [Theory]
    [InlineData(240_000, "4:00")]
    [InlineData(239_001, "4:00")]
    [InlineData(61_000, "1:01")]
    [InlineData(1, "0:01")]
    [InlineData(0, "0:00")]
    public void Countdown_IsRoundedUp(int milliseconds, string expected)
    {
        Assert.Equal(expected, LoginTexts.Countdown(TimeSpan.FromMilliseconds(milliseconds)));
    }

    private LoginFlow NewFlow() => new(_client, () => _clientTime);

    private async Task<LoginFlow> FlowWithCodeAsync()
    {
        LoginFlow flow = NewFlow();
        await flow.SubmitEmailAsync(Email);
        Assert.Equal(LoginStep.Code, flow.Step);
        return flow;
    }

    private string WrongCode() => _server.Mail.LastCode == "000000" ? "111111" : "000000";

    // A port that was free a moment ago, so nothing should be listening on it.
    private static Uri UnusedAddress()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Uri address = AddressOf(listener);
        listener.Stop();
        return address;
    }

    private static Uri AddressOf(TcpListener listener) =>
        new($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
}
