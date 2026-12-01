using Newtonsoft.Json;

namespace Chess.Protocol.Messages
{
    /// <summary>
    /// Payload of "queue_status", the reply to "queue_join" and "queue_leave".
    /// "queue_join" and "queue_leave" themselves have no payload.
    /// </summary>
    public sealed class QueueStatusPayload
    {
        /// <summary>True while the player waits in the matchmaking queue.</summary>
        [JsonProperty("searching", Required = Required.Always)]
        public bool Searching { get; set; }
    }
}
