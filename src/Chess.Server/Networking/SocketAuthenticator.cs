using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Auth;
using Chess.Server.Matchmaking;

namespace Chess.Server.Networking;

/// <summary>Handles "auth": checks the protocol version and the session token, and gives the connection its account.</summary>
public sealed class SocketAuthenticator
{
    private readonly IServiceScopeFactory _scopes;
    private readonly AuthGate _gate;
    private readonly AccountConnections _accounts;
    private readonly Matchmaker _matchmaker;
    private readonly ILogger<SocketAuthenticator> _logger;

    public SocketAuthenticator(
        IServiceScopeFactory scopes,
        AuthGate gate,
        AccountConnections accounts,
        Matchmaker matchmaker,
        ILogger<SocketAuthenticator> logger)
    {
        _scopes = scopes;
        _gate = gate;
        _accounts = accounts;
        _matchmaker = matchmaker;
        _logger = logger;
    }

    public async Task AuthenticateAsync(
        ClientConnection connection, string? requestId, AuthPayload auth, CancellationToken cancellationToken)
    {
        if (auth.ProtocolVersion != ProtocolInfo.Version)
        {
            _logger.LogWarning(
                "Client {ConnectionId} uses protocol version {ClientVersion}; the server uses {ServerVersion}.",
                connection.Id, auth.ProtocolVersion, ProtocolInfo.Version);

            // Before the token is looked at, and not "auth_failed": the token may be fine, so the client keeps it.
            connection.Send(ProtocolCodec.Encode(MessageTypes.Error, requestId, new ErrorPayload
            {
                Code = ErrorCodes.VersionMismatch,
                Message = $"The server uses protocol version {ProtocolInfo.Version}.",
                ServerVersion = ProtocolInfo.Version
            }));
            connection.Close(DisconnectReason.VersionMismatch,
                (WebSocketCloseStatus)SocketCloseCodes.VersionMismatch, "Another protocol version.");
            return;
        }

        try
        {
            // Inside the gate, so a logout cannot slip between the check and the registration.
            await _gate.RunAsync(
                () => CheckAndRegisterAsync(connection, requestId, auth.Token, cancellationToken),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Not "auth_failed": the token may be fine, so the client keeps it and tries again.
            _logger.LogError(exception, "Could not check the token of client {ConnectionId}.", connection.Id);
            connection.Close(DisconnectReason.ServerError,
                WebSocketCloseStatus.InternalServerError, "The server could not check the login.");
        }
    }

    private async Task<bool> CheckAndRegisterAsync(
        ClientConnection connection, string? requestId, string token, CancellationToken cancellationToken)
    {
        // A scope of its own: a database context must not live as long as a connection.
        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        AuthService auth = scope.ServiceProvider.GetRequiredService<AuthService>();

        AuthenticatedUser? user = await auth.FindSessionUserAsync(token, cancellationToken);
        if (user == null)
        {
            connection.Send(ProtocolCodec.Encode(
                MessageTypes.AuthFailed, requestId,
                new AuthFailedPayload { Reason = AuthFailureReasons.InvalidToken }));
            connection.Close(DisconnectReason.AuthenticationFailed,
                (WebSocketCloseStatus)SocketCloseCodes.AuthFailed, "The login is no longer valid.");
            return false;
        }

        // A match of this account passes to this connection before the earlier one is closed,
        // so the opponent does not see a disconnection.
        bool replacing = false;
        if (!_accounts.TryRegister(connection, user, earlier =>
            {
                replacing = earlier;
                _matchmaker.ClaimSeat(connection);
            }))
        {
            return false;
        }

        // Still inside the gate, so this is queued before anything can close the connection.
        connection.Send(ProtocolCodec.Encode(
            MessageTypes.AuthOk, requestId,
            new AuthOkPayload { Username = user.Username, Elo = user.Elo }));
        _logger.LogInformation(
            "Client {ConnectionId} authenticated as user {UserId} ({Username}).",
            connection.Id, user.UserId, user.Username);

        // A match in progress follows "auth_ok", before the reply to any later message.
        _matchmaker.Resume(connection, replacing);
        return true;
    }
}
