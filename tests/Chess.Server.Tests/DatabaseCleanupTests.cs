using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Server.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Chess.Server.Tests;

/// <summary>What the cleanup deletes, and what it must keep.</summary>
public class DatabaseCleanupTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task TheHourlyRun_DeletesOnlyOldCodesAndUnusableSessions()
    {
        var time = new CleanupTime();
        await using RunningServer server = await StartAsync(time);
        DateTimeOffset keepLimit = time.GetUtcNow() + DatabaseCleanup.Interval - DatabaseCleanup.KeepExpired;
        await server.QueryAsync(async db =>
        {
            var user = new User("Alice", "alice@example.com", keepLimit);
            db.Add(new LoginRequest("old@example.com", new byte[] { 1 }, keepLimit, keepLimit - Minute));
            db.Add(new LoginRequest("recent@example.com", new byte[] { 2 }, keepLimit, keepLimit + Minute));
            db.Add(new Session(user, new byte[] { 1 }, keepLimit, keepLimit - Minute));
            db.Add(new Session(user, new byte[] { 2 }, keepLimit, keepLimit + Minute));
            db.Add(new Session(user, new byte[] { 3 }, keepLimit, keepLimit.AddDays(30)) { Revoked = true });
            db.Add(new Session(user, new byte[] { 4 }, keepLimit, keepLimit.AddDays(30)));
            return await db.SaveChangesAsync();
        });

        time.Advance(DatabaseCleanup.Interval - Minute);
        await Task.Delay(200);
        Assert.Equal(4, await server.QueryAsync(db => db.Sessions.CountAsync()));

        time.Advance(Minute);
        await WaitForAsync(async () => await server.QueryAsync(db => db.Sessions.CountAsync()) == 2);

        Assert.Equal("recent@example.com",
            Assert.Single(await server.QueryAsync(db => db.LoginRequests.ToListAsync())).Email);
        Assert.Equal(new byte[] { 2, 4 },
            (await server.QueryAsync(db => db.Sessions.ToListAsync())).Select(s => s.TokenHash[0]).Order());
        Assert.Equal(1, await server.QueryAsync(db => db.Users.CountAsync()));
    }

    [Fact]
    public async Task CutOffMatches_AreForgottenAfter30Days_AndPlayedOnesAreKept()
    {
        var time = new CleanupTime();
        await using RunningServer server = await StartAsync(time);
        await AddOpenMatchAsync(server, "old", time.GetUtcNow() - DatabaseCleanup.KeepAbandoned + Minute);
        await AddOpenMatchAsync(server, "recent", time.GetUtcNow() - TimeSpan.FromDays(29));
        await server.RestartAsync();
        Assert.Equal(2, await server.QueryAsync(db => db.OpenMatches.CountAsync()));

        // Not left over from an earlier run, so this one is being played, however old it looks.
        await AddOpenMatchAsync(server, "playing", time.GetUtcNow() - TimeSpan.FromDays(99));

        time.Advance(DatabaseCleanup.Interval);
        await WaitForAsync(async () => await server.QueryAsync(db => db.OpenMatches.CountAsync()) == 2);

        Assert.Equal(new[] { "playing", "recent" },
            (await server.QueryAsync(db => db.OpenMatches.ToListAsync())).Select(match => match.Id).Order());

        // The player is not told about the forgotten match either, without a restart in between.
        using ClientWebSocket oldPlayer = await LogInAsync(server, "old-white");
        await oldPlayer.AssertAnswersPingAsync();
        using ClientWebSocket recentPlayer = await LogInAsync(server, "recent-white");
        Assert.Equal(MessageTypes.MatchAbandoned, (await recentPlayer.ReceiveMessageAsync()).Type);
    }

    [Fact]
    public async Task TheStart_CleansBeforePlayersAreAccepted()
    {
        await using RunningServer server = await RunningServer.StartAsync();
        await server.CreateSessionAsync("Alice", lifetime: TimeSpan.FromDays(-2));
        string valid = await server.CreateSessionAsync("Alice");

        await server.RestartAsync();

        Assert.Equal(1, await server.QueryAsync(db => db.Sessions.CountAsync()));
        using ClientWebSocket client = await server.ConnectAuthenticatedAsync(valid);
    }

    [Fact]
    public async Task ALockedDatabase_IsLogged_AndTheNextRunCleans()
    {
        var time = new CleanupTime();
        var logs = new RecordingLogs();
        await using RunningServer server = await StartAsync(time, logs);
        await server.CreateSessionAsync("Alice", revoked: true);

        using (server.LockDatabase())
        {
            time.Advance(DatabaseCleanup.Interval);
            await WaitForAsync(() => Task.FromResult(
                logs.Failures.Any(line => line.Contains("The database cleanup failed"))));
        }

        Assert.Equal(1, await server.QueryAsync(db => db.Sessions.CountAsync()));

        // The next wait starts just after the failure is logged, so the time moves until it is over.
        await WaitForAsync(async () =>
        {
            time.Advance(DatabaseCleanup.Interval);
            return await server.QueryAsync(db => db.Sessions.CountAsync()) == 0;
        });
    }

    private static Task<RunningServer> StartAsync(CleanupTime time, RecordingLogs? logs = null) =>
        RunningServer.StartAsync(configureServices: services =>
        {
            services.AddSingleton<TimeProvider>(time);
            if (logs != null) services.AddSingleton<ILoggerProvider>(logs);
        });

    private static Task<int> AddOpenMatchAsync(RunningServer server, string id, DateTimeOffset startedAt) =>
        server.QueryAsync(async db =>
        {
            var white = new User(id + "-white", id + "-white@example.com", startedAt);
            var black = new User(id + "-black", id + "-black@example.com", startedAt);
            db.AddRange(white, black);
            await db.SaveChangesAsync();
            db.Add(new OpenMatch(id, white.Id, black.Id, startedAt));
            return await db.SaveChangesAsync();
        });

    private static async Task<ClientWebSocket> LogInAsync(RunningServer server, string username) =>
        await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync(username));

    private static async Task WaitForAsync(Func<Task<bool>> condition)
    {
        for (int i = 0; i < 500; i++)
        {
            if (await condition()) return;
            await Task.Delay(20);
        }

        Assert.Fail("Gave up waiting for the cleanup.");
    }

    /// <summary>Moves the date together with the timers.</summary>
    private sealed class CleanupTime : TimeProvider
    {
        private readonly FakeTime _timers = new();
        private readonly DateTimeOffset _start = DateTimeOffset.UtcNow;

        public override long TimestampFrequency => _timers.TimestampFrequency;

        public override DateTimeOffset GetUtcNow() => _start + TimeSpan.FromTicks(_timers.GetTimestamp());

        public override long GetTimestamp() => _timers.GetTimestamp();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            _timers.CreateTimer(callback, state, dueTime, period);

        public void Advance(TimeSpan time) => _timers.Advance(time);
    }
}
