using Chess.Server.Auth;
using Microsoft.EntityFrameworkCore;

namespace Chess.Server.Data;

/// <summary>
/// Deletes rows that nothing needs any more: when the server starts, before it accepts players, and then
/// every hour. A failure is logged, and the next run tries again.
/// </summary>
public sealed class DatabaseCleanup : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>
    /// How long expired login codes and sessions are kept. A player who types a code too late is then
    /// told that it has expired, and not that there is none.
    /// </summary>
    public static readonly TimeSpan KeepExpired = TimeSpan.FromDays(1);

    /// <summary>How long after its start a cut-off match can still be told to a player.</summary>
    public static readonly TimeSpan KeepAbandoned = TimeSpan.FromDays(30);

    private readonly IServiceScopeFactory _scopes;
    private readonly AuthGate _gate;
    private readonly OpenMatchStore _openMatches;
    private readonly TimeProvider _time;
    private readonly ILogger<DatabaseCleanup> _logger;

    public DatabaseCleanup(
        IServiceScopeFactory scopes, AuthGate gate, OpenMatchStore openMatches, TimeProvider time,
        ILogger<DatabaseCleanup> logger)
    {
        _scopes = scopes;
        _gate = gate;
        _openMatches = openMatches;
        _time = time;
        _logger = logger;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await CleanAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            await Task.Delay(Interval, _time, stoppingToken);
            await CleanAsync(stoppingToken);
        }
    }

    private async Task CleanAsync(CancellationToken cancellationToken)
    {
        try
        {
            DateTimeOffset now = _time.GetUtcNow();
            DateTimeOffset expiredBefore = now - KeepExpired;

            // Inside the gate, so no login or logout is using these rows.
            (int codes, int sessions) = await _gate.RunAsync(
                async () =>
                {
                    await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
                    ChessDbContext db = OpenMatchStore.Context(scope.ServiceProvider);
                    return (
                        await db.LoginRequests
                            .Where(request => request.ExpiresAt < expiredBefore)
                            .ExecuteDeleteAsync(cancellationToken),
                        await db.Sessions
                            .Where(session => session.Revoked || session.ExpiresAt < expiredBefore)
                            .ExecuteDeleteAsync(cancellationToken));
                },
                cancellationToken);

            int matches = await _openMatches.RemoveAbandonedAsync(now - KeepAbandoned, cancellationToken);

            if (codes + sessions + matches > 0)
            {
                _logger.LogInformation(
                    "Cleanup: deleted {Codes} login codes, {Sessions} sessions and {Matches} cut-off matches.",
                    codes, sessions, matches);
            }
        }
        // An exception here would stop the whole server. Only the cancellation of a server stop may leave.
        catch (Exception exception) when (
            exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "The database cleanup failed. It runs again in an hour.");
        }
    }
}
