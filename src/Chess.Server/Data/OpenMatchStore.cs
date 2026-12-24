using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Chess.Server.Data;

/// <summary>
/// Remembers in the database which matches are being played, so that after a stop or a crash the players
/// can be told that their match is gone. A database failure is logged and never stops a match or a login:
/// only that explanation can be lost, or arrive twice.
/// </summary>
public sealed class OpenMatchStore
{
    /// <summary>The cut-off matches a player has just been told about. <see cref="SaveToldAsync"/> saves it.</summary>
    public sealed record Told(int UserId, IReadOnlyList<string> MatchIds);

    /// <summary>How long a write may wait for the database file. At a match start, every match waits meanwhile.</summary>
    public static readonly TimeSpan SaveTimeout = TimeSpan.FromSeconds(2);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<OpenMatchStore> _logger;

    // The matches that an earlier run of the server left open, by the players who do not know it yet.
    private readonly ConcurrentDictionary<int, List<OpenMatch>> _abandoned = new();

    // Matches that are over but whose row could not be removed. Tried again with the next match.
    private readonly ConcurrentDictionary<string, bool> _leftovers = new();

    public OpenMatchStore(IServiceScopeFactory scopes, ILogger<OpenMatchStore> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    /// <summary>
    /// Reads the matches that were cut off. Called once, before the server accepts players: every row
    /// there is belongs to an earlier run.
    /// </summary>
    public async Task LoadAbandonedAsync(ChessDbContext db, CancellationToken cancellationToken)
    {
        // Normally removed when the second player is told, unless that write failed.
        await db.OpenMatches.Where(match => match.WhiteTold && match.BlackTold).ExecuteDeleteAsync(cancellationToken);

        List<OpenMatch> matches = await db.OpenMatches.AsNoTracking().ToListAsync(cancellationToken);
        foreach (OpenMatch match in matches)
        {
            if (!match.WhiteTold) _abandoned.GetOrAdd(match.WhiteId, _ => new List<OpenMatch>()).Add(match);
            if (!match.BlackTold) _abandoned.GetOrAdd(match.BlackId, _ => new List<OpenMatch>()).Add(match);
            _logger.LogInformation(
                "Match {MatchId} was cut off when the server stopped. No rating changes, and its players will be told.",
                match.Id);
        }
    }

    /// <summary>
    /// Remembers a match that is about to start, and removes the leftovers. It waits for the database, once
    /// for both, because every other match waits too.
    /// </summary>
    public void Open(string matchId, int whiteId, int blackId, DateTimeOffset startedAt)
    {
        string[] leftovers = _leftovers.Keys.ToArray();
        try
        {
            using IServiceScope scope = _scopes.CreateScope();
            ChessDbContext db = Context(scope.ServiceProvider);
            if (leftovers.Length > 0)
            {
                db.OpenMatches.RemoveRange(db.OpenMatches.Where(match => leftovers.Contains(match.Id)));
            }

            db.OpenMatches.Add(new OpenMatch(matchId, whiteId, blackId, startedAt));
            db.SaveChanges();
            foreach (string id in leftovers) _leftovers.TryRemove(id, out _);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception,
                "Match {MatchId} could not be remembered. It goes on, but a restart could not explain its end.",
                matchId);
        }
    }

    /// <summary>
    /// For a match that is over but was not saved, so its row is still there. The row is removed when the
    /// next match starts, because the database has probably just failed.
    /// </summary>
    public void Forget(string matchId) => _leftovers[matchId] = true;

    /// <summary>The newest cut-off match this player has not been told about, or null.</summary>
    public string? FindAbandoned(int userId) =>
        _abandoned.TryGetValue(userId, out List<OpenMatch>? matches) ? matches.MaxBy(match => match.StartedAt)!.Id : null;

    /// <summary>
    /// The player has been told about their cut-off match. Older ones, if any, are no longer news.
    /// Only in memory: the caller saves it with <see cref="SaveToldAsync"/>.
    /// </summary>
    public Told? MarkTold(int userId) =>
        _abandoned.TryRemove(userId, out List<OpenMatch>? matches)
            ? new Told(userId, matches.Select(match => match.Id).ToArray())
            : null;

    /// <summary>
    /// Saves that a player has been told. Each statement is atomic, so both players of a match can be saved
    /// at the same time.
    /// </summary>
    public async Task SaveToldAsync(Told told)
    {
        try
        {
            await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
            IQueryable<OpenMatch> matches = Context(scope.ServiceProvider).OpenMatches.Where(m => told.MatchIds.Contains(m.Id));
            await matches.ExecuteUpdateAsync(set => set
                .SetProperty(m => m.WhiteTold, m => m.WhiteTold || m.WhiteId == told.UserId)
                .SetProperty(m => m.BlackTold, m => m.BlackTold || m.BlackId == told.UserId));
            await matches.Where(m => m.WhiteTold && m.BlackTold).ExecuteDeleteAsync();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception,
                "Match {MatchId}: could not save that user {UserId} knows it was cut off. A restart may tell them again.",
                string.Join(", ", told.MatchIds), told.UserId);
        }
    }

    /// <summary>
    /// Forgets the cut-off matches that started before this time, also for players who were not told.
    /// Only matches of an earlier run of the server are looked at, so none that is being played.
    /// Returns how many rows were deleted.
    /// </summary>
    public async Task<int> RemoveAbandonedAsync(DateTimeOffset startedBefore, CancellationToken cancellationToken)
    {
        string[] ids = _abandoned.Values
            .SelectMany(matches => matches)
            .Where(match => match.StartedAt < startedBefore)
            .Select(match => match.Id)
            .Distinct()
            .ToArray();
        if (ids.Length == 0) return 0;

        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        int deleted = await Context(scope.ServiceProvider).OpenMatches
            .Where(match => ids.Contains(match.Id))
            .ExecuteDeleteAsync(cancellationToken);

        // The lists are never changed, only replaced: a login may be reading one.
        foreach (var (userId, matches) in _abandoned)
        {
            List<OpenMatch> kept = matches.Where(match => match.StartedAt >= startedBefore).ToList();
            if (kept.Count == 0) _abandoned.TryRemove(new(userId, matches));
            else if (kept.Count < matches.Count) _abandoned.TryUpdate(userId, kept, matches);
        }

        return deleted;
    }

    /// <summary>A context whose writes wait at most <see cref="SaveTimeout"/> for the database file.</summary>
    internal static ChessDbContext Context(IServiceProvider services)
    {
        var db = services.GetRequiredService<ChessDbContext>();

        // On the connection, because EF's own command timeout does not cover the start of a transaction.
        ((SqliteConnection)db.Database.GetDbConnection()).DefaultTimeout = (int)SaveTimeout.TotalSeconds;
        return db;
    }
}
