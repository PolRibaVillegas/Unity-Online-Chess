using Chess.Protocol.Messages;
using Chess.Server.Data;
using Chess.Server.Rating;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>Saving a finished match and both new ratings, in a real database file.</summary>
public sealed class MatchRecorderTests : IDisposable
{
    private static readonly DateTimeOffset Started = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Ended = Started.AddMinutes(7);

    // SQLite's code for a broken unique or foreign key rule.
    private const int ConstraintViolation = 19;

    private readonly TestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task AWin_SavesTheMatchAndBothRatings()
    {
        await using WebApplication app = await StartServerAsync();
        (int white, int black) = await AddPlayersAsync(app, 1200, 1200);

        RatingChange? change = Recorder(app).Record(Finished("m1", white, black, GameResults.White));

        Assert.Equal(new RatingChange(1200, 1216, 1200, 1184), change);
        Assert.Equal((1216, 1184), await EloOfAsync(app, white, black));

        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        MatchRecord saved = await Context(scope).Matches.SingleAsync();
        Assert.Equal("m1", saved.Id);
        Assert.Equal(white, saved.WhiteId);
        Assert.Equal(black, saved.BlackId);
        Assert.Equal(GameResults.White, saved.Result);
        Assert.Equal(GameOverReasons.Checkmate, saved.Reason);
        Assert.Null(saved.StartFen);
        Assert.Equal("e2e4 e7e5 d1h5", saved.Moves);
        Assert.Equal(Started, saved.StartedAt);
        Assert.Equal(Ended, saved.EndedAt);
        Assert.Equal((1200, 1200, 1216, 1184),
            (saved.WhiteEloBefore, saved.BlackEloBefore, saved.WhiteEloAfter, saved.BlackEloAfter));
        Assert.Equal(300, saved.InitialSeconds);
        Assert.Equal("300000 298512 291004", saved.MoveClocks);
        Assert.Equal((291_004L, 120_000L), (saved.WhiteMsLeft, saved.BlackMsLeft));
    }

    [Fact]
    public async Task MatchesSavedBeforeTheTimes_AreKeptWithoutThem()
    {
        // The database as the version before left it, with one match in it.
        Directory.CreateDirectory(Path.GetDirectoryName(_database.FilePath)!);
        var options = new DbContextOptionsBuilder<ChessDbContext>()
            .UseSqlite(DatabaseSetup.ConnectionString(_database.FilePath)).Options;
        await using (var old = new ChessDbContext(options))
        {
            await old.GetService<IMigrator>().MigrateAsync("AddOpenMatches");
            old.AddRange(new User("White", "white@example.com", Started), new User("Black", "black@example.com", Started));
            await old.SaveChangesAsync();
            await old.Database.ExecuteSqlRawAsync(
                "INSERT INTO Matches (Id, WhiteId, BlackId, Result, Reason, Moves, StartedAt, EndedAt, "
                + "WhiteEloBefore, BlackEloBefore, WhiteEloAfter, BlackEloAfter) "
                + "VALUES ('old', 1, 2, 'white', 'resignation', 'e2e4', 1, 2, 1200, 1200, 1216, 1184)");
        }

        await using WebApplication app = await StartServerAsync();

        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        MatchRecord saved = await Context(scope).Matches.SingleAsync();
        Assert.Equal(("old", "e2e4", 1216), (saved.Id, saved.Moves, saved.WhiteEloAfter));
        Assert.Null(saved.InitialSeconds);
        Assert.Null(saved.MoveClocks);
        Assert.Null(saved.WhiteMsLeft);
        Assert.Null(saved.BlackMsLeft);
    }

    [Fact]
    public async Task TheRatingsBefore_AreTheOnesInTheDatabase()
    {
        await using WebApplication app = await StartServerAsync();
        (int white, int black) = await AddPlayersAsync(app, 1400, 1200);

        RatingChange? change = Recorder(app).Record(Finished("m1", white, black, GameResults.Draw));

        // Worked out in EloServiceTests: 1391.688 → 1392 and 1208.312 → 1208.
        Assert.Equal(new RatingChange(1400, 1392, 1200, 1208), change);
        Assert.Equal((1392, 1208), await EloOfAsync(app, white, black));
    }

    [Fact]
    public async Task ASecondGame_StartsFromTheRatingsTheFirstOneLeft()
    {
        await using WebApplication app = await StartServerAsync();
        (int white, int black) = await AddPlayersAsync(app, 1200, 1200);
        MatchRecorder recorder = Recorder(app);

        recorder.Record(Finished("m1", white, black, GameResults.White));
        RatingChange? second = recorder.Record(Finished("m2", black, white, GameResults.Draw));

        // 1184 as white against 1216: E = 1 / (1 + 10^(32/400)) = 1 / 2.202264 = 0.454077,
        // so 32 × (0.5 - 0.454077) = 1.469: 1185.469 → 1185 and 1214.531 → 1215.
        Assert.Equal(new RatingChange(1184, 1185, 1216, 1215), second);
        Assert.Equal((1215, 1185), await EloOfAsync(app, white, black));
    }

