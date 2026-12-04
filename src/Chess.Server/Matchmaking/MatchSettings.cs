using System.Globalization;
using Chess.Core;

namespace Chess.Server.Matchmaking;

/// <summary>How new matches are set up. The test settings are honored in Development only.</summary>
public sealed class MatchSettings
{
    /// <summary>A test position for every match.</summary>
    public const string StartFenKey = "Match:StartFen";

    /// <summary>A test time per player, in seconds.</summary>
    public const string InitialSecondsKey = "Match:InitialSeconds";

    public const int MaxInitialSeconds = 60 * 60;

    private MatchSettings(string? startFen, int initialSeconds, IReadOnlyList<string> ignoredKeys)
    {
        StartFen = startFen;
        InitialSeconds = initialSeconds;
        IgnoredKeys = ignoredKeys;
    }

    /// <summary>Null for the normal starting position.</summary>
    public string? StartFen { get; }

    public int InitialSeconds { get; }

    /// <summary>The test settings that were configured outside Development.</summary>
    public IReadOnlyList<string> IgnoredKeys { get; }

    /// <summary>Throws if a setting would be used and is not usable.</summary>
    public static MatchSettings Create(string? startFen, bool isDevelopment, string? initialSeconds = null)
    {
        bool hasFen = !string.IsNullOrWhiteSpace(startFen);
        bool hasSeconds = !string.IsNullOrWhiteSpace(initialSeconds);

        if (!isDevelopment)
        {
            var ignored = new List<string>();
            if (hasFen) ignored.Add(StartFenKey);
            if (hasSeconds) ignored.Add(InitialSecondsKey);
            return new MatchSettings(null, Match.DefaultInitialSeconds, ignored);
        }

        return new MatchSettings(
            hasFen ? CheckedFen(startFen!.Trim()) : null,
            hasSeconds ? CheckedSeconds(initialSeconds!) : Match.DefaultInitialSeconds,
            Array.Empty<string>());
    }

    private static string CheckedFen(string fen)
    {
        GameState game;
        try
        {
            game = GameState.FromFen(fen);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException($"{StartFenKey} is not a valid position. {exception.Message}", exception);
        }

        if (game.IsOver)
        {
            throw new InvalidOperationException($"{StartFenKey} is a finished game ({game.Status}).");
        }

        return fen;
    }

    private static int CheckedSeconds(string text)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds)
            || seconds < 1 || seconds > MaxInitialSeconds)
        {
            throw new InvalidOperationException(
                $"{InitialSecondsKey} must be a whole number from 1 to {MaxInitialSeconds}.");
        }

        return seconds;
    }
}
