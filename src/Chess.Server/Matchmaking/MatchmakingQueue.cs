using Chess.Server.Networking;

namespace Chess.Server.Matchmaking;

/// <summary>
/// The players who are searching for a game, first come first served. An account is in the queue
/// at most once, through the connection that joined. A connection that is closing never stays in it.
/// </summary>
public sealed class MatchmakingQueue
{
    private readonly object _lock = new();
    private readonly List<ClientConnection> _waiting = new();
    private readonly ILogger<MatchmakingQueue> _logger;

    public MatchmakingQueue(ILogger<MatchmakingQueue> logger)
    {
        _logger = logger;
    }

    /// <summary>Number of players waiting.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _waiting.Count;
            }
        }
    }

    /// <summary>
    /// Puts an authenticated connection at the end of the queue. If it is already queued, it keeps its place.
    /// Returns false, and queues nothing, if the connection is closing or not authenticated.
    /// </summary>
    public bool TryJoin(ClientConnection connection)
    {
        lock (_lock)
        {
            // Checked inside the lock. A connection that starts closing afterwards removes itself
            // by calling Remove, which waits for this lock, so no entry can be left behind.
            if (connection.User == null || connection.IsClosing)
            {
                return false;
            }

            int userId = connection.User.UserId;
            int index = _waiting.FindIndex(c => c.User!.UserId == userId);
            if (index >= 0)
            {
                if (_waiting[index] == connection)
                {
                    return true;
                }

                // An older connection of the same account, which is closing: its place is not kept.
                _waiting.RemoveAt(index);
            }

            _waiting.Add(connection);
            _logger.LogDebug(
                "User {UserId} joined the queue. Waiting: {Count}", userId, _waiting.Count);
            return true;
        }
    }

    /// <summary>Whether this connection is waiting.</summary>
    public bool Contains(ClientConnection connection)
    {
        lock (_lock)
        {
            return _waiting.Contains(connection);
        }
    }

    /// <summary>
    /// Takes the first two waiting players who can play now out of the queue, oldest first, after dropping
    /// any that are closing. The others keep their place. Returns false, and takes nobody, if there are
    /// fewer than two.
    /// </summary>
    /// <param name="canPlay">Called with this queue's lock held, so it must be quick.</param>
    public bool TryTakePair(
        Func<ClientConnection, bool> canPlay, out ClientConnection? first, out ClientConnection? second)
    {
        lock (_lock)
        {
            _waiting.RemoveAll(c => c.IsClosing);

            List<ClientConnection> pair = _waiting.Where(canPlay).Take(2).ToList();
            if (pair.Count < 2)
            {
                first = null;
                second = null;
                return false;
            }

            first = pair[0];
            second = pair[1];
            _waiting.Remove(first);
            _waiting.Remove(second);
            _logger.LogDebug("Two players left the queue to be paired. Waiting: {Count}", _waiting.Count);
            return true;
        }
    }

    /// <summary>The accounts that are waiting, oldest first.</summary>
    public IReadOnlyList<int> WaitingUsers()
    {
        lock (_lock)
        {
            return _waiting.Select(c => c.User!.UserId).ToList();
        }
    }

    /// <summary>Takes the connection out of the queue. Returns false if it was not there.</summary>
    public bool Remove(ClientConnection connection)
    {
        lock (_lock)
        {
            // By reference: a replaced connection must not remove its successor's entry.
            int index = _waiting.IndexOf(connection);
            if (index < 0)
            {
                return false;
            }

            _waiting.RemoveAt(index);
            _logger.LogDebug(
                "User {UserId} left the queue. Waiting: {Count}", connection.User?.UserId, _waiting.Count);
            return true;
        }
    }
}
