namespace Chess.Server.Auth;

/// <summary>
/// Who a connection belongs to. The name and Elo are as they were at authentication:
/// read the database for current values.
/// </summary>
public sealed record AuthenticatedUser(int UserId, int SessionId, string Username, int Elo);
