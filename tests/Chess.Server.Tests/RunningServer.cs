using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Threading.Channels;
using Chess.Protocol;
using Chess.Protocol.Auth;
using Chess.Protocol.Messages;
using Chess.Server.Auth;
using Chess.Server.Data;
using Chess.Server.Matchmaking;
using Chess.Server.Networking;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>The real server on a free local port, so the tests use real sockets.</summary>
internal sealed class RunningServer : IAsyncDisposable
{
    private readonly TestDatabase _database;
    private readonly string[] _args;
    private readonly Action<IServiceCollection>? _configureServices;
    private WebApplication _app = null!;
    private readonly Channel<DisconnectReason> _disconnects = Channel.CreateUnbounded<DisconnectReason>();

    private RunningServer(TestDatabase database, string[] args, Action<IServiceCollection>? configureServices)
    {
        _database = database;
        _args = args;
        _configureServices = configureServices;
    }

    private async Task RunAsync(params string[] moreArgs)
    {
        WebApplication app = ServerApp.Create(_args.Concat(moreArgs).ToArray(), services =>
        {
            RecordingEmailSender.Use(services);
            _configureServices?.Invoke(services);
        });
        _app = app;
        Connections = app.Services.GetRequiredService<ConnectionManager>();
        Queue = app.Services.GetRequiredService<MatchmakingQueue>();
        Matchmaker = app.Services.GetRequiredService<Matchmaker>();
        Connections.Disconnected += (_, reason) => _disconnects.Writer.TryWrite(reason);
        await app.StartAsync();
    }

    /// <summary>Stops the server and starts a new one with the same address and database.</summary>
    public async Task RestartAsync()
    {
        string address = _app.Urls.First();
        await _app.StopAsync();
        await _app.DisposeAsync();

        // Another test can take the port for a moment.
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await RunAsync("--urls=" + address);
                return;
            }
            catch (IOException) when (attempt < 20)
            {
                await _app.DisposeAsync();
                await Task.Delay(250);
            }
        }
    }

    public ConnectionManager Connections { get; private set; } = null!;

    public MatchmakingQueue Queue { get; private set; } = null!;

    public Matchmaker Matchmaker { get; private set; } = null!;

    public Uri HttpAddress => new(_app.Urls.First());

    public Uri SocketAddress => new UriBuilder(HttpAddress) { Scheme = "ws", Path = "/ws" }.Uri;

    /// <param name="heartbeatTimeout">The default is long, so that it cannot affect unrelated tests.</param>
    /// <param name="authenticationTimeout">Long by default, for the same reason.</param>
    /// <param name="settings">Other settings, such as "WebSocket:MessageBurst=5".</param>
    public static async Task<RunningServer> StartAsync(
        string heartbeatTimeout = "00:00:30",
        string authenticationTimeout = "00:00:30",
        Action<IServiceCollection>? configureServices = null,
        params string[] settings)
    {
        var database = new TestDatabase();
        var server = new RunningServer(database, new[]
        {
            database.ServerArgument,
            "--urls=http://127.0.0.1:0",
            "--WebSocket:HeartbeatTimeout=" + heartbeatTimeout,
            "--WebSocket:AuthenticationTimeout=" + authenticationTimeout,
            "--WebSocket:CloseTimeout=00:00:02",
            "--WebSocket:MaxMessageBytes=8192",
            // Only the tests about this pause want it.
            "--Matchmaking:TimeBetweenMatches=00:00:00"
        }.Concat(settings.Select(setting => "--" + setting)).ToArray(), configureServices);
        await server.RunAsync();
        return server;
    }

    /// <param name="forwardedFor">An "X-Forwarded-For" header, as a proxy on this machine would send.</param>
    public async Task<ClientWebSocket> ConnectAsync(string? forwardedFor = null)
    {
        var client = new ClientWebSocket();
        client.Options.CollectHttpResponseDetails = true;
        if (forwardedFor != null) client.Options.SetRequestHeader("X-Forwarded-For", forwardedFor);
        using var timeout = TestClient.Timeout();
        await client.ConnectAsync(SocketAddress, timeout.Token);
        return client;
    }

    /// <summary>
    /// Writes a new session straight into the database, without the email flow, and returns its token.
    /// The account is created the first time a name is used.
    /// </summary>
    public async Task<string> CreateSessionAsync(
        string username = "Tester", TimeSpan? lifetime = null, bool revoked = false)
    {
        await using AsyncServiceScope scope = _app.Services.CreateAsyncScope();
        ChessDbContext db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        string normalized = AccountNormalizer.Username(username);
        User user = await db.Users.SingleOrDefaultAsync(u => u.UsernameNormalized == normalized)
            ?? new User(username, normalized + "@example.com", now);
        string token = Guid.NewGuid().ToString("N");
        db.Sessions.Add(new Session(user, LoginSecrets.HashToken(token), now, now + (lifetime ?? TimeSpan.FromDays(30)))
        {
            Revoked = revoked
        });
        await db.SaveChangesAsync();

        return token;
    }

    /// <summary>Reads the database with a new context, so nothing comes from memory.</summary>
    public async Task<T> QueryAsync<T>(Func<ChessDbContext, Task<T>> query)
    {
        await using AsyncServiceScope scope = _app.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ChessDbContext>());
    }

    /// <summary>Holds the database's write lock, like another program would, until the result is disposed.</summary>
    public IDisposable LockDatabase()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _database.FilePath, Pooling = false
        }.ToString());
        connection.Open();
        // Takes the write lock at once. Closing the connection undoes it.
        connection.BeginTransaction();
        return connection;
    }

    /// <summary>Makes every token check fail, like a database that has broken.</summary>
    public async Task BreakSessionStorageAsync()
    {
        await using AsyncServiceScope scope = _app.Services.CreateAsyncScope();
        ChessDbContext db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE Sessions");
    }

    /// <summary>A raw connection that has logged in and read its "auth_ok".</summary>
    public async Task<ClientWebSocket> ConnectAuthenticatedAsync(string? token = null)
    {
        token ??= await CreateSessionAsync();
        ClientWebSocket client = await ConnectAsync();
        await client.SendAuthAsync(token);
        Assert.Equal(MessageTypes.AuthOk, (await client.ReceiveMessageAsync()).Type);
        return client;
    }

    public async Task LogOutAsync(string token)
    {
        using var http = new HttpClient { BaseAddress = HttpAddress, Timeout = TimeSpan.FromSeconds(10) };
        using var request = new HttpRequestMessage(HttpMethod.Post, AuthRoutes.Logout);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Waits until the server has ended a connection, and returns why.</summary>
    public async Task<DisconnectReason> NextDisconnectAsync()
    {
        using var timeout = TestClient.Timeout();
        return await _disconnects.Reader.ReadAsync(timeout.Token);
    }

    public bool HasPendingDisconnect => _disconnects.Reader.TryPeek(out _);

    public Task StopAsync() => _app.StopAsync();

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _database.Dispose();
    }
}
