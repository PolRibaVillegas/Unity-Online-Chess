using Chess.Core;
using Chess.Protocol.Messages;
using Chess.Server.Data;

namespace Chess.Server.Matchmaking;

public enum MoveVerdict
{
    Applied,
    NotYourTurn,
    Illegal,

    /// <summary>The side to move has run out of time, so the game is over. Nothing was applied.</summary>
    TimeUp
}

/// <summary>What became of a resignation or a draw message.</summary>
public enum ActionVerdict
{
    /// <summary>The game is over; see <see cref="Match.Result"/>.</summary>
    GameEnded,

    DrawOffered,
    DrawDeclined,
    OfferNotAllowed,
    NoOffer,

    /// <summary>The side to move had already run out of time, so the game is over on time.</summary>
    TimeUp
}

/// <summary>
/// One game decided by the server, with its clocks. It knows nothing about connections, and it is not thread-safe:
/// the <see cref="Matchmaker"/> uses it only while holding its lock.
/// </summary>
public sealed class Match
{
    public const int DefaultInitialSeconds = 5 * 60;
    public const int IncrementSeconds = 0;
    public const int FirstMoveGraceSeconds = 10;

    /// <summary>Moves of their own a player makes after a draw offer before they can offer again.</summary>
    public const int MovesBetweenDrawOffers = 5;

    private readonly IGameState _game;
    private readonly string _startFen;
    private readonly bool _customStart;
    private readonly TimeProvider _time;

    // Indexed by color: what was left when the current turn started.
    private readonly TimeSpan[] _remaining;
    private readonly TimeSpan[] _grace;

    // For each move, what its player had left after it.
    private readonly List<long> _msLeftAfterMoves = new();

    private long _turnStarted;
    private PlayerColor? _flagged;

    // True while both players are offline: no clock runs.
    private bool _paused;

    // How the players ended the game (resignation or agreement), which the rules know nothing about.
    private (string Result, string Reason)? _ending;

    private PlayerColor? _drawOfferBy;

    // Indexed by color: own moves still needed before the next draw offer.
    private readonly int[] _movesUntilOffer = new int[2];

    /// <summary>Creates the match and starts the clock of the side to move.</summary>
    /// <param name="startFen">Null for a normal game.</param>
    /// <param name="time">Measures the clocks. Null for the system's.</param>
    public Match(
        string id, string? startFen = null, TimeProvider? time = null, int initialSeconds = DefaultInitialSeconds)
    {
        Id = id;
        _game = startFen == null ? GameState.NewGame() : GameState.FromFen(startFen);
        _startFen = _game.ToFen();
        _customStart = startFen != null;
        _time = time ?? TimeProvider.System;
        InitialSeconds = initialSeconds;

        TimeSpan initial = TimeSpan.FromSeconds(initialSeconds);
        TimeSpan grace = TimeSpan.FromSeconds(FirstMoveGraceSeconds);
        _remaining = new[] { initial, initial };
        _grace = new[] { grace, grace };
        _turnStarted = _time.GetTimestamp();
        StartedAt = _time.GetUtcNow();
    }

    public string Id { get; }

    /// <summary>The date and time, for the saved match. The clocks do not use it.</summary>
    public DateTimeOffset StartedAt { get; }

    public int InitialSeconds { get; }

    /// <summary>The number of the move being played, as players count: one for both colors.</summary>
    public int MoveNumber => _game.FullmoveNumber;

    private bool IsOver => _flagged != null || _ending != null || _game.IsOver;

    /// <summary>
    /// Ends the game if the side to move has no time left. Returns true if the game has ended on time,
    /// now or earlier.
    /// </summary>
    public bool CheckFlag() => CheckFlag(_time.GetTimestamp());

