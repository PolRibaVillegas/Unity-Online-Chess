using Chess.Protocol.Messages;
using Chess.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace Chess.Server.Rating;

/// <summary>Reads the best players from the database. It never touches the matches being played.</summary>
public sealed class Leaderboard
{
    public const int Size = 10;

    private readonly IServiceScopeFactory _scopes;

    public Leaderboard(IServiceScopeFactory scopes)
    {
        _scopes = scopes;
    }

    /// <summary>The first <see cref="Size"/> players, and the place of the one who asks.</summary>
    public async Task<LeaderboardPayload> ReadAsync(int userId, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        ChessDbContext db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();

        // Only players with a finished match.
        IQueryable<User> ranked = db.Users.AsNoTracking().Where(user =>
            db.Matches.Any(match => match.WhiteId == user.Id) || db.Matches.Any(match => match.BlackId == user.Id));

        // Only the columns that are sent, so that an email can never get out.
        var best = await ranked
            .OrderByDescending(user => user.Elo).ThenBy(user => user.UsernameNormalized)
            .Take(Size)
            .Select(user => new { user.Id, user.Username, user.Elo })
            .ToListAsync(cancellationToken);

        LeaderboardEntryPayload[] entries = best.Select(user => new LeaderboardEntryPayload
        {
            // Everyone with a higher Elo is in the list too, before this player.
            Place = 1 + best.Count(other => other.Elo > user.Elo),
            Username = user.Username,
            Elo = user.Elo
        }).ToArray();

        int index = best.FindIndex(user => user.Id == userId);
        return new LeaderboardPayload
        {
            Entries = entries,
            You = index >= 0 ? entries[index] : await FindPlaceAsync(ranked, userId, cancellationToken)
        };
    }

    // Null if the player has no finished match.
    private static async Task<LeaderboardEntryPayload?> FindPlaceAsync(
        IQueryable<User> ranked, int userId, CancellationToken cancellationToken)
    {
        var you = await ranked
            .Where(user => user.Id == userId)
            .Select(user => new { user.Username, user.Elo })
            .SingleOrDefaultAsync(cancellationToken);
        if (you == null) return null;

        int better = await ranked.CountAsync(user => user.Elo > you.Elo, cancellationToken);
        return new LeaderboardEntryPayload { Place = better + 1, Username = you.Username, Elo = you.Elo };
    }
}