    [Fact]
    public async Task TheSameMatch_IsSavedOnlyOnce()
    {
        await using WebApplication app = await StartServerAsync();
        (int white, int black) = await AddPlayersAsync(app, 1200, 1200);
        MatchRecorder recorder = Recorder(app);

        Assert.NotNull(recorder.Record(Finished("m1", white, black, GameResults.White)));
        Assert.Null(recorder.Record(Finished("m1", white, black, GameResults.White)));

        Assert.Equal((1216, 1184), await EloOfAsync(app, white, black));
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        Assert.Equal(1, await Context(scope).Matches.CountAsync());
    }

    [Fact]
    public async Task AMissingPlayer_SavesNothing()
    {
        await using WebApplication app = await StartServerAsync();
        (int white, _) = await AddPlayersAsync(app, 1200, 1200);

        Assert.Null(Recorder(app).Record(Finished("m1", white, 9999, GameResults.White)));

        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        ChessDbContext db = Context(scope);
        Assert.Empty(await db.Matches.ToListAsync());
        Assert.All(await db.Users.ToListAsync(), user => Assert.Equal(1200, user.Elo));
    }

    [Fact]
    public async Task AnUnknownResult_SavesNothing()
    {
        await using WebApplication app = await StartServerAsync();
        (int white, int black) = await AddPlayersAsync(app, 1200, 1200);

        Assert.Null(Recorder(app).Record(Finished("m1", white, black, "abandoned")));

        Assert.Equal((1200, 1200), await EloOfAsync(app, white, black));
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        Assert.Empty(await Context(scope).Matches.ToListAsync());
    }

    [Fact]
    public async Task ATestStartPosition_IsKept()
    {
        const string fen = "4k3/8/8/8/8/8/4P3/4K3 w - - 0 1";
        await using WebApplication app = await StartServerAsync();
        (int white, int black) = await AddPlayersAsync(app, 1200, 1200);

        Recorder(app).Record(Finished("m1", white, black, GameResults.Draw) with { StartFen = fen, Moves = "" });

        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        MatchRecord saved = await Context(scope).Matches.SingleAsync();
        Assert.Equal(fen, saved.StartFen);
        Assert.Equal("", saved.Moves);
    }

    [Fact]
    public async Task Restart_KeepsTheMatchAndTheRatings()
    {
        int white, black;
        await using (WebApplication first = await StartServerAsync())
        {
            (white, black) = await AddPlayersAsync(first, 1200, 1200);
            Recorder(first).Record(Finished("m1", white, black, GameResults.Black));
            await first.StopAsync();
        }

        await using WebApplication second = await StartServerAsync();

        Assert.Equal((1184, 1216), await EloOfAsync(second, white, black));
        await using AsyncServiceScope scope = second.Services.CreateAsyncScope();
        Assert.Equal("m1", (await Context(scope).Matches.SingleAsync()).Id);
    }

    [Fact]
    public async Task AUserWithMatches_CannotBeDeleted()
    {
        await using WebApplication app = await StartServerAsync();
        (int white, int black) = await AddPlayersAsync(app, 1200, 1200);
        Recorder(app).Record(Finished("m1", white, black, GameResults.White));

        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        ChessDbContext db = Context(scope);
        db.Users.Remove(await db.Users.SingleAsync(user => user.Id == white));

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        SqliteException cause = Assert.IsType<SqliteException>(error.InnerException);
        Assert.Equal(ConstraintViolation, cause.SqliteErrorCode);
    }

    private static FinishedMatch Finished(string id, int white, int black, string result) =>
        new(id, white, black, result, GameOverReasons.Checkmate, null, "e2e4 e7e5 d1h5", Started, Ended,
            new MatchTimes(300, "300000 298512 291004", 291_004, 120_000));

    private async Task<WebApplication> StartServerAsync()
    {
        WebApplication app = ServerApp.Create(new[] { "--urls=http://127.0.0.1:0", _database.ServerArgument }, RecordingEmailSender.Use);
        await app.StartAsync();
        return app;
    }

    private static MatchRecorder Recorder(WebApplication app) => app.Services.GetRequiredService<MatchRecorder>();

    private static ChessDbContext Context(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<ChessDbContext>();

    private static async Task<(int White, int Black)> AddPlayersAsync(WebApplication app, int whiteElo, int blackElo)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        ChessDbContext db = Context(scope);
        var white = new User("White", "white@example.com", Started) { Elo = whiteElo };
        var black = new User("Black", "black@example.com", Started) { Elo = blackElo };
        db.AddRange(white, black);
        await db.SaveChangesAsync();
        return (white.Id, black.Id);
    }

    /// <summary>Read with a new context, so the values come from the database and not from memory.</summary>
    private static async Task<(int White, int Black)> EloOfAsync(WebApplication app, int white, int black)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        ChessDbContext db = Context(scope);
        return ((await db.Users.FindAsync(white))!.Elo, (await db.Users.FindAsync(black))!.Elo);
    }
}