    /// <summary>The same, judged at this timestamp of the match's time provider, no later than now.</summary>
    public bool CheckFlag(long now)
    {
        if (_flagged != null)
        {
            return true;
        }

        if (_ending != null || _game.IsOver || _paused)
        {
            return false;
        }

        PlayerColor side = _game.SideToMove;
        if (_time.GetElapsedTime(_turnStarted, now) < _grace[(int)side] + _remaining[(int)side])
        {
            return false;
        }

        _flagged = side;
        _remaining[(int)side] = TimeSpan.Zero;
        _grace[(int)side] = TimeSpan.Zero;
        return true;
    }

    /// <summary>How long until the side to move runs out of time, or null if the game is over or the clocks are paused.</summary>
    public TimeSpan? TimeUntilFlag()
    {
        if (IsOver || _paused)
        {
            return null;
        }

        int side = (int)_game.SideToMove;
        TimeSpan left = _grace[side] + _remaining[side] - _time.GetElapsedTime(_turnStarted);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    public ClocksPayload Clocks()
    {
        long now = _time.GetTimestamp();
        return new ClocksPayload
        {
            White = ClockOf(PlayerColor.White, now),
            Black = ClockOf(PlayerColor.Black, now)
        };
    }

    private PlayerClockPayload ClockOf(PlayerColor color, long now)
    {
        TimeSpan remaining = _remaining[(int)color];
        TimeSpan grace = _grace[(int)color];
        if (!IsOver && !_paused && color == _game.SideToMove)
        {
            (remaining, grace) = After(_time.GetElapsedTime(_turnStarted, now), remaining, grace);
        }

        return new PlayerClockPayload { MsLeft = Milliseconds(remaining), GraceMsLeft = Milliseconds(grace) };
    }

    // The grace is used up first, then the main time.
    private static (TimeSpan Remaining, TimeSpan Grace) After(TimeSpan elapsed, TimeSpan remaining, TimeSpan grace)
    {
        if (elapsed <= grace)
        {
            return (remaining, grace - elapsed);
        }

        TimeSpan left = remaining - (elapsed - grace);
        return (left > TimeSpan.Zero ? left : TimeSpan.Zero, TimeSpan.Zero);
    }

    // Rounded up, so that 0 means no time at all.
    private static long Milliseconds(TimeSpan time) => (long)Math.Ceiling(time.TotalMilliseconds);

    /// <summary>
    /// Applies the move if it is that color's turn and the move is legal; otherwise nothing changes.
    /// The arguments come from a client, so any value is accepted and checked.
    /// </summary>
    /// <param name="promotion">A piece id, or null for none (a promotion then becomes the default piece).</param>
    public MoveVerdict TryMove(PlayerColor color, string? from, string? to, string? promotion)
    {
        // One reading of the time, for both the flag check and what the move costs.
        long now = _time.GetTimestamp();
        if (CheckFlag(now))
        {
            return MoveVerdict.TimeUp;
        }

        // Nobody is connected to play while the clocks are paused; refused all the same.
        if (_ending != null || _paused)
        {
            return MoveVerdict.Illegal;
        }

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
            return Apply(new Move(origin, target), now);
        }

        // A named piece must be one of the legal promotions between these squares.
        foreach (Move legal in _game.LegalMoves())
        {
            if (legal.From == origin && legal.To == target && legal.Promotion?.Id == promotion)
            {
                return Apply(legal, now);
            }
        }

        return MoveVerdict.Illegal;
    }

    private MoveVerdict Apply(Move move, long now)
    {
        PlayerColor mover = _game.SideToMove;
        if (!_game.TryApply(move))
        {
            return MoveVerdict.Illegal;
        }

        // The mover pays for the turn, and their first-move grace is gone.
        (_remaining[(int)mover], _) = After(
            _time.GetElapsedTime(_turnStarted, now), _remaining[(int)mover], _grace[(int)mover]);
        _grace[(int)mover] = TimeSpan.Zero;
        _turnStarted = now;
        _msLeftAfterMoves.Add(Milliseconds(_remaining[(int)mover]));

        // A move declines the other player's offer, and counts towards the mover's next one.
        if (_drawOfferBy != null && _drawOfferBy != mover)
        {
            _drawOfferBy = null;
        }

        if (_movesUntilOffer[(int)mover] > 0)
        {
            _movesUntilOffer[(int)mover]--;
        }

        return MoveVerdict.Applied;
    }

