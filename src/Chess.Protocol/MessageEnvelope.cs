using System;
using Newtonsoft.Json.Linq;

namespace Chess.Protocol
{
    /// <summary>
    /// The outer shape of every message: { "type": "...", "id": "...", "payload": { ... } }.
    /// </summary>
    public sealed class MessageEnvelope
    {
        public MessageEnvelope(string type, string id = null, JObject payload = null)
        {
            if (string.IsNullOrEmpty(type))
                throw new ArgumentException("A message needs a type.", nameof(type));

            Type = type;
            Id = id;
            Payload = payload ?? new JObject();
        }

        /// <summary>One of <see cref="MessageTypes"/>. A received message may carry an unknown one.</summary>
        public string Type { get; }

        /// <summary>
        /// Set by the client on a request and copied into the reply.
        /// Null on messages the server sends on its own.
        /// </summary>
        public string Id { get; }

        /// <summary>Never null. It is empty for messages without data.</summary>
        public JObject Payload { get; }
    }
}
