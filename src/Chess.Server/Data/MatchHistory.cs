using System.Globalization;
using System.Linq.Expressions;
using Chess.Core;
using Chess.Protocol.Messages;
using Microsoft.EntityFrameworkCore;

namespace Chess.Server.Data;

/// <summary>Reads a player's finished matches. A player only ever gets their own.</summary>
public sealed class MatchHistory
{
    /// <summary>How many matches the list has. Older ones stay in the database.</summary>
    public const int ListSize = 50;

    private readonly IServiceScopeFactory _scopes;

    public MatchHistory(IServiceScopeFactory scopes)
    {
        _scopes = scopes;
    }

    /// <summary>The player's last matches, newest first.</summary>
    public async Task<MyGamesPayload> ListAsync(int userId, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        ChessDbContext db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();

        SummaryRow[] rows = await PlayedBy(db, userId)
            .OrderByDescending(match => match.EndedAt).ThenBy(match => match.Id)
            .Take(ListSize)
            .Select(ToRow(db, userId))
            .ToArrayAsync(cancellationToken);
        return new MyGamesPayload { Games = rows.Select(Summary).ToArray() };
    }

    /// <summary>
    /// One match with its moves. Null if the player has not played a match with this id, also when
    /// other players have.
    /// </summary>
    public async Task<SavedMatchPayload?> FindAsync(int userId, string matchId, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        ChessDbContext db = scope.ServiceProvider.GetRequiredService<ChessDbContext>();

        IQueryable<MatchRecord> found = PlayedBy(db, userId).Where(match => match.Id == matchId);
        SummaryRow? row = await found.Select(ToRow(db, userId)).SingleOrDefaultAsync(cancellationToken);
        if (row == null) return null;

        // A saved match never changes, so reading it in two steps is safe.
        MatchRecord match = await found.SingleAsync(cancellationToken);
        return new SavedMatchPayload
        {
            Summary = Summary(row),
            StartFen = match.StartFen ?? Variant.Standard.StartFen,
            Moves = Moves(match),
            Times = match is { InitialSeconds: { } initial, WhiteMsLeft: { } white, BlackMsLeft: { } black }
                ? new SavedMatchTimesPayload { InitialSeconds = initial, WhiteMsLeft = white, BlackMsLeft = black }
                : null
        };
    }

    private static IQueryable<MatchRecord> PlayedBy(ChessDbContext db, int userId) =>
        db.Matches.AsNoTracking().Where(match => match.WhiteId == userId || match.BlackId == userId);

    // Of the opponent, only the name is read.
    private static Expression<Func<MatchRecord, SummaryRow>> ToRow(ChessDbContext db, int userId) =>
        match => new SummaryRow(
            match.Id,
            match.WhiteId == userId,
            db.Users.Where(user => user.Id == (match.WhiteId == userId ? match.BlackId : match.WhiteId))
                .Select(user => user.Username).Single(),
            match.Result, match.Reason, match.EndedAt,
            match.WhiteEloBefore, match.WhiteEloAfter, match.BlackEloBefore, match.BlackEloAfter);

    private sealed record SummaryRow(
        string Id, bool IsWhite, string Opponent, string Result, string Reason, DateTimeOffset EndedAt,
        int WhiteBefore, int WhiteAfter, int BlackBefore, int BlackAfter);

    private static SavedMatchSummaryPayload Summary(SummaryRow row) => new()
    {
        MatchId = row.Id,
        Color = row.IsWhite ? MatchColors.White : MatchColors.Black,
        OpponentName = row.Opponent,
        OpponentElo = row.IsWhite ? row.BlackBefore : row.WhiteBefore,
        Result = row.Result,
        Reason = row.Reason,
        Elo = row.IsWhite
            ? new EloChangePayload { Before = row.WhiteBefore, After = row.WhiteAfter }
            : new EloChangePayload { Before = row.BlackBefore, After = row.BlackAfter },
        EndedAt = row.EndedAt.ToUnixTimeMilliseconds()
    };

    private static List<PlayedMovePayload> Moves(MatchRecord match)
    {
        string[] moves = Split(match.Moves);
        string[]? clocks = match.MoveClocks == null ? null : Split(match.MoveClocks);
        if (clocks != null && clocks.Length != moves.Length)
        {
            throw new FormatException($"Match {match.Id} has {moves.Length} moves and {clocks.Length} times.");
        }

        return moves.Select((text, index) =>
        {
            PlayedMovePayload move = ParseMove(text);
            if (clocks != null) move.MsLeft = long.Parse(clocks[index], CultureInfo.InvariantCulture);
            return move;
        }).ToList();
    }

    private static string[] Split(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    // The text of Move.ToString: "e2e4", or "e7e8q" with the letter of the new piece. A square is a letter and a number.
    private static PlayedMovePayload ParseMove(string text)
    {
        int to = 1;
        while (to < text.Length && char.IsAsciiDigit(text[to])) to++;
        int end = to + 1;
        while (end < text.Length && char.IsAsciiDigit(text[end])) end++;

        PieceType? promotion = end == text.Length - 1 ? Variant.Standard.FindPieceType(text[end]) : null;
        if (end > text.Length || (end < text.Length && promotion == null))
        {
            throw new FormatException("Not a saved move: " + text);
        }

        return new PlayedMovePayload { From = text[..to], To = text[to..end], Promotion = promotion?.Id };
    }
}
