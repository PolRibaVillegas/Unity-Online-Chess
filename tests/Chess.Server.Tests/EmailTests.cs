using System.Net;
using System.Net.Sockets;
using System.Text;
using Chess.Protocol.Auth;
using Chess.Server.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chess.Server.Tests;

/// <summary>
/// Sending the login codes by email, the settings for it and the limit for the whole server.
/// No test contacts a real mail provider.
/// </summary>
public class EmailTests
{
    private const string Account = "game@example.com";
    private const string Password = "abcdefghijklmnop";

    private static readonly EmailMessage Message = new("player@example.com", "Your code", "The code is 123456.\nBye.");

    [Fact]
    public async Task AnEmail_ReachesTheMailServer()
    {
        await using var mail = new FakeMailServer();

        await Sender(mail).SendAsync(Message, CancellationToken.None);

        string all = await mail.ReceivedAsync();
        Assert.Contains("MAIL FROM:<game@example.com>", all);
        Assert.Contains("RCPT TO:<player@example.com>", all);
        Assert.Contains("From: \"Unity Online Chess\" <game@example.com>", all);
        Assert.Contains("Subject: Your code", all);
        Assert.Contains("The code is 123456.", all);
        // The login, which the protocol sends encoded.
        Assert.Contains(Convert.ToBase64String(Encoding.ASCII.GetBytes(Password)), all);
    }

    [Fact]
    public async Task ARefusedLogin_IsReportedWithoutThePassword()
    {
        await using var mail = new FakeMailServer(refuseLogin: true);
        var logs = new ListLogger();

        await Assert.ThrowsAsync<EmailNotSentException>(
            () => Sender(mail, logger: logs).SendAsync(Message, CancellationToken.None));

        Assert.Contains(logs.Lines, line => line.Contains("could not be emailed"));
        Assert.DoesNotContain(logs.Lines, line => line.Contains(Password));
        // Nor the code.
        Assert.DoesNotContain(logs.Lines, line => line.Contains("123456"));
    }

    [Fact]
    public async Task AMailServerThatDoesNotAnswer_IsGivenUp()
    {
        await using var mail = new FakeMailServer(silent: true);

        Task sending = Sender(mail, timeout: TimeSpan.FromMilliseconds(300)).SendAsync(Message, CancellationToken.None);

        var error = await Assert.ThrowsAsync<EmailNotSentException>(() => sending.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains("no answer", error.Message);
    }

    [Fact]
    public async Task APlayerWhoLeaves_StopsTheSendingWithoutAnError()
    {
        await using var mail = new FakeMailServer(silent: true);
        using var leave = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Sender(mail).SendAsync(Message, leave.Token).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    // This is what protects the password and the codes on the way to Gmail.
    [Fact]
    public async Task WithoutEncryption_NothingIsSent()
    {
        await using var mail = new FakeMailServer();

        await Assert.ThrowsAsync<EmailNotSentException>(
            () => Sender(mail, encrypt: true).SendAsync(Message, CancellationToken.None));

        string all = await mail.ReceivedAsync();
        Assert.DoesNotContain("AUTH", all);
        Assert.DoesNotContain("MAIL", all);
    }

    [Theory]
    [InlineData("Production", "Console", "", "", "only allowed in development")]
    [InlineData("Development", "Post", "", "", "must be Console or Gmail")]
    [InlineData("Development", "Gmail", "", Password, "Email__Address")]
    [InlineData("Development", "Gmail", "not-an-address", Password, "Email__Address")]
    [InlineData("Production", "Gmail", Account, " ", "Email__Password")]
    public void UnusableSettings_StopTheServerFromStarting(
        string environment, string sender, string address, string password, string expected)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Create(environment, sender, address, password));

        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData("Development", "Console", "", "", typeof(ConsoleEmailSender))]
    [InlineData("Development", "gmail", Account, "abcd efgh ijkl mnop", typeof(SmtpEmailSender))]
    [InlineData("Production", "Gmail", Account, Password, typeof(SmtpEmailSender))]
    public async Task UsableSettings_ChooseTheSender(
        string environment, string sender, string address, string password, Type expected)
    {
        await using WebApplication app = Create(environment, sender, address, password);

        Assert.IsType(expected, app.Services.GetRequiredService<IEmailSender>());
    }

    [Fact]
    public void TheSettings_DoNotPrintThePassword()
    {
        var settings = new SmtpSettings("smtp.example.com", 587, true, Account, Password, TimeSpan.FromSeconds(1));

        Assert.DoesNotContain(Password, settings.ToString());
    }

    [Fact]
    public async Task ACodeThatCannotBeSent_IsReportedToThePlayer()
    {
        await using var server = await AuthTestServer.StartAsync();
        server.Mail.Fails = true;

        Reply reply = await server.RequestCodeAsync("player@example.com");

        AuthError error = reply.AssertError(HttpStatusCode.ServiceUnavailable, AuthErrorCodes.EmailFailed);
        Assert.Equal(60, error.RetryAfterSeconds);
    }

