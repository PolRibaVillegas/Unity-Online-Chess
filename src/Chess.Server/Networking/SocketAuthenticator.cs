using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Auth;
using Chess.Server.Data;
using Chess.Server.Matchmaking;

namespace Chess.Server.Networking;

/// <summary>Handles "auth": checks the protocol version and the session token, and gives the connection its account.</summary>
public sealed class SocketAuthenticator
{
    private readonly IServiceScopeFactory _scopes;
    private readonly AuthGate _gate;
    private readonly AccountConnections _accounts;
    private readonly Matchmaker _matchmaker;
    private readonly OpenMatchStore _openMatches;
    private readonly ILogger<SocketAuthenticator> _logger;

    public SocketAuthenticator(
        IServiceScopeFactory scopes,
        AuthGate gate,
        AccountConnections accounts,
        Matchmaker matchmaker,
        OpenMatchStore openMatches,
        ILogger<SocketAuthenticator> logger)
    {
        _scopes = scopes;
        _gate = gate;
        _accounts = accounts;
        _matchmaker = matchmaker;
        _openMatches = openMatches;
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
            OpenMatchStore.Told? told = await _gate.RunAsync(
                () => CheckAndRegisterAsync(connection, requestId, auth.Token, cancellationToken),
                cancellationToken);

            // Outside the gate, so that a locked database does not hold up the other logins.
            if (told != null) await _openMatches.SaveToldAsync(told);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Not "auth_failed": the token may be fine, so the client keeps it and tries again.
            _logger.LogError(exception, "Could not check the token of client {ConnectionId}.", connection.Id);
            connection.Close(DisconnectReason.ServerError,
                WebSocketCloseStatus.InternalServerError, "The server could not check the login.");
        }
    }

    // Returns the cut-off matches the player was told about, still to be saved, or null.
    private async Task<OpenMatchStore.Told?> CheckAndRegisterAsync(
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
            return null;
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
            return null;
        }

        // Still inside the gate, so this is queued before anything can close the connection.
        connection.Send(ProtocolCodec.Encode(
            MessageTypes.AuthOk, requestId,
            new AuthOkPayload { Username = user.Username, Elo = user.Elo }));
        _logger.LogInformation(
            "Client {Client} authenticated as user {UserId} ({Username}).",
            connection.LogName, user.UserId, user.Username);

        // Once per player, right after "auth_ok". A dropped send is tried again after the next login.
        OpenMatchStore.Told? told = null;
        if (_openMatches.FindAbandoned(user.UserId) is { } abandoned
            && connection.Send(ProtocolCodec.Encode(
                MessageTypes.MatchAbandoned, null, new MatchAbandonedPayload { MatchId = abandoned })))
        {
            told = _openMatches.MarkTold(user.UserId);
            _logger.LogInformation(
                "Match {MatchId}: user {UserId} is told that it was cut off.", abandoned, user.UserId);
        }

        // A match in progress follows "auth_ok", before the reply to any later message.
        _matchmaker.Resume(connection, replacing);
        return told;
    }
}
