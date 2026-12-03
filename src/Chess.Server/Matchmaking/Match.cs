using Chess.Core;
using Chess.Protocol.Messages;

namespace Chess.Server.Matchmaking;

public enum MoveVerdict
{
    Applied,
    NotYourTurn,
    Illegal
}

/// <summary>
/// One game decided by the server. It knows nothing about connections, and it is not thread-safe:
/// the <see cref="Matchmaker"/> uses it only while holding its lock.
/// </summary>
public sealed class Match
{
    public const int InitialSeconds = 5 * 60;
    public const int IncrementSeconds = 0;

    private readonly IGameState _game;
    private readonly string _startFen;

    /// <param name="startFen">Null for a normal game.</param>
    public Match(string id, string? startFen = null)
    {
        Id = id;
        _game = startFen == null ? GameState.NewGame() : GameState.FromFen(startFen);
        _startFen = _game.ToFen();
    }

    public string Id { get; }

    /// <summary>
    /// Applies the move if it is that color's turn and the move is legal; otherwise nothing changes.
    /// The arguments come from a client, so any value is accepted and checked.
    /// </summary>
    /// <param name="promotion">A piece id, or null for none (a promotion then becomes the default piece).</param>
    public MoveVerdict TryMove(PlayerColor color, string? from, string? to, string? promotion)
    {
        if (color != _game.SideToMove)
        {
            return MoveVerdict.NotYourTurn;
        }

        if (!Square.TryParse(from, out Square origin) || !Square.TryParse(to, out Square target))
        {
            return MoveVerdict.Illegal;
        }

        if (promotion == null)
        {
            return _game.TryApply(new Move(origin, target)) ? MoveVerdict.Applied : MoveVerdict.Illegal;
        }

        // A named piece must be one of the legal promotions between these squares.
        foreach (Move legal in _game.LegalMoves())
        {
            if (legal.From == origin && legal.To == target && legal.Promotion?.Id == promotion)
            {
                return _game.TryApply(legal) ? MoveVerdict.Applied : MoveVerdict.Illegal;
            }
        }

        return MoveVerdict.Illegal;
    }

    /// <summary>The newest move. Call it only after a move has been applied.</summary>
    public MoveAppliedPayload LastMove()
    {
        MoveRecord record = _game.History[_game.History.Count - 1];
        return new MoveAppliedPayload
        {
            MatchId = Id,
            Ply = _game.History.Count,
            From = record.Move.From.ToString(),
            To = record.Move.To.ToString(),
            Promotion = record.Move.Promotion?.Id,
            Fen = record.FenAfter
        };
    }

    public MatchStatePayload State() => new()
    {
        MatchId = Id,
        StartFen = _startFen,
        Moves = _game.History.Select(record => new PlayedMovePayload
        {
            From = record.Move.From.ToString(),
            To = record.Move.To.ToString(),
            Promotion = record.Move.Promotion?.Id
        }).ToList(),
        Fen = _game.ToFen(),
        // A finished match is removed at once, so nobody is ever sent another status.
        Status = MatchStatuses.Ongoing
    };

    /// <summary>How the game ended, or null while it goes on.</summary>
    public GameOverPayload? Result()
    {
        if (!_game.IsOver)
        {
            return null;
        }

        string reason = _game.Status switch
        {
            GameStatus.Checkmate => GameOverReasons.Checkmate,
            GameStatus.Stalemate => GameOverReasons.Stalemate,
            GameStatus.DrawByRepetition => GameOverReasons.ThreefoldRepetition,
            GameStatus.DrawByFiftyMoveRule => GameOverReasons.FiftyMoves,
            GameStatus.DrawByInsufficientMaterial => GameOverReasons.InsufficientMaterial,
            _ => throw new InvalidOperationException("Unknown game status: " + _game.Status)
        };
        string result = _game.Winner switch
        {
            PlayerColor.White => GameResults.White,
            PlayerColor.Black => GameResults.Black,
            _ => GameResults.Draw
        };

        return new GameOverPayload { MatchId = Id, Result = result, Reason = reason };
    }
}