    // Resignation and the draw messages are accepted on either turn. They are meant for a match in
    // progress: after the end they change nothing.

    public ActionVerdict Resign(PlayerColor color)
    {
        long now = _time.GetTimestamp();
        if (CheckFlag(now))
        {
            return ActionVerdict.TimeUp;
        }

        if (IsOver)
        {
            return ActionVerdict.NoOffer;
        }

        string winner = color == PlayerColor.White ? GameResults.Black : GameResults.White;
        End(winner, GameOverReasons.Resignation, now);
        return ActionVerdict.GameEnded;
    }

    /// <summary>Offers a draw, or accepts the opponent's pending offer.</summary>
    public ActionVerdict OfferDraw(PlayerColor color)
    {
        long now = _time.GetTimestamp();
        if (CheckFlag(now))
        {
            return ActionVerdict.TimeUp;
        }

        if (IsOver)
        {
            return ActionVerdict.OfferNotAllowed;
        }

        if (_drawOfferBy == color.Opponent())
        {
            End(GameResults.Draw, GameOverReasons.DrawAgreement, now);
            return ActionVerdict.GameEnded;
        }

        if (_drawOfferBy == color || _movesUntilOffer[(int)color] > 0)
        {
            return ActionVerdict.OfferNotAllowed;
        }

        _drawOfferBy = color;
        _movesUntilOffer[(int)color] = MovesBetweenDrawOffers;
        return ActionVerdict.DrawOffered;
    }

    public ActionVerdict AcceptDraw(PlayerColor color)
    {
        long now = _time.GetTimestamp();
        if (CheckFlag(now))
        {
            return ActionVerdict.TimeUp;
        }

        if (IsOver || _drawOfferBy != color.Opponent())
        {
            return ActionVerdict.NoOffer;
        }

        End(GameResults.Draw, GameOverReasons.DrawAgreement, now);
        return ActionVerdict.GameEnded;
    }

    public ActionVerdict DeclineDraw(PlayerColor color)
    {
        if (CheckFlag(_time.GetTimestamp()))
        {
            return ActionVerdict.TimeUp;
        }

        if (IsOver || _drawOfferBy != color.Opponent())
        {
            return ActionVerdict.NoOffer;
        }

        _drawOfferBy = null;
        return ActionVerdict.DrawDeclined;
    }

    /// <summary>
    /// Ends the game because the player of this color left and did not return in time: the other player wins,
    /// unless they could not possibly checkmate, which makes it a draw (the same rule as a timeout).
    /// The game is judged at the moment the time to return ran out, which can be earlier than now if a
    /// timer was late. If a clock had run out before that moment, the game ends on time instead.
    /// </summary>
    /// <param name="at">A timestamp of this match's time provider, no later than now.</param>
    public ActionVerdict Abandon(PlayerColor leaver, long at)
    {
        if (CheckFlag(at))
        {
            return ActionVerdict.TimeUp;
        }

        if (IsOver)
        {
            return ActionVerdict.NoOffer;
        }

        // Like a timeout: a player who could not possibly checkmate only gets a draw.
        PlayerColor stayer = leaver.Opponent();
        if (_game.CanPossiblyCheckmate(stayer))
        {
            End(stayer == PlayerColor.White ? GameResults.White : GameResults.Black, GameOverReasons.Abandonment, at);
        }
        else
        {
            End(GameResults.Draw, GameOverReasons.AbandonmentInsufficientMaterial, at);
        }

        return ActionVerdict.GameEnded;
    }

    /// <summary>
    /// Stops both clocks, with the grace, because both players are offline. What the side to move has used
    /// until then is charged. Does nothing if the game is over or the clocks are already paused.
    /// </summary>
    /// <param name="at">A timestamp of this match's time provider, no later than now.</param>
    public void Pause(long at)
    {
        if (IsOver || _paused)
        {
            return;
        }

        Charge(at);
        _paused = true;
    }

