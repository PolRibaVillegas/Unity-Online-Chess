using System.Globalization;
using Chess.Bots;

// Plays many matches at once against a server of its own, and says PASS or FAIL.
// dotnet run --project tools/Chess.Bots -- --matches 50 --minutes 10

int matches = 50;
double minutes = 10;
bool understood = args.Length % 2 == 0;
for (int i = 0; understood && i < args.Length; i += 2)
{
    understood = args[i] switch
    {
        // Up to 440 bots: well below the server's limit of 1000 connections.
        "--matches" => int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out matches)
            && matches is >= 1 and <= 200,
        "--minutes" => double.TryParse(args[i + 1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out minutes)
            && minutes is >= 0.1 and <= 600,
        _ => false
    };
}

if (!understood)
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/Chess.Bots -- [--matches 1-200] [--minutes 0.1-600]");
    return 2;
}

var options = new StressOptions { Matches = matches, Duration = TimeSpan.FromMinutes(minutes) };
Console.WriteLine(FormattableString.Invariant(
    $"{options.Bots} bots, at least {matches} matches at once, {minutes} minutes."));

StressStats stats = await StressTest.RunAsync(options, Console.WriteLine);

if (stats.Interrupted) Console.WriteLine("Interrupted: the final checks were not done.");
foreach (string failure in stats.Failures) Console.WriteLine("FAILURE: " + failure);
if (stats.FailureCount > stats.Failures.Count)
{
    Console.WriteLine($"... and {stats.FailureCount - stats.Failures.Count} more.");
}

if (stats.Interrupted) return 1;

Console.WriteLine(stats.FailureCount == 0 ? "PASS" : $"FAIL: {stats.FailureCount} failures.");
return stats.FailureCount == 0 ? 0 : 1;
