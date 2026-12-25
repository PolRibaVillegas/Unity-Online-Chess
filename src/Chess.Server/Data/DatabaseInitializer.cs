using Microsoft.EntityFrameworkCore;

namespace Chess.Server.Data;

/// <summary>Creates the database, or brings it up to date, when the server starts.</summary>
internal sealed class DatabaseInitializer : IHostedService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(IServiceProvider services, ILogger<DatabaseInitializer> logger)
    {
        _services = services;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        string path = DatabaseSetup.FullPath(_services);
        _logger.LogInformation("Database file: {Path}", path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();
        var database = db.Database;

        string[] pending = (await database.GetPendingMigrationsAsync(cancellationToken)).ToArray();
        await database.MigrateAsync(cancellationToken);

        _logger.LogInformation(
            "Database ready. Migrations applied now: {Migrations}",
            pending.Length == 0 ? "none" : string.Join(", ", pending));

        await _services.GetRequiredService<OpenMatchStore>().LoadAbandonedAsync(db, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
