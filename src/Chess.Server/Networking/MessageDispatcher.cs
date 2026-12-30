using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Data;
using Chess.Server.Matchmaking;
using Chess.Server.Rating;

namespace Chess.Server.Networking;

/// <summary>Decides what to do with each message a client sends.</summary>
public sealed class MessageDispatcher
{
    private readonly SocketAuthenticator _authenticator;
    private readonly Matchmaker _matchmaker;
    private readonly Leaderboard _leaderboard;
    private readonly MatchHistory _history;
    private readonly LiveMatchList _liveMatches;
    private readonly ILogger<MessageDispatcher> _logger;

    public MessageDispatcher(
        SocketAuthenticator authenticator, Matchmaker matchmaker, Leaderboard leaderboard, MatchHistory history,
        LiveMatchList liveMatches, ILogger<MessageDispatcher> logger)
    {
        _authenticator = authenticator;
        _matchmaker = matchmaker;
        _leaderboard = leaderboard;
        _history = history;
        _liveMatches = liveMatches;
        _logger = logger;
    }

    /// <summary>
    /// Handles one message. If the server itself fails, only this client is affected: its connection
    /// closes with 1011, and it can connect again.
    /// </summary>
    public async Task HandleAsync(ClientConnection connection, string text, CancellationToken cancellationToken)
    {
        try
        {
            await DispatchAsync(connection, text, cancellationToken);
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "Client {Client}: handling a message failed.", connection.LogName);
            connection.Close(DisconnectReason.ServerError,
                WebSocketCloseStatus.InternalServerError, "The server could not handle a message.");
        }
    }

    private async Task DispatchAsync(ClientConnection connection, string text, CancellationToken cancellationToken)
    {
        if (!ProtocolCodec.TryDecode(text, out MessageEnvelope envelope, out string error))
        {
            SendError(connection, null, ErrorCodes.InvalidMessage, error);
            return;
        }

        _logger.LogDebug("Client {Client}: received {MessageType}.", connection.LogName, envelope.Type);

        // The only two types that need no authentication.
        if (envelope.Type == MessageTypes.Ping)
        {
            connection.Send(ProtocolCodec.Encode(MessageTypes.Pong, envelope.Id));
            return;
        }

        if (envelope.Type == MessageTypes.Auth)
        {
            if (connection.User != null)
            {
                SendError(connection, envelope.Id,
                    ErrorCodes.AlreadyAuthenticated, "This connection is already authenticated.");
                return;
            }

            if (!ProtocolCodec.TryReadPayload(envelope, out AuthPayload auth))
            {
                SendError(connection, envelope.Id,
                    ErrorCodes.InvalidPayload, "auth needs a \"token\" string and a \"protocolVersion\" number.");
                return;
            }

            await _authenticator.AuthenticateAsync(connection, envelope.Id, auth, cancellationToken);
            return;
        }

        if (connection.User == null)
        {
            SendError(connection, envelope.Id, ErrorCodes.NotAuthenticated, "Authenticate first.");
            return;
        }

        switch (envelope.Type)
        {
            case MessageTypes.QueueJoin:
                // Any payload is ignored. A repeated join keeps the place and answers with the same status.
                if (_matchmaker.Join(connection, envelope.Id) == JoinOutcome.AlreadyInMatch)
                {
                    SendError(connection, envelope.Id, ErrorCodes.AlreadyInMatch, "Finish the current match first.");
                }

                break;

            case MessageTypes.QueueLeave:
                _matchmaker.LeaveQueue(connection, envelope.Id);
                break;

            case MessageTypes.Move:
                if (!ProtocolCodec.TryReadPayload(envelope, out MovePayload move))
                {
                    SendError(connection, envelope.Id,
                        ErrorCodes.InvalidPayload, "move needs \"matchId\", \"from\" and \"to\" strings, and takes an optional \"promotion\" string.");
                }
                else if (!_matchmaker.Move(connection, envelope.Id, move))
                {
                    SendError(connection, envelope.Id, ErrorCodes.NoMatch, "You are not in that match.");
                }

                break;

            case MessageTypes.RequestState:
                if (!ProtocolCodec.TryReadPayload(envelope, out RequestStatePayload request))
                {
                    SendError(connection, envelope.Id,
                        ErrorCodes.InvalidPayload, "request_state needs a \"matchId\" string.");
                }
                else if (!_matchmaker.SendState(connection, envelope.Id, request.MatchId))
                {
                    SendError(connection, envelope.Id, ErrorCodes.NoMatch, "You are not in that match.");
                }

                break;

            case MessageTypes.Resign:
            case MessageTypes.DrawOffer:
            case MessageTypes.DrawAccept:
            case MessageTypes.DrawDecline:
                HandleMatchAction(connection, envelope);
                break;

            case MessageTypes.LeaderboardRequest:
                await SendReadAsync(connection, envelope.Id, MessageTypes.Leaderboard,
                    async () => await _leaderboard.ReadAsync(connection.User.UserId, cancellationToken),
                    cancellationToken);
                break;

            case MessageTypes.LiveMatchesRequest:
                connection.Send(ProtocolCodec.Encode(MessageTypes.LiveMatches, envelope.Id, _liveMatches.Read()));
                break;

            case MessageTypes.Watch:
                HandleWatch(connection, envelope);
                break;

            case MessageTypes.Unwatch:
                // Any payload is ignored. There is no reply, also for a client that was not watching.
                _matchmaker.StopWatching(connection);
                break;

            case MessageTypes.MyGamesRequest:
                await SendReadAsync(connection, envelope.Id, MessageTypes.MyGames,
                    async () => await _history.ListAsync(connection.User.UserId, cancellationToken),
                    cancellationToken);
                break;

            case MessageTypes.SavedMatchRequest:
                if (!ProtocolCodec.TryReadPayload(envelope, out SavedMatchRequestPayload saved))
                {
                    SendError(connection, envelope.Id,
                        ErrorCodes.InvalidPayload, "saved_match_request needs a \"matchId\" string.");
                    break;
                }

                // The same answer for a match of other players, so that nobody learns that it exists.
                await SendReadAsync(connection, envelope.Id, MessageTypes.SavedMatch,
                    () => _history.FindAsync(connection.User.UserId, saved.MatchId, cancellationToken),
                    cancellationToken);
                break;

            default:
                SendError(connection, envelope.Id, ErrorCodes.UnknownType, "The server does not handle this type.");
                break;
        }
    }

    /// <summary>
    /// Answers with something read from the database, or with "no_match" if there is no such thing.
    /// If reading fails, only this request does: the connection stays open, because the player may
    /// need it for a match.
    /// </summary>
    private async Task SendReadAsync<T>(
        ClientConnection connection, string? id, string replyType, Func<Task<T?>> read,
        CancellationToken cancellationToken) where T : class
    {
        T? reply;
        try
        {
            reply = await read();
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "Client {Client}: could not read \"{ReplyType}\".", connection.LogName, replyType);
            SendError(connection, id, ErrorCodes.Unavailable, "The server could not read this. Try again.");
            return;
        }

        if (reply == null)
        {
            SendError(connection, id, ErrorCodes.NoMatch, "You have no finished match with that id.");
            return;
        }

        connection.Send(ProtocolCodec.Encode(replyType, id, reply));
    }

    private void HandleWatch(ClientConnection connection, MessageEnvelope envelope)
    {
        if (!ProtocolCodec.TryReadPayload(envelope, out WatchPayload watch))
        {
            SendError(connection, envelope.Id, ErrorCodes.InvalidPayload, "watch needs a \"matchId\" string.");
            return;
        }

        switch (_matchmaker.Watch(connection, envelope.Id, watch.MatchId))
        {
            case WatchOutcome.NoMatch:
                SendError(connection, envelope.Id, ErrorCodes.NoMatch, "That match is not being played.");
                break;

            case WatchOutcome.AlreadyInMatch:
                SendError(connection, envelope.Id, ErrorCodes.AlreadyInMatch, "Finish the current match first.");
                break;

            case WatchOutcome.AlreadySearching:
                SendError(connection, envelope.Id, ErrorCodes.AlreadySearching, "Stop searching for a match first.");
                break;

            case WatchOutcome.TooManyViewers:
                SendError(connection, envelope.Id, ErrorCodes.TooManyViewers, "This match has too many viewers.");
                break;
        }
    }

    private void HandleMatchAction(ClientConnection connection, MessageEnvelope envelope)
    {
        if (!ProtocolCodec.TryReadPayload(envelope, out MatchActionPayload action))
        {
            SendError(connection, envelope.Id,
                ErrorCodes.InvalidPayload, envelope.Type + " needs a \"matchId\" string.");
            return;
        }

        switch (_matchmaker.Act(connection, envelope.Id, envelope.Type, action.MatchId))
        {
            case ActionOutcome.NoMatch:
                SendError(connection, envelope.Id, ErrorCodes.NoMatch, "You are not in that match.");
                break;

            case ActionOutcome.OfferNotAllowed:
                SendError(connection, envelope.Id,
                    ErrorCodes.DrawOfferNotAllowed, "You cannot offer a draw again yet.");
                break;

            case ActionOutcome.NoOffer:
                SendError(connection, envelope.Id, ErrorCodes.NoDrawOffer, "There is no draw offer to answer.");
                break;
        }
    }

    private void SendError(ClientConnection connection, string? id, string code, string message)
    {
        _logger.Log(connection.CountRejection(LogLevel.Warning),
            "Client {Client}: rejected a message: {ErrorCode}.", connection.LogName, code);
        connection.Send(ProtocolCodec.Encode(
            MessageTypes.Error, id, new ErrorPayload { Code = code, Message = message }));
    }
}
