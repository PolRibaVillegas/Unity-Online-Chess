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
            _logger.LogInformation(
                "User {UserId} joined the queue. Waiting: {Count}", userId, _waiting.Count);
            return true;
        }
    }

    /// <summary>
    /// Takes the first two waiting players out of the queue, oldest first, after dropping any that are closing.
    /// Returns false, and takes nobody, if fewer than two remain.
    /// </summary>
    public bool TryTakePair(out ClientConnection? first, out ClientConnection? second)
    {
        lock (_lock)
        {
            _waiting.RemoveAll(c => c.IsClosing);

            if (_waiting.Count < 2)
            {
                first = null;
                second = null;
                return false;
            }

            first = _waiting[0];
            second = _waiting[1];
            _waiting.RemoveRange(0, 2);
            _logger.LogInformation("Two players left the queue to be paired. Waiting: {Count}", _waiting.Count);
            return true;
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
            _logger.LogInformation(
                "User {UserId} left the queue. Waiting: {Count}", connection.User?.UserId, _waiting.Count);
            return true;
        }
    }
}
