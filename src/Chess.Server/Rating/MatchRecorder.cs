using Chess.Server.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Chess.Server.Rating;

/// <summary>Both players' ratings before and after a match that was saved.</summary>
public sealed record RatingChange(int WhiteEloBefore, int WhiteEloAfter, int BlackEloBefore, int BlackEloAfter);

/// <summary>
/// Rates a finished match and saves it. The match, both new ratings and the removal from the open
/// matches are written by one SaveChanges call, which is one transaction: either all of it is saved, or nothing is.
/// </summary>
public sealed class MatchRecorder
{
    /// <summary>How long a save may wait for the database file before the match is left unrated.</summary>
    public static readonly TimeSpan SaveTimeout = TimeSpan.FromSeconds(2);

    private readonly IServiceScopeFactory _scopes;
    private readonly OpenMatchStore _openMatches;
    private readonly ILogger<MatchRecorder> _logger;

    public MatchRecorder(IServiceScopeFactory scopes, OpenMatchStore openMatches, ILogger<MatchRecorder> logger)
    {
        _scopes = scopes;
        _openMatches = openMatches;
        _logger = logger;
    }

    /// <summary>
    /// Reads both players' current ratings, computes the new ones with <see cref="EloService"/>, and saves
    /// the match with them. It waits for the database. Returns null, after logging why, if nothing could be
    /// saved: then no rating has changed. That includes a match that was already saved.
    /// </summary>
    /// <remarks>
    /// The ratings are read just before the write, outside its transaction. That is safe because a player is
    /// in one match at a time, and only the end of a match changes a rating.
    /// </remarks>
    public RatingChange? Record(FinishedMatch match)
    {
        RatingChange? change = Save(match);

        // The players know the result, so after a restart they must not be told that the match was cut off.
        if (change == null) _openMatches.Forget(match.MatchId);
        return change;
    }

    private RatingChange? Save(FinishedMatch match)
    {
        try
        {
            using IServiceScope scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();

            // The matchmaker waits for this save while every match waits for it. If the file is locked
            // (the default wait is 30 seconds), it is better to give up soon and send the result unrated.
            // Set on the connection, because EF's own command timeout does not cover the start of the
            // transaction, which is what waits for the lock.
            ((SqliteConnection)db.Database.GetDbConnection()).DefaultTimeout = (int)SaveTimeout.TotalSeconds;

            if (match.WhiteId == match.BlackId)
            {
                _logger.LogError(
                    "Match {MatchId} was not saved: user {UserId} played both sides.", match.MatchId, match.WhiteId);
                return null;
            }

            User? white = db.Users.Find(match.WhiteId);
            User? black = db.Users.Find(match.BlackId);
            if (white == null || black == null)
            {
                _logger.LogError(
                    "Match {MatchId} was not saved: user {WhiteId} or {BlackId} does not exist.",
                    match.MatchId, match.WhiteId, match.BlackId);
                return null;
            }

            EloUpdate update = EloService.Update(white.Elo, black.Elo, match.Result);
            var change = new RatingChange(white.Elo, update.WhiteAfter, black.Elo, update.BlackAfter);

            db.Matches.Add(new MatchRecord(
                match, change.WhiteEloBefore, change.BlackEloBefore, change.WhiteEloAfter, change.BlackEloAfter));
            // In the same transaction: a match is either open or saved. There is no row if adding it failed.
            if (db.OpenMatches.Find(match.MatchId) is { } open) db.OpenMatches.Remove(open);
            white.Elo = change.WhiteEloAfter;
            black.Elo = change.BlackEloAfter;
            db.SaveChanges();

            _logger.LogInformation(
                "Match {MatchId} saved. White {WhiteId}: {WhiteBefore} -> {WhiteAfter}. Black {BlackId}: {BlackBefore} -> {BlackAfter}.",
                match.MatchId, match.WhiteId, change.WhiteEloBefore, change.WhiteEloAfter,
                match.BlackId, change.BlackEloBefore, change.BlackEloAfter);
            return change;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Match {MatchId} was not saved, and no rating changed.", match.MatchId);
            return null;
        }
    }
}
