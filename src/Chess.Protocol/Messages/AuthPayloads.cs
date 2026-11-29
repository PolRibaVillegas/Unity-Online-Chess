using Newtonsoft.Json;

namespace Chess.Protocol.Messages
{
    /// <summary>Payload of "auth", the client's proof of who it is.</summary>
    public sealed class AuthPayload
    {
        /// <summary>The session token from the HTTP login. It is a secret: never log it.</summary>
        [JsonProperty("token", Required = Required.Always)]
        public string Token { get; set; }

        /// <summary>The client's <see cref="ProtocolInfo.Version"/>.</summary>
        [JsonProperty("protocolVersion", Required = Required.Always)]
        public int ProtocolVersion { get; set; }
    }

    /// <summary>Payload of "auth_ok".</summary>
    public sealed class AuthOkPayload
    {
        [JsonProperty("username", Required = Required.Always)]
        public string Username { get; set; }

        [JsonProperty("elo", Required = Required.Always)]
        public int Elo { get; set; }
    }

    /// <summary>Payload of "auth_failed". The server closes the connection after it.</summary>
    public sealed class AuthFailedPayload
    {
        /// <summary>One of <see cref="AuthFailureReasons"/>.</summary>
        [JsonProperty("reason", Required = Required.Always)]
        public string Reason { get; set; }
    }

    public static class AuthFailureReasons
    {
        /// <summary>The token is unknown, expired or logged out. A new login is needed.</summary>
        public const string InvalidToken = "invalid_token";
    }
}
