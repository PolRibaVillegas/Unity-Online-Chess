using System.Collections.Concurrent;
using System.Diagnostics;
using Chess.Protocol.Messages;

namespace Chess.Bots;

/// <summary>What the bots and the server report during a run. Safe to use from any thread.</summary>
internal sealed class StressStats
{
    public const double SlowMove = 200;

    private readonly ConcurrentDictionary<string, string> _results = new();
    private readonly ConcurrentDictionary<string, int> _decided = new();
    private readonly ConcurrentDictionary<(string Bot, string MatchId), bool> _told = new();
    private readonly ConcurrentQueue<(string Bot, DateTimeOffset From, DateTimeOffset To)> _leaving = new();
    private readonly ConcurrentQueue<string> _failures = new();
    private readonly ConcurrentQueue<string> _slowMoves = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly ConcurrentDictionary<string, (string Result, string Moves)> _watched = new();
    private int _watchesStarted;
    private int _watchesRefused;
    private int _watchesFinished;
    private int _viewerDepartures;
    private int _viewersTold;
    private long _messages;
    private int _refusals;
    private int _departures;
    private int _failureCount;
    private volatile bool _interrupted;

    public Durations Moves { get; } = new();

    public Durations LockWaits { get; } = new();

    public Durations LockHolds { get; } = new();

    /// <summary>Every match a bot was told about.</summary>
    public ConcurrentDictionary<string, bool> StartedMatches { get; } = new();

    /// <summary>Matches whose result a bot did not get, because it was leaving at that moment.</summary>
    public ConcurrentDictionary<string, bool> UnseenResults { get; } = new();

    /// <summary>The result of each match as the bots were told it.</summary>
    public IReadOnlyDictionary<string, string> Results => _results;

    /// <summary>How many times the server decided each match.</summary>
    public IReadOnlyDictionary<string, int> Decided => _decided;

    public long Messages => Interlocked.Read(ref _messages);

    public int Refusals => _refusals;

    public int Departures => _departures;

    public int FailureCount => _failureCount;

    /// <summary>The first failures. The rest are only counted.</summary>
    public IReadOnlyCollection<string> Failures => _failures;

    /// <summary>True if the run was stopped with Ctrl+C.</summary>
    public bool Interrupted => _interrupted;

    /// <summary>From here on nothing counts as a failure, because the server is closing everything.</summary>
    public void Interrupt() => _interrupted = true;

    public void Fail(string failure)
    {
        if (_interrupted) return;
        if (Interlocked.Increment(ref _failureCount) <= 30) _failures.Enqueue(failure);
    }

    public void Started(string matchId) => StartedMatches[matchId] = true;

    public void ResultNotSeen(string matchId) => UnseenResults[matchId] = true;

    /// <summary>The two players of a match, and a result that is sent again, must all say the same.</summary>
    public void Result(string bot, GameOverPayload over)
    {
        _told[(bot, over.MatchId)] = true;
        string result = $"{over.Result} {over.Reason} {over.Elo?.White.After}/{over.Elo?.Black.After}";
        if (_results.GetOrAdd(over.MatchId, result) != result)
        {
            Fail($"{bot}: match {over.MatchId} has two results: {_results[over.MatchId]} and {result}.");
        }

        if (over.Elo == null) Fail($"{bot}: match {over.MatchId} was not rated.");
    }

    /// <summary>What the viewers saw of the matches they watched to the end: the result and all the moves.</summary>
    public IReadOnlyDictionary<string, (string Result, string Moves)> WatchedMatches => _watched;

    public int WatchesStarted => _watchesStarted;

    public int WatchesRefused => _watchesRefused;

    public int WatchesFinished => _watchesFinished;

    public int ViewerDepartures => _viewerDepartures;

    /// <summary>How many times a player was told the number of viewers.</summary>
    public int TimesViewersTold => _viewersTold;

    public void WatchStarted() => Interlocked.Increment(ref _watchesStarted);

    public void WatchRefused() => Interlocked.Increment(ref _watchesRefused);

    public void ViewerLeft() => Interlocked.Increment(ref _viewerDepartures);

    public void ViewersTold() => Interlocked.Increment(ref _viewersTold);

