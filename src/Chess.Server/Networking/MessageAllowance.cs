namespace Chess.Server.Networking;

/// <summary>
/// How many messages a client may still send. It starts full, each message takes one, and it fills
/// again at a steady rate up to its size. Not thread-safe: only the connection's receive loop uses it.
/// </summary>
public sealed class MessageAllowance
{
    private readonly TimeProvider _time;
    private readonly int _burst;
    private readonly double _perSecond;
    private double _left;
    private long _updated;

    /// <param name="burst">Messages accepted at once after a quiet period.</param>
    /// <param name="perSecond">Messages per second accepted without end.</param>
    public MessageAllowance(TimeProvider time, int burst, double perSecond)
    {
        _time = time;
        _burst = burst;
        _perSecond = perSecond;
        _left = burst;
        _updated = time.GetTimestamp();
    }

    /// <summary>Counts one message. Returns false if the client has sent too many.</summary>
    public bool TryTake()
    {
        long now = _time.GetTimestamp();
        _left = Math.Min(_burst, _left + _time.GetElapsedTime(_updated, now).TotalSeconds * _perSecond);
        _updated = now;
        if (_left < 1) return false;

        _left--;
        return true;
    }
}
