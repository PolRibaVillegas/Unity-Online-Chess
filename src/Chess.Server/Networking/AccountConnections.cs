using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Server.Auth;

namespace Chess.Server.Networking;

/// <summary>The authenticated connection of each account. An account has at most one.</summary>
public sealed class AccountConnections
{
    private readonly object _lock = new();
    private readonly Dictionary<int, ClientConnection> _byUser = new();

    /// <summary>
    /// Authenticates a connection and closes the account's earlier one.
    /// Returns false, and changes nothing, if the new connection is already closing.
    /// </summary>
    /// <param name="registered">Runs once the connection has its user and before the earlier connection
    /// is closed, inside this object's lock, with true if there is an earlier connection to replace.
    /// The matchmaker uses it to hand the account's seat over.</param>
    public bool TryRegister(ClientConnection connection, AuthenticatedUser user, Action<bool>? registered = null)
    {
        lock (_lock)
        {
            if (!connection.TryAuthenticate(user))
            {
                return false;
            }

            _byUser.TryGetValue(user.UserId, out ClientConnection? earlier);
            registered?.Invoke(earlier != null);

            if (earlier != null)
            {
                earlier.Close(DisconnectReason.Replaced,
                    (WebSocketCloseStatus)SocketCloseCodes.Replaced, "Replaced by a newer connection.");
            }

            _byUser[user.UserId] = connection;
            return true;
        }
    }

    /// <summary>Closes the connection that uses this session, if any.</summary>
    public void EndSession(int sessionId)
    {
        lock (_lock)
        {
            foreach (ClientConnection connection in _byUser.Values)
            {
                if (connection.User!.SessionId == sessionId)
                {
                    connection.Close(DisconnectReason.SessionEnded,
                        (WebSocketCloseStatus)SocketCloseCodes.SessionEnded, "Logged out.");
                }
            }
        }
    }

    /// <summary>Forgets a connection that has ended.</summary>
    public void Remove(ClientConnection connection)
    {
        AuthenticatedUser? user = connection.User;
        if (user == null)
        {
            return;
        }

        lock (_lock)
        {
            // A replaced connection must not remove its successor.
            if (_byUser.TryGetValue(user.UserId, out ClientConnection? current) && current == connection)
            {
                _byUser.Remove(user.UserId);
            }
        }
    }
}
