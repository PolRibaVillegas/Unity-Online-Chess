using Newtonsoft.Json;

namespace Chess.Protocol.Messages
{
    /// <summary>
    /// Payload of "echo" and "echo_reply": the server returns the text unchanged.
    /// A test message for checking the connection.
    /// </summary>
    public sealed class EchoPayload
    {
        [JsonProperty("text", Required = Required.Always)]
        public string Text { get; set; }
    }
}
