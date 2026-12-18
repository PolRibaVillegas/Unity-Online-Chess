namespace Chess.Server.Auth;

/// <summary>
/// Who a connection belongs to. The name is as it was at authentication. The Elo is updated when the
/// account's match is rated, see <see cref="Networking.ClientConnection.UpdateElo"/>.
/// </summary>
public sealed record AuthenticatedUser(int UserId, int SessionId, string Username, int Elo);