    // The mail client drops a part in parentheses, so each of these would reach player@example.com
    // while having its own limits and its own account. It cannot read the other ones.
    [Theory]
    [InlineData("player(1)@example.com")]
    [InlineData("(1)player@example.com")]
    [InlineData("player@example.com(1)")]
    [InlineData("pla[yer@example.com")]
    [InlineData("pla]yer@example.com")]
    [InlineData("pla:yer@example.com")]
    [InlineData("pla\\yer@example.com")]
    public async Task AnAddressThatTheMailClientReadsDifferently_IsRefused(string email)
    {
        await using var server = await AuthTestServer.StartAsync();

        Reply reply = await server.RequestCodeAsync(email);

        reply.AssertError(HttpStatusCode.BadRequest, AuthErrorCodes.InvalidEmail);
        Assert.Empty(server.Mail.Sent);
    }

    [Fact]
    public async Task TheDailyLimit_CountsEveryAddressTogether()
    {
        await using var server = await AuthTestServer.StartAsync(null, "Auth:MaxCodeRequestsPerDay=2");

        // From different places, so that no other limit is involved.
        Assert.Equal(HttpStatusCode.OK, (await server.RequestCodeAsync("one@example.com", "198.51.100.1")).Status);
        server.Clock.Advance(TimeSpan.FromHours(10));
        Assert.Equal(HttpStatusCode.OK, (await server.RequestCodeAsync("two@example.com", "198.51.100.2")).Status);

        AuthError error = (await server.RequestCodeAsync("three@example.com", "198.51.100.3"))
            .AssertError(HttpStatusCode.TooManyRequests, AuthErrorCodes.RateLimited);
        Assert.Equal((int)TimeSpan.FromHours(14).TotalSeconds, error.RetryAfterSeconds);
        Assert.Equal(2, server.Mail.Sent.Count);

        // One place is free 24 hours after the first email.
        server.Clock.Advance(TimeSpan.FromHours(14));
        Assert.Equal(HttpStatusCode.OK, (await server.RequestCodeAsync("three@example.com", "198.51.100.3")).Status);
    }

    // The command line wins over the environment variables, so a real account set up on this computer is not used.
    private static WebApplication Create(string environment, string sender, string address, string password) =>
        ServerApp.Create(new[]
        {
            "--environment=" + environment,
            "--Email:Sender=" + sender,
            "--Email:Address=" + address,
            "--Email:Password=" + password
        });

    private static SmtpEmailSender Sender(
        FakeMailServer mail, bool encrypt = false, TimeSpan? timeout = null, ILogger<SmtpEmailSender>? logger = null) =>
        new(new SmtpSettings("127.0.0.1", mail.Port, encrypt, Account, Password, timeout ?? TimeSpan.FromSeconds(8)),
            logger ?? NullLogger<SmtpEmailSender>.Instance);

    private sealed class ListLogger : ILogger<SmtpEmailSender>
    {
        public List<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception) + exception);
    }

    /// <summary>Accepts one connection and talks just enough SMTP for one email. It does not offer encryption.</summary>
    private sealed class FakeMailServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(10));
        private readonly StringBuilder _received = new();
        private readonly Task _running;

        public FakeMailServer(bool refuseLogin = false, bool silent = false)
        {
            _listener.Start();
            _running = RunAsync(refuseLogin, silent);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>Everything the client sent. Waits until it has left.</summary>
        public async Task<string> ReceivedAsync()
        {
            await _running.WaitAsync(TimeSpan.FromSeconds(5));
            return _received.ToString();
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Stop();
            await _running;
            _stop.Dispose();
        }

        private async Task RunAsync(bool refuseLogin, bool silent)
        {
            try
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                if (silent) await Task.Delay(Timeout.Infinite, _stop.Token);

                using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
                await using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII)
                {
                    NewLine = "\r\n", AutoFlush = true
                };
                await writer.WriteLineAsync("220 fake");

                bool inBody = false;
                while (await reader.ReadLineAsync(_stop.Token) is { } line)
                {
                    _received.AppendLine(line);
                    if (inBody)
                    {
                        if (line != ".") continue;
                        inBody = false;
                        await writer.WriteLineAsync("250 taken");
                    }
                    else if (line.StartsWith("EHLO")) await writer.WriteLineAsync("250-fake\r\n250 AUTH LOGIN");
                    else if (line.StartsWith("AUTH")) await writer.WriteLineAsync("334 UGFzc3dvcmQ6");
                    // Like Gmail: .NET carries on after a refused login, and learns of it here.
                    else if (refuseLogin && line.StartsWith("MAIL")) await writer.WriteLineAsync("530 Authentication Required");
                    else if (line.StartsWith("MAIL") || line.StartsWith("RCPT")) await writer.WriteLineAsync("250 ok");
                    else if (line == "DATA")
                    {
                        inBody = true;
                        await writer.WriteLineAsync("354 go");
                    }
                    else if (line == "QUIT")
                    {
                        await writer.WriteLineAsync("221 bye");
                        return;
                    }
                    // The password.
                    else await writer.WriteLineAsync(refuseLogin ? "535 not accepted" : "235 welcome");
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException)
            {
                // The client left or the test ended.
            }
        }
    }
}
