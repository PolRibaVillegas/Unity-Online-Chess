using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Chess.Protocol;
using Chess.Protocol.Auth;
using Chess.Server.Auth;
using Chess.Server.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Chess.Server.Tests;

/// <summary>A clock that only moves when a test says so.</summary>
internal sealed class FakeClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan time) => _now += time;
}

/// <summary>Keeps the emails, so a test can read the code a player would receive.</summary>
internal sealed class RecordingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public IReadOnlyList<EmailMessage> Sent => _sent.ToArray();

    public string LastCode => Regex.Match(Sent[^1].Body, "code is ([0-9]{6})").Groups[1].Value;

    /// <summary>While true, sending fails as it does when the mail provider refuses it.</summary>
    public bool Fails { get; set; }

    /// <summary>For servers whose emails do not matter. Without a sender, only development would start.</summary>
    public static void Use(IServiceCollection services) =>
        services.AddSingleton<IEmailSender, RecordingEmailSender>();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (Fails) throw new EmailNotSentException("The test said so.");

        _sent.Enqueue(message);
        return Task.CompletedTask;
    }
}

/// <summary>An HTTP reply from a login endpoint.</summary>
internal sealed record Reply(HttpStatusCode Status, string Body, HttpResponseHeaders Headers)
{
    public T Read<T>() where T : class
    {
        Assert.True(ProtocolCodec.TryDecodeBody(Body, out T value), "Unexpected body: " + Body);
        return value;
    }

    public AuthError AssertError(HttpStatusCode status, string code)
    {
        AuthError error = Read<AuthError>();
        Assert.Equal(code, error.Error);
        Assert.Equal(status, Status);
        return error;
    }
}

/// <summary>The real server with its own database, a fake clock and a fake mailbox.</summary>
internal sealed class AuthTestServer : IAsyncDisposable
{
    private readonly TestDatabase _database = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private WebApplication _app = null!;

    public FakeClock Clock { get; } = new();

    public RecordingEmailSender Mail { get; } = new();

    /// <param name="settings">Other settings, such as "Auth:MaxVerificationsPerIp=5".</param>
    public static async Task<AuthTestServer> StartAsync(
        Action<IServiceCollection>? configureServices = null, params string[] settings)
    {
        var server = new AuthTestServer();
        server._app = ServerApp.Create(
            new[] { "--urls=http://127.0.0.1:0", server._database.ServerArgument }
                .Concat(settings.Select(setting => "--" + setting)).ToArray(),
            services =>
            {
                services.AddSingleton<TimeProvider>(server.Clock);
                services.AddSingleton<IEmailSender>(server.Mail);
                configureServices?.Invoke(services);
            });
        await server._app.StartAsync();
        server._http.BaseAddress = new Uri(server._app.Urls.First());
        return server;
    }

    public Uri HttpAddress => _http.BaseAddress!;

    public Uri SocketAddress => new UriBuilder(_http.BaseAddress!) { Scheme = "ws", Path = "/ws" }.Uri;

    /// <param name="forwardedFor">An "X-Forwarded-For" header, as a proxy on this machine would send.</param>
    public Task<Reply> RequestCodeAsync(string email, string? forwardedFor = null) =>
        PostAsync(
            AuthRoutes.RequestCode, ProtocolCodec.EncodeBody(new RequestCodeBody { Email = email }),
            forwardedFor: forwardedFor);

    public Task<Reply> VerifyAsync(string email, string code, string? username = null) =>
        PostAsync(
            AuthRoutes.Verify,
            ProtocolCodec.EncodeBody(new VerifyCodeBody { Email = email, Code = code, Username = username! }));

    public async Task<Reply> PostAsync(string path, string body, string contentType = "application/json", string? forwardedFor = null)
    {
        using var content = new StringContent(body, Encoding.UTF8, contentType);
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        if (forwardedFor != null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        using HttpResponseMessage response = await _http.SendAsync(request);
        return new Reply(response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers);
    }

    public async Task<HttpStatusCode> LogoutAsync(string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, AuthRoutes.Logout);
        if (token != null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using HttpResponseMessage response = await _http.SendAsync(request);
        return response.StatusCode;
    }

    /// <summary>Requests a code and uses it. The username is only needed the first time.</summary>
    public async Task<LoginResult> LogInAsync(string email, string? username = null)
    {
        Assert.Equal(HttpStatusCode.OK, (await RequestCodeAsync(email)).Status);
        Reply reply = await VerifyAsync(email, Mail.LastCode, username);
        return reply.Read<LoginResult>();
    }

    public async Task<T> QueryAsync<T>(Func<ChessDbContext, Task<T>> query)
    {
        await using AsyncServiceScope scope = _app.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ChessDbContext>());
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        _database.Dispose();
    }
}
