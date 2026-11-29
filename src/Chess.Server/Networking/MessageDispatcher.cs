using Chess.Protocol;
using Chess.Protocol.Messages;

namespace Chess.Server.Networking;

/// <summary>Decides what to do with each message a client sends.</summary>
public sealed class MessageDispatcher
{
    private readonly SocketAuthenticator _authenticator;
    private readonly ILogger<MessageDispatcher> _logger;

    public MessageDispatcher(SocketAuthenticator authenticator, ILogger<MessageDispatcher> logger)
    {
        _authenticator = authenticator;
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

            default:
                SendError(connection, envelope.Id, ErrorCodes.UnknownType, "The server does not handle this type.");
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
