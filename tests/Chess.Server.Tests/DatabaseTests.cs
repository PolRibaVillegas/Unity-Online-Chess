using Chess.Server.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Chess.Server.Tests;

/// <summary>The database as the real server sets it up.</summary>
public sealed class DatabaseTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    // SQLite's code for a broken unique or foreign key rule.
    private const int ConstraintViolation = 19;

    private readonly TestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Startup_CreatesTheDatabaseAndAppliesTheMigrations()
    {
        Assert.False(File.Exists(_database.FilePath));

        await using WebApplication app = await StartServerAsync();
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        ChessDbContext db = Context(scope);

        Assert.True(File.Exists(_database.FilePath));
        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task Model_HasNoChangesMissingFromTheMigrations()
    {
        await using WebApplication app = await StartServerAsync();
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();

        Assert.False(Context(scope).Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Restart_KeepsTheData()
    {
        await using (WebApplication first = await StartServerAsync())
        {
            await SaveAsync(first, new User("Alice", "alice@example.com", Now));
            await first.StopAsync();
        }

        await using WebApplication second = await StartServerAsync();
        await using AsyncServiceScope scope = second.Services.CreateAsyncScope();

        User user = await Context(scope).Users.SingleAsync();
        Assert.Equal("Alice", user.Username);
    }

    [Fact]
    public async Task NewUser_KeepsTheTypedNameAndStartsAt1200()
    {
        await using WebApplication app = await StartServerAsync();
        await SaveAsync(app, new User("PolR", "  Pol@Example.COM ", Now));

        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        User user = await Context(scope).Users.SingleAsync();

        Assert.Equal("PolR", user.Username);
        Assert.Equal("polr", user.UsernameNormalized);
        Assert.Equal("pol@example.com", user.Email);
        Assert.Equal(1200, user.Elo);
        Assert.Equal(Now, user.CreatedAt);
    }

    [Fact]
    public async Task Usernames_AreUniqueIgnoringCapitals()
    {
        await using WebApplication app = await StartServerAsync();
        await SaveAsync(app, new User("Pol", "first@example.com", Now));

        await AssertConstraintAsync(app, new User("pOL", "second@example.com", Now));
    }

    [Fact]
    public async Task Emails_AreUniqueIgnoringCapitalsAndOuterSpaces()
    {
        await using WebApplication app = await StartServerAsync();
        await SaveAsync(app, new User("first", "pol@example.com", Now));

        await AssertConstraintAsync(app, new User("second", " POL@example.com ", Now));
    }

    [Fact]
    public async Task SessionTokenHashes_AreUnique()
    {
        await using WebApplication app = await StartServerAsync();
        var user = new User("Alice", "alice@example.com", Now);
        await SaveAsync(app, user);
        await SaveAsync(app, new Session(user.Id, new byte[] { 1, 2, 3 }, Now, Now.AddDays(30)));

        await AssertConstraintAsync(app, new Session(user.Id, new byte[] { 1, 2, 3 }, Now, Now.AddDays(30)));
    }

    [Fact]
    public async Task Session_NeedsAnExistingUser()
    {
        await using WebApplication app = await StartServerAsync();

        await AssertConstraintAsync(app, new Session(999, new byte[] { 1 }, Now, Now.AddDays(30)));
    }

    [Fact]
    public async Task Times_AreStoredAsUnixMillisecondsAndCanBeComparedInQueries()
    {
        await using WebApplication app = await StartServerAsync();
        // Written with a +01:00 offset, to check that the same instant comes back.
        DateTimeOffset localNow = Now.ToOffset(TimeSpan.FromHours(1));
        await SaveAsync(app, new LoginRequest(
            "old@example.com", new byte[] { 1 }, localNow.AddMinutes(-10), localNow.AddMinutes(-6)));
        await SaveAsync(app, new LoginRequest(
            "late@example.com", new byte[] { 2 }, localNow, localNow.AddMinutes(4)));
        await SaveAsync(app, new LoginRequest(
            "soon@example.com", new byte[] { 3 }, localNow, localNow.AddMinutes(2)));

        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        ChessDbContext db = Context(scope);

        List<LoginRequest> active = await db.LoginRequests
            .Where(r => r.ExpiresAt > Now)
            .OrderBy(r => r.ExpiresAt)
            .ToListAsync();
        long stored = await db.Database
            .SqlQuery<long>($"SELECT ExpiresAt AS Value FROM LoginRequests WHERE Email = 'late@example.com'")
            .SingleAsync();

        Assert.Equal(new[] { "soon@example.com", "late@example.com" }, active.Select(r => r.Email));
        Assert.Equal(Now.AddMinutes(4), active[1].ExpiresAt);
        Assert.Equal(TimeSpan.Zero, active[1].ExpiresAt.Offset);
        Assert.Equal(Now.AddMinutes(4).ToUnixTimeMilliseconds(), stored);
    }

    private async Task<WebApplication> StartServerAsync()
    {
        WebApplication app = ServerApp.Create(new[] { "--urls=http://127.0.0.1:0", _database.ServerArgument }, RecordingEmailSender.Use);
        await app.StartAsync();
        return app;
    }

    private static ChessDbContext Context(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<ChessDbContext>();

    /// <summary>Saves with a new context, so later reads come from the database and not from memory.</summary>
    private static async Task SaveAsync(WebApplication app, object entity)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        ChessDbContext db = Context(scope);
        db.Add(entity);
        await db.SaveChangesAsync();
    }

    private static async Task AssertConstraintAsync(WebApplication app, object entity)
    {
        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(app, entity));

        SqliteException cause = Assert.IsType<SqliteException>(error.InnerException);
        Assert.Equal(ConstraintViolation, cause.SqliteErrorCode);
    }
}
