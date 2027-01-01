using System.Diagnostics;
using System.Diagnostics.Metrics;
using Chess.Protocol.Messages;
using Chess.Server;
using Chess.Server.Auth;
using Chess.Server.Data;
using Chess.Server.Matchmaking;
using Chess.Server.Networking;
using Chess.Server.Rating;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Chess.Bots;

internal sealed record StressOptions
{
    /// <summary>Matches that should be going on at once.</summary>
    public int Matches { get; init; } = 50;

    /// <summary>
    /// A tenth more than two per match: some are always between games, and without them there would
    /// be fewer matches than asked for.
    /// </summary>
    public int Bots => 2 * (Matches + (Matches + 9) / 10);

    /// <summary>How many only watch. They choose among the best matches, so a few matches have many viewers.</summary>
    public int Viewers { get; init; } = 100;

    public TimeSpan Duration { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>The average time a bot thinks. Each move takes from half of it to one and a half times.</summary>
    public TimeSpan MoveDelay { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Off for a run that shares the computer with other tests.</summary>
    public bool CheckSpeedAndMemory { get; init; } = true;
}

/// <summary>
/// Runs a server of its own, with a temporary database, lets the bots play on it, and then checks that
/// nothing went wrong and nothing was left behind.
/// </summary>
internal static class StressTest
{
    // The bots get their sessions from the database, so nothing here sends an email.
    private sealed class NoEmails : IEmailSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The stress test sends no emails.");
    }

    private const double MoveLimit99 = 100;
    private const double MoveLimit = 1000;

    // What may stay in use after everybody has left, such as buffers that are kept to be used again. It was
    // 14 MB after 227 matches and also after 502, so it does not grow with the matches.
    private const double LeftoverMegabytes = 20;

    // All the games start together and grow at the same time, so memory takes some minutes to settle.
    private static readonly TimeSpan MemoryNeeds = TimeSpan.FromMinutes(10);

    /// <returns>The run, whose failures are empty if it passed.</returns>
    public static async Task<StressStats> RunAsync(StressOptions options, Action<string> print)
    {
        string folder = Path.Combine(Path.GetTempPath(), "chess-bots-" + Guid.NewGuid().ToString("N"));
        string database = Path.GetFullPath(Path.Combine(folder, "chess.db"));
        var stats = new StressStats();
        try
        {
            await using WebApplication app = ServerApp.Create(
                new[]
                {
                    // The build copies the server's appsettings.json next to this program.
                    "--contentRoot=" + AppContext.BaseDirectory,
                    "--urls=http://127.0.0.1:0",
                    "--Database:Path=" + database,
                    // All the bots share this computer's address.
                    "--WebSocket:MaxConnectionsPerAddress=1000"
                },
                services => services
                    .AddSingleton<IEmailSender, NoEmails>()
                    .AddLogging(logging => logging.ClearProviders().AddProvider(new FailureLogs(stats))));
            using MeterListener listener = Listen(app, stats);
            app.Services.GetRequiredService<Matchmaker>().ResultDecided += over => stats.ServerDecided(over.MatchId);
            await app.StartAsync();

            // The server handles Ctrl+C itself: it closes every connection, but does not end this program.
            using (app.Lifetime.ApplicationStopping.Register(stats.Interrupt))
            {
                double before = MemoryInUse(options);
                await PlayAsync(app, options, stats, print);
                if (!stats.Interrupted) await CheckNothingIsLeftAsync(app, stats);
                if (!stats.Interrupted && options.CheckSpeedAndMemory)
                {
                    double after = MemoryInUse(options);
                    print(FormattableString.Invariant(
                        $"Memory in use: {before:0.0} MB before the bots, {after:0.0} MB after everybody left."));
                    if (after > before + LeftoverMegabytes) stats.Fail("Memory is still in use after everybody left.");
                }

                if (!stats.Interrupted) await CheckDatabaseAsync(app, stats, print);
            }

            await app.StopAsync();
        }
        finally
        {
            using (var connection = new SqliteConnection(DatabaseSetup.ConnectionString(database)))
            {
                SqliteConnection.ClearPool(connection);
            }

            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        if (stats.Interrupted) return stats;

        print("Move confirmed after: " + stats.Moves);
        foreach (string slow in stats.SlowMoves.Take(20)) print("  slow move at " + slow);
        if (stats.SlowMoves.Count > 20) print($"  ... and {stats.SlowMoves.Count - 20} more slow moves.");
        print("Wait for the lock:    " + stats.LockWaits);
        print("Lock held for:        " + stats.LockHolds);
        print($"Messages received: {stats.Messages}. Times a bot left: {stats.Departures}. " +
            $"Refusals because both players acted at once: {stats.Refusals}. " +
            $"Results that arrived while leaving: {stats.UnseenResults.Count}.");

        print($"Matches watched: {stats.WatchesStarted}, to the end: {stats.WatchesFinished}, refused: {stats.WatchesRefused}. " +
            $"Times a viewer left: {stats.ViewerDepartures}. Times a player was told the number of viewers: {stats.TimesViewersTold}.");

        if (options.Viewers > 0 && (stats.WatchesFinished == 0 || stats.TimesViewersTold == 0))
            stats.Fail("No match was watched to the end, or no player was told about viewers.");

        if (options.CheckSpeedAndMemory)
        {
            if (stats.Moves.Percentile(0.99) > MoveLimit99) stats.Fail($"More than 1% of the moves took over {MoveLimit99} ms.");
            if (stats.Moves.Max > MoveLimit) stats.Fail($"A move took over {MoveLimit} ms.");
        }

        return stats;
    }

    private static async Task PlayAsync(
        WebApplication app, StressOptions options, StressStats stats, Action<string> print)
    {
        List<string> tokens = await CreateAccountsAsync(app, options.Bots + options.Viewers);
        Uri address = new UriBuilder(app.Urls.First()) { Scheme = "ws", Path = "/ws" }.Uri;
        var matchmaker = app.Services.GetRequiredService<Matchmaker>();

        using var stop = new CancellationTokenSource();
        using var giveUp = new CancellationTokenSource();
        List<Bot> bots = tokens
            .Take(options.Bots)
            .Select((token, i) => new Bot(NameOf(i), token, address, options, stats))
            .ToList();
        List<Task> running = bots.Select(bot => Task.Run(() => bot.RunAsync(stop.Token, giveUp.Token))).ToList();

        List<Viewer> viewers = tokens
            .Skip(options.Bots)
            .Select((token, i) => new Viewer(NameOf(options.Bots + i), token, address, stats))
            .ToList();
        // They keep watching while the bots resign, and see those results too.
        using var stopWatching = new CancellationTokenSource();
        List<Task> watching = viewers.Select(viewer => Task.Run(() => viewer.RunAsync(stopWatching.Token))).ToList();

        var clock = Stopwatch.StartNew();
        TimeSpan every = TimeSpan.FromSeconds(Math.Clamp(options.Duration.TotalSeconds / 20, 1, 30));
        TimeSpan nextLine = every;
        var active = new List<int>();
        var memory = new List<double>();
        while (clock.Elapsed < options.Duration && !stats.Interrupted)
        {
            await Task.Delay(250);
            active.Add(matchmaker.ActiveMatchCount);
            if (clock.Elapsed < nextLine) continue;

            nextLine += every;

            double megabytes = MemoryInUse(options);
            memory.Add(megabytes);
            using var process = Process.GetCurrentProcess();
            print(FormattableString.Invariant(
                $"{clock.Elapsed:mm\\:ss}  matches: {active[^1]}, viewers: {matchmaker.ViewerCount}, finished: {stats.Decided.Count}, moves: {stats.Moves.Count}, 99% within {stats.Moves.Percentile(0.99):0} ms, memory: {megabytes:0.0} MB, moves held by viewers: {viewers.Sum(viewer => viewer.MovesHeld)}, handles: {process.HandleCount}, threads: {process.Threads.Count}, failures: {stats.FailureCount}"));
        }

        if (stats.Interrupted)
        {
            giveUp.Cancel();
            stopWatching.Cancel();
            await Task.WhenAll(running);
            await Task.WhenAll(watching);
            return;
        }

        // Without the start, when everybody is still looking for the first game.
        List<int> settled = active.Skip(active.Count / 10).ToList();
        print($"Matches at once: {settled.Min()} to {settled.Max()}, {settled.Average():0} on average.");
        if (options.CheckSpeedAndMemory)
        {
            if (settled.Average() < options.Matches) stats.Fail($"Fewer than {options.Matches} matches were played at once.");
            CheckMemory(memory, options, stats, print);
        }

        print("Stopping: the bots resign their games.");
        stop.Cancel();
        try
        {
            await Task.WhenAll(running).WaitAsync(TimeSpan.FromSeconds(60));
        }
        catch (TimeoutException)
        {
            for (int i = 0; i < bots.Count; i++)
            {
                if (!running[i].IsCompleted) stats.Fail("Did not finish. " + bots[i].Status);
            }

            giveUp.Cancel();
            await Task.WhenAll(running);
        }

        stopWatching.Cancel();
        await Task.WhenAll(watching);
    }

    // Only what is still in use after a full collection: garbage is not a leak. A full collection stops the
    // whole process, so not when other tests run in it.
    private static double MemoryInUse(StressOptions options) =>
        GC.GetTotalMemory(forceFullCollection: options.CheckSpeedAndMemory) / 1e6;

    // The average of the last quarter against that of the second one: the first is still warming up.
    private static void CheckMemory(
        List<double> memory, StressOptions options, StressStats stats, Action<string> print)
    {
        int quarter = memory.Count / 4;
        if (quarter == 0) return;

        double early = memory.Skip(quarter).Take(quarter).Average();
        double late = memory.TakeLast(quarter).Average();
        print(FormattableString.Invariant($"Memory in use: {early:0.0} MB early, {late:0.0} MB at the end."));

        // A viewer keeps every position of its match, and many watch the same one. So the memory goes up with
        // the length of a few matches, and down when they end. What is left at the end is checked instead.
        if (options.Viewers > 0) print("Not judged: it depends on the matches being watched.");
        else if (options.Duration < MemoryNeeds) print($"Not judged: that needs {MemoryNeeds.TotalMinutes} minutes or more.");
        else if (late > early * 1.1 + 3) stats.Fail("The memory in use kept growing.");
    }

    private static async Task CheckNothingIsLeftAsync(WebApplication app, StressStats stats)
    {
        var matchmaker = app.Services.GetRequiredService<Matchmaker>();
        var connections = app.Services.GetRequiredService<ConnectionManager>();
        var queue = app.Services.GetRequiredService<MatchmakingQueue>();

        // The server may still be handling the last closes.
        for (int i = 0; i < 100 && connections.Count > 0; i++) await Task.Delay(100);

        if (matchmaker.ActiveMatchCount != 0) stats.Fail($"{matchmaker.ActiveMatchCount} matches are left.");
        if (matchmaker.ViewerCount != 0) stats.Fail($"{matchmaker.ViewerCount} viewers are left.");
        if (connections.Count != 0) stats.Fail($"{connections.Count} connections are left.");
        if (queue.Count != 0) stats.Fail($"{queue.Count} players are left in the queue.");
    }

    private static async Task CheckDatabaseAsync(WebApplication app, StressStats stats, Action<string> print)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
        int open = await db.OpenMatches.CountAsync();
        if (open != 0) stats.Fail($"{open} rows are left in OpenMatches.");

        List<MatchRecord> matches = await db.Matches.AsNoTracking().ToListAsync();
        Dictionary<int, int> elo = await db.Users.ToDictionaryAsync(user => user.Id, _ => User.StartingElo);
        var saved = matches.ToDictionary(match => match.Id);

        foreach (string id in stats.StartedMatches.Keys.Where(id => !saved.ContainsKey(id)))
        {
            stats.Fail($"Match {id} was played but not saved.");
        }

        foreach (var (id, times) in stats.Decided)
        {
            if (times != 1) stats.Fail($"Match {id} was decided {times} times.");
        }

        if (stats.Decided.Count != matches.Count)
        {
            stats.Fail($"The server decided {stats.Decided.Count} matches and saved {matches.Count}.");
        }

        foreach (var (id, told) in stats.Results)
        {
            if (saved.TryGetValue(id, out MatchRecord? match)
                && told != $"{match.Result} {match.Reason} {match.WhiteEloAfter}/{match.BlackEloAfter}")
            {
                stats.Fail($"Match {id} was saved with another result than the players were told ({told}).");
            }
        }

        foreach (var (id, seen) in stats.WatchedMatches)
        {
            if (!saved.TryGetValue(id, out MatchRecord? match))
                stats.Fail($"Match {id} was watched to the end but not saved.");
            else if (seen.Result != $"{match.Result} {match.Reason} {match.WhiteEloAfter}/{match.BlackEloAfter}")
                stats.Fail($"Match {id} was saved with another result than its viewers saw ({seen.Result}).");
            else if (seen.Moves != match.Moves)
                stats.Fail($"Match {id} was saved with other moves than its viewers saw.");
        }

        // Every game must start from the ratings that the earlier ones left, and be rated by the formula.
        foreach (MatchRecord match in matches.OrderBy(match => match.EndedAt))
        {
            EloUpdate expected = EloService.Update(match.WhiteEloBefore, match.BlackEloBefore, match.Result);
            if (match.WhiteEloBefore != elo[match.WhiteId] || match.BlackEloBefore != elo[match.BlackId]
                || match.WhiteEloAfter != expected.WhiteAfter || match.BlackEloAfter != expected.BlackAfter)
            {
                stats.Fail($"The Elo of match {match.Id} does not add up.");
            }

            elo[match.WhiteId] = match.WhiteEloAfter;
            elo[match.BlackId] = match.BlackEloAfter;
        }

        List<User> users = await db.Users.AsNoTracking().ToListAsync();
        Dictionary<int, string> names = users.ToDictionary(user => user.Id, user => user.Username);
        foreach (MatchRecord match in matches)
        {
            foreach (string bot in new[] { names[match.WhiteId], names[match.BlackId] })
            {
                if (!stats.WasTold(bot, match.Id) && !stats.WasLeaving(bot, match.EndedAt))
                {
                    stats.Fail($"{bot} was never told the result of match {match.Id} ({match.Reason}).");
                }
            }
        }

        foreach (User user in users)
        {
            if (user.Elo != elo[user.Id]) stats.Fail($"{user.Username} has {user.Elo} Elo instead of {elo[user.Id]}.");
        }

        print($"Matches saved: {matches.Count}. " + string.Join(", ", matches
            .GroupBy(match => match.Reason)
            .OrderByDescending(group => group.Count())
            .Select(group => $"{group.Key}: {group.Count()}")) + ".");
        print($"Total Elo: {elo.Values.Sum()}, with {elo.Count} players who started at {User.StartingElo}.");
    }

    private static string NameOf(int index) => $"Bot{index + 1}";

    // Straight into the database: the email codes and login limits are not what this test is about.
    private static async Task<List<string>> CreateAccountsAsync(WebApplication app, int count)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var tokens = new List<string>();
        for (int i = 0; i < count; i++)
        {
            string token = Guid.NewGuid().ToString("N");
            var user = new User(NameOf(i), NameOf(i) + "@example.com", now);
            db.Sessions.Add(new Session(user, LoginSecrets.HashToken(token), now, now.AddDays(1)));
            tokens.Add(token);
        }

        await db.SaveChangesAsync();
        return tokens;
    }

    private static MeterListener Listen(WebApplication app, StressStats stats)
    {
        // Only this server's meter: other servers can run in the same process.
        var factory = app.Services.GetRequiredService<IMeterFactory>();
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, self) =>
            {
                if (!ReferenceEquals(instrument.Meter.Scope, factory)) return;
                if (instrument.Name == TimedLock.WaitName) self.EnableMeasurementEvents(instrument, stats.LockWaits);
                if (instrument.Name == TimedLock.HoldName) self.EnableMeasurementEvents(instrument, stats.LockHolds);
            }
        };
        listener.SetMeasurementEventCallback<double>((_, value, _, state) => ((Durations)state!).Add(value));
        listener.Start();
        return listener;
    }

    /// <summary>Turns the server's errors into failures. Every line is built, as it would be for the console.</summary>
    private sealed class FailureLogs(StressStats stats) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            string line = formatter(state, exception);
            if (logLevel >= LogLevel.Error) stats.Fail($"The server logged an error: {line} {exception}");
        }

        public void Dispose()
        {
        }
    }
}