    /// <summary>All the viewers of a match must have seen the same.</summary>
    public void Watched(
        string viewer, string matchId, string result, string reason, EloChangesPayload? elo, string moves)
    {
        Interlocked.Increment(ref _watchesFinished);
        var seen = ($"{result} {reason} {elo?.White.After}/{elo?.Black.After}", moves);
        if (_watched.GetOrAdd(matchId, seen) != seen) Fail($"{viewer} saw match {matchId} differently from another viewer.");
    }

    public void ServerDecided(string matchId) => _decided.AddOrUpdate(matchId, 1, (_, count) => count + 1);

    /// <param name="botGap">The longest time the bot itself was not running while it waited.</param>
    /// <param name="pausesBefore">The garbage collector's total pause when the move was sent.</param>
    public void MoveConfirmed(long sentAt, double botGap, TimeSpan pausesBefore)
    {
        double took = Stopwatch.GetElapsedTime(sentAt).TotalMilliseconds;
        Moves.Add(took);
        if (took < SlowMove || _slowMoves.Count >= 200) return;

        double paused = (GC.GetTotalPauseDuration() - pausesBefore).TotalMilliseconds;
        _slowMoves.Enqueue(FormattableString.Invariant(
            $"{_clock.Elapsed:mm\\:ss\\.fff}  {took:0} ms (bot not running for {botGap:0} ms, garbage collection {paused:0} ms, thread pool queue {ThreadPool.PendingWorkItemCount})"));
    }

    /// <summary>Moves that took over <see cref="SlowMove"/> ms, with what may explain them.</summary>
    public IReadOnlyCollection<string> SlowMoves => _slowMoves;

    public void MessageReceived() => Interlocked.Increment(ref _messages);

    public void ExpectedRefusal() => Interlocked.Increment(ref _refusals);

    /// <param name="from">When it began to close the connection.</param>
    /// <param name="to">When the connection was closed.</param>
    public void Left(string bot, DateTimeOffset from, DateTimeOffset to)
    {
        Interlocked.Increment(ref _departures);
        _leaving.Enqueue((bot, from, to));
    }

    public bool WasTold(string bot, string matchId) => _told.ContainsKey((bot, matchId));

    /// <summary>
    /// True if the bot was closing its connection at that time, with a second to spare. A result sent
    /// then can be lost.
    /// </summary>
    public bool WasLeaving(string bot, DateTimeOffset time)
    {
        TimeSpan margin = TimeSpan.FromSeconds(1);
        return _leaving.Any(leaving =>
            leaving.Bot == bot && time >= leaving.From - margin && time <= leaving.To + margin);
    }
}

/// <summary>
/// Counts durations in steps of 0.01 ms, up to 5 seconds. It always takes the same memory, so it cannot
/// look like a leak in a long run.
/// </summary>
internal sealed class Durations
{
    private const double Step = 0.01;
    private readonly int[] _counts = new int[500_001];
    private readonly object _maxLock = new();
    private long _total;
    private double _max;

    public long Count => Interlocked.Read(ref _total);

    public double Max
    {
        get
        {
            lock (_maxLock) return _max;
        }
    }

    public void Add(double milliseconds)
    {
        int index = (int)Math.Clamp(milliseconds / Step, 0, _counts.Length - 1);
        Interlocked.Increment(ref _counts[index]);
        Interlocked.Increment(ref _total);
        lock (_maxLock)
        {
            if (milliseconds > _max) _max = milliseconds;
        }
    }

    /// <summary>The time that this share of the durations (0 to 1) did not exceed.</summary>
    public double Percentile(double share)
    {
        long wanted = (long)Math.Ceiling(Count * share);
        long seen = 0;
        for (int i = 0; i < _counts.Length; i++)
        {
            seen += Volatile.Read(ref _counts[i]);
            if (seen >= wanted) return i * Step;
        }

        return Max;
    }

    public override string ToString() =>
        FormattableString.Invariant(
            $"50% {Percentile(0.5):0.00} ms, 99% {Percentile(0.99):0.00} ms, 99.9% {Percentile(0.999):0.00} ms, longest {Max:0.0} ms ({Count} measured)");
}
