using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;

namespace Chess.Server.Networking;

/// <summary>Decides what to do with each message a client sends.</summary>
public sealed class MessageDispatcher
{
    private readonly SocketAuthenticator _authenticator;
    private readonly Matchmaker _matchmaker;
    private readonly ILogger<MessageDispatcher> _logger;

    public MessageDispatcher(
        SocketAuthenticator authenticator, Matchmaker matchmaker, ILogger<MessageDispatcher> logger)
    {
        _authenticator = authenticator;
        _matchmaker = matchmaker;
        _logger = logger;
    }

    public async Task HandleAsync(ClientConnection connection, string text, CancellationToken cancellationToken)
    {
        if (!ProtocolCodec.TryDecode(text, out MessageEnvelope envelope, out string error))
        {
            SendError(connection, null, ErrorCodes.InvalidMessage, error);
            return;
        }

        _logger.LogDebug("Received {MessageType}.", envelope.Type);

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
            case MessageTypes.Echo:
                if (ProtocolCodec.TryReadPayload(envelope, out EchoPayload echo))
                {
                    connection.Send(ProtocolCodec.Encode(MessageTypes.EchoReply, envelope.Id, echo));
                }
                else
                {
                    SendError(connection, envelope.Id, ErrorCodes.InvalidPayload, "echo needs a \"text\" string.");
                }

                break;

            case MessageTypes.QueueJoin:
                // Any payload is ignored. A repeated join keeps the place and answers with the same status.
                if (_matchmaker.Join(connection, envelope.Id) == JoinOutcome.AlreadyInMatch)
                {
                    SendError(connection, envelope.Id, ErrorCodes.AlreadyInMatch, "Leave the current match first.");
                }

                break;

            case MessageTypes.QueueLeave:
                _matchmaker.LeaveQueue(connection, envelope.Id);
                break;

            case MessageTypes.MatchLeave:
                if (!_matchmaker.LeaveMatch(connection, envelope.Id))
                {
                    SendError(connection, envelope.Id, ErrorCodes.NoMatch, "You are not in a match.");
                }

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

            default:
                SendError(connection, envelope.Id, ErrorCodes.UnknownType, "The server does not handle this type.");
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
        _logger.LogWarning("Rejected a message: {ErrorCode}.", code);
        connection.Send(ProtocolCodec.Encode(
            MessageTypes.Error, id, new ErrorPayload { Code = code, Message = message }));
    }
}
