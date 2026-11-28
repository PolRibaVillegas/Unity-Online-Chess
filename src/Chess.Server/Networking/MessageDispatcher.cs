using Chess.Protocol;
using Chess.Protocol.Messages;

namespace Chess.Server.Networking;

/// <summary>Decides what to do with each message a client sends.</summary>
public sealed class MessageDispatcher
{
    private readonly ILogger<MessageDispatcher> _logger;

    public MessageDispatcher(ILogger<MessageDispatcher> logger) => _logger = logger;

    public void Handle(ClientConnection connection, string text)
    {
        if (!ProtocolCodec.TryDecode(text, out MessageEnvelope envelope, out string error))
        {
            SendError(connection, null, ErrorCodes.InvalidMessage, error);
            return;
        }

        _logger.LogDebug("Received {MessageType}.", envelope.Type);

        switch (envelope.Type)
        {
            case MessageTypes.Ping:
                connection.Send(ProtocolCodec.Encode(MessageTypes.Pong, envelope.Id));
                break;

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