    /// <summary>Starts the clock of the side to move again, from where it was paused.</summary>
    public void Resume(long at)
    {
        if (!_paused)
        {
            return;
        }

        _paused = false;
        _turnStarted = at;
    }

    /// <summary>Ends the game as a draw because both players stayed offline. The clocks must be paused.</summary>
    public ActionVerdict EndBothDisconnected(long at)
    {
        if (IsOver)
        {
            return ActionVerdict.NoOffer;
        }

        End(GameResults.Draw, GameOverReasons.BothDisconnected, at);
        return ActionVerdict.GameEnded;
    }

    // Takes the time used since the turn started (or the clocks resumed) off the side to move.
    private void Charge(long at)
    {
        int side = (int)_game.SideToMove;
        (_remaining[side], _grace[side]) = After(
            _time.GetElapsedTime(_turnStarted, at), _remaining[side], _grace[side]);
        _turnStarted = at;
    }

    // Stops the clocks where they are and records how the game ended.
    private void End(string result, string reason, long now)
    {
        // Paused clocks have already been charged.
        if (!_paused)
        {
            Charge(now);
        }

        _drawOfferBy = null;
        _ending = (result, reason);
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
            Fen = record.FenAfter,
            Clocks = Clocks()
        };
    }

    public MatchStatePayload State() => new()
    {
        MatchId = Id,
        StartFen = _startFen,
        Moves = _game.History.Select((record, index) => new PlayedMovePayload
        {
            From = record.Move.From.ToString(),
            To = record.Move.To.ToString(),
            Promotion = record.Move.Promotion?.Id,
            MsLeft = _msLeftAfterMoves[index]
        }).ToList(),
        Fen = _game.ToFen(),
        // A finished match is removed at once, so nobody is ever sent another status.
        Status = MatchStatuses.Ongoing,
        DrawOfferBy = _drawOfferBy switch
        {
            PlayerColor.White => MatchColors.White,
            PlayerColor.Black => MatchColors.Black,
            _ => null
        },
        Clocks = Clocks()
    };

    /// <summary>The finished match as it is saved. Call it only once there is a result.</summary>
    public FinishedMatch ToFinished(int whiteId, int blackId, GameOverPayload over) => new(
        Id, whiteId, blackId, over.Result, over.Reason,
        _customStart ? _startFen : null,
        string.Join(' ', _game.History.Select(record => record.Move.ToString())),
        StartedAt,
        _time.GetUtcNow(),
        new MatchTimes(
            InitialSeconds, string.Join(' ', _msLeftAfterMoves), over.Clocks.White.MsLeft, over.Clocks.Black.MsLeft));

    /// <summary>
    /// How the game ended, or null while it goes on. The color of the receiver and the ratings are not
    /// the match's to know, so they are left empty.
    /// </summary>
    public GameOverPayload? Result()
    {
        if (_flagged is PlayerColor flagged)
        {
            return TimeoutResult(flagged);
        }

        if (_ending is { } ending)
        {
            return new GameOverPayload
            {
                MatchId = Id, Result = ending.Result, Reason = ending.Reason, Clocks = Clocks()
            };
        }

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

        return new GameOverPayload { MatchId = Id, Result = result, Reason = reason, Clocks = Clocks() };
    }

    private GameOverPayload TimeoutResult(PlayerColor flagged)
    {
        PlayerColor opponent = flagged == PlayerColor.White ? PlayerColor.Black : PlayerColor.White;
        bool canWin = _game.CanPossiblyCheckmate(opponent);
        string winner = opponent == PlayerColor.White ? GameResults.White : GameResults.Black;

        return new GameOverPayload
        {
            MatchId = Id,
            Result = canWin ? winner : GameResults.Draw,
            Reason = canWin ? GameOverReasons.Timeout : GameOverReasons.TimeoutInsufficientMaterial,
            Clocks = Clocks()
        };
    }
}
