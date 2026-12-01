using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;

namespace Chess.Server.Networking;

/// <summary>Decides what to do with each message a client sends.</summary>
public sealed class MessageDispatcher
{
    private readonly SocketAuthenticator _authenticator;
    private readonly MatchmakingQueue _queue;
    private readonly ILogger<MessageDispatcher> _logger;

    public MessageDispatcher(
        SocketAuthenticator authenticator, MatchmakingQueue queue, ILogger<MessageDispatcher> logger)
    {
        _authenticator = authenticator;
        _queue = queue;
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
                SendQueueStatus(connection, envelope.Id, _queue.TryJoin(connection));
                break;

            case MessageTypes.QueueLeave:
                _queue.Remove(connection);
                SendQueueStatus(connection, envelope.Id, false);
                break;

            default:
                SendError(connection, envelope.Id, ErrorCodes.UnknownType, "The server does not handle this type.");
                break;
        }
    }

    private static void SendQueueStatus(ClientConnection connection, string? id, bool searching) =>
        connection.Send(ProtocolCodec.Encode(
            MessageTypes.QueueStatus, id, new QueueStatusPayload { Searching = searching }));

    private void SendError(ClientConnection connection, string? id, string code, string message)
    {
        _logger.LogWarning("Rejected a message: {ErrorCode}.", code);
        connection.Send(ProtocolCodec.Encode(
            MessageTypes.Error, id, new ErrorPayload { Code = code, Message = message }));
    }
}
