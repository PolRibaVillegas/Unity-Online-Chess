using Chess.Protocol.Messages;

namespace Chess.Server.Matchmaking;

/// <summary>
/// The best matches in progress, for the main menus. Every open menu asks every few seconds, so one
/// list is shared by all of them for a moment: however many ask, the matches hardly wait for it.
/// </summary>
public sealed class LiveMatchList
{
    /// <summary>How many matches the list has.</summary>
    public const int Size = 5;

    /// <summary>For how long a list is given again before it is made anew.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(1);

    private readonly Matchmaker _matchmaker;
    private readonly TimeProvider _time;

    // Taken before the matchmaker's lock. The matchmaker knows nothing of this list, so never the other way round.
    private readonly object _lock = new();
    private volatile LiveMatchesPayload? _list;
    private long _madeAt;

    public LiveMatchList(Matchmaker matchmaker, TimeProvider time)
    {
        _matchmaker = matchmaker;
        _time = time;
    }

    /// <summary>
    /// The list, about <see cref="Lifetime"/> old at most. While a new one is being made, which can wait
    /// for a match that is being saved, the others get the old one. It is shared, so it must not be changed.
    /// </summary>
    public LiveMatchesPayload Read()
    {
        LiveMatchesPayload? old = _list;
        if (old == null) Monitor.Enter(_lock);
        else if (!Monitor.TryEnter(_lock)) return old;

        try
        {
            if (_list == null || _time.GetElapsedTime(_madeAt) >= Lifetime)
            {
                _list = new LiveMatchesPayload { Matches = _matchmaker.BestMatches(Size) };
                _madeAt = _time.GetTimestamp();
            }

            return _list;
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }
}
