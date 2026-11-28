using Newtonsoft.Json;

namespace Chess.Protocol.Messages
{
    /// <summary>Payload of "error".</summary>
    public sealed class ErrorPayload
    {
        /// <summary>One of <see cref="ErrorCodes"/>.</summary>
        [JsonProperty("code", Required = Required.Always)]
        public string Code { get; set; }

        /// <summary>A description for logs and debugging. Code should not depend on its wording.</summary>
        [JsonProperty("message", Required = Required.Always)]
        public string Message { get; set; }
    }
}
